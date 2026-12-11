<#
.SYNOPSIS
    Shared VRAM-aware tiered Ollama GPU/CPU routing and chat invocation helper.
.DESCRIPTION
    Dot-source this script from AI-powered tooling (e.g. ai-commit-msg.ps1,
    analyze-crash.ps1) to inspect available GPU/iGPU VRAM, select the best
    routing tier, manage CUDA_VISIBLE_DEVICES safely, and call Ollama's
    /api/chat endpoint with keep_alive=0 so VRAM is immediately freed.
#>

function Write-AiStderr {
    param(
        [string]$Message,
        [ValidateSet('Default', 'Cyan', 'Green', 'Yellow', 'Red', 'DarkGray', 'Magenta')]
        [string]$Color = 'Default'
    )
    $esc = [char]27
    $code = switch ($Color) {
        'Cyan'     { '36' }
        'Green'    { '32' }
        'Yellow'   { '33' }
        'Red'      { '31' }
        'DarkGray' { '90' }
        'Magenta'  { '35' }
        default    { '' }
    }
    if ($code) {
        [Console]::Error.WriteLine("$esc[${code}m$Message$esc[0m")
    }
    else {
        [Console]::Error.WriteLine($Message)
    }
}

function Get-AiDefaultRoutingTiers {
    param(
        [ValidateSet('Commit', 'Analysis')]
        [string]$Profile = 'Commit'
    )

    if ($Profile -eq 'Analysis') {
        return @(
            # Keep NumCtx at 8192 so 14B + 4x parallel KV cache (~12.1 GB) stays 100% in 16GB VRAM
            @{ Name = 'High'; MinFreeVramGb = 11.0; UseGpu = $true; Model = 'qwen2.5-coder:14b'; NumCtx = 8192 }
            @{ Name = 'Medium'; MinFreeVramGb = 8.0; UseGpu = $true; Model = 'qwen2.5-coder:14b'; NumCtx = 8192 }
            @{ Name = 'Compact'; MinFreeVramGb = 5.0; UseGpu = $true; Model = 'qwen2.5-coder:7b'; NumCtx = 8192 }
            @{ Name = 'Fallback'; MinFreeVramGb = 0.0; UseGpu = $false; Model = 'qwen2.5-coder:14b'; NumCtx = 8192 }
        )
    }

    return @(
        @{ Name = 'High'; MinFreeVramGb = 11.0; UseGpu = $true; Model = 'qwen2.5-coder:14b'; NumCtx = 8192 }
        @{ Name = 'Medium'; MinFreeVramGb = 5.5; UseGpu = $true; Model = 'qwen2.5-coder:7b'; NumCtx = 8192 }
        @{ Name = 'Compact'; MinFreeVramGb = 2.5; UseGpu = $true; Model = 'qwen2.5-coder:3b'; NumCtx = 8192 }
        @{ Name = 'Fallback'; MinFreeVramGb = 0.0; UseGpu = $false; Model = 'qwen2.5-coder:7b'; NumCtx = 8192 }
    )
}

function Get-AiRoutingTiers {
    param(
        [string]$TiersFile = '',
        [ValidateSet('Commit', 'Analysis')]
        [string]$Profile = 'Commit',
        [string]$LogPrefix = 'ai'
    )

    $tiers = Get-AiDefaultRoutingTiers -Profile $Profile
    $resolvedFile = if (-not [string]::IsNullOrWhiteSpace($TiersFile)) {
        $TiersFile
    }
    elseif ($env:AI_TIERS_FILE) {
        $env:AI_TIERS_FILE
    }
    else {
        ''
    }

    if ($resolvedFile -and (Test-Path -LiteralPath $resolvedFile)) {
        try {
            $loadedTiers = Get-Content -LiteralPath $resolvedFile -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($loadedTiers) {
                $tiers = @($loadedTiers | ForEach-Object {
                        @{
                            Name          = [string]$_.Name
                            MinFreeVramGb = [double]$_.MinFreeVramGb
                            UseGpu        = [bool]$_.UseGpu
                            Model         = [string]$_.Model
                            NumCtx        = if ($_.PSObject.Properties['NumCtx']) { [int]$_.NumCtx } else { 16384 }
                        }
                    })
            }
        }
        catch {
            [Console]::Error.WriteLine("[$LogPrefix] Warning: Failed to load tiers from '$resolvedFile' ($($_.Exception.Message)). Using built-in tiers.")
        }
    }

    return $tiers
}

function Get-AiOllamaHost {
    $ollamaHost = if ($env:OLLAMA_HOST) { $env:OLLAMA_HOST.TrimEnd('/') } else { 'http://127.0.0.1:11434' }
    if ($ollamaHost -notmatch '^https?://') {
        $ollamaHost = "http://$ollamaHost"
    }
    return $ollamaHost
}

function Get-NvidiaSmiPath {
    $cmd = Get-Command 'nvidia-smi' -ErrorAction SilentlyContinue
    if ($cmd -and $cmd.Source) {
        return $cmd.Source
    }
    $candidates = @(
        'C:\Windows\System32\nvidia-smi.exe',
        'C:\Windows\Sysnative\nvidia-smi.exe',
        'C:\Program Files\NVIDIA Corporation\NVSMI\nvidia-smi.exe'
    )
    foreach ($path in $candidates) {
        if (Test-Path -LiteralPath $path) {
            return $path
        }
    }
    return $null
}

