# Rewrite design: AutoHotkey to C#

Plan for replacing the AutoHotkey version of EVE-ALT Preview with native C# programs, released as KAOS Manager 2.0 (renamed 2026-12-20; the old names below were updated to the current ones). Written so a later session can pick it up without re-deriving the decisions.

Last updated: 2026-12-20. Status, on branch `rewrite/csharp` (`app/`):
- Phase 0 done: settings model, hotkey model and pipe protocol in `Kaos.Core`.
- Phase 1 done: built and tested against fake clients (`app/tools/FakeEve`), 143 passing tests, NativeAOT exe 3.6 MB. Checked by hand on 2026-12-16: switching clients from thumbnails (also from a non-EVE program), the active border, all mouse gestures and snapping, saving and reverting layouts, and every tray menu item.
- Phase 2 done: hook thread, matcher, bindings, suspend, recorder and hook watchdog, checked with fake clients and in game on 2026-12-17 (results under [Phase 2 decisions](#phase-2-decisions)). Still untested in game: switching with a modifier held, which needs a binding with `allowExtraModifiers`.
- Phase 3 built on 2026-12-17 (`app/src/Kaos.Settings`, see its README): all seven pages, the AHK importer in `Kaos.Core/Import`, the engine starting the settings app, and `restoreClients` on `switchProfile`. 561 passing tests; the self-contained settings exe is 65 MB (`dotnet publish src/Kaos.Settings -p:PublishProfile=win-x64`). Every page was rendered with a test engine and the converted profiles. **Still to check by hand:** editing and saving each page against a running engine, recording a hotkey, the color and font pickers, profile rename, delete and load, and importing the AHK profiles.
- Settings app reworked from hand testing on 2026-12-19: the Hotkeys page is gone and each hotkey is set next to what it affects (see [Hotkey placement](#hotkey-placement)); a new App settings page; binding `passThrough` and the `saveThumbnailLayout` and `openSettings` actions removed.
- Phase 4 done 2026-12-19/20: the Stream Deck plugin (see [Stream Deck plugin](#stream-deck-plugin)); the Stream Deck + dial is untested until the device arrives.
- Renamed to KAOS Manager on 2026-12-20, with the review fixes (subagent reviews for unused code, personal data, security and the EVE EULA/ToS; CCP's Developer License Agreement is treated as the written permission of ToS rule 14).
- Phase 5 built and tested on 2026-12-20: `build.cmd` (`tools/build.ps1`) runs the tests and builds both exes, the `.streamDeckPlugin` and a per-user WiX 5 MSI (`installer/`) into `dist\`; `release.cmd` (`tools/release.ps1`) publishes them. Install, update, downgrade block and removal were tested silently and through the installer's pages. The AHK code is removed. Left: set `Version` to 2.0.0, merge to `main`, publish.
- Publishing needs `C:\Program Files (x86)\Microsoft Visual Studio\Installer` on PATH, because the NativeAOT linker step looks for `vswhere.exe`.

## Principles

- **The app never sends input to the EVE client; it only manages its windows.** Bringing a client to the front, setting its window position, minimizing, maximizing and closing it are window calls. No key, mouse or other input is ever sent or passed on to a client, and the key of a hotkey in effect never reaches the game; a key no binding in effect uses is simply not intercepted, which sends nothing (EVE's rules forbid automation and input from other software; breaking this gets accounts banned). This is a hard rule: no setting, action or later feature may break it.
- The settings window shows state through its controls (enabled buttons, outlines, badges, the status dot), not through text: short labels, no explanations, a tooltip at most.

## Decisions

| Decision | Choice |
|---|---|
| Language | C# on .NET 10 for everything. Rust, C++, Swift, Zig and Delphi were considered and rejected: one language and one shared settings model outweigh a smaller engine. |
| Shape | Two programs: an always-running **engine** and a **settings app** that only runs while the settings window is open. They talk over a named pipe. |
| Engine | NativeAOT, plain Win32 through P/Invoke (CsWin32), no WPF. Single exe, no runtime needed. |
| Settings app | WPF with the .NET Fluent theme (dark). |
| AHK hotkey syntax | Not kept. Hotkeys get their own structured format. |
| Old profiles | Not loaded. The settings format is redesigned. |
| Priority | Being able to define richer hotkey combinations. |
| Stream Deck | A plugin that switches profiles (and possibly more), talking to the engine over the same pipe. |
| CCP permission | **Decided 2026-12-20:** the author's acceptance of CCP's [Developer License Agreement](https://developers.eveonline.com/license-agreement) (DLA) is taken as the "express written permission of CCP" that ToS rule 14 requires to distribute EVE-related tools. So the app must meet every DLA requirement: non-commercial (donations only to cover costs), the proprietary notice of DLA 7.1, CCP's disclaimer wording, CCP marks used only as necessary (7.3), ESI used per CCP's best practices, and an accurate description of what it does and what data it sends. |
| Name | **Decided 2026-12-20:** the app is **KAOS Manager**, "An ALTernative to KAOS." No CCP mark in the name (DLA 7.3). Everything is renamed: `KAOS-Manager.exe` and `KAOS-Manager-Settings.exe`, namespaces `Kaos.*` (app/Kaos.sln), the pipe `KAOS-Manager-<SID>`, settings in `%APPDATA%\KAOS Manager`, logs in `%LOCALAPPDATA%\KAOS Manager\logs`, the Stream Deck plugin `net.kaltekar.kaosmanager` ("KAOS panel" key). The mark is a 3 x 3 grid of window tiles with the middle one lit (assets/make_icons.py), violet #8B5CF6; amber when hotkeys are suspended. The 1.x import still reads the old EVE-ALT Preview files. The GitHub repository is kaltekar/KAOS-Manager (renamed 2026-12-20; the old URL redirects). |

Toolchain on the development machine: .NET SDK 10.0.405 and Visual Studio Build Tools 2026 with the C++ tools (NativeAOT needs the MSVC linker). Both are installed.

## Solution layout

A new `app/` folder in this repository, on a branch, while the AHK version stays on `main` until the cut-over.

| Project | Type | Contents |
|---|---|---|
| `Kaos.Core` | Class library, AOT-compatible | Settings model and source-generated JSON, file store, hotkey model and key names, pipe protocol messages |
| `Kaos.Engine` | WinExe, NativeAOT | Window tracking, thumbnails, overlays, mouse handling, activation, minimizing, hotkey hooks, tray, pipe server |
| `Kaos.Settings` | WPF exe | The settings window and pipe client |
| `Kaos.Tests` | xUnit | Settings round trips, the hotkey matcher, the pipe protocol |
| Stream Deck plugin | See [Stream Deck plugin](#stream-deck-plugin) | Pipe client |

## Engine

### Threads

- **Main thread:** the message loop for the thumbnail windows, tray icon and WinEvent hooks, plus timers. All window and settings state lives here.
- **Hook thread:** the low-level keyboard and mouse hooks with their own message loop. It only matches input against prepared tables and posts actions to the main thread (`PostMessage`). No allocation in the hook path, so garbage collection has nothing to do there.
- **Pipe thread:** the named-pipe server. Requests are marshalled to the main thread.

### Finding EVE clients

`SetWinEventHook` instead of the current 50 ms polling (which costs about 0.6% of a core around the clock):

- `EVENT_OBJECT_CREATE` / `SHOW` / `DESTROY` / `HIDE`: clients appearing and closing
- `EVENT_OBJECT_NAMECHANGE`: character selection and log-in (the title changes from `EVE` to `EVE - <name>`)
- `EVENT_SYSTEM_FOREGROUND`, `MINIMIZESTART` / `MINIMIZEEND`: active border, hide when EVE isn't focused
- `EVENT_OBJECT_LOCATIONCHANGE` for EVE windows: client size changes, to keep the thumbnail source right

Windows are matched by process image `exefile.exe`, cached per process ID. One `EnumWindows` pass at start-up, plus a slow sweep (every few seconds) as a safety net for missed events.

### Thumbnail windows

Per client, two windows instead of the current three:

1. **Host window:** a popup with `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE` (topmost when "Always on top" is on), the background color, and the DWM thumbnail. Opacity is a layered window with `LWA_ALPHA`, as now.
2. **Overlay window:** click-through (`WS_EX_TRANSPARENT`), drawn with `UpdateLayeredWindow` from a premultiplied ARGB bitmap. It holds **both** the border and the name label, so the label gets smooth anti-aliased text instead of the current color-key trick.

Windows don't move with their owner, so every move and resize goes through `DeferWindowPos` for both windows at once.

### Mouse on thumbnails

Same behaviour as now, done with `SetCapture` and `WM_MOUSEMOVE` instead of `GetKeyState` loops:

- Left click: bring the client to the front. Ctrl + left click: minimize it.
- Right drag: move the thumbnail. Ctrl + right drag: move all thumbnails.
- Right held + left drag: resize. Since 2026-12-19 thumbnails share one size (`thumbnails.size`) unless a character has its own (`thumbnailSize`): resizing a thumbnail without its own size changes the shared size, and every thumbnail without its own follows as the mouse moves; with Ctrl held only the dragged one changes, and it gets its own size; one that has its own size changes only itself (`EngineLogic.FollowsResize`, `EngineLogic.AfterResize`). The thumbnail layout's Save writes the positions, the shared size and the own sizes; Revert puts all three back; the layout query counts a changed shared size, a moved thumbnail and an own size gained or lost. Free by default; with **Shift** held the thumbnail keeps its shape from the start of the resize: the axis the cursor moved further along (relative to the size) decides the scale, the other side follows, and neither goes under the minimum size (`EngineLogic.ResizedThumbnail`; Shift and Ctrl are read with `GetKeyState` on each move, nothing is sent). Independent of the settings app's Keep proportions chain (2026-12-19).
- Snapping to other thumbnails' corners within the snap distance.

### Bringing a client to the front

Window calls only: `SetForegroundWindow`, and when Windows refuses it, attaching to the foreground window's input state for a moment and trying again (see the hands-on test below). No input is sent (see [Principles](#principles)); until 2026-12-19 an unassigned key (VK `0xE8`) was sent first, which could reach the client in front, so it was removed. Minimized clients are restored or maximized with `ShowWindowAsync`, as now. "Minimize inactive clients" runs on a timer after the switch, skipping never-minimize characters.

### Other engine features

Carried over: hide thumbnails when EVE isn't focused, active and inactive borders with per-character colors, hidden characters, pause live previews, save and restore client positions, save and revert thumbnail layout, close all clients, suspend hotkeys.

- **Profile switching in-process:** tear down and rebuild the thumbnails and hotkey tables. No restart like the current `Reload()`, so it's quick enough for the Stream Deck.
- **Tray:** `Shell_NotifyIcon` with the same menu as now, dark menus through the uxtheme calls the AHK version already uses. Re-add the icon on the `TaskbarCreated` message, so it survives an Explorer restart. Switch to the suspend icon while hotkeys are suspended (2026-12-19: the repo's `Icon-Suspend.ico` is a manifest resource of the engine, `EmbeddedResource` in the project file, loaded with `CreateIconFromResourceEx` at the small-icon size, because NativeAOT keeps manifest resources and needs no resource compiler; the tooltip then ends in "(hotkeys suspended)").
- **Suspend feedback (2026-12-19):** toggling suspend (hotkey, tray or `runAction`) shows "Hotkeys disabled" or "Hotkeys enabled" near the cursor for 1.5 s, as the old app's ToolTip did: a topmost, click-through tool window that is never activated (`WS_EX_NOACTIVATE`, `SWP_NOACTIVATE`), so it never takes the focus from the game.
- **Reload settings (2026-12-19):** the tray's Reload settings reads the files again and, like the old app's Reload (a restart), puts clients back at their saved positions when the profile has Restore positions on (the same code as on login and profile switch). The settings app's `reload` after a save leaves the windows where they are.
- **Single instance:** named mutex. A second start tells the first over the pipe (open settings, or quit) and exits.
- **Errors:** every Windows callback catches and logs exceptions, so one bad event can't end the process. Logs go to `%LOCALAPPDATA%\KAOS Manager\logs`. Unhandled crashes write a minidump.
- **Hook watchdog:** Windows silently removes a low-level hook that is too slow. If `GetLastInputInfo` shows new input but the hook has seen none for a while, reinstall the hooks.

## Hotkeys

### Model

A **binding** connects a hotkey to an action, with a condition:

```json
{
  "hotkey": "LeftCtrl + XButton1",
  "action": { "type": "cycleGroup", "group": "Miners", "direction": "forward" },
  "when": "eveActive",
  "allowExtraModifiers": false,
  "blockHeldKeys": false
}
```

- `hotkey`: key names joined by `+`. The last one is the trigger, the others must be held. Built in `Kaos.Core/Hotkeys`.
  - Triggers: any key, a mouse button (`LeftButton` ... `XButton2`), or `WheelUp` / `WheelDown` / `WheelLeft` / `WheelRight`. F13–F24 included (the current profiles use F21–F23).
  - Held keys: `Ctrl`, `Shift`, `Alt` and `Win` mean either side; `LeftCtrl` / `RightCtrl` etc. are side-specific. **Any** key can be held, for example `CapsLock` or `Space`.
  - Names ignore case. A key without a name is written `Vk` plus its two-digit hex virtual-key code (`Vk3A`), so every key can be bound.
- `allowExtraModifiers` (default false): also trigger while other modifiers are held, like AHK's `*`.
- A firing binding's key is always blocked: the game never receives it. (`passThrough`, which let it through, was removed on 2026-12-19; older files with it still load and the option is dropped.)
- `blockHeldKeys` (default false): keep the held keys that aren't modifiers (CapsLock in `CapsLock + 3`) from other programs while the binding is in effect, so they only work as part of the combination. Ctrl, Shift, Alt and Win are never blocked.
- `when`: `eveActive` (an EVE client is in front), `eveRunning` (any client exists), or `always`. Empty uses the profile's `hotkeysWhen`.

Possible later additions, kept in mind so the format allows them:
- **Sequences:** steps separated by commas, for example `"Ctrl + K, 3"`, with a timeout.
- **Tap or hold:** different actions for a short and a long press of the same key.

### Actions

| Action | Notes |
|---|---|
| `activateCharacter` | Replaces per-character hotkeys |
| `cycleGroup` | Forward or back, skipping characters that aren't logged in, as now |
| `switchProfile` | Also what the Stream Deck uses |
| `toggleMinimizeInactive` | Optional extra; profiles that differ only in minimizing stay separate profiles |
| `togglePausePreviews`, `toggleSuspend`, `minimizeAll` | |

Because hotkeys bind to actions rather than characters, adding a new kind of shortcut is adding an action type.

`saveThumbnailLayout` and `openSettings` were removed as binding actions on 2026-12-19 (the tray, the layout buttons and `openSettings` over the pipe stay). A file that still has bindings for them loads: those bindings are dropped when it's read, with a line in the log, and the next save leaves them out. The import notes them.

### Matching

- Key state is kept in fixed arrays (256 virtual keys plus mouse buttons).
- Bindings are compiled into lookup tables indexed by trigger, rebuilt only when settings or the profile change.
- The block-or-pass decision is made inside the hook. When a trigger's key-down is blocked, its key-up is blocked too, so the game never sees half a key press.
- A non-modifier key used in `hold` (such as CapsLock) still works normally when it's tapped on its own, unless the binding asks to block it (`blockHeldKeys`).
- `when` conditions read flags the main thread keeps up to date (EVE in front, clients running), so the hook never calls into window APIs.

### Recording

The settings app asks the engine to record (`recordHotkey` over the pipe). The engine captures the next combination with the hooks it already has, with bindings paused meanwhile, and sends back the structured hotkey. One matcher and one set of key names serve both programs.

### Phase 2 decisions

Settled on 2026-12-16 before phase 2 was built. Any of them can be changed later.

- **Keys sent by software count** (the user's choice): Stream Deck Hotkey buttons, macro software and scripts trigger bindings like real keys. The engine itself sends no input.
- **Profile bindings win:** when app.json and the profile bind the same hotkey, the profile's binding runs and the app-wide one doesn't. The same hotkey twice in one file is a validation error. The settings app also refuses to save the same hotkey in the active profile and app.json (2026-12-19), and a left or right mouse button on its own.
- **Suspend:** while hotkeys are suspended, only `toggleSuspend` bindings still work, so a hotkey can resume them (as with AHK's `Suspend` exemption).
- **Target logged in (2026-12-19, as the AHK app):** an `activateCharacter` binding is in effect only while its character is logged in (a client with that name, not at character select), a `cycleGroup` binding only while at least one member of the profile's group is (never when the group doesn't exist). Otherwise its key passes untouched, like an unbound key, so the game gets it; the AHK app registered a character's hotkey only while its client existed and a group's only while a member was online. Other actions don't depend on clients. Each table has a "target online" flag per binding, set on the main thread before the table is handed to the hook thread and again on every client or foreground change, and read by the hook thread (one volatile bool each). A press that was blocked stays blocked until its release, also when the character logs out in between. Only a recording blocks keys that aren't in effect: hotkeys work while the settings window is in front.
- **Key repeat:** a binding fires once per press. While its trigger is held, Windows' auto-repeat doesn't fire it again, and a blocked trigger's repeats are blocked too. Each wheel notch is one press.
- **Recording:** ends when the first key pressed during recording is released. The keys down at that moment are the combination, and the one pressed last is the trigger, so `Ctrl + Alt + 4`, `CapsLock + 3`, `XButton1 + 3` and a key alone (`CapsLock`, `RightCtrl`) all record. A wheel notch ends it at once as the trigger. Keys already down when recording starts aren't part of it. Recording ends after 15 seconds or on `cancelRecord`. Nothing reaches other programs while recording. (Changed on 2026-12-17 from ending on the first non-modifier key-down, which recorded `CapsLock + 3` as `CapsLock`.)
- **Condition flags:** "EVE in front" and "clients running" are kept by the main thread in volatile fields the hook thread reads. The hook never calls window functions.

Decided while building phase 2 (2026-12-17, unattended; each can be changed):

- **Blocking held keys:** "unless the binding asks to block it" needed a setting, so bindings got `blockHeldKeys` (default false). With it, the binding's non-modifier held keys never reach other programs while the binding is in effect (its condition holds, not suspended), also when tapped alone. Without it they always pass, also while used in the combination (CapsLock still toggles). Modifiers are never blocked. The alternative, holding the key back and sending it on release when no combination used it (AHK's prefix keys), needs injected input and changes when the key acts, so it was left out.
- **Extra modifiers** are only Ctrl, Shift, Alt and Win. Other keys held down (W while flying, a mouse button) never stop a binding from matching.
- **Which binding wins:** only bindings whose condition holds, whose target is logged in, and that aren't suspended are considered; of those, the most held keys, then the more side-specific held keys, then the profile's, then the first in the file. So `F21` with allowExtraModifiers and `Ctrl + F21` can live together, and a less specific binding still works when the specific one's condition doesn't hold.
- **Same hotkey** means the same trigger and the same set of held keys, in any order. `Ctrl + A` and `LeftCtrl + A` are different hotkeys (the more specific wins when both match), so they aren't a validation error. app.json is now validated when read (duplicates, empty names in actions, schema), like profiles.
- **Software that sends generic Ctrl/Shift/Alt** (VK 0x11/0x10/0x12 instead of the left or right key) counts as the left key.
- **Wheel:** 120 units are one notch. Smooth-scrolling part-steps are added up, a change of direction starts again, and an event of 240 fires twice (at most 10 per event). A part-notch fires nothing but is blocked when the binding blocks.
- **Recording details:** Escape pressed and released with nothing else pressed cancels (as the protocol already said); with other keys down it's recorded. Held modifiers are recorded without a side (`Ctrl`), the trigger keeps its side (`RightCtrl`). Keys already down when recording starts aren't recorded: their key-up passes (otherwise the program that had them would see them stuck), their repeats are blocked. `timeoutMs` defaults to 15 s and is kept between 1 and 60 s. A newer recordHotkey replaces the older one (which is answered with no hotkey), closing the connection cancels, and the connection can send other requests while it waits. Every mouse button can be recorded; `stopArea` (screen pixels, optional) names the settings window's Stop button, where a left click stops the recording with no hotkey instead of being recorded, and reaches the button.
- **Hooks are installed for the engine's whole run**, both of them, even without bindings: a profile switch or reload only replaces the table. Mouse movement is passed on at once without touching the matcher.
- **Watchdog:** every 5 s on the hook thread. When `GetLastInputInfo` reports input more than 1 s newer than the last event the hooks saw, both hooks are installed again (logged at most every 10 minutes). Input on the lock screen or a UAC prompt isn't seen by any hook, so a reinstall then is expected and harmless. After 2 s without input the matcher's key state is also compared with `GetAsyncKeyState`, so a key-up missed on the secure desktop can't leave Ctrl stuck; keys whose key-down was blocked and mouse buttons are left alone.
- **Hotkey actions that fail** (the character logged out between the key press and the action) are logged, never shown: a message box over the game is worse than nothing happening. An action fired just before the bindings changed is dropped (each message carries the table version).
- **Not done:** no "menu mask" key. When a blocked trigger is pressed with Win held, releasing Win may open the Start menu, and Alt alone may open a program's menu bar; AHK sends a dummy key to prevent this. It needs injected input that couldn't be tested unattended, so it waits for the hands-on test to show whether it's needed. Low-level hooks also don't see input meant for programs running as administrator, unless the engine runs elevated too.

Hands-on test with fake clients, 2026-12-17 (keys sent by a script, which the engine treats as real): passed items 3, 4, 5 (apart from the tray icon), 6, 7 with blockHeldKeys, 9 and 11 below. Found and fixed:
- **Switching refused while a key is held:** with a key held that reached the window in front (the Shift of `Shift + F13`, Ctrl and Alt of `Ctrl + Alt + 4`, W of `W + 1`), Windows refused `SetForegroundWindow` and the client stayed behind. When that happens the engine now attaches to the foreground window's input for a moment and switches from there, as AutoHotkey does. Only as a fallback, because attaching to a window that has stopped responding can hold the main thread up. The held key's key-up then goes to the new client, as with the old app.
- **Recording** now ends on the first key release (see Phase 2 decisions), so `Ctrl + Alt + 4` and `CapsLock + 3` record.
- **Settings files** are written without JSON escapes, so a saved hotkey reads `Ctrl + Alt + 4` rather than `Ctrl \u002B Alt \u002B 4` and accented names stay readable. The pipe keeps the default escaping, since only programs read it.

Still to do in game (the AHK version closed, the engine running with the user's converted profiles):

1. F21–F23 rotations in game cycle the groups; the keys never reach the game.
2. Stream Deck Hotkey buttons trigger bindings (software input counts), including F13–F24 and combinations with modifiers.
3. Holding a trigger key: one action only, no repeats reach the game; switching profiles with the key held doesn't leave it stuck in the game.
4. `when`: eveActive bindings only work with an EVE client in front; eveRunning bindings work from another program; always works with no client.
5. Suspend from a hotkey and the tray: only toggleSuspend bindings work while suspended, the tray icon changes, the same hotkey resumes.
6. Mouse: XButton1/2 bindings, a wheel binding with a held modifier, and that normal clicks and scrolling are unaffected and not delayed.
7. A held non-modifier key (`CapsLock + 3`) with and without blockHeldKeys.
8. Win and Alt combinations: whether releasing the modifier opens the Start menu or a menu bar (decides the menu mask question).
9. Recording from a pipe client: a combination, a modifier alone, Escape, a mouse button, a wheel notch, the timeout; nothing typed meanwhile reaches the program in front.
10. Lock and unlock the screen with a modifier held, then check hotkeys still work (watchdog and key resync; look for the reinstall line in the log).
11. Switching clients from thumbnails still works while hotkeys are bound, and no input is sent to a client when switching.

In-game results (2026-12-17, the user's own profiles converted): group rotations, holding a trigger key, a Stream Deck button sending a trigger key, thumbnail placement, borders and clicks, profile switching, suspend from the tray, lock and unlock, and Alt or Win tapped alone all worked. Switching with a mouse button held doesn't leave the button held in the new client. A trigger key with an extra modifier held doesn't fire, as in the AHK version; `allowExtraModifiers` covers it. That left switching with a modifier held, and whether the modifier sticks in the new client, untested in game: it needs a binding with `allowExtraModifiers`. The border at launch was fixed and checked in game. Not tested in game: items 4, 6, 7 and 9, already covered by the fake-client test.

Found in game: at start-up with another program in front, no thumbnail had the active border until an EVE client came to the front. The border now goes to the client highest in the z-order that isn't minimized whenever no client has been used yet, or the last one used closed. Active-border changes are logged, to catch a once-seen case where the border didn't follow switching after the first launch.

## Settings format

Kept apart from the AHK version's files (`%APPDATA%\EVE-ALT Preview`), so both versions can exist side by side; on the first start the 1.x profiles found there are imported once:

```
%APPDATA%\KAOS Manager\
    app.json            app-wide: last profile, app-wide bindings (suspend etc.), profile order, log folder
    profiles\<name>.json
    location.json       only when another settings folder is in use: { "settingsFolder": "D:\\EVE\\Settings" }
```

**Changing the settings folder (2026-12-19).** The App settings page can change the settings folder. The default folder keeps a small pointer file, `location.json`, naming the folder in use; the engine and the settings app both follow it at start-up (`SettingsLocation.Resolve`), and `--settings-root` on the command line wins over it. A pointer that can't be read, or names a folder that doesn't exist (a drive that isn't connected), is ignored with a log note and the default folder is used. Changing it writes only the pointer file, after a short confirm: no settings file is copied, moved or deleted. A folder that has settings is used as it is; one that has none starts with the defaults (a default profile is made, as on a first run). The old files stay where they are, so going back to the default finds them. The settings window then restarts the engine (`--replace`, only when it was running) and itself (`--after <pid>` waits for the old window to close), since both read the folder only at start-up. Not offered with unsaved changes, or when the folder came from `--settings-root`.

**Log folder.** `logFolder` in `app.json` (absent for the default, `%LOCALAPPDATA%\KAOS Manager\logs`), read by the engine and the settings app at start-up and followed at once when it changes: the settings app moves its log on Save, and the engine moves its log when the save makes it reload. A folder that can't be made falls back to the default.

A profile:

```json
{
  "schema": 2,
  "clients": { "minimizeInactive": false, "minimizeDelayMs": 100, "alwaysMaximize": false, "restorePositions": false },
  "thumbnails": {
    "opacity": 80, "alwaysOnTop": true, "hideWhenEveUnfocused": false, "hideActive": false, "pauseLivePreviews": true,
    "background": "#57504E", "size": { "w": 64, "h": 36 }, "newThumbnail": { "x": 64, "y": -13 },
    "minimumSize": { "w": 64, "h": 36 }, "snap": true, "snapDistance": 20, "keepProportions": false,
    "label": { "show": true, "font": "Gill Sans MT", "size": 12, "color": "#FAC57A", "position": "topLeft", "margin": { "x": 15, "y": 5 } },
    "activeBorder": { "show": true, "color": "#FFFFFF", "thickness": 3 },
    "inactiveBorder": { "show": false, "color": "#8A8A8A", "thickness": 2 }
  },
  "hotkeysWhen": "eveRunning",
  "characters": {
    "Alt One": {
      "thumbnail": { "x": 192, "y": -13 },
      "thumbnailSize": { "w": 96, "h": 54 },
      "window": null,
      "colors": { "label": null, "activeBorder": "#00FFFF", "inactiveBorder": null },
      "neverMinimize": true,
      "hidden": false,
      "listed": true
    },
    "Alt Two": { "thumbnail": { "x": 256, "y": -13 } }
  },
  "groups": [ { "name": "Miners", "characters": ["Alt One", "Alt Two"] } ],
  "bindings": [
    { "hotkey": "F21", "action": { "type": "cycleGroup", "group": "Miners", "direction": "forward" } }
  ]
}
```

Built in `Kaos.Core/Settings`; `SettingsTests.cs` has a complete example. Values left out use the defaults, and character settings left out (no colors, no saved window, `neverMinimize`, `hidden` and `listed` off) are simply absent.

- **A character's colors always apply** where it sets them, over the profile's (2026-12-19). The old `perCharacterColors` switch is gone: files that still have it load, and it's dropped on the next save. A 1.x profile whose per-character colors switch was off is imported without the characters' colors (with a note), so its thumbnails look the same.
- **`listed`** (2026-12-19): the character was added to the settings app's Characters list (Add character, Add all characters, an import). Characters are added there only when their settings should differ from the defaults; the engine makes entries for saved positions without it, and ignores it (positions and colors of any entry apply as before). Files from before it list an entry that has colors, `neverMinimize` or `hidden`, an empty entry (`{}`, which only adding made) and a character with a hotkey; an entry holding only positions, and a group member, aren't listed. Nothing is rewritten on load: the settings app sets `listed` when an edit would otherwise take a listed character off the list. A 1.x import lists the characters of the old Characters page (its hotkey list, even with an empty hotkey) and those with settings of their own.
- **Thumbnail size** (2026-12-19): `thumbnails.size` is the size of every thumbnail whose character has no `thumbnailSize` of its own; `thumbnail` (a character's) and `newThumbnail` are positions only (the top-left corner). Set on the Thumbnails page (Thumbnail size) and per character on the Characters page (Own size), or with the mouse (see "Mouse on thumbnails"); at least 1 by 1. Files from before it had a size in `newThumbnail` and in every saved `thumbnail`: they still load, the shared size becomes the most common saved size (the first met on a tie; the new thumbnail's size when no character has a saved thumbnail), and a character whose saved size differs from it gets that size as its own (`ThumbnailSizes.Adopt`, also used by the 1.x import). The next save writes the new shape.
- **`keepProportions`** (2026-12-19): the settings app's chain (link icon, tooltip "Keep proportions") between the width and height boxes of thumbnail sizes: the thumbnail size and minimum size on the Thumbnails page, and a character's own size on the Characters page (not its client window). One setting for all of them, so the chain is on or off everywhere at once. While on, typing one side sets the other to keep the shape the pair had when it was first typed in after the chain went on (or the page, the character or the file changed), so typing "250" digit by digit doesn't wear the shape away; rounded to whole pixels, at least 1. The engine ignores it; Shift while resizing with the mouse is its own gesture.
- **`hideActive`**: hide the thumbnail of the active client (the one the active border marks: the client in front, or the last one used while another program is in front) and show it again when another client becomes active. The view window is hidden, not destroyed (`EngineLogic.ShowThumbnail`, applied on every active-client change). Set in the Profiles page's details.

Changes from the AHK format:
- **One object per character** instead of parallel maps and lists (positions, colors, visibility, never-minimize and hotkeys were all separate).
- Correct names ("Possitions", "Highligt" and similar are gone), and colors always `#RRGGBB`.
- No migration code for old versions or EVE-X Preview.
- Groups are a list, so their order is kept.
- Files are written atomically (temporary file, then `File.Replace`), so a crash mid-save can't leave a half-written profile.
- For hand editing: comments and trailing commas are allowed, and an unknown property is an error naming it (with line and column), so a typo isn't silently ignored. Out-of-range values are all listed together.

## Pipe protocol

Named pipe `\\.\pipe\KAOS-Manager-<user SID>`, limited to the current user. One JSON message per line, with request IDs, plus events the engine pushes to subscribed clients.

The pipe is the engine's **control API** for every client (the settings app, the Stream Deck plugin, a second start of the engine), not a private channel for the settings app. So it's versioned (`hello` carries a protocol version) and kept small.

| Request | Use |
|---|---|
| `hello` | Version check |
| `getState` | Current profile, profile list, online characters, suspended, previews paused |
| `subscribe` | Events: `profileChanged`, `characterOnline` / `Offline`, `layoutChanged`, `suspendedChanged`, `settingsChanged` |
| `switchProfile` | Settings app, Stream Deck. Optional `restoreClients` (default true); false keeps the game windows where they are (the settings app renaming the profile in use) |
| `reload` | After the settings app saves |
| `layout` | Query, save or revert the thumbnail or client layout |
| `recordHotkey` / `cancelRecord` | The recorder |
| `runAction` | Any binding action, so the Stream Deck can trigger everything a hotkey can |
| `openSettings`, `quit` | Second instance, Stream Deck |

**File ownership:** the settings app writes settings and then sends `reload`. The engine only writes layout saves (thumbnail and client positions), and announces them with `settingsChanged`, so an open settings window reloads instead of overwriting them.

## Settings app

- WPF with `ThemeMode="Dark"` (Fluent). Icons from Segoe Fluent Icons, which comes with Windows 11, instead of the embedded Tabler font.
- Pages, in this order: Profiles, Thumbnails, Characters, Groups, App settings, About (the Clients and Hotkeys pages were folded into the others on 2026-12-19).
- Terse: no explanations under settings and no status or warning lines; controls show state, with a tooltip at most.
- Started by the engine (tray, binding, Stream Deck). Single instance.
- MVVM with CommunityToolkit.Mvvm.

### Phase 3 plan (decided 2026-12-17)

**Program.** Project `Kaos.Settings`, exe `KAOS-Manager-Settings.exe`, published **self-contained** as a single file for win-x64 (about 70 MB; no runtime to install; not trimmed, which WPF doesn't support). Per-monitor DPI aware. It takes the engine's `--settings-root <folder>` option, so a test engine opens a settings window on the same test files.

**Starting it.** The engine's Open settings (tray, `openSettings` over the pipe) starts `KAOS-Manager-Settings.exe` from the engine's own folder, passing `--settings-root` when the engine has one. When the exe isn't there, the engine opens the settings folder as before and logs why. The settings app is single instance per user: a second start brings the open window to the front and exits.

**Engine connection.** The app connects to the pipe (`hello`, `getState`, `subscribe`) and reconnects every few seconds while the engine isn't running. The window shows which with a status dot ("Engine running" / "Engine not running"; the tooltip explains that without it, changes are saved to the files and used when it starts). Recording a hotkey and the layout buttons need the engine and are disabled without it. The UI shows state through its controls (enabled buttons, the Active badge, the status dot) rather than status lines.

**Editing and saving.** There is one **active profile**, shown at the top: the one the engine is using, or while it isn't running the one it starts with (`lastProfile`). The window always edits it, plus the app-wide bindings in `app.json`; there's no editing a profile the engine isn't using (decided 2026-12-19, after hand testing found it confusing). The window follows the engine: when it loads another profile (a hotkey, or the engine starting later on another one), the window opens it, asking first whether to save unsaved changes to the old one (Save / Don't save; app-wide changes are kept). Changes are kept in the window until **Save** (Ctrl+S) or **Cancel**; closing or loading another profile with unsaved changes asks. Save validates with the same checks the engine uses (`Profile.Validate`, `AppSettings.Validate`), lists every problem and writes nothing while there are any. After writing, it sends `reload` when the saved file is the engine's current profile or `app.json`.

**Positions.** The engine saves thumbnail and client positions (layout buttons, dragging); the Characters page shows them as X, Y, width and height number boxes that can also be typed (width and height at least 1, which `Profile.Validate` checks too), and Forget clears one. The thumbnail's width and height are the shared thumbnail size, shown disabled, until **Own size** is ticked (it starts from the shared size); the thumbnail's Forget clears its position and own size. A character without a saved one shows where it would go (the new-thumbnail place, or a 1280 × 720 window at 0, 0); typing a number saves the whole position (or window rectangle). When the engine announces a layout save (`settingsChanged`) for the profile being edited, the app copies the positions, the shared size and the own sizes from the file into its working copy and keeps every other unsaved change, so the two never overwrite each other. The window's top bar, left of the active profile's name, has the layout buttons the tray has, for the engine's current profile: **Thumbnails** save and revert, **Clients** save and revert (icon buttons with tooltips). They're on only while the engine runs and says the positions differ from the saved ones (`layout` query; for clients, also a logged-in client with no saved position yet). The window asks again when the engine connects or loads another profile, on `layoutChanged`, after a save or revert, and every 2 seconds while the engine runs (a client window moved by hand raises no event). A failed save or revert shows the engine's message under the buttons.

**Pages.**
- **Profiles:** laid out like Groups: the list of profiles in a card on the left, the active profile's own settings on the right. The list's selection is the active profile: selecting another loads it (asks about unsaved changes, then switches the engine, or without the engine makes it the start-up profile; Cancel or an engine error puts the selection back), and the selection follows the engine. Under the list: move up, move down, add (a new profile with the defaults, after the selected one, made active), remove (confirms, loads the next profile, or the previous one, then sends the file to the Recycle Bin; not for the only profile) and ⋯ with Duplicate…, Rename…, Import… and Export…. The order is only for this list: `profileOrder` in `app.json` (absent means alphabetical; profiles not in it follow alphabetically), written at once when moved; renamed profiles keep their place, new and duplicated ones go after the selected one, imported ones at the end. Renaming the active profile keeps the engine on it and updates `lastProfile` and the hotkeys that load it. The details pane, under the profile's name: **Load hotkey** (app-wide), **Hotkeys scope** (a drop-down: only while an EVE client is in front, while EVE is running, always), **Pause live previews** (hotkey), then **Clients**: minimize inactive clients, minimize delay, the Toggle minimize inactive and Minimize all hotkeys, restore positions on login, always maximize, hide active client's thumbnail (`thumbnails.hideActive`). **Import…** picks profile files of either version: this version's (a `schema` number at the top; read and checked as they are) or 1.x's (converted; the 1.x `EVE-ALT-Preview.json` beside them supplies the old app-wide settings and suspend hotkey, and picking it brings in the profiles kept inside it). A modal dialog then lists them (with their version) to tick, with skip, replace or import under a new name where a profile already exists, and the old app-wide hotkeys (suspend) to add to `app.json`; then the short results. **Export…** copies the selected profile's saved file to a file the user chooses. The readers live in `Kaos.Core/Import` (`ProfileImporter.ReadFiles`, `AhkImporter`) with tests on made-up profiles.
- **Characters:** the characters added to it, whose settings differ from the defaults (`listed`, see above; not every character with a saved position or in a group), with a green dot on those online. Under the list: Add character (asks the name; marks its entry listed, keeping any saved positions), Add all characters (every online character not listed yet) and Remove (confirms; clears the character's hotkey, colors and options and takes it off the list; its saved positions and its places in groups stay, as they belong to the layout and the groups; an entry left empty goes). Online characters aren't listed until added. Per character: its **Hotkey**, label, active and inactive border colors (each empty for the profile's color), never minimize, disable thumbnail, and **Positions**.
- **Groups:** the list of groups with a column of icon buttons beside it: move up, move down, add (asks the name), rename (asks the name; the group's hotkeys follow), delete (confirms; its hotkeys go too). The selected group's details: its name as the header, **Next** and **Previous** hotkeys, then its members with the same kind of column: move up, move down, add member (asks a name), add active clients (every online character not in the group yet, in the engine's order), remove. Members can also be dragged. Cycling follows this order.
- **Thumbnails:** a **preview** pinned under the title (it stays in view while the settings scroll): an active and an inactive thumbnail drawn from the unsaved settings at the thumbnail size (scaled down to fit), with the background and opacity, the label in its font, size, color and place, and the borders; it follows every change. Then every setting under `thumbnails`: opacity, background, on top, hide thumbnails when EVE isn't focused, pause previews, label (show, font with search, size, color, position, margin), both borders, Size (thumbnail size, minimum size, each with the Keep proportions chain between width and height), New thumbnails (position), snapping.
- **App settings:** settings in `app.json`, which apply whichever profile is loaded: **Suspend hotkeys** (hotkey). Then **Folders**: the settings folder (Open, Change…, back to the default; see "Changing the settings folder") and the log folder (Open, Change…, back to the default; saved in `app.json`, both logs move there on Save).
- **About:** version, engine status, licences. The logo is the 256 px PNG (`assets/logo-256.png`): an image of `Icon.ico` shows its first, 16 px frame.

<a id="hotkey-placement"></a>**Hotkey placement (2026-12-19).** The Hotkeys page, with its lists of bindings and per-binding options, was hard to follow. Each hotkey is now set where the thing it affects is: a group's Next and Previous on the group, a character's on the character, the profile's Pause live previews, Toggle minimize inactive and Minimize all in the profile's details, Load hotkey on the profile, Suspend on App settings. Storage is unchanged: `bindings` in the profile, and in `app.json` for those that must work whichever profile is loaded (load a profile, suspend). Each place edits "the binding for X": setting a hotkey changes it or adds one with the default options, clearing removes it; when an older file has several for the same thing, the first is shown and the others are left alone. The other per-binding options (`when`, `allowExtraModifiers`, `blockHeldKeys`) stay in the format but aren't shown. A hotkey that another binding in effect at the same time also uses (the profile's or app-wide) gets a red outline with a tooltip naming where ("Also used by group Bridgers: Next"), and Save refuses it with the problem listed.

**Shared controls.** A color picker (swatches, recent colors, `#RRGGBB` box, the system color dialog; a shorter entry is completed when it's finished: three digits are `#RGB` shorthand, anything else is filled with zeros on the right, so `FF` is `#FF0000` and `00FF` is `#00FF00`), a font picker with search, a hotkey box with recording and a clear button, and a number box: a plain text box with the model's limits and a fixed width (it doesn't change size while typing) that also steps with the Up and Down keys and, while it has the focus, the mouse wheel (no spin buttons), with the unit after it.

**Tests.** View models are kept free of WPF types so they can be tested: dirty tracking, save with problems, merging a layout save, hotkey slots, profile operations, the AHK importer, and the pipe client against a test server. The window itself is checked by hand.

## Stream Deck plugin

**Decided 2026-12-19: plain JavaScript, no build.** A plugin in `streamdeck/net.kaltekar.kaosmanager.sdPlugin`, written like the user's own Stream Deck plugin: a few CommonJS files on the Node.js 24 that Stream Deck ships (SDK version 2 WebSocket protocol, Node's built-in WebSocket), with no npm packages and no build step, and no Node.js to install. It is only a pipe client; all the logic stays in the engine. See `streamdeck/README.md`.

- **Switch profile** key: a profile chosen in its settings; lit (second state) while that profile is loaded.
- **Action** key: suspend hotkeys, pause live previews, toggle minimize inactive, minimize all, a character, a group (next or previous) or open settings, through `runAction` (`openSettings` for the last). Suspend and pause previews are lit while on; a character while logged in.
- **Profile dial** (Stream Deck +): turn to pick, press or tap to load; an unpressed pick reverts after a few seconds. Built before the device arrived, so first tried when it does.
- The engine's `state` lists profiles in the profile list's order (`profileOrder`, read when asked, since the settings app writes it without a reload) and the current profile's groups, for the dial and the key settings.
- When the engine isn't running, keys show the alert and the plugin reconnects in the background. It tries the normal pipe, then the `-test` pipe of a test engine.
- **Key images** (added 2026-12-19): a symbol per action; profile keys pick logo, symbol, initials or a character portrait, and a color, in the key's settings. The icon is stored in the KAOS profile (`Profile.Icon`), set through the engine's `setProfileIcon` request and sent in `state.profileIcons`, so all keys for a profile and the KAOS panel agree; the settings app has no UI for it and always takes the file's value when merging engine changes. Portraits come from ESI and images.evetech.net, cached on disk. Images are SVG data URIs built by the plugin.
- **KAOS panel** key (added 2026-12-19): opens a Stream Deck profile the plugin ships (Stream Deck lets a plugin switch only to its own profiles), editable once installed, and shows the loaded profile, client count and suspend; a Back mode returns to the previous profile.
- Installed with `streamdeck/install.ps1` (copies the folder to Stream Deck's plugins and restarts Stream Deck); phase 5 decides how releases ship it.

## Phases

| Phase | Contents | Done when |
|---|---|---|
| 0 | Solution, `Kaos.Core`: settings model, JSON, file store, hotkey model, protocol types | Round-trip tests pass; a sample profile loads and saves unchanged |
| 1 | Engine without hotkeys: tracking, thumbnails, overlays, mouse, activation, minimizing, positions, tray, profile switching, pipe server | Runs a full session with your clients; the AHK app is closed while testing |
| 2 | Hotkey hooks, matcher, bindings, actions, recorder | Matcher tests pass; F21–F23 rotations work in game |
| 3 | Settings app | Every current setting can be edited |
| 4 | Stream Deck plugin | Profiles switch from the Stream Deck |
| 5 | Cut-over: build, release script, installer, README and BUILDING, remove the AHK code | Release published from the new build (built and tested 2026-12-20; not published yet) |

Until phase 3, settings are edited by hand in the JSON files.

## Open questions

1. ~~Profile inheritance.~~ **Decided 2026-12-15: profiles stay separate and self-contained.** No `basedOn`; each file holds all of its settings. Profiles that differ only in one setting (such as minimizing) stay as separate profiles.
2. ~~Importing the current profiles.~~ **Decided 2026-12-17: an Import from the AHK version command in the settings app**, built from the one-off converter used for the in-game test, with tests.
3. ~~Settings app deployment.~~ **Decided 2026-12-17: self-contained**, a single exe of about 70 MB with nothing to install.
4. ~~Hotkey features in the first version.~~ **Decided 2026-12-16: neither.** The first version has plain combinations only, and every hotkey fires as soon as its trigger goes down. Sequences and tap-or-hold can be added later; the format leaves room for them.
5. ~~Stream Deck plugin language.~~ **Decided 2026-12-19: plain JavaScript** on Stream Deck's own Node.js, no build (see "Stream Deck plugin").
6. ~~Thumbnail mouse gestures.~~ **Decided 2026-12-16: they stay fixed**, as listed under "Mouse on thumbnails". They can be made configurable later if a need comes up.

## Status and review list (2026-12-19)

Phase 3 hand testing is done. Every page has been reworked from the user's notes (Profiles, Thumbnails, Characters, Groups, App settings, About; hotkeys next to what they affect; layout Save/Revert in the top bar). A feature-parity check against the AHK 1.x app found four engine gaps, all fixed: offline hotkey targets pass their key, the suspend tray icon and tooltip, the suspend note, and the tray Reload restoring clients. Hand testing finished on 2026-12-19 (release26): the last round made a character's thumbnail size always editable (typing one gives it its own size), kept the hotkey box and the Thumbnails page from shifting, and briefly added a `--trace-keys` key log to the engine, removed again on 2026-12-20 because it was a partial key logger (don't add one back). Earlier runs where Ctrl+Shift+Alt+/ never reached the engine are unexplained.

Settled: the 1.x 50 ms minimum minimize delay is not kept (AHK deleted a 0 timer and activated clients asynchronously; the engine activates synchronously, and Windows runs timers no sooner than about 10 ms). Close all clients has no delay between clients (the close is posted, so the pause never affected closing).

Review list, decided 2026-12-19:

- No Hotkey column on the Characters list, no groups in a character's details, no hotkeys in the Groups list.
- Groups, Add member: the name box suggests the logged-in characters not in the group (an editable drop-down); typing any name still works.
- No Default profile: with no profiles, the app makes "Profile 1" (or the next free "Profile N"); the last profile can be deleted, and a generic one takes its place.
- Snapping stays as it is: while dragging.
- Lists select only on a click: dragging across rows no longer selects (or, on Profiles, loads) each one passed.
- The suspend hotkey always works, whatever the profile's hotkey condition, so hotkeys can always be turned back on.
