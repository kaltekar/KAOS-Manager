using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Kaos.Core.Settings;
using Kaos.Settings.Services;

namespace Kaos.Settings.Editing;

/// <summary>Why the working copy was replaced.</summary>
public enum WorkingCopyChange
{
    /// <summary>Another profile was opened (or the first one, at start-up).</summary>
    Loaded,
    /// <summary>The unsaved changes were thrown away and the files read again.</summary>
    Discarded,
    /// <summary>The engine wrote the file while there were no unsaved changes, so it was read again.</summary>
    FileChanged,
    /// <summary>The engine saved a layout while there were unsaved changes: the positions were copied into the working copy, everything else kept.</summary>
    Merged,
    /// <summary>
    /// A page changed the files and the working copy at once with <see cref="EditingSession.ApplyAndWriteAsync"/>
    /// (a renamed profile's name in hotkeys, imported app-wide hotkeys); every unsaved change was kept.
    /// </summary>
    Applied,
}

/// <summary>
/// An edit a page holds outside the working copy, such as a binding without a hotkey yet: it counts as an
/// unsaved change, and as a problem that keeps Save from writing until it's finished or removed.
/// </summary>
/// <param name="Problem">What to fix, as listed under "Not saved".</param>
/// <param name="IsAppWide">It belongs to app.json rather than to the profile.</param>
public sealed record PendingEdit(string Problem, bool IsAppWide);

/// <param name="Reason">What happened.</param>
/// <param name="Profile">The profile working copy changed (<see cref="EditingSession.Profile"/> may be a new object).</param>
/// <param name="App">The app-wide working copy changed (<see cref="EditingSession.App"/> may be a new object).</param>
public sealed record WorkingCopyReplacedEventArgs(WorkingCopyChange Reason, bool Profile, bool App);

/// <summary>
/// What the settings window is editing: the active profile and app.json. Pages change <see cref="Profile"/>
/// and <see cref="App"/> directly and then call <see cref="MarkChanged"/>; nothing reaches the files until
/// <see cref="SaveAsync"/>. Free of WPF types, so it can be tested. Used on the UI thread only.
/// </summary>
/// <remarks>
/// There is one active profile: the one the engine is using, or while it isn't running the one it starts
/// with. The session follows the engine: when the engine loads another profile (a switch-profile hotkey,
/// or the engine starting later), the session opens it, asking first about unsaved changes to the profile.
/// </remarks>
public sealed class EditingSession : ObservableObject
{
    private readonly IEngineConnection _engine;
    private readonly IPromptService _prompts;
    private readonly List<Func<IEnumerable<PendingEdit>>> _pendingSources = [];

    // The files as last read or written, serialized the way they're written: a working copy that
    // serializes the same has no unsaved changes
    private string _savedProfileJson = "";
    private string _savedAppJson = "";
    // Set after a save failed on problems: from then on every change checks again, so the list shrinks as they're fixed
    private bool _recheckProblems;

    private string _profileName = "";
    private Profile _profile = new();
    private AppSettings _app = new();
    private bool _isProfileDirty;
    private bool _isAppDirty;
    private IReadOnlyList<string> _problems = [];
    private string? _notice;
    private string? _profileLoadError;
    private string? _appLoadError;
    private IReadOnlyList<string> _profileNames = [];
    private bool _isSaving;
    // Set while opening the engine's profile (and asking about unsaved changes first): a change arriving
    // meanwhile is picked up when that's done
    private bool _followingEngine;

    /// <param name="initialProfile">
    /// The profile to edit first; null (as the app does) picks the engine's current profile, then app.json's
    /// last profile, then the first one. From then on the session follows the engine's changes.
    /// </param>
    public EditingSession(SettingsStore store, IEngineConnection engine, IPromptService prompts, string? initialProfile = null)
    {
        Store = store;
        _engine = engine;
        _prompts = prompts;
        LoadAppFile();
        Load(initialProfile ?? ChooseStartProfile());
        _engine.SettingsChanged += OnSettingsChanged;
        _engine.PropertyChanged += OnEnginePropertyChanged;
    }

    public SettingsStore Store { get; }

