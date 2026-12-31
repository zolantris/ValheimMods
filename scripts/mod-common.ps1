# Shared helpers for ValheimMods CLI and automation scripts.
# Dot-source this file from scripts in scripts/ or from mod.ps1.

$script:NonModSrcFolders = @(
    "CodeGenerator",
    "Eldritch.Core",
    "ModSync",
    "ModTesting",
    "ModUtils",
    "SolutionPostBuild",
    "UnityExplorer",
    "ValheimRAFT.Unity",
    "ValheimVehicles",
    "ValheimVehiclesTests",
    "DynamicLocations",
    "ZdoWatcher"
)

function Get-ValheimRepoRoot {
    param([string]$AnchorDir = $PSScriptRoot)
    if ((Split-Path -Leaf $AnchorDir) -ieq "scripts") {
        return (Split-Path -Parent $AnchorDir)
    }
    return $AnchorDir
}

function ConvertFrom-Json5 {
    param([Parameter(Mandatory = $true)][string]$Text)

    # Strip // and /* */ comments while preserving string literals
    $noComments = [regex]::Replace(
        $Text,
        '"(?:\\.|[^"\\])*"|''(?:\\.|[^''\\])*''|//[^\r\n]*|/\*[\s\S]*?\*/',
        {
            param($m)
            $v = $m.Value
            if ($v.StartsWith('"') -or $v.StartsWith("'")) { return $v }
            return ""
        }
    )

    # Quote unquoted object keys: { foo: or , foo: or newline foo:
    $quotedKeys = [regex]::Replace(
        $noComments,
        '(?<=[\{\,\r\n]\s*)([A-Za-z_][A-Za-z0-9_\-]*)\s*(?=:)',
        '"$1"'
    )

    # Remove trailing commas before } or ]
    $strictJson = [regex]::Replace($quotedKeys, ',\s*(?=[\}\]])', '')

    return ($strictJson | ConvertFrom-Json)
}

function Get-ModSyncConfig {
    param([string]$RepoRoot = (Get-ValheimRepoRoot))
    $cfgPath = Join-Path $RepoRoot "modSync.json5"
    if (-not (Test-Path -LiteralPath $cfgPath -PathType Leaf)) {
        $examplePath = Join-Path $RepoRoot "modSync.Example.json5"
        if (Test-Path -LiteralPath $examplePath -PathType Leaf) {
            $cfgPath = $examplePath
        } else {
            return $null
        }
    }
    try {
        $raw = Get-Content -LiteralPath $cfgPath -Raw
        return ConvertFrom-Json5 -Text $raw
    } catch {
        Write-Warning "Failed to parse '$cfgPath': $_"
        return $null
    }
}

