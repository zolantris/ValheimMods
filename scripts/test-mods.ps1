<#
.SYNOPSIS
    Thin forwarder to scripts/test-mods.mjs (Node.js).
#>
[CmdletBinding()]
param(
    [string]$Project = "",
    [string]$Filter = "",
    [string]$Configuration = "",
    [switch]$Release,
    [switch]$Prod,
    [switch]$AllConfigurations,
    [switch]$CI,
    [switch]$UncommittedOnly,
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
    [switch]$NoCache,
    [string]$ConfigPath = "",
    [string]$ResultsDir = "",
    [string]$ManagedDataPath = ""
)

$ErrorActionPreference = "Stop"
$jsScript = Join-Path $PSScriptRoot "test-mods.mjs"
$nodeArgs = @($jsScript)

if (-not [string]::IsNullOrWhiteSpace($Project))         { $nodeArgs += @("--project", $Project) }
if (-not [string]::IsNullOrWhiteSpace($Filter))          { $nodeArgs += @("--filter", $Filter) }
if (-not [string]::IsNullOrWhiteSpace($Configuration))   { $nodeArgs += @("--configuration", $Configuration) }
if ($Release -or $Prod)                                  { $nodeArgs += "--release" }
if ($AllConfigurations)                                  { $nodeArgs += "--all-configurations" }
if ($CI)                                                 { $nodeArgs += "--ci" }
if ($UncommittedOnly)                                    { $nodeArgs += "--uncommitted-only" }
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
if ($NoCache)                                            { $nodeArgs += "--no-cache" }
if (-not [string]::IsNullOrWhiteSpace($ConfigPath))      { $nodeArgs += @("--config-path", $ConfigPath) }
if (-not [string]::IsNullOrWhiteSpace($ResultsDir))      { $nodeArgs += @("--results-dir", $ResultsDir) }
if (-not [string]::IsNullOrWhiteSpace($ManagedDataPath)) { $nodeArgs += @("--managed-data-path", $ManagedDataPath) }
if ($VerbosePreference -eq "Continue")                   { $nodeArgs += "--verbose" }

& node @nodeArgs
exit $LASTEXITCODE
