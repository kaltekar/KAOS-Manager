using System.IO;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using CommunityToolkit.Mvvm.Input;
using Kaos.Core.Hotkeys;
using Kaos.Core.Settings;
using Kaos.Settings.Controls;
using Kaos.Settings.Editing;
using Kaos.Settings.Shell;

namespace Kaos.Settings.Pages.Profiles;

/// <summary>
/// The Profiles page: the list of profiles, in the user's order, where the selected profile is the active one
/// (selecting another loads it); move up and down, add, remove, and a menu with duplicate, rename, import and
/// export. Beside the list, the active profile's own settings: its load hotkey (app-wide, so it works from
/// any profile), hotkey scope, pause-previews hotkey and client behavior.
/// </summary>
public sealed class ProfilesPageViewModel : PageViewModelBase
{
    private readonly IRecycleBin _recycleBin;
    private readonly IProfileDialogs? _dialogs;
    private ProfileRow? _selected;

    public ProfilesPageViewModel(PageContext context) : this(context, new WindowsRecycleBin(), null) { }

    /// <param name="dialogs">The file and import dialogs; null leaves Import and Export doing nothing.</param>
    public ProfilesPageViewModel(PageContext context, IRecycleBin recycleBin, IProfileDialogs? dialogs) : base(context)
    {
        _recycleBin = recycleBin;
        _dialogs = dialogs;
        Import = new ImportViewModel(this, dialogs);
        HotkeyScope = new HotkeyScopeViewModel(context);
        Clients = new ClientSettingsViewModel(context);
        LoadHotkey = new HotkeySlot(Session, isAppWide: true, () => new SwitchProfileAction { Profile = Session.ProfileName });
        PausePreviewsHotkey = new HotkeySlot(Session, isAppWide: false, () => new TogglePausePreviewsAction());
        SelectCommand = new AsyncRelayCommand<ProfileRow?>(row => row is null ? Task.CompletedTask : ActivateAsync(row.Name));
        MoveUpCommand = new AsyncRelayCommand(() => MoveAsync(-1), () => CanMove(-1));
        MoveDownCommand = new AsyncRelayCommand(() => MoveAsync(1), () => CanMove(1));
        Reorder = new ReorderTarget((_, _, _) => _ = WriteOrderAsync([.. Profiles.Select(r => r.Name)]));
        AddCommand = new AsyncRelayCommand(AddAsync);
        RemoveCommand = new AsyncRelayCommand(RemoveAsync, () => CanRemove);
        DuplicateCommand = new AsyncRelayCommand(DuplicateAsync, () => HasSelection);
        RenameCommand = new AsyncRelayCommand(RenameAsync, () => HasSelection);
        ExportCommand = new AsyncRelayCommand(ExportAsync, () => HasSelection);
        Session.PropertyChanged += OnSessionPropertyChanged;
        Rebuild();
    }

    internal IRecycleBin RecycleBin => _recycleBin;

    /// <summary>The profiles in the list's order (<see cref="AppSettings.ProfileOrder"/>).</summary>
    public ObservableCollection<ProfileRow> Profiles { get; } = [];

    /// <summary>The selected profile: always the active one. Selecting another goes through <see cref="SelectCommand"/>.</summary>
    public ProfileRow? SelectedProfile { get => _selected; private set => SetProperty(ref _selected, value); }

    public bool HasSelection => SelectedProfile is not null;

    /// <summary>Remove is offered while there's another profile to load instead.</summary>
    public bool CanRemove => SelectedProfile is not null;

    public string ActiveProfileName => Session.ProfileName;

    /// <summary>The active profile's hotkey scope.</summary>
    public HotkeyScopeViewModel HotkeyScope { get; }

    /// <summary>The app-wide hotkey that loads the active profile (in app.json, so it works whichever profile is loaded).</summary>
    public HotkeySlot LoadHotkey { get; }

    /// <summary>The active profile's hotkey that pauses and restarts the live previews.</summary>
    public HotkeySlot PausePreviewsHotkey { get; }

    /// <summary>The active profile's client behavior and client layout buttons.</summary>
    public ClientSettingsViewModel Clients { get; }

