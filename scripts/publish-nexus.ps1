[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$ModFolder,
    [string]$Version,
    [string]$Channel,
    [ValidateSet("", "main", "optional", "miscellaneous")]
    [string]$Category = "",
    [string]$ApiKey,
    [string]$NotesFile,
    [string]$ReadmePath,
    [string]$ArchivePath,
    [string]$UploadId,
    [switch]$SkipBuild,
    [switch]$SkipCompile,
    [switch]$DryRun,
    [switch]$NoArchiveOld,
    [switch]$NoUpdateModVersion,
    [switch]$NoSyncDescription,
    [switch]$NoSyncChangelog,
    [switch]$DescriptionOnly,
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "mod-common.ps1")

if ($ExtraArgs) {
    foreach ($arg in $ExtraArgs) {
        switch ($arg.ToLowerInvariant()) {
            "--dry-run"               { $DryRun = $true }
            "-dry-run"                { $DryRun = $true }
            "--skip-build"            { $SkipBuild = $true }
            "--skip-compile"          { $SkipCompile = $true }
            "--no-archive-old"        { $NoArchiveOld = $true }
            "--no-update-mod-version" { $NoUpdateModVersion = $true }
            default                   { throw "Unknown argument: '$arg'" }
        }
    }
}

$repoRoot = Get-ValheimRepoRoot -AnchorDir $PSScriptRoot
$mod = Resolve-ValheimMod -InputMod $ModFolder -RepoRoot $repoRoot
$modSyncCfg = Get-ModSyncConfig -RepoRoot $repoRoot

$modRoot = $mod.ModRoot
$modName = $mod.ModName

# Read src/<Mod>/nexus.json
$nexusConfigPath = Join-Path $modRoot "nexus.json"
if (-not (Test-Path -LiteralPath $nexusConfigPath -PathType Leaf)) {
    throw "Missing Nexus Mods configuration at '$nexusConfigPath'. Create it with gameDomain ('valheim'), modId, uniqueModId, and fileId."
}

$nexusCfg = Get-Content -LiteralPath $nexusConfigPath -Raw | ConvertFrom-Json

$gameDomain  = if ($nexusCfg.gameDomain) { [string]$nexusCfg.gameDomain } else { "valheim" }
$modId       = if ($null -ne $nexusCfg.modId) { [int]$nexusCfg.modId } else { 0 }
$uniqueModId = if ($null -ne $nexusCfg.uniqueModId) { [string]$nexusCfg.uniqueModId } else { "" }
$fileId      = if ($null -ne $nexusCfg.fileId) { [int]$nexusCfg.fileId } else { 0 }
$apiBaseUrl  = if ($nexusCfg.apiBaseUrl) { ([string]$nexusCfg.apiBaseUrl).TrimEnd('/') } else { "https://api.nexusmods.com/v3" }

if ([string]::IsNullOrWhiteSpace($gameDomain)) {
    throw "Invalid '$nexusConfigPath': 'gameDomain' is required."
}
if (-not $DryRun) {
    if ($modId -le 0) {
        throw "Invalid '$nexusConfigPath': 'modId' must be a positive integer (currently $modId)."
    }
    if (-not $DescriptionOnly -and $fileId -le 0) {
        throw "Invalid '$nexusConfigPath': 'fileId' must be a positive integer (currently $fileId)."
    }
}

if ([string]::IsNullOrWhiteSpace($Category)) {
    $Category = if ($nexusCfg.category) { ([string]$nexusCfg.category).ToLowerInvariant() } else { "main" }
}
if ($Category -notin @("main", "optional", "miscellaneous")) {
    throw "Invalid category '$Category'. Expected one of: main, optional, miscellaneous."
}

$archiveExisting = if ($NoArchiveOld) {
    $false
} elseif ($null -ne $nexusCfg.archiveExistingVersion) {
    [bool]$nexusCfg.archiveExistingVersion
} else {
    $true
}

$updateModVersion = if ($NoUpdateModVersion) {
    $false
} elseif ($null -ne $nexusCfg.updateModVersion) {
    [bool]$nexusCfg.updateModVersion
} else {
    $true
}

