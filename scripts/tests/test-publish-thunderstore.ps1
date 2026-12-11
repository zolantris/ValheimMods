# Unit tests for scripts/publish-thunderstore.ps1 (defaults, overrides, manifest.json name, TOML generation).
# Run directly: powershell -File scripts/tests/test-publish-thunderstore.ps1

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

. (Join-Path $repoRoot "scripts\publish-thunderstore.ps1") -ImportFunctionsOnly

$script:Passed = 0
$script:Failed = 0

function Assert-Eq {
    param($Actual, $Expected, [string]$Message)
    if ($Actual -ne $Expected) {
        Write-Host "  [FAIL] $Message (expected '$Expected', got '$Actual')" -ForegroundColor Red
        $script:Failed++
    } else {
        Write-Host "  [PASS] $Message" -ForegroundColor Green
        $script:Passed++
    }
}

function Assert-Contains {
    param([string]$Haystack, [string]$Needle, [string]$Message)
    if (-not $Haystack.Contains($Needle)) {
        Write-Host "  [FAIL] $Message (missing '$Needle')" -ForegroundColor Red
        $script:Failed++
    } else {
        Write-Host "  [PASS] $Message" -ForegroundColor Green
        $script:Passed++
    }
}

Write-Host "=== Thunderstore Publish Script Unit Tests ===" -ForegroundColor Cyan

# 1. Defaults when no thunderstore.json or overrides are given
$manifest = [PSCustomObject]@{
    name           = "ValheimRAFT"
    version_number = "5.1.4"
    website_url    = "https://github.com/zolantris/ValheimMods/tree/main/src/ValheimRAFT"
    description    = 'ValheimRAFT - "ships" and vehicles'
    dependencies   = @("ValheimModding-Jotunn-2.30.0")
}

$cfgDefault = Resolve-ThunderstorePublishConfig -FallbackModName "FallbackName" -VersionNumber "5.1.4" -Manifest $manifest
Assert-Eq $cfgDefault.Namespace "zolantris" "Default namespace is zolantris"
Assert-Eq $cfgDefault.PackageName "ValheimRAFT" "Package name comes from manifest.json"
Assert-Eq $cfgDefault.Repository "https://thunderstore.io" "Default repository is https://thunderstore.io"
Assert-Eq ($cfgDefault.Communities -join ",") "valheim" "Default community is valheim"
Assert-Eq ($cfgDefault.Categories -join ",") "mods" "Default category is mods"
Assert-Eq $cfgDefault.ContainsNsfwContent $false "Default NSFW is false"
Assert-Eq $cfgDefault.Dependencies["ValheimModding-Jotunn"] "2.30.0" "Parses manifest dependency key and version"

# 2. Side-publish overrides via CLI take precedence over env and thunderstore.json
$tsCfg = [PSCustomObject]@{
    namespace      = "zolantris"
    communities    = @("valheim")
    categories     = @("mods")
    hasNsfwContent = $false
}
$cfgOverride = Resolve-ThunderstorePublishConfig `
    -FallbackModName "ValheimRAFT" `
    -VersionNumber "5.2.0" `
    -Manifest $manifest `
    -TsConfig $tsCfg `
    -NamespaceOverride "otherteam" `
    -PackageNameOverride "ValheimRAFTFork" `
    -RepositoryOverride "https://custom.thunderstore.io/" `
    -CommunitiesOverride @("valheim", "valheim-test") `
    -CategoriesOverride @("mods", "ships") `
    -NsfwOverride `
    -EnvNamespace "envteam"

Assert-Eq $cfgOverride.Namespace "otherteam" "CLI namespace override beats env and thunderstore.json"
Assert-Eq $cfgOverride.PackageName "ValheimRAFTFork" "CLI package name override beats manifest.json"
Assert-Eq $cfgOverride.Repository "https://custom.thunderstore.io" "CLI repository override trims trailing slash"
Assert-Eq ($cfgOverride.Communities -join ",") "valheim,valheim-test" "CLI communities override applies"
Assert-Eq ($cfgOverride.Categories -join ",") "mods,ships" "CLI categories override applies"
Assert-Eq $cfgOverride.ContainsNsfwContent $true "CLI NSFW override applies"

# 3. Env namespace override beats thunderstore.json when CLI override is omitted
$cfgEnv = Resolve-ThunderstorePublishConfig `
    -FallbackModName "ValheimRAFT" `
    -VersionNumber "5.1.4" `
    -Manifest $manifest `
    -TsConfig $tsCfg `
    -EnvNamespace "envteam"
Assert-Eq $cfgEnv.Namespace "envteam" "Env namespace override beats thunderstore.json"

# 4. TOML generation
$toml = ConvertTo-ThunderstoreToml -Config $cfgDefault
Assert-Contains $toml 'schemaVersion = "0.0.1"' "TOML includes schemaVersion"
Assert-Contains $toml 'namespace = "zolantris"' "TOML includes namespace"
Assert-Contains $toml 'name = "ValheimRAFT"' "TOML includes manifest name"
Assert-Contains $toml 'versionNumber = "5.1.4"' "TOML includes versionNumber"
Assert-Contains $toml 'description = "ValheimRAFT - \"ships\" and vehicles"' "TOML escapes quotes in description"
Assert-Contains $toml '"ValheimModding-Jotunn" = "2.30.0"' "TOML includes parsed dependencies"
Assert-Contains $toml 'repository = "https://thunderstore.io"' "TOML includes repository"
Assert-Contains $toml 'communities = [ "valheim" ]' "TOML includes communities"
Assert-Contains $toml '"valheim" = [ "mods" ]' "TOML includes community categories"

# 5. Release tag parsing (for downloading release assets without rebuilding)
$tagStable = Parse-ReleaseTag -TagName "ValheimRAFT-v5.1.4"
Assert-Eq $tagStable.ModName "ValheimRAFT" "Parses mod name from stable release tag"
Assert-Eq $tagStable.Version "5.1.4" "Parses semver from stable release tag"
Assert-Eq $tagStable.Channel "stable" "Defaults channel to stable when omitted in tag"

$tagBeta = Parse-ReleaseTag -TagName "ValheimRAFT-v5.1.4-beta"
Assert-Eq $tagBeta.ModName "ValheimRAFT" "Parses mod name from beta release tag"
Assert-Eq $tagBeta.Version "5.1.4" "Parses semver from beta release tag"
Assert-Eq $tagBeta.Channel "beta" "Parses channel from prerelease tag"

$tagInvalid = Parse-ReleaseTag -TagName "not-a-release-tag"
Assert-Eq $tagInvalid $null "Returns null for non-matching tag"

Write-Host "`nResults: $($script:Passed) passed, $($script:Failed) failed" -ForegroundColor $(if ($script:Failed -eq 0) { "Green" } else { "Red" })
if ($script:Failed -gt 0) {
    exit 1
}
