#!/usr/bin/env node

/**
 * Centralized C# NUnit test runner & Cobertura line-coverage gate.
 * Pure Node.js (zero external dependencies, ESM).
 *
 * Can be invoked directly via `node scripts/test-mods.mjs [options]`
 * or through `scripts/test-mods.ps1` / `.\mod.ps1 test`.
 */

import { spawnSync } from "node:child_process";
import crypto from "node:crypto";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";

import { validateRegistryFile } from "./validate-packages.mjs";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);

// --- ANSI Colors ---
const ANSI = {
  cyan: "\x1b[36m",
  darkCyan: "\x1b[36m",
  darkGray: "\x1b[90m",
  darkYellow: "\x1b[33m",
  green: "\x1b[32m",
  red: "\x1b[31m",
  reset: "\x1b[0m",
  yellow: "\x1b[33m",
};

function colorize(text, color) {
  if (!color || !ANSI[color]) return text;
  return `${ANSI[color]}${text}${ANSI.reset}`;
}

function writeLine(text = "", color = null) {
  process.stdout.write(`${colorize(text, color)}\n`);
}

// --- Path & Glob Helpers ---

export function getRepoRoot(anchorDir = __dirname) {
  let dir = path.resolve(anchorDir);
  while (true) {
    if (
      fs.existsSync(path.join(dir, "ValheimMods.sln")) ||
      fs.existsSync(path.join(dir, ".git"))
    ) {
      return dir;
    }
    const parent = path.dirname(dir);
    if (parent === dir) return path.resolve(anchorDir, "..");
    dir = parent;
  }
}

export function convertToRepoRelativePath(filePath, repoRoot) {
  const normRoot = repoRoot.replace(/\\/g, "/").replace(/\/+$/, "");
  const normPath = filePath.replace(/\\/g, "/");

  if (normPath.toLowerCase().startsWith(`${normRoot.toLowerCase()}/`)) {
    return normPath.slice(normRoot.length + 1);
  }
  if (normPath.startsWith("./")) {
    return normPath.slice(2);
  }
  return normPath.replace(/^\/+/, "");
}

function escapeRegex(ch) {
  return ch.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}

export function convertGlobToRegex(pattern) {
  const norm = pattern.replace(/\\/g, "/");
  let out = "^";
  let i = 0;
  while (i < norm.length) {
    const ch = norm[i];
    if (ch === "*") {
      if (i + 1 < norm.length && norm[i + 1] === "*") {
        if (i + 2 < norm.length && norm[i + 2] === "/") {
          out += "(?:.*/)?";
          i += 3;
        } else {
          out += ".*";
          i += 2;
        }
      } else {
        out += "[^/]*";
        i += 1;
      }
    } else if (ch === "?") {
      out += "[^/]";
      i += 1;
    } else {
      out += escapeRegex(ch);
      i += 1;
    }
  }
  out += "$";
  return out;
}

export function testGlobMatch(filePath, pattern) {
  const normPath = filePath.replace(/\\/g, "/").replace(/^\/+/, "");
  const regex = new RegExp(convertGlobToRegex(pattern), "i");
  return regex.test(normPath);
}

export function testPathMatchesCoveragePolicy(
  relativePath,
  includePatterns = [],
  excludePatterns = [],
) {
  if (!relativePath?.trim()) return false;
  if (!relativePath.toLowerCase().endsWith(".cs")) return false;

  let included = false;
  for (const inc of includePatterns) {
    if (inc?.trim() && testGlobMatch(relativePath, inc)) {
      included = true;
      break;
    }
  }
  if (!included) return false;

  for (const exc of excludePatterns) {
    if (exc?.trim() && testGlobMatch(relativePath, exc)) {
      return false;
    }
  }
  return true;
}

export function formatLineRanges(lineNumbers) {
  if (!lineNumbers || lineNumbers.length === 0) return "";
  const sorted = [...new Set(lineNumbers)].sort((a, b) => a - b);
  const ranges = [];
  let start = sorted[0];
  let prev = sorted[0];

  for (let i = 1; i < sorted.length; i++) {
    const curr = sorted[i];
    if (curr === prev + 1) {
      prev = curr;
    } else {
      ranges.push(start === prev ? `${start}` : `${start}-${prev}`);
      start = curr;
      prev = curr;
    }
  }
  ranges.push(start === prev ? `${start}` : `${start}-${prev}`);
  return ranges.join(", ");
}

export function formatCoverageBar(percent, width = 10) {
  const clamped = Math.max(0, Math.min(100, percent));
  const filled = Math.round((clamped / 100) * width);
  return `[${"#".repeat(filled)}${".".repeat(width - filled)}]`;
}

export function formatTruncatedRanges(ranges, maxRanges = 10) {
  if (!ranges?.trim()) return "";
  const parts = ranges
    .split(",")
    .map((p) => p.trim())
    .filter(Boolean);
  if (maxRanges <= 0 || parts.length <= maxRanges) {
    return parts.join(", ");
  }
  const shown = parts.slice(0, maxRanges).join(", ");
  const remaining = parts.length - maxRanges;
  return `${shown}, ... (+${remaining} more ranges)`;
}

export function getModuleGroupName(relativePath) {
  const p = relativePath.replace(/\\/g, "/");
  if (
    /^src\/ValheimRAFT\.Unity\/Assets\/ValheimVehicles\/SharedScripts\//i.test(
      p,
    )
  ) {
    return "ValheimVehicles.SharedScripts";
  }
  const m = p.match(/^src\/([^/]+)\//i);
  if (m) return m[1];
  return "Other";
}

// --- Cobertura XML Parsing ---

function decodeXmlEntities(str) {
  return str
    .replace(/&amp;/g, "&")
    .replace(/&lt;/g, "<")
    .replace(/&gt;/g, ">")
    .replace(/&quot;/g, '"')
    .replace(/&apos;/g, "'");
}

function getXmlAttr(attrText, name) {
  const re = new RegExp(`\\b${name}\\s*=\\s*(?:"([^"]*)"|'([^']*)')`, "i");
  const m = attrText.match(re);
  if (!m) return "";
  return decodeXmlEntities(m[1] ?? m[2] ?? "");
}

export function parseCoberturaCoverage(xmlPaths, repoRoot) {
  // Case-insensitive map: lowerRel -> { relPath, lineMap: Map<number, number> }
  const fileLineHits = new Map();

  for (const xmlPath of xmlPaths) {
    if (!fs.existsSync(xmlPath) || !fs.statSync(xmlPath).isFile()) continue;
    const content = fs.readFileSync(xmlPath, "utf8");

    const sourceRoots = [];
    const sourceRegex = /<source>([\s\S]*?)<\/source>/gi;
    for (const srcMatch of content.matchAll(sourceRegex)) {
      const val = decodeXmlEntities(srcMatch[1]).trim();
      if (val) sourceRoots.push(val);
    }

    const classRegex = /<class\b([^>]*)>([\s\S]*?)<\/class>/gi;
    for (const clsMatch of content.matchAll(classRegex)) {
      const attrs = clsMatch[1];
      const body = clsMatch[2];
      const filename = getXmlAttr(attrs, "filename");
      if (!filename?.trim()) continue;

      let fullPath = filename;
      if (!path.isAbsolute(fullPath)) {
        for (const sr of sourceRoots) {
          const candidate = path.join(sr, filename);
          if (fs.existsSync(candidate) && fs.statSync(candidate).isFile()) {
            fullPath = candidate;
            break;
          }
        }
        if (!path.isAbsolute(fullPath) && sourceRoots.length > 0) {
          fullPath = path.join(sourceRoots[0], filename);
        }
      }

      const relPath = convertToRepoRelativePath(fullPath, repoRoot);
      const key = relPath.toLowerCase();
      if (!fileLineHits.has(key)) {
        fileLineHits.set(key, { lineMap: new Map(), relPath });
      }
      const { lineMap } = fileLineHits.get(key);

      const lineRegex = /<line\b([^>]*)\/?>/gi;
      for (const lineMatch of body.matchAll(lineRegex)) {
        const lineAttrs = lineMatch[1];
        const num = Number.parseInt(getXmlAttr(lineAttrs, "number"), 10);
        if (Number.isNaN(num)) continue;
        const parsedHits = Number.parseInt(getXmlAttr(lineAttrs, "hits"), 10);
        const hits = Number.isNaN(parsedHits) ? 0 : parsedHits;

        const prev = lineMap.get(num);
        if (prev === undefined || hits > prev) {
          lineMap.set(num, hits);
        }
      }
    }
  }

  // Map keyed by lowercased relPath for case-insensitive lookups, plus original File property
  const files = new Map();
  let totalLines = 0;
  let totalCovered = 0;

  for (const [key, { relPath, lineMap }] of fileLineHits.entries()) {
    const fileTotal = lineMap.size;
    let fileCovered = 0;
    const uncovered = [];

    for (const [lineNum, hits] of lineMap.entries()) {
      if (hits > 0) {
        fileCovered++;
      } else {
        uncovered.push(lineNum);
      }
    }

    uncovered.sort((a, b) => a - b);
    const pct =
      fileTotal > 0
        ? Math.round(((fileCovered * 100.0) / fileTotal) * 100) / 100
        : 100.0;
    files.set(key, {
      CoveredLines: fileCovered,
      File: relPath,
      Percent: pct,
      TotalLines: fileTotal,
      UncoveredLines: uncovered,
      UncoveredRanges: formatLineRanges(uncovered),
    });

    totalLines += fileTotal;
    totalCovered += fileCovered;
  }

  const totalPct =
    totalLines > 0
      ? Math.round(((totalCovered * 100.0) / totalLines) * 100) / 100
      : 0.0;

  return {
    Files: files,
    TotalCovered: totalCovered,
    TotalLines: totalLines,
    TotalPercent: totalPct,
  };
}

// --- Git Changed Files ---

function runGitLines(repoRoot, args) {
  const res = spawnSync("git", ["-c", "core.safecrlf=false", ...args], {
    cwd: repoRoot,
    encoding: "utf8",
    stdio: ["ignore", "pipe", "ignore"],
  });
  if (res.status !== 0 || !res.stdout) return { lines: [], ok: false };
  return {
    lines: res.stdout
      .split(/\r?\n/)
      .map((l) => l.trim())
      .filter(Boolean),
    ok: true,
  };
}

export function resolveDefaultBaseRef(repoRoot) {
  const branchRes = runGitLines(repoRoot, [
    "rev-parse",
    "--abbrev-ref",
    "HEAD",
  ]);
  if (!branchRes.ok || branchRes.lines.length !== 1) return "";
  const branch = branchRes.lines[0];
  if (
    !branch ||
    branch === "HEAD" ||
    branch === "main" ||
    branch === "master"
  ) {
    return "";
  }

  for (const candidate of ["origin/main", "main", "origin/master", "master"]) {
    const verifyRes = runGitLines(repoRoot, [
      "rev-parse",
      "--verify",
      "--quiet",
      candidate,
    ]);
    if (
      verifyRes.ok &&
      verifyRes.lines.length === 1 &&
      /^[0-9a-f]{7,40}$/i.test(verifyRes.lines[0])
    ) {
      return candidate;
    }
  }
  return "";
}

export function parseGitNameStatusCsFiles(lines = []) {
  const results = [];
  for (const raw of lines) {
    const line = raw?.trim();
    if (!line) continue;

    let filePath = line;
    const match = line.match(/^([AMCDTUXB]|R\d{1,3}|C\d{1,3})\t(.+)$/);
    if (match) {
      const status = match[1];
      if (status === "R100") continue;
      const parts = line.split("\t");
      filePath =
        status.startsWith("R") || status.startsWith("C")
          ? parts[parts.length - 1]
          : parts[1];
    }

    if (!filePath) continue;
    filePath = filePath.replace(/^"|"$/g, "").replace(/\\+/g, "/").trim();
    if (filePath.toLowerCase().endsWith(".cs")) {
      results.push(filePath);
    }
  }
  return results;
}

export function getGitChangedCsFiles(
  repoRoot,
  baseRef = "",
  options = {},
) {
  const { includeLocalChanges = false } = options;
  const changed = new Map(); // lower -> rel
  const renamedTo = new Map(); // oldLower -> newRel

  const addLines = (lines) => {
    for (const f of lines) {
      if (f?.toLowerCase().endsWith(".cs")) {
        const norm = f.replace(/\\/g, "/").trim();
        changed.set(norm.toLowerCase(), norm);
      }
    }
  };

  const addDiffLines = (diffArgs) => {
    const res = runGitLines(repoRoot, [
      "-c",
      "core.quotepath=false",
      "-c",
      "diff.renameLimit=5000",
      "diff",
      "--name-status",
      "-M",
      "--diff-filter=ACMR",
      ...diffArgs,
    ]);
    if (res.ok) {
      for (const raw of res.lines) {
        const line = raw?.trim();
        if (!line) continue;
        const match = line.match(/^(R\d{1,3})\t(.+)$/);
        if (match) {
          const parts = line.split("\t");
          if (parts.length >= 3) {
            const oldPath = parts[1].replace(/^"|"$/g, "").replace(/\\+/g, "/").trim();
            const newPath = parts[parts.length - 1].replace(/^"|"$/g, "").replace(/\\+/g, "/").trim();
            if (oldPath.toLowerCase().endsWith(".cs") && newPath.toLowerCase().endsWith(".cs")) {
              renamedTo.set(oldPath.toLowerCase(), newPath);
            }
          }
        }
      }
      addLines(parseGitNameStatusCsFiles(res.lines));
    }
    return res;
  };

  const addWorkingTreeChanges = () => {
    addDiffLines(["HEAD"]);
    addDiffLines(["--cached"]);
    addLines(
      runGitLines(repoRoot, ["ls-files", "--others", "--exclude-standard"])
        .lines,
    );
  };

  if (baseRef?.trim()) {
    const res = addDiffLines([`${baseRef}...HEAD`]);
    if (!res.ok) {
      addDiffLines([baseRef]);
    }
    if (includeLocalChanges) {
      addWorkingTreeChanges();
    }
  } else {
    addWorkingTreeChanges();
  }

  // Follow rename chains so a file modified in baseRef...HEAD and pure-renamed
  // in the working tree is evaluated at its live destination path, not the deleted old path.
  if (renamedTo.size > 0) {
    const resolved = new Map();
    for (const rel of changed.values()) {
      let current = rel;
      const seen = new Set();
      while (renamedTo.has(current.toLowerCase()) && !seen.has(current.toLowerCase())) {
        seen.add(current.toLowerCase());
        current = renamedTo.get(current.toLowerCase());
      }
      resolved.set(current.toLowerCase(), current);
    }
    return [...resolved.values()].sort((a, b) => a.localeCompare(b));
  }

  return [...changed.values()].sort((a, b) => a.localeCompare(b));
}

