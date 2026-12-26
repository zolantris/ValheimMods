/**
 * Bounded agentic PR research loop over git history/diffs and an optional
 * pre-computed `.pr-risks/latest-map.txt` file. Lets high-capability local
 * models (e.g. qwen4:35b-a3b) inspect arbitrarily large PRs without overflowing
 * `num_ctx`.
 */

import fs from "node:fs";
import { getModuleKeyForPath } from "./ai-diff-fastpath.ts";
import { invokeTieredChat, type TieredChatResult } from "./ai-ollama-tier.ts";
import {
  executeResearchTool,
  RESEARCH_TOOL_DEFINITIONS,
  type ToolDefinition,
} from "./mcp/repo-research-tools.ts";

export interface IndexedMapContent {
  groupLines: string[];
  moduleLines: Map<string, string[]>;
  moduleRiskCounts: Map<string, number>;
  riskLines: string[];
  totalFileLines: number;
}

export interface PrAgentContext {
  mapIndex: IndexedMapContent | null;
}

export interface PrAgentResult {
  findings: string;
  stepsUsed: number;
  toolCalls: string[];
}

export const PR_AGENT_MAP_TOOLS: ToolDefinition[] = [
  {
    description:
      "List every module in the pre-computed per-file map with file count, High/Medium risk count, and compact fast-path group summaries.",
    inputSchema: {
      properties: {},
      type: "object",
    },
    name: "list_map_modules",
  },
  {
    description:
      "Read per-file summary lines for one module from the pre-computed map (supports exact key or substring match).",
    inputSchema: {
      properties: {
        maxLines: {
          description: "Maximum lines to return (default: 60, max: 120).",
          type: "number",
        },
        moduleKey: {
          description:
            'Module key from list_map_modules (e.g. "src/VehicleCore" or "VehicleRails").',
          type: "string",
        },
      },
      required: ["moduleKey"],
      type: "object",
    },
    name: "read_map_module",
  },
  {
    description:
      "List all High/Medium risk lines recorded in the pre-computed per-file map.",
    inputSchema: {
      properties: {},
      type: "object",
    },
    name: "list_map_risks",
  },
];

export function formatFileSummaryCacheAsMap(cachePath: string): string {
  if (!cachePath || !fs.existsSync(cachePath)) return "";
  const byPath = new Map<string, { line: string; ts: number }>();
  try {
    const rawLines = fs.readFileSync(cachePath, "utf8").split(/\r?\n/);
    for (const rawLine of rawLines) {
      const trimmed = rawLine.trim();
      if (!trimmed) continue;
      try {
        const rec = JSON.parse(trimmed) as {
          entry?: { Line?: string; Path?: string };
          ts?: number;
        };
        const filePath =
          typeof rec.entry?.Path === "string" ? rec.entry.Path.trim() : "";
        const line =
          typeof rec.entry?.Line === "string" ? rec.entry.Line.trim() : "";
        if (!filePath || !line) continue;
        const ts = typeof rec.ts === "number" ? rec.ts : 0;
        const prev = byPath.get(filePath);
        if (!prev || ts >= prev.ts) {
          byPath.set(filePath, { line, ts });
        }
      } catch {
        // Ignore malformed JSONL lines
      }
    }
  } catch {
    return "";
  }
  return Array.from(byPath.entries())
    .sort((a, b) => a[0].localeCompare(b[0]))
    .map(([, v]) => v.line)
    .join("\n");
}