# Resolve API key (never stored in nexus.json)
$resolvedApiKey = if (-not [string]::IsNullOrWhiteSpace($ApiKey)) {
    $ApiKey.Trim()
} elseif (-not [string]::IsNullOrWhiteSpace($env:NEXUSMODS_API_KEY)) {
    $env:NEXUSMODS_API_KEY.Trim()
} else {
    $null
}

if (-not $DryRun -and [string]::IsNullOrWhiteSpace($resolvedApiKey)) {
    throw "Nexus Mods API key is required. Set `$env:NEXUSMODS_API_KEY or pass -ApiKey '<key>'."
}

# Resolve version from mod props / csproj / manifest
$effVersion = if (-not [string]::IsNullOrWhiteSpace($Version)) { $Version.Trim() } else { $mod.Version }
$effChannel = if (-not [string]::IsNullOrWhiteSpace($Channel)) { $Channel.Trim() } else { $mod.Channel }
$sv = Parse-SemVer $effVersion
$baseVer = if ($sv) { $sv.Base } else { $effVersion }
$fullVersion = if ($effChannel -and $effChannel.ToLowerInvariant() -ne "stable") {
    "$baseVer-$effChannel"
} else {
    $baseVer
}

# Resolve expected Nexus archive path from modSync.json5 (prefer Nexus buildType, fallback to first matching target)
$zipPath = $ArchivePath
$selectedArchiveTarget = $null
if ([string]::IsNullOrWhiteSpace($zipPath)) {
    $candidates = @($mod.ArchiveTargets)
    $isBeta = ($effChannel -and $effChannel.ToLowerInvariant() -ne "stable")
    if ($isBeta) {
        $beta = @($candidates | Where-Object { $_.ReleaseType -match '(?i)beta' -or $_.Name -match '(?i)beta' })
        if ($beta.Count -gt 0) { $candidates = $beta }
    } else {
        $stable = @($candidates | Where-Object { $_.ReleaseType -notmatch '(?i)beta' -and $_.Name -notmatch '(?i)beta' })
        if ($stable.Count -gt 0) { $candidates = $stable }
    }

    $nexusTargets = @($candidates | Where-Object { $_.BuildType -ieq "Nexus" })
    if ($nexusTargets.Count -gt 0) {
        $selectedArchiveTarget = $nexusTargets[0]
    } elseif ($candidates.Count -gt 0) {
        $selectedArchiveTarget = $candidates[0]
    }

    if ($selectedArchiveTarget) {
        $zipPath = Get-ExpectedArchivePath -ArchiveTarget $selectedArchiveTarget -Version $fullVersion -RepoRoot $repoRoot -ModSyncCfg $modSyncCfg
    } else {
        $zipPath = Join-Path $repoRoot "mod-releases\versions\$modName-$fullVersion-Nexus.zip"
    }
}

$reuseUpload = -not [string]::IsNullOrWhiteSpace($UploadId)

# Optionally update changelog and build Nexus archive via ModSync
if (-not $SkipBuild -and -not $reuseUpload -and -not $DescriptionOnly) {
    $changelogScript = Join-Path $PSScriptRoot "update-changelog.ps1"
    if ($DryRun) {
        Write-Host "[DRY-RUN] Would run update-changelog.ps1 -ModFolder '$($mod.Folder)' -Version '$fullVersion'" -ForegroundColor DarkCyan
        $targetFlag = if ($selectedArchiveTarget) { " -Target '$($selectedArchiveTarget.Name)'" } else { " -BuildType Nexus" }
        Write-Host "[DRY-RUN] Would run build-mod.ps1 -ModFolder '$($mod.Folder)' -Version '$baseVer' -Channel '$effChannel'$targetFlag -Prod" -ForegroundColor DarkCyan
    } else {
        if ((Test-Path -LiteralPath $changelogScript -PathType Leaf) -and ($mod.HasChangelog -or $mod.HasReadme)) {
            & $changelogScript -ModFolder $mod.Folder -Version $fullVersion
        }
        $buildScript = Join-Path $PSScriptRoot "build-mod.ps1"
        $buildArgs = @{
            ModFolder = $mod.Folder
            Version   = $baseVer
            Channel   = $effChannel
            Prod      = $true
        }
        if ($selectedArchiveTarget) {
            $buildArgs["Target"] = $selectedArchiveTarget.Name
        } else {
            $buildArgs["BuildType"] = "Nexus"
        }
        if ($SkipCompile) { $buildArgs["SkipCompile"] = $true }
        & $buildScript @buildArgs
    }
}

