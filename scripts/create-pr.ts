#!/usr/bin/env node
/**
 * Creates or updates a GitHub Pull Request with AI-generated Description, Risks,
 * and optional Conventional Commit squash message using a local Ollama model.
 *
 * Usage:
 *   node scripts/create-pr.ts [options]
 *   .\mod.ps1 pr [options]
 */

import { execFileSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { createInterface } from "node:readline/promises";
import { fileURLToPath } from "node:url";
import { compactDiffStat } from "./ai-diff-fastpath.ts";
import {
  analyzeCrossFileConnections,
  type CrossFileConnection,
  type FileSummaryEntry,
  getSummaryIgnorePathspecs,
  invokeBatchedDiffSummary,
  invokeTieredChat,
  sortDiffByPriority,
} from "./ai-ollama-tier.ts";
import { formatFileSummaryCacheAsMap, runPrResearchAgent } from "./pr-agent.ts";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const REPO_ROOT = path.resolve(__dirname, "..");
const DEFAULT_BASE = "main";
const MAX_DIFF_CHARS = 24000;

export interface PrRuntimeConfig {
  allowDirtySquash?: boolean;
}

export function resolvePrRuntimeConfigPath(
  env: NodeJS.ProcessEnv = process.env,
): string {
  const explicit = env.PR_CONFIG_PATH?.trim();
  if (explicit) return path.resolve(explicit);
  if (env.VITEST || process.env.VITEST || env.NODE_ENV === "test") {
    return "";
  }
  return path.join(REPO_ROOT, ".pr-risks", "pr-config.json");
}

export function loadPrRuntimeConfig(configPath = ""): PrRuntimeConfig {
  const resolved = configPath.trim() || resolvePrRuntimeConfigPath();
  if (!resolved || !fs.existsSync(resolved)) return {};
  try {
    const parsed = JSON.parse(
      fs.readFileSync(resolved, "utf8"),
    ) as PrRuntimeConfig;
    return parsed && typeof parsed === "object" ? parsed : {};
  } catch {
    return {};
  }
}

export function isDirtySquashAllowed(
  opts: { allowDirty: boolean },
  env: NodeJS.ProcessEnv = process.env,
  configPath = "",
): boolean {
  if (opts.allowDirty) return true;
  const envVal = env.PR_ALLOW_DIRTY_SQUASH?.trim().toLowerCase();
  if (envVal === "1" || envVal === "true") return true;
  return loadPrRuntimeConfig(configPath).allowDirtySquash === true;
}

export async function promptConfirmInFlight(
  question: string,
): Promise<boolean> {
  const rl = createInterface({
    input: process.stdin,
    output: process.stderr,
  });
  try {
    const answer = (await rl.question(question)).trim().toLowerCase();
    if (!answer) return true;
    return answer === "y" || answer === "yes";
  } finally {
    rl.close();
  }
}

function isTestEnv(env: NodeJS.ProcessEnv = process.env): boolean {
  return Boolean(env.VITEST || process.env.VITEST || env.NODE_ENV === "test");
}

export interface PrRunArtifactPaths {
  branchLatestDir: string;
  globalLatestDir: string;
  runDir: string;
  runId: string;
}

export function sanitizePrRunSlug(branch: string): string {
  return (
    String(branch || "")
      .toLowerCase()
      .replace(/[^a-z0-9._-]+/g, "-")
      .replace(/-+/g, "-")
      .replace(/^-+|-+$/g, "") || "head"
  );
}

export function buildPrRunArtifactPaths(
  targetBranch: string,
  options: { now?: Date; repoRoot?: string } = {},
): PrRunArtifactPaths {
  const { now = new Date(), repoRoot = REPO_ROOT } = options;
  const pad = (n: number): string => String(n).padStart(2, "0");
  const runId = [
    now.getFullYear(),
    pad(now.getMonth() + 1),
    pad(now.getDate()),
    "-",
    pad(now.getHours()),
    pad(now.getMinutes()),
    pad(now.getSeconds()),
  ].join("");
  const slug = sanitizePrRunSlug(targetBranch);
  const globalLatestDir = path.join(repoRoot, ".pr-risks");
  const branchLatestDir = path.join(globalLatestDir, "runs", slug);
  return {
    branchLatestDir,
    globalLatestDir,
    runDir: path.join(branchLatestDir, runId),
    runId,
  };
}

function writePrArtifactWithAliases(params: {
  content: string;
  explicitPath?: string | null;
  fileName: string;
  latestAliasName: string;
  runPaths: PrRunArtifactPaths;
}): void {
  const { content, explicitPath, fileName, latestAliasName, runPaths } = params;
  if (explicitPath) {
    fs.mkdirSync(path.dirname(explicitPath), { recursive: true });
    fs.writeFileSync(explicitPath, content, "utf8");
  }
  if (isTestEnv()) return;
  const targets = [
    path.join(runPaths.runDir, fileName),
    path.join(runPaths.branchLatestDir, latestAliasName),
    path.join(runPaths.globalLatestDir, latestAliasName),
  ];
  for (const target of targets) {
    try {
      fs.mkdirSync(path.dirname(target), { recursive: true });
      fs.writeFileSync(target, content, "utf8");
    } catch {
      // Best-effort artifact archival; never fail PR creation/squash on cache I/O
    }
  }
}

function resolveAliasedInputPath(
  requestedPath: string | null,
  defaultAliasName: string,
  runPaths: PrRunArtifactPaths,
): string {
  if (!requestedPath) return "";
  const globalDefault = path.join(runPaths.globalLatestDir, defaultAliasName);
  if (path.resolve(requestedPath) === path.resolve(globalDefault)) {
    const branchAlias = path.join(runPaths.branchLatestDir, defaultAliasName);
    if (fs.existsSync(branchAlias)) return branchAlias;
  }
  return requestedPath;
}

function getLatestPrSummaryPath(): string {
  return path.join(REPO_ROOT, ".pr-risks", "latest-pr-summary.md");
}

function getLatestSquashMsgPath(): string {
  return path.join(REPO_ROOT, ".pr-risks", "latest-squash-msg.txt");
}

export function parseSavedPrSummaryMarkdown(markdown: string): {
  description: string;
  risksMarkdown: string;
  title: string;
} {
  const normalized = String(markdown || "")
    .replace(/\r\n/g, "\n")
    .trim();
  if (!normalized) {
    return {
      description: "",
      risksMarkdown: "No risks identified.",
      title: "",
    };
  }

  let title = "";
  let body = normalized;
  const titleMatch = body.match(/^#\s+([^\n]+)(?:\n|$)/);
  if (titleMatch) {
    title = titleMatch[1].trim();
    body = body.slice(titleMatch[0].length).trim();
  }

  const descMatch = /^##\s+Description\s*$/im.exec(body);
  const risksMatch = /^##\s+Risks\s*$/im.exec(body);

  let description = "";
  let risksMarkdown = "No risks identified.";

  if (descMatch && risksMatch) {
    if (descMatch.index < risksMatch.index) {
      description = body
        .slice(descMatch.index + descMatch[0].length, risksMatch.index)
        .trim();
      risksMarkdown =
        body.slice(risksMatch.index + risksMatch[0].length).trim() ||
        "No risks identified.";
    } else {
      risksMarkdown =
        body
          .slice(risksMatch.index + risksMatch[0].length, descMatch.index)
          .trim() || "No risks identified.";
      description = body.slice(descMatch.index + descMatch[0].length).trim();
    }
  } else if (descMatch) {
    description = body.slice(descMatch.index + descMatch[0].length).trim();
  } else if (risksMatch) {
    description = body.slice(0, risksMatch.index).trim();
    risksMarkdown =
      body.slice(risksMatch.index + risksMatch[0].length).trim() ||
      "No risks identified.";
  } else {
    description = body;
  }

  return {
    description,
    risksMarkdown,
    title,
  };
}

function countDirtyLines(porcelainOutput: string): number {
  return porcelainOutput
    .split(/\r?\n/)
    .map((l) => l.trim())
    .filter(Boolean).length;
}

export interface PrCliOptions {
  agent: boolean;
  allowDirty: boolean;
  base: string;
  target: string | null;
  commits: string[];
  update: boolean;
  model: string;
  title: string | null;
  draft: boolean;
  autoMerge: boolean;
  squash: boolean;
  squashMsgFile: string | null;
  prSummaryFile: string | null;
  useLastRun: boolean;
  keepBackup: boolean;
  skipSummary: boolean;
  dryRun: boolean;
  verbose: boolean;
  saveMap: string | null;
  mapFile: string | null;
  maxSteps: number;
  saveConnections: string | null;
  skipConnections: boolean;
  connectionsOnly: boolean;
  commitsOnly: boolean;
  commitsFrom: string | null;
  allGpu: boolean;
  fullDiff: boolean;
  noCache: boolean;
  help: boolean;
}

export interface FeatureGroup {
  area?: string;
  changes?: string[];
}

export interface PrRisk {
  description?: string;
  type?: string;
  level?: string;
}

export interface SquashParsed {
  type?: string;
  scope?: string;
  breaking?: boolean;
  subject?: string;
  feature_groups?: FeatureGroup[];
  new_prefabs?: string[];
  breaking_changes?: string[];
  user_facing_changes?: string[];
  technical_changes?: string[];
  body?: string;
}

export interface UnreleasedMajorVersionInfo {
  currentMajor: number | null;
  currentVersion: string;
  isUnreleasedMajor: boolean;
  latestReleasedMajor: number | null;
  latestReleasedTag: string;
  latestReleasedVersion: string;
}

const STABLE_SUITE_TAG_RE =
  /^(?:ValheimRAFT|VehicleCore)-v(\d+)\.(\d+)\.(\d+)$/;

function resolveGitDirs(repoRoot: string): string[] {
  const dotGitPath = path.join(repoRoot, ".git");
  const stat = fs.statSync(dotGitPath);
  let gitDir = dotGitPath;
  if (stat.isFile()) {
    const content = fs.readFileSync(dotGitPath, "utf8");
    const match = /^gitdir:\s*(.+?)\s*$/im.exec(content);
    if (!match) return [];
    gitDir = path.resolve(repoRoot, match[1]);
  } else if (!stat.isDirectory()) {
    return [];
  }

  const dirs = [gitDir];
  const commonDirFile = path.join(gitDir, "commondir");
  if (fs.existsSync(commonDirFile)) {
    const commonRel = fs.readFileSync(commonDirFile, "utf8").trim();
    if (commonRel) {
      const commonDir = path.resolve(gitDir, commonRel);
      if (commonDir !== gitDir) dirs.push(commonDir);
    }
  }
  return dirs;
}

function collectLooseTagNames(tagsRoot: string, prefix = ""): string[] {
  if (!fs.existsSync(tagsRoot)) return [];
  const names: string[] = [];
  for (const entry of fs.readdirSync(tagsRoot, { withFileTypes: true })) {
    const fullPath = path.join(tagsRoot, entry.name);
    const relName = prefix ? `${prefix}/${entry.name}` : entry.name;
    if (entry.isDirectory()) {
      names.push(...collectLooseTagNames(fullPath, relName));
    } else if (entry.isFile()) {
      names.push(relName);
    }
  }
  return names;
}

function compareSemver(
  a: [number, number, number],
  b: [number, number, number],
): number {
  if (a[0] !== b[0]) return a[0] - b[0];
  if (a[1] !== b[1]) return a[1] - b[1];
  return a[2] - b[2];
}

export function detectUnreleasedMajorVersion(
  repoRoot: string = REPO_ROOT,
): UnreleasedMajorVersionInfo {
  const empty: UnreleasedMajorVersionInfo = {
    currentMajor: null,
    currentVersion: "",
    isUnreleasedMajor: false,
    latestReleasedMajor: null,
    latestReleasedTag: "",
    latestReleasedVersion: "",
  };

  try {
    const propsPath = path.join(repoRoot, "build", "valheimraft_version.props");
    if (!fs.existsSync(propsPath)) return empty;
    const propsXml = fs.readFileSync(propsPath, "utf8");
    const verMatch = /<Version>\s*(\d+)\.(\d+)\.(\d+)\s*<\/Version>/i.exec(
      propsXml,
    );
    if (!verMatch) return empty;

    const currentMajor = Number.parseInt(verMatch[1], 10);
    const currentVersion = `${verMatch[1]}.${verMatch[2]}.${verMatch[3]}`;

    const tagNames = new Set<string>();
    for (const gitDir of resolveGitDirs(repoRoot)) {
      for (const name of collectLooseTagNames(
        path.join(gitDir, "refs", "tags"),
      )) {
        tagNames.add(name);
      }
      const packedRefsPath = path.join(gitDir, "packed-refs");
      if (fs.existsSync(packedRefsPath)) {
        const packed = fs.readFileSync(packedRefsPath, "utf8");
        for (const line of packed.split(/\r?\n/)) {
          const refMatch = /^[0-9a-f]+\s+refs\/tags\/(.+)$/i.exec(line.trim());
          if (refMatch) tagNames.add(refMatch[1]);
        }
      }
    }

    let bestSemver: [number, number, number] | null = null;
    let bestTag = "";
    for (const tag of tagNames) {
      const m = STABLE_SUITE_TAG_RE.exec(tag);
      if (!m) continue;
      const semver: [number, number, number] = [
        Number.parseInt(m[1], 10),
        Number.parseInt(m[2], 10),
        Number.parseInt(m[3], 10),
      ];
      if (!bestSemver || compareSemver(semver, bestSemver) > 0) {
        bestSemver = semver;
        bestTag = tag;
      }
    }

    if (!bestSemver) {
      return {
        ...empty,
        currentMajor,
        currentVersion,
      };
    }

    return {
      currentMajor,
      currentVersion,
      isUnreleasedMajor: currentMajor > bestSemver[0],
      latestReleasedMajor: bestSemver[0],
      latestReleasedTag: bestTag,
      latestReleasedVersion: `${bestSemver[0]}.${bestSemver[1]}.${bestSemver[2]}`,
    };
  } catch {
    return empty;
  }
}

export function showUsage(): void {
  process.stdout.write(`Usage:
  node scripts/create-pr.ts [options]
  .\\mod.ps1 pr [options]

Options:
  --base <branch>      Base branch to target (default: main)
  --target <branch>    Head branch to summarize or create (alias: --branch; default: current branch, or auto-generated with --commits)
  --commits <refs...>  Cherry-pick specific commit SHAs or ranges (e.g. a1b2c3 d4e5f6 or a1b2c3..d4e5f6) onto --base in an isolated temporary worktree (safe with dirty trees / mid-flight work; repeatable or comma-separated; alias: --commit)
  -u, --update         Update existing PR's Description and Risks (creates PR if none exists)
  --model <name>       Override local Ollama model (default: VRAM-aware tier, or $PR_AI_MODEL)
  --title <text>       Explicit PR title (create mode only)
  --draft              Create PR as a draft (create mode only)
  --auto-merge         Enable rebase auto-merge on the PR after creating/updating it
  --squash             Squash branch commits into one AI-summarized commit and force-push with lease
  --allow-dirty        Allow --squash with uncommitted changes (uses git commit-tree to squash HEAD only without touching working tree; alias: --ignore-dirty)
  --use-squash-msg     Reuse .pr-risks/latest-squash-msg.txt instead of regenerating the squash commit message
  --squash-msg-file <path>  Load pre-generated squash commit message from a specific file
  --use-pr-summary     Reuse .pr-risks/latest-pr-summary.md (title, description, and risks) instead of regenerating PR summary
  --pr-summary-file <path>  Load pre-generated PR summary markdown from a specific file
  --use-last-run       Combo flag: reuse saved PR summary, squash message, and map from the last run (zero LLM calls; skips connections)
  --keep-backup        Keep the auto-created pre-squash backup branch after a successful squash + PR update
  --skip-summary       Skip Ollama AI summarization; just push and create PR from template
  --dry-run            Print generated output (including squash message) without squashing, pushing, or updating PR
  -v, --verbose        Print detailed per-file line counts, token counts, tok/s, and timing diagnostics
  --save-map <path>          Override path to save per-file map-reduce summaries (default: .pr-risks/latest-map.txt)
  --use-map                  Reuse .pr-risks/latest-map.txt (skips per-file AI map phase)
  --map-file <path>          Load pre-computed per-file summaries from a specific file (skips per-file AI map phase)
  --save-connections <path>  Override path to save cross-file connections JSON (default: .pr-risks/latest-connections.json)
  --skip-connections         Skip follow-up cross-file connections & implications analysis
  --connections-only         Run map + cross-file connections analysis and print JSON to stdout without creating/updating PR
  --commits-only             Skip per-file diff map phase and summarize from existing semantic commits + diff stat
  --commits-from <ref> Pull semantic commits from another branch/ref (implies --commits-only; e.g. pre-squash branch)
  --agent              Run bounded agentic research loop over git and optional latest-map.txt (avoids num_ctx caps on huge PRs)
  --max-steps <n>      Max tool-call steps for --agent mode (default: 8, max: 20)
  --full-diff          Disable deterministic fast-path pre-summarization (send mechanical moves, tests, translations, and docs to LLM)
  --no-cache           Bypass the incremental per-file summary cache (.pr-risks/file-summary-cache.jsonl)
  -AllGPU, --all-gpu   Force running all available GPUs (overrides smart GPU routing floor)
  -h, --help           Show this help message
`);
}

export function parsePrCliArgs(argv: string[]): PrCliOptions {
  const opts: PrCliOptions = {
    agent: false,
    allGpu: false,
    allowDirty: false,
    autoMerge: false,
    base: DEFAULT_BASE,
    commits: [],
    commitsFrom: null,
    commitsOnly: false,
    connectionsOnly: false,
    draft: false,
    dryRun: false,
    fullDiff: false,
    help: false,
    keepBackup: false,
    mapFile: null,
    maxSteps: 8,
    model: process.env.PR_AI_MODEL || "",
    noCache: false,
    prSummaryFile: null,
    saveConnections: null,
    saveMap: null,
    skipConnections: false,
    skipSummary: false,
    squash: false,
    squashMsgFile: null,
    target: null,
    title: null,
    update: false,
    useLastRun: false,
    verbose: false,
  };

  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (!arg?.trim()) continue;

    switch (arg) {
      case "--help":
      case "-h":
      case "-Help":
        opts.help = true;
        break;
      case "--update":
      case "-u":
      case "-Update":
        opts.update = true;
        break;
      case "--draft":
      case "-Draft":
        opts.draft = true;
        break;
      case "--auto-merge":
      case "-AutoMerge":
        opts.autoMerge = true;
        break;
      case "--all-gpu":
      case "--all-gpus":
      case "-AllGPU":
      case "-AllGpu":
      case "-AllGpus":
        opts.allGpu = true;
        break;
      case "--full-diff":
      case "-FullDiff":
        opts.fullDiff = true;
        break;
      case "--no-cache":
      case "--fresh":
      case "-NoCache":
        opts.noCache = true;
        break;
      case "--agent":
      case "-Agent":
        opts.agent = true;
        break;
      case "--max-steps":
      case "-MaxSteps":
        if (i + 1 >= argv.length)
          throw new Error(`Missing value for '${arg}'.`);
        opts.maxSteps = Math.min(
          20,
          Math.max(1, Number.parseInt(argv[++i], 10) || 8),
        );
        break;
      case "--squash":
      case "-Squash":
        opts.squash = true;
        break;
      case "--allow-dirty":
      case "-AllowDirty":
      case "--ignore-dirty":
      case "-IgnoreDirty":
        opts.allowDirty = true;
        break;
      case "--use-squash-msg":
      case "-UseSquashMsg":
        opts.squashMsgFile = getLatestSquashMsgPath();
        break;
      case "--squash-msg-file":
      case "-SquashMsgFile":
        if (i + 1 >= argv.length)
          throw new Error(`Missing value for '${arg}'.`);
        opts.squashMsgFile = argv[++i];
        break;
      case "--use-pr-summary":
      case "-UsePrSummary":
        opts.prSummaryFile = getLatestPrSummaryPath();
        break;
      case "--pr-summary-file":
      case "-PrSummaryFile":
        if (i + 1 >= argv.length)
          throw new Error(`Missing value for '${arg}'.`);
        opts.prSummaryFile = argv[++i];
        break;
      case "--use-last-run":
      case "-UseLastRun":
        opts.useLastRun = true;
        opts.prSummaryFile = opts.prSummaryFile ?? getLatestPrSummaryPath();
        opts.squashMsgFile = opts.squashMsgFile ?? getLatestSquashMsgPath();
        opts.mapFile =
          opts.mapFile ?? path.join(REPO_ROOT, ".pr-risks", "latest-map.txt");
        opts.skipConnections = true;
        break;
      case "--keep-backup":
      case "-KeepBackup":
        opts.keepBackup = true;
        break;
      case "--skip-summary":
      case "-SkipSummary":
        opts.skipSummary = true;
        break;
      case "--dry-run":
      case "-DryRun":
        opts.dryRun = true;
        break;
      case "--verbose":
      case "-v":
      case "-Verbose":
        opts.verbose = true;
        break;
      case "--use-map":
      case "-UseMap":
        opts.mapFile = path.join(REPO_ROOT, ".pr-risks", "latest-map.txt");
        break;
      case "--commits-only":
      case "-CommitsOnly":
        opts.commitsOnly = true;
        break;
      case "--skip-connections":
      case "-SkipConnections":
        opts.skipConnections = true;
        break;
      case "--connections-only":
      case "-ConnectionsOnly":
        opts.connectionsOnly = true;
        break;
      case "--save-connections":
      case "-SaveConnections":
        if (i + 1 >= argv.length)
          throw new Error(`Missing value for '${arg}'.`);
        opts.saveConnections = argv[++i];
        break;
      case "--save-map":
      case "-SaveMap":
        if (i + 1 >= argv.length)
          throw new Error(`Missing value for '${arg}'.`);
        opts.saveMap = argv[++i];
        break;
      case "--map-file":
      case "-MapFile":
        if (i + 1 >= argv.length)
          throw new Error(`Missing value for '${arg}'.`);
        opts.mapFile = argv[++i];
        break;
      case "--commits-from":
      case "-CommitsFrom":
        if (i + 1 >= argv.length)
          throw new Error(`Missing value for '${arg}'.`);
        opts.commitsFrom = argv[++i];
        opts.commitsOnly = true;
        break;
      case "--base":
      case "-Base":
        if (i + 1 >= argv.length)
          throw new Error(`Missing value for '${arg}'.`);
        opts.base = argv[++i];
        break;
      case "--commits":
      case "--commit":
      case "-Commits":
      case "-Commit": {
        let added = 0;
        while (i + 1 < argv.length && !argv[i + 1].startsWith("-")) {
          const raw = argv[++i];
          const parts = raw
            .split(/[\s,]+/)
            .map((s) => s.trim())
            .filter(Boolean);
          for (const part of parts) {
            opts.commits.push(part);
            added++;
          }
        }
        if (added === 0) {
          throw new Error(`Missing value for '${arg}'.`);
        }
        break;
      }
      case "--target":
      case "-Target":
      case "--branch":
      case "-Branch":
        if (i + 1 >= argv.length)
          throw new Error(`Missing value for '${arg}'.`);
        opts.target = argv[++i];
        break;
      case "--model":
      case "-Model":
        if (i + 1 >= argv.length)
          throw new Error(`Missing value for '${arg}'.`);
        opts.model = argv[++i];
        break;
      case "--title":
      case "-Title":
        if (i + 1 >= argv.length)
          throw new Error(`Missing value for '${arg}'.`);
        opts.title = argv[++i];
        break;
      default:
        throw new Error(
          `Unknown argument: '${arg}'. Run with --help for usage.`,
        );
    }
  }

  return opts;
}

export function buildSquashBackupBranchName(
  branch: string,
  now: Date = new Date(),
): string {
  const sanitized =
    branch
      .replace(/[^A-Za-z0-9._-]+/g, "-")
      .replace(/-+/g, "-")
      .replace(/^-+|-+$/g, "") || "head";
  const pad = (n: number): string => String(n).padStart(2, "0");
  const stamp = [
    now.getFullYear(),
    pad(now.getMonth() + 1),
    pad(now.getDate()),
    "-",
    pad(now.getHours()),
    pad(now.getMinutes()),
    pad(now.getSeconds()),
  ].join("");
  return `backup/pre-squash-${sanitized}-${stamp}`;
}

export function buildCherryPickBranchName(
  title: string | null,
  commitLines: string[],
  options?: { featureGroupCount?: number },
): string {
  const firstCommitSubject = commitLines[0] || "";
  const prefixRe =
    /^(epic|feat|fix|bug|refactor|chore|docs|test|build|ci|perf|style)(?:\([^)]+\))?!?:\s*/i;

  const extractType = (text: string): string => {
    const match = text.trim().match(prefixRe);
    return match ? match[1].toLowerCase() : "";
  };

  const titleType = title ? extractType(title) : "";
  const commitTypes = commitLines.map(extractType).filter(Boolean);
  const featCount = commitTypes.filter((t) => t === "feat").length;
  const featureGroupCount = options?.featureGroupCount ?? 0;

  let prefix: "feat" | "fix" | "chore" | "epic" = "chore";
  if (
    titleType === "epic" ||
    commitTypes.includes("epic") ||
    featureGroupCount >= 6 ||
    (commitLines.length >= 20 && featCount >= 5)
  ) {
    prefix = "epic";
  } else if (titleType === "feat" || (!titleType && featCount > 0)) {
    prefix = "feat";
  } else if (
    titleType === "fix" ||
    titleType === "bug" ||
    (!titleType && (commitTypes.includes("fix") || commitTypes.includes("bug")))
  ) {
    prefix = "fix";
  }

  const rawSource = (title?.trim() || firstCommitSubject || "changes")
    .replace(prefixRe, "")
    .toLowerCase();
  let slug = rawSource
    .replace(/[^a-z0-9]+/g, "-")
    .replace(/-+/g, "-")
    .replace(/^-+|-+$/g, "");
  if (slug.length > 48) {
    const sliced = slug.slice(0, 48);
    const lastDash = sliced.lastIndexOf("-");
    slug = (lastDash > 20 ? sliced.slice(0, lastDash) : sliced).replace(
      /-+$/,
      "",
    );
  }
  return `${prefix}/${slug || "changes"}`;
}

