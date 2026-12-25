# Unit tests for scripts/publish-hexium.ps1 (config resolution, payload, archive validation, upload & abort flow).
# Run directly: powershell -File scripts/tests/test-publish-hexium.ps1

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

. (Join-Path $repoRoot "scripts\publish-hexium.ps1") -ImportFunctionsOnly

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

function Assert-True {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) {
        Write-Host "  [FAIL] $Message" -ForegroundColor Red
        $script:Failed++
    } else {
        Write-Host "  [PASS] $Message" -ForegroundColor Green
        $script:Passed++
    }
}

function Assert-Throws {
    param([scriptblock]$ScriptBlock, [string]$ExpectedSubstring, [string]$Message)
    try {
        & $ScriptBlock
        Write-Host "  [FAIL] $Message (did not throw)" -ForegroundColor Red
        $script:Failed++
    } catch {
        $errMsg = $_.Exception.Message
        if ($ExpectedSubstring -and -not $errMsg.Contains($ExpectedSubstring)) {
            Write-Host "  [FAIL] $Message (expected error containing '$ExpectedSubstring', got '$errMsg')" -ForegroundColor Red
            $script:Failed++
        } else {
            Write-Host "  [PASS] $Message" -ForegroundColor Green
            $script:Passed++
        }
    }
}

function New-TestPackageZip {
    param(
        [string]$ZipPath,
        [string]$ManifestJson,
        [bool]$IncludeReadme = $true,
        [bool]$IncludeIcon = $true
    )
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path -LiteralPath $ZipPath) {
        Remove-Item -LiteralPath $ZipPath -Force
    }
    $zip = [System.IO.Compression.ZipFile]::Open($ZipPath, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        $entry = $zip.CreateEntry("manifest.json")
        $sw = New-Object System.IO.StreamWriter($entry.Open())
        $sw.Write($ManifestJson)
        $sw.Dispose()

        if ($IncludeReadme) {
            $e2 = $zip.CreateEntry("README.md")
            $sw2 = New-Object System.IO.StreamWriter($e2.Open())
            $sw2.Write("# Test Mod")
            $sw2.Dispose()
        }
        if ($IncludeIcon) {
            $e3 = $zip.CreateEntry("icon.png")
            $s3 = $e3.Open()
            $bytes = [byte[]](0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)
            $s3.Write($bytes, 0, $bytes.Length)
            $s3.Dispose()
        }
    } finally {
        $zip.Dispose()
    }
}

Write-Host "=== Hexium Publish Script Unit Tests ===" -ForegroundColor Cyan

$manifest = [PSCustomObject]@{
    name           = "ValheimRAFT"
    version_number = "5.1.4"
    website_url    = "https://github.com/zolantris/ValheimMods/tree/main/src/ValheimRAFT"
    description    = "Ships and vehicles"
    dependencies   = @("ValheimModding-Jotunn-2.30.3")
}

# 1. Defaults when no hexium.json, thunderstore.json, or overrides are provided
$cfgDefault = Resolve-HexiumPublishConfig -FallbackModName "FallbackName" -VersionNumber "5.1.4" -Manifest $manifest
Assert-Eq $cfgDefault.AuthorName "zolantris" "Default author is zolantris"
Assert-Eq $cfgDefault.PackageName "ValheimRAFT" "Package name comes from manifest.json"
Assert-Eq $cfgDefault.ApiBaseUrl "https://hexium.gg/api/experimental" "Default API base URL is Hexium experimental API"
Assert-Eq $cfgDefault.SiteBaseUrl "https://hexium.gg" "Site base URL strips /api path"
Assert-Eq ($cfgDefault.Communities -join ",") "valheim" "Default community is valheim"
Assert-Eq ($cfgDefault.CommunityCategories["valheim"] -join ",") "Client & Server,Open Source" "Default categories are valid Hexium Valheim categories"
Assert-Eq $cfgDefault.HasNsfwContent $false "Default NSFW is false"

# 2. Fallback to thunderstore.json when hexium.json is absent
$tsCfg = [PSCustomObject]@{
    namespace      = "tsteam"
    communities    = @("valheim", "valheim-beta")
    hasNsfwContent = $true
}
$cfgTsFallback = Resolve-HexiumPublishConfig -FallbackModName "ValheimRAFT" -VersionNumber "5.1.4" -Manifest $manifest -TsConfig $tsCfg
Assert-Eq $cfgTsFallback.AuthorName "tsteam" "Falls back to thunderstore.json namespace"
Assert-Eq ($cfgTsFallback.Communities -join ",") "valheim,valheim-beta" "Falls back to thunderstore.json communities"
Assert-Eq $cfgTsFallback.HasNsfwContent $true "Falls back to thunderstore.json hasNsfwContent"

