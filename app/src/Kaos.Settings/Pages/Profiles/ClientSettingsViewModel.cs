using Kaos.Core.Hotkeys;
using Kaos.Settings.Editing;
using Kaos.Settings.Shell;

namespace Kaos.Settings.Pages.Profiles;

/// <summary>The active profile's client behavior, in the Profiles page's details (was the Clients page).</summary>
public sealed class ClientSettingsViewModel(PageContext context) : PageViewModelBase(context)
{
    public bool MinimizeInactive
    {
        get => Profile.Clients.MinimizeInactive;
        set
        {
            if (SetModel(Profile.Clients.MinimizeInactive, value, v => Profile.Clients.MinimizeInactive = v))
                OnPropertyChanged(nameof(CanSetMinimizeDelay));
        }
    }

    public int MinimizeDelayMs
    {
        get => Profile.Clients.MinimizeDelayMs;
        set => SetModel(Profile.Clients.MinimizeDelayMs, value, v => Profile.Clients.MinimizeDelayMs = v);
    }

    /// <summary>The delay only matters while minimizing is on.</summary>
    public bool CanSetMinimizeDelay => MinimizeInactive;

    public bool AlwaysMaximize
    {
        get => Profile.Clients.AlwaysMaximize;
        set => SetModel(Profile.Clients.AlwaysMaximize, value, v => Profile.Clients.AlwaysMaximize = v);
    }

    /// <summary>Hide the thumbnail of the client in use (it's on screen anyway); stored with the thumbnail settings.</summary>
    public bool HideActiveThumbnail
    {
        get => Profile.Thumbnails.HideActive;
        set => SetModel(Profile.Thumbnails.HideActive, value, v => Profile.Thumbnails.HideActive = v);
    }

    public bool RestorePositions
    {
        get => Profile.Clients.RestorePositions;
        set => SetModel(Profile.Clients.RestorePositions, value, v => Profile.Clients.RestorePositions = v);
    }

    /// <summary>The profile's hotkey that turns minimizing inactive clients on and off for the session.</summary>
    public HotkeySlot ToggleMinimizeHotkey { get; } = new(context.Session, isAppWide: false, () => new ToggleMinimizeInactiveAction());

    /// <summary>The profile's hotkey that minimizes every client.</summary>
    public HotkeySlot MinimizeAllHotkey { get; } = new(context.Session, isAppWide: false, () => new MinimizeAllAction());
}
