using Kaos.Core.Import;
using Kaos.Core.Protocol;
using Kaos.Core.Settings;
using Kaos.Engine.Clients;
using Kaos.Engine.Pipe;
using Kaos.Engine.Thumbnails;
using Kaos.Engine.Tray;
using Kaos.Engine.Windows;

namespace Kaos.Engine.Host;

/// <summary>
/// The engine itself: ties the client tracker, the thumbnails, the hotkeys, the tray icon and the pipe
/// server to the settings. Everything here runs on the main thread (pipe requests are passed over with
/// <see cref="MainWindow.Invoke{T}"/>, hotkeys arrive as messages from the hook thread), so none of its
/// state needs locking.
/// </summary>
/// <remarks>
/// Split over several files: this one holds the settings and start-up, the others the thumbnails and
/// focus (<c>EngineHost.Thumbnails.cs</c>), the actions and layouts (<c>EngineHost.Actions.cs</c>), the
/// hotkeys (<c>EngineHost.Hotkeys.cs</c>), the pipe requests (<c>EngineHost.Pipe.cs</c>) and the tray
/// menu (<c>EngineHost.Tray.cs</c>).
/// </remarks>
internal sealed partial class EngineHost : IDisposable
{
    private readonly MainWindow _main;
    private readonly SettingsStore _store;
    private readonly ClientTracker _tracker;
    private readonly ThumbnailInteraction _interaction;
    private readonly PipeServer _pipe;
    // Passed to the settings app as --settings-root: set for a test copy, so the settings app opens the same
    // files and talks to the same (test) pipe
    private readonly string? _settingsRootForApp;
    private TrayIcon? _tray;
    // The note near the cursor (suspend feedback), made the first time it's needed
    private NoteWindow? _note;
    private bool _disposed;

    private AppSettings _app = new();
    // app.json couldn't be read: the engine runs with defaults and must not overwrite the file
    private bool _appBroken;

    private string _profileName = SettingsStore.FirstProfileName;
    private Profile _profile = new();
    // Why the profile file couldn't be read, or null. While set, the profile runs with default settings
    // and its file is never written: the user is editing it by hand and would lose the edits.
    private string? _profileProblem;

    // Session state, not saved
    private bool _suspended;
    // The size the thumbnails without their own share: the profile's, until a mouse resize changes it
    // (saved with the thumbnail layout)
    private PixelSize _sharedSize;
    private bool? _minimizeInactiveOverride;

    public EngineHost(MainWindow main, Options options, string pipeName)
    {
        _main = main;
        _store = options.SettingsRoot is { } root ? new SettingsStore(root) : new SettingsStore();
        Log.Info($"Settings folder: {_store.Root}");
        _settingsRootForApp = options.IsTestInstance ? _store.Root : null;

        // The first start after 1.x brings its profiles over (only a normal copy, or a test copy told where they are)
        var ahkFolder = options.ImportFrom ?? (options.IsTestInstance ? null : AhkImporter.DefaultFolder);
        if (ahkFolder is not null)
        {
            try
            {
                foreach (var line in FirstRunImport.Run(_store, ahkFolder) ?? [])
                    Log.Info(line);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SettingsException)
            {
                Log.Error($"Importing the older profiles failed: {e.Message}");
            }
        }

        // Without a profile folder nothing can be loaded or saved: that one is fatal, and the caller reports it
        _store.EnsureProfile();
        _app = ReadApp();
        var name = PickProfile(_app.LastProfile);
        var (profile, problem) = ReadProfile(name);
        _profileName = name;
        _profile = profile;
        _profileProblem = problem;
        _sharedSize = profile.Thumbnails.Size;
        Log.Info($"Profile \"{name}\" loaded{(problem is null ? "" : " with default settings (the file has problems)")}.");

        _tracker = new ClientTracker(main, options.ClientExe);
        _interaction = new ThumbnailInteraction(() => _viewList, () => _profile.Thumbnails, () => _sharedSize, size => _sharedSize = size);
        _pipe = new PipeServer(pipeName, UserMessage.Version, HandleRequestAsync);
        BuildHotkeyTable();
    }

    private bool MinimizeInactive => _minimizeInactiveOverride ?? _profile.Clients.MinimizeInactive;

    /// <summary>
    /// Starts listening on the pipe, adds the tray icon and starts tracking clients (which creates their
    /// thumbnails). Throws when the pipe can't be created; the caller reports that and exits.
    /// </summary>
    public void Start()
    {
        try
        {
            _pipe.Start();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(
                "The engine's control pipe is already in use by another program, so this copy can't start.\n\n" + e.Message, e);
        }

        _tray = new TrayIcon(_main, Tooltip(), BuildTrayMenu)
        {
            DefaultAction = () => Report(OpenSettings()),
            MenuClosed = UpdateFocus,
        };

        _tracker.Added += OnClientAdded;
        _tracker.Removed += OnClientRemoved;
        _tracker.Renamed += OnClientRenamed;
        _tracker.ForegroundChanged += _ => UpdateFocus();
        _tracker.MinimizedChanged += (_, _) => UpdateFocus();
        _interaction.LayoutChanged += () => Broadcast(new LayoutChangedEvent { Target = LayoutTarget.Thumbnails });
        _tracker.Start();
        UpdateFocus();
        StartHotkeys();
        Log.Info($"Engine started with {_tracker.Clients.Count} client(s).");
    }

