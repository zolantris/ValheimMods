[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$ModFolder,
    [string]$Version,
    [string]$Channel,
    [ValidateSet("", "patch", "minor", "major")]
    [string]$Bump = "",
    [switch]$ForceUpdate,
    [switch]$DryRun,
    [switch]$SkipBuild,
    [switch]$SkipCompile,
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "mod-common.ps1")

if ($ExtraArgs) {
    foreach ($arg in $ExtraArgs) {
        switch ($arg.ToLowerInvariant()) {
            "--force-update" { $ForceUpdate = $true }
            "-force-update"  { $ForceUpdate = $true }
            "-u"             { $ForceUpdate = $true }
            "--update"       { $ForceUpdate = $true }
            "--dry-run"      { $DryRun = $true }
            "-dry-run"       { $DryRun = $true }
            "--skip-build"   { $SkipBuild = $true }
            "--skip-compile" { $SkipCompile = $true }
            default          { throw "Unknown argument: '$arg'" }
        }
    }
}

$repoRoot = Get-ValheimRepoRoot -AnchorDir $PSScriptRoot
$mod = Resolve-ValheimMod -InputMod $ModFolder -RepoRoot $repoRoot
$modSyncCfg = Get-ModSyncConfig -RepoRoot $repoRoot

if (-not $DryRun -and -not (Get-Command gh -ErrorAction SilentlyContinue)) {
    throw "GitHub CLI ('gh') is required to publish releases. Install it from https://cli.github.com/ and run 'gh auth login'."
}

$modName = $mod.ModName

# Resolve / optionally bump version
$effVersion = if (-not [string]::IsNullOrWhiteSpace($Version)) { $Version.Trim() } else { $mod.Version }
$effChannel = if (-not [string]::IsNullOrWhiteSpace($Channel)) { $Channel.Trim() } else { $mod.Channel }

if (-not [string]::IsNullOrWhiteSpace($Bump)) {
    $effVersion = Get-BumpedVersion -CurrentVersion $effVersion -Bump $Bump
}

$sv = Parse-SemVer $effVersion
$baseVer = if ($sv) { $sv.Base } else { $effVersion }
$fullVersion = if ($effChannel -and $effChannel.ToLowerInvariant() -ne "stable") {
    "$baseVer-$effChannel"
} else {
    $baseVer
}

$tagName = "$modName-v$fullVersion"

# Determine expected archive paths from modSync.json5
$isBeta = ($effChannel -and $effChannel.ToLowerInvariant() -ne "stable")
$archiveTargets = @($mod.ArchiveTargets)
if ($isBeta) {
    $betaTargets = @($archiveTargets | Where-Object { $_.ReleaseType -match '(?i)beta' -or $_.Name -match '(?i)beta' })
    if ($betaTargets.Count -gt 0) { $archiveTargets = $betaTargets }
} else {
    $stableTargets = @($archiveTargets | Where-Object { $_.ReleaseType -notmatch '(?i)beta' -and $_.Name -notmatch '(?i)beta' })
    if ($stableTargets.Count -gt 0) { $archiveTargets = $stableTargets }
}

if ($archiveTargets.Count -eq 0) {
    throw "No archiveTargets found in modSync.json5 for '$($mod.Folder)'. Configure an archiveTarget before releasing."
}

$expectedArchives = @($archiveTargets | ForEach-Object {
    Get-ExpectedArchivePath -ArchiveTarget $_ -Version $fullVersion -RepoRoot $repoRoot -ModSyncCfg $modSyncCfg
})

$ghRepo = Get-GitHubRepoSlug -RepoRoot $repoRoot
$ghRepoArgs = if ($ghRepo) { @("--repo", $ghRepo) } else { @() }