export function evaluateAbusiveCoverageExclusions(changedFiles = [], repoRoot = "") {
  const violations = [];
  if (!repoRoot) return { Passed: true, Violations: violations };

  const uniqueFiles = [...new Set(changedFiles.filter((f) => f?.trim()))].sort(
    (a, b) => a.localeCompare(b),
  );

  for (const file of uniqueFiles) {
    const rel = file.replace(/\\/g, "/").replace(/^\/+/, "");
    if (/^tests\//i.test(rel)) continue;
    const fullPath = path.join(repoRoot, rel);
    if (!fs.existsSync(fullPath) || !fs.statSync(fullPath).isFile()) continue;

    const lines = fs.readFileSync(fullPath, "utf8").split(/\r?\n/);
    for (let i = 0; i < lines.length; i++) {
      const line = lines[i];
      const match = line.match(
        /\[(?:System\.Diagnostics\.CodeAnalysis\.)?ExcludeFromCodeCoverage\b([^\]]*)\]/,
      );
      if (!match) continue;
      const argsText = match[1] ?? "";

      // Rule 1: Must include Justification = "..."
      if (!/Justification\s*=\s*"[^"]+"/.test(argsText)) {
        violations.push(
          `${rel}:${i + 1} -> [ExcludeFromCodeCoverage] must specify Justification = "..."`,
        );
      }

      // Rule 2: Must not be placed directly above a class, struct, or record declaration
      for (let j = i + 1; j < Math.min(i + 5, lines.length); j++) {
        const nextLine = lines[j].trim();
        if (!nextLine || nextLine.startsWith("[")) continue;
        if (/\b(class|struct|record)\b/.test(nextLine)) {
          violations.push(
            `${rel}:${i + 1} -> Do not apply [ExcludeFromCodeCoverage] to an entire type (${nextLine}). Apply only to isolated framework glue methods.`,
          );
        }
        break;
      }
    }
  }

  return {
    Passed: violations.length === 0,
    Violations: violations,
  };
}

// --- Unity C# 9.0 Compatibility Policy ---

export function isUnityCSharpSourcePath(relativePath) {
  if (!relativePath?.trim()) return false;
  const rel = relativePath.replace(/\\/g, "/").replace(/^\/+/, "");
  if (!rel.toLowerCase().endsWith(".cs")) return false;
  if (/(?:^|\/)(?:Library|Temp|Logs|Obj|obj|bin|UserSettings|Generated)\//i.test(rel)) {
    return false;
  }
  return (
    /^src\/ValheimRAFT\.Unity\//i.test(rel) ||
    /^src\/ModUtils\//i.test(rel) ||
    /^src\/Eldritch\.Core\//i.test(rel)
  );
}

function getLineNumberAt(text, index) {
  let line = 1;
  for (let i = 0; i < index && i < text.length; i++) {
    if (text.charCodeAt(i) === 10) line++;
  }
  return line;
}

function sanitizeCSharpForUnitySyntaxScan(source, relPath, violations) {
  const src = source.startsWith("\uFEFF") ? ` ${source.slice(1)}` : source;
  const out = [];
  let i = 0;
  let line = 1;
  const n = src.length;

  while (i < n) {
    const ch = src[i];
    const next = i + 1 < n ? src[i + 1] : "";

    // Line comment
    if (ch === "/" && next === "/") {
      out.push(" ", " ");
      i += 2;
      while (i < n && src[i] !== "\n") {
        out.push(src[i] === "\r" ? "\r" : " ");
        i++;
      }
      continue;
    }

    // Block comment
    if (ch === "/" && next === "*") {
      out.push(" ", " ");
      i += 2;
      while (i < n) {
        if (src[i] === "*" && i + 1 < n && src[i + 1] === "/") {
          out.push(" ", " ");
          i += 2;
          break;
        }
        if (src[i] === "\n") {
          line++;
          out.push("\n");
        } else {
          out.push(src[i] === "\r" ? "\r" : " ");
        }
        i++;
      }
      continue;
    }

    // Verbatim string literal: @"...", $@"...", @$"..."
    const isVerbatim =
      (ch === "@" && next === '"') ||
      (ch === "$" && next === "@" && i + 2 < n && src[i + 2] === '"') ||
      (ch === "@" && next === "$" && i + 2 < n && src[i + 2] === '"');
    if (isVerbatim) {
      const prefixLen = ch === "@" && next === '"' ? 2 : 3;
      for (let k = 0; k < prefixLen - 1; k++) out.push(" ");
      out.push('"');
      i += prefixLen;
      while (i < n) {
        if (src[i] === '"') {
          if (i + 1 < n && src[i + 1] === '"') {
            out.push(" ", " ");
            i += 2;
            continue;
          }
          out.push('"');
          i++;
          break;
        }
        if (src[i] === "\n") {
          line++;
          out.push("\n");
        } else {
          out.push(src[i] === "\r" ? "\r" : " ");
        }
        i++;
      }
      continue;
    }

    // Raw string literal (C# 11+): """...""" or $"""..."""
    let rawQuoteStart = -1;
    if (ch === '"' && next === '"' && i + 2 < n && src[i + 2] === '"') {
      rawQuoteStart = i;
    } else if (ch === "$") {
      let k = i;
      while (k < n && src[k] === "$") k++;
      if (k + 2 < n && src[k] === '"' && src[k + 1] === '"' && src[k + 2] === '"') {
        rawQuoteStart = k;
      }
    }
    if (rawQuoteStart >= 0) {
      violations.push(
        `${relPath}:${line} -> Raw string literal ('"""') is C# 11+ and breaks Unity (-langversion:9.0).`,
      );
      while (i < rawQuoteStart) {
        out.push(" ");
        i++;
      }
      let quoteCount = 0;
      while (i < n && src[i] === '"') {
        out.push(" ");
        quoteCount++;
        i++;
      }
      while (i < n) {
        if (src[i] === '"') {
          let run = 0;
          while (i + run < n && src[i + run] === '"') run++;
          for (let r = 0; r < run; r++) out.push(" ");
          i += run;
          if (run >= quoteCount) break;
          continue;
        }
        if (src[i] === "\n") {
          line++;
          out.push("\n");
        } else {
          out.push(src[i] === "\r" ? "\r" : " ");
        }
        i++;
      }
      continue;
    }

    // Regular or interpolated string literal: "...", $"..."
    if (ch === '"' || (ch === "$" && next === '"')) {
      if (ch === "$") {
        out.push(" ");
        i++;
      }
      out.push('"');
      i++;
      while (i < n) {
        if (src[i] === "\\" && i + 1 < n) {
          if (src[i + 1] === "\n") {
            line++;
            out.push(" ", "\n");
          } else {
            out.push(" ", " ");
          }
          i += 2;
          continue;
        }
        if (src[i] === '"') {
          out.push('"');
          i++;
          break;
        }
        if (src[i] === "\n") {
          line++;
          out.push("\n");
          i++;
          break;
        }
        out.push(src[i] === "\r" ? "\r" : " ");
        i++;
      }
      continue;
    }

    // Char literal: 'a', '\''
    if (ch === "'") {
      out.push("'");
      i++;
      while (i < n) {
        if (src[i] === "\\" && i + 1 < n) {
          out.push(" ", " ");
          i += 2;
          continue;
        }
        if (src[i] === "'") {
          out.push("'");
          i++;
          break;
        }
        if (src[i] === "\n") {
          line++;
          out.push("\n");
          i++;
          break;
        }
        out.push(" ");
        i++;
      }
      continue;
    }

    if (ch === "\n") line++;
    out.push(ch);
    i++;
  }

  return out.join("");
}

export function findUnityCSharp9Violations(source, relativePath = "") {
  const violations = [];
  if (!source || typeof source !== "string") return violations;
  const rel = relativePath.replace(/\\/g, "/").replace(/^\/+/, "");
  const sanitized = sanitizeCSharpForUnitySyntaxScan(source, rel, violations);

  // Rule 1: File-scoped namespaces (C# 10+) - Unity requires block-scoped namespaces with { }
  const fileScopedNsRe = /\bnamespace\s+[A-Za-z_@][A-Za-z0-9_@.]*\s*;/g;
  for (const m of sanitized.matchAll(fileScopedNsRe)) {
    const ln = getLineNumberAt(sanitized, m.index ?? 0);
    violations.push(
      `${rel}:${ln} -> File-scoped namespace ('${m[0].replace(/\s+/g, " ").trim()}') is C# 10+ and breaks Unity (-langversion:9.0). Use block-scoped 'namespace ... { ... }' with curly braces instead.`,
    );
  }

  // Rule 2: global using directives (C# 10+)
  const globalUsingRe = /^\s*global\s+using\b/gm;
  for (const m of sanitized.matchAll(globalUsingRe)) {
    const ln = getLineNumberAt(sanitized, m.index ?? 0);
    violations.push(
      `${rel}:${ln} -> 'global using' directive is C# 10+ and breaks Unity (-langversion:9.0).`,
    );
  }

  // Rule 3: record struct (C# 10+)
  const recordStructRe = /\brecord\s+struct\b/g;
  for (const m of sanitized.matchAll(recordStructRe)) {
    const ln = getLineNumberAt(sanitized, m.index ?? 0);
    violations.push(
      `${rel}:${ln} -> 'record struct' is C# 10+ and breaks Unity (-langversion:9.0).`,
    );
  }

  // Rule 4: file-scoped type modifier (C# 11+)
  const fileTypeRe =
    /^\s*file\s+(?:(?:sealed|static|abstract|partial|readonly|ref|unsafe)\s+)*(?:class|struct|interface|enum|record|delegate)\b/gm;
  for (const m of sanitized.matchAll(fileTypeRe)) {
    const ln = getLineNumberAt(sanitized, m.index ?? 0);
    violations.push(
      `${rel}:${ln} -> 'file'-scoped type modifier is C# 11+ and breaks Unity (-langversion:9.0).`,
    );
  }

  // Rule 5: required member modifier (C# 11+)
  const requiredMemberRe =
    /^\s*(?:(?:public|internal|private|protected|virtual|override|new|sealed|unsafe|readonly)\s+)+required\b/gm;
  for (const m of sanitized.matchAll(requiredMemberRe)) {
    const ln = getLineNumberAt(sanitized, m.index ?? 0);
    violations.push(
      `${rel}:${ln} -> 'required' member modifier is C# 11+ and breaks Unity (-langversion:9.0).`,
    );
  }

  // Rule 6: Empty collection expression [] (C# 12+)
  const emptyCollectionExprRe =
    /(?:=>|(?<![=!<>])=|\breturn)\s*\[\s*\]\s*(?=[;,)])/g;
  for (const m of sanitized.matchAll(emptyCollectionExprRe)) {
    const ln = getLineNumberAt(sanitized, m.index ?? 0);
    violations.push(
      `${rel}:${ln} -> Collection expression ('[]') is C# 12+ and breaks Unity (-langversion:9.0). Use 'Array.Empty<T>()' or 'new ...()' instead.`,
    );
  }

  return violations;
}

export function evaluateUnityCSharpCompatibility(
  changedFiles = [],
  repoRoot = "",
) {
  const violations = [];
  if (!repoRoot) return { Passed: true, Violations: violations };

  const uniqueFiles = [...new Set(changedFiles.filter((f) => f?.trim()))].sort(
    (a, b) => a.localeCompare(b),
  );

  for (const file of uniqueFiles) {
    const rel = file.replace(/\\/g, "/").replace(/^\/+/, "");
    if (!isUnityCSharpSourcePath(rel)) continue;
    const fullPath = path.join(repoRoot, rel);
    if (!fs.existsSync(fullPath) || !fs.statSync(fullPath).isFile()) continue;

    const src = fs.readFileSync(fullPath, "utf8");
    violations.push(...findUnityCSharp9Violations(src, rel));
  }

  return {
    Passed: violations.length === 0,
    Violations: violations,
  };
}

// --- Changed-File Coverage Gate ---

/**
 * Returns true when a C# source file contains only declarations that produce no
 * Coverlet sequence points (pure interfaces, enums, or field-only DTOs).
 */
