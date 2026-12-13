#!/usr/bin/env node
/**
 * Generates or updates a semantic git commit message using a local Ollama model
 * with VRAM-aware GPU/CPU routing tiers and optional dual-GPU parallel map-reduce.
 *
 * Usage:
 *   node scripts/ai-commit-msg.ts [--commit-msg-file <path>] [--commit-source <src>] [--commit] [--verbose]
 */

import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import {
  formatChangeScopeSummary,
  invokePerFileDiffSummary,
  invokeTieredChat,
  sortDiffByPriority,
} from './ai-ollama-tier.ts';

function parseArgs(argv: string[]): {
  commitMsgFile: string;
  commitSource: string;
  commit: boolean;
  verbose: boolean;
} {
  let commitMsgFile = '';
  let commitSource = '';
  let commit = false;
  let verbose = false;

  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === '--commit-msg-file' || arg === '-CommitMsgFile') {
      commitMsgFile = argv[++i] ?? '';
    } else if (arg === '--commit-source' || arg === '-CommitSource') {
      commitSource = argv[++i] ?? '';
    } else if (arg === '--commit' || arg === '-Commit') {
      commit = true;
    } else if (arg === '--verbose' || arg === '-Verbose') {
      verbose = true;
    }
  }

  return { commitMsgFile, commitSource, commit, verbose };
}

function runGit(args: string[]): string {
  try {
    return execFileSync('git', args, {
      encoding: 'utf8',
      stdio: ['ignore', 'pipe', 'ignore'],
      maxBuffer: 50 * 1024 * 1024,
    });
  } catch {
    return '';
  }
}

