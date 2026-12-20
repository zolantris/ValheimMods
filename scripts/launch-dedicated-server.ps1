param(
    [Parameter(Mandatory)]
    [string]$LaunchFile
)

if (-not (Test-Path -LiteralPath $LaunchFile)) {
    Write-Host "Dedicated launch file not found: $LaunchFile" -ForegroundColor Red
    exit 2
}

$launch = Get-Content -LiteralPath $LaunchFile -Raw | ConvertFrom-Json

if ($launch.runId) {
    $env:VALHEIM_LAUNCHER_RUN_ID = [string]$launch.runId
}

Set-Location -LiteralPath ([string]$launch.cwd)
& ([string]$launch.executable) @($launch.args)
exit $LASTEXITCODE
