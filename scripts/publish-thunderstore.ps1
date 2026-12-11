[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string]$ModFolder,
    [string]$Version,
    [string]$Channel,
    [Alias("Team")]
    [string]$Namespace,
    [string]$PackageName,
    [string]$Repository,
    [string[]]$Communities,
    [string[]]$Categories,
    [string]$Token,
    [string]$ArchivePath,
    [string]$ReleaseTag,
    [string]$ConfigPath,
    [switch]$Nsfw,
    [switch]$AutoInstallTcli,
    [switch]$DryRun,
    [switch]$ImportFunctionsOnly,
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs
)

$ErrorActionPreference = "Stop"

function Parse-ReleaseTag {
    param(
        [Parameter(Mandatory = $true)]
        [string]$TagName
    )

    $trimmed = $TagName.Trim()
    if ($trimmed -match '^(?<mod>.+)-v(?<ver>\d+\.\d+\.\d+)(?:-(?<channel>[A-Za-z0-9._-]+))?$') {
        $ch = if (-not [string]::IsNullOrWhiteSpace($Matches['channel'])) { $Matches['channel'] } else { 'stable' }
        return [PSCustomObject]@{
            ModName = $Matches['mod']
            Version = $Matches['ver']
            Channel = $ch
        }
    }
    return $null
}

function Resolve-ThunderstoreManifestPath {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ModRoot,
        [bool]$IsBeta = $false
    )

    if ($IsBeta) {
        $betaManifest = Join-Path (Join-Path $ModRoot "ThunderstoreBeta") "manifest.json"
        if (Test-Path -LiteralPath $betaManifest -PathType Leaf) {
            return $betaManifest
        }
    }

    $stableManifest = Join-Path (Join-Path $ModRoot "Thunderstore") "manifest.json"
    if (Test-Path -LiteralPath $stableManifest -PathType Leaf) {
        return $stableManifest
    }

    return $null
}