$zipExists = Test-Path -LiteralPath $zipPath -PathType Leaf
if (-not $DryRun -and -not $reuseUpload -and -not $DescriptionOnly -and -not $zipExists) {
    throw "Release archive not found at '$zipPath'. Run build-mod.ps1 first or omit -SkipBuild."
}

$zipSize = if ($zipExists) { (Get-Item -LiteralPath $zipPath).Length } else { 0 }
$zipFileName = Split-Path -Leaf $zipPath

# Resolve changelog notes
$notes = "Release $modName v$fullVersion"
if (-not [string]::IsNullOrWhiteSpace($NotesFile)) {
    if (-not (Test-Path -LiteralPath $NotesFile -PathType Leaf)) {
        throw "Notes file not found: '$NotesFile'"
    }
    $notes = (Get-Content -LiteralPath $NotesFile -Raw).Trim()
} else {
    $notes = Get-ModReleaseNotes -ModInfo $mod -Version $fullVersion
}

$modPageUrl = "https://www.nexusmods.com/$gameDomain/mods/$modId"
$nexusDescScript = Join-Path $PSScriptRoot "export-nexus-description.ps1"
$nexusDescPath   = Join-Path $env:TEMP "nexus-description-$modName-$fullVersion.bbcode"

if (Test-Path -LiteralPath $nexusDescScript -PathType Leaf) {
    if ($DryRun) {
        $readmeNote = if (-not [string]::IsNullOrWhiteSpace($ReadmePath)) { " from '$ReadmePath'" } else { "" }
        Write-Host "[DRY-RUN] Would regenerate Nexus BBCode description (v$fullVersion)$readmeNote at '$nexusDescPath'" -ForegroundColor DarkCyan
    } elseif ($mod.HasReadme -or -not [string]::IsNullOrWhiteSpace($ReadmePath)) {
        $exportArgs = @{
            ModFolder  = $mod.Folder
            OutputPath = $nexusDescPath
            Version    = $fullVersion
        }
        if (-not [string]::IsNullOrWhiteSpace($ReadmePath)) {
            if (-not (Test-Path -LiteralPath $ReadmePath -PathType Leaf)) {
                throw "README file not found: '$ReadmePath'"
            }
            $exportArgs["InputPath"] = $ReadmePath
        }
        & $nexusDescScript @exportArgs
    }
} else {
    Write-Warning "BBCode export script not found at '$nexusDescScript'; skipping description generation."
}

if ($DryRun) {
    $placeholderWarn = ($modId -le 0 -or $fileId -le 0)
    Write-Host "`n================ [DRY-RUN NEXUS MODS PREVIEW] ================" -ForegroundColor Cyan
    Write-Host "Mod Folder         : $($mod.RelPath) ($modName)"
    Write-Host "Game Domain        : $gameDomain"
    Write-Host "Mod ID / File ID   : $modId / $fileId$(if ($placeholderWarn) { '  [PLACEHOLDER - set real IDs in nexus.json before publishing]' })"
    Write-Host "Mod Page URL       : $modPageUrl"
    Write-Host "Version            : $fullVersion (channel: $effChannel)"
    Write-Host "Category           : $Category"
    Write-Host "Archive Existing   : $archiveExisting"
    Write-Host "Update Mod Version : $updateModVersion"
    Write-Host "API Key            : $(if ($resolvedApiKey) { '<set>' } else { '<not set - required for live publish>' })"
    Write-Host "Archive Path       : $zipPath (Exists: $zipExists, Size: $([math]::Round($zipSize / 1KB, 1)) KB)"
    Write-Host "--- Changelog Notes ---" -ForegroundColor DarkGray
    Write-Host $notes
    Write-Host "==============================================================`n" -ForegroundColor Cyan
    return
}