    /// <summary>The active profile, the one being edited (its file name without .json).</summary>
    public string ProfileName { get => _profileName; private set => SetProperty(ref _profileName, value); }

    /// <summary>The working copy of the profile. Change it in place, then call <see cref="MarkChanged"/>.</summary>
    public Profile Profile { get => _profile; private set => SetProperty(ref _profile, value); }

    /// <summary>The working copy of app.json. Change it in place, then call <see cref="MarkChanged"/>.</summary>
    public AppSettings App { get => _app; private set => SetProperty(ref _app, value); }

    public bool IsProfileDirty { get => _isProfileDirty; private set => SetProperty(ref _isProfileDirty, value); }

    public bool IsAppDirty { get => _isAppDirty; private set => SetProperty(ref _isAppDirty, value); }

    /// <summary>There are unsaved changes to the profile or app.json (including edits pages hold, see <see cref="RegisterPendingEdits"/>).</summary>
    public bool IsDirty => IsProfileDirty || IsAppDirty;

    /// <summary>Why the last save didn't happen. Empty when there's nothing to fix.</summary>
    public IReadOnlyList<string> Problems
    {
        get => _problems;
        private set
        {
            if (SetProperty(ref _problems, value))
                OnPropertyChanged(nameof(HasProblems));
        }
    }

    public bool HasProblems => Problems.Count > 0;

    /// <summary>A note about the last save that isn't a problem with the settings (the engine couldn't apply them, say), or null.</summary>
    public string? Notice { get => _notice; private set => SetProperty(ref _notice, value); }

    /// <summary>Why the profile file couldn't be read, or null. While set, the profile shows defaults and isn't saved over the file.</summary>
    public string? ProfileLoadError { get => _profileLoadError; private set => SetProperty(ref _profileLoadError, value); }

    /// <summary>Why app.json couldn't be read, or null. While set, app.json isn't saved over.</summary>
    public string? AppLoadError { get => _appLoadError; private set => SetProperty(ref _appLoadError, value); }

    /// <summary>The profiles in the settings folder (plus the edited one when it has no file yet), sorted.</summary>
    public IReadOnlyList<string> ProfileNames { get => _profileNames; private set => SetProperty(ref _profileNames, value); }

    /// <summary>
    /// The edited profile is the one the engine is using. Normally true while the engine runs, as the session
    /// follows it; false while it isn't running, and briefly while a switch is under way.
    /// </summary>
    public bool IsEditingCurrentProfile => string.Equals(_engine.CurrentProfile, ProfileName, StringComparison.OrdinalIgnoreCase);

    public bool IsSaving { get => _isSaving; private set => SetProperty(ref _isSaving, value); }

    /// <summary>
    /// The working copy was replaced or changed from outside (another profile opened, discarded, the
    /// engine saved a layout). Pages rebuild their view models from <see cref="Profile"/> and <see cref="App"/>.
    /// </summary>
    public event EventHandler<WorkingCopyReplacedEventArgs>? WorkingCopyReplaced;

    /// <summary>Raised by <see cref="MarkChanged"/>, after <see cref="IsDirty"/> is updated, so other views can follow an edit.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Lets a page report edits it holds outside the working copy (<see cref="PendingEdit"/>). The source is
    /// asked each time the session works out whether there are unsaved changes (<see cref="MarkChanged"/>,
    /// Save, closing, opening another profile), so call <see cref="MarkChanged"/> when its answer changes.
    /// Pending edits make the session dirty and are problems: Save writes nothing while there are any.
    /// After the working copy is replaced (<see cref="WorkingCopyReplaced"/>) the source is asked again, so a
    /// page that drops its pending edits then (another profile opened, Discard) needs to do nothing more.
    /// Dispose the result to stop.
    /// </summary>
    public IDisposable RegisterPendingEdits(Func<IEnumerable<PendingEdit>> source)
    {
        _pendingSources.Add(source);
        UpdateDirty();
        return new Registration(() =>
        {
            _pendingSources.Remove(source);
            UpdateDirty();
        });
    }

    /// <summary>The edits pages hold outside the working copy, now.</summary>
    public IReadOnlyList<PendingEdit> PendingEdits => _pendingSources.SelectMany(source => source()).ToList();

