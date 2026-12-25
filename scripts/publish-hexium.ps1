[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string]$ModFolder,
    [string]$Version,
    [string]$Channel,
    [Alias("Namespace", "Team")]
    [string]$AuthorName,
    [string]$PackageName,
    [string]$ApiBaseUrl,
    [string[]]$Communities,
    [string[]]$Categories,
    [string]$CommunityCategoriesJson,
    [string]$Token,
    [string]$ArchivePath,
    [string]$ReleaseTag,
    [switch]$Nsfw,
    [switch]$DryRun,
    [switch]$ImportFunctionsOnly,
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs
)

$ErrorActionPreference = "Stop"

# Capture parameters before dot-sourcing publish-thunderstore.ps1 because
# dot-sourcing shares script scope and resets matching param() variables.
$script:HexiumImportOnly      = $ImportFunctionsOnly.IsPresent
$script:HxModFolder           = $ModFolder
$script:HxVersion             = $Version
$script:HxChannel             = $Channel
$script:HxAuthorName          = $AuthorName
$script:HxPackageName         = $PackageName
$script:HxApiBaseUrl          = $ApiBaseUrl
$script:HxCommunities         = $Communities
$script:HxCategories          = $Categories
$script:HxCommunityCategoriesJson = $CommunityCategoriesJson
$script:HxToken               = $Token
$script:HxArchivePath         = $ArchivePath
$script:HxReleaseTag          = $ReleaseTag
$script:HxNsfw                = $Nsfw.IsPresent
$script:HxDryRun              = $DryRun.IsPresent
$script:HxExtraArgs           = $ExtraArgs

. (Join-Path $PSScriptRoot "publish-thunderstore.ps1") -ImportFunctionsOnly

