# Downloads the pinned AutoHotkey and Ahk2Exe releases that build.cmd uses into .tools\ in the
# repository, checking each download against its SHA-256 before unpacking it. Safe to run again:
# tools already at the pinned version are left alone. Use -Force to fetch them again.
#
#   powershell -ExecutionPolicy Bypass -File tools\get-build-tools.ps1 [-Force]
#
# To move to newer versions, change Version, Url and Sha256 below. GitHub shows each release
# asset's SHA-256 on its release page.
param([switch]$Force)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # the progress bar makes Invoke-WebRequest very slow in 5.1

$Root = Split-Path -Parent $PSScriptRoot
$ToolsDir = Join-Path $Root '.tools'

$Tools = @(
    @{
        Name    = 'AutoHotkey'
        Version = '2.0.30'
        Url     = 'https://github.com/AutoHotkey/AutoHotkey/releases/download/v2.0.30/AutoHotkey_2.0.30.zip'
        Sha256  = '1e0ece7ecb2d5646e55758150472677996a57f9db5c83d2996d8b47b9e2f31a4'
        Exe     = 'AutoHotkey64.exe'
    },
    @{
        Name    = 'Ahk2Exe'
        Version = '1.1.37.02a2'
        Url     = 'https://github.com/AutoHotkey/Ahk2Exe/releases/download/Ahk2Exe1.1.37.02a2/Ahk2Exe1.1.37.02a2.zip'
        Sha256  = 'c29b8c3a5124850d79fc9e66e2ca79677c377d7f31631ad3022ba159c5d9e3be'
        Exe     = 'Ahk2Exe.exe'
    }
)

[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
New-Item -ItemType Directory -Force $ToolsDir | Out-Null

foreach ($t in $Tools) {
    $Dir = Join-Path $ToolsDir $t.Name
    $Exe = Join-Path $Dir $t.Exe
    $Stamp = Join-Path $Dir 'version.txt'
    if (-not $Force -and (Test-Path $Exe) -and (Test-Path $Stamp) -and ((Get-Content $Stamp -Raw).Trim() -eq $t.Version)) {
        Write-Host "$($t.Name) $($t.Version) is already in $Dir"
        continue
    }

    $Zip = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetFileName($t.Url))
    Write-Host "Downloading $($t.Name) $($t.Version) from $($t.Url)"
    Invoke-WebRequest -Uri $t.Url -OutFile $Zip -UseBasicParsing
    $Hash = (Get-FileHash -Algorithm SHA256 $Zip).Hash.ToLower()
    if ($Hash -ne $t.Sha256) {
        Remove-Item $Zip -Force
        throw "$($t.Name): the download's SHA-256 is $Hash, expected $($t.Sha256). Nothing was installed."
    }

    if (Test-Path $Dir) { Remove-Item $Dir -Recurse -Force }
    Expand-Archive -Path $Zip -DestinationPath $Dir
    Remove-Item $Zip -Force
    if (-not (Test-Path $Exe)) { throw "$($t.Name): $($t.Exe) wasn't in the download." }
    Set-Content -Path $Stamp -Value $t.Version -Encoding ASCII
    Write-Host "$($t.Name) $($t.Version) is ready in $Dir"
}
