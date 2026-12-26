[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$ModFolder,
    [ValidateSet("client", "server", "vm", "all")]
    [string]$Scope = "all",
    [string]$Target = "",
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",
    [switch]$Modular,
    [switch]$KeepModules,
    [switch]$Release,
    [switch]$Prod,
    [switch]$Production,
    [switch]$DryRun,
    [switch]$WhatIf
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "mod-common.ps1")

$repoRoot = Get-ValheimRepoRoot -AnchorDir $PSScriptRoot
$mod = Resolve-ValheimMod -InputMod $ModFolder -RepoRoot $repoRoot

if ($Release -or $Prod -or $Production) {
    $Configuration = "Release"
}

$isDry = $DryRun -or $WhatIf
$envName = if ($Configuration -ieq "Release") { "release" } else { "debug" }

$suitePackages = @(Get-ModularSuitePackages -RepoRoot $repoRoot)
$codePackages = @($suitePackages | Where-Object { $_.HasCode -and -not $_.BundledIn })
$matchedModularPkg = $suitePackages | Where-Object { $_.FolderName -ieq $mod.Folder } | Select-Object -First 1

if ($matchedModularPkg) {
    $modSyncCfg = Get-ModSyncConfig -RepoRoot $repoRoot
    $pluginRoots = @(Get-ModularDeployPluginRoots -Scope $Scope -Target $Target -ModSyncCfg $modSyncCfg -RepoRoot $repoRoot)
    if ($pluginRoots.Count -eq 0) {
        throw "No BepInEx/plugins roots resolved from modSync.json5 for scope '$Scope' (target: '$Target')."
    }

    $isFullSingleFolder = ($matchedModularPkg.FolderName -ieq "ValheimVehiclesFull") -and (-not $Modular)

    if ($isFullSingleFolder) {
        $fullDestName = "zolantris-ValheimVehiclesFull"
        Write-Host "Deploying ValheimVehiclesFull (single-folder mode) to $($pluginRoots.Count) root(s) [$Configuration]..." -ForegroundColor Cyan
        foreach ($root in $pluginRoots) {
            $pluginsDir = $root.Path
            Write-Host "  Target [$($root.Label)]: $pluginsDir\$fullDestName" -ForegroundColor Yellow

            foreach ($pkg in $codePackages) {
                $splitDir = Join-Path $pluginsDir $pkg.Id
                if ($isDry) {
                    if (Test-Path -LiteralPath $splitDir -PathType Container) {
                        Write-Host "    [DRY-RUN] Would remove split folder: $splitDir" -ForegroundColor DarkCyan
                    }
                } else {
                    Remove-DirectorySafe -Path $splitDir -WarnOnLock
                }
            }

            $destDir = Join-Path $pluginsDir $fullDestName
            if ($isDry) {
                $allDlls = @($codePackages | ForEach-Object { $_.DllNames } | Select-Object -Unique)
                Write-Host "    [DRY-RUN] Would clean & stage $($allDlls.Count) DLL(s) + Assets into: $destDir" -ForegroundColor DarkCyan
                Write-Host "    [DRY-RUN] DLLs: $($allDlls -join ', ')" -ForegroundColor DarkGray
                continue
            }

            New-Item -ItemType Directory -Path $destDir -Force | Out-Null
            Remove-StaleValheimArtifacts -DirectoryPath $destDir -WarnOnLock

            $copiedDlls = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
            foreach ($pkg in $codePackages) {
                foreach ($dllName in $pkg.DllNames) {
                    if (-not $copiedDlls.Add($dllName)) { continue }
                    $srcDll = Find-ModularDllSource -DllName $dllName -Package $pkg -Configuration $Configuration -RepoRoot $repoRoot
                    if (-not $srcDll) {
                        throw "Required modular DLL '$dllName' for package '$($pkg.Id)' not found. Run '.\mod.ps1 build ValheimVehiclesFull -Configuration $Configuration -NoArchive' first."
                    }
                    $dstDll = Join-Path $destDir $dllName
                    Copy-Item -LiteralPath $srcDll -Destination $dstDll -Force
                    $srcPdb = [System.IO.Path]::ChangeExtension($srcDll, ".pdb")
                    if (Test-Path -LiteralPath $srcPdb -PathType Leaf) {
                        Copy-Item -LiteralPath $srcPdb -Destination (Join-Path $destDir ([System.IO.Path]::GetFileName($srcPdb))) -Force
                    }
                    if ($Configuration -ieq "Debug") {
                        Invoke-Pdb2MdbIfSupported -DllPath $dstDll -RepoRoot $repoRoot
                    }
                }

                $pkgAssets = Join-Path $repoRoot ($pkg.Folder.Replace('/', '\') + "\Assets")
                if (Test-Path -LiteralPath $pkgAssets -PathType Container) {
                    $dstAssets = Join-Path $destDir "Assets"
                    New-Item -ItemType Directory -Path $dstAssets -Force | Out-Null
                    Copy-Item -Path (Join-Path $pkgAssets "*") -Destination $dstAssets -Recurse -Force
                }
            }
        }
        Write-Host "Deploy complete for ValheimVehiclesFull (single-folder)." -ForegroundColor Green
        return
    }

    # Thunderstore-style split deploy (either ValheimVehiclesFull -Modular OR an individual modular package + its transitive deps)
    $packagesToDeploy = if ($matchedModularPkg.FolderName -ieq "ValheimVehiclesFull") {
        $codePackages
    } else {
        @(Get-ModularPackageClosure -PackageId $matchedModularPkg.Id -Packages $suitePackages)
    }

    $modeLabel = if ($matchedModularPkg.FolderName -ieq "ValheimVehiclesFull") { "all $($packagesToDeploy.Count) modular packages" } else { "$($matchedModularPkg.FolderName) + deps ($($packagesToDeploy.Count) packages)" }
    $shouldIsolate = ($matchedModularPkg.FolderName -ine "ValheimVehiclesFull") -and (-not $KeepModules)
    $selectedIds = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($p in $packagesToDeploy) { [void]$selectedIds.Add($p.Id) }

    Write-Host "Deploying Thunderstore-layout $modeLabel to $($pluginRoots.Count) root(s) [$Configuration]..." -ForegroundColor Cyan

    foreach ($root in $pluginRoots) {
        $pluginsDir = $root.Path
        $fullDir = Join-Path $pluginsDir "zolantris-ValheimVehiclesFull"
        if ($isDry) {
            if (Test-Path -LiteralPath $fullDir -PathType Container) {
                Write-Host "  [DRY-RUN] Would remove single-folder bundle: $fullDir" -ForegroundColor DarkCyan
            }
        } else {
            Remove-DirectorySafe -Path $fullDir -WarnOnLock
        }

        if ($shouldIsolate) {
            foreach ($pkg in $codePackages) {
                if ($selectedIds.Contains($pkg.Id)) { continue }
                $unrelatedModularDir = Join-Path $pluginsDir $pkg.Id
                if ($isDry) {
                    if (Test-Path -LiteralPath $unrelatedModularDir -PathType Container) {
                        Write-Host "  [DRY-RUN] [$($root.Label)] Would remove non-selected modular folder: $unrelatedModularDir" -ForegroundColor DarkCyan
                    }
                } else {
                    Remove-DirectorySafe -Path $unrelatedModularDir -WarnOnLock
                }
            }
        }

        foreach ($pkg in $packagesToDeploy) {
            $pkgDest = Join-Path $pluginsDir $pkg.Id
            if ($isDry) {
                Write-Host "  [DRY-RUN] [$($root.Label)] $pkgDest <= $($pkg.DllNames -join ', ')" -ForegroundColor DarkCyan
                continue
            }

            New-Item -ItemType Directory -Path $pkgDest -Force | Out-Null
            Remove-StaleValheimArtifacts -DirectoryPath $pkgDest -WarnOnLock

            # Remove any misplaced DLLs/PDBs/MDBs in this package folder that don't belong to this package.
            $ownedSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
            foreach ($d in $pkg.DllNames) {
                [void]$ownedSet.Add($d)
                [void]$ownedSet.Add([System.IO.Path]::ChangeExtension($d, ".pdb"))
                [void]$ownedSet.Add("$d.mdb")
            }
            foreach ($existing in (Get-ChildItem -LiteralPath $pkgDest -File -ErrorAction SilentlyContinue)) {
                if (($existing.Name -match '\.(dll|pdb|mdb)$' -or $existing.Name -match '\.deps\.json$') -and -not $ownedSet.Contains($existing.Name)) {
                    try {
                        Remove-Item -LiteralPath $existing.FullName -Force -ErrorAction Stop
                    } catch {
                        Write-Warning "Could not remove stale file '$($existing.FullName)': $($_.Exception.Message)"
                    }
                }
            }

            foreach ($dllName in $pkg.DllNames) {
                $srcDll = Find-ModularDllSource -DllName $dllName -Package $pkg -Configuration $Configuration -RepoRoot $repoRoot
                if (-not $srcDll) {
                    throw "Required DLL '$dllName' for package '$($pkg.Id)' not found. Build '$($pkg.FolderName)' ($Configuration) first."
                }
                $dstDll = Join-Path $pkgDest $dllName
                Copy-Item -LiteralPath $srcDll -Destination $dstDll -Force
                $srcPdb = [System.IO.Path]::ChangeExtension($srcDll, ".pdb")
                if (Test-Path -LiteralPath $srcPdb -PathType Leaf) {
                    Copy-Item -LiteralPath $srcPdb -Destination (Join-Path $pkgDest ([System.IO.Path]::GetFileName($srcPdb))) -Force
                }
                if ($Configuration -ieq "Debug") {
                    Invoke-Pdb2MdbIfSupported -DllPath $dstDll -RepoRoot $repoRoot
                }
            }

            $pkgAssets = Join-Path $repoRoot ($pkg.Folder.Replace('/', '\') + "\Assets")
            if (Test-Path -LiteralPath $pkgAssets -PathType Container) {
                $dstAssets = Join-Path $pkgDest "Assets"
                if (Test-Path -LiteralPath $dstAssets -PathType Container) {
                    Remove-Item -LiteralPath $dstAssets -Recurse -Force -ErrorAction SilentlyContinue
                }
                New-Item -ItemType Directory -Path $dstAssets -Force | Out-Null
                Copy-Item -Path (Join-Path $pkgAssets "*") -Destination $dstAssets -Recurse -Force
            }
            Write-Host "  [$($root.Label)] Deployed $($pkg.Id) ($($pkg.DllNames.Count) DLL(s))" -ForegroundColor Green
        }
    }

    Write-Host "Thunderstore-layout deploy complete." -ForegroundColor Green
    return
}

$targetNames = @()
if (-not [string]::IsNullOrWhiteSpace($Target)) {
    $targetNames = @($Target.Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
} else {
    $syncTargets = @($mod.SyncTargets)
    if ($Scope -ieq "all") {
        $targetNames = @($syncTargets | ForEach-Object { $_.Name })
    } else {
        $targetNames = @($syncTargets | Where-Object { $_.Scope -ieq $Scope } | ForEach-Object { $_.Name })
    }
}

if ($targetNames.Count -eq 0) {
    $avail = @($mod.SyncTargets | ForEach-Object { "$($_.Name) ($($_.Scope))" }) -join ", "
    if (-not $avail) { $avail = "<none configured in modSync.json5>" }
    throw "No ModSync syncTargets matched for mod '$($mod.Folder)' with scope '$Scope'. Available: $avail"
}

Write-Host "Deploying $($mod.ModName) via ModSync (targets: $($targetNames -join ', '), env: $envName)..." -ForegroundColor Cyan
Invoke-ModSync -Mode "sync" -Targets $targetNames -Environment $envName -DryRun:$isDry -RepoRoot $repoRoot
Write-Host "Deploy complete for $($mod.ModName)." -ForegroundColor Green
