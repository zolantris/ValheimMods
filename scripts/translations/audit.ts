/**
 * Translation file discovery, JSON I/O, diffing, alignment, and reporting.
 */

import fs from "node:fs";
import path from "node:path";
import { IGNORED_DIR_NAMES } from "./context.ts";
import {
  ANSI_CYAN,
  ANSI_GREEN,
  ANSI_MAGENTA,
  ANSI_RED,
  ANSI_YELLOW,
  colorize,
} from "./ui.ts";

export const REPORT_MARKER = "<!-- valheim-mods-translations-audit -->";

export const TOKEN_PATTERN =
  /(\{\d+(?::[^}]+)?\}|<\/?[a-zA-Z]+(?:=[^>\s]+)?>|%[sdif]|\\n|\\t)/g;

export type TranslationDict = Record<string, string>;

export interface TranslationTarget {
  language: string;
  targetPath: string;
}

export interface TranslationSet {
  sourcePath: string;
  targets: TranslationTarget[];
}

export class FileAudit {
  readonly sourcePath: string;
  readonly targetPath: string;
  readonly language: string;
  missingKeys: string[];
  extraKeys: string[];
  emptyKeys: string[];
  tokenMismatches: Record<string, [string[], string[]]>;
  orderMismatch: boolean;

  constructor(options: {
    sourcePath: string;
    targetPath: string;
    language: string;
    missingKeys?: string[];
    extraKeys?: string[];
    emptyKeys?: string[];
    tokenMismatches?: Record<string, [string[], string[]]>;
    orderMismatch?: boolean;
  }) {
    this.sourcePath = options.sourcePath;
    this.targetPath = options.targetPath;
    this.language = options.language;
    this.missingKeys = options.missingKeys ?? [];
    this.extraKeys = options.extraKeys ?? [];
    this.emptyKeys = options.emptyKeys ?? [];
    this.tokenMismatches = options.tokenMismatches ?? {};
    this.orderMismatch = options.orderMismatch ?? false;
  }

  get isAligned(): boolean {
    return (
      this.missingKeys.length === 0 &&
      this.extraKeys.length === 0 &&
      this.emptyKeys.length === 0 &&
      Object.keys(this.tokenMismatches).length === 0 &&
      !this.orderMismatch
    );
  }

  get needsTranslation(): string[] {
    const seen = new Set<string>();
    const result: string[] = [];
    for (const k of [...this.missingKeys, ...this.emptyKeys]) {
      if (!seen.has(k)) {
        seen.add(k);
        result.push(k);
      }
    }
    return result;
  }
}

export function toPosixRelative(root: string, filePath: string): string {
  return path.relative(root, filePath).split(path.sep).join("/");
}

/**
 * Extract sorted formatting tokens/tags that must survive translation.
 */
export function extractTokens(text: string): string[] {
  const matches = text.match(TOKEN_PATTERN);
  return matches ? [...matches].sort() : [];
}

export function tokensEqual(
  a: readonly string[],
  b: readonly string[],
): boolean {
  if (a.length !== b.length) {
    return false;
  }
  for (let i = 0; i < a.length; i++) {
    if (a[i] !== b[i]) {
      return false;
    }
  }
  return true;
}

export function loadJsonDict(filePath: string): TranslationDict {
  const rawText = fs.readFileSync(filePath, "utf8").replace(/^\uFEFF/, "");
  let parsed: unknown;
  try {
    parsed = JSON.parse(rawText);
  } catch (err) {
    const msg = err instanceof Error ? err.message : String(err);
    throw new Error(`Invalid JSON in ${filePath}: ${msg}`);
  }
  if (parsed === null || typeof parsed !== "object" || Array.isArray(parsed)) {
    const typeName =
      parsed === null
        ? "null"
        : Array.isArray(parsed)
          ? "array"
          : typeof parsed;
    throw new Error(`Expected JSON object in ${filePath}, got ${typeName}`);
  }
  const result: TranslationDict = {};
  for (const [k, v] of Object.entries(parsed as Record<string, unknown>)) {
    result[String(k)] = v == null ? "" : String(v);
  }
  return result;
}

