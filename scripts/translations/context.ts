/**
 * C# translation key binding and multi-line usage snippet indexer.
 */

import fs from "node:fs";
import path from "node:path";

export const IGNORED_DIR_NAMES: ReadonlySet<string> = new Set([
  ".git",
  ".results",
  "bin",
  "obj",
  "shadow-bin",
  "Library",
  "Temp",
  "node_modules",
  "__pycache__",
  ".venv",
  "venv",
  "mod-releases",
]);

export const CSHARP_BINDING_RE =
  /\b([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(?:[A-Za-z0-9_.]*Localize)\s*\([^;]*?\$?([a-zA-Z0-9_]+)/;

const QUOTED_TOKEN_RE = /["']\$?([a-zA-Z0-9_]+)["']/g;

export class KeyUsageContext {
  variable: string | null;
  usages: string[];

  constructor(variable: string | null = null, usages: string[] = []) {
    this.variable = variable;
    this.usages = usages;
  }

  formatHint(): string {
    const parts: string[] = [];
    if (this.variable) {
      parts.push(`C# var: ${this.variable}`);
    }
    if (this.usages.length > 0) {
      parts.push(`usage: ${this.usages.slice(0, 2).join(" | ")}`);
    }
    return parts.join("; ");
  }
}

/**
 * Return a compact multi-line snippet around lineno1Based showing surrounding string assembly.
 */
export function extractCodeWindow(
  lines: readonly string[],
  lineno1Based: number,
  before = 3,
  after = 4,
  maxChars = 450,
): string {
  const idx = lineno1Based - 1;
  const start = Math.max(0, idx - before);
  const end = Math.min(lines.length, idx + after + 1);
  const windowLines = lines
    .slice(start, end)
    .map((line) => line.trimEnd())
    .filter((line) => line.trim().length > 0);
  let snippet = windowLines.join("\n");
  if (snippet.length > maxChars) {
    snippet = `${snippet.slice(0, maxChars).trimEnd()} ...`;
  }
  return snippet;
}

function escapeRegExp(value: string): string {
  return value.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}

function walkCsFiles(dir: string, out: string[]): void {
  let entries: fs.Dirent[];
  try {
    entries = fs.readdirSync(dir, { withFileTypes: true });
  } catch {
    return;
  }
  entries.sort((a, b) => a.name.localeCompare(b.name));
  for (const entry of entries) {
    if (entry.isDirectory()) {
      if (!IGNORED_DIR_NAMES.has(entry.name)) {
        walkCsFiles(path.join(dir, entry.name), out);
      }
    } else if (entry.isFile() && entry.name.endsWith(".cs")) {
      out.push(path.join(dir, entry.name));
    }
  }
}

/**
 * Scan C# files under `root/src` (or `root`) to map each translation key to:
 *   - its bound C# variable name (e.g. `EditMenu = SafeLocalize("$valheim_vehicles_...")`)
 *   - up to `maxUsages` multi-line code snippets showing how the key or variable is used.
 */
export function indexCsharpKeyUsage(
  root: string,
  keys: readonly string[],
  maxUsages = 2,
): Map<string, KeyUsageContext> {
  const keySet = new Set(keys);
  const normalizedToKey = new Map<string, string>();
  for (const k of keySet) {
    normalizedToKey.set(k, k);
    if (k.startsWith("$")) {
      normalizedToKey.set(k.slice(1), k);
    }
  }

  const contexts = new Map<string, KeyUsageContext>();
  for (const k of keySet) {
    contexts.set(k, new KeyUsageContext());
  }

  const srcDir = path.join(root, "src");
  const scanRoot =
    fs.existsSync(srcDir) && fs.statSync(srcDir).isDirectory() ? srcDir : root;

  const csFiles: string[] = [];
  walkCsFiles(scanRoot, csFiles);

  const varToKeys = new Map<string, string[]>();
  const fileLinesCache: Array<[string, string[]]> = [];

  for (const csPath of csFiles) {
    let text: string;
    try {
      text = fs.readFileSync(csPath, "utf8").replace(/^\uFEFF/, "");
    } catch {
      continue;
    }
    const rel = path.relative(root, csPath).split(path.sep).join("/");
    const lines = text.split(/\r?\n/);
    fileLinesCache.push([rel, lines]);

    for (let i = 0; i < lines.length; i++) {
      const lineno = i + 1;
      const line = lines[i];
      const bindingMatch = CSHARP_BINDING_RE.exec(line);
      if (bindingMatch) {
        const varName = bindingMatch[1];
        const rawKey = bindingMatch[2];
        const matchedKey = normalizedToKey.get(rawKey);
        if (matchedKey) {
          const ctx = contexts.get(matchedKey);
          if (ctx) {
            ctx.variable = varName;
          }
          const existing = varToKeys.get(varName);
          if (existing) {
            existing.push(matchedKey);
          } else {
            varToKeys.set(varName, [matchedKey]);
          }
          continue;
        }
      }

      if (
        line.includes("$") ||
        line.includes("Localize") ||
        line.includes('"')
      ) {
        QUOTED_TOKEN_RE.lastIndex = 0;
        for (const match of line.matchAll(QUOTED_TOKEN_RE)) {
          const token = match[1];
          const matchedKey = normalizedToKey.get(token);
          const ctx = matchedKey ? contexts.get(matchedKey) : undefined;
          if (ctx && ctx.usages.length < maxUsages) {
            const snippet = extractCodeWindow(lines, lineno);
            const entry = `${rel}:${lineno}\n${snippet}`;
            if (!ctx.usages.includes(entry)) {
              ctx.usages.push(entry);
            }
          }
        }
      }
    }
  }

  if (varToKeys.size > 0) {
    const varNames = [...varToKeys.keys()].map(escapeRegExp).join("|");
    const varPattern = new RegExp(`\\b(${varNames})\\b`, "g");
    for (const [rel, lines] of fileLinesCache) {
      if (rel.includes("ModTranslations.")) {
        continue;
      }
      for (let i = 0; i < lines.length; i++) {
        const lineno = i + 1;
        const line = lines[i];
        varPattern.lastIndex = 0;
        for (const match of line.matchAll(varPattern)) {
          const varName = match[1];
          const matchedKeys = varToKeys.get(varName);
          if (!matchedKeys) {
            continue;
          }
          const snippet = extractCodeWindow(lines, lineno);
          const entry = `${rel}:${lineno}\n${snippet}`;
          for (const k of matchedKeys) {
            const ctx = contexts.get(k);
            if (
              ctx &&
              ctx.usages.length < maxUsages &&
              !ctx.usages.includes(entry)
            ) {
              ctx.usages.push(entry);
            }
          }
        }
      }
    }
  }

  return contexts;
}