# 3. hexium.json communityCategories and authorName
$hxCfg = [PSCustomObject]@{
    authorName          = "hxteam"
    apiBaseUrl          = "https://staging.hexium.gg/api/experimental/"
    communityCategories = [PSCustomObject]@{
        valheim = @("Building", "Client & Server", "Vehicles")
    }
    hasNsfwContent      = $false
}
$cfgHx = Resolve-HexiumPublishConfig -FallbackModName "ValheimRAFT" -VersionNumber "5.1.4" -Manifest $manifest -HexiumConfig $hxCfg -TsConfig $tsCfg
Assert-Eq $cfgHx.AuthorName "hxteam" "hexium.json authorName beats thunderstore.json namespace"
Assert-Eq $cfgHx.ApiBaseUrl "https://staging.hexium.gg/api/experimental" "Trims trailing slash from apiBaseUrl"
Assert-Eq ($cfgHx.CommunityCategories["valheim"] -join ",") "Building,Client & Server,Vehicles" "Reads communityCategories from hexium.json"
Assert-Eq $cfgHx.HasNsfwContent $false "hexium.json hasNsfwContent overrides thunderstore.json"

# 4. Env overrides beat hexium.json
$cfgEnv = Resolve-HexiumPublishConfig -FallbackModName "ValheimRAFT" -VersionNumber "5.1.4" -Manifest $manifest -HexiumConfig $hxCfg -EnvAuthorName "envteam" -EnvApiBaseUrl "https://env.hexium.gg/api/experimental/"
Assert-Eq $cfgEnv.AuthorName "envteam" "Env author override beats hexium.json"
Assert-Eq $cfgEnv.ApiBaseUrl "https://env.hexium.gg/api/experimental" "Env API base URL override beats hexium.json"

# 5. CLI overrides beat env and hexium.json
$cfgOverride = Resolve-HexiumPublishConfig `
    -FallbackModName "ValheimRAFT" `
    -VersionNumber "5.2.0" `
    -Manifest $manifest `
    -HexiumConfig $hxCfg `
    -AuthorNameOverride "cliteam" `
    -PackageNameOverride "ValheimRAFTFork" `
    -ApiBaseUrlOverride "https://cli.hexium.gg/api/experimental/" `
    -CommunityCategoriesJsonOverride '{"valheim":["Open Source","Tools"]}' `
    -NsfwOverride `
    -EnvAuthorName "envteam"
Assert-Eq $cfgOverride.AuthorName "cliteam" "CLI author override beats env and hexium.json"
Assert-Eq $cfgOverride.PackageName "ValheimRAFTFork" "CLI package name override beats manifest.json"
Assert-Eq $cfgOverride.ApiBaseUrl "https://cli.hexium.gg/api/experimental" "CLI API base URL override applies"
Assert-Eq ($cfgOverride.CommunityCategories["valheim"] -join ",") "Open Source,Tools" "CLI communityCategories JSON override applies"
Assert-Eq $cfgOverride.HasNsfwContent $true "CLI NSFW override applies"

# 6. Submit payload schema
$payload = ConvertTo-HexiumSubmitPayload -Config $cfgHx -UploadUuid "uuid-123"
Assert-Eq $payload.author_name "hxteam" "Payload author_name matches config"
Assert-Eq $payload.upload_uuid "uuid-123" "Payload upload_uuid matches upload"
Assert-Eq ($payload.communities -join ",") "valheim" "Payload communities match config keys"
Assert-Eq $payload.categories.Count 0 "Payload legacy categories array is empty"
Assert-Eq $payload.has_nsfw_content $false "Payload has_nsfw_content matches config"
Assert-Eq ($payload.community_categories["valheim"] -join ",") "Building,Client & Server,Vehicles" "Payload community_categories matches config"

