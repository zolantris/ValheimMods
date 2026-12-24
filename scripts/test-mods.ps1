<#
.SYNOPSIS
    Thin forwarder to scripts/test-mods.mjs (Node.js).
#>
[CmdletBinding()]
param(
    [string]$Project = "",
    [string]$Filter = "",
    [string]$Configuration = "Debug",
    [switch]$Release,
    [switch]$Prod,
    [switch]$AllConfigurations,
    [string]$DefineConstants = "",
    [switch]$ChangedOnly,
    [string]$BaseRef = "",
    [double]$MinCoverage = -1,
    [double]$TargetCoverage = -1,
    [switch]$EnforceGlobal,
    [switch]$CoverageDetails,
    [switch]$IncludeZero,
    [string]$FileFilter = "",
    [switch]$ShowBuildWarnings,
    [switch]$NoCoverage,
    [switch]$NoRestore,
    [string]$ConfigPath = "",
    [string]$ResultsDir = "",
    [string]$ManagedDataPath = ""
)

$ErrorActionPreference = "Stop"
$jsScript = Join-Path $PSScriptRoot "test-mods.mjs"
$nodeArgs = @($jsScript)

function Assert-NoAbusiveCoverageExclusions {
    param(
        [string]$BaseRef = "HEAD"
    )
    $tracked = @(git diff --name-only --diff-filter=AM $BaseRef -- "*.cs")
    $untracked = @(git ls-files --others --exclude-standard -- "*.cs")
    $changedCsFiles = ($tracked + $untracked) |
        Select-Object -Unique |
        Where-Object { $_ -and $_ -notmatch '^tests/' -and (Test-Path $_) }

    $violations = @()

    foreach ($file in $changedCsFiles) {
        $lines = Get-Content -Path $file

        for ($i = 0; $i -lt $lines.Count; $i++) {
            $line = $lines[$i]

            if ($line -match '\[ExcludeFromCodeCoverage\b([^\]]*)\]') {
                $argsText = $Matches[1]

                # Rule 1: Must include Justification = "..."
                if ($argsText -notmatch 'Justification\s*=\s*"[^"]+"') {
                    $violations += "$file`:$($i + 1) -> [ExcludeFromCodeCoverage] must specify Justification = `"...`""
                }

                # Rule 2: Must not be placed directly above a class or struct declaration
                for ($j = $i + 1; $j -lt [Math]::Min($i + 5, $lines.Count); $j++) {
                    $nextLine = $lines[$j].Trim()
                    if ([string]::IsNullOrWhiteSpace($nextLine) -or $nextLine.StartsWith("[")) { continue }

                    if ($nextLine -match '\b(class|struct|record)\b') {
                        $violations += "$file`:$($i + 1) -> Do not apply [ExcludeFromCodeCoverage] to an entire type ($nextLine). Apply only to isolated framework glue methods."
                    }
                    break
                }
            }
        }
    }

    if ($violations.Count -gt 0) {
        Write-Host "`n[Coverage Policy Violation] Abusive [ExcludeFromCodeCoverage] usage detected:" -ForegroundColor Red
        $violations | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
        exit 1
    }
}


if (-not [string]::IsNullOrWhiteSpace($Project))         { $nodeArgs += @("--project", $Project) }
if (-not [string]::IsNullOrWhiteSpace($Filter))          { $nodeArgs += @("--filter", $Filter) }
if (-not [string]::IsNullOrWhiteSpace($Configuration))   { $nodeArgs += @("--configuration", $Configuration) }
if ($Release -or $Prod)                                  { $nodeArgs += "--release" }
if ($AllConfigurations)                                  { $nodeArgs += "--all-configurations" }
if (-not [string]::IsNullOrWhiteSpace($DefineConstants)) { $nodeArgs += @("--define-constants", $DefineConstants) }
if ($ChangedOnly)                                        { $nodeArgs += "--changed-only" }
if (-not [string]::IsNullOrWhiteSpace($BaseRef))         { $nodeArgs += @("--base-ref", $BaseRef) }
if ($MinCoverage -ge 0)                                  { $nodeArgs += @("--min-coverage", "$MinCoverage") }
if ($TargetCoverage -ge 0)                               { $nodeArgs += @("--target-coverage", "$TargetCoverage") }
if ($EnforceGlobal)                                      { $nodeArgs += "--enforce-global" }
if ($CoverageDetails)                                    { $nodeArgs += "--coverage-details" }
if ($IncludeZero)                                        { $nodeArgs += "--include-zero" }
if (-not [string]::IsNullOrWhiteSpace($FileFilter))      { $nodeArgs += @("--file-filter", $FileFilter) }
if ($ShowBuildWarnings)                                  { $nodeArgs += "--show-build-warnings" }
if ($NoCoverage)                                         { $nodeArgs += "--no-coverage" }
if ($NoRestore)                                          { $nodeArgs += "--no-restore" }
if (-not [string]::IsNullOrWhiteSpace($ConfigPath))      { $nodeArgs += @("--config-path", $ConfigPath) }
if (-not [string]::IsNullOrWhiteSpace($ResultsDir))      { $nodeArgs += @("--results-dir", $ResultsDir) }
if (-not [string]::IsNullOrWhiteSpace($ManagedDataPath)) { $nodeArgs += @("--managed-data-path", $ManagedDataPath) }
if ($VerbosePreference -eq "Continue")                   { $nodeArgs += "--verbose" }

& node @nodeArgs
$testExitCode = $LASTEXITCODE

# Run tests first, then enforce source policy so policy failures do not prevent test execution.
$effectiveBase = if ([string]::IsNullOrWhiteSpace($BaseRef)) { "HEAD" } else { $BaseRef }
Assert-NoAbusiveCoverageExclusions -BaseRef $effectiveBase

exit $testExitCode
