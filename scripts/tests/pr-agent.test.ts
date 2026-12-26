import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { afterEach, beforeEach, describe, it, vi } from "vitest";
import type { TieredChatResult } from "../ai-ollama-tier.ts";
import {
  executePrAgentTool,
  extractAgentToolCalls,
  formatFileSummaryCacheAsMap,
  indexMapContentByModule,
  PR_AGENT_STEP_SCHEMA,
  runPrResearchAgent,
  tryExtractAgentJson,
} from "../pr-agent.ts";

let stderrSpy: ReturnType<typeof vi.spyOn>;

beforeEach(() => {
  stderrSpy = vi.spyOn(process.stderr, "write").mockImplementation(() => true);
});

afterEach(() => {
  vi.restoreAllMocks();
});

function makeChatResult(content: string): TieredChatResult {
  return {
    Content: content,
    Error: "",
    Model: "qwen4:35b-a3b",
    RawContent: content,
    Success: true,
    Target: "Mac Studio",
    Tier: "Flagship",
  };
}

describe("pr-agent.ts", () => {
  it("indexes map content by module, fast-path group lines, and High/Medium risks", () => {
    const mapText = [
      "- [refactor] Moved 12 files: src/Old -> src/New (no content changes)",
      "- `src/VehicleCore/Ship.cs` [fix]: Fixed buoyancy | Risk (High) [ApplyBuoyancy]: May NaN on zero mass",
      "- `src/VehicleCore/Hull.cs` [feat]: Added hull tier",
      "- `src/PowerSystem/Grid.cs` [fix]: Fixed relay sync | Risk (Medium) [Sync]: Stale state",
      "",
      "not a bullet",
    ].join("\n");

    const indexed = indexMapContentByModule(mapText);
    assert.equal(indexed.totalFileLines, 3);
    assert.equal(indexed.groupLines.length, 1);
    assert.equal(indexed.riskLines.length, 2);
    assert.equal(indexed.moduleLines.get("src/VehicleCore")?.length, 2);
    assert.equal(indexed.moduleRiskCounts.get("src/VehicleCore"), 1);
    assert.equal(indexed.moduleRiskCounts.get("src/PowerSystem"), 1);
  });

  it("executes map tools (list_map_modules, read_map_module, list_map_risks) cleanly", () => {
    assert.match(
      executePrAgentTool("list_map_modules", {}, { mapIndex: null }),
      /No pre-computed map/,
    );
    assert.match(
      executePrAgentTool(
        "read_map_module",
        { moduleKey: "x" },
        { mapIndex: null },
      ),
      /No pre-computed map/,
    );
    assert.match(
      executePrAgentTool("list_map_risks", {}, { mapIndex: null }),
      /No pre-computed map/,
    );

    const noRiskIndex = indexMapContentByModule(
      "- `src/Mod/A.cs` [feat]: Clean change",
    );
    assert.match(
      executePrAgentTool("list_map_risks", {}, { mapIndex: noRiskIndex }),
      /No High\/Medium risks/,
    );

    const richIndex = indexMapContentByModule(
      [
        "- [chore] Translations synced across 6 non-English locale(s)",
        "- `src/VehicleCore/A.cs` [fix]: Fixed A | Risk (High) [A()]: Crash",
        "- `src/VehicleCore/B.cs` [feat]: Added B",
        "- `src/VehicleCore/C.cs` [feat]: Added C",
      ].join("\n"),
    );
    const modsOut = executePrAgentTool(
      "list_map_modules",
      {},
      { mapIndex: richIndex },
    );
    assert.match(modsOut, /src\/VehicleCore: 3 file\(s\), 1 High\/Medium risk/);
    assert.match(modsOut, /Fast-path \/ pure-move group lines/);

    assert.match(
      executePrAgentTool("read_map_module", {}, { mapIndex: richIndex }),
      /moduleKey is required/,
    );
    assert.match(
      executePrAgentTool(
        "read_map_module",
        { moduleKey: "nonexistent" },
        { mapIndex: richIndex },
      ),
      /not found in map/,
    );

    const exactRead = executePrAgentTool(
      "read_map_module",
      { maxLines: 2, moduleKey: "src/VehicleCore" },
      { mapIndex: richIndex },
    );
    assert.match(exactRead, /Module src\/VehicleCore \(3 file\(s\)\)/);
    assert.match(exactRead, /1 more lines omitted/);

    const subRead = executePrAgentTool(
      "read_map_module",
      { moduleKey: "vehiclecore" },
      { mapIndex: richIndex },
    );
    assert.match(subRead, /Fixed A/);

    const risksOut = executePrAgentTool(
      "list_map_risks",
      {},
      { mapIndex: richIndex },
    );
    assert.match(risksOut, /High\/Medium risks \(1\)/);

    const unknownDelegated = executePrAgentTool(
      "nonexistent_tool",
      {},
      { mapIndex: richIndex },
    );
    assert.match(unknownDelegated, /Unknown tool/);
  });

  it("extracts JSON objects robustly while stripping <think> and fences", () => {
    assert.equal(tryExtractAgentJson(""), null);
    assert.equal(tryExtractAgentJson("plain text"), null);
    assert.equal(tryExtractAgentJson("{bad json}"), null);
    assert.deepEqual(
      tryExtractAgentJson(
        '<think>let me check</think>\n```json\n{"done":true,"findings":"ok"}\n```',
      ),
      { done: true, findings: "ok" },
    );
    assert.deepEqual(
      tryExtractAgentJson('Note: {"tool":"list_map_risks","args":{}}'),
      { args: {}, tool: "list_map_risks" },
    );
  });

  it("runs multi-step tool loop, handles non-JSON exit, empty findings, and max-steps fallback", async () => {
    let call = 0;
    const invokeChatFn = vi.fn(async () => {
      call += 1;
      if (call === 1) {
        return makeChatResult(
          JSON.stringify({ args: {}, tool: "list_map_modules" }),
        );
      }
      if (call === 2) {
        return makeChatResult(
          JSON.stringify({ args: {}, tool: "list_map_risks" }),
        );
      }
      return makeChatResult(
        JSON.stringify({
          done: true,
          findings: "Verified VehicleCore buoyancy fix and High risk.",
        }),
      );
    });

    const res = await runPrResearchAgent({
      baseRef: "origin/main",
      commitLines: ["feat: big update"],
      compactedDiffStat: "2 files changed",
      invokeChatFn,
      mapContent:
        "- `src/VehicleCore/Ship.cs` [fix]: Buoyancy | Risk (High) [Run]: NaN",
      maxSteps: 5,
      targetRef: "HEAD",
      verbose: true,
    });
    assert.equal(res.stepsUsed, 3);
    assert.deepEqual(res.toolCalls, ["list_map_modules", "list_map_risks"]);
    assert.match(res.findings, /Verified VehicleCore buoyancy fix/);
    assert.ok(stderrSpy.mock.calls.length >= 2);

    // Non-JSON response logs a visible warning, retries once, then exits cleanly on consecutive failure
    const nonJsonRes = await runPrResearchAgent({
      baseRef: "origin/main",
      commitLines: ["fix: a"],
      compactedDiffStat: "1 file changed",
      invokeChatFn: vi.fn(async () => makeChatResult("not json at all")),
      maxSteps: 4,
      targetRef: "HEAD",
      verbose: false,
    });
    assert.equal(nonJsonRes.stepsUsed, 2);
    assert.equal(nonJsonRes.findings, "");
    assert.ok(
      stderrSpy.mock.calls.some((c: unknown[]) =>
        String(c[0]).includes("unparseable output; retrying"),
      ),
    );
    assert.ok(
      stderrSpy.mock.calls.some((c: unknown[]) =>
        String(c[0]).includes("unparseable output; ending"),
      ),
    );

    // Empty tool name retries once then exits
    const emptyToolRes = await runPrResearchAgent({
      baseRef: "origin/main",
      commitLines: ["fix: a"],
      compactedDiffStat: "1 file changed",
      invokeChatFn: vi.fn(async () =>
        makeChatResult(JSON.stringify({ args: {}, tool: "" })),
      ),
      maxSteps: 3,
      targetRef: "HEAD",
    });
    assert.equal(emptyToolRes.stepsUsed, 2);

    // Max-steps fallback returns scratchpad
    const maxStepRes = await runPrResearchAgent({
      baseRef: "origin/main",
      commitLines: ["fix: a"],
      compactedDiffStat: "1 file changed",
      executeToolFn: () => "inspected file output",
      invokeChatFn: vi.fn(async () =>
        makeChatResult(
          JSON.stringify({ args: { query: "foo" }, tool: "search_code" }),
        ),
      ),
      maxSteps: 2,
      targetRef: "HEAD",
    });
    assert.equal(maxStepRes.stepsUsed, 2);
    assert.match(maxStepRes.findings, /inspected file output/);
    assert.equal(maxStepRes.toolCalls.length, 2);

    // done:true with empty findings falls back to scratchpad
    let emptyDoneCall = 0;
    const emptyDoneRes = await runPrResearchAgent({
      baseRef: "origin/main",
      commitLines: ["fix: a"],
      compactedDiffStat: "1 file changed",
      executeToolFn: () => "tool notes",
      invokeChatFn: vi.fn(async () => {
        emptyDoneCall += 1;
        return emptyDoneCall === 1
          ? makeChatResult(
              JSON.stringify({ args: {}, tool: "list_map_modules" }),
            )
          : makeChatResult(JSON.stringify({ done: true, findings: "   " }));
      }),
      maxSteps: 3,
      targetRef: "HEAD",
    });
    assert.match(emptyDoneRes.findings, /tool notes/);
  });

  it("formats JSONL file summary cache as deduplicated sorted map text", () => {
    assert.equal(formatFileSummaryCacheAsMap(""), "");
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "pr-agent-cache-"));
    try {
      const cachePath = path.join(tmpDir, "file-summary-cache.jsonl");
      assert.equal(formatFileSummaryCacheAsMap(cachePath), "");
      const lines = [
        JSON.stringify({
          entry: { Line: "- `src/Z.cs` [fix]: old Z", Path: "src/Z.cs" },
          ts: 100,
        }),
        "{broken json line",
        JSON.stringify({
          entry: { Line: "- `src/Z.cs` [fix]: new Z", Path: "src/Z.cs" },
          ts: 200,
        }),
        JSON.stringify({
          entry: { Line: "- `src/A.cs` [feat]: added A", Path: "src/A.cs" },
          ts: 150,
        }),
        JSON.stringify({ entry: { Line: "", Path: "src/Empty.cs" }, ts: 300 }),
      ];
      fs.writeFileSync(cachePath, `${lines.join("\n")}\n`, "utf8");
      assert.equal(
        formatFileSummaryCacheAsMap(cachePath),
        "- `src/A.cs` [feat]: added A\n- `src/Z.cs` [fix]: new Z",
      );
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("extracts batched, array, single, and concatenated multi-JSON tool calls", () => {
    assert.equal(extractAgentToolCalls(""), null);
    assert.equal(extractAgentToolCalls("just prose"), null);

    assert.deepEqual(
      extractAgentToolCalls(
        JSON.stringify({
          calls: [
            { args: {}, tool: "list_map_modules" },
            { args: {}, tool: "list_map_risks" },
          ],
          done: false,
          findings: "",
        }),
      ),
      {
        calls: [
          { args: {}, tool: "list_map_modules" },
          { args: {}, tool: "list_map_risks" },
        ],
        done: false,
        findings: "",
      },
    );

    assert.deepEqual(
      extractAgentToolCalls(
        JSON.stringify({ args: { query: "foo" }, tool: "search_code" }),
      ),
      {
        calls: [{ args: { query: "foo" }, tool: "search_code" }],
        done: false,
        findings: "",
      },
    );

    assert.deepEqual(
      extractAgentToolCalls(
        '```json\n[{"tool":"list_map_modules","args":{}},{"tool":"list_map_risks","args":{}}]\n```',
      ),
      {
        calls: [
          { args: {}, tool: "list_map_modules" },
          { args: {}, tool: "list_map_risks" },
        ],
        done: false,
        findings: "",
      },
    );

    assert.deepEqual(
      extractAgentToolCalls(
        '{"tool":"read_map_module","args":{"moduleKey":"src/A"}}\n{"tool":"read_map_module","args":{"moduleKey":"src/B"}}',
      ),
      {
        calls: [
          { args: { moduleKey: "src/A" }, tool: "read_map_module" },
          { args: { moduleKey: "src/B" }, tool: "read_map_module" },
        ],
        done: false,
        findings: "",
      },
    );

    assert.deepEqual(
      extractAgentToolCalls(
        JSON.stringify({ calls: [], done: true, findings: "All verified." }),
      ),
      { calls: [], done: true, findings: "All verified." },
    );
  });

  it("passes jsonSchema and quietDiscovery:true on step > 1 and executes batched calls", async () => {
    let stepNum = 0;
    const invokeChatFn = vi.fn(async (opts: Record<string, unknown>) => {
      stepNum += 1;
      assert.equal(opts.jsonSchema, PR_AGENT_STEP_SCHEMA);
      assert.equal(opts.quietDiscovery, stepNum > 1);
      if (stepNum === 1) {
        return makeChatResult(
          JSON.stringify({
            calls: [
              { args: {}, tool: "list_map_modules" },
              { args: {}, tool: "list_map_risks" },
            ],
            done: false,
            findings: "",
          }),
        );
      }
      return makeChatResult(
        JSON.stringify({
          calls: [],
          done: true,
          findings: "Verified both modules and risks.",
        }),
      );
    });

    const res = await runPrResearchAgent({
      baseRef: "origin/main",
      commitLines: ["feat: batched"],
      compactedDiffStat: "2 files changed",
      executeToolFn: (name) => `output from ${name}`,
      invokeChatFn,
      mapContent: "- `src/A/X.cs` [fix]: Fixed X",
      maxSteps: 4,
      targetRef: "HEAD",
    });

    assert.equal(res.stepsUsed, 2);
    assert.deepEqual(res.toolCalls, ["list_map_modules", "list_map_risks"]);
    assert.equal(res.findings, "Verified both modules and risks.");
  });
});
