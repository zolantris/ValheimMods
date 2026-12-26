/**
 * Bounded repository & git traversal tools for Ollama / local AI agents.
 * Prevents context overload by letting the model triage commit summaries,
 * inspect file lists, and drill only into relevant diffs, code, and icons.
 */

import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";

export interface ToolDefinition {
  name: string;
  description: string;
  inputSchema: {
    type: "object";
    properties: Record<string, { type: string; description: string }>;
    required?: string[];
  };
}

function resolveRepoRoot(): string {
  try {
    const out = execFileSync("git", ["rev-parse", "--show-toplevel"], {
      encoding: "utf8",
      stdio: ["ignore", "pipe", "ignore"],
    });
    return (out || "").trim() || process.cwd();
  } catch {
    return process.cwd();
  }
}

export const REPO_ROOT = path.resolve(resolveRepoRoot());

function runGit(args: string[]): string {
  try {
    return execFileSync("git", args, {
      cwd: REPO_ROOT,
      encoding: "utf8",
      maxBuffer: 25 * 1024 * 1024,
      stdio: ["ignore", "pipe", "ignore"],
    }).trim();
  } catch {
    return "";
  }
}

function resolveSafeRepoPath(relativePath: string): string | null {
  if (!relativePath || typeof relativePath !== "string") return null;
  const resolved = path.resolve(REPO_ROOT, relativePath);
  const normalizedRoot = REPO_ROOT.endsWith(path.sep)
    ? REPO_ROOT
    : `${REPO_ROOT}${path.sep}`;
  if (resolved !== REPO_ROOT && !resolved.startsWith(normalizedRoot)) {
    return null;
  }
  return resolved;
}

export const RESEARCH_TOOL_DEFINITIONS: ToolDefinition[] = [
  {
    description:
      "List commits in a git range (date | short hash | subject). Use this first to triage which commits matter for players and discard internal noise.",
    inputSchema: {
      properties: {
        fromRef: {
          description: "Starting git tag/commit (optional).",
          type: "string",
        },
        maxCommits: {
          description: "Maximum commits to return (default: 50, max: 150).",
          type: "number",
        },
        toRef: {
          description: "Ending git ref (default: HEAD).",
          type: "string",
        },
      },
      type: "object",
    },
    name: "git_log_summary",
  },
  {
    description:
      "List files changed in a single commit or range (status + path) without loading full diffs.",
    inputSchema: {
      properties: {
        commitRef: {
          description: "Commit hash or range like A..B.",
          type: "string",
        },
        maxFiles: {
          description: "Maximum file entries to return (default: 80).",
          type: "number",
        },
      },
      required: ["commitRef"],
      type: "object",
    },
    name: "git_commit_files",
  },
  {
    description:
      "Get a bounded git diff for a single file path across a commit or range.",
    inputSchema: {
      properties: {
        filePath: { description: "Repo-relative file path.", type: "string" },
        fromRef: {
          description:
            "Start ref or commit hash (if toRef omitted, shows single commit diff).",
          type: "string",
        },
        maxChars: {
          description: "Max characters to return (default: 4000, max: 12000).",
          type: "number",
        },
        toRef: { description: "End ref (optional).", type: "string" },
      },
      required: ["fromRef", "filePath"],
      type: "object",
    },
    name: "git_file_diff",
  },
  {
    description:
      "Search tracked repository files with git grep (case-insensitive) to find prefabs, configs, UI panels, or translation keys.",
    inputSchema: {
      properties: {
        maxResults: {
          description: "Maximum matching lines (default: 30, max: 100).",
          type: "number",
        },
        pathPrefix: {
          description:
            "Optional repo-relative directory or file path filter (e.g. src/ValheimVehicles).",
          type: "string",
        },
        query: {
          description: "Literal or regex pattern to search for.",
          type: "string",
        },
      },
      required: ["query"],
      type: "object",
    },
    name: "search_code",
  },
  {
    description: "Read a bounded line range from a file inside the repository.",
    inputSchema: {
      properties: {
        endLine: {
          description:
            "1-based inclusive end line (default: startLine + 80, max span 150 lines).",
          type: "number",
        },
        filePath: { description: "Repo-relative file path.", type: "string" },
        startLine: {
          description: "1-based start line (default: 1).",
          type: "number",
        },
      },
      required: ["filePath"],
      type: "object",
    },
    name: "read_file_range",
  },
  {
    description:
      "List locally verified .png icons under ValheimVehicles GeneratedIcons/ and Icons/ matching an optional substring filter.",
    inputSchema: {
      properties: {
        filter: {
          description:
            'Optional case-insensitive substring filter (e.g. "harness", "rail", "storage").',
          type: "string",
        },
      },
      type: "object",
    },
    name: "list_icons",
  },
];

