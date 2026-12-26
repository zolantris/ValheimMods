<#
.SYNOPSIS
    Starts, checks, or stops a secondary Ollama server pinned to a secondary discrete GPU / eGPU (NVIDIA via CUDA, AMD/Intel via Vulkan).
.DESCRIPTION
    On multi-GPU Windows machines (e.g. RTX 5080 primary + RTX 3090 Ti OCuLink eGPU, or RTX 5080 + AMD Radeon VII eGPU),
    the default Ollama service on 127.0.0.1:11434 runs as the primary endpoint.
    This helper dynamically detects the secondary discrete GPU (respecting `ai-ollama-tier.ts gpu-info`,
    `AI_PRIMARY_GPU`, and `AI_SECONDARY_GPU`) and launches a second `ollama serve` on 127.0.0.1:11435:
      - NVIDIA secondary GPUs default to native CUDA pinned by GPU UUID (`CUDA_VISIBLE_DEVICES=GPU-...`).
      - AMD / Intel secondary GPUs default to Vulkan (`OLLAMA_VULKAN=1`, `GGML_VK_VISIBLE_DEVICES=<idx>`).

    Once running on port 11435, `scripts/ai-ollama-tier.ts` (used by `.githooks/prepare-commit-msg`,
    `scripts/ai-commit-msg.ts`, `scripts/create-pr.ts`, and `scripts/ai-changelog.ts`) automatically
    discovers it for dual-GPU peer parallel map-reduce and VRAM-aware failover.
.EXAMPLE
    .\mod.ps1 egpu
    .\mod.ps1 egpu -Status
    .\mod.ps1 egpu -Stop
    .\mod.ps1 egpu -GpuFilter "3090 Ti"
    .\mod.ps1 egpu -Backend vulkan -VulkanIndex 2
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [int]$Port = 11435,

    [Parameter(Mandatory = $false)]
    [string]$BindHost = 'auto',

    [Parameter(Mandatory = $false)]
    [string]$GpuFilter = '',

    [Parameter(Mandatory = $false)]
    [ValidateSet('auto', 'cuda', 'vulkan')]
    [string]$Backend = 'auto',

    [Parameter(Mandatory = $false)]
    [string]$CudaDevice = '',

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
    [switch]$Foreground,

    [Parameter(Mandatory = $false)]
    [switch]$SkipPinPrimary,

    [Parameter(Mandatory = $false)]
    [Alias('h')]
    [switch]$Help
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

function Get-NvidiaCudaDevices {
    $smiCmd = Get-Command nvidia-smi -ErrorAction SilentlyContinue
    if (-not $smiCmd) {
        return @()
    }

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $smiCmd.Source
    $psi.Arguments = '--query-gpu=index,name,uuid,memory.total,pci.bus_id --format=csv,noheader,nounits'
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $proc = [System.Diagnostics.Process]::Start($psi)
    $stdout = $proc.StandardOutput.ReadToEnd()
    $null = $proc.StandardError.ReadToEnd()
    $proc.WaitForExit()
    if ($proc.ExitCode -ne 0 -or [string]::IsNullOrWhiteSpace($stdout)) {
        return @()
    }

    $devices = New-Object System.Collections.Generic.List[object]
    foreach ($line in ($stdout -split "\r?\n")) {
        $trimmed = $line.Trim()
        if ([string]::IsNullOrWhiteSpace($trimmed)) { continue }
        $parts = $trimmed -split ',\s*'
        if ($parts.Count -lt 3) { continue }
        $idx = 0
        if (-not [int]::TryParse($parts[0].Trim(), [ref]$idx)) { continue }
        $memMb = 0.0
        if ($parts.Count -ge 4) { [void][double]::TryParse($parts[3].Trim(), [ref]$memMb) }
        $pciBus = if ($parts.Count -ge 5) { $parts[4].Trim() } else { '' }
        $devices.Add([PSCustomObject]@{
            Index     = $idx
            Name      = $parts[1].Trim()
            Uuid      = $parts[2].Trim()
            MemoryMb  = $memMb
            PciBusId  = $pciBus
        })
    }
    return $devices.ToArray()
}