    /// <summary>Call after every change to <see cref="Profile"/> or <see cref="App"/>: works out whether there are unsaved changes.</summary>
    public void MarkChanged()
    {
        UpdateDirty();
        if (_recheckProblems)
        {
            Problems = FindProblems();
            _recheckProblems = Problems.Count > 0;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Checks the working copies and writes the changed files. With problems nothing is written and they're
    /// listed in <see cref="Problems"/>. After writing, tells the engine to reload when it uses the saved profile
    /// or app.json changed. True when everything is saved.
    /// </summary>
    public async Task<bool> SaveAsync()
    {
        Notice = null;
        UpdateDirty();
        if (!IsDirty)
            return true;

        var problems = FindProblems();
        Problems = problems;
        _recheckProblems = problems.Count > 0;
        if (problems.Count > 0)
            return false;

        var savedProfile = false;
        var savedApp = false;
        IsSaving = true;
        try
        {
            if (IsProfileDirty)
            {
                var isNewFile = !Store.ProfileExists(ProfileName);
                Store.SaveProfile(ProfileName, Profile);
                _savedProfileJson = SettingsJson.Serialize(Profile);
                ProfileLoadError = null;
                savedProfile = true;
                if (isNewFile)
                    RefreshProfileNames();
            }
            if (IsAppDirty)
            {
                Store.SaveApp(App);
                AppLog.Follow(SettingsLocation.LogFolder(App));
                _savedAppJson = SettingsJson.Serialize(App);
                AppLoadError = null;
                savedApp = true;
            }
        }
        catch (SettingsException e)
        {
            AppLog.Error("Saving failed.", e);
            Problems = [e.Message];
            return false;
        }
        finally
        {
            UpdateDirty();
            IsSaving = false;
        }

        AppLog.Info($"Saved{(savedProfile ? $" the profile \"{ProfileName}\"" : "")}{(savedProfile && savedApp ? " and" : "")}{(savedApp ? " app.json" : "")}.");
        if (_engine.IsConnected && (savedApp || savedProfile && IsEditingCurrentProfile))
        {
            if (await _engine.ReloadAsync() is { } error)
            {
                AppLog.Warn("The engine did not reload: " + error);
                Notice = "Saved, but the engine could not apply the changes: " + error;
            }
        }
        return true;
    }

    /// <summary>
    /// Makes a change that has to reach the files now instead of waiting for Save (a renamed profile's new
    /// name in switch-profile hotkeys, imported app-wide hotkeys), without saving anything else. Each file is
    /// read again, changed and written, and the same change is made to its working copy, so the user's
    /// unsaved changes are kept there and stay unsaved. Then the engine reloads when it's connected and uses a
    /// file that was written; when it can't, <see cref="Notice"/> says so.
    /// </summary>
    /// <param name="profileChange">The change to the edited profile, or null. It's called twice, for the file and for the working copy, and must make the same change to each.</param>
    /// <param name="appChange">The change to app.json, or null. Called twice as well.</param>
    /// <returns>
    /// True when every change is in the files. False when a file couldn't be read or written: the change is
    /// then only in the working copy, as an unsaved change for Save (or Discard).
    /// </returns>
    public async Task<bool> ApplyAndWriteAsync(Action<Profile>? profileChange = null, Action<AppSettings>? appChange = null)
    {
        var allWritten = true;
        var wroteProfile = false;
        var wroteApp = false;

        if (profileChange is not null)
        {
            Profile? file = null;
            if (ProfileLoadError is null)
            {
                try
                {
                    file = Store.ProfileExists(ProfileName) ? Store.LoadProfile(ProfileName, validate: false) : SettingsJson.DeserializeProfile(_savedProfileJson);
                }
                catch (SettingsException e)
                {
                    AppLog.Warn($"The profile \"{ProfileName}\" can't be read, so a change to it waits for Save: {e.Message}");
                }
            }
            var written = false;
            var copied = false;
            if (file is not null)
            {
                var before = SettingsJson.Serialize(file);
                profileChange(file);
                try
                {
                    if (SettingsJson.Serialize(file) != before)
                    {
                        var isNewFile = !Store.ProfileExists(ProfileName);
                        Store.SaveProfile(ProfileName, file);
                        wroteProfile = true;
                        if (isNewFile)
                            RefreshProfileNames();
                    }
                    // Without unsaved changes the working copy becomes the file, change included
                    copied = TakeProfileFile(file) == WorkingCopyChange.FileChanged;
                    written = true;
                }
                catch (SettingsException e)
                {
                    AppLog.Error($"Writing a change to the profile \"{ProfileName}\" failed.", e);
                }
            }
            if (!copied)
                profileChange(Profile);
            allWritten &= written;
        }

        if (appChange is not null)
        {
            AppSettings? file = null;
            if (AppLoadError is null)
            {
                try
                {
                    file = Store.LoadApp(validate: false);
                }
                catch (SettingsException e)
                {
                    AppLog.Warn("app.json can't be read, so a change to it waits for Save: " + e.Message);
                }
            }
            var written = false;
            var copied = false;
            if (file is not null)
            {
                var before = SettingsJson.Serialize(file);
                appChange(file);
                try
                {
                    if (SettingsJson.Serialize(file) != before)
                    {
                        Store.SaveApp(file);
                        AppLog.Follow(SettingsLocation.LogFolder(file));
                        wroteApp = true;
                    }
                    // Without unsaved changes the working copy becomes the file, change included
                    copied = TakeAppFile(file) == WorkingCopyChange.FileChanged;
                    written = true;
                }
                catch (SettingsException e)
                {
                    AppLog.Error("Writing a change to app.json failed.", e);
                }
            }
            if (!copied)
                appChange(App);
            allWritten &= written;
        }

        if (profileChange is null && appChange is null)
            return true;
        UpdateDirty();
        if (_recheckProblems)
        {
            Problems = FindProblems();
            _recheckProblems = Problems.Count > 0;
        }
        AppLog.Info($"Applied a change{(wroteProfile ? $", written to the profile \"{ProfileName}\"" : "")}{(wroteApp ? ", written to app.json" : "")}{(allWritten ? "" : "; part of it waits for Save")}.");
        RaiseWorkingCopyReplaced(WorkingCopyChange.Applied, profile: profileChange is not null, app: appChange is not null);
        Changed?.Invoke(this, EventArgs.Empty);

        if (_engine.IsConnected && (wroteApp || wroteProfile && IsEditingCurrentProfile))
        {
            if (await _engine.ReloadAsync() is { } error)
            {
                AppLog.Warn("The engine did not reload: " + error);
                Notice = "The change was saved, but the engine could not apply it: " + error;
            }
        }
        return allWritten;
    }