function Resolve-ModSyncVars {
    param(
        [string]$Value,
        [object]$ModSyncCfg,
        [string]$RepoRoot = (Get-ValheimRepoRoot),
        [string]$Version = "",
        [string]$BuildVariant = "Release"
    )
    if ([string]::IsNullOrEmpty($Value)) { return $Value }
    $result = $Value
    $vars = @{
        "modRepoPath"  = $RepoRoot.Replace('\', '/')
        "Version"      = $Version
        "buildVariant" = $BuildVariant
    }
    if ($ModSyncCfg -and $ModSyncCfg.variables) {
        foreach ($p in $ModSyncCfg.variables.PSObject.Properties) {
            if ($p.Name -ieq "modRepoPath") { continue }
            $vars[$p.Name] = [string]$p.Value
        }
    }
    # Two passes to resolve nested variable references
    for ($pass = 0; $pass -lt 2; $pass++) {
        foreach ($k in $vars.Keys) {
            $pattern = [regex]::Escape('${' + $k + '}')
            $result = [regex]::Replace($result, $pattern, [System.Text.RegularExpressions.MatchEvaluator]{ param($m) $vars[$k] }, [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
        }
    }
    return $result
}

function Parse-SemVer {
    param([string]$VersionString)
    if ([string]::IsNullOrWhiteSpace($VersionString)) { return $null }
    $clean = $VersionString.Trim() -replace '^v', ''
    $m = [regex]::Match($clean, '^(\d+)\.(\d+)\.(\d+)(?:-(.+))?$')
    if (-not $m.Success) { return $null }
    $pre = $m.Groups.Item(4).Value
    return [PSCustomObject]@{
        Major      = [int]$m.Groups.Item(1).Value
        Minor      = [int]$m.Groups.Item(2).Value
        Patch      = [int]$m.Groups.Item(3).Value
        PreRelease = $pre
        IsStable   = [string]::IsNullOrEmpty($pre)
        Base       = "$($m.Groups.Item(1).Value).$($m.Groups.Item(2).Value).$($m.Groups.Item(3).Value)"
        Full       = $clean
    }
}

function Compare-SemVer {
    param($a, $b)
    if ($a.Major -ne $b.Major) { return $a.Major.CompareTo($b.Major) }
    if ($a.Minor -ne $b.Minor) { return $a.Minor.CompareTo($b.Minor) }
    if ($a.Patch -ne $b.Patch) { return $a.Patch.CompareTo($b.Patch) }
    if ($a.IsStable -and -not $b.IsStable) { return 1 }
    if (-not $a.IsStable -and $b.IsStable) { return -1 }
    return [string]::Compare($a.PreRelease, $b.PreRelease, $true)
}

function Get-BumpedVersion {
    param(
        [Parameter(Mandatory = $true)][string]$CurrentVersion,
        [Parameter(Mandatory = $true)][ValidateSet("patch", "minor", "major")][string]$Bump
    )
    $sv = Parse-SemVer $CurrentVersion
    if (-not $sv) {
        throw "Cannot bump non-semver version '$CurrentVersion'."
    }
    switch ($Bump.ToLowerInvariant()) {
        "major" { return "$($sv.Major + 1).0.0" }
        "minor" { return "$($sv.Major).$($sv.Minor + 1).0" }
        "patch" { return "$($sv.Major).$($sv.Minor).$($sv.Patch + 1)" }
    }
}

function Resolve-RepoWebUrl {
    param([string]$RepoRoot = (Get-ValheimRepoRoot))
    $remoteUrl = (& git -C $RepoRoot remote get-url origin 2>$null | Select-Object -First 1)
    if ([string]::IsNullOrWhiteSpace($remoteUrl)) { return "https://github.com/zolantris/ValheimMods" }
    $remoteUrl = $remoteUrl.Trim()
    if ($remoteUrl -match '^git@([^:]+):(.+?)(?:\.git)?$') {
        return "https://$($Matches[1])/$($Matches[2])"
    }
    if ($remoteUrl -match '^https?://(.+?)(?:\.git)?/?$') {
        return "https://$($Matches[1])"
    }
    return "https://github.com/zolantris/ValheimMods"
}

function Get-ModCsprojInfo {
    param(
        [Parameter(Mandatory = $true)][string]$ModRoot,
        [Parameter(Mandatory = $true)][string]$RepoRoot
    )
    $csprojFiles = @(Get-ChildItem -LiteralPath $ModRoot -Filter "*.csproj" -File -ErrorAction SilentlyContinue)
    $csprojPath = if ($csprojFiles.Count -gt 0) { $csprojFiles[0].FullName } else { $null }
    $versionPropsPath = $null
    $csprojVersion = $null
    $assemblyName = $null
    $projectRefs = @()

    if ($csprojPath) {
        $raw = Get-Content -LiteralPath $csprojPath -Raw

        $asmMatch = [regex]::Match($raw, '<AssemblyName>\s*([^<\s]+)\s*</AssemblyName>')
        if ($asmMatch.Success) {
            $assemblyName = $asmMatch.Groups.Item(1).Value.Trim()
        } else {
            $assemblyName = [System.IO.Path]::GetFileNameWithoutExtension($csprojPath)
        }

        $propsMatch = [regex]::Match($raw, '<Import\s+Project="([^"]*_version\.props)"')
        if ($propsMatch.Success) {
            $relProps = $propsMatch.Groups.Item(1).Value -replace '\$\(SolutionDir\)', ''
            $relProps = $relProps.TrimStart('\', '/')
            $candidate = Join-Path $RepoRoot $relProps
            if (Test-Path -LiteralPath $candidate -PathType Leaf) {
                $versionPropsPath = $candidate
            }
        }

        $verMatch = [regex]::Match($raw, '<Version>\s*([^<\s]+)\s*</Version>')
        if ($verMatch.Success) {
            $csprojVersion = $verMatch.Groups.Item(1).Value.Trim()
        }

        $refMatches = [regex]::Matches($raw, '<ProjectReference\s+Include="([^"]+)"')
        foreach ($rm in $refMatches) {
            $refRaw = $rm.Groups.Item(1).Value -replace '\$\(SolutionDir\)', "$RepoRoot\"
            $refFull = if ([System.IO.Path]::IsPathRooted($refRaw)) {
                [System.IO.Path]::GetFullPath($refRaw)
            } else {
                [System.IO.Path]::GetFullPath((Join-Path $ModRoot $refRaw))
            }
            $refDir = Split-Path -Parent $refFull
            if (Test-Path -LiteralPath $refDir -PathType Container) {
                $projectRefs += $refDir
            }
        }
    }

    return [PSCustomObject]@{
        CsprojPath       = $csprojPath
        AssemblyName     = $assemblyName
        VersionPropsPath = $versionPropsPath
        CsprojVersion    = $csprojVersion
        ProjectRefDirs   = $projectRefs
    }
}

function Get-ModVersionInfo {
    param(
        [Parameter(Mandatory = $true)][string]$ModRoot,
        [Parameter(Mandatory = $true)][string]$RepoRoot,
        [object]$CsprojInfo = $null
    )
    if (-not $CsprojInfo) {
        $CsprojInfo = Get-ModCsprojInfo -ModRoot $ModRoot -RepoRoot $RepoRoot
    }

    $version = $null
    $channel = "stable"
    $sourceType = "default"
    $sourcePath = $null

    if ($CsprojInfo.VersionPropsPath -and (Test-Path -LiteralPath $CsprojInfo.VersionPropsPath -PathType Leaf)) {
        $propsRaw = Get-Content -LiteralPath $CsprojInfo.VersionPropsPath -Raw
        $m = [regex]::Match($propsRaw, '<Version>\s*([^<\s]+)\s*</Version>')
        if ($m.Success) {
            $version = $m.Groups.Item(1).Value.Trim()
            $sourceType = "props"
            $sourcePath = $CsprojInfo.VersionPropsPath
        }
    }

    if (-not $version -and $CsprojInfo.CsprojVersion) {
        $version = $CsprojInfo.CsprojVersion
        $sourceType = "csproj"
        $sourcePath = $CsprojInfo.CsprojPath
    }

    $tsManifest = Join-Path $ModRoot "Thunderstore\manifest.json"
    if (-not $version -and (Test-Path -LiteralPath $tsManifest -PathType Leaf)) {
        try {
            $mj = Get-Content -LiteralPath $tsManifest -Raw | ConvertFrom-Json
            if ($mj.version_number) {
                $version = [string]$mj.version_number
                $sourceType = "thunderstore"
                $sourcePath = $tsManifest
            }
        } catch { }
    }

    $verJsonPath = Join-Path $ModRoot "version.json"
    if (Test-Path -LiteralPath $verJsonPath -PathType Leaf) {
        try {
            $vj = Get-Content -LiteralPath $verJsonPath -Raw | ConvertFrom-Json
            if (-not $version -and $vj.version) {
                $version = [string]$vj.version
                $sourceType = "version.json"
                $sourcePath = $verJsonPath
            }
            if ($vj.channel) {
                $channel = [string]$vj.channel
            }
        } catch { }
    }

    if (-not $version) {
        $version = "1.0.0"
    }

    # If version string itself includes -channel (e.g. 5.1.3-beta.1), split base & channel
    $sv = Parse-SemVer $version
    $baseVersion = if ($sv) { $sv.Base } else { $version }
    if ($sv -and -not $sv.IsStable -and $channel -ieq "stable") {
        $channel = $sv.PreRelease
    }

    $fullVersion = if ($channel -and $channel.ToLowerInvariant() -ne "stable") {
        "$baseVersion-$channel"
    } else {
        $baseVersion
    }

    return [PSCustomObject]@{
        Version     = $baseVersion
        Channel     = $channel
        FullVersion = $fullVersion
        SourceType  = $sourceType
        SourcePath  = $sourcePath
    }
}

function Set-ModVersion {
    param(
        [Parameter(Mandatory = $true)][object]$ModInfo,
        [Parameter(Mandatory = $true)][string]$NewVersion,
        [string]$Channel = "stable"
    )

    $sv = Parse-SemVer $NewVersion
    $baseVer = if ($sv) { $sv.Base } else { $NewVersion.Trim() }
    $effChannel = if (-not [string]::IsNullOrWhiteSpace($Channel)) { $Channel.Trim() } elseif ($sv -and -not $sv.IsStable) { $sv.PreRelease } else { "stable" }
    $fullVer = if ($effChannel -and $effChannel.ToLowerInvariant() -ne "stable") { "$baseVer-$effChannel" } else { $baseVer }

    $updatedFiles = New-Object System.Collections.Generic.List[string]

    # 1. Update build/*_version.props if used
    if ($ModInfo.VersionPropsPath -and (Test-Path -LiteralPath $ModInfo.VersionPropsPath -PathType Leaf)) {
        $raw = Get-Content -LiteralPath $ModInfo.VersionPropsPath -Raw
        $updated = [regex]::Replace($raw, '(<Version>)[^<]*(</Version>)', "`${1}$baseVer`${2}", 1)
        # Also update literal AssemblyVersion/FileVersion/PackageVersion if not using $(Version)
        $updated = [regex]::Replace($updated, '(<AssemblyVersion>)(?!\$\(Version\))[^<]*(</AssemblyVersion>)', "`${1}$baseVer.0`${2}", 1)
        $updated = [regex]::Replace($updated, '(<FileVersion>)(?!\$\(Version\))[^<]*(</FileVersion>)', "`${1}$baseVer.0`${2}", 1)
        $updated = [regex]::Replace($updated, '(<PackageVersion>)(?!\$\(Version\))[^<]*(</PackageVersion>)', "`${1}$baseVer`${2}", 1)
        if ($updated -ne $raw) {
            Set-Content -LiteralPath $ModInfo.VersionPropsPath -Value $updated -Encoding UTF8 -NoNewline
            $updatedFiles.Add($ModInfo.VersionPropsPath)
        }
    }
    # 2. Else update <Version> in .csproj if present
    elseif ($ModInfo.CsprojPath -and (Test-Path -LiteralPath $ModInfo.CsprojPath -PathType Leaf)) {
        $raw = Get-Content -LiteralPath $ModInfo.CsprojPath -Raw
        if ($raw -match '<Version>[^<]*</Version>') {
            $updated = [regex]::Replace($raw, '(<Version>)[^<]*(</Version>)', "`${1}$baseVer`${2}", 1)
            if ($updated -ne $raw) {
                Set-Content -LiteralPath $ModInfo.CsprojPath -Value $updated -Encoding UTF8 -NoNewline
                $updatedFiles.Add($ModInfo.CsprojPath)
            }
        }
    }

    # 3. Sync Thunderstore/manifest.json & ThunderstoreBeta/manifest.json (strict 3-part semver required by Thunderstore)
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    foreach ($tsRel in @("Thunderstore\manifest.json", "ThunderstoreBeta\manifest.json")) {
        $tsPath = Join-Path $ModInfo.ModRoot $tsRel
        if (Test-Path -LiteralPath $tsPath -PathType Leaf) {
            $raw = [System.IO.File]::ReadAllText($tsPath, $utf8NoBom)
            $updated = [regex]::Replace($raw, '("version_number"\s*:\s*")[^"]*(")', "`${1}$baseVer`${2}", 1)
            $updatedLf = $updated.Replace("`r`n", "`n")
            if ($updatedLf -ne $raw) {
                [System.IO.File]::WriteAllText($tsPath, $updatedLf, $utf8NoBom)
                $updatedFiles.Add($tsPath)
            }
        }
    }

    # 4. Sync version.json if present
    $verJsonPath = Join-Path $ModInfo.ModRoot "version.json"
    if (Test-Path -LiteralPath $verJsonPath -PathType Leaf) {
        $vj = Get-Content -LiteralPath $verJsonPath -Raw | ConvertFrom-Json
        $vj | Add-Member -NotePropertyName "version" -NotePropertyValue $baseVer -Force
        $vj | Add-Member -NotePropertyName "channel" -NotePropertyValue $effChannel -Force
        $jsonOut = (($vj | ConvertTo-Json -Depth 4).Replace("`r`n", "`n")) + "`n"
        [System.IO.File]::WriteAllText($verJsonPath, $jsonOut, $utf8NoBom)
        $updatedFiles.Add($verJsonPath)
    }

    return [PSCustomObject]@{
        Version      = $baseVer
        Channel      = $effChannel
        FullVersion  = $fullVer
        UpdatedFiles = $updatedFiles.ToArray()
    }
}

function Get-ModSyncTargetsForMod {
    param(
        [Parameter(Mandatory = $true)][string]$FolderName,
        [string]$ModName = $FolderName,
        [string]$AssemblyName = $FolderName,
        [object]$ModSyncCfg = $null
    )

    $archiveTargets = @()
    $syncTargets = @()

    if (-not $ModSyncCfg) {
        return [PSCustomObject]@{
            ArchiveTargets = $archiveTargets
            SyncTargets    = $syncTargets
        }
    }

    # Build normalized tokens to match modSync.json5 target names / paths
    $folderSlug = ($FolderName -replace '[^A-Za-z0-9]', '').ToLowerInvariant()
    $modSlug    = ($ModName -replace '[^A-Za-z0-9]', '').ToLowerInvariant()
    $asmSlug    = if ($AssemblyName) { ($AssemblyName -replace '[^A-Za-z0-9]', '').ToLowerInvariant() } else { $folderSlug }
    $shortSlug  = ($FolderName.Split('.')[0] -replace '[^A-Za-z0-9]', '').ToLowerInvariant()

    if ($ModSyncCfg.archiveTargets) {
        foreach ($prop in $ModSyncCfg.archiveTargets.PSObject.Properties) {
            $tName = $prop.Name
            $tObj  = $prop.Value
            $relNameSlug = if ($tObj.releaseName) { ([string]$tObj.releaseName -replace '[^A-Za-z0-9]', '').ToLowerInvariant() } else { "" }
            $tNameSlug   = ($tName -replace '[^A-Za-z0-9]', '').ToLowerInvariant()

            $pathMatches = $false
            $pathsToCheck = @()
            if ($tObj.thunderstoreTemplateDir) { $pathsToCheck += [string]$tObj.thunderstoreTemplateDir }
            if ($tObj.inputFiles) { $pathsToCheck += @($tObj.inputFiles) }
            if ($tObj.inputDirs)  { $pathsToCheck += @($tObj.inputDirs) }
            foreach ($p in $pathsToCheck) {
                if ($p -match ("/src/" + [regex]::Escape($FolderName) + "(/|$)")) {
                    $pathMatches = $true
                    break
                }
            }

            $matched = $pathMatches -or
                ($relNameSlug -eq $folderSlug) -or
                ($relNameSlug -eq $modSlug) -or
                ($relNameSlug -eq $asmSlug) -or
                ($tNameSlug.StartsWith($folderSlug)) -or
                ($tNameSlug.StartsWith($modSlug))

            if ($matched) {
                $archiveTargets += [PSCustomObject]@{
                    Name            = $tName
                    ReleaseName     = [string]$tObj.releaseName
                    ArchiveName     = [string]$tObj.archiveName
                    ArchiveFileType = if ($tObj.archiveFileType) { [string]$tObj.archiveFileType } else { "zip" }
                    BuildType       = if ($tObj.buildType) { [string]$tObj.buildType } else { "Thunderstore" }
                    ReleaseType     = if ($tObj.releaseType) { [string]$tObj.releaseType } else { "" }
                    OutputDir       = [string]$tObj.outputDir
                }
            }
        }
    }

    if ($ModSyncCfg.syncTargets) {
        foreach ($prop in $ModSyncCfg.syncTargets.PSObject.Properties) {
            $tName = $prop.Name
            $tObj  = $prop.Value
            $outPath = if ($tObj.outputPath) { [string]$tObj.outputPath } else { "" }
            $deps    = if ($tObj.dependsOn) { (@($tObj.dependsOn) -join ",") } else { "" }

            $matched = $false
            if ($FolderName -ieq "ValheimRAFT") {
                if ($tName -in @("localClient", "server", "vmClient")) { $matched = $true }
            } else {
                $tSlug = ($tName -replace '[^A-Za-z0-9]', '').ToLowerInvariant()
                $dSlug = ($deps -replace '[^A-Za-z0-9]', '').ToLowerInvariant()
                if ($tSlug.EndsWith($folderSlug) -or $tSlug.EndsWith($modSlug) -or $tSlug.EndsWith($shortSlug) -or
                    $dSlug.Contains($folderSlug) -or $dSlug.Contains($shortSlug) -or
                    $outPath.ToLowerInvariant().Contains($shortSlug)) {
                    $matched = $true
                }
            }

            if ($matched) {
                $scope = if ($tName -match '(?i)^server') {
                    "server"
                } elseif ($tName -match '(?i)^vm') {
                    "vm"
                } else {
                    "client"
                }
                $syncTargets += [PSCustomObject]@{
                    Name  = $tName
                    Scope = $scope
                }
            }
        }
    }

    return [PSCustomObject]@{
        ArchiveTargets = $archiveTargets
        SyncTargets    = $syncTargets
    }
}

function Get-RepoMods {
    param(
        [string]$RepoRoot = (Get-ValheimRepoRoot),
        [switch]$IncludeAllSrc
    )
    $srcDir = Join-Path $RepoRoot "src"
    if (-not (Test-Path -LiteralPath $srcDir -PathType Container)) {
        return @()
    }

    $modSyncCfg = Get-ModSyncConfig -RepoRoot $RepoRoot
    $mods = @()

    foreach ($dir in (Get-ChildItem -LiteralPath $srcDir -Directory | Sort-Object Name)) {
        if (-not $IncludeAllSrc -and ($dir.Name -in $script:NonModSrcFolders)) {
            continue
        }

        $csprojInfo = Get-ModCsprojInfo -ModRoot $dir.FullName -RepoRoot $RepoRoot
        $tsManifestPath = Join-Path $dir.FullName "Thunderstore\manifest.json"
        $hasTs = Test-Path -LiteralPath $tsManifestPath -PathType Leaf
        $hasNexus = Test-Path -LiteralPath (Join-Path $dir.FullName "nexus.json") -PathType Leaf
        $hasReadme = Test-Path -LiteralPath (Join-Path $dir.FullName "README.md") -PathType Leaf
        $hasChangelog = Test-Path -LiteralPath (Join-Path $dir.FullName "CHANGELOG.md") -PathType Leaf

        $modName = $dir.Name
        if ($hasTs) {
            try {
                $mj = Get-Content -LiteralPath $tsManifestPath -Raw | ConvertFrom-Json
                if ($mj.name) { $modName = [string]$mj.name }
            } catch { }
        } elseif ($csprojInfo.AssemblyName) {
            $modName = $csprojInfo.AssemblyName
        }

        $targets = Get-ModSyncTargetsForMod -FolderName $dir.Name -ModName $modName -AssemblyName $csprojInfo.AssemblyName -ModSyncCfg $modSyncCfg

        # When listing, skip folders that have no csproj, no Thunderstore manifest, and no ModSync targets
        if (-not $IncludeAllSrc -and -not $csprojInfo.CsprojPath -and -not $hasTs -and $targets.ArchiveTargets.Count -eq 0 -and $targets.SyncTargets.Count -eq 0) {
            continue
        }

        $verInfo = Get-ModVersionInfo -ModRoot $dir.FullName -RepoRoot $RepoRoot -CsprojInfo $csprojInfo

        $mods += [PSCustomObject]@{
            Folder           = $dir.Name
            RelPath          = "src/$($dir.Name)"
            ModRoot          = $dir.FullName
            ModName          = $modName
            AssemblyName     = $csprojInfo.AssemblyName
            CsprojPath       = $csprojInfo.CsprojPath
            VersionPropsPath = $csprojInfo.VersionPropsPath
            ProjectRefDirs   = $csprojInfo.ProjectRefDirs
            Version          = $verInfo.Version
            Channel          = $verInfo.Channel
            FullVersion      = $verInfo.FullVersion
            VersionSource    = $verInfo.SourceType
            VersionFilePath  = $verInfo.SourcePath
            HasThunderstore  = $hasTs
            HasNexusConfig   = $hasNexus
            HasReadme        = $hasReadme
            HasChangelog     = $hasChangelog
            ArchiveTargets   = $targets.ArchiveTargets
            SyncTargets      = $targets.SyncTargets
        }
    }

    return $mods
}

function Resolve-ValheimMod {
    param(
        [Parameter(Mandatory = $true)][string]$InputMod,
        [string]$RepoRoot = (Get-ValheimRepoRoot)
    )
    if ([string]::IsNullOrWhiteSpace($InputMod)) {
        throw "Mod name cannot be empty."
    }

    $trimmed = $InputMod.Trim().Trim('\', '/')
    if ($trimmed -match '^(?i)src[\\/](.+)$') {
        $trimmed = $Matches[1]
    }

    $allMods = Get-RepoMods -RepoRoot $RepoRoot -IncludeAllSrc
    $trimmedSlug = ($trimmed -replace '[^A-Za-z0-9]', '').ToLowerInvariant()

    # 1. Exact folder or modName or assemblyName match
    foreach ($m in $allMods) {
        if ($m.Folder -ieq $trimmed -or $m.ModName -ieq $trimmed -or ($m.AssemblyName -and $m.AssemblyName -ieq $trimmed)) {
            return $m
        }
    }

    # 2. Normalized slug match (e.g. "eldritch" -> "Eldritch.Valheim", "valheim-raft" -> "ValheimRAFT")
    foreach ($m in $allMods) {
        $fSlug = ($m.Folder -replace '[^A-Za-z0-9]', '').ToLowerInvariant()
        $mSlug = ($m.ModName -replace '[^A-Za-z0-9]', '').ToLowerInvariant()
        $shortSlug = ($m.Folder.Split('.')[0] -replace '[^A-Za-z0-9]', '').ToLowerInvariant()
        if ($fSlug -eq $trimmedSlug -or $mSlug -eq $trimmedSlug -or $shortSlug -eq $trimmedSlug) {
            return $m
        }
    }

    $available = @((Get-RepoMods -RepoRoot $RepoRoot) | ForEach-Object { $_.Folder }) -join ", "
    throw "Mod '$InputMod' not found under 'src/'. Available mods: $available"
}

function Resolve-DotnetExe {
    $candidates = New-Object System.Collections.Generic.List[string]
    if (-not [string]::IsNullOrWhiteSpace($env:DOTNET_ROOT)) {
        $candidates.Add((Join-Path $env:DOTNET_ROOT "dotnet.exe"))
    }
    if (-not [string]::IsNullOrWhiteSpace($env:USERPROFILE)) {
        $candidates.Add((Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"))
    }
    $pathCmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($pathCmd -and $pathCmd.Source) {
        $candidates.Add($pathCmd.Source)
    }
    $candidates.Add("C:\Program Files\dotnet\dotnet.exe")

    # Prefer a dotnet installation that actually has an 'sdk' directory
    foreach ($exe in ($candidates | Select-Object -Unique)) {
        if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { continue }
        $sdkDir = Join-Path (Split-Path -Parent $exe) "sdk"
        if ((Test-Path -LiteralPath $sdkDir -PathType Container) -and (@(Get-ChildItem -LiteralPath $sdkDir -Directory -ErrorAction SilentlyContinue).Count -gt 0)) {
            $env:DOTNET_ROOT = Split-Path -Parent $exe
            $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1"
            $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = "0"
            $env:DOTNET_NOLOGO = "1"
            return $exe
        }
    }

    # Fallback to first existing dotnet.exe
    foreach ($exe in ($candidates | Select-Object -Unique)) {
        if (Test-Path -LiteralPath $exe -PathType Leaf) { return $exe }
    }
    throw "Could not find dotnet.exe. Install the .NET SDK (e.g. matching global.json) or add it to PATH."
}

function Ensure-ModSyncBinary {
    param([string]$RepoRoot = (Get-ValheimRepoRoot))
    $dllPath = Join-Path $RepoRoot "build\bin\ModSync\Release\ModSync.dll"
    if (Test-Path -LiteralPath $dllPath -PathType Leaf) {
        return $dllPath
    }

    $modSyncCsproj = Join-Path $RepoRoot "src\ModSync\ModSync.csproj"
    if (-not (Test-Path -LiteralPath $modSyncCsproj -PathType Leaf)) {
        throw "ModSync project not found at '$modSyncCsproj'."
    }

    $dotnetExe = Resolve-DotnetExe
    Write-Host "Building ModSync (Release)..." -ForegroundColor Yellow
    & $dotnetExe build $modSyncCsproj -c Release -v minimal
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to build ModSync (exit code $LASTEXITCODE)."
    }
    if (-not (Test-Path -LiteralPath $dllPath -PathType Leaf)) {
        throw "ModSync built, but '$dllPath' was not found."
    }
    return $dllPath
}

function Invoke-ModSync {
    param(
        [Parameter(Mandatory = $true)][ValidateSet("sync", "syncJson", "generateArchive", "run")][string]$Mode,
        [Parameter(Mandatory = $true)][string[]]$Targets,
        [string]$Environment = "",
        [string]$OverrideVersion = "",
        [string]$SyncJsonKey = "",
        [string]$SyncJsonValue = "",
        [switch]$DryRun,
        [string]$RepoRoot = (Get-ValheimRepoRoot)
    )

    $dllPath = Ensure-ModSyncBinary -RepoRoot $RepoRoot
    $configPath = Join-Path $RepoRoot "modSync.json5"
    if (-not (Test-Path -LiteralPath $configPath -PathType Leaf)) {
        throw "Missing '$configPath'. Copy modSync.Example.json5 to modSync.json5 and configure your paths."
    }

    $argsList = New-Object System.Collections.Generic.List[string]
    $argsList.Add("--roll-forward")
    $argsList.Add("Major")
    $argsList.Add($dllPath)
    $argsList.Add($Mode)
    $argsList.Add("--config=$configPath")
    $argsList.Add("--targets=$($Targets -join ',')")

    if (-not [string]::IsNullOrWhiteSpace($Environment)) {
        $argsList.Add("--env-$Environment=true")
    }
    if (-not [string]::IsNullOrWhiteSpace($OverrideVersion)) {
        $argsList.Add("--override-version=$OverrideVersion")
    }
    if (-not [string]::IsNullOrWhiteSpace($SyncJsonKey)) {
        $argsList.Add("--syncJsonKey=$SyncJsonKey")
    }
    if (-not [string]::IsNullOrWhiteSpace($SyncJsonValue)) {
        $argsList.Add("--syncJsonValue=$SyncJsonValue")
    }
    if ($DryRun) {
        $argsList.Add("--dry-run=true")
    }

    $dotnetExe = Resolve-DotnetExe
    Write-Host "[ModSync] $dotnetExe $($argsList -join ' ')" -ForegroundColor DarkCyan
    Push-Location $RepoRoot
    try {
        & $dotnetExe @argsList
        if ($LASTEXITCODE -ne 0) {
            throw "ModSync ($Mode) failed with exit code $LASTEXITCODE."
        }
    } finally {
        Pop-Location
    }
}

function Get-ExpectedArchivePath {
    param(
        [Parameter(Mandatory = $true)][object]$ArchiveTarget,
        [Parameter(Mandatory = $true)][string]$Version,
        [string]$RepoRoot = (Get-ValheimRepoRoot),
        [object]$ModSyncCfg = $null
    )
    if (-not $ModSyncCfg) { $ModSyncCfg = Get-ModSyncConfig -RepoRoot $RepoRoot }

    $outDir = Resolve-ModSyncVars -Value $ArchiveTarget.OutputDir -ModSyncCfg $ModSyncCfg -RepoRoot $RepoRoot -Version $Version
    if ([string]::IsNullOrWhiteSpace($outDir)) {
        $outDir = Join-Path $RepoRoot "mod-releases\versions"
    }
    $outDir = $outDir.Replace('/', '\')

    $archName = Resolve-ModSyncVars -Value $ArchiveTarget.ArchiveName -ModSyncCfg $ModSyncCfg -RepoRoot $RepoRoot -Version $Version
    $suffix = if ($ArchiveTarget.BuildType -ieq "Nexus") { "Nexus" } else { "Thunderstore" }
    $ext = if ($ArchiveTarget.ArchiveFileType) { $ArchiveTarget.ArchiveFileType } else { "zip" }

    return Join-Path $outDir "$archName-$suffix.$ext"
}

function Get-ModReleaseNotes {
    param(
        [Parameter(Mandatory = $true)][object]$ModInfo,
        [Parameter(Mandatory = $true)][string]$Version
    )

    $escapedVer = [regex]::Escape($Version)
    $candidates = @(
        (Join-Path $ModInfo.ModRoot "CHANGELOG.md"),
        (Join-Path $ModInfo.ModRoot "README.md")
    )

    foreach ($filePath in $candidates) {
        if (-not (Test-Path -LiteralPath $filePath -PathType Leaf)) { continue }
        $text = Get-Content -LiteralPath $filePath -Raw

        # Match auto-generated ### v<Version> block
        $m = [regex]::Match($text, "(?s)(### v$escapedVer\b.*?)(?=\r?\n### v|\r?\n## \[|\r?\n<!-- CHANGELOG:END -->|\z)")
        if ($m.Success) {
            return $m.Groups.Item(1).Value.Trim()
        }

        # Match Keep-a-Changelog style ## [<Version>] block
        $m2 = [regex]::Match($text, "(?s)(## \[$escapedVer\][^\r\n]*.*?)(?=\r?\n## \[|\r?\n### v|\r?\n---|\z)")
        if ($m2.Success) {
            return $m2.Groups.Item(1).Value.Trim()
        }
    }

    return "Release $($ModInfo.ModName) v$Version"
}

function Assert-ModRequiredAssetBundles {
    param(
        [Parameter(Mandatory = $true)][object]$ModInfo,
        [string]$RepoRoot = (Get-ValheimRepoRoot)
    )

    $splitBundleMap = @{
        "VehicleCore"       = @("valheim-vehicles-core", "valheim-vehicles-shaders")
        "ValheimRAFT"       = @("valheim-vehicles-raft")
        "VehicleLand"       = @("valheim-vehicles-land")
        "Cannons"           = @("valheim-vehicles-cannons")
        "PowerSystem"       = @("power-system")
        "VehicleLogistics"  = @("valheim-vehicles-logistics")
        "VehicleRails"      = @("valheim-vehicles-rails")
        "VehicleTools"      = @("valheim-vehicles-tools")
        "VehicleUnderwater" = @("valheim-vehicles-underwater")
        "SwivelMechanisms"  = @("valheim-vehicles-swivels")
    }

    $bundleKey = $null
    if ($splitBundleMap.ContainsKey($ModInfo.Folder)) {
        $bundleKey = $ModInfo.Folder
    } elseif ($splitBundleMap.ContainsKey($ModInfo.ModName)) {
        $bundleKey = $ModInfo.ModName
    }

    if (-not $bundleKey) {
        return
    }

    $bundleDir = Join-Path $RepoRoot "AssetBundle"
    $requiredNames = $splitBundleMap[$bundleKey]
    $requiredFiles = @($requiredNames | ForEach-Object { Join-Path $bundleDir $_ })
    $missing = @($requiredFiles | Where-Object { -not (Test-Path -LiteralPath $_ -PathType Leaf) })

    if ($missing.Count -eq 0) {
        return
    }

    # Transitional fallback for PowerSystem until Unity Editor rebuilds power-system.
    if ($bundleKey -eq "PowerSystem") {
        $legacyPowerPath = Join-Path $bundleDir "valheim-vehicles-power"
        if (Test-Path -LiteralPath $legacyPowerPath -PathType Leaf) {
            Write-Warning "Split AssetBundle 'power-system' is missing; falling back to legacy bundle '$legacyPowerPath'. Run Unity menu 'Tools -> ValheimVehicles -> Split AssetBundle Builder' to generate power-system."
            return
        }
    }

    # Transitional fallback for SwivelMechanisms until Unity Editor rebuilds valheim-vehicles-swivels.
    if ($bundleKey -eq "SwivelMechanisms") {
        $coreFallbackPath = Join-Path $bundleDir "valheim-vehicles-core"
        if (Test-Path -LiteralPath $coreFallbackPath -PathType Leaf) {
            Write-Warning "Split AssetBundle 'valheim-vehicles-swivels' is missing; falling back to core bundle '$coreFallbackPath'. Run Unity menu 'Tools -> ValheimVehicles -> Split AssetBundle Builder' to generate valheim-vehicles-swivels."
            return
        }
    }

    # Fallback: accept monolithic AssetBundle\valheim-vehicles until the Unity Editor split build has been run.
    $monolithicPath = Join-Path $bundleDir "valheim-vehicles"
    if (Test-Path -LiteralPath $monolithicPath -PathType Leaf) {
        $missingNames = ($requiredNames | ForEach-Object { $_ }) -join ", "
        Write-Warning "Split AssetBundle(s) [$missingNames] for '$bundleKey' are missing; falling back to monolithic '$monolithicPath'. Run Unity menu 'Tools -> ValheimVehicles -> Build Split AssetBundles' to generate split bundles."
        return
    }

    $missingList = ($missing | ForEach-Object { "  - $_" }) -join "`n"
    throw "Required AssetBundle file(s) for '$bundleKey' are missing (and monolithic fallback '$monolithicPath' was not found):`n$missingList`nBuild the split AssetBundles in Unity (AssetBundle Browser / SplitAssetBundleBuilder via BuildPipeline.BuildAssetBundles) into 'AssetBundle\' before building or releasing."
}

function Get-ModChangelogGitPaths {
    param(
        [Parameter(Mandatory = $true)][object]$ModInfo,
        [string]$RepoRoot = (Get-ValheimRepoRoot)
    )
    $paths = New-Object System.Collections.Generic.List[string]
    $paths.Add($ModInfo.RelPath)

    $rootNorm = [System.IO.Path]::GetFullPath($RepoRoot).TrimEnd('\', '/')
    foreach ($refDir in $ModInfo.ProjectRefDirs) {
        $fullRef = [System.IO.Path]::GetFullPath($refDir).TrimEnd('\', '/')
        if ($fullRef.StartsWith($rootNorm, [System.StringComparison]::OrdinalIgnoreCase)) {
            $rel = $fullRef.Substring($rootNorm.Length).TrimStart('\', '/').Replace('\', '/')
            # Include mod-specific companion projects (e.g. VehicleCore, Eldritch.Core), skip generic ModUtils
            if ($rel -ne "src/ModUtils" -and -not $paths.Contains($rel)) {
                $paths.Add($rel)
            }
        }
    }
    return $paths.ToArray()
}

function Get-PreviousModTag {
    param(
        [Parameter(Mandatory = $true)][string]$ModName,
        [Parameter(Mandatory = $true)][string]$TargetVersion,
        [string]$RepoRoot = (Get-ValheimRepoRoot)
    )
    $targetSemVer = Parse-SemVer $TargetVersion
    if (-not $targetSemVer) { return $null }

    $allTags = @(& git -C $RepoRoot tag -l "$ModName-v*" 2>$null | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    if ($allTags.Count -eq 0) { return $null }

    $lowerTags = @()
    foreach ($t in $allTags) {
        $tVerStr = $t.Substring("$ModName-v".Length)
        $tSemVer = Parse-SemVer $tVerStr
        if ($tSemVer -and (Compare-SemVer $tSemVer $targetSemVer) -lt 0) {
            # Public/stable releases should delta against the previous stable release, not a prerelease/beta tag
            if ($targetSemVer.IsStable -and -not $tSemVer.IsStable) { continue }
            $lowerTags += [PSCustomObject]@{ Tag = $t; SemVer = $tSemVer }
        }
    }
    if ($lowerTags.Count -eq 0) { return $null }

    $sorted = @($lowerTags | Sort-Object { $_.SemVer.Major }, { $_.SemVer.Minor }, { $_.SemVer.Patch }, { $_.SemVer.IsStable }, { $_.SemVer.PreRelease })
    return ($sorted | Select-Object -Last 1).Tag
}

function Get-GitHubRepoSlug {
    param(
        [string]$RepoRoot = (Get-ValheimRepoRoot),
        [string]$RemoteName = "origin"
    )
    if (-not [string]::IsNullOrWhiteSpace($env:GITHUB_REPOSITORY)) {
        return $env:GITHUB_REPOSITORY.Trim()
    }
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $remoteUrl = (& git -C $RepoRoot remote get-url $RemoteName 2>$null | Out-String).Trim()
    } finally {
        $ErrorActionPreference = $prevEap
    }
    if ([string]::IsNullOrWhiteSpace($remoteUrl)) {
        return $null
    }
    if ($remoteUrl -match 'github\.com[:/]([^/\s]+/[^/\s]+?)(?:\.git)?/?$') {
        return $Matches[1]
    }
    return $null
}

$script:ValheimLegacyStaleArtifacts = @(
    "ValheimVehicles.dll",
    "ValheimVehicles.pdb",
    "ValheimVehicles.deps.json",
    "ValheimVehicles.dll.mdb",
    "Zolantris.Shared.dll",
    "Zolantris.Shared.pdb",
    "Zolantris.Shared.deps.json",
    "Zolantris.Shared.dll.mdb"
)

$script:ValheimModularSatellites = @(
    [PSCustomObject]@{ Name = "PowerSystem"; Csproj = "src\PowerSystem\PowerSystem.csproj"; Assembly = "PowerSystem" },
    [PSCustomObject]@{ Name = "VehicleRails"; Csproj = "src\VehicleRails\VehicleRails.csproj"; Assembly = "VehicleRails" },
    [PSCustomObject]@{ Name = "VehicleLogistics"; Csproj = "src\VehicleLogistics\VehicleLogistics.csproj"; Assembly = "VehicleLogistics" },
    [PSCustomObject]@{ Name = "VehicleTools"; Csproj = "src\VehicleTools\VehicleTools.csproj"; Assembly = "VehicleTools" },
    [PSCustomObject]@{ Name = "VehicleUnderwater"; Csproj = "src\VehicleUnderwater\VehicleUnderwater.csproj"; Assembly = "VehicleUnderwater" },
    [PSCustomObject]@{ Name = "Cannons"; Csproj = "src\Cannons\Cannons.csproj"; Assembly = "Cannons" },
    [PSCustomObject]@{ Name = "VehicleLand"; Csproj = "src\VehicleLand\VehicleLand.csproj"; Assembly = "VehicleLand" },
    [PSCustomObject]@{ Name = "SwivelMechanisms"; Csproj = "src\SwivelMechanisms\SwivelMechanisms.csproj"; Assembly = "SwivelMechanisms" }
)

$script:ValheimModularPackageDlls = @{
    "zolantris-ModUtils"          = @("Zolantris.ModUtils.dll", "ZdoWatcher.dll", "ServerSync.dll")
    "zolantris-ConvexHullLib"     = @("ConvexHullLib.dll")
    "zolantris-RemoteJsonLib"     = @("RemoteJsonLib.dll")
    "zolantris-VehicleCore"       = @("VehicleCore.dll", "ConvexHullLib.dll", "DynamicLocations.dll", "Newtonsoft.Json.dll")
    "zolantris-PowerSystem"       = @("PowerSystem.dll")
    "zolantris-ValheimRAFT"       = @("ValheimRAFT.dll")
    "zolantris-Cannons"           = @("Cannons.dll")
    "zolantris-Logistics"         = @("VehicleLogistics.dll")
    "zolantris-VehicleUnderwater" = @("VehicleUnderwater.dll")
    "zolantris-VehicleLand"       = @("VehicleLand.dll")
    "zolantris-VehicleRails"      = @("VehicleRails.dll")
    "zolantris-VehicleTools"      = @("VehicleTools.dll")
    "zolantris-SwivelMechanisms"  = @("SwivelMechanisms.dll")
}

function Get-ModularSuitePackages {
    param([string]$RepoRoot = (Get-ValheimRepoRoot))
    $registryPath = Join-Path $RepoRoot "build\packages.json"
    if (-not (Test-Path -LiteralPath $registryPath -PathType Leaf)) { return @() }
    $registry = Get-Content -LiteralPath $registryPath -Raw | ConvertFrom-Json
    $result = @()
    foreach ($p in $registry.packages) {
        if ($p.status -and $p.status -ine "active") { continue }
        $id = [string]$p.id
        $dlls = if ($script:ValheimModularPackageDlls.ContainsKey($id)) {
            @($script:ValheimModularPackageDlls[$id])
        } else {
            @()
        }
        $result += [PSCustomObject]@{
            Id         = $id
            Guid       = [string]$p.guid
            Tier       = [string]$p.tier
            Folder     = [string]$p.folder
            FolderName = Split-Path -Leaf ([string]$p.folder)
            Csproj     = if ($p.csproj) { [string]$p.csproj } else { "" }
            BundledIn  = if ($p.bundledIn) { [string]$p.bundledIn } else { "" }
            HasCode    = [bool]$p.hasCode
            DependsOn  = if ($p.dependsOn) { @($p.dependsOn | ForEach-Object { [string]$_ }) } else { @() }
            DllNames   = $dlls
        }
    }
    return $result
}

function Get-ModularPackageClosure {
    param(
        [Parameter(Mandatory = $true)][string]$PackageId,
        [Parameter(Mandatory = $true)][object[]]$Packages
    )
    $byId = @{}
    foreach ($p in $Packages) { $byId[$p.Id] = $p }
    $visited = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $ordered = New-Object System.Collections.Generic.List[object]

    $visit = {
        param([string]$Id)
        if ([string]::IsNullOrWhiteSpace($Id)) { return }
        if (-not $byId.ContainsKey($Id)) { return }
        $pkg = $byId[$Id]
        if ($pkg.BundledIn) { return }
        if (-not $visited.Add($Id)) { return }
        foreach ($depId in $pkg.DependsOn) {
            & $visit $depId
        }
        if ($pkg.HasCode) {
            $ordered.Add($pkg)
        }
    }

    & $visit $PackageId
    return @($ordered.ToArray())
}

function Get-ModularDeployPluginRoots {
    param(
        [string]$Scope = "all",
        [string]$Target = "",
        [object]$ModSyncCfg = $null,
        [string]$RepoRoot = (Get-ValheimRepoRoot)
    )
    if (-not $ModSyncCfg) {
        $ModSyncCfg = Get-ModSyncConfig -RepoRoot $RepoRoot
    }

    $wantClient = $false
    $wantServer = $false
    $wantVm = $false

    if (-not [string]::IsNullOrWhiteSpace($Target)) {
        foreach ($t in ($Target.Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })) {
            if ($t -match '(?i)server') { $wantServer = $true }
            elseif ($t -match '(?i)^vm') { $wantVm = $true }
            else { $wantClient = $true }
        }
    } else {
        switch ($Scope.ToLowerInvariant()) {
            "client" { $wantClient = $true }
            "server" { $wantServer = $true }
            "vm"     { $wantVm = $true }
            default  { $wantClient = $true; $wantServer = $true; $wantVm = $true }
        }
    }

    $roots = New-Object System.Collections.Generic.List[object]
    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)

    $addRoot = {
        param([string]$Label, [string]$PathValue, [bool]$RequireProfileParent = $false)
        if ([string]::IsNullOrWhiteSpace($PathValue)) { return }
        $norm = $PathValue.Replace('/', '\').TrimEnd('\')
        if ($RequireProfileParent) {
            $profileRoot = Split-Path -Parent (Split-Path -Parent $norm)
            if (-not (Test-Path -LiteralPath $profileRoot -PathType Container)) { return }
        }
        if ($seen.Add($norm)) {
            $roots.Add([PSCustomObject]@{ Label = $Label; Path = $norm })
        }
    }

    if ($wantClient) {
        $clientPlugins = Resolve-ModSyncVars -Value '${clientProfilesPath}/${profile}/BepInEx/plugins' -ModSyncCfg $ModSyncCfg -RepoRoot $RepoRoot
        if ($clientPlugins -notmatch '\$\{') { & $addRoot "client" $clientPlugins $false }
    }
    if ($wantServer) {
        $serverPlugins = Resolve-ModSyncVars -Value '${serverValheimPath}/BepInEx/plugins' -ModSyncCfg $ModSyncCfg -RepoRoot $RepoRoot
        if ($serverPlugins -notmatch '\$\{') { & $addRoot "server" $serverPlugins $false }
    }
    if ($wantVm) {
        $vmPlugins = Resolve-ModSyncVars -Value '${sandboxieModClientFolder}/${profile}/BepInEx/plugins' -ModSyncCfg $ModSyncCfg -RepoRoot $RepoRoot
        if ($vmPlugins -notmatch '\$\{') { & $addRoot "vm" $vmPlugins $true }
    }

    return @($roots.ToArray())
}

function Remove-DirectorySafe {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [switch]$WarnOnLock
    )
    if (-not (Test-Path -LiteralPath $Path -PathType Container)) { return }
    try {
        Remove-Item -LiteralPath $Path -Recurse -Force -ErrorAction Stop
        Write-Host "Removed conflicting folder: $Path" -ForegroundColor DarkGray
    } catch {
        if ($WarnOnLock) {
            Write-Warning "Could not remove folder '$Path' (file may be locked by a running Valheim process): $($_.Exception.Message)"
        } else {
            throw
        }
    }
}

function Invoke-Pdb2MdbIfSupported {
    param(
        [Parameter(Mandatory = $true)][string]$DllPath,
        [string]$RepoRoot = (Get-ValheimRepoRoot)
    )
    if (-not (Test-Path -LiteralPath $DllPath -PathType Leaf)) { return }
    $pdbPath = [System.IO.Path]::ChangeExtension($DllPath, ".pdb")
    if (-not (Test-Path -LiteralPath $pdbPath -PathType Leaf)) { return }

    # Portable PDBs start with "BSJB" and cannot be read by legacy pdb2mdb.exe.
    $fs = [System.IO.File]::OpenRead($pdbPath)
    try {
        $header = New-Object byte[] 4
        $read = $fs.Read($header, 0, 4)
        if ($read -eq 4 -and [System.Text.Encoding]::ASCII.GetString($header) -eq "BSJB") {
            return
        }
    } finally {
        $fs.Dispose()
    }

    $pdb2mdb = Join-Path $RepoRoot "pdb2mdb.exe"
    if (-not (Test-Path -LiteralPath $pdb2mdb -PathType Leaf)) { return }

    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        & $pdb2mdb $DllPath 2>&1 | Out-Null
    } catch {
        Write-Warning "pdb2mdb failed for '$DllPath': $($_.Exception.Message)"
    } finally {
        $ErrorActionPreference = $prevEap
    }
}

function Find-ModularDllSource {
    param(
        [Parameter(Mandatory = $true)][string]$DllName,
        [Parameter(Mandatory = $true)][object]$Package,
        [string]$Configuration = "Debug",
        [string]$RepoRoot = (Get-ValheimRepoRoot)
    )
    $asmBase = [System.IO.Path]::GetFileNameWithoutExtension($DllName)
    $candidates = @(
        (Join-Path $RepoRoot "build\bin\$($Package.FolderName)\$Configuration\$DllName"),
        (Join-Path $RepoRoot "build\bin\$asmBase\$Configuration\$DllName"),
        (Join-Path $RepoRoot "build\bin\ValheimRAFT\$Configuration\$DllName"),
        (Join-Path $RepoRoot "Dependencies\$DllName")
    )
    if ($asmBase -ieq "Zolantris.ModUtils") {
        $candidates = @(
            (Join-Path $RepoRoot "build\bin\ModUtils\$Configuration\$DllName")
        ) + $candidates
    }
    if ($asmBase -ieq "VehicleLogistics") {
        $candidates = @(
            (Join-Path $RepoRoot "build\bin\VehicleLogistics\$Configuration\$DllName")
        ) + $candidates
    }
    foreach ($c in $candidates) {
        if (Test-Path -LiteralPath $c -PathType Leaf) { return $c }
    }
    return $null
}

function Remove-StaleValheimArtifacts {
    param(
        [Parameter(Mandatory = $true)]
        [string]$DirectoryPath,
        [switch]$WarnOnLock
    )
    if (-not (Test-Path -LiteralPath $DirectoryPath -PathType Container)) { return }
    foreach ($fileName in $script:ValheimLegacyStaleArtifacts) {
        $candidate = Join-Path $DirectoryPath $fileName
        if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) { continue }
        try {
            Remove-Item -LiteralPath $candidate -Force -ErrorAction Stop
            Write-Host "Removed stale legacy artifact: $candidate" -ForegroundColor DarkGray
        } catch {
            if ($WarnOnLock) {
                Write-Warning "Could not remove stale artifact '$candidate' (file may be locked by a running Valheim process): $($_.Exception.Message)"
            } else {
                throw
            }
        }
    }
}