function Get-TierGpuInventory {
    $tierScript = Join-Path $PSScriptRoot 'ai-ollama-tier.ts'
    if (-not (Test-Path $tierScript)) { return $null }
    if (-not (Get-Command node -ErrorAction SilentlyContinue)) { return $null }
    try {
        $json = '{}' | & node $tierScript gpu-info 2>$null
        if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($json)) {
            return ($json | ConvertFrom-Json)
        }
    } catch {}
    return $null
}

function Find-MatchingNvidiaDevice {
    param(
        [object[]]$NvidiaDevices,
        [string]$TargetName,
        [int]$PreferredIndex = -1
    )
    $nvList = @($NvidiaDevices)
    if ($nvList.Count -eq 0) { return $null }

    $nameMatches = @($nvList | Where-Object {
        -not [string]::IsNullOrWhiteSpace($TargetName) -and
        $_.Name -ieq $TargetName
    })
    if ($nameMatches.Count -eq 1) { return $nameMatches[0] }
    if ($nameMatches.Count -gt 1) {
        if ($PreferredIndex -ge 0) {
            $byIdx = $nameMatches | Where-Object { $_.Index -eq $PreferredIndex } | Select-Object -First 1
            if ($null -ne $byIdx) { return $byIdx }
        }
        return $nameMatches[-1]
    }

    if (-not [string]::IsNullOrWhiteSpace($TargetName)) {
        $escaped = [regex]::Escape($TargetName)
        $partial = $nvList | Where-Object { $_.Name -match $escaped } | Select-Object -First 1
        if ($null -ne $partial) { return $partial }
    }

    if ($PreferredIndex -ge 0) {
        $byIdx = $nvList | Where-Object { $_.Index -eq $PreferredIndex } | Select-Object -First 1
        if ($null -ne $byIdx) { return $byIdx }
    }

    return $null
}

