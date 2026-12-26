[CmdletBinding()]
param (
    [Parameter(Position = 0)]
    [string]$InputFolder = ".",

    [Parameter(Position = 1)]
    [ValidateRange(64, 8192)]
    [int]$TextureSize = 512,

    [Parameter(Position = 2)]
    [string]$OutputFolder = "",

    [ValidateSet("auto", "jpeg", "webp", "avif", "ktx2", "false")]
    [string]$TextureCompress = "auto",

    [switch]$Draco,

    [switch]$NoDraco,

    [switch]$KeepTopology,

    [Nullable[double]]$SimplifyRatio = $null,

    [Nullable[double]]$SimplifyError = $null,

    [switch]$Recurse
)

function Format-FileSize {
    param ([long]$Bytes)
    if ($Bytes -ge 1MB) { return "{0:N2} MB" -f ($Bytes / 1MB) }
    if ($Bytes -ge 1KB) { return "{0:N2} KB" -f ($Bytes / 1KB) }
    return "$Bytes B"
}

function Resolve-FullPathSafe {
    param (
        [Parameter(Mandatory = $true)]
        [string]$Path,
        [string]$BaseDir = (Get-Location).Path
    )

    if ([System.IO.Path]::IsPathRooted($Path)) {
        return [System.IO.Path]::GetFullPath($Path)
    }

    return [System.IO.Path]::GetFullPath((Join-Path $BaseDir $Path))
}