export function resolveCommitSpecs(specs: string[]): string[] {
  const seen = new Set<string>();
  const resolved: string[] = [];

  for (const spec of specs) {
    const trimmed = spec.trim();
    if (!trimmed) continue;

    if (trimmed.includes("..")) {
      const shas = runCommand("git", ["rev-list", "--reverse", trimmed])
        .stdout.split(/\r?\n/)
        .map((s) => s.trim())
        .filter(Boolean);
      if (shas.length === 0) {
        throw new Error(`Commit range '${trimmed}' matched no commits.`);
      }
      for (const sha of shas) {
        if (!seen.has(sha)) {
          seen.add(sha);
          resolved.push(sha);
        }
      }
    } else {
      const sha = runCommand("git", [
        "rev-parse",
        "--verify",
        `${trimmed}^{commit}`,
      ]).stdout.trim();
      if (!sha) {
        throw new Error(`Failed to resolve commit '${trimmed}'.`);
      }
      if (!seen.has(sha)) {
        seen.add(sha);
        resolved.push(sha);
      }
    }
  }

  if (resolved.length === 0) {
    throw new Error("No valid commits specified.");
  }
  return resolved;
}

function cleanupIsolatedWorktree(worktreeDir: string): void {
  runCommand("git", ["worktree", "remove", "--force", worktreeDir], {
    allowFailure: true,
  });
  try {
    if (fs.existsSync(worktreeDir)) {
      fs.rmSync(worktreeDir, { force: true, recursive: true });
    }
  } catch {
    // Best-effort cleanup of temp worktree directory
  }
  runCommand("git", ["worktree", "prune"], { allowFailure: true });
}

