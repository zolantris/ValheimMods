[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$ModFolder,
    [string]$Version,
    [string]$Channel,
    [string]$Namespace,
    [string[]]$Communities,
    [string[]]$Categories,
    [string]$Token,
    [string]$ArchivePath,
    [string]$UploadUuid,
    [switch]$Nsfw,
    [switch]$SkipBuild,
    [switch]$SkipCompile,
    [switch]$DryRun,
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "mod-common.ps1")

if ($ExtraArgs) {
    foreach ($arg in $ExtraArgs) {
        switch ($arg.ToLowerInvariant()) {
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

$modRoot = $mod.ModRoot
$modName = $mod.ModName

# Read optional src/<Mod>/thunderstore.json
$tsConfigPath = Join-Path $modRoot "thunderstore.json"
$tsCfg = if (Test-Path -LiteralPath $tsConfigPath -PathType Leaf) {
    Get-Content -LiteralPath $tsConfigPath -Raw | ConvertFrom-Json
} else {
    $null
}

$apiBaseUrl = if ($tsCfg -and $tsCfg.apiBaseUrl) {
    ([string]$tsCfg.apiBaseUrl).TrimEnd('/')
} else {
    "https://thunderstore.io/api/experimental"
}

$effNamespace = if (-not [string]::IsNullOrWhiteSpace($Namespace)) {
    $Namespace.Trim()
} elseif ($tsCfg -and $tsCfg.namespace) {
    ([string]$tsCfg.namespace).Trim()
} else {
    "zolantris"
}

[string[]]$effCommunities = if ($Communities -and $Communities.Count -gt 0) {
    @($Communities | ForEach-Object { $_.Trim() } | Where-Object { $_ })
} elseif ($tsCfg -and $tsCfg.communities) {
    @($tsCfg.communities | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
} else {
    @("valheim")
}

[string[]]$effCategories = if ($Categories -and $Categories.Count -gt 0) {
    @($Categories | ForEach-Object { $_.Trim() } | Where-Object { $_ })
} elseif ($tsCfg -and $tsCfg.categories) {
    @($tsCfg.categories | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
} else {
    @("mods")
}

$hasNsfw = if ($Nsfw) {
    $true
} elseif ($tsCfg -and $null -ne $tsCfg.hasNsfwContent) {
    [bool]$tsCfg.hasNsfwContent
} else {
    $false
}

# Resolve API token (never stored in thunderstore.json)
$resolvedToken = if (-not [string]::IsNullOrWhiteSpace($Token)) {
    $Token.Trim()
} elseif (-not [string]::IsNullOrWhiteSpace($env:THUNDERSTORE_TOKEN)) {
    $env:THUNDERSTORE_TOKEN.Trim()
} elseif (-not [string]::IsNullOrWhiteSpace($env:TCLI_AUTH_TOKEN)) {
    $env:TCLI_AUTH_TOKEN.Trim()
} else {
    $null
}

if (-not $DryRun -and [string]::IsNullOrWhiteSpace($resolvedToken)) {
    throw "Thunderstore API token is required. Set `$env:THUNDERSTORE_TOKEN (or `$env:TCLI_AUTH_TOKEN) or pass -Token '<token>'."
}

# Resolve version from mod props / csproj / manifest
$effVersion = if (-not [string]::IsNullOrWhiteSpace($Version)) { $Version.Trim() } else { $mod.Version }
$effChannel = if (-not [string]::IsNullOrWhiteSpace($Channel)) { $Channel.Trim() } else { $mod.Channel }
$sv = Parse-SemVer $effVersion
$baseVer = if ($sv) { $sv.Base } else { $effVersion }
$isBeta = ($effChannel -and $effChannel.ToLowerInvariant() -ne "stable")
$fullVersion = if ($isBeta) { "$baseVer-$effChannel" } else { $baseVer }

# Resolve Thunderstore archiveTarget from modSync.json5
$zipPath = $ArchivePath
$selectedArchiveTarget = $null
if ([string]::IsNullOrWhiteSpace($zipPath)) {
    $candidates = @($mod.ArchiveTargets | Where-Object { $_.BuildType -ieq "Thunderstore" })
    if ($isBeta) {
        $beta = @($candidates | Where-Object { $_.ReleaseType -match '(?i)beta' -or $_.Name -match '(?i)beta' })
        if ($beta.Count -gt 0) { $candidates = $beta }
    } else {
        $stable = @($candidates | Where-Object { $_.ReleaseType -notmatch '(?i)beta' -and $_.Name -notmatch '(?i)beta' })
        if ($stable.Count -gt 0) { $candidates = $stable }
    }

    if ($candidates.Count -gt 0) {
        $selectedArchiveTarget = $candidates[0]
        $zipPath = Get-ExpectedArchivePath -ArchiveTarget $selectedArchiveTarget -Version $fullVersion -RepoRoot $repoRoot -ModSyncCfg $modSyncCfg
    } else {
        $zipPath = Join-Path $repoRoot "mod-releases\versions\$modName-$fullVersion-Thunderstore.zip"
    }
}

$packageName = if ($selectedArchiveTarget -and $selectedArchiveTarget.ReleaseName) {
    $selectedArchiveTarget.ReleaseName
} else {
    $modName
}

$reuseUpload = -not [string]::IsNullOrWhiteSpace($UploadUuid)

# Optionally update changelog and build Thunderstore archive via ModSync
if (-not $SkipBuild -and -not $reuseUpload) {
    $changelogScript = Join-Path $PSScriptRoot "update-changelog.ps1"
    if ($DryRun) {
        Write-Host "[DRY-RUN] Would run update-changelog.ps1 -ModFolder '$($mod.Folder)' -Version '$fullVersion'" -ForegroundColor DarkCyan
        $targetFlag = if ($selectedArchiveTarget) { " -Target '$($selectedArchiveTarget.Name)'" } else { " -BuildType Thunderstore" }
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
            $buildArgs["BuildType"] = "Thunderstore"
        }
        if ($SkipCompile) { $buildArgs["SkipCompile"] = $true }
        & $buildScript @buildArgs
    }
}

$zipExists = Test-Path -LiteralPath $zipPath -PathType Leaf
if (-not $DryRun -and -not $reuseUpload -and -not $zipExists) {
    throw "Thunderstore archive not found at '$zipPath'. Run build-mod.ps1 first or omit -SkipBuild."
}

$zipSize = if ($zipExists) { (Get-Item -LiteralPath $zipPath).Length } else { 0 }
$zipFileName = Split-Path -Leaf $zipPath

$communityCategories = @{}
foreach ($c in $effCommunities) {
    $communityCategories[$c] = $effCategories
}

$packagePageUrl = "https://thunderstore.io/c/$($effCommunities[0])/p/$effNamespace/$packageName/"

if ($DryRun) {
    Write-Host "`n================ [DRY-RUN THUNDERSTORE PREVIEW] ================" -ForegroundColor Cyan
    Write-Host "Mod Folder         : $($mod.RelPath) ($modName)"
    Write-Host "Namespace/Package  : $effNamespace/$packageName"
    Write-Host "Communities        : $($effCommunities -join ', ')"
    Write-Host "Categories         : $($effCategories -join ', ')"
    Write-Host "Version            : $fullVersion (manifest semver: $baseVer, channel: $effChannel)"
    Write-Host "NSFW               : $hasNsfw"
    Write-Host "Config File        : $(if ($tsCfg) { $tsConfigPath } else { '<defaults - optional thunderstore.json not present>' })"
    Write-Host "API Token          : $(if ($resolvedToken) { '<set>' } else { '<not set - set $env:THUNDERSTORE_TOKEN for live publish>' })"
    Write-Host "Archive Target     : $(if ($selectedArchiveTarget) { $selectedArchiveTarget.Name } else { '<custom>' })"
    Write-Host "Archive Path       : $zipPath (Exists: $zipExists, Size: $([math]::Round($zipSize / 1KB, 1)) KB)"
    Write-Host "Package URL        : $packagePageUrl"
    Write-Host "================================================================`n" -ForegroundColor Cyan
    return
}

$apiHeaders = @{
    "Authorization" = "Bearer $resolvedToken"
    "Accept"        = "application/json"
    "User-Agent"    = "valheim-mods-cli/1.0"
}

$uploadId = $null
if ($reuseUpload) {
    $uploadId = $UploadUuid.Trim()
    Write-Host "Reusing finalized Thunderstore upload '$uploadId' (skipping steps 1-3)..." -ForegroundColor Cyan
} else {
    Write-Host "Uploading '$zipFileName' ($([math]::Round($zipSize / 1KB, 1)) KB) for $effNamespace/$packageName v$baseVer to Thunderstore..." -ForegroundColor Cyan

    # Step 1: Initiate chunked upload
    Write-Host "[1/4] Initiating Thunderstore upload session..." -ForegroundColor Yellow
    $initBody = @{
        filename        = $zipFileName
        file_size_bytes = [int64]$zipSize
    } | ConvertTo-Json -Depth 4

    $initResp = Invoke-RestMethod `
        -Uri "$apiBaseUrl/usermedia/initiate-upload/" `
        -Method Post `
        -Headers $apiHeaders `
        -ContentType "application/json" `
        -Body $initBody

    $uploadId = [string]$initResp.user_media.uuid
    $uploadUrls = @($initResp.upload_urls)

    if ([string]::IsNullOrWhiteSpace($uploadId) -or $uploadUrls.Count -eq 0) {
        throw "Unexpected response from Thunderstore initiate-upload (missing user_media.uuid or upload_urls)."
    }

    # Step 2: Upload each part to presigned URL and collect ETags
    Write-Host "[2/4] Uploading $($uploadUrls.Count) archive part(s)..." -ForegroundColor Yellow
    $completedParts = New-Object System.Collections.Generic.List[hashtable]
    $fileStream = [System.IO.File]::OpenRead($zipPath)
    try {
        foreach ($part in $uploadUrls) {
            $partNum = [int]$part.part_number
            $offset  = [int64]$part.offset
            $length  = [int]$part.length
            $partUrl = [string]$part.url

            $buffer = New-Object byte[] $length
            [void]$fileStream.Seek($offset, [System.IO.SeekOrigin]::Begin)
            $bytesRead = 0
            while ($bytesRead -lt $length) {
                $n = $fileStream.Read($buffer, $bytesRead, $length - $bytesRead)
                if ($n -le 0) { break }
                $bytesRead += $n
            }
            if ($bytesRead -ne $length) {
                $trimmedBuf = New-Object byte[] $bytesRead
                [Array]::Copy($buffer, $trimmedBuf, $bytesRead)
                $buffer = $trimmedBuf
            }

            $putResp = Invoke-WebRequest `
                -Uri $partUrl `
                -Method Put `
                -Body $buffer `
                -ContentType "application/octet-stream" `
                -UseBasicParsing

            $etag = $putResp.Headers["ETag"]
            if ($etag -is [array]) { $etag = $etag[0] }
            if ([string]::IsNullOrWhiteSpace($etag)) {
                throw "Thunderstore part $partNum upload did not return an ETag header."
            }

            $completedParts.Add(@{
                ETag       = [string]$etag
                PartNumber = $partNum
            })
        }
    } finally {
        $fileStream.Dispose()
    }

    # Step 3: Finish upload
    Write-Host "[3/4] Finalizing Thunderstore upload '$uploadId'..." -ForegroundColor Yellow
    $finishBody = @{
        parts = $completedParts.ToArray()
    } | ConvertTo-Json -Depth 4

    Invoke-RestMethod `
        -Uri "$apiBaseUrl/usermedia/$uploadId/finish-upload/" `
        -Method Post `
        -Headers $apiHeaders `
        -ContentType "application/json" `
        -Body $finishBody | Out-Null
}

# Step 4: Submit package
Write-Host "[4/4] Submitting $effNamespace/$packageName v$baseVer to Thunderstore..." -ForegroundColor Yellow
$submitBody = @{
    author_name          = $effNamespace
    categories           = @()
    communities          = $effCommunities
    community_categories = $communityCategories
    has_nsfw_content     = $hasNsfw
    upload_uuid          = $uploadId
} | ConvertTo-Json -Depth 6

$submitResp = Invoke-RestMethod `
    -Uri "$apiBaseUrl/submission/submit/" `
    -Method Post `
    -Headers $apiHeaders `
    -ContentType "application/json" `
    -Body $submitBody

Write-Host "Published $effNamespace/$packageName v$baseVer to Thunderstore!" -ForegroundColor Green
if ($submitResp -and $submitResp.package_version -and $submitResp.package_version.download_url) {
    Write-Host "Download URL: $($submitResp.package_version.download_url)" -ForegroundColor DarkGray
}
Write-Host "Package Page: $packagePageUrl" -ForegroundColor Green
