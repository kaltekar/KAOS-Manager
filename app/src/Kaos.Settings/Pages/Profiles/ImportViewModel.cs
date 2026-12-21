using System.IO;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kaos.Core.Hotkeys;
using Kaos.Core.Import;
using Kaos.Core.Settings;

namespace Kaos.Settings.Pages.Profiles;

/// <summary>What to do with an old profile whose name is already taken.</summary>
/// <summary>One entry of the "Name already exists" drop-down.</summary>
public sealed record ExistingChoiceItem(ExistingProfileChoice Value, string Title);

public enum ExistingProfileChoice
{
    Skip,
    /// <summary>The current file goes to the Recycle Bin, then the imported one takes its name.</summary>
    Replace,
    /// <summary>Imported as "&lt;name&gt; (imported)".</summary>
    ImportAsNew,
}

/// <summary>A profile in the files picked to import.</summary>
public sealed class ImportRow(AhkProfileImport source, bool exists) : ObservableObject
{
    private bool _isSelected = source.Profile is not null;

    public AhkProfileImport Source { get; } = source;

    public string Name => Source.Name;

    /// <summary>Which version wrote the file: "Older format" or "Current"; null when unknown (the file can't be read).</summary>
    public string? FormatText => Source.Format switch
    {
        ProfileFormat.Ahk => "Older format",
        ProfileFormat.Current => "Current",
        _ => null,
    };

    public bool CanImport => Source.Profile is not null;

    /// <summary>A profile with this name already exists here.</summary>
    public bool Exists { get; } = exists;

    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value && CanImport); }

    public string Status =>
        Source.Error is not null ? "Can't be read"
        : Exists ? "Already exists"
        : "New";

    /// <summary>Why it can't be read, or null.</summary>
    public string? Error => Source.Error;

    /// <summary>The old name, when it's imported under another one.</summary>
    public string? RenamedFrom => Source.Name == Source.OldName ? null : $"was \"{Source.OldName}\"";
}

/// <summary>What happened to one profile, for the summary.</summary>
public sealed record ImportResultItem(string Title, IReadOnlyList<string> Notes, bool Failed = false);

/// <summary>
/// Import: pick profile files (of EVE-ALT Preview 1.x or of this version), tick profiles, choose what happens
/// to names that exist, optionally bring in the old app-wide hotkeys, then a summary with the converter's
/// notes. Shown as a modal dialog (<see cref="IProfileDialogs.ShowImport"/>) while an import is under way.
/// </summary>
public sealed class ImportViewModel : ObservableObject
{
    private readonly ProfilesPageViewModel _page;
    private readonly IProfileDialogs? _dialogs;
    private bool _isOpen;
    private ExistingProfileChoice _existingChoice = ExistingProfileChoice.Skip;
    private bool _includeAppHotkeys = true;
    private AhkAppImport? _app;
    private bool _isDone;

    internal ImportViewModel(ProfilesPageViewModel page, IProfileDialogs? dialogs)
    {
        _page = page;
        _dialogs = dialogs;
        OpenCommand = new AsyncRelayCommand(OpenAsync);
        CloseCommand = new RelayCommand(Close);
        ImportCommand = new AsyncRelayCommand(ImportAsync);
    }

    /// <summary>An import is under way: the dialog is shown. Set false by Cancel and Close, which closes it.</summary>
    public bool IsOpen { get => _isOpen; private set => SetProperty(ref _isOpen, value); }

    /// <summary>Where the file dialog starts: the 1.x profiles folder when there is one, else Documents.</summary>
    public static string StartFolder =>
        Directory.Exists(AhkImporter.DefaultFolder) ? AhkImporter.DefaultFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    public ObservableCollection<ImportRow> Rows { get; } = [];

    public bool HasRows => Rows.Count > 0;

    /// <summary>There's something to import: a profile, or the old app-wide hotkeys.</summary>
    public bool CanImport => HasRows || AppHotkeysText is not null;

    public bool HasExisting => Rows.Any(r => r.Exists && r.CanImport);

    public ExistingProfileChoice ExistingChoice
    {
        get => _existingChoice;
        set
        {
            if (SetProperty(ref _existingChoice, value))
            {
                OnPropertyChanged(nameof(SkipExisting));
                OnPropertyChanged(nameof(ReplaceExisting));
                OnPropertyChanged(nameof(ImportExistingAsNew));
            }
        }
    }