export function indexMapContentByModule(mapContent: string): IndexedMapContent {
  const groupLines: string[] = [];
  const moduleLines = new Map<string, string[]>();
  const moduleRiskCounts = new Map<string, number>();
  const riskLines: string[] = [];
  let totalFileLines = 0;

  for (const rawLine of String(mapContent || "").split(/\r?\n/)) {
    const line = rawLine.trim();
    if (!line) continue;

    const isRisk = /Risk \((?:High|Medium)\)/i.test(line);
    if (isRisk) {
      riskLines.push(line);
    }

    const fileMatch = line.match(/^-\s+`([^`]+)`/);
    if (fileMatch) {
      totalFileLines += 1;
      const modKey = getModuleKeyForPath(fileMatch[1]);
      const list = moduleLines.get(modKey);
      if (list) {
        list.push(line);
      } else {
        moduleLines.set(modKey, [line]);
      }
      if (isRisk) {
        moduleRiskCounts.set(modKey, (moduleRiskCounts.get(modKey) ?? 0) + 1);
      }
    } else if (line.startsWith("- ")) {
      groupLines.push(line);
    }
  }

  return {
    groupLines,
    moduleLines,
    moduleRiskCounts,
    riskLines,
    totalFileLines,
  };
}

export function executePrAgentTool(
  name: string,
  rawArgs: Record<string, unknown> = {},
  ctx: PrAgentContext = { mapIndex: null },
): string {
  const mapIndex = ctx.mapIndex;
  if (name === "list_map_modules") {
    if (!mapIndex) return "No pre-computed map is loaded.";
    const mods = Array.from(mapIndex.moduleLines.entries())
      .sort((a, b) => b[1].length - a[1].length)
      .map(([mod, lines]) => {
        const risks = mapIndex.moduleRiskCounts.get(mod) ?? 0;
        return `- ${mod}: ${lines.length} file(s)${risks > 0 ? `, ${risks} High/Medium risk(s)` : ""}`;
      });
    const out: string[] = [
      `Modules (${mods.length}, ${mapIndex.totalFileLines} total file summaries, ${mapIndex.riskLines.length} High/Medium risk(s)):`,
      ...mods,
    ];
    if (mapIndex.groupLines.length > 0) {
      out.push(
        "",
        "Fast-path / pure-move group lines:",
        ...mapIndex.groupLines.slice(0, 30),
      );
    }
    return out.join("\n");
  }

  if (name === "read_map_module") {
    if (!mapIndex) return "No pre-computed map is loaded.";
    const requested =
      typeof rawArgs.moduleKey === "string" ? rawArgs.moduleKey.trim() : "";
    if (!requested) return "Error: moduleKey is required.";
    const maxLines = Math.min(120, Math.max(1, Number(rawArgs.maxLines) || 60));
    let matchedKey = mapIndex.moduleLines.has(requested) ? requested : "";
    if (!matchedKey) {
      const lower = requested.toLowerCase();
      matchedKey =
        Array.from(mapIndex.moduleLines.keys()).find((k) =>
          k.toLowerCase().includes(lower),
        ) ?? "";
    }
    if (!matchedKey) {
      return `Module "${requested}" not found in map.`;
    }
    const lines = mapIndex.moduleLines.get(matchedKey) ?? [];
    const sliced = lines.slice(0, maxLines);
    const suffix =
      lines.length > maxLines
        ? `\n... (${lines.length - maxLines} more lines omitted)`
        : "";
    return `Module ${matchedKey} (${lines.length} file(s)):\n${sliced.join("\n")}${suffix}`;
  }

  if (name === "list_map_risks") {
    if (!mapIndex) return "No pre-computed map is loaded.";
    if (mapIndex.riskLines.length === 0) {
      return "No High/Medium risks recorded in map.";
    }
    return `High/Medium risks (${mapIndex.riskLines.length}):\n${mapIndex.riskLines.join("\n")}`;
  }

  return executeResearchTool(name, rawArgs);
}

export function tryExtractAgentJson(
  text: string,
): Record<string, unknown> | null {
  const cleaned = String(text || "")
    .replace(/<think>[\s\S]*?<\/think>/gi, "")
    .trim();
  if (!cleaned) return null;
  const fenced = cleaned.match(/```(?:json)?\s*([\s\S]*?)```/i);
  const candidate = fenced ? fenced[1].trim() : cleaned;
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

export const PR_AGENT_STEP_SCHEMA: Record<string, unknown> = {
  properties: {
    calls: {
      items: {
        properties: {
          args: { type: "object" },
          tool: { type: "string" },
        },
        required: ["tool", "args"],
        type: "object",
      },
      maxItems: 6,
      type: "array",
    },
    done: { type: "boolean" },
    findings: { type: "string" },
  },
  required: ["done", "calls", "findings"],
  type: "object",
};

export interface AgentToolCall {
  args: Record<string, unknown>;
  tool: string;
}

export interface AgentStepAction {
  calls: AgentToolCall[];
  done: boolean;
  findings: string;
}

function normalizeCallItem(raw: unknown): AgentToolCall | null {
  if (!raw || typeof raw !== "object") return null;
  const rec = raw as Record<string, unknown>;
  const tool = typeof rec.tool === "string" ? rec.tool.trim() : "";
  if (!tool) return null;
  const args =
    rec.args && typeof rec.args === "object" && !Array.isArray(rec.args)
      ? (rec.args as Record<string, unknown>)
      : {};
  return { args, tool };
}

function extractBraceBalancedObjects(text: string): Record<string, unknown>[] {
  const objects: Record<string, unknown>[] = [];
  let depth = 0;
  let start = -1;
  let inString = false;
  let escaped = false;

  for (let i = 0; i < text.length; i += 1) {
    const ch = text[i];
    if (inString) {
      if (escaped) {
        escaped = false;
      } else if (ch === "\\") {
        escaped = true;
      } else if (ch === '"') {
        inString = false;
      }
      continue;
    }
    if (ch === '"') {
      inString = true;
      continue;
    }
    if (ch === "{") {
      if (depth === 0) start = i;
      depth += 1;
    } else if (ch === "}" && depth > 0) {
      depth -= 1;
      if (depth === 0 && start >= 0) {
        try {
          const obj = JSON.parse(text.slice(start, i + 1)) as unknown;
          if (obj && typeof obj === "object" && !Array.isArray(obj)) {
            objects.push(obj as Record<string, unknown>);
          }
        } catch {
          // Skip malformed object slice
        }
        start = -1;
      }
    }
  }

  return objects;
}

export function extractAgentToolCalls(rawText: string): AgentStepAction | null {
  const cleaned = String(rawText || "")
    .replace(/<think>[\s\S]*?<\/think>/gi, "")
    .trim();
  if (!cleaned) return null;

  const single = tryExtractAgentJson(cleaned);
  if (single) {
    if (single.done === true) {
      return {
        calls: [],
        done: true,
        findings:
          typeof single.findings === "string" ? single.findings.trim() : "",
      };
    }
    if (Array.isArray(single.calls)) {
      const calls = single.calls
        .map(normalizeCallItem)
        .filter((c): c is AgentToolCall => c !== null)
        .slice(0, 6);
      if (calls.length > 0) {
        return { calls, done: false, findings: "" };
      }
    }
    const oneCall = normalizeCallItem(single);
    if (oneCall) {
      return { calls: [oneCall], done: false, findings: "" };
    }
  }

  // Recover JSON array responses like [{"tool":"a","args":{}}, ...]
  const fenced = cleaned.match(/```(?:json)?\s*([\s\S]*?)```/i);
  const candidate = fenced ? fenced[1].trim() : cleaned;
  const arrStart = candidate.indexOf("[");
  const arrEnd = candidate.lastIndexOf("]");
  if (arrStart >= 0 && arrEnd > arrStart) {
    try {
      const parsedArr = JSON.parse(
        candidate.slice(arrStart, arrEnd + 1),
      ) as unknown;
      if (Array.isArray(parsedArr)) {
        const calls = parsedArr
          .map(normalizeCallItem)
          .filter((c): c is AgentToolCall => c !== null)
          .slice(0, 6);
        if (calls.length > 0) {
          return { calls, done: false, findings: "" };
        }
      }
    } catch {
      // Fall through to concatenated-object scan
    }
  }

  // Recover multiple concatenated JSON objects like {"tool":"a","args":{}}\n{"tool":"b","args":{}}
  const recoveredCalls = extractBraceBalancedObjects(candidate)
    .map(normalizeCallItem)
    .filter((c): c is AgentToolCall => c !== null)
    .slice(0, 6);
  if (recoveredCalls.length > 0) {
    return { calls: recoveredCalls, done: false, findings: "" };
  }

  return null;
}

export async function runPrResearchAgent(params: {
  baseRef: string;
  commitLines: string[];
  compactedDiffStat: string;
  executeToolFn?: (
    name: string,
    args: Record<string, unknown>,
    ctx: PrAgentContext,
  ) => string;
  invokeChatFn?: (options: {
    jsonSchema?: Record<string, unknown> | null;
    logPrefix: string;
    modelOverride: string;
    profile: "Analysis";
    quietDiscovery?: boolean;
    systemPrompt: string;
    taskDescription: string;
    temperature: number;
    timeoutSec: number;
    userPrompt: string;
    verboseLog: boolean;
  }) => Promise<TieredChatResult>;
  mapContent?: string;
  maxSteps?: number;
  model?: string;
  targetRef: string;
  timeoutSec?: number;
  verbose?: boolean;
}): Promise<PrAgentResult> {
  const {
    baseRef,
    commitLines,
    compactedDiffStat,
    mapContent = "",
    maxSteps = 8,
    model = "",
    targetRef,
    timeoutSec = 180,
    verbose = false,
    invokeChatFn = invokeTieredChat,
    executeToolFn = executePrAgentTool,
  } = params;

  const effectiveMaxSteps = Math.min(20, Math.max(1, maxSteps));
  const mapIndex = mapContent.trim()
    ? indexMapContentByModule(mapContent)
    : null;
  const ctx: PrAgentContext = { mapIndex };
  const tools = mapIndex
    ? [...PR_AGENT_MAP_TOOLS, ...RESEARCH_TOOL_DEFINITIONS]
    : [...RESEARCH_TOOL_DEFINITIONS];

  const toolCatalog = tools
    .map(
      (t) =>
        `- ${t.name}: ${t.description} | args: ${JSON.stringify(t.inputSchema.properties)}`,
    )
    .join("\n");

  const systemPrompt = [
    "You are a senior software engineer investigating a large Pull Request using bounded tools so nothing overflows your context window.",
    "Triage commits, module summaries, and High/Medium risks; drill into specific modules or file diffs only where needed to verify features, prefabs, breaking changes, technical changes, and concrete risks.",
    "You may batch up to 6 tool calls per step (for example, list_map_modules + list_map_risks together, then multiple read_map_module calls in one step).",
    "Available tools:",
    toolCatalog,
    "",
    "Respond with ONLY a single JSON object matching the schema:",
    '1. To call tool(s): {"done": false, "calls": [{"tool": "<tool_name>", "args": { ... }}], "findings": ""}',
    '2. When ready: {"done": true, "calls": [], "findings": "<structured, grounded summary covering User-Facing Feature Groups, New Prefabs, Breaking Changes, Technical Changes, and Verified Risks with exact file paths>"}',
  ].join("\n");

  const commitBlock = commitLines
    .map((line) => `- ${line}`)
    .join("\n")
    .slice(0, 6000);
  const mapHint = mapIndex
    ? `Pre-computed map loaded: ${mapIndex.moduleLines.size} module(s), ${mapIndex.totalFileLines} file summaries, ${mapIndex.riskLines.length} High/Medium risk(s). Start by calling list_map_modules and list_map_risks together.`
    : "No pre-computed map loaded. Use git_commit_files, git_file_diff, search_code, or read_file_range to inspect high-signal files.";

  const scratchpad: string[] = [];
  const toolCalls: string[] = [];
  let stepsUsed = 0;
  let consecutiveParseFailures = 0;
  let formatReminder = "";

  for (let step = 1; step <= effectiveMaxSteps; step += 1) {
    stepsUsed = step;
    const userPrompt = [
      `PR Range: ${baseRef}...${targetRef} | Step ${step}/${effectiveMaxSteps}`,
      mapHint,
      `\nDiff stat (compacted):\n${compactedDiffStat}`,
      `\nCommits (${commitLines.length}):\n${commitBlock}`,
      scratchpad.length > 0
        ? `\nResearch Scratchpad So Far:\n${scratchpad.join("\n\n")}`
        : "",
      formatReminder,
      step === effectiveMaxSteps
        ? '\nFinal step: return {"done": true, "calls": [], "findings": "..."}.'
        : '\nChoose the next tool call(s) or return {"done": true, "calls": [], "findings": "..."}.',
    ]
      .filter(Boolean)
      .join("\n");

    const res = await invokeChatFn({
      jsonSchema: PR_AGENT_STEP_SCHEMA,
      logPrefix: "pr-agent",
      modelOverride: model,
      profile: "Analysis",
      quietDiscovery: step > 1,
      systemPrompt,
      taskDescription: `PR agent step ${step}/${effectiveMaxSteps}`,
      temperature: 0.2,
      timeoutSec,
      userPrompt,
      verboseLog: verbose,
    });

    const action = res?.Content ? extractAgentToolCalls(res.Content) : null;
    if (!action) {
      consecutiveParseFailures += 1;
      if (consecutiveParseFailures === 1 && step < effectiveMaxSteps) {
        process.stderr.write(
          `[pr-agent] Warning: Step ${step}/${effectiveMaxSteps} returned unparseable output; retrying...\n`,
        );
        formatReminder =
          '\nIMPORTANT: Your previous response was not valid JSON matching the schema. Return ONLY {"done": false, "calls": [{"tool": "...", "args": {...}}], "findings": ""} or {"done": true, "calls": [], "findings": "..."}.';
        continue;
      }
      process.stderr.write(
        `[pr-agent] Warning: Step ${step}/${effectiveMaxSteps} returned unparseable output; ending research loop.\n`,
      );
      break;
    }

    consecutiveParseFailures = 0;
    formatReminder = "";

    if (action.done) {
      process.stderr.write(
        `[pr-agent] Research complete (${step}/${effectiveMaxSteps} steps).\n`,
      );
      return {
        findings: action.findings || scratchpad.join("\n\n"),
        stepsUsed,
        toolCalls,
      };
    }

    const stepOutputs: string[] = [];
    for (const call of action.calls) {
      process.stderr.write(
        `[pr-agent] Step ${step}/${effectiveMaxSteps}: ${call.tool}(${JSON.stringify(call.args)})\n`,
      );
      toolCalls.push(call.tool);
      const toolOutput = executeToolFn(call.tool, call.args, ctx);
      stepOutputs.push(
        `#### ${call.tool}(${JSON.stringify(call.args)})\n${toolOutput.slice(0, 3500)}`,
      );
    }
    scratchpad.push(`### Step ${step}\n${stepOutputs.join("\n\n")}`);
  }

  return {
    findings: scratchpad.join("\n\n"),
    stepsUsed,
    toolCalls,
  };
}