function Resolve-HexiumPublishConfig {
    param(
        [Parameter(Mandatory = $true)]
        [string]$FallbackModName,
        [Parameter(Mandatory = $true)]
        [string]$VersionNumber,
        $Manifest = $null,
        $HexiumConfig = $null,
        $TsConfig = $null,
        [string]$AuthorNameOverride = $null,
        [string]$PackageNameOverride = $null,
        [string]$ApiBaseUrlOverride = $null,
        [string[]]$CommunitiesOverride = $null,
        [string[]]$CategoriesOverride = $null,
        [string]$CommunityCategoriesJsonOverride = $null,
        [switch]$NsfwOverride,
        [string]$EnvAuthorName = $null,
        [string]$EnvApiBaseUrl = $null
    )

    $effAuthor = if (-not [string]::IsNullOrWhiteSpace($AuthorNameOverride)) {
        $AuthorNameOverride.Trim()
    } elseif (-not [string]::IsNullOrWhiteSpace($EnvAuthorName)) {
        $EnvAuthorName.Trim()
    } elseif ($HexiumConfig -and -not [string]::IsNullOrWhiteSpace([string]$HexiumConfig.authorName)) {
        ([string]$HexiumConfig.authorName).Trim()
    } elseif ($HexiumConfig -and -not [string]::IsNullOrWhiteSpace([string]$HexiumConfig.namespace)) {
        ([string]$HexiumConfig.namespace).Trim()
    } elseif ($TsConfig -and -not [string]::IsNullOrWhiteSpace([string]$TsConfig.namespace)) {
        ([string]$TsConfig.namespace).Trim()
    } else {
        "zolantris"
    }

    $effPackageName = if (-not [string]::IsNullOrWhiteSpace($PackageNameOverride)) {
        $PackageNameOverride.Trim()
    } elseif ($Manifest -and -not [string]::IsNullOrWhiteSpace([string]$Manifest.name)) {
        ([string]$Manifest.name).Trim()
    } else {
        $FallbackModName.Trim()
    }

    $effVersion = if (-not [string]::IsNullOrWhiteSpace($VersionNumber)) {
        $VersionNumber.Trim()
    } elseif ($Manifest -and -not [string]::IsNullOrWhiteSpace([string]$Manifest.version_number)) {
        ([string]$Manifest.version_number).Trim()
    } else {
        "1.0.0"
    }

    $effApiBaseUrl = if (-not [string]::IsNullOrWhiteSpace($ApiBaseUrlOverride)) {
        $ApiBaseUrlOverride.Trim().TrimEnd('/')
    } elseif (-not [string]::IsNullOrWhiteSpace($EnvApiBaseUrl)) {
        $EnvApiBaseUrl.Trim().TrimEnd('/')
    } elseif ($HexiumConfig -and -not [string]::IsNullOrWhiteSpace([string]$HexiumConfig.apiBaseUrl)) {
        ([string]$HexiumConfig.apiBaseUrl).Trim().TrimEnd('/')
    } else {
        "https://hexium.gg/api/experimental"
    }

    $communityCategories = [ordered]@{}
    if (-not [string]::IsNullOrWhiteSpace($CommunityCategoriesJsonOverride)) {
        $parsedCc = $CommunityCategoriesJsonOverride | ConvertFrom-Json
        foreach ($prop in $parsedCc.PSObject.Properties) {
            $key = $prop.Name.Trim()
            if ([string]::IsNullOrWhiteSpace($key)) { continue }
            $cats = @($prop.Value | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
            $communityCategories[$key] = $cats
        }
    } elseif ($CommunitiesOverride -and $CommunitiesOverride.Count -gt 0) {
        [string[]]$cats = if ($CategoriesOverride -and $CategoriesOverride.Count -gt 0) {
            @($CategoriesOverride | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
        } elseif ($HexiumConfig -and $HexiumConfig.categories) {
            @($HexiumConfig.categories | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
        } else {
            @("Client & Server", "Open Source")
        }
        foreach ($c in @($CommunitiesOverride | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })) {
            $communityCategories[$c] = $cats
        }
    } elseif ($HexiumConfig -and $HexiumConfig.communityCategories) {
        foreach ($prop in $HexiumConfig.communityCategories.PSObject.Properties) {
            $key = $prop.Name.Trim()
            if ([string]::IsNullOrWhiteSpace($key)) { continue }
            $cats = if ($CategoriesOverride -and $CategoriesOverride.Count -gt 0) {
                @($CategoriesOverride | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
            } else {
                @($prop.Value | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
            }
            $communityCategories[$key] = $cats
        }
    } else {
        [string[]]$comms = if ($HexiumConfig -and $HexiumConfig.communities) {
            @($HexiumConfig.communities | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
        } elseif ($TsConfig -and $TsConfig.communities) {
            @($TsConfig.communities | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
        } else {
            @("valheim")
        }
        [string[]]$cats = if ($CategoriesOverride -and $CategoriesOverride.Count -gt 0) {
            @($CategoriesOverride | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
        } elseif ($HexiumConfig -and $HexiumConfig.categories) {
            @($HexiumConfig.categories | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
        } else {
            @("Client & Server", "Open Source")
        }
        foreach ($c in $comms) {
            $communityCategories[$c] = $cats
        }
    }

    if ($communityCategories.Count -eq 0) {
        throw "At least one community must be configured for Hexium publishing."
    }

    $hasNsfw = if ($NsfwOverride) {
        $true
    } elseif ($HexiumConfig -and $null -ne $HexiumConfig.hasNsfwContent) {
        [bool]$HexiumConfig.hasNsfwContent
    } elseif ($TsConfig -and $null -ne $TsConfig.hasNsfwContent) {
        [bool]$TsConfig.hasNsfwContent
    } else {
        $false
    }

    $effCommunities = @($communityCategories.Keys)
    $siteBaseUrl = ($effApiBaseUrl -replace '/api/.*$', '').TrimEnd('/')

    return [PSCustomObject]@{
        AuthorName          = $effAuthor
        PackageName         = $effPackageName
        VersionNumber       = $effVersion
        ApiBaseUrl          = $effApiBaseUrl
        SiteBaseUrl         = $siteBaseUrl
        Communities         = $effCommunities
        CommunityCategories = $communityCategories
        HasNsfwContent      = $hasNsfw
    }
}

function ConvertTo-HexiumSubmitPayload {
    param(
        [Parameter(Mandatory = $true)]
        $Config,
        [Parameter(Mandatory = $true)]
        [string]$UploadUuid
    )

    return [ordered]@{
        author_name          = $Config.AuthorName
        categories           = @()
        communities          = @($Config.Communities)
        has_nsfw_content     = [bool]$Config.HasNsfwContent
        upload_uuid          = $UploadUuid
        community_categories = $Config.CommunityCategories
    }
}

function Test-HexiumPackageArchive {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ZipPath
    )

    if (-not (Test-Path -LiteralPath $ZipPath -PathType Leaf)) {
        throw "Hexium archive not found at '$ZipPath'."
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::OpenRead($ZipPath)
    try {
        $rootEntries = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
        $manifestEntry = $null
        foreach ($entry in $zip.Entries) {
            $normalized = $entry.FullName.Replace('\', '/').TrimStart('/')
            if (-not $normalized.Contains('/')) {
                [void]$rootEntries.Add($normalized)
                if ($normalized -ieq 'manifest.json') {
                    $manifestEntry = $entry
                }
            }
        }

        foreach ($required in @('manifest.json', 'README.md', 'icon.png')) {
            if (-not $rootEntries.Contains($required)) {
                throw "Hexium archive '$ZipPath' is missing required root file '$required'."
            }
        }

        $reader = New-Object System.IO.StreamReader($manifestEntry.Open())
        try {
            $manifestText = $reader.ReadToEnd()
        } finally {
            $reader.Dispose()
        }
        $manifest = $manifestText | ConvertFrom-Json
        foreach ($field in @('name', 'version_number', 'description', 'website_url')) {
            if ([string]::IsNullOrWhiteSpace([string]$manifest.$field)) {
                throw "manifest.json in '$ZipPath' is missing required field '$field'."
            }
        }
        if ($null -eq $manifest.dependencies) {
            throw "manifest.json in '$ZipPath' is missing required field 'dependencies'."
        }
        if (([string]$manifest.version_number).Trim() -notmatch '^\d+\.\d+\.\d+$') {
            throw "manifest.json version_number '$($manifest.version_number)' is not a valid semver (X.Y.Z)."
        }
        return $manifest
    } finally {
        $zip.Dispose()
    }
}

function Invoke-HexiumJsonPost {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Uri,
        [Parameter(Mandatory = $true)]
        [string]$Token,
        [Parameter(Mandatory = $true)]
        $Body
    )

    $jsonBody = $Body | ConvertTo-Json -Depth 10 -Compress
    $headers = @{
        Authorization  = "Bearer $Token"
        "Content-Type" = "application/json"
    }
    return Invoke-RestMethod -Method Post -Uri $Uri -Headers $headers -Body $jsonBody -ContentType "application/json"
}

function Invoke-HexiumPartUpload {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Uri,
        [Parameter(Mandatory = $true)]
        [byte[]]$Bytes
    )

    $response = Invoke-WebRequest -Method Put -Uri $Uri -Body $Bytes -ContentType "application/octet-stream" -UseBasicParsing
    $etagValues = $response.Headers["ETag"]
    if (-not $etagValues) {
        $etagValues = $response.Headers["etag"]
    }
    if ($etagValues -is [array]) {
        return [string]$etagValues[0]
    }
    return [string]$etagValues
}

function Publish-HexiumArchive {
    param(
        [Parameter(Mandatory = $true)]
        $Config,
        [Parameter(Mandatory = $true)]
        [string]$ZipPath,
        [Parameter(Mandatory = $true)]
        [string]$Token,
        [scriptblock]$InvokeJson = $null,
        [scriptblock]$UploadPart = $null
    )

    if (-not $InvokeJson) {
        $InvokeJson = { param($u, $t, $b) Invoke-HexiumJsonPost -Uri $u -Token $t -Body $b }
    }
    if (-not $UploadPart) {
        $UploadPart = { param($u, $bytes) Invoke-HexiumPartUpload -Uri $u -Bytes $bytes }
    }

    $apiBase = $Config.ApiBaseUrl.TrimEnd('/')
    $archiveBytes = [System.IO.File]::ReadAllBytes($ZipPath)
    $filename = [System.IO.Path]::GetFileName($ZipPath)

    $initiated = & $InvokeJson "$apiBase/usermedia/initiate-upload/" $Token @{
        filename        = $filename
        file_size_bytes = $archiveBytes.Length
    }

    $uploadUuid = if ($initiated -and $initiated.user_media) { [string]$initiated.user_media.uuid } else { $null }
    if ([string]::IsNullOrWhiteSpace($uploadUuid) -or $null -eq $initiated.upload_urls) {
        throw "Hexium initiate-upload returned an invalid response."
    }

    $completedParts = New-Object System.Collections.Generic.List[object]
    try {
        foreach ($part in @($initiated.upload_urls)) {
            $offset = [int]$part.offset
            $length = [int]$part.length
            $partNumber = [int]$part.part_number
            if ($offset -lt 0 -or $length -lt 0 -or ($offset + $length) -gt $archiveBytes.Length) {
                throw "Upload part $partNumber exceeds the package size."
            }

            $chunk = New-Object byte[] $length
            [System.Array]::Copy($archiveBytes, $offset, $chunk, 0, $length)

            $etag = & $UploadPart ([string]$part.url) $chunk
            if ([string]::IsNullOrWhiteSpace([string]$etag)) {
                throw "Hexium upload part $partNumber did not return an ETag."
            }
            $completedParts.Add([ordered]@{
                ETag       = [string]$etag
                PartNumber = $partNumber
            })
        }

        [void](& $InvokeJson "$apiBase/usermedia/$uploadUuid/finish-upload/" $Token @{
            parts = $completedParts.ToArray()
        })
    } catch {
        try {
            [void](& $InvokeJson "$apiBase/usermedia/$uploadUuid/abort-upload/" $Token @{
                uuid = $uploadUuid
            })
        } catch {
            # Preserve the original upload failure.
        }
        throw
    }

    $submitPayload = ConvertTo-HexiumSubmitPayload -Config $Config -UploadUuid $uploadUuid
    $submitResponse = & $InvokeJson "$apiBase/submission/submit/" $Token $submitPayload

    return [PSCustomObject]@{
        Hidden     = ($submitResponse -and $submitResponse.hidden -eq $true)
        UploadUuid = $uploadUuid
        Response   = $submitResponse
    }
}

if ($script:HexiumImportOnly) {
    return
}

$ModFolder               = $script:HxModFolder
$Version                 = $script:HxVersion
$Channel                 = $script:HxChannel
$AuthorName              = $script:HxAuthorName
$PackageName             = $script:HxPackageName
$ApiBaseUrl              = $script:HxApiBaseUrl
$Communities             = $script:HxCommunities
$Categories              = $script:HxCategories
$CommunityCategoriesJson = $script:HxCommunityCategoriesJson
$Token                   = $script:HxToken
$ArchivePath             = $script:HxArchivePath
$ReleaseTag              = $script:HxReleaseTag
$Nsfw                    = [switch]$script:HxNsfw
$DryRun                  = [switch]$script:HxDryRun
$ExtraArgs               = $script:HxExtraArgs

if (-not [string]::IsNullOrWhiteSpace($ReleaseTag)) {
    $parsedTag = Parse-ReleaseTag -TagName $ReleaseTag
    if ($parsedTag) {
        if ([string]::IsNullOrWhiteSpace($ModFolder)) { $ModFolder = $parsedTag.ModName }
        if ([string]::IsNullOrWhiteSpace($Version))   { $Version   = $parsedTag.Version }
        if ([string]::IsNullOrWhiteSpace($Channel))   { $Channel   = $parsedTag.Channel }
    }
}

if ([string]::IsNullOrWhiteSpace($ModFolder)) {
    throw "ModFolder (or -ReleaseTag) is required. Example: .\mod.ps1 hexium ValheimRAFT --dry-run"
}

. (Join-Path $PSScriptRoot "mod-common.ps1")

if ($ExtraArgs) {
    foreach ($arg in $ExtraArgs) {
        switch ($arg.ToLowerInvariant()) {
            "--dry-run" { $DryRun = $true }
            "-dry-run"  { $DryRun = $true }
            default     { throw "Unknown argument: '$arg'" }
        }
    }
}

$repoRoot = Get-ValheimRepoRoot -AnchorDir $PSScriptRoot
$mod = Resolve-ValheimMod -InputMod $ModFolder -RepoRoot $repoRoot

$modRoot = $mod.ModRoot
$modName = $mod.ModName

$effVersion = if (-not [string]::IsNullOrWhiteSpace($Version)) { $Version.Trim() } else { $mod.Version }
$effChannel = if (-not [string]::IsNullOrWhiteSpace($Channel)) { $Channel.Trim() } else { $mod.Channel }
$sv = Parse-SemVer $effVersion
$baseVer = if ($sv) { $sv.Base } else { $effVersion }
$isBeta = ($effChannel -and $effChannel.ToLowerInvariant() -ne "stable")
$fullVersion = if ($isBeta) { "$baseVer-$effChannel" } else { $baseVer }

$hexiumConfigPath = Join-Path $modRoot "hexium.json"
$hexiumCfg = if (Test-Path -LiteralPath $hexiumConfigPath -PathType Leaf) {
    Get-Content -LiteralPath $hexiumConfigPath -Raw | ConvertFrom-Json
} else {
    $null
}

$tsConfigPath = Join-Path $modRoot "thunderstore.json"
$tsCfg = if (Test-Path -LiteralPath $tsConfigPath -PathType Leaf) {
    Get-Content -LiteralPath $tsConfigPath -Raw | ConvertFrom-Json
} else {
    $null
}

$manifestPath = Resolve-ThunderstoreManifestPath -ModRoot $modRoot -IsBeta:$isBeta
$manifest = Read-ThunderstoreManifest -ManifestPath $manifestPath

$envAuthor = if (-not [string]::IsNullOrWhiteSpace($env:HEXIUM_AUTHOR_NAME)) {
    $env:HEXIUM_AUTHOR_NAME
} elseif (-not [string]::IsNullOrWhiteSpace($env:HEXIUM_NAMESPACE)) {
    $env:HEXIUM_NAMESPACE
} else {
    $null
}

$publishCfg = Resolve-HexiumPublishConfig `
    -FallbackModName $modName `
    -VersionNumber $baseVer `
    -Manifest $manifest `
    -HexiumConfig $hexiumCfg `
    -TsConfig $tsCfg `
    -AuthorNameOverride $AuthorName `
    -PackageNameOverride $PackageName `
    -ApiBaseUrlOverride $ApiBaseUrl `
    -CommunitiesOverride $Communities `
    -CategoriesOverride $Categories `
    -CommunityCategoriesJsonOverride $CommunityCategoriesJson `
    -NsfwOverride:$Nsfw `
    -EnvAuthorName $envAuthor `
    -EnvApiBaseUrl $env:HEXIUM_API_BASE_URL

$resolvedToken = if (-not [string]::IsNullOrWhiteSpace($Token)) {
    $Token.Trim()
} elseif (-not [string]::IsNullOrWhiteSpace($env:HEXIUM_AUTH_TOKEN)) {
    $env:HEXIUM_AUTH_TOKEN.Trim()
} elseif (-not [string]::IsNullOrWhiteSpace($env:HEXIUM_TOKEN)) {
    $env:HEXIUM_TOKEN.Trim()
} else {
    $null
}

if (-not $DryRun -and [string]::IsNullOrWhiteSpace($resolvedToken)) {
    throw "Hexium API token is required. Set `$env:HEXIUM_AUTH_TOKEN, `$env:HEXIUM_TOKEN, or pass -Token '<token>'."
}

$effReleaseTag = if (-not [string]::IsNullOrWhiteSpace($ReleaseTag)) {
    $ReleaseTag.Trim()
} else {
    "$modName-v$fullVersion"
}

$zipPath = $ArchivePath
$downloadedTempDir = $null
if ([string]::IsNullOrWhiteSpace($zipPath)) {
    if ($DryRun) {
        $zipPath = "<download *Thunderstore*.zip from GitHub release '$effReleaseTag'>"
    } else {
        if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
            throw "GitHub CLI ('gh') is required to download release assets for tag '$effReleaseTag'."
        }
        $downloadedTempDir = Join-Path ([System.IO.Path]::GetTempPath()) "hexium-release-$($effReleaseTag)-$([Guid]::NewGuid().ToString('N'))"
        New-Item -ItemType Directory -Path $downloadedTempDir -Force | Out-Null

        $ghRepo = Get-GitHubRepoSlug -RepoRoot $repoRoot
        $ghDlArgs = New-Object System.Collections.Generic.List[string]
        $ghDlArgs.Add("release")
        $ghDlArgs.Add("download")
        $ghDlArgs.Add($effReleaseTag)
        if ($ghRepo) {
            $ghDlArgs.Add("--repo")
            $ghDlArgs.Add($ghRepo)
        }
        $ghDlArgs.Add("--pattern")
        $ghDlArgs.Add("*Thunderstore*.zip")
        $ghDlArgs.Add("--dir")
        $ghDlArgs.Add($downloadedTempDir)

        Write-Host "Downloading Thunderstore-compatible archive from GitHub release '$effReleaseTag'..." -ForegroundColor Cyan
        & gh @ghDlArgs
        if ($LASTEXITCODE -ne 0) {
            throw "gh release download failed for tag '$effReleaseTag' with exit code $LASTEXITCODE. Ensure the GitHub release exists first (.\mod.ps1 release $($mod.Folder))."
        }
        $downloadedZips = @(Get-ChildItem -LiteralPath $downloadedTempDir -Filter "*.zip" -File | Sort-Object Name)
        if ($downloadedZips.Count -eq 0) {
            throw "No *Thunderstore*.zip asset found on GitHub release '$effReleaseTag'."
        }
        $zipPath = $downloadedZips[0].FullName
    }
}

$packagePageUrl = "$($publishCfg.SiteBaseUrl)/community/$($publishCfg.Communities[0])/p/$($publishCfg.AuthorName)/$($publishCfg.PackageName)/"
$previewPayload = (ConvertTo-HexiumSubmitPayload -Config $publishCfg -UploadUuid "<upload-uuid>") | ConvertTo-Json -Depth 10

if ($DryRun) {
    Write-Host "`n================ [DRY-RUN HEXIUM PREVIEW] ================" -ForegroundColor Cyan
    Write-Host "Mod Folder         : $($mod.RelPath) ($modName)"
    Write-Host "Manifest           : $(if ($manifestPath) { $manifestPath } else { '<not found - using fallback>' })"
    Write-Host "Author/Package     : $($publishCfg.AuthorName)/$($publishCfg.PackageName)"
    Write-Host "API Base URL       : $($publishCfg.ApiBaseUrl)"
    Write-Host "Communities        : $($publishCfg.Communities -join ', ')"
    Write-Host "Version            : $fullVersion (manifest semver: $($publishCfg.VersionNumber), channel: $effChannel)"
    Write-Host "NSFW               : $($publishCfg.HasNsfwContent)"
    Write-Host "Config File        : $(if ($hexiumCfg) { $hexiumConfigPath } elseif ($tsCfg) { "$tsConfigPath (fallback)" } else { '<defaults - optional hexium.json not present>' })"
    Write-Host "API Token          : $(if ($resolvedToken) { '<set>' } else { '<not set - set $env:HEXIUM_AUTH_TOKEN / $env:HEXIUM_TOKEN>' })"
    Write-Host "Release Tag        : $effReleaseTag"
    Write-Host "Archive Source     : $zipPath"
    Write-Host "Package URL        : $packagePageUrl"
    Write-Host "--- Planned /submission/submit/ payload ---" -ForegroundColor DarkGray
    Write-Host $previewPayload -ForegroundColor DarkGray
    Write-Host "==========================================================`n" -ForegroundColor Cyan
    return
}

try {
    $null = Test-HexiumPackageArchive -ZipPath $zipPath
    Write-Host "Publishing $($publishCfg.AuthorName)/$($publishCfg.PackageName) v$($publishCfg.VersionNumber) to Hexium..." -ForegroundColor Cyan
    $result = Publish-HexiumArchive -Config $publishCfg -ZipPath $zipPath -Token $resolvedToken

    Write-Host "Published $($publishCfg.AuthorName)/$($publishCfg.PackageName) v$($publishCfg.VersionNumber) to Hexium! (upload_uuid=$($result.UploadUuid), hidden=$($result.Hidden))" -ForegroundColor Green
    Write-Host "Package Page: $packagePageUrl" -ForegroundColor Green
} finally {
    if ($downloadedTempDir -and (Test-Path -LiteralPath $downloadedTempDir -PathType Container)) {
        Remove-Item -LiteralPath $downloadedTempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
