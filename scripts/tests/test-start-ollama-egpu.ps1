$ErrorActionPreference = 'Stop'

. (Join-Path (Split-Path $PSScriptRoot -Parent) 'start-ollama-egpu.ps1')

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

$vkDualNvidia = @(
    [PSCustomObject]@{ Index = 0; Name = 'NVIDIA GeForce RTX 5080'; DeviceType = 'PHYSICAL_DEVICE_TYPE_DISCRETE_GPU'; VendorId = '0x10de' },
    [PSCustomObject]@{ Index = 1; Name = 'AMD Radeon(TM) Graphics'; DeviceType = 'PHYSICAL_DEVICE_TYPE_INTEGRATED_GPU'; VendorId = '0x1002' },
    [PSCustomObject]@{ Index = 2; Name = 'NVIDIA GeForce RTX 3090 Ti'; DeviceType = 'PHYSICAL_DEVICE_TYPE_DISCRETE_GPU'; VendorId = '0x10de' }
)
$nvDualNvidia = @(
    [PSCustomObject]@{ Index = 0; Name = 'NVIDIA GeForce RTX 5080'; Uuid = 'GPU-5080-UUID'; MemoryMb = 16303; PciBusId = '0000:01:00.0' },
    [PSCustomObject]@{ Index = 1; Name = 'NVIDIA GeForce RTX 3090 Ti'; Uuid = 'GPU-3090TI-UUID'; MemoryMb = 24564; PciBusId = '0000:09:00.0' }
)
$tierDualNvidia = [PSCustomObject]@{
    primaryGpu   = [PSCustomObject]@{ Index = 0; Name = 'NVIDIA GeForce RTX 5080'; Vendor = 'NVIDIA'; IsDiscrete = $true }
    secondaryGpu = [PSCustomObject]@{ Index = 1; Name = 'NVIDIA GeForce RTX 3090 Ti'; Vendor = 'NVIDIA'; IsDiscrete = $true }
}

# 1. Dual NVIDIA auto-detect picks RTX 3090 Ti over CUDA by UUID
$r1 = Resolve-SecondaryGpuTarget -VulkanDevices $vkDualNvidia -NvidiaDevices $nvDualNvidia -TierInventory $tierDualNvidia
Assert-Equal $r1.Backend 'cuda' 'Dual NVIDIA auto should use CUDA'
Assert-Equal $r1.DeviceId 'GPU-3090TI-UUID' 'Dual NVIDIA auto should pin 3090 Ti by UUID'
Assert-Equal $r1.Name 'NVIDIA GeForce RTX 3090 Ti' 'Dual NVIDIA auto should select 3090 Ti'

# 2. Dual NVIDIA with -Backend vulkan picks RTX 3090 Ti via Vulkan GPU2
$r2 = Resolve-SecondaryGpuTarget -VulkanDevices $vkDualNvidia -NvidiaDevices $nvDualNvidia -TierInventory $tierDualNvidia -Backend vulkan
Assert-Equal $r2.Backend 'vulkan' 'Explicit -Backend vulkan should use Vulkan'
Assert-Equal $r2.VulkanIndex 2 'Explicit -Backend vulkan should select VK GPU2'
Assert-Equal $r2.Name 'NVIDIA GeForce RTX 3090 Ti' 'Explicit -Backend vulkan should select 3090 Ti'

# 3. Dual NVIDIA without tier inventory falls back to second discrete GPU via CUDA
$r3 = Resolve-SecondaryGpuTarget -VulkanDevices $vkDualNvidia -NvidiaDevices $nvDualNvidia
Assert-Equal $r3.Backend 'cuda' 'Fallback dual NVIDIA should use CUDA'
Assert-Equal $r3.DeviceId 'GPU-3090TI-UUID' 'Fallback dual NVIDIA should pin 3090 Ti UUID'

# 4. NVIDIA primary + AMD Radeon VII eGPU picks Radeon VII via Vulkan
$vkNvidiaAndAmd = @(
    [PSCustomObject]@{ Index = 0; Name = 'NVIDIA GeForce RTX 5080'; DeviceType = 'PHYSICAL_DEVICE_TYPE_DISCRETE_GPU'; VendorId = '0x10de' },
    [PSCustomObject]@{ Index = 1; Name = 'AMD Radeon(TM) Graphics'; DeviceType = 'PHYSICAL_DEVICE_TYPE_INTEGRATED_GPU'; VendorId = '0x1002' },
    [PSCustomObject]@{ Index = 2; Name = 'AMD Radeon VII'; DeviceType = 'PHYSICAL_DEVICE_TYPE_DISCRETE_GPU'; VendorId = '0x1002' }
)
$nvSingle = @($nvDualNvidia[0])
$tierNvidiaAndAmd = [PSCustomObject]@{
    primaryGpu   = [PSCustomObject]@{ Index = 0; Name = 'NVIDIA GeForce RTX 5080'; Vendor = 'NVIDIA'; IsDiscrete = $true }
    secondaryGpu = [PSCustomObject]@{ Index = 1; Name = 'AMD Radeon VII'; Vendor = 'AMD'; IsDiscrete = $true }
}
$r4 = Resolve-SecondaryGpuTarget -VulkanDevices $vkNvidiaAndAmd -NvidiaDevices $nvSingle -TierInventory $tierNvidiaAndAmd
Assert-Equal $r4.Backend 'vulkan' 'AMD eGPU should use Vulkan'
Assert-Equal $r4.VulkanIndex 2 'AMD eGPU should select VK GPU2'
Assert-Equal $r4.Name 'AMD Radeon VII' 'AMD eGPU should select Radeon VII'