function Resolve-SecondaryGpuTarget {
    param(
        [object[]]$VulkanDevices = @(),
        [object[]]$NvidiaDevices = @(),
        [object]$TierInventory = $null,
        [string]$GpuFilter = '',
        [string]$Backend = 'auto',
        [string]$CudaDevice = '',
        [int]$VulkanIndex = -1
    )

    $vkList = @($VulkanDevices)
    $nvList = @($NvidiaDevices)
    $discreteVk = @($vkList | Where-Object { $_.DeviceType -eq 'PHYSICAL_DEVICE_TYPE_DISCRETE_GPU' })

    # 1. Explicit -CudaDevice override
    if (-not [string]::IsNullOrWhiteSpace($CudaDevice)) {
        $nvMatch = $nvList | Where-Object {
            "$($_.Index)" -eq $CudaDevice -or $_.Uuid -ieq $CudaDevice
        } | Select-Object -First 1
        $resolvedName = if ($null -ne $nvMatch) { $nvMatch.Name } else { "CUDA GPU $CudaDevice" }
        $resolvedId = if ($null -ne $nvMatch -and -not [string]::IsNullOrWhiteSpace($nvMatch.Uuid)) { $nvMatch.Uuid } else { $CudaDevice }
        return [PSCustomObject]@{
            Backend     = 'cuda'
            DeviceId    = $resolvedId
            VulkanIndex = -1
            Name        = $resolvedName
            Vendor      = 'NVIDIA'
        }
    }

    # 2. Explicit -VulkanIndex override
    if ($VulkanIndex -ge 0) {
        $vkMatch = $vkList | Where-Object { $_.Index -eq $VulkanIndex } | Select-Object -First 1
        $resolvedName = if ($null -ne $vkMatch -and -not [string]::IsNullOrWhiteSpace($vkMatch.Name)) { $vkMatch.Name } else { "Vulkan GPU $VulkanIndex" }
        $resolvedVendor = if ($null -ne $vkMatch -and $vkMatch.VendorId -ieq '0x10de') { 'NVIDIA' } elseif ($null -ne $vkMatch -and $vkMatch.VendorId -ieq '0x1002') { 'AMD' } else { 'Vulkan' }
        return [PSCustomObject]@{
            Backend     = 'vulkan'
            DeviceId    = "$VulkanIndex"
            VulkanIndex = $VulkanIndex
            Name        = $resolvedName
            Vendor      = $resolvedVendor
        }
    }

    # 3. Explicit -GpuFilter regex override
    if (-not [string]::IsNullOrWhiteSpace($GpuFilter)) {
        if ($Backend -ne 'vulkan') {
            $nvMatch = $nvList | Where-Object { $_.Name -match $GpuFilter } | Select-Object -First 1
            if ($null -ne $nvMatch) {
                $cudaId = if (-not [string]::IsNullOrWhiteSpace($nvMatch.Uuid)) { $nvMatch.Uuid } else { "$($nvMatch.Index)" }
                return [PSCustomObject]@{
                    Backend     = 'cuda'
                    DeviceId    = $cudaId
                    VulkanIndex = -1
                    Name        = $nvMatch.Name
                    Vendor      = 'NVIDIA'
                }
            }
        }

        $vkMatch = $discreteVk | Where-Object { $_.Name -match $GpuFilter } | Select-Object -First 1
        if ($null -eq $vkMatch) {
            $vkMatch = $vkList | Where-Object { $_.Name -match $GpuFilter } | Select-Object -First 1
        }
        if ($null -ne $vkMatch) {
            if ($Backend -ne 'vulkan' -and $vkMatch.VendorId -ieq '0x10de') {
                $nvMatch = Find-MatchingNvidiaDevice -NvidiaDevices $nvList -TargetName $vkMatch.Name
                if ($null -ne $nvMatch) {
                    $cudaId = if (-not [string]::IsNullOrWhiteSpace($nvMatch.Uuid)) { $nvMatch.Uuid } else { "$($nvMatch.Index)" }
                    return [PSCustomObject]@{
                        Backend     = 'cuda'
                        DeviceId    = $cudaId
                        VulkanIndex = -1
                        Name        = $nvMatch.Name
                        Vendor      = 'NVIDIA'
                    }
                }
            }
            if ($Backend -eq 'cuda') {
                throw "Matched '$($vkMatch.Name)' via Vulkan, but -Backend cuda was requested and no matching NVIDIA CUDA device was found."
            }
            return [PSCustomObject]@{
                Backend     = 'vulkan'
                DeviceId    = "$($vkMatch.Index)"
                VulkanIndex = $vkMatch.Index
                Name        = $vkMatch.Name
                Vendor      = if ($vkMatch.VendorId -ieq '0x10de') { 'NVIDIA' } elseif ($vkMatch.VendorId -ieq '0x1002') { 'AMD' } else { 'Vulkan' }
            }
        }

        $detected = Format-DetectedGpuSummary -VulkanDevices $vkList -NvidiaDevices $nvList
        throw "Could not find any GPU matching '$GpuFilter'. Detected: $detected. Pass -GpuFilter, -CudaDevice, or -VulkanIndex explicitly."
    }

    # 4. Dynamic auto-detection aligned with ai-ollama-tier.ts secondaryGpu
    $tierSecondary = if ($null -ne $TierInventory) { $TierInventory.secondaryGpu } else { $null }
    if ($null -ne $tierSecondary -and $tierSecondary.IsDiscrete -eq $true) {
        $secName = [string]$tierSecondary.Name
        $secVendor = [string]$tierSecondary.Vendor
        $secIdx = if ($null -ne $tierSecondary.Index) { [int]$tierSecondary.Index } else { -1 }

        if ($secVendor -ieq 'NVIDIA' -and $Backend -ne 'vulkan') {
            $nvMatch = Find-MatchingNvidiaDevice -NvidiaDevices $nvList -TargetName $secName -PreferredIndex $secIdx
            if ($null -ne $nvMatch) {
                $cudaId = if (-not [string]::IsNullOrWhiteSpace($nvMatch.Uuid)) { $nvMatch.Uuid } else { "$($nvMatch.Index)" }
                return [PSCustomObject]@{
                    Backend     = 'cuda'
                    DeviceId    = $cudaId
                    VulkanIndex = -1
                    Name        = $nvMatch.Name
                    Vendor      = 'NVIDIA'
                }
            }
        }

        $vkMatch = $discreteVk | Where-Object { $_.Name -ieq $secName } | Select-Object -Last 1
        if ($null -eq $vkMatch -and -not [string]::IsNullOrWhiteSpace($secName)) {
            $escaped = [regex]::Escape($secName)
            $vkMatch = $discreteVk | Where-Object { $_.Name -match $escaped } | Select-Object -Last 1
        }
        if ($null -ne $vkMatch) {
            if ($Backend -eq 'cuda') {
                throw "Secondary GPU '$($vkMatch.Name)' is not an NVIDIA CUDA device, but -Backend cuda was requested."
            }
            return [PSCustomObject]@{
                Backend     = 'vulkan'
                DeviceId    = "$($vkMatch.Index)"
                VulkanIndex = $vkMatch.Index
                Name        = $vkMatch.Name
                Vendor      = if (-not [string]::IsNullOrWhiteSpace($secVendor)) { $secVendor } else { 'Vulkan' }
            }
        }
    }

    # 5. Fallback dynamic detection: pick the second discrete GPU from Vulkan or NVIDIA
    if ($discreteVk.Count -ge 2) {
        $vkSec = $discreteVk[1]
        if ($Backend -ne 'vulkan' -and $vkSec.VendorId -ieq '0x10de') {
            $nvMatch = Find-MatchingNvidiaDevice -NvidiaDevices $nvList -TargetName $vkSec.Name
            if ($null -ne $nvMatch) {
                $cudaId = if (-not [string]::IsNullOrWhiteSpace($nvMatch.Uuid)) { $nvMatch.Uuid } else { "$($nvMatch.Index)" }
                return [PSCustomObject]@{
                    Backend     = 'cuda'
                    DeviceId    = $cudaId
                    VulkanIndex = -1
                    Name        = $nvMatch.Name
                    Vendor      = 'NVIDIA'
                }
            }
        }
        if ($Backend -eq 'cuda') {
            throw "Detected secondary discrete GPU '$($vkSec.Name)' via Vulkan, but -Backend cuda was requested and no matching NVIDIA CUDA device was found."
        }
        return [PSCustomObject]@{
            Backend     = 'vulkan'
            DeviceId    = "$($vkSec.Index)"
            VulkanIndex = $vkSec.Index
            Name        = $vkSec.Name
            Vendor      = if ($vkSec.VendorId -ieq '0x10de') { 'NVIDIA' } elseif ($vkSec.VendorId -ieq '0x1002') { 'AMD' } else { 'Vulkan' }
        }
    }

    if ($nvList.Count -ge 2 -and $Backend -ne 'vulkan') {
        $nvSec = $nvList[1]
        $cudaId = if (-not [string]::IsNullOrWhiteSpace($nvSec.Uuid)) { $nvSec.Uuid } else { "$($nvSec.Index)" }
        return [PSCustomObject]@{
            Backend     = 'cuda'
            DeviceId    = $cudaId
            VulkanIndex = -1
            Name        = $nvSec.Name
            Vendor      = 'NVIDIA'
        }
    }

    $detected = Format-DetectedGpuSummary -VulkanDevices $vkList -NvidiaDevices $nvList
    throw "Could not find a secondary discrete GPU / eGPU. Detected: $detected. Connect an eGPU or pass -GpuFilter, -CudaDevice, or -VulkanIndex explicitly."
}

