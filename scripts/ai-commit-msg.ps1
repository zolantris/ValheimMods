<#
.SYNOPSIS
    Generates or updates a semantic git commit message using a local Ollama model
    with configurable VRAM-aware GPU/CPU routing tiers.
.DESCRIPTION
    Called by .githooks/prepare-commit-msg (with -CommitMsgFile) or run standalone
    from the terminal. Delegates GPU/VRAM tier selection and Ollama invocation to
    scripts/ai-ollama-tier.ps1.
    Always passes keep_alive=0 so Ollama unloads the model immediately after
    generating the commit message, and restores CUDA_VISIBLE_DEVICES on exit.
.PARAMETER CommitMsgFile
    Path to COMMIT_EDITMSG when invoked from .githooks/prepare-commit-msg.
    When omitted, prints the generated commit message to stdout.
.PARAMETER CommitSource
    Optional second argument passed by Git's prepare-commit-msg hook.
.PARAMETER Commit
    In standalone mode (without -CommitMsgFile), immediately runs `git commit`
    with the generated message.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string]$CommitMsgFile = '',

    [Parameter(Mandatory = $false)]
    [string]$CommitSource = '',

    [Parameter(Mandatory = $false)]
    [switch]$Commit
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'ai-ollama-tier.ps1')

$isHookMode = -not [string]::IsNullOrWhiteSpace($CommitMsgFile)
if ($isHookMode -and -not (Test-Path -LiteralPath $CommitMsgFile)) {
    exit 0
}

$maxDiffChars = if ($env:AI_COMMIT_MAX_DIFF_CHARS) { [int]$env:AI_COMMIT_MAX_DIFF_CHARS } else { 24000 }
$timeoutSec = if ($env:AI_COMMIT_TIMEOUT_SEC) { [int]$env:AI_COMMIT_TIMEOUT_SEC } else { 120 }
$tiersFile = if ($env:AI_COMMIT_TIERS_FILE) { $env:AI_COMMIT_TIERS_FILE } else { '' }
$modelOverride = if ($env:AI_COMMIT_MODEL) { $env:AI_COMMIT_MODEL } else { '' }

# Collect staged diff
$diffStat = (git diff --staged --stat 2>$null) -join "`n"
if ([string]::IsNullOrWhiteSpace($diffStat)) {
    if (-not $isHookMode) {
        [Console]::Error.WriteLine('[ai-commit] No staged changes found.')
    }
    exit 0
}

$stagedFiles = @((git diff --staged --name-only 2>$null) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
$changeScopeSummary = Format-AiChangeScopeSummary -FilePaths $stagedFiles

$rawDiffBody = (git diff --staged --no-color -- . ':(exclude)*package-lock.json' ':(exclude)*pnpm-lock.yaml' ':(exclude)*yarn.lock' ':(exclude)*.min.js' ':(exclude)*.min.css' ':(exclude)*.lcov' ':(exclude)*.g.cs' ':(exclude)*.Designer.cs' ':(exclude)*.meta' ':(exclude)*.asset' ':(exclude)*.unity' ':(exclude)*.prefab' 2>$null) -join "`n"
$fullDiffBody = Sort-AiDiffByPriority -DiffText $rawDiffBody
$perFileSummaries = Invoke-AiPerFileDiffSummary `
    -DiffText $fullDiffBody `
    -ModelOverride $modelOverride `
    -TiersFile $tiersFile `
    -Profile 'Commit' `
    -LogPrefix 'ai-commit' `
    -TimeoutSec $timeoutSec `
    -MaxSinglePassChars $maxDiffChars

$diffSection = if (-not [string]::IsNullOrWhiteSpace($perFileSummaries)) {
    "Per-file change summaries (derived from full staged diff):`n$perFileSummaries"
}
else {
    $diffBody = $fullDiffBody
    if ($diffBody.Length -gt $maxDiffChars) {
        $diffBody = $diffBody.Substring(0, $maxDiffChars) + "`n... [diff truncated at $maxDiffChars chars]"
    }
    "Staged diff:`n$diffBody"
}