$apiHeaders = @{
    "apikey"     = $resolvedApiKey
    "Accept"     = "application/json"
    "User-Agent" = "valheim-mods-cli/1.0"
}

if (-not $DescriptionOnly) {
    if ($reuseUpload) {
        $uploadId = $UploadId.Trim()
        Write-Host "Reusing finalized Nexus Mods upload '$uploadId' (skipping steps 1-3)..." -ForegroundColor Cyan
    } else {
        Write-Host "Uploading '$zipFileName' ($([math]::Round($zipSize / 1KB, 1)) KB) for $modName v$fullVersion to Nexus Mods..." -ForegroundColor Cyan

        # Step 1: Create upload session
        Write-Host "[1/4] Creating Nexus Mods upload session..." -ForegroundColor Yellow
        $createUploadBody = @{
            size_bytes = [int64]$zipSize
            filename   = $zipFileName
        } | ConvertTo-Json -Depth 4

        $uploadResp = Invoke-RestMethod `
            -Uri "$apiBaseUrl/uploads" `
            -Method Post `
            -Headers $apiHeaders `
            -ContentType "application/json" `
            -Body $createUploadBody

        $uploadData   = if ($uploadResp.data) { $uploadResp.data } else { $uploadResp }
        $uploadId     = [string]$uploadData.id
        $presignedUrl = [string]$uploadData.presigned_url

        if ([string]::IsNullOrWhiteSpace($uploadId) -or [string]::IsNullOrWhiteSpace($presignedUrl)) {
            throw "Unexpected response from Nexus Mods POST /uploads (missing 'id' or 'presigned_url')."
        }

        # Step 2: Upload archive binary to presigned URL
        Write-Host "[2/4] Uploading archive binary to cloud storage..." -ForegroundColor Yellow
        $putHeaders = @{
            "Content-Disposition" = "attachment; filename=`"$zipFileName`""
        }
        Invoke-RestMethod `
            -Uri $presignedUrl `
            -Method Put `
            -Headers $putHeaders `
            -InFile $zipPath `
            -ContentType "application/octet-stream" | Out-Null

        # Step 3: Finalize upload
        Write-Host "[3/4] Finalizing upload '$uploadId'..." -ForegroundColor Yellow
        Invoke-RestMethod `
            -Uri "$apiBaseUrl/uploads/$uploadId/finalise" `
            -Method Post `
            -Headers $apiHeaders | Out-Null
    }

    # Step 4: Create new mod file version
    Write-Host "[4/4] Publishing version '$fullVersion' to mod file #$fileId..." -ForegroundColor Yellow
    $versionPayload = @{
        upload_id             = $uploadId
        name                  = "$modName v$fullVersion"
        version               = $fullVersion
        file_category         = $Category
        archive_existing_file = $archiveExisting
        update_mod_version    = $updateModVersion
    }
    if (-not [string]::IsNullOrWhiteSpace($notes)) {
        $fileDesc = [regex]::Replace($notes, '\[([^\]]+)\]\([^\)]+\)', '$1')
        $fileDesc = [regex]::Replace($fileDesc, '[*_`#]+', '')
        $fileDesc = [regex]::Replace($fileDesc, '(\r?\n){2,}', "`n").Trim()
        if ($fileDesc.Length -gt 255) {
            $fileDesc = $fileDesc.Substring(0, 252).TrimEnd() + "..."
        }
        $versionPayload["description"] = $fileDesc
    }

    $versionResp = Invoke-RestMethod `
        -Uri "$apiBaseUrl/mod-files/$fileId/versions" `
        -Method Post `
        -Headers $apiHeaders `
        -ContentType "application/json" `
        -Body ($versionPayload | ConvertTo-Json -Depth 4)

    $versionData = if ($versionResp.data) { $versionResp.data } else { $versionResp }
    $newVersionId = if ($versionData.id) { [string]$versionData.id } else { "<created>" }

    Write-Host "Published $modName v$fullVersion to Nexus Mods (version ID: $newVersionId)" -ForegroundColor Green
}

# Sync Full description (BBCode) from README.md via PATCH /v3/mods/{uniqueModId}
if (-not $NoSyncDescription) {
    if ([string]::IsNullOrWhiteSpace($uniqueModId)) {
        Write-Warning "Skipping Nexus Mods description sync: 'uniqueModId' is not set in '$nexusConfigPath'."
    } elseif (-not (Test-Path -LiteralPath $nexusDescPath -PathType Leaf)) {
        Write-Warning "Skipping Nexus Mods description sync: generated BBCode file not found at '$nexusDescPath'."
    } else {
        $bbcodeDesc = (Get-Content -LiteralPath $nexusDescPath -Raw).Trim()
        if ([string]::IsNullOrWhiteSpace($bbcodeDesc)) {
            Write-Warning "Skipping Nexus Mods description sync: generated BBCode file '$nexusDescPath' is empty."
        } else {
            Write-Host "Syncing full mod description (BBCode) to Nexus Mods (mod UID $uniqueModId)..." -ForegroundColor Yellow
            $modPatchBody = @{
                description = $bbcodeDesc
            } | ConvertTo-Json -Depth 4
            Invoke-RestMethod `
                -Uri "$apiBaseUrl/mods/$uniqueModId" `
                -Method Patch `
                -Headers $apiHeaders `
                -ContentType "application/json" `
                -Body $modPatchBody | Out-Null
            Write-Host "Synced full mod description from README.md." -ForegroundColor Green
        }
    }
}
if (Test-Path -LiteralPath $nexusDescPath -PathType Leaf) {
    Remove-Item -LiteralPath $nexusDescPath -Force -ErrorAction SilentlyContinue
}