function Resolve-PrimaryNvidiaTarget {
    param(
        [object[]]$NvidiaDevices = @(),
        [object]$TierInventory = $null,
        [string]$SecondaryDeviceId = ''
    )
    $nvList = @($NvidiaDevices)
    if ($nvList.Count -lt 2) { return $null }

    $tierPrimary = if ($null -ne $TierInventory) { $TierInventory.primaryGpu } else { $null }
    if ($null -ne $tierPrimary -and [string]$tierPrimary.Vendor -ieq 'NVIDIA') {
        $priIdx = if ($null -ne $tierPrimary.Index) { [int]$tierPrimary.Index } else { -1 }
        $match = Find-MatchingNvidiaDevice -NvidiaDevices $nvList -TargetName ([string]$tierPrimary.Name) -PreferredIndex $priIdx
        if ($null -ne $match) {
            $cudaId = if (-not [string]::IsNullOrWhiteSpace($match.Uuid)) { $match.Uuid } else { "$($match.Index)" }
            if ([string]::IsNullOrWhiteSpace($SecondaryDeviceId) -or $cudaId -ine $SecondaryDeviceId) {
                return [PSCustomObject]@{
                    Backend  = 'cuda'
                    DeviceId = $cudaId
                    Name     = $match.Name
                    Vendor   = 'NVIDIA'
                }
            }
        }
    }

    $other = $nvList | Where-Object {
        $id = if (-not [string]::IsNullOrWhiteSpace($_.Uuid)) { $_.Uuid } else { "$($_.Index)" }
        [string]::IsNullOrWhiteSpace($SecondaryDeviceId) -or $id -ine $SecondaryDeviceId
    } | Select-Object -First 1
    if ($null -ne $other) {
        $cudaId = if (-not [string]::IsNullOrWhiteSpace($other.Uuid)) { $other.Uuid } else { "$($other.Index)" }
        return [PSCustomObject]@{
            Backend  = 'cuda'
            DeviceId = $cudaId
            Name     = $other.Name
            Vendor   = 'NVIDIA'
        }
    }
    return $null
}

