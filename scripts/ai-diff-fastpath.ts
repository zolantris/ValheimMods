/**
 * Deterministic pre-summarization fast paths, module grouping, diff compaction,
 * incremental per-file JSONL cache, and hierarchical module reduce bucketing
 * for large PR and commit diffs.
 */

import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import type { FileDiff, FileSummaryEntry } from "./ai-ollama-tier.ts";

export const FILE_SUMMARY_CACHE_VERSION = 1;
export const DEFAULT_FILE_CACHE_MAX_AGE_MS = 14 * 24 * 60 * 60 * 1000;

const DISABLED_CACHE_VALUES = new Set(["0", "false", "no", "none", "off"]);

export interface MechanicalDiffResult {
  fromPath?: string;
  isRename: boolean;
  mechanical: boolean;
  reason?: string;
  toPath?: string;
}

export interface TranslationDiffResult {
  addedKeys: string[];
  isEnglish: boolean;
  isTranslation: boolean;
  locale: string;
  removedKeys: string[];
}

export interface TestFileDiffResult {
  addedLines: number;
  addedTests: number;
  fixtureName: string;
  hasDeletedTestsOrAssertions: boolean;
  isTest: boolean;
  removedLines: number;
  removedTests: number;
}

export interface DocsOrManifestDiffResult {
  kind: "docs" | "manifest";
  matched: boolean;
  summary: string;
}

export interface FastPathStats {
  docsManifests: number;
  mechanicalMoves: number;
  tests: number;
  translations: number;
}

export interface FastPathClassificationResult {
  fastPathEntries: FileSummaryEntry[];
  fastPathGroupLines: string[];
  llmFiles: FileDiff[];
  stats: FastPathStats;
}

export interface ModuleReduceBucket {
  entries: FileSummaryEntry[];
  moduleKey: string;
  text: string;
}

export interface ModuleReducePlan {
  moduleBuckets: ModuleReduceBucket[];
  needsReduce: boolean;
  passthroughLines: string[];
}

interface CachedFileSummaryRecord {
  entry: FileSummaryEntry;
  hash: string;
  model?: string;
  ts: number;
  version: number;
}

