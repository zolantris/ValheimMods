[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$ManagedDataPath = "",
    [string]$OutputDir = "",
    [string]$Version = "",
    [ValidateSet("", "patch", "minor", "major")]
    [string]$Bump = "",
    [switch]$SkipTests,
    [switch]$SkipCompile,
    [switch]$NoRestore,
    [switch]$DryRun
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "mod-common.ps1")

$repoRoot = Get-ValheimRepoRoot -AnchorDir $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($ManagedDataPath)) {
    $ManagedDataPath = Join-Path $repoRoot "libs"
}
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "artifacts\nuget"
}

$nunityProject = Join-Path $repoRoot "src\NUnity\NUnity.csproj"
$nunityTestsProject = Join-Path $repoRoot "tests\NUnity.Tests\NUnity.Tests.csproj"

[xml]$csprojXml = Get-Content -LiteralPath $nunityProject -Raw
$versionNode = $csprojXml.Project.PropertyGroup | ForEach-Object { $_.SelectSingleNode("Version") } | Where-Object { $_ -ne $null } | Select-Object -First 1
if (-not $versionNode) {
    throw "Could not find <Version> element in '$nunityProject'."
}

$currentVersion = $versionNode.InnerText.Trim()
$effVersion = $currentVersion

if (-not [string]::IsNullOrWhiteSpace($Version)) {
    $effVersion = $Version.Trim()
}
elseif (-not [string]::IsNullOrWhiteSpace($env:INPUT_VERSION)) {
    $effVersion = $env:INPUT_VERSION.Trim()
}
elseif ($env:GITHUB_REF_TYPE -eq "tag" -and $env:GITHUB_REF_NAME -match '^[Nn][Uu]nity-v(.+)$') {
    $effVersion = $Matches[1]
}

if (-not [string]::IsNullOrWhiteSpace($Bump)) {
    $effVersion = Get-BumpedVersion -CurrentVersion $effVersion -Bump $Bump
}

if ($DryRun) {
    Write-Host "[DRY-RUN] NUnity archive/pack preview:" -ForegroundColor Cyan
    Write-Host "  Project       : $nunityProject"
    Write-Host "  Current Ver   : $currentVersion"
    Write-Host "  Target Ver    : $effVersion"
    Write-Host "  Configuration : $Configuration"
    Write-Host "  Output Dir    : $OutputDir"
    Write-Host "  Expected Files: NUnity.$effVersion.nupkg, NUnity.$effVersion.snupkg, NUnity-v$effVersion.zip"
    return
}

if ($effVersion -ne $currentVersion) {
    Write-Host "Updating NUnity.csproj <Version>: $currentVersion -> $effVersion" -ForegroundColor Cyan
    $rawCsproj = Get-Content -LiteralPath $nunityProject -Raw
    $updatedCsproj = [regex]::Replace(
        $rawCsproj,
        '<Version>[^<]+</Version>',
        "<Version>$effVersion</Version>",
        1
    )
    Set-Content -LiteralPath $nunityProject -Value $updatedCsproj -NoNewline -Encoding UTF8
}

if (-not $SkipTests -and -not $SkipCompile) {
    Write-Host "Running NUnity.Tests ($Configuration)..." -ForegroundColor Cyan
    $testArgs = @("test", $nunityTestsProject, "-c", $Configuration, "-p:ManagedDataPath=$ManagedDataPath")
    if ($NoRestore) { $testArgs += "--no-restore" }
    & dotnet @testArgs
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
}

if (Test-Path -LiteralPath $OutputDir) {
    Get-ChildItem -LiteralPath $OutputDir -File -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like "NUnity.*.*nupkg" -or $_.Name -like "NUnity-v*.zip" } |
        Remove-Item -Force
}
else {
    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
}

$packArgs = @(
    "pack",
    $nunityProject,
    "-c", $Configuration,
    "-o", $OutputDir,
    "-p:ManagedDataPath=$ManagedDataPath",
    "-p:Version=$effVersion"
)
if ($NoRestore) { $packArgs += "--no-restore" }

Write-Host "Packing NUnity v$effVersion ($Configuration)..." -ForegroundColor Cyan
& dotnet @packArgs
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$nupkg = Join-Path $OutputDir "NUnity.$effVersion.nupkg"
$snupkg = Join-Path $OutputDir "NUnity.$effVersion.snupkg"
$zipPath = Join-Path $OutputDir "NUnity-v$effVersion.zip"
if (-not (Test-Path -LiteralPath $nupkg -PathType Leaf)) {
    throw "Expected package was not created: $nupkg"
}

# Build a standalone developer archive (.zip) from the exact .nupkg payload (excluding NuGet metadata)
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$stagingDir = Join-Path ([System.IO.Path]::GetTempPath()) "nunity-zip-$([guid]::NewGuid().ToString('N'))"
try {
    New-Item -ItemType Directory -Path $stagingDir -Force | Out-Null
    $srcZip = [System.IO.Compression.ZipFile]::OpenRead($nupkg)
    try {
        foreach ($entry in $srcZip.Entries) {
            if ([string]::IsNullOrEmpty($entry.Name)) { continue }
            $norm = $entry.FullName.Replace('\', '/')
            if ($norm.StartsWith("_rels/") -or $norm.StartsWith("package/") -or $norm -eq "[Content_Types].xml" -or $norm.EndsWith(".nuspec")) {
                continue
            }
            $destFile = Join-Path $stagingDir ($norm.Replace('/', [System.IO.Path]::DirectorySeparatorChar))
            $destParent = Split-Path -Parent $destFile
            if (-not (Test-Path -LiteralPath $destParent)) {
                New-Item -ItemType Directory -Path $destParent -Force | Out-Null
            }
            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $destFile, $true)
        }
    } finally {
        $srcZip.Dispose()
    }
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($stagingDir, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)
} finally {
    if (Test-Path -LiteralPath $stagingDir) { Remove-Item -LiteralPath $stagingDir -Recurse -Force -ErrorAction SilentlyContinue }
}

Write-Host "Packed: $nupkg" -ForegroundColor Green
if (Test-Path -LiteralPath $snupkg -PathType Leaf) {
    Write-Host "Packed: $snupkg" -ForegroundColor Green
}
Write-Host "Packed: $zipPath" -ForegroundColor Green