export function isNonExecutableCSharpFile(src) {
  if (!src || typeof src !== "string") return false;
  const stripped = src
    .replace(/\/\*[\s\S]*?\*\//g, "")
    .replace(/\/\/[^\r\n]*/g, "")
    .replace(/^\s*#[^\r\n]*/gm, "");

  const hasInterfaceOrEnum = /\b(?:interface|enum)\s+[A-Za-z_]\w*/.test(stripped);
  const hasClassOrStruct = /\b(?:class|struct|record)\s+[A-Za-z_]\w*/.test(stripped);

  if (hasInterfaceOrEnum && !hasClassOrStruct) {
    return true;
  }

  if (hasClassOrStruct) {
    // Empty marker Attribute subclasses produce zero Coverlet sequence points.
    if (/:\s*(?:System\.)?Attribute\b/.test(stripped)) {
      const withoutAttrs = stripped.replace(/\[[^\]]*\]/g, "");
      const hasMembers =
        /\([^)]*\)\s*(?:\{|=>|:)/.test(withoutAttrs) ||
        /=>/.test(withoutAttrs) ||
        /\b(?:get|set|init|add|remove)\s*(?:\{|=>)/.test(withoutAttrs) ||
        /;\s*(?!\s*(?:using|namespace)\b)/.test(
          withoutAttrs.replace(/\b(?:using|namespace)\s+[^;]+;/g, ""),
        );
      if (!hasMembers) {
        return true;
      }
    }

    // Treat const-only static classes (zero IL / zero Coverlet sequence points) as non-executable.
    const withoutAttrs = stripped.replace(/\[[^\]]*\]/g, "");
    const withoutLiterals = withoutAttrs
      .replace(/@"(?:""|[^"])*"/g, '""')
      .replace(/"(?:\\.|[^"\\])*"/g, '""')
      .replace(/'(?:\\.|[^'\\])*'/g, "''");
    const hasExecutableMember =
      /\([^)]*\)\s*(?:\{|=>|:)/.test(withoutLiterals) ||
      /=>/.test(withoutLiterals) ||
      /\b(?:get|set|init|add|remove)\s*(?:\{|=>)/.test(withoutLiterals);
    if (
      !hasExecutableMember &&
      /\bstatic\s+(?:partial\s+)?class\s+[A-Za-z_]\w*/.test(withoutLiterals) &&
      !/\b(?:struct|record)\s+[A-Za-z_]\w*/.test(withoutLiterals)
    ) {
      const classDecls = [
        ...withoutLiterals.matchAll(/\b((?:[A-Za-z_]\w*\s+)*)class\s+[A-Za-z_]\w*/g),
      ];
      const allStaticClasses =
        classDecls.length > 0 &&
        classDecls.every((m) => /\bstatic\b/.test(m[1] || ""));
      if (allStaticClasses) {
        const body = withoutLiterals
          .replace(/\busing\s+[^;]+;/g, "")
          .replace(/\bnamespace\s+[^{;]+;/g, "")
          .replace(/\bnamespace\s+[^{;]+\{/g, "")
          .replace(/\b(?:[A-Za-z_]\w*\s+)*class\s+[A-Za-z_]\w*[^{]*\{/g, "")
          .replace(/[{}]/g, "");
        const statements = body
          .split(";")
          .map((s) => s.trim())
          .filter(Boolean);
        if (
          statements.length > 0 &&
          statements.every((s) =>
            /^(?:(?:public|private|protected|internal|new)\s+)*const\b/.test(s),
          )
        ) {
          return true;
        }
      }
    }

    // Only treat [Serializable] field-only DTOs as non-executable; regular classes must be tested.
    if (!/\[\s*(?:System\.)?Serializable\s*\]/.test(stripped)) {
      return false;
    }
    return !hasExecutableMember;
  }

  return false;
}

export function evaluateChangedFileCoverageGate({
  changedFiles = [],
  coverageByFile,
  includePatterns = [],
  excludePatterns = [],
  minCoverage = 90.0,
  targetCoverage = 95.0,
  repoRoot = "",
}) {
  // Normalize lookup map to case-insensitive Map
  const lookup = new Map();
  if (coverageByFile instanceof Map) {
    for (const [k, v] of coverageByFile.entries()) {
      lookup.set(k.replace(/\\/g, "/").toLowerCase(), v);
    }
  } else if (coverageByFile && typeof coverageByFile === "object") {
    for (const [k, v] of Object.entries(coverageByFile)) {
      lookup.set(k.replace(/\\/g, "/").toLowerCase(), v);
    }
  }

  const uniqueFiles = [...new Set(changedFiles.filter((f) => f?.trim()))].sort(
    (a, b) => a.localeCompare(b),
  );
  const evaluatedFiles = [];
  let failures = 0;
  let warnings = 0;

  for (const file of uniqueFiles) {
    const rel = file.replace(/\\/g, "/").replace(/^\/+/, "");
    if (!testPathMatchesCoveragePolicy(rel, includePatterns, excludePatterns)) {
      continue;
    }

    const entry = lookup.get(rel.toLowerCase());
    if (!entry) {
      if (repoRoot) {
        const fullOnDisk = path.join(repoRoot, rel);
        if (fs.existsSync(fullOnDisk) && fs.statSync(fullOnDisk).isFile()) {
          const src = fs.readFileSync(fullOnDisk, "utf8");
          if (
            /\[(?:System\.Diagnostics\.CodeAnalysis\.)?ExcludeFromCodeCoverage(?:\s*\([^)]*\))?\]/.test(
              src,
            ) ||
            isNonExecutableCSharpFile(src)
          ) {
            evaluatedFiles.push({
              CoveredLines: 0,
              File: rel,
              FoundInReport: false,
              Percent: 100.0,
              Status: "EXCLUDED",
              TotalLines: 0,
              UncoveredRanges: "",
            });
            continue;
          }
        }
      }
      failures++;
      evaluatedFiles.push({
        CoveredLines: 0,
        File: rel,
        FoundInReport: false,
        Percent: 0.0,
        Status: "FAIL_UNCOVERED",
        TotalLines: 0,
        UncoveredRanges: "(file not instrumented by any test project)",
      });
      continue;
    }

    let status = "PASS";
    if (entry.Percent < minCoverage) {
      status = "FAIL_BELOW_MIN";
      failures++;
    } else if (entry.Percent < targetCoverage) {
      status = "WARN_BELOW_TARGET";
      warnings++;
    }

    evaluatedFiles.push({
      CoveredLines: entry.CoveredLines,
      File: rel,
      FoundInReport: true,
      Percent: entry.Percent,
      Status: status,
      TotalLines: entry.TotalLines,
      UncoveredRanges: entry.UncoveredRanges || "",
    });
  }

  return {
    EvaluatedFiles: evaluatedFiles,
    Failures: failures,
    Passed: failures === 0,
    Warnings: warnings,
  };
}

// --- Filesystem Walk Helpers ---

function walkFiles(dir, predicate, results = []) {
  if (!fs.existsSync(dir)) return results;
  let entries;
  try {
    entries = fs.readdirSync(dir, { withFileTypes: true });
  } catch {
    return results;
  }
  for (const entry of entries) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      walkFiles(full, predicate, results);
    } else if (entry.isFile() && predicate(full, entry.name)) {
      results.push(full);
    }
  }
  return results;
}

function isSourceCsFile(fullPath, name) {
  if (!name.toLowerCase().endsWith(".cs")) return false;
  if (name.toLowerCase() === "assemblyinfo.cs") return false;
  if (/[\\/](obj|bin)[\\/]/i.test(fullPath)) return false;
  return true;
}

// --- Path-Scoped Test Filter Resolution ---

export function resolvePathTestFilter(scopePath, repoRoot, testProjectDir) {
  const scopeRel = convertToRepoRelativePath(scopePath, repoRoot);
  const isTestPath = scopeRel.toLowerCase().startsWith("tests/");
  const isFile = fs.existsSync(scopePath) && fs.statSync(scopePath).isFile();

  const matchedTestFiles = [];
  const classNames = new Map(); // lower -> original

  const addClassNamesFromContent = (content, baseName) => {
    let foundClass = false;
    if (content) {
      const re =
        /^\s*(?:public|internal)?\s*(?:sealed\s+|partial\s+)*class\s+([A-Za-z_][A-Za-z0-9_]*)/gm;
      for (const m of content.matchAll(re)) {
        classNames.set(m[1].toLowerCase(), m[1]);
        foundClass = true;
      }
    }
    if (!foundClass) {
      classNames.set(baseName.toLowerCase(), baseName);
    }
  };

  if (isTestPath) {
    const testFiles = isFile
      ? [scopePath]
      : walkFiles(scopePath, isSourceCsFile);
    for (const tf of testFiles) {
      matchedTestFiles.push(convertToRepoRelativePath(tf, repoRoot));
      let content = "";
      try {
        content = fs.readFileSync(tf, "utf8");
      } catch {
        content = "";
      }
      addClassNamesFromContent(content, path.basename(tf, path.extname(tf)));
    }
  } else {
    const srcFiles = isFile
      ? [scopePath]
      : walkFiles(scopePath, isSourceCsFile);
    const stems = new Set();
    const typeNames = new Set();

    for (const sf of srcFiles) {
      stems.add(path.basename(sf, path.extname(sf)).toLowerCase());
      let srcContent = "";
      try {
        srcContent = fs.readFileSync(sf, "utf8");
      } catch {
        srcContent = "";
      }
      if (srcContent) {
        const re = /\b(?:class|struct|record)\s+([A-Za-z_][A-Za-z0-9_]*)/g;
        for (const m of srcContent.matchAll(re)) {
          if (m[1].length >= 3) {
            typeNames.add(m[1]);
          }
        }
      }
    }

    const scopeDirName = isFile ? "" : path.basename(scopePath).toLowerCase();
    const allTestFiles = walkFiles(testProjectDir, isSourceCsFile);
    const typeRegexes = [...typeNames].map(
      (tn) => new RegExp(`\\b${escapeRegex(tn)}\\b`),
    );

    for (const tf of allTestFiles) {
      const relToProj = tf
        .slice(testProjectDir.length)
        .replace(/^[\\/]+/, "")
        .replace(/\\/g, "/");
      const tfSegments = relToProj.split("/");
      const baseName = path.basename(tf, path.extname(tf));
      const baseLower = baseName.toLowerCase();
      let isMatch = false;

      // 1. Directory segment matches scoped directory name
      if (scopeDirName && tfSegments.length > 1) {
        for (let i = 0; i < tfSegments.length - 1; i++) {
          if (tfSegments[i].toLowerCase() === scopeDirName) {
            isMatch = true;
            break;
          }
        }
      }

      // 2. Test filename matches a scoped source file stem
      if (!isMatch) {
        for (const stem of stems) {
          if (baseLower === `${stem}tests` || baseLower === `${stem}test`) {
            isMatch = true;
            break;
          }
        }
      }

      // 3. Test file content references a declared type from the scoped source files
      let tfContent = null;
      if (!isMatch && typeRegexes.length > 0) {
        try {
          tfContent = fs.readFileSync(tf, "utf8");
        } catch {
          tfContent = "";
        }
        if (tfContent) {
          for (const re of typeRegexes) {
            if (re.test(tfContent)) {
              isMatch = true;
              break;
            }
          }
        }
      }

      if (isMatch) {
        matchedTestFiles.push(convertToRepoRelativePath(tf, repoRoot));
        if (tfContent === null) {
          try {
            tfContent = fs.readFileSync(tf, "utf8");
          } catch {
            tfContent = "";
          }
        }
        addClassNamesFromContent(tfContent, baseName);
      }
    }
  }

  const sortedNames = [...classNames.values()].sort((a, b) =>
    a.localeCompare(b),
  );
  const filterExpr = sortedNames
    .map((n) => `FullyQualifiedName~${n}`)
    .join("|");

  return {
    Filter: filterExpr,
    IsTestPath: isTestPath,
    MatchedTestFiles: matchedTestFiles,
  };
}

// --- Transitive ProjectReference Discovery ---

function getProjectRefClosure(csprojPath, seen) {
  const key = path.resolve(csprojPath).toLowerCase();
  if (!fs.existsSync(csprojPath) || seen.has(key)) return;
  seen.add(key);

  const dir = path.dirname(csprojPath);
  const content = fs.readFileSync(csprojPath, "utf8");
  const re = /<ProjectReference\s+Include="([^"]+)"/gi;
  for (const m of content.matchAll(re)) {
    const refPath = path.resolve(dir, m[1].replace(/\\/g, path.sep));
    getProjectRefClosure(refPath, seen);
  }
}

// --- CLI Argument Parsing ---

export function resolveConfigurations(rawConfig) {
  const raw = String(rawConfig ?? "").trim();
  if (!raw) return ["Debug"];
  const lower = raw.toLowerCase();
  if (lower === "all" || lower === "both") {
    return ["Debug", "Release"];
  }
  const parts = raw
    .split(/[,;]+/)
    .map((p) => p.trim())
    .filter(Boolean);
  const resolved = [];
  const seen = new Set();
  for (const part of parts) {
    const pLower = part.toLowerCase();
    if (pLower === "all" || pLower === "both") {
      for (const cfg of ["Debug", "Release"]) {
        if (!seen.has(cfg)) {
          seen.add(cfg);
          resolved.push(cfg);
        }
      }
      continue;
    }
    let normalized = null;
    if (pLower === "debug") normalized = "Debug";
    else if (pLower === "release") normalized = "Release";
    if (!normalized) {
      throw new Error(
        `Invalid configuration '${part}'. Expected 'Debug', 'Release', 'All', 'Both', or a comma-separated list.`,
      );
    }
    if (!seen.has(normalized)) {
      seen.add(normalized);
      resolved.push(normalized);
    }
  }
  if (resolved.length === 0) {
    throw new Error(
      `Invalid configuration '${rawConfig}'. Expected 'Debug', 'Release', 'All', or 'Both'.`,
    );
  }
  return resolved;
}

export function normalizeDefineConstants(rawDefines) {
  if (!rawDefines) return [];
  const rawList = Array.isArray(rawDefines) ? rawDefines : [rawDefines];
  const seen = new Set();
  const out = [];
  for (const entry of rawList) {
    for (const token of String(entry).split(/[,;\s]+/)) {
      const trimmed = token.trim();
      if (!trimmed) continue;
      if (!/^[A-Za-z_][A-Za-z0-9_]*$/.test(trimmed)) {
        throw new Error(
          `Invalid preprocessor symbol '${trimmed}'. Symbols must match [A-Za-z_][A-Za-z0-9_]*.`,
        );
      }
      if (!seen.has(trimmed)) {
        seen.add(trimmed);
        out.push(trimmed);
      }
    }
  }
  return out;
}