# 5. Explicit -GpuFilter matches NVIDIA GPU via CUDA
$r5 = Resolve-SecondaryGpuTarget -VulkanDevices $vkDualNvidia -NvidiaDevices $nvDualNvidia -GpuFilter '3090 Ti'
Assert-Equal $r5.Backend 'cuda' '-GpuFilter 3090 Ti should use CUDA'
Assert-Equal $r5.DeviceId 'GPU-3090TI-UUID' '-GpuFilter 3090 Ti should pin 3090 Ti UUID'

# 6. Explicit -CudaDevice and -VulkanIndex overrides
$r6 = Resolve-SecondaryGpuTarget -VulkanDevices $vkDualNvidia -NvidiaDevices $nvDualNvidia -CudaDevice '1'
Assert-Equal $r6.Backend 'cuda' '-CudaDevice 1 should use CUDA'
Assert-Equal $r6.DeviceId 'GPU-3090TI-UUID' '-CudaDevice 1 should resolve to UUID'

$r7 = Resolve-SecondaryGpuTarget -VulkanDevices $vkDualNvidia -NvidiaDevices $nvDualNvidia -VulkanIndex 2
Assert-Equal $r7.Backend 'vulkan' '-VulkanIndex 2 should use Vulkan'
Assert-Equal $r7.VulkanIndex 2 '-VulkanIndex 2 should preserve index'

# 7. Single discrete GPU throws clear vendor-agnostic error
$vkSingle = @($vkDualNvidia[0], $vkDualNvidia[1])
Assert-Throws {
    Resolve-SecondaryGpuTarget -VulkanDevices $vkSingle -NvidiaDevices $nvSingle
} 'Could not find a secondary discrete GPU / eGPU' 'Single discrete GPU should throw clear error'

# 8. Resolve-PrimaryNvidiaTarget pins RTX 5080 on dual-NVIDIA setups and returns null on single-NVIDIA
$p1 = Resolve-PrimaryNvidiaTarget -NvidiaDevices $nvDualNvidia -TierInventory $tierDualNvidia -SecondaryDeviceId 'GPU-3090TI-UUID'
Assert-Equal $p1.DeviceId 'GPU-5080-UUID' 'Dual NVIDIA primary target should pin RTX 5080 UUID'
Assert-Equal $p1.Name 'NVIDIA GeForce RTX 5080' 'Dual NVIDIA primary target should select RTX 5080'

$p2 = Resolve-PrimaryNvidiaTarget -NvidiaDevices $nvSingle -TierInventory $tierNvidiaAndAmd -SecondaryDeviceId '2'
Assert-Equal $p2 $null 'Single NVIDIA + AMD should not require primary NVIDIA repinning'

# 9. Resolve-PreferredLanBindHost prefers Ethernet w/ gateway over Wi-Fi, honors explicit overrides, and falls back to 127.0.0.1
$lanMix = @(
    [PSCustomObject]@{ Name = 'Wi-Fi'; Type = 'Wireless80211'; IpAddress = '100.13.37.101'; HasGateway = $true }
    [PSCustomObject]@{ Name = 'Ethernet'; Type = 'Ethernet'; IpAddress = '100.13.37.62'; HasGateway = $true }
)
Assert-Equal (Resolve-PreferredLanBindHost -RequestedBindHost 'auto' -Candidates $lanMix) '100.13.37.62' 'Auto bind host should prefer Ethernet with gateway over Wi-Fi'

$wifiOnly = @(
    [PSCustomObject]@{ Name = 'Wi-Fi'; Type = 'Wireless80211'; IpAddress = '100.13.37.54'; HasGateway = $true }
)
Assert-Equal (Resolve-PreferredLanBindHost -RequestedBindHost 'auto' -Candidates $wifiOnly) '100.13.37.54' 'Auto bind host should fall back to Wi-Fi when Ethernet is unavailable'
Assert-Equal (Resolve-PreferredLanBindHost -RequestedBindHost 'auto' -Candidates @()) '127.0.0.1' 'Auto bind host should fall back to 127.0.0.1 when no active LAN IPv4 exists'
Assert-Equal (Resolve-PreferredLanBindHost -RequestedBindHost '127.0.0.1' -Candidates $lanMix) '127.0.0.1' 'Explicit -BindHost should override auto-detection'
Assert-Equal (Resolve-PreferredLanBindHost -RequestedBindHost '0.0.0.0' -Candidates $lanMix) '0.0.0.0' 'Explicit 0.0.0.0 should override auto-detection'

Write-Host "start-ollama-egpu tests: $($script:Passed) passed, $($script:Failed) failed" -ForegroundColor $(if ($script:Failed -eq 0) { 'Green' } else { 'Red' })
if ($script:Failed -gt 0) { exit 1 }