function normalizePath(filePath: string): string {
  return String(filePath || "")
    .replace(/\\/g, "/")
    .trim()
    .replace(/^\.\//, "");
}

export function getModuleKeyForPath(filePath: string): string {
  const norm = normalizePath(filePath);
  if (!norm) return "root";

  const sharedScriptsMatch = norm.match(
    /^src\/ValheimRAFT\.Unity\/Assets\/ValheimVehicles\/SharedScripts\/([^/]+)\//i,
  );
  if (sharedScriptsMatch) {
    return `SharedScripts/${sharedScriptsMatch[1]}`;
  }
  if (/^src\/ValheimRAFT\.Unity\//i.test(norm)) {
    return "ValheimRAFT.Unity";
  }

  const parts = norm.split("/").filter(Boolean);
  if (parts.length <= 1) {
    return parts[0] || "root";
  }

  const top = parts[0].toLowerCase();
  if (top === "src" || top === "tests") {
    return `${parts[0]}/${parts[1]}`;
  }
  if (top === "scripts" || top === "docs") {
    return parts.length >= 3 ? `${parts[0]}/${parts[1]}` : parts[0];
  }
  return `${parts[0]}/${parts[1]}`;
}

function extractChangedDiffLines(diffText: string): {
  added: string[];
  isDeletedFile: boolean;
  removed: string[];
} {
  const added: string[] = [];
  const removed: string[] = [];
  let isDeletedFile = false;
  let inHunk = false;

  for (const rawLine of String(diffText || "")
    .replace(/\r\n/g, "\n")
    .split("\n")) {
    if (rawLine.startsWith("deleted file mode ")) {
      isDeletedFile = true;
      continue;
    }
    if (rawLine.startsWith("@@ ")) {
      inHunk = true;
      continue;
    }
    if (!inHunk) continue;
    if (rawLine.startsWith("+++") || rawLine.startsWith("---")) continue;
    if (rawLine.startsWith("+")) {
      added.push(rawLine.slice(1));
    } else if (rawLine.startsWith("-")) {
      removed.push(rawLine.slice(1));
    }
  }

  return { added, isDeletedFile, removed };
}

function cancelWhitespaceOnlyChanges(
  added: string[],
  removed: string[],
): { added: string[]; removed: string[] } {
  const removedCounts = new Map<string, number>();
  for (const line of removed) {
    const key = line.trim();
    if (!key) continue;
    removedCounts.set(key, (removedCounts.get(key) ?? 0) + 1);
  }

  const remainingAdded: string[] = [];
  const matchedCounts = new Map<string, number>();
  for (const line of added) {
    const key = line.trim();
    if (!key) continue;
    const avail = removedCounts.get(key) ?? 0;
    const used = matchedCounts.get(key) ?? 0;
    if (used < avail) {
      matchedCounts.set(key, used + 1);
    } else {
      remainingAdded.push(line);
    }
  }

  const remainingRemoved: string[] = [];
  const skippedRemoved = new Map<string, number>();
  for (const line of removed) {
    const key = line.trim();
    if (!key) continue;
    const toSkip = matchedCounts.get(key) ?? 0;
    const skipped = skippedRemoved.get(key) ?? 0;
    if (skipped < toSkip) {
      skippedRemoved.set(key, skipped + 1);
    } else {
      remainingRemoved.push(line);
    }
  }

  return { added: remainingAdded, removed: remainingRemoved };
}

function isMechanicalCSharpLine(trimmed: string): boolean {
  if (!trimmed) return true;
  if (trimmed === "{" || trimmed === "}") return true;
  if (trimmed.startsWith("//")) return true;
  if (/^#(?:region|endregion)\b/.test(trimmed)) return true;
  if (/^(?:global\s+)?using\s+[^;]+;\s*$/.test(trimmed)) return true;
  if (/^namespace\s+[A-Za-z_][A-Za-z0-9_.]*\s*[;{]?\s*$/.test(trimmed)) {
    return true;
  }
  if (/^\[assembly:\s*[^\]]+\]\s*$/.test(trimmed)) return true;
  return false;
}

function isMechanicalProjectLine(trimmed: string): boolean {
  if (!trimmed) return true;
  if (
    trimmed === "{" ||
    trimmed === "}" ||
    trimmed === "[" ||
    trimmed === "]"
  ) {
    return true;
  }
  if (trimmed.startsWith("<!--") && trimmed.endsWith("-->")) return true;
  if (
    /^<\/?(?:ProjectReference|Compile|Reference|HintPath|RootNamespace|AssemblyName|None|Content)\b/.test(
      trimmed,
    )
  ) {
    return true;
  }
  if (
    /^"(?:references|name|rootNamespace)"\s*:/i.test(trimmed) ||
    /^"[A-Za-z0-9._-]+",?$/.test(trimmed)
  ) {
    return true;
  }
  return false;
}

export function isMechanicalNamespaceOrImportOnlyDiff(
  filePath: string,
  diffText: string,
): MechanicalDiffResult {
  const normalized = String(diffText || "").replace(/\r\n/g, "\n");
  const fromMatch = normalized.match(/^rename from (.+)$/m);
  const toMatch = normalized.match(/^rename to (.+)$/m);
  const isRename = Boolean(fromMatch && toMatch);
  const fromPath = fromMatch ? fromMatch[1].trim() : undefined;
  const toPath = toMatch ? toMatch[1].trim() : undefined;

  const { added, removed, isDeletedFile } = extractChangedDiffLines(normalized);
  if (isDeletedFile) {
    return { fromPath, isRename, mechanical: false, toPath };
  }

  const ext = path.posix.extname(normalizePath(filePath)).toLowerCase();
  const isCs = ext === ".cs";
  const isProj =
    ext === ".csproj" ||
    ext === ".props" ||
    ext === ".asmdef" ||
    ext === ".asmref";
  if (!isCs && !isProj) {
    return { fromPath, isRename, mechanical: false, toPath };
  }

  const residual = cancelWhitespaceOnlyChanges(added, removed);
  const allResidual = [...residual.added, ...residual.removed];

  if (allResidual.length === 0) {
    if (added.length === 0 && removed.length === 0 && !isRename) {
      return { fromPath, isRename, mechanical: false, toPath };
    }
    return {
      fromPath,
      isRename,
      mechanical: true,
      reason: isRename ? "rename/whitespace only" : "whitespace only",
      toPath,
    };
  }

  const checker = isCs ? isMechanicalCSharpLine : isMechanicalProjectLine;
  for (const line of allResidual) {
    if (!checker(line.trim())) {
      return { fromPath, isRename, mechanical: false, toPath };
    }
  }

  return {
    fromPath,
    isRename,
    mechanical: true,
    reason: isCs ? "namespace/using only" : "project reference/namespace only",
    toPath,
  };
}

export function summarizeTranslationDiff(
  filePath: string,
  diffText: string,
): TranslationDiffResult {
  const norm = normalizePath(filePath);
  const match = norm.match(/(?:^|\/)Translations\/([^/]+)\/[^/]+\.json$/i);
  if (!match) {
    return {
      addedKeys: [],
      isEnglish: false,
      isTranslation: false,
      locale: "",
      removedKeys: [],
    };
  }

  const locale = match[1];
  const isEnglish = locale.toLowerCase() === "english";
  const { added, removed } = extractChangedDiffLines(diffText);
  const addedSet = new Set<string>();
  const removedSet = new Set<string>();

  for (const line of added) {
    const km = line.match(/^\s*"([^"]+)"\s*:/);
    if (km) addedSet.add(km[1]);
  }
  for (const line of removed) {
    const km = line.match(/^\s*"([^"]+)"\s*:/);
    if (km) removedSet.add(km[1]);
  }

  const addedKeys = Array.from(addedSet).filter((k) => !removedSet.has(k));
  const removedKeys = Array.from(removedSet).filter((k) => !addedSet.has(k));
  return {
    addedKeys,
    isEnglish,
    isTranslation: true,
    locale,
    removedKeys,
  };
}