function Get-NvidiaGpuVramInfo {
    param(
        [string]$LogPrefix = 'ai'
    )

    try {
        $smiPath = Get-NvidiaSmiPath
        if (-not $smiPath) {
            [Console]::Error.WriteLine("[$LogPrefix] Warning: nvidia-smi not found in PATH or standard locations.")
            return @()
        }
        $rawLines = & $smiPath '--query-gpu=index,name,memory.free,memory.total' '--format=csv,noheader,nounits' 2>$null
        if ($LASTEXITCODE -ne 0 -or -not $rawLines) {
            [Console]::Error.WriteLine("[$LogPrefix] Warning: nvidia-smi exited with code $LASTEXITCODE.")
            return @()
        }
        $gpus = @()
        foreach ($line in @($rawLines)) {
            $parts = $line.ToString().Split(',')
            if ($parts.Count -lt 4) {
                continue
            }
            $idx = 0
            $freeMb = 0
            $totalMb = 0
            if ([int]::TryParse($parts[0].Trim(), [ref]$idx) -and
                [int]::TryParse($parts[2].Trim(), [ref]$freeMb) -and
                [int]::TryParse($parts[3].Trim(), [ref]$totalMb)) {
                $gpus += [PSCustomObject]@{
                    Index   = $idx
                    Name    = $parts[1].Trim()
                    Vendor  = 'NVIDIA'
                    FreeGb  = [math]::Round($freeMb / 1024.0, 2)
                    TotalGb = [math]::Round($totalMb / 1024.0, 2)
                }
            }
        }
        return $gpus
    }
    catch {
        [Console]::Error.WriteLine("[$LogPrefix] Warning: Failed to query nvidia-smi ($($_.Exception.Message)).")
        return @()
    }
}

function Get-IntegratedGpuVramInfo {
    try {
        $adapters = @(Get-CimInstance -ClassName Win32_VideoController -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -and $_.Name -notmatch 'NVIDIA' -and $_.AdapterRAM -gt 0 })
        $gpus = @()
        foreach ($adapter in $adapters) {
            $totalGb = [math]::Round([double]$adapter.AdapterRAM / 1GB, 2)
            $gpus += [PSCustomObject]@{
                Index   = $gpus.Count
                Name    = $adapter.Name.Trim()
                Vendor  = 'Integrated'
                FreeGb  = $totalGb
                TotalGb = $totalGb
            }
        }
        return $gpus
    }
    catch {
        return @()
    }
}

function Select-AiRoutingTier {
    param(
        [array]$Tiers,
        [object]$PrimaryGpu,
        [object]$IntegratedGpu
    )

    $gpuFreeGb = if ($null -ne $PrimaryGpu) { [double]$PrimaryGpu.FreeGb } else { -1.0 }
    $igpuFreeGb = if ($null -ne $IntegratedGpu) { [double]$IntegratedGpu.FreeGb } else { 0.0 }

    foreach ($tier in $Tiers) {
        if ($tier.UseGpu) {
            # Prefer main GPU whenever it meets the tier's VRAM requirement and has at least as much space as the iGPU
            if ($null -eq $PrimaryGpu) {
                continue
            }
            if ($gpuFreeGb -ge [double]$tier.MinFreeVramGb -and $gpuFreeGb -ge $igpuFreeGb) {
                return $tier
            }
        }
        else {
            return $tier
        }
    }

    return $Tiers[-1]
}

