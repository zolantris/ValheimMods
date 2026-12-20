<#
.SYNOPSIS
    Thin forwarder to scripts/ai-changelog.ts (Node.js / TypeScript).
.DESCRIPTION
    Generates a player-friendly narrative changelog / release guide from git history
    and optional rough architect notes using a local Ollama model.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string]$From = '',

    [Parameter(Mandatory = $false)]
    [string]$To = 'HEAD',

    [Parameter(Mandatory = $false)]
    [string]$Version = 'v6.x.x',

    [Parameter(Mandatory = $false)]
    [string]$Notes = '',

    [Parameter(Mandatory = $false)]
    [string]$NotesFile = '',

    [Parameter(Mandatory = $false)]
    [string]$Out = '',

    [Parameter(Mandatory = $false)]
    [int]$MaxSteps = 0,

    [switch]$NoResearch,
    [switch]$VerboseLog,
    [switch]$Help
)

$ErrorActionPreference = 'Stop'
$tsScript = Join-Path $PSScriptRoot 'ai-changelog.ts'
$nodeArgs = @($tsScript)

if ($Help) {
    $nodeArgs += '--help'
}
if (-not [string]::IsNullOrWhiteSpace($From)) {
    $nodeArgs += @('--from', $From)
}
if (-not [string]::IsNullOrWhiteSpace($To)) {
    $nodeArgs += @('--to', $To)
}
if (-not [string]::IsNullOrWhiteSpace($Version)) {
    $nodeArgs += @('--version', $Version)
}
if (-not [string]::IsNullOrWhiteSpace($Notes)) {
    $nodeArgs += @('--notes', $Notes)
}
if (-not [string]::IsNullOrWhiteSpace($NotesFile)) {
    $nodeArgs += @('--notes-file', $NotesFile)
}
if (-not [string]::IsNullOrWhiteSpace($Out)) {
    $nodeArgs += @('--out', $Out)
}
if ($NoResearch) {
    $nodeArgs += '--no-research'
}
if ($MaxSteps -gt 0) {
    $nodeArgs += @('--max-steps', $MaxSteps.ToString())
}
if ($VerboseLog) {
    $nodeArgs += '--verbose'
}

& node @nodeArgs
exit $LASTEXITCODE