function pushIsolatedBranch(
  worktreeDir: string,
  targetBranch: string,
  allowForceWithLease: boolean,
): void {
  const refspec = `HEAD:refs/heads/${targetBranch}`;
  if (allowForceWithLease) {
    const fetchRes = runCommand("git", ["fetch", "origin", targetBranch], {
      allowFailure: true,
      cwd: worktreeDir,
    });
    if (fetchRes.exitCode === 0) {
      process.stderr.write(
        `Force-pushing isolated branch '${targetBranch}' with lease...\n`,
      );
      runCommand("git", ["push", "--force-with-lease", "origin", refspec], {
        cwd: worktreeDir,
      });
      return;
    }
  }
  process.stderr.write(
    `Pushing isolated branch '${targetBranch}' to origin...\n`,
  );
  runCommand("git", ["push", "origin", refspec], { cwd: worktreeDir });
}

function runCommand(
  cmd: string,
  args: string[],
  options: {
    allowFailure?: boolean;
    cwd?: string;
    env?: NodeJS.ProcessEnv;
  } = {},
): { exitCode: number; stdout: string; stderr: string } {
  try {
    const execOptions: {
      cwd: string;
      encoding: "utf8";
      env?: NodeJS.ProcessEnv;
      maxBuffer: number;
      stdio: ["ignore", "pipe", "pipe"];
    } = {
      cwd: options.cwd ?? REPO_ROOT,
      encoding: "utf8",
      maxBuffer: 50 * 1024 * 1024,
      stdio: ["ignore", "pipe", "pipe"],
    };
    if (options.env) {
      execOptions.env = { ...process.env, ...options.env };
    }
    const stdout = execFileSync(cmd, args, execOptions);
    return { exitCode: 0, stderr: "", stdout };
  } catch (err: unknown) {
    const e = err as {
      status?: number;
      stdout?: string | Buffer;
      stderr?: string | Buffer;
      message?: string;
    };
    const exitCode = typeof e.status === "number" ? e.status : 1;
    const stdout = e.stdout ? String(e.stdout) : "";
    const stderr = e.stderr ? String(e.stderr) : e.message || "";
    if (!options.allowFailure) {
      throw new Error(
        `${cmd} ${args.join(" ")} failed (exit ${exitCode}): ${(stderr || stdout).trim()}`,
      );
    }
    return { exitCode, stderr, stdout };
  }
}

export function formatRiskLevelBadge(level?: string): string {
  const normalized = (level || "").trim().toLowerCase();
  if (normalized === "high") return "🔴 High";
  if (normalized === "medium") return "🟡 Medium";
  return "🟢 Low";
}

function escapeMarkdownCell(text?: string): string {
  return (text || "").replace(/\r?\n/g, " ").trim().replace(/\|/g, "\\|");
}