function Invoke-AiTieredChat {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$SystemPrompt,

        [Parameter(Mandatory = $true)]
        [string]$UserPrompt,

        [Parameter(Mandatory = $false)]
        [hashtable]$JsonSchema = $null,

        [Parameter(Mandatory = $false)]
        [double]$Temperature = 0.2,

        [Parameter(Mandatory = $false)]
        [int]$TimeoutSec = 120,

        [Parameter(Mandatory = $false)]
        [string]$ModelOverride = '',

        [Parameter(Mandatory = $false)]
        [string]$TiersFile = '',

        [Parameter(Mandatory = $false)]
        [ValidateSet('Commit', 'Analysis')]
        [string]$Profile = 'Commit',

        [Parameter(Mandatory = $false)]
        [string]$LogPrefix = 'ai',

        [Parameter(Mandatory = $false)]
        [string]$TaskDescription = 'Generating response',

        [Parameter(Mandatory = $false)]
        [object]$KeepAlive = 0,

        [Parameter(Mandatory = $false)]
        [int]$NumCtxOverride = 0,

        [Parameter(Mandatory = $false)]
        [switch]$VerboseLog
    )

    $ollamaHost = Get-AiOllamaHost
    $routingTiers = Get-AiRoutingTiers -TiersFile $TiersFile -Profile $Profile -LogPrefix $LogPrefix

    $nvidiaGpus = @(Get-NvidiaGpuVramInfo -LogPrefix $LogPrefix)
    $igpus = @(Get-IntegratedGpuVramInfo)
    $primaryGpu = if ($nvidiaGpus.Count -gt 0) { $nvidiaGpus[0] } else { $null }
    $integratedGpu = if ($igpus.Count -gt 0) { $igpus[0] } else { $null }

    # Account for VRAM already held by Ollama's own loaded models (e.g. kept warm from map-reduce)
    # so we don't mistake Ollama's own VRAM usage for a running game and fall back to CPU.
    if ($null -ne $primaryGpu) {
        try {
            $psResp = Invoke-RestMethod -Uri "$ollamaHost/api/ps" -Method Get -TimeoutSec 3
            $ollamaVramBytes = 0L
            if ($psResp -and $psResp.models) {
                foreach ($m in @($psResp.models)) {
                    if ($m.PSObject.Properties['size_vram'] -and $null -ne $m.size_vram) {
                        $ollamaVramBytes += [long]$m.size_vram
                    }
                }
            }
            if ($ollamaVramBytes -gt 0) {
                $ollamaVramGb = [Math]::Round($ollamaVramBytes / 1GB, 2)
                $effectiveFreeGb = [Math]::Min($primaryGpu.TotalGb, [Math]::Round($primaryGpu.FreeGb + $ollamaVramGb, 2))
                [Console]::Error.WriteLine("[$LogPrefix] Ollama already holds ${ollamaVramGb} GB VRAM; effective free VRAM: ${effectiveFreeGb} GB")
                $primaryGpu = [PSCustomObject]@{
                    Index   = $primaryGpu.Index
                    Name    = $primaryGpu.Name
                    Vendor  = $primaryGpu.Vendor
                    FreeGb  = $effectiveFreeGb
                    TotalGb = $primaryGpu.TotalGb
                }
            }
        }
        catch {
            # Ignore /api/ps lookup errors; fall back to raw nvidia-smi FreeGb
        }
    }

    foreach ($gpu in $nvidiaGpus) {
        [Console]::Error.WriteLine("[$LogPrefix] GPU $($gpu.Index) ($($gpu.Name)): $($gpu.FreeGb.ToString('F2')) GB available / $($gpu.TotalGb.ToString('F2')) GB total")
    }
    foreach ($igpu in $igpus) {
        [Console]::Error.WriteLine("[$LogPrefix] iGPU $($igpu.Index) ($($igpu.Name)): $($igpu.FreeGb.ToString('F2')) GB available / $($igpu.TotalGb.ToString('F2')) GB total")
    }

    $selectedTier = Select-AiRoutingTier -Tiers $routingTiers -PrimaryGpu $primaryGpu -IntegratedGpu $integratedGpu
    $useCpuOffload = -not [bool]$selectedTier.UseGpu
    $model = if (-not [string]::IsNullOrWhiteSpace($ModelOverride)) { $ModelOverride } else { [string]$selectedTier.Model }
    $numCtx = if ($NumCtxOverride -gt 0) { $NumCtxOverride } else { [int]$selectedTier.NumCtx }

    $previousCudaVisibleDevices = $env:CUDA_VISIBLE_DEVICES
    $hadCudaVisibleDevices = Test-Path Env:CUDA_VISIBLE_DEVICES

    try {
        if ($useCpuOffload) {
            $env:CUDA_VISIBLE_DEVICES = '-1'
            $selectedTarget = 'CPU/iGPU fallback (num_gpu=0, CUDA_VISIBLE_DEVICES=-1)'
        }
        else {
            $env:CUDA_VISIBLE_DEVICES = '0'
            $selectedTarget = if ($null -ne $primaryGpu) { "GPU $($primaryGpu.Index) ($($primaryGpu.Name))" } else { 'Default GPU' }
        }

        # Verify Ollama is reachable and resolve model if needed
        try {
            $tagsResp = Invoke-RestMethod -Uri "$ollamaHost/api/tags" -Method Get -TimeoutSec 5
            $availableModels = @($tagsResp.models | ForEach-Object { $_.name })
            if ($availableModels.Count -gt 0 -and ($availableModels -notcontains $model)) {
                $fallback = $null
                if ($Profile -eq 'Analysis') {
                    foreach ($pattern in @('qwen.*coder.*:(30b|32b)', 'deepseek-r1.*:(32b|14b)', 'qwen3.*:(30b|32b|14b)', 'qwen.*coder.*:(14b|7b)')) {
                        $fallback = $availableModels | Where-Object { $_ -match $pattern } | Select-Object -First 1
                        if ($fallback) { break }
                    }
                }
                elseif ($useCpuOffload -or $selectedTier.Name -ne 'High') {
                    $fallback = $availableModels | Where-Object { $_ -match 'qwen.*coder.*:(7b|3b|1\.5b)' } | Select-Object -First 1
                }
                if (-not $fallback) {
                    $fallback = $availableModels | Where-Object { $_ -like 'qwen*coder*' } | Select-Object -First 1
                }
                if ($fallback) {
                    [Console]::Error.WriteLine("[$LogPrefix] Model '$model' not found; using '$fallback'.")
                    $model = $fallback
                }
            }
        }
        catch {
            return [PSCustomObject]@{
                Success    = $false
                Error      = "Ollama not reachable at $ollamaHost ($($_.Exception.Message))"
                Content    = ''
                RawContent = ''
                Model      = $model
                Tier       = [string]$selectedTier.Name
                Target     = $selectedTarget
            }
        }

        [Console]::Error.WriteLine("[$LogPrefix] Selected tier: $($selectedTier.Name) | Target: $selectedTarget | Model: $model")

        $ollamaOptions = @{
            temperature = $Temperature
            num_ctx     = $numCtx
        }
        if ($useCpuOffload) {
            # Force Ollama daemon to keep 0 layers on GPU so the active game's VRAM is untouched
            $ollamaOptions['num_gpu'] = 0
        }
        else {
            # Explicitly offload all layers to GPU so Ollama never silently falls back to CPU
            $ollamaOptions['num_gpu'] = 999
        }

        $payloadObj = @{
            model      = $model
            stream     = $false
            keep_alive = $KeepAlive
            messages   = @(
                @{ role = 'system'; content = $SystemPrompt },
                @{ role = 'user'; content = $UserPrompt }
            )
            options    = $ollamaOptions
        }
        if ($null -ne $JsonSchema) {
            $payloadObj['format'] = $JsonSchema
        }

        $payload = $payloadObj | ConvertTo-Json -Depth 10

        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        if ($VerboseLog) {
            Write-AiStderr "[$LogPrefix][verbose] Request: model=$model num_ctx=$numCtx num_gpu=$($ollamaOptions['num_gpu']) keep_alive=$KeepAlive sys_chars=$($SystemPrompt.Length) user_chars=$($UserPrompt.Length)" -Color DarkGray
        }
        Write-AiStderr "[$LogPrefix] $TaskDescription with $model... (start $(Get-Date -Format 'HH:mm:ss'))" -Color Cyan

        try {
            $response = Invoke-RestMethod `
                -Uri "$ollamaHost/api/chat" `
                -Method Post `
                -ContentType 'application/json; charset=utf-8' `
                -Body ([System.Text.Encoding]::UTF8.GetBytes($payload)) `
                -TimeoutSec $TimeoutSec
        }
        catch {
            $sw.Stop()
            [Console]::Error.WriteLine("[$LogPrefix] Failed '$TaskDescription' after $($sw.Elapsed.TotalSeconds.ToString('F2'))s")
            return [PSCustomObject]@{
                Success    = $false
                Error      = "Failed to generate response ($($_.Exception.Message))"
                Content    = ''
                RawContent = ''
                Model      = $model
                Tier       = [string]$selectedTier.Name
                Target     = $selectedTarget
            }
        }
        $sw.Stop()
        if ($VerboseLog -and $response) {
            $pTok = if ($response.PSObject.Properties['prompt_eval_count']) { [int]$response.prompt_eval_count } else { 0 }
            $eTok = if ($response.PSObject.Properties['eval_count']) { [int]$response.eval_count } else { 0 }
            $eDurSec = if ($response.PSObject.Properties['eval_duration'] -and [double]$response.eval_duration -gt 0) { [double]$response.eval_duration / 1e9 } else { 0.0 }
            $lDurSec = if ($response.PSObject.Properties['load_duration'] -and [double]$response.load_duration -gt 0) { [double]$response.load_duration / 1e9 } else { 0.0 }
            $tps = if ($eDurSec -gt 0) { ($eTok / $eDurSec).ToString('F1') } else { 'n/a' }
            Write-AiStderr "[$LogPrefix][verbose] Metrics: prompt_tokens=$pTok eval_tokens=$eTok speed=${tps} tok/s load=$($lDurSec.ToString('F2'))s" -Color Magenta
        }
        Write-AiStderr "[$LogPrefix] Completed '$TaskDescription' in $($sw.Elapsed.TotalSeconds.ToString('F2'))s (end $(Get-Date -Format 'HH:mm:ss'))" -Color Green

        $rawContent = ''
        if ($response -and $response.message -and $response.message.content) {
            $rawContent = [string]$response.message.content
        }

        # Strip any <think>...</think> blocks
        $cleanContent = [regex]::Replace($rawContent, '(?is)<think>[\s\S]*?</think>', '').Trim()
        if ($null -ne $JsonSchema -and $cleanContent -match '^```(?:json)?\s*([\s\S]*?)\s*```$') {
            $cleanContent = $Matches[1].Trim()
        }

        return [PSCustomObject]@{
            Success    = $true
            Error      = ''
            Content    = $cleanContent
            RawContent = $rawContent
            Model      = $model
            Tier       = [string]$selectedTier.Name
            Target     = $selectedTarget
        }
    }
    finally {
        if ($hadCudaVisibleDevices) {
            $env:CUDA_VISIBLE_DEVICES = $previousCudaVisibleDevices
        }
        else {
            Remove-Item Env:CUDA_VISIBLE_DEVICES -ErrorAction SilentlyContinue
        }
    }
}

function Split-UnifiedDiffByFile {
    param(
        [Parameter(Mandatory = $true)]
        [string]$DiffText
    )

    $files = @()
    if ([string]::IsNullOrWhiteSpace($DiffText)) {
        return $files
    }

    $normalized = $DiffText -replace "`r`n", "`n"
    $parts = [regex]::Split($normalized, '(?m)(?=^diff --git )')
    foreach ($part in $parts) {
        if ([string]::IsNullOrWhiteSpace($part)) { continue }
        $trimmed = $part.Trim()
        if (-not $trimmed.StartsWith('diff --git ')) { continue }

        $firstLine = ($trimmed -split "`n", 2)[0]
        $filePath = 'unknown'
        if ($firstLine -match '^diff --git a/(.+?) b/(.+)$') {
            $filePath = $Matches[2].Trim()
        }

        $files += [PSCustomObject]@{
            Path = $filePath
            Diff = $trimmed
        }
    }

    return $files
}

function Invoke-AiPerFileDiffSummary {
    param(
        [Parameter(Mandatory = $true)]
        [string]$DiffText,

        [Parameter(Mandatory = $false)]
        [string]$ModelOverride = '',

        [Parameter(Mandatory = $false)]
        [string]$TiersFile = '',

        [Parameter(Mandatory = $false)]
        [ValidateSet('Commit', 'Analysis')]
        [string]$Profile = 'Commit',

        [Parameter(Mandatory = $false)]
        [string]$LogPrefix = 'ai',

        [Parameter(Mandatory = $false)]
        [int]$TimeoutSec = 120,

        [Parameter(Mandatory = $false)]
        [int]$MaxSinglePassChars = 24000,

        [Parameter(Mandatory = $false)]
        [int]$MaxCharsPerFile = 12000,

        [Parameter(Mandatory = $false)]
        [int]$MaxConcurrency = 0,

        [Parameter(Mandatory = $false)]
        [string]$RiskLogPath = '',

        [Parameter(Mandatory = $false)]
        [switch]$VerboseLog
    )

    if ($DiffText.Length -le $MaxSinglePassChars) {
        if ($VerboseLog) {
            [Console]::Error.WriteLine("[$LogPrefix][verbose] Single-pass mode: diff=$($DiffText.Length) chars <= limit=$MaxSinglePassChars chars")
        }
        return $null
    }

    $fileDiffs = @(Split-UnifiedDiffByFile -DiffText $DiffText)
    if ($fileDiffs.Count -lt 2) {
        if ($VerboseLog) {
            [Console]::Error.WriteLine("[$LogPrefix][verbose] Single-pass mode: only $($fileDiffs.Count) file(s) in diff")
        }
        return $null
    }

    # Resolve GPU/tier/model ONCE up front so we don't re-query nvidia-smi & /api/tags per file
    $ollamaHost = Get-AiOllamaHost
    $routingTiers = Get-AiRoutingTiers -TiersFile $TiersFile -Profile $Profile -LogPrefix $LogPrefix
    $nvidiaGpus = @(Get-NvidiaGpuVramInfo -LogPrefix $LogPrefix)
    $igpus = @(Get-IntegratedGpuVramInfo)
    $primaryGpu = if ($nvidiaGpus.Count -gt 0) { $nvidiaGpus[0] } else { $null }
    $integratedGpu = if ($igpus.Count -gt 0) { $igpus[0] } else { $null }

    $selectedTier = Select-AiRoutingTier -Tiers $routingTiers -PrimaryGpu $primaryGpu -IntegratedGpu $integratedGpu
    $useCpuOffload = -not [bool]$selectedTier.UseGpu
    $model = if (-not [string]::IsNullOrWhiteSpace($ModelOverride)) { $ModelOverride } else { [string]$selectedTier.Model }

    # Verify Ollama reachability and model availability once
    try {
        $tagsResp = Invoke-RestMethod -Uri "$ollamaHost/api/tags" -Method Get -TimeoutSec 5
        $availableModels = @($tagsResp.models | ForEach-Object { $_.name })
        if ($availableModels.Count -gt 0 -and ($availableModels -notcontains $model)) {
            $fallback = $availableModels | Where-Object { $_ -like 'qwen*coder*' } | Select-Object -First 1
            if ($fallback) {
                [Console]::Error.WriteLine("[$LogPrefix] Model '$model' not found; using '$fallback'.")
                $model = $fallback
            }
        }
    }
    catch {
        [Console]::Error.WriteLine("[$LogPrefix] Warning: Ollama not reachable for per-file map-reduce ($($_.Exception.Message)).")
        return $null
    }

    # Choose VRAM-safe concurrency so we utilize GPU capacity without spilling to system RAM
    $concurrency = $MaxConcurrency
    if ($concurrency -le 0 -and $env:AI_MAP_CONCURRENCY) {
        [int]::TryParse($env:AI_MAP_CONCURRENCY, [ref]$concurrency) | Out-Null
    }
    if ($concurrency -le 0) {
        if ($useCpuOffload -or $null -eq $primaryGpu) {
            $concurrency = 1
        }
        elseif ($primaryGpu.FreeGb -ge 10.0) {
            $concurrency = 4
        }
        elseif ($primaryGpu.FreeGb -ge 6.0) {
            $concurrency = 2
        }
        else {
            $concurrency = 1
        }
    }
    $concurrency = [Math]::Max(1, [Math]::Min($concurrency, $fileDiffs.Count))

    # Compact per-file context (8192) keeps KV cache small so concurrent slots stay 100% in VRAM
    $perFileNumCtx = 8192

    $mapSw = [System.Diagnostics.Stopwatch]::StartNew()
    Write-AiStderr "[$LogPrefix] Map-reduce: summarizing $($fileDiffs.Count) files with $model (concurrency=$concurrency, num_ctx=$perFileNumCtx, gpu=$(-not $useCpuOffload))... (start $(Get-Date -Format 'HH:mm:ss'))" -Color Cyan

    $fileSystemPrompt = @"
You are a senior software engineer summarizing the exact change in a SINGLE file diff.
Return ONLY valid JSON matching the schema.

Rules:
- analysis: brief 1-2 sentence step-by-step reasoning identifying what specific behavior, bug, or feature this diff actually changes (think before categorizing).
- change_type: one of feat, fix, refactor, test, docs, config, chore.
  - Use "fix" for bug fixes, broken triggers/combos, nil/crash guards, or correcting wrong behavior.
  - Use "feat" ONLY for genuinely new user-facing capabilities or options.
- user_impact: plain-language description of what players/users notice or can now do because of this file's change, or empty string "" if internal/test/refactor only.
- summary: 1-2 concise, concrete sentences explaining what actually changed in this file. NEVER use vague filler like "enhanced handling", "improved logic", or "various updates".
- risk_level: one of "None", "Low", "Medium", "High". Use "None" or "Low" for routine/safe/test/docs changes; reserve "Medium" and "High" ONLY for concrete, actionable risks (breaking config/schema changes, crash/nil deref, security/injection, data loss, serious regression, perf bottleneck).
- risk_area: if risk_level is Medium or High, name the specific function/block/line range from the diff (e.g. "StopAudioComponent (@@ -140,6 +145,12 @@)"); otherwise empty string "".
- risk: if risk_level is Medium or High, concise description of the concrete risk; otherwise empty string "". Do NOT invent risks.
"@

    $fileSchema = @{
        type       = 'object'
        properties = @{
            analysis    = @{ type = 'string' }
            change_type = @{
                type = 'string'
                enum = @('feat', 'fix', 'refactor', 'test', 'docs', 'config', 'chore')
            }
            user_impact = @{ type = 'string' }
            summary     = @{ type = 'string' }
            risk_level  = @{
                type = 'string'
                enum = @('None', 'Low', 'Medium', 'High')
            }
            risk_area   = @{ type = 'string' }
            risk        = @{ type = 'string' }
        }
        required   = @('analysis', 'change_type', 'user_impact', 'summary', 'risk_level', 'risk_area', 'risk')
    }

    $workerScript = {
        param($FilePath, $Patch, $OllamaHost, $Model, $SystemPrompt, $JsonSchema, $NumCtx, $UseCpuOffload, $TimeoutSec)

        $ollamaOptions = @{
            temperature = 0.2
            num_ctx     = $NumCtx
        }
        if ($UseCpuOffload) {
            $ollamaOptions['num_gpu'] = 0
        }
        else {
            $ollamaOptions['num_gpu'] = 999
        }

        $userPrompt = "File: $FilePath`n`nDiff:`n$Patch"
        $payloadObj = @{
            model      = $Model
            stream     = $false
            keep_alive = '2m'
            messages   = @(
                @{ role = 'system'; content = $SystemPrompt },
                @{ role = 'user'; content = $userPrompt }
            )
            options    = $ollamaOptions
            format     = $JsonSchema
        }
        $payload = $payloadObj | ConvertTo-Json -Depth 10

        $fileSw = [System.Diagnostics.Stopwatch]::StartNew()
        try {
            $resp = Invoke-RestMethod `
                -Uri "$OllamaHost/api/chat" `
                -Method Post `
                -ContentType 'application/json; charset=utf-8' `
                -Body ([System.Text.Encoding]::UTF8.GetBytes($payload)) `
                -TimeoutSec $TimeoutSec
            $fileSw.Stop()

            $raw = if ($resp -and $resp.message -and $resp.message.content) { [string]$resp.message.content } else { '' }
            $clean = [regex]::Replace($raw, '(?is)<think>[\s\S]*?</think>', '').Trim()
            if ($clean -match '^```(?:json)?\s*([\s\S]*?)\s*```$') {
                $clean = $Matches[1].Trim()
            }
            $parsed = $clean | ConvertFrom-Json
            $ctype = if ($parsed.PSObject.Properties['change_type']) { ([string]$parsed.change_type).Trim().ToLowerInvariant() } else { 'chore' }
            $fsum = if ($parsed.PSObject.Properties['summary']) { ([string]$parsed.summary -replace "`r?`n", ' ').Trim() } else { '' }
            $uimp = if ($parsed.PSObject.Properties['user_impact']) { ([string]$parsed.user_impact -replace "`r?`n", ' ').Trim() } else { '' }
            $friskLevel = if ($parsed.PSObject.Properties['risk_level']) { ([string]$parsed.risk_level).Trim() } else { 'None' }
            $friskArea = if ($parsed.PSObject.Properties['risk_area']) { ([string]$parsed.risk_area -replace "`r?`n", ' ').Trim() } else { '' }
            $frisk = if ($parsed.PSObject.Properties['risk']) { ([string]$parsed.risk -replace "`r?`n", ' ').Trim() } else { '' }

            $line = "- ``$FilePath`` [$ctype]: $fsum"
            if (-not [string]::IsNullOrWhiteSpace($uimp)) {
                $line += " | User impact: $uimp"
            }
            if (($friskLevel -eq 'Medium' -or $friskLevel -eq 'High') -and -not [string]::IsNullOrWhiteSpace($frisk)) {
                $areaTag = if (-not [string]::IsNullOrWhiteSpace($friskArea)) { " [$friskArea]" } else { '' }
                $line += " | Risk ($friskLevel)$areaTag`: $frisk"
            }

            $eTok = if ($resp -and $resp.PSObject.Properties['eval_count']) { [int]$resp.eval_count } else { 0 }
            $pTok = if ($resp -and $resp.PSObject.Properties['prompt_eval_count']) { [int]$resp.prompt_eval_count } else { 0 }
            $eDurSec = if ($resp -and $resp.PSObject.Properties['eval_duration'] -and [double]$resp.eval_duration -gt 0) { [double]$resp.eval_duration / 1e9 } else { 0.0 }
            $tps = if ($eDurSec -gt 0) { ($eTok / $eDurSec).ToString('F1') } else { 'n/a' }

            return [PSCustomObject]@{
                Line         = $line
                RiskLevel    = $friskLevel
                RiskArea     = $friskArea
                RiskText     = $frisk
                ElapsedSec   = $fileSw.Elapsed.TotalSeconds
                PromptTokens = $pTok
                EvalTokens   = $eTok
                TokensPerSec = $tps
            }
        }
        catch {
            $fileSw.Stop()
            return [PSCustomObject]@{
                Line         = "- ``$FilePath``: [summary unavailable; see diff stat]"
                ElapsedSec   = $fileSw.Elapsed.TotalSeconds
                PromptTokens = 0
                EvalTokens   = 0
                TokensPerSec = 'err'
            }
        }
    }

    $pool = [runspacefactory]::CreateRunspacePool(1, $concurrency)
    $pool.Open()
    $jobs = @()

    try {
        foreach ($f in $fileDiffs) {
            $diffLines = @($f.Diff -split "`n")
            $addedCount = @($diffLines | Where-Object { $_ -match '^\+[^+]' }).Count
            $removedCount = @($diffLines | Where-Object { $_ -match '^-[^-]' }).Count
            $rawChars = $f.Diff.Length
            $wasTruncated = $rawChars -gt $MaxCharsPerFile

            $patch = $f.Diff
            if ($wasTruncated) {
                $patch = $patch.Substring(0, $MaxCharsPerFile) + "`n... [file diff truncated at $MaxCharsPerFile chars]"
            }

            $ps = [powershell]::Create()
            $ps.RunspacePool = $pool
            $null = $ps.AddScript($workerScript).
                AddArgument($f.Path).
                AddArgument($patch).
                AddArgument($ollamaHost).
                AddArgument($model).
                AddArgument($fileSystemPrompt).
                AddArgument($fileSchema).
                AddArgument($perFileNumCtx).
                AddArgument($useCpuOffload).
                AddArgument($TimeoutSec)

            $jobs += [PSCustomObject]@{
                Path         = $f.Path
                TotalLines   = $diffLines.Count
                AddedLines   = $addedCount
                RemovedLines = $removedCount
                RawChars     = $rawChars
                Truncated    = $wasTruncated
                Pipe         = $ps
                Handle       = $ps.BeginInvoke()
            }
        }

        $summaryLines = @()
        $actionableRisks = @()
        $doneCount = 0
        foreach ($job in $jobs) {
            $doneCount++
            try {
                # Poll with Start-Sleep so PowerShell honors Ctrl+C immediately (EndInvoke blocks Ctrl+C)
                while (-not $job.Handle.IsCompleted) {
                    Start-Sleep -Milliseconds 100
                }
                $result = $job.Pipe.EndInvoke($job.Handle)
                $resObj = if ($result -and $result.Count -gt 0) { $result[0] } else { $null }
                $line = if ($null -ne $resObj -and $resObj.PSObject.Properties['Line']) { [string]$resObj.Line } else { "- ``$($job.Path)``: [summary unavailable; see diff stat]" }
                $summaryLines += $line

                if ($null -ne $resObj -and $resObj.PSObject.Properties['RiskLevel'] -and ($resObj.RiskLevel -eq 'Medium' -or $resObj.RiskLevel -eq 'High') -and -not [string]::IsNullOrWhiteSpace($resObj.RiskText)) {
                    $actionableRisks += [PSCustomObject]@{
                        File  = $job.Path
                        Level = $resObj.RiskLevel
                        Area  = $resObj.RiskArea
                        Risk  = $resObj.RiskText
                    }
                }
                if ($VerboseLog -and $null -ne $resObj) {
                    $truncTag = if ($job.Truncated) { " [TRUNCATED from $($job.RawChars) chars]" } else { "" }
                    $lineColor = if ($job.Truncated) { 'Yellow' } else { 'Green' }
                    Write-AiStderr "[$LogPrefix][verbose] ($doneCount/$($jobs.Count)) $($job.Path): +$($job.AddedLines)/-$($job.RemovedLines) ($($job.TotalLines) diff lines, $($job.RawChars) chars)$truncTag | $($resObj.ElapsedSec.ToString('F2'))s | in=$($resObj.PromptTokens) out=$($resObj.EvalTokens) tok ($($resObj.TokensPerSec) tok/s)" -Color $lineColor
                }
                else {
                    Write-AiStderr "[$LogPrefix] Summarized ($doneCount/$($jobs.Count)): $($job.Path)" -Color Green
                }
            }
            catch {
                $summaryLines += "- ``$($job.Path)``: [summary failed; see diff stat]"
            }
            finally {
                $job.Pipe.Dispose()
            }
        }
    }
    finally {
        foreach ($job in $jobs) {
            if ($null -ne $job.Pipe) {
                try { $job.Pipe.BeginStop($null, $null) | Out-Null } catch {}
                try { $job.Pipe.Dispose() } catch {}
            }
        }
        try { $pool.BeginClose($null, $null) | Out-Null } catch {}
        $mapSw.Stop()
        Write-AiStderr "[$LogPrefix] Map-reduce finished $($fileDiffs.Count) files in $($mapSw.Elapsed.TotalSeconds.ToString('F2'))s (end $(Get-Date -Format 'HH:mm:ss'))" -Color Cyan
    }

    if ($actionableRisks.Count -gt 0) {
        $highCount = @($actionableRisks | Where-Object { $_.Level -eq 'High' }).Count
        $medCount = @($actionableRisks | Where-Object { $_.Level -eq 'Medium' }).Count
        $alertColor = if ($highCount -gt 0) { 'Red' } else { 'Yellow' }

        if (-not [string]::IsNullOrWhiteSpace($RiskLogPath)) {
            $riskDir = Split-Path -Parent $RiskLogPath
            if ($riskDir -and -not (Test-Path -LiteralPath $riskDir)) {
                New-Item -ItemType Directory -Path $riskDir -Force | Out-Null
            }
            $md = @(
                "# Per-File Risk Report ($(Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))"
                ""
                "Found **$($actionableRisks.Count)** actionable risk(s): **$highCount High**, **$medCount Medium**."
                ""
                "| Severity | File | Area / Lines | Risk |"
                "| --- | --- | --- | --- |"
            )
            foreach ($r in ($actionableRisks | Sort-Object { if ($_.Level -eq 'High') { 0 } else { 1 } }, File)) {
                $badge = if ($r.Level -eq 'High') { '🔴 High' } else { '🟡 Medium' }
                $areaCell = if ([string]::IsNullOrWhiteSpace($r.Area)) { '—' } else { ($r.Area -replace '\|', '\|') }
                $riskCell = ($r.Risk -replace '\|', '\|')
                $md += "| $badge | ``$($r.File)`` | $areaCell | $riskCell |"
            }
            $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
            [System.IO.File]::WriteAllText($RiskLogPath, ($md -join "`n") + "`n", $utf8NoBom)
            Write-AiStderr "[$LogPrefix] WARNING: Found $($actionableRisks.Count) actionable risk(s) ($highCount High, $medCount Medium) — full per-file report saved to: $RiskLogPath" -Color $alertColor
        }
        else {
            Write-AiStderr "[$LogPrefix] WARNING: Found $($actionableRisks.Count) actionable risk(s) ($highCount High, $medCount Medium) across changed files." -Color $alertColor
        }
    }

    if ($summaryLines.Count -eq 0) {
        return $null
    }

    return ($summaryLines -join "`n")
}