function sleepSync(ms: number): void {
  const buf = new SharedArrayBuffer(4);
  const view = new Int32Array(buf);
  Atomics.wait(view, 0, 0, ms);
}

export function saveJsonFile(filePath: string, data: unknown): void {
  fs.mkdirSync(path.dirname(filePath), { recursive: true });
  const content = `${JSON.stringify(data, null, 2)}\n`;
  const tmpPath = path.join(
    path.dirname(filePath),
    `${path.basename(filePath)}.${process.pid}.tmp`,
  );
  let lastErr: unknown = null;
  for (let attempt = 0; attempt < 5; attempt++) {
    try {
      fs.writeFileSync(tmpPath, content, "utf8");
      fs.renameSync(tmpPath, filePath);
      return;
    } catch (err) {
      lastErr = err;
      sleepSync(50 * (attempt + 1));
    } finally {
      if (fs.existsSync(tmpPath)) {
        try {
          fs.unlinkSync(tmpPath);
        } catch {
          // Ignore cleanup errors on locked temp files.
        }
      }
    }
  }
  if (lastErr !== null) {
    throw lastErr;
  }
}

export function saveJsonDict(filePath: string, data: TranslationDict): void {
  saveJsonFile(filePath, data);
}

/**
 * Find all `Translations/<sourceLang>/*.json` files under `root` and pair each
 * with its sibling language JSON files.
 */
export function discoverTranslationSets(
  root: string,
  sourceLang = "English",
  extraLanguages?: readonly string[],
): TranslationSet[] {
  const results: TranslationSet[] = [];
  const extraLangs = (extraLanguages ?? [])
    .map((lang) => lang.trim())
    .filter((lang) => lang.length > 0);

  function walk(dir: string): void {
    let entries: fs.Dirent[];
    try {
      entries = fs.readdirSync(dir, { withFileTypes: true });
    } catch {
      return;
    }

    const dirNames = entries
      .filter((e) => e.isDirectory() && !IGNORED_DIR_NAMES.has(e.name))
      .map((e) => e.name)
      .sort();
    const fileNames = entries
      .filter((e) => e.isFile())
      .map((e) => e.name)
      .sort();

    const currentName = path.basename(dir);
    const parentDir = path.dirname(dir);
    const parentName = path.basename(parentDir);

    if (currentName === sourceLang && parentName === "Translations") {
      const jsonFiles = fileNames
        .filter((f) => f.toLowerCase().endsWith(".json"))
        .sort();

      let siblingDirs: string[] = [];
      try {
        siblingDirs = fs
          .readdirSync(parentDir, { withFileTypes: true })
          .filter((e) => e.isDirectory() && e.name !== sourceLang)
          .map((e) => e.name)
          .sort();
      } catch {
        siblingDirs = [];
      }

      for (const filename of jsonFiles) {
        const sourcePath = path.join(dir, filename);
        const targetsMap = new Map<string, string>();

        for (const sibling of siblingDirs) {
          targetsMap.set(sibling, path.join(parentDir, sibling, filename));
        }

        for (const lang of extraLangs) {
          if (lang !== sourceLang && !targetsMap.has(lang)) {
            targetsMap.set(lang, path.join(parentDir, lang, filename));
          }
        }

        const targets: TranslationTarget[] = [...targetsMap.entries()]
          .sort(([a], [b]) => a.localeCompare(b))
          .map(([language, targetPath]) => ({ language, targetPath }));

        results.push({ sourcePath, targets });
      }
    }

    for (const sub of dirNames) {
      walk(path.join(dir, sub));
    }
  }

  walk(root);
  return results;
}

