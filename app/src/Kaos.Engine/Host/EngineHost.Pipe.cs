using Kaos.Core.Protocol;
using Kaos.Core.Settings;
using static Kaos.Engine.Native.Win32;

namespace Kaos.Engine.Host;

// Requests from the pipe (settings app, Stream Deck plugin, a second start of the engine)
internal sealed partial class EngineHost
{
    // Long enough for the Ok to a quit request to be written before the pipe server is taken down
    private const int QuitDelayMs = 200;

    /// <summary>Called by the pipe server on a pool thread: the work is done on the main thread, where all state lives.</summary>
    private Task<Response> HandleRequestAsync(Request request) => request is RecordHotkeyRequest record
        // Answered when the recording ends, not when it starts
        ? _main.Invoke(() => StartRecording(record)).Unwrap()
        : _main.Invoke(() => HandleRequest(request));

    private Response HandleRequest(Request request)
    {
        if (_disposed)
            return Error("The engine is shutting down.");
        Log.Info($"Pipe request: {request.GetType().Name}");
        return request switch
        {
            GetStateRequest => new StateResponse { State = State() },
            SwitchProfileRequest s => Result(SwitchProfile(s.Profile, s.RestoreClients ?? true)),
            // The settings app saved: clients stay where they are
            ReloadRequest => Result(Reload(restoreClients: false)),
            LayoutRequest l => Layout(l),
            RunActionRequest r => Result(RunAction(r.Action)),
            OpenSettingsRequest => Result(OpenSettings()),
            SetProfileIconRequest i => Result(SetProfileIcon(i.Profile, i.Icon)),
            CancelRecordRequest => CancelRecording(),
            QuitRequest quit => Quit(quit),
            _ => Error($"The engine doesn't handle {request.GetType().Name}."),
        };
    }

    // The settings app writes the list's order at once when it's changed, without a reload, so it's read here
    private List<string>? CurrentProfileOrder()
    {
        try
        {
            return _store.LoadApp().ProfileOrder;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SettingsException)
        {
            return _app.ProfileOrder;
        }
    }

    private EngineState State() => new()
    {
        Profile = _profileName,
        Profiles = AppSettings.OrderProfiles(_store.ListProfiles(), CurrentProfileOrder()),
        Groups = _profile.Groups.Select(g => g.Name).ToList(),
        OnlineCharacters = _tracker.Clients
            .Where(c => !c.AtCharacterSelect)
            .Select(c => c.Character)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList(),
        Suspended = _suspended,
        PreviewsPaused = _profile.Thumbnails.PauseLivePreviews,
        MinimizeInactive = MinimizeInactive,
        ProfileIcons = ProfileIcons(),
    };

    // Profile icons by name, each read again only when its file changed (the Stream Deck asks for the state often)
    private readonly Dictionary<string, (DateTime Written, ProfileIcon? Icon)> _iconCache = new(StringComparer.OrdinalIgnoreCase);

    private Dictionary<string, ProfileIcon> ProfileIcons()
    {
        var icons = new Dictionary<string, ProfileIcon>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in _store.ListProfiles())
        {
            DateTime written;
            try
            {
                written = File.GetLastWriteTimeUtc(_store.ProfilePath(name));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            if (!_iconCache.TryGetValue(name, out var cached) || cached.Written != written)
            {
                ProfileIcon? icon = null;
                try
                {
                    icon = _store.LoadProfile(name, validate: false).Icon;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or SettingsException)
                {
                    // A file that can't be read has no icon to show
                }
                cached = (written, icon);
                _iconCache[name] = cached;
            }
            if (cached.Icon is not null)
                icons[name] = cached.Icon;
        }
        return icons;
    }

    /// <summary>Sets or removes a profile's Stream Deck icon; the loaded profile through <see cref="ChangeProfile"/>.</summary>
    private string? SetProfileIcon(string name, ProfileIcon? icon)
    {
        if (string.Equals(name, _profileName, StringComparison.OrdinalIgnoreCase))
            return ChangeProfile("The Stream Deck icon", p => p.Icon = icon, mustSave: true);
        if (!_store.ProfileExists(name))
            return $"There's no profile called \"{name}\".";
        try
        {
            var profile = _store.LoadProfile(name, validate: false);
            profile.Icon = icon;
            _store.SaveProfile(name, profile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SettingsException)
        {
            Log.Error($"The Stream Deck icon not saved to the profile \"{name}\".", e);
            return $"The Stream Deck icon could not be saved:\n\n{e.Message}";
        }
        Log.Info($"The Stream Deck icon saved to the profile \"{name}\".");
        Broadcast(new SettingsChangedEvent { Profile = name });
        return null;
    }

    private Response Layout(LayoutRequest request)
    {
        var thumbnails = request.Target == LayoutTarget.Thumbnails;
        return request.Operation switch
        {
            LayoutOperation.Query => new LayoutResponse { Changed = thumbnails ? ThumbnailLayoutChanged() : ClientLayoutChanged() },
            LayoutOperation.Save => Result(thumbnails ? SaveThumbnailLayout() : SaveClientLayout()),
            LayoutOperation.Revert => Result(thumbnails ? RevertThumbnailLayout() : RevertClientLayout()),
            _ => Error($"Unknown layout operation {request.Operation}."),
        };
    }

    /// <summary>The tray's Exit: open settings windows close too, then the engine quits once they've been told.</summary>
    private void Exit()
    {
        Log.Info("Exit chosen from the tray.");
        Broadcast(new ExitingEvent());
        _main.StartTimer(QuitDelayMs, () => PostQuitMessage(0));
    }

    private Response Quit(QuitRequest request)
    {
        Log.Info("Quit requested over the pipe.");
        if (request.CloseSettings)
            Broadcast(new ExitingEvent());
        _main.StartTimer(QuitDelayMs, () => PostQuitMessage(0));
        return new OkResponse();
    }

    private static Response Result(string? message) => message is null ? new OkResponse() : Error(message);

    private static ErrorResponse Error(string message) => new() { Message = message };
}
