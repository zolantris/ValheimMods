$ErrorActionPreference = 'Stop'

$ScriptPath = Join-Path (Split-Path $PSScriptRoot -Parent) 'optimize-glb.ps1'
. $ScriptPath

$script:Passed = 0
$script:Failed = 0

function Assert-Equal {
    param($Actual, $Expected, [string]$Message)
    if ($Actual -eq $Expected) {
        $script:Passed++
    }
    else {
        $script:Failed++
        Write-Host "FAIL: $Message (expected '$Expected', got '$Actual')" -ForegroundColor Red
    }
}

function Assert-True {
    param([bool]$Condition, [string]$Message)
    if ($Condition) {
        $script:Passed++
    }
    else {
        $script:Failed++
        Write-Host "FAIL: $Message" -ForegroundColor Red
    }
}

# 1. Verify positional parameter metadata
$cmd = Get-Command -Name $ScriptPath
$pInput = $cmd.Parameters['InputFolder']
$pTexSize = $cmd.Parameters['TextureSize']
$pOut = $cmd.Parameters['OutputFolder']

$posInput = ($pInput.Attributes | Where-Object { $_ -is [System.Management.Automation.ParameterAttribute] } | Select-Object -First 1).Position
$posTexSize = ($pTexSize.Attributes | Where-Object { $_ -is [System.Management.Automation.ParameterAttribute] } | Select-Object -First 1).Position
$posOut = ($pOut.Attributes | Where-Object { $_ -is [System.Management.Automation.ParameterAttribute] } | Select-Object -First 1).Position

Assert-Equal $posInput 0 'InputFolder should be Position 0'
Assert-Equal $posTexSize 1 'TextureSize should be Position 1'
Assert-Equal $pTexSize.ParameterType ([int]) 'TextureSize should be [int]'
Assert-Equal $posOut 2 'OutputFolder should be Position 2'
Assert-Equal $pOut.ParameterType ([string]) 'OutputFolder should be [string]'

# 2. Verify Build-GltfTransformArgs
$argsDefault = Build-GltfTransformArgs -InputFile 'in.glb' -OutputFile 'out.glb' -TextureSize 512 -TextureCompress 'auto'
Assert-Equal ($argsDefault -join ' ') 'optimize in.glb out.glb --texture-compress auto --texture-size 512 --compress quantize' 'Default args should use quantize and texture-size 512'

$argsDraco = Build-GltfTransformArgs -InputFile 'in.glb' -OutputFile 'out.glb' -TextureSize 512 -TextureCompress 'jpeg' -UseDraco
Assert-Equal ($argsDraco -join ' ') 'optimize in.glb out.glb --texture-compress jpeg --texture-size 512 --compress draco' 'Draco args should use draco and jpeg'

$argsKeep = Build-GltfTransformArgs -InputFile 'in.glb' -OutputFile 'out.glb' -TextureSize 512 -TextureCompress 'auto' -KeepTopology -SimplifyRatio 0.5 -SimplifyError 0.002
Assert-Equal ($argsKeep -join ' ') 'optimize in.glb out.glb --texture-compress auto --texture-size 512 --compress quantize --simplify false --no-join --no-flatten' 'KeepTopology should suppress simplify ratio/error'

$argsSimplify = Build-GltfTransformArgs -InputFile 'in.glb' -OutputFile 'out.glb' -TextureSize 512 -TextureCompress 'auto' -SimplifyRatio 0.5 -SimplifyError 0.002
Assert-Equal ($argsSimplify -join ' ') 'optimize in.glb out.glb --texture-compress auto --texture-size 512 --compress quantize --simplify-ratio 0.5 --simplify-error 0.002' 'Simplify ratio and error should use invariant formatting'

# 3. Verify Resolve-OptimizeTargets
$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("optimize-glb-test-" + [guid]::NewGuid().ToString('N'))
$origLocation = (Get-Location).Path
$origPath = $env:PATH