    /// <summary>Throws away the unsaved changes and reads both files again.</summary>
    public void Discard()
    {
        LoadAppFile();
        LoadProfileFile(ProfileName);
        ClearProblems();
        UpdateDirty();
        AppLog.Info("Unsaved changes discarded.");
        RaiseWorkingCopyReplaced(WorkingCopyChange.Discarded, profile: true, app: true);
    }

    /// <summary>
    /// Opens another profile for editing. With unsaved changes to the current one, asks first: Save, Don't
    /// save (the profile's changes are dropped; app-wide changes are kept) or Cancel. False when it stayed.
    /// The Profiles page calls this before telling the engine to switch, so the session already has the
    /// profile when the engine reports it.
    /// </summary>
    public async Task<bool> OpenProfileAsync(string name)
    {
        if (string.Equals(name, ProfileName, StringComparison.Ordinal))
            return true;
        if (IsProfileDirty)
        {
            switch (await _prompts.AskUnsavedChangesAsync($"The profile \"{ProfileName}\" has unsaved changes. Save them before opening \"{name}\"?"))
            {
                case UnsavedChangesChoice.Cancel:
                    return false;
                case UnsavedChangesChoice.Save when !await SaveAsync():
                    return false;
            }
        }
        Load(name);
        return true;
    }

    /// <summary>
    /// Opens a profile without asking, dropping unsaved changes to the current profile (app-wide changes
    /// are kept). For start-up, and for pages that have already dealt with the changes (after deleting the
    /// edited profile, say).
    /// </summary>
    public void Load(string name)
    {
        LoadProfileFile(name);
        ClearProblems();
        UpdateDirty();
        RefreshProfileNames();
        OnPropertyChanged(nameof(IsEditingCurrentProfile));
        RaiseWorkingCopyReplaced(WorkingCopyChange.Loaded, profile: true, app: false);
    }

