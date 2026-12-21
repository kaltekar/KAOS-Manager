# FakeEve

A small Windows Forms app that stands in for an EVE Online client window. Use it to test
programs that show live thumbnails of EVE windows or switch between them, without the game running.

Each window shows the character name (or "Character select"), a live clock, a counter that
goes up 10 times a second, its client size, whether it has focus, and the last key or mouse button it received. The window title is
exactly `EVE` or `EVE - <name>`, the same as the real client.

## Command-line options

All are optional.

| Option | Meaning |
| --- | --- |
| `--name "<character>"` | Character name. Default `Test Pilot`. |
| `--select-seconds <n>` | Start at character select (title `EVE`), then after n seconds change the title to `EVE - <name>`. Default 0 = start logged in. |
| `--color <#RRGGBB>` | Background color. Default: picked from a fixed palette by hashing the name. |
| `--x <px> --y <px>` | Window position. Default 200, 200. |
| `--w <px> --h <px>` | Client (content) size. Default 800 x 450. |
| `--logout-after <n>` | After n seconds logged in, set the title back to `EVE`. Default: never. |
| `--key-log <file>` | Append every key and mouse button the window receives to this file, one line each with the time and the name (left and right buttons: both press and release). The last one is also shown in the window. For checking that a blocked hotkey never reached the client. |

Unknown options are ignored, and bad values fall back to the defaults.

## Example

Start three fake clients from the repo root in PowerShell:

```powershell
$exe = 'app\tools\FakeEve\bin\Debug\net10.0-windows\FakeEve.exe'
Start-Process $exe -ArgumentList '--name "Alt One" --x 0 --y 0'
Start-Process $exe -ArgumentList '--name "Alt Two" --x 820 --y 0'
Start-Process $exe -ArgumentList '--name "Alt Three" --x 0 --y 470 --select-seconds 5'
```

Build first with `dotnet build app\tools\FakeEve`.
