<p align="center"><img src="assets/logo-256.png" width="96" alt="EVE-ALT Preview"></p>

# EVE-ALT Preview

**Alt Locator Tool** — a client-window manager and live preview utility for EVE Online players who run multiple clients.

EVE-ALT Preview is an independent community fork of [EVE-X Preview](https://github.com/g0nzo83/EVE-X-Preview), which was inspired by [EVE-O Preview](https://github.com/EveOPlus/eve-o-preview). The name works two ways: "ALT" refers to alternate characters, and it stands for **Alt Locator Tool**, which describes the job of the application: finding, previewing and switching between your EVE client windows.

EVE-ALT Preview runs on Windows. It shows live thumbnails of the running EVE clients and brings a client to the foreground when you click its thumbnail or press its hotkey. Mouse and keyboard hotkeys are supported. Several profiles can be kept to switch quickly between hotkey assignments, thumbnail layouts and color settings.

## Features

* Live thumbnails of running EVE clients.
* Bring an EVE client to the foreground with a hotkey (keyboard or mouse) or by clicking its thumbnail.
* Hotkey groups that cycle forwards and backwards through a list of characters.
* Multiple profiles.
* Configurable thumbnail text (color, size, font, margins), borders, highlight of the active client, opacity and always-on-top.
* Per-character custom colors and per-character thumbnail hiding.
* Thumbnails of different sizes that snap to each other.
* Optional minimizing of inactive clients and always-maximized clients.
* Save and restore EVE client positions and thumbnail positions.
* A settings window in the Windows dark style for all options, organized per profile and app-wide, and a tray menu.

**Not supported**

* Sending keyboard or mouse input to several EVE clients at once (input broadcasting).
* Sending individual keyboard or mouse inputs to a client.
* Showing excerpts (parts) of a client as thumbnails.
* Manipulating EVE clients.

#### EVE-ALT Preview does not interact with the game clients beyond window management. It only changes which window is in the foreground (and can minimize, maximize, move or close client windows) through hotkeys, thumbnails and the tray menu. <br> No features will be added that intentionally break the EULA or Terms of Service of EVE Online.

## How to use

1. Build `EVE-ALT-Preview.exe` (see [Building](#building)) or run from source.
2. Put `EVE-ALT-Preview.exe` in its own folder, for example on the desktop or in Documents. Do not use the Program Files folders, because the tool writes its settings next to itself.
3. Start `EVE-ALT-Preview.exe`. It creates a `profiles` folder next to itself, with one file per profile and `EVE-ALT-Preview.json` for the app-wide settings. Keep the folder next to the exe. To back up all your settings, copy the folder; to share a profile, copy its file. Versions before this kept `EVE-ALT-Preview.json` next to the exe; it's moved into `profiles` on first start. No profile can be named `EVE-ALT-Preview`, because that's the settings file's name.
4. A tray icon appears in the bottom right of the taskbar. Right-click it to reach the menu.
5. Choose "Settings" (or double-click the tray icon) to open the settings window. Create a profile with the + button next to the profile list; the Default profile is a read-only template.
6. Add your characters under Characters and adjust the other sections as you like. Changes are saved as you make them.

`Important note:` <br> `Some settings take effect after the tool restarts. The settings window then shows "Restart to apply changes" with a restart button in its top bar; the restart reopens the settings window where you were. If you close the window instead, the tool restarts by itself.`

When thumbnails or clients are no longer where they were saved (you moved or resized them), the top bar also shows "Thumbnails moved" or "Clients moved", with a button to save the new layout and one to put everything back where it was saved. Thumbnails without a saved position go back to the New thumbnails default. Minimized clients aren't compared or moved.

### Upgrading from EVE-X Preview

If there is an `EVE-X-Preview.json` next to the exe and no EVE-ALT Preview settings file yet, EVE-ALT Preview copies it to `profiles\EVE-ALT-Preview.json` on first start, so your profiles, hotkeys and positions carry over. The original `EVE-X-Preview.json` is left untouched as a backup.

Settings from before profiles had their own files (everything in `EVE-ALT-Preview.json`) are split automatically on first start; the original file is kept as `profiles\EVE-ALT-Preview.json.bak`.

If a profile file can't be read, EVE-ALT Preview says so, skips it and leaves the file unchanged, so it can be repaired or restored from a backup. Settings files are written through a temporary file, so an interrupted save doesn't leave a damaged file behind.

## Run from source

1. Install [AutoHotkey v2](https://www.autohotkey.com/).
2. Clone or download this repository.
3. Run `Main.ahk`.

## Building

The exe is compiled with Ahk2Exe, AutoHotkey's compiler. The `;@Ahk2Exe-*` directives at the top of `Main.ahk` set the product name, exe name and icons, and the version is taken from `APP_VERSION`, so no extra options are needed.

**With `build.cmd`:** double-click `build.cmd` (or run it from a terminal). It produces `EVE-ALT-Preview.exe` next to `Main.ahk`. Pass any argument (for example `build.cmd nopause`) to skip the pause at the end.

`build.cmd` doesn't need AutoHotkey installed. It uses pinned copies of AutoHotkey v2 (2.0.30) and Ahk2Exe (1.1.37.02a2) kept in `.tools\` in the repository, which git ignores. If they're missing, it runs `tools\get-build-tools.ps1` first. That script downloads both from their official GitHub releases (about 3.5 MB), checks each against its pinned SHA-256, and unpacks them. You can also run it yourself:

```
powershell -ExecutionPolicy Bypass -File tools\get-build-tools.ps1
```

Add `-Force` to fetch the tools again. To move to newer versions, change the version, URL and SHA-256 in the script. To build with other copies, set the `AHK2EXE` and `AHK_BASE` environment variables to their `Ahk2Exe.exe` and `AutoHotkey64.exe`.

To run from source without installing AutoHotkey, use the fetched interpreter: `.tools\AutoHotkey\AutoHotkey64.exe Main.ahk`.

**Manually:**

1. Open Ahk2Exe (Start menu → AutoHotkey → Convert .ahk to .exe, or `Compiler\Ahk2Exe.exe` in the AutoHotkey folder).
2. Select `Main.ahk` as the source and an AutoHotkey v2 64-bit base file.
3. Convert. The output is `EVE-ALT-Preview.exe`.

To release a new version, change `APP_VERSION` in `Main.ahk`; the exe's file version follows it.

The icons (`Icon.ico`, `Icon-Suspend.ico`) and `assets/logo-256.png` are generated by `assets/make_icons.py` (requires Python with Pillow and the Windows Bahnschrift font): `python assets/make_icons.py .`

## Will I get banned if I use it?

As far as we understand the EVE Online EULA and Terms of Service, this tool does not break any rules. It uses the same methods as [EVE-O Preview](https://github.com/EveOPlus/eve-o-preview), which offers similar functions and is permitted. Nevertheless, using EVE-ALT Preview or any other third-party tool is at your own risk. <br>
**No liability whatsoever is assumed.**

## Application options

### Mouse gestures and actions

Mouse gestures apply to the thumbnail under the mouse pointer.

| Action | Gesture |
| --- | --- |
| Activate the EVE Online client and bring it to the front | Left-click the thumbnail |
| Minimize the EVE Online client | Hold Ctrl and click the thumbnail |
| Move a thumbnail to a new position | Hold the right mouse button and move the mouse |
| Move all thumbnails | Hold Ctrl and the right mouse button and move the mouse |
| Resize all thumbnails | Hold both the left and right mouse buttons and move the mouse up or down |
| Resize a single thumbnail | Hold Ctrl and both the left and right mouse buttons and move the mouse |

### Tray menu

| Option | Description |
| --- | --- |
| Profiles | Switches to another profile (the tool reloads with that profile) |
| Settings | Opens the settings window (also a double-click on the tray icon) |
| Suspend Hotkeys | Deactivates the hotkeys |
| Pause Live Previews | Toggles on/off. Stops drawing the live view of the clients in the thumbnails; the thumbnails keep their names and borders and can still be clicked to switch clients. The setting is saved per profile |
| Close all EVE Clients | Closes all open EVE windows |
| Restore Client Positions | Toggles on/off. <br> When on, the previously saved client positions are restored automatically |
| Save Client Positions | Saves the current position of all EVE clients so that Restore Client Positions can restore them. <br> Positions are not saved automatically; save again after moving a client |
| Save Thumbnail Positions | Saves the current thumbnail positions. Thumbnail positions are not saved automatically; save again after moving a thumbnail |
| Reload | Restarts the tool, useful if problems occur |
| Exit | Exits the program |

### Settings window

The settings window has a profile bar at the top (switch, create, copy and delete profiles) and these sections. Switching to another profile, or creating, copying or deleting one, loads it right away: EVE-ALT restarts and reopens the settings window on the same section. Sections under "This profile" belong to the selected profile; the suspend hotkey, under "All profiles", is the same in every profile.

To go back (from a character or group to its list, or to the section you were in before), use the back arrow, Esc, Alt+Left or the mouse's back button.

Colors can be typed as six hex digits (`e36a0d`, with or without `#`) or picked by clicking the color swatch, which opens a color picker (color square, hue bar, hex and RGB fields, presets). Hotkeys can be typed (see the hotkey explanation below) or recorded with the record button, which captures the next key with its modifiers, or XButton1, XButton2 or the middle mouse button.

#### Characters (this profile)

| Option | Description |
| --- | --- |
| Per-character colors | When on, each character's own colors below are used instead of the thumbnail defaults |
| Character list | Every character in the profile, plus everyone currently logged in. A green dot marks logged-in characters. Search filters the list; the buttons add a character by name, add everyone who's logged in, open the selected character, or remove it (also from its hotkey groups) |
| Hotkey | Brings this character's client to the front. Each hotkey may be assigned to only one character |
| Active border color | Border of this character's thumbnail while it's the active client |
| Name text color | Color of the character name on its thumbnail |
| Inactive border color | Used for this character when borders on inactive clients are on (Thumbnails section) |
| Never minimize | Keeps this client open when inactive clients are minimized, so its preview stays live |
| Hide thumbnail | Doesn't show a thumbnail for this character |
| Thumbnail position and size | Where this character's thumbnail appears and how big it is (X, Y, width, height). Empty fields use the New thumbnails default. "Save thumbnail positions" overwrites these with where the thumbnails currently are |
| Hotkey groups | Shows which groups the character is in and its position; groups are edited in Hotkey groups |

#### Hotkey groups (this profile)

| Option | Description |
| --- | --- |
| Group list | Creates, opens and deletes hotkey groups. Each group needs a unique name |
| Name | Renames the group |
| Next client <br> Previous client | Hotkeys that cycle forwards and backwards through the group |
| Cycle order | The characters in the group, activated from top to bottom. Add everyone who's logged in, add characters from the profile or by name, move them up or down (with the arrows, or by dragging a row), or remove them. Characters who aren't logged in are skipped |

#### Thumbnails (this profile)

| Option | Description |
| --- | --- |
| Preview | Shows a thumbnail with the current settings |
| Show character name | Shows or hides the character name on the thumbnail |
| Font, size and color | Font, size and color of the character name. Type a font name or pick one of the installed fonts with the font button |
| Name position | Top left, top right, bottom left, bottom right or centered |
| Margins | Distance of the name from the thumbnail's edges (left or right, and top or bottom, depending on the name position) |
| Highlight the active client | Colored frame around the thumbnail of the client in front: color, thickness, on or off |
| Borders on inactive clients | A border around every other thumbnail: color, thickness, on or off. Per-character inactive border colors override the color |
| Opacity | Thumbnail opacity in percent, 0-100 |
| Always on top | Keeps thumbnails above all other windows |
| Hide when EVE isn't focused | Hides the thumbnails while no EVE client is in front |

#### Client behavior (this profile)

| Option | Description |
| --- | --- |
| Minimize inactive clients | Minimizes every inactive client except characters set to never minimize. Minimized clients show a frozen preview |
| Delay before minimizing | Delay in milliseconds (at least 50) before an inactive client is minimized |
| Always maximize clients | Keeps clients maximized. This largely prevents the overview of the EVE client from shifting when the PC is under heavy load |
| Restore client positions | When on, clients move back to their saved positions when they open. The save button saves the current positions; they aren't saved automatically |
| Thumbnail positions | The save button saves the current thumbnail positions; they aren't saved automatically |

#### Hotkeys and scope

| Option | Description |
| --- | --- |
| Hotkeys work | **Everywhere:** a hotkey activates its EVE client whichever window is in front. <br> **Only while an EVE client is in front:** hotkeys work only while an EVE window is in front |

#### Thumbnail layout

| Option | Description |
| --- | --- |
| New thumbnails | Position and size of a thumbnail before you've saved one for it, for example on the character selection screen |
| Minimum size | Thumbnails can't be resized below this |
| Snap thumbnails together | Turns alignment of thumbnails to each other on or off, and sets the distance within which they snap |
| Background color | Shown while a preview is paused or not available yet, for example when the EVE window was minimized before its thumbnail was created |

#### Performance

| Option | Description |
| --- | --- |
| Pause live previews | Same as the tray menu item: thumbnails stay clickable but stop showing the live client view. Saves roughly 0.5% GPU |

#### Suspend hotkey (all profiles)

| Option | Description |
| --- | --- |
| Suspend hotkeys | A hotkey that turns all other hotkeys off and back on, whichever profile is loaded. The tray icon changes while hotkeys are suspended |

#### About

Version, credits and license, and the location of the settings file and profiles folder.

### Hotkeys - explanation

Hotkeys use AutoHotkey syntax. For details see [Hotkey Modifier Symbols](https://www.autohotkey.com/docs/v2/Hotkeys.htm#Symbols) and [List of Keys](https://www.autohotkey.com/docs/v2/KeyList.htm).

| Hotkey | Description |
| --- | --- |
| 1 <br> 2 <br> Tab <br> ~ <br> LButton <br> RButton <br> XButton1 <br> XButton2 <br> Ctrl <br> Shift | Simple hotkeys, given by the character or the key name. Virtual key codes are also supported. <br><br> Using the left or right mouse button as a simple hotkey is not recommended, because the button could then no longer be used normally. <br> These hotkeys trigger only when pressed alone. If another key that is not part of the hotkey is held, the hotkey does not trigger |
| Modifier keys: <br> ^1 = Ctrl & 1 <br> +1 = Shift & 1 <br> #1 = Win & 1 <br> !1 = Alt & 1 | Both forms are valid. A hotkey written with prefix symbols can combine any number of them, for example `+^1` means Shift+Ctrl+1, while the `&` form is limited to two keys (`Shift & Ctrl & 1` is not allowed). The symbols mean modifiers only as prefixes; on their own, `+` is the plus key |
| Special prefix: <br> *1 | The `*` prefix lets the hotkey trigger even while other keys are held, so you don't have to release an additional key first, for example `*1` |

## Project layout

| Path | Contents |
| --- | --- |
| `Main.ahk` | Entry point: application identity and version constants, Ahk2Exe build directives, settings file loading and migration |
| `build.cmd` | Builds `EVE-ALT-Preview.exe` with Ahk2Exe |
| `tools/get-build-tools.ps1` | Fetches the pinned AutoHotkey and Ahk2Exe into `.tools\` for `build.cmd` |
| `src/Main_Class.ahk` | Client window tracking, hotkeys, activation, minimize/maximize, client positions |
| `src/ThumbWindow.ahk` | Thumbnail windows, text overlay, borders, drag/resize/snap |
| `src/TrayMenu.ahk` | Tray menu |
| `src/ui/SettingsWindow.ahk` | Settings window: profile bar, sidebar, page base class (`SettingsPage`, bindings, scrolling) and `SettingsRow` |
| `src/ui/pages/` | One class per settings section; add a section by writing a `SettingsPage` subclass and listing it in `SettingsWindow.Sections` |
| `src/ui/Ui.ahk` | Native UI toolkit: Windows 11 dark colors, painted and custom-drawn controls, dark lists, tooltips, hotkey recording |
| `src/ui/Pickers.ahk` | Dark font and color pickers |
| `src/ui/CharacterStore.ahk` | Joins the per-character settings lists into one record per character and writes them back |
| `src/ui/Icons.ahk` | Tabler icon code points (generated) |
| `src/Propertys.ahk` | Settings properties backed by the in-memory settings |
| `src/SettingsStore.ahk` | Loading and saving: one file per profile in `profiles\`, with the app-wide settings in `profiles\EVE-ALT-Preview.json`, migration from the single-file format |
| `Lib/LiveThumb.ahk` | Windows DWM live thumbnail wrapper |
| `Lib/json.ahk` | JSON parser/serializer |
| `Lib/DefaultJSON.ahk` | Default settings |
| `assets/` | Logo and the icon generator script |
| `assets/icons/` | Tabler Icons font subset, its license, and `make_icon_font.py`, which builds the subset and `src/ui/Icons.ahk` |

Compatibility-sensitive names that must stay stable: the EVE process name `exefile.exe`, the `EVE - <character>` client window titles, and the key names inside the settings JSON.

## Credits and license

* **EVE-ALT Preview** is maintained by Kaltekar.
* **EVE-X Preview**, on which this project is based, was created by [g0nzo83](https://github.com/g0nzo83) (also known as "*John Xer*" in EVE Online).
* **EVE-O Preview** ([EveOPlus/eve-o-preview](https://github.com/EveOPlus/eve-o-preview)) is the original tool whose approach EVE-X Preview follows.
* `Lib/LiveThumb.ahk` by cyruz (WTFPL), converted to AHK v2 by g0nzo83.
* `Lib/json.ahk` by thqby and HotKeyIt, modified by g0nzo83.
* Icons from [Tabler Icons](https://tabler.io/icons) by Paweł Kuna (MIT).

Released under the MIT License; see [LICENSE](LICENSE) and [NOTICE](NOTICE).
