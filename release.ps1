<#
.SYNOPSIS
    Publishes a new Network Switcher Widget release following SemVer.

.DESCRIPTION
    Updates <Version> in WidgetNetworkSwitcher.csproj and MyAppVersion in
    installer.iss, commits the bump, creates the annotated tag vX.Y.Z and
    pushes everything. The pushed tag triggers .github/workflows/release.yml,
    which builds the installer and creates the GitHub Release.

.PARAMETER Version
    Semantic version in MAJOR.MINOR.PATCH form, for example 1.2.0.

.PARAMETER Branch
    Branch to push. Defaults to master.

.PARAMETER SkipPush
    Only create the commit and tag locally.

.EXAMPLE
    .\release.ps1 1.2.0

.EXAMPLE
    .\release.ps1 1.2.1 -SkipPush
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [ValidatePattern('^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$')]
    [string]$Version,

    [string]$Branch = 'master',

    [switch]$SkipPush
)

# Git writes harmless warnings (e.g. LF/CRLF conversion) to stderr; Windows
# PowerShell would turn those into terminating errors under 'Stop'. Errors are
# detected explicitly through $LASTEXITCODE instead.
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $root
try {
    if (-not (Test-Path (Join-Path $root '.git'))) {
        throw 'Run this script from the repository root.'
    }
    if ((git status --porcelain)) {
        throw 'The working tree is not clean. Commit or stash your changes first.'
    }

    $tag = "v$Version"
    $existing = git tag --list $tag
    if ($existing) { throw "Tag $tag already exists." }

    # 1. Single source of truth: <Version> in the project file.
    $csproj = Get-ChildItem -Filter *.csproj | Select-Object -First 1
    if (-not $csproj) { throw 'Project file not found.' }
    $text = [IO.File]::ReadAllText($csproj.FullName)
    $versionMatch = [regex]::Match($text, '<Version>[^<]+</Version>')
    if (-not $versionMatch.Success) { throw "Could not find <Version> in $($csproj.Name)." }
    $updated = $text.Substring(0, $versionMatch.Index) + "<Version>$Version</Version>" +
               $text.Substring($versionMatch.Index + $versionMatch.Length)
    if ($updated -ne $text) {
        [IO.File]::WriteAllText($csproj.FullName, $updated, (New-Object Text.UTF8Encoding($false)))
    }

    # 2. Keep the local installer default in sync (CI overrides it with /D).
    $issPath = Join-Path $root 'installer.iss'
    $iss = [IO.File]::ReadAllText($issPath)
    $issMatch = [regex]::Match($iss, '(?m)^(\s*#define\s+MyAppVersion\s+")[^"]+(")')
    if (-not $issMatch.Success) { throw 'Could not find MyAppVersion in installer.iss.' }
    $issUpdated = $iss.Substring(0, $issMatch.Index) +
                  $issMatch.Groups[1].Value + $Version + $issMatch.Groups[2].Value +
                  $iss.Substring($issMatch.Index + $issMatch.Length)
    if ($issUpdated -ne $iss) {
        [IO.File]::WriteAllText($issPath, $issUpdated, (New-Object Text.UTF8Encoding($false)))
    }

    # 3. Commit and tag.
    git add $csproj.FullName $issPath 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'git add failed.' }

    git diff --cached --quiet 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) {
        git commit -m "Release $tag" 2>&1 | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'git commit failed.' }
    }

    git tag -a $tag -m "Network Switcher Widget $tag" 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not create tag $tag." }

    if ($SkipPush) {
        Write-Host "Created commit and tag $tag locally (not pushed)." -ForegroundColor Yellow
    }
    else {
        git push origin $Branch 2>&1 | ForEach-Object { Write-Host $_ }
        if ($LASTEXITCODE -ne 0) { throw "Could not push $Branch." }

        git push origin $tag 2>&1 | ForEach-Object { Write-Host $_ }
        if ($LASTEXITCODE -ne 0) { throw "Could not push $tag." }

        Write-Host "Pushed $tag. GitHub Actions is building and publishing the release." -ForegroundColor Green
    }
}
finally {
    Pop-Location
}