export function executeResearchTool(
  name: string,
  rawArgs: Record<string, unknown> = {},
): string {
  switch (name) {
    case "git_log_summary": {
      const fromRef =
        typeof rawArgs.fromRef === "string" ? rawArgs.fromRef.trim() : "";
      const toRef =
        typeof rawArgs.toRef === "string" && rawArgs.toRef.trim()
          ? rawArgs.toRef.trim()
          : "HEAD";
      const maxCommits = Math.min(
        150,
        Math.max(1, Number(rawArgs.maxCommits) || 50),
      );
      const range = fromRef ? `${fromRef}..${toRef}` : toRef;
      const out = runGit([
        "log",
        range,
        "-n",
        String(maxCommits),
        "--no-merges",
        "--pretty=format:- %ad | %h | %s",
        "--date=short",
      ]);
      return out || `No commits found for range "${range}".`;
    }

    case "git_commit_files": {
      const commitRef =
        typeof rawArgs.commitRef === "string" ? rawArgs.commitRef.trim() : "";
      if (!commitRef) return "Error: commitRef is required.";
      const maxFiles = Math.min(
        200,
        Math.max(1, Number(rawArgs.maxFiles) || 80),
      );
      const args = commitRef.includes("..")
        ? ["diff", "--name-status", commitRef]
        : ["show", "--name-status", "--pretty=format:", commitRef];
      const lines = runGit(args)
        .split(/\r?\n/)
        .map((l) => l.trim())
        .filter(Boolean);
      if (lines.length === 0) return `No files found for "${commitRef}".`;
      const sliced = lines.slice(0, maxFiles);
      const suffix =
        lines.length > maxFiles
          ? `\n... (${lines.length - maxFiles} more files omitted)`
          : "";
      return `${sliced.join("\n")}${suffix}`;
    }

    case "git_file_diff": {
      const fromRef =
        typeof rawArgs.fromRef === "string" ? rawArgs.fromRef.trim() : "";
      const toRef =
        typeof rawArgs.toRef === "string" ? rawArgs.toRef.trim() : "";
      const filePath =
        typeof rawArgs.filePath === "string" ? rawArgs.filePath.trim() : "";
      if (!fromRef || !filePath)
        return "Error: fromRef and filePath are required.";
      const maxChars = Math.min(
        12000,
        Math.max(500, Number(rawArgs.maxChars) || 4000),
      );
      const args = toRef
        ? ["diff", "--no-color", `${fromRef}..${toRef}`, "--", filePath]
        : ["show", "--no-color", "--pretty=format:", fromRef, "--", filePath];
      const diff = runGit(args);
      if (!diff)
        return `No diff found for "${filePath}" in ${toRef ? `${fromRef}..${toRef}` : fromRef}.`;
      return diff.length > maxChars
        ? `${diff.slice(0, maxChars)}\n... (truncated at ${maxChars} chars)`
        : diff;
    }

    case "search_code": {
      const query =
        typeof rawArgs.query === "string" ? rawArgs.query.trim() : "";
      if (!query) return "Error: query is required.";
      const pathPrefix =
        typeof rawArgs.pathPrefix === "string" ? rawArgs.pathPrefix.trim() : "";
      const maxResults = Math.min(
        100,
        Math.max(1, Number(rawArgs.maxResults) || 30),
      );
      const args = ["grep", "-n", "-i", "-m", "5", query];
      if (pathPrefix) {
        args.push("--", pathPrefix);
      }
      const lines = runGit(args).split(/\r?\n/).filter(Boolean);
      if (lines.length === 0) return `No matches for "${query}".`;
      const sliced = lines.slice(0, maxResults);
      const suffix =
        lines.length > maxResults
          ? `\n... (${lines.length - maxResults} more matches omitted)`
          : "";
      return `${sliced.join("\n")}${suffix}`;
    }

    case "read_file_range": {
      const filePath =
        typeof rawArgs.filePath === "string" ? rawArgs.filePath.trim() : "";
      const resolved = resolveSafeRepoPath(filePath);
      if (
        !resolved ||
        !fs.existsSync(resolved) ||
        !fs.statSync(resolved).isFile()
      ) {
        return `Error: File not found or outside repository: "${filePath}".`;
      }
      const startLine = Math.max(1, Number(rawArgs.startLine) || 1);
      const requestedEnd = Number(rawArgs.endLine) || startLine + 80;
      const endLine = Math.min(
        startLine + 149,
        Math.max(startLine, requestedEnd),
      );
      const content = fs.readFileSync(resolved, "utf8").split(/\r?\n/);
      const slice = content.slice(startLine - 1, endLine);
      return slice.map((line, idx) => `${startLine + idx}: ${line}`).join("\n");
    }

    case "list_icons": {
      const filter =
        typeof rawArgs.filter === "string"
          ? rawArgs.filter.trim().toLowerCase()
          : "";
      const dirs = [
        "src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons",
        "src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons",
      ];
      const results: string[] = [];
      for (const relDir of dirs) {
        const absDir = resolveSafeRepoPath(relDir);
        if (!absDir || !fs.existsSync(absDir)) continue;
        for (const entry of fs.readdirSync(absDir)) {
          if (!entry.toLowerCase().endsWith(".png")) continue;
          if (filter && !entry.toLowerCase().includes(filter)) continue;
          results.push(`${relDir}/${entry}`);
        }
      }
      if (results.length === 0) return `No icons found matching "${filter}".`;
      return results.slice(0, 80).join("\n");
    }

    default:
      return `Error: Unknown tool "${name}".`;
  }
}
