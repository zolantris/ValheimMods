#!/usr/bin/env node
/**
 * Generates a player-friendly narrative changelog / release guide from git commit history
 * and optional rough architect notes using a local Ollama model (via ai-ollama-tier.ts).
 *
 * Usage:
 *   node scripts/ai-changelog.ts --from ValheimRAFT-v5.1.4 --to HEAD --version v6.0.0 [--notes "..."] [--notes-file notes.txt] [--out path.md] [--verbose]
 */

import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { invokeTieredChat } from "./ai-ollama-tier.ts";
import {
  executeResearchTool,
  RESEARCH_TOOL_DEFINITIONS,
} from "./mcp/repo-research-tools.ts";

export interface CliOptions {
  fromRef: string;
  toRef: string;
  version: string;
  notes: string;
  notesFile: string;
  outFile: string;
  research: boolean;
  maxSteps: number;
  verbose: boolean;
  help: boolean;
}

export function printHelp(): void {
  const helpText = `
Usage:
  node scripts/ai-changelog.ts [options]
  .\\scripts\\ai-changelog.ps1 [options]

Options:
  --from <ref>          Starting git tag or commit (e.g. ValheimRAFT-v5.1.4)
  --to <ref>            Ending git ref (default: HEAD)
  --version <label>     Release version label (e.g. v6.0.0)
  --notes <text>        Rough architect notes explaining WHY features were built
  --notes-file <path>   Path to a text/markdown file containing rough architect notes
  --out <path>          Write generated markdown to this file instead of stdout
  --no-research         Skip multi-step git/code research loop (single-pass mode)
  --max-steps <n>       Max research tool calls before writing (default: 6)
  --verbose             Print Ollama tier, research steps, and timing logs to stderr
  --help, -h            Show this help message

Environment variables:
  AI_CHANGELOG_MODEL        Override Ollama model name
  AI_CHANGELOG_TIERS_FILE   Custom Ollama tiers JSON file
  AI_CHANGELOG_TIMEOUT_SEC  Request timeout in seconds (default: 180)
`.trim();
  process.stdout.write(`${helpText}\n`);
}

export function parseArgs(argv: string[]): CliOptions {
  const opts: CliOptions = {
    fromRef: "",
    help: false,
    maxSteps: 6,
    notes: "",
    notesFile: "",
    outFile: "",
    research: true,
    toRef: "HEAD",
    verbose: false,
    version: "v6.x.x",
  };

  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === "--from" || arg === "-From") {
      opts.fromRef = argv[++i] ?? "";
    } else if (arg === "--to" || arg === "-To") {
      opts.toRef = argv[++i] ?? "HEAD";
    } else if (arg === "--version" || arg === "-Version") {
      opts.version = argv[++i] ?? "v6.x.x";
    } else if (arg === "--notes" || arg === "-Notes") {
      opts.notes = argv[++i] ?? "";
    } else if (arg === "--notes-file" || arg === "-NotesFile") {
      opts.notesFile = argv[++i] ?? "";
    } else if (arg === "--out" || arg === "-Out") {
      opts.outFile = argv[++i] ?? "";
    } else if (arg === "--no-research" || arg === "-NoResearch") {
      opts.research = false;
    } else if (arg === "--max-steps" || arg === "-MaxSteps") {
      opts.maxSteps = Math.min(
        15,
        Math.max(1, Number.parseInt(argv[++i] ?? "6", 10) || 6),
      );
    } else if (arg === "--verbose" || arg === "-Verbose") {
      opts.verbose = true;
    } else if (arg === "--help" || arg === "-h" || arg === "-Help") {
      opts.help = true;
    }
  }

  return opts;
}

export function tryExtractJsonObject(
  text: string,
): Record<string, unknown> | null {
  const trimmed = text.trim();
  const fenced = trimmed.match(/```(?:json)?\s*([\s\S]*?)```/i);
  const candidate = fenced ? fenced[1].trim() : trimmed;
  const start = candidate.indexOf("{");
  const end = candidate.lastIndexOf("}");
  if (start < 0 || end <= start) return null;
  try {
    return JSON.parse(candidate.slice(start, end + 1)) as Record<
      string,
      unknown
    >;
  } catch {
    return null;
  }
}

