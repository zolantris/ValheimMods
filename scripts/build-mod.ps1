[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$ModFolder,
    [string]$Version,
    [string]$Channel,
    [ValidateSet("", "patch", "minor", "major")]
    [string]$Bump = "",
    [ValidateSet("All", "Nexus", "Thunderstore")]
    [string]$BuildType = "All",
    [string]$Target = "",
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release",
    [switch]$Prod,
    [switch]$Production,
    [switch]$SkipCompile,
    [switch]$NoArchive,
    [switch]$ShowBuildWarnings,
    [switch]$DryRun
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "mod-common.ps1")

$repoRoot = Get-ValheimRepoRoot -AnchorDir $PSScriptRoot
$mod = Resolve-ValheimMod -InputMod $ModFolder -RepoRoot $repoRoot
$modSyncCfg = Get-ModSyncConfig -RepoRoot $repoRoot

if ($Prod -or $Production) {
    $Configuration = "Release"
}

if (-not $SkipCompile -and (-not $NoArchive -or $Configuration -ieq "Release")) {
    Assert-ModRequiredAssetBundles -ModInfo $mod -RepoRoot $repoRoot
}

# Resolve / bump version
$effVersion = if (-not [string]::IsNullOrWhiteSpace($Version)) { $Version.Trim() } else { $mod.Version }
$effChannel = if (-not [string]::IsNullOrWhiteSpace($Channel)) { $Channel.Trim() } else { $mod.Channel }

if (-not [string]::IsNullOrWhiteSpace($Bump)) {
    $newBase = Get-BumpedVersion -CurrentVersion $effVersion -Bump $Bump
    Write-Host "Bumping $($mod.ModName) version ($Bump): $effVersion -> $newBase" -ForegroundColor Cyan
    $effVersion = $newBase
}

$versionChanged = ($effVersion -ne $mod.Version) -or ($effChannel -ne $mod.Channel)
if ($versionChanged) {
    if ($DryRun) {
        Write-Host "[DRY-RUN] Would update version for $($mod.ModName) to $effVersion (channel: $effChannel)" -ForegroundColor DarkCyan
    } else {
        $setRes = Set-ModVersion -ModInfo $mod -NewVersion $effVersion -Channel $effChannel
        foreach ($f in $setRes.UpdatedFiles) {
            Write-Host "Updated version in: $f" -ForegroundColor DarkGray
        }
        # Refresh mod info after version update
        $mod = Resolve-ValheimMod -InputMod $mod.Folder -RepoRoot $repoRoot
    }
}

$sv = Parse-SemVer $effVersion
$baseVer = if ($sv) { $sv.Base } else { $effVersion }
$fullVersion = if ($effChannel -and $effChannel.ToLowerInvariant() -ne "stable") {
    "$baseVer-$effChannel"
} else {
    $baseVer
}