async function main(): Promise<void> {
  const { commitMsgFile, commit, verbose } = parseArgs(process.argv.slice(2));
  const isHookMode = Boolean(commitMsgFile.trim());
  if (isHookMode && !fs.existsSync(commitMsgFile)) {
    process.exit(0);
  }

  const maxDiffChars = Number.parseInt(process.env.AI_COMMIT_MAX_DIFF_CHARS || '24000', 10) || 24000;
  const timeoutSec = Number.parseInt(process.env.AI_COMMIT_TIMEOUT_SEC || '120', 10) || 120;
  const tiersFile = process.env.AI_COMMIT_TIERS_FILE || '';
  const modelOverride = process.env.AI_COMMIT_MODEL || '';

  const diffStat = runGit(['diff', '--staged', '--stat']).trim();
  if (!diffStat) {
    if (!isHookMode) {
      process.stderr.write('[ai-commit] No staged changes found.\n');
    }
    process.exit(0);
  }

  const stagedFiles = runGit(['diff', '--staged', '--name-only'])
    .split(/\r?\n/)
    .map((s) => s.trim())
    .filter(Boolean);
  const changeScopeSummary = formatChangeScopeSummary(stagedFiles);

  const rawDiffBody = runGit([
    'diff',
    '--staged',
    '--no-color',
    '--',
    '.',
    ':(exclude)*package-lock.json',
    ':(exclude)*pnpm-lock.yaml',
    ':(exclude)*yarn.lock',
    ':(exclude)*.min.js',
    ':(exclude)*.min.css',
    ':(exclude)*.lcov',
    ':(exclude)*.g.cs',
    ':(exclude)*.Designer.cs',
    ':(exclude)*.meta',
    ':(exclude)*.asset',
    ':(exclude)*.unity',
    ':(exclude)*.prefab',
  ]);
  const fullDiffBody = sortDiffByPriority(rawDiffBody);

  const perFileSummaries = await invokePerFileDiffSummary({
    diffText: fullDiffBody,
    modelOverride,
    tiersFile,
    profile: 'Commit',
    logPrefix: 'ai-commit',
    timeoutSec,
    maxSinglePassChars: maxDiffChars,
    verboseLog: verbose,
  });

  let diffSection: string;
  if (perFileSummaries && perFileSummaries.trim()) {
    diffSection = `Per-file change summaries (derived from full staged diff):\n${perFileSummaries}`;
  } else {
    let diffBody = fullDiffBody;
    if (diffBody.length > maxDiffChars) {
      diffBody = `${diffBody.slice(0, maxDiffChars)}\n... [diff truncated at ${maxDiffChars} chars]`;
    }
    diffSection = `Staged diff:\n${diffBody}`;
  }

  const commentLines: string[] = [];
  const messageLines: string[] = [];
  let existingMessage = '';
  if (isHookMode) {
    const rawLines = fs.readFileSync(commitMsgFile, 'utf8').split(/\r?\n/);
    let inComments = false;
    for (const line of rawLines) {
      if (!inComments && /^\s*#/.test(line)) {
        inComments = true;
      }
      if (inComments) commentLines.push(line);
      else messageLines.push(line);
    }
    existingMessage = messageLines.join('\n').trim();
  }

  const systemPrompt = `You are a concise git commit message generator following Conventional Commits (semantic commits).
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
- body: leave as empty string "" for single-purpose commits. Only include 1-3 brief, concrete '- ' bullet lines if there are multiple distinct changes that cannot fit in the subject (for example, when a commit fixes a production bug AND adds/updates tests, list the production fix(es) and the test coverage concisely). Never be verbose or generic.`;

  const scopeBlock = changeScopeSummary ? `${changeScopeSummary}\n\n` : '';
  const userPrompt = existingMessage
    ? `Refine and convert the following draft commit message into a concise semantic commit message that accurately reflects the staged changeset while preserving the author's intent.\n\nDraft commit message:\n${existingMessage}\n\n${scopeBlock}Staged diff summary:\n${diffStat}\n\n${diffSection}`
    : `Generate a concise semantic commit message for the following staged changeset.\n\n${scopeBlock}Staged diff summary:\n${diffStat}\n\n${diffSection}`;

  const jsonSchema = {
    type: 'object',
    properties: {
      type: {
        type: 'string',
        enum: ['feat', 'fix', 'refactor', 'chore', 'docs', 'test', 'build', 'ci', 'perf', 'style'],
      },
      scope: { type: 'string' },
      breaking: { type: 'boolean' },
      subject: { type: 'string' },
      body: { type: 'string' },
    },
    required: ['type', 'scope', 'breaking', 'subject', 'body'],
  };

  const aiResult = await invokeTieredChat({
    systemPrompt,
    userPrompt,
    jsonSchema,
    temperature: 0.2,
    timeoutSec,
    modelOverride,
    tiersFile,
    logPrefix: 'ai-commit',
    taskDescription: 'Generating semantic commit message',
    verboseLog: verbose,
  });

  if (!aiResult.Success) {
    process.stderr.write(`[ai-commit] Warning: ${aiResult.Error}. Keeping original message.\n`);
    process.exit(0);
  }

  const model = aiResult.Model;
  let parsed: Record<string, unknown>;
  try {
    parsed = JSON.parse(aiResult.Content) as Record<string, unknown>;
  } catch {
    process.stderr.write(`[ai-commit] Warning: Could not parse JSON from ${model}. Keeping original message.\n`);
    process.exit(0);
  }

  const allowedTypes = new Set(['feat', 'fix', 'refactor', 'chore', 'docs', 'test', 'build', 'ci', 'perf', 'style']);
  const commitType = parsed.type ? String(parsed.type).trim().toLowerCase() : '';
  let commitScope = parsed.scope ? String(parsed.scope).trim().toLowerCase() : '';
  const isBreaking = Boolean(parsed.breaking);
  let commitSubject = parsed.subject ? String(parsed.subject).trim().replace(/\.+$/, '') : '';
  commitSubject = commitSubject
    .replace(/^(?:feat|fix|refactor|chore|docs|test|build|ci|perf|style)(?:\([^)]+\))?!?:\s*/i, '')
    .trim();
  const commitBody = parsed.body ? String(parsed.body).trim() : '';

  if (!allowedTypes.has(commitType)) {
    process.stderr.write(`[ai-commit] Warning: Invalid commit type '${commitType}' from ${model}. Keeping original message.\n`);
    process.exit(0);
  }
  if (!commitSubject || commitSubject.length > 100 || /[\r\n]/.test(commitSubject)) {
    process.stderr.write(`[ai-commit] Warning: Subject failed sanity check from ${model}. Keeping original message.\n`);
    process.exit(0);
  }
  if (/^(i cannot|i'm sorry|as an ai|sorry,|here is|sure,|cannot generate)/i.test(commitSubject)) {
    process.stderr.write(`[ai-commit] Warning: Refusal/chatter detected from ${model}. Keeping original message.\n`);
    process.exit(0);
  }
  if (commitScope && (commitScope.length > 30 || !/^[a-z0-9._/-]+$/.test(commitScope))) {
    commitScope = '';
  }

  const bang = isBreaking ? '!' : '';
  const header = commitScope
    ? `${commitType}(${commitScope})${bang}: ${commitSubject}`
    : `${commitType}${bang}: ${commitSubject}`;

  const commitMessageLines = [header];
  if (commitBody) {
    commitMessageLines.push('');
    commitMessageLines.push(...commitBody.split(/\r?\n/));
  }

  if (isHookMode) {
    const outputLines = [...commitMessageLines];
    if (commentLines.length > 0) {
      outputLines.push('');
      outputLines.push(...commentLines);
    }
    fs.writeFileSync(commitMsgFile, `${outputLines.join('\n')}\n`, 'utf8');

    const gitDir = runGit(['rev-parse', '--git-dir']).trim();
    if (gitDir) {
      const markerPath = path.join(gitDir, '.ai-commit-modified');
      fs.writeFileSync(markerPath, existingMessage, 'utf8');
    }
  } else {
    const finalMessage = commitMessageLines.join('\n');
    if (commit) {
      execFileSync('git', ['commit', '--no-verify', '-m', finalMessage], { stdio: 'inherit' });
    } else {
      process.stdout.write(`${finalMessage}\n`);
    }
  }
}

await main();
