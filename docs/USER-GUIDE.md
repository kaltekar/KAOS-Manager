# KAOS Manager user guide

Reference for gestures, the tray menu, settings, hotkeys and the command line. To install, see the [README](../README.MD).

Contents: [Mouse gestures](#mouse-gestures) · [Tray menu](#tray-menu) · [Settings app](#settings-app) · [Hotkeys](#hotkeys) · [Command line](#command-line)

## Mouse gestures

| Action | On a thumbnail |
| --- | --- |
| Bring the client to the front | Left-click |
| Minimize the client | Ctrl + left-click |
| Move the thumbnail | Right-drag (snaps to other thumbnails) |
| Move all thumbnails | Ctrl + right-drag |
| Resize all thumbnails | Drag with both buttons held (thumbnails with their own size stay) |
| Resize only this thumbnail | Ctrl + drag with both buttons held (it keeps its own size) |
| Keep the shape | Hold Shift while resizing |

## Tray menu

| Action | On the tray icon |
| --- | --- |
| Open the menu | Right-click, or left-click once |
| Open settings | Double-click |

| Item | What it does |
| --- | --- |
| Profiles | Switch profile; the loaded one is checked |
| Open settings | Open the settings app |
| Suspend hotkeys | Turn all hotkeys off or on; the icon changes while off |
| Pause live previews | Freeze the thumbnails' live view (per profile) |
| Restore client positions | Move clients to their saved positions when they open (per profile) |
| Save client positions | Save where the clients are |
| Save thumbnail positions | Save where the thumbnails are, and their sizes |
| Reload settings | Read the settings files again |
| Close all EVE clients | Close every EVE window |
| Exit | Close KAOS Manager |

## Settings app

The top bar shows the active profile, buttons to save or revert the thumbnail and client positions, and Save and Cancel. Save won't write while anything is invalid. When the engine loads another profile, the window follows it, asking first about unsaved changes.

| Page | Contents |
| --- | --- |
| Profiles | The profile list: reorder, add, delete; "..." for Duplicate, Rename, Import, Export. Per profile: load hotkey, where hotkeys work, pause-previews hotkey, and client options (minimize inactive and its delay, toggle and minimize-all hotkeys, restore positions, always maximize, hide the active thumbnail) |
| Thumbnails | Live preview; opacity, background, always on top, hide when EVE isn't focused, pause previews; label; borders; size; where new thumbnails go; snapping |
| Characters | Your characters, with a dot for those logged in. Per character: hotkey, colors, never minimize, disable thumbnail, saved positions and sizes |
| Groups | Hotkey groups. Per group: Next and Previous hotkeys, and the members, cycled top to bottom; logged-out members are skipped |
| App settings | Suspend hotkey (all profiles), settings folder, log folder |
| About | Version, engine status, credits, license |

## Hotkeys

A hotkey is key names joined by `+`: the last is the trigger, the others are held. Case doesn't matter.

| Hotkey | Meaning |
| --- | --- |
| `F21` | F21 |
| `Ctrl + 1` | Hold Ctrl (either side), press 1 |
| `Ctrl + XButton1` | Hold Ctrl, press the back mouse button |
| `Shift + WheelUp` | Hold Shift, wheel up one notch |

### Entering a hotkey

Type it, or press Record and then the combination. Recording stops when you release the first key; the key pressed last is the trigger. Escape or 15 seconds cancels. Recording needs the engine running.

### Key names

| Kind | Names |
| --- | --- |
| Letters and digits | `A` to `Z`, `0` to `9` |
| Function keys | `F1` to `F24` |
| Modifiers, either side | `Ctrl`, `Shift`, `Alt`, `Win` |
| Modifiers, one side | `LeftCtrl`, `RightCtrl`, `LeftShift`, `RightShift`, `LeftAlt`, `RightAlt`, `LeftWin`, `RightWin` |
| Navigation | `Up`, `Down`, `Left`, `Right`, `Home`, `End`, `PageUp`, `PageDown`, `Insert`, `Delete` |
| Editing | `Space`, `Tab`, `Enter`, `Backspace`, `Escape`, `Clear` |
| Locks and system | `CapsLock`, `NumLock`, `ScrollLock`, `PrintScreen`, `Pause`, `Menu` |
| Numpad | `Numpad0` to `Numpad9`, `NumpadAdd`, `NumpadSubtract`, `NumpadMultiply`, `NumpadDivide`, `NumpadDecimal`, `NumpadSeparator` |
| Mouse buttons | `MiddleButton`, `XButton1` (back), `XButton2` (forward); `LeftButton` and `RightButton` only with a key held |
| Mouse wheel | `WheelUp`, `WheelDown`, `WheelLeft`, `WheelRight`; trigger only, one press per notch |
| Media | `VolumeUp`, `VolumeDown`, `VolumeMute`, `MediaPlayPause`, `MediaNext`, `MediaPrevious`, `MediaStop` |
| Browser and launch | `BrowserBack`, `BrowserForward`, `BrowserRefresh`, `BrowserStop`, `BrowserSearch`, `BrowserFavorites`, `BrowserHome`, `LaunchMail`, `LaunchMedia`, `LaunchApp1`, `LaunchApp2` |
| Any other key | `Vk` plus its two-digit hex code, e.g. `Vk3A` |

Punctuation names follow the US layout and stay with the same physical key on other layouts.

| Name | Key (US) | Name | Key (US) |
| --- | --- | --- | --- |
| `Semicolon` | `;` | `Slash` | `/` |
| `Equals` | `=` | `Backquote` | `` ` `` |
| `Comma` | `,` | `LeftBracket` | `[` |
| `Minus` | `-` | `RightBracket` | `]` |
| `Period` | `.` | `Backslash` | `\` |
| `Quote` | `'` | `IntlBackslash` | extra key next to left Shift (non-US keyboards) |

### How hotkeys behave

* A hotkey fires once per press, and not while a modifier it doesn't list is held.
* A hotkey that fires is never passed on, so the game doesn't receive it.
* A character's hotkey works only while that character is logged in, a group's while any member is. Otherwise the key passes through.
* Keys sent by other software, such as a Stream Deck, count like real keys.
* Each hotkey can have one use. A duplicate is outlined red and blocks Save.

## Command line

| `KAOS-Manager.exe` option | Meaning |
| --- | --- |
| (none) | Start, or open the running copy's settings |
| `--quit` | Close the running copy and any settings window, and wait for them to exit |
| `--replace` | Close the running copy and start in its place |
