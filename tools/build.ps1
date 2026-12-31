# Builds everything a release ships, into dist\ (ignored by git):
#   dist\app\KAOS-Manager.exe, dist\app\KAOS-Manager-Settings.exe     the published programs (and WPF's *_cor3.dll)
#   dist\KAOS-Manager-StreamDeck-<version>.streamDeckPlugin            the Stream Deck plugin
#   dist\KAOS-Manager-<version>.msi                                    the installer (both programs and the plugin)
#
#   build.cmd                 or: powershell -ExecutionPolicy Bypass -File tools\build.ps1
#   build.cmd -SkipTests      without running the tests first
#
# The version is Version in app\Directory.Build.props. Needs the .NET 10 SDK and the C++ build tools that
# NativeAOT uses (Visual Studio or its Build Tools); WiX comes from NuGet.
param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$Dist = Join-Path $Root 'dist'

function Fail($Message) { Write-Host "`n$Message" -ForegroundColor Red; exit 1 }
function Invoke-Dotnet {
    & dotnet @args | Out-Host
    if ($LASTEXITCODE) { Fail "dotnet $($args[0]) failed." }
}

# Version: "2.0.0" or "2.0.0-beta.1"; the numeric part is what Windows and Stream Deck see
$Version = ([xml](Get-Content (Join-Path $Root 'app\Directory.Build.props'))).Project.PropertyGroup.Version
if ($Version -notmatch '^(\d+\.\d+\.\d+)') { Fail "Version '$Version' in app\Directory.Build.props isn't like 2.0.0." }
$Numeric = $Matches[1]
Write-Host "Building KAOS Manager $Version"

# NativeAOT finds the C++ tools with vswhere, which lives in the Visual Studio Installer folder
$Installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if ((Test-Path $Installer) -and ($env:PATH -notlike "*$Installer*")) { $env:PATH += ";$Installer" }

if (Test-Path $Dist) { Remove-Item $Dist -Recurse -Force }
New-Item -ItemType Directory -Force (Join-Path $Dist 'app') | Out-Null

if (-not $SkipTests) {
    Write-Host "`nTesting..."
    Invoke-Dotnet test (Join-Path $Root 'app\Kaos.sln') -c Release --nologo -v q
}

Write-Host "`nPublishing the engine and the settings app..."
$App = Join-Path $Dist 'app'
Invoke-Dotnet publish (Join-Path $Root 'app\src\Kaos.Engine') -c Release -r win-x64 -o $App --nologo -v q
Invoke-Dotnet publish (Join-Path $Root 'app\src\Kaos.Settings') -p:PublishProfile=win-x64 -o $App --nologo -v q
# WPF's native DLLs ship next to the settings exe (see its publish profile); installer\Package.wxs lists them
$NativeDlls = 'D3DCompiler_47_cor3.dll', 'PenImc_cor3.dll', 'PresentationNative_cor3.dll', 'vcruntime140_cor3.dll', 'wpfgfx_cor3.dll'
$found = @(Get-ChildItem $App -Filter '*.dll' | ForEach-Object Name | Sort-Object)
if (Compare-Object $found ($NativeDlls | Sort-Object)) { Fail "The settings app's native DLLs changed: $($found -join ', '). Update `$NativeDlls here and the Settings component in installer\Package.wxs." }
Get-ChildItem $App -Exclude (@('KAOS-Manager.exe', 'KAOS-Manager-Settings.exe') + $NativeDlls) | Remove-Item -Recurse -Force
foreach ($exe in 'KAOS-Manager.exe', 'KAOS-Manager-Settings.exe') {
    $v = (Get-Item (Join-Path $App $exe)).VersionInfo.FileVersion
    if ($v -ne "$Numeric.0") { Fail "$exe has version $v, expected $Numeric.0." }
}

# The plugin: a zip of the .sdPlugin folder (the folder itself at the top), with the manifest's version set to
# this version. Its log folder, if it ran from the repository, stays out.
Write-Host "`nPacking the Stream Deck plugin..."
$PluginName = 'net.kaltekar.kaosmanager.sdPlugin'
$PluginSource = Join-Path $Root "streamdeck\$PluginName"
$Plugin = Join-Path $Dist "KAOS-Manager-StreamDeck-$Version.streamDeckPlugin"
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::Open($Plugin, 'Create')
try {
    Get-ChildItem $PluginSource -Recurse -File | Where-Object { $_.FullName -notlike (Join-Path $PluginSource 'logs\*') } | ForEach-Object {
        $relative = $_.FullName.Substring($PluginSource.Length + 1).Replace('\', '/')
        $entry = $zip.CreateEntry("$PluginName/$relative", 'Optimal')
        $out = $entry.Open()
        try {
            if ($relative -eq 'manifest.json') {
                # Only the top-level Version: Nodejs.Version is the Node.js release Stream Deck runs the plugin with
                $json = [IO.File]::ReadAllText($_.FullName) -replace '(?m)^  "Version":\s*"[^"]*"', "  `"Version`": `"$Numeric.0`""
                if ($json -notmatch '"Nodejs":\s*\{\s*"Version":\s*"\d+"') { Fail 'The plugin manifest lost its Nodejs Version.' }
                $bytes = (New-Object Text.UTF8Encoding $false).GetBytes($json)
                $out.Write($bytes, 0, $bytes.Length)
            } else {
                $in = [IO.File]::OpenRead($_.FullName)
                try { $in.CopyTo($out) } finally { $in.Dispose() }
            }
        } finally { $out.Dispose() }
    }
} finally { $zip.Dispose() }
# Unpacked again for the installer, which installs exactly the files that were packed
$PluginUnpacked = Join-Path $Root 'installer\obj\plugin'
if (Test-Path $PluginUnpacked) { Remove-Item $PluginUnpacked -Recurse -Force }
[IO.Compression.ZipFile]::ExtractToDirectory($Plugin, $PluginUnpacked)

Write-Host "`nBuilding the installer..."
Invoke-Dotnet build (Join-Path $Root 'installer\KaosManager.Installer.wixproj') -c Release --nologo -v q "-p:AppDir=$App" "-p:PluginPath=$Plugin" "-p:PluginDir=$(Join-Path $PluginUnpacked $PluginName)" "-p:ProductVersion=$Numeric"
$Msi = Join-Path $Dist "KAOS-Manager-$Version.msi"
Copy-Item (Join-Path $Root 'installer\bin\Release\KAOS-Manager.msi') $Msi

Write-Host "`nBuilt:" -ForegroundColor Green
Get-ChildItem $Dist -File -Recurse | ForEach-Object { "  {0}  ({1:N1} MB)" -f $_.FullName.Substring($Root.Length + 1), ($_.Length / 1MB) }
