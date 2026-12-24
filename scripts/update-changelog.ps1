[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$ModFolder,
    [string]$Version,
    [string]$TargetFile,
    [int]$MaxCommits = 50
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "mod-common.ps1")

$repoRoot = Get-ValheimRepoRoot -AnchorDir $PSScriptRoot
$mod = Resolve-ValheimMod -InputMod $ModFolder -RepoRoot $repoRoot

$modName = $mod.ModName
if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = $mod.FullVersion
}

# Determine destination file: explicit -TargetFile, else CHANGELOG.md if present, else README.md
if ([string]::IsNullOrWhiteSpace($TargetFile)) {
    $changelogPath = Join-Path $mod.ModRoot "CHANGELOG.md"
    $readmePath    = Join-Path $mod.ModRoot "README.md"
    if (Test-Path -LiteralPath $changelogPath -PathType Leaf) {
        $TargetFile = $changelogPath
    } elseif (Test-Path -LiteralPath $readmePath -PathType Leaf) {
        $TargetFile = $readmePath
    } else {
        throw "Neither CHANGELOG.md nor README.md found in '$($mod.ModRoot)'."
    }
} elseif (-not (Test-Path -LiteralPath $TargetFile -PathType Leaf)) {
    throw "Target changelog file not found: '$TargetFile'"
}

$commits = @()
$prevTag = $null
$repoWebUrl = $null

Push-Location $repoRoot
try {
    $gitAvailable = Get-Command git -ErrorAction SilentlyContinue
    if ($gitAvailable -and (Test-Path (Join-Path $repoRoot ".git"))) {
        $repoWebUrl = Resolve-RepoWebUrl -RepoRoot $repoRoot

        $baseRef = (git rev-parse --abbrev-ref HEAD 2>$null)
        if ([string]::IsNullOrWhiteSpace($baseRef) -or $baseRef.Trim() -eq "HEAD") {
            $baseRef = "main"
        } else {
            $baseRef = $baseRef.Trim()
        }

        $prevTag = Get-PreviousModTag -ModName $modName -TargetVersion $Version -RepoRoot $repoRoot
        $changelogPaths = Get-ModChangelogGitPaths -ModInfo $mod -RepoRoot $repoRoot

        $rangeSpec = if ($prevTag) { "$prevTag..$baseRef" } else { $baseRef }
        $rawLog = @(git log $rangeSpec -n $MaxCommits --pretty=format:"%ad|%h|%H|%s" --date=short -- @changelogPaths 2>$null)
        if ($LASTEXITCODE -eq 0 -and $rawLog.Count -gt 0) {
            foreach ($entry in $rawLog) {
                if ([string]::IsNullOrWhiteSpace($entry)) { continue }
                $parts = $entry.Split('|', 4)
                if ($parts.Length -eq 4) {
                    $date     = ($parts | Select-Object -Index 0).Trim()
                    $shortSha = ($parts | Select-Object -Index 1).Trim()
                    $fullSha  = ($parts | Select-Object -Index 2).Trim()
                    $msg      = ($parts | Select-Object -Index 3).Trim()
                    if ($msg -notmatch '^(chore\(release\)|docs: update changelog|Merge )') {
                        if ($repoWebUrl) {
                            $commits += "- **$date** - $msg ([$shortSha]($repoWebUrl/commit/$fullSha))"
                        } else {
                            $commits += "- **$date** - $msg ($shortSha)"
                        }
                    }
                }
            }
        }
    }
} finally {
    Pop-Location
}

if ($commits.Count -eq 0) {
    $commits = @("- **$(Get-Date -Format 'yyyy-MM-dd')** - Release v$Version")
}

$currentTag = "$modName-v$Version"
$headingLine = if ($repoWebUrl) {
    "### v$Version ([Docs]($repoWebUrl/blob/$currentTag/$($mod.RelPath)/README.md))"
} else {
    "### v$Version"
}

$compareNote = if ($prevTag) {
    if ($repoWebUrl) {
        "`n_Changes since [$prevTag]($repoWebUrl/releases/tag/$prevTag)_"
    } else {
        "`n_Changes since $prevTag_"
    }
} else {
    ""
}

$newSection = (@("$headingLine$compareNote", "") + $commits) -join "`n"

$targetText = Get-Content -LiteralPath $TargetFile -Raw
$isReadme = ((Split-Path -Leaf $TargetFile) -ieq "README.md")

if ($isReadme) {
    $targetText = [regex]::Replace(
        $targetText,
        '(?m)^(#\s+.+?`[^`]+`\s+v)[^\)\r\n]+(\))',
        "`${1}$Version`${2}",
        1
    )
}

$pattern = '(?s)<!-- CHANGELOG:START -->\s*(.*?)\s*<!-- CHANGELOG:END -->'
$bodyMatch = [regex]::Match($targetText, $pattern)
if ($bodyMatch.Success) {
    $existingBody = $bodyMatch.Groups.Item(1).Value.Trim()
    $escapedVer = [regex]::Escape($Version)
    $secPattern = "(?s)### v$escapedVer\b.*?(?=\r?\n### v|\z)"
    if ($existingBody -match $secPattern) {
        $mergedBody = [regex]::Replace($existingBody, $secPattern, { param($m) "$newSection`n" }, 1).Trim()
    } elseif ($existingBody) {
        $mergedBody = "$newSection`n`n$existingBody"
    } else {
        $mergedBody = $newSection
    }
    $mergedBody = [regex]::Replace($mergedBody, '(?<!\n)\r?\n(### v)', "`n`n`$1")
    $replacement = "<!-- CHANGELOG:START -->`n$mergedBody`n<!-- CHANGELOG:END -->"
    $updatedText = [regex]::Replace($targetText, $pattern, $replacement, 1)

    # Guard against duplicate managed blocks injected by older script versions
    $updatedMatches = [regex]::Matches($updatedText, '(?s)\r?\n*<!-- CHANGELOG:START -->.*?<!-- CHANGELOG:END -->\r?\n*')
    if ($updatedMatches.Count -gt 1) {
        $firstBlock = $updatedMatches[0]
        $prefix = $updatedText.Substring(0, $firstBlock.Index + $firstBlock.Length)
        $rest = $updatedText.Substring($firstBlock.Index + $firstBlock.Length)
        $updatedText = $prefix + [regex]::Replace($rest, '(?s)\r?\n*<!-- CHANGELOG:START -->.*?<!-- CHANGELOG:END -->\r?\n*', "`n`n")
    }
} elseif (-not $isReadme) {
    # CHANGELOG.md without markers yet: insert managed block right after the first '---' divider (or at top after title)
    $block = "<!-- CHANGELOG:START -->`n$newSection`n<!-- CHANGELOG:END -->"
    if ($targetText -match '(?m)^---\s*$') {
        $updatedText = [regex]::Replace($targetText, '(?m)^(---\s*\r?\n)', "`$1`n$block`n`n", 1)
    } else {
        $updatedText = "$block`n`n$targetText"
    }
} else {
    $replacement = "<!-- CHANGELOG:START -->`n$newSection`n<!-- CHANGELOG:END -->"
    $updatedText = $targetText.TrimEnd() + "`n`n## Changelog`n`n" + $replacement + "`n"
}

Set-Content -LiteralPath $TargetFile -Value $updatedText -Encoding UTF8 -NoNewline
$fromLabel = if ($prevTag) { "since $prevTag" } else { "initial release" }
Write-Host "Updated changelog in '$TargetFile' (v$Version, $($commits.Count) entries, $fromLabel)" -ForegroundColor Cyan
