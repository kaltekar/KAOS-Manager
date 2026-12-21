using Kaos.Engine.Tray;

namespace Kaos.Engine.Host;

// The tray menu, the old app's adapted: built fresh each time it opens, so the checks and the profile list are current
internal sealed partial class EngineHost
{
    private IReadOnlyList<TrayMenuItem> BuildTrayMenu()
    {
        var profiles = _store.ListProfiles()
            .Select(name => new TrayMenuItem(name, () => Report(SwitchProfile(name)),
                Checked: string.Equals(name, _profileName, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        return
        [
            new TrayMenuItem("Profiles", Children: profiles),
            new TrayMenuItem("Open settings", () => Report(OpenSettings()), IsDefault: true),
            TrayMenuItem.Separator,
            new TrayMenuItem("Suspend hotkeys", () => Report(ToggleSuspend()), Checked: _suspended),
            new TrayMenuItem("Pause live previews", () => Report(TogglePausePreviews()), Checked: _profile.Thumbnails.PauseLivePreviews),
            TrayMenuItem.Separator,
            new TrayMenuItem("Restore client positions", () => Report(ToggleRestorePositions()), Checked: _profile.Clients.RestorePositions),
            new TrayMenuItem("Save client positions", () => Report(SaveClientLayout())),
            new TrayMenuItem("Save thumbnail positions", () => Report(SaveThumbnailLayout())),
            TrayMenuItem.Separator,
            // As the old app's Reload (a restart) did, clients go back to their saved positions when the profile restores them
            new TrayMenuItem("Reload settings", () => Report(Reload(restoreClients: true))),
            new TrayMenuItem("Close all EVE clients", () => Report(CloseAllClients())),
            TrayMenuItem.Separator,
            new TrayMenuItem("Exit", Exit),
        ];
    }
}
