param(
    [Parameter()]
    [double]$Seconds = 0,
    [Parameter()]
    [double]$Minutes = 0,
    [Parameter()]
    [double]$Hours = 0,
    [Parameter()]
    [switch]$KeepDisplay,
    [Parameter()]
    [switch]$DryRun,
    [Parameter()]
    [switch]$Help
)

$ErrorActionPreference = "Stop"

# Win32 EXECUTION_STATE flags (use unsigned decimal literal for PS 5.1 compatibility)
$script:ES_CONTINUOUS = [uint32]2147483648 # 0x80000000
$script:ES_SYSTEM_REQUIRED = [uint32]1    # 0x00000001
$script:ES_DISPLAY_REQUIRED = [uint32]2   # 0x00000002

function Show-KeepAwakeHelp {
    Write-Host @"
ValheimMods Keep-Awake CLI

Usage:
  .\mod.ps1 awake [options]    (aliases: keep-awake, caffeinate)

Options:
  -Hours <n>       Keep awake for <n> hours (can combine with -Minutes / -Seconds)
  -Minutes <n>     Keep awake for <n> minutes
  -Seconds <n>     Keep awake for <n> seconds
  -KeepDisplay     Also prevent the display from turning off
  -DryRun          Print what would be configured and exit without blocking
  -Help            Show this help message

Notes:
  Uses Windows SetThreadExecutionState so your power plan settings are never
  modified. The wake lock is released automatically on exit or Ctrl+C.
  If no duration is provided, stays awake until you press Ctrl+C.

Examples:
  .\mod.ps1 awake
  .\mod.ps1 awake -Hours 4
  .\mod.ps1 awake -Minutes 90 -KeepDisplay
"@
}

function Get-KeepAwakeFlags {
    param(
        [switch]$KeepDisplay
    )

    [uint32]$flags = $script:ES_CONTINUOUS -bor $script:ES_SYSTEM_REQUIRED
    if ($KeepDisplay) {
        $flags = $flags -bor $script:ES_DISPLAY_REQUIRED
    }
    return $flags
}

function Resolve-KeepAwakeDurationSeconds {
    param(
        [double]$Seconds = 0,
        [double]$Minutes = 0,
        [double]$Hours = 0
    )

    if ($Seconds -lt 0 -or $Minutes -lt 0 -or $Hours -lt 0) {
        throw "Duration values (-Hours, -Minutes, -Seconds) must be non-negative."
    }

    [double]$total = $Seconds + ($Minutes * 60) + ($Hours * 3600)
    if ($total -le 0) {
        return $null
    }
    return [int][Math]::Ceiling($total)
}

function Format-KeepAwakeDuration {
    param(
        [int]$TotalSeconds
    )

    if ($TotalSeconds -le 0) {
        return "0s"
    }

    $ts = [TimeSpan]::FromSeconds($TotalSeconds)
    $parts = New-Object System.Collections.Generic.List[string]
    if ([int]$ts.TotalHours -ge 1) {
        $parts.Add("$([int][Math]::Floor($ts.TotalHours))h")
    }
    if ($ts.Minutes -gt 0 -or $parts.Count -gt 0) {
        $parts.Add("$($ts.Minutes)m")
    }
    $parts.Add("$($ts.Seconds)s")
    return ($parts -join " ")
}

function Initialize-KeepAwakeNative {
    if (-not ("ValheimMods.KeepAwakeNative" -as [type])) {
        Add-Type -Namespace ValheimMods -Name KeepAwakeNative -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto, SetLastError = true)]
public static extern uint SetThreadExecutionState(uint esFlags);
'@
    }
}

function Invoke-KeepAwake {
    param(
        [double]$Seconds = 0,
        [double]$Minutes = 0,
        [double]$Hours = 0,
        [switch]$KeepDisplay,
        [switch]$DryRun,
        [switch]$Help
    )

    if ($Help) {
        Show-KeepAwakeHelp
        return
    }

    $durationSeconds = Resolve-KeepAwakeDurationSeconds -Seconds $Seconds -Minutes $Minutes -Hours $Hours
    $flags = Get-KeepAwakeFlags -KeepDisplay:$KeepDisplay
    $modeLabel = if ($KeepDisplay) { "system + display" } else { "system (display may turn off)" }
    $durationLabel = if ($null -eq $durationSeconds) { "until Ctrl+C" } else { Format-KeepAwakeDuration -TotalSeconds $durationSeconds }

    if ($DryRun) {
        Write-Host "Keep-awake dry run: mode=$modeLabel, duration=$durationLabel, flags=0x$($flags.ToString('X8'))" -ForegroundColor Cyan
        return
    }

    if ($env:OS -ne "Windows_NT") {
        throw "The awake command currently supports Windows only (uses kernel32!SetThreadExecutionState)."
    }

    Initialize-KeepAwakeNative

    $previous = [ValheimMods.KeepAwakeNative]::SetThreadExecutionState($flags)
    if ($previous -eq 0) {
        throw "SetThreadExecutionState failed to acquire the keep-awake lock."
    }

    try {
        $startedAt = [DateTimeOffset]::Now
        if ($null -eq $durationSeconds) {
            Write-Host "Keeping PC awake ($modeLabel). Press Ctrl+C to stop and restore normal sleep behavior." -ForegroundColor Green
            while ($true) {
                Start-Sleep -Seconds 1
            }
        } else {
            $endsAt = $startedAt.AddSeconds($durationSeconds)
            Write-Host "Keeping PC awake ($modeLabel) for $durationLabel (until $($endsAt.ToString('HH:mm:ss'))). Press Ctrl+C to stop early." -ForegroundColor Green
            while ($true) {
                $remaining = ($endsAt - [DateTimeOffset]::Now).TotalSeconds
                if ($remaining -le 0) {
                    break
                }
                $sleepMs = [int][Math]::Min(1000, [Math]::Ceiling($remaining * 1000))
                if ($sleepMs -gt 0) {
                    Start-Sleep -Milliseconds $sleepMs
                }
            }
            Write-Host "Keep-awake duration completed. Normal sleep behavior restored." -ForegroundColor Green
        }
    } finally {
        [void][ValheimMods.KeepAwakeNative]::SetThreadExecutionState($script:ES_CONTINUOUS)
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    Invoke-KeepAwake -Seconds $Seconds -Minutes $Minutes -Hours $Hours -KeepDisplay:$KeepDisplay -DryRun:$DryRun -Help:$Help
}
