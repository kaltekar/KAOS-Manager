# Installs or updates the KAOS Manager Stream Deck plugin from this folder, then restarts Stream Deck
# (it reads plugins only when it starts). Keys already placed keep their settings.
#   powershell -ExecutionPolicy Bypass -File streamdeck\install.ps1
$ErrorActionPreference = 'Stop'

$name = 'net.kaltekar.kaosmanager.sdPlugin'
$source = Join-Path $PSScriptRoot $name
$target = Join-Path $env:APPDATA "Elgato\StreamDeck\Plugins\$name"

$deck = Get-Process StreamDeck -ErrorAction SilentlyContinue
$exe = if ($deck) { $deck[0].Path } else { Join-Path $env:ProgramFiles 'Elgato\StreamDeck\StreamDeck.exe' }
if ($deck) {
    $deck | Stop-Process
    $deck | Wait-Process -Timeout 20 -ErrorAction SilentlyContinue
    # The plugin's Node process can outlive Stream Deck for a moment and keep its files open
    Start-Sleep -Seconds 2
}

if (Test-Path $target) { Remove-Item $target -Recurse -Force }
# The test builds' plugin from before the rename (never released)
$old = Join-Path $env:APPDATA 'Elgato\StreamDeck\Plugins\com.kaltekar.evealtpreview.sdPlugin'
if (Test-Path $old) { Remove-Item $old -Recurse -Force }
Copy-Item $source $target -Recurse
# The plugin writes its log here when run from the repository; an installed copy starts its own
Remove-Item (Join-Path $target 'logs') -Recurse -Force -ErrorAction SilentlyContinue

Start-Process $exe
Write-Output "Installed to $target and restarted Stream Deck."