export async function runResearchLoop(params: {
  version: string;
  range: string;
  commitLog: string;
  architectNotes: string;
  maxSteps: number;
  timeoutSec: number;
  tiersFile: string;
  modelOverride: string;
  verbose: boolean;
}): Promise<string> {
  const toolCatalog = RESEARCH_TOOL_DEFINITIONS.map(
    (t) =>
      `- ${t.name}: ${t.description} | args: ${JSON.stringify(t.inputSchema.properties)}`,
  ).join("\n");

  const researchSystemPrompt = [
    "You are a release researcher preparing grounded facts for a Valheim mod changelog.",
    "Inspect the commit list, discard internal noise (formatting, test-only churn, minor refactors, and Unity YAML boilerplate like .asset, .meta, .mat, .prefab), and use the tools below to drill ONLY into player-facing .cs code, configs, UI panels, translations, and icons.",
    "Available tools:",
    toolCatalog,
    "",
    "Respond with ONLY a single JSON object in one of two formats:",
    '1. To call a tool: {"tool": "<tool_name>", "args": { ... }}',
    '2. When you have enough facts: {"done": true, "findings": "<concise bulleted summary of verified player-facing features, bug fixes, and icon paths>"}',
  ].join("\n");

  const scratchpad: string[] = [];

  for (let step = 1; step <= params.maxSteps; step++) {
    const userPrompt = [
      `Release Version: ${params.version} | Git Range: ${params.range} | Step ${step}/${params.maxSteps}`,
      params.architectNotes
        ? `\nArchitect Notes:\n${params.architectNotes}`
        : "",
      `\nCommit Summary:\n${params.commitLog.slice(0, 12000)}`,
      scratchpad.length > 0
        ? `\nResearch Scratchpad So Far:\n${scratchpad.join("\n\n")}`
        : "",
      step === params.maxSteps
        ? '\nThis is your final research step. Return {"done": true, "findings": "..."}.'
        : '\nChoose the next targeted tool call or return {"done": true, "findings": "..."}.',
    ]
      .filter(Boolean)
      .join("\n");

    const res = await invokeTieredChat({
      keepAlive: "2m",
      modelOverride: params.modelOverride,
      systemPrompt: researchSystemPrompt,
      tiersFile: params.tiersFile,
      timeoutSec: params.timeoutSec,
      userPrompt,
      verboseLog: params.verbose,
    });

    const parsed = res?.Content ? tryExtractJsonObject(res.Content) : null;
    if (!parsed) {
      if (params.verbose) {
        process.stderr.write(
          `[ai-changelog] Step ${step}: non-JSON response, ending research loop.\n`,
        );
      }
      break;
    }

    if (parsed.done === true) {
      const findings =
        typeof parsed.findings === "string" ? parsed.findings.trim() : "";
      process.stderr.write(
        `[ai-changelog] Research complete (${step}/${params.maxSteps}).\n`,
      );
      return findings || scratchpad.join("\n\n");
    }

    const toolName = typeof parsed.tool === "string" ? parsed.tool : "";
    const toolArgs =
      parsed.args && typeof parsed.args === "object"
        ? (parsed.args as Record<string, unknown>)
        : {};

    if (!toolName) break;

    process.stderr.write(
      `[ai-changelog] Research step ${step}/${params.maxSteps}: ${toolName}(${JSON.stringify(toolArgs)})\n`,
    );

    const toolOutput = executeResearchTool(toolName, toolArgs);
    scratchpad.push(
      `### Step ${step}: ${toolName}(${JSON.stringify(toolArgs)})\n${toolOutput.slice(0, 4500)}`,
    );
  }

  return scratchpad.join("\n\n");
}

export function runGit(args: string[]): string {
  try {
    return execFileSync("git", args, {
      encoding: "utf8",
      maxBuffer: 50 * 1024 * 1024,
      stdio: ["ignore", "pipe", "ignore"],
    }).trim();
  } catch {
    return "";
  }
}