# 7. Archive validation & mocked multipart upload/abort flow
$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) "hexium-tests-$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null
try {
    $validZip = Join-Path $tempDir "ValheimRAFT-5.1.4.zip"
    $validManifestJson = $manifest | ConvertTo-Json -Compress
    New-TestPackageZip -ZipPath $validZip -ManifestJson $validManifestJson
    $parsedManifest = Test-HexiumPackageArchive -ZipPath $validZip
    Assert-Eq $parsedManifest.name "ValheimRAFT" "Valid archive passes validation"

    $missingIconZip = Join-Path $tempDir "missing-icon.zip"
    New-TestPackageZip -ZipPath $missingIconZip -ManifestJson $validManifestJson -IncludeIcon $false
    Assert-Throws { Test-HexiumPackageArchive -ZipPath $missingIconZip } "icon.png" "Throws when icon.png is missing"

    $badVerZip = Join-Path $tempDir "bad-ver.zip"
    $badManifestJson = ([PSCustomObject]@{
        name           = "ValheimRAFT"
        version_number = "5.1.4-beta"
        website_url    = "https://example.com"
        description    = "desc"
        dependencies   = @()
    }) | ConvertTo-Json -Compress
    New-TestPackageZip -ZipPath $badVerZip -ManifestJson $badManifestJson
    Assert-Throws { Test-HexiumPackageArchive -ZipPath $badVerZip } "semver" "Throws when version_number is not X.Y.Z semver"

    # Mock successful 2-part upload
    $zipLen = (Get-Item -LiteralPath $validZip).Length
    $firstLen = [Math]::Floor($zipLen / 2)
    $secondLen = $zipLen - $firstLen
    $calls = New-Object System.Collections.Generic.List[string]
    $uploadedSizes = New-Object System.Collections.Generic.List[int]

    $mockJsonOk = {
        param($uri, $token, $body)
        $calls.Add($uri)
        if ($uri.EndsWith("/usermedia/initiate-upload/")) {
            return [PSCustomObject]@{
                user_media  = [PSCustomObject]@{ uuid = "upload-abc" }
                upload_urls = @(
                    [PSCustomObject]@{ url = "https://upload.local/part1"; offset = 0; length = $firstLen; part_number = 1 },
                    [PSCustomObject]@{ url = "https://upload.local/part2"; offset = $firstLen; length = $secondLen; part_number = 2 }
                )
            }
        }
        if ($uri.EndsWith("/usermedia/upload-abc/finish-upload/")) {
            Assert-Eq $body.parts.Count 2 "finish-upload receives both part ETags"
            return [PSCustomObject]@{ ok = $true }
        }
        if ($uri.EndsWith("/submission/submit/")) {
            Assert-Eq $body.upload_uuid "upload-abc" "submit receives upload_uuid"
            Assert-Eq $body.author_name "hxteam" "submit receives author_name"
            return [PSCustomObject]@{ hidden = $true }
        }
        throw "Unexpected URI: $uri"
    }
    $mockUploadOk = {
        param($uri, $bytes)
        $uploadedSizes.Add($bytes.Length)
        if ($uri.EndsWith("part1")) { return '"etag-1"' }
        return '"etag-2"'
    }

    $pubResult = Publish-HexiumArchive -Config $cfgHx -ZipPath $validZip -Token "hexium_test" -InvokeJson $mockJsonOk -UploadPart $mockUploadOk
    Assert-Eq $pubResult.UploadUuid "upload-abc" "Publish returns upload_uuid"
    Assert-Eq $pubResult.Hidden $true "Publish reports hidden flag from Hexium response"
    Assert-Eq ($uploadedSizes[0] + $uploadedSizes[1]) $zipLen "Uploaded chunks cover full archive size"
    Assert-Eq $calls.Count 3 "Calls initiate, finish, and submit in happy path"

    # Mock failed part upload -> must call abort-upload
    $abortCalled = $false
    $mockJsonAbort = {
        param($uri, $token, $body)
        if ($uri.EndsWith("/usermedia/initiate-upload/")) {
            return [PSCustomObject]@{
                user_media  = [PSCustomObject]@{ uuid = "upload-fail" }
                upload_urls = @(
                    [PSCustomObject]@{ url = "https://upload.local/fail"; offset = 0; length = $zipLen; part_number = 1 }
                )
            }
        }
        if ($uri.EndsWith("/usermedia/upload-fail/abort-upload/")) {
            $script:abortCalled = $true
            return [PSCustomObject]@{ aborted = $true }
        }
        throw "Unexpected URI: $uri"
    }
    $mockUploadFail = {
        param($uri, $bytes)
        throw "Simulated part failure"
    }

    Assert-Throws {
        Publish-HexiumArchive -Config $cfgHx -ZipPath $validZip -Token "hexium_test" -InvokeJson $mockJsonAbort -UploadPart $mockUploadFail
    } "Simulated part failure" "Preserves original upload failure exception"
    Assert-True $abortCalled "Calls abort-upload when a part upload fails"
} finally {
    if (Test-Path -LiteralPath $tempDir) {
        Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Host "`nResults: $($script:Passed) passed, $($script:Failed) failed" -ForegroundColor $(if ($script:Failed -eq 0) { "Green" } else { "Red" })
if ($script:Failed -gt 0) {
    exit 1
}
