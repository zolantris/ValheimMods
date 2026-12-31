#!/usr/bin/env node
/**
 * Cross-platform CLI for auditing, pruning, verifying, and syncing mod translation JSON files.
 *
 * Implementation is split across the zero-dependency `scripts/translations/` package:
 *   - translations/audit.ts         (discovery, JSON I/O, diffing, alignment, reporting)
 *   - translations/context.ts       (C# variable bindings & multi-line usage snippets)
 *   - translations/glossary.ts      (domain glossary & preferred per-language terms)
 *   - translations/ollama-client.ts (GPU VRAM detection, auto-tiered model selection, translate/verify)
 *   - translations/swarm.ts         (multi-GPU / multi-host work-stealing pool & Listr2 GUI)
 *   - translations/verify-report.ts (persisted --verify feedback consumed by --fix-verify)
 *   - translations/ui.ts            (ANSI color helpers & single-line TTY spinner)
 */

import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { parseArgs } from "node:util";
import type {
  DiscoveredOllamaWorker,
  discoverOllamaWorkers,
} from "../ai-agents.ts";
import { discoverRemoteOllamaPeers } from "../ai-ollama-tier.ts";
import {
  alignDictionary,
  auditTranslation,
  buildExportPayload,
  buildMarkdownReport,
  dictsEqual,
  discoverTranslationSets,
  extractTokens,
  type FileAudit,
  loadJsonDict,
  printAuditReport,
  saveJsonDict,
  type TranslationDict,
  tokensEqual,
  toPosixRelative,
} from "./audit.ts";
import { findUnusedTranslationKeys, indexCsharpKeyUsage } from "./context.ts";
import {
  chunkRecord,
  detectGpuVramBytes,
  discoverSecondaryOllamaUrl,
  type FixBatchItem,
  findOverlongTitleIssues,
  fixBatchOllama,
  type fixVerifiedTranslations,
  isCoderModel,
  isLengthProportionate,
  listOllamaModels,
  type OllamaClientDeps,
  OllamaHttpError,
  type OllamaStats,
  OllamaTimeoutError,
  translateBatchOllama,
  type translateKeysWithValidation,
  UserInterruptError,
  type VerifyBatchItem,
  verifyBatchOllama,
  type verifyTranslationsWithOllama,
} from "./ollama-client.ts";
import {
  computeEffectiveBatchSize,
  findOfflineInventoryWorkers,
  formatShortTranslationLabel,
  normalizeWorkerUrl,
  type OfflineTranslationWorker,
  type ResolvedTranslationWorker,
  resolveTranslationWorkers,
  runTranslationSwarm,
  type SwarmTaskItem,
} from "./swarm.ts";
import {
  ANSI_CYAN,
  ANSI_DIM,
  ANSI_GREEN,
  ANSI_RED,
  ANSI_YELLOW,
  colorize,
} from "./ui.ts";
import {
  buildFileEntries,
  DEFAULT_VERIFY_FILE,
  loadVerifyReport,
  removeKeys,
  saveVerifyReport,
  type VerifyEntry,
  type VerifyIssue,
  type VerifyReport,
} from "./verify-report.ts";

export interface CliArgs {
  batchSize: number;
  batchSizeExplicit: boolean;
  changed: boolean;
  changedRef: string;
  context: boolean;
  dryRun: boolean;
  exportMissing: string | null;
  fix: boolean;
  fixVerify: boolean;
  help: boolean;
  importFile: string | null;
  languages: string;
  markdownReport: string | null;
  model: string | null;
  noGui: boolean;
  noPrune: boolean;
  noWol: boolean;
  ollamaUrl: string;
  onlyLanguages: string;
  pruneOnly: boolean;
  pruneUnused: boolean;
  root: string;
  secondaryOllamaUrl: string;
  sourceLang: string;
  timeout: number;
  verbose: boolean;
  verify: boolean;
  verifyFile: string | null;
}

export function formatHelpText(): string {
  return `Usage: node scripts/translations/sync-translations.ts [options]

Audit and align mod translation JSON files against the source language.
Automatically distributes --fix, --verify, and --fix-verify batches across all
online local GPUs and LAN Ollama peers (e.g. RTX 5080, RTX 3090 Ti, Mac Studio)
with a live per-GPU/host GUI dashboard.

Options:
  --root <dir>                 Repository root directory to scan (default: current directory).
  --source-lang <lang>         Source-of-truth language folder name (default: English).
  --only, --lang <langs>       Only audit/fix the specified comma-separated language(s)
                               (e.g. --only Ukrainian or --only French,German).
  --languages <langs>          Optional comma-separated target languages to scaffold/ensure across all mods.
  --fix                        Prune extra keys, align key order, and translate missing keys via Ollama.
  --verify                     Run an Ollama semantic QA pass comparing translations against English
                               (combine with --fix to auto-apply valid suggestions).
  --changed                    Limit --verify / --fix-verify to source keys added or edited relative to git
                               (fast targeted QA when renaming or updating English strings).
  --changed-ref <ref>          Git ref used by --changed (default: HEAD, covering staged + unstaged edits).
  --verify-file <path>         Per-file verify feedback JSON written by --verify and read by --fix-verify
                               (default: <root>/${DEFAULT_VERIFY_FILE}).
  --fix-verify                 Compose fixes via Ollama for the issues recorded in the --verify-file
                               (run --verify first, or combine both flags).
  --prune-only                 Prune extra keys and align key order without calling Ollama.
  --prune-unused               Remove orphaned/unused keys (not referenced in C# or Unity assets,
                               and not a _desc sibling of a referenced key) from source and target files.
  --dry-run                    Preview changes for --prune-unused without modifying any files.
  --no-prune                   Keep extra keys that are no longer in the source language.
  --model <name>               Explicit Ollama model name (default: auto-select best installed tier per GPU/host).
  --ollama-url <url>           Pin to a single Ollama base URL (default: auto-discover all local & LAN swarm workers).
  --secondary-ollama-url <url> Optional secondary Ollama URL to add alongside --ollama-url (default: 'off').
  --batch-size <n>             Keys per Ollama request (default: 20; auto-shards across swarm when omitted).
  --timeout <sec>              Per-request Ollama HTTP timeout in seconds (default: 180).
  --no-wol                     Skip sending Wake-on-LAN packets to sleeping LAN peers (or set AI_AUTO_WOL=off).
  --no-gui                     Disable the live Listr2 multi-GPU dashboard and use plain line logging.
  --export-missing <path>      Write missing/empty keys to a JSON file for external/agent translation.
  --import-file <path>         Merge translations from an exported JSON file, prune, and align.
  --markdown-report <path>     Write a Markdown audit summary (for CI/PR comments) to the given file path.
  --context                    Show C# variable bindings and code usage snippets (or unused status) for each key.
  -v, --verbose                Print every missing, extra (to be pruned), empty, and token-mismatched key.
  -h, --help                   Show this help message and exit.
`;
}

