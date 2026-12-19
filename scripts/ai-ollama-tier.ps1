<#
.SYNOPSIS
    Thin PowerShell forwarder to scripts/ai-ollama-tier.ts (Node.js / TypeScript).
.DESCRIPTION
    Preserves compatibility for PowerShell scripts (e.g. create-pr.ps1) that still
    dot-source ai-ollama-tier.ps1 while delegating all VRAM-aware tiering,
    parallel map-reduce, and diff helpers to the single Node.js implementation.
#>

function Invoke-AiTierNodeBridge {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Command,

        [Parameter(Mandatory = $true)]
        [hashtable]$Payload
    )

    $tsScript = Join-Path $PSScriptRoot 'ai-ollama-tier.ts'
    $jsonIn = $Payload | ConvertTo-Json -Depth 12 -Compress

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'node'
    $psi.Arguments = "`"$tsScript`" $Command"
    $psi.UseShellExecute = $false
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $false
    $psi.StandardOutputEncoding = [System.Text.UTF8Encoding]::new($false)

    $proc = [System.Diagnostics.Process]::Start($psi)
    $inBytes = [System.Text.Encoding]::UTF8.GetBytes($jsonIn)
    $proc.StandardInput.BaseStream.Write($inBytes, 0, $inBytes.Length)
    $proc.StandardInput.BaseStream.Flush()
    $proc.StandardInput.Close()
    $stdout = $proc.StandardOutput.ReadToEnd()
    $proc.WaitForExit()

    if ($proc.ExitCode -ne 0) {
        throw "ai-ollama-tier.ts '$Command' exited with code $($proc.ExitCode)"
    }
    if ([string]::IsNullOrWhiteSpace($stdout)) {
        return $null
    }
    return ($stdout | ConvertFrom-Json)
}

function Invoke-AiTieredChat {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$SystemPrompt,
        [Parameter(Mandatory = $true)][string]$UserPrompt,
        [Parameter(Mandatory = $false)][hashtable]$JsonSchema = $null,
        [Parameter(Mandatory = $false)][double]$Temperature = 0.2,
        [Parameter(Mandatory = $false)][int]$TimeoutSec = 120,
        [Parameter(Mandatory = $false)][string]$ModelOverride = '',
        [Parameter(Mandatory = $false)][string]$TiersFile = '',
        [Parameter(Mandatory = $false)][ValidateSet('Commit', 'Analysis', 'Translation')][string]$Profile = 'Commit',
        [Parameter(Mandatory = $false)][string]$LogPrefix = 'ai',
        [Parameter(Mandatory = $false)][string]$TaskDescription = 'Generating response',
        [Parameter(Mandatory = $false)][object]$KeepAlive = 0,
        [Parameter(Mandatory = $false)][int]$NumCtxOverride = 0,
        [Parameter(Mandatory = $false)][switch]$VerboseLog
    )

    return Invoke-AiTierNodeBridge -Command 'tiered-chat' -Payload @{
        SystemPrompt    = $SystemPrompt
        UserPrompt      = $UserPrompt
        JsonSchema      = $JsonSchema
        Temperature     = $Temperature
        TimeoutSec      = $TimeoutSec
        ModelOverride   = $ModelOverride
        TiersFile       = $TiersFile
        Profile         = $Profile
        LogPrefix       = $LogPrefix
        TaskDescription = $TaskDescription
        KeepAlive       = $KeepAlive
        NumCtxOverride  = $NumCtxOverride
        VerboseLog      = [bool]$VerboseLog
    }
}

function Invoke-AiPerFileDiffSummary {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$DiffText,
        [Parameter(Mandatory = $false)][string]$ModelOverride = '',
        [Parameter(Mandatory = $false)][string]$TiersFile = '',
        [Parameter(Mandatory = $false)][ValidateSet('Commit', 'Analysis', 'Translation')][string]$Profile = 'Commit',
        [Parameter(Mandatory = $false)][string]$LogPrefix = 'ai',
        [Parameter(Mandatory = $false)][int]$TimeoutSec = 120,
        [Parameter(Mandatory = $false)][int]$MaxSinglePassChars = 24000,
        [Parameter(Mandatory = $false)][int]$MaxCharsPerFile = 12000,
        [Parameter(Mandatory = $false)][int]$MaxConcurrency = 0,
        [Parameter(Mandatory = $false)][string]$RiskLogPath = '',
        [Parameter(Mandatory = $false)][switch]$VerboseLog
    )

    $resp = Invoke-AiTierNodeBridge -Command 'map-reduce' -Payload @{
        DiffText           = $DiffText
        ModelOverride      = $ModelOverride
        TiersFile          = $TiersFile
        Profile            = $Profile
        LogPrefix          = $LogPrefix
        TimeoutSec         = $TimeoutSec
        MaxSinglePassChars = $MaxSinglePassChars
        MaxCharsPerFile    = $MaxCharsPerFile
        MaxConcurrency     = $MaxConcurrency
        RiskLogPath        = $RiskLogPath
        VerboseLog         = [bool]$VerboseLog
    }
    return if ($null -ne $resp) { $resp.Result } else { $null }
}

function Get-AiFileCategory {
    [CmdletBinding()]
    param([Parameter(Mandatory = $true)][string]$FilePath)
    return (Invoke-AiTierNodeBridge -Command 'file-category' -Payload @{ FilePath = $FilePath }).Result
}

function Get-AiChangedFileBreakdown {
    [CmdletBinding()]
    param([Parameter(Mandatory = $false)][string[]]$FilePaths = @())
    return (Invoke-AiTierNodeBridge -Command 'file-breakdown' -Payload @{ FilePaths = @($FilePaths) })
}

function Format-AiChangeScopeSummary {
    [CmdletBinding()]
    param([Parameter(Mandatory = $false)][string[]]$FilePaths = @())
    return (Invoke-AiTierNodeBridge -Command 'format-scope' -Payload @{ FilePaths = @($FilePaths) }).Result
}

function Sort-AiDiffByPriority {
    [CmdletBinding()]
    param([Parameter(Mandatory = $false)][string]$DiffText = '')
    return (Invoke-AiTierNodeBridge -Command 'sort-diff' -Payload @{ DiffText = $DiffText }).Result
}

function Get-AiSummaryIgnorePathspecs {
    [CmdletBinding()]
    param([Parameter(Mandatory = $false)][string]$IgnoreFile = '')
    $resp = Invoke-AiTierNodeBridge -Command 'ignore-pathspecs' -Payload @{ IgnoreFile = $IgnoreFile }
    if ($null -ne $resp -and $null -ne $resp.Result) {
        return @($resp.Result)
    }
    return @()
}
