# Publishes a GitHub Release of KAOS Manager: builds everything (tools\build.ps1), writes release notes, tags the
# commit and creates the Release with the installer and the Stream Deck plugin attached. Built files are never
# committed.
#
#   release.cmd            build, review the notes, then publish after you type "publish"
#   release.cmd -DryRun    build and write the notes only; nothing is tagged, pushed or published
#
# The version is Version in app\Directory.Build.props and the tag is v<version>, so raise it before each release.
# A version with a suffix (2.1.0-beta.1) is published as a pre-release; one ending in -dev isn't published.
# Needs the GitHub CLI (gh), signed in to the account that owns the repository.
param(
    [switch]$DryRun,
    [string]$Remote = 'upstream' # the git remote of your GitHub repository
)
# Not 'Stop': Windows PowerShell 5.1 turns anything a native command writes to stderr (git's progress
# messages, for example) into an error. Each command's exit code is checked instead
$ErrorActionPreference = 'Continue'
$Root = Split-Path -Parent $PSScriptRoot
Set-Location $Root

function Fail($Message) { Write-Host "`n$Message" -ForegroundColor Red; exit 1 }
function Run-Git {
    $out = & git.exe @args 2>&1 | ForEach-Object { "$_" }
    if ($LASTEXITCODE) { Fail "git $($args -join ' ') failed:`n$($out -join "`n")" }
    $out
}

# Version and tag
$Version = ([xml](Get-Content (Join-Path $Root 'app\Directory.Build.props'))).Project.PropertyGroup.Version
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$') { Fail "Version '$Version' in app\Directory.Build.props isn't like 2.0.0 or 2.1.0-beta.1." }
$PreRelease = $Version.Contains('-')
if ($Version -like '*-dev*' -and -not $DryRun) { Fail "Version $Version is a development version. Set the release version in app\Directory.Build.props first." }
$Tag = "v$Version"

# Repository on GitHub, from the remote's URL
$Url = Run-Git remote get-url $Remote
if ($Url -notmatch 'github\.com[:/](.+?)(\.git)?$') { Fail "Remote '$Remote' isn't a GitHub repository: $Url" }
$Repo = $Matches[1]
Write-Host "Releasing KAOS Manager $Tag to $Repo$(if ($PreRelease) { ' (pre-release)' })"

# Checks before anything is built or changed
$Branch = Run-Git branch --show-current
if ($Branch -ne 'main' -and -not $DryRun) { Fail 'Switch to the main branch first.' }
if (Run-Git status --porcelain --untracked-files=no) {
    if (-not $DryRun) { Fail 'There are uncommitted changes. Commit or stash them first.' }
    Write-Host 'There are uncommitted changes; the dry run builds them, a real run would stop here.' -ForegroundColor Yellow
}
Run-Git fetch $Remote --tags | Out-Null
$RemoteMain = Run-Git ls-remote --heads $Remote main
if ($RemoteMain -and (Run-Git rev-list --count "HEAD..$Remote/main" | Where-Object { $_ -ne '0' })) { Fail "$Remote/main has commits that this branch doesn't. Pull them first." }
if (& git.exe rev-parse -q --verify "refs/tags/$Tag") { Fail "Tag $Tag already exists. Raise Version in app\Directory.Build.props for a new release." }
if (Run-Git ls-remote --tags $Remote "refs/tags/$Tag") { Fail "Tag $Tag already exists on $Remote." }
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { Fail 'The GitHub CLI (gh) is needed: https://cli.github.com' }
& gh auth status *> $null
if ($LASTEXITCODE) { Fail 'The GitHub CLI isn''t signed in. Run: gh auth login' }
& gh release view $Tag --repo $Repo *> $null
if (-not $LASTEXITCODE) { Fail "A release $Tag already exists on $Repo." }
$Me = (& gh api user --jq .login).Trim()
if ($Repo -notlike "$Me/*") { Fail "gh is signed in as $Me, but the repository is $Repo." }

# Commits since the last release (or since the fork, for the first one)
$Prev = & git.exe describe --tags --abbrev=0 --match 'v2.*' 2>$null
if ($LASTEXITCODE -or -not $Prev) { $Prev = if ($RemoteMain) { Run-Git merge-base HEAD "$Remote/main" } else { $null } }
$Changes = if ($Prev) { Run-Git log --no-merges --format='- %s' "$Prev..HEAD" } else { Run-Git log --no-merges --format='- %s' -20 }
if (-not $Changes) { Fail "No commits since $Prev." }

# Build: tests, programs, plugin, installer
Write-Host "`nBuilding..."
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'build.ps1') | Out-Host
if ($LASTEXITCODE) { Fail 'The build failed.' }
$Dist = Join-Path $Root 'dist'
$Msi = Join-Path $Dist "KAOS-Manager-$Version.msi"
$Plugin = Join-Path $Dist "KAOS-Manager-StreamDeck-$Version.streamDeckPlugin"
foreach ($file in $Msi, $Plugin) { if (-not (Test-Path $file)) { Fail "The build made no $file." } }
$MsiHash = (Get-FileHash -Algorithm SHA256 $Msi).Hash.ToLower()
$PluginHash = (Get-FileHash -Algorithm SHA256 $Plugin).Hash.ToLower()
$MsiName = Split-Path -Leaf $Msi
$PluginName = Split-Path -Leaf $Plugin

# Release notes, kept in .release\ (ignored by git)
$NotesDir = Join-Path $Root '.release'
New-Item -ItemType Directory -Force $NotesDir | Out-Null
$Notes = Join-Path $NotesDir "notes-$Tag.md"
# A summary written for users, if there is one, replaces the list of commits
$Summary = Join-Path $NotesDir "summary-$Tag.md"
if (Test-Path $Summary) { Write-Host "Using the summary in .release\summary-$Tag.md for the notes." }
$Body = if (Test-Path $Summary) { (Get-Content $Summary -Raw -Encoding UTF8).TrimEnd() } else { @('## Changes', '', ($Changes -join "`r`n")) -join "`r`n" }
$Text = @(
    $Body
    ''
    '## Download'
    ''
    "- ``$MsiName``: the installer. It installs for your Windows account only (no administrator rights), and updates an installed KAOS Manager in place, keeping your profiles."
    "- ``$PluginName``: the Stream Deck plugin. The installer already installs it when you use Stream Deck; open this file only to install it on its own."
    ''
    '| File | SHA-256 |'
    '| --- | --- |'
    "| ``$MsiName`` | ``$MsiHash`` |"
    "| ``$PluginName`` | ``$PluginHash`` |"
    ''
    # CCP's Developer License Agreement asks for these two notices
    '© 2014 CCP hf. All rights reserved. "EVE", "EVE Online", "CCP", and all related logos and images are trademarks or registered trademarks of CCP hf.'
    ''
    'This material is used with limited permission of CCP Games. No official affiliation or endorsement by CCP Games is stated or implied.'
) -join "`r`n"
[IO.File]::WriteAllText($Notes, $Text + "`r`n", (New-Object Text.UTF8Encoding $false)) # no BOM
Write-Host "`nRelease notes: $Notes"

if ($DryRun) {
    Get-Content $Notes -Encoding UTF8 | Out-Host
    Write-Host "`nDry run: nothing was tagged, pushed or published."
    Write-Host "A real run would push main to $Remote, tag $Tag on $(Run-Git rev-parse --short HEAD), push the tag and create the release with $MsiName and $PluginName."
    exit 0
}

Write-Host 'Opening the notes in Notepad. Edit them, save, and close Notepad to continue.'
Start-Process notepad.exe -ArgumentList "`"$Notes`"" -Wait
Get-Content $Notes -Encoding UTF8 | Out-Host
$Answer = "$(Read-Host "`nType publish to push main, tag $Tag and publish the release on $Repo")".Trim()
if ($Answer -ne 'publish') { Write-Host "Stopped: you typed '$Answer'. Nothing was published."; exit 1 }

Run-Git push $Remote main | Out-Host
Run-Git tag -a $Tag -m "KAOS Manager $Tag"
Run-Git push $Remote "refs/tags/$Tag" | Out-Host
$ghArgs = @('release', 'create', $Tag, $Msi, $Plugin, '--repo', $Repo, '--title', "KAOS Manager $Tag", '--notes-file', $Notes, '--verify-tag')
if ($PreRelease) { $ghArgs += '--prerelease' }
& gh @ghArgs
if ($LASTEXITCODE) { Fail "Creating the release failed. The tag $Tag is pushed; fix the problem and run: gh $($ghArgs -join ' ')" }
Write-Host "`nPublished: https://github.com/$Repo/releases/tag/$Tag" -ForegroundColor Green