export async function main(
  argv: string[] = process.argv.slice(2),
): Promise<void> {
  const opts = parseArgs(argv);
  if (opts.help) {
    printHelp();
    process.exit(0);
  }

  const range = opts.fromRef ? `${opts.fromRef}..${opts.toRef}` : opts.toRef;
  const logArgs = opts.fromRef
    ? [
        "log",
        range,
        "--no-merges",
        "--pretty=format:- %ad | %h | %s",
        "--date=short",
      ]
    : [
        "log",
        "-n",
        "40",
        "--no-merges",
        "--pretty=format:- %ad | %h | %s",
        "--date=short",
      ];

  const commitLog = runGit(logArgs);
  if (!commitLog) {
    process.stderr.write(
      `[ai-changelog] No commits found for range "${range}".\n`,
    );
    process.exit(1);
  }

  let architectNotes = opts.notes.trim();
  if (opts.notesFile) {
    const resolvedNotes = path.resolve(opts.notesFile);
    if (!fs.existsSync(resolvedNotes)) {
      process.stderr.write(
        `[ai-changelog] Notes file not found: ${resolvedNotes}\n`,
      );
      process.exit(1);
    }
    const fileNotes = fs.readFileSync(resolvedNotes, "utf8").trim();
    architectNotes = architectNotes
      ? `${architectNotes}\n\n${fileNotes}`
      : fileNotes;
  }

  const systemPrompt = [
    "You are a dedicated Developer Advocate and enthusiastic product storyteller writing an engaging, polished Markdown release showcase and changelog for the Valheim mod ValheimVehicles (ValheimRAFT).",
    "Transform rough architect notes and raw git commits into clear, exciting, player-friendly prose that reads like a major product launch post.",
    "For each major feature, structure the section with:",
    "1. Icon table placeholder or verified GitHub main raw icon links when mentioned.",
    '2. "### Why We Built It" — the real player pain point or architectural motivation.',
    '3. "### What\'s New" — crisp, scannable bullet points explaining gameplay behavior and UI controls.',
    '4. A "> **Media Showcase (Coming Soon):**" callout suggesting specific UI snapshots and short gameplay videos to capture for that feature.',
    'After the major feature sections, ALWAYS include a "## Bug Fixes & Stability Improvements" section summarizing resolved bugs, null-safety/crash fixes, performance improvements, and multiplayer stability fixes from the commit history.',
    "Formatting rules:",
    '- Use standard Markdown and simple HTML tables (<table>, <thead>, <tbody>, <tr>, <th>, <td>, <img src="..." width="64" alt="..."/>) so the in-game MarkdownDocumentParser renders cleanly.',
    "- Avoid raw HTML wrappers like <div> or <details>.",
    "- Do not invent features that are not supported by the architect notes or commit history.",
    "- Output ONLY the Markdown document with no preamble or conversational wrapper.",
  ].join("\n");

  const userPromptParts = [
    `Release Version: ${opts.version}`,
    `Git Range: ${range}`,
  ];

  if (architectNotes) {
    userPromptParts.push(
      `\n## Architect Notes (Why these features were built)\n${architectNotes}`,
    );
  }

  const timeoutSec =
    Number.parseInt(process.env.AI_CHANGELOG_TIMEOUT_SEC || "180", 10) || 180;
  const tiersFile = process.env.AI_CHANGELOG_TIERS_FILE || "";
  const modelOverride = process.env.AI_CHANGELOG_MODEL || "";

  if (opts.research) {
    const researchFindings = await runResearchLoop({
      architectNotes,
      commitLog,
      maxSteps: opts.maxSteps,
      modelOverride,
      range,
      tiersFile,
      timeoutSec,
      verbose: opts.verbose,
      version: opts.version,
    });
    if (researchFindings.trim()) {
      userPromptParts.push(
        `\n## Verified Code & Diff Research Findings\n${researchFindings.slice(0, 16000)}`,
      );
    }
  }

  userPromptParts.push(`\n## Git Commit History\n${commitLog.slice(0, 24000)}`);

  process.stderr.write(
    `[ai-changelog] Writing final ${opts.version} changelog...\n`,
  );

  const result = await invokeTieredChat({
    modelOverride,
    systemPrompt,
    tiersFile,
    timeoutSec,
    userPrompt: userPromptParts.join("\n"),
    verboseLog: opts.verbose,
  });

  if (!result?.Content?.trim()) {
    process.stderr.write(
      "[ai-changelog] Ollama returned an empty response. Ensure Ollama is running.\n",
    );
    process.exit(1);
  }

  const output = `${result.Content.trim()}\n`;
  if (opts.outFile) {
    const resolvedOut = path.resolve(opts.outFile);
    fs.mkdirSync(path.dirname(resolvedOut), { recursive: true });
    fs.writeFileSync(resolvedOut, output, "utf8");
    process.stderr.write(`[ai-changelog] Wrote changelog to ${resolvedOut}\n`);
  } else {
    process.stdout.write(output);
  }
}

const isMain =
  process.argv[1] &&
  path.resolve(process.argv[1]) ===
    path.resolve(fileURLToPath(import.meta.url));

if (isMain) {
  main().catch((err) => {
    process.stderr.write(
      `[ai-changelog] Fatal error: ${err instanceof Error ? err.message : String(err)}\n`,
    );
    process.exit(1);
  });
}
