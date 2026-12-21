using Kaos.Core.Hotkeys;
using Kaos.Core.Protocol;
using Kaos.Core.Settings;
using Kaos.Engine.Clients;
using Kaos.Engine.Thumbnails;
using static Kaos.Engine.Native.Win32;

namespace Kaos.Engine.Host;

// The binding actions, the tray commands and the layout saves. Each returns null when it worked, or a
// message for the user: the tray shows it, the pipe sends it back as an error.
internal sealed partial class EngineHost
{
    /// <summary>Runs a binding action, for a hotkey or a runAction request.</summary>
    private string? RunAction(BindingAction action) => action switch
    {
        ActivateCharacterAction a => ActivateCharacter(a.Character),
        CycleGroupAction c => CycleGroup(c.Group, c.Direction),
        SwitchProfileAction s => SwitchProfile(s.Profile),
        ToggleSuspendAction => ToggleSuspend(),
        TogglePausePreviewsAction => TogglePausePreviews(),
        ToggleMinimizeInactiveAction => ToggleMinimizeInactive(),
        MinimizeAllAction => MinimizeAll(),
        _ => $"The action {action.GetType().Name} is not known to this engine.",
    };

    private string? ActivateCharacter(string character)
    {
        if (_tracker.FindByCharacter(character) is not { } client)
            return $"{character} is not logged in.";
        ActivateClient(client);
        return null;
    }

    private string? CycleGroup(string groupName, CycleDirection direction)
    {
        if (_profile.Group(groupName) is not { } group)
            return $"The profile \"{_profileName}\" has no group called \"{groupName}\".";
        var target = EngineLogic.CycleTarget(group.Characters, _tracker.ForegroundClient?.Character, direction,
            name => _tracker.FindByCharacter(name) is not null);
        // Nobody of the group logged in: nothing happens, as with the old hotkeys
        if (target is not null && _tracker.FindByCharacter(target) is { } client)
            ActivateClient(client);
        return null;
    }

    // How long the "Hotkeys disabled" / "Hotkeys enabled" note stays near the cursor, as in the old app
    private const int SuspendNoteMs = 1500;

    /// <summary>
    /// Turns hotkeys off and on. While they're off only toggleSuspend bindings work, so a hotkey can turn
    /// them on again. The tray icon and tooltip show it, and a short note near the cursor says which.
    /// </summary>
    private string? ToggleSuspend()
    {
        _suspended = !_suspended;
        _matcher.Suspended = _suspended;
        _tray?.SetSuspended(_suspended);
        _tray?.SetTooltip(Tooltip());
        ShowNote(EngineLogic.SuspendNote(_suspended), SuspendNoteMs);
        Log.Info(_suspended ? "Hotkeys suspended." : "Hotkeys resumed.");
        Broadcast(new SuspendedChangedEvent { Suspended = _suspended });
        return null;
    }

    private string? TogglePausePreviews()
    {
        var paused = !_profile.Thumbnails.PauseLivePreviews;
        var message = ChangeProfile("Pause live previews", p => p.Thumbnails.PauseLivePreviews = paused, mustSave: false);
        SetPreviewsPaused(_profile.Thumbnails.PauseLivePreviews);
        return message;
    }

    private string? ToggleMinimizeInactive()
    {
        _minimizeInactiveOverride = !MinimizeInactive;
        Log.Info($"Minimize inactive clients {(MinimizeInactive ? "on" : "off")} for this session.");
        return null;
    }

    private string? ToggleRestorePositions()
    {
        var restore = !_profile.Clients.RestorePositions;
        return ChangeProfile("Restore client positions", p => p.Clients.RestorePositions = restore, mustSave: false);
    }

    private string? MinimizeAll()
    {
        foreach (var client in _tracker.Clients)
            ClientActions.Minimize(client.Hwnd);
        return null;
    }

    /// <summary>Asks every client to close, without asking first (as the old app did). EVE may still ask itself.</summary>
    private string? CloseAllClients()
    {
        foreach (var client in _tracker.Clients)
            ClientActions.Close(client.Hwnd);
        return null;
    }

    /// <summary>The settings app's file name, next to the engine's exe.</summary>
    private const string SettingsAppExe = "KAOS-Manager-Settings.exe";

    /// <summary>
    /// Starts the settings app from the engine's own folder; it brings its window to the front when it's
    /// already open. Without the settings app (a development build, say) the settings folder is opened instead.
    /// </summary>
    private string? OpenSettings()
    {
        var app = Path.Combine(AppContext.BaseDirectory, SettingsAppExe);
        if (File.Exists(app))
        {
            var arguments = _settingsRootForApp is { } root ? "--settings-root " + QuoteArgument(root) : null;
            // ShellExecute returns a value above 32 when it worked
            if (ShellExecuteW(0, "open", app, arguments, AppContext.BaseDirectory, SW_SHOWNORMAL) > 32)
            {
                Log.Info($"Started the settings app{(arguments is null ? "" : " with " + arguments)}.");
                return null;
            }
            Log.Error($"The settings app could not be started: {app}. Opening the settings folder instead.");
        }
        else
        {
            Log.Info($"The settings app isn't next to the engine ({app}); opening the settings folder instead.");
        }
        return OpenSettingsFolder();
    }

