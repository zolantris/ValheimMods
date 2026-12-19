$source = ".ai-ignore"
$summary = @()

# 1. Create .ai-ignore (migrating existing .aisummaryignore rules if present)
if (-not (Test-Path $source)) {
    if ((Test-Path ".aisummaryignore") -and ((Get-Item ".aisummaryignore").LinkType -ne "HardLink")) {
        Copy-Item ".aisummaryignore" $source
        $summary += [PSCustomObject]@{ File = $source; Action = "Created (migrated from .aisummaryignore)" }
    }
    else {
        @"
Library/
Temp/
Obj/
Build/
Builds/
Logs/
UserSettings/
*.dll
*.exe
*.pdb
*.mdb
*.meta
*.asset
*.prefab
*.unity
*.mat
"@ | Set-Content -Path $source -Encoding UTF8
        $summary += [PSCustomObject]@{ File = $source; Action = "Created (default Unity/BepInEx template)" }
    }
}
else {
    $summary += [PSCustomObject]@{ File = $source; Action = "Unchanged (existing master file)" }
}

# 2. Target ignore files across major AI coding tools
$targets = @(
    ".geminiignore",
    ".copilotignore",
    ".aisummaryignore",
    ".clineignore",
    ".rooignore",
    ".cursorignore",
    ".codeiumignore"
)

# 3. Hard-link every target directly to .ai-ignore
foreach ($target in $targets) {
    $existed = Test-Path $target
    if ($existed) {
        Remove-Item $target -Force
    }
    New-Item -ItemType HardLink -Path $target -Target $source -Force | Out-Null
    $action = if ($existed) { "Replaced & Linked -> $source" } else { "Created & Linked -> $source" }
    $summary += [PSCustomObject]@{ File = $target; Action = $action }
}

# 4. Keep generated hardlinks out of Git so only .ai-ignore is tracked
if (Test-Path ".gitignore") {
    $gitIgnore = Get-Content ".gitignore"
    $header = "# AI ignore hardlinks (edit .ai-ignore instead)"
    $addedToGit = @()

    if ($gitIgnore -notcontains $header) {
        Add-Content ".gitignore" "`n$header"
    }
    foreach ($target in $targets) {
        if ($gitIgnore -notcontains $target) {
            Add-Content ".gitignore" $target
            $addedToGit += $target
        }
    }

    if ($addedToGit.Count -gt 0) {
        $summary += [PSCustomObject]@{ File = ".gitignore"; Action = "Modified (added $($addedToGit -join ', '))" }
    }
    else {
        $summary += [PSCustomObject]@{ File = ".gitignore"; Action = "Unchanged (all targets already ignored)" }
    }
}
else {
    $summary += [PSCustomObject]@{ File = ".gitignore"; Action = "Skipped (no .gitignore found)" }
}

# 5. Output clean summary table
Write-Host "`n=== AI Ignore Sync Summary ===" -ForegroundColor Green
$summary | Format-Table -AutoSize