    public ImportViewModel Import { get; }

    /// <summary>Makes the given row's profile the active one (the list's selection).</summary>
    public IAsyncRelayCommand<ProfileRow?> SelectCommand { get; }
    /// <summary>Dragging a profile by its handle: the new order is written to app.json at once.</summary>
    public IReorderTarget Reorder { get; }

    public IAsyncRelayCommand MoveUpCommand { get; }
    public IAsyncRelayCommand MoveDownCommand { get; }
    public IAsyncRelayCommand AddCommand { get; }
    public IAsyncRelayCommand RemoveCommand { get; }
    public IAsyncRelayCommand DuplicateCommand { get; }
    public IAsyncRelayCommand RenameCommand { get; }
    public IAsyncRelayCommand ExportCommand { get; }

    public override void OnNavigatedTo()
    {
        Session.RefreshProfileNames();
        Rebuild();
    }

    protected override void OnWorkingCopyReplaced(WorkingCopyReplacedEventArgs e) => Rebuild();

    // ## Making a profile active

    /// <summary>
    /// Makes a profile the active one: opens it here (asking first about unsaved changes, unless
    /// <paramref name="askAboutChanges"/> is false), then switches the engine to it, or while the engine isn't
    /// running makes it the one the engine starts with. False when it stayed on the current profile (the
    /// question was cancelled, or the engine refused, which is shown).
    /// </summary>
    internal async Task<bool> ActivateAsync(string name, bool askAboutChanges = true)
    {
        var previous = Session.ProfileName;
        if (SameName(name, previous))
        {
            Rebuild();
            return true;
        }
        if (askAboutChanges)
        {
            if (!await Session.OpenProfileAsync(name))
            {
                // Puts the selection back on the active profile
                Rebuild();
                return false;
            }
        }
        else
        {
            Session.Load(name);
        }
        if (Engine.IsConnected)
        {
            if (await Engine.SwitchProfileAsync(name) is { } error)
            {
                // Back to the profile the engine still uses
                Session.Load(previous);
                Rebuild();
                await Prompts.ShowMessageAsync("Load profile", $"The profile \"{name}\" couldn't be loaded:\n\n{error}", error: true);
                return false;
            }
        }
        else
        {
            // The engine starts with it. If app.json can't be written, the change waits for Save.
            await Session.ApplyAndWriteAsync(appChange: a => a.LastProfile = name);
        }
        AppLog.Info($"\"{name}\" is the active profile.");
        Rebuild();
        return true;
    }

    // ## The list's buttons

    private bool CanMove(int step)
    {
        var index = SelectedProfile is null ? -1 : Profiles.IndexOf(SelectedProfile);
        return index >= 0 && index + step >= 0 && index + step < Profiles.Count;
    }

    /// <summary>Moves the selected profile up or down the list; the order is written to app.json at once.</summary>
    private async Task MoveAsync(int step)
    {
        if (!CanMove(step) || SelectedProfile is not { } row)
            return;
        var order = Profiles.Select(r => r.Name).ToList();
        var index = order.IndexOf(row.Name);
        order.RemoveAt(index);
        order.Insert(index + step, row.Name);
        await WriteOrderAsync(order);
    }

    /// <summary>A new profile with the default settings, after the selected one; it becomes the active one.</summary>
    private async Task AddAsync()
    {
        var name = (await Prompts.AskTextAsync("New profile", "Name of the new profile.", "", n => ProblemWithNewName(n), "Create"))?.Trim();
        if (name is null)
            return;
        if (!await TrySaveProfileAsync(name, new Profile()))
            return;
        AppLog.Info($"Profile \"{name}\" created with the default settings.");
        await PlaceAfterSelectedAsync(name);
        _ = Engine.RefreshAsync();
        await ActivateAsync(name);
    }

