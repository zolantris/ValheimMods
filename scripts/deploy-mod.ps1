[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$ModFolder,
    [ValidateSet("client", "server", "vm", "all")]
    [string]$Scope = "client",
    [string]$Target = "",
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",
    [switch]$Release,
    [switch]$Prod,
    [switch]$Production,
    [switch]$DryRun,
    [switch]$WhatIf
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "mod-common.ps1")

$repoRoot = Get-ValheimRepoRoot -AnchorDir $PSScriptRoot
$mod = Resolve-ValheimMod -InputMod $ModFolder -RepoRoot $repoRoot

if ($Release -or $Prod -or $Production) {
    $Configuration = "Release"
}

$isDry = $DryRun -or $WhatIf
$envName = if ($Configuration -ieq "Release") { "release" } else { "debug" }

$targetNames = @()
if (-not [string]::IsNullOrWhiteSpace($Target)) {
    $targetNames = @($Target.Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
} else {
    $syncTargets = @($mod.SyncTargets)
    if ($Scope -ieq "all") {
        $targetNames = @($syncTargets | ForEach-Object { $_.Name })
    } else {
        $targetNames = @($syncTargets | Where-Object { $_.Scope -ieq $Scope } | ForEach-Object { $_.Name })
    }
}

if ($targetNames.Count -eq 0) {
    $avail = @($mod.SyncTargets | ForEach-Object { "$($_.Name) ($($_.Scope))" }) -join ", "
    if (-not $avail) { $avail = "<none configured in modSync.json5>" }
    throw "No ModSync syncTargets matched for mod '$($mod.Folder)' with scope '$Scope'. Available: $avail"
}

Write-Host "Deploying $($mod.ModName) via ModSync (targets: $($targetNames -join ', '), env: $envName)..." -ForegroundColor Cyan
Invoke-ModSync -Mode "sync" -Targets $targetNames -Environment $envName -DryRun:$isDry -RepoRoot $repoRoot
Write-Host "Deploy complete for $($mod.ModName)." -ForegroundColor Green