const SPECULATIVE_RISK_PATTERNS: RegExp[] = [
  /\b(?:missing or renamed|if\s+[\w.`'"]+\s+is\s+(?:renamed|removed|changed)|renamed or removed)\b/i,
  /\b(?:if\s+they\s+fall\s+out\s+of\s+sync|fall\s+out\s+of\s+sync)\b/i,
  /\ba\s+(?:key\/field|field\/key|key|field|threshold|signature)\s+mismatch\b/i,
  /\bmismatched\s+(?:thresholds?|keys?|fields?|signatures?)\b.*\b(?:can|may|could)\b/i,
  /\bdivergence\s+(?:causes?|can|may|could)\b/i,
  /\bif\s+(?:any\s+consumer|the\s+validation|either\s+side)\b.*\b(?:diverge|stale|mismatch|out\s+of\s+sync)\b/i,
  /\b(?:if\s+not\s+thoroughly\s+tested|may\s+introduce\s+bugs|may\s+cause\s+issues\s+if\s+not\s+tested)\b/i,
];

function isSpeculativeRiskDescription(description: string): boolean {
  const trimmed = description.trim();
  if (!trimmed) return true;
  if (
    /\bthrows?\s+MissingMethodException\b/i.test(trimmed) &&
    /\b(?:missing|renamed|removed|if|may|could|can|signature)\b/i.test(trimmed)
  ) {
    return true;
  }
  return SPECULATIVE_RISK_PATTERNS.some((pattern) => pattern.test(trimmed));
}

export function filterSpeculativeRisks(risks?: PrRisk[]): PrRisk[] {
  if (!risks || risks.length === 0) return [];
  return risks.filter(
    (r) =>
      r &&
      typeof r.description === "string" &&
      !isSpeculativeRiskDescription(r.description),
  );
}

export function formatRisksMarkdown(risks?: PrRisk[]): string {
  if (!risks || risks.length === 0) return "No risks identified.";
  const valid = risks
    .filter(
      (r) =>
        r &&
        typeof r.description === "string" &&
        r.description.trim().length > 0,
    )
    .map((r) => ({
      description: escapeMarkdownCell(r.description),
      level: formatRiskLevelBadge(r.level),
      type: escapeMarkdownCell(r.type?.trim() ? r.type : "General"),
    }));

  if (valid.length === 0) return "No risks identified.";

  const lines = [
    "| Risk Description | Risk Type | Risk Level |",
    "| --- | --- | --- |",
    ...valid.map((r) => `| ${r.description} | ${r.type} | ${r.level} |`),
  ];
  return lines.join("\n");
}

export function replaceMarkerOrHeadingSection(
  body: string,
  markerName: string,
  headingTitle: string,
  newContent: string,
): string {
  const startMarker = `<!-- AI:${markerName}:START -->`;
  const endMarker = `<!-- AI:${markerName}:END -->`;
  const wrappedBlock = `${startMarker}\n${newContent.trim()}\n${endMarker}`;
  const normalized = (body || "").replace(/\r\n/g, "\n");

  const esc = (s: string) => s.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
  const markerRe = new RegExp(`${esc(startMarker)}[\\s\\S]*?${esc(endMarker)}`);
  if (markerRe.test(normalized)) {
    return normalized.replace(markerRe, () => wrappedBlock);
  }

  const headingRe = new RegExp(
    `(^##\\s+${esc(headingTitle)}\\s*\\n)([\\s\\S]*?)(?=^##\\s+|$)`,
    "m",
  );
  if (headingRe.test(normalized)) {
    return normalized.replace(
      headingRe,
      (_m, heading: string) => `${heading}${wrappedBlock}\n\n`,
    );
  }

  const trimmed = normalized.trimEnd();
  if (!trimmed) {
    return `## ${headingTitle}\n${wrappedBlock}\n`;
  }
  return `${trimmed}\n\n## ${headingTitle}\n${wrappedBlock}\n`;
}

export function updatePrBodySections(
  existingBody: string,
  descriptionMarkdown: string,
  risksMarkdown: string,
): string {
  let updated = replaceMarkerOrHeadingSection(
    existingBody,
    "DESCRIPTION",
    "Description",
    descriptionMarkdown,
  );
  updated = replaceMarkerOrHeadingSection(
    updated,
    "RISKS",
    "Risks",
    risksMarkdown,
  );
  return `${updated.trimEnd()}\n`;
}

export function formatBulletLines(items?: string[]): string[] {
  if (!items || items.length === 0) return [];
  const seen = new Set<string>();
  const lines: string[] = [];
  for (const item of items) {
    if (typeof item !== "string") continue;
    const cleaned = item
      .replace(/\r?\n/g, " ")
      .replace(/^\s*[-*•]\s*/, "")
      .trim();
    if (!cleaned) continue;
    const key = cleaned.toLowerCase();
    if (seen.has(key)) continue;
    seen.add(key);
    lines.push(`- ${cleaned}`);
  }
  return lines;
}

function mergeFeatureGroups(
  groups?: FeatureGroup[],
): Array<{ area: string; changes: string[] }> {
  const merged = new Map<
    string,
    { area: string; changes: string[]; seen: Set<string> }
  >();
  for (const group of groups || []) {
    if (!group) continue;
    const area = (group.area || "").trim().replace(/:+$/, "");
    const changes = formatBulletLines(group.changes);
    if (!area || changes.length === 0) continue;
    const key = area.toLowerCase();
    if (!merged.has(key)) {
      merged.set(key, { area, changes: [], seen: new Set<string>() });
    }
    const entry = merged.get(key);
    if (!entry) continue;
    for (const bullet of changes) {
      const bKey = bullet.toLowerCase();
      if (!entry.seen.has(bKey)) {
        entry.seen.add(bKey);
        entry.changes.push(bullet);
      }
    }
  }
  return Array.from(merged.values()).map(({ area, changes }) => ({
    area,
    changes,
  }));
}

export function formatPrDescriptionMarkdown(input: {
  featureGroups?: FeatureGroup[];
  newPrefabs?: string[];
  breakingChanges?: string[];
  userFacingChanges?: string[];
  technicalChanges?: string[];
}): string {
  const mergedGroups = mergeFeatureGroups(input.featureGroups);
  const userLines =
    mergedGroups.length === 0 ? formatBulletLines(input.userFacingChanges) : [];
  const prefabLines = formatBulletLines(input.newPrefabs);
  const breakingLines = formatBulletLines(input.breakingChanges);
  const techLines = formatBulletLines(input.technicalChanges);

  const sections: string[] = [];
  if (mergedGroups.length > 0) {
    const blocks = mergedGroups.map(
      (g) => `- **${g.area}:**\n${g.changes.map((c) => `  ${c}`).join("\n")}`,
    );
    sections.push(`### ✨ User-Facing Changes\n${blocks.join("\n")}`);
  } else if (userLines.length > 0) {
    sections.push(`### ✨ User-Facing Changes\n${userLines.join("\n")}`);
  } else {
    sections.push(
      "### ✨ User-Facing Changes\n_No user-facing changes (internal/maintenance only)._",
    );
  }

  if (prefabLines.length > 0) {
    sections.push(`### 🧱 New Prefabs\n${prefabLines.join("\n")}`);
  }

  if (breakingLines.length > 0) {
    sections.push(`### ⚠️ Breaking Changes\n${breakingLines.join("\n")}`);
  }

  if (techLines.length > 0) {
    sections.push(`### 🛠️ Technical Changes\n${techLines.join("\n")}`);
  }

  return sections.join("\n\n");
}

const ALLOWED_TYPES = new Set([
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

export function formatSquashCommitMessage(
  parsed: SquashParsed,
  options?: { suppressBreaking?: boolean },
): string {
  const suppressBreaking = Boolean(options?.suppressBreaking);
  const commitType = (parsed.type || "").trim().toLowerCase();
  let commitScope = (parsed.scope || "").trim().toLowerCase();
  const isBreaking = suppressBreaking ? false : Boolean(parsed.breaking);
  let commitSubject = (parsed.subject || "").trim().replace(/\.+$/, "");
  commitSubject = commitSubject
    .replace(
      /^(?:feat|fix|refactor|chore|docs|test|build|ci|perf|style)(?:\([^)]+\))?!?:\s*/i,
      "",
    )
    .trim();

  if (!ALLOWED_TYPES.has(commitType)) {
    throw new Error(
      `Invalid squash commit type '${commitType}' returned by Ollama.`,
    );
  }
  if (!commitSubject || /[\r\n]/.test(commitSubject)) {
    throw new Error(
      `Squash commit subject failed validation: '${commitSubject}'.`,
    );
  }
  if (commitSubject.length > 72) {
    let trimmed = commitSubject.slice(0, 72);
    const lastSpace = trimmed.lastIndexOf(" ");
    if (lastSpace > 20) trimmed = trimmed.slice(0, lastSpace);
    commitSubject = trimmed.replace(/[ ,;:]+$/, "");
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

  const mergedGroups = mergeFeatureGroups(parsed.feature_groups);
  const userLines =
    mergedGroups.length === 0
      ? formatBulletLines(parsed.user_facing_changes)
      : [];
  const prefabLines = formatBulletLines(parsed.new_prefabs);
  const breakingLines = suppressBreaking
    ? []
    : formatBulletLines(parsed.breaking_changes);
  const techLines = formatBulletLines(parsed.technical_changes);

  if (
    mergedGroups.length > 0 ||
    userLines.length > 0 ||
    prefabLines.length > 0 ||
    breakingLines.length > 0 ||
    techLines.length > 0
  ) {
    const sections: string[] = [];
    if (mergedGroups.length > 0) {
      const blocks = mergedGroups.map(
        (g) => `- ${g.area}:\n${g.changes.map((c) => `  ${c}`).join("\n")}`,
      );
      sections.push(`Major Features:\n${blocks.join("\n\n")}`);
    } else if (userLines.length > 0) {
      sections.push(`User-Facing Changes:\n${userLines.join("\n")}`);
    }
    if (prefabLines.length > 0) {
      sections.push(`New Prefabs:\n${prefabLines.join("\n")}`);
    }
    if (techLines.length > 0) {
      sections.push(`Technical Changes:\n${techLines.join("\n")}`);
    }
    if (breakingLines.length > 0) {
      sections.push(`BREAKING CHANGE:\n${breakingLines.join("\n")}`);
    }
    return `${header}\n\n${sections.join("\n\n")}`;
  }

  const commitBody = (parsed.body || "").replace(/\r\n/g, "\n").trim();
  return commitBody ? `${header}\n\n${commitBody}` : header;
}

export function getDefaultPrTitle(
  targetBranch: string,
  commitLines: string[],
): string {
  if (commitLines.length === 1 && commitLines[0].trim()) {
    return commitLines[0].trim();
  }
  let clean = targetBranch.replace(
    /^(?:feat|fix|chore|epic|refactor|docs|ci|build)\//i,
    "",
  );
  clean = clean.replace(/[-_]+/g, " ").trim();
  if (!clean) return targetBranch;
  return clean.replace(/\b\w/g, (c) => c.toUpperCase());
}

export function resolvePrTitle(params: {
  explicitTitle?: string | null;
  squashCommitMessage?: string;
  aiTitle?: string;
  targetBranch: string;
  commitLines: string[];
}): string {
  const explicit = params.explicitTitle?.trim();
  if (explicit) return explicit;

  const squashHeader = (params.squashCommitMessage || "")
    .split(/\r?\n/)
    .map((line) => line.trim())
    .find(Boolean);
  if (squashHeader) return squashHeader;

  const aiTitle = (params.aiTitle || "")
    .replace(/\r?\n/g, " ")
    .trim()
    .replace(/\.+$/, "");
  if (aiTitle) return aiTitle;

  return getDefaultPrTitle(params.targetBranch, params.commitLines);
}

async function generateSquashCommitMessage(params: {
  model: string;
  baseBranch: string;
  targetBranch: string;
  diffStat: string;
  changesContext: string;
  crossFileConnections?: string;
  verbose: boolean;
}): Promise<string> {
  const releaseState = detectUnreleasedMajorVersion();
  const releaseStatusBlock = releaseState.isUnreleasedMajor
    ? `\nRelease status: current version ${releaseState.currentVersion} is unreleased (latest stable release: ${releaseState.latestReleasedTag}). Set breaking=false and breaking_changes=[] because ${releaseState.currentMajor}.x.x has not been publicly released yet.\n`
    : "";

  const systemPrompt = `You are a senior software engineer writing a single Conventional Commit squash message summarizing the final end result of an entire Pull Request.
Analyze the full PR diff/commit history, focusing on the net end result (ignoring intermediate WIP/fixup churn), and return ONLY valid JSON matching the schema.

Rules:
- type: single best Conventional Commit type (feat, fix, refactor, chore, docs, test, build, ci, perf, style).
- scope: short lowercase scope (e.g. valheimvehicles, valheimraft, eldritch, scripts) or "" if repo-wide.
- breaking: true ONLY if the PR breaks compatibility with the last publicly released version (e.g. removing an unaliased released prefab/API or incompatible save/ZDO change with no migration). NEVER set breaking=true for unreleased major-version work (e.g. 7.x.x before release), migrated aliases (LegacyPrefabCatalog / LegacyZdoKeyMapper), or recipe/balance/default-value tweaks; otherwise false.
- subject: concrete imperative summary <= 72 chars, lowercase start, no trailing period, no type/scope prefix.
- feature_groups: FIRST read ALL commits/changes from top to bottom, identify distinct subsystems, and emit AT MOST ONE group per subsystem (1-8 groups).
  - EVERY group MUST have a UNIQUE, specific subsystem name for area (e.g. "Rail Network System", "Logistics & Eitr Transfer", "Power System", "Underwater Rendering", "Vehicle Fabrication", "Vehicle Harness & Seat Belts"). NEVER use the mod/repo name ("ValheimVehicles") as area.
  - Each group has 1-4 concise bullets (<= 160 chars each) describing net user-facing features, prefabs, UI, shaders, or fixes. Return [] if strictly internal.
- new_prefabs: list any newly added player-facing prefabs/pieces (e.g. "RailRelaySpire — elevated rail pylon tower with power relay"). Return [] if none.
- breaking_changes: ONLY list true breaking changes against the last publicly released version. Return [] if none or if changes only affect unreleased features, migrated aliases, or recipe/default tweaks.
- technical_changes: 2-6 concise bullets (<= 160 chars each) covering tooling, build, architecture/refactors, and test suites. NEVER repeat feature_groups.`;

  const connectionsBlock = params.crossFileConnections?.trim()
    ? `\n\nCross-file connections & implications:\n${params.crossFileConnections.trim()}`
    : "";
  const userPrompt = `Base branch: origin/${params.baseBranch}
Target branch: ${params.targetBranch}
${releaseStatusBlock}
Full PR diff stat (all files):
${params.diffStat}

Changes:
${params.changesContext}${connectionsBlock}`;

  const jsonSchema = {
    properties: {
      breaking: { type: "boolean" },
      breaking_changes: {
        items: { type: "string" },
        maxItems: 6,
        type: "array",
      },
      feature_groups: {
        items: {
          properties: {
            area: { type: "string" },
            changes: { items: { type: "string" }, maxItems: 4, type: "array" },
          },
          required: ["area", "changes"],
          type: "object",
        },
        maxItems: 8,
        type: "array",
      },
      new_prefabs: { items: { type: "string" }, maxItems: 12, type: "array" },
      scope: { type: "string" },
      subject: { type: "string" },
      technical_changes: {
        items: { type: "string" },
        maxItems: 6,
        type: "array",
      },
      type: { enum: Array.from(ALLOWED_TYPES), type: "string" },
    },
    required: [
      "type",
      "scope",
      "breaking",
      "subject",
      "feature_groups",
      "new_prefabs",
      "breaking_changes",
      "technical_changes",
    ],
    type: "object",
  };

  const aiResult = await invokeTieredChat({
    jsonSchema,
    logPrefix: "pr-squash",
    modelOverride: params.model,
    profile: "Commit",
    systemPrompt,
    taskDescription: "Generating squash commit message",
    temperature: 0.2,
    timeoutSec: 300,
    userPrompt,
    verboseLog: params.verbose,
  });

  if (!aiResult.Success || !aiResult.Content) {
    throw new Error(
      `Ollama squash commit summary failed: ${aiResult.Error || "Empty response"}`,
    );
  }

  const parsed = JSON.parse(aiResult.Content) as SquashParsed;
  return formatSquashCommitMessage(parsed, {
    suppressBreaking: releaseState.isUnreleasedMajor,
  });
}

async function generatePrSummary(params: {
  model: string;
  baseBranch: string;
  targetBranch: string;
  diffStat: string;
  changesContext: string;
  crossFileConnections?: string;
  verbose: boolean;
}): Promise<{
  title: string;
  description: string;
  featureGroupCount: number;
  risks: PrRisk[];
}> {
  const releaseState = detectUnreleasedMajorVersion();
  const releaseStatusBlock = releaseState.isUnreleasedMajor
    ? `\nRelease status: current version ${releaseState.currentVersion} is unreleased (latest stable release: ${releaseState.latestReleasedTag}). Set breaking_changes=[] because ${releaseState.currentMajor}.x.x has not been publicly released yet.\n`
    : "";

  const systemPrompt = `You are a senior software engineer writing a concise, accurate GitHub Pull Request summary and risk assessment based strictly on the provided git commits and diff.
Return ONLY valid JSON matching the schema.

Rules for title:
- Single concise Conventional Commit style PR title (<= 72 chars, no trailing period) summarizing the net change, e.g. "feat(nunity): add release automation" or "fix(storage): prevent duplicate sync".
- Prefix with the best type: feat, fix, chore, refactor, docs, test, build, ci, perf, or style.

Rules for feature_groups:
- FIRST read ALL commits/changes from top to bottom, identify the distinct subsystems/domains, and emit AT MOST ONE group per subsystem (1-8 groups total).
- EVERY group MUST have a UNIQUE, specific subsystem name for area (e.g. "Rail Network System", "Logistics & Eitr Transfer", "Power System", "Underwater Rendering", "Vehicle Fabrication", "Vehicle Harness & Seat Belts", "Sails & Hulls"). NEVER use the mod or repo name ("ValheimVehicles", "ValheimRAFT") as area, and NEVER repeat the same area twice.
- Each group has 1-4 short, punchy bullets (1 sentence each, <= 160 chars) describing net user-facing features, prefabs, UI panels, shaders, or bugs fixed. Drop intermediate renames and WIP churn.
- NEVER chain commits together with "and ... and ... and ..." into a run-on sentence.
- Strictly exclude internal-only changes (unit tests, build scripts, repo tooling) — put those in technical_changes instead. Return [] if strictly internal.

Rules for new_prefabs:
- List newly added player-facing prefabs/pieces/items evidenced by the diff (e.g. "HarnessMechanism — vehicle safety harness", "VehicleStation — fabrication & docking station"). Return [] if none.

Rules for breaking_changes:
- ONLY list true breaking changes against the last publicly released version (removed unaliased released prefabs/APIs, incompatible unmigrated config/ZDO changes). NEVER list unreleased major-version work (e.g. 7.x.x before release), migrated aliases (LegacyPrefabCatalog / LegacyZdoKeyMapper), or recipe/balance/default-value tweaks. Return [] if none.

Rules for technical_changes:
- 2-6 concise bullets (1 short sentence each, <= 160 chars) covering architecture, refactors, build/tooling, and test suites.
- NEVER copy or repeat bullets from feature_groups.

Rules for risks:
- Cross-file connections & implications below are architectural context for writing the Description; do NOT copy hypothetical connection warnings into risks.
- Emit 0-5 concrete, realistic risks actually present in this diff (e.g., breaking external API/prefab removals, unmigrated persisted ZDO/config changes, real data loss, unguarded runtime edge cases, performance bottlenecks).
- NEVER write speculative "what-if" risks about future edits or compiler-checked calls (e.g., "a missing or renamed method throws MissingMethodException", "a key/field mismatch silently resets...", "if validation diverges...", "mismatched thresholds can...").
- NEVER write generic filler like "may cause issues if not thoroughly tested" or "may introduce bugs".
- Returning risks: [] is expected and preferred for clean, self-consistent, well-tested changesets — never pad the table.
- Level must be strictly one of: High, Medium, Low. Reserve High for concrete save/data loss, unguarded crashes, or unmigrated breaking removals; use Medium for realistic runtime/behavior regressions; use Low for minor caveats (e.g., external-mod-only breakage when saves have a migration alias).`;

  const connectionsBlock = params.crossFileConnections?.trim()
    ? `\n\nCross-file connections & implications:\n${params.crossFileConnections.trim()}`
    : "";
  const userPrompt = `Base branch: origin/${params.baseBranch}
Target branch: origin/${params.targetBranch}
${releaseStatusBlock}
Diff stat:
${params.diffStat}

Changes:
${params.changesContext}${connectionsBlock}`;

  const jsonSchema = {
    properties: {
      breaking_changes: {
        items: { type: "string" },
        maxItems: 6,
        type: "array",
      },
      feature_groups: {
        items: {
          properties: {
            area: { type: "string" },
            changes: { items: { type: "string" }, maxItems: 4, type: "array" },
          },
          required: ["area", "changes"],
          type: "object",
        },
        maxItems: 8,
        type: "array",
      },
      new_prefabs: { items: { type: "string" }, maxItems: 12, type: "array" },
      risks: {
        items: {
          properties: {
            description: { type: "string" },
            level: { enum: ["High", "Medium", "Low"], type: "string" },
            type: { type: "string" },
          },
          required: ["description", "type", "level"],
          type: "object",
        },
        maxItems: 5,
        type: "array",
      },
      technical_changes: {
        items: { type: "string" },
        maxItems: 6,
        type: "array",
      },
      title: { type: "string" },
    },
    required: [
      "title",
      "feature_groups",
      "new_prefabs",
      "breaking_changes",
      "technical_changes",
      "risks",
    ],
    type: "object",
  };

  const aiResult = await invokeTieredChat({
    jsonSchema,
    logPrefix: "pr",
    modelOverride: params.model,
    profile: "Analysis",
    systemPrompt,
    taskDescription: "Summarizing PR diff",
    temperature: 0.2,
    timeoutSec: 300,
    userPrompt,
    verboseLog: params.verbose,
  });

  if (!aiResult.Success || !aiResult.Content) {
    throw new Error(
      `Ollama PR summary failed: ${aiResult.Error || "Empty response"}`,
    );
  }

  const parsed = JSON.parse(aiResult.Content) as {
    title?: string;
    feature_groups?: FeatureGroup[];
    new_prefabs?: string[];
    breaking_changes?: string[];
    user_facing_changes?: string[];
    technical_changes?: string[];
    risks?: PrRisk[];
  };

  const description = formatPrDescriptionMarkdown({
    breakingChanges: releaseState.isUnreleasedMajor
      ? []
      : parsed.breaking_changes,
    featureGroups: parsed.feature_groups,
    newPrefabs: parsed.new_prefabs,
    technicalChanges: parsed.technical_changes,
    userFacingChanges: parsed.user_facing_changes,
  });

  const featureGroupCount = mergeFeatureGroups(parsed.feature_groups).length;
  return {
    description,
    featureGroupCount,
    risks: filterSpeculativeRisks(parsed.risks),
    title: (parsed.title || "").trim(),
  };
}

function getFilteredRemoteDiff(
  baseRef: string,
  targetRef: string,
  cwd?: string,
): string {
  const ignoreSpecs = getSummaryIgnorePathspecs();
  const args = [
    "diff",
    "-M",
    "--no-color",
    `${baseRef}...${targetRef}`,
    "--",
    ".",
    ...ignoreSpecs,
  ];
  const raw = runCommand("git", args, cwd ? { cwd } : {}).stdout;
  return sortDiffByPriority(raw);
}

export async function main(): Promise<void> {
  const startMs = Date.now();
  const opts = parsePrCliArgs(process.argv.slice(2));
  if (opts.help) {
    showUsage();
    return;
  }
  if (opts.allGpu) {
    process.env.AI_FORCE_ALL_GPUS = "1";
  }

  if (opts.skipSummary && opts.squash) {
    throw new Error(
      "--squash cannot be combined with --skip-summary (AI summary is required for squash commit message).",
    );
  }

  const isCherryPickMode = opts.commits.length > 0;
  const currentBranch = runCommand("git", [
    "rev-parse",
    "--abbrev-ref",
    "HEAD",
  ]).stdout.trim();
  let targetBranch = opts.target || currentBranch;
  const isCurrentBranch = !isCherryPickMode && targetBranch === currentBranch;

  if (isCherryPickMode) {
    if (opts.target && opts.target === opts.base) {
      throw new Error(
        `Refusing to create a PR with head branch '${opts.target}' equal to base branch '${opts.base}'.`,
      );
    }
    if (opts.target && opts.target === currentBranch) {
      throw new Error(
        `Cannot use currently checked-out branch '${currentBranch}' as --target when using --commits (choose a different --target branch or omit --target to auto-generate one).`,
      );
    }
  } else {
    if (opts.squash && !isCurrentBranch) {
      throw new Error(
        `--squash only operates on the currently checked-out branch ('${currentBranch}').`,
      );
    }

    if (opts.squash) {
      const dirty = runCommand("git", ["status", "--porcelain"]).stdout.trim();
      if (dirty && !opts.dryRun) {
        const dirtyCount = countDirtyLines(dirty);
        if (isDirtySquashAllowed(opts)) {
          process.stderr.write(
            `[pr] Working tree has ${dirtyCount} uncommitted change(s); commit-only squash enabled (uncommitted files will NOT be touched or included).\n`,
          );
        } else if (process.stdin.isTTY && process.stderr.isTTY) {
          process.stderr.write(
            `[pr] Note: working tree has ${dirtyCount} uncommitted change(s). Will prompt before squashing (or set {"allowDirtySquash": true} in .pr-risks/pr-config.json mid-flight).\n`,
          );
        } else {
          throw new Error(
            "Cannot --squash with uncommitted local changes. Commit/stash them, pass --allow-dirty (squashes committed HEAD only), or set allowDirtySquash in .pr-risks/pr-config.json.",
          );
        }
      }
    }
  }

  process.stderr.write(`Syncing origin/${opts.base}...\n`);
  runCommand("git", ["fetch", "origin", opts.base]);

  const baseRef = `origin/${opts.base}`;
  let isolatedWorktreeDir: string | null = null;
  let resolvedCommits: string[] = [];

  try {
    if (isCherryPickMode) {
      resolvedCommits = resolveCommitSpecs(opts.commits);
      isolatedWorktreeDir = path.join(
        os.tmpdir(),
        `valheimmods-pr-worktree-${Date.now()}-${process.pid}`,
      );
      process.stderr.write(
        `[pr] Creating isolated temporary worktree at '${isolatedWorktreeDir}' from ${baseRef} (main working tree untouched)...\n`,
      );
      runCommand("git", [
        "worktree",
        "add",
        "--detach",
        isolatedWorktreeDir,
        baseRef,
      ]);

      process.stderr.write(
        `[pr] Cherry-picking ${resolvedCommits.length} commit(s) onto ${baseRef}...\n`,
      );
      for (const sha of resolvedCommits) {
        const cpRes = runCommand("git", ["cherry-pick", sha], {
          allowFailure: true,
          cwd: isolatedWorktreeDir,
        });
        if (cpRes.exitCode !== 0) {
          runCommand("git", ["cherry-pick", "--abort"], {
            allowFailure: true,
            cwd: isolatedWorktreeDir,
          });
          throw new Error(
            `Failed to cherry-pick commit ${sha.slice(0, 12)} onto ${baseRef}: ${(cpRes.stderr || cpRes.stdout).trim()}\nYour main working tree was NOT modified.`,
          );
        }
      }
    } else if (!opts.squash && isCurrentBranch && !opts.dryRun) {
      process.stderr.write(`Pushing '${targetBranch}' to origin...\n`);
      runCommand("git", ["push", "-u", "origin", targetBranch]);
    }

    const gitCwd = isolatedWorktreeDir ?? undefined;
    const gitRunOpts = gitCwd ? { cwd: gitCwd } : {};
    const targetRef =
      isCherryPickMode || opts.squash || opts.dryRun
        ? "HEAD"
        : `origin/${targetBranch}`;
    const commitSourceRef = opts.commitsFrom || targetRef;

    const commitLines = runCommand(
      "git",
      ["log", `${baseRef}..${commitSourceRef}`, "--pretty=format:%s"],
      gitRunOpts,
    )
      .stdout.split(/\r?\n/)
      .map((s) => s.trim())
      .filter(Boolean);

    if (commitLines.length === 0) {
      throw new Error(
        `No commits found between ${baseRef} and ${commitSourceRef}.`,
      );
    }

    if (isCherryPickMode && !opts.target) {
      targetBranch = buildCherryPickBranchName(opts.title, commitLines);
      if (targetBranch === currentBranch || targetBranch === opts.base) {
        targetBranch = `${targetBranch}-pr`;
      }
    }

    const prRunPaths = buildPrRunArtifactPaths(targetBranch);
    const resolvedPrSummaryPath = resolveAliasedInputPath(
      opts.prSummaryFile,
      "latest-pr-summary.md",
      prRunPaths,
    );
    const resolvedSquashMsgPath = resolveAliasedInputPath(
      opts.squashMsgFile,
      "latest-squash-msg.txt",
      prRunPaths,
    );

    if (
      opts.prSummaryFile &&
      (!resolvedPrSummaryPath || !fs.existsSync(resolvedPrSummaryPath))
    ) {
      throw new Error(
        `Saved PR summary not found at '${resolvedPrSummaryPath || opts.prSummaryFile}'. Run without --use-pr-summary / --use-last-run first (e.g. --dry-run).`,
      );
    }
    if (
      opts.useLastRun &&
      opts.squash &&
      (!resolvedSquashMsgPath || !fs.existsSync(resolvedSquashMsgPath))
    ) {
      throw new Error(
        `Saved squash commit message not found at '${resolvedSquashMsgPath || opts.squashMsgFile}'. Run a --squash --dry-run first or omit --squash.`,
      );
    }

    const hasSavedPrSummary = Boolean(
      opts.prSummaryFile &&
        resolvedPrSummaryPath &&
        fs.existsSync(resolvedPrSummaryPath),
    );
    const hasSavedSquashMsg = Boolean(
      opts.squash &&
        resolvedSquashMsgPath &&
        fs.existsSync(resolvedSquashMsgPath),
    );
    const reuseAllSavedOutputs =
      !opts.connectionsOnly &&
      !opts.skipSummary &&
      hasSavedPrSummary &&
      (!opts.squash || hasSavedSquashMsg);

    let diffStat = "";
    let compactedDiffStat = "";
    let changesContext = "";
    let effectiveChangesContext = "";
    let mapFileEntries: FileSummaryEntry[] = [];
    let mapIntraConnections: CrossFileConnection[] = [];
    let mapBatchCount = 0;
    let crossFileConnectionsContext = "";

    if (!reuseAllSavedOutputs) {
      diffStat = runCommand(
        "git",
        ["diff", "-M", "--stat", `${baseRef}...${targetRef}`],
        gitRunOpts,
      ).stdout.trim();
      compactedDiffStat = compactDiffStat(diffStat);

      if (opts.agent) {
        const candidateMapPath = opts.mapFile
          ? resolveAliasedInputPath(opts.mapFile, "latest-map.txt", prRunPaths)
          : !opts.noCache
            ? resolveAliasedInputPath(
                path.join(prRunPaths.globalLatestDir, "latest-map.txt"),
                "latest-map.txt",
                prRunPaths,
              )
            : "";
        let mapContent =
          candidateMapPath && fs.existsSync(candidateMapPath)
            ? fs.readFileSync(candidateMapPath, "utf8")
            : "";
        let mapSource = mapContent ? candidateMapPath : "";
        if (!mapContent.trim() && !opts.noCache) {
          const cachePath = path.join(
            prRunPaths.globalLatestDir,
            "file-summary-cache.jsonl",
          );
          const fromCache = formatFileSummaryCacheAsMap(cachePath);
          if (fromCache) {
            mapContent = fromCache;
            mapSource = cachePath;
          }
        }
        process.stderr.write(
          `[pr] Running agentic PR research loop (maxSteps=${opts.maxSteps}${mapSource ? `, map=${mapSource}` : ", no map loaded"})...\n`,
        );
        const agentRes = await runPrResearchAgent({
          baseRef,
          commitLines,
          compactedDiffStat,
          mapContent,
          maxSteps: opts.maxSteps,
          model: opts.model,
          targetRef,
          timeoutSec: 180,
          verbose: opts.verbose,
        });
        changesContext = agentRes.findings;
        effectiveChangesContext = agentRes.findings;
      } else if (opts.commitsOnly) {
        process.stderr.write(
          `[pr] Summarizing from ${commitLines.length} semantic commit(s) on '${commitSourceRef}' (skipping per-file diff map phase)...\n`,
        );
        changesContext = runCommand(
          "git",
          ["log", `${baseRef}..${commitSourceRef}`, "--pretty=format:%s%n%b"],
          gitRunOpts,
        ).stdout.trim();
        if (changesContext.length > MAX_DIFF_CHARS) {
          changesContext = changesContext.slice(0, MAX_DIFF_CHARS);
        }
        effectiveChangesContext = changesContext;
      } else if (opts.mapFile) {
        const resolvedMapPath = resolveAliasedInputPath(
          opts.mapFile,
          "latest-map.txt",
          prRunPaths,
        );
        if (resolvedMapPath && fs.existsSync(resolvedMapPath)) {
          process.stderr.write(
            `[pr] Loading pre-computed map summaries from '${resolvedMapPath}'...\n`,
          );
          changesContext = fs.readFileSync(resolvedMapPath, "utf8");
          effectiveChangesContext = changesContext;
        }
      } else {
        const fullDiff = getFilteredRemoteDiff(baseRef, targetRef, gitCwd);
        if (fullDiff.length > MAX_DIFF_CHARS) {
          const mapOut = await invokeBatchedDiffSummary({
            diffText: fullDiff,
            enableFastPath: !opts.fullDiff,
            logPrefix: "pr",
            maxSinglePassChars: MAX_DIFF_CHARS,
            modelOverride: opts.model,
            profile: "Analysis",
            timeoutSec: 180,
            useFileCache: !opts.noCache,
            verboseLog: opts.verbose,
          });
          if (mapOut) {
            changesContext = mapOut.FormattedSummaries;
            effectiveChangesContext =
              mapOut.ReducedSummaries || mapOut.FormattedSummaries;
            mapFileEntries = mapOut.FileEntries;
            mapIntraConnections = mapOut.IntraConnections;
            mapBatchCount = mapOut.BatchCount;
            if (commitLines.length >= 10) {
              const commitOverviewLines: string[] = [];
              let commitChars = 0;
              for (const line of commitLines) {
                const bullet = `- ${line}`;
                if (commitChars + bullet.length + 1 > 4000) break;
                commitOverviewLines.push(bullet);
                commitChars += bullet.length + 1;
              }
              if (commitOverviewLines.length > 0) {
                effectiveChangesContext = `${effectiveChangesContext}\n\nCommit history overview (${commitOverviewLines.length}/${commitLines.length} commits):\n${commitOverviewLines.join("\n")}`;
              }
            }
          } else {
            changesContext = fullDiff.slice(0, MAX_DIFF_CHARS);
            effectiveChangesContext = changesContext;
          }
          writePrArtifactWithAliases({
            content: changesContext,
            explicitPath: opts.saveMap,
            fileName: "map.txt",
            latestAliasName: "latest-map.txt",
            runPaths: prRunPaths,
          });
        } else {
          changesContext = fullDiff;
          effectiveChangesContext = fullDiff;
        }
      }

      if (
        !opts.skipSummary &&
        (!opts.agent || opts.connectionsOnly) &&
        (!opts.skipConnections || opts.connectionsOnly) &&
        changesContext.trim()
      ) {
        const changedFilePaths =
          mapFileEntries.length > 0
            ? mapFileEntries.map((e) => e.Path)
            : diffStat
                .split(/\r?\n/)
                .map((line) => {
                  const m = line.match(/^\s*(.+?)\s+\|\s+/);
                  return m ? m[1].trim() : "";
                })
                .filter(Boolean);

        if (changedFilePaths.length >= 2 || mapFileEntries.length >= 2) {
          const connRes = await analyzeCrossFileConnections({
            batchCount: mapBatchCount,
            changesContext: effectiveChangesContext,
            diffStat: compactedDiffStat,
            fileEntries: mapFileEntries,
            filePaths: changedFilePaths,
            intraConnections: mapIntraConnections,
            logPrefix: "pr-connections",
            modelOverride: opts.model,
            profile: "Analysis",
            skipIfSingleBatch: false,
            timeoutSec: 180,
            verboseLog: opts.verbose,
          });
          crossFileConnectionsContext = connRes.FormattedContext;
          if (!connRes.Success && connRes.Error) {
            process.stderr.write(
              `[pr-connections] Cross-file analysis failed: ${connRes.Error} (continuing with ${connRes.Connections.length} intra-batch connection(s))\n`,
            );
          }

          writePrArtifactWithAliases({
            content: JSON.stringify(connRes, null, 2),
            explicitPath: opts.saveConnections,
            fileName: "connections.json",
            latestAliasName: "latest-connections.json",
            runPaths: prRunPaths,
          });

          if (opts.connectionsOnly) {
            process.stdout.write(`${JSON.stringify(connRes, null, 2)}\n`);
            return;
          }
        } else if (opts.connectionsOnly) {
          process.stdout.write(
            `${JSON.stringify(
              {
                Connections: [],
                Error: "",
                FormattedContext: "",
                Model: "",
                Success: true,
                SystemImplications: [],
                Target: "",
                Tier: "",
              },
              null,
              2,
            )}\n`,
          );
          return;
        }
      } else if (opts.connectionsOnly) {
        process.stdout.write(
          `${JSON.stringify(
            {
              Connections: [],
              Error: "",
              FormattedContext: "",
              Model: "",
              Success: true,
              SystemImplications: [],
              Target: "",
              Tier: "",
            },
            null,
            2,
          )}\n`,
        );
        return;
      }
    }

    let squashCommitMessage = "";
    let aiPrTitle = "";
    let aiFeatureGroupCount = 0;
    let description = "";
    let risksMarkdown = "No risks identified.";

    if (!opts.skipSummary) {
      if (opts.squash) {
        if (resolvedSquashMsgPath && fs.existsSync(resolvedSquashMsgPath)) {
          process.stderr.write(
            `[pr] Reusing saved squash commit message from '${resolvedSquashMsgPath}'...\n`,
          );
          squashCommitMessage = fs
            .readFileSync(resolvedSquashMsgPath, "utf8")
            .trim();
        } else {
          squashCommitMessage = await generateSquashCommitMessage({
            baseBranch: opts.base,
            changesContext: effectiveChangesContext,
            crossFileConnections: crossFileConnectionsContext,
            diffStat: compactedDiffStat,
            model: opts.model,
            targetBranch,
            verbose: opts.verbose,
          });
          writePrArtifactWithAliases({
            content: `${squashCommitMessage.trim()}\n`,
            fileName: "squash-msg.txt",
            latestAliasName: "latest-squash-msg.txt",
            runPaths: prRunPaths,
          });
        }
      }

      if (hasSavedPrSummary) {
        process.stderr.write(
          `[pr] Reusing saved PR summary from '${resolvedPrSummaryPath}'...\n`,
        );
        const parsedSummary = parseSavedPrSummaryMarkdown(
          fs.readFileSync(resolvedPrSummaryPath, "utf8"),
        );
        aiPrTitle = parsedSummary.title;
        description = parsedSummary.description;
        risksMarkdown = parsedSummary.risksMarkdown;
      } else {
        const prSummary = await generatePrSummary({
          baseBranch: opts.base,
          changesContext: effectiveChangesContext,
          crossFileConnections: crossFileConnectionsContext,
          diffStat: compactedDiffStat,
          model: opts.model,
          targetBranch,
          verbose: opts.verbose,
        });
        aiPrTitle = prSummary.title;
        aiFeatureGroupCount = prSummary.featureGroupCount;
        description = prSummary.description;
        risksMarkdown = formatRisksMarkdown(prSummary.risks);
        writePrArtifactWithAliases({
          content: `# ${prSummary.title || targetBranch}\n\n## Description\n${description}\n\n## Risks\n${risksMarkdown}\n`,
          fileName: "pr-summary.md",
          latestAliasName: "latest-pr-summary.md",
          runPaths: prRunPaths,
        });
      }
    }

    const resolvedTitle = resolvePrTitle({
      aiTitle: aiPrTitle,
      commitLines,
      explicitTitle: opts.title,
      squashCommitMessage,
      targetBranch,
    });

    if (isCherryPickMode && !opts.target && !opts.skipSummary) {
      const branchTitleSource =
        opts.title?.trim() ||
        squashCommitMessage
          .split(/\r?\n/)
          .map((l) => l.trim())
          .find(Boolean) ||
        aiPrTitle ||
        null;
      targetBranch = buildCherryPickBranchName(branchTitleSource, commitLines, {
        featureGroupCount: aiFeatureGroupCount,
      });
      if (targetBranch === currentBranch || targetBranch === opts.base) {
        targetBranch = `${targetBranch}-pr`;
      }
    }

    if (opts.dryRun) {
      process.stdout.write("\n--- DRY RUN OUTPUT ---\n");
      process.stdout.write(
        `Base:   ${baseRef}\nTarget: ${targetRef}\nTitle:  ${resolvedTitle}\n`,
      );
      if (isCherryPickMode) {
        process.stdout.write(
          `Branch: ${targetBranch}\nCommits: ${resolvedCommits.map((s) => s.slice(0, 12)).join(", ")}\n`,
        );
      }
      if (opts.squash) {
        process.stdout.write(
          `\n## Squash Commit Message (${commitLines.length} commit(s) -> 1)\n${squashCommitMessage}\n`,
        );
      }
      process.stdout.write(
        `\n## Description\n${description}\n\n## Risks\n${risksMarkdown}\n`,
      );
      return;
    }

    let backupBranch: string | null = null;

    if (opts.squash) {
      if (!squashCommitMessage.trim()) {
        throw new Error(
          "Refusing to squash: generated squash commit message is empty.",
        );
      }
      if (!opts.skipSummary && !description.trim()) {
        throw new Error(
          "Refusing to squash: generated PR description is empty.",
        );
      }

      if (isCherryPickMode && isolatedWorktreeDir) {
        const baseCommit = runCommand("git", ["rev-parse", baseRef], {
          cwd: isolatedWorktreeDir,
        }).stdout.trim();
        if (!baseCommit) {
          throw new Error(
            `Refusing to squash: failed to resolve base commit for ${baseRef}.`,
          );
        }

        process.stderr.write(
          `Squashing ${commitLines.length} cherry-picked commit(s) onto ${baseCommit.slice(0, 12)} in isolated worktree...\n`,
        );
        runCommand("git", ["reset", "--soft", baseCommit], {
          cwd: isolatedWorktreeDir,
        });
        const msgFile = path.join(
          os.tmpdir(),
          `valheimmods-squash-${Date.now()}.txt`,
        );
        try {
          fs.writeFileSync(msgFile, squashCommitMessage, "utf8");
          runCommand("git", ["commit", "--no-verify", "-F", msgFile], {
            cwd: isolatedWorktreeDir,
            env: { AI_COMMIT_SKIP: "1" },
          });
        } finally {
          if (fs.existsSync(msgFile)) fs.unlinkSync(msgFile);
        }
        pushIsolatedBranch(isolatedWorktreeDir, targetBranch, true);
      } else {
        const dirtyNow = runCommand("git", [
          "status",
          "--porcelain",
        ]).stdout.trim();
        const isDirtyAtSquash = dirtyNow.length > 0;
        if (isDirtyAtSquash) {
          const dirtyCount = countDirtyLines(dirtyNow);
          const allowedNow = isDirtySquashAllowed(opts);
          if (!allowedNow) {
            if (process.stdin.isTTY && process.stderr.isTTY) {
              const confirmed = await promptConfirmInFlight(
                `[pr] Working tree has ${dirtyCount} uncommitted change(s). Squash committed HEAD history only (leaving working tree & index untouched)? [Y/n] `,
              );
              if (!confirmed) {
                throw new Error(
                  "Squash cancelled by user (working tree untouched; saved squash message at .pr-risks/latest-squash-msg.txt — re-run with --allow-dirty --use-squash-msg to apply).",
                );
              }
            } else {
              throw new Error(
                "Cannot --squash: working tree became dirty with uncommitted local changes during run. Saved squash message at .pr-risks/latest-squash-msg.txt — re-run with --allow-dirty --use-squash-msg to squash committed history only.",
              );
            }
          }
        }

        const mergeBase = runCommand("git", [
          "merge-base",
          baseRef,
          "HEAD",
        ]).stdout.trim();
        if (!mergeBase) {
          throw new Error(
            `Refusing to squash: failed to resolve merge-base between ${baseRef} and HEAD.`,
          );
        }

        backupBranch = buildSquashBackupBranchName(targetBranch);
        runCommand("git", ["branch", backupBranch, "HEAD"]);
        process.stderr.write(
          `[pr] Created backup branch '${backupBranch}'. To restore safely without touching working tree: git reset --soft ${backupBranch}\n`,
        );

        try {
          const msgFile = path.join(
            os.tmpdir(),
            `valheimmods-squash-${Date.now()}.txt`,
          );
          try {
            fs.writeFileSync(msgFile, squashCommitMessage, "utf8");
            if (isDirtyAtSquash) {
              process.stderr.write(
                `Squashing ${commitLines.length} commit(s) onto merge-base ${mergeBase} via git commit-tree (working tree untouched)...\n`,
              );
              const squashedSha = runCommand("git", [
                "commit-tree",
                "HEAD^{tree}",
                "-p",
                mergeBase,
                "-F",
                msgFile,
              ]).stdout.trim();
              if (!squashedSha) {
                throw new Error(
                  "Refusing to squash: git commit-tree returned an empty SHA.",
                );
              }
              runCommand("git", ["reset", "--soft", squashedSha]);
            } else {
              process.stderr.write(
                `Squashing ${commitLines.length} commit(s) onto merge-base ${mergeBase}...\n`,
              );
              runCommand("git", ["reset", "--soft", mergeBase]);
              runCommand("git", ["commit", "--no-verify", "-F", msgFile], {
                env: { AI_COMMIT_SKIP: "1" },
              });
            }
          } finally {
            if (fs.existsSync(msgFile)) fs.unlinkSync(msgFile);
          }
          process.stderr.write(
            `Force-pushing '${targetBranch}' with lease...\n`,
          );
          runCommand("git", [
            "push",
            "--force-with-lease",
            "-u",
            "origin",
            targetBranch,
          ]);
        } catch (err) {
          process.stderr.write(
            `[pr] Squash/push failed. Pre-squash commits are preserved on '${backupBranch}'.\n[pr] Restore safely with: git reset --soft ${backupBranch}\n`,
          );
          throw err;
        }
      }
    } else if (isCherryPickMode && isolatedWorktreeDir) {
      pushIsolatedBranch(isolatedWorktreeDir, targetBranch, opts.update);
    }

    // Check for an existing OPEN PR on targetBranch (stdout only, ignoring gh stderr hints)
    process.stderr.write(
      `Checking for existing PR on branch '${targetBranch}'...\n`,
    );
    const viewRes = runCommand(
      "gh",
      ["pr", "view", targetBranch, "--json", "number,body,url,state"],
      {
        allowFailure: true,
      },
    );
    let existingPr: {
      number: number;
      body?: string;
      url: string;
      state?: string;
    } | null = null;
    if (viewRes.exitCode === 0 && viewRes.stdout.trim()) {
      const candidate = JSON.parse(viewRes.stdout) as {
        number: number;
        body?: string;
        url: string;
        state?: string;
      };
      if (candidate && (candidate.state || "").toUpperCase() === "OPEN") {
        existingPr = candidate;
      }
    }

    const tempBodyFile = path.join(
      os.tmpdir(),
      `valheimmods-pr-body-${Date.now()}.md`,
    );
    try {
      let prRef = "";
      if (existingPr) {
        const updatedBody = updatePrBodySections(
          existingPr.body || "",
          description,
          risksMarkdown,
        );
        fs.writeFileSync(tempBodyFile, updatedBody, "utf8");
        process.stderr.write(
          `Updating PR #${existingPr.number} (${existingPr.url})...\n`,
        );
        runCommand("gh", [
          "pr",
          "edit",
          String(existingPr.number),
          "--body-file",
          tempBodyFile,
        ]);
        process.stdout.write(
          `Updated PR #${existingPr.number}: ${existingPr.url}\n`,
        );
        prRef = String(existingPr.number);
      } else {
        const templatePath = path.join(
          REPO_ROOT,
          ".github",
          "pull_request_template.md",
        );
        const templateBody = fs.existsSync(templatePath)
          ? fs.readFileSync(templatePath, "utf8")
          : "## Description\n<!-- AI:DESCRIPTION:START -->\n<!-- AI:DESCRIPTION:END -->\n\n## Risks\n<!-- AI:RISKS:START -->\n<!-- AI:RISKS:END -->\n";
        const prBody = opts.skipSummary
          ? templateBody
          : updatePrBodySections(templateBody, description, risksMarkdown);
        fs.writeFileSync(tempBodyFile, prBody, "utf8");

        const ghArgs = [
          "pr",
          "create",
          "--base",
          opts.base,
          "--head",
          targetBranch,
          "--title",
          resolvedTitle,
          "--body-file",
          tempBodyFile,
        ];
        if (opts.draft) ghArgs.push("--draft");
        const createRes = runCommand("gh", ghArgs);
        prRef = createRes.stdout.trim();
        process.stdout.write(`Created PR: ${prRef}\n`);
      }

      if (opts.autoMerge && prRef) {
        runCommand("gh", ["pr", "merge", prRef, "--auto", "--rebase"]);
      }
    } catch (err) {
      if (backupBranch) {
        process.stderr.write(
          `[pr] PR update/creation failed. Pre-squash commits are preserved on '${backupBranch}'.\n[pr] Restore safely with: git reset --soft ${backupBranch}\n`,
        );
      }
      throw err;
    } finally {
      if (fs.existsSync(tempBodyFile)) fs.unlinkSync(tempBodyFile);
    }

    if (backupBranch) {
      if (opts.keepBackup) {
        process.stderr.write(
          `[pr] Keeping backup branch '${backupBranch}' (--keep-backup).\n`,
        );
      } else {
        runCommand("git", ["branch", "-D", backupBranch], {
          allowFailure: true,
        });
        process.stderr.write(
          `[pr] Deleted temporary backup branch '${backupBranch}'.\n`,
        );
      }
    }

    const totalSec = ((Date.now() - startMs) / 1000).toFixed(2);
    process.stderr.write(`[pr] Finished in ${totalSec}s\n`);
  } finally {
    if (isolatedWorktreeDir) {
      cleanupIsolatedWorktree(isolatedWorktreeDir);
    }
  }
}

if (
  process.argv[1] &&
  path.resolve(process.argv[1]) === path.resolve(__filename)
) {
  main().catch((err: unknown) => {
    const msg = err instanceof Error ? err.message : String(err);
    process.stderr.write(`ERROR: ${msg}\n`);
    process.exit(1);
  });
}
