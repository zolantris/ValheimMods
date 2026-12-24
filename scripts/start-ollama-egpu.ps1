<#
.SYNOPSIS
    Starts, checks, or stops a secondary Ollama server pinned to an AMD eGPU (e.g. Radeon VII) via Vulkan.
.DESCRIPTION
    On multi-GPU Windows machines (e.g. RTX 5080 main GPU + AMD Radeon VII 16GB eGPU + builtin iGPU),
    the default Ollama service on 127.0.0.1:11434 typically binds to NVIDIA CUDA.
    This helper detects the eGPU's Vulkan physical device index via `vulkaninfo --summary` and launches
    a second `ollama serve` on 127.0.0.1:11435 with CUDA/HIP/ROCm disabled and GGML_VK_VISIBLE_DEVICES
    pinned strictly to the eGPU.

    Once running on port 11435, `scripts/ai-ollama-tier.ts` (used by `.githooks/prepare-commit-msg`,
    `scripts/ai-commit-msg.ts`, `scripts/create-pr.ts`, and `scripts/ai-changelog.ts`) automatically
    discovers it for dual-GPU peer parallel map-reduce and VRAM-aware failover.
.EXAMPLE
    .\mod.ps1 egpu
    .\mod.ps1 egpu -Status
    .\mod.ps1 egpu -Stop
    .\scripts\start-ollama-egpu.ps1 -Port 11435 -GpuFilter "Radeon VII"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [int]$Port = 11435,

    [Parameter(Mandatory = $false)]
    [string]$GpuFilter = 'Radeon VII|Radeon RX|Radeon PRO',

    [Parameter(Mandatory = $false)]
    [int]$VulkanIndex = -1,

    [Parameter(Mandatory = $false)]
    [int]$NumParallel = 1,

    [Parameter(Mandatory = $false)]
    [string]$KvCacheType = 'f16',

    [Parameter(Mandatory = $false)]
    [switch]$FlashAttention,

    [Parameter(Mandatory = $false)]
    [switch]$Status,

    [Parameter(Mandatory = $false)]
    [switch]$Stop,

    [Parameter(Mandatory = $false)]
    [switch]$Foreground
)

$ErrorActionPreference = 'Stop'

function Get-VulkanDiscreteDevices {
    $vkCmd = Get-Command vulkaninfo -ErrorAction SilentlyContinue
    if (-not $vkCmd) {
        return @()
    }

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $vkCmd.Source
    $psi.Arguments = '--summary'
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $proc = [System.Diagnostics.Process]::Start($psi)
    $stdout = $proc.StandardOutput.ReadToEnd()
    $null = $proc.StandardError.ReadToEnd()
    $proc.WaitForExit()
    $lines = $stdout -split "\r?\n"
    $devices = New-Object System.Collections.Generic.List[object]
    $current = $null

    foreach ($line in $lines) {
        if ($line -match '^\s*GPU(\d+):\s*$') {
            if ($null -ne $current) { $devices.Add([PSCustomObject]$current) }
            $current = @{
                Index      = [int]$Matches[1]
                Name       = ''
                DeviceType = ''
                VendorId   = ''
            }
            continue
        }
        if ($null -eq $current) { continue }
        if ($line -match '^\s*deviceName\s*=\s*(.+?)\s*$') {
            $current.Name = $Matches[1].Trim()
        } elseif ($line -match '^\s*deviceType\s*=\s*(.+?)\s*$') {
            $current.DeviceType = $Matches[1].Trim()
        } elseif ($line -match '^\s*vendorID\s*=\s*(.+?)\s*$') {
            $current.VendorId = $Matches[1].Trim()
        }
    }
    if ($null -ne $current) { $devices.Add([PSCustomObject]$current) }
    return $devices.ToArray()
}

