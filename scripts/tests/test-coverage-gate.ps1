# Unit tests for scripts/test-mods.ps1 (glob matching, Cobertura parsing, changed-file coverage gate).
# Run directly: pwsh / powershell -File scripts/tests/test-coverage-gate.ps1

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

. (Join-Path $repoRoot "scripts\test-mods.ps1") -ImportFunctionsOnly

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

Write-Host "=== Coverage Gate Script Unit Tests ===" -ForegroundColor Cyan

# 1. Glob matching
Assert-Eq (Test-GlobMatch -Path "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/ConvexHullCalculator.cs" -Pattern "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/**/*.cs") $true "Glob ** matches file directly inside directory"
Assert-Eq (Test-GlobMatch -Path "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerSystem/Foo.cs" -Pattern "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/**/*.cs") $true "Glob ** matches nested file"
Assert-Eq (Test-GlobMatch -Path "src/ValheimVehicles/Helpers/MathHelper.cs" -Pattern "src/**/Helpers/**/*.cs") $true "Glob **/Helpers/**/*.cs matches nested helper"
Assert-Eq (Test-GlobMatch -Path "src/ValheimVehicles/Controllers/VehicleMovementController.cs" -Pattern "src/**/Helpers/**/*.cs") $false "Glob **/Helpers/**/*.cs does not match Controllers"
Assert-Eq (Test-GlobMatch -Path "src/Shared/Generated/Version.cs" -Pattern "**/Generated/**") $true "Exclude glob **/Generated/** matches generated file"

# 2. Policy matching (include + exclude + .cs extension check)
$includes = @("src/Shared/**/*.cs", "src/**/Helpers/**/*.cs")
$excludes = @("**/Generated/**", "**/*Stub*.cs")
Assert-Eq (Test-PathMatchesCoveragePolicy -RelativePath "src/Shared/MathHelper.cs" -IncludePatterns $includes -ExcludePatterns $excludes) $true "Policy includes matching .cs file"
Assert-Eq (Test-PathMatchesCoveragePolicy -RelativePath "src/Shared/Generated/Auto.cs" -IncludePatterns $includes -ExcludePatterns $excludes) $false "Policy excludes Generated .cs file"
Assert-Eq (Test-PathMatchesCoveragePolicy -RelativePath "src/Shared/LoggerStub.cs" -IncludePatterns $includes -ExcludePatterns $excludes) $false "Policy excludes Stub .cs file"
Assert-Eq (Test-PathMatchesCoveragePolicy -RelativePath "src/Shared/README.md" -IncludePatterns $includes -ExcludePatterns $excludes) $false "Policy ignores non-.cs files"
Assert-Eq (Test-PathMatchesCoveragePolicy -RelativePath "src/ValheimRAFT/Patch.cs" -IncludePatterns $includes -ExcludePatterns $excludes) $false "Policy ignores non-matching .cs files"

# 3. Line range formatting
Assert-Eq (Format-LineRanges -LineNumbers @(10, 11, 12, 15, 20, 21)) "10-12, 15, 20-21" "Formats contiguous and single line numbers"
Assert-Eq (Format-LineRanges -LineNumbers @()) "" "Empty array formats to empty string"