export function auditTranslation(
  sourceData: TranslationDict,
  targetData: TranslationDict,
  sourcePath: string,
  targetPath: string,
  language: string,
): FileAudit {
  const audit = new FileAudit({ language, sourcePath, targetPath });

  const sourceKeys = Object.keys(sourceData);
  const targetKeys = Object.keys(targetData);
  const sourceKeySet = new Set(sourceKeys);
  const targetKeySet = new Set(targetKeys);

  audit.missingKeys = sourceKeys.filter((k) => !targetKeySet.has(k));
  audit.extraKeys = targetKeys.filter((k) => !sourceKeySet.has(k));

  for (const k of sourceKeys) {
    if (!targetKeySet.has(k)) {
      continue;
    }
    const srcVal = sourceData[k];
    const tgtVal = targetData[k];
    if (srcVal.trim().length > 0 && tgtVal.trim().length === 0) {
      audit.emptyKeys.push(k);
      continue;
    }
    const srcTokens = extractTokens(srcVal);
    const tgtTokens = extractTokens(tgtVal);
    if (!tokensEqual(srcTokens, tgtTokens)) {
      audit.tokenMismatches[k] = [srcTokens, tgtTokens];
    }
  }

  const commonInSourceOrder = sourceKeys.filter((k) => targetKeySet.has(k));
  const commonInTargetOrder = targetKeys.filter((k) => sourceKeySet.has(k));
  audit.orderMismatch = !tokensEqual(commonInSourceOrder, commonInTargetOrder);

  return audit;
}

/**
 * Return a new dict ordered like sourceData, optionally pruning extra keys.
 */
export function alignDictionary(
  sourceData: TranslationDict,
  targetData: TranslationDict,
  prune = true,
): TranslationDict {
  const aligned: TranslationDict = {};
  for (const k of Object.keys(sourceData)) {
    if (Object.hasOwn(targetData, k)) {
      aligned[k] = targetData[k];
    }
  }
  if (!prune) {
    for (const [k, v] of Object.entries(targetData)) {
      if (!Object.hasOwn(aligned, k)) {
        aligned[k] = v;
      }
    }
  }
  return aligned;
}

export function dictsEqual(a: TranslationDict, b: TranslationDict): boolean {
  const keysA = Object.keys(a);
  const keysB = Object.keys(b);
  if (keysA.length !== keysB.length) {
    return false;
  }
  for (let i = 0; i < keysA.length; i++) {
    if (keysA[i] !== keysB[i] || a[keysA[i]] !== b[keysB[i]]) {
      return false;
    }
  }
  return true;
}

/**
 * Build a relative-path keyed JSON map of missing/empty entries for manual/agent fill.
 */
export function buildExportPayload(
  audits: ReadonlyArray<[TranslationDict, FileAudit]>,
  root: string,
): Record<string, TranslationDict> {
  const payload: Record<string, TranslationDict> = {};
  for (const [sourceData, audit] of audits) {
    const keys = audit.needsTranslation;
    if (keys.length === 0) {
      continue;
    }
    const rel = toPosixRelative(root, audit.targetPath);
    const missingMap: TranslationDict = {};
    for (const k of keys) {
      missingMap[k] = sourceData[k];
    }
    payload[rel] = missingMap;
  }
  return payload;
}

/**
 * Build a GitHub PR comment markdown report with a stable HTML marker.
 */