function Read-ThunderstoreManifest {
    param(
        [string]$ManifestPath
    )

    if ([string]::IsNullOrWhiteSpace($ManifestPath) -or -not (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) {
        return $null
    }

    return (Get-Content -LiteralPath $ManifestPath -Raw | ConvertFrom-Json)
}

function Escape-TomlString {
    param([AllowNull()][string]$Value)
    if ($null -eq $Value) { return "" }
    $escaped = $Value.Replace('\', '\\').Replace('"', '\"').Replace("`r", "").Replace("`n", '\n')
    return $escaped
}

function Resolve-ThunderstorePublishConfig {
    param(
        [Parameter(Mandatory = $true)]
        [string]$FallbackModName,
        [Parameter(Mandatory = $true)]
        [string]$VersionNumber,
        $Manifest = $null,
        $TsConfig = $null,
        [string]$NamespaceOverride = $null,
        [string]$PackageNameOverride = $null,
        [string]$RepositoryOverride = $null,
        [string[]]$CommunitiesOverride = $null,
        [string[]]$CategoriesOverride = $null,
        [switch]$NsfwOverride,
        [string]$EnvNamespace = $null,
        [string]$EnvRepository = $null
    )

    $effNamespace = if (-not [string]::IsNullOrWhiteSpace($NamespaceOverride)) {
        $NamespaceOverride.Trim()
    } elseif (-not [string]::IsNullOrWhiteSpace($EnvNamespace)) {
        $EnvNamespace.Trim()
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

    $effDescription = if ($Manifest -and -not [string]::IsNullOrWhiteSpace([string]$Manifest.description)) {
        ([string]$Manifest.description).Trim()
    } else {
        "$effPackageName mod for Valheim."
    }

    $effWebsiteUrl = if ($Manifest -and -not [string]::IsNullOrWhiteSpace([string]$Manifest.website_url)) {
        ([string]$Manifest.website_url).Trim()
    } else {
        "https://github.com/zolantris/ValheimMods"
    }

    $effRepository = if (-not [string]::IsNullOrWhiteSpace($RepositoryOverride)) {
        $RepositoryOverride.Trim().TrimEnd('/')
    } elseif (-not [string]::IsNullOrWhiteSpace($EnvRepository)) {
        $EnvRepository.Trim().TrimEnd('/')
    } elseif ($TsConfig -and -not [string]::IsNullOrWhiteSpace([string]$TsConfig.repository)) {
        ([string]$TsConfig.repository).Trim().TrimEnd('/')
    } else {
        "https://thunderstore.io"
    }

    [string[]]$effCommunities = if ($CommunitiesOverride -and $CommunitiesOverride.Count -gt 0) {
        @($CommunitiesOverride | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
    } elseif ($TsConfig -and $TsConfig.communities) {
        @($TsConfig.communities | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
    } else {
        @("valheim")
    }

    [string[]]$effCategories = if ($CategoriesOverride -and $CategoriesOverride.Count -gt 0) {
        @($CategoriesOverride | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
    } elseif ($TsConfig -and $TsConfig.categories) {
        @($TsConfig.categories | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
    } else {
        @("mods")
    }

    $hasNsfw = if ($NsfwOverride) {
        $true
    } elseif ($TsConfig -and $null -ne $TsConfig.hasNsfwContent) {
        [bool]$TsConfig.hasNsfwContent
    } else {
        $false
    }

    $dependencies = [ordered]@{}
    if ($Manifest -and $Manifest.dependencies) {
        foreach ($dep in @($Manifest.dependencies)) {
            $depStr = ([string]$dep).Trim()
            if ([string]::IsNullOrWhiteSpace($depStr)) { continue }
            $lastDash = $depStr.LastIndexOf('-')
            if ($lastDash -gt 0 -and $lastDash -lt ($depStr.Length - 1)) {
                $depKey = $depStr.Substring(0, $lastDash)
                $depVer = $depStr.Substring($lastDash + 1)
                $dependencies[$depKey] = $depVer
            }
        }
    }

    return [PSCustomObject]@{
        Namespace           = $effNamespace
        PackageName         = $effPackageName
        VersionNumber       = $effVersion
        Description         = $effDescription
        WebsiteUrl          = $effWebsiteUrl
        Repository          = $effRepository
        Communities         = $effCommunities
        Categories          = $effCategories
        ContainsNsfwContent = $hasNsfw
        Dependencies        = $dependencies
    }
}

function ConvertTo-ThunderstoreToml {
    param(
        [Parameter(Mandatory = $true)]
        $Config
    )

    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('[config]')
    $lines.Add('schemaVersion = "0.0.1"')
    $lines.Add('')
    $lines.Add('[package]')
    $lines.Add("namespace = `"$(Escape-TomlString $Config.Namespace)`"")
    $lines.Add("name = `"$(Escape-TomlString $Config.PackageName)`"")
    $lines.Add("versionNumber = `"$(Escape-TomlString $Config.VersionNumber)`"")
    $lines.Add("description = `"$(Escape-TomlString $Config.Description)`"")
    $lines.Add("websiteUrl = `"$(Escape-TomlString $Config.WebsiteUrl)`"")
    $lines.Add("containsNsfwContent = $(if ($Config.ContainsNsfwContent) { 'true' } else { 'false' })")
    $lines.Add('')
    $lines.Add('[package.dependencies]')
    if ($Config.Dependencies -and $Config.Dependencies.Count -gt 0) {
        foreach ($key in $Config.Dependencies.Keys) {
            $lines.Add("`"$(Escape-TomlString $key)`" = `"$(Escape-TomlString $Config.Dependencies[$key])`"")
        }
    }
    $lines.Add('')
    $lines.Add('[publish]')
    $lines.Add("repository = `"$(Escape-TomlString $Config.Repository)`"")
    $commList = (@($Config.Communities | ForEach-Object { "`"$(Escape-TomlString $_)`"" })) -join ', '
    $lines.Add("communities = [ $commList ]")
    $lines.Add('')
    $lines.Add('[publish.categories]')
    $catList = (@($Config.Categories | ForEach-Object { "`"$(Escape-TomlString $_)`"" })) -join ', '
    foreach ($c in $Config.Communities) {
        $lines.Add("`"$(Escape-TomlString $c)`" = [ $catList ]")
    }

    return ($lines -join "`n") + "`n"
}

if ($ImportFunctionsOnly) {
    return
}

if (-not [string]::IsNullOrWhiteSpace($ReleaseTag)) {
    $parsedTag = Parse-ReleaseTag -TagName $ReleaseTag
    if ($parsedTag) {
        if ([string]::IsNullOrWhiteSpace($ModFolder)) { $ModFolder = $parsedTag.ModName }
        if ([string]::IsNullOrWhiteSpace($Version))   { $Version   = $parsedTag.Version }
        if ([string]::IsNullOrWhiteSpace($Channel))   { $Channel   = $parsedTag.Channel }
    }
}

if ([string]::IsNullOrWhiteSpace($ModFolder)) {
    throw "ModFolder (or -ReleaseTag) is required. Example: .\mod.ps1 thunderstore ValheimRAFT --dry-run"
}

. (Join-Path $PSScriptRoot "mod-common.ps1")
. (Join-Path $PSScriptRoot "install-tcli.ps1") -ImportFunctionsOnly

if ($ExtraArgs) {
    foreach ($arg in $ExtraArgs) {
        switch ($arg.ToLowerInvariant()) {
            "--dry-run"      { $DryRun = $true }
            "-dry-run"       { $DryRun = $true }
            "--yes"          { $AutoInstallTcli = $true }
            "-y"             { $AutoInstallTcli = $true }
            default          { throw "Unknown argument: '$arg'" }
        }
    }
}

$repoRoot = Get-ValheimRepoRoot -AnchorDir $PSScriptRoot
$mod = Resolve-ValheimMod -InputMod $ModFolder -RepoRoot $repoRoot
$modSyncCfg = Get-ModSyncConfig -RepoRoot $repoRoot

$modRoot = $mod.ModRoot
$modName = $mod.ModName

# Resolve version and channel
$effVersion = if (-not [string]::IsNullOrWhiteSpace($Version)) { $Version.Trim() } else { $mod.Version }
$effChannel = if (-not [string]::IsNullOrWhiteSpace($Channel)) { $Channel.Trim() } else { $mod.Channel }
$sv = Parse-SemVer $effVersion
$baseVer = if ($sv) { $sv.Base } else { $effVersion }
$isBeta = ($effChannel -and $effChannel.ToLowerInvariant() -ne "stable")
$fullVersion = if ($isBeta) { "$baseVer-$effChannel" } else { $baseVer }

# Read optional src/<Mod>/thunderstore.json and Thunderstore/manifest.json
$tsConfigPath = Join-Path $modRoot "thunderstore.json"
$tsCfg = if (Test-Path -LiteralPath $tsConfigPath -PathType Leaf) {
    Get-Content -LiteralPath $tsConfigPath -Raw | ConvertFrom-Json
} else {
    $null
}

$manifestPath = Resolve-ThunderstoreManifestPath -ModRoot $modRoot -IsBeta:$isBeta
$manifest = Read-ThunderstoreManifest -ManifestPath $manifestPath

$envNamespace = if (-not [string]::IsNullOrWhiteSpace($env:THUNDERSTORE_NAMESPACE)) {
    $env:THUNDERSTORE_NAMESPACE
} elseif (-not [string]::IsNullOrWhiteSpace($env:TCLI_PACKAGE_NAMESPACE)) {
    $env:TCLI_PACKAGE_NAMESPACE
} else {
    $null
}

$publishCfg = Resolve-ThunderstorePublishConfig `
    -FallbackModName $modName `
    -VersionNumber $baseVer `
    -Manifest $manifest `
    -TsConfig $tsCfg `
    -NamespaceOverride $Namespace `
    -PackageNameOverride $PackageName `
    -RepositoryOverride $Repository `
    -CommunitiesOverride $Communities `
    -CategoriesOverride $Categories `
    -NsfwOverride:$Nsfw `
    -EnvNamespace $envNamespace `
    -EnvRepository $env:THUNDERSTORE_REPOSITORY

# Resolve API token (never stored in thunderstore.json)
$resolvedToken = if (-not [string]::IsNullOrWhiteSpace($Token)) {
    $Token.Trim()
} elseif (-not [string]::IsNullOrWhiteSpace($env:TCLI_AUTH_TOKEN)) {
    $env:TCLI_AUTH_TOKEN.Trim()
} elseif (-not [string]::IsNullOrWhiteSpace($env:THUNDERSTORE_TOKEN)) {
    $env:THUNDERSTORE_TOKEN.Trim()
} elseif (-not [string]::IsNullOrWhiteSpace($env:TS_TOKEN)) {
    $env:TS_TOKEN.Trim()
} else {
    $null
}

if (-not $DryRun -and [string]::IsNullOrWhiteSpace($resolvedToken)) {
    throw "Thunderstore API token is required. Set `$env:TCLI_AUTH_TOKEN, `$env:THUNDERSTORE_TOKEN, `$env:TS_TOKEN, or pass -Token '<token>'."
}

# Always pull the Thunderstore archive from the GitHub release tag (never build locally)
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
        $downloadedTempDir = Join-Path ([System.IO.Path]::GetTempPath()) "ts-release-$($effReleaseTag)-$([Guid]::NewGuid().ToString('N'))"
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

        Write-Host "Downloading Thunderstore archive from GitHub release '$effReleaseTag'..." -ForegroundColor Cyan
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

$zipExists = if (-not [string]::IsNullOrWhiteSpace($zipPath) -and -not ($DryRun -and [string]::IsNullOrWhiteSpace($ArchivePath))) {
    Test-Path -LiteralPath $zipPath -PathType Leaf
} else {
    $false
}
if (-not $DryRun -and -not $zipExists) {
    throw "Thunderstore archive not found at '$zipPath'."
}

$zipSize = if ($zipExists) { (Get-Item -LiteralPath $zipPath).Length } else { 0 }
$packagePageUrl = "$($publishCfg.Repository)/c/$($publishCfg.Communities[0])/p/$($publishCfg.Namespace)/$($publishCfg.PackageName)/"
$generatedToml = ConvertTo-ThunderstoreToml -Config $publishCfg
$tcliPath = Find-TcliCommand

if ($DryRun) {
    Write-Host "`n================ [DRY-RUN THUNDERSTORE PREVIEW] ================" -ForegroundColor Cyan
    Write-Host "Mod Folder         : $($mod.RelPath) ($modName)"
    Write-Host "Manifest           : $(if ($manifestPath) { $manifestPath } else { '<not found - using fallback>' })"
    Write-Host "Namespace/Package  : $($publishCfg.Namespace)/$($publishCfg.PackageName)"
    Write-Host "Repository         : $($publishCfg.Repository)"
    Write-Host "Communities        : $($publishCfg.Communities -join ', ')"
    Write-Host "Categories         : $($publishCfg.Categories -join ', ')"
    Write-Host "Version            : $fullVersion (manifest semver: $($publishCfg.VersionNumber), channel: $effChannel)"
    Write-Host "NSFW               : $($publishCfg.ContainsNsfwContent)"
    Write-Host "Config File        : $(if ($ConfigPath) { $ConfigPath } elseif ($tsCfg) { $tsConfigPath } else { '<defaults - optional thunderstore.json not present>' })"
    Write-Host "tcli               : $(if ($tcliPath) { $tcliPath } else { '<not installed - will prompt to install on live publish>' })"
    Write-Host "API Token          : $(if ($resolvedToken) { '<set>' } else { '<not set - set $env:TCLI_AUTH_TOKEN / $env:THUNDERSTORE_TOKEN / $env:TS_TOKEN>' })"
    Write-Host "Release Tag        : $effReleaseTag"
    Write-Host "Archive Source     : $zipPath"
    Write-Host "Package URL        : $packagePageUrl"
    if ([string]::IsNullOrWhiteSpace($ConfigPath)) {
        Write-Host "--- Generated thunderstore.toml ---" -ForegroundColor DarkGray
        Write-Host $generatedToml.TrimEnd() -ForegroundColor DarkGray
    }
    Write-Host "================================================================`n" -ForegroundColor Cyan
    return
}

$tcliExe = Ensure-TcliInstalled -AutoInstall:$AutoInstallTcli

$tempTomlPath = $null
$effectiveConfigPath = $ConfigPath
if ([string]::IsNullOrWhiteSpace($effectiveConfigPath)) {
    $tempTomlPath = Join-Path ([System.IO.Path]::GetTempPath()) "thunderstore-$($publishCfg.Namespace)-$($publishCfg.PackageName)-$([Guid]::NewGuid().ToString('N')).toml"
    Set-Content -LiteralPath $tempTomlPath -Value $generatedToml -Encoding UTF8
    $effectiveConfigPath = $tempTomlPath
} elseif (-not (Test-Path -LiteralPath $effectiveConfigPath -PathType Leaf)) {
    throw "Custom Thunderstore config file not found at '$effectiveConfigPath'."
}

$prevAuthToken = $env:TCLI_AUTH_TOKEN
try {
    $env:TCLI_AUTH_TOKEN = $resolvedToken
    Write-Host "Publishing $($publishCfg.Namespace)/$($publishCfg.PackageName) v$($publishCfg.VersionNumber) via tcli..." -ForegroundColor Cyan
    & $tcliExe publish --config-path $effectiveConfigPath --file $zipPath
    if ($LASTEXITCODE -ne 0) {
        throw "tcli publish failed with exit code $LASTEXITCODE."
    }

    Write-Host "Published $($publishCfg.Namespace)/$($publishCfg.PackageName) v$($publishCfg.VersionNumber) to Thunderstore!" -ForegroundColor Green
    Write-Host "Package Page: $packagePageUrl" -ForegroundColor Green
} finally {
    if ($null -eq $prevAuthToken) {
        Remove-Item Env:TCLI_AUTH_TOKEN -ErrorAction SilentlyContinue
    } else {
        $env:TCLI_AUTH_TOKEN = $prevAuthToken
    }
    if ($tempTomlPath -and (Test-Path -LiteralPath $tempTomlPath -PathType Leaf)) {
        Remove-Item -LiteralPath $tempTomlPath -Force -ErrorAction SilentlyContinue
    }
    if ($downloadedTempDir -and (Test-Path -LiteralPath $downloadedTempDir -PathType Container)) {
        Remove-Item -LiteralPath $downloadedTempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