    /// <summary>Before the window closes: asks about unsaved changes. True when it may close (saved, or the user chose not to save).</summary>
    public async Task<bool> ConfirmCloseAsync()
    {
        UpdateDirty();
        if (!IsDirty)
            return true;
        return await _prompts.AskUnsavedChangesAsync("You have unsaved changes. Save them before closing?") switch
        {
            UnsavedChangesChoice.Save => await SaveAsync(),
            UnsavedChangesChoice.DontSave => true,
            _ => false,
        };
    }

    /// <summary>Reads the list of profiles again, after a page created, renamed or deleted one.</summary>
    public void RefreshProfileNames()
    {
        var names = Store.ListProfiles();
        if (!names.Contains(ProfileName, StringComparer.OrdinalIgnoreCase))
        {
            names.Add(ProfileName);
            names.Sort(StringComparer.OrdinalIgnoreCase);
        }
        if (!names.SequenceEqual(ProfileNames, StringComparer.Ordinal))
            ProfileNames = names;
    }

    /// <summary>After a page renamed a profile's file: keeps editing it under its new name, with any unsaved changes.</summary>
    public void NotifyProfileRenamed(string oldName, string newName)
    {
        if (string.Equals(oldName, ProfileName, StringComparison.OrdinalIgnoreCase))
        {
            ProfileName = newName;
            OnPropertyChanged(nameof(IsEditingCurrentProfile));
        }
        RefreshProfileNames();
    }

    /// <summary>
    /// Copies what the engine owns from the file it just wrote into a working copy with unsaved changes:
    /// the thumbnail layout (the shared thumbnail size, every character's saved thumbnail position and own
    /// size) and window position (adding characters the file has gained), and the toggles the engine saves
    /// (pause previews, restore positions) unless they were changed here.
    /// </summary>
    internal static void MergeEngineChanges(Profile working, Profile saved, Profile file)
    {
        working.Thumbnails.Size = file.Thumbnails.Size;
        foreach (var (name, fromFile) in file.Characters)
        {
            if (working.Character(name) is { } character)
            {
                character.Thumbnail = fromFile.Thumbnail;
                character.ThumbnailSize = fromFile.ThumbnailSize;
                character.Window = fromFile.Window;
            }
            else if (saved.Character(name) is null)
            {
                // New in the file (a first saved position); one removed here stays removed
                working.Characters[name] = new CharacterSettings
                {
                    Thumbnail = fromFile.Thumbnail,
                    ThumbnailSize = fromFile.ThumbnailSize,
                    Window = fromFile.Window,
                };
            }
        }
        if (working.Thumbnails.PauseLivePreviews == saved.Thumbnails.PauseLivePreviews)
            working.Thumbnails.PauseLivePreviews = file.Thumbnails.PauseLivePreviews;
        if (working.Clients.RestorePositions == saved.Clients.RestorePositions)
            working.Clients.RestorePositions = file.Clients.RestorePositions;
        // Set from the Stream Deck only, so the file's is always the current one
        working.Icon = file.Icon;
    }

    private string ChooseStartProfile()
    {
        var profiles = Store.ListProfiles();
        foreach (var wanted in new[] { _engine.CurrentProfile, App.LastProfile })
        {
            if (profiles.Find(p => string.Equals(p, wanted, StringComparison.OrdinalIgnoreCase)) is { } match)
                return match;
        }
        return profiles.Count > 0 ? profiles[0] : SettingsStore.FirstProfileName;
    }

