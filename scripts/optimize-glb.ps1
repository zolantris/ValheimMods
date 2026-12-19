param (
    [string]$InputFolder = ".",
    [string]$OutputFolder = "",
    [int]$TextureSize = 1024,
    [switch]$NoDraco,
    [switch]$KeepTopology,
    [switch]$Recurse
)

function Format-FileSize {
    param ([long]$Bytes)
    if ($Bytes -ge 1MB) { return "{0:N2} MB" -f ($Bytes / 1MB) }
    if ($Bytes -ge 1KB) { return "{0:N2} KB" -f ($Bytes / 1KB) }
    return "$Bytes B"
}

$ResolvedInput = (Resolve-Path $InputFolder).Path

if ([string]::IsNullOrWhiteSpace($OutputFolder)) {
    $OutputFolder = Join-Path $ResolvedInput "optimized"
}

if (-not (Test-Path $OutputFolder)) {
    New-Item -ItemType Directory -Force -Path $OutputFolder | Out-Null
}

$Files = Get-ChildItem -Path $ResolvedInput -Filter *.glb -Recurse:$Recurse | Where-Object {
    $_.DirectoryName -notlike "$OutputFolder*"
}

if ($Files.Count -eq 0) {
    Write-Host "No .glb files found in $ResolvedInput" -ForegroundColor Yellow
    exit
}

[long]$TotalBefore = 0
[long]$TotalAfter = 0

foreach ($File in $Files) {
    $RelativePath = $File.FullName.Substring($ResolvedInput.Length).TrimStart('\', '/')
    $OutFile = Join-Path $OutputFolder $RelativePath
    $OutDir = Split-Path $OutFile -Parent

    if (-not (Test-Path $OutDir)) {
        New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
    }

    $BeforeBytes = $File.Length
    $TotalBefore += $BeforeBytes

    $ArgsList = @(
        "optimize",
        $File.FullName,
        $OutFile,
        "--texture-compress", "auto",
        "--texture-size", $TextureSize
    )

    if ($NoDraco) {
        $ArgsList += @("--compress", "quantize")
    } else {
        $ArgsList += @("--compress", "draco")
    }

    if ($KeepTopology) {
        $ArgsList += @("--simplify", "false", "--no-join", "--no-flatten")
    }

    & gltf-transform @ArgsList

    if (Test-Path $OutFile) {
        $AfterBytes = (Get-Item $OutFile).Length
        $TotalAfter += $AfterBytes
        $SavedPct = if ($BeforeBytes -gt 0) { [math]::Round((1 - ($AfterBytes / $BeforeBytes)) * 100, 1) } else { 0 }

        $BeforeStr = Format-FileSize $BeforeBytes
        $AfterStr = Format-FileSize $AfterBytes
        $Color = if ($SavedPct -gt 0) { "Green" } else { "Yellow" }

        Write-Host ("{0,-35} {1,10} -> {2,10}  (-{3}%)" -f $RelativePath, $BeforeStr, $AfterStr, $SavedPct) -ForegroundColor $Color
    } else {
        Write-Host "Failed to optimize: $RelativePath" -ForegroundColor Red
    }
}

$TotalSavedPct = if ($TotalBefore -gt 0) { [math]::Round((1 - ($TotalAfter / $TotalBefore)) * 100, 1) } else { 0 }
Write-Host ("-" * 72) -ForegroundColor DarkGray
Write-Host ("Total ({0} files): {1} -> {2} (-{3}%)" -f $Files.Count, (Format-FileSize $TotalBefore), (Format-FileSize $TotalAfter), $TotalSavedPct) -ForegroundColor Cyan
