<#
.SYNOPSIS
  Installs EVE-ALT Preview for the current user, like a normal app. No admin rights needed.

.DESCRIPTION
  - Copies EVE-ALT-Preview.exe, and this script for uninstalling, to %LOCALAPPDATA%\Programs\EVE-ALT Preview.
  - Adds the Start menu shortcut "EVE-ALT Preview".
  - Lists the app in Settings > Apps > Installed apps, with its version and an Uninstall button.
  - Settings live in %APPDATA%\EVE-ALT Preview. The app copies them there itself from a profiles folder next to
    an older exe; use -ImportProfiles when the old copy is somewhere else.
  Run it again after building a new exe to update. A running EVE-ALT Preview is closed first and started again
  after (unless -NoStart).

.PARAMETER Exe
  The exe to install. Default: EVE-ALT-Preview.exe next to this script (what build.cmd makes).
.PARAMETER ImportProfiles
  A profiles folder from an older copy (versions up to 1.5.0 kept it next to the exe). Copied to
  %APPDATA%\EVE-ALT Preview\profiles only if that has no profiles yet; the old folder is left as it is.
.PARAMETER NoStart
  Don't start EVE-ALT Preview after installing, even if it was running.
.PARAMETER Uninstall
  Removes the app, its shortcut and its Installed apps entry. Settings in %APPDATA% are kept.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\Install.ps1
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\Install.ps1 -ImportProfiles "$env:USERPROFILE\OneDrive\Apps\EveALTPreview\profiles"
#>
param(
    [string]$Exe,
    [string]$ImportProfiles,
    [switch]$NoStart,
    [switch]$Uninstall
)
$ErrorActionPreference = 'Stop'

$name     = 'EVE-ALT Preview'
$exeName  = 'EVE-ALT-Preview.exe'
$dir      = Join-Path $env:LOCALAPPDATA "Programs\$name"
$target   = Join-Path $dir $exeName
$lnk      = Join-Path ([Environment]::GetFolderPath('Programs')) "$name.lnk"
$key      = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\EVE-ALT-Preview'
$profiles = Join-Path $env:APPDATA "$name\profiles"

# Closes every running EVE-ALT Preview (any copy: two copies would fight over the thumbnails and hotkeys).
# Returns whether one was running.
function Stop-App {
    $p = @(Get-Process -Name ([IO.Path]::GetFileNameWithoutExtension($exeName)) -ErrorAction SilentlyContinue)
    if (-not $p) { return $false }
    $p | ForEach-Object { [void]$_.CloseMainWindow() }
    $p | Stop-Process -Force -ErrorAction SilentlyContinue
    $p | ForEach-Object { try { $_.WaitForExit(5000) | Out-Null } catch { } }
    $true
}

if ($Uninstall) {
    Set-Location $env:TEMP
    [void](Stop-App)
    Remove-Item -LiteralPath $lnk -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $key -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "$name removed. Settings are kept in $(Split-Path $profiles)."
    return
}

if (-not $Exe) { $Exe = Join-Path $PSScriptRoot $exeName }
if (-not (Test-Path -LiteralPath $Exe)) { throw "$Exe not found. Build it first (build.cmd), or pass -Exe." }
$Exe = (Resolve-Path -LiteralPath $Exe).Path
$version = (Get-Item -LiteralPath $Exe).VersionInfo.ProductVersion

$wasRunning = Stop-App

if ($ImportProfiles) {
    if (-not (Test-Path -LiteralPath $ImportProfiles -PathType Container)) { throw "$ImportProfiles is not a folder." }
    if (Test-Path -LiteralPath $profiles) {
        Write-Warning "$profiles already exists: profiles not imported (nothing overwritten)."
    } else {
        New-Item -ItemType Directory -Force -Path (Split-Path $profiles) | Out-Null
        Copy-Item -LiteralPath $ImportProfiles -Destination $profiles -Recurse
        Write-Host "Profiles copied from $ImportProfiles to $profiles."
    }
}

New-Item -ItemType Directory -Force -Path $dir | Out-Null
if ($Exe -ne $target) { Copy-Item -LiteralPath $Exe -Destination $target -Force }
if ($PSCommandPath -ne (Join-Path $dir 'Install.ps1')) { Copy-Item -LiteralPath $PSCommandPath -Destination (Join-Path $dir 'Install.ps1') -Force }

$sh = New-Object -ComObject WScript.Shell
$l = $sh.CreateShortcut($lnk)
$l.TargetPath = $target
$l.WorkingDirectory = $dir
$l.Description = "$name - Alt Locator Tool"
$l.Save()

$ps = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$un = '"{0}" -NoProfile -ExecutionPolicy Bypass -File "{1}" -Uninstall' -f $ps, (Join-Path $dir 'Install.ps1')
New-Item -Path $key -Force | Out-Null
$values = [ordered]@{
    DisplayName = $name; DisplayVersion = $version; Publisher = 'Kaltekar'; DisplayIcon = "$target,0"
    InstallLocation = $dir; UninstallString = $un; QuietUninstallString = $un
    URLInfoAbout = 'https://github.com/kaltekar/EVE-ALT-Preview'
}
foreach ($n in $values.Keys) { New-ItemProperty -Path $key -Name $n -Value $values[$n] -PropertyType String -Force | Out-Null }
foreach ($n in 'NoModify', 'NoRepair') { New-ItemProperty -Path $key -Name $n -Value 1 -PropertyType DWord -Force | Out-Null }
$kb = [int][Math]::Ceiling((Get-ChildItem -LiteralPath $dir -File | Measure-Object Length -Sum).Sum / 1KB)
New-ItemProperty -Path $key -Name 'EstimatedSize' -Value $kb -PropertyType DWord -Force | Out-Null

Write-Host "$name $version installed to $dir."
if ($wasRunning -and -not $NoStart) { Start-Process -FilePath $target -WorkingDirectory $dir }