# 4. Cobertura XML parsing & multi-report merging
$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("valheim-cov-test-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $tempDir | Out-Null
try {
    $xml1 = Join-Path $tempDir "cov1.xml"
    $xml2 = Join-Path $tempDir "cov2.xml"
    $fakeRoot = $repoRoot.Replace('\', '/')

    @"
<?xml version="1.0" encoding="utf-8"?>
<coverage>
  <sources><source>$fakeRoot/</source></sources>
  <packages>
    <package name="Test">
      <classes>
        <class name="Foo" filename="src/Shared/Foo.cs">
          <lines>
            <line number="1" hits="1" />
            <line number="2" hits="0" />
            <line number="3" hits="1" />
            <line number="4" hits="1" />
          </lines>
        </class>
      </classes>
    </package>
  </packages>
</coverage>
"@ | Set-Content -LiteralPath $xml1 -Encoding UTF8

    @"
<?xml version="1.0" encoding="utf-8"?>
<coverage>
  <sources><source>$fakeRoot/</source></sources>
  <packages>
    <package name="Test2">
      <classes>
        <class name="Foo" filename="src/Shared/Foo.cs">
          <lines>
            <line number="1" hits="0" />
            <line number="2" hits="2" />
            <line number="3" hits="1" />
            <line number="4" hits="0" />
          </lines>
        </class>
      </classes>
    </package>
  </packages>
</coverage>
"@ | Set-Content -LiteralPath $xml2 -Encoding UTF8

    $parsed = Parse-CoberturaCoverage -XmlPaths @($xml1, $xml2) -RepoRoot $repoRoot
    Assert-Eq $parsed.TotalLines 4 "Merged Cobertura total lines"
    Assert-Eq $parsed.TotalCovered 4 "Merged Cobertura takes max hits across reports"
    Assert-Eq $parsed.TotalPercent 100.0 "Merged Cobertura percent is 100%"

    # 5. Changed-file gate evaluation
    $covMap = @{
        "src/Shared/High.cs" = [PSCustomObject]@{ File = "src/Shared/High.cs"; CoveredLines = 96; TotalLines = 100; Percent = 96.0; UncoveredRanges = "10-13" }
        "src/Shared/Mid.cs"  = [PSCustomObject]@{ File = "src/Shared/Mid.cs";  CoveredLines = 92; TotalLines = 100; Percent = 92.0; UncoveredRanges = "1-8" }
        "src/Shared/Low.cs"  = [PSCustomObject]@{ File = "src/Shared/Low.cs";  CoveredLines = 80; TotalLines = 100; Percent = 80.0; UncoveredRanges = "1-20" }
    }

    $gatePass = Evaluate-ChangedFileCoverageGate `
        -ChangedFiles @("src/Shared/High.cs", "src/Shared/Mid.cs", "src/ValheimRAFT/Ignored.cs") `
        -CoverageByFile $covMap `
        -IncludePatterns $includes `
        -ExcludePatterns $excludes `
        -MinCoverage 90 `
        -TargetCoverage 95

    Assert-Eq $gatePass.Passed $true "Gate passes when all matched changed files >= 90%"
    Assert-Eq $gatePass.EvaluatedFiles.Count 2 "Gate evaluates only files matching include patterns"
    Assert-Eq $gatePass.Warnings 1 "Gate flags 92% file as WARN_BELOW_TARGET"

    $gateFailLow = Evaluate-ChangedFileCoverageGate `
        -ChangedFiles @("src/Shared/Low.cs") `
        -CoverageByFile $covMap `
        -IncludePatterns $includes `
        -ExcludePatterns $excludes `
        -MinCoverage 90 `
        -TargetCoverage 95

    Assert-Eq $gateFailLow.Passed $false "Gate fails when matched changed file is 80% (< 90%)"
    Assert-Eq $gateFailLow.EvaluatedFiles[0].Status "FAIL_BELOW_MIN" "Low coverage status is FAIL_BELOW_MIN"

    $gateFailUncovered = Evaluate-ChangedFileCoverageGate `
        -ChangedFiles @("src/Shared/BrandNewUntested.cs") `
        -CoverageByFile $covMap `
        -IncludePatterns $includes `
        -ExcludePatterns $excludes `
        -MinCoverage 90 `
        -TargetCoverage 95

    Assert-Eq $gateFailUncovered.Passed $false "Gate fails when matched changed file has no coverage entry"
    Assert-Eq $gateFailUncovered.EvaluatedFiles[0].Status "FAIL_UNCOVERED" "Missing file status is FAIL_UNCOVERED"

    # 6. Path-scoped test filter resolution
    $vvTestsDir = Join-Path $repoRoot "tests\ValheimVehicles.Tests"
    $zdoDirRes = Resolve-PathTestFilter -ScopePath (Join-Path $repoRoot "src\ZdoWatcher") -RepoRoot $repoRoot -TestProjectDir $vvTestsDir
    Assert-Eq $zdoDirRes.IsTestPath $false "src/ZdoWatcher is not a test path"
    Assert-Eq ($zdoDirRes.MatchedTestFiles.Count -ge 6) $true "src/ZdoWatcher matches at least 6 ZdoWatcher test files"
    Assert-Eq ($zdoDirRes.Filter -like "*ZdoUtilsTests*") $true "src/ZdoWatcher filter includes ZdoUtilsTests"

    $zdoFileRes = Resolve-PathTestFilter -ScopePath (Join-Path $repoRoot "src\ZdoWatcher\ZdoWatcher.Utils\ZdoUtils.cs") -RepoRoot $repoRoot -TestProjectDir $vvTestsDir
    Assert-Eq ($zdoFileRes.MatchedTestFiles.Count -ge 1) $true "ZdoUtils.cs matches at least 1 test file"
    Assert-Eq ($zdoFileRes.Filter -like "*FullyQualifiedName~ZdoUtilsTests*") $true "ZdoUtils.cs filter includes ZdoUtilsTests"

    $noTestRes = Resolve-PathTestFilter -ScopePath (Join-Path $repoRoot "src\ZdoWatcher\ZdoWatcherPlugin.cs") -RepoRoot $repoRoot -TestProjectDir $vvTestsDir
    Assert-Eq $noTestRes.MatchedTestFiles.Count 0 "ZdoWatcherPlugin.cs matches 0 test files"
    Assert-Eq $noTestRes.Filter "" "ZdoWatcherPlugin.cs produces empty filter"

    $testPathRes = Resolve-PathTestFilter -ScopePath (Join-Path $repoRoot "tests\ValheimVehicles.Tests\ZdoWatcher\ZdoUtilsTests.cs") -RepoRoot $repoRoot -TestProjectDir $vvTestsDir
    Assert-Eq $testPathRes.IsTestPath $true "tests/.../ZdoUtilsTests.cs is recognized as a test path"
    Assert-Eq $testPathRes.Filter "FullyQualifiedName~ZdoUtilsTests" "Test file path filters to ZdoUtilsTests"
} finally {
    if (Test-Path -LiteralPath $tempDir) {
        Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Host ""
Write-Host ("Coverage gate script tests: {0} passed, {1} failed." -f $script:Passed, $script:Failed) -ForegroundColor $(if ($script:Failed -eq 0) { "Green" } else { "Red" })
if ($script:Failed -gt 0) {
    exit 1
}