    /// <summary>The choices for a name that already exists, for the drop-down.</summary>
    public static IReadOnlyList<ExistingChoiceItem> ExistingChoices { get; } =
    [
        new(ExistingProfileChoice.Skip, "Skip"),
        new(ExistingProfileChoice.Replace, "Replace"),
        new(ExistingProfileChoice.ImportAsNew, "Keep both"),
    ];

    // For radio buttons
    public bool SkipExisting { get => ExistingChoice == ExistingProfileChoice.Skip; set { if (value) ExistingChoice = ExistingProfileChoice.Skip; } }
    public bool ReplaceExisting { get => ExistingChoice == ExistingProfileChoice.Replace; set { if (value) ExistingChoice = ExistingProfileChoice.Replace; } }
    public bool ImportExistingAsNew { get => ExistingChoice == ExistingProfileChoice.ImportAsNew; set { if (value) ExistingChoice = ExistingProfileChoice.ImportAsNew; } }

    /// <summary>The old app-wide hotkeys (suspend), as text; null when the folder has none.</summary>
    public string? AppHotkeysText =>
        _app is { Bindings.Count: > 0 } app ? string.Join(", ", app.Bindings.Select(b => $"{b.Hotkey} (suspend hotkeys)")) : null;

    public bool IncludeAppHotkeys { get => _includeAppHotkeys; set => SetProperty(ref _includeAppHotkeys, value); }

    /// <summary>The import ran; the summary is shown.</summary>
    public bool IsDone { get => _isDone; private set => SetProperty(ref _isDone, value); }

    public ObservableCollection<ImportResultItem> Results { get; } = [];

    /// <summary>Import…: asks for the files, then shows the dialog with the profiles in them.</summary>
    public IAsyncRelayCommand OpenCommand { get; }
    /// <summary>Cancel or Close: ends the import and forgets the files.</summary>
    public IRelayCommand CloseCommand { get; }
    public IAsyncRelayCommand ImportCommand { get; }

    private async Task OpenAsync()
    {
        if (_dialogs?.PickFilesToImport(StartFolder) is not { Count: > 0 } files)
            return;
        if (!Read(files))
        {
            await _page.Prompts.ShowMessageAsync("Import profiles", "No profiles found in the chosen files.");
            return;
        }
        _dialogs.ShowImport(this);
        // Closed by its own buttons or by the window's close box
        Close();
    }

    private void Close()
    {
        IsOpen = false;
        IsDone = false;
        Results.Clear();
        Rows.Clear();
        _app = null;
        RaiseListChanged();
    }

    /// <summary>Reads the picked files and lists the profiles in them. False when there's nothing to import.</summary>
    internal bool Read(IReadOnlyList<string> files)
    {
        Close();
        var found = ProfileImporter.ReadFiles(files);
        AppLog.Info($"Import: {found.Profiles.Count} profiles found in {files.Count} files.");
        if (found.Profiles.Count == 0 && found.App is not { Bindings.Count: > 0 })
            return false;
        foreach (var profile in found.Profiles)
            Rows.Add(new ImportRow(profile, _page.ExistingName(profile.Name) is not null));
        _app = found.App;
        IsOpen = true;
        RaiseListChanged();
        return true;
    }