export function buildMarkdownReport(
  audits: readonly FileAudit[],
  root: string,
  unusedInCsharp?: readonly string[],
): string {
  const desynced = audits.filter((a) => !a.isAligned);
  const lines: string[] = [REPORT_MARKER];
  if (desynced.length === 0) {
    lines.push("### :white_check_mark: Translations Aligned");
    lines.push("");
    lines.push(
      "All mod translation files are aligned with the `English` source of truth.",
    );
  } else {
    lines.push("### :warning: Mod Translations Out of Sync");
    lines.push("");
    lines.push(
      "The following translation files are not aligned with `English`:",
    );
    lines.push("");
    lines.push(
      "| File | Missing | Extra (Prune) | Empty | Token Mismatch | Order |",
    );
    lines.push("| :--- | :---: | :---: | :---: | :---: | :---: |");
    for (const a of desynced) {
      const rel = toPosixRelative(root, a.targetPath);
      const orderStr = a.orderMismatch ? "drift" : "ok";
      lines.push(
        `| \`${rel}\` | ${a.missingKeys.length} | ${a.extraKeys.length} | ` +
          `${a.emptyKeys.length} | ${Object.keys(a.tokenMismatches).length} | ${orderStr} |`,
      );
    }

    const orphanedByFile = desynced
      .filter((a) => a.extraKeys.length > 0)
      .map((a): [string, string[]] => [
        toPosixRelative(root, a.targetPath),
        a.extraKeys,
      ]);
    if (orphanedByFile.length > 0) {
      lines.push(
        "",
        "<details>",
        "<summary>:warning: Orphaned translation keys (removed from English, will be pruned)</summary>",
        "",
      );
      for (const [rel, keys] of orphanedByFile) {
        lines.push(
          `- **\`${rel}\`**: ${keys.map((k) => `\`${k}\``).join(", ")}`,
        );
      }
      lines.push("", "</details>");
    }

    lines.push(
      "",
      "#### How to fix locally",
      "```powershell",
      "# Inspect all missing/extra keys:",
      ".\\mod.ps1 translations --verbose",
      "",
      "# Prune stale keys, align order, and translate missing keys via local Ollama:",
      ".\\mod.ps1 translations --fix",
      "",
      "# Or fix a single language:",
      ".\\mod.ps1 translations --only French --fix",
      "```",
      "*(On Linux/macOS, run `node scripts/translations/sync-translations.ts --fix`.)*",
    );
  }

  if (unusedInCsharp && unusedInCsharp.length > 0) {
    lines.push(
      "",
      "<details>",
      `<summary>:information_source: Warning: ${unusedInCsharp.length} English key(s) have no C# reference (non-blocking; may be Unity prefab/UI-only or orphaned)</summary>`,
      "",
      unusedInCsharp.map((k) => `\`${k}\``).join(", "),
      "",
      "</details>",
    );
  }

  return `${lines.join("\n")}\n`;
}

export function printAuditReport(
  audits: readonly FileAudit[],
  root: string,
  verbose = false,
): void {
  for (const audit of audits) {
    const rel = toPosixRelative(root, audit.targetPath);
    if (audit.isAligned) {
      const tag = colorize("[OK]  ", ANSI_GREEN);
      console.log(`${tag} ${rel}`);
      continue;
    }
    const parts: string[] = [];
    if (audit.missingKeys.length > 0) {
      parts.push(colorize(`missing=${audit.missingKeys.length}`, ANSI_YELLOW));
    }
    if (audit.extraKeys.length > 0) {
      parts.push(colorize(`extra=${audit.extraKeys.length}`, ANSI_RED));
    }
    if (audit.emptyKeys.length > 0) {
      parts.push(colorize(`empty=${audit.emptyKeys.length}`, ANSI_MAGENTA));
    }
    const tokenMismatchEntries = Object.entries(audit.tokenMismatches);
    if (tokenMismatchEntries.length > 0) {
      parts.push(
        colorize(`token_mismatch=${tokenMismatchEntries.length}`, ANSI_RED),
      );
    }
    if (audit.orderMismatch) {
      parts.push(colorize("order_drift", ANSI_CYAN));
    }
    const tag = colorize("[DIFF]", ANSI_YELLOW);
    console.log(`${tag} ${rel} (${parts.join(", ")})`);
    if (verbose) {
      for (const k of audit.missingKeys) {
        console.log(`  ${colorize("+ missing:", ANSI_YELLOW)} ${k}`);
      }
      for (const k of audit.extraKeys) {
        console.log(`  ${colorize("- extra:  ", ANSI_RED)} ${k}`);
      }
      for (const k of audit.emptyKeys) {
        console.log(`  ${colorize("~ empty:  ", ANSI_MAGENTA)} ${k}`);
      }
      for (const [k, [expected, actual]] of tokenMismatchEntries) {
        console.log(
          `  ${colorize("! tokens: ", ANSI_RED)} ${k} (expected=${JSON.stringify(expected)}, actual=${JSON.stringify(actual)})`,
        );
      }
    }
  }
}