Push-Location $repoRoot
$notesFile = Join-Path $env:TEMP "gh-release-notes-$tagName.md"
try {
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        git fetch --tags --quiet 2>$null | Out-Null
        $localTag  = git tag -l $tagName 2>$null
        $remoteTag = git ls-remote --tags origin "refs/tags/$tagName" 2>$null
        $releaseExists = $false
        if (Get-Command gh -ErrorAction SilentlyContinue) {
            gh release view $tagName @ghRepoArgs *> $null
            if ($LASTEXITCODE -eq 0) { $releaseExists = $true }
        }
    } finally {
        $ErrorActionPreference = $prevEap
    }

    if (($localTag -or $remoteTag -or $releaseExists) -and -not $ForceUpdate) {
        Write-Error "Tag or release '$tagName' already exists. Pass -ForceUpdate (or --force-update) to overwrite it."
        exit 1
    }

    if (-not $SkipBuild -and -not $SkipCompile) {
        Assert-ModRequiredAssetBundles -ModInfo $mod -RepoRoot $repoRoot
    }

    # Bump version files before changelog + build if -Bump or explicit -Version/-Channel changed it
    $versionChanged = ($baseVer -ne $mod.Version) -or ($effChannel -ne $mod.Channel)
    if ($versionChanged) {
        if ($DryRun) {
            Write-Host "[DRY-RUN] Would update version for $modName to $baseVer (channel: $effChannel)" -ForegroundColor DarkCyan
        } else {
            $setRes = Set-ModVersion -ModInfo $mod -NewVersion $baseVer -Channel $effChannel
            foreach ($f in $setRes.UpdatedFiles) {
                Write-Host "Updated version in: $f" -ForegroundColor DarkGray
            }
            $mod = Resolve-ValheimMod -InputMod $mod.Folder -RepoRoot $repoRoot
        }
    }

    # Update changelog before building so archives include updated CHANGELOG.md / README.md
    $changelogScript = Join-Path $PSScriptRoot "update-changelog.ps1"
    if ($DryRun) {
        Write-Host "[DRY-RUN] Would run update-changelog.ps1 -ModFolder '$($mod.Folder)' -Version '$fullVersion'" -ForegroundColor DarkCyan
    } elseif (Test-Path -LiteralPath $changelogScript -PathType Leaf) {
        if ($mod.HasChangelog -or $mod.HasReadme) {
            & $changelogScript -ModFolder $mod.Folder -Version $fullVersion
        } else {
            Write-Warning "No CHANGELOG.md or README.md found in '$($mod.ModRoot)'; skipping changelog update."
        }
    }

    # Build & archive via ModSync (build-mod.ps1)
    if (-not $SkipBuild) {
        if ($DryRun) {
            $compileFlag = if ($SkipCompile) { " -SkipCompile" } else { "" }
            Write-Host "[DRY-RUN] Would run build-mod.ps1 -ModFolder '$($mod.Folder)' -Version '$baseVer' -Channel '$effChannel' -Prod$compileFlag" -ForegroundColor DarkCyan
        } else {
            $buildScript = Join-Path $PSScriptRoot "build-mod.ps1"
            $buildArgs = @{
                ModFolder = $mod.Folder
                Version   = $baseVer
                Channel   = $effChannel
                Prod      = $true
            }
            if ($SkipCompile) { $buildArgs["SkipCompile"] = $true }
            & $buildScript @buildArgs
        }
    }

    $existingArchives = @($expectedArchives | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf })
    if (-not $DryRun -and $existingArchives.Count -eq 0) {
        throw "No release archives found at: $($expectedArchives -join ', '). Run build-mod.ps1 first or omit -SkipBuild."
    }

    $notes = Get-ModReleaseNotes -ModInfo $mod -Version $fullVersion
    $prevTag = Get-PreviousModTag -ModName $modName -TargetVersion $fullVersion -RepoRoot $repoRoot

    # Track release metadata files to auto-commit before tagging
    $releaseMetaCandidates = @(
        "$($mod.RelPath)/CHANGELOG.md",
        "$($mod.RelPath)/README.md",
        "$($mod.RelPath)/version.json",
        "$($mod.RelPath)/Thunderstore/manifest.json",
        "$($mod.RelPath)/ThunderstoreBeta/manifest.json"
    )
    if ($mod.VersionPropsPath) {
        $relProps = $mod.VersionPropsPath.Substring($repoRoot.Length).TrimStart('\', '/').Replace('\', '/')
        $releaseMetaCandidates += $relProps
    }
    if ($mod.CsprojPath) {
        $relCsproj = $mod.CsprojPath.Substring($repoRoot.Length).TrimStart('\', '/').Replace('\', '/')
        $releaseMetaCandidates += $relCsproj
    }

    $releaseMetaFiles = @($releaseMetaCandidates | Where-Object { Test-Path -LiteralPath (Join-Path $repoRoot $_) } | Select-Object -Unique)
    $dirtyReleaseFiles = if ($releaseMetaFiles.Count -gt 0) {
        @(git status --porcelain -- @releaseMetaFiles 2>$null | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    } else {
        @()
    }

    if ($DryRun) {
        Write-Host "`n================ [DRY-RUN RELEASE PREVIEW] ================" -ForegroundColor Cyan
        Write-Host "Mod Folder   : $($mod.RelPath) ($modName)"
        Write-Host "Tag Name     : $tagName"
        Write-Host "Previous Tag : $(if ($prevTag) { $prevTag } else { '<none - initial release>' })"
        Write-Host "Release Title: $modName v$fullVersion"
        Write-Host "Prerelease   : $isBeta"
        foreach ($zip in $expectedArchives) {
            Write-Host "Asset Path   : $zip (Exists: $(Test-Path -LiteralPath $zip -PathType Leaf))"
        }
        Write-Host "Tag Exists   : local=$([bool]$localTag), remote=$([bool]$remoteTag), release=$releaseExists (ForceUpdate=$ForceUpdate)"
        Write-Host "Dirty Meta   : $($dirtyReleaseFiles.Count) file(s) would be auto-committed before tagging"
        Write-Host "--- Release Notes ---" -ForegroundColor DarkGray
        Write-Host $notes
        Write-Host "===========================================================`n" -ForegroundColor Cyan
        return
    }

    $isGitHubActions = ($env:GITHUB_ACTIONS -eq "true")

    if ($dirtyReleaseFiles.Count -gt 0) {
        if ($isGitHubActions) {
            Write-Host "Skipping direct commit/push of release metadata on protected main in GitHub Actions." -ForegroundColor Yellow
        } else {
            Write-Host "Committing updated release metadata ($($dirtyReleaseFiles.Count) file(s))..." -ForegroundColor Cyan
            git add -- @releaseMetaFiles 2>$null
            git commit --no-verify -m "chore(release): update $($mod.Folder) release metadata for v$fullVersion"
            git push
        }
    }

    if ($ForceUpdate) {
        if ($releaseExists) {
            Write-Host "Deleting existing GitHub release '$tagName'..." -ForegroundColor Yellow
            gh release delete $tagName @ghRepoArgs --yes --cleanup-tag
            if ($localTag) { git tag -d $tagName *> $null }
        } elseif ($remoteTag -or $localTag) {
            Write-Host "Removing existing tag '$tagName'..." -ForegroundColor Yellow
            if ($localTag) { git tag -d $tagName *> $null }
            if ($remoteTag) { git push origin ":refs/tags/$tagName" *> $null }
        }
    }

    Set-Content -Path $notesFile -Value $notes -Encoding UTF8

    $ghArgs = New-Object System.Collections.Generic.List[string]
    $ghArgs.Add("release")
    $ghArgs.Add("create")
    $ghArgs.Add($tagName)
    if ($ghRepo) {
        $ghArgs.Add("--repo")
        $ghArgs.Add($ghRepo)
    }
    foreach ($zip in $existingArchives) {
        $ghArgs.Add($zip)
    }
    $ghArgs.Add("--title")
    $ghArgs.Add("$modName v$fullVersion")
    $ghArgs.Add("--notes-file")
    $ghArgs.Add($notesFile)

    if ($isGitHubActions) {
        $targetSha = (git rev-parse HEAD).Trim()
        $ghArgs.Add("--target")
        $ghArgs.Add($targetSha)
    } else {
        git tag -a $tagName -m "Release $tagName"
        git push origin $tagName
    }
    if ($isBeta) {
        $ghArgs.Add("--prerelease")
    }

    & gh @ghArgs
    if ($LASTEXITCODE -ne 0) {
        throw "gh release create failed with exit code $LASTEXITCODE"
    }

    Write-Host "Published release '$tagName' with $($existingArchives.Count) asset(s) (delta from $(if ($prevTag) { $prevTag } else { 'initial release' }))" -ForegroundColor Green
} finally {
    if (Test-Path $notesFile) { Remove-Item $notesFile -Force -ErrorAction SilentlyContinue }
    Pop-Location
}