export function parseArgs(argv) {
  const opts = {
    baseRef: "",
    changedOnly: false,
    ci: false,
    configPath: "",
    configuration: "Debug",
    configurations: ["Debug"],
    coverageDetails: false,
    defineConstants: [],
    enforceGlobal: false,
    fileFilter: "",
    filter: "",
    includeZero: false,
    managedDataPath: "",
    minCoverage: -1,
    noCache: false,
    noCoverage: false,
    noRestore: false,
    project: "",
    resultsDir: "",
    showBuildWarnings: false,
    targetCoverage: -1,
    uncommittedOnly: false,
    verbose: false,
  };
  let explicitConfig = false;
  const rawDefines = [];

  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    const next = () => {
      if (i + 1 >= argv.length)
        throw new Error(`Missing value for option '${arg}'`);
      return argv[++i];
    };

    switch (arg) {
      case "--project":
      case "-Project":
        opts.project = next();
        break;
      case "--filter":
      case "-Filter":
        opts.filter = next();
        break;
      case "--configuration":
      case "-Configuration":
      case "-c":
        opts.configuration = next();
        explicitConfig = true;
        break;
      case "--release":
      case "-Release":
      case "--prod":
      case "-Prod":
        opts.configuration = "Release";
        explicitConfig = true;
        break;
      case "--all-configurations":
      case "-AllConfigurations":
      case "--all-configs":
      case "-AllConfigs":
        opts.configuration = "All";
        explicitConfig = true;
        break;
      case "--ci":
      case "-CI":
        opts.ci = true;
        opts.coverageDetails = true;
        opts.changedOnly = true;
        break;
      case "--uncommitted-only":
      case "-UncommittedOnly":
        opts.uncommittedOnly = true;
        break;
      case "--define-constants":
      case "-DefineConstants":
      case "--define":
      case "-Define":
        rawDefines.push(next());
        break;
      case "--changed-only":
      case "-ChangedOnly":
        opts.changedOnly = true;
        break;
      case "--base-ref":
      case "-BaseRef":
        opts.baseRef = next();
        break;
      case "--min-coverage":
      case "-MinCoverage":
        opts.minCoverage = Number.parseFloat(next());
        break;
      case "--target-coverage":
      case "-TargetCoverage":
        opts.targetCoverage = Number.parseFloat(next());
        break;
      case "--enforce-global":
      case "-EnforceGlobal":
        opts.enforceGlobal = true;
        break;
      case "--coverage-details":
      case "-CoverageDetails":
        opts.coverageDetails = true;
        break;
      case "--include-zero":
      case "-IncludeZero":
        opts.includeZero = true;
        break;
      case "--file-filter":
      case "-FileFilter":
        opts.fileFilter = next();
        break;
      case "--show-build-warnings":
      case "-ShowBuildWarnings":
        opts.showBuildWarnings = true;
        break;
      case "--no-coverage":
      case "-NoCoverage":
        opts.noCoverage = true;
        break;
      case "--no-restore":
      case "-NoRestore":
        opts.noRestore = true;
        break;
      case "--no-cache":
      case "-NoCache":
      case "--force":
      case "-Force":
        opts.noCache = true;
        break;
      case "--config-path":
      case "-ConfigPath":
        opts.configPath = next();
        break;
      case "--results-dir":
      case "-ResultsDir":
        opts.resultsDir = next();
        break;
      case "--managed-data-path":
      case "-ManagedDataPath":
        opts.managedDataPath = next();
        break;
      case "--verbose":
      case "-Verbose":
      case "-v":
        opts.verbose = true;
        break;
      default:
        if (!arg.startsWith("-") && !opts.project) {
          opts.project = arg;
        } else {
          throw new Error(`Unknown argument: '${arg}'`);
        }
    }
  }

  if (opts.ci && !explicitConfig) {
    opts.configuration = "All";
  }

  opts.configurations = resolveConfigurations(opts.configuration);
  opts.configuration =
    opts.configurations.length === 1
      ? opts.configurations[0]
      : opts.configurations.join(",");
  opts.defineConstants = normalizeDefineConstants(rawDefines);

  return opts;
}

export function isProcessAlive(pid) {
  if (!Number.isInteger(pid) || pid <= 0) return false;
  try {
    process.kill(pid, 0);
    return true;
  } catch (err) {
    return err?.code === "EPERM";
  }
}

/**
 * Garbage-collects orphaned per-run directories (`run-<pid>-<ts>`) left behind
 * by hard-killed or crashed test runs, while leaving active runs untouched.
 */
export function cleanupOrphanedRunDirs(resultsRoot, currentPid = process.pid) {
  if (!fs.existsSync(resultsRoot)) return 0;
  let removed = 0;
  let entries;
  try {
    entries = fs.readdirSync(resultsRoot, { withFileTypes: true });
  } catch {
    return 0;
  }
  for (const entry of entries) {
    if (!entry.isDirectory()) continue;
    const match = /^run-(\d+)-(\d+)$/.exec(entry.name);
    if (!match) continue;
    const pid = Number.parseInt(match[1], 10);
    if (pid === currentPid || isProcessAlive(pid)) continue;
    try {
      fs.rmSync(path.join(resultsRoot, entry.name), {
        force: true,
        recursive: true,
      });
      removed++;
    } catch {
      // Ignore if still locked by OS/antivirus; next run will reap it
    }
  }
  return removed;
}

const ANSI_ESCAPE_REGEX = /\x1b\[[0-9;]*m/g;

export function stripAnsi(text) {
  return text ? String(text).replace(ANSI_ESCAPE_REGEX, "") : "";
}

const FAILURE_BLOCK_START_REGEX = /^\s{2}Failed\s+\S/;
const FAILURE_BLOCK_END_REGEX =
  /^(?:Failed!|Passed!|Total tests:|Test Run Failed\.|Test Run Successful\.|Results File:|Attachments:|Starting test execution|A total of \d+ test files|Build succeeded\.|Build FAILED\.|VSTest version|Microsoft \(R\) Test Execution)/i;

/**
 * Extracts readable failure blocks from a dotnet test stdout/stderr pair.
 * Falls back to stderr + stdout tail when no standard "  Failed <Test>" blocks exist.
 */
export function extractFailureOutput(stdout = "", stderr = "") {
  const cleanStdout = stripAnsi(stdout).replace(/\r\n/g, "\n");
  const cleanStderr = stripAnsi(stderr).replace(/\r\n/g, "\n").trim();

  const lines = cleanStdout.split("\n");
  const blocks = [];
  let current = null;
  let consecutiveBlanks = 0;

  const flushCurrent = () => {
    if (!current) return;
    while (current.length > 0 && current[current.length - 1].trim() === "") {
      current.pop();
    }
    if (current.length > 0) {
      blocks.push(current.join("\n"));
    }
    current = null;
    consecutiveBlanks = 0;
  };

  for (const line of lines) {
    if (FAILURE_BLOCK_START_REGEX.test(line)) {
      flushCurrent();
      current = [line];
      consecutiveBlanks = 0;
      continue;
    }
    if (!current) continue;
    if (FAILURE_BLOCK_END_REGEX.test(line.trim())) {
      flushCurrent();
      continue;
    }
    if (line.trim() === "") {
      consecutiveBlanks++;
      if (consecutiveBlanks >= 2) {
        flushCurrent();
        continue;
      }
      current.push(line);
    } else {
      consecutiveBlanks = 0;
      current.push(line);
    }
  }
  flushCurrent();

  if (blocks.length > 0) {
    const parts = [blocks.join("\n\n")];
    if (cleanStderr) {
      parts.push(`Stderr:\n${cleanStderr}`);
    }
    return parts.join("\n\n");
  }

  const fallbackParts = [];
  if (cleanStderr) {
    fallbackParts.push(`Stderr:\n${cleanStderr}`);
  }
  const stdoutLines = cleanStdout.trimEnd().split("\n");
  const tailLines = stdoutLines.slice(-60).join("\n").trim();
  if (tailLines) {
    fallbackParts.push(tailLines);
  }
  return fallbackParts.length > 0
    ? fallbackParts.join("\n\n")
    : "(No failure output captured)";
}

/**
 * Formats a consolidated plain-text summary of all failed test shards/projects.
 */
export function formatFailureReport(failures) {
  if (!Array.isArray(failures) || failures.length === 0) {
    return "";
  }
  const sections = [
    `=== Test Failures Summary (${failures.length} shard(s)/project(s)) ===`,
  ];
  for (const f of failures) {
    const header = `--- ${f.projBase} (${f.config}, exit code ${f.code ?? 1}) ---`;
    const body = extractFailureOutput(f.stdout, f.stderr);
    sections.push(`${header}\n${body}`);
  }
  return `${sections.join("\n\n")}\n`;
}

export function writeFailuresReport(failuresFilePath, reportText) {
  if (!failuresFilePath) return;
  fs.mkdirSync(path.dirname(failuresFilePath), { recursive: true });
  fs.writeFileSync(failuresFilePath, reportText, "utf8");
}

export function clearFailuresReport(failuresFilePath) {
  if (!failuresFilePath || !fs.existsSync(failuresFilePath)) return;
  try {
    fs.rmSync(failuresFilePath, { force: true });
  } catch {
    // Ignore cleanup errors on Windows
  }
}

function sleepSync(ms) {
  Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, ms);
}

/**
 * Serializes dotnet build + shadow-copy across concurrent test runs on Windows
 * so MSBuild never collides on bin/obj locks, while allowing testhost processes
 * to execute concurrently from isolated shadow-copied directories.
 */
export function withBuildLock(lockPath, fn, timeoutMs = 180_000) {
  const deadline = Date.now() + timeoutMs;
  fs.mkdirSync(path.dirname(lockPath), { recursive: true });

  while (true) {
    try {
      const fd = fs.openSync(lockPath, "wx");
      try {
        fs.writeFileSync(
          fd,
          JSON.stringify({ pid: process.pid, createdAt: Date.now() }),
          "utf8",
        );
      } finally {
        fs.closeSync(fd);
      }
      break;
    } catch (err) {
      if (err?.code !== "EEXIST") throw err;

      // Break stale lock if owning process is gone or lock is excessively old
      try {
        const raw = fs.readFileSync(lockPath, "utf8");
        const info = JSON.parse(raw);
        const ageMs = Date.now() - (Number(info?.createdAt) || 0);
        if (!isProcessAlive(info?.pid) || ageMs > 300_000) {
          fs.rmSync(lockPath, { force: true });
          continue;
        }
      } catch {
        // Lock file may be mid-write or already removed; retry shortly
      }

      if (Date.now() >= deadline) {
        throw new Error(
          `Timed out waiting for build lock '${lockPath}' after ${timeoutMs}ms.`,
        );
      }
      sleepSync(150);
    }
  }

  try {
    return fn();
  } finally {
    try {
      fs.rmSync(lockPath, { force: true });
    } catch {
      // Ignore cleanup errors
    }
  }
}

export function resolveDotnetExe() {
  const probe = spawnSync("dotnet", ["--version"], { stdio: "ignore" });
  if (probe.status === 0) return "dotnet";
  if (process.platform === "win32") {
    const fallback = "C:\\Program Files\\dotnet\\dotnet.exe";
    if (fs.existsSync(fallback)) return fallback;
  }
  throw new Error("Could not find dotnet CLI on PATH.");
}

// --- Test & StubGen Caching Helpers ---

const TEST_CACHE_SCHEMA_VERSION = 1;
const CACHE_SKIP_DIRS = new Set([
  "bin",
  "obj",
  "testresults",
  ".results",
  ".cache",
  ".git",
  "node_modules",
]);
const CACHE_HASH_EXTENSIONS = new Set([
  ".cs",
  ".csproj",
  ".props",
  ".targets",
  ".json",
  ".runsettings",
]);

function walkProjectInputFiles(dir, results = []) {
  if (!fs.existsSync(dir)) return results;
  let entries;
  try {
    entries = fs.readdirSync(dir, { withFileTypes: true });
  } catch {
    return results;
  }
  for (const entry of entries) {
    if (entry.isDirectory()) {
      if (CACHE_SKIP_DIRS.has(entry.name.toLowerCase())) continue;
      walkProjectInputFiles(path.join(dir, entry.name), results);
    } else if (entry.isFile()) {
      const ext = path.extname(entry.name).toLowerCase();
      if (CACHE_HASH_EXTENSIONS.has(ext)) {
        results.push(path.join(dir, entry.name));
      }
    }
  }
  return results;
}

export function collectProjectStubbedUnityAssemblies(csprojPath) {
  if (!fs.existsSync(csprojPath)) return [];
  const content = fs.readFileSync(csprojPath, "utf8");
  const names = new Set();
  const re = /<StubbedUnityAssembly\s+Include="([^"]+)"/gi;
  for (const m of content.matchAll(re)) {
    const val = m[1]?.trim();
    if (val) names.add(val);
  }
  return [...names].sort((a, b) => a.localeCompare(b));
}

export function canSkipRestore(projPaths) {
  if (!projPaths || projPaths.length === 0) return false;
  const seen = new Set();
  for (const projPath of projPaths) {
    getProjectRefClosure(projPath, seen);
    // Ensure the root path itself is checked even if missing on disk
    seen.add(path.resolve(projPath).toLowerCase());
  }
  for (const candidatePath of seen) {
    const assetsPath = path.join(
      path.dirname(candidatePath),
      "obj",
      "project.assets.json",
    );
    if (!fs.existsSync(assetsPath)) return false;
    try {
      const assetsStat = fs.statSync(assetsPath);
      const projStat = fs.statSync(candidatePath);
      if (assetsStat.mtimeMs < projStat.mtimeMs) return false;
    } catch {
      return false;
    }
  }
  return true;
}

function getFileStamp(filePath) {
  if (!filePath || !fs.existsSync(filePath)) return "missing";
  try {
    const st = fs.statSync(filePath);
    return `${st.size}:${Math.trunc(st.mtimeMs)}`;
  } catch {
    return "missing";
  }
}