export function parseCliArgs(
  argv: readonly string[],
  env: NodeJS.ProcessEnv = process.env,
): CliArgs {
  const { values } = parseArgs({
    allowPositionals: false,
    args: [...argv],
    options: {
      "batch-size": { default: "20", type: "string" },
      changed: { default: false, type: "boolean" },
      "changed-ref": { default: "HEAD", type: "string" },
      context: { default: false, type: "boolean" },
      "dry-run": { default: false, type: "boolean" },
      "export-missing": { type: "string" },
      fix: { default: false, type: "boolean" },
      "fix-verify": { default: false, type: "boolean" },
      help: { default: false, short: "h", type: "boolean" },
      "import-file": { type: "string" },
      lang: { type: "string" },
      languages: { default: "", type: "string" },
      "markdown-report": { type: "string" },
      model: { type: "string" },
      "no-gui": { default: false, type: "boolean" },
      "no-prune": { default: false, type: "boolean" },
      "no-wol": { default: false, type: "boolean" },
      "ollama-url": {
        default: env.OLLAMA_HOST || "http://localhost:11434",
        type: "string",
      },
      only: { type: "string" },
      "prune-only": { default: false, type: "boolean" },
      "prune-unused": { default: false, type: "boolean" },
      root: { default: process.cwd(), type: "string" },
      "secondary-ollama-url": { default: "off", type: "string" },
      "source-lang": { default: "English", type: "string" },
      timeout: { default: "180", type: "string" },
      verbose: { default: false, short: "v", type: "boolean" },
      verify: { default: false, type: "boolean" },
      "verify-file": { type: "string" },
    },
    strict: true,
  });

  const batchSize = Number.parseInt(values["batch-size"] ?? "20", 10);
  if (!Number.isFinite(batchSize) || batchSize <= 0) {
    throw new Error(`Invalid --batch-size value: ${values["batch-size"]}`);
  }
  const timeout = Number.parseFloat(values.timeout ?? "180");
  if (!Number.isFinite(timeout) || timeout <= 0) {
    throw new Error(`Invalid --timeout value: ${values.timeout}`);
  }
  const batchSizeExplicit = argv.some(
    (a) => a === "--batch-size" || a.startsWith("--batch-size="),
  );

  return {
    batchSize,
    batchSizeExplicit,
    changed: Boolean(values.changed),
    changedRef: values["changed-ref"] || "HEAD",
    context: Boolean(values.context),
    dryRun: Boolean(values["dry-run"]),
    exportMissing: values["export-missing"] ?? null,
    fix: Boolean(values.fix),
    fixVerify: Boolean(values["fix-verify"]),
    help: Boolean(values.help),
    importFile: values["import-file"] ?? null,
    languages: values.languages ?? "",
    markdownReport: values["markdown-report"] ?? null,
    model: values.model ?? null,
    noGui: Boolean(values["no-gui"]),
    noPrune: Boolean(values["no-prune"]),
    noWol: Boolean(values["no-wol"]),
    ollamaUrl: values["ollama-url"] ?? "http://localhost:11434",
    onlyLanguages: values.only ?? values.lang ?? "",
    pruneOnly: Boolean(values["prune-only"]),
    pruneUnused: Boolean(values["prune-unused"]),
    root: values.root ?? process.cwd(),
    secondaryOllamaUrl: values["secondary-ollama-url"] ?? "off",
    sourceLang: values["source-lang"] ?? "English",
    timeout,
    verbose: Boolean(values.verbose),
    verify: Boolean(values.verify),
    verifyFile: values["verify-file"] ?? null,
  };
}

export function diffChangedKeys(
  baseData: TranslationDict | null,
  currentData: TranslationDict,
): Set<string> {
  const changed = new Set<string>();
  for (const [k, v] of Object.entries(currentData)) {
    if (baseData === null || !Object.hasOwn(baseData, k) || baseData[k] !== v) {
      changed.add(k);
    }
  }
  return changed;
}

export function loadGitJsonDict(
  root: string,
  filePath: string,
  gitRef: string,
): TranslationDict | null {
  const rel = toPosixRelative(root, filePath);
  let stdout: string;
  try {
    stdout = execFileSync("git", ["show", `${gitRef}:${rel}`], {
      cwd: root,
      encoding: "utf8",
      stdio: ["ignore", "pipe", "pipe"],
    });
  } catch {
    return null;
  }
  const rawText = stdout.replace(/^\uFEFF/, "");
  const parsed: unknown = JSON.parse(rawText);
  if (parsed === null || typeof parsed !== "object" || Array.isArray(parsed)) {
    throw new Error(`Expected JSON object in ${gitRef}:${rel}`);
  }
  const result: TranslationDict = {};
  for (const [k, v] of Object.entries(parsed as Record<string, unknown>)) {
    result[String(k)] = v == null ? "" : String(v);
  }
  return result;
}

export function resolveChangedKeysBySource(
  root: string,
  sourceEntries: ReadonlyArray<{ sourcePath: string; sourceData: TranslationDict }>,
  gitRef = "HEAD",
): Map<string, Set<string>> {
  const result = new Map<string, Set<string>>();
  for (const { sourcePath, sourceData } of sourceEntries) {
    if (result.has(sourcePath)) continue;
    const baseData = loadGitJsonDict(root, sourcePath, gitRef);
    result.set(sourcePath, diffChangedKeys(baseData, sourceData));
  }
  return result;
}

export interface MainRuntimeDeps {
  detectGpuVramBytesFn?: typeof detectGpuVramBytes;
  discoverOllamaWorkersFn?: typeof discoverOllamaWorkers;
  discoverRemoteOllamaPeersFn?: typeof discoverRemoteOllamaPeers;
  discoverSecondaryOllamaUrlFn?: typeof discoverSecondaryOllamaUrl;
  fixVerifiedFn?: typeof fixVerifiedTranslations;
  getChangedKeysFn?: typeof resolveChangedKeysBySource;
  listOllamaModelsFn?: typeof listOllamaModels;
  ollamaDeps?: Partial<OllamaClientDeps>;
  outputStream?: NodeJS.WriteStream;
  signal?: AbortSignal;
  translateKeysFn?: typeof translateKeysWithValidation;
  useGui?: boolean;
  verifyTranslationsFn?: typeof verifyTranslationsWithOllama;
}

interface AuditEntryState {
  audit: FileAudit;
  originalTargetData: TranslationDict;
  rel: string;
  sourceData: TranslationDict;
  targetData: TranslationDict;
}

function makeFallbackWorker(
  url: string,
  id: string,
  label: string,
  isLocal = true,
): DiscoveredOllamaWorker {
  return {
    gpu: label,
    id,
    isLocal,
    label,
    latencyMs: 0,
    maxConcurrency: 1,
    models: [],
    source: "env",
    url: url.trim().replace(/\/+$/, ""),
  };
}

