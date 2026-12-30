#!/usr/bin/env node
/**
 * Generates or updates a semantic git commit message using a local Ollama model
 * with VRAM-aware GPU/CPU routing tiers and optional dual-GPU parallel map-reduce.
 *
 * Usage:
 *   node scripts/ai-commit-msg.ts [--commit-msg-file <path>] [--commit-source <src>] [--commit] [--verbose]
 */

import { execFileSync } from "node:child_process";
import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { compactDiffStat } from "./ai-diff-fastpath.ts";
import {
  analyzeCrossFileConnections,
  type BatchedDiffSummaryResult,
  formatChangeScopeSummary,
  getSummaryIgnorePathspecs,
  invokeBatchedDiffSummary,
  invokeTieredChat,
  sortDiffByPriority,
} from "./ai-ollama-tier.ts";

export interface CommitSummaryCache {
  version: 1;
  diffHash: string;
  createdAt: string;
  stagedFiles: string[];
  batchedSummaries: BatchedDiffSummaryResult | null;
  crossFileContext: string;
}

export const DEFAULT_SUMMARY_CACHE_MAX_AGE_MS = 24 * 60 * 60 * 1000;

export function computeStagedDiffHash(
  diffStat: string,
  fullDiffBody: string,
): string {
  return crypto
    .createHash("sha256")
    .update(diffStat)
    .update("\n---\n")
    .update(fullDiffBody)
    .digest("hex");
}

export function resolveCommitSummaryCachePath(
  gitDir: string,
  env: NodeJS.ProcessEnv = process.env,
): string {
  const override = env.AI_COMMIT_SUMMARY_CACHE?.trim();
  if (override) {
    return path.resolve(override);
  }
  if (gitDir.trim()) {
    return path.join(gitDir.trim(), "ai-commit-summary-cache.json");
  }
  if (env.VITEST || process.env.VITEST || env.NODE_ENV === "test") {
    return "";
  }
  const scriptDir = path.dirname(fileURLToPath(import.meta.url));
  return path.resolve(
    scriptDir,
    "..",
    ".pr-risks",
    "ai-commit-summary-cache.json",
  );
}

export function loadCommitSummaryCache(
  cachePath: string,
  expectedDiffHash: string,
  options: { nowMs?: number; maxAgeMs?: number } = {},
): CommitSummaryCache | null {
  const { nowMs = Date.now(), maxAgeMs = DEFAULT_SUMMARY_CACHE_MAX_AGE_MS } =
    options;
  if (!cachePath || !fs.existsSync(cachePath)) return null;
  try {
    const parsed = JSON.parse(
      fs.readFileSync(cachePath, "utf8"),
    ) as Partial<CommitSummaryCache>;
    if (
      parsed.version !== 1 ||
      parsed.diffHash !== expectedDiffHash ||
      !parsed.batchedSummaries?.FormattedSummaries?.trim()
    ) {
      return null;
    }
    if (parsed.createdAt) {
      const createdMs = Date.parse(parsed.createdAt);
      if (Number.isFinite(createdMs) && nowMs - createdMs > maxAgeMs) {
        return null;
      }
    }
    return {
      batchedSummaries: parsed.batchedSummaries,
      createdAt: parsed.createdAt || new Date(nowMs).toISOString(),
      crossFileContext:
        typeof parsed.crossFileContext === "string"
          ? parsed.crossFileContext
          : "",
      diffHash: parsed.diffHash,
      stagedFiles: Array.isArray(parsed.stagedFiles)
        ? parsed.stagedFiles.map(String)
        : [],
      version: 1,
    };
  } catch {
    return null;
  }
}

export function saveCommitSummaryCache(
  cachePath: string,
  entry: CommitSummaryCache,
): void {
  if (!cachePath) return;
  try {
    const dir = path.dirname(cachePath);
    if (dir && !fs.existsSync(dir)) {
      fs.mkdirSync(dir, { recursive: true });
    }
    fs.writeFileSync(cachePath, `${JSON.stringify(entry, null, 2)}\n`, "utf8");
  } catch {
    // Never fail a commit if the local summary cache cannot be written.
  }
}

