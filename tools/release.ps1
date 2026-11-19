# Publishes a GitHub Release of EVE-ALT Preview: builds the exe, writes release notes, tags the
# commit and creates the Release with EVE-ALT-Preview.exe attached, the same way EVE-X Preview's
# releases are made (the exe is never committed).
#
#   release.cmd            build, review the notes, then publish after you type "publish"
#   release.cmd -DryRun    build and write the notes only; nothing is tagged, pushed or published
#
# The version comes from APP_VERSION in Main.ahk and the tag is v<version>, so raise APP_VERSION
# before each release. Needs the GitHub CLI (gh), signed in to the account that owns the repository.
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
$m = Select-String -Path 'Main.ahk' -Pattern '^APP_VERSION\s*:=\s*"([^"]+)"' | Select-Object -First 1
if (-not $m) { Fail 'APP_VERSION not found in Main.ahk.' }
$Version = $m.Matches[0].Groups[1].Value
$Tag = "v$Version"

# Repository on GitHub, from the remote's URL
$Url = Run-Git remote get-url $Remote
if ($Url -notmatch 'github\.com[:/](.+?)(\.git)?$') { Fail "Remote '$Remote' isn't a GitHub repository: $Url" }
$Repo = $Matches[1]
Write-Host "Releasing EVE-ALT Preview $Tag to $Repo"

# Checks before anything is built or changed
if ((Run-Git branch --show-current) -ne 'main') { Fail 'Switch to the main branch first.' }
if (Run-Git status --porcelain --untracked-files=no) { Fail 'There are uncommitted changes. Commit or stash them first.' }
Run-Git fetch $Remote --tags | Out-Null
if (Run-Git rev-list --count "HEAD..$Remote/main" | Where-Object { $_ -ne '0' }) { Fail "$Remote/main has commits that main doesn't. Pull them first." }
if (& git.exe rev-parse -q --verify "refs/tags/$Tag") { Fail "Tag $Tag already exists. Raise APP_VERSION in Main.ahk for a new release." }
if ($Url -and (Run-Git ls-remote --tags $Remote "refs/tags/$Tag")) { Fail "Tag $Tag already exists on $Remote." }
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { Fail 'The GitHub CLI (gh) is needed: https://cli.github.com' }
& gh auth status *> $null
if ($LASTEXITCODE) { Fail 'The GitHub CLI isn''t signed in. Run: gh auth login' }
& gh release view $Tag --repo $Repo *> $null
if (-not $LASTEXITCODE) { Fail "A release $Tag already exists on $Repo." }
$Me = (& gh api user --jq .login).Trim()
if ($Repo -notlike "$Me/*") { Fail "gh is signed in as $Me, but the repository is $Repo." }

# Commits since the last release (or since the fork, for the first one)
$Prev = & git.exe describe --tags --abbrev=0 2>$null
if ($LASTEXITCODE -or -not $Prev) { $Prev = Run-Git merge-base HEAD "$Remote/main" }
$Changes = Run-Git log --no-merges --format='- %s' "$Prev..HEAD"
if (-not $Changes) { Fail "No commits since $Prev." }

# Build and check the exe
Write-Host "`nBuilding..."
& "$Root\build.cmd" nopause | Out-Host
if ($LASTEXITCODE) { Fail 'The build failed.' }
$Exe = Join-Path $Root 'EVE-ALT-Preview.exe'
$ExeVersion = (Get-Item $Exe).VersionInfo.FileVersion
if ($ExeVersion -ne $Version) { Fail "The exe's version is $ExeVersion, expected $Version." }
$Hash = (Get-FileHash -Algorithm SHA256 $Exe).Hash.ToLower()

# Release notes, kept in .release\ (ignored by git)
$NotesDir = Join-Path $Root '.release'
New-Item -ItemType Directory -Force $NotesDir | Out-Null
if (Test-Path (Join-Path $NotesDir "summary-$Tag.md")) { Write-Host "Using the summary in .release\summary-$Tag.md for the notes." }
$Notes = Join-Path $NotesDir "notes-$Tag.md"
# A summary written for users, if there is one, replaces the list of commits
$Summary = Join-Path $NotesDir "summary-$Tag.md"
$Body = if (Test-Path $Summary) { (Get-Content $Summary -Raw -Encoding UTF8).TrimEnd() } else { @('## Changes', '', $Changes) -join "`r`n" }
$Text = @(
    $Body
    ''
    '## Download'
    ''
    'Download `EVE-ALT-Preview.exe` below and put it in its own folder (not under Program Files). It keeps its settings in a `profiles` folder next to itself.'
    ''
    "SHA-256 of ``EVE-ALT-Preview.exe``: ``$Hash``"
) -join "`r`n"
[IO.File]::WriteAllText($Notes, $Text + "`r`n", (New-Object Text.UTF8Encoding $false)) # no BOM
Write-Host "`nRelease notes: $Notes"

if ($DryRun) {
    Get-Content $Notes | Out-Host
    Write-Host "`nDry run: nothing was tagged, pushed or published."
    Write-Host "A real run would push main to $Remote, tag $Tag on $(Run-Git rev-parse --short HEAD), push the tag and create the release with the exe."
    exit 0
}

Write-Host 'Opening the notes in Notepad. Edit them, save, and close Notepad to continue.'
Start-Process notepad.exe -ArgumentList "`"$Notes`"" -Wait
Get-Content $Notes | Out-Host
$Answer = "$(Read-Host "`nType publish to push main, tag $Tag and publish the release on $Repo")".Trim()
if ($Answer -ne 'publish') { Write-Host "Stopped: you typed '$Answer'. Nothing was published."; exit 1 }

Run-Git push $Remote main | Out-Host
Run-Git tag -a $Tag -m "EVE-ALT Preview $Tag"
Run-Git push $Remote "refs/tags/$Tag" | Out-Host
& gh release create $Tag $Exe --repo $Repo --title "EVE-ALT Preview $Tag" --notes-file $Notes --verify-tag
if ($LASTEXITCODE) { Fail "Creating the release failed. The tag $Tag is pushed; fix the problem and run: gh release create $Tag `"$Exe`" --repo $Repo --title `"EVE-ALT Preview $Tag`" --notes-file `"$Notes`" --verify-tag" }
Write-Host "`nPublished: https://github.com/$Repo/releases/tag/$Tag" -ForegroundColor Green