try {
    $optDir = Join-Path $tempRoot 'optimized'
    $optV2Dir = Join-Path $tempRoot 'optimized-v2'
    $relOutDir = Join-Path $tempRoot 'custom-out'
    New-Item -ItemType Directory -Force -Path $optDir, $optV2Dir, $relOutDir | Out-Null

    $rootGlb = Join-Path $tempRoot 'wheel.glb'
    $optGlb = Join-Path $optDir 'wheel.glb'
    $optV2Glb = Join-Path $optV2Dir 'wheel2.glb'
    $relOutGlb = Join-Path $relOutDir 'already.glb'
    [System.IO.File]::WriteAllText($rootGlb, 'dummy')
    [System.IO.File]::WriteAllText($optGlb, 'dummy')
    [System.IO.File]::WriteAllText($optV2Glb, 'dummy')
    [System.IO.File]::WriteAllText($relOutGlb, 'dummy')

    $resDir = Resolve-OptimizeTargets -InputPath $tempRoot -Recurse
    Assert-Equal $resDir.ResolvedOutput ([System.IO.Path]::GetFullPath($optDir)) 'Default output folder should be <input>\optimized'
    $relPaths = @($resDir.Targets | ForEach-Object { $_.RelativePath } | Sort-Object)
    Assert-Equal ($relPaths -join ',') 'custom-out\already.glb,optimized-v2\wheel2.glb,wheel.glb' 'Should skip optimized\ but not optimized-v2\'

    # Relative OutputFolder excludes files inside it
    Set-Location -LiteralPath $tempRoot
    $resRel = Resolve-OptimizeTargets -InputPath '.' -OutputFolder '.\custom-out' -Recurse
    Assert-Equal $resRel.ResolvedOutput ([System.IO.Path]::GetFullPath($relOutDir)) 'Relative OutputFolder should resolve cleanly'
    $relPaths2 = @($resRel.Targets | ForEach-Object { $_.RelativePath })
    Assert-True (-not ($relPaths2 -contains 'custom-out\already.glb')) 'Should exclude files inside relative OutputFolder'

    # Single .glb file input
    $resSingle = Resolve-OptimizeTargets -InputPath $rootGlb
    Assert-Equal $resSingle.Targets.Count 1 'Single file input should return 1 target'
    Assert-Equal $resSingle.Targets[0].RelativePath 'wheel.glb' 'Single file target RelativePath should be filename'
    Assert-Equal $resSingle.Targets[0].OutFile ([System.IO.Path]::GetFullPath((Join-Path $optDir 'wheel.glb'))) 'Single file output should be <parent>\optimized\<file>'

    # 4. Verify Get-GlbStats on real repo GLB
    $repoRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
    $sampleRealGlb = Join-Path $repoRoot 'src\ValheimRAFT.Unity\Assets\ValheimVehicles\Prefabs\HarnessSystem\player_harness.glb'
    $stats = Get-GlbStats -Path $sampleRealGlb
    Assert-True ($null -ne $stats) 'Get-GlbStats should parse player_harness.glb'
    if ($null -ne $stats) {
        Assert-Equal $stats.MaxTextureDim 512 'player_harness.glb MaxTextureDim should be 512'
        Assert-Equal $stats.ImageCount 3 'player_harness.glb ImageCount should be 3'
        Assert-True ($stats.Triangles -gt 7000) 'player_harness.glb Triangles should be > 7000'
        Assert-True ($stats.ImageBytes -gt 1500000) 'player_harness.glb ImageBytes should be > 1500000'
        Assert-True ($stats.GeomBytes -gt 100000) 'player_harness.glb GeomBytes should be > 100000'
    }

    # 5. End-to-end CLI tests with mock gltf-transform.cmd
    $shimDir = Join-Path $tempRoot 'shim'
    $e2eDir = Join-Path $tempRoot 'e2e'
    $cwdDir = Join-Path $tempRoot 'cwd'
    New-Item -ItemType Directory -Force -Path $shimDir, $e2eDir, $cwdDir | Out-Null

    $e2eSample = Join-Path $e2eDir 'sample.glb'
    [System.IO.File]::WriteAllText($e2eSample, 'source-bytes')

    $argsLog = Join-Path $tempRoot 'mock-args.log'
    $mockExitEnv = 'MOCK_GLTF_EXIT'
    $mockCmd = @"
@echo off
echo %*>>"$argsLog"
if defined $mockExitEnv (
    if not "%$mockExitEnv%"=="0" exit /b %$mockExitEnv%
)
copy /y "%~2" "%~3" >nul
exit /b 0
"@
    [System.IO.File]::WriteAllText((Join-Path $shimDir 'gltf-transform.cmd'), $mockCmd)

    $env:PATH = "$shimDir;$origPath"
    Set-Location -LiteralPath $cwdDir

    # 5a. Positional args: <dir> 512
    $env:MOCK_GLTF_EXIT = '0'
    $out5a = & powershell -NoProfile -ExecutionPolicy Bypass -File $ScriptPath $e2eDir 512 2>&1
    $exit5a = $LASTEXITCODE
    Assert-Equal $exit5a 0 'CLI invocation with <dir> 512 should succeed'
    $logged5a = [System.IO.File]::ReadAllText($argsLog)
    Assert-True ($logged5a -match '--texture-size\s+512') 'Mock gltf-transform should receive --texture-size 512'
    Assert-True ($logged5a -match '--compress\s+quantize') 'Mock gltf-transform should receive --compress quantize'
    Assert-True (Test-Path -LiteralPath (Join-Path $e2eDir 'optimized\sample.glb')) 'Output should be written to <dir>\optimized\sample.glb'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $cwdDir '512'))) 'Should NOT create a .\512 directory'

    # 5b. Backwards-compatible -NoDraco switch
    Remove-Item -LiteralPath $argsLog -Force
    $out5b = & powershell -NoProfile -ExecutionPolicy Bypass -File $ScriptPath $e2eDir 512 -NoDraco 2>&1
    $exit5b = $LASTEXITCODE
    Assert-Equal $exit5b 0 'CLI invocation with -NoDraco should succeed'
    $logged5b = [System.IO.File]::ReadAllText($argsLog)
    Assert-True ($logged5b -match '--compress\s+quantize') '-NoDraco should emit --compress quantize'

    # 5c. Failing mock with stale output file already present
    $env:MOCK_GLTF_EXIT = '1'
    $out5c = (& powershell -NoProfile -ExecutionPolicy Bypass -File $ScriptPath $e2eDir 512 2>&1 | Out-String)
    $exit5c = $LASTEXITCODE
    Assert-True ($exit5c -ne 0) 'CLI should return non-zero exit code when gltf-transform fails even with stale output'
    Assert-True ($out5c -match 'Failed to optimize') 'CLI should print Failed to optimize when gltf-transform fails'
}
finally {
    Remove-Item Env:MOCK_GLTF_EXIT -ErrorAction SilentlyContinue
    $env:PATH = $origPath
    Set-Location -LiteralPath $origLocation
    if (Test-Path -LiteralPath $tempRoot) {
        Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Host "Results: $($script:Passed) passed, $($script:Failed) failed"
if ($script:Failed -gt 0) {
    exit 1
}