function Resolve-OptimizeTargets {
    param (
        [Parameter(Mandatory = $true)]
        [string]$InputPath,
        [string]$OutputFolder = "",
        [switch]$Recurse
    )

    $resolvedInput = (Resolve-Path -LiteralPath $InputPath).Path
    $isFile = Test-Path -LiteralPath $resolvedInput -PathType Leaf
    $baseDir = (Get-Location).Path

    if ($isFile) {
        $parentDir = Split-Path -Path $resolvedInput -Parent
        if ([string]::IsNullOrWhiteSpace($OutputFolder)) {
            $resolvedOutput = Resolve-FullPathSafe -Path (Join-Path $parentDir "optimized") -BaseDir $baseDir
        }
        else {
            $resolvedOutput = Resolve-FullPathSafe -Path $OutputFolder -BaseDir $baseDir
        }

        $fileItem = Get-Item -LiteralPath $resolvedInput
        $targets = @(
            [PSCustomObject]@{
                File         = $fileItem
                RelativePath = $fileItem.Name
                OutFile      = (Join-Path $resolvedOutput $fileItem.Name)
            }
        )

        return [PSCustomObject]@{
            ResolvedInput  = $resolvedInput
            ResolvedOutput = $resolvedOutput
            Targets        = $targets
        }
    }

    if ([string]::IsNullOrWhiteSpace($OutputFolder)) {
        $resolvedOutput = Resolve-FullPathSafe -Path (Join-Path $resolvedInput "optimized") -BaseDir $baseDir
    }
    else {
        $resolvedOutput = Resolve-FullPathSafe -Path $OutputFolder -BaseDir $baseDir
    }

    $outPrefix = $resolvedOutput.TrimEnd('\', '/') + '\'
    $files = @(Get-ChildItem -Path $resolvedInput -Filter *.glb -File -Recurse:$Recurse | Where-Object {
        $dirPrefix = $_.DirectoryName.TrimEnd('\', '/') + '\'
        -not $dirPrefix.StartsWith($outPrefix, [System.StringComparison]::OrdinalIgnoreCase)
    })

    $targets = @()
    foreach ($file in $files) {
        $relativePath = $file.FullName.Substring($resolvedInput.Length).TrimStart('\', '/')
        $targets += [PSCustomObject]@{
            File         = $file
            RelativePath = $relativePath
            OutFile      = (Join-Path $resolvedOutput $relativePath)
        }
    }

    return [PSCustomObject]@{
        ResolvedInput  = $resolvedInput
        ResolvedOutput = $resolvedOutput
        Targets        = @($targets)
    }
}

function Build-GltfTransformArgs {
    param (
        [Parameter(Mandatory = $true)]
        [string]$InputFile,
        [Parameter(Mandatory = $true)]
        [string]$OutputFile,
        [int]$TextureSize = 512,
        [string]$TextureCompress = "auto",
        [switch]$UseDraco,
        [switch]$KeepTopology,
        [Nullable[double]]$SimplifyRatio = $null,
        [Nullable[double]]$SimplifyError = $null
    )

    $argsList = @(
        "optimize",
        $InputFile,
        $OutputFile,
        "--texture-compress", $TextureCompress,
        "--texture-size", "$TextureSize"
    )

    if ($UseDraco) {
        $argsList += @("--compress", "draco")
    }
    else {
        $argsList += @("--compress", "quantize")
    }

    if ($KeepTopology) {
        $argsList += @("--simplify", "false", "--no-join", "--no-flatten")
    }
    else {
        $invariant = [System.Globalization.CultureInfo]::InvariantCulture
        if ($null -ne $SimplifyRatio) {
            $argsList += @("--simplify-ratio", ([double]$SimplifyRatio).ToString($invariant))
        }
        if ($null -ne $SimplifyError) {
            $argsList += @("--simplify-error", ([double]$SimplifyError).ToString($invariant))
        }
    }

    return $argsList
}

function Get-GlbStats {
    param (
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return $null
    }

    $fs = $null
    $br = $null
    try {
        $fileInfo = Get-Item -LiteralPath $Path
        if ($fileInfo.Length -lt 20) {
            return $null
        }

        $fs = [System.IO.File]::OpenRead($fileInfo.FullName)
        $br = New-Object System.IO.BinaryReader($fs)

        $magic = $br.ReadBytes(4)
        if ([System.Text.Encoding]::ASCII.GetString($magic) -ne "glTF") {
            return $null
        }

        $version = $br.ReadUInt32()
        if ($version -ne 2) {
            return $null
        }

        $totalLength = $br.ReadUInt32()
        $jsonChunkLen = $br.ReadUInt32()
        $jsonChunkType = $br.ReadUInt32()
        if ($jsonChunkType -ne 0x4E4F534A -or ($jsonChunkLen + 20) -gt $fileInfo.Length) {
            return $null
        }

        $jsonBytes = $br.ReadBytes([int]$jsonChunkLen)
        $json = [System.Text.Encoding]::UTF8.GetString($jsonBytes) | ConvertFrom-Json

        $binDataOffset = [long]-1
        $binChunkLen = [long]0
        if (($fs.Position + 8) -le $fileInfo.Length) {
            $chunkLen = [long]$br.ReadUInt32()
            $chunkType = $br.ReadUInt32()
            if ($chunkType -eq 0x004E4942) {
                $binDataOffset = $fs.Position
                $binChunkLen = $chunkLen
            }
        }

        $totalBufBytes = [long]0
        if ($json.buffers) {
            foreach ($buf in $json.buffers) {
                if ($null -ne $buf.byteLength) {
                    $totalBufBytes += [long]$buf.byteLength
                }
            }
        }

        $imageBytes = [long]0
        $imageCount = 0
        $maxTextureDim = 0
        if ($json.images) {
            foreach ($img in $json.images) {
                $imageCount++
                if ($null -ne $img.bufferView -and $json.bufferViews) {
                    $bv = $json.bufferViews[[int]$img.bufferView]
                    $bvLen = [long]$bv.byteLength
                    $imageBytes += $bvLen

                    if ($img.mimeType -eq "image/png" -and $binDataOffset -ge 0 -and $bvLen -ge 24) {
                        $bvOffset = if ($null -ne $bv.byteOffset) { [long]$bv.byteOffset } else { [long]0 }
                        if (($bvOffset + 24) -le $binChunkLen -and ($binDataOffset + $bvOffset + 24) -le $fileInfo.Length) {
                            $fs.Seek($binDataOffset + $bvOffset, [System.IO.SeekOrigin]::Begin) | Out-Null
                            $header = $br.ReadBytes(24)
                            if ($header[0] -eq 0x89 -and $header[1] -eq 0x50 -and $header[2] -eq 0x4E -and $header[3] -eq 0x47) {
                                $w = ([int]$header[16] -shl 24) -bor ([int]$header[17] -shl 16) -bor ([int]$header[18] -shl 8) -bor [int]$header[19]
                                $h = ([int]$header[20] -shl 24) -bor ([int]$header[21] -shl 16) -bor ([int]$header[22] -shl 8) -bor [int]$header[23]
                                $dim = [Math]::Max($w, $h)
                                if ($dim -gt $maxTextureDim) {
                                    $maxTextureDim = $dim
                                }
                            }
                        }
                    }
                }
            }
        }

        $triangles = 0
        if ($json.meshes -and $json.accessors) {
            foreach ($mesh in $json.meshes) {
                if ($mesh.primitives) {
                    foreach ($prim in $mesh.primitives) {
                        if ($null -ne $prim.indices) {
                            $count = [long]$json.accessors[[int]$prim.indices].count
                            $triangles += [int][Math]::Floor($count / 3)
                        }
                    }
                }
            }
        }

        $geomBytes = [long][Math]::Max(0, $totalBufBytes - $imageBytes)

        return [PSCustomObject]@{
            SizeBytes     = [long]$totalLength
            GeomBytes     = $geomBytes
            ImageBytes    = $imageBytes
            Triangles     = $triangles
            ImageCount    = $imageCount
            MaxTextureDim = $maxTextureDim
        }
    }
    catch {
        return $null
    }
    finally {
        if ($null -ne $br) { $br.Close() }
        if ($null -ne $fs) { $fs.Close() }
    }
}

function Invoke-OptimizeGlb {
    param (
        [string]$InputFolder = ".",
        [int]$TextureSize = 512,
        [string]$OutputFolder = "",
        [string]$TextureCompress = "auto",
        [switch]$Draco,
        [switch]$NoDraco,
        [switch]$KeepTopology,
        [Nullable[double]]$SimplifyRatio = $null,
        [Nullable[double]]$SimplifyError = $null,
        [switch]$Recurse
    )

    $useDraco = $Draco.IsPresent -and -not $NoDraco.IsPresent
    $compressMode = if ($useDraco) { "draco" } else { "quantize" }

    $resolved = Resolve-OptimizeTargets -InputPath $InputFolder -OutputFolder $OutputFolder -Recurse:$Recurse
    $resolvedInput = $resolved.ResolvedInput
    $resolvedOutput = $resolved.ResolvedOutput
    $targets = @($resolved.Targets)

    $extras = @()
    if ($KeepTopology) {
        $extras += "KeepTopology=true"
    }
    else {
        $invariant = [System.Globalization.CultureInfo]::InvariantCulture
        if ($null -ne $SimplifyRatio) {
            $extras += "SimplifyRatio=$(([double]$SimplifyRatio).ToString($invariant))"
        }
        if ($null -ne $SimplifyError) {
            $extras += "SimplifyError=$(([double]$SimplifyError).ToString($invariant))"
        }
    }
    $extraText = if ($extras.Count -gt 0) { " | " + ($extras -join ", ") } else { "" }

    Write-Host "Optimize GLB | Input: $resolvedInput | Output: $resolvedOutput | TextureSize: $TextureSize | TextureCompress: $TextureCompress | Compress: $compressMode$extraText" -ForegroundColor Cyan

    if ($targets.Count -eq 0) {
        Write-Host "No .glb files found in $resolvedInput" -ForegroundColor Yellow
        return 0
    }

    if (-not (Get-Command gltf-transform -ErrorAction SilentlyContinue)) {
        Write-Host "gltf-transform not found. Install with: npm install -g @gltf-transform/cli" -ForegroundColor Red
        return 1
    }

    if (-not (Test-Path -LiteralPath $resolvedOutput)) {
        New-Item -ItemType Directory -Force -Path $resolvedOutput | Out-Null
    }

    [long]$totalBefore = 0
    [long]$totalAfter = 0
    $failureCount = 0

    foreach ($target in $targets) {
        $file = $target.File
        $relativePath = $target.RelativePath
        $outFile = $target.OutFile
        $outDir = Split-Path -Path $outFile -Parent

        if (-not (Test-Path -LiteralPath $outDir)) {
            New-Item -ItemType Directory -Force -Path $outDir | Out-Null
        }

        $beforeBytes = $file.Length
        $totalBefore += $beforeBytes

        $argsList = Build-GltfTransformArgs `
            -InputFile $file.FullName `
            -OutputFile $outFile `
            -TextureSize $TextureSize `
            -TextureCompress $TextureCompress `
            -UseDraco:$useDraco `
            -KeepTopology:$KeepTopology `
            -SimplifyRatio $SimplifyRatio `
            -SimplifyError $SimplifyError

        $global:LASTEXITCODE = 0
        & gltf-transform @argsList
        $exitCode = $LASTEXITCODE

        if ($exitCode -eq 0 -and (Test-Path -LiteralPath $outFile -PathType Leaf)) {
            $afterBytes = (Get-Item -LiteralPath $outFile).Length
            $totalAfter += $afterBytes
            $savedPct = if ($beforeBytes -gt 0) { [math]::Round((1 - ($afterBytes / $beforeBytes)) * 100, 1) } else { 0 }

            $beforeStr = Format-FileSize $beforeBytes
            $AfterStr = Format-FileSize $afterBytes
            $color = if ($savedPct -gt 0) { "Green" } else { "Yellow" }

            $statsText = ""
            $stats = Get-GlbStats -Path $outFile
            if ($null -ne $stats) {
                $geomStr = Format-FileSize $stats.GeomBytes
                $texStr = Format-FileSize $stats.ImageBytes
                $dimStr = if ($stats.MaxTextureDim -gt 0) { " <=$($stats.MaxTextureDim)px" } else { "" }
                $statsText = "  [geom: $geomStr ($($stats.Triangles) tris) | tex: $texStr ($($stats.ImageCount)x$dimStr)]"
            }

            Write-Host ("{0,-35} {1,10} -> {2,10}  (-{3}%){4}" -f $relativePath, $beforeStr, $AfterStr, $savedPct, $statsText) -ForegroundColor $color
        }
        else {
            $failureCount++
            Write-Host "Failed to optimize: $relativePath (exit code $exitCode)" -ForegroundColor Red
        }
    }

    $totalSavedPct = if ($totalBefore -gt 0) { [math]::Round((1 - ($totalAfter / $totalBefore)) * 100, 1) } else { 0 }
    Write-Host ("-" * 72) -ForegroundColor DarkGray
    Write-Host ("Total ({0} files): {1} -> {2} (-{3}%)" -f $targets.Count, (Format-FileSize $totalBefore), (Format-FileSize $totalAfter), $totalSavedPct) -ForegroundColor Cyan

    if ($failureCount -gt 0) {
        Write-Host "$failureCount file(s) failed to optimize." -ForegroundColor Red
        return 1
    }

    return 0
}

if ($MyInvocation.InvocationName -ne '.') {
    $exitCode = Invoke-OptimizeGlb `
        -InputFolder $InputFolder `
        -TextureSize $TextureSize `
        -OutputFolder $OutputFolder `
        -TextureCompress $TextureCompress `
        -Draco:$Draco `
        -NoDraco:$NoDraco `
        -KeepTopology:$KeepTopology `
        -SimplifyRatio $SimplifyRatio `
        -SimplifyError $SimplifyError `
        -Recurse:$Recurse

    if ($exitCode -ne 0) {
        exit $exitCode
    }
}
