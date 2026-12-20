#!/usr/bin/env node
/**
 * Zero-dependency stdio MCP (Model Context Protocol) server for Ollama / local AI agents.
 * Exposes bounded git and repository traversal tools so the model can research changes
 * selectively without overloading its context window.
 *
 * Run:
 *   node scripts/mcp/repo-research-mcp.ts
 */

import readline from "node:readline";
import {
  executeResearchTool,
  RESEARCH_TOOL_DEFINITIONS,
} from "./repo-research-tools.ts";

if (process.argv.includes("--help") || process.argv.includes("-h")) {
  const toolNames = RESEARCH_TOOL_DEFINITIONS.map(
    (t) => `  - ${t.name}: ${t.description}`,
  ).join("\n");
  process.stderr.write(
    `valheim-mods-repo-research (stdio JSON-RPC 2.0 MCP server for Ollama)\n\n` +
      `Usage:\n  node scripts/mcp/repo-research-mcp.ts\n\n` +
      `Tools (${RESEARCH_TOOL_DEFINITIONS.length}):\n${toolNames}\n`,
  );
  process.exit(0);
}

process.stderr.write(
  `[repo-research-mcp] Ready (stdio MCP server, ${RESEARCH_TOOL_DEFINITIONS.length} tools). Waiting for JSON-RPC requests on stdin (Ctrl+C to exit)...\n`,
);

interface JsonRpcRequest {
  jsonrpc: "2.0";
  id?: string | number | null;
  method: string;
  params?: Record<string, unknown>;
}

function sendResponse(id: string | number | null, result: unknown): void {
  const payload = JSON.stringify({ id, jsonrpc: "2.0", result });
  process.stdout.write(`${payload}\n`);
}

function sendError(
  id: string | number | null,
  code: number,
  message: string,
): void {
  const payload = JSON.stringify({
    error: { code, message },
    id,
    jsonrpc: "2.0",
  });
  process.stdout.write(`${payload}\n`);
}

function handleRequest(req: JsonRpcRequest): void {
  const id = req.id ?? null;

  switch (req.method) {
    case "initialize":
      sendResponse(id, {
        capabilities: { tools: {} },
        protocolVersion: "2024-11-05",
        serverInfo: {
          name: "valheim-mods-repo-research",
          version: "1.0.0",
        },
      });
      return;

    case "notifications/initialized":
      return;

    case "tools/list":
      sendResponse(id, {
        tools: RESEARCH_TOOL_DEFINITIONS,
      });
      return;

    case "tools/call": {
      const params = req.params ?? {};
      const toolName = typeof params.name === "string" ? params.name : "";
      const args =
        params.arguments && typeof params.arguments === "object"
          ? (params.arguments as Record<string, unknown>)
          : {};
      if (!toolName) {
        sendError(id, -32602, "Missing tool name.");
        return;
      }
      const text = executeResearchTool(toolName, args);
      sendResponse(id, {
        content: [{ text, type: "text" }],
      });
      return;
    }

    default:
      if (req.id !== undefined) {
        sendError(id, -32601, `Method not found: ${req.method}`);
      }
  }
}

const rl = readline.createInterface({
  crlfDelay: Infinity,
  input: process.stdin,
});

rl.on("line", (line) => {
  const trimmed = line.trim();
  if (!trimmed) return;
  try {
    const req = JSON.parse(trimmed) as JsonRpcRequest;
    handleRequest(req);
  } catch (err) {
    sendError(
      null,
      -32700,
      `Parse error: ${err instanceof Error ? err.message : String(err)}`,
    );
  }
});