function Get-AiFileCategory {
    <#
    .SYNOPSIS
        Classifies a repo-relative file path into 'Production', 'Tests', or 'Other'.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$FilePath
    )

    $normalized = ($FilePath -replace '\\', '/').Trim().TrimStart('./')
    if ([string]::IsNullOrWhiteSpace($normalized)) {
        return 'Other'
    }

    if ($normalized -match '(?i)(^|/)tests/' -or $normalized -match '(?i)\.tests/' -or $normalized -match '(?i)(^|/)scripts/tests/') {
        return 'Tests'
    }

    if ($normalized -match '(?i)^src/' -and $normalized -notmatch '(?i)\.(md|txt|json|yml|yaml|gitignore|editorconfig)$') {
        return 'Production'
    }

    return 'Other'
}

function Get-AiChangedFileBreakdown {
    <#
    .SYNOPSIS
        Categorizes a list of changed repo-relative file paths into Production, Tests, and Other.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $false)]
        [string[]]$FilePaths = @()
    )

    $production = New-Object System.Collections.Generic.List[string]
    $tests = New-Object System.Collections.Generic.List[string]
    $other = New-Object System.Collections.Generic.List[string]

    foreach ($p in @($FilePaths)) {
        if ([string]::IsNullOrWhiteSpace($p)) { continue }
        $normalized = ($p -replace '\\', '/').Trim()
        switch (Get-AiFileCategory -FilePath $normalized) {
            'Production' { $production.Add($normalized) }
            'Tests' { $tests.Add($normalized) }
            default { $other.Add($normalized) }
        }
    }

    return [PSCustomObject]@{
        Production           = @($production)
        Tests                = @($tests)
        Other                = @($other)
        HasMixedProdAndTests = ($production.Count -gt 0 -and $tests.Count -gt 0)
    }
}