    /// <summary>
    /// One command-line argument in quotes. Paths can't contain quotes, but a trailing backslash would escape
    /// the closing quote, so it's doubled.
    /// </summary>
    private static string QuoteArgument(string value) => "\"" + (value.EndsWith('\\') ? value + "\\" : value) + "\"";

    private string? OpenSettingsFolder()
    {
        try
        {
            Directory.CreateDirectory(_store.ProfilesDir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"The settings folder can't be created: {e.Message}";
        }
        // ShellExecute returns a value above 32 when it worked
        if (ShellExecuteW(0, "open", _store.ProfilesDir, null, null, SW_SHOWNORMAL) <= 32)
            return $"The settings folder can't be opened: {_store.ProfilesDir}";
        return null;
    }

    // ## Thumbnail layout

    /// <summary>Thumbnails of logged-in characters. Character select thumbnails have no saved place.</summary>
    private IEnumerable<(ThumbnailView View, string Character)> NamedThumbnails()
    {
        foreach (var view in _viewList)
        {
            if (view.Tag is EveClient { AtCharacterSelect: false } client)
                yield return (view, client.Character);
        }
    }

    private bool ThumbnailLayoutChanged() =>
        EngineLogic.ThumbnailLayoutChanged(_profile.Thumbnails, _sharedSize,
            NamedThumbnails().Select(t => (t.View.Rect, t.View.OwnSize, _profile.Character(t.Character))));

    /// <summary>Back to the saved layout: positions, the shared size, and which thumbnails have their own.</summary>
    private string? RevertThumbnailLayout()
    {
        var t = _profile.Thumbnails;
        _sharedSize = t.Size;
        var rects = new List<(ThumbnailView, PixelRect)>(_viewList.Count);
        foreach (var view in _viewList)
        {
            if (view.Tag is not EveClient client)
                continue;
            if (client.AtCharacterSelect)
            {
                // No saved place: it keeps its position and takes the shared size
                view.OwnSize = false;
                rects.Add((view, view.Rect with { W = t.Size.W, H = t.Size.H }));
                continue;
            }
            var own = _profile.Character(client.Character);
            view.OwnSize = own?.ThumbnailSize is not null;
            rects.Add((view, EngineLogic.ThumbnailHome(t, own)));
        }
        ThumbnailView.SetRects(rects);
        Broadcast(new LayoutChangedEvent { Target = LayoutTarget.Thumbnails });
        return null;
    }

    /// <summary>Saves the shared size and each logged-in character's position and own size (or none).</summary>
    private string? SaveThumbnailLayout()
    {
        var shared = _sharedSize;
        var places = NamedThumbnails().Select(t => (t.Character, t.View.Rect, t.View.OwnSize)).ToList();
        var message = ChangeProfile("Thumbnail positions", p =>
        {
            p.Thumbnails.Size = shared;
            foreach (var (character, rect, ownSize) in places)
            {
                var entry = CharacterEntry(p, character);
                entry.Thumbnail = new PixelPoint(rect.X, rect.Y);
                entry.ThumbnailSize = ownSize ? new PixelSize(rect.W, rect.H) : null;
            }
        }, mustSave: true);
        if (message is null)
            Broadcast(new LayoutChangedEvent { Target = LayoutTarget.Thumbnails });
        return message;
    }

    // ## Client layout

    /// <summary>A logged-in client is away from its saved position, or has none yet (saving would record it).</summary>
    private bool ClientLayoutChanged()
    {
        foreach (var client in _tracker.Clients)
        {
            if (client.AtCharacterSelect)
                continue;
            if (_profile.Character(client.Character)?.Window is not { } saved || ClientActions.DiffersFrom(client.Hwnd, saved))
                return true;
        }
        return false;
    }

    /// <summary>Puts clients back at their saved positions; minimized clients stay minimized.</summary>
    private string? RevertClientLayout()
    {
        foreach (var client in _tracker.Clients)
        {
            if (!client.AtCharacterSelect && !IsIconic(client.Hwnd) && _profile.Character(client.Character)?.Window is { } saved)
                ClientActions.RestorePlacement(client.Hwnd, saved);
        }
        Broadcast(new LayoutChangedEvent { Target = LayoutTarget.Clients });
        return null;
    }

    private string? SaveClientLayout()
    {
        var placements = new List<(string Character, WindowPlacement Placement)>();
        foreach (var client in _tracker.Clients)
        {
            // A minimized client reports where it will come back, which is what should be saved
            if (!client.AtCharacterSelect && ClientActions.GetPlacement(client.Hwnd) is { } placement)
                placements.Add((client.Character, placement));
        }
        var message = ChangeProfile("Client positions", p =>
        {
            foreach (var (character, placement) in placements)
                CharacterEntry(p, character).Window = placement;
        }, mustSave: true);
        if (message is null)
            Broadcast(new LayoutChangedEvent { Target = LayoutTarget.Clients });
        return message;
    }

    /// <summary>A character's settings in a profile, added when it has none yet.</summary>
    private static CharacterSettings CharacterEntry(Profile profile, string character)
    {
        if (profile.Character(character) is { } existing)
            return existing;
        var added = new CharacterSettings();
        profile.Characters[character] = added;
        return added;
    }
}