    // ## Settings

    /// <summary>app.json, or the defaults when it can't be read (the user is told, and the file is left alone).</summary>
    /// <summary>Moves the log to the folder app.json names now, when it changed (the settings app saved a new one).</summary>
    private void FollowLogFolder()
    {
        var folder = SettingsLocation.LogFolder(_app);
        if (Log.Directory.Length == 0 || SettingsLocation.SameFolder(folder, Log.Directory))
            return;
        var old = Log.Directory;
        Log.Info($"The log continues in {folder}.");
        if (Log.Init(folder) is { } problem)
            Log.Warn(problem);
        Log.Info($"Log continued from {old}.");
    }

    private AppSettings ReadApp()
    {
        try
        {
            var app = _store.LoadApp();
            _appBroken = false;
            foreach (var note in app.DroppedOnLoad)
                Log.Info("app.json: " + note);
            return app;
        }
        catch (SettingsException e)
        {
            _appBroken = true;
            Log.Error("app.json can't be read; using the defaults and leaving the file alone.", e);
            UserMessage.ShowInBackground(e.Message + "\n\nThe app-wide settings use their defaults until the file is fixed, and the file is not changed.");
            return new AppSettings();
        }
    }

    /// <summary>
    /// The profile to load for a requested name: that profile when it exists (with its file name's spelling),
    /// otherwise the first profile alphabetically, otherwise Default.
    /// </summary>
    private string PickProfile(string? requested)
    {
        var profiles = _store.ListProfiles();
        if (!string.IsNullOrEmpty(requested))
        {
            var match = profiles.Find(p => string.Equals(p, requested, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                return match;
            Log.Warn($"The profile \"{requested}\" doesn't exist; loading another one.");
        }
        return profiles.Count > 0 ? profiles[0] : SettingsStore.FirstProfileName;
    }

    /// <summary>
    /// Reads a profile. One that can't be read gives the defaults and the reason, and the user is told: the
    /// engine keeps running so the file can be fixed and reloaded.
    /// </summary>
    private (Profile Profile, string? Problem) ReadProfile(string name)
    {
        try
        {
            var profile = _store.LoadProfile(name);
            foreach (var note in profile.DroppedOnLoad)
                Log.Info($"The profile \"{name}\": {note}");
            return (profile, null);
        }
        catch (SettingsException e)
        {
            Log.Error($"The profile \"{name}\" can't be loaded; running it with default settings and leaving its file alone.", e);
            UserMessage.ShowInBackground(e.Message +
                "\n\nThe profile runs with default settings until the file is fixed, and the engine won't save anything into it. Fix the file, then choose Reload settings.");
            return (new Profile(), e.Message);
        }
    }

    /// <summary>
    /// Changes the loaded profile and writes the change to its file. The file is read again first and only
    /// this change is applied to it, so hand edits made since the profile was loaded aren't overwritten
    /// with what the engine has in memory.
    /// </summary>
    /// <param name="what">What is being saved, for messages: "Thumbnail positions".</param>
    /// <param name="mustSave">
    /// True for saves that are the whole point (layouts): with a broken profile nothing changes and the
    /// reason is returned. False for toggles: they change in memory even when the file can't be written.
    /// </param>
    /// <returns>Null when done, otherwise a message for the user.</returns>
    private string? ChangeProfile(string what, Action<Profile> change, bool mustSave)
    {
        if (_profileProblem is not null)
        {
            var reason = $"{what} can't be saved: the profile \"{_profileName}\" couldn't be read, so it runs with default settings and the engine won't write over its file.\n\n{_profileProblem}";
            if (mustSave)
                return reason;
            change(_profile);
            Log.Info($"{what} changed for this session only: the profile \"{_profileName}\" is not saved while its file has problems.");
            return null;
        }

        try
        {
            var onDisk = _store.LoadProfile(_profileName);
            change(onDisk);
            _store.SaveProfile(_profileName, onDisk);
        }
        catch (SettingsException e)
        {
            Log.Error($"{what} not saved to the profile \"{_profileName}\".", e);
            if (!mustSave)
                change(_profile);
            return $"{what} could not be saved:\n\n{e.Message}";
        }
        change(_profile);
        Log.Info($"{what} saved to the profile \"{_profileName}\".");
        Broadcast(new SettingsChangedEvent { Profile = _profileName });
        return null;
    }

    /// <summary>Remembers the profile in app.json for the next start. Skipped while app.json can't be read.</summary>
    private void RememberProfile(string name)
    {
        if (_appBroken || string.Equals(_app.LastProfile, name, StringComparison.Ordinal))
            return;
        try
        {
            // Read again so hand edits to app.json survive
            var app = _store.LoadApp();
            app.LastProfile = name;
            _store.SaveApp(app);
            _app = app;
            Broadcast(new SettingsChangedEvent { Profile = null });
        }
        catch (SettingsException e)
        {
            Log.Error("Saving the last profile to app.json failed.", e);
        }
    }

    /// <summary>
    /// Puts a profile in place: every thumbnail is made again from its settings.
    /// </summary>
    /// <param name="restoreClients">Move clients to the profile's saved positions (when it restores positions), as after a profile switch.</param>
    private void ApplyProfile(string name, Profile profile, string? problem, bool restoreClients)
    {
        var changed = !string.Equals(name, _profileName, StringComparison.Ordinal);
        DisposeAllViews();
        _main.StopTimer(_minimizeTimer);
        _minimizeTimer = 0;
        _main.StopTimer(_hideTimer);
        _hideTimer = 0;

        _profileName = name;
        _profile = profile;
        _profileProblem = problem;
        // A new shared size (the settings app saved one) resizes every thumbnail without its own at once
        _sharedSize = profile.Thumbnails.Size;
        // The minimize toggle is a quick override of the profile it was used in; another profile has its own choice
        if (changed)
            _minimizeInactiveOverride = null;
        // Keep the last client used when another program is in front (switching profiles from the tray, say)
        var foreground = _tracker.ForegroundClient?.Hwnd ?? 0;
        if (foreground != 0 || _tracker.Find(_activeClient) is null)
            _activeClient = foreground;
        _eveInFront = foreground != 0;

        foreach (var client in _tracker.Clients)
        {
            if (restoreClients)
                RestoreClientPosition(client);
            CreateView(client);
        }
        BuildHotkeyTable();
        _tray?.SetTooltip(Tooltip());
        Log.Info($"Profile \"{name}\" in use{(problem is null ? "" : " with default settings (the file has problems)")}, {_views.Count} thumbnail(s).");
        if (changed)
            Broadcast(new ProfileChangedEvent { Profile = name });
        UpdateFocus();
    }

    /// <summary>Switches to another profile without restarting. Returns a message when it couldn't, or loaded with defaults.</summary>
    /// <param name="restoreClients">Move clients to the profile's saved positions (when it restores positions). False when the settings app renamed the profile in use: the windows stay put.</param>
    private string? SwitchProfile(string requested, bool restoreClients = true)
    {
        var name = _store.ListProfiles().Find(p => string.Equals(p, requested, StringComparison.OrdinalIgnoreCase));
        if (name is null)
            return $"There is no profile called \"{requested}\".";
        var (profile, problem) = ReadProfile(name);
        ApplyProfile(name, profile, problem, restoreClients);
        RememberProfile(name);
        return problem is null ? null : $"The profile \"{name}\" is loaded with default settings, because its file has problems:\n\n{problem}";
    }

    /// <summary>Reads app.json and the current profile again and applies them, as after the settings app saves.</summary>
    /// <param name="restoreClients">
    /// Move clients to their saved positions (when the profile restores positions), as the old app's Reload
    /// did by restarting: the tray's Reload settings. False for the settings app's reload after a save,
    /// because a settings change shouldn't throw windows around.
    /// </param>
    private string? Reload(bool restoreClients = false)
    {
        _app = ReadApp();
        FollowLogFolder();
        var name = PickProfile(_profileName);
        var (profile, problem) = ReadProfile(name);
        ApplyProfile(name, profile, problem, restoreClients);
        return problem is null ? null : $"The profile \"{name}\" has problems and runs with default settings:\n\n{problem}";
    }

    private string Tooltip() => EngineLogic.TrayTooltip(UserMessage.Caption, _profileName, _profileProblem is not null, _suspended);

    private void Broadcast(PipeEvent e) => _pipe.Broadcast(e);

    /// <summary>Shows a short note near the cursor that never takes the focus. A failure is only logged: it's feedback, nothing depends on it.</summary>
    private void ShowNote(string text, int milliseconds)
    {
        try
        {
            _note ??= new NoteWindow();
            _note.Show(text, milliseconds);
        }
        catch (InvalidOperationException e)
        {
            Log.Warn($"The note \"{text}\" could not be shown: {e.Message}");
        }
    }

    /// <summary>Shows a message from an action started in the tray, if it has one.</summary>
    private static void Report(string? message)
    {
        if (message is not null)
            UserMessage.ShowInBackground(message);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        // The pipe first, so no request arrives while the rest is taken down
        _pipe.Dispose();
        StopHotkeys();
        _tracker.Dispose();
        _main.StopTimer(_minimizeTimer);
        _main.StopTimer(_hideTimer);
        DisposeAllViews();
        _note?.Dispose();
        _tray?.Dispose();
        Log.Info("Engine stopped.");
    }
}
