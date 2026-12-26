<#
.SYNOPSIS
    Thin forwarder to scripts/release-suite.mjs (Section 0.4.3 umbrella suite release planner).
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [switch]$All,
    [switch]$ChangedOnly,
    [ValidateSet("patch", "minor", "major")]
    [string]$Bump = "patch",
    [switch]$DryRun,
    [switch]$Apply,
    [switch]$Pack,
    [switch]$Beta,
    [ValidateSet("modular", "all-in-one", "lite", "beta")]
    [string]$Flavor = "modular",
    [switch]$IncludePlanned,
    [string]$BaseRef = "origin/main",
    [string]$Output = "",
    [string]$OutputDir = "",
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs
)

$ErrorActionPreference = "Stop"
$jsScript = Join-Path $PSScriptRoot "release-suite.mjs"
$nodeArgs = @($jsScript)

if ($All)            { $nodeArgs += "--all" }
if ($ChangedOnly)    { $nodeArgs += "--changed-only" }
if ($Bump)           { $nodeArgs += @("--bump", $Bump) }
if ($DryRun)         { $nodeArgs += "--dry-run" }
if ($Apply)          { $nodeArgs += "--apply" }
if ($Pack)           { $nodeArgs += "--pack" }
if ($Beta)           { $nodeArgs += "--beta" }
if ($Flavor)         { $nodeArgs += @("--flavor", $Flavor) }
if ($IncludePlanned) { $nodeArgs += "--include-planned" }
if ($BaseRef)        { $nodeArgs += @("--base-ref", $BaseRef) }
if ($Output)         { $nodeArgs += @("--output", $Output) }
if ($OutputDir)      { $nodeArgs += @("--output-dir", $OutputDir) }
if ($ExtraArgs)      { $nodeArgs += $ExtraArgs }

& node @nodeArgs
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}
