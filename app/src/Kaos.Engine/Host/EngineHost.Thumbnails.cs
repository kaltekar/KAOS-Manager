using Kaos.Core.Protocol;
using Kaos.Core.Settings;
using Kaos.Engine.Clients;
using Kaos.Engine.Thumbnails;
using static Kaos.Engine.Native.Win32;

namespace Kaos.Engine.Host;

// Thumbnails for the clients, the active border, and hiding the thumbnails while EVE isn't in front
internal sealed partial class EngineHost
{
    // How long EVE has to be out of the foreground before the thumbnails hide, so a quick switch through
    // another window (or the taskbar) doesn't make them flicker
    private const int HideDelayMs = 500;

    // One view per client window, except hidden characters, which have none
    private readonly Dictionary<nint, ThumbnailView> _views = [];
    // The same views as a list, for the mouse gestures (move all, snap)
    private readonly List<ThumbnailView> _viewList = [];

    // The client whose thumbnail has the active border, 0 for none
    private nint _activeClient;
    // For "hide when EVE isn't focused": whether the thumbnails are shown because an EVE client is in front
    private bool _eveInFront;
    private nuint _hideTimer;

    // "Minimize inactive clients": the pending timer and the client that was activated
    private nuint _minimizeTimer;
    private nint _minimizeTarget;

    // ## Client events

    private void OnClientAdded(EveClient client)
    {
        if (!client.AtCharacterSelect)
        {
            // Before the thumbnail exists, as the old app did, so it shows the client in its new place
            RestoreClientPosition(client);
            Broadcast(new CharacterOnlineEvent { Character = client.Character });
        }
        CreateView(client);
        // A client that starts minimized sends no minimize event; the live foreground check below covers it
        UpdateFocus();
    }

    private void OnClientRemoved(EveClient client)
    {
        RemoveView(client.Hwnd);
        if (!client.AtCharacterSelect)
            Broadcast(new CharacterOfflineEvent { Character = client.Character });
        if (_activeClient == client.Hwnd)
            _activeClient = 0;
        UpdateFocus();
    }

    /// <summary>Logged in, logged out, or switched character: the thumbnail is made again for the new character.</summary>
    private void OnClientRenamed(EveClient client, string previous)
    {
        if (previous.Length > 0)
            Broadcast(new CharacterOfflineEvent { Character = previous });
        if (!client.AtCharacterSelect)
        {
            RestoreClientPosition(client);
            Broadcast(new CharacterOnlineEvent { Character = client.Character });
        }

        // A character with a saved place goes there; one without keeps the thumbnail where it is (its
        // size is the character's). Back at character select the thumbnail goes to the new-thumbnail place,
        // like the old app.
        PixelPoint? keep = null;
        if (!client.AtCharacterSelect && _profile.Character(client.Character)?.Thumbnail is null && _views.TryGetValue(client.Hwnd, out var old))
            keep = new PixelPoint(old.Rect.X, old.Rect.Y);
        RemoveView(client.Hwnd);
        CreateView(client, keep);
        UpdateFocus();
    }

    // ## Views

    /// <param name="at">Where it goes instead of the character's place.</param>
    private void CreateView(EveClient client, PixelPoint? at = null)
    {
        var own = client.AtCharacterSelect ? null : _profile.Character(client.Character);
        if (own?.Hidden == true)
            return;
        var t = _profile.Thumbnails;
        var place = EngineLogic.ThumbnailPlace(t, own, _sharedSize);
        if (at is { } p)
            place = place with { X = p.X, Y = p.Y };

        ThumbnailView view;
        try
        {
            view = new ThumbnailView(client.Hwnd, place, AppearanceFor(client), previewVisible: !t.PauseLivePreviews)
            {
                Tag = client,
                OwnSize = own?.ThumbnailSize is not null,
            };
        }
        catch (Exception e)
        {
            Log.Error($"No thumbnail for {client}.", e);
            return;
        }
        _interaction.Attach(view);
        view.LeftClicked += OnThumbnailClicked;
        _views[client.Hwnd] = view;
        _viewList.Add(view);
        if (ShouldShow(client))
            view.Show();
    }

    private void RemoveView(nint client)
    {
        if (!_views.Remove(client, out var view))
            return;
        _viewList.Remove(view);
        view.Dispose();
    }

    private void DisposeAllViews()
    {
        // Copied first: disposing a view mid-drag raises LayoutChanged, which must not see a half-emptied list
        var views = _viewList.ToArray();
        _views.Clear();
        _viewList.Clear();
        foreach (var view in views)
            view.Dispose();
    }

    private ThumbnailAppearance AppearanceFor(EveClient client) =>
        EngineLogic.Appearance(_profile.Thumbnails, client.Character, _profile.Character(client.Character), client.Hwnd == _activeClient);

    private void RefreshAppearance(nint client)
    {
        if (client != 0 && _views.TryGetValue(client, out var view) && view.Tag is EveClient c)
            view.SetAppearance(AppearanceFor(c));
    }

    private void OnThumbnailClicked(ThumbnailView view, bool ctrl)
    {
        // The client may have closed a moment ago, before the tracker removed its thumbnail
        if (view.Tag is not EveClient client || _tracker.Find(client.Hwnd) is null)
            return;
        if (ctrl)
            ClientActions.Minimize(client.Hwnd);
        else
            ActivateClient(client);
    }