export function warmStubbedUnityCache({
  dotnetExe,
  repoRoot,
  config,
  managedDataPath,
  stubDllNames,
  cacheDir,
  noRestore = false,
  env = process.env,
}) {
  const uniqueDlls = [
    ...new Set((stubDllNames || []).filter((d) => d?.trim())),
  ].sort((a, b) => a.localeCompare(b));
  if (uniqueDlls.length === 0) return { built: 0, skipped: 0, usedCache: false };

  const stubGenProj = path.join(
    repoRoot,
    "src",
    "NUnity.StubGen",
    "NUnity.StubGen.csproj",
  );
  const stubGenDll = path.join(
    repoRoot,
    "src",
    "NUnity.StubGen",
    "bin",
    config,
    "net8.0",
    "NUnity.StubGen.dll",
  );
  const nunityDll = path.join(
    repoRoot,
    "src",
    "NUnity.StubGen",
    "bin",
    config,
    "net8.0",
    "NUnity.dll",
  );
  if (!fs.existsSync(stubGenProj)) {
    return { built: 0, skipped: 0, usedCache: false };
  }

  fs.mkdirSync(cacheDir, { recursive: true });

  // Build NUnity.StubGen once if missing
  if (!fs.existsSync(stubGenDll)) {
    const buildArgs = [
      "build",
      stubGenProj,
      "--nologo",
      "-c",
      config,
      "-clp:ErrorsOnly",
    ];
    if (noRestore || canSkipRestore([stubGenProj])) {
      buildArgs.push("--no-restore");
    }
    const buildRes = spawnSync(dotnetExe, buildArgs, { env, stdio: "inherit" });
    if (buildRes.status !== 0) {
      throw new Error(
        `Build for NUnity.StubGen (${config}) failed with exit code ${buildRes.status ?? 1}.`,
      );
    }
  }

  const stubGenStamp = `${getFileStamp(stubGenDll)}|${getFileStamp(nunityDll)}`;
  let built = 0;
  let skipped = 0;

  for (const dllName of uniqueDlls) {
    const inputPath = path.join(managedDataPath, dllName);
    if (!fs.existsSync(inputPath)) continue;
    const outputPath = path.join(cacheDir, dllName);
    const stampPath = path.join(cacheDir, `${dllName}.stamp`);
    const expectedStamp = `${getFileStamp(inputPath)}|${stubGenStamp}`;

    if (fs.existsSync(outputPath) && fs.existsSync(stampPath)) {
      try {
        if (fs.readFileSync(stampPath, "utf8").trim() === expectedStamp) {
          skipped++;
          continue;
        }
      } catch {
        // Regenerate on read failure
      }
    }

    const tmpOut = `${outputPath}.${process.pid}.tmp`;
    const runRes = spawnSync(dotnetExe, [stubGenDll, inputPath, tmpOut], {
      env,
      stdio: "inherit",
    });
    if (runRes.status !== 0) {
      try {
        fs.rmSync(tmpOut, { force: true });
      } catch {
        // Ignore cleanup errors
      }
      throw new Error(
        `NUnity.StubGen failed for '${dllName}' with exit code ${runRes.status ?? 1}.`,
      );
    }
    fs.renameSync(tmpOut, outputPath);
    fs.writeFileSync(stampPath, expectedStamp, "utf8");
    built++;
  }

  return { built, skipped, usedCache: true };
}

export function computeProjectCacheKey({
  projFull,
  config,
  extraDefines = [],
  managedDataPath,
  repoRoot,
  coverageRunsettingsPath = "",
}) {
  const hash = crypto.createHash("sha256");
  hash.update(`schema:${TEST_CACHE_SCHEMA_VERSION}\n`);
  hash.update(`config:${config}\n`);
  hash.update(`defines:${[...extraDefines].sort().join(";")}\n`);

  const seen = new Set();
  getProjectRefClosure(projFull, seen);
  const projectDirs = [...new Set([...seen].map((p) => path.dirname(p)))].sort(
    (a, b) => a.localeCompare(b),
  );

  const inputFiles = new Set();
  for (const dir of projectDirs) {
    for (const f of walkProjectInputFiles(dir)) {
      inputFiles.add(f);
    }
  }
  const sharedMeta = [
    path.join(repoRoot, "tests", "Directory.Build.props"),
    path.join(repoRoot, "tests", "Directory.Build.targets"),
    coverageRunsettingsPath,
  ];
  for (const mf of sharedMeta) {
    if (mf && fs.existsSync(mf)) inputFiles.add(mf);
  }

  const sortedFiles = [...inputFiles].sort((a, b) =>
    a.toLowerCase().localeCompare(b.toLowerCase()),
  );
  for (const file of sortedFiles) {
    const rel = convertToRepoRelativePath(file, repoRoot);
    hash.update(`f:${rel}\n`);
    try {
      const content = fs.readFileSync(file);
      hash.update(content);
    } catch {
      hash.update("<unreadable>");
    }
    hash.update("\n");
  }

  // Stamp managed game/dependency DLLs via stat (fast, no multi-MB reads)
  for (const libDir of [managedDataPath, path.join(repoRoot, "dependencies")]) {
    if (!libDir || !fs.existsSync(libDir)) continue;
    let entries;
    try {
      entries = fs
        .readdirSync(libDir, { withFileTypes: true })
        .filter((e) => e.isFile() && e.name.toLowerCase().endsWith(".dll"))
        .sort((a, b) => a.name.toLowerCase().localeCompare(b.name.toLowerCase()));
    } catch {
      continue;
    }
    for (const entry of entries) {
      const full = path.join(libDir, entry.name);
      hash.update(`dll:${entry.name}=${getFileStamp(full)}\n`);
    }
  }

  return hash.digest("hex");
}

function getCacheEntryPaths(cacheDir, projBase, config) {
  const safeName = `${projBase}-${config}`.replace(/[^A-Za-z0-9._-]/g, "_");
  return {
    covDir: path.join(cacheDir, `${safeName}-cov`),
    metaPath: path.join(cacheDir, `${safeName}.json`),
  };
}

export function readTestCacheEntry(
  cacheDir,
  projBase,
  config,
  cacheKey,
  { requireCoverage = false } = {},
) {
  const { metaPath } = getCacheEntryPaths(cacheDir, projBase, config);
  if (!fs.existsSync(metaPath)) return { coverageFiles: [], hit: false };
  let entry;
  try {
    entry = JSON.parse(fs.readFileSync(metaPath, "utf8"));
  } catch {
    return { coverageFiles: [], hit: false };
  }
  if (!entry || entry.key !== cacheKey || entry.passed !== true) {
    return { coverageFiles: [], hit: false };
  }
  const files = Array.isArray(entry.coverageFiles) ? entry.coverageFiles : [];
  if (requireCoverage) {
    if (files.length === 0 || !files.every((f) => fs.existsSync(f))) {
      return { coverageFiles: [], hit: false };
    }
  }
  return { coverageFiles: files, hit: true };
}

export function writeTestCacheEntry(
  cacheDir,
  projBase,
  config,
  cacheKey,
  { coverageXmlPaths = [] } = {},
) {
  fs.mkdirSync(cacheDir, { recursive: true });
  const { covDir, metaPath } = getCacheEntryPaths(cacheDir, projBase, config);

  const savedCov = [];
  if (coverageXmlPaths.length > 0) {
    fs.rmSync(covDir, { force: true, recursive: true });
    fs.mkdirSync(covDir, { recursive: true });
    for (let i = 0; i < coverageXmlPaths.length; i++) {
      const src = coverageXmlPaths[i];
      if (!fs.existsSync(src)) continue;
      const dest = path.join(covDir, `coverage-${i}.cobertura.xml`);
      fs.copyFileSync(src, dest);
      savedCov.push(dest);
    }
  }

  const tmpMeta = `${metaPath}.${process.pid}.tmp`;
  fs.writeFileSync(
    tmpMeta,
    JSON.stringify({
      cachedAt: Date.now(),
      config,
      coverageFiles: savedCov,
      key: cacheKey,
      passed: true,
      projBase,
    }),
    "utf8",
  );
  fs.renameSync(tmpMeta, metaPath);
}

export function computeShardCount({ testClassCount, cpuCount }) {
  const cpus = Math.max(1, Number(cpuCount) || 1);
  if (cpus <= 1 || testClassCount < 10) return 1;
  const maxShards = Math.min(cpus, 16);
  return Math.min(maxShards, Math.max(2, Math.floor(testClassCount / 3)));
}

export function buildProjectsInParallel({
  dotnetExe,
  projPaths,
  config,
  slnDirProp,
  managedProp,
  extraDefinesProp = "",
  stubbedUnityCacheDir = "",
  noRestore = false,
  showBuildWarnings = false,
  traversalDir,
  env = process.env,
}) {
  if (!projPaths || projPaths.length === 0) return;

  const skipRestore = noRestore || canSkipRestore(projPaths);
  const commonArgs = [
    "--nologo",
    "-c",
    config,
    "-m",
    `-p:SolutionDir=${slnDirProp}`,
    `-p:BepInExPath=${managedProp}`,
    `-p:ManagedDataPath=${managedProp}`,
    "-p:DebugType=portable",
  ];
  if (stubbedUnityCacheDir) {
    const cacheProp = stubbedUnityCacheDir
      .replace(/\\/g, "/")
      .replace(/\/+$/, "");
    commonArgs.push(`-p:StubbedUnityCacheDir=${cacheProp}`);
  }
  if (extraDefinesProp) {
    commonArgs.push(`-p:ExtraDefineConstants=${extraDefinesProp}`);
    commonArgs.push("--no-incremental");
  }
  if (!showBuildWarnings) commonArgs.push("-clp:ErrorsOnly");

  let targetProj;
  let tempProjPath = "";
  let tempSlnPath = "";
  try {
    if (projPaths.length === 1) {
      targetProj = projPaths[0];
      if (skipRestore) commonArgs.push("--no-restore");
    } else {
      fs.mkdirSync(traversalDir, { recursive: true });
      if (!skipRestore) {
        tempSlnPath = path.join(
          traversalDir,
          `batch-restore-${config}-${process.pid}.sln`,
        );
        const usedNames = new Set();
        const projectEntries = projPaths.map((p, idx) => {
          const baseName = path.basename(p, path.extname(p));
          let projName = baseName;
          let suffix = 1;
          while (usedNames.has(projName.toLowerCase())) {
            projName = `${baseName}_${suffix++}`;
          }
          usedNames.add(projName.toLowerCase());
          const guid = `{00000000-0000-0000-0000-${String(idx + 1).padStart(12, "0")}}`;
          return { guid, projName, projPath: path.resolve(p) };
        });
        const slnProjects = projectEntries
          .map(
            (e) =>
              `Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "${e.projName}", "${e.projPath}", "${e.guid}"\nEndProject`,
          )
          .join("\n");
        const slnConfigs = projectEntries
          .map(
            (e) =>
              `\t\t${e.guid}.${config}|Any CPU.ActiveCfg = ${config}|Any CPU\n\t\t${e.guid}.${config}|Any CPU.Build.0 = ${config}|Any CPU`,
          )
          .join("\n");
        const slnContent = [
          "",
          "Microsoft Visual Studio Solution File, Format Version 12.00",
          "# Visual Studio Version 17",
          slnProjects,
          "Global",
          "\tGlobalSection(SolutionConfigurationPlatforms) = preSolution",
          `\t\t${config}|Any CPU = ${config}|Any CPU`,
          "\tEndGlobalSection",
          "\tGlobalSection(ProjectConfigurationPlatforms) = postSolution",
          slnConfigs,
          "\tEndGlobalSection",
          "EndGlobal",
          "",
        ].join("\n");
        fs.writeFileSync(tempSlnPath, slnContent, "utf8");

        const restoreRes = spawnSync(
          dotnetExe,
          [
            "restore",
            tempSlnPath,
            "--nologo",
            `-p:Configuration=${config}`,
            `-p:SolutionDir=${slnDirProp}`,
            `-p:BepInExPath=${managedProp}`,
            `-p:ManagedDataPath=${managedProp}`,
          ],
          {
            env,
            stdio: "inherit",
          },
        );
        if (restoreRes.status !== 0) {
          throw new Error(
            `Restore for ${projPaths.length} test project(s) (${config}) failed with exit code ${restoreRes.status ?? 1}.`,
          );
        }
      }

      tempProjPath = path.join(
        traversalDir,
        `batch-build-${config}-${process.pid}.proj`,
      );
      const items = projPaths
        .map((p) => `    <TestProject Include="${p.replace(/&/g, "&amp;")}" />`)
        .join("\n");
      const xml = `<Project>\n  <ItemGroup>\n${items}\n  </ItemGroup>\n  <Target Name="Build">\n    <MSBuild Projects="@(TestProject)" Targets="Build" BuildInParallel="true" />\n  </Target>\n</Project>\n`;
      fs.writeFileSync(tempProjPath, xml, "utf8");
      targetProj = tempProjPath;
      commonArgs.push("--no-restore");
    }

    const res = spawnSync(dotnetExe, ["build", targetProj, ...commonArgs], {
      env,
      stdio: "inherit",
    });
    if (res.status !== 0) {
      throw new Error(
        `Build for ${projPaths.length} test project(s) (${config}) failed with exit code ${res.status ?? 1}.`,
      );
    }
  } finally {
    for (const tmp of [tempSlnPath, tempProjPath]) {
      if (tmp && fs.existsSync(tmp)) {
        try {
          fs.rmSync(tmp, { force: true });
        } catch {
          // Ignore cleanup errors
        }
      }
    }
  }
}

export function resolveCoverletAdapterPath(projDir) {
  if (!projDir) return "";
  const assetsPath = path.join(projDir, "obj", "project.assets.json");
  if (!fs.existsSync(assetsPath)) return "";
  try {
    const assets = JSON.parse(fs.readFileSync(assetsPath, "utf8"));
    const libs = assets?.libraries || {};
    let coverletLib = null;
    for (const [key, val] of Object.entries(libs)) {
      if (key.toLowerCase().startsWith("coverlet.collector/")) {
        coverletLib = val;
        break;
      }
    }
    if (!coverletLib?.path) return "";
    const pkgFolders = assets?.packageFolders
      ? Object.keys(assets.packageFolders)
      : [];
    const nugetRoot =
      assets?.project?.restore?.packagesPath ||
      pkgFolders[0] ||
      process.env.NUGET_PACKAGES ||
      path.join(os.homedir(), ".nuget", "packages");
    for (const sub of ["build/netstandard2.0", "build/netstandard1.0"]) {
      const candidate = path.join(nugetRoot, coverletLib.path, sub);
      if (fs.existsSync(path.join(candidate, "coverlet.collector.dll"))) {
        return candidate;
      }
    }
  } catch {
    return "";
  }
  return "";
}