function Format-DetectedGpuSummary {
    param(
        [object[]]$VulkanDevices = @(),
        [object[]]$NvidiaDevices = @()
    )
    $parts = New-Object System.Collections.Generic.List[string]
    foreach ($d in @($VulkanDevices)) {
        $parts.Add("VK GPU$($d.Index)=$($d.Name) [$($d.DeviceType)]")
    }
    if ($parts.Count -eq 0) {
        foreach ($n in @($NvidiaDevices)) {
            $parts.Add("CUDA GPU$($n.Index)=$($n.Name) [$($n.Uuid)]")
        }
    }
    if ($parts.Count -eq 0) {
        return '(none)'
    }
    return ($parts -join '; ')
}

function Get-ActiveLanCandidates {
    $candidates = New-Object System.Collections.Generic.List[object]
    try {
        $nics = [System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()
        foreach ($nic in $nics) {
            if ($nic.OperationalStatus -ne [System.Net.NetworkInformation.OperationalStatus]::Up) { continue }
            $typeStr = "$($nic.NetworkInterfaceType)"
            if ($typeStr -in @('Loopback', 'Tunnel', 'Unknown')) { continue }
            $props = $nic.GetIPProperties()
            $hasGateway = ($null -ne $props.GatewayAddresses -and @($props.GatewayAddresses | Where-Object {
                $_.Address.AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetwork -and
                $_.Address.ToString() -ne '0.0.0.0'
            }).Count -gt 0)
            foreach ($uni in $props.UnicastAddresses) {
                if ($uni.Address.AddressFamily -ne [System.Net.Sockets.AddressFamily]::InterNetwork) { continue }
                $ip = $uni.Address.ToString()
                if ($ip -like '127.*' -or $ip -like '169.254.*' -or $ip -eq '0.0.0.0') { continue }
                $candidates.Add([PSCustomObject]@{
                    Name       = $nic.Name
                    Type       = $typeStr
                    IpAddress  = $ip
                    HasGateway = $hasGateway
                })
            }
        }
    } catch {}
    return $candidates.ToArray()
}

function Resolve-PreferredLanBindHost {
    param(
        [string]$RequestedBindHost = 'auto',
        [object[]]$Candidates = @()
    )
    $trimmed = if ([string]::IsNullOrWhiteSpace($RequestedBindHost)) { 'auto' } else { $RequestedBindHost.Trim() }
    if ($trimmed -ine 'auto') {
        return $trimmed
    }

    $list = @($Candidates)
    if ($list.Count -eq 0) {
        return '127.0.0.1'
    }

    $isEthernet = { param($c) $c.Type -match 'Ethernet' }
    $isWifi = { param($c) $c.Type -match 'Wireless80211|WiFi' }

    $pick = $list | Where-Object { (& $isEthernet $_) -and $_.HasGateway } | Select-Object -First 1
    if ($null -eq $pick) {
        $pick = $list | Where-Object { (& $isWifi $_) -and $_.HasGateway } | Select-Object -First 1
    }
    if ($null -eq $pick) {
        $pick = $list | Where-Object { & $isEthernet $_ } | Select-Object -First 1
    }
    if ($null -eq $pick) {
        $pick = $list | Where-Object { & $isWifi $_ } | Select-Object -First 1
    }
    if ($null -eq $pick) {
        $pick = $list | Where-Object { $_.HasGateway } | Select-Object -First 1
    }
    if ($null -eq $pick) {
        $pick = $list[0]
    }
    return [string]$pick.IpAddress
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
    param(
        [int]$TargetPort,
        [switch]$StopTrayApp
    )
    if ($StopTrayApp) {
        $trayProcs = Get-Process -Name 'ollama app' -ErrorAction SilentlyContinue
        foreach ($tp in @($trayProcs)) {
            Stop-Process -Id $tp.Id -Force -ErrorAction SilentlyContinue
            Write-Host "[egpu] Stopped $($tp.ProcessName) (PID $($tp.Id)) so primary port $TargetPort can be pinned per-process." -ForegroundColor DarkGray
        }
    }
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

# Allow dot-sourcing for unit tests without executing CLI side effects
if ($MyInvocation.InvocationName -eq '.') {
    return
}

if ($Help) {
    Write-Host @"
Usage:
  .\scripts\start-ollama-egpu.ps1 [options]
  .\mod.ps1 egpu [start|restart|status|stop|stats|help] [options]

Options:
  -Port <n>                      Secondary Ollama port (default: 11435)
  -BindHost <auto|ip>            Bind IP for Ollama server(s) (default: auto -> active Ethernet/Wi-Fi IPv4, fallback 127.0.0.1)
  -Backend <auto|cuda|vulkan>    Compute backend (default: auto -> CUDA for NVIDIA, Vulkan for AMD/Intel)
  -GpuFilter <regex>             Select GPU by name regex (e.g. "3090 Ti", "Radeon VII")
  -CudaDevice <index|uuid>       Explicit NVIDIA CUDA device index or GPU UUID
  -VulkanIndex <n>               Explicit Vulkan physical device index (forces Vulkan)
  -NumParallel <n>               OLLAMA_NUM_PARALLEL value (default: 1)
  -KvCacheType <type>            OLLAMA_KV_CACHE_TYPE value (default: f16)
  -FlashAttention                Explicitly toggle OLLAMA_FLASH_ATTENTION (defaults to 1 on CUDA, 0 on Vulkan)
  -Status                        Show GPU inventory, CUDA/Vulkan devices, and Ollama endpoint status
  -Stop                          Stop the secondary Ollama server on the target port
  -SkipPinPrimary                On dual-NVIDIA setups, do not restart/pin primary Ollama (11434) to the primary GPU
  -Foreground                    Run ollama serve attached to the current terminal
  -Help (-h)                     Show this help message
"@
    exit 0
}

$lanCandidates = if ([string]::IsNullOrWhiteSpace($BindHost) -or $BindHost.Trim() -ieq 'auto') {
    Get-ActiveLanCandidates
} else {
    @()
}
$bindHostTrimmed = Resolve-PreferredLanBindHost -RequestedBindHost $BindHost -Candidates $lanCandidates
$probeHost = if ($bindHostTrimmed -eq '0.0.0.0') { '127.0.0.1' } else { $bindHostTrimmed }

$primaryUrl = if ($env:OLLAMA_HOST) {
    $h = $env:OLLAMA_HOST.Trim().TrimEnd('/')
    if ($h -notmatch '^https?://') { "http://$h" } else { $h }
} else {
    "http://${probeHost}:11434"
}
$egpuUrl = "http://${probeHost}:$Port"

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
    $info = Get-TierGpuInventory
    if ($null -ne $info) {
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

    $nvDevices = Get-NvidiaCudaDevices
    if ($nvDevices.Count -gt 0) {
        Write-Host "`n=== NVIDIA CUDA Devices ===" -ForegroundColor Cyan
        foreach ($n in $nvDevices) {
            Write-Host ("  CUDA GPU{0}: {1} ({2} MiB, {3}, pci={4})" -f $n.Index, $n.Name, $n.MemoryMb, $n.Uuid, $n.PciBusId)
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
$nvDevices = Get-NvidiaCudaDevices
$tierInfo = Get-TierGpuInventory

$target = Resolve-SecondaryGpuTarget `
    -VulkanDevices $vkDevices `
    -NvidiaDevices $nvDevices `
    -TierInventory $tierInfo `
    -GpuFilter $GpuFilter `
    -Backend $Backend `
    -CudaDevice $CudaDevice `
    -VulkanIndex $VulkanIndex

$faVal = if ($PSBoundParameters.ContainsKey('FlashAttention')) {
    if ($FlashAttention) { '1' } else { '0' }
} elseif ($target.Backend -eq 'cuda') {
    '1'
} else {
    '0'
}

# On dual-NVIDIA setups, an unpinned primary Ollama on 11434 automatically picks the
# highest-VRAM CUDA GPU (e.g. 24 GB 3090 Ti eGPU) and collides with secondary 11435.
# Pin 11434 per-process to the primary NVIDIA GPU (e.g. RTX 5080) without touching global env vars.
if (-not $SkipPinPrimary -and $target.Backend -eq 'cuda' -and $nvDevices.Count -ge 2 -and $primaryUrl -match '^https?://([^:/]+):(\d+)$') {
    $primaryPort = [int]$Matches[2]
    $primaryTarget = Resolve-PrimaryNvidiaTarget -NvidiaDevices $nvDevices -TierInventory $tierInfo -SecondaryDeviceId $target.DeviceId
    if ($null -ne $primaryTarget) {
        Stop-OllamaOnPort -TargetPort $primaryPort -StopTrayApp
        Start-Sleep -Milliseconds 300
        $priPsi = New-Object System.Diagnostics.ProcessStartInfo
        $priPsi.FileName = $ollamaCmd.Source
        $priPsi.Arguments = 'serve'
        $priPsi.UseShellExecute = $false
        $priPsi.CreateNoWindow = $true
        $priPsi.EnvironmentVariables['OLLAMA_HOST'] = "${bindHostTrimmed}:$primaryPort"
        $priPsi.EnvironmentVariables['OLLAMA_FLASH_ATTENTION'] = '1'
        $priPsi.EnvironmentVariables['OLLAMA_KV_CACHE_TYPE'] = $KvCacheType
        $priPsi.EnvironmentVariables['OLLAMA_NUM_PARALLEL'] = "$NumParallel"
        $priPsi.EnvironmentVariables['CUDA_VISIBLE_DEVICES'] = "$($primaryTarget.DeviceId)"
        $priPsi.EnvironmentVariables['OLLAMA_VULKAN'] = '0'
        $priPsi.EnvironmentVariables['HIP_VISIBLE_DEVICES'] = '-1'
        $priPsi.EnvironmentVariables['ROCR_VISIBLE_DEVICES'] = '-1'
        $priPsi.EnvironmentVariables.Remove('GGML_VK_VISIBLE_DEVICES')

        Write-Host "[egpu] Pinning primary Ollama on $primaryUrl to NVIDIA CUDA $($primaryTarget.DeviceId) ($($primaryTarget.Name)) per-process..." -ForegroundColor Cyan
        $priProc = [System.Diagnostics.Process]::Start($priPsi)
        $priDeadline = (Get-Date).AddSeconds(15)
        $priReady = $false
        while ((Get-Date) -lt $priDeadline) {
            Start-Sleep -Milliseconds 300
            if ($priProc.HasExited) { break }
            $priCheck = Test-OllamaEndpoint -BaseUrl $primaryUrl -TimeoutSec 1
            if ($priCheck.Reachable) {
                $priReady = $true
                Write-Host "[egpu] Primary Ollama ready at $primaryUrl (PID $($priProc.Id), pinned to $($primaryTarget.Name))." -ForegroundColor Green
                break
            }
        }
        if (-not $priReady) {
            Write-Host "[egpu] Warning: Primary Ollama on $primaryUrl did not respond within 15s." -ForegroundColor Yellow
        }
    }
}

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $ollamaCmd.Source
$psi.Arguments = 'serve'
$psi.UseShellExecute = $false
$psi.CreateNoWindow = (-not $Foreground)

$psi.EnvironmentVariables['OLLAMA_HOST'] = "${bindHostTrimmed}:$Port"
$psi.EnvironmentVariables['OLLAMA_FLASH_ATTENTION'] = $faVal
$psi.EnvironmentVariables['OLLAMA_KV_CACHE_TYPE'] = $KvCacheType
$psi.EnvironmentVariables['OLLAMA_NUM_PARALLEL'] = "$NumParallel"

if ($target.Backend -eq 'cuda') {
    Write-Host "[egpu] Starting Ollama on $egpuUrl pinned to NVIDIA CUDA $($target.DeviceId) ($($target.Name))..." -ForegroundColor Cyan
    Write-Host "[egpu] Env: CUDA_VISIBLE_DEVICES=$($target.DeviceId), OLLAMA_VULKAN=0, OLLAMA_FLASH_ATTENTION=$faVal, OLLAMA_NUM_PARALLEL=$NumParallel, OLLAMA_KV_CACHE_TYPE=$KvCacheType" -ForegroundColor DarkGray
    $psi.EnvironmentVariables['CUDA_VISIBLE_DEVICES'] = "$($target.DeviceId)"
    $psi.EnvironmentVariables['OLLAMA_VULKAN'] = '0'
    $psi.EnvironmentVariables['HIP_VISIBLE_DEVICES'] = '-1'
    $psi.EnvironmentVariables['ROCR_VISIBLE_DEVICES'] = '-1'
    $psi.EnvironmentVariables.Remove('GGML_VK_VISIBLE_DEVICES')
} else {
    Write-Host "[egpu] Starting Ollama on $egpuUrl pinned to Vulkan GPU$($target.VulkanIndex) ($($target.Name))..." -ForegroundColor Cyan
    Write-Host "[egpu] Env: OLLAMA_VULKAN=1, GGML_VK_VISIBLE_DEVICES=$($target.VulkanIndex), CUDA_VISIBLE_DEVICES=-1, OLLAMA_FLASH_ATTENTION=$faVal, OLLAMA_NUM_PARALLEL=$NumParallel, OLLAMA_KV_CACHE_TYPE=$KvCacheType" -ForegroundColor DarkGray
    $psi.EnvironmentVariables['OLLAMA_VULKAN'] = '1'
    $psi.EnvironmentVariables['GGML_VK_VISIBLE_DEVICES'] = "$($target.VulkanIndex)"
    $psi.EnvironmentVariables['CUDA_VISIBLE_DEVICES'] = '-1'
    $psi.EnvironmentVariables['HIP_VISIBLE_DEVICES'] = '-1'
    $psi.EnvironmentVariables['ROCR_VISIBLE_DEVICES'] = '-1'
}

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