    /// <summary>
    /// Deletes the active profile: the next one (or else the previous one) becomes active, then the file goes to
    /// the Recycle Bin. Deleting the last one makes a new generic one ("Profile 1") to take its place.
    /// </summary>
    private async Task RemoveAsync()
    {
        if (!CanRemove || SelectedProfile is not { } row)
            return;
        var name = row.Name;
        if (!await Prompts.ConfirmAsync("Delete profile", $"Move \"{name}\" to the Recycle Bin?", "Delete", destructive: true))
            return;
        var index = Profiles.IndexOf(row);
        string neighbour;
        if (Profiles.Count > 1)
            neighbour = Profiles[index + 1 < Profiles.Count ? index + 1 : index - 1].Name;
        else
        {
            neighbour = Store.GenericProfileName();
            try
            {
                Store.SaveProfile(neighbour, new Profile());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SettingsException)
            {
                await Prompts.ShowMessageAsync("Delete profile", $"\"{name}\" couldn't be deleted:\n\n{e.Message}", error: true);
                return;
            }
            AfterFilesChanged();
            _ = Engine.RefreshAsync();
        }
        // Its unsaved changes go with it, so there's nothing to ask
        if (!await ActivateAsync(neighbour, askAboutChanges: false))
            return;
        try
        {
            if (Store.ProfileExists(name))
                _recycleBin.Recycle(Store.ProfileFile(name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await Prompts.ShowMessageAsync("Delete profile", $"\"{name}\" couldn't be deleted:\n\n{e.Message}", error: true);
            return;
        }
        AppLog.Info($"Profile \"{name}\" moved to the Recycle Bin.");
        var order = App.ProfileOrder is null ? null : Profiles.Select(r => r.Name).Where(n => !SameName(n, name)).ToList();
        AfterFilesChanged();
        if (order is not null)
            await WriteOrderAsync(order);
    }

    /// <summary>A copy of the selected profile's saved settings, after it in the list.</summary>
    private async Task DuplicateAsync()
    {
        if (SelectedProfile is not { } row)
            return;
        Profile copy;
        try
        {
            copy = Store.ProfileExists(row.Name) ? Store.LoadProfile(row.Name, validate: false) : SettingsJson.Clone(Session.Profile);
        }
        catch (SettingsException e)
        {
            await Prompts.ShowMessageAsync("Duplicate profile", $"\"{row.Name}\" can't be copied, because its file can't be read:\n\n{e.Message}", error: true);
            return;
        }
        var name = (await Prompts.AskTextAsync("Duplicate profile", $"Name of the copy of \"{row.Name}\".", UniqueName($"{row.Name} (copy)"), n => ProblemWithNewName(n), "Create"))?.Trim();
        if (name is null)
            return;
        if (!await TrySaveProfileAsync(name, copy))
            return;
        AppLog.Info($"Profile \"{name}\" created as a copy of \"{row.Name}\".");
        await PlaceAfterSelectedAsync(name);
        _ = Engine.RefreshAsync();
    }

    private async Task RenameAsync()
    {
        if (SelectedProfile is not { } row)
            return;
        var oldName = row.Name;
        var newName = (await Prompts.AskTextAsync("Rename profile", $"New name for \"{oldName}\".", oldName, n => ProblemWithNewName(n, oldName), "Rename"))?.Trim();
        if (newName is null || newName == oldName)
            return;

        var wasEngineProfile = Engine.IsConnected && SameName(Engine.CurrentProfile, oldName);
        // Keeps its place in the list
        var order = Profiles.Select(r => SameName(r.Name, oldName) ? newName : r.Name).ToList();
        try
        {
            if (Store.ProfileExists(oldName))
                Store.RenameProfile(oldName, newName);
        }
        catch (Exception e) when (e is SettingsException or IOException or UnauthorizedAccessException)
        {
            await Prompts.ShowMessageAsync("Rename profile", $"\"{oldName}\" couldn't be renamed:\n\n{e.Message}", error: true);
            return;
        }
        AppLog.Info($"Profile \"{oldName}\" renamed to \"{newName}\".");
        Session.NotifyProfileRenamed(oldName, newName);

        var notes = UpdateSwitchProfileFiles(oldName, newName);
        if (wasEngineProfile)
        {
            // First, so the engine isn't told to reload a profile whose file has gone. It remembers the new
            // name in app.json as the last profile. The game windows stay where they are: it's the same profile.
            if (await Engine.SwitchProfileAsync(newName, restoreClients: false) is { } error)
                notes.Add($"The engine couldn't switch to the new name: {error}");
        }
        // app.json and the active profile: written now, and changed in the working copies too, so unsaved
        // changes there are kept (and stay unsaved)
        var written = await Session.ApplyAndWriteAsync(
            profileChange: p => RenameSwitchProfile(p.Bindings, oldName, newName),
            appChange: a =>
            {
                RenameSwitchProfile(a.Bindings, oldName, newName);
                if (!wasEngineProfile && SameName(a.LastProfile, oldName))
                    a.LastProfile = newName;
                if (a.ProfileOrder is not null)
                    a.ProfileOrder = [.. order];
            });
        if (!written)
            notes.Add("Save to keep the hotkeys and start-up profile that now use the new name.");
        AfterFilesChanged();
        if (notes.Count > 0)
            await Prompts.ShowMessageAsync("Rename profile", string.Join("\n\n", notes), error: true);
    }

    /// <summary>
    /// Writes the selected profile to a file the user chooses: the profile as saved, or for the active profile
    /// without a file yet, its working copy.
    /// </summary>
    private async Task ExportAsync()
    {
        if (SelectedProfile is not { } row || _dialogs is null)
            return;
        var name = row.Name;
        if (_dialogs.PickExportFile(name + ".json") is not { } target)
            return;
        try
        {
            if (Store.ProfileExists(name))
            {
                // The saved file; unsaved changes aren't in it
                var source = Store.ProfileFile(name);
                if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                    File.Copy(source, target, overwrite: true);
            }
            else
            {
                var profile = row.IsActive ? Session.Profile : new Profile();
                File.WriteAllText(target, SettingsJson.Serialize(profile).ReplaceLineEndings("\n") + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            AppLog.Error($"Exporting \"{name}\" to {target} failed.", e);
            await Prompts.ShowMessageAsync("Export profile", $"\"{name}\" couldn't be exported:\n\n{e.Message}", error: true);
            return;
        }
        AppLog.Info($"Profile \"{name}\" exported to {target}.");
    }

    // ## The order

    /// <summary>The profiles in the list's order: those in <paramref name="order"/> first, as listed, then the rest alphabetically.</summary>
    internal static List<string> Ordered(IEnumerable<string> names, IReadOnlyList<string>? order) =>
        AppSettings.OrderProfiles(names, order);

    /// <summary>Writes the list's order to app.json now (it isn't an edit waiting for Save).</summary>
    internal async Task<bool> WriteOrderAsync(IReadOnlyList<string> order)
    {
        var names = order.ToList();
        var written = await Session.ApplyAndWriteAsync(appChange: a => a.ProfileOrder = [.. names]);
        Rebuild();
        return written;
    }

    /// <summary>After creating a profile's file: puts it after the selected profile in the list.</summary>
    private async Task PlaceAfterSelectedAsync(string name)
    {
        var anchor = SelectedProfile?.Name;
        Session.RefreshProfileNames();
        var order = Profiles.Select(r => r.Name).Where(n => !SameName(n, name)).ToList();
        var index = anchor is null ? -1 : order.FindIndex(n => SameName(n, anchor));
        order.Insert(index < 0 ? order.Count : index + 1, name);
        await WriteOrderAsync(order);
    }

    /// <summary>After an import: puts the imported profiles at the end of the list.</summary>
    internal Task AppendToOrderAsync(IReadOnlyCollection<string> imported)
    {
        if (imported.Count == 0)
            return Task.CompletedTask;
        var order = Profiles.Select(r => r.Name).Where(n => !imported.Contains(n, StringComparer.OrdinalIgnoreCase)).Concat(imported).ToList();
        return WriteOrderAsync(order);
    }

    // ## Shared with the import

    /// <summary>Why a name can't be used for a new profile (or as the new name of <paramref name="renaming"/>), or null.</summary>
    internal string? ProblemWithNewName(string name, string? renaming = null)
    {
        // Spaces around a name are trimmed when it's used, not refused
        name = name.Trim();
        if (SettingsStore.ProblemWithName(name) is { } problem)
            return problem;
        if (renaming is not null && SameName(name, renaming))
            return null;
        return ExistingName(name) is { } existing ? $"There's already a profile called \"{existing}\"." : null;
    }

    /// <summary>The spelling of an existing profile with this name (ignoring case), or null.</summary>
    internal string? ExistingName(string name) =>
        Store.ListProfiles().Concat(Session.ProfileNames).FirstOrDefault(p => SameName(p, name));

    /// <summary>The name, or the name with " 2", " 3"... when it's taken.</summary>
    internal string UniqueName(string name)
    {
        var candidate = name;
        for (var n = 2; ExistingName(candidate) is not null; n++)
            candidate = $"{name} {n}";
        return candidate;
    }

    /// <summary>After creating, renaming, deleting or importing profile files: the lists here, in the window and in the engine.</summary>
    internal void AfterFilesChanged()
    {
        Session.RefreshProfileNames();
        Rebuild();
        _ = Engine.RefreshAsync();
    }

    internal static bool SameName(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ## Helpers

    private async Task<bool> TrySaveProfileAsync(string name, Profile profile)
    {
        try
        {
            Store.SaveProfile(name, profile);
            return true;
        }
        catch (SettingsException e)
        {
            await Prompts.ShowMessageAsync("Profiles", $"\"{name}\" couldn't be saved:\n\n{e.Message}", error: true);
            return false;
        }
    }

    private SettingsStore Store => Context.Store;

    /// <summary>
    /// Points hotkeys in the other profile files that switch to the renamed profile at its new name. The
    /// active profile is left to <see cref="EditingSession.ApplyAndWriteAsync"/>, which keeps its unsaved
    /// changes. Returns notes for files that couldn't be changed.
    /// </summary>
    private List<string> UpdateSwitchProfileFiles(string oldName, string newName)
    {
        var notes = new List<string>();
        foreach (var name in Store.ListProfiles())
        {
            if (SameName(name, Session.ProfileName))
                continue;
            try
            {
                var profile = Store.LoadProfile(name, validate: false);
                if (!RenameSwitchProfile(profile.Bindings, oldName, newName))
                    continue;
                Store.SaveProfile(name, profile);
                AppLog.Info($"Hotkeys in \"{name}\" now switch to \"{newName}\".");
                if (Engine.IsConnected && SameName(Engine.CurrentProfile, name))
                    _ = Engine.ReloadAsync();
            }
            catch (SettingsException)
            {
                notes.Add($"Hotkeys in \"{name}\" that switch to \"{oldName}\" weren't changed, because its file can't be read.");
            }
        }
        return notes;
    }

    private static bool RenameSwitchProfile(List<Binding> bindings, string oldName, string newName)
    {
        var changed = false;
        foreach (var b in bindings)
        {
            if (b.Action is SwitchProfileAction s && SameName(s.Profile, oldName))
            {
                s.Profile = newName;
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>Makes the rows again in the list's order and selects the active profile.</summary>
    private void Rebuild()
    {
        // Moving the rows rather than making them again keeps the list's selection and scroll position
        var names = Ordered(Session.ProfileNames, App.ProfileOrder);
        for (var i = Profiles.Count - 1; i >= 0; i--)
        {
            if (!names.Contains(Profiles[i].Name, StringComparer.Ordinal))
                Profiles.RemoveAt(i);
        }
        for (var i = 0; i < names.Count; i++)
        {
            var at = -1;
            for (var j = i; j < Profiles.Count && at < 0; j++)
            {
                if (Profiles[j].Name == names[i])
                    at = j;
            }
            if (at < 0)
                Profiles.Insert(i, new ProfileRow(names[i]));
            else if (at != i)
                Profiles.Move(at, i);
        }
        foreach (var row in Profiles)
            row.IsActive = SameName(row.Name, Session.ProfileName);
        SelectedProfile = Profiles.FirstOrDefault(r => r.IsActive);
        // Again even when it's the same row: the list may show another one the user clicked
        OnPropertyChanged(nameof(SelectedProfile));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(CanRemove));
        OnPropertyChanged(nameof(ActiveProfileName));
        LoadHotkey.Refresh();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
    }

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EditingSession.ProfileNames) or nameof(EditingSession.ProfileName))
            Rebuild();
    }
}