# Step 1: Compile .csproj (unless -SkipCompile)
if (-not $SkipCompile) {
    if (-not $mod.CsprojPath) {
        Write-Warning "No .csproj found in '$($mod.ModRoot)'; skipping dotnet build."
    } elseif ($DryRun) {
        $dryClp = if ($ShowBuildWarnings) { "" } else { " -clp:ErrorsOnly" }
        Write-Host "[DRY-RUN] Would run: dotnet build `"$($mod.CsprojPath)`" -c $Configuration$dryClp" -ForegroundColor DarkCyan
    } else {
        $dotnetExe = Resolve-DotnetExe
        $slnDirArg = "-p:SolutionDir=$($repoRoot.Replace('\', '/'))/"
        $isPublishedBuild = $Prod -or $Production -or $Configuration -match "(?i)release"
        $buildArgs = @(
            "build",
            $mod.CsprojPath,
            "-c",
            $Configuration,
            $slnDirArg,
            "-p:VehicleSnapshotIsRelease=$($isPublishedBuild.ToString().ToLowerInvariant())",
            "-p:ReleaseChannel=$effChannel",
            "-v",
            "minimal"
        )
        if (-not $ShowBuildWarnings) {
            $buildArgs += "-clp:ErrorsOnly"
        }
        Write-Host "Building $($mod.ModName) ($Configuration)..." -ForegroundColor Yellow
        & $dotnetExe @buildArgs
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet build failed for '$($mod.CsprojPath)' with exit code $LASTEXITCODE."
        }
    }
}

if ($NoArchive) {
    Write-Host "Compile complete for $($mod.ModName) v$fullVersion (-NoArchive set)." -ForegroundColor Green
    return
}

# Step 2: Resolve ModSync archiveTargets
$selectedTargets = @()
if (-not [string]::IsNullOrWhiteSpace($Target)) {
    $targetNames = @($Target.Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    foreach ($tn in $targetNames) {
        $match = @($mod.ArchiveTargets | Where-Object { $_.Name -ieq $tn })
        if ($match.Count -gt 0) {
            $selectedTargets += $match[0]
        } else {
            # Allow explicit archiveTarget name from modSync.json5 even if not auto-matched
            $selectedTargets += [PSCustomObject]@{
                Name            = $tn
                ReleaseName     = $mod.ModName
                ArchiveName     = "$($mod.ModName)-`${Version}"
                ArchiveFileType = "zip"
                BuildType       = "Thunderstore"
                ReleaseType     = ""
                OutputDir       = Join-Path $repoRoot "mod-releases\versions"
            }
        }
    }
} else {
    $isBeta = ($effChannel -and $effChannel.ToLowerInvariant() -ne "stable")
    $candidates = @($mod.ArchiveTargets)

    if ($isBeta) {
        $betaMatches = @($candidates | Where-Object { $_.ReleaseType -match '(?i)beta' -or $_.Name -match '(?i)beta' })
        if ($betaMatches.Count -gt 0) { $candidates = $betaMatches }
    } else {
        $stableMatches = @($candidates | Where-Object { $_.ReleaseType -notmatch '(?i)beta' -and $_.Name -notmatch '(?i)beta' })
        if ($stableMatches.Count -gt 0) { $candidates = $stableMatches }
    }

    if ($BuildType -ne "All") {
        $typed = @($candidates | Where-Object { $_.BuildType -ieq $BuildType })
        if ($typed.Count -gt 0) {
            $candidates = $typed
        } elseif ($BuildType -ieq "Nexus") {
            Write-Warning "No dedicated Nexus archiveTarget in modSync.json5 for '$($mod.Folder)'; falling back to available target(s)."
        }
    }

    $selectedTargets = $candidates
}

if ($selectedTargets.Count -eq 0) {
    throw "No archiveTargets found in modSync.json5 for mod '$($mod.Folder)'. Add an archiveTarget in modSync.json5 or pass -Target <name>."
}

$envName = if ($Configuration -ieq "Debug") { "debug" } else { "release" }
$builtArchives = New-Object System.Collections.Generic.List[string]

foreach ($at in $selectedTargets) {
    $expectedZip = Get-ExpectedArchivePath -ArchiveTarget $at -Version $fullVersion -RepoRoot $repoRoot -ModSyncCfg $modSyncCfg
    if ($DryRun) {
        Write-Host "[DRY-RUN] Would run ModSync generateArchive --targets=$($at.Name) --env-$envName=true --override-version=$fullVersion" -ForegroundColor DarkCyan
        Write-Host "[DRY-RUN] Expected archive: $expectedZip" -ForegroundColor DarkGray
    } else {
        Write-Host "Generating archive via ModSync: $($at.Name) (v$fullVersion)..." -ForegroundColor Yellow
        Invoke-ModSync -Mode "generateArchive" -Targets @($at.Name) -Environment $envName -OverrideVersion $fullVersion -RepoRoot $repoRoot
        if (Test-Path -LiteralPath $expectedZip -PathType Leaf) {
            $sizeKb = [math]::Round((Get-Item -LiteralPath $expectedZip).Length / 1KB, 1)
            Write-Host "Archive ready: $expectedZip ($sizeKb KB)" -ForegroundColor Green
            $builtArchives.Add($expectedZip)
        } else {
            Write-Warning "ModSync completed, but expected archive was not found at '$expectedZip'."
        }
    }
}