export function buildTestInvocationArgs({
  projFull,
  projBase,
  config,
  slnDirProp,
  managedProp,
  extraDefinesProp = "",
  shadowBinDir = "",
  useShadowBin = false,
  filter = "",
  noCoverage = false,
  runsettings = "",
  resultsDir = "",
  verbose = false,
  isCi = false,
}) {
  const shadowDll =
    useShadowBin && shadowBinDir
      ? path.join(shadowBinDir, `${projBase}.dll`)
      : "";
  const coverletAdapterPath =
    !noCoverage && shadowDll && projFull
      ? resolveCoverletAdapterPath(path.dirname(projFull))
      : "";
  const canRunVstest =
    Boolean(shadowDll && fs.existsSync(shadowDll)) &&
    (noCoverage || Boolean(coverletAdapterPath));

  if (canRunVstest) {
    const args = ["vstest", shadowDll];
    const adapterPaths = [shadowBinDir, coverletAdapterPath].filter(Boolean);
    if (adapterPaths.length > 0) {
      args.push(`--TestAdapterPath:${adapterPaths.join(";")}`);
    }
    if (filter?.trim()) {
      args.push(`--TestCaseFilter:${filter}`);
    }
    if (!noCoverage) {
      args.push("--collect:XPlat Code Coverage");
      if (runsettings && fs.existsSync(runsettings)) {
        args.push(`--settings:${runsettings}`);
      }
      if (resultsDir) {
        args.push(`--ResultsDirectory:${resultsDir}`);
      }
    }
    if (verbose || isCi) {
      args.push("--logger:console;verbosity=normal");
    }
    return { args, mode: "vstest" };
  }

  const args = [
    "test",
    projFull,
    "--no-build",
    "--nologo",
    "-c",
    config,
    `-p:SolutionDir=${slnDirProp}`,
    `-p:BepInExPath=${managedProp}`,
    `-p:ManagedDataPath=${managedProp}`,
  ];
  if (extraDefinesProp) {
    args.push(`-p:ExtraDefineConstants=${extraDefinesProp}`);
  }
  if (useShadowBin && shadowBinDir) {
    const shadowBinDirProp = `${shadowBinDir.replace(/\\/g, "/").replace(/\/+$/, "")}/`;
    args.push(`-p:OutDir=${shadowBinDirProp}`);
  }
  if (verbose || isCi) {
    args.push("--logger", "console;verbosity=normal");
  }
  if (filter?.trim()) {
    args.push("--filter", filter);
  }
  if (!noCoverage) {
    args.push("--collect:XPlat Code Coverage");
    if (runsettings && fs.existsSync(runsettings)) {
      args.push("--settings", runsettings);
    }
    if (resultsDir) {
      args.push("--results-directory", resultsDir);
    }
  }
  return { args, mode: "test" };
}

// --- Main Execution ---