export function parseArgs(argv: string[]): {
  commitMsgFile: string;
  commitSource: string;
  commit: boolean;
  verbose: boolean;
  allGpu: boolean;
  noCache: boolean;
} {
  let commitMsgFile = "";
  let commitSource = "";
  let commit = false;
  let verbose = false;
  let allGpu = false;
  let noCache = false;

  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === "--commit-msg-file" || arg === "-CommitMsgFile") {
      commitMsgFile = argv[++i] ?? "";
    } else if (arg === "--commit-source" || arg === "-CommitSource") {
      commitSource = argv[++i] ?? "";
    } else if (arg === "--commit" || arg === "-Commit") {
      commit = true;
    } else if (arg === "--verbose" || arg === "-Verbose") {
      verbose = true;
    } else if (
      arg === "--no-cache" ||
      arg === "--fresh" ||
      arg === "-NoCache"
    ) {
      noCache = true;
    } else if (
      arg === "--all-gpu" ||
      arg === "--all-gpus" ||
      arg === "-AllGPU" ||
      arg === "-AllGpu" ||
      arg === "-AllGpus"
    ) {
      allGpu = true;
    }
  }

  return { allGpu, commit, commitMsgFile, commitSource, noCache, verbose };
}

export function runGit(args: string[]): string {
  try {
    return (
      execFileSync("git", args, {
        encoding: "utf8",
        maxBuffer: 50 * 1024 * 1024,
        stdio: ["ignore", "pipe", "ignore"],
      }) ?? ""
    );
  } catch {
    return "";
  }
}