function isTestFilePath(filePath: string): boolean {
  const norm = normalizePath(filePath);
  if (!norm) return false;
  if (
    /(^|\/)tests\//i.test(norm) ||
    /\.tests\//i.test(norm) ||
    /(^|\/)scripts\/tests\//i.test(norm) ||
    /(Tests?|Spec)\.(cs|ts|js|py)$/i.test(norm)
  ) {
    return true;
  }
  return false;
}

const TEST_MARKER_RE =
  /(?:\[(?:Test|TestCase|TestCaseSource|Theory|Fact)\b|\b(?:it|test)\s*\(|^\s*def\s+test_)/;
const ASSERT_MARKER_RE = /(?:\bAssert\.|\bassert\.|\bexpect\s*\()/;

export function summarizeTestFileDiff(
  filePath: string,
  diffText: string,
): TestFileDiffResult {
  const norm = normalizePath(filePath);
  const fixtureName = path.posix
    .basename(norm)
    .replace(/\.(cs|ts|js|py)$/i, "");
  if (!isTestFilePath(norm)) {
    return {
      addedLines: 0,
      addedTests: 0,
      fixtureName,
      hasDeletedTestsOrAssertions: false,
      isTest: false,
      removedLines: 0,
      removedTests: 0,
    };
  }

  const { added, removed, isDeletedFile } = extractChangedDiffLines(diffText);
  let addedTests = 0;
  let removedTests = 0;
  let addedAsserts = 0;
  let removedAsserts = 0;

  for (const line of added) {
    if (TEST_MARKER_RE.test(line)) addedTests += 1;
    if (ASSERT_MARKER_RE.test(line)) addedAsserts += 1;
  }
  for (const line of removed) {
    if (TEST_MARKER_RE.test(line)) removedTests += 1;
    if (ASSERT_MARKER_RE.test(line)) removedAsserts += 1;
  }

  const hasDeletedTestsOrAssertions =
    isDeletedFile || removedTests > addedTests || removedAsserts > addedAsserts;

  return {
    addedLines: added.length,
    addedTests,
    fixtureName,
    hasDeletedTestsOrAssertions,
    isTest: true,
    removedLines: removed.length,
    removedTests,
  };
}

export function summarizeDocsOrManifestDiff(
  filePath: string,
  diffText: string,
): DocsOrManifestDiffResult {
  const norm = normalizePath(filePath);
  const baseName = path.posix.basename(norm).toLowerCase();
  const isDoc =
    norm.toLowerCase().endsWith(".md") &&
    (/^docs\//i.test(norm) ||
      baseName === "readme.md" ||
      baseName === "changelog.md");
  const isManifest =
    baseName === "manifest.json" ||
    baseName === "hexium.json" ||
    baseName === "test-coverage.json";

  if (!isDoc && !isManifest) {
    return { kind: "docs", matched: false, summary: "" };
  }

  const { added, removed } = extractChangedDiffLines(diffText);

  if (isDoc) {
    const headings: string[] = [];
    for (const line of added) {
      const hm = line.match(/^#{1,3}\s+(.+?)\s*$/);
      if (hm) {
        const heading = hm[1].trim();
        if (heading && !headings.includes(heading)) {
          headings.push(heading);
          if (headings.length >= 5) break;
        }
      }
    }
    const summary =
      headings.length > 0
        ? `Updated docs (+${added.length}/-${removed.length} lines; sections: ${headings.join(", ")})`
        : `Updated documentation (+${added.length}/-${removed.length} lines)`;
    return { kind: "docs", matched: true, summary };
  }

  const keys = new Set<string>();
  let versionChange = "";
  const removedVersion = removed
    .map((l) => l.match(/^\s*"version(?:_number)?"\s*:\s*"([^"]+)"/i)?.[1])
    .find(Boolean);
  const addedVersion = added
    .map((l) => l.match(/^\s*"version(?:_number)?"\s*:\s*"([^"]+)"/i)?.[1])
    .find(Boolean);
  if (addedVersion && addedVersion !== removedVersion) {
    versionChange = removedVersion
      ? `version ${removedVersion} -> ${addedVersion}`
      : `version ${addedVersion}`;
  }
  for (const line of [...added, ...removed]) {
    const km = line.match(/^ {0,2}"([^"]+)"\s*:/);
    if (km) {
      keys.add(km[1]);
      if (keys.size >= 6) break;
    }
  }
  const details: string[] = [];
  if (versionChange) details.push(versionChange);
  if (keys.size > 0) details.push(`keys: ${Array.from(keys).join(", ")}`);
  const summary =
    details.length > 0
      ? `Updated ${baseName} (${details.join("; ")})`
      : `Updated ${baseName} (+${added.length}/-${removed.length} lines)`;
  return { kind: "manifest", matched: true, summary };
}

export function classifyMechanicalAndFastPathDiffs(
  fileDiffs: FileDiff[],
  options: {
    docsManifestFastPathMinFiles?: number;
    enableFastPath?: boolean;
    testFastPathMinFiles?: number;
  } = {},
): FastPathClassificationResult {
  const {
    enableFastPath = true,
    testFastPathMinFiles = 15,
    docsManifestFastPathMinFiles = 30,
  } = options;

  if (!enableFastPath || fileDiffs.length === 0) {
    return {
      fastPathEntries: [],
      fastPathGroupLines: [],
      llmFiles: [...fileDiffs],
      stats: {
        docsManifests: 0,
        mechanicalMoves: 0,
        tests: 0,
        translations: 0,
      },
    };
  }

  const fastPathEntries: FileSummaryEntry[] = [];
  const fastPathGroupLines: string[] = [];
  const remainingAfterMechAndTrans: FileDiff[] = [];

  const mechGroups = new Map<
    string,
    { count: number; fromDir: string; reason: string; toDir: string }
  >();
  let mechanicalMoves = 0;
  let translations = 0;
  let nonEnTransFiles = 0;
  const nonEnLocales = new Set<string>();
  let nonEnAddedKeys = 0;
  let nonEnRemovedKeys = 0;

  for (const fd of fileDiffs) {
    const mech = isMechanicalNamespaceOrImportOnlyDiff(fd.Path, fd.Diff);
    if (mech.mechanical) {
      mechanicalMoves += 1;
      const fromDir = mech.fromPath
        ? path.posix.dirname(normalizePath(mech.fromPath))
        : path.posix.dirname(normalizePath(fd.Path));
      const toDir = mech.toPath
        ? path.posix.dirname(normalizePath(mech.toPath))
        : path.posix.dirname(normalizePath(fd.Path));
      const reason = mech.reason || "namespace/using only";
      const key = `${fromDir} -> ${toDir}|${reason}`;
      const existing = mechGroups.get(key);
      if (existing) {
        existing.count += 1;
      } else {
        mechGroups.set(key, { count: 1, fromDir, reason, toDir });
      }
      const summary = mech.isRename
        ? `Moved from ${mech.fromPath} (${reason})`
        : `Mechanical edit (${reason})`;
      fastPathEntries.push({
        ChangeType: "refactor",
        Line: `- \`${fd.Path}\` [refactor]: ${summary}`,
        Path: fd.Path,
        RiskArea: "",
        RiskLevel: "None",
        RiskText: "",
        Summary: summary,
        UserImpact: "",
      });
      continue;
    }

    const trans = summarizeTranslationDiff(fd.Path, fd.Diff);
    if (trans.isTranslation) {
      translations += 1;
      if (trans.isEnglish) {
        const sample =
          trans.addedKeys.length > 0
            ? `; added: ${trans.addedKeys.slice(0, 4).join(", ")}${trans.addedKeys.length > 4 ? ", ..." : ""}`
            : "";
        const summary = `English translations (+${trans.addedKeys.length}/-${trans.removedKeys.length} keys${sample})`;
        const line = `- \`${fd.Path}\` [chore]: ${summary}`;
        fastPathGroupLines.push(line);
        fastPathEntries.push({
          ChangeType: "chore",
          Line: line,
          Path: fd.Path,
          RiskArea: "",
          RiskLevel: "None",
          RiskText: "",
          Summary: summary,
          UserImpact: "",
        });
      } else {
        nonEnTransFiles += 1;
        nonEnLocales.add(trans.locale);
        nonEnAddedKeys += trans.addedKeys.length;
        nonEnRemovedKeys += trans.removedKeys.length;
        const summary = `Synced ${trans.locale} translation (+${trans.addedKeys.length}/-${trans.removedKeys.length} keys)`;
        fastPathEntries.push({
          ChangeType: "chore",
          Line: `- \`${fd.Path}\` [chore]: ${summary}`,
          Path: fd.Path,
          RiskArea: "",
          RiskLevel: "None",
          RiskText: "",
          Summary: summary,
          UserImpact: "",
        });
      }
      continue;
    }

    remainingAfterMechAndTrans.push(fd);
  }

  for (const g of mechGroups.values()) {
    if (g.fromDir === g.toDir) {
      fastPathGroupLines.push(
        `- [refactor] Mechanical update (${g.reason}) in ${g.count} file(s) under ${g.toDir}`,
      );
    } else {
      fastPathGroupLines.push(
        `- [refactor] Moved & updated (${g.reason}) ${g.count} file(s): ${g.fromDir} -> ${g.toDir}`,
      );
    }
  }

  if (nonEnTransFiles > 0) {
    fastPathGroupLines.push(
      `- [chore] Translations synced across ${nonEnLocales.size} non-English locale(s) (${nonEnTransFiles} files, +${nonEnAddedKeys}/-${nonEnRemovedKeys} keys)`,
    );
  }

  const testCandidates = remainingAfterMechAndTrans.filter((fd) =>
    isTestFilePath(fd.Path),
  );
  const collapseTests = testCandidates.length >= testFastPathMinFiles;
  const collapseDocsAndManifests =
    fileDiffs.length >= docsManifestFastPathMinFiles;

  const llmFiles: FileDiff[] = [];
  const testGroups = new Map<
    string,
    {
      addedLines: number;
      addedTests: number;
      count: number;
      removedLines: number;
    }
  >();
  let tests = 0;
  let docsManifests = 0;

  for (const fd of remainingAfterMechAndTrans) {
    if (collapseTests) {
      const testRes = summarizeTestFileDiff(fd.Path, fd.Diff);
      if (testRes.isTest && !testRes.hasDeletedTestsOrAssertions) {
        tests += 1;
        const modKey = getModuleKeyForPath(fd.Path);
        const existing = testGroups.get(modKey);
        if (existing) {
          existing.count += 1;
          existing.addedTests += testRes.addedTests;
          existing.addedLines += testRes.addedLines;
          existing.removedLines += testRes.removedLines;
        } else {
          testGroups.set(modKey, {
            addedLines: testRes.addedLines,
            addedTests: testRes.addedTests,
            count: 1,
            removedLines: testRes.removedLines,
          });
        }
        const summary = `Updated ${testRes.fixtureName} (+${testRes.addedTests} tests, +${testRes.addedLines}/-${testRes.removedLines} lines)`;
        fastPathEntries.push({
          ChangeType: "test",
          Line: `- \`${fd.Path}\` [test]: ${summary}`,
          Path: fd.Path,
          RiskArea: "",
          RiskLevel: "None",
          RiskText: "",
          Summary: summary,
          UserImpact: "",
        });
        continue;
      }
    }

    if (collapseDocsAndManifests) {
      const dm = summarizeDocsOrManifestDiff(fd.Path, fd.Diff);
      if (dm.matched) {
        docsManifests += 1;
        const changeType = dm.kind === "docs" ? "docs" : "config";
        const line = `- \`${fd.Path}\` [${changeType}]: ${dm.summary}`;
        fastPathGroupLines.push(line);
        fastPathEntries.push({
          ChangeType: changeType,
          Line: line,
          Path: fd.Path,
          RiskArea: "",
          RiskLevel: "None",
          RiskText: "",
          Summary: dm.summary,
          UserImpact: "",
        });
        continue;
      }
    }

    llmFiles.push(fd);
  }

  for (const [modKey, g] of testGroups.entries()) {
    fastPathGroupLines.push(
      `- [test] ${modKey}: ${g.count} file(s), +${g.addedTests} test(s) (+${g.addedLines}/-${g.removedLines} lines)`,
    );
  }

  return {
    fastPathEntries,
    fastPathGroupLines,
    llmFiles,
    stats: {
      docsManifests,
      mechanicalMoves,
      tests,
      translations,
    },
  };
}

function trimHunkContext(hunkText: string, contextLines = 1): string {
  const lines = hunkText.split("\n");
  if (lines.length <= 4) return hunkText;
  const header = lines[0];
  const body = lines.slice(1);
  const keep = new Array<boolean>(body.length).fill(false);

  for (let i = 0; i < body.length; i += 1) {
    const line = body[i];
    if (line.startsWith("+") || line.startsWith("-") || line.startsWith("\\")) {
      const start = Math.max(0, i - contextLines);
      const end = Math.min(body.length - 1, i + contextLines);
      for (let j = start; j <= end; j += 1) {
        keep[j] = true;
      }
    }
  }

  const out: string[] = [header];
  let skipped = false;
  for (let i = 0; i < body.length; i += 1) {
    if (keep[i]) {
      out.push(body[i]);
      skipped = false;
    } else if (!skipped) {
      out.push(" ...");
      skipped = true;
    }
  }
  return out.join("\n");
}

export function compactLargeFileDiff(
  diffText: string,
  maxChars: number,
): { patch: string; truncated: boolean } {
  const normalized = String(diffText || "").replace(/\r\n/g, "\n");
  const limit = Math.max(256, maxChars);
  if (normalized.length <= limit) {
    return { patch: normalized, truncated: false };
  }

  const parts = normalized.split(/(?=^@@ )/m);
  const header = parts[0] || "";
  const hunks = parts.slice(1);
  if (hunks.length === 0) {
    return {
      patch: `${normalized.slice(0, limit)}\n... [file diff truncated at ${limit} chars]`,
      truncated: true,
    };
  }

  const trimmedHunks = hunks.map((h) => trimHunkContext(h, 1));
  const contextTrimmed = `${header}${trimmedHunks.join("")}`;
  if (contextTrimmed.length <= limit) {
    return { patch: contextTrimmed, truncated: false };
  }

  const reserve = Math.min(header.length, Math.floor(limit * 0.2));
  const clippedHeader =
    header.length > reserve ? `${header.slice(0, reserve)}\n` : header;
  const remaining = Math.max(128, limit - clippedHeader.length - 64);
  const perHunkBudget = Math.max(
    120,
    Math.floor(remaining / trimmedHunks.length),
  );

  const outHunks: string[] = [];
  for (const hunk of trimmedHunks) {
    if (hunk.length <= perHunkBudget) {
      outHunks.push(hunk);
      continue;
    }
    const nl = hunk.indexOf("\n");
    const hunkHeader = nl >= 0 ? hunk.slice(0, nl + 1) : hunk;
    const bodyBudget = Math.max(40, perHunkBudget - hunkHeader.length - 20);
    const body = nl >= 0 ? hunk.slice(nl + 1) : "";
    outHunks.push(
      `${hunkHeader}${body.slice(0, bodyBudget)}\n... [hunk truncated]\n`,
    );
  }

  return {
    patch: `${clippedHeader}${outHunks.join("")}\n... [file diff compacted from ${normalized.length} chars]`,
    truncated: true,
  };
}

export function compactDiffStat(
  diffStat: string,
  options: { maxChars?: number; maxFileLines?: number } = {},
): string {
  const { maxFileLines = 50, maxChars = 6000 } = options;
  const normalized = String(diffStat || "")
    .replace(/\r\n/g, "\n")
    .trim();
  if (!normalized) return "";

  const lines = normalized.split("\n");
  if (normalized.length <= maxChars && lines.length <= maxFileLines + 5) {
    return normalized;
  }

  const footerMatch =
    /\d+\s+files?\s+changed|\d+\s+insertions?\(\+\)|\d+\s+deletions?\(-\)/i;
  const footer =
    lines.length > 0 && footerMatch.test(lines[lines.length - 1])
      ? lines[lines.length - 1].trim()
      : "";
  const fileLines = footer ? lines.slice(0, -1) : lines;

  interface ParsedStat {
    churn: number;
    isLowSignal: boolean;
    moduleKey: string;
    raw: string;
  }

  const parsed: ParsedStat[] = [];
  const moduleStats = new Map<string, { churn: number; files: number }>();

  for (const line of fileLines) {
    const trimmed = line.trim();
    if (!trimmed) continue;
    const m = trimmed.match(/^(.+?)\s+\|\s+(\d+|Bin\b)/);
    if (!m) continue;
    const rawPath = m[1].trim();
    const churn = m[2].toLowerCase() === "bin" ? 0 : Number.parseInt(m[2], 10);
    // For rename syntax like "src/{Old => New}/Foo.cs", normalize toward the new side for grouping.
    const cleanPath = rawPath
      .replace(/\{([^{}]+?)\s*=>\s*([^{}]*?)\}/g, "$2")
      .replace(/\/+/g, "/");
    const moduleKey = getModuleKeyForPath(cleanPath);
    const prev = moduleStats.get(moduleKey);
    if (prev) {
      prev.files += 1;
      prev.churn += churn;
    } else {
      moduleStats.set(moduleKey, { churn, files: 1 });
    }
    const isLowSignal =
      isTestFilePath(cleanPath) ||
      /(?:^|\/)Translations\//i.test(cleanPath) ||
      /\.meta$/i.test(cleanPath);
    parsed.push({ churn, isLowSignal, moduleKey, raw: trimmed });
  }

  if (parsed.length === 0) {
    return `${normalized.slice(0, maxChars)}\n... [diff stat truncated at ${maxChars} chars]`;
  }

  const topModules = Array.from(moduleStats.entries())
    .sort((a, b) => b[1].churn - a[1].churn || b[1].files - a[1].files)
    .slice(0, 20);

  const highSignalFiles = [...parsed]
    .sort(
      (a, b) =>
        Number(a.isLowSignal) - Number(b.isLowSignal) || b.churn - a.churn,
    )
    .slice(0, maxFileLines);

  const out: string[] = [
    `By module/directory (top ${topModules.length} of ${moduleStats.size}):`,
    ...topModules.map(
      ([mod, s]) => `- ${mod}: ${s.files} file(s), ${s.churn} changed line(s)`,
    ),
    "",
    `Top ${highSignalFiles.length} highest-churn files:`,
    ...highSignalFiles.map((f) => f.raw),
  ];

  const omitted = parsed.length - highSignalFiles.length;
  if (omitted > 0) {
    out.push(`... and ${omitted} more file(s) omitted from diff stat`);
  }
  if (footer) {
    out.push(footer);
  }

  const result = out.join("\n");
  if (result.length > maxChars) {
    const suffix = footer ? `\n${footer}` : "";
    return `${result.slice(0, Math.max(128, maxChars - suffix.length - 32))}\n... [compacted]${suffix}`;
  }
  return result;
}

export function groupFileDiffsByModule<T extends { Path: string }>(
  items: T[],
): Map<string, T[]> {
  const groups = new Map<string, T[]>();
  for (const item of items) {
    const key = getModuleKeyForPath(item.Path);
    const list = groups.get(key);
    if (list) {
      list.push(item);
    } else {
      groups.set(key, [item]);
    }
  }
  return groups;
}

export function computeFilePatchHash(
  filePath: string,
  patch: string,
  qualityBucket: "small" | "standard" = "standard",
): string {
  const hash = crypto
    .createHash("sha256")
    .update(`${FILE_SUMMARY_CACHE_VERSION}\0`)
    .update(normalizePath(filePath))
    .update("\0")
    .update(patch);
  if (qualityBucket === "small") {
    hash.update("\0small");
  }
  return hash.digest("hex");
}

export function resolveFileSummaryCachePath(
  env: NodeJS.ProcessEnv = process.env,
): string {
  const explicit = env.AI_FILE_SUMMARY_CACHE?.trim();
  if (explicit) {
    if (DISABLED_CACHE_VALUES.has(explicit.toLowerCase())) return "";
    return path.resolve(explicit);
  }
  const disabled = env.AI_NO_FILE_CACHE?.trim().toLowerCase();
  if (disabled === "1" || disabled === "true") return "";
  if (env.VITEST || process.env.VITEST || env.NODE_ENV === "test") {
    return "";
  }
  const scriptDir = path.dirname(fileURLToPath(import.meta.url));
  return path.resolve(scriptDir, "..", ".pr-risks", "file-summary-cache.jsonl");
}

export function loadFileSummaryCache(
  cachePath: string,
  options: { maxAgeMs?: number; nowMs?: number } = {},
): Map<string, FileSummaryEntry> {
  const { maxAgeMs = DEFAULT_FILE_CACHE_MAX_AGE_MS, nowMs = Date.now() } =
    options;
  const map = new Map<string, FileSummaryEntry>();
  if (!cachePath || !fs.existsSync(cachePath)) return map;

  try {
    const cutoffMs = nowMs - Math.max(0, maxAgeMs);
    const lines = fs.readFileSync(cachePath, "utf8").split(/\r?\n/);
    for (const line of lines) {
      const trimmed = line.trim();
      if (!trimmed) continue;
      try {
        const rec = JSON.parse(trimmed) as Partial<CachedFileSummaryRecord>;
        if (
          rec.version !== FILE_SUMMARY_CACHE_VERSION ||
          typeof rec.hash !== "string" ||
          !rec.hash ||
          !rec.entry ||
          typeof rec.entry.Line !== "string"
        ) {
          continue;
        }
        if (typeof rec.ts === "number" && rec.ts < cutoffMs) {
          continue;
        }
        map.set(rec.hash, rec.entry);
      } catch {
        // Ignore malformed/partial JSONL lines from interrupted runs
      }
    }
  } catch {
    return map;
  }

  return map;
}

export function appendFileSummaryCacheEntry(
  cachePath: string,
  patchHash: string,
  entry: FileSummaryEntry,
  meta: { model?: string; nowMs?: number } = {},
): void {
  if (!cachePath || !patchHash) return;
  try {
    const dir = path.dirname(cachePath);
    if (dir && !fs.existsSync(dir)) {
      fs.mkdirSync(dir, { recursive: true });
    }
    const rec: CachedFileSummaryRecord = {
      entry,
      hash: patchHash,
      model: meta.model,
      ts: meta.nowMs ?? Date.now(),
      version: FILE_SUMMARY_CACHE_VERSION,
    };
    fs.appendFileSync(cachePath, `${JSON.stringify(rec)}\n`, "utf8");
  } catch {
    // Never fail summarization if cache write fails
  }
}

export interface ModuleReduceChunk {
  chunkIndex: number;
  entries: FileSummaryEntry[];
  fileCount: number;
  moduleKeys: string[];
  text: string;
}

export interface ModuleReduceChunkPlan {
  chunks: ModuleReduceChunk[];
  needsReduce: boolean;
  passthroughLines: string[];
}

export function packModuleReduceChunks(
  entries: FileSummaryEntry[],
  options: { maxChunkChars?: number; maxFinalChars?: number } = {},
): ModuleReduceChunkPlan {
  const { maxChunkChars = 12000, maxFinalChars = 18000 } = options;
  const effectiveChunkBudget = Math.max(512, maxChunkChars);
  const fullText = entries.map((e) => e.Line).join("\n");
  if (fullText.length <= maxFinalChars) {
    return {
      chunks: [],
      needsReduce: false,
      passthroughLines: entries.map((e) => e.Line),
    };
  }

  const byModule = groupFileDiffsByModule(entries);
  const moduleBlocks: Array<{
    entries: FileSummaryEntry[];
    moduleKey: string;
    text: string;
  }> = [];

  for (const [moduleKey, modEntries] of byModule.entries()) {
    const header = `### Module: ${moduleKey} (${modEntries.length} file${modEntries.length === 1 ? "" : "s"})\n`;
    const body = modEntries.map((e) => e.Line).join("\n");
    const maxBody = Math.max(256, effectiveChunkBudget - header.length - 48);
    const cappedBody =
      body.length > maxBody
        ? `${body.slice(0, maxBody)}\n... [module entries truncated]`
        : body;
    moduleBlocks.push({
      entries: modEntries,
      moduleKey,
      text: `${header}${cappedBody}`,
    });
  }

  const chunks: ModuleReduceChunk[] = [];
  let currentEntries: FileSummaryEntry[] = [];
  let currentKeys: string[] = [];
  let currentParts: string[] = [];
  let currentChars = 0;

  const flush = () => {
    if (currentParts.length === 0) return;
    chunks.push({
      chunkIndex: chunks.length,
      entries: currentEntries,
      fileCount: currentEntries.length,
      moduleKeys: currentKeys,
      text: currentParts.join("\n\n"),
    });
    currentEntries = [];
    currentKeys = [];
    currentParts = [];
    currentChars = 0;
  };

  for (const block of moduleBlocks) {
    const sep = currentParts.length > 0 ? 2 : 0;
    if (
      currentParts.length > 0 &&
      currentChars + sep + block.text.length > effectiveChunkBudget
    ) {
      flush();
    }
    currentEntries.push(...block.entries);
    currentKeys.push(block.moduleKey);
    currentParts.push(block.text);
    currentChars += sep + block.text.length;
  }
  flush();

  return {
    chunks,
    needsReduce: chunks.length > 0,
    passthroughLines: [],
  };
}

export function buildModuleReduceBuckets(
  entries: FileSummaryEntry[],
  maxFinalChars = 18000,
): ModuleReducePlan {
  const fullText = entries.map((e) => e.Line).join("\n");
  if (fullText.length <= maxFinalChars) {
    return {
      moduleBuckets: [],
      needsReduce: false,
      passthroughLines: entries.map((e) => e.Line),
    };
  }

  const byModule = groupFileDiffsByModule(entries);
  const moduleBuckets: ModuleReduceBucket[] = [];
  const passthroughLines: string[] = [];

  for (const [moduleKey, modEntries] of byModule.entries()) {
    const text = modEntries.map((e) => e.Line).join("\n");
    if (modEntries.length >= 4 || text.length > 1200) {
      moduleBuckets.push({ entries: modEntries, moduleKey, text });
    } else {
      for (const e of modEntries) {
        passthroughLines.push(e.Line);
      }
    }
  }

  return {
    moduleBuckets,
    needsReduce: moduleBuckets.length > 0,
    passthroughLines,
  };
}