    private List<string> FindProblems()
    {
        var problems = new List<string>();
        if (IsProfileDirty && ProfileLoadError is not null)
            problems.Add($"The profile \"{ProfileName}\" isn't saved, because its file can't be read and would be replaced: {ProfileLoadError}");
        else if (IsProfileDirty)
            problems.AddRange(Profile.Validate());
        if (IsAppDirty && AppLoadError is not null)
            problems.Add("The app-wide settings aren't saved, because app.json can't be read and would be replaced: " + AppLoadError);
        else if (IsAppDirty)
            problems.AddRange(App.Validate().Select(p => "App-wide: " + p));
        // Both files are in effect together: a hotkey in both, whichever changed
        if ((IsProfileDirty || IsAppDirty) && ProfileLoadError is null && AppLoadError is null)
            problems.AddRange(HotkeyTargets.Problems(Profile, App));
        foreach (var pending in PendingEdits)
            problems.Add(pending.IsAppWide ? "App-wide: " + pending.Problem : pending.Problem);
        return problems;
    }

    private void ClearProblems()
    {
        Problems = [];
        Notice = null;
        _recheckProblems = false;
    }

    private void UpdateDirty()
    {
        var wasDirty = IsDirty;
        var pending = PendingEdits;
        IsProfileDirty = HasUnsavedProfileChanges || pending.Any(p => !p.IsAppWide);
        IsAppDirty = HasUnsavedAppChanges || pending.Any(p => p.IsAppWide);
        if (wasDirty != IsDirty)
            OnPropertyChanged(nameof(IsDirty));
    }

    // The working copies differ from the files as last read or written (not counting pending edits)
    private bool HasUnsavedProfileChanges => SettingsJson.Serialize(Profile) != _savedProfileJson;

    private bool HasUnsavedAppChanges => SettingsJson.Serialize(App) != _savedAppJson;

    private void RaiseWorkingCopyReplaced(WorkingCopyChange reason, bool profile, bool app)
    {
        WorkingCopyReplaced?.Invoke(this, new WorkingCopyReplacedEventArgs(reason, profile, app));
        // Pages may have dropped edits they held outside the working copy
        UpdateDirty();
    }

    private void LoadProfileFile(string name)
    {
        Profile profile;
        try
        {
            profile = Store.ProfileExists(name) ? Store.LoadProfile(name, validate: false) : new Profile();
            ProfileLoadError = null;
            foreach (var note in profile.DroppedOnLoad)
                AppLog.Info($"The profile \"{name}\": {note}");
        }
        catch (SettingsException e)
        {
            AppLog.Warn($"The profile \"{name}\" can't be read: {e.Message}");
            profile = new Profile();
            ProfileLoadError = e.Message;
        }
        _savedProfileJson = SettingsJson.Serialize(profile);
        ProfileName = name;
        Profile = profile;
    }

    private void LoadAppFile()
    {
        AppSettings app;
        try
        {
            app = Store.LoadApp(validate: false);
            AppLoadError = null;
            foreach (var note in app.DroppedOnLoad)
                AppLog.Info("app.json: " + note);
        }
        catch (SettingsException e)
        {
            AppLog.Warn("app.json can't be read: " + e.Message);
            app = new AppSettings();
            AppLoadError = e.Message;
        }
        _savedAppJson = SettingsJson.Serialize(app);
        App = app;
    }

    private void OnSettingsChanged(object? sender, string? profile)
    {
        if (IsSaving)
            return;
        if (profile is null)
            OnAppFileChanged();
        else if (string.Equals(profile, ProfileName, StringComparison.OrdinalIgnoreCase))
            OnProfileFileChanged();
    }

    private void OnProfileFileChanged()
    {
        Profile file;
        try
        {
            file = Store.LoadProfile(ProfileName, validate: false);
        }
        catch (SettingsException e)
        {
            AppLog.Warn("The engine changed the profile, but it can't be read: " + e.Message);
            return;
        }
        var reason = TakeProfileFile(file);
        AppLog.Info($"The engine changed the profile \"{ProfileName}\" ({reason}).");
        RaiseWorkingCopyReplaced(reason, profile: true, app: false);
    }

    private void OnAppFileChanged()
    {
        AppSettings file;
        try
        {
            file = Store.LoadApp(validate: false);
        }
        catch (SettingsException e)
        {
            AppLog.Warn("The engine changed app.json, but it can't be read: " + e.Message);
            return;
        }
        var reason = TakeAppFile(file);
        RaiseWorkingCopyReplaced(reason, profile: false, app: true);
    }