export function main(argv = process.argv.slice(2), repoRootOverride = null) {
  const opts = parseArgs(argv);
  const repoRoot = repoRootOverride || getRepoRoot(__dirname);
  const testsRoot = path.join(repoRoot, "tests");
  const configPath =
    opts.configPath || path.join(testsRoot, "test-coverage.json");
  const isDefaultResultsDir = !opts.resultsDir;
  const resultsDir = opts.resultsDir
    ? opts.resultsDir
    : path.join(
      testsRoot,
      ".results",
      `run-${process.pid}-${Date.now()}`,
    );
  const failuresFilePath = isDefaultResultsDir
    ? path.join(testsRoot, ".results", "last-failures.txt")
    : path.join(resultsDir, "failures.txt");
  const managedDataPath = opts.managedDataPath || path.join(repoRoot, "libs");

  // Load coverage policy config
  const policy = {
    enforceChangedFilesMin: true,
    enforceGlobalMin: false,
    excludePatterns: [],
    includePatterns: [],
    minLineCoverage: 90.0,
    targetLineCoverage: 95.0,
  };
  if (fs.existsSync(configPath) && fs.statSync(configPath).isFile()) {
    const loaded = JSON.parse(fs.readFileSync(configPath, "utf8"));
    if (loaded.minLineCoverage !== undefined)
      policy.minLineCoverage = Number(loaded.minLineCoverage);
    if (loaded.targetLineCoverage !== undefined)
      policy.targetLineCoverage = Number(loaded.targetLineCoverage);
    if (loaded.enforceGlobalMin !== undefined)
      policy.enforceGlobalMin = Boolean(loaded.enforceGlobalMin);
    if (loaded.enforceChangedFilesMin !== undefined)
      policy.enforceChangedFilesMin = Boolean(loaded.enforceChangedFilesMin);
    if (Array.isArray(loaded.includePatterns))
      policy.includePatterns = loaded.includePatterns;
    if (Array.isArray(loaded.excludePatterns))
      policy.excludePatterns = loaded.excludePatterns;
  }

  const effMin =
    opts.minCoverage >= 0 ? opts.minCoverage : policy.minLineCoverage;
  const effTarget =
    opts.targetCoverage >= 0 ? opts.targetCoverage : policy.targetLineCoverage;
  const effEnforceGlobal = opts.enforceGlobal || policy.enforceGlobalMin;
  const effEnforceChanged =
    opts.changedOnly ||
    Boolean(opts.baseRef?.trim()) ||
    policy.enforceChangedFilesMin;

  // Discover test projects under tests/
  const allTestProjects = walkFiles(testsRoot, (_full, name) =>
    name.toLowerCase().endsWith(".tests.csproj"),
  ).sort((a, b) => a.localeCompare(b));

  let projectFilter = opts.project;
  let scopePath = "";
  let testProjects = [...allTestProjects];

  if (projectFilter?.trim()) {
    if (/[\\/]/.test(projectFilter)) {
      const candidate = path.isAbsolute(projectFilter)
        ? projectFilter
        : path.join(repoRoot, projectFilter);
      if (fs.existsSync(candidate)) {
        scopePath = fs.realpathSync(candidate);
      }
      const segments = projectFilter
        .replace(/\\/g, "/")
        .split("/")
        .filter((s) => s && s !== "." && s !== "..");
      const rootIdx = segments.findIndex((s) => s === "src" || s === "tests");
      if (rootIdx >= 0 && rootIdx + 1 < segments.length) {
        projectFilter = segments[rootIdx + 1];
      } else if (segments.length > 0) {
        projectFilter = segments[segments.length - 1];
      }
      projectFilter = projectFilter.replace(/\.Tests(\.csproj)?$/i, "");
    }

    const filterLower = projectFilter.toLowerCase();
    testProjects = testProjects.filter((p) => {
      const baseName = path.basename(p, path.extname(p)).toLowerCase();
      const dirName = path.basename(path.dirname(p)).toLowerCase();
      return baseName.includes(filterLower) || dirName.includes(filterLower);
    });

    if (testProjects.length === 0) {
      // Fallback to test projects that transitively reference <projectFilter>.csproj
      testProjects = allTestProjects.filter((p) => {
        const seen = new Set();
        getProjectRefClosure(p, seen);
        for (const ref of seen) {
          if (
            path.basename(ref, path.extname(ref)).toLowerCase() === filterLower
          ) {
            return true;
          }
        }
        return false;
      });
    }
  }

  if (testProjects.length === 0) {
    throw new Error(
      `No *.Tests.csproj projects found under '${testsRoot}' (filter: '${projectFilter}').`,
    );
  }
  // Ensure deterministic project execution order across local and CI environments
  testProjects.sort((a, b) =>
    path.basename(a).toLowerCase().localeCompare(path.basename(b).toLowerCase()),
  );

  // Clean previous results directory (only when caller passed an explicit dir)
  if (!isDefaultResultsDir && fs.existsSync(resultsDir)) {
    fs.rmSync(resultsDir, { force: true, recursive: true });
  } else if (isDefaultResultsDir) {
    cleanupOrphanedRunDirs(path.join(testsRoot, ".results"));
  }
  fs.mkdirSync(resultsDir, { recursive: true });

  const cleanupCurrentRun = () => {
    if (isDefaultResultsDir && fs.existsSync(resultsDir)) {
      try {
        fs.rmSync(resultsDir, { force: true, recursive: true });
      } catch {
        // Ignore cleanup errors (e.g., transient antivirus/indexer handles on Windows)
      }
    }
  };
  const onSignal = (sig) => {
    cleanupCurrentRun();
    process.exit(sig === "SIGINT" ? 130 : 143);
  };
  if (isDefaultResultsDir) {
    process.once("SIGINT", onSignal);
    process.once("SIGTERM", onSignal);
  }

  const dotnetExe = resolveDotnetExe();
  const runsettings = path.join(testsRoot, "coverlet.runsettings");
  const buildLockPath = path.join(testsRoot, ".results", ".build.lock");
  const cacheRoot = path.join(testsRoot, ".cache");
  const testCacheDir = path.join(cacheRoot, "results");
  const useCache = !opts.noCache && !opts.filter?.trim() && !scopePath;
  const isCiEnv =
    process.env.CI === "true" || process.env.GITHUB_ACTIONS === "true";

  const configurations =
    opts.configurations && opts.configurations.length > 0
      ? opts.configurations
      : resolveConfigurations(opts.configuration);
  const extraDefines = opts.defineConstants ?? [];
  const extraDefinesProp = extraDefines.join(";");
  const definesSuffix =
    extraDefines.length > 0 ? ` [defines: ${extraDefines.join(", ")}]` : "";
  const slnDirProp = `${repoRoot.replace(/\\/g, "/").replace(/\/+$/, "")}/`;
  const managedProp = managedDataPath.replace(/\\/g, "/").replace(/\/+$/, "");
  const dotnetEnv = {
    ...process.env,
    VALHEIM_MANAGED_DATA_PATH: managedDataPath,
  };
  const dotnetTestEnv = {
    ...dotnetEnv,
    DOTNET_TieredCompilation: process.env.DOTNET_TieredCompilation ?? "1",
    DOTNET_TC_QuickJit: process.env.DOTNET_TC_QuickJit ?? "1",
    DOTNET_TC_QuickJitForLoops: process.env.DOTNET_TC_QuickJitForLoops ?? "1",
    DOTNET_TC_CallCountThreshold: process.env.DOTNET_TC_CallCountThreshold ?? "2147483647",
    DOTNET_TieredPGO: process.env.DOTNET_TieredPGO ?? "0",
  };

  let anyTestsExecuted = false;
  let scopeIsTestPath = false;

  try {
    for (const config of configurations) {
      writeLine(
        `Running ${testProjects.length} test project(s) with ${dotnetExe} (${config})${definesSuffix}...`,
        "cyan",
      );

      // Phase 1: Resolve filters & check dependency-aware cache
      const dirtyEntries = [];
      let cacheHits = 0;

      for (const projFull of testProjects) {
        const projBase = path.basename(projFull, path.extname(projFull));
        const projDir = path.dirname(projFull);
        let effectiveFilter = opts.filter;

        if (scopePath && !opts.filter.trim()) {
          const resolved = resolvePathTestFilter(scopePath, repoRoot, projDir);
          if (resolved.IsTestPath) scopeIsTestPath = true;
          if (!resolved.Filter) {
            const scopeRelDisplay = convertToRepoRelativePath(
              scopePath,
              repoRoot,
            );
            writeLine(
              `  -> ${projBase}: no matching tests found for '${scopeRelDisplay}'`,
              "yellow",
            );
            continue;
          }
          effectiveFilter = resolved.Filter;
          writeLine(
            `  -> ${projBase} (matched ${resolved.MatchedTestFiles.length} test file(s))`,
            "yellow",
          );
        }

        const projResults =
          configurations.length > 1
            ? path.join(resultsDir, config, projBase)
            : path.join(resultsDir, projBase);
        fs.mkdirSync(projResults, { recursive: true });

        let cacheKey = "";
        if (useCache) {
          cacheKey = computeProjectCacheKey({
            config,
            coverageRunsettingsPath: runsettings,
            extraDefines,
            managedDataPath,
            projFull,
            repoRoot,
          });
          const hit = readTestCacheEntry(
            testCacheDir,
            projBase,
            config,
            cacheKey,
            { requireCoverage: !opts.noCoverage },
          );
          if (hit.hit) {
            for (let i = 0; i < hit.coverageFiles.length; i++) {
              const cachedSubDir = path.join(projResults, `cached-${i}`);
              fs.mkdirSync(cachedSubDir, { recursive: true });
              fs.copyFileSync(
                hit.coverageFiles[i],
                path.join(cachedSubDir, "coverage.cobertura.xml"),
              );
            }
            cacheHits++;
            anyTestsExecuted = true;
            writeLine(`  -> ${projBase} [cached]`, "green");
            continue;
          }
        }

        if (!scopePath || opts.filter.trim()) {
          writeLine(`  -> ${projBase}`, "yellow");
        }
        dirtyEntries.push({
          cacheKey,
          effectiveFilter,
          projBase,
          projDir,
          projFull,
          projResults,
        });
      }

      if (dirtyEntries.length === 0) {
        if (cacheHits > 0) {
          writeLine(
            `All ${cacheHits} test project(s) (${config}) matched cache; skipped build & execution.`,
            "green",
          );
        }
        continue;
      }

      // Phase 2: Warm StubGen cache once, build all dirty projects in parallel, shadow-copy directly per shard
      const testTasks = [];
      const stubbedUnityCacheDir = path.join(
        cacheRoot,
        "stubbed-unity",
        config,
      );
      const allStubDlls = [];
      for (const entry of dirtyEntries) {
        allStubDlls.push(...collectProjectStubbedUnityAssemblies(entry.projFull));
      }

      const cpuCount = Math.max(1, os.cpus().length || 2);

      withBuildLock(buildLockPath, () => {
        if (allStubDlls.length > 0) {
          const stubRes = warmStubbedUnityCache({
            cacheDir: stubbedUnityCacheDir,
            config,
            dotnetExe,
            env: dotnetEnv,
            managedDataPath,
            noRestore: opts.noRestore,
            repoRoot,
            stubDllNames: allStubDlls,
          });
          if (stubRes.built > 0) {
            writeLine(
              `  StubGen cache: generated ${stubRes.built}, reused ${stubRes.skipped}.`,
              "darkGray",
            );
          }
        }

        buildProjectsInParallel({
          config,
          dotnetExe,
          env: dotnetEnv,
          extraDefinesProp,
          managedProp,
          noRestore: opts.noRestore,
          projPaths: dirtyEntries.map((e) => e.projFull),
          showBuildWarnings: opts.showBuildWarnings,
          slnDirProp,
          stubbedUnityCacheDir:
            allStubDlls.length > 0 ? stubbedUnityCacheDir : "",
          traversalDir: resultsDir,
        });

        for (const entry of dirtyEntries) {
          const { effectiveFilter, projBase, projDir, projFull, projResults } =
            entry;
          const srcBinDir = path.join(projDir, "bin", config, "net8.0");
          const hasBuiltDll = fs.existsSync(
            path.join(srcBinDir, `${projBase}.dll`),
          );

          const testClasses =
            !effectiveFilter?.trim() && cpuCount > 1
              ? collectProjectTestClasses(projDir)
              : [];
          const shardCount = computeShardCount({
            cpuCount,
            testClassCount: testClasses.length,
          });

          if (shardCount > 1) {
            const buckets = Array.from({ length: shardCount }, () => []);
            for (let i = 0; i < testClasses.length; i++) {
              buckets[i % shardCount].push(testClasses[i]);
            }
            for (let i = 0; i < buckets.length; i++) {
              const bucket = buckets[i];
              if (bucket.length === 0) continue;
              const shardFilter = bucket
                .map((cls) => `FullyQualifiedName~${cls}`)
                .join("|");
              const shardResults = path.join(projResults, `shard-${i + 1}`);
              fs.mkdirSync(shardResults, { recursive: true });
              const taskTempDir = path.join(shardResults, "tmp");
              fs.mkdirSync(taskTempDir, { recursive: true });
              const shardShadowBinDir = path.join(shardResults, "shadow-bin");
              let useShadowBin = false;
              if (hasBuiltDll) {
                fs.cpSync(srcBinDir, shardShadowBinDir, {
                  force: true,
                  recursive: true,
                });
                useShadowBin = true;
              }
              const { args } = buildTestInvocationArgs({
                config,
                extraDefinesProp,
                filter: shardFilter,
                isCi: isCiEnv,
                managedProp,
                noCoverage: opts.noCoverage,
                projBase,
                projFull,
                resultsDir: shardResults,
                runsettings,
                shadowBinDir: shardShadowBinDir,
                slnDirProp,
                useShadowBin,
                verbose: opts.verbose,
              });
              testTasks.push({
                config,
                projBase: `${projBase} [shard ${i + 1}/${buckets.length}]`,
                tempDir: taskTempDir,
                testArgs: args,
              });
            }
          } else {
            const taskTempDir = path.join(projResults, "tmp");
            fs.mkdirSync(taskTempDir, { recursive: true });
            const shadowBinDir = path.join(projResults, "shadow-bin");
            let useShadowBin = false;
            if (hasBuiltDll) {
              fs.cpSync(srcBinDir, shadowBinDir, {
                force: true,
                recursive: true,
              });
              useShadowBin = true;
            }
            const { args } = buildTestInvocationArgs({
              config,
              extraDefinesProp,
              filter: effectiveFilter,
              isCi: isCiEnv,
              managedProp,
              noCoverage: opts.noCoverage,
              projBase,
              projFull,
              resultsDir: projResults,
              runsettings,
              shadowBinDir,
              slnDirProp,
              useShadowBin,
              verbose: opts.verbose,
            });
            testTasks.push({
              config,
              projBase,
              tempDir: taskTempDir,
              testArgs: args,
            });
          }
        }
      });

      function collectProjectTestClasses(projDir) {
        const classes = new Set();
        const files = walkFiles(projDir, isSourceCsFile);
        const classRegex =
          /\b(?:public|internal)\s+(?:sealed\s+|static\s+)?(?:partial\s+)?class\s+([A-Za-z_]\w*)/g;
        for (const file of files) {
          let content;
          try {
            content = fs.readFileSync(file, "utf8");
          } catch {
            continue;
          }
          if (
            !/\[\s*(?:Test|TestCase|TestCaseSource|TestFixture)\b/.test(content)
          ) {
            continue;
          }
          classRegex.lastIndex = 0;
          let m;
          while ((m = classRegex.exec(content)) !== null) {
            const name = m[1];
            if (!name) continue;
            if (/Tests?$/i.test(name)) {
              classes.add(name);
            }
          }
        }
        return [...classes].sort();
      }

      if (testTasks.length === 1) {
        const { projBase, tempDir, testArgs } = testTasks[0];
        const taskEnv = tempDir
          ? { ...dotnetTestEnv, TEMP: tempDir, TMP: tempDir, TMPDIR: tempDir }
          : dotnetTestEnv;
        const res = spawnSync(dotnetExe, testArgs, {
          env: taskEnv,
          stdio: "inherit",
        });
        if (res.status !== 0) {
          throw new Error(
            `Test project '${projBase}' (${config}) failed with exit code ${res.status ?? 1}.`,
          );
        }
        anyTestsExecuted = true;
      } else if (testTasks.length > 1) {
        const concurrency = Math.max(
          1,
          Math.min(testTasks.length, cpuCount),
        );
        writeLine(
          `Running ${testTasks.length} test task(s) in parallel (concurrency: ${concurrency})...`,
          "cyan",
        );

        const failuresJsonPath = path.join(
          resultsDir,
          `parallel-failures-${config}.json`,
        );
        const runnerScript = `
const fs = require("node:fs");
const { spawn } = require("node:child_process");
const payload = JSON.parse(process.env.VV_TEST_TASKS || "[]");
const dotnetExe = process.env.VV_DOTNET_EXE;
const maxConcurrency = Number(process.env.VV_TEST_CONCURRENCY || "2");
const useColor = process.env.VV_USE_COLOR === "1";
const failuresJsonPath = process.env.VV_FAILURES_JSON || "";
const env = { ...process.env };
delete env.VV_TEST_TASKS;
delete env.VV_DOTNET_EXE;
delete env.VV_TEST_CONCURRENCY;
delete env.VV_USE_COLOR;
delete env.VV_FAILURES_JSON;
if (useColor) {
  env.DOTNET_SYSTEM_CONSOLE_ALLOW_ANSI_COLOR_REDIRECTION = "1";
  env.NO_COLOR = "";
}

const c = (code, s) => (useColor ? "\\x1b[" + code + "m" + s + "\\x1b[0m" : s);
const green = (s) => c("32", s);
const red = (s) => c("31", s);
const yellow = (s) => c("33", s);
const cyan = (s) => c("36", s);

function colorizeOutput(text) {
  if (!useColor || !text) return text;
  return text
    .replace(/(Passed!.*)/g, (m) => green(m))
    .replace(/(Failed!.*|  Failed .*)/g, (m) => red(m))
    .replace(/(No test matches .*)/g, (m) => yellow(m));
}

function parseCounts(text) {
  const m1 = /Failed:\\s*(\\d+),\\s*Passed:\\s*(\\d+),\\s*Skipped:\\s*(\\d+),\\s*Total:\\s*(\\d+)/.exec(text);
  if (m1) {
    return { failed: Number(m1[1]), passed: Number(m1[2]), skipped: Number(m1[3]), total: Number(m1[4]) };
  }
  const t = /Total tests:\\s*(\\d+)/.exec(text);
  if (t) {
    const p = /\\bPassed:\\s*(\\d+)/.exec(text);
    const f = /\\bFailed:\\s*(\\d+)/.exec(text);
    const s = /\\bSkipped:\\s*(\\d+)/.exec(text);
    return {
      failed: f ? Number(f[1]) : 0,
      passed: p ? Number(p[1]) : 0,
      skipped: s ? Number(s[1]) : 0,
      total: Number(t[1]),
    };
  }
  return null;
}

let nextIdx = 0;
let active = 0;
const failures = [];
let totalPassed = 0;
let totalFailed = 0;
let totalSkipped = 0;
let totalTests = 0;

function runNext() {
  while (active < maxConcurrency && nextIdx < payload.length) {
    const task = payload[nextIdx++];
    active++;
    const taskEnv = task.tempDir
      ? { ...env, TEMP: task.tempDir, TMP: task.tempDir, TMPDIR: task.tempDir }
      : env;
    const child = spawn(dotnetExe, task.testArgs, { env: taskEnv, stdio: ["ignore", "pipe", "pipe"] });
    let stdout = "";
    let stderr = "";
    child.stdout.on("data", (d) => { stdout += d.toString(); });
    child.stderr.on("data", (d) => { stderr += d.toString(); });
    child.on("error", (err) => {
      const errText = String(err);
      process.stdout.write("\\n" + cyan("=== " + task.projBase + " (" + task.config + ") ===") + "\\n");
      process.stderr.write(red(errText) + "\\n");
      failures.push({ projBase: task.projBase, config: task.config, code: 1, stdout, stderr: errText });
      active--;
      runNext();
    });
    child.on("close", (code) => {
      const counts = parseCounts(stdout);
      if (counts) {
        totalFailed += counts.failed;
        totalPassed += counts.passed;
        totalSkipped += counts.skipped;
        totalTests += counts.total;
      }
      const headerColor = code !== 0 ? red : cyan;
      process.stdout.write("\\n" + headerColor("=== " + task.projBase + " (" + task.config + ") ===") + "\\n");
      if (stdout) process.stdout.write(colorizeOutput(stdout));
      if (stderr) process.stdout.write(colorizeOutput(stderr));
      if (code !== 0) {
        failures.push({ projBase: task.projBase, config: task.config, code: code ?? 1, stdout, stderr });
      }
      active--;
      runNext();
    });
  }
  if (active === 0 && nextIdx >= payload.length) {
    const summaryLine =
      "\\n=== Total Test Summary (" + payload.length + " shard(s)/project(s)) ===\\n" +
      "  Failed: " + totalFailed + ", Passed: " + totalPassed + ", Skipped: " + totalSkipped + ", Total: " + totalTests + "\\n";
    process.stdout.write(failures.length > 0 ? red(summaryLine) : green(summaryLine));
    if (failures.length > 0) {
      if (failuresJsonPath) {
        try {
          fs.writeFileSync(failuresJsonPath, JSON.stringify(failures), "utf8");
        } catch {
          // Best-effort; parent will still report exit failure
        }
      }
      process.exit(failures[0].code || 1);
    }
    process.exit(0);
  }
}
runNext();
`;
        const parallelRes = spawnSync(process.execPath, ["-e", runnerScript], {
          env: {
            ...dotnetTestEnv,
            VV_DOTNET_EXE: dotnetExe,
            VV_FAILURES_JSON: failuresJsonPath,
            VV_TEST_CONCURRENCY: String(concurrency),
            VV_TEST_TASKS: JSON.stringify(testTasks),
            VV_USE_COLOR: process.stdout.isTTY ? "1" : "0",
          },
          stdio: "inherit",
        });
        if (parallelRes.status !== 0) {
          if (fs.existsSync(failuresJsonPath)) {
            let recorded = [];
            try {
              recorded = JSON.parse(fs.readFileSync(failuresJsonPath, "utf8"));
            } catch {
              recorded = [];
            }
            if (Array.isArray(recorded) && recorded.length > 0) {
              const report = formatFailureReport(recorded);
              writeFailuresReport(failuresFilePath, report);
              writeLine("");
              writeLine(report.trimEnd(), "red");
              writeLine(
                `\nFailure details written to: ${convertToRepoRelativePath(failuresFilePath, repoRoot)}`,
                "yellow",
              );
              for (const f of recorded) {
                process.stderr.write(
                  `VV_TEST_FAILURE:${JSON.stringify({
                    projBase: f.projBase,
                    config: f.config,
                    code: f.code ?? 1,
                  })}\n`,
                );
              }
            }
          }
          throw new Error(
            `One or more test projects (${config}) failed in parallel execution (exit code ${parallelRes.status ?? 1}).`,
          );
        }
        anyTestsExecuted = true;
      }

      // Phase 3: Save passing dirty projects to dependency-aware cache
      if (useCache) {
        for (const entry of dirtyEntries) {
          if (!entry.cacheKey) continue;
          const xmls = opts.noCoverage
            ? []
            : walkFiles(
                entry.projResults,
                (_full, name) =>
                  name.toLowerCase() === "coverage.cobertura.xml",
              );
          writeTestCacheEntry(
            testCacheDir,
            entry.projBase,
            config,
            entry.cacheKey,
            { coverageXmlPaths: xmls },
          );
        }
      }
    }

    clearFailuresReport(failuresFilePath);

    if (opts.noCoverage) {
      writeLine("All tests passed (coverage collection skipped).", "green");
      return;
    }

    // Parse Cobertura XML reports
    const xmlFiles = walkFiles(
      resultsDir,
      (_full, name) => name.toLowerCase() === "coverage.cobertura.xml",
    );
    let coverage;
    if (xmlFiles.length === 0) {
      if (scopePath && !anyTestsExecuted) {
        coverage = {
          Files: new Map(),
          TotalCovered: 0,
          TotalLines: 0,
          TotalPercent: 0.0,
        };
      } else {
        throw new Error(
          `No coverage.cobertura.xml reports were produced in '${resultsDir}'.`,
        );
      }
    } else {
      coverage = parseCoberturaCoverage(xmlFiles, repoRoot);
    }

    writeLine("");
    writeLine("=== C# Line Coverage Summary ===", "cyan");

    let showZero = opts.includeZero;
    let allFiles = [...coverage.Files.values()];

    if (scopePath && !scopeIsTestPath) {
      const scopeRel = convertToRepoRelativePath(scopePath, repoRoot).replace(
        /\/+$/,
        "",
      );
      const scopeRelLower = scopeRel.toLowerCase();
      const scoped = new Map();

      for (const f of allFiles) {
        const rel = f.File.replace(/\\/g, "/");
        const relLower = rel.toLowerCase();
        if (
          relLower === scopeRelLower ||
          relLower.startsWith(`${scopeRelLower}/`)
        ) {
          scoped.set(relLower, f);
        }
      }

      const diskFiles = fs.statSync(scopePath).isFile()
        ? [scopePath]
        : walkFiles(scopePath, isSourceCsFile);

      for (const d of diskFiles) {
        const rel = convertToRepoRelativePath(d, repoRoot);
        const key = rel.toLowerCase();
        if (scoped.has(key)) continue;
        const lines = fs.readFileSync(d, "utf8").split(/\r?\n/);
        const code = lines.filter((l) => {
          const t = l.trim();
          return (
            t && !/^(\{|\}|\};|\/\/.*|using .*|namespace .*|\[.*\])$/.test(t)
          );
        }).length;
        scoped.set(key, {
          CoveredLines: 0,
          File: rel,
          Percent: 0.0,
          TotalLines: code,
          UncoveredRanges: "",
        });
      }

      allFiles = [...scoped.values()];
      showZero = true;
    }

    if (opts.fileFilter?.trim()) {
      const ff = opts.fileFilter.toLowerCase();
      allFiles = allFiles.filter((f) => f.File.toLowerCase().includes(ff));
    }

    const coveredFiles = allFiles
      .filter((f) => f.CoveredLines > 0)
      .sort((a, b) => b.Percent - a.Percent || a.File.localeCompare(b.File));
    const zeroFiles = allFiles
      .filter((f) => f.CoveredLines === 0)
      .sort((a, b) => a.File.localeCompare(b.File));

    const displayFiles =
      showZero || opts.fileFilter?.trim()
        ? [...coveredFiles, ...zeroFiles]
        : coveredFiles;

    if (displayFiles.length > 0) {
      writeLine(
        `  ${"Status".padEnd(6)}  ${"Cover".padStart(7)}  ${"Lines".padStart(11)}  ${"Bar".padEnd(12)}  File`,
        "darkCyan",
      );
      writeLine(`  ${"-".repeat(88)}`, "darkGray");

      const maxRanges = opts.fileFilter?.trim() ? 0 : 8;
      for (const f of displayFiles) {
        const status =
          f.Percent >= effTarget
            ? "PASS"
            : f.Percent >= effMin
              ? "WARN"
              : f.CoveredLines > 0
                ? "LOW "
                : "ZERO";
        const color =
          status === "PASS"
            ? "green"
            : status === "WARN"
              ? "yellow"
              : status === "LOW "
                ? "darkYellow"
                : "darkGray";
        const bar = formatCoverageBar(f.Percent);
        const counts = `${String(f.CoveredLines).padStart(4)}/${String(f.TotalLines).padEnd(4)}`;
        writeLine(
          `  [${status}]  ${f.Percent.toFixed(2).padStart(6)}%  ${counts.padStart(11)}  ${bar}  ${f.File}`,
          color,
        );

        if (opts.coverageDetails && f.CoveredLines > 0 && f.UncoveredRanges) {
          const missedCount = f.TotalLines - f.CoveredLines;
          const rangeText = formatTruncatedRanges(f.UncoveredRanges, maxRanges);
          writeLine(
            `           missed (${missedCount}): ${rangeText}`,
            "darkGray",
          );
        }
      }
    }

    if (
      !scopePath &&
      !opts.includeZero &&
      !opts.fileFilter.trim() &&
      zeroFiles.length > 0
    ) {
      writeLine("");
      writeLine("=== Untested Files Rollup (0.00%) ===", "darkCyan");
      const groups = new Map();
      for (const zf of zeroFiles) {
        const gName = getModuleGroupName(zf.File);
        const g = groups.get(gName) || { count: 0, lines: 0, name: gName };
        g.count++;
        g.lines += zf.TotalLines;
        groups.set(gName, g);
      }
      for (const g of [...groups.values()].sort((a, b) => b.count - a.count)) {
        writeLine(
          `  ${g.name.padEnd(32)} ${String(g.count).padStart(4)} files  (${g.lines.toLocaleString("en-US").padStart(6)} lines)`,
          "darkGray",
        );
      }
      writeLine(
        "  (use -FileFilter <name> to inspect a file, or -IncludeZero to list all 0.00% files)",
        "darkGray",
      );
    }

    if (!scopePath && !opts.fileFilter.trim() && coverage.Files.size > 0) {
      writeLine("");
      writeLine("=== Per-Library Coverage Summary ===", "cyan");
      const groups = new Map();
      for (const item of coverage.Files.values()) {
        const gName = getModuleGroupName(item.File);
        const g = groups.get(gName) || {
          covered: 0,
          name: gName,
          testedFiles: 0,
          total: 0,
          totalFiles: 0,
        };
        g.covered += item.CoveredLines;
        g.total += item.TotalLines;
        g.totalFiles++;
        if (item.CoveredLines > 0) g.testedFiles++;
        groups.set(gName, g);
      }
      const summaries = [...groups.values()]
        .map((g) => ({
          ...g,
          pct:
            g.total > 0
              ? Math.round((g.covered / g.total) * 100.0 * 100) / 100
              : 100.0,
          uncovered: g.total - g.covered,
        }))
        .sort((a, b) => b.pct - a.pct || a.name.localeCompare(b.name));

      for (const ms of summaries) {
        const color =
          ms.pct >= effTarget ? "green" : ms.pct >= 50 ? "yellow" : "red";
        writeLine(
          `  ${ms.name.padEnd(32)} ${ms.pct.toFixed(2).padStart(6)}%  (${ms.covered.toLocaleString("en-US").padStart(6)}/${ms.total.toLocaleString("en-US").padEnd(6)} lines | ${ms.uncovered.toLocaleString("en-US").padStart(6)} uncovered | ${String(ms.testedFiles).padStart(3)}/${String(ms.totalFiles).padEnd(3)} files)`,
          color,
        );
      }
    }

    if (scopePath && !scopeIsTestPath) {
      let sc = 0;
      let st = 0;
      for (const f of allFiles) {
        sc += f.CoveredLines;
        st += f.TotalLines;
      }
      const sp = st > 0 ? (100.0 * sc) / st : 100.0;
      writeLine("");
      writeLine(
        `  SCOPE TOTAL: ${sp.toFixed(2).padStart(6)}% (${sc.toLocaleString("en-US")}/${st.toLocaleString("en-US")} lines across ${allFiles.length} files)`,
        "cyan",
      );
      return;
    }

    writeLine("");
    writeLine(
      `  TOTAL: ${coverage.TotalPercent.toFixed(2).padStart(6)}% (${coverage.TotalCovered.toLocaleString("en-US")}/${coverage.TotalLines.toLocaleString("en-US")} lines across ${coverage.Files.size} files)  [min: ${effMin}% | target: ${effTarget}%]`,
      "cyan",
    );

    // Enforce global threshold if enabled
    if (effEnforceGlobal && coverage.TotalPercent < effMin) {
      throw new Error(
        `Global line coverage ${coverage.TotalPercent.toFixed(2)}% is below the required minimum of ${effMin.toFixed(2)}%.`,
      );
    }

    // Enforce changed-file coverage gate
    if (effEnforceChanged) {
      const explicitBaseRef = opts.baseRef?.trim() || "";
      const isScopedRun = Boolean(opts.filter?.trim() || opts.project?.trim());
      let effectiveBaseRef = explicitBaseRef;
      let autoDetectedBaseRef = false;

      if (!effectiveBaseRef && !opts.uncommittedOnly && !isScopedRun) {
        effectiveBaseRef = resolveDefaultBaseRef(repoRoot);
        autoDetectedBaseRef = Boolean(effectiveBaseRef);
      }

      const changedCs = getGitChangedCsFiles(repoRoot, effectiveBaseRef, {
        includeLocalChanges: true,
      });
      const gate = evaluateChangedFileCoverageGate({
        changedFiles: changedCs,
        coverageByFile: coverage.Files,
        excludePatterns: policy.excludePatterns,
        includePatterns: policy.includePatterns,
        minCoverage: effMin,
        repoRoot,
        targetCoverage: effTarget,
      });

      writeLine("");
      const scopeLabel = explicitBaseRef
        ? `diff vs ${explicitBaseRef} + local changes`
        : autoDetectedBaseRef
          ? `auto diff vs ${effectiveBaseRef} + local changes`
          : "local git changes";
      writeLine(`=== Changed-File Coverage Gate (${scopeLabel}) ===`, "cyan");

      if (!explicitBaseRef && isScopedRun) {
        writeLine(
          "  [NOTE] Scoped/filtered run: branch diff vs origin/main was not evaluated. Run '.\\mod.ps1 test -CI' before committing/pushing.",
          "yellow",
        );
      }

      if (gate.EvaluatedFiles.length === 0) {
        writeLine(
          `  No changed .cs files matched coverage patterns in '${configPath}'.`,
          "darkGray",
        );
      } else {
        for (const ev of gate.EvaluatedFiles) {
          if (ev.Status === "PASS") {
            writeLine(
              `  [PASS] ${ev.Percent.toFixed(2).padStart(6)}% (${ev.CoveredLines}/${ev.TotalLines})  ${ev.File}`,
              "green",
            );
          } else if (ev.Status === "EXCLUDED") {
            writeLine(
              `  [SKIP]  (excluded via [ExcludeFromCodeCoverage])  ${ev.File}`,
              "darkGray",
            );
          } else if (ev.Status === "WARN_BELOW_TARGET") {
            writeLine(
              `  [WARN] ${ev.Percent.toFixed(2).padStart(6)}% (${ev.CoveredLines}/${ev.TotalLines})  ${ev.File}  (meets ${effMin}% min, below ${effTarget}% target)`,
              "yellow",
            );
            if (ev.UncoveredRanges)
              writeLine(
                `         missed: ${formatTruncatedRanges(ev.UncoveredRanges, 10)}`,
                "darkGray",
              );
          } else if (ev.Status === "FAIL_BELOW_MIN") {
            writeLine(
              `  [FAIL] ${ev.Percent.toFixed(2).padStart(6)}% (${ev.CoveredLines}/${ev.TotalLines})  ${ev.File}  (below ${effMin}% minimum!)`,
              "red",
            );
            if (ev.UncoveredRanges)
              writeLine(
                `         missed: ${formatTruncatedRanges(ev.UncoveredRanges, 10)}`,
                "red",
              );
          } else if (ev.Status === "FAIL_UNCOVERED") {
            writeLine(
              `  [FAIL]   0.00% (0/0)  ${ev.File}  (matched coverage pattern but has NO tests!)`,
              "red",
            );
          }
        }
      }

      const exclusionPolicy = evaluateAbusiveCoverageExclusions(
        changedCs,
        repoRoot,
      );
      if (!exclusionPolicy.Passed) {
        writeLine("");
        writeLine(
          "[Coverage Policy Violation] Abusive [ExcludeFromCodeCoverage] usage detected:",
          "red",
        );
        for (const v of exclusionPolicy.Violations) {
          writeLine(`  - ${v}`, "red");
        }
      }

      const unityCSharpPolicy = evaluateUnityCSharpCompatibility(
        changedCs,
        repoRoot,
      );
      if (!unityCSharpPolicy.Passed) {
        writeLine("");
        writeLine(
          "[Unity C# 9.0 Policy Violation] Incompatible C# 10+ syntax detected in Unity-compiled file(s):",
          "red",
        );
        for (const v of unityCSharpPolicy.Violations) {
          writeLine(`  - ${v}`, "red");
        }
      }

      if (!gate.Passed) {
        throw new Error(
          `Changed-file coverage gate failed (${gate.Failures} file(s) below ${effMin}% minimum).`,
        );
      }
      if (!exclusionPolicy.Passed) {
        throw new Error(
          `Coverage exclusion policy failed (${exclusionPolicy.Violations.length} violation(s)).`,
        );
      }
      if (!unityCSharpPolicy.Passed) {
        throw new Error(
          `Unity C# 9.0 compatibility policy failed (${unityCSharpPolicy.Violations.length} violation(s)).`,
        );
      }
      writeLine("Changed-file coverage gate passed.", "green");
    }

    const packagesRegistryPath = path.join(repoRoot, "build", "packages.json");
    if (fs.existsSync(packagesRegistryPath)) {
      const pkgResult = validateRegistryFile(packagesRegistryPath, {
        repoRoot,
        checkFiles: true,
      });
      if (!pkgResult.valid) {
        writeLine("", "red");
        writeLine("[Package Dependency Invariant Violation]:", "red");
        for (const err of pkgResult.errors) {
          writeLine(`  - ${err}`, "red");
        }
        throw new Error(
          `Package dependency validation failed (${pkgResult.errors.length} violation(s)).`,
        );
      }
      writeLine(
        `Package dependency graph valid (${pkgResult.publishTiers.length} publish tiers).`,
        "green",
      );
    }
  } finally {
    if (isDefaultResultsDir) {
      process.off("SIGINT", onSignal);
      process.off("SIGTERM", onSignal);
    }
    cleanupCurrentRun();
  }
}

const isMain = process.argv[1] && path.resolve(process.argv[1]) === __filename;
if (isMain) {
  try {
    main();
  } catch (err) {
    writeLine(
      `ERROR: ${err instanceof Error ? err.message : String(err)}`,
      "red",
    );
    process.exit(1);
  }
}
