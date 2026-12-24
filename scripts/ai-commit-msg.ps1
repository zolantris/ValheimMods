<#
.SYNOPSIS
    Thin forwarder to scripts/ai-commit-msg.ts (Node.js / TypeScript).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string]$CommitMsgFile = '',

    [Parameter(Mandatory = $false)]
    [string]$CommitSource = '',

    [Parameter(Mandatory = $false)]
    [switch]$Commit,

    [Parameter(Mandatory = $false)]
    [switch]$VerboseLog,

    [Parameter(Mandatory = $false)]
    [switch]$AllGPU
)

$ErrorActionPreference = 'Stop'
$tsScript = Join-Path $PSScriptRoot 'ai-commit-msg.ts'
$nodeArgs = @($tsScript)

if (-not [string]::IsNullOrWhiteSpace($CommitMsgFile)) {
    $nodeArgs += @('--commit-msg-file', $CommitMsgFile)
}
if (-not [string]::IsNullOrWhiteSpace($CommitSource)) {
    $nodeArgs += @('--commit-source', $CommitSource)
}
if ($Commit) {
    $nodeArgs += '--commit'
}
if ($VerboseLog) {
    $nodeArgs += '--verbose'
}
if ($AllGPU) {
    $nodeArgs += '--all-gpu'
}

& node @nodeArgs
exit $LASTEXITCODE
