/**
 * Persisted `--verify` feedback (per translation file) consumed by `--fix-verify`.
 */

import fs from "node:fs";
import { saveJsonFile, type TranslationDict } from "./audit.ts";

export const DEFAULT_VERIFY_FILE = ".tmp-translation-verify.json";

export interface VerifyEntry {
  source: string;
  translation: string;
  reason: string;
  suggestion: string;
}

export interface VerifyIssue {
  reason: string;
  suggestion: string;
}

/** rel/path/to/lang.json -> key -> VerifyEntry */
export type VerifyReport = Record<string, Record<string, VerifyEntry>>;

/**
 * Load a verify report; a missing file is an empty report, malformed content throws Error.
 */
export function loadVerifyReport(filePath: string): VerifyReport {
  if (!fs.existsSync(filePath)) {
    return {};
  }
  let raw: unknown;
  try {
    const text = fs.readFileSync(filePath, "utf8").replace(/^\uFEFF/, "");
    raw = JSON.parse(text);
  } catch (err) {
    const msg = err instanceof Error ? err.message : String(err);
    throw new Error(`Invalid verify report ${filePath}: ${msg}`);
  }
  if (raw === null || typeof raw !== "object" || Array.isArray(raw)) {
    throw new Error(
      `Invalid verify report ${filePath}: expected a JSON object`,
    );
  }
  const report: VerifyReport = {};
  for (const [rel, entries] of Object.entries(raw as Record<string, unknown>)) {
    if (
      entries === null ||
      typeof entries !== "object" ||
      Array.isArray(entries)
    ) {
      continue;
    }
    const clean: Record<string, VerifyEntry> = {};
    for (const [k, v] of Object.entries(entries as Record<string, unknown>)) {
      if (v !== null && typeof v === "object" && !Array.isArray(v)) {
        const obj = v as Record<string, unknown>;
        clean[k] = {
          reason: typeof obj.reason === "string" ? obj.reason : "",
          source: typeof obj.source === "string" ? obj.source : "",
          suggestion: typeof obj.suggestion === "string" ? obj.suggestion : "",
          translation:
            typeof obj.translation === "string" ? obj.translation : "",
        };
      }
    }
    if (Object.keys(clean).length > 0) {
      report[rel] = clean;
    }
  }
  return report;
}

export function buildFileEntries(
  sourceData: TranslationDict,
  targetData: TranslationDict,
  issues: Record<string, VerifyIssue>,
): Record<string, VerifyEntry> {
  const result: Record<string, VerifyEntry> = {};
  for (const [k, info] of Object.entries(issues)) {
    result[k] = {
      reason: info.reason ?? "",
      source: sourceData[k] ?? "",
      suggestion: info.suggestion ?? "",
      translation: targetData[k] ?? "",
    };
  }
  return result;
}

/**
 * Write the report, or delete the file when nothing is left to fix.
 */
export function saveVerifyReport(filePath: string, report: VerifyReport): void {
  const pruned: VerifyReport = {};
  for (const [rel, entries] of Object.entries(report)) {
    if (Object.keys(entries).length > 0) {
      pruned[rel] = entries;
    }
  }
  if (Object.keys(pruned).length > 0) {
    saveJsonFile(filePath, pruned);
  } else if (fs.existsSync(filePath)) {
    fs.unlinkSync(filePath);
  }
}

export function removeKeys(
  report: VerifyReport,
  rel: string,
  keys: Iterable<string>,
): void {
  const entries = report[rel];
  if (!entries) {
    return;
  }
  for (const k of keys) {
    delete entries[k];
  }
  if (Object.keys(entries).length === 0) {
    delete report[rel];
  }
}