export async function main(
  argv: readonly string[] = process.argv.slice(2),
  runtimeDeps?: MainRuntimeDeps,
): Promise<number> {
  const env = runtimeDeps?.ollamaDeps?.env ?? process.env;
  const args = parseCliArgs(argv, env);
  if (args.help) {
    process.stdout.write(formatHelpText());
    return 0;
  }

  const root = path.resolve(args.root);
  const extraLangs = args.languages
    .split(",")
    .map((x) => x.trim())
    .filter((x) => x.length > 0);
  const prune = !args.noPrune;

  let sets = discoverTranslationSets(root, args.sourceLang, extraLangs);
  if (sets.length === 0) {
    console.log(
      `No Translations/${args.sourceLang}/*.json files found under ${root}`,
    );
    return 0;
  }

  const onlySet = new Set(
    args.onlyLanguages
      .split(",")
      .map((x) => x.trim().toLowerCase())
      .filter((x) => x.length > 0),
  );
  if (onlySet.size > 0) {
    sets = sets.map((set) => ({
      sourcePath: set.sourcePath,
      targets: set.targets.filter((t) => onlySet.has(t.language.toLowerCase())),
    }));
  }

  const allAudits: Array<[TranslationDict, TranslationDict, FileAudit]> = [];
  const parseErrors: string[] = [];
  for (const set of sets) {
    let sourceData: TranslationDict;
    try {
      sourceData = loadJsonDict(set.sourcePath);
    } catch (err) {
      parseErrors.push(err instanceof Error ? err.message : String(err));
      continue;
    }
    for (const { language, targetPath } of set.targets) {
      let targetData: TranslationDict;
      try {
        targetData = fs.existsSync(targetPath) ? loadJsonDict(targetPath) : {};
      } catch (err) {
        parseErrors.push(err instanceof Error ? err.message : String(err));
        continue;
      }
      const audit = auditTranslation(
        sourceData,
        targetData,
        set.sourcePath,
        targetPath,
        language,
      );
      allAudits.push([sourceData, targetData, audit]);
    }
  }

  if (parseErrors.length > 0) {
    for (const err of parseErrors) {
      console.error(`[ERROR] ${err}`);
    }
    return 1;
  }

  if (args.exportMissing) {
    const payload = buildExportPayload(
      allAudits.map(([s, , a]) => [s, a]),
      root,
    );
    fs.mkdirSync(path.dirname(args.exportMissing), { recursive: true });
    fs.writeFileSync(
      args.exportMissing,
      `${JSON.stringify(payload, null, 2)}\n`,
      "utf8",
    );
    console.log(
      `Exported missing keys for ${Object.keys(payload).length} file(s) to ${args.exportMissing}`,
    );
    return 0;
  }

  if (args.importFile) {
    const rawImport = fs
      .readFileSync(args.importFile, "utf8")
      .replace(/^\uFEFF/, "");
    const imported = JSON.parse(rawImport) as Record<string, unknown>;
    for (const [sourceData, targetData, audit] of allAudits) {
      const rel = toPosixRelative(root, audit.targetPath);
      const updates = imported[rel];
      if (
        updates !== null &&
        typeof updates === "object" &&
        !Array.isArray(updates)
      ) {
        for (const [k, v] of Object.entries(
          updates as Record<string, unknown>,
        )) {
          if (
            Object.hasOwn(sourceData, k) &&
            typeof v === "string" &&
            v.trim().length > 0
          ) {
            if (tokensEqual(extractTokens(sourceData[k]), extractTokens(v))) {
              targetData[k] = v;
            } else {
              console.error(
                `  [warn] Skipped ${rel}:${k} due to token mismatch`,
              );
            }
          }
        }
      }
      const aligned = alignDictionary(sourceData, targetData, prune);
      saveJsonDict(audit.targetPath, aligned);
    }
    console.log("Imported translations and aligned files.");
    return 0;
  }

  if (args.context && !(args.fix || args.pruneOnly || args.verify)) {
    const allKeys: string[] = [];
    const seenKeys = new Set<string>();
    for (const [sourceData] of allAudits) {
      for (const k of Object.keys(sourceData)) {
        if (!seenKeys.has(k)) {
          seenKeys.add(k);
          allKeys.push(k);
        }
      }
    }
    const contexts = indexCsharpKeyUsage(root, allKeys);
    for (const k of allKeys) {
      const ctx = contexts.get(k);
      if (ctx && (ctx.variable || ctx.usages.length > 0)) {
        const varStr = ctx.variable
          ? colorize(ctx.variable, ANSI_CYAN)
          : colorize("(direct)", ANSI_DIM);
        console.log(`${colorize(k, ANSI_GREEN)} -> ${varStr}`);
        for (const u of ctx.usages) {
          for (const uline of u.split(/\r?\n/)) {
            console.log(`  ${colorize(uline, ANSI_DIM)}`);
          }
        }
      } else {
        console.log(
          `${colorize(k, ANSI_YELLOW)} -> ${colorize("[unused in C#]", ANSI_RED)}`,
        );
      }
    }
    return 0;
  }

  if (args.pruneUnused) {
    const uniqueSources = new Map<string, TranslationDict>();
    for (const [sourceData, , audit] of allAudits) {
      if (!uniqueSources.has(audit.sourcePath)) {
        uniqueSources.set(audit.sourcePath, sourceData);
      }
    }

    const allSourceKeys: string[] = [];
    const seenSourceKeys = new Set<string>();
    for (const sourceData of uniqueSources.values()) {
      for (const k of Object.keys(sourceData)) {
        if (!seenSourceKeys.has(k)) {
          seenSourceKeys.add(k);
          allSourceKeys.push(k);
        }
      }
    }

    const unusedKeys = findUnusedTranslationKeys(root, allSourceKeys);
    let totalRemoved = 0;

    if (args.dryRun) {
      for (const [sourcePath, sourceData] of uniqueSources.entries()) {
        const toRemove = Object.keys(sourceData).filter((k) =>
          unusedKeys.has(k),
        );
        if (toRemove.length === 0) continue;
        totalRemoved += toRemove.length;
        const relSource = toPosixRelative(root, sourcePath);
        console.log(
          `${colorize("[DRY-RUN]", ANSI_YELLOW)} ${relSource}: would remove ${toRemove.length} unused key(s)`,
        );
        for (const k of toRemove) {
          console.log(`  ${colorize("- unused:", ANSI_RED)} ${k}`);
        }
      }
      if (totalRemoved === 0) {
        console.log(`No unused ${args.sourceLang} translation keys found.`);
      } else {
        console.log(
          `Dry run complete: ${totalRemoved} unused key(s) would be removed (re-run without --dry-run to apply).`,
        );
      }
      return 0;
    }

    for (const [sourcePath, sourceData] of uniqueSources.entries()) {
      const toRemove = Object.keys(sourceData).filter((k) => unusedKeys.has(k));
      if (toRemove.length === 0) continue;
      totalRemoved += toRemove.length;
      for (const k of toRemove) {
        delete sourceData[k];
      }
      saveJsonDict(sourcePath, sourceData);
      const relSource = toPosixRelative(root, sourcePath);
      console.log(
        `${colorize("[PRUNE]", ANSI_CYAN)} ${relSource}: removed ${toRemove.length} unused key(s)`,
      );
      if (args.verbose) {
        for (const k of toRemove) {
          console.log(`  ${colorize("- unused:", ANSI_RED)} ${k}`);
        }
      }
    }

    // Recompute target audits against the updated source dictionaries.
    for (let i = 0; i < allAudits.length; i++) {
      const [sourceData, targetData, oldAudit] = allAudits[i];
      allAudits[i] = [
        sourceData,
        targetData,
        auditTranslation(
          sourceData,
          targetData,
          oldAudit.sourcePath,
          oldAudit.targetPath,
          oldAudit.language,
        ),
      ];
    }

    if (!(args.pruneOnly || args.fix || args.verify || args.fixVerify)) {
      if (totalRemoved === 0) {
        console.log(`No unused ${args.sourceLang} translation keys found.`);
      } else if (prune) {
        for (const [sourceData, targetData, audit] of allAudits) {
          const aligned = alignDictionary(sourceData, targetData, true);
          if (!dictsEqual(aligned, targetData)) {
            saveJsonDict(audit.targetPath, aligned);
            console.log(
              `${colorize("[SYNC]", ANSI_CYAN)} ${toPosixRelative(root, audit.targetPath)}`,
            );
          }
        }
      }
      return 0;
    }
  }

  if (args.pruneOnly || args.fix || args.verify || args.fixVerify) {
    let anyFailed = false;
    const verifyPath = args.verifyFile ?? path.join(root, DEFAULT_VERIFY_FILE);
    let verifyReport: VerifyReport = {};
    try {
      verifyReport =
        args.verify || args.fixVerify ? loadVerifyReport(verifyPath) : {};
    } catch (err) {
      console.error(
        `[ERROR] ${err instanceof Error ? err.message : String(err)}`,
      );
      return 1;
    }

    const entries: AuditEntryState[] = allAudits.map(
      ([sourceData, targetData, audit]) => ({
        audit,
        originalTargetData: { ...targetData },
        rel: toPosixRelative(root, audit.targetPath),
        sourceData,
        targetData,
      }),
    );

    const changedBySource =
      args.changed && (args.verify || args.fixVerify)
        ? (runtimeDeps?.getChangedKeysFn ?? resolveChangedKeysBySource)(
            root,
            entries.map((e) => ({
              sourceData: e.sourceData,
              sourcePath: e.audit.sourcePath,
            })),
            args.changedRef,
          )
        : null;

    const hasChangedKeysToVerify =
      args.verify &&
      (changedBySource === null ||
        entries.some((e) => {
          const changed = changedBySource.get(e.audit.sourcePath);
          if (!changed || changed.size === 0) return false;
          for (const k of changed) {
            if (
              Object.hasOwn(e.targetData, k) &&
              e.targetData[k].trim().length > 0
            ) {
              return true;
            }
          }
          return false;
        }));

    let hasUnresolvedVerify = false;
    if (args.fixVerify && Object.keys(verifyReport).length > 0) {
      for (const entry of entries) {
        const recorded = verifyReport[entry.rel];
        if (!recorded) continue;
        const changed = changedBySource?.get(entry.audit.sourcePath);
        const unresolved = Object.entries(recorded).some(
          ([k, v]) =>
            (changedBySource === null || Boolean(changed?.has(k))) &&
            Object.hasOwn(entry.sourceData, k) &&
            Object.hasOwn(entry.targetData, k) &&
            entry.targetData[k] === (v.translation ?? entry.targetData[k]),
        );
        if (unresolved) {
          hasUnresolvedVerify = true;
          break;
        }
      }
    }

    const needsOllama =
      hasChangedKeysToVerify ||
      hasUnresolvedVerify ||
      (args.fix && entries.some((e) => e.audit.needsTranslation.length > 0));

    if (
      changedBySource !== null &&
      !needsOllama &&
      !args.pruneOnly
    ) {
      console.log(
        `No changed ${args.sourceLang} translation keys found against ${args.changedRef}.`,
      );
      return 0;
    }

    const listModels = runtimeDeps?.listOllamaModelsFn ?? listOllamaModels;
    const detectVram = runtimeDeps?.detectGpuVramBytesFn ?? detectGpuVramBytes;
    const discoverSecondary =
      runtimeDeps?.discoverSecondaryOllamaUrlFn ?? discoverSecondaryOllamaUrl;
    const discoverPeers =
      runtimeDeps?.discoverRemoteOllamaPeersFn ?? discoverRemoteOllamaPeers;

    let resolvedWorkers: ResolvedTranslationWorker[] = [];
    let offlineWorkers: OfflineTranslationWorker[] = [];

    if (needsOllama) {
      const usingDefaultHost =
        !env.OLLAMA_HOST &&
        /^https?:\/\/(localhost|127\.0\.0\.1):11434\/?$/i.test(args.ollamaUrl);
      const isMockedSingleHost = Boolean(
        runtimeDeps?.listOllamaModelsFn &&
          !runtimeDeps?.discoverOllamaWorkersFn &&
          !runtimeDeps?.discoverRemoteOllamaPeersFn,
      );

      let discoveredWorkers: DiscoveredOllamaWorker[] = [];
      if (!isMockedSingleHost && usingDefaultHost) {
        if (runtimeDeps?.discoverOllamaWorkersFn) {
          discoveredWorkers = await runtimeDeps
            .discoverOllamaWorkersFn({
              fetchFn: runtimeDeps.ollamaDeps?.fetch,
              probeTimeoutMs: 1200,
            })
            .catch(() => []);
        } else {
          discoveredWorkers = await discoverPeers({
            env,
            fetchImpl: runtimeDeps?.ollamaDeps?.fetch,
            includeLocal: true,
            knownUrls: [],
            logPrefix: "translations",
            probeTimeoutMs: 1200,
            wakeRemote: args.noWol ? false : undefined,
          }).catch(() => []);
        }
      }

      const candidateWorkers: DiscoveredOllamaWorker[] = [...discoveredWorkers];
      const seenUrls = new Set(
        candidateWorkers.map((w) => normalizeWorkerUrl(w.url)),
      );

      if (candidateWorkers.length === 0) {
        candidateWorkers.push(
          makeFallbackWorker(
            args.ollamaUrl,
            "primary",
            args.ollamaUrl.replace(/^https?:\/\//i, ""),
            true,
          ),
        );
        seenUrls.add(normalizeWorkerUrl(args.ollamaUrl));
      }

      const primaryBaseUrl = candidateWorkers[0].url;
      const secondaryUrl = await discoverSecondary(
        primaryBaseUrl,
        args.secondaryOllamaUrl,
        0.8,
        runtimeDeps?.ollamaDeps,
      );
      if (secondaryUrl && !seenUrls.has(normalizeWorkerUrl(secondaryUrl))) {
        candidateWorkers.push(
          makeFallbackWorker(
            secondaryUrl,
            "secondary",
            `secondary (${secondaryUrl.replace(/^https?:\/\//i, "")})`,
            true,
          ),
        );
        seenUrls.add(normalizeWorkerUrl(secondaryUrl));
      }

      const resolution = await resolveTranslationWorkers({
        deps: runtimeDeps?.ollamaDeps,
        detectGpuVramBytesFn: detectVram,
        listOllamaModelsFn: listModels,
        requestedModel: args.model,
        signal: runtimeDeps?.signal,
        workers: candidateWorkers,
      });
      resolvedWorkers = resolution.resolved;

      if (resolvedWorkers.length === 0) {
        const firstErr =
          resolution.errors[0]?.error ?? "no reachable Ollama workers";
        console.error(
          `[error] Could not connect to Ollama at ${primaryBaseUrl}: ${firstErr}\n` +
            "Tip: start Ollama or use --export-missing / --import-file.",
        );
        return 2;
      }

      if (
        !isMockedSingleHost &&
        usingDefaultHost &&
        !runtimeDeps?.discoverOllamaWorkersFn
      ) {
        offlineWorkers = findOfflineInventoryWorkers(candidateWorkers, {
          reason: args.noWol
            ? "offline (--no-wol)"
            : "offline / did not respond after WoL",
        });
      }

      const allCoder = resolvedWorkers.every((w) =>
        args.verify ? w.isVerifyCoder : w.isFixCoder,
      );
      if (allCoder) {
        console.error(
          `[warn] '${resolvedWorkers[0].verifyModel}' is a code-tuned model and is unreliable for translation QA; ` +
            "verify suggestions will NOT be auto-applied. Try `ollama pull gemma4:12b` (16 GB), " +
            "`ollama pull gemma4:26b` (24 GB), or `ollama pull qwen4:35b-a3b` (64 GB Mac Studio).",
        );
      }
    }

    const effectiveUseGui = args.noGui ? false : runtimeDeps?.useGui;

    // ── Phase 1: --fix (translate missing/empty keys across all files in parallel) ──
    if (args.fix && resolvedWorkers.length > 0) {
      const filesNeedingFix = entries.filter(
        (e) => e.audit.needsTranslation.length > 0,
      );
      if (filesNeedingFix.length > 0) {
        const allMissingKeys = new Set<string>();
        for (const entry of filesNeedingFix) {
          for (const k of entry.audit.needsTranslation) {
            allMissingKeys.add(k);
          }
        }
        const keyContexts = indexCsharpKeyUsage(root, [...allMissingKeys]);
        const effectiveBatchSize = computeEffectiveBatchSize({
          batchSize: args.batchSize,
          batchSizeExplicit: args.batchSizeExplicit,
          fileKeyCounts: filesNeedingFix.map(
            (e) => e.audit.needsTranslation.length,
          ),
          workerCount: resolvedWorkers.length,
        });

        interface TranslateTaskPayload {
          batch: TranslationDict;
          entry: AuditEntryState;
        }
        const tasks: SwarmTaskItem<TranslateTaskPayload>[] = [];
        const failedByFile = new Map<string, Set<string>>();

        for (const entry of filesNeedingFix) {
          const missingMap: TranslationDict = {};
          for (const k of entry.audit.needsTranslation) {
            missingMap[k] = entry.sourceData[k];
          }
          const batches = chunkRecord(missingMap, effectiveBatchSize);
          const shortFile = formatShortTranslationLabel(entry.rel);
          for (let i = 0; i < batches.length; i += 1) {
            const batch = batches[i];
            tasks.push({
              batchIndex: i + 1,
              batchTotal: batches.length,
              fileRel: entry.rel,
              id: `fix:${entry.rel}:${i + 1}/${batches.length}`,
              keyCount: Object.keys(batch).length,
              language: entry.audit.language,
              payload: { batch, entry },
              shortFile,
            });
          }
        }

        const swarmResult = await runTranslationSwarm<
          TranslateTaskPayload,
          { accepted: TranslationDict; failed: string[] }
        >({
          env,
          execute: async (task, worker, { onProgress }) => {
            const { batch, entry } = task.payload;
            if (runtimeDeps?.translateKeysFn) {
              const res = await runtimeDeps.translateKeysFn({
                batchSize: effectiveBatchSize,
                deps: runtimeDeps.ollamaDeps,
                keyContexts,
                missingMap: batch,
                model: worker.fixModel,
                ollamaUrl: worker.url,
                onBatchDone: (batchUpdates) => {
                  Object.assign(entry.targetData, batchUpdates);
                  saveJsonDict(
                    entry.audit.targetPath,
                    alignDictionary(entry.sourceData, entry.targetData, prune),
                  );
                },
                signal: runtimeDeps.signal,
                sourceLang: args.sourceLang,
                targetLang: entry.audit.language,
                timeout: args.timeout,
                verbose: args.verbose,
              });
              return {
                acceptedCount: Object.keys(res.accepted).length,
                failedCount: res.failed.length,
                result: res,
              };
            }

            const accepted: TranslationDict = {};
            let pending: TranslationDict = { ...batch };
            const tpsSamples: number[] = [];

            for (let attempt = 0; attempt <= 1; attempt += 1) {
              if (Object.keys(pending).length === 0) break;
              const stats: OllamaStats = {};
              const translated = await translateBatchOllama({
                batch: pending,
                deps: runtimeDeps?.ollamaDeps,
                keyContexts,
                model: worker.fixModel,
                ollamaUrl: worker.url,
                onProgress,
                signal: runtimeDeps?.signal,
                sourceLang: args.sourceLang,
                statsOut: stats,
                targetLang: entry.audit.language,
                timeout: args.timeout,
              });
              if (stats.tokPerSec !== undefined && stats.tokPerSec > 0) {
                tpsSamples.push(stats.tokPerSec);
              }
              const nextPending: TranslationDict = {};
              for (const [k, srcVal] of Object.entries(pending)) {
                const tgtVal = translated[k];
                if (
                  tgtVal &&
                  tokensEqual(extractTokens(srcVal), extractTokens(tgtVal))
                ) {
                  accepted[k] = tgtVal;
                } else {
                  nextPending[k] = srcVal;
                }
              }
              pending = nextPending;
            }

            const failed = Object.keys(pending);
            const avgTps =
              tpsSamples.length > 0
                ? tpsSamples.reduce((a, b) => a + b, 0) / tpsSamples.length
                : undefined;
            return {
              acceptedCount: Object.keys(accepted).length,
              failedCount: failed.length,
              result: { accepted, failed },
              tokPerSec: avgTps,
            };
          },
          mode: "translate",
          offlineWorkers,
          onTaskComplete: (task, outcome) => {
            const { entry } = task.payload;
            if (Object.keys(outcome.result.accepted).length > 0) {
              Object.assign(entry.targetData, outcome.result.accepted);
              saveJsonDict(
                entry.audit.targetPath,
                alignDictionary(entry.sourceData, entry.targetData, prune),
              );
            }
            if (outcome.result.failed.length > 0) {
              let set = failedByFile.get(entry.rel);
              if (!set) {
                set = new Set<string>();
                failedByFile.set(entry.rel, set);
              }
              for (const k of outcome.result.failed) {
                set.add(k);
              }
            }
          },
          outputStream: runtimeDeps?.outputStream,
          signal: runtimeDeps?.signal,
          tasks,
          useGui: effectiveUseGui,
          verbose: args.verbose,
          workers: resolvedWorkers,
        });

        for (const failedTask of swarmResult.failedTasks) {
          anyFailed = true;
          console.error(
            `  [warn] Batch failed for ${failedTask.task.fileRel}: ${failedTask.error}`,
          );
        }
        for (const [rel, keys] of failedByFile.entries()) {
          if (keys.size > 0) {
            anyFailed = true;
            console.error(
              `  [warn] ${keys.size} key(s) failed validation for ${rel}: ${[...keys].slice(0, 5).join(", ")}`,
            );
          }
        }
      }
    }

    // ── Phase 2: --verify (semantic QA pass across all files in parallel) ──
    if (args.verify && resolvedWorkers.length > 0) {
      const allSourceKeys = new Set<string>();
      for (const entry of entries) {
        const changed = changedBySource?.get(entry.audit.sourcePath);
        for (const k of Object.keys(entry.sourceData)) {
          if (changedBySource === null || changed?.has(k)) {
            allSourceKeys.add(k);
          }
        }
      }
      const verifyContexts = indexCsharpKeyUsage(root, [...allSourceKeys]);

      const issuesByFile = new Map<string, Record<string, VerifyIssue>>();
      const issueWorkerCoderByFile = new Map<string, boolean>();
      const pairsByFile = new Map<string, Record<string, VerifyBatchItem>>();

      for (const entry of entries) {
        const changed = changedBySource?.get(entry.audit.sourcePath);
        const scopedSource: TranslationDict = {};
        for (const k of Object.keys(entry.sourceData)) {
          if (changedBySource === null || changed?.has(k)) {
            scopedSource[k] = entry.sourceData[k];
          }
        }
        issuesByFile.set(
          entry.rel,
          findOverlongTitleIssues(scopedSource, entry.targetData),
        );
        const pairs: Record<string, VerifyBatchItem> = {};
        for (const k of Object.keys(scopedSource)) {
          if (
            Object.hasOwn(entry.targetData, k) &&
            entry.targetData[k].trim().length > 0
          ) {
            const item: VerifyBatchItem = {
              source: entry.sourceData[k],
              translation: entry.targetData[k],
            };
            if (
              !k.endsWith("_desc") &&
              Object.hasOwn(entry.sourceData, `${k}_desc`)
            ) {
              item.key_role =
                "piece/item title (has sibling _desc key; must stay concise)";
            }
            const hint = verifyContexts.get(k)?.formatHint();
            if (hint) {
              item.code_context = hint;
            }
            pairs[k] = item;
          }
        }
        pairsByFile.set(entry.rel, pairs);
      }

      const effectiveBatchSize = computeEffectiveBatchSize({
        batchSize: args.batchSize,
        batchSizeExplicit: args.batchSizeExplicit,
        fileKeyCounts: entries.map(
          (e) => Object.keys(pairsByFile.get(e.rel) ?? {}).length,
        ),
        workerCount: resolvedWorkers.length,
      });

      interface VerifyTaskPayload {
        batch: Record<string, VerifyBatchItem>;
        entry: AuditEntryState;
        sourceSlice: TranslationDict;
        targetSlice: TranslationDict;
      }
      const tasks: SwarmTaskItem<VerifyTaskPayload>[] = [];

      for (const entry of entries) {
        const pairs = pairsByFile.get(entry.rel) ?? {};
        const batches = chunkRecord(pairs, effectiveBatchSize);
        const shortFile = formatShortTranslationLabel(entry.rel);
        for (let i = 0; i < batches.length; i += 1) {
          const batch = batches[i];
          const sourceSlice: TranslationDict = {};
          const targetSlice: TranslationDict = {};
          for (const k of Object.keys(batch)) {
            sourceSlice[k] = entry.sourceData[k];
            targetSlice[k] = entry.targetData[k];
          }
          tasks.push({
            batchIndex: i + 1,
            batchTotal: batches.length,
            fileRel: entry.rel,
            id: `verify:${entry.rel}:${i + 1}/${batches.length}`,
            keyCount: Object.keys(batch).length,
            language: entry.audit.language,
            payload: { batch, entry, sourceSlice, targetSlice },
            shortFile,
          });
        }
      }

      if (tasks.length > 0) {
        await runTranslationSwarm<
          VerifyTaskPayload,
          Record<string, VerifyIssue>
        >({
          env,
          execute: async (task, worker, { onProgress }) => {
            const { batch, entry, sourceSlice, targetSlice } = task.payload;
            if (runtimeDeps?.verifyTranslationsFn) {
              const issues = await runtimeDeps.verifyTranslationsFn({
                batchSize: effectiveBatchSize,
                deps: runtimeDeps.ollamaDeps,
                keyContexts: verifyContexts,
                model: worker.verifyModel,
                ollamaUrl: worker.url,
                signal: runtimeDeps.signal,
                sourceData: sourceSlice,
                sourceLang: args.sourceLang,
                targetData: targetSlice,
                targetLang: entry.audit.language,
                timeout: args.timeout,
                verbose: args.verbose,
              });
              return {
                acceptedCount: task.keyCount,
                failedCount: 0,
                flaggedCount: Object.keys(issues).length,
                result: issues,
              };
            }

            const stats: OllamaStats = {};
            const batchKeys = Object.keys(batch);
            try {
              const issues = await verifyBatchOllama({
                batch,
                deps: runtimeDeps?.ollamaDeps,
                model: worker.verifyModel,
                ollamaUrl: worker.url,
                onProgress,
                signal: runtimeDeps?.signal,
                sourceLang: args.sourceLang,
                statsOut: stats,
                targetLang: entry.audit.language,
                timeout: args.timeout,
              });
              return {
                acceptedCount: batchKeys.length,
                failedCount: 0,
                flaggedCount: Object.keys(issues).length,
                result: issues,
                tokPerSec: stats.tokPerSec,
              };
            } catch (err) {
              if (err instanceof UserInterruptError) {
                throw err;
              }
              const isTimeout = err instanceof OllamaTimeoutError;
              const isHttp400 =
                err instanceof OllamaHttpError && err.status === 400;
              if ((isTimeout || isHttp400) && batchKeys.length > 1) {
                const mid = Math.floor(batchKeys.length / 2);
                const halves = [batchKeys.slice(0, mid), batchKeys.slice(mid)];
                const merged: Record<string, VerifyIssue> = {};
                for (const subKeys of halves) {
                  const subBatch: Record<string, VerifyBatchItem> = {};
                  for (const k of subKeys) {
                    subBatch[k] = batch[k];
                  }
                  const subIssues = await verifyBatchOllama({
                    batch: subBatch,
                    deps: runtimeDeps?.ollamaDeps,
                    model: worker.verifyModel,
                    ollamaUrl: worker.url,
                    onProgress,
                    signal: runtimeDeps?.signal,
                    sourceLang: args.sourceLang,
                    statsOut: stats,
                    targetLang: entry.audit.language,
                    timeout: args.timeout,
                  });
                  Object.assign(merged, subIssues);
                }
                return {
                  acceptedCount: batchKeys.length,
                  detail: "split 2 halves",
                  failedCount: 0,
                  flaggedCount: Object.keys(merged).length,
                  result: merged,
                  tokPerSec: stats.tokPerSec,
                };
              }
              throw err;
            }
          },
          mode: "verify",
          offlineWorkers,
          onTaskComplete: (task, outcome, worker) => {
            const existing = issuesByFile.get(task.payload.entry.rel) ?? {};
            Object.assign(existing, outcome.result);
            issuesByFile.set(task.payload.entry.rel, existing);
            if (isCoderModel(worker.verifyModel)) {
              issueWorkerCoderByFile.set(task.payload.entry.rel, true);
            }
          },
          outputStream: runtimeDeps?.outputStream,
          signal: runtimeDeps?.signal,
          tasks,
          useGui: effectiveUseGui,
          verbose: args.verbose,
          workers: resolvedWorkers,
        });
      }

      for (const entry of entries) {
        const issues = issuesByFile.get(entry.rel) ?? {};
        const issueKeys = Object.keys(issues);
        const usedCoder = Boolean(issueWorkerCoderByFile.get(entry.rel));

        if (issueKeys.length === 0) {
          const pairs = pairsByFile.get(entry.rel) ?? {};
          if (changedBySource === null || Object.keys(pairs).length > 0) {
            console.log(`${colorize("[QA OK]", ANSI_GREEN)} ${entry.rel}`);
          }
          if (changedBySource === null) {
            delete verifyReport[entry.rel];
          } else {
            removeKeys(verifyReport, entry.rel, Object.keys(pairs));
          }
        } else {
          console.log(
            `${colorize("[QA]  ", ANSI_YELLOW)} ${entry.rel} (${issueKeys.length} issue(s))`,
          );
          const builtEntries = buildFileEntries(
            entry.sourceData,
            entry.targetData,
            issues,
          );
          if (changedBySource === null) {
            verifyReport[entry.rel] = builtEntries;
          } else {
            const pairs = pairsByFile.get(entry.rel) ?? {};
            removeKeys(verifyReport, entry.rel, Object.keys(pairs));
            verifyReport[entry.rel] = {
              ...(verifyReport[entry.rel] ?? {}),
              ...builtEntries,
            };
          }
          const appliedKeys: string[] = [];
          for (const [k, info] of Object.entries(issues)) {
            const reason = info.reason ?? "";
            const suggestion = info.suggestion ?? "";
            console.log(`  ? ${k}: ${reason}`);
            if (args.verbose) {
              console.log(`      EN:  ${entry.sourceData[k]}`);
              console.log(`      CUR: ${entry.targetData[k] ?? ""}`);
            }
            if (suggestion) {
              console.log(`      ->   ${suggestion}`);
              if (
                args.fix &&
                !usedCoder &&
                tokensEqual(
                  extractTokens(entry.sourceData[k]),
                  extractTokens(suggestion),
                ) &&
                isLengthProportionate(entry.sourceData[k], suggestion)
              ) {
                entry.targetData[k] = suggestion;
                appliedKeys.push(k);
              }
            }
          }
          removeKeys(verifyReport, entry.rel, appliedKeys);
          if (args.fix && appliedKeys.length > 0) {
            console.log(
              `  Applied ${appliedKeys.length} verified suggestion(s) to ${entry.rel}`,
            );
          } else if (!(args.fix || args.fixVerify)) {
            anyFailed = true;
          }
        }
      }
    }

    // ── Phase 3: --fix-verify (compose fixes for flagged verify issues in parallel) ──
    if (args.fixVerify) {
      const filesWithPendingVerify: Array<{
        entry: AuditEntryState;
        recorded: Record<string, VerifyEntry>;
      }> = [];

      for (const entry of entries) {
        if (!Object.hasOwn(verifyReport, entry.rel)) continue;
        let recorded = verifyReport[entry.rel];
        const resolved = Object.entries(recorded)
          .filter(
            ([k, v]) =>
              !Object.hasOwn(entry.sourceData, k) ||
              !Object.hasOwn(entry.targetData, k) ||
              entry.targetData[k] !== (v.translation ?? entry.targetData[k]),
          )
          .map(([k]) => k);
        removeKeys(verifyReport, entry.rel, resolved);
        recorded = verifyReport[entry.rel] ?? {};
        if (changedBySource !== null) {
          const changed = changedBySource.get(entry.audit.sourcePath);
          const scopedRecorded: Record<string, VerifyEntry> = {};
          for (const [k, v] of Object.entries(recorded)) {
            if (changed?.has(k)) {
              scopedRecorded[k] = v;
            }
          }
          recorded = scopedRecorded;
        }
        if (Object.keys(recorded).length > 0) {
          filesWithPendingVerify.push({ entry, recorded });
        }
      }

      if (filesWithPendingVerify.length > 0 && resolvedWorkers.length > 0) {
        const nonCoderWorkers = resolvedWorkers.filter((w) => !w.isFixCoder);
        if (nonCoderWorkers.length === 0) {
          for (const { entry } of filesWithPendingVerify) {
            console.error(
              `[warn] Skipping --fix-verify for ${entry.rel}: '${resolvedWorkers[0].fixModel}' is a code-tuned model.`,
            );
          }
          anyFailed = true;
        } else {
          const allRecordedKeys = new Set<string>();
          for (const { recorded } of filesWithPendingVerify) {
            for (const k of Object.keys(recorded)) {
              allRecordedKeys.add(k);
            }
          }
          const fixContexts = indexCsharpKeyUsage(root, [...allRecordedKeys]);
          const effectiveBatchSize = computeEffectiveBatchSize({
            batchSize: args.batchSize,
            batchSizeExplicit: args.batchSizeExplicit,
            fileKeyCounts: filesWithPendingVerify.map(
              (f) => Object.keys(f.recorded).length,
            ),
            workerCount: nonCoderWorkers.length,
          });

          interface FixVerifyTaskPayload {
            batch: Record<string, VerifyEntry>;
            entry: AuditEntryState;
          }
          const tasks: SwarmTaskItem<FixVerifyTaskPayload>[] = [];
          const fixedCountByFile = new Map<string, number>();
          const totalCountByFile = new Map<string, number>();
          const unfixedByFile = new Map<string, string[]>();

          for (const { entry, recorded } of filesWithPendingVerify) {
            totalCountByFile.set(entry.rel, Object.keys(recorded).length);
            fixedCountByFile.set(entry.rel, 0);
            unfixedByFile.set(entry.rel, []);
            const batches = chunkRecord(recorded, effectiveBatchSize);
            const shortFile = formatShortTranslationLabel(entry.rel);
            for (let i = 0; i < batches.length; i += 1) {
              const batch = batches[i];
              tasks.push({
                batchIndex: i + 1,
                batchTotal: batches.length,
                fileRel: entry.rel,
                id: `fix-verify:${entry.rel}:${i + 1}/${batches.length}`,
                keyCount: Object.keys(batch).length,
                language: entry.audit.language,
                payload: { batch, entry },
                shortFile,
              });
            }
          }

          const swarmResult = await runTranslationSwarm<
            FixVerifyTaskPayload,
            { fixed: TranslationDict; unfixed: string[] }
          >({
            env,
            execute: async (task, worker, { onProgress }) => {
              const { batch, entry } = task.payload;
              if (runtimeDeps?.fixVerifiedFn) {
                const res = await runtimeDeps.fixVerifiedFn({
                  batchSize: effectiveBatchSize,
                  deps: runtimeDeps.ollamaDeps,
                  entries: batch,
                  keyContexts: fixContexts,
                  model: worker.fixModel,
                  ollamaUrl: worker.url,
                  signal: runtimeDeps.signal,
                  sourceLang: args.sourceLang,
                  targetLang: entry.audit.language,
                  timeout: args.timeout,
                });
                return {
                  acceptedCount: Object.keys(res.fixed).length,
                  failedCount: res.unfixed.length,
                  result: res,
                };
              }

              const isValid = (
                k: string,
                candidate?: string | null,
              ): boolean => {
                if (!candidate) return false;
                const rec = batch[k];
                const source = rec.source ?? "";
                return (
                  candidate.trim() !== (rec.translation ?? "").trim() &&
                  tokensEqual(
                    extractTokens(source),
                    extractTokens(candidate),
                  ) &&
                  isLengthProportionate(source, candidate)
                );
              };

              const fixed: TranslationDict = {};
              let pending: Record<string, VerifyEntry> = { ...batch };
              const tpsSamples: number[] = [];

              for (let attempt = 0; attempt <= 1; attempt += 1) {
                if (Object.keys(pending).length === 0) break;
                const request: Record<string, FixBatchItem> = {};
                for (const [k, rec] of Object.entries(pending)) {
                  const item: FixBatchItem = {
                    reason: rec.reason ?? "",
                    source: rec.source ?? "",
                    translation: rec.translation ?? "",
                  };
                  if (rec.suggestion) {
                    item.suggestion = rec.suggestion;
                  }
                  const hint = fixContexts.get(k)?.formatHint();
                  if (hint) {
                    item.code_context = hint;
                  }
                  request[k] = item;
                }
                const stats: OllamaStats = {};
                const composed = await fixBatchOllama({
                  batch: request,
                  deps: runtimeDeps?.ollamaDeps,
                  model: worker.fixModel,
                  ollamaUrl: worker.url,
                  onProgress,
                  signal: runtimeDeps?.signal,
                  sourceLang: args.sourceLang,
                  statsOut: stats,
                  targetLang: entry.audit.language,
                  timeout: args.timeout,
                });
                if (stats.tokPerSec !== undefined && stats.tokPerSec > 0) {
                  tpsSamples.push(stats.tokPerSec);
                }
                const nextPending: Record<string, VerifyEntry> = {};
                for (const k of Object.keys(pending)) {
                  const cand = composed[k];
                  if (isValid(k, cand)) {
                    fixed[k] = cand;
                  } else {
                    nextPending[k] = pending[k];
                  }
                }
                pending = nextPending;
              }

              for (const k of Object.keys(pending)) {
                const suggestion = pending[k].suggestion;
                if (isValid(k, suggestion)) {
                  fixed[k] = suggestion;
                  delete pending[k];
                }
              }

              const unfixed = Object.keys(pending);
              const avgTps =
                tpsSamples.length > 0
                  ? tpsSamples.reduce((a, b) => a + b, 0) / tpsSamples.length
                  : undefined;
              return {
                acceptedCount: Object.keys(fixed).length,
                failedCount: unfixed.length,
                result: { fixed, unfixed },
                tokPerSec: avgTps,
              };
            },
            mode: "fix-verify",
            offlineWorkers,
            onTaskComplete: (task, outcome) => {
              const { entry } = task.payload;
              for (const [k, value] of Object.entries(outcome.result.fixed)) {
                entry.targetData[k] = value;
                if (args.verbose) {
                  console.log(`  ${k}: ${value}`);
                }
              }
              const fixedKeys = Object.keys(outcome.result.fixed);
              removeKeys(verifyReport, entry.rel, fixedKeys);
              fixedCountByFile.set(
                entry.rel,
                (fixedCountByFile.get(entry.rel) ?? 0) + fixedKeys.length,
              );
              if (outcome.result.unfixed.length > 0) {
                unfixedByFile.get(entry.rel)?.push(...outcome.result.unfixed);
              }
            },
            outputStream: runtimeDeps?.outputStream,
            signal: runtimeDeps?.signal,
            tasks,
            useGui: effectiveUseGui,
            verbose: args.verbose,
            workers: nonCoderWorkers,
          });

          for (const failedTask of swarmResult.failedTasks) {
            anyFailed = true;
            console.error(
              `  [warn] Fix-verify batch failed for ${failedTask.task.fileRel}: ${failedTask.error}`,
            );
          }

          for (const { entry } of filesWithPendingVerify) {
            const fixedCount = fixedCountByFile.get(entry.rel) ?? 0;
            const totalCount = totalCountByFile.get(entry.rel) ?? 0;
            const unfixed = unfixedByFile.get(entry.rel) ?? [];
            console.log(
              `  Fixed ${fixedCount}/${totalCount} key(s) for ${entry.rel}`,
            );
            if (unfixed.length > 0) {
              anyFailed = true;
              console.error(
                `  [warn] ${unfixed.length} key(s) could not be fixed for ${entry.rel}: ${unfixed.slice(0, 5).join(", ")}`,
              );
            }
          }
        }
      }
    }

    if (args.verify || args.fixVerify) {
      saveVerifyReport(verifyPath, verifyReport);
    }

    if (args.pruneOnly || args.fix || args.fixVerify) {
      for (const entry of entries) {
        const aligned = alignDictionary(
          entry.sourceData,
          entry.targetData,
          prune,
        );
        if (
          !dictsEqual(aligned, entry.originalTargetData) ||
          !fs.existsSync(entry.audit.targetPath)
        ) {
          saveJsonDict(entry.audit.targetPath, aligned);
          console.log(`${colorize("[SYNC]", ANSI_CYAN)} ${entry.rel}`);
        }
      }
    }

    if (
      (args.verify || args.fixVerify) &&
      Object.keys(verifyReport).length > 0
    ) {
      const remaining = Object.values(verifyReport).reduce(
        (sum, reportEntries) => sum + Object.keys(reportEntries).length,
        0,
      );
      const hint = args.fixVerify ? "" : " (run with --fix-verify to fix them)";
      console.log(
        `${remaining} verify issue(s) recorded in ${verifyPath}${hint}`,
      );
    }

    return anyFailed ? 1 : 0;
  }

  const auditsOnly = allAudits.map(([, , a]) => a);
  printAuditReport(auditsOnly, root, args.verbose);

  if (args.markdownReport) {
    const allSourceKeys: string[] = [];
    const seenSourceKeys = new Set<string>();
    for (const [sourceData] of allAudits) {
      for (const k of Object.keys(sourceData)) {
        if (!seenSourceKeys.has(k)) {
          seenSourceKeys.add(k);
          allSourceKeys.push(k);
        }
      }
    }
    const unusedKeys = [...findUnusedTranslationKeys(root, allSourceKeys)];
    fs.mkdirSync(path.dirname(args.markdownReport), { recursive: true });
    fs.writeFileSync(
      args.markdownReport,
      buildMarkdownReport(auditsOnly, root, unusedKeys),
      "utf8",
    );
  }

  return auditsOnly.every((a) => a.isAligned) ? 0 : 1;
}

const isDirectExecution =
  process.argv[1] !== undefined &&
  path.resolve(process.argv[1]) ===
    path.resolve(fileURLToPath(import.meta.url));

if (isDirectExecution) {
  const controller = new AbortController();
  process.on("SIGINT", () => {
    controller.abort();
  });

  main(process.argv.slice(2), { signal: controller.signal })
    .then((code) => {
      process.exitCode = code;
    })
    .catch((err) => {
      if (err instanceof UserInterruptError) {
        process.stderr.write("\n[ABORT] Interrupted by user.\n");
        process.exitCode = 130;
        return;
      }
      console.error(err instanceof Error ? err.message : String(err));
      process.exitCode = 1;
    });
}
