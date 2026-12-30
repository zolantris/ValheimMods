$ErrorActionPreference = 'Stop'

. (Join-Path (Split-Path $PSScriptRoot -Parent) 'keep-awake.ps1')

$script:Passed = 0
$script:Failed = 0

function Assert-Equal {
    param($Actual, $Expected, [string]$Message)
    if ($Actual -eq $Expected) {
        $script:Passed++
    } else {
        $script:Failed++
        Write-Host "FAIL: $Message (expected '$Expected', got '$Actual')" -ForegroundColor Red
    }
}

function Assert-Throws {
    param([scriptblock]$Action, [string]$ExpectedPattern, [string]$Message)
    try {
        & $Action
        $script:Failed++
        Write-Host "FAIL: $Message (expected exception matching '$ExpectedPattern', none thrown)" -ForegroundColor Red
    } catch {
        if ($_.Exception.Message -match $ExpectedPattern) {
            $script:Passed++
        } else {
            $script:Failed++
            Write-Host "FAIL: $Message (exception '$($_.Exception.Message)' did not match '$ExpectedPattern')" -ForegroundColor Red
        }
    }
}

# 1. Execution state flags
$sysFlags = Get-KeepAwakeFlags
Assert-Equal $sysFlags ([uint32]2147483649) 'System-only flags should be ES_CONTINUOUS | ES_SYSTEM_REQUIRED (0x80000001)'

$dispFlags = Get-KeepAwakeFlags -KeepDisplay
Assert-Equal $dispFlags ([uint32]2147483651) 'KeepDisplay flags should be ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED (0x80000003)'

# 2. Duration resolution
Assert-Equal (Resolve-KeepAwakeDurationSeconds) $null 'No duration should return null (indefinite)'
Assert-Equal (Resolve-KeepAwakeDurationSeconds -Seconds 45) 45 'Seconds should pass through'
Assert-Equal (Resolve-KeepAwakeDurationSeconds -Minutes 2 -Seconds 30) 150 'Minutes and seconds should combine'
Assert-Equal (Resolve-KeepAwakeDurationSeconds -Hours 1.5) 5400 'Fractional hours should convert cleanly'
Assert-Equal (Resolve-KeepAwakeDurationSeconds -Seconds 1.2) 2 'Fractional seconds should round up'

Assert-Throws {
    Resolve-KeepAwakeDurationSeconds -Minutes -5
} 'non-negative' 'Negative duration should throw'

# 3. Duration formatting
Assert-Equal (Format-KeepAwakeDuration -TotalSeconds 0) '0s' 'Zero seconds format'
Assert-Equal (Format-KeepAwakeDuration -TotalSeconds 45) '45s' 'Seconds-only format'
Assert-Equal (Format-KeepAwakeDuration -TotalSeconds 150) '2m 30s' 'Minutes and seconds format'
Assert-Equal (Format-KeepAwakeDuration -TotalSeconds 5400) '1h 30m 0s' 'Hours, minutes, seconds format'

# 4. DryRun completes without error or blocking
$dryRunOut = Invoke-KeepAwake -Hours 2 -KeepDisplay -DryRun 6>&1 | Out-String
Assert-Equal ($dryRunOut -match '0x80000003') $true 'DryRun output should include combined hex flags'
Assert-Equal ($dryRunOut -match '2h 0m 0s') $true 'DryRun output should include formatted duration'

Write-Host "Passed: $script:Passed, Failed: $script:Failed"
if ($script:Failed -gt 0) {
    exit 1
}