function Test-OllamaEndpoint {
    param([string]$BaseUrl, [int]$TimeoutSec = 2)
    try {
        $resp = Invoke-RestMethod -Uri "$BaseUrl/api/tags" -Method Get -TimeoutSec $TimeoutSec -ErrorAction Stop
        $models = @($resp.models)
        $psModels = @()
        try {
            $psResp = Invoke-RestMethod -Uri "$BaseUrl/api/ps" -Method Get -TimeoutSec $TimeoutSec -ErrorAction Stop
            $psModels = @($psResp.models)
        } catch {}
        return [PSCustomObject]@{
            Reachable    = $true
            ModelCount   = $models.Count
            LoadedModels = $psModels
        }
    } catch {
        return [PSCustomObject]@{
            Reachable    = $false
            ModelCount   = 0
            LoadedModels = @()
        }
    }
}

function Stop-OllamaOnPort {
    param([int]$TargetPort)
    $conns = Get-NetTCPConnection -LocalPort $TargetPort -State Listen -ErrorAction SilentlyContinue
    if (-not $conns) {
        Write-Host "[egpu] No Ollama server listening on port $TargetPort." -ForegroundColor Yellow
        return
    }
    $pids = $conns | Select-Object -ExpandProperty OwningProcess -Unique
    foreach ($procId in $pids) {
        $proc = Get-Process -Id $procId -ErrorAction SilentlyContinue
        if ($proc -and $proc.ProcessName -match '^ollama') {
            Stop-Process -Id $procId -Force
            Write-Host "[egpu] Stopped $($proc.ProcessName) (PID $procId) on port $TargetPort." -ForegroundColor Green
        } else {
            Write-Host "[egpu] Skipping non-Ollama process on port $TargetPort (PID $procId)." -ForegroundColor Yellow
        }
    }
}

$primaryUrl = if ($env:OLLAMA_HOST) {
    $h = $env:OLLAMA_HOST.Trim().TrimEnd('/')
    if ($h -notmatch '^https?://') { "http://$h" } else { $h }
} else {
    'http://127.0.0.1:11434'
}
$egpuUrl = "http://127.0.0.1:$Port"

if ($Stop) {
    Stop-OllamaOnPort -TargetPort $Port
    exit 0
}

