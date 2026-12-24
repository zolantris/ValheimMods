param(
  [string]$Configuration = "Release",
  [string]$ManagedDataPath = "",
  [string]$OutputDir = "artifacts\nuget",
  [string]$Version = "",
  [switch]$SkipTests
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($ManagedDataPath)) {
  $ManagedDataPath = Join-Path $repoRoot "libs"
}

if ([string]::IsNullOrWhiteSpace($Version)) {
  if (-not [string]::IsNullOrWhiteSpace($env:INPUT_VERSION)) {
    $Version = $env:INPUT_VERSION.Trim()
  }
  elseif ($env:GITHUB_REF_TYPE -eq "tag" -and $env:GITHUB_REF_NAME -match '^[Nn][Uu]nity-v(.+)$') {
    $Version = $Matches[1]
  }
}

$nunityProject = Join-Path $repoRoot "src\NUnity\NUnity.csproj"
$nunityTestsProject = Join-Path $repoRoot "tests\NUnity.Tests\NUnity.Tests.csproj"

if (-not $SkipTests) {
  Write-Host "Running NUnity.Tests..."
  dotnet test $nunityTestsProject -c $Configuration "-p:ManagedDataPath=$ManagedDataPath"
  if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
  }
}

if (Test-Path $OutputDir) {
  Remove-Item -Path $OutputDir -Recurse -Force
}
New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

$packArgs = @(
  "pack",
  $nunityProject,
  "-c", $Configuration,
  "-o", $OutputDir,
  "-p:ManagedDataPath=$ManagedDataPath"
)

if (-not [string]::IsNullOrWhiteSpace($Version)) {
  Write-Host "Packing NUnity version $Version..."
  $packArgs += "-p:Version=$Version"
}
else {
  Write-Host "Packing NUnity using Version from NUnity.csproj..."
}

& dotnet @packArgs
if ($LASTEXITCODE -ne 0) {
  exit $LASTEXITCODE
}

Get-ChildItem -Path $OutputDir -File | ForEach-Object {
  Write-Host "Packed: $($_.FullName)"
}
