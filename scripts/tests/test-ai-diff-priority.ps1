# Unit tests for AI diff classification and prioritization helpers in scripts/ai-ollama-tier.ps1.
# Run directly: powershell -File scripts/tests/test-ai-diff-priority.ps1

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

. (Join-Path $repoRoot "scripts\ai-ollama-tier.ps1")

$script:Passed = 0
$script:Failed = 0

function Assert-Eq {
    param($Actual, $Expected, [string]$Message)
    if ($Actual -ne $Expected) {
        Write-Host "  [FAIL] $Message (expected '$Expected', got '$Actual')" -ForegroundColor Red
        $script:Failed++
    }
    else {
        Write-Host "  [PASS] $Message" -ForegroundColor Green
        $script:Passed++
    }
}

function Assert-True {
    param([bool]$Condition, [string]$Message)
    Assert-Eq $Condition $true $Message
}

Write-Host "=== AI Diff Priority & Scope Summary Tests ===" -ForegroundColor Cyan

# 1. File categorization
Assert-Eq (Get-AiFileCategory -FilePath "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerSystem.Data/PowerConduitData.cs") "Production" "src/ C# file is Production"
Assert-Eq (Get-AiFileCategory -FilePath "tests/ValheimVehicles.Tests/PowerSystem/PowerSystemDataTests.cs") "Tests" "tests/ file is Tests"
Assert-Eq (Get-AiFileCategory -FilePath "scripts/tests/test-coverage-gate.ps1") "Tests" "scripts/tests/ file is Tests"
Assert-Eq (Get-AiFileCategory -FilePath "scripts/test-mods.ps1") "Other" "scripts/ non-test file is Other"
Assert-Eq (Get-AiFileCategory -FilePath "src/ValheimVehicles/README.md") "Other" "src/ markdown file is Other"

# 2. Mixed production + test breakdown (mirrors commit 5c16fe7f)
$mixedFiles = @(
    "scripts/test-mods.ps1",
    "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerSystem.Data/PowerConduitData.cs",
    "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerSystem.Data/PowerStorageData.cs",
    "tests/ValheimVehicles.Tests/Math/MathXTests.cs",
    "tests/ValheimVehicles.Tests/PowerSystem/PowerSystemDataTests.cs",
    "tests/ValheimVehicles.Tests/Shared/LoggerProviderTests.cs"
)
$breakdown = Get-AiChangedFileBreakdown -FilePaths $mixedFiles
Assert-Eq $breakdown.Production.Count 2 "Mixed breakdown counts 2 production files"
Assert-Eq $breakdown.Tests.Count 3 "Mixed breakdown counts 3 test files"
Assert-Eq $breakdown.Other.Count 1 "Mixed breakdown counts 1 other file"
Assert-Eq $breakdown.HasMixedProdAndTests $true "Mixed breakdown sets HasMixedProdAndTests=true"

$mixedSummary = Format-AiChangeScopeSummary -FilePaths $mixedFiles
Assert-True ($mixedSummary -match 'Production/implementation files \(2\)') "Mixed summary lists production files"
Assert-True ($mixedSummary -match 'IMPORTANT: This diff modifies BOTH production/implementation code AND tests') "Mixed summary emits IMPORTANT production+test warning"

# 3. Pure test breakdown should NOT emit mixed warning
$testOnlyFiles = @(
    "tests/ValheimVehicles.Tests/Math/MathXTests.cs",
    "tests/ValheimVehicles.Tests/Shared/LoggerProviderTests.cs"
)
$testOnlyBreakdown = Get-AiChangedFileBreakdown -FilePaths $testOnlyFiles
Assert-Eq $testOnlyBreakdown.HasMixedProdAndTests $false "Test-only breakdown sets HasMixedProdAndTests=false"
$testOnlySummary = Format-AiChangeScopeSummary -FilePaths $testOnlyFiles
Assert-Eq ($testOnlySummary -match 'IMPORTANT:') $false "Test-only summary omits mixed warning"

# 4. Sort-AiDiffByPriority puts Production diffs before Other and Tests
$sampleDiff = @"
diff --git a/scripts/test-mods.ps1 b/scripts/test-mods.ps1
index 111..222 100644
--- a/scripts/test-mods.ps1
+++ b/scripts/test-mods.ps1
@@ -1 +1 @@
-old
+new
diff --git a/tests/ValheimVehicles.Tests/PowerSystem/PowerSystemDataTests.cs b/tests/ValheimVehicles.Tests/PowerSystem/PowerSystemDataTests.cs
new file mode 100644
--- /dev/null
+++ b/tests/ValheimVehicles.Tests/PowerSystem/PowerSystemDataTests.cs
@@ -0,0 +1,2 @@
+// big test file
diff --git a/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerSystem.Data/PowerStorageData.cs b/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerSystem.Data/PowerStorageData.cs
index 333..444 100644
--- a/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerSystem.Data/PowerStorageData.cs
+++ b/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerSystem.Data/PowerStorageData.cs
@@ -78 +78 @@
-if (EnergyCapacity > Energy)
+if (Energy > EnergyCapacity)
"@

$sortedDiff = Sort-AiDiffByPriority -DiffText $sampleDiff
$prodIdx = $sortedDiff.IndexOf("PowerStorageData.cs")
$otherIdx = $sortedDiff.IndexOf("scripts/test-mods.ps1")
$testIdx = $sortedDiff.IndexOf("PowerSystemDataTests.cs")

Assert-True ($prodIdx -ge 0 -and $otherIdx -ge 0 -and $testIdx -ge 0) "Sorted diff preserves all file sections"
Assert-True ($prodIdx -lt $otherIdx) "Production diff appears before Other diff"
Assert-True ($otherIdx -lt $testIdx) "Other diff appears before Test diff"

Write-Host "`nResults: $($script:Passed) passed, $($script:Failed) failed" -ForegroundColor $(if ($script:Failed -eq 0) { 'Green' } else { 'Red' })
if ($script:Failed -gt 0) {
    exit 1
}