function Format-AiChangeScopeSummary {
    <#
    .SYNOPSIS
        Builds a concise prompt header classifying changed files so local models
        do not miss small production bug fixes buried behind large test diffs.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $false)]
        [string[]]$FilePaths = @()
    )

    $breakdown = Get-AiChangedFileBreakdown -FilePaths $FilePaths
    if ($breakdown.Production.Count -eq 0 -and $breakdown.Tests.Count -eq 0 -and $breakdown.Other.Count -eq 0) {
        return ''
    }

    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('Changed file breakdown:')

    if ($breakdown.Production.Count -gt 0) {
        $lines.Add("- Production/implementation files ($($breakdown.Production.Count)):")
        foreach ($f in ($breakdown.Production | Select-Object -First 20)) {
            $lines.Add("  - $f")
        }
        if ($breakdown.Production.Count -gt 20) {
            $lines.Add("  - ... and $($breakdown.Production.Count - 20) more")
        }
    }

    if ($breakdown.Tests.Count -gt 0) {
        $lines.Add("- Test files ($($breakdown.Tests.Count)):")
        foreach ($f in ($breakdown.Tests | Select-Object -First 20)) {
            $lines.Add("  - $f")
        }
        if ($breakdown.Tests.Count -gt 20) {
            $lines.Add("  - ... and $($breakdown.Tests.Count - 20) more")
        }
    }

    if ($breakdown.Other.Count -gt 0) {
        $lines.Add("- Scripts/tooling/other files ($($breakdown.Other.Count)):")
        foreach ($f in ($breakdown.Other | Select-Object -First 20)) {
            $lines.Add("  - $f")
        }
        if ($breakdown.Other.Count -gt 20) {
            $lines.Add("  - ... and $($breakdown.Other.Count - 20) more")
        }
    }

    if ($breakdown.HasMixedProdAndTests) {
        $lines.Add('IMPORTANT: This diff modifies BOTH production/implementation code AND tests. Inspect the production file diffs carefully for bug fixes or logic changes—do NOT classify this as a pure "test" change or omit the production fix even if test files have more changed lines.')
    }

    return ($lines -join "`n")
}

