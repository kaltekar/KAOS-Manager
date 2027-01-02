<p align="center"><img src="assets/logo-256.png" width="96" alt="KAOS Manager"></p>

# KAOS Manager

**K**AOS **A**lt **O**rganizational **S**ystem<br>
**An ALTernative to KAOS.**

[Download](https://github.com/kaltekar/KAOS-Manager/releases/latest) · [Stream Deck plugin](#stream-deck) · [Report a bug](https://github.com/kaltekar/KAOS-Manager/issues)

<p align="center"><img src="assets/screenshots/hero.jpg" width="720" alt="Five docked EVE clients: one in front, with live KAOS Manager thumbnails of all five in a column on the right"></p>

KAOS Manager is a client-window manager and live preview utility for EVE Online players who run multiple clients. It is an independent passion project: a rewrite in C#, based on [EVE-X Preview](https://github.com/g0nzo83/EVE-X-Preview) by g0nzo83, which followed [EVE-O Preview](https://github.com/EveOPlus/eve-o-preview).

KAOS Manager runs on Windows 11. It shows live thumbnails of the running EVE clients and brings a client to the foreground when you click its thumbnail or press its hotkey. Keyboard keys, mouse buttons and the mouse wheel can be hotkeys. Several profiles can be kept to switch quickly between hotkey assignments, thumbnail and group layouts, and color settings.

It consists of two programs:

* `KAOS-Manager.exe`, the engine: the tray icon, the thumbnails and the hotkeys.
* `KAOS-Manager-Settings.exe`, the settings app. It talks to the engine and runs only while its window is open.

## What it does

* Shows live thumbnails of your running EVE clients.
* Brings a client to the front when you click its thumbnail or press its hotkey.
* Cycles forwards and backwards through a group of characters.
* Minimizes, maximizes, moves and closes client windows, and can minimize inactive clients for you.
* Saves where your client windows and thumbnails are, and puts them back.
* Keeps several profiles of hotkeys, layouts and colors, switched from the tray, by hotkey or from a Stream Deck.
* Lets you style the thumbnails: label, borders, colors, size and opacity, per character if you like.

## What it will never do

* Send keystrokes, mouse clicks or any other input to an EVE client.
* Send input to several clients at once (input broadcasting).
* Let a hotkey's key reach the game.
* Crop, zoom or show only part of a client window. A thumbnail always shows the whole window.
* Read the game's memory, network traffic or cache files.
* Automate anything in the game.
* Gain a feature that breaks the EVE Online EULA or Terms of Service.

## Disclaimer

KAOS Manager is an independent passion project. It is not made, endorsed or supported by CCP Games.

Only CCP decides whether a third-party tool is allowed under the EVE Online EULA and Terms of Service, and this project makes no claim that it is. You use KAOS Manager at your own risk. It is provided as is, without warranty of any kind, and no liability whatsoever is assumed.

## How to use

1. Download `KAOS-Manager-<version>.msi` from the [Releases](https://github.com/kaltekar/KAOS-Manager/releases) page and run it. To build it yourself or run from source, see [BUILDING.md](BUILDING.md).
2. It installs to `%LOCALAPPDATA%\Programs\KAOS Manager`, adds a Start menu shortcut and an entry in Settings > Apps > Installed apps (with an Uninstall button). Run a newer MSI to update: it closes a running KAOS Manager first and keeps your settings. Uninstalling keeps your settings and logs. For a silent install or removal: `msiexec /i KAOS-Manager-<version>.msi /qn` and `msiexec /x KAOS-Manager-<version>.msi /qn`. Add `INSTALLPLUGIN=0` to the install command, also when updating, to leave out the [Stream Deck plugin](#stream-deck).
3. The MSI isn't code-signed, so Windows SmartScreen may warn when you run it: choose More info, then Run anyway. Version 2.0.0's MSI and both programs were scanned on VirusTotal with 0 detections; [BUILDING.md](BUILDING.md#antivirus-scans) explains the sandbox notes.
4. Choose "Open settings" in the tray menu (or double-click the tray icon). Add your characters on the Characters page and adjust the other pages as you like. Changes are kept in the window until you press Save (Ctrl+S) or Cancel.

<p align="center"><img src="assets/screenshots/settings.png" width="720" alt="The KAOS Manager settings window on the Thumbnails page"></p>

Where things are kept:

| What | Where |
| --- | --- |
| Settings | `%APPDATA%\KAOS Manager`: `app.json` for the app-wide settings and `profiles\<name>.json`, one file per profile |
| Logs | `%LOCALAPPDATA%\KAOS Manager\logs`: `engine.log` and `settings.log` |

To back up all your settings, copy the settings folder or use Export on the Profiles page. The [App settings page](docs/USER-GUIDE.md#settings-app) can switch to another settings folder and another log folder.

The [tray menu](docs/USER-GUIDE.md#tray-menu)'s "Save client positions" and "Save thumbnail positions" (and the same buttons in the settings app's top bar) save where things are now; nothing is saved automatically.

## User guide

* [Mouse gestures](docs/USER-GUIDE.md#mouse-gestures)
* [Tray menu](docs/USER-GUIDE.md#tray-menu)
* [Settings app](docs/USER-GUIDE.md#settings-app)
* [Hotkeys](docs/USER-GUIDE.md#hotkeys)
* [Command line](docs/USER-GUIDE.md#command-line)

## Stream Deck

The Stream Deck plugin switches profiles and runs KAOS Manager actions (suspend hotkeys, pause live previews, minimize, a character, a group, open settings). The installer installs it by default when it finds Stream Deck; untick "Install the Stream Deck plugin" to leave it out. Stream Deck loads it after a restart, which the last page offers; after a silent install, restart Stream Deck yourself. Uninstalling KAOS Manager removes the plugin. The file `KAOS-Manager-StreamDeck-<version>.streamDeckPlugin` from the Releases page installs it on its own. It needs Stream Deck 7 or later. With Stream Deck 8 or later, an AI assistant connected to Stream Deck can also set up the plugin's keys for you. See [streamdeck/README.md](streamdeck/README.md).

Only the Stream Deck plugin contacts CCP, for portraits on keys set to show one: it sends the character's name to CCP's ESI to look up its ID, then downloads the portrait from CCP's image server. An AI assistant you connect to Stream Deck can read the names of your profiles, groups and logged-in characters. Nothing else is sent anywhere.

## Credits and license

* **KAOS Manager** is maintained by Kaltekar.
* **EVE-X Preview**, on which this project is based, was created by [g0nzo83](https://github.com/g0nzo83).
* **EVE-O Preview** ([EveOPlus/eve-o-preview](https://github.com/EveOPlus/eve-o-preview)) is the original tool whose approach EVE-X Preview follows.
* Icons of the Stream Deck plugin are from [Tabler Icons](https://tabler.io/icons) by Paweł Kuna (MIT); its license is `streamdeck/net.kaltekar.kaosmanager.sdPlugin/code/TABLER-LICENSE.txt`.
* The installer is built with the [WiX Toolset](https://wixtoolset.org) (Microsoft Reciprocal License); the settings app uses CommunityToolkit.Mvvm (MIT).

Released under the MIT License; see [LICENSE](LICENSE) and [NOTICE](NOTICE).

## Legal

© 2014 CCP hf. All rights reserved. "EVE", "EVE Online", "CCP", and all related logos and images are trademarks or registered trademarks of CCP hf.

This material is used with limited permission of CCP Games. No official affiliation or endorsement by CCP Games is stated or implied.