    /// <summary>Writes the ticked profiles and merges the app-wide hotkeys, then shows the summary.</summary>
    internal async Task ImportAsync()
    {
        Results.Clear();
        var store = _page.Context.Store;
        var session = _page.Session;
        var engine = _page.Engine;
        var reloadEngine = false;
        var imported = new List<string>();

        foreach (var row in Rows.Where(r => r.IsSelected && r.Source.Profile is not null).ToList())
        {
            var profile = row.Source.Profile!;
            var name = row.Name;
            var notes = new List<string>(row.Source.Notes);
            var existing = _page.ExistingName(name);
            if (existing is not null)
            {
                switch (ExistingChoice)
                {
                    case ExistingProfileChoice.Skip:
                        Results.Add(new ImportResultItem($"{row.Source.OldName}: skipped, because \"{existing}\" already exists.", []));
                        continue;
                    case ExistingProfileChoice.ImportAsNew:
                        name = _page.UniqueName($"{name} (imported)");
                        existing = null;
                        break;
                    case ExistingProfileChoice.Replace:
                        try
                        {
                            if (store.ProfileExists(existing))
                                _page.RecycleBin.Recycle(store.ProfileFile(existing));
                        }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                        {
                            Results.Add(new ImportResultItem($"{row.Source.OldName}: not imported, because \"{existing}\" couldn't be moved to the Recycle Bin: {e.Message}", [], Failed: true));
                            continue;
                        }
                        break;
                }
            }

            try
            {
                store.SaveProfile(name, profile);
            }
            catch (SettingsException e)
            {
                Results.Add(new ImportResultItem($"{row.Source.OldName}: couldn't be saved: {e.Message}", [], Failed: true));
                continue;
            }
            AppLog.Info($"Import: \"{row.Source.OldName}\" imported as \"{name}\"{(existing is null ? "" : ", replacing the old file")}.");
            if (existing is null)
                imported.Add(name);

            if (existing is not null)
            {
                if (engine.IsConnected && ProfilesPageViewModel.SameName(engine.CurrentProfile, name))
                    reloadEngine = true;
                if (ProfilesPageViewModel.SameName(session.ProfileName, name))
                {
                    if (!session.IsProfileDirty)
                        session.Load(name);
                    else
                        notes.Add($"You have unsaved changes to \"{session.ProfileName}\": saving them would overwrite the imported settings. Cancel them to see the imported profile.");
                }
            }
            var title = $"{row.Source.OldName}: imported" + (name == row.Source.OldName ? "" : $" as \"{name}\"") + (existing is null ? "." : ", replacing the old one (now in the Recycle Bin).");
            Results.Add(new ImportResultItem(title, notes));
        }

        if (IncludeAppHotkeys && _app is { } app)
            Results.Add(await ImportAppHotkeysAsync(app));

        _page.AfterFilesChanged();
        // New profiles go at the end of the list; a replaced one keeps its place
        await _page.AppendToOrderAsync(imported);
        if (reloadEngine && await engine.ReloadAsync() is { } reloadError)
            Results.Add(new ImportResultItem("The engine couldn't apply the replaced profile: " + reloadError, [], Failed: true));
        if (Results.Count == 0)
            Results.Add(new ImportResultItem("Nothing imported.", []));
        IsDone = true;
    }

    /// <summary>Adds the old app-wide hotkeys to app.json's bindings, leaving out hotkeys that are bound there already.</summary>
    private async Task<ImportResultItem> ImportAppHotkeysAsync(AhkAppImport app)
    {
        var notes = new List<string>(app.Notes);
        // Against the app-wide hotkeys as the window shows them, unsaved changes included
        var added = new List<Binding>();
        foreach (var binding in app.Bindings)
        {
            if (_page.Session.App.Bindings.Exists(b => b.Hotkey?.Equals(binding.Hotkey) == true))
                notes.Add($"{binding.Hotkey} is already an app-wide hotkey, so the old suspend hotkey was left out.");
            else
                added.Add(binding);
        }
        if (added.Count == 0)
            return new ImportResultItem("App-wide hotkeys: nothing to add.", notes);
        // Written to app.json now and added to the working copy, keeping any unsaved app-wide changes. The
        // file's copy is only serialized, so both may hold the same binding objects.
        var saved = await _page.Session.ApplyAndWriteAsync(appChange: a =>
        {
            foreach (var binding in added)
            {
                if (!a.Bindings.Exists(b => b.Hotkey?.Equals(binding.Hotkey) == true))
                    a.Bindings.Add(binding);
            }
        });
        var list = string.Join(", ", added.Select(b => b.Hotkey.ToString()));
        return saved
            ? new ImportResultItem($"App-wide hotkeys: added {list}.", notes)
            : new ImportResultItem($"App-wide hotkeys: added {list}. Save to keep them.", notes);
    }

    private void RaiseListChanged()
    {
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(CanImport));
        OnPropertyChanged(nameof(HasExisting));
        OnPropertyChanged(nameof(AppHotkeysText));
    }
}