export async function main(
  argv: string[] = process.argv.slice(2),
): Promise<void> {
  const { allGpu, commitMsgFile, commit, noCache, verbose } = parseArgs(argv);
  if (allGpu) {
    process.env.AI_FORCE_ALL_GPUS = "1";
  }
  const isHookMode = Boolean(commitMsgFile.trim());
  if (isHookMode && !fs.existsSync(commitMsgFile)) {
    process.exit(0);
  }

  const maxDiffChars =
    Number.parseInt(process.env.AI_COMMIT_MAX_DIFF_CHARS || "24000", 10) ||
    24000;
  const timeoutSec =
    Number.parseInt(process.env.AI_COMMIT_TIMEOUT_SEC || "120", 10) || 120;
  const tiersFile = process.env.AI_COMMIT_TIERS_FILE || "";
  const modelOverride = process.env.AI_COMMIT_MODEL || "";

  const diffStat = runGit(["diff", "--staged", "-M", "--stat"]).trim();
  if (!diffStat) {
    if (!isHookMode) {
      process.stderr.write("[ai-commit] No staged changes found.\n");
    }
    process.exit(0);
  }

  const stagedFiles = runGit(["diff", "--staged", "--name-only"])
    .split(/\r?\n/)
    .map((s) => s.trim())
    .filter(Boolean);
  const changeScopeSummary = formatChangeScopeSummary(stagedFiles);

  const ignorePathspecs = getSummaryIgnorePathspecs();
  const rawDiffBody = runGit([
    "diff",
    "--staged",
    "-M",
    "--no-color",
    "--",
    ".",
    ...ignorePathspecs,
  ]);
  const fullDiffBody = sortDiffByPriority(rawDiffBody);
  const gitDir = runGit(["rev-parse", "--git-dir"]).trim();
  const cacheDisabled =
    noCache ||
    process.env.AI_COMMIT_NO_CACHE === "1" ||
    process.env.AI_COMMIT_NO_CACHE?.toLowerCase() === "true";
  const diffHash = computeStagedDiffHash(diffStat, fullDiffBody);
  const summaryCachePath = resolveCommitSummaryCachePath(gitDir);

  let cachedSummary: CommitSummaryCache | null = null;
  if (!cacheDisabled) {
    cachedSummary = loadCommitSummaryCache(summaryCachePath, diffHash);
  }

  let batchedSummaries: BatchedDiffSummaryResult | null;
  if (cachedSummary?.batchedSummaries) {
    batchedSummaries = cachedSummary.batchedSummaries;
    process.stderr.write(
      `[ai-commit] Reusing cached map-reduce summaries for staged diff (${stagedFiles.length} files, hash ${diffHash.slice(0, 8)}).\n`,
    );
  } else {
    batchedSummaries = await invokeBatchedDiffSummary({
      diffText: fullDiffBody,
      logPrefix: "ai-commit",
      maxSinglePassChars: maxDiffChars,
      modelOverride,
      profile: "Commit",
      tiersFile,
      timeoutSec,
      useFileCache: !cacheDisabled,
      verboseLog: verbose,
    });
    if (batchedSummaries?.FormattedSummaries?.trim()) {
      saveCommitSummaryCache(summaryCachePath, {
        batchedSummaries,
        createdAt: new Date().toISOString(),
        crossFileContext: "",
        diffHash,
        stagedFiles,
        version: 1,
      });
    }
  }

  const compactedDiffStat = compactDiffStat(diffStat);
  let diffSection: string;
  if (batchedSummaries?.FormattedSummaries?.trim()) {
    const effectiveSummary =
      batchedSummaries.ReducedSummaries?.trim() ||
      batchedSummaries.FormattedSummaries;
    diffSection = `Per-file change summaries (derived from full staged diff):\n${effectiveSummary}`;
    if (stagedFiles.length >= 2) {
      let crossFileContext = cachedSummary?.crossFileContext?.trim() || "";
      if (!crossFileContext) {
        const crossFileRes = await analyzeCrossFileConnections({
          batchCount: batchedSummaries.BatchCount,
          changesContext: effectiveSummary,
          diffStat: compactedDiffStat,
          fileEntries: batchedSummaries.FileEntries,
          filePaths: stagedFiles,
          intraConnections: batchedSummaries.IntraConnections,
          logPrefix: "ai-commit-connections",
          modelOverride,
          profile: "Commit",
          skipIfSingleBatch: true,
          tiersFile,
          timeoutSec,
          verboseLog: verbose,
        });
        crossFileContext = crossFileRes.FormattedContext.trim();
        if (crossFileContext) {
          saveCommitSummaryCache(summaryCachePath, {
            batchedSummaries,
            createdAt: cachedSummary?.createdAt || new Date().toISOString(),
            crossFileContext,
            diffHash,
            stagedFiles,
            version: 1,
          });
        }
      }
      if (crossFileContext) {
        diffSection += `\n\n${crossFileContext}`;
      }
    }
  } else {
    let diffBody = fullDiffBody;
    if (diffBody.length > maxDiffChars) {
      diffBody = `${diffBody.slice(0, maxDiffChars)}\n... [diff truncated at ${maxDiffChars} chars]`;
    }
    diffSection = `Staged diff:\n${diffBody}`;
  }

  const commentLines: string[] = [];
  const messageLines: string[] = [];
  let existingMessage = "";
  if (isHookMode) {
    const rawLines = fs.readFileSync(commitMsgFile, "utf8").split(/\r?\n/);
    let inComments = false;
    for (const line of rawLines) {
      if (!inComments && /^\s*#/.test(line)) {
        inComments = true;
      }
      if (inComments) commentLines.push(line);
      else messageLines.push(line);
    }
    existingMessage = messageLines.join("\n").trim();
  }

  const systemPrompt = `You are a concise git commit message generator following Conventional Commits (semantic commits).
Analyze the staged diff carefully and return ONLY valid JSON matching the schema.

Rules:
- type: pick the single best Conventional Commit type: feat, fix, refactor, chore, docs, test, build, ci, perf, style.
  - Use "fix" for bug fixes, broken triggers/combos, nil/crash guards, or correcting wrong behavior. Do NOT label bug fixes as "feat".
  - Use "feat" ONLY when adding a genuinely new user-facing capability or option.
  - Use "test" ONLY when ALL changed files are tests or test infrastructure. If production/implementation code (e.g. under src/) is also modified to fix a bug or logic error found while writing tests, use "fix" (or "feat"/"refactor" as appropriate), NOT "test"—even if test files have far more changed lines.
- scope: short lowercase scope if changes are focused on one area (e.g. valheimraft, valheimvehicles, eldritch, modsync, scripts, hooks), or empty string "" if repo-wide. When both production code and tests are changed, scope to the production mod/area, NOT "tests".
- breaking: true ONLY if this breaks compatibility with the last publicly released version (never for unreleased major-version features, migrated aliases, or recipe/default tweaks); otherwise false.
- subject: specific, concrete imperative summary, <= 65 chars, lowercase start, no trailing period, no type/scope prefix.
  - Name the actual feature, bug, or behavior changed (e.g. "fix vehicle sail sync failing on client reconnect", NOT "enhance vehicle and sync handling").
  - When both production code and tests are changed, the subject MUST describe the production bug fix or behavior change, NOT "add tests".
  - NEVER use vague filler words like "enhance", "improve", "update handling", "refine logic", "adjust functionality", or "various changes".
  - If a draft commit message is provided, preserve the author's specific bug/feature description instead of generalizing it into file/module names.
- body: leave as empty string "" for single-purpose commits. Only include 1-3 brief, concrete '- ' bullet lines if there are multiple distinct changes that cannot fit in the subject (for example, when a commit fixes a production bug AND adds/updates tests, list the production fix(es) and the test coverage concisely). Never be verbose or generic.`;

  const scopeBlock = changeScopeSummary ? `${changeScopeSummary}\n\n` : "";
  const userPrompt = existingMessage
    ? `Refine and convert the following draft commit message into a concise semantic commit message that accurately reflects the staged changeset while preserving the author's intent.\n\nDraft commit message:\n${existingMessage}\n\n${scopeBlock}Staged diff summary:\n${compactedDiffStat}\n\n${diffSection}`
    : `Generate a concise semantic commit message for the following staged changeset.\n\n${scopeBlock}Staged diff summary:\n${compactedDiffStat}\n\n${diffSection}`;

  const jsonSchema = {
    properties: {
      body: { type: "string" },
      breaking: { type: "boolean" },
      scope: { type: "string" },
      subject: { type: "string" },
      type: {
        enum: [
          "feat",
          "fix",
          "refactor",
          "chore",
          "docs",
          "test",
          "build",
          "ci",
          "perf",
          "style",
        ],
        type: "string",
      },
    },
    required: ["type", "scope", "breaking", "subject", "body"],
    type: "object",
  };

  const aiResult = await invokeTieredChat({
    jsonSchema,
    logPrefix: "ai-commit",
    modelOverride,
    systemPrompt,
    taskDescription: "Generating semantic commit message",
    temperature: 0.2,
    tiersFile,
    timeoutSec,
    userPrompt,
    verboseLog: verbose,
  });

  if (!aiResult.Success) {
    process.stderr.write(
      `[ai-commit] Warning: ${aiResult.Error}. Keeping original message.\n`,
    );
    process.exit(0);
  }

  const model = aiResult.Model;
  let parsed: Record<string, unknown>;
  try {
    parsed = JSON.parse(aiResult.Content) as Record<string, unknown>;
  } catch {
    process.stderr.write(
      `[ai-commit] Warning: Could not parse JSON from ${model}. Keeping original message.\n`,
    );
    process.exit(0);
  }

  const allowedTypes = new Set([
    "feat",
    "fix",
    "refactor",
    "chore",
    "docs",
    "test",
    "build",
    "ci",
    "perf",
    "style",
  ]);
  const commitType = parsed.type
    ? String(parsed.type).trim().toLowerCase()
    : "";
  let commitScope = parsed.scope
    ? String(parsed.scope).trim().toLowerCase()
    : "";
  const isBreaking = Boolean(parsed.breaking);
  let commitSubject = parsed.subject
    ? String(parsed.subject).trim().replace(/\.+$/, "")
    : "";
  commitSubject = commitSubject
    .replace(
      /^(?:feat|fix|refactor|chore|docs|test|build|ci|perf|style)(?:\([^)]+\))?!?:\s*/i,
      "",
    )
    .trim();
  const commitBody = parsed.body ? String(parsed.body).trim() : "";

  if (!allowedTypes.has(commitType)) {
    process.stderr.write(
      `[ai-commit] Warning: Invalid commit type '${commitType}' from ${model}. Keeping original message.\n`,
    );
    process.exit(0);
  }
  if (
    !commitSubject ||
    commitSubject.length > 100 ||
    /[\r\n]/.test(commitSubject)
  ) {
    process.stderr.write(
      `[ai-commit] Warning: Subject failed sanity check from ${model}. Keeping original message.\n`,
    );
    process.exit(0);
  }
  if (
    /^(i cannot|i'm sorry|as an ai|sorry,|here is|sure,|cannot generate)/i.test(
      commitSubject,
    )
  ) {
    process.stderr.write(
      `[ai-commit] Warning: Refusal/chatter detected from ${model}. Keeping original message.\n`,
    );
    process.exit(0);
  }
  if (
    commitScope &&
    (commitScope.length > 30 || !/^[a-z0-9._/-]+$/.test(commitScope))
  ) {
    commitScope = "";
  }

  const bang = isBreaking ? "!" : "";
  const header = commitScope
    ? `${commitType}(${commitScope})${bang}: ${commitSubject}`
    : `${commitType}${bang}: ${commitSubject}`;

  const commitMessageLines = [header];
  if (commitBody) {
    commitMessageLines.push("");
    commitMessageLines.push(...commitBody.split(/\r?\n/));
  }

  if (isHookMode) {
    const outputLines = [...commitMessageLines];
    if (commentLines.length > 0) {
      outputLines.push("");
      outputLines.push(...commentLines);
    }
    fs.writeFileSync(commitMsgFile, `${outputLines.join("\n")}\n`, "utf8");

    if (gitDir) {
      const markerPath = path.join(gitDir, ".ai-commit-modified");
      fs.writeFileSync(markerPath, existingMessage, "utf8");
    }
  } else {
    const finalMessage = commitMessageLines.join("\n");
    if (commit) {
      execFileSync("git", ["commit", "--no-verify", "-m", finalMessage], {
        stdio: "inherit",
      });
    } else {
      process.stdout.write(`${finalMessage}\n`);
    }
  }
}

const isMain =
  process.argv[1] &&
  path.resolve(process.argv[1]) ===
    path.resolve(fileURLToPath(import.meta.url));

if (isMain) {
  await main();
}
