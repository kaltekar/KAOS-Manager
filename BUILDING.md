# Building KAOS Manager

How to build KAOS Manager from source, run it, test it and publish a release. To just use it, download the installer from the [Releases](https://github.com/kaltekar/KAOS-Manager/releases) page and see the [README](README.MD).

## What you need

* Windows x64 and git.
* The [.NET 10 SDK](https://dotnet.microsoft.com/download).
* Visual Studio 2022 or later, or its Build Tools, with the "Desktop development with C++" workload. The engine is published with NativeAOT, which links with the C++ tools.
* Nothing else for the installer: WiX comes from NuGet (the first build needs internet).
* Python 3 with Pillow, only to regenerate images (see below).

## Project layout

| Path | Contents |
| --- | --- |
| `app/Kaos.sln` | The solution for the programs, tests and test tools |
| `app/Directory.Build.props` | Settings shared by all projects, including `Version` |
| `app/src/Kaos.Core` | Settings model and files, hotkey format and key names, the engine's pipe protocol, import of older profile files |
| `app/src/Kaos.Engine` | The engine (`KAOS-Manager.exe`, NativeAOT): client tracking, thumbnails, mouse gestures, hotkey hooks, tray, pipe server |
| `app/src/Kaos.Settings` | The settings app (`KAOS-Manager-Settings.exe`, WPF); has its own README |
| `app/tests/Kaos.Tests` | Unit tests |
| `app/tools/FakeEve` | A stand-in for an EVE client window, for testing without the game; has its own README |
| `installer/` | The MSI (WiX): `Package.wxs`, the project and the installer's bitmaps |
| `streamdeck/` | The Stream Deck plugin and the scripts that make its images and profiles |
| `assets/` | The logo and `make_icons.py`, which makes `Icon.ico`, `Icon-Suspend.ico` (in the repository root) and the logo |
| `tools/` | `build.ps1` (builds everything) and `release.ps1` (publishes a release) |
| `build.cmd`, `release.cmd` | Run those two scripts |
| `BUILDING.md` | Building from source and publishing a release |

Compatibility-sensitive names that must stay stable: the EVE process name `exefile.exe` and the `EVE - <character>` client window titles.

## Build everything

Clone the repository and run every command here from its root.

```
.\build.cmd
```

`build.cmd` runs `tools\build.ps1`. It runs the tests, publishes the engine and the settings app, packs the Stream Deck plugin and builds the installer, all into `dist\` (ignored by git, and replaced on each build):

* `dist\app\KAOS-Manager.exe` and `dist\app\KAOS-Manager-Settings.exe`, with WPF's five native `*_cor3.dll` files next to the settings exe (not bundled in it: bundled, they'd be unpacked to `%TEMP%` on each start)
* `dist\KAOS-Manager-StreamDeck-<version>.streamDeckPlugin`
* `dist\KAOS-Manager-<version>.msi`

`<version>` is `Version` from `app\Directory.Build.props`; between releases it ends in `-dev`. `.\build.cmd -SkipTests` leaves the tests out. The script adds the Visual Studio Installer folder to `PATH` for the build, because NativeAOT looks for `vswhere.exe` there.

## Tests

```
dotnet test app\Kaos.sln
```

`build.cmd` already runs them; this is the quick test-only run. The tests are in `app/tests/Kaos.Tests`. `app/tools/FakeEve` is a fake EVE client window (title `EVE - <name>`) for trying the engine without the game; see its README.

## Run from source

```
dotnet run --project app\src\Kaos.Engine
```

This starts the engine like the installed one, with the settings in `%APPDATA%\KAOS Manager`. Start the engine with `--settings-root <folder>` to use a copy of the settings instead, or to start with none (the folder is created if missing; the log stays in `%LOCALAPPDATA%\KAOS Manager\logs`): that copy has its own pipe and instance lock, so it runs next to the real one. Add `--client-exe FakeEve.exe` to have it watch fake clients instead of `exefile.exe`; start those with `dotnet run --project app\tools\FakeEve -- --name "Test Pilot"` (more in its README). Everything after `--` goes to the engine:

```
dotnet run --project app\src\Kaos.Engine -- --settings-root C:\Temp\kaos-test --client-exe FakeEve.exe
```

"Open settings" starts `KAOS-Manager-Settings.exe` from the engine's folder; without it there, it opens the settings folder instead. Run the settings app on its own, with the same `--settings-root` if the engine has one:

```
dotnet run --project app\src\Kaos.Settings -- --settings-root C:\Temp\kaos-test
```

## Testing options

The engine takes these options for testing:

| Option | Meaning |
| --- | --- |
| `--settings-root <folder>` | Use another settings folder, for testing. This copy gets its own pipe and instance lock, so it can run next to the normal one |
| `--client-exe <name>` | Treat another program as the EVE client, for testing (default `exefile.exe`). Also gets its own pipe and instance lock |

## Version

`Version` in `app\Directory.Build.props` is the version of all programs, the installer and the plugin, for example `2.0.0`. A version ending in `-dev` cannot be published. A suffix such as `-beta.1` is built and published as a pre-release; the installer and the file versions use only the numbers.

## Installer

`installer\KaosManager.Installer.wixproj` and `installer\Package.wxs` (its header comment describes what the installer does) build the MSI from the published programs and the plugin. `tools\build.ps1` runs it; it is not part of `app\Kaos.sln`. Keep the `UpgradeCode` in `Package.wxs` as it is: it is how Windows knows a new MSI replaces the old one.

## Antivirus scans

The 2.0.0 MSI, engine and settings app were scanned on VirusTotal on 2026-12-20: 0 detections (0/61, 0/69, 0/69). The sandboxes' behavior notes are expected for this app:

| Note | Cause |
| --- | --- |
| Input capture, "keylogging", mouse events, procedure hooking (engine) | The low-level keyboard and mouse hooks for hotkeys (`Kaos.Engine\Hotkeys\HookThread.cs`) |
| `obfuscated`, software packing | NativeAOT (engine) and the compressed single-file exe (settings app) |
| Credential access (engine) | The user's SID read for the instance mutex, and the profile files read |
| Drops DLLs to `%TEMP%\.net`, "executable creation", data destruction (settings app, 2.0.0) | WPF's native DLLs unpacked from the single-file exe and cleaned up after; after 2.0.0 they ship next to the exe |
| Debugger and sandbox checks, WMI, USB bus, sign-in URLs in memory, one DNS lookup | Windows Installer, the .NET runtime and Windows itself |

The MSI isn't code-signed, so SmartScreen warns until the download has reputation. Scan each release's MSI and both exes again before publishing.

## Releasing

Built files are never committed. Each version is published as a GitHub Release with the MSI and the Stream Deck plugin attached, and `release.cmd` does the whole job:

1. Raise `Version` in `app\Directory.Build.props`, commit, and stay on `main` with no uncommitted changes.
2. Run `.\release.cmd`. It checks that the tag `v<version>` and its release don't exist yet, that `main` isn't behind GitHub, and that the GitHub CLI (`gh`) is signed in to the account that owns the repository.
3. It runs `tools\build.ps1` and writes release notes to `.release\notes-v<version>.md`: the commits since the last release, download instructions, the SHA-256 of the two files and the CCP notices. The notes open in Notepad; edit them, save and close Notepad.
4. Type `publish` to push `main`, tag the commit `v<version>`, push the tag and create the release. Anything else stops without publishing.

To publish a summary written for users in place of the commit list, save it as `.release\summary-v<version>.md` before running `release.cmd`; the download instructions and SHA-256 are still added below it.

`.\release.cmd -DryRun` builds and writes the notes without publishing; it allows a `-dev` version, other branches and uncommitted changes. The script is `tools\release.ps1`; it releases to the `upstream` remote unless you pass `-Remote <name>` (for example `-Remote origin` in a plain clone).

## Images

The generated images are committed; run these only to change them. All need Python 3 with Pillow, from the repository root.

| Script | Makes |
| --- | --- |
| `python assets/make_icons.py .` | `Icon.ico`, `Icon-Suspend.ico` and `assets/logo-256.png` |
| `python installer/make_bitmaps.py` | The installer's `dialog.bmp` and `banner.bmp` |
| `python streamdeck/make_images.py` | The Stream Deck plugin's images, from the mark and `assets/logo-256.png` |
| `python streamdeck/make_tabler.py` | The plugin's symbols, `code/tabler.js`, fetched from the Tabler Icons repository (needs internet) |
| `python streamdeck/make_profiles.py` | The Stream Deck profiles the plugin ships, from the export in `streamdeck/profile-source/` |

To try the Stream Deck plugin from the repository, run `powershell -ExecutionPolicy Bypass -File streamdeck\install.ps1`: it copies the plugin into Stream Deck's plugin folder and restarts Stream Deck. More in [streamdeck/README.md](streamdeck/README.md).