function Sort-AiDiffByPriority {
    <#
    .SYNOPSIS
        Reorders unified git diff sections so Production/implementation files appear
        first, Other files second, and Test files last (preventing small bug fixes
        from being truncated or drowned out behind large test additions).
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $false)]
        [string]$DiffText = ''
    )

    if ([string]::IsNullOrWhiteSpace($DiffText)) {
        return $DiffText
    }

    $chunks = [regex]::Split($DiffText, '(?m)(?=^diff --git )')
    $preamble = New-Object System.Collections.Generic.List[string]
    $prodChunks = New-Object System.Collections.Generic.List[string]
    $otherChunks = New-Object System.Collections.Generic.List[string]
    $testChunks = New-Object System.Collections.Generic.List[string]

    foreach ($chunk in $chunks) {
        if ([string]::IsNullOrEmpty($chunk)) { continue }
        if ($chunk -notmatch '^diff --git ') {
            $preamble.Add($chunk)
            continue
        }

        $filePath = ''
        if ($chunk -match '^diff --git a/(.+?) b/([^\r\n]+)') {
            $filePath = $Matches[2].Trim()
        }

        switch (Get-AiFileCategory -FilePath $filePath) {
            'Production' { $prodChunks.Add($chunk) }
            'Tests' { $testChunks.Add($chunk) }
            default { $otherChunks.Add($chunk) }
        }
    }

    $ordered = New-Object System.Collections.Generic.List[string]
    foreach ($c in $preamble) { $ordered.Add($c) }
    foreach ($c in $prodChunks) { $ordered.Add($c) }
    foreach ($c in $otherChunks) { $ordered.Add($c) }
    foreach ($c in $testChunks) { $ordered.Add($c) }

    return ($ordered -join '')
}
