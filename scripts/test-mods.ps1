[CmdletBinding()]
param(
    [string]$Project = "",
    [string]$Filter = "",
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",
    [switch]$ChangedOnly,
    [string]$BaseRef = "",
    [double]$MinCoverage = -1,
    [double]$TargetCoverage = -1,
    [switch]$EnforceGlobal,
    [switch]$CoverageDetails,
    [switch]$IncludeZero,
    [string]$FileFilter = "",
    [switch]$ShowBuildWarnings,
    [switch]$NoCoverage,
    [switch]$NoRestore,
    [string]$ConfigPath = "",
    [string]$ResultsDir = "",
    [string]$ManagedDataPath = "",
    [switch]$ImportFunctionsOnly
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "mod-common.ps1")

function ConvertTo-RepoRelativePath {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$RepoRoot
    )

    $normRoot = $RepoRoot.Replace('\', '/').TrimEnd('/')
    $normPath = $Path.Replace('\', '/')

    if ($normPath.StartsWith($normRoot + "/", [System.StringComparison]::OrdinalIgnoreCase)) {
        return $normPath.Substring($normRoot.Length + 1)
    }
    if ($normPath.StartsWith("./")) {
        return $normPath.Substring(2)
    }
    return $normPath.TrimStart('/')
}

function Convert-GlobToRegex {
    param([Parameter(Mandatory = $true)][string]$Pattern)

    $norm = $Pattern.Replace('\', '/')
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append('^')
    $i = 0
    while ($i -lt $norm.Length) {
        $ch = $norm[$i]
        if ($ch -eq '*') {
            if (($i + 1) -lt $norm.Length -and $norm[$i + 1] -eq '*') {
                # Handle **/ (zero or more directories) or trailing **
                if (($i + 2) -lt $norm.Length -and $norm[$i + 2] -eq '/') {
                    [void]$sb.Append('(?:.*/)?')
                    $i += 3
                } else {
                    [void]$sb.Append('.*')
                    $i += 2
                }
            } else {
                [void]$sb.Append('[^/]*')
                $i++
            }
        } elseif ($ch -eq '?') {
            [void]$sb.Append('[^/]')
            $i++
        } else {
            [void]$sb.Append([regex]::Escape([string]$ch))
            $i++
        }
    }
    [void]$sb.Append('$')
    return $sb.ToString()
}

function Test-GlobMatch {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Pattern
    )
    $normPath = $Path.Replace('\', '/').TrimStart('/')
    $regex = Convert-GlobToRegex -Pattern $Pattern
    return [regex]::IsMatch($normPath, $regex, [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
}

function Test-PathMatchesCoveragePolicy {
    param(
        [Parameter(Mandatory = $true)][string]$RelativePath,
        [string[]]$IncludePatterns = @(),
        [string[]]$ExcludePatterns = @()
    )

    if ([string]::IsNullOrWhiteSpace($RelativePath)) { return $false }
    if (-not $RelativePath.EndsWith(".cs", [System.StringComparison]::OrdinalIgnoreCase)) { return $false }

    $included = $false
    foreach ($inc in $IncludePatterns) {
        if (-not [string]::IsNullOrWhiteSpace($inc) -and (Test-GlobMatch -Path $RelativePath -Pattern $inc)) {
            $included = $true
            break
        }
    }
    if (-not $included) { return $false }

    foreach ($exc in $ExcludePatterns) {
        if (-not [string]::IsNullOrWhiteSpace($exc) -and (Test-GlobMatch -Path $RelativePath -Pattern $exc)) {
            return $false
        }
    }
    return $true
}

function Format-LineRanges {
    param([int[]]$LineNumbers)

    if (-not $LineNumbers -or $LineNumbers.Count -eq 0) { return "" }
    $sorted = @($LineNumbers | Sort-Object -Unique)
    $ranges = New-Object System.Collections.Generic.List[string]
    $start = $sorted[0]
    $prev = $sorted[0]

    for ($i = 1; $i -lt $sorted.Count; $i++) {
        $curr = $sorted[$i]
        if ($curr -eq ($prev + 1)) {
            $prev = $curr
        } else {
            if ($start -eq $prev) { $ranges.Add("$start") } else { $ranges.Add("$start-$prev") }
            $start = $curr
            $prev = $curr
        }
    }
    if ($start -eq $prev) { $ranges.Add("$start") } else { $ranges.Add("$start-$prev") }
    return ($ranges -join ", ")
}

function Parse-CoberturaCoverage {
    param(
        [Parameter(Mandatory = $true)][string[]]$XmlPaths,
        [Parameter(Mandatory = $true)][string]$RepoRoot
    )

    # Map: relativePath (case-insensitive) -> hashtable { LineNumber -> MaxHits }
    $fileLineHits = New-Object 'System.Collections.Generic.Dictionary[string, System.Collections.Generic.Dictionary[int, int]]' ([System.StringComparer]::OrdinalIgnoreCase)

    foreach ($xmlPath in $XmlPaths) {
        if (-not (Test-Path -LiteralPath $xmlPath -PathType Leaf)) { continue }
        [xml]$doc = Get-Content -LiteralPath $xmlPath -Raw

        $sourceRoots = New-Object System.Collections.Generic.List[string]
        if ($doc.coverage -and $doc.coverage.sources -and $doc.coverage.sources.source) {
            foreach ($srcNode in @($doc.coverage.sources.source)) {
                $val = if ($srcNode -is [string]) { $srcNode } else { $srcNode.InnerText }
                if (-not [string]::IsNullOrWhiteSpace($val)) {
                    $sourceRoots.Add($val.Trim())
                }
            }
        }

        $classes = $doc.SelectNodes("//class")
        foreach ($cls in $classes) {
            $filename = [string]$cls.GetAttribute("filename")
            if ([string]::IsNullOrWhiteSpace($filename)) { continue }

            $fullPath = $filename
            if (-not [System.IO.Path]::IsPathRooted($fullPath)) {
                foreach ($sr in $sourceRoots) {
                    $candidate = Join-Path $sr $filename
                    if (Test-Path -LiteralPath $candidate -PathType Leaf) {
                        $fullPath = $candidate
                        break
                    }
                }
                if (-not [System.IO.Path]::IsPathRooted($fullPath) -and $sourceRoots.Count -gt 0) {
                    $fullPath = Join-Path $sourceRoots[0] $filename
                }
            }

            $relPath = ConvertTo-RepoRelativePath -Path $fullPath -RepoRoot $RepoRoot

            if (-not $fileLineHits.ContainsKey($relPath)) {
                $fileLineHits[$relPath] = New-Object 'System.Collections.Generic.Dictionary[int, int]'
            }
            $lineMap = $fileLineHits[$relPath]

            $lines = $cls.SelectNodes("lines/line")
            foreach ($line in $lines) {
                $numStr = [string]$line.GetAttribute("number")
                $hitsStr = [string]$line.GetAttribute("hits")
                $num = 0
                $hits = 0
                if (-not [int]::TryParse($numStr, [ref]$num)) { continue }
                if (-not [int]::TryParse($hitsStr, [ref]$hits)) { $hits = 0 }

                if ($lineMap.ContainsKey($num)) {
                    if ($hits -gt $lineMap[$num]) { $lineMap[$num] = $hits }
                } else {
                    $lineMap[$num] = $hits
                }
            }
        }
    }

    $byFile = New-Object 'System.Collections.Generic.Dictionary[string, object]' ([System.StringComparer]::OrdinalIgnoreCase)
    $totalLines = 0
    $totalCovered = 0

    foreach ($kvp in $fileLineHits.GetEnumerator()) {
        $rel = $kvp.Key
        $lineMap = $kvp.Value
        $fileTotal = $lineMap.Count
        $fileCovered = 0
        $uncovered = New-Object System.Collections.Generic.List[int]

        foreach ($lineEntry in $lineMap.GetEnumerator()) {
            if ($lineEntry.Value -gt 0) {
                $fileCovered++
            } else {
                $uncovered.Add($lineEntry.Key)
            }
        }

        $pct = if ($fileTotal -gt 0) { [math]::Round(($fileCovered * 100.0) / $fileTotal, 2) } else { 100.0 }
        $byFile[$rel] = [PSCustomObject]@{
            File            = $rel
            CoveredLines    = $fileCovered
            TotalLines      = $fileTotal
            Percent         = $pct
            UncoveredLines  = @($uncovered | Sort-Object)
            UncoveredRanges = Format-LineRanges -LineNumbers @($uncovered)
        }

        $totalLines += $fileTotal
        $totalCovered += $fileCovered
    }

    $totalPct = if ($totalLines -gt 0) { [math]::Round(($totalCovered * 100.0) / $totalLines, 2) } else { 0.0 }

    return [PSCustomObject]@{
        Files        = $byFile
        TotalCovered = $totalCovered
        TotalLines   = $totalLines
        TotalPercent = $totalPct
    }
}

function Get-GitChangedCsFiles {
    param(
        [Parameter(Mandatory = $true)][string]$RepoRoot,
        [string]$BaseRef = ""
    )

    $changed = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    Push-Location $RepoRoot
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        if (-not [string]::IsNullOrWhiteSpace($BaseRef)) {
            $diffOut = & git -c core.safecrlf=false diff --name-only --diff-filter=ACMR "$BaseRef...HEAD" 2>$null
            if ($LASTEXITCODE -ne 0) {
                $diffOut = & git -c core.safecrlf=false diff --name-only --diff-filter=ACMR "$BaseRef" 2>$null
            }
            foreach ($f in @($diffOut)) {
                if (-not [string]::IsNullOrWhiteSpace($f) -and $f.EndsWith(".cs", [System.StringComparison]::OrdinalIgnoreCase)) {
                    [void]$changed.Add($f.Replace('\', '/').Trim())
                }
            }
        } else {
            # Local mode: staged + unstaged + untracked .cs files
            $cmdOutputs = @(
                (& git -c core.safecrlf=false diff --name-only --diff-filter=ACMR HEAD 2>$null),
                (& git -c core.safecrlf=false diff --cached --name-only --diff-filter=ACMR 2>$null),
                (& git -c core.safecrlf=false ls-files --others --exclude-standard 2>$null)
            )
            foreach ($group in $cmdOutputs) {
                foreach ($f in @($group)) {
                    if (-not [string]::IsNullOrWhiteSpace($f) -and $f.EndsWith(".cs", [System.StringComparison]::OrdinalIgnoreCase)) {
                        [void]$changed.Add($f.Replace('\', '/').Trim())
                    }
                }
            }
        }
    } finally {
        $ErrorActionPreference = $prevEap
        Pop-Location
    }

    return @($changed | Sort-Object)
}

function Evaluate-ChangedFileCoverageGate {
    param(
        [string[]]$ChangedFiles = @(),
        [Parameter(Mandatory = $true)]$CoverageByFile,
        [string[]]$IncludePatterns = @(),
        [string[]]$ExcludePatterns = @(),
        [double]$MinCoverage = 90.0,
        [double]$TargetCoverage = 95.0
    )

    $evaluated = New-Object System.Collections.Generic.List[object]
    $failures = 0
    $warnings = 0

    foreach ($file in @($ChangedFiles | Sort-Object -Unique)) {
        if ([string]::IsNullOrWhiteSpace($file)) { continue }
        $rel = $file.Replace('\', '/').TrimStart('/')
        $matched = Test-PathMatchesCoveragePolicy -RelativePath $rel -IncludePatterns $IncludePatterns -ExcludePatterns $ExcludePatterns
        if (-not $matched) { continue }

        $found = $false
        $entry = $null
        if ($CoverageByFile -is [System.Collections.IDictionary]) {
            if (([System.Collections.IDictionary]$CoverageByFile).Contains($rel)) {
                $found = $true
                $entry = $CoverageByFile[$rel]
            }
        } elseif ($CoverageByFile -and $CoverageByFile.ContainsKey($rel)) {
            $found = $true
            $entry = $CoverageByFile[$rel]
        }

        if (-not $found -or -not $entry) {
            $failures++
            $evaluated.Add([PSCustomObject]@{
                File            = $rel
                FoundInReport   = $false
                CoveredLines    = 0
                TotalLines      = 0
                Percent         = 0.0
                Status          = "FAIL_UNCOVERED"
                UncoveredRanges = "(file not instrumented by any test project)"
            })
            continue
        }

        $status = "PASS"
        if ($entry.Percent -lt $MinCoverage) {
            $status = "FAIL_BELOW_MIN"
            $failures++
        } elseif ($entry.Percent -lt $TargetCoverage) {
            $status = "WARN_BELOW_TARGET"
            $warnings++
        }

        $evaluated.Add([PSCustomObject]@{
            File            = $rel
            FoundInReport   = $true
            CoveredLines    = $entry.CoveredLines
            TotalLines      = $entry.TotalLines
            Percent         = $entry.Percent
            Status          = $status
            UncoveredRanges = $entry.UncoveredRanges
        })
    }

    return [PSCustomObject]@{
        EvaluatedFiles = $evaluated.ToArray()
        Failures       = $failures
        Warnings       = $warnings
        Passed         = ($failures -eq 0)
    }
}

function Resolve-PathTestFilter {
    param(
        [Parameter(Mandatory = $true)][string]$ScopePath,
        [Parameter(Mandatory = $true)][string]$RepoRoot,
        [Parameter(Mandatory = $true)][string]$TestProjectDir
    )

    $scopeRel = ConvertTo-RepoRelativePath -Path $ScopePath -RepoRoot $RepoRoot
    $isTestPath = $scopeRel.StartsWith("tests/", [System.StringComparison]::OrdinalIgnoreCase)
    $isFile = Test-Path -LiteralPath $ScopePath -PathType Leaf

    $matchedTestFiles = New-Object System.Collections.Generic.List[string]
    $classNames = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)

    if ($isTestPath) {
        $testFiles = if ($isFile) {
            @(Get-Item -LiteralPath $ScopePath)
        } else {
            @(Get-ChildItem -LiteralPath $ScopePath -Recurse -Filter "*.cs" -File -ErrorAction SilentlyContinue |
                Where-Object { $_.FullName -notmatch '[\\/](obj|bin)[\\/]' -and $_.Name -ne 'AssemblyInfo.cs' })
        }
        foreach ($tf in $testFiles) {
            $matchedTestFiles.Add((ConvertTo-RepoRelativePath -Path $tf.FullName -RepoRoot $RepoRoot))
            $content = Get-Content -LiteralPath $tf.FullName -Raw -ErrorAction SilentlyContinue
            $foundClass = $false
            if ($content) {
                foreach ($m in [regex]::Matches($content, '(?m)^\s*(?:public|internal)?\s*(?:sealed\s+|partial\s+)*class\s+([A-Za-z_][A-Za-z0-9_]*)')) {
                    [void]$classNames.Add($m.Groups[1].Value)
                    $foundClass = $true
                }
            }
            if (-not $foundClass) {
                [void]$classNames.Add($tf.BaseName)
            }
        }
    } else {
        $srcFiles = if ($isFile) {
            @(Get-Item -LiteralPath $ScopePath)
        } else {
            @(Get-ChildItem -LiteralPath $ScopePath -Recurse -Filter "*.cs" -File -ErrorAction SilentlyContinue |
                Where-Object { $_.FullName -notmatch '[\\/](obj|bin)[\\/]' -and $_.Name -ne 'AssemblyInfo.cs' })
        }

        $stems = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
        $typeNames = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
        foreach ($sf in $srcFiles) {
            [void]$stems.Add($sf.BaseName)
            $srcContent = Get-Content -LiteralPath $sf.FullName -Raw -ErrorAction SilentlyContinue
            if ($srcContent) {
                foreach ($m in [regex]::Matches($srcContent, '\b(?:class|struct|record)\s+([A-Za-z_][A-Za-z0-9_]*)')) {
                    $tn = $m.Groups[1].Value
                    if ($tn.Length -ge 3) {
                        [void]$typeNames.Add($tn)
                    }
                }
            }
        }
        $scopeDirName = if (-not $isFile) { Split-Path -Leaf $ScopePath } else { "" }

        $allTestFiles = @(Get-ChildItem -LiteralPath $TestProjectDir -Recurse -Filter "*.cs" -File -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -notmatch '[\\/](obj|bin)[\\/]' -and $_.Name -ne 'AssemblyInfo.cs' })

        foreach ($tf in $allTestFiles) {
            $relToProj = $tf.FullName.Substring($TestProjectDir.Length).TrimStart('\', '/').Replace('\', '/')
            $tfSegments = @($relToProj.Split('/'))
            $isMatch = $false

            # 1. Directory segment matches scoped directory name (e.g. ZdoWatcher/*.cs for src/ZdoWatcher)
            if ($scopeDirName -and $tfSegments.Count -gt 1) {
                for ($i = 0; $i -lt ($tfSegments.Count - 1); $i++) {
                    if ($tfSegments[$i] -ieq $scopeDirName) {
                        $isMatch = $true
                        break
                    }
                }
            }

            # 2. Test filename matches a scoped source file stem
            if (-not $isMatch) {
                foreach ($stem in $stems) {
                    if ($tf.BaseName -ieq "${stem}Tests" -or $tf.BaseName -ieq "${stem}Test") {
                        $isMatch = $true
                        break
                    }
                }
            }

            # 3. Test file content references a declared type from the scoped source files
            $tfContent = $null
            if (-not $isMatch -and $typeNames.Count -gt 0) {
                $tfContent = Get-Content -LiteralPath $tf.FullName -Raw -ErrorAction SilentlyContinue
                if ($tfContent) {
                    foreach ($tn in $typeNames) {
                        if ([regex]::IsMatch($tfContent, "\b$([regex]::Escape($tn))\b")) {
                            $isMatch = $true
                            break
                        }
                    }
                }
            }

            if ($isMatch) {
                $matchedTestFiles.Add((ConvertTo-RepoRelativePath -Path $tf.FullName -RepoRoot $RepoRoot))
                if ($null -eq $tfContent) {
                    $tfContent = Get-Content -LiteralPath $tf.FullName -Raw -ErrorAction SilentlyContinue
                }
                $foundClass = $false
                if ($tfContent) {
                    foreach ($m in [regex]::Matches($tfContent, '(?m)^\s*(?:public|internal)?\s*(?:sealed\s+|partial\s+)*class\s+([A-Za-z_][A-Za-z0-9_]*)')) {
                        [void]$classNames.Add($m.Groups[1].Value)
                        $foundClass = $true
                    }
                }
                if (-not $foundClass) {
                    [void]$classNames.Add($tf.BaseName)
                }
            }
        }
    }

    $filterExpr = if ($classNames.Count -gt 0) {
        (@($classNames | Sort-Object) | ForEach-Object { "FullyQualifiedName~$_" }) -join "|"
    } else {
        ""
    }

    return [PSCustomObject]@{
        Filter           = $filterExpr
        MatchedTestFiles = $matchedTestFiles.ToArray()
        IsTestPath       = $isTestPath
    }
}

if ($ImportFunctionsOnly) {
    return
}

# --- Main Execution ---
$repoRoot = Get-ValheimRepoRoot -AnchorDir $PSScriptRoot
$testsRoot = Join-Path $repoRoot "tests"
if ([string]::IsNullOrWhiteSpace($ConfigPath)) {
    $ConfigPath = Join-Path $testsRoot "test-coverage.json"
}
if ([string]::IsNullOrWhiteSpace($ResultsDir)) {
    $ResultsDir = Join-Path $testsRoot ".results"
}
if ([string]::IsNullOrWhiteSpace($ManagedDataPath)) {
    $ManagedDataPath = Join-Path $repoRoot "libs"
}

# Load coverage policy config
$policy = [PSCustomObject]@{
    minLineCoverage        = 90.0
    targetLineCoverage     = 95.0
    enforceGlobalMin       = $false
    enforceChangedFilesMin = $true
    includePatterns        = @()
    excludePatterns        = @()
}
if (Test-Path -LiteralPath $ConfigPath -PathType Leaf) {
    $loaded = Get-Content -LiteralPath $ConfigPath -Raw | ConvertFrom-Json
    if ($null -ne $loaded.minLineCoverage) { $policy.minLineCoverage = [double]$loaded.minLineCoverage }
    if ($null -ne $loaded.targetLineCoverage) { $policy.targetLineCoverage = [double]$loaded.targetLineCoverage }
    if ($null -ne $loaded.enforceGlobalMin) { $policy.enforceGlobalMin = [bool]$loaded.enforceGlobalMin }
    if ($null -ne $loaded.enforceChangedFilesMin) { $policy.enforceChangedFilesMin = [bool]$loaded.enforceChangedFilesMin }
    if ($loaded.includePatterns) { $policy.includePatterns = @($loaded.includePatterns) }
    if ($loaded.excludePatterns) { $policy.excludePatterns = @($loaded.excludePatterns) }
}

$effMin = if ($MinCoverage -ge 0) { $MinCoverage } else { $policy.minLineCoverage }
$effTarget = if ($TargetCoverage -ge 0) { $TargetCoverage } else { $policy.targetLineCoverage }
$effEnforceGlobal = $EnforceGlobal -or $policy.enforceGlobalMin
$effEnforceChanged = $ChangedOnly -or (-not [string]::IsNullOrWhiteSpace($BaseRef)) -or $policy.enforceChangedFilesMin

# Discover test projects under tests/
$testProjects = @(Get-ChildItem -LiteralPath $testsRoot -Recurse -Filter "*.Tests.csproj" -File -ErrorAction SilentlyContinue | Sort-Object FullName)
if (-not [string]::IsNullOrWhiteSpace($Project)) {
    # Accept paths (e.g. .\src\ZdoWatcher, src/ValheimVehicles/Foo, tests\X.Tests) as well as names.
    if ($Project -match '[\\/]') {
        $candidate = if ([System.IO.Path]::IsPathRooted($Project)) { $Project } else { Join-Path $repoRoot $Project }
        if (Test-Path -LiteralPath $candidate) {
            $scopePath = (Resolve-Path -LiteralPath $candidate).Path
        }
        $segments = @(($Project -replace '\\', '/').Split('/') | Where-Object { $_ -and $_ -ne '.' -and $_ -ne '..' })
        $rootIdx = [Array]::FindIndex($segments, [Predicate[string]]{ param($s) $s -eq 'src' -or $s -eq 'tests' })
        if ($rootIdx -ge 0 -and $rootIdx + 1 -lt $segments.Count) {
            $Project = $segments[$rootIdx + 1]
        } elseif ($segments.Count -gt 0) {
            $Project = $segments[-1]
        }
        $Project = $Project -replace '\.Tests(\.csproj)?$', ''
    }
    $testProjects = @($testProjects | Where-Object { $_.BaseName -like "*$Project*" -or $_.Directory.Name -like "*$Project*" })
}
if ($testProjects.Count -eq 0 -and -not [string]::IsNullOrWhiteSpace($Project)) {
    # No test project named after the module: fall back to test projects that (transitively)
    # reference <Project>.csproj, e.g. ZdoWatcher is covered by ValheimVehicles.Tests.
    function Get-RefClosure([string]$csproj, [System.Collections.Generic.HashSet[string]]$seen) {
        if (-not (Test-Path -LiteralPath $csproj) -or -not $seen.Add($csproj)) { return }
        $dir = Split-Path -Parent $csproj
        foreach ($m in Select-String -LiteralPath $csproj -Pattern '<ProjectReference\s+Include="([^"]+)"' -AllMatches) {
            foreach ($g in $m.Matches) {
                $ref = [System.IO.Path]::GetFullPath((Join-Path $dir $g.Groups[1].Value))
                Get-RefClosure $ref $seen
            }
        }
    }
    $allTests = @(Get-ChildItem -LiteralPath $testsRoot -Recurse -Filter "*.Tests.csproj" -File -ErrorAction SilentlyContinue)
    $testProjects = @($allTests | Where-Object {
        $seen = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        Get-RefClosure $_.FullName $seen
        @($seen | Where-Object { [System.IO.Path]::GetFileNameWithoutExtension($_) -eq $Project }).Count -gt 0
    } | Sort-Object FullName)
}
if ($testProjects.Count -eq 0) {
    throw "No *.Tests.csproj projects found under '$testsRoot' (filter: '$Project')."
}

# Clean previous results directory so stale cobertura files are never merged
if (Test-Path -LiteralPath $ResultsDir) {
    Remove-Item -LiteralPath $ResultsDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $ResultsDir | Out-Null

$dotnetExe = Resolve-DotnetExe
$runsettings = Join-Path $testsRoot "coverlet.runsettings"

Write-Host "Running $($testProjects.Count) test project(s) with $dotnetExe ($Configuration)..." -ForegroundColor Cyan

$anyTestsExecuted = $false
$scopeIsTestPath = $false

foreach ($proj in $testProjects) {
    $effectiveFilter = $Filter
    if ($scopePath -and [string]::IsNullOrWhiteSpace($Filter)) {
        $resolved = Resolve-PathTestFilter -ScopePath $scopePath -RepoRoot $repoRoot -TestProjectDir $proj.Directory.FullName
        if ($resolved.IsTestPath) {
            $scopeIsTestPath = $true
        }
        if ([string]::IsNullOrWhiteSpace($resolved.Filter)) {
            $scopeRelDisplay = ConvertTo-RepoRelativePath -Path $scopePath -RepoRoot $repoRoot
            Write-Host "  -> $($proj.BaseName): no matching tests found for '$scopeRelDisplay'" -ForegroundColor Yellow
            continue
        }
        $effectiveFilter = $resolved.Filter
        Write-Host "  -> $($proj.BaseName) (matched $($resolved.MatchedTestFiles.Count) test file(s))" -ForegroundColor Yellow
    } else {
        Write-Host "  -> $($proj.BaseName)" -ForegroundColor Yellow
    }

    $projResults = Join-Path $ResultsDir $proj.BaseName
    New-Item -ItemType Directory -Force -Path $projResults | Out-Null

    $env:VALHEIM_MANAGED_DATA_PATH = $ManagedDataPath
    $slnDirProp = "$($repoRoot.Replace('\', '/').TrimEnd('/'))/"
    $managedProp = $ManagedDataPath.Replace('\', '/').TrimEnd('/')

    $dotnetArgs = New-Object System.Collections.Generic.List[string]
    $dotnetArgs.Add("test")
    $dotnetArgs.Add($proj.FullName)
    $dotnetArgs.Add("--nologo")
    $dotnetArgs.Add("-c")
    $dotnetArgs.Add($Configuration)
    $dotnetArgs.Add("-m:1")
    $dotnetArgs.Add("-p:SolutionDir=$slnDirProp")
    $dotnetArgs.Add("-p:BepInExPath=$managedProp")
    $dotnetArgs.Add("-p:ManagedDataPath=$managedProp")
    $dotnetArgs.Add("-p:DebugType=portable")
    if (-not $ShowBuildWarnings) {
        $dotnetArgs.Add("-clp:ErrorsOnly")
    }
    if ($NoRestore) {
        $dotnetArgs.Add("--no-restore")
    }
    if (-not [string]::IsNullOrWhiteSpace($effectiveFilter)) {
        $dotnetArgs.Add("--filter")
        $dotnetArgs.Add($effectiveFilter)
    }
    if (-not $NoCoverage) {
        $dotnetArgs.Add("--collect:XPlat Code Coverage")
        if (Test-Path -LiteralPath $runsettings -PathType Leaf) {
            $dotnetArgs.Add("--settings")
            $dotnetArgs.Add($runsettings)
        }
        $dotnetArgs.Add("--results-directory")
        $dotnetArgs.Add($projResults)
    }

    & $dotnetExe @dotnetArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Test project '$($proj.BaseName)' failed with exit code $LASTEXITCODE."
    }
    $anyTestsExecuted = $true
}

if ($NoCoverage) {
    Write-Host "All tests passed (coverage collection skipped)." -ForegroundColor Green
    return
}

# Parse Cobertura XML reports
$xmlFiles = @(Get-ChildItem -LiteralPath $ResultsDir -Recurse -Filter "coverage.cobertura.xml" -File | Select-Object -ExpandProperty FullName)
if ($xmlFiles.Count -eq 0) {
    if ($scopePath -and -not $anyTestsExecuted) {
        $coverage = [PSCustomObject]@{
            Files        = (New-Object 'System.Collections.Generic.Dictionary[string, object]' ([System.StringComparer]::OrdinalIgnoreCase))
            TotalCovered = 0
            TotalLines   = 0
            TotalPercent = 0.0
        }
    } else {
        throw "No coverage.cobertura.xml reports were produced in '$ResultsDir'."
    }
} else {
    $coverage = Parse-CoberturaCoverage -XmlPaths $xmlFiles -RepoRoot $repoRoot
}

function Format-CoverageBar {
    param(
        [double]$Percent,
        [int]$Width = 10
    )
    $clamped = [math]::Max(0.0, [math]::Min(100.0, $Percent))
    $filled = [int][math]::Round(($clamped / 100.0) * $Width)
    return ("[" + ("#" * $filled) + ("." * ($Width - $filled)) + "]")
}

function Format-TruncatedRanges {
    param(
        [string]$Ranges,
        [int]$MaxRanges = 10
    )
    if ([string]::IsNullOrWhiteSpace($Ranges)) { return "" }
    $parts = @($Ranges.Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    if ($MaxRanges -le 0 -or $parts.Count -le $MaxRanges) {
        return ($parts -join ", ")
    }
    $shown = ($parts[0..($MaxRanges - 1)] -join ", ")
    $remaining = $parts.Count - $MaxRanges
    return "$shown, ... (+$remaining more ranges)"
}

function Get-ModuleGroupName {
    param([string]$RelativePath)
    $p = $RelativePath.Replace('\', '/')
    if ($p -match '^src/ValheimRAFT\.Unity/Assets/ValheimVehicles/SharedScripts/') {
        return "ValheimVehicles.SharedScripts"
    }
    if ($p -match '^src/([^/]+)/') {
        return $Matches[1]
    }
    return "Other"
}

Write-Host ""
Write-Host "=== C# Line Coverage Summary ===" -ForegroundColor Cyan

$showZero = [bool]$IncludeZero
$allFiles = @($coverage.Files.Values)
if ($scopePath -and -not $scopeIsTestPath) {
    # Path scope: show EACH .cs file under the path (and nothing else), including never-instrumented files.
    $scopeRel = (ConvertTo-RepoRelativePath -Path $scopePath -RepoRoot $repoRoot).TrimEnd('/')
    $scoped = @{}
    foreach ($f in $allFiles) {
        $rel = $f.File.Replace('\', '/')
        if ($rel -eq $scopeRel -or $rel.StartsWith("$scopeRel/", [StringComparison]::OrdinalIgnoreCase)) { $scoped[$rel.ToLowerInvariant()] = $f }
    }
    $diskFiles = if (Test-Path -LiteralPath $scopePath -PathType Leaf) { @(Get-Item -LiteralPath $scopePath) }
                 else { @(Get-ChildItem -LiteralPath $scopePath -Recurse -Filter *.cs -File | Where-Object { $_.FullName -notmatch '[\\/](obj|bin)[\\/]' -and $_.Name -ne 'AssemblyInfo.cs' }) }
    foreach ($d in $diskFiles) {
        $rel = ConvertTo-RepoRelativePath -Path $d.FullName -RepoRoot $repoRoot
        if ($scoped.ContainsKey($rel.ToLowerInvariant())) { continue }
        $code = @(Get-Content -LiteralPath $d.FullName | Where-Object { $t = $_.Trim(); $t -and $t -notmatch '^(\{|\}|\};|//.*|using .*|namespace .*|\[.*\])$' }).Count
        $scoped[$rel.ToLowerInvariant()] = [PSCustomObject]@{ File = $rel; Percent = 0.0; CoveredLines = 0; TotalLines = $code; UncoveredRanges = "" }
    }
    $allFiles = @($scoped.GetEnumerator() | ForEach-Object { $_.Value })
    $showZero = $true
}
if (-not [string]::IsNullOrWhiteSpace($FileFilter)) {
    $allFiles = @($allFiles | Where-Object { $_.File -like "*$FileFilter*" })
}

$coveredFiles = @($allFiles | Where-Object { $_.CoveredLines -gt 0 } | Sort-Object -Property @{ Expression = "Percent"; Descending = $true }, File)
$zeroFiles = @($allFiles | Where-Object { $_.CoveredLines -eq 0 } | Sort-Object File)

$displayFiles = @(if ($showZero -or -not [string]::IsNullOrWhiteSpace($FileFilter)) {
    @($coveredFiles + $zeroFiles)
} else {
    $coveredFiles
})

if ($displayFiles.Count -gt 0) {
    Write-Host ("  {0,-6}  {1,7}  {2,11}  {3,-12}  {4}" -f "Status", "Cover", "Lines", "Bar", "File") -ForegroundColor DarkCyan
    Write-Host ("  " + ("-" * 88)) -ForegroundColor DarkGray

    $maxRanges = if (-not [string]::IsNullOrWhiteSpace($FileFilter)) { 0 } else { 8 }
    foreach ($f in $displayFiles) {
        $status = if ($f.Percent -ge $effTarget) { "PASS" } elseif ($f.Percent -ge $effMin) { "WARN" } elseif ($f.CoveredLines -gt 0) { "LOW " } else { "ZERO" }
        $color = switch ($status) {
            "PASS" { "Green" }
            "WARN" { "Yellow" }
            "LOW " { "DarkYellow" }
            default { "DarkGray" }
        }
        $bar = Format-CoverageBar -Percent $f.Percent
        $counts = ("{0,4}/{1,-4}" -f $f.CoveredLines, $f.TotalLines)
        Write-Host ("  [{0}]  {1,6:N2}%  {2,11}  {3}  {4}" -f $status, $f.Percent, $counts, $bar, $f.File) -ForegroundColor $color

        if ($CoverageDetails -and $f.CoveredLines -gt 0 -and -not [string]::IsNullOrWhiteSpace($f.UncoveredRanges)) {
            $missedCount = $f.TotalLines - $f.CoveredLines
            $rangeText = Format-TruncatedRanges -Ranges $f.UncoveredRanges -MaxRanges $maxRanges
            Write-Host ("           missed ({0}): {1}" -f $missedCount, $rangeText) -ForegroundColor DarkGray
        }
    }
}

if (-not $scopePath -and -not $IncludeZero -and [string]::IsNullOrWhiteSpace($FileFilter) -and $zeroFiles.Count -gt 0) {
    Write-Host ""
    Write-Host "=== Untested Files Rollup (0.00%) ===" -ForegroundColor DarkCyan
    $groups = @($zeroFiles | Group-Object { Get-ModuleGroupName -RelativePath $_.File } | Sort-Object Count -Descending)
    foreach ($g in $groups) {
        $groupLines = 0
        foreach ($item in $g.Group) { $groupLines += $item.TotalLines }
        Write-Host ("  {0,-32} {1,4} files  ({2,6:N0} lines)" -f $g.Name, $g.Count, $groupLines) -ForegroundColor DarkGray
    }
    Write-Host "  (use -FileFilter <name> to inspect a file, or -IncludeZero to list all 0.00% files)" -ForegroundColor DarkGray
}

if (-not $scopePath -and [string]::IsNullOrWhiteSpace($FileFilter) -and $coverage.Files.Count -gt 0) {
    Write-Host ""
    Write-Host "=== Per-Library Coverage Summary ===" -ForegroundColor Cyan
    $allModuleGroups = @($coverage.Files.Values | Group-Object { Get-ModuleGroupName -RelativePath $_.File })
    $moduleSummaries = foreach ($g in $allModuleGroups) {
        $libCovered = 0
        $libTotal = 0
        $libTestedFiles = 0
        foreach ($item in $g.Group) {
            $libCovered += $item.CoveredLines
            $libTotal += $item.TotalLines
            if ($item.CoveredLines -gt 0) { $libTestedFiles++ }
        }
        $libUncovered = $libTotal - $libCovered
        $libPct = if ($libTotal -gt 0) { [math]::Round(($libCovered / $libTotal) * 100.0, 2) } else { 100.0 }
        [PSCustomObject]@{
            Name           = $g.Name
            Percent        = $libPct
            CoveredLines   = $libCovered
            TotalLines     = $libTotal
            UncoveredLines = $libUncovered
            TestedFiles    = $libTestedFiles
            TotalFiles     = $g.Count
        }
    }
    $moduleSummaries = @($moduleSummaries | Sort-Object -Property @(
        @{ Expression = "Percent"; Descending = $true },
        @{ Expression = "Name"; Descending = $false }
    ))
    foreach ($ms in $moduleSummaries) {
        $color = if ($ms.Percent -ge $effTarget) { "Green" } elseif ($ms.Percent -ge 50) { "Yellow" } else { "Red" }
        Write-Host ("  {0,-32} {1,6:N2}%  ({2,6:N0}/{3,-6:N0} lines | {4,6:N0} uncovered | {5,3}/{6,-3} files)" -f `
            $ms.Name, $ms.Percent, $ms.CoveredLines, $ms.TotalLines, $ms.UncoveredLines, $ms.TestedFiles, $ms.TotalFiles) -ForegroundColor $color
    }
}

if ($scopePath -and -not $scopeIsTestPath) {
    $sc = 0; $st = 0
    foreach ($f in $allFiles) { $sc += $f.CoveredLines; $st += $f.TotalLines }
    $sp = if ($st -gt 0) { 100.0 * $sc / $st } else { 100.0 }
    Write-Host ""
    Write-Host ("  SCOPE TOTAL: {0,6:N2}% ({1:N0}/{2:N0} lines across {3} files)" -f $sp, $sc, $st, $allFiles.Count) -ForegroundColor Cyan
    return
}

Write-Host ""
Write-Host ("  TOTAL: {0,6:N2}% ({1:N0}/{2:N0} lines across {3} files)  [min: {4}% | target: {5}%]" -f $coverage.TotalPercent, $coverage.TotalCovered, $coverage.TotalLines, $coverage.Files.Count, $effMin, $effTarget) -ForegroundColor Cyan

# Enforce global threshold if enabled
if ($effEnforceGlobal -and $coverage.TotalPercent -lt $effMin) {
    throw ("Global line coverage {0:N2}% is below the required minimum of {1:N2}%." -f $coverage.TotalPercent, $effMin)
}

# Enforce changed-file coverage gate
if ($effEnforceChanged) {
    $changedCs = Get-GitChangedCsFiles -RepoRoot $repoRoot -BaseRef $BaseRef
    $gate = Evaluate-ChangedFileCoverageGate `
        -ChangedFiles $changedCs `
        -CoverageByFile $coverage.Files `
        -IncludePatterns $policy.includePatterns `
        -ExcludePatterns $policy.excludePatterns `
        -MinCoverage $effMin `
        -TargetCoverage $effTarget

    Write-Host ""
    $scopeLabel = if ([string]::IsNullOrWhiteSpace($BaseRef)) { "local git changes" } else { "diff vs $BaseRef" }
    Write-Host "=== Changed-File Coverage Gate ($scopeLabel) ===" -ForegroundColor Cyan

    if ($gate.EvaluatedFiles.Count -eq 0) {
        Write-Host "  No changed .cs files matched coverage patterns in '$ConfigPath'." -ForegroundColor DarkGray
    } else {
        foreach ($ev in $gate.EvaluatedFiles) {
            switch ($ev.Status) {
                "PASS" {
                    Write-Host ("  [PASS] {0,6:N2}% ({1}/{2})  {3}" -f $ev.Percent, $ev.CoveredLines, $ev.TotalLines, $ev.File) -ForegroundColor Green
                }
                "WARN_BELOW_TARGET" {
                    Write-Host ("  [WARN] {0,6:N2}% ({1}/{2})  {3}  (meets {4}% min, below {5}% target)" -f $ev.Percent, $ev.CoveredLines, $ev.TotalLines, $ev.File, $effMin, $effTarget) -ForegroundColor Yellow
                    if (-not [string]::IsNullOrWhiteSpace($ev.UncoveredRanges)) {
                        Write-Host ("         missed: {0}" -f $ev.UncoveredRanges) -ForegroundColor DarkGray
                    }
                }
                "FAIL_BELOW_MIN" {
                    Write-Host ("  [FAIL] {0,6:N2}% ({1}/{2})  {3}  (below {4}% minimum!)" -f $ev.Percent, $ev.CoveredLines, $ev.TotalLines, $ev.File, $effMin) -ForegroundColor Red
                    if (-not [string]::IsNullOrWhiteSpace($ev.UncoveredRanges)) {
                        Write-Host ("         missed: {0}" -f $ev.UncoveredRanges) -ForegroundColor Red
                    }
                }
                "FAIL_UNCOVERED" {
                    Write-Host ("  [FAIL]   0.00% (0/0)  {0}  (matched coverage pattern but has NO tests!)" -f $ev.File) -ForegroundColor Red
                }
            }
        }
    }

    if (-not $gate.Passed) {
        throw "Changed-file coverage gate failed ($($gate.Failures) file(s) below $effMin% minimum)."
    }
    Write-Host "Changed-file coverage gate passed." -ForegroundColor Green
}