    /// <summary>
    /// The profile file was written outside the working copy (by the engine, or by <see cref="ApplyAndWriteAsync"/>):
    /// without unsaved changes the working copy becomes the file; with them, what the engine owns is copied
    /// over and everything else kept. The file is the saved state from now on.
    /// </summary>
    private WorkingCopyChange TakeProfileFile(Profile file)
    {
        var reason = WorkingCopyChange.FileChanged;
        if (!HasUnsavedProfileChanges)
        {
            Profile = SettingsJson.Clone(file);
        }
        else
        {
            MergeEngineChanges(Profile, SettingsJson.DeserializeProfile(_savedProfileJson), file);
            reason = WorkingCopyChange.Merged;
        }
        _savedProfileJson = SettingsJson.Serialize(file);
        ProfileLoadError = null;
        UpdateDirty();
        return reason;
    }

    /// <summary>As <see cref="TakeProfileFile"/>, for app.json: the engine only writes the last profile, which is taken unless it was changed here.</summary>
    private WorkingCopyChange TakeAppFile(AppSettings file)
    {
        var reason = WorkingCopyChange.FileChanged;
        if (!HasUnsavedAppChanges)
        {
            App = SettingsJson.Clone(file);
        }
        else
        {
            var saved = SettingsJson.DeserializeApp(_savedAppJson);
            if (string.Equals(App.LastProfile, saved.LastProfile, StringComparison.Ordinal))
                App.LastProfile = file.LastProfile;
            reason = WorkingCopyChange.Merged;
        }
        _savedAppJson = SettingsJson.Serialize(file);
        AppLoadError = null;
        UpdateDirty();
        return reason;
    }

    private void OnEnginePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IEngineConnection.CurrentProfile) or nameof(IEngineConnection.IsConnected))
        {
            OnPropertyChanged(nameof(IsEditingCurrentProfile));
            _ = FollowEngineAsync();
        }
        if (e.PropertyName is nameof(IEngineConnection.Profiles))
            RefreshProfileNames();
    }

    /// <summary>The engine's profile, when it runs and it isn't the edited one; otherwise null.</summary>
    private string? EngineProfileToFollow =>
        _engine.IsConnected && _engine.CurrentProfile is { Length: > 0 } current && !string.Equals(current, ProfileName, StringComparison.OrdinalIgnoreCase)
            ? current
            : null;

    /// <summary>
    /// The engine loaded another profile (or connected using one): opens it. Without unsaved changes to the
    /// profile at once; with them, asks whether to save them first. App-wide changes are kept either way.
    /// </summary>
    private async Task FollowEngineAsync()
    {
        if (_followingEngine || EngineProfileToFollow is null)
            return;
        _followingEngine = true;
        try
        {
            // Again until the session has the engine's profile: it may have changed while the question was open
            while (EngineProfileToFollow is { } wanted)
            {
                var old = ProfileName;
                UpdateDirty();
                if (IsProfileDirty)
                {
                    var save = await _prompts.ConfirmAsync("Profile changed",
                        $"The engine loaded \"{wanted}\". Save your changes to \"{old}\" first?", "Save", cancelText: "Don't save");
                    if (save && !await SaveAsync())
                        AppLog.Warn($"The changes to \"{old}\" couldn't be saved, so they're lost: {string.Join(" ", Problems)}");
                    else if (!save)
                        AppLog.Info($"The unsaved changes to \"{old}\" were dropped.");
                    // What the engine uses now; the last one it reported when it stopped meanwhile
                    wanted = EngineProfileToFollow ?? (_engine.IsConnected ? null : wanted);
                    if (wanted is null)
                        break;
                }
                AppLog.Info($"The engine loaded \"{wanted}\": opening it.");
                Load(SpellingOf(wanted));
            }
        }
        catch (Exception e)
        {
            AppLog.Error("Opening the engine's profile failed.", e);
        }
        finally
        {
            _followingEngine = false;
        }
    }

    /// <summary>The name as its file is spelled, when there is one (the engine may report another case).</summary>
    private string SpellingOf(string name) =>
        Store.ListProfiles().Find(p => string.Equals(p, name, StringComparison.OrdinalIgnoreCase)) ?? name;

    private sealed class Registration(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;

        public void Dispose()
        {
            _dispose?.Invoke();
            _dispose = null;
        }
    }
}