# Sync version changelog to Nexus Mods Changelogs tab via POST /v3/mods/{uniqueModId}/changelogs
if (-not $NoSyncChangelog) {
    if ([string]::IsNullOrWhiteSpace($uniqueModId)) {
        Write-Warning "Skipping Nexus Mods changelog sync: 'uniqueModId' is not set in '$nexusConfigPath'."
    } elseif (-not [string]::IsNullOrWhiteSpace($notes)) {
        $cleanChangelog = [regex]::Replace($notes, '\[([^\]]+)\]\([^\)]+\)', '$1')
        $cleanChangelog = [regex]::Replace($cleanChangelog, '(?m)^(?:###\s+v|##\s+\[)[^\r\n]+\r?\n?', '')
        $cleanChangelog = [regex]::Replace($cleanChangelog, '[*_`]+', '').Trim()

        if (-not [string]::IsNullOrWhiteSpace($cleanChangelog)) {
            $alreadyHasVersion = $false
            try {
                $existingLogs = Invoke-RestMethod `
                    -Uri "$apiBaseUrl/mods/$uniqueModId/changelogs" `
                    -Method Get `
                    -Headers $apiHeaders
                $logItems = if ($existingLogs.data) { @($existingLogs.data) } else { @($existingLogs) }
                foreach ($entry in $logItems) {
                    if ($entry.version -eq $fullVersion) {
                        $alreadyHasVersion = $true
                        break
                    }
                }
            } catch {
                Write-Warning "Could not check existing Nexus changelogs: $_"
            }

            if ($alreadyHasVersion) {
                Write-Host "Nexus Mods changelog for v$fullVersion already exists; skipping to avoid duplicates." -ForegroundColor DarkGray
            } else {
                Write-Host "Posting changelog for v$fullVersion to Nexus Mods Changelogs tab..." -ForegroundColor Yellow
                $changelogBody = @{
                    version   = $fullVersion
                    changelog = $cleanChangelog
                } | ConvertTo-Json -Depth 4
                Invoke-RestMethod `
                    -Uri "$apiBaseUrl/mods/$uniqueModId/changelogs" `
                    -Method Post `
                    -Headers $apiHeaders `
                    -ContentType "application/json" `
                    -Body $changelogBody | Out-Null
                Write-Host "Posted changelog for v$fullVersion to Nexus Mods." -ForegroundColor Green
            }
        }
    }
}

Write-Host "Mod Page: $modPageUrl" -ForegroundColor Green