# Read existing commit message in hook mode, separating user text from git '#' comment lines
$commentLines = @()
$messageLines = @()
$existingMessage = ''
if ($isHookMode) {
    $rawLines = @(Get-Content -LiteralPath $CommitMsgFile -Encoding UTF8)
    $inComments = $false

    foreach ($line in $rawLines) {
        if (-not $inComments -and $line -match '^\s*#') {
            $inComments = $true
        }
        if ($inComments) {
            $commentLines += $line
        }
        else {
            $messageLines += $line
        }
    }

    $existingMessage = (($messageLines -join "`n").Trim())
}

$systemPrompt = @"
You are a concise git commit message generator following Conventional Commits (semantic commits).
Analyze the staged diff carefully and return ONLY valid JSON matching the schema.

Rules:
- type: pick the single best Conventional Commit type: feat, fix, refactor, chore, docs, test, build, ci, perf, style.
  - Use "fix" for bug fixes, broken triggers/combos, nil/crash guards, or correcting wrong behavior. Do NOT label bug fixes as "feat".
  - Use "feat" ONLY when adding a genuinely new user-facing capability or option.
  - Use "test" ONLY when ALL changed files are tests or test infrastructure. If production/implementation code (e.g. under src/) is also modified to fix a bug or logic error found while writing tests, use "fix" (or "feat"/"refactor" as appropriate), NOT "test"—even if test files have far more changed lines.
- scope: short lowercase scope if changes are focused on one area (e.g. valheimraft, valheimvehicles, eldritch, modsync, scripts, hooks), or empty string "" if repo-wide. When both production code and tests are changed, scope to the production mod/area, NOT "tests".
- breaking: true ONLY if this introduces a breaking change; otherwise false.
- subject: specific, concrete imperative summary, <= 65 chars, lowercase start, no trailing period, no type/scope prefix.
  - Name the actual feature, bug, or behavior changed (e.g. "fix vehicle sail sync failing on client reconnect", NOT "enhance vehicle and sync handling").
  - When both production code and tests are changed, the subject MUST describe the production bug fix or behavior change, NOT "add tests".
  - NEVER use vague filler words like "enhance", "improve", "update handling", "refine logic", "adjust functionality", or "various changes".
  - If a draft commit message is provided, preserve the author's specific bug/feature description instead of generalizing it into file/module names.
- body: leave as empty string "" for single-purpose commits. Only include 1-3 brief, concrete '- ' bullet lines if there are multiple distinct changes that cannot fit in the subject (for example, when a commit fixes a production bug AND adds/updates tests, list the production fix(es) and the test coverage concisely). Never be verbose or generic.
"@

$scopeBlock = if (-not [string]::IsNullOrWhiteSpace($changeScopeSummary)) { "$changeScopeSummary`n`n" } else { '' }

if (-not [string]::IsNullOrWhiteSpace($existingMessage)) {
    $userPrompt = @"
Refine and convert the following draft commit message into a concise semantic commit message that accurately reflects the staged changeset while preserving the author's intent.

Draft commit message:
$existingMessage

${scopeBlock}Staged diff summary:
$diffStat

$diffSection
"@
}
else {
    $userPrompt = @"
Generate a concise semantic commit message for the following staged changeset.

${scopeBlock}Staged diff summary:
$diffStat

$diffSection
"@
}

$jsonSchema = @{
    type       = 'object'
    properties = @{
        type     = @{
            type = 'string'
            enum = @('feat', 'fix', 'refactor', 'chore', 'docs', 'test', 'build', 'ci', 'perf', 'style')
        }
        scope    = @{ type = 'string' }
        breaking = @{ type = 'boolean' }
        subject  = @{ type = 'string' }
        body     = @{ type = 'string' }
    }
    required   = @('type', 'scope', 'breaking', 'subject', 'body')
}