if ($Status) {
    $primarySt = Test-OllamaEndpoint -BaseUrl $primaryUrl
    $secondarySt = Test-OllamaEndpoint -BaseUrl $egpuUrl

    $getOllamaVramGb = {
        param($st)
        $bytes = 0.0
        foreach ($m in @($st.LoadedModels)) {
            if ($null -ne $m.size_vram) { $bytes += [double]$m.size_vram }
        }
        return [math]::Round($bytes / 1GB, 2)
    }

    $primaryOllamaGb = & $getOllamaVramGb $primarySt
    $secondaryOllamaGb = & $getOllamaVramGb $secondarySt

    Write-Host "=== GPU Inventory & VRAM Breakdown ===" -ForegroundColor Cyan
    $tierScript = Join-Path $PSScriptRoot 'ai-ollama-tier.ts'
    if (Get-Command node -ErrorAction SilentlyContinue) {
        $json = '{}' | & node $tierScript gpu-info
        if ($LASTEXITCODE -eq 0 -and $json) {
            $info = $json | ConvertFrom-Json
            foreach ($g in @($info.discreteGpus)) {
                $totalGb = [double]$g.TotalGb
                $availGb = [double]$g.FreeGb
                $usedGb = [math]::Max(0.0, [math]::Round($totalGb - $availGb, 2))

                $roleTag = ''
                $ollamaGb = 0.0
                $loadedList = @()
                if ($null -ne $info.primaryGpu -and $g.Index -eq $info.primaryGpu.Index) {
                    $roleTag = " [Primary $primaryUrl]"
                    $ollamaGb = $primaryOllamaGb
                    $loadedList = @($primarySt.LoadedModels)
                } elseif ($null -ne $info.secondaryGpu -and $g.Index -eq $info.secondaryGpu.Index) {
                    $roleTag = " [Secondary $egpuUrl]"
                    $ollamaGb = $secondaryOllamaGb
                    $loadedList = @($secondarySt.LoadedModels)
                }

                # DXGI Budget reflects OS-evictable foreground budget; ensure Used + Available = Total
                $effectiveUsedGb = [math]::Max($usedGb, $ollamaGb)
                $otherGb = [math]::Max(0.0, [math]::Round($effectiveUsedGb - $ollamaGb, 2))
                $displayAvailGb = [math]::Max(0.0, [math]::Round($totalGb - $effectiveUsedGb, 2))
                $effAvailGb = [math]::Min($totalGb, [math]::Round($displayAvailGb + $ollamaGb, 2))
                $availSuffix = if ($ollamaGb -gt 0) { " (${effAvailGb} GB w/ Ollama)" } else { "" }

                Write-Host ("  GPU {0} ({1}, {2}){3}" -f $g.Index, $g.Name, $g.Vendor, $roleTag) -ForegroundColor Green
                Write-Host ("    Total: {0:N2} GB | Used: {1:N2} GB (Ollama: {2:N2} GB, Other: {3:N2} GB) | Available: {4:N2} GB{5}" -f $totalGb, $effectiveUsedGb, $ollamaGb, $otherGb, $displayAvailGb, $availSuffix) -ForegroundColor White
                if ($loadedList.Count -gt 0) {
                    $loadedStr = ($loadedList | ForEach-Object {
                        $sz = [math]::Round(([double]$_.size) / 1GB, 2)
                        $vr = [math]::Round(([double]$_.size_vram) / 1GB, 2)
                        $pct = if ([double]$_.size -gt 0) { [math]::Round(100.0 * [double]$_.size_vram / [double]$_.size, 0) } else { 0 }
                        "$($_.name) (${vr}/${sz} GB, ${pct}% VRAM)"
                    }) -join ', '
                    Write-Host ("    Loaded: {0}" -f $loadedStr) -ForegroundColor Magenta
                }
            }
            foreach ($ig in @($info.integratedGpus)) {
                $igTotal = [double]$ig.TotalGb
                $igAvail = [double]$ig.FreeGb
                $igUsed = [math]::Max(0.0, [math]::Round($igTotal - $igAvail, 2))
                Write-Host ("  iGPU {0} ({1}): Total: {2:N2} GB | Used: {3:N2} GB | Available: {4:N2} GB" -f $ig.Index, $ig.Name, $igTotal, $igUsed, $igAvail) -ForegroundColor DarkGray
            }
            Write-Host ("  Assigned -> Primary: {0} | Secondary: {1} (peerMode={2})" -f $info.primaryGpu.Name, $info.secondaryGpu.Name, $info.secondaryPeerMode) -ForegroundColor Cyan
        }
    }

    Write-Host "`n=== Vulkan Devices ===" -ForegroundColor Cyan
    foreach ($d in (Get-VulkanDiscreteDevices)) {
        Write-Host ("  VK GPU{0}: {1} ({2}, vendor={3})" -f $d.Index, $d.Name, $d.DeviceType, $d.VendorId)
    }

    Write-Host "`n=== Ollama Endpoints ===" -ForegroundColor Cyan
    foreach ($pair in @(@{ Label = 'Primary  '; Url = $primaryUrl; State = $primarySt }, @{ Label = 'Secondary'; Url = $egpuUrl; State = $secondarySt })) {
        $st = $pair.State
        if ($st.Reachable) {
            $loaded = if ($st.LoadedModels.Count -gt 0) {
                ($st.LoadedModels | ForEach-Object {
                    $vramGb = [math]::Round(([double]$_.size_vram) / 1GB, 2)
                    "$($_.name) (${vramGb}GB VRAM)"
                }) -join ', '
            } else { 'idle' }
            Write-Host ("  {0} {1}: UP ({2} models, loaded: {3})" -f $pair.Label, $pair.Url, $st.ModelCount, $loaded) -ForegroundColor Green
        } else {
            Write-Host ("  {0} {1}: DOWN" -f $pair.Label, $pair.Url) -ForegroundColor Yellow
        }
    }
    exit 0
}

$existing = Test-OllamaEndpoint -BaseUrl $egpuUrl
if ($existing.Reachable) {
    Write-Host "[egpu] Secondary Ollama is already running at $egpuUrl ($($existing.ModelCount) models)." -ForegroundColor Green
    exit 0
}

$ollamaCmd = Get-Command ollama -ErrorAction SilentlyContinue
if (-not $ollamaCmd) {
    throw "ollama.exe not found on PATH."
}