    // ## Focus

    /// <summary>
    /// Looks at the foreground window and updates the active border and, with "hide when EVE isn't
    /// focused", whether the thumbnails show. Called on every foreground or minimize change, and after the
    /// tray menu (focus inside this process isn't reported by the hooks).
    /// </summary>
    private void UpdateFocus()
    {
        if (_disposed)
            return;
        UpdateHotkeyConditions();
        var foreground = _tracker.ForegroundClient;
        // As in the old app, the border stays on the last client used while another program is in front,
        // so a glance at the thumbnails shows which client you came from
        if (foreground is not null)
            SetActiveClient(foreground.Hwnd);
        // With no client used yet (just started, or the last one closed), the one most recently in front
        // gets it, so the border shows before the first switch
        else if (_activeClient == 0 && _tracker.TopmostClient is { } recent)
            SetActiveClient(recent.Hwnd);

        if (!_profile.Thumbnails.HideWhenEveUnfocused)
            return;
        if (foreground is not null)
        {
            // Show at once when EVE comes to the front
            _main.StopTimer(_hideTimer);
            _hideTimer = 0;
            if (!_eveInFront)
            {
                _eveInFront = true;
                UpdateVisibility();
            }
        }
        else if (_eveInFront && _hideTimer == 0)
        {
            _hideTimer = _main.StartTimer(HideDelayMs, OnHideTimer);
        }
    }

    private void OnHideTimer()
    {
        _hideTimer = 0;
        // Only hide if EVE is still not in front: a quick switch away and back leaves them shown
        if (_tracker.ForegroundClient is not null || !_eveInFront)
            return;
        _eveInFront = false;
        UpdateVisibility();
    }

    private void SetActiveClient(nint client)
    {
        if (client == _activeClient)
            return;
        var previous = _activeClient;
        _activeClient = client;
        Log.Info($"Active client: {(_tracker.Find(client)?.ToString() ?? "none")}");
        RefreshAppearance(previous);
        RefreshAppearance(client);
        // "Hide the active client's thumbnail": the new one hides, the previous one shows again
        if (_profile.Thumbnails.HideActive)
        {
            UpdateVisibility();
            return;
        }
        // The active thumbnail goes above the others, so an overlapping layout shows the one in use
        if (client != 0 && _profile.Thumbnails.AlwaysOnTop && _views.TryGetValue(client, out var view))
            view.BringToTop();
    }

    private bool ShouldShow(EveClient client) =>
        EngineLogic.ShowThumbnail(_profile.Thumbnails, client.AtCharacterSelect, _eveInFront, client.Hwnd == _activeClient);

    private void UpdateVisibility()
    {
        foreach (var view in _viewList)
        {
            if (view.Tag is not EveClient client)
                continue;
            var show = ShouldShow(client);
            if (show && !view.IsShown)
                view.Show();
            else if (!show && view.IsShown)
                view.Hide();
        }
        if (_activeClient != 0 && _profile.Thumbnails.AlwaysOnTop && _views.TryGetValue(_activeClient, out var active) && active.IsShown)
            active.BringToTop();
    }

    private void SetPreviewsPaused(bool paused)
    {
        foreach (var view in _viewList)
            view.SetPreviewVisible(!paused);
    }

    // ## Clients

    /// <summary>Brings a client to the front, then (with "minimize inactive clients") minimizes the others after the delay.</summary>
    private void ActivateClient(EveClient client)
    {
        var hwnd = client.Hwnd;
        // Already in front: nothing to do, and nothing to minimize (as in the old app)
        if (!IsIconic(hwnd) && GetForegroundWindow() == hwnd)
            return;
        var clients = _profile.Clients;
        var maximize = clients.AlwaysMaximize
            || (clients.RestorePositions && _profile.Character(client.Character)?.Window is { Maximized: true });
        ClientActions.Activate(hwnd, maximize);

        if (MinimizeInactive)
        {
            // A second switch before the delay is over starts the wait again, for the newest client
            _main.StopTimer(_minimizeTimer);
            _minimizeTarget = hwnd;
            _minimizeTimer = _main.StartTimer(clients.MinimizeDelayMs, MinimizeInactiveClients);
        }
    }

    private void MinimizeInactiveClients()
    {
        _minimizeTimer = 0;
        var targets = EngineLogic.ClientsToMinimize(
            _tracker.Clients.Select(c => (c.Hwnd, c.Character)),
            _minimizeTarget,
            _tracker.Foreground,
            name => _profile.Character(name)?.NeverMinimize == true);
        foreach (var hwnd in targets)
        {
            if (!IsIconic(hwnd))
                ClientActions.MinimizeInBackground(hwnd);
        }
    }

    /// <summary>Moves a logged-in client to its saved window position, when the profile restores positions.</summary>
    private void RestoreClientPosition(EveClient client)
    {
        var own = client.AtCharacterSelect ? null : _profile.Character(client.Character);
        if (EngineLogic.RestorePlacement(_profile.Clients, client.AtCharacterSelect, own) is { } saved)
            ClientActions.RestorePlacement(client.Hwnd, saved);
    }
}