$aiResult = Invoke-AiTieredChat `
    -SystemPrompt $systemPrompt `
    -UserPrompt $userPrompt `
    -JsonSchema $jsonSchema `
    -Temperature 0.2 `
    -TimeoutSec $timeoutSec `
    -ModelOverride $modelOverride `
    -TiersFile $tiersFile `
    -LogPrefix 'ai-commit' `
    -TaskDescription 'Generating semantic commit message'

if (-not $aiResult.Success) {
    [Console]::Error.WriteLine("[ai-commit] Warning: $($aiResult.Error). Keeping original message.")
    exit 0
}

$model = $aiResult.Model

try {
    $parsed = $aiResult.Content | ConvertFrom-Json
}
catch {
    [Console]::Error.WriteLine("[ai-commit] Warning: Could not parse JSON from $model. Keeping original message.")
    exit 0
}

$allowedTypes = @('feat', 'fix', 'refactor', 'chore', 'docs', 'test', 'build', 'ci', 'perf', 'style')
$commitType = if ($parsed.PSObject.Properties['type']) { ([string]$parsed.type).Trim().ToLowerInvariant() } else { '' }
$commitScope = if ($parsed.PSObject.Properties['scope']) { ([string]$parsed.scope).Trim().ToLowerInvariant() } else { '' }
$isBreaking = if ($parsed.PSObject.Properties['breaking']) { [bool]$parsed.breaking } else { $false }
$commitSubject = if ($parsed.PSObject.Properties['subject']) { ([string]$parsed.subject).Trim().TrimEnd('.') } else { '' }
# Strip accidental duplicate Conventional Commit prefix from subject (common with smaller models)
$commitSubject = [regex]::Replace($commitSubject, '^(?:feat|fix|refactor|chore|docs|test|build|ci|perf|style)(?:\([^)]+\))?!?:\s*', '', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase).Trim()
$commitBody = if ($parsed.PSObject.Properties['body']) { ([string]$parsed.body).Trim() } else { '' }

# Sanity guardrails to prevent sketchy/hallucinated commit messages
if ($allowedTypes -notcontains $commitType) {
    [Console]::Error.WriteLine("[ai-commit] Warning: Invalid commit type '$commitType' from $model. Keeping original message.")
    exit 0
}
if ([string]::IsNullOrWhiteSpace($commitSubject) -or $commitSubject.Length -gt 100 -or $commitSubject -match '[\r\n]') {
    [Console]::Error.WriteLine("[ai-commit] Warning: Subject failed sanity check from $model. Keeping original message.")
    exit 0
}
if ($commitSubject -match '(?i)^(i cannot|i''m sorry|as an ai|sorry,|here is|sure,|cannot generate)') {
    [Console]::Error.WriteLine("[ai-commit] Warning: Refusal/chatter detected from $model. Keeping original message.")
    exit 0
}
if (-not [string]::IsNullOrWhiteSpace($commitScope) -and ($commitScope.Length -gt 30 -or $commitScope -notmatch '^[a-z0-9._/-]+$')) {
    $commitScope = ''
}

$bang = if ($isBreaking) { '!' } else { '' }
$header = if (-not [string]::IsNullOrWhiteSpace($commitScope)) {
    "${commitType}(${commitScope})${bang}: ${commitSubject}"
}
else {
    "${commitType}${bang}: ${commitSubject}"
}

$commitMessageLines = @($header)
if (-not [string]::IsNullOrWhiteSpace($commitBody)) {
    $commitMessageLines += ''
    $commitMessageLines += ($commitBody -split '\r?\n')
}

if ($isHookMode) {
    $outputLines = @($commitMessageLines)
    if ($commentLines.Count -gt 0) {
        $outputLines += ''
        $outputLines += $commentLines
    }

    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($CommitMsgFile, ($outputLines -join "`n") + "`n", $utf8NoBom)

    # Record marker for post-commit hook so it displays the AI-updated message
    $gitDir = (git rev-parse --git-dir 2>$null | Out-String).Trim()
    if (-not [string]::IsNullOrWhiteSpace($gitDir)) {
        $markerPath = Join-Path $gitDir '.ai-commit-modified'
        [System.IO.File]::WriteAllText($markerPath, $existingMessage, $utf8NoBom)
    }
}
else {
    $finalMessage = $commitMessageLines -join "`n"
    if ($Commit) {
        & git commit --no-verify -m $finalMessage
    }
    else {
        Write-Output $finalMessage
    }
}