$vkDevices = Get-VulkanDiscreteDevices
$selectedVkIndex = $VulkanIndex
$selectedVkName = "Vulkan GPU $VulkanIndex"

if ($selectedVkIndex -lt 0) {
    $match = $vkDevices | Where-Object {
        $_.DeviceType -eq 'PHYSICAL_DEVICE_TYPE_DISCRETE_GPU' -and
        $_.Name -match $GpuFilter
    } | Select-Object -First 1

    if (-not $match) {
        $match = $vkDevices | Where-Object {
            $_.DeviceType -eq 'PHYSICAL_DEVICE_TYPE_DISCRETE_GPU' -and
            $_.VendorId -eq '0x1002'
        } | Select-Object -First 1
    }

    if (-not $match) {
        $list = ($vkDevices | ForEach-Object { "GPU$($_.Index)=$($_.Name) [$($_.DeviceType)]" }) -join '; '
        throw "Could not find a discrete AMD/eGPU matching '$GpuFilter' via vulkaninfo. Detected: $list. Pass -VulkanIndex <n> explicitly."
    }
    $selectedVkIndex = $match.Index
    $selectedVkName = $match.Name
}

$faVal = if ($FlashAttention) { '1' } else { '0' }
Write-Host "[egpu] Starting Ollama on $egpuUrl pinned to Vulkan GPU$selectedVkIndex ($selectedVkName)..." -ForegroundColor Cyan
Write-Host "[egpu] Env: OLLAMA_VULKAN=1, GGML_VK_VISIBLE_DEVICES=$selectedVkIndex, CUDA_VISIBLE_DEVICES=-1, OLLAMA_FLASH_ATTENTION=$faVal, OLLAMA_NUM_PARALLEL=$NumParallel, OLLAMA_KV_CACHE_TYPE=$KvCacheType" -ForegroundColor DarkGray

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $ollamaCmd.Source
$psi.Arguments = 'serve'
$psi.UseShellExecute = $false
$psi.CreateNoWindow = (-not $Foreground)

$psi.EnvironmentVariables['OLLAMA_HOST'] = "127.0.0.1:$Port"
$psi.EnvironmentVariables['OLLAMA_VULKAN'] = '1'
$psi.EnvironmentVariables['GGML_VK_VISIBLE_DEVICES'] = "$selectedVkIndex"
$psi.EnvironmentVariables['CUDA_VISIBLE_DEVICES'] = '-1'
$psi.EnvironmentVariables['HIP_VISIBLE_DEVICES'] = '-1'
$psi.EnvironmentVariables['ROCR_VISIBLE_DEVICES'] = '-1'
$psi.EnvironmentVariables['OLLAMA_FLASH_ATTENTION'] = $faVal
$psi.EnvironmentVariables['OLLAMA_KV_CACHE_TYPE'] = $KvCacheType
$psi.EnvironmentVariables['OLLAMA_NUM_PARALLEL'] = "$NumParallel"

$proc = [System.Diagnostics.Process]::Start($psi)
if ($Foreground) {
    $proc.WaitForExit()
    exit $proc.ExitCode
}

$deadline = (Get-Date).AddSeconds(15)
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Milliseconds 350
    if ($proc.HasExited) {
        throw "eGPU Ollama process exited unexpectedly with code $($proc.ExitCode)."
    }
    $check = Test-OllamaEndpoint -BaseUrl $egpuUrl -TimeoutSec 1
    if ($check.Reachable) {
        Write-Host "[egpu] Secondary Ollama ready at $egpuUrl (PID $($proc.Id), $($check.ModelCount) models)." -ForegroundColor Green
        if ($Port -eq 11435) {
            Write-Host "[egpu] Commit hooks & .\mod.ps1 pr will auto-discover $egpuUrl in dual-GPU peer mode." -ForegroundColor DarkGray
        } else {
            Write-Host "[egpu] Set `$env:AI_SECONDARY_OLLAMA_HOST = '$egpuUrl' so commit/PR scripts use this custom port." -ForegroundColor Yellow
        }
        exit 0
    }
}

Write-Host "[egpu] Warning: Started PID $($proc.Id), but $egpuUrl did not respond within 15s." -ForegroundColor Yellow
exit 1
