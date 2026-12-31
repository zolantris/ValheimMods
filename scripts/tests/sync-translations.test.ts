import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { Writable } from "node:stream";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { AgentsInventory, DiscoveredOllamaWorker } from "../ai-agents.ts";
import {
  ANSI_CYAN,
  ANSI_RESET,
  alignDictionary,
  auditTranslation,
  BatchSpinner,
  buildFileEntries,
  buildMarkdownReport,
  chunkRecord,
  colorize,
  computeEffectiveBatchSize,
  detectGpuVramBytes,
  detectWindowsRegistryVramBytes,
  diffChangedKeys,
  dictsEqual,
  discoverSecondaryOllamaUrl,
  discoverTranslationSets,
  extractCodeWindow,
  extractTokens,
  FileAudit,
  findOfflineInventoryWorkers,
  findUnusedTranslationKeys,
  fixBatchOllama,
  fixVerifiedTranslations,
  formatGlossary,
  formatHelpText,
  formatShortTranslationLabel,
  formatSwarmCompletionSummary,
  formatSwarmRosterSummary,
  formatWorkerHeader,
  indexCsharpKeyUsage,
  indexUnityAssetKeyUsage,
  isCoderModel,
  isLengthProportionate,
  KeyUsageContext,
  listOllamaModels,
  loadJsonDict,
  loadVerifyReport,
  main,
  OLLAMA_NUM_CTX,
  OllamaHttpError,
  OllamaTimeoutError,
  parseCliArgs,
  parseWindowsRegistryVramOutput,
  printAuditReport,
  REPORT_MARKER,
  removeKeys,
  requestChatInterruptible,
  requestJsonInterruptible,
  resetTranslationThinkSupportCache,
  resolveTranslationWorkers,
  runTranslationSwarm,
  saveJsonDict,
  saveVerifyReport,
  selectOllamaModel,
  sortWorkersForMode,
  translateBatchOllama,
  translateKeysWithValidation,
  UserInterruptError,
  useColor,
  verifyBatchOllama,
  verifyTranslationsWithOllama,
} from "../translations/index.ts";

function makeTempDir(): string {
  return fs.mkdtempSync(path.join(os.tmpdir(), "sync-translations-test-"));
}

function makeJsonResponse(
  body: unknown,
  status = 200,
  statusText = "OK",
): Response {
  return new Response(JSON.stringify(body), {
    headers: { "Content-Type": "application/json" },
    status,
    statusText,
  });
}

afterEach(() => {
  vi.restoreAllMocks();
});

describe("audit & formatting utilities", () => {
  it("extracts and sorts placeholders and tags", () => {
    const text = "Speed: {0} <color=yellow>knots</color>\\nNext: %s";
    expect(extractTokens(text)).toEqual(
      ["{0}", "<color=yellow>", "</color>", "\\n", "%s"].sort(),
    );
    expect(extractTokens("Plain text")).toEqual([]);
  });

  it("detects missing, extra, empty, order, and token mismatch", () => {
    const source = {
      k1: "Hello {0}",
      k2: "World",
      k3: "Anchored",
      k4: "Sail",
    };
    const target = {
      k1: "Hola", // missing {0}
      k2: "   ", // empty
      k3: "Anchored_tr",
      stale: "Old",
    };
    // Build via Object.fromEntries so Biome useSortedKeys does not reorder them
    const reorderedTarget: Record<string, string> = Object.fromEntries([
      ["k3", target.k3],
      ["k1", target.k1],
      ["k2", target.k2],
      ["stale", target.stale],
    ]);

    const audit = auditTranslation(
      source,
      reorderedTarget,
      "Translations/English/mod.json",
      "Translations/Spanish/mod.json",
      "Spanish",
    );
    expect(audit.isAligned).toBe(false);
    expect(audit.missingKeys).toEqual(["k4"]);
    expect(audit.extraKeys).toEqual(["stale"]);
    expect(audit.emptyKeys).toEqual(["k2"]);
    expect(audit.tokenMismatches).toHaveProperty("k1");
    expect(audit.orderMismatch).toBe(true);
    expect(audit.needsTranslation).toEqual(["k4", "k2"]);
  });

  it("aligns dictionary order and optionally prunes extra keys", () => {
    const source = { a: "1", b: "2", c: "3" };
    const target: Record<string, string> = { a: "A", c: "C", extra: "X" };
    const pruned = alignDictionary(source, target, true);
    expect(Object.keys(pruned)).toEqual(["a", "c"]);

    const kept = alignDictionary(source, target, false);
    expect(Object.keys(kept)).toEqual(["a", "c", "extra"]);
    expect(dictsEqual({ a: "1" }, { a: "1" })).toBe(true);
    expect(dictsEqual({ a: "1" }, { a: "2" })).toBe(false);
    expect(dictsEqual({ a: "1" }, { a: "1", b: "2" })).toBe(false);
  });

  it("loads JSON with BOM and rejects malformed or non-object JSON", () => {
    const dir = makeTempDir();
    try {
      const bomFile = path.join(dir, "bom.json");
      fs.writeFileSync(bomFile, '\uFEFF{"a": "Anchor", "b": null}\n', "utf8");
      expect(loadJsonDict(bomFile)).toEqual({ a: "Anchor", b: "" });

      const badJson = path.join(dir, "bad.json");
      fs.writeFileSync(badJson, "{invalid", "utf8");
      expect(() => loadJsonDict(badJson)).toThrow(/Invalid JSON/);

      const arrayJson = path.join(dir, "arr.json");
      fs.writeFileSync(arrayJson, '["a"]', "utf8");
      expect(() => loadJsonDict(arrayJson)).toThrow(/Expected JSON object/);
    } finally {
      fs.rmSync(dir, { force: true, recursive: true });
    }
  });

  it("builds markdown reports for desynced, aligned, and unused C# keys", () => {
    const audit = new FileAudit({
      extraKeys: ["old"],
      language: "French",
      missingKeys: ["k1", "k2"],
      orderMismatch: true,
      sourcePath: "/repo/src/Mod/Assets/Translations/English/mod.json",
      targetPath: "/repo/src/Mod/Assets/Translations/French/mod.json",
    });
    const md = buildMarkdownReport([audit], "/repo", ["unused_key"]);
    expect(md).toContain(REPORT_MARKER);
    expect(md).toContain("src/Mod/Assets/Translations/French/mod.json");
    expect(md).toContain(".\\mod.ps1 translations --fix");
    expect(md).toContain(
      "node scripts/translations/sync-translations.ts --fix",
    );
    expect(md).toContain("`old`");
    expect(md).toContain("`unused_key`");

    const alignedAudit = new FileAudit({
      language: "French",
      sourcePath: "/repo/src/Mod/Assets/Translations/English/mod.json",
      targetPath: "/repo/src/Mod/Assets/Translations/French/mod.json",
    });
    const alignedMd = buildMarkdownReport([alignedAudit], "/repo");
    expect(alignedMd).toContain("Translations Aligned");
  });

  it("prints audit reports in concise and verbose modes", () => {
    const logSpy = vi.spyOn(console, "log").mockImplementation(() => {});
    const okAudit = new FileAudit({
      language: "German",
      sourcePath: "/repo/Translations/English/m.json",
      targetPath: "/repo/Translations/German/m.json",
    });
    const diffAudit = new FileAudit({
      emptyKeys: ["e1"],
      extraKeys: ["x1"],
      language: "Spanish",
      missingKeys: ["m1"],
      orderMismatch: true,
      sourcePath: "/repo/Translations/English/m.json",
      targetPath: "/repo/Translations/Spanish/m.json",
      tokenMismatches: { t1: [["{0}"], []] },
    });

    printAuditReport([okAudit, diffAudit], "/repo", true);
    const output = logSpy.mock.calls.map((c) => String(c[0])).join("\n");
    expect(output).toContain("[OK]");
    expect(output).toContain("[DIFF]");
    expect(output).toContain("+ missing:");
    expect(output).toContain("- extra:");
    expect(output).toContain("~ empty:");
    expect(output).toContain("! tokens:");
  });
});

describe("glossary, UI, context, and verify-report", () => {
  it("formats glossary with preferred terms for known languages", () => {
    const es = formatGlossary("Spanish");
    expect(es).toContain("Keel");
    expect(es).toContain("quilla");

    const unknown = formatGlossary("Klingon");
    expect(unknown).toContain("Glossary (mandatory term meanings):");
    expect(unknown).not.toContain("Preferred Klingon");
  });

  it("handles terminal colors and BatchSpinner lifecycle", () => {
    expect(
      useColor({ isTTY: true, write: () => true }, { NO_COLOR: "1" }),
    ).toBe(false);
    expect(
      useColor({ isTTY: false, write: () => true }, { FORCE_COLOR: "1" }),
    ).toBe(true);
    expect(useColor({ isTTY: true, write: () => true }, {})).toBe(true);
    expect(useColor({ isTTY: false, write: () => true }, {})).toBe(false);

    const colored = colorize(
      "hi",
      ANSI_CYAN,
      { isTTY: true, write: () => true },
      {},
    );
    expect(colored).toBe(`${ANSI_CYAN}hi${ANSI_RESET}`);
    expect(
      colorize("hi", ANSI_CYAN, { isTTY: false, write: () => true }, {}),
    ).toBe("hi");

    const chunks: string[] = [];
    const fakeStream = {
      isTTY: false,
      write: (chunk: string) => {
        chunks.push(chunk);
        return true;
      },
    };
    const disabledSpinner = new BatchSpinner(false, fakeStream);
    disabledSpinner.start("working");
    expect(disabledSpinner.isRunning).toBe(false);
    disabledSpinner.stop("done line");
    expect(chunks.join("")).toContain("done line\n");

    const ttyChunks: string[] = [];
    const ttyStream = {
      isTTY: true,
      write: (chunk: string) => {
        ttyChunks.push(chunk);
        return true;
      },
    };
    const activeSpinner = new BatchSpinner(true, ttyStream);
    activeSpinner.start("batch 1");
    expect(activeSpinner.isRunning).toBe(true);
    activeSpinner.update("batch 2");
    activeSpinner.stop("finished");
    expect(activeSpinner.isRunning).toBe(false);
    expect(ttyChunks.join("")).toContain("batch 1");
    expect(ttyChunks.join("")).toContain("finished\n");
  });

  it("indexes C# variable bindings, direct references, and truncates long windows", () => {
    const longLines = Array.from(
      { length: 12 },
      (_, i) => `var line${i} = "${"x".repeat(80)}";`,
    );
    const truncated = extractCodeWindow(longLines, 5, 3, 4, 120);
    expect(truncated.endsWith(" ...")).toBe(true);

    const dir = makeTempDir();
    try {
      const modDir = path.join(dir, "src", "Demo");
      fs.mkdirSync(modDir, { recursive: true });
      fs.writeFileSync(
        path.join(modDir, "ModTranslations.Shared.cs"),
        'public static string EditMenu = SafeLocalize("$demo_edit");\n',
        "utf8",
      );
      fs.writeFileSync(
        path.join(modDir, "Panel.cs"),
        'var title = EditMenu;\nvar direct = Localization.instance.Localize("$demo_direct");\n',
        "utf8",
      );

      const contexts = indexCsharpKeyUsage(dir, [
        "demo_edit",
        "$demo_direct",
        "demo_unused",
      ]);
      const editCtx = contexts.get("demo_edit");
      expect(editCtx?.variable).toBe("EditMenu");
      expect(editCtx?.usages.length).toBeGreaterThan(0);
      expect(editCtx?.formatHint()).toContain("C# var: EditMenu");
      expect(contexts.get("$demo_direct")?.usages.length).toBe(1);
      expect(contexts.get("demo_unused")?.formatHint()).toBe("");
    } finally {
      fs.rmSync(dir, { force: true, recursive: true });
    }
  });

  it("loads, saves, prunes, and validates verify reports", () => {
    const dir = makeTempDir();
    try {
      const reportPath = path.join(dir, "verify.json");
      expect(loadVerifyReport(reportPath)).toEqual({});

      const entries = buildFileEntries(
        { k1: "Mast" },
        { k1: "Palo" },
        { k1: { reason: "wrong", suggestion: "Mástil" } },
      );
      const report = { "es.json": entries };
      saveVerifyReport(reportPath, report);
      expect(loadVerifyReport(reportPath)).toEqual(report);

      removeKeys(report, "es.json", ["k1"]);
      expect(report).toEqual({});
      saveVerifyReport(reportPath, report);
      expect(fs.existsSync(reportPath)).toBe(false);

      fs.writeFileSync(reportPath, "[]", "utf8");
      expect(() => loadVerifyReport(reportPath)).toThrow(
        /expected a JSON object/,
      );

      fs.writeFileSync(reportPath, "{bad", "utf8");
      expect(() => loadVerifyReport(reportPath)).toThrow(
        /Invalid verify report/,
      );
    } finally {
      fs.rmSync(dir, { force: true, recursive: true });
    }
  });
});

describe("ollama model selection, GPU VRAM, and HTTP client", () => {
  it("selects highest tier, respects override, and falls back to first installed", () => {
    const installed = ["llama3.2:3b", "qwen2.5:7b-instruct", "gemma3:12b"];
    expect(selectOllamaModel(installed)).toBe("gemma3:12b");
    expect(
      selectOllamaModel(["gemma3:12b"], { requestedModel: "custom:latest" }),
    ).toBe("custom:latest");
    expect(selectOllamaModel(["my-local-model:latest"])).toBe(
      "my-local-model:latest",
    );
    expect(() => selectOllamaModel([])).toThrow(/No Ollama models/);
  });

  it("skips models exceeding GPU VRAM and prefers general models over coder", () => {
    const gb = 1024 ** 3;
    const installed = [
      { name: "qwen3.8:27b", size: 17 * gb },
      { name: "qwen2.5-coder:14b", size: 9 * gb },
      { name: "qwen2.5-coder:7b", size: 5 * gb },
    ];
    expect(selectOllamaModel(installed, { availableVramBytes: 16 * gb })).toBe(
      "qwen2.5-coder:14b",
    );
    expect(selectOllamaModel(installed, { availableVramBytes: 24 * gb })).toBe(
      "qwen3.8:27b",
    );

    const generalVsCoder = [
      { name: "qwen2.5-coder:14b", size: 9 * gb },
      { name: "qwen2.5:14b", size: 9 * gb },
    ];
    expect(
      selectOllamaModel(generalVsCoder, { availableVramBytes: 16 * gb }),
    ).toBe("qwen2.5:14b");
    expect(isCoderModel("qwen2.5-coder:14b")).toBe(true);
    expect(isCoderModel("qwen2.5:14b")).toBe(false);

    // Late-2026 MoE tiers across 16GB (RTX 5080), 24GB (RTX 3090 Ti), and 64GB Mac Studio (48GB wired limit)
    const moeFleet = [
      { name: "qwen4:35b-a3b", size: 36.5 * gb },
      { name: "qwen3.6:35b-a3b", size: 21.5 * gb },
      { name: "gemma4:26b", size: 17 * gb },
      { name: "gpt-oss:20b", size: 13.8 * gb },
      { name: "gemma4:12b", size: 8 * gb },
    ];
    expect(selectOllamaModel(moeFleet, { availableVramBytes: 16 * gb })).toBe(
      "gemma4:12b",
    );
    expect(selectOllamaModel(moeFleet, { availableVramBytes: 18 * gb })).toBe(
      "gpt-oss:20b",
    );
    expect(selectOllamaModel(moeFleet, { availableVramBytes: 24 * gb })).toBe(
      "gemma4:26b",
    );
    expect(selectOllamaModel(moeFleet, { availableVramBytes: 48 * gb })).toBe(
      "qwen4:35b-a3b",
    );
  });

  it("parses Windows 64-bit registry VRAM and combines with nvidia-smi / macOS sysctl", () => {
    const gb = 1024 ** 3;
    const regOut = [
      "HKEY_LOCAL_MACHINE\\SYSTEM\\...\\0000",
      `    HardwareInformation.qwMemorySize    REG_QWORD    0x${(16 * gb).toString(16)}`,
      "    HardwareInformation.MemorySize      REG_BINARY   0000000004000000",
    ].join("\n");
    expect(parseWindowsRegistryVramOutput(regOut)).toBe(16 * gb);

    const binaryOnly =
      "    HardwareInformation.MemorySize    REG_BINARY    0000008000000000\n";
    expect(parseWindowsRegistryVramOutput(binaryOnly)).toBe(2 * gb);

    // Windows registry fallback when nvidia-smi is missing
    const regOnly = detectGpuVramBytes({
      execFileSync: (file) => {
        if (file === "nvidia-smi") {
          throw new Error("not found");
        }
        return regOut;
      },
      platform: "win32",
    });
    expect(regOnly).toBe(16 * gb);

    // Prefers live nvidia-smi (16 GB) over stale Windows registry entries (e.g. unplugged 24 GB eGPU)
    const staleRegOut = [
      "HKEY_LOCAL_MACHINE\\SYSTEM\\...\\0000",
      `    HardwareInformation.qwMemorySize    REG_QWORD    0x${(16 * gb).toString(16)}`,
      "HKEY_LOCAL_MACHINE\\SYSTEM\\...\\0003",
      `    HardwareInformation.qwMemorySize    REG_QWORD    0x${(24 * gb).toString(16)}`,
    ].join("\n");
    const liveNvidia = detectGpuVramBytes({
      execFileSync: (file) => {
        if (file === "nvidia-smi") {
          return "16384\n";
        }
        return staleRegOut;
      },
      platform: "win32",
    });
    expect(liveNvidia).toBe(16 * gb);

    // Non-Windows skips registry
    expect(detectWindowsRegistryVramBytes({ platform: "linux" })).toBeNull();

    // macOS sysctl fallback (default wired_limit_mb=0 -> 75% of hw.memsize)
    const macVram = detectGpuVramBytes({
      execFileSync: (file, args) => {
        if (file === "sysctl" && args[1] === "iogpu.wired_limit_mb") {
          return "0\n";
        }
        if (file === "sysctl" && args[1] === "hw.memsize") {
          return String(32 * gb);
        }
        throw new Error("not found");
      },
      platform: "darwin",
    });
    expect(macVram).toBe(Math.floor(32 * gb * 0.75));

    // macOS custom iogpu.wired_limit_mb takes precedence when > 0
    const macWiredVram = detectGpuVramBytes({
      execFileSync: (file, args) => {
        if (file === "sysctl" && args[1] === "iogpu.wired_limit_mb") {
          return "57344\n";
        }
        if (file === "sysctl" && args[1] === "hw.memsize") {
          return String(64 * gb);
        }
        throw new Error("not found");
      },
      platform: "darwin",
    });
    expect(macWiredVram).toBe(57344 * 1024 * 1024);
  });

  it("discovers secondary Ollama URL and lists models", async () => {
    expect(
      await discoverSecondaryOllamaUrl("http://localhost:11434", "off"),
    ).toBeNull();
    expect(
      await discoverSecondaryOllamaUrl("http://remote-host:11434", ""),
    ).toBeNull();

    const reachable = await discoverSecondaryOllamaUrl(
      "http://localhost:11434",
      "127.0.0.1:11435/",
      1,
      {
        fetch: async () => makeJsonResponse({ models: [] }),
      },
    );
    expect(reachable).toBe("http://127.0.0.1:11435");

    const unreachable = await discoverSecondaryOllamaUrl(
      "http://localhost:11434",
      "",
      1,
      {
        fetch: async () => {
          throw new Error("ECONNREFUSED");
        },
      },
    );
    expect(unreachable).toBeNull();

    const models = await listOllamaModels("http://localhost:11434", 5, {
      deps: {
        fetch: async () =>
          makeJsonResponse({
            models: [
              { name: "gemma3:12b", size: 8_000_000_000 },
              { invalid: true },
            ],
          }),
      },
    });
    expect(models).toEqual([{ name: "gemma3:12b", size: 8_000_000_000 }]);
  });

  it("aborts in-flight requests cleanly on external AbortSignal and on timeout", async () => {
    const controller = new AbortController();
    const blockingFetch: typeof fetch = (_url, init) =>
      new Promise((_resolve, reject) => {
        init?.signal?.addEventListener("abort", () => {
          reject(new DOMException("Aborted", "AbortError"));
        });
      });

    const timer = setTimeout(() => controller.abort(), 30);
    try {
      await expect(
        requestJsonInterruptible(
          "http://localhost:11434/api/chat",
          { method: "POST" },
          10,
          { deps: { fetch: blockingFetch }, signal: controller.signal },
        ),
      ).rejects.toThrow(UserInterruptError);
    } finally {
      clearTimeout(timer);
    }

    await expect(
      requestJsonInterruptible(
        "http://localhost:11434/api/chat",
        { method: "POST" },
        0.02,
        { deps: { fetch: blockingFetch } },
      ),
    ).rejects.toThrow(OllamaTimeoutError);

    await expect(
      requestJsonInterruptible(
        "http://localhost:11434/api/chat",
        { method: "POST" },
        5,
        {
          deps: {
            fetch: async () => makeJsonResponse({}, 500, "Server Error"),
          },
        },
      ),
    ).rejects.toThrow(OllamaHttpError);
  });

  it("injects glossary, sets num_ctx, and drops no-op suggestions in verifyBatchOllama", async () => {
    let capturedBody: Record<string, unknown> = {};
    const reply = {
      k1: { reason: "Wrong", suggestion: "Quilla de Barco" },
      k2: { reason: "Fine already", suggestion: "Vela" },
    };

    const issues = await verifyBatchOllama({
      batch: {
        k1: { source: "Ship Keel", translation: "Timón de Barco" },
        k2: { source: "Sail", translation: "Vela" },
      },
      deps: {
        fetch: async (_url, init) => {
          capturedBody = JSON.parse(String(init?.body ?? "{}"));
          return makeJsonResponse({
            eval_count: 100,
            eval_duration: 2_000_000_000,
            message: { content: JSON.stringify(reply) },
          });
        },
      },
      model: "qwen2.5:14b",
      ollamaUrl: "http://localhost:11434",
      sourceLang: "English",
      targetLang: "Spanish",
    });

    expect(Object.keys(issues)).toEqual(["k1"]);
    const messages = capturedBody.messages as Array<{ content: string }>;
    expect(messages[0].content).toContain("Keel");
    expect(messages[0].content).toContain("quilla");
    expect((capturedBody.options as Record<string, number>).num_ctx).toBe(
      OLLAMA_NUM_CTX,
    );
  });

  it("unwraps strings wrapper and records stats in translateBatchOllama", async () => {
    const stats: { evalCount?: number; tokPerSec?: number } = {};
    const contexts = new Map([
      [
        "a",
        new KeyUsageContext("AnchorLabel", [
          "Panel.cs:1\nvar x = AnchorLabel;",
        ]),
      ],
    ]);

    const result = await translateBatchOllama({
      batch: { a: "Anchor", b: "Mast" },
      deps: {
        fetch: async () =>
          makeJsonResponse({
            eval_count: 50,
            eval_duration: 1_000_000_000,
            message: {
              content: JSON.stringify({
                strings: { a: "Ancla", b: "Mástil" },
              }),
            },
          }),
      },
      keyContexts: contexts,
      model: "test-model",
      ollamaUrl: "http://localhost:11434",
      sourceLang: "English",
      statsOut: stats,
      targetLang: "Spanish",
    });

    expect(result).toEqual({ a: "Ancla", b: "Mástil" });
    expect(stats.evalCount).toBe(50);
    expect(stats.tokPerSec).toBe(50);
  });

  it("retries token mismatches and timeouts in translateKeysWithValidation", async () => {
    const responses = [
      { k1: "Broken without placeholder", k2: "Velas" },
      { k1: "Velocidad {0}" },
    ];
    const flushed: Array<Record<string, string>> = [];

    const { accepted, failed } = await translateKeysWithValidation({
      batchSize: 10,
      maxRetries: 1,
      missingMap: { k1: "Speed {0}", k2: "Sails" },
      model: "qwen2.5:7b",
      ollamaUrl: "http://localhost:11434",
      onBatchDone: (b) => flushed.push(b),
      sourceLang: "English",
      targetLang: "Spanish",
      translateBatchFn: async () => responses.shift() ?? {},
    });

    expect(accepted).toEqual({ k1: "Velocidad {0}", k2: "Velas" });
    expect(failed).toEqual([]);
    expect(flushed).toEqual([{ k2: "Velas" }, { k1: "Velocidad {0}" }]);

    let attempts = 0;
    const retryTimeout = await translateKeysWithValidation({
      batchSize: 1,
      maxRetries: 1,
      missingMap: { a: "Anchor" },
      model: "test-model",
      ollamaUrl: "http://localhost:11434",
      sourceLang: "English",
      targetLang: "Spanish",
      translateBatchFn: async ({ batch }) => {
        attempts += 1;
        if (attempts === 1) {
          throw new OllamaTimeoutError("timed out");
        }
        return Object.fromEntries(
          Object.entries(batch).map(([k, v]) => [k, `ES:${v}`]),
        );
      },
    });
    expect(attempts).toBe(2);
    expect(retryTimeout.accepted).toEqual({ a: "ES:Anchor" });
    expect(retryTimeout.failed).toEqual([]);
  });

  it("splits verify batches on HTTP 400 and on timeout, and flags overlong titles", async () => {
    const http400Calls: string[][] = [];
    const issues400 = await verifyTranslationsWithOllama({
      batchSize: 10,
      model: "gemma3:12b",
      ollamaUrl: "http://localhost:11434",
      sourceData: { k1: "Speed", k2: "Sail" },
      sourceLang: "English",
      targetData: { k1: "Velocidad", k2: "Vela" },
      targetLang: "Spanish",
      verifyBatchFn: async ({ batch }) => {
        http400Calls.push(Object.keys(batch).sort());
        if (Object.keys(batch).length > 1) {
          throw new OllamaHttpError(400, "Bad Request", "http://x");
        }
        return {};
      },
    });
    expect(issues400).toEqual({});
    expect(http400Calls).toEqual([["k1", "k2"], ["k1"], ["k2"]]);

    const timeoutCalls: string[][] = [];
    const issuesTimeout = await verifyTranslationsWithOllama({
      batchSize: 2,
      model: "test-model",
      ollamaUrl: "http://localhost:11434",
      sourceData: { a: "Anchor", b: "Mast" },
      sourceLang: "English",
      targetData: { a: "Ancla", b: "Wrong" },
      targetLang: "Spanish",
      verifyBatchFn: async ({ batch }) => {
        timeoutCalls.push(Object.keys(batch));
        if (Object.keys(batch).length > 1) {
          throw new OllamaTimeoutError("timed out");
        }
        if ("b" in batch) {
          return { b: { reason: "bad", suggestion: "Better B" } };
        }
        return {};
      },
    });
    expect(timeoutCalls).toEqual([["a", "b"], ["a"], ["b"]]);
    expect(issuesTimeout).toEqual({
      b: { reason: "bad", suggestion: "Better B" },
    });

    const overlong = await verifyTranslationsWithOllama({
      model: "gemma3:12b",
      ollamaUrl: "http://127.0.0.1:11434",
      sourceData: {
        valheim_vehicles_hull_rib_side: "Hull Rib-Side",
        valheim_vehicles_hull_rib_side_desc:
          "A Hull Rib-Side piece. Useful for building realistic hulls.",
      },
      sourceLang: "English",
      targetData: {
        valheim_vehicles_hull_rib_side:
          "Una pieza de costado. Útil para construir cascos realistas.",
        valheim_vehicles_hull_rib_side_desc:
          "Una pieza de costado. Útil para construir cascos realistas.",
      },
      targetLang: "Spanish",
      verifyBatchFn: async () => ({}),
    });
    expect(overlong).toHaveProperty("valheim_vehicles_hull_rib_side");
    expect(overlong.valheim_vehicles_hull_rib_side.reason).toContain(
      "valheim_vehicles_hull_rib_side_desc",
    );
    expect(overlong).not.toHaveProperty("valheim_vehicles_hull_rib_side_desc");
  });

  it("checks length proportionality and validates fixes in fixVerifiedTranslations", async () => {
    expect(isLengthProportionate("Hull Rib-Side", "Costado de Casco")).toBe(
      true,
    );
    expect(isLengthProportionate("Ram", "Trompa de ataque")).toBe(true);
    expect(
      isLengthProportionate(
        "Hull Rib-Side",
        "Una pieza de costado. Útil para construir cascos realistas.",
      ),
    ).toBe(false);
    expect(
      isLengthProportionate(
        "Hull Rib-Side",
        "Una pieza de costado muy larga que describe todo el casco del barco",
      ),
    ).toBe(false);
    expect(isLengthProportionate("", "Anything")).toBe(true);
    expect(isLengthProportionate("Anchor", "")).toBe(false);

    const calls: string[][] = [];
    const { fixed, unfixed } = await fixVerifiedTranslations({
      entries: {
        a: {
          reason: "meaning",
          source: "Speed {0}",
          suggestion: "Velocidad {0}",
          translation: "Comida {0}",
        },
        b: {
          reason: "term",
          source: "Mast",
          suggestion: "",
          translation: "Palo",
        },
      },
      fixBatchFn: async ({ batch }) => {
        calls.push(Object.keys(batch).sort());
        return calls.length === 1
          ? { a: "Velocidad", b: "Palo" }
          : { b: "Mástil" };
      },
      model: "test-model",
      ollamaUrl: "http://localhost:11434",
      sourceLang: "English",
      targetLang: "Spanish",
    });
    expect(calls).toEqual([
      ["a", "b"],
      ["a", "b"],
    ]);
    expect(fixed).toEqual({ a: "Velocidad {0}", b: "Mástil" });
    expect(unfixed).toEqual([]);

    // Rejects overlong description and bad fallback
    const rejected = await fixVerifiedTranslations({
      entries: {
        valheim_vehicles_hull_rib_side: {
          reason: "Incorrect term",
          source: "Hull Rib-Side",
          suggestion:
            "Una pieza de costado. Útil para construir cascos realistas.",
          translation: "Costado-Azor",
        },
      },
      fixBatchFn: async () => ({
        valheim_vehicles_hull_rib_side:
          "Una pieza de costado. Útil para construir cascos realistas.",
      }),
      maxRetries: 0,
      model: "gemma3:12b",
      ollamaUrl: "http://127.0.0.1:11434",
      sourceLang: "English",
      targetLang: "Spanish",
    });
    expect(rejected.fixed).toEqual({});
    expect(rejected.unfixed).toEqual(["valheim_vehicles_hull_rib_side"]);

    // Direct fixBatchOllama HTTP test
    const fixedDirect = await fixBatchOllama({
      batch: {
        a: { reason: "wrong", source: "Mast", translation: "Palo" },
      },
      deps: {
        fetch: async () =>
          makeJsonResponse({
            message: { content: JSON.stringify({ a: "Mástil" }) },
          }),
      },
      model: "gemma3:12b",
      ollamaUrl: "http://localhost:11434",
      sourceLang: "English",
      targetLang: "Spanish",
    });
    expect(fixedDirect).toEqual({ a: "Mástil" });
    expect(chunkRecord({ a: 1, b: 2, c: 3 }, 2)).toEqual([
      { a: 1, b: 2 },
      { c: 3 },
    ]);
  });
});

describe("CLI end-to-end workflows", () => {
  it("parses CLI arguments and prints help", async () => {
    const parsed = parseCliArgs(["--only", "French", "--batch-size", "15"]);
    expect(parsed.onlyLanguages).toBe("French");
    expect(parsed.batchSize).toBe(15);
    expect(() => parseCliArgs(["--batch-size", "0"])).toThrow(
      /Invalid --batch-size/,
    );
    expect(() => parseCliArgs(["--timeout=-1"])).toThrow(/Invalid --timeout/);
    expect(formatHelpText()).toContain("--fix-verify");

    const writeSpy = vi
      .spyOn(process.stdout, "write")
      .mockImplementation(() => true);
    expect(await main(["--help"])).toBe(0);
    expect(writeSpy).toHaveBeenCalled();
  });

  it("runs export-missing, import-file, prune, and audit end-to-end", async () => {
    const root = makeTempDir();
    try {
      const base = path.join(root, "src", "DemoMod", "Assets", "Translations");
      const enPath = path.join(base, "English", "demo.json");
      const esPath = path.join(base, "Spanish", "demo.json");
      saveJsonDict(enPath, { a: "Anchor", b: "Mast {0}" });
      saveJsonDict(esPath, { a: "Ancla", stale: "Viejo" });

      expect(await main(["--root", root])).toBe(1);

      const exportFile = path.join(root, "missing.json");
      expect(await main(["--root", root, "--export-missing", exportFile])).toBe(
        0,
      );
      const exported = JSON.parse(fs.readFileSync(exportFile, "utf8"));
      const relKey = "src/DemoMod/Assets/Translations/Spanish/demo.json";
      expect(exported).toEqual({ [relKey]: { b: "Mast {0}" } });

      exported[relKey].b = "Mástil {0}";
      fs.writeFileSync(exportFile, JSON.stringify(exported, null, 2), "utf8");
      expect(await main(["--root", root, "--import-file", exportFile])).toBe(0);

      expect(await main(["--root", root])).toBe(0);
      const finalEs = JSON.parse(fs.readFileSync(esPath, "utf8"));
      expect(Object.keys(finalEs)).toEqual(["a", "b"]);
      expect(finalEs.b).toBe("Mástil {0}");

      // Markdown report & context mode
      const mdPath = path.join(root, "report.md");
      expect(await main(["--root", root, "--markdown-report", mdPath])).toBe(0);
      expect(fs.readFileSync(mdPath, "utf8")).toContain(REPORT_MARKER);
      expect(await main(["--root", root, "--context"])).toBe(0);
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });

  it("writes verify report and applies fixes with --fix-verify", async () => {
    const root = makeTempDir();
    try {
      const base = path.join(root, "src", "DemoMod", "Assets", "Translations");
      const enPath = path.join(base, "English", "demo.json");
      const esPath = path.join(base, "Spanish", "demo.json");
      saveJsonDict(enPath, { a: "Anchor", b: "Mast {0}" });
      saveJsonDict(esPath, { a: "Ancla", b: "Palo {0}" });
      const reportPath = path.join(root, "verify.json");
      const rel = "src/DemoMod/Assets/Translations/Spanish/demo.json";
      const common = ["--root", root, "--verify-file", reportPath];

      const verifyCode = await main([...common, "--verify"], {
        detectGpuVramBytesFn: () => null,
        discoverSecondaryOllamaUrlFn: async () => null,
        listOllamaModelsFn: async () => [{ name: "gemma3:12b", size: 1 }],
        verifyTranslationsFn: async () => ({
          b: { reason: "wrong term", suggestion: "" },
        }),
      });
      expect(verifyCode).toBe(1);
      expect(JSON.parse(fs.readFileSync(reportPath, "utf8"))).toEqual({
        [rel]: {
          b: {
            reason: "wrong term",
            source: "Mast {0}",
            suggestion: "",
            translation: "Palo {0}",
          },
        },
      });

      const fixCode = await main([...common, "--fix-verify"], {
        detectGpuVramBytesFn: () => null,
        discoverSecondaryOllamaUrlFn: async () => null,
        fixVerifiedFn: async () => ({
          fixed: { b: "Mástil {0}" },
          unfixed: [],
        }),
        listOllamaModelsFn: async () => [{ name: "gemma3:12b", size: 1 }],
      });
      expect(fixCode).toBe(0);
      expect(JSON.parse(fs.readFileSync(esPath, "utf8")).b).toBe("Mástil {0}");
      expect(fs.existsSync(reportPath)).toBe(false);
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });

  it("skips --fix-verify entries edited since --verify without calling Ollama", async () => {
    const root = makeTempDir();
    try {
      const base = path.join(root, "src", "DemoMod", "Assets", "Translations");
      saveJsonDict(path.join(base, "English", "demo.json"), { a: "Anchor" });
      const esPath = path.join(base, "Spanish", "demo.json");
      saveJsonDict(esPath, { a: "Áncora" });
      const reportPath = path.join(root, "verify.json");
      const rel = "src/DemoMod/Assets/Translations/Spanish/demo.json";
      fs.writeFileSync(
        reportPath,
        JSON.stringify({
          [rel]: {
            a: {
              reason: "x",
              source: "Anchor",
              suggestion: "",
              translation: "Ancle",
            },
          },
        }),
        "utf8",
      );

      const code = await main(
        ["--root", root, "--verify-file", reportPath, "--fix-verify"],
        {
          fixVerifiedFn: async () => {
            throw new Error("unexpected Ollama call");
          },
          listOllamaModelsFn: async () => {
            throw new Error("unexpected model list");
          },
        },
      );
      expect(code).toBe(0);
      expect(fs.existsSync(reportPath)).toBe(false);
      expect(JSON.parse(fs.readFileSync(esPath, "utf8"))).toEqual({
        a: "Áncora",
      });
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });

  it("handles --fix, --verify --fix auto-apply, --prune-only, and Ollama errors", async () => {
    const root = makeTempDir();
    try {
      // Empty root returns 0
      expect(await main(["--root", root])).toBe(0);

      const base = path.join(root, "src", "DemoMod", "Assets", "Translations");
      saveJsonDict(path.join(base, "English", "demo.json"), {
        a: "Anchor",
        b: "Mast",
      });
      const esPath = path.join(base, "Spanish", "demo.json");
      saveJsonDict(esPath, { a: "Ancla", extra: "Old" });

      // Ollama unreachable returns exit code 2
      expect(
        await main(["--root", root, "--fix"], {
          discoverSecondaryOllamaUrlFn: async () => null,
          listOllamaModelsFn: async () => {
            throw new Error("connection refused");
          },
        }),
      ).toBe(2);

      // --fix translates missing keys and prunes extra
      expect(
        await main(["--root", root, "--fix", "--only", "Spanish"], {
          detectGpuVramBytesFn: () => 16 * 1024 ** 3,
          discoverSecondaryOllamaUrlFn: async () => "http://127.0.0.1:11435",
          listOllamaModelsFn: async () => [{ name: "gemma3:12b", size: 1 }],
          translateKeysFn: async ({ onBatchDone }) => {
            onBatchDone?.({ b: "Mástil" });
            return { accepted: { b: "Mástil" }, failed: [] };
          },
        }),
      ).toBe(0);
      expect(JSON.parse(fs.readFileSync(esPath, "utf8"))).toEqual({
        a: "Ancla",
        b: "Mástil",
      });

      // --verify --fix auto-applies valid suggestion
      const verifyPath = path.join(root, "verify-auto.json");
      expect(
        await main(
          ["--root", root, "--verify", "--fix", "--verify-file", verifyPath],
          {
            detectGpuVramBytesFn: () => null,
            discoverSecondaryOllamaUrlFn: async () => null,
            listOllamaModelsFn: async () => [{ name: "gemma3:12b", size: 1 }],
            verifyTranslationsFn: async () => ({
              b: { reason: "accent", suggestion: "Mástil!" },
            }),
          },
        ),
      ).toBe(0);
      expect(JSON.parse(fs.readFileSync(esPath, "utf8")).b).toBe("Mástil!");

      // --prune-only aligns without Ollama
      saveJsonDict(esPath, { a: "Ancla", b: "Mástil!", stale: "x" });
      expect(await main(["--root", root, "--prune-only"])).toBe(0);
      expect(Object.keys(JSON.parse(fs.readFileSync(esPath, "utf8")))).toEqual([
        "a",
        "b",
      ]);

      // Parse error returns 1
      fs.writeFileSync(esPath, "{broken", "utf8");
      expect(await main(["--root", root])).toBe(1);
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });

  it("selects a dedicated verifyModel when verifyOllamaUrl runs a higher-tier swarm peer", async () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "sync-verify-peer-"));
    try {
      const base = path.join(root, "src", "DemoMod", "Assets", "Translations");
      saveJsonDict(path.join(base, "English", "demo.json"), { a: "Anchor" });
      saveJsonDict(path.join(base, "Spanish", "demo.json"), { a: "Ancla" });

      let usedVerifyModel = "";
      let usedVerifyUrl = "";
      const code = await main(
        ["--root", root, "--verify", "--only", "Spanish"],
        {
          detectGpuVramBytesFn: () => 16 * 1024 ** 3,
          discoverOllamaWorkersFn: async () => [
            {
              id: "win-primary:primary",
              isLocal: true,
              label: "RTX 5080",
              latencyMs: 5,
              maxConcurrency: 1,
              models: ["gemma4:12b"],
              source: "inventory",
              url: "http://127.0.0.1:11434",
              vramGb: 16,
            },
            {
              id: "mac-studio:ethernet",
              isLocal: false,
              label: "Mac Studio 64GB",
              latencyMs: 25,
              maxConcurrency: 1,
              models: ["qwen4:35b-a3b"],
              source: "inventory",
              unifiedMemory: true,
              url: "http://100.13.37.236:11434",
              vramGb: 48,
            },
          ],
          discoverSecondaryOllamaUrlFn: async () => null,
          listOllamaModelsFn: async () => [
            { name: "gemma4:12b", size: 8 * 1024 ** 3 },
          ],
          verifyTranslationsFn: async ({ model, ollamaUrl }) => {
            usedVerifyModel = model;
            usedVerifyUrl = ollamaUrl;
            return {};
          },
        },
      );
      expect(code).toBe(0);
      expect(usedVerifyUrl).toBe("http://100.13.37.236:11434");
      expect(usedVerifyModel).toBe("qwen4:35b-a3b");
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });

  it("prefers translategemma for --fix while keeping reasoning models for --verify", async () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "sync-translategemma-"));
    try {
      const base = path.join(root, "src", "DemoMod", "Assets", "Translations");
      saveJsonDict(path.join(base, "English", "demo.json"), {
        a: "Anchor",
        b: "Mast",
      });
      saveJsonDict(path.join(base, "Spanish", "demo.json"), { a: "Ancla" });

      let usedFixModel = "";
      let usedVerifyModel = "";
      const gb = 1024 ** 3;
      const code = await main(
        ["--root", root, "--fix", "--verify", "--only", "Spanish"],
        {
          detectGpuVramBytesFn: () => 16 * gb,
          discoverSecondaryOllamaUrlFn: async () => null,
          listOllamaModelsFn: async () => [
            { name: "translategemma:27b", size: 17 * gb },
            { name: "translategemma:12b", size: 8 * gb },
            { name: "gemma4:12b", size: 8 * gb },
          ],
          translateKeysFn: async ({ model, onBatchDone }) => {
            usedFixModel = model;
            onBatchDone?.({ b: "Mástil" });
            return { accepted: { b: "Mástil" }, failed: [] };
          },
          verifyTranslationsFn: async ({ model }) => {
            usedVerifyModel = model;
            return {};
          },
        },
      );
      expect(code).toBe(0);
      expect(usedFixModel).toBe("translategemma:12b");
      expect(usedVerifyModel).toBe("gemma4:12b");
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });

  it("handles coder model warnings, --languages scaffolding, verbose batch logs, and error branches", async () => {
    const root = makeTempDir();
    try {
      const modDir = path.join(root, "src", "DemoMod");
      const base = path.join(modDir, "Assets", "Translations");
      saveJsonDict(path.join(base, "English", "demo.json"), {
        a: "Anchor {0}",
        b: "Mast",
      });
      const esPath = path.join(base, "Spanish", "demo.json");
      saveJsonDict(esPath, { a: "Ancla {0}", b: "Palo" });
      fs.writeFileSync(
        path.join(modDir, "ModTranslations.cs"),
        'public static string AnchorLabel = SafeLocalize("$a");\n',
        "utf8",
      );
      fs.writeFileSync(
        path.join(modDir, "Use.cs"),
        'var x = AnchorLabel;\nvar y = Localize("$b");\n',
        "utf8",
      );

      // --context with both bound variable and direct reference
      expect(await main(["--root", root, "--context"])).toBe(0);

      // --languages scaffolds a new language (French)
      expect(
        await main([
          "--root",
          root,
          "--languages",
          "French",
          "--only",
          "French",
        ]),
      ).toBe(1);

      // --import-file skips token mismatch
      const badImport = path.join(root, "bad-import.json");
      fs.writeFileSync(
        badImport,
        JSON.stringify({
          "src/DemoMod/Assets/Translations/Spanish/demo.json": {
            a: "Ancla without placeholder",
          },
        }),
        "utf8",
      );
      expect(await main(["--root", root, "--import-file", badImport])).toBe(0);
      expect(JSON.parse(fs.readFileSync(esPath, "utf8")).a).toBe("Ancla {0}");

      // Coder model skips auto-apply in --verify --fix and skips --fix-verify
      const verifyPath = path.join(root, "coder-verify.json");
      expect(
        await main(
          [
            "--root",
            root,
            "--verify",
            "--fix-verify",
            "--verbose",
            "--verify-file",
            verifyPath,
          ],
          {
            detectGpuVramBytesFn: () => null,
            discoverSecondaryOllamaUrlFn: async () => null,
            listOllamaModelsFn: async () => [
              { name: "qwen2.5-coder:14b", size: 1 },
            ],
            verifyTranslationsFn: async () => ({
              b: { reason: "term", suggestion: "Mástil" },
            }),
          },
        ),
      ).toBe(1);

      // Invalid verify report returns 1
      fs.writeFileSync(verifyPath, "{bad", "utf8");
      expect(
        await main([
          "--root",
          root,
          "--fix-verify",
          "--verify-file",
          verifyPath,
        ]),
      ).toBe(1);

      // Verbose translate + verify + non-400 error + single-key timeout + fix retry error
      const { accepted, failed } = await translateKeysWithValidation({
        batchSize: 1,
        maxRetries: 0,
        missingMap: { a: "Anchor {0}" },
        model: "gemma3:12b",
        ollamaUrl: "http://localhost:11434",
        sourceLang: "English",
        targetLang: "Spanish",
        translateBatchFn: async ({ statsOut }) => {
          if (statsOut) {
            statsOut.tokPerSec = 42.5;
          }
          return { a: "Ancla {0}" };
        },
        verbose: true,
      });
      expect(accepted).toEqual({ a: "Ancla {0}" });
      expect(failed).toEqual([]);

      // Single-key timeout and non-400 HTTP error in verifyTranslationsWithOllama
      const errIssues = await verifyTranslationsWithOllama({
        batchSize: 1,
        model: "gemma3:12b",
        ollamaUrl: "http://localhost:11434",
        sourceData: { a: "Anchor", b: "Mast" },
        sourceLang: "English",
        targetData: { a: "Ancla", b: "Palo" },
        targetLang: "Spanish",
        verbose: true,
        verifyBatchFn: async ({ batch }) => {
          if ("a" in batch) {
            throw new OllamaTimeoutError("timeout");
          }
          throw new OllamaHttpError(500, "Server Error", "http://x");
        },
      });
      expect(errIssues).toEqual({});

      // fixVerifiedTranslations handles batch failure
      const fixErr = await fixVerifiedTranslations({
        entries: {
          b: {
            reason: "wrong",
            source: "Mast",
            suggestion: "",
            translation: "Palo",
          },
        },
        fixBatchFn: async () => {
          throw new Error("network error");
        },
        maxRetries: 0,
        model: "gemma3:12b",
        ollamaUrl: "http://localhost:11434",
        sourceLang: "English",
        targetLang: "Spanish",
      });
      expect(fixErr.fixed).toEqual({});
      expect(fixErr.unfixed).toEqual(["b"]);
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });

  it("discovers translation sets across multiple modular mod folders", () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "vv-mod-trans-"));
    try {
      const modA = path.join(
        root,
        "src",
        "PowerSystem",
        "Assets",
        "Translations",
      );
      const modB = path.join(
        root,
        "src",
        "VehicleRails",
        "Assets",
        "Translations",
      );
      fs.mkdirSync(path.join(modA, "English"), { recursive: true });
      fs.mkdirSync(path.join(modA, "Spanish"), { recursive: true });
      fs.mkdirSync(path.join(modB, "English"), { recursive: true });
      fs.writeFileSync(
        path.join(modA, "English", "powersystem.json"),
        JSON.stringify({ k1: "Power" }),
      );
      fs.writeFileSync(
        path.join(modA, "Spanish", "powersystem.json"),
        JSON.stringify({ k1: "Energía" }),
      );
      fs.writeFileSync(
        path.join(modB, "English", "rails.json"),
        JSON.stringify({ r1: "Rail" }),
      );

      const sets = discoverTranslationSets(root, "English");
      expect(sets).toHaveLength(2);
      expect(
        sets.some(
          (s) =>
            s.sourcePath.endsWith("powersystem.json") && s.targets.length === 1,
        ),
      ).toBe(true);
      expect(sets.some((s) => s.sourcePath.endsWith("rails.json"))).toBe(true);
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });
});

function makeNdjsonResponse(chunks: unknown[]): Response {
  const encoder = new TextEncoder();
  const body = new ReadableStream<Uint8Array>({
    start(controller) {
      for (const chunk of chunks) {
        controller.enqueue(encoder.encode(`${JSON.stringify(chunk)}\n`));
      }
      controller.close();
    },
  });
  return new Response(body, {
    headers: { "Content-Type": "application/x-ndjson" },
    status: 200,
    statusText: "OK",
  });
}

function makeMockWriteStream(): {
  output: () => string;
  stream: NodeJS.WriteStream;
} {
  const chunks: string[] = [];
  const writable = new Writable({
    write(chunk, _enc, cb) {
      chunks.push(String(chunk));
      cb();
    },
  });
  const stream = Object.assign(writable, {
    columns: 120,
    isTTY: true,
    rows: 40,
  }) as unknown as NodeJS.WriteStream;
  return { output: () => chunks.join(""), stream };
}

describe("streaming Ollama chat and multi-GPU / multi-host translation swarm", () => {
  it("streams NDJSON progress chunks and handles abort/timeout/HTTP errors in requestChatInterruptible", async () => {
    const progressEvents: Array<{ tokens: number; tokPerSec: number }> = [];
    const payload = await requestChatInterruptible(
      "http://100.13.37.62:11434/api/chat",
      { messages: [], model: "gemma4:12b", stream: false },
      10,
      {
        deps: {
          fetch: async () =>
            makeNdjsonResponse([
              { done: false, message: { content: '{"a":' } },
              { done: false, message: { content: '"Ancla"}' } },
              {
                done: true,
                eval_count: 20,
                eval_duration: 500_000_000,
                message: { content: "" },
              },
            ]),
        },
        onProgress: (p) =>
          progressEvents.push({ tokens: p.tokens, tokPerSec: p.tokPerSec }),
      },
    );

    expect((payload.message as { content: string }).content).toBe(
      '{"a":"Ancla"}',
    );
    expect(payload.eval_count).toBe(20);
    expect(progressEvents.length).toBeGreaterThanOrEqual(1);

    // HTTP error in streaming path
    await expect(
      requestChatInterruptible(
        "http://100.13.37.62:11434/api/chat",
        { messages: [], model: "gemma4:12b" },
        5,
        {
          deps: {
            fetch: async () => makeJsonResponse({}, 502, "Bad Gateway"),
          },
          onProgress: () => {},
        },
      ),
    ).rejects.toThrow(OllamaHttpError);

    // Abort and timeout in streaming path
    const abortedController = new AbortController();
    abortedController.abort();
    await expect(
      requestChatInterruptible(
        "http://100.13.37.62:11434/api/chat",
        { messages: [], model: "gemma4:12b" },
        5,
        {
          onProgress: () => {},
          signal: abortedController.signal,
        },
      ),
    ).rejects.toThrow(UserInterruptError);

    const blockingFetch: typeof fetch = (_url, init) =>
      new Promise((_resolve, reject) => {
        init?.signal?.addEventListener("abort", () => {
          reject(new DOMException("Aborted", "AbortError"));
        });
      });
    await expect(
      requestChatInterruptible(
        "http://100.13.37.62:11434/api/chat",
        { messages: [], model: "gemma4:12b" },
        0.02,
        {
          deps: { fetch: blockingFetch },
          onProgress: () => {},
        },
      ),
    ).rejects.toThrow(OllamaTimeoutError);
  });

  it("resolves per-GPU models, orders workers by mode, computes auto-sharding, and identifies offline inventory peers", async () => {
    const gb = 1024 ** 3;
    const workers: DiscoveredOllamaWorker[] = [
      {
        agentId: "win-primary",
        gpu: "RTX 5080 16GB",
        id: "win-primary:primary",
        isLocal: true,
        label: "Windows Primary / primary",
        latencyMs: 5,
        maxConcurrency: 1,
        modelInfos: [
          { name: "translategemma:12b", size: 8 * gb },
          { name: "gemma4:12b", size: 8 * gb },
        ],
        models: ["translategemma:12b", "gemma4:12b"],
        role: "primary",
        source: "inventory",
        url: "http://100.13.37.62:11434",
        vramGb: 16,
      },
      {
        agentId: "win-primary",
        gpu: "RTX 3090 Ti 24GB",
        id: "win-primary:secondary-egpu",
        isLocal: true,
        label: "Windows Primary / secondary-egpu",
        latencyMs: 6,
        maxConcurrency: 1,
        modelInfos: [
          { name: "translategemma:27b", size: 17 * gb },
          { name: "qwen3.8:27b", size: 17 * gb },
        ],
        models: ["translategemma:27b", "qwen3.8:27b"],
        role: "secondary",
        source: "inventory",
        url: "http://100.13.37.62:11435",
        vramGb: 24,
      },
      {
        agentId: "mac-studio",
        gpu: "Apple Silicon (64GB Unified)",
        id: "mac-studio:ethernet",
        isLocal: false,
        label: "Mac Studio 64GB / ethernet",
        latencyMs: 18,
        maxConcurrency: 1,
        modelInfos: [{ name: "qwen4:35b-a3b", size: 36 * gb }],
        models: ["qwen4:35b-a3b"],
        role: "peer",
        source: "inventory",
        unifiedMemory: true,
        url: "http://100.13.37.236:11434",
        vramGb: 48,
      },
    ];

    const { errors, resolved } = await resolveTranslationWorkers({
      requestedModel: null,
      workers,
    });
    expect(errors).toEqual([]);
    expect(resolved).toHaveLength(3);

    const byId = new Map(resolved.map((w) => [w.id, w]));
    expect(byId.get("win-primary:primary")?.fixModel).toBe(
      "translategemma:12b",
    );
    expect(byId.get("win-primary:primary")?.verifyModel).toBe("gemma4:12b");
    expect(byId.get("win-primary:secondary-egpu")?.fixModel).toBe(
      "translategemma:27b",
    );
    expect(byId.get("win-primary:secondary-egpu")?.verifyModel).toBe(
      "qwen3.8:27b",
    );
    expect(byId.get("mac-studio:ethernet")?.fixModel).toBe("qwen4:35b-a3b");
    expect(byId.get("mac-studio:ethernet")?.verifyModel).toBe("qwen4:35b-a3b");

    // Verify mode prioritizes Mac Studio's qwen4:35b-a3b first; translate mode prioritizes translategemma:27b first.
    expect(sortWorkersForMode(resolved, "verify")[0].id).toBe(
      "mac-studio:ethernet",
    );
    expect(sortWorkersForMode(resolved, "translate")[0].id).toBe(
      "win-primary:secondary-egpu",
    );

    // Auto-sharding splits 14 keys across 3 workers (5 + 5 + 4), but respects explicit --batch-size.
    expect(
      computeEffectiveBatchSize({
        batchSize: 20,
        batchSizeExplicit: false,
        fileKeyCounts: [14],
        workerCount: 3,
      }),
    ).toBe(5);
    expect(
      computeEffectiveBatchSize({
        batchSize: 20,
        batchSizeExplicit: true,
        fileKeyCounts: [14],
        workerCount: 3,
      }),
    ).toBe(20);
    expect(
      computeEffectiveBatchSize({
        batchSize: 20,
        batchSizeExplicit: false,
        fileKeyCounts: [14, 14, 14],
        workerCount: 3,
      }),
    ).toBe(20);

    // Offline inventory deduplicates Ethernet + Wi-Fi aliases for an offline Mac Studio.
    const inventory: AgentsInventory = {
      agents: [
        {
          endpoints: [
            {
              gpu: "RTX 5080 16GB",
              name: "primary",
              role: "primary",
              url: "http://100.13.37.62:11434",
            },
          ],
          id: "win-primary",
          name: "Windows Primary",
        },
        {
          endpoints: [
            {
              gpu: "Apple Silicon (64GB Unified)",
              name: "ethernet",
              role: "peer",
              url: "http://100.13.37.236:11434",
            },
            {
              gpu: "Apple Silicon (64GB Unified)",
              name: "wifi",
              role: "peer",
              url: "http://100.13.37.54:11434",
            },
          ],
          id: "mac-studio",
          name: "Mac Studio 64GB",
        },
      ],
      defaults: {
        broadcast: "100.255.255.255",
        healthPath: "/api/tags",
        healthTimeoutMs: 1000,
        wolPort: 9,
      },
    };
    const offline = findOfflineInventoryWorkers([workers[0]], {
      inventory,
      reason: "offline / did not respond after WoL",
    });
    expect(offline).toHaveLength(1);
    expect(offline[0].id).toBe("mac-studio:ethernet");

    expect(
      formatShortTranslationLabel(
        "src/VehicleCore/Assets/Translations/Chinese/vehiclecore.json",
      ),
    ).toBe("VehicleCore/vehiclecore.json");
    expect(formatWorkerHeader(resolved[2], "qwen4:35b-a3b")).toContain(
      "Apple Silicon (64GB Unified) [48GB Unified]",
    );
    expect(
      formatSwarmRosterSummary(resolved, offline, "translate").join("\n"),
    ).toContain("[OFFLINE]");
    expect(
      formatSwarmCompletionSummary(
        [
          {
            avgTokPerSec: 64.2,
            benched: false,
            elapsedSec: 5.1,
            errors: 0,
            gpu: "RTX 5080 16GB",
            id: "win-primary:primary",
            keysDone: 14,
            label: "Windows Primary / primary",
            model: "gemma4:12b",
            tasksCompleted: 1,
            url: "http://100.13.37.62:11434",
          },
        ],
        offline,
        5.1,
        "translate",
      ).join("\n"),
    ).toContain("64.2 tok/s");
  });

  it("renders per-GPU/host Listr2 GUI, distributes batches across RTX 5080 + RTX 3090 Ti + Mac Studio, and fails over cleanly", async () => {
    const mockOut = makeMockWriteStream();
    const workers = [
      {
        agentId: "win-primary",
        fixModel: "gemma4:12b",
        gpu: "RTX 5080 16GB",
        id: "win-primary:primary",
        isFixCoder: false,
        isLocal: true,
        isVerifyCoder: false,
        label: "Windows Primary / primary",
        latencyMs: 5,
        url: "http://100.13.37.62:11434",
        verifyModel: "gemma4:12b",
        vramGb: 16,
      },
      {
        agentId: "win-primary",
        fixModel: "qwen3.8:27b",
        gpu: "RTX 3090 Ti 24GB",
        id: "win-primary:secondary-egpu",
        isFixCoder: false,
        isLocal: true,
        isVerifyCoder: false,
        label: "Windows Primary / secondary-egpu",
        latencyMs: 6,
        url: "http://100.13.37.62:11435",
        verifyModel: "qwen3.8:27b",
        vramGb: 24,
      },
      {
        agentId: "mac-studio",
        fixModel: "qwen4:35b-a3b",
        gpu: "Apple Silicon (64GB Unified)",
        id: "mac-studio:ethernet",
        isFixCoder: false,
        isLocal: false,
        isVerifyCoder: false,
        label: "Mac Studio 64GB / ethernet",
        latencyMs: 12,
        unifiedMemory: true,
        url: "http://100.13.37.236:11434",
        verifyModel: "qwen4:35b-a3b",
        vramGb: 48,
      },
    ];

    const tasks = [
      "Chinese",
      "French",
      "German",
      "Russian",
      "Spanish",
      "Ukrainian",
    ].map((language) => ({
      batchIndex: 1,
      batchTotal: 1,
      fileRel: `src/VehicleCore/Assets/Translations/${language}/vehiclecore.json`,
      id: `fix:${language}`,
      keyCount: 14,
      language,
      payload: { language },
      shortFile: "VehicleCore/vehiclecore.json",
    }));

    const usedWorkers = new Set<string>();
    const res = await runTranslationSwarm({
      execute: async (task, worker, { onProgress }) => {
        usedWorkers.add(worker.id);
        onProgress?.({ elapsedSec: 0.2, tokens: 11, tokPerSec: 55.0 });
        await new Promise((r) => setTimeout(r, 15));
        return {
          acceptedCount: task.keyCount,
          failedCount: 0,
          result: `${worker.id}:${task.language}`,
          tokPerSec: 60.0,
        };
      },
      mode: "translate",
      offlineWorkers: [
        {
          gpu: "Offline GPU",
          id: "offline:peer",
          label: "Offline Box / peer",
          reason: "offline / did not respond after WoL",
          url: "http://100.13.37.99:11434",
        },
      ],
      outputStream: mockOut.stream,
      tasks,
      useGui: true,
      workers,
    });

    expect(res.failedTasks).toEqual([]);
    expect(res.results).toHaveLength(6);
    expect(usedWorkers.size).toBe(3);

    const rendered = mockOut.output();
    expect(rendered).toContain("RTX 5080 16GB");
    expect(rendered).toContain("RTX 3090 Ti 24GB");
    expect(rendered).toContain("Apple Silicon (64GB Unified)");
    expect(rendered).toContain("Offline Box / peer");

    // Failover & worker benching test: broken worker fails twice, tasks requeue to healthy worker
    const failoverRes = await runTranslationSwarm({
      execute: async (task, worker) => {
        if (worker.id === "mac-studio:ethernet") {
          throw new Error("ECONNRESET");
        }
        return {
          acceptedCount: task.keyCount,
          failedCount: 0,
          result: task.language,
          tokPerSec: 50,
        };
      },
      maxConsecutiveWorkerErrors: 2,
      maxTaskRequeues: 1,
      mode: "translate",
      tasks: tasks.slice(0, 4),
      useGui: false,
      workers: [workers[0], workers[2]],
    });
    expect(failoverRes.failedTasks).toEqual([]);
    expect(failoverRes.results).toHaveLength(4);
    expect(failoverRes.benchedWorkers).toContain("mac-studio:ethernet");
  });

  it("distributes real --fix, --verify (with HTTP 400 split), and --fix-verify across all 3 GPUs end-to-end via fetch", async () => {
    const root = makeTempDir();
    try {
      const base = path.join(
        root,
        "src",
        "VehicleCore",
        "Assets",
        "Translations",
      );
      const enDict: Record<string, string> = {};
      for (let i = 1; i <= 14; i += 1) {
        enDict[`valheim_vehicles_key_${i}`] = `Label ${i}`;
      }
      saveJsonDict(path.join(base, "English", "vehiclecore.json"), enDict);
      for (const lang of ["Chinese", "French", "Ukrainian"]) {
        saveJsonDict(path.join(base, lang, "vehiclecore.json"), {});
      }

      const gb = 1024 ** 3;
      const swarmWorkers: DiscoveredOllamaWorker[] = [
        {
          agentId: "win-primary",
          gpu: "RTX 5080 16GB",
          id: "win-primary:primary",
          isLocal: true,
          label: "Windows Primary / primary",
          latencyMs: 5,
          maxConcurrency: 1,
          modelInfos: [{ name: "gemma4:12b", size: 8 * gb }],
          models: ["gemma4:12b"],
          role: "primary",
          source: "inventory",
          url: "http://100.13.37.62:11434",
          vramGb: 16,
        },
        {
          agentId: "win-primary",
          gpu: "RTX 3090 Ti 24GB",
          id: "win-primary:secondary-egpu",
          isLocal: true,
          label: "Windows Primary / secondary-egpu",
          latencyMs: 6,
          maxConcurrency: 1,
          modelInfos: [{ name: "qwen3.8:27b", size: 17 * gb }],
          models: ["qwen3.8:27b"],
          role: "secondary",
          source: "inventory",
          url: "http://100.13.37.62:11435",
          vramGb: 24,
        },
        {
          agentId: "mac-studio",
          gpu: "Apple Silicon (64GB Unified)",
          id: "mac-studio:ethernet",
          isLocal: false,
          label: "Mac Studio 64GB / ethernet",
          latencyMs: 12,
          maxConcurrency: 1,
          modelInfos: [{ name: "qwen4:35b-a3b", size: 36 * gb }],
          models: ["qwen4:35b-a3b"],
          role: "peer",
          source: "inventory",
          unifiedMemory: true,
          url: "http://100.13.37.236:11434",
          vramGb: 48,
        },
      ];

      const hostsHitDuringFix = new Set<string>();
      const fixFetch: typeof fetch = async (input, init) => {
        const url = String(input);
        const host = new URL(url).origin;
        hostsHitDuringFix.add(host);
        const body = JSON.parse(String(init?.body ?? "{}")) as {
          messages: Array<{ content: string }>;
        };
        const userJson = JSON.parse(body.messages[1].content) as Record<
          string,
          string
        >;
        await new Promise((r) => setTimeout(r, 15));
        const translated = Object.fromEntries(
          Object.entries(userJson).map(([k, v]) => [k, `TR:${v}`]),
        );
        return makeJsonResponse({
          eval_count: 40,
          eval_duration: 500_000_000,
          message: { content: JSON.stringify(translated) },
        });
      };

      const fixCode = await main(["--root", root, "--fix", "--no-gui"], {
        discoverOllamaWorkersFn: async () => swarmWorkers,
        discoverSecondaryOllamaUrlFn: async () => null,
        ollamaDeps: { fetch: fixFetch },
      });
      expect(fixCode).toBe(0);
      expect(hostsHitDuringFix.size).toBe(3);

      // Verify pass across all 3 files with an HTTP 400 split on one batch, followed by --fix-verify
      const verifyFile = path.join(root, "swarm-verify.json");
      let triggered400 = false;
      const verifyFetch: typeof fetch = async (_input, init) => {
        const body = JSON.parse(String(init?.body ?? "{}")) as {
          messages: Array<{ content: string }>;
        };
        const batch = JSON.parse(body.messages[1].content) as Record<
          string,
          { source: string; translation: string }
        >;
        if (!triggered400 && Object.keys(batch).length > 4) {
          triggered400 = true;
          return makeJsonResponse({}, 400, "Bad Request");
        }
        const issues: Record<string, { reason: string; suggestion: string }> =
          {};
        if ("valheim_vehicles_key_1" in batch) {
          issues.valheim_vehicles_key_1 = {
            reason: "improve phrasing",
            suggestion: "Better Label 1",
          };
        }
        return makeJsonResponse({
          eval_count: 30,
          eval_duration: 500_000_000,
          message: { content: JSON.stringify(issues) },
        });
      };

      const verifyCode = await main(
        ["--root", root, "--verify", "--no-gui", "--verify-file", verifyFile],
        {
          discoverOllamaWorkersFn: async () => swarmWorkers,
          discoverSecondaryOllamaUrlFn: async () => null,
          ollamaDeps: { fetch: verifyFetch },
        },
      );
      expect(verifyCode).toBe(1);
      expect(triggered400).toBe(true);

      const fixVerifyFetch: typeof fetch = async (_input, init) => {
        const body = JSON.parse(String(init?.body ?? "{}")) as {
          messages: Array<{ content: string }>;
        };
        const batch = JSON.parse(body.messages[1].content) as Record<
          string,
          { suggestion?: string }
        >;
        const fixes = Object.fromEntries(
          Object.entries(batch).map(([k, v]) => [k, v.suggestion || "Fixed"]),
        );
        return makeJsonResponse({
          eval_count: 20,
          eval_duration: 400_000_000,
          message: { content: JSON.stringify(fixes) },
        });
      };

      const fixVerifyCode = await main(
        [
          "--root",
          root,
          "--fix-verify",
          "--no-gui",
          "--verify-file",
          verifyFile,
        ],
        {
          discoverOllamaWorkersFn: async () => swarmWorkers,
          discoverSecondaryOllamaUrlFn: async () => null,
          ollamaDeps: { fetch: fixVerifyFetch },
        },
      );
      expect(fixVerifyCode).toBe(0);
      expect(fs.existsSync(verifyFile)).toBe(false);
      const zhFinal = JSON.parse(
        fs.readFileSync(path.join(base, "Chinese", "vehiclecore.json"), "utf8"),
      );
      expect(zhFinal.valheim_vehicles_key_1).toBe("Better Label 1");
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });

  it("does not duplicate completed task lines in the Listr2 GUI bottomBar and caps retained lines per worker", async () => {
    const mockOut = makeMockWriteStream();
    const workers = [
      {
        agentId: "win-primary",
        fixModel: "gemma4:12b",
        gpu: "RTX 5080 16GB",
        id: "win-primary:primary",
        isFixCoder: false,
        isLocal: true,
        isVerifyCoder: false,
        label: "Windows Primary / primary",
        latencyMs: 5,
        url: "http://100.13.37.62:11434",
        verifyModel: "gemma4:12b",
        vramGb: 16,
      },
    ];

    const languages = [
      "Chinese",
      "French",
      "German",
      "Russian",
      "Spanish",
      "Ukrainian",
    ];
    const tasks = languages.map((language) => ({
      batchIndex: 1,
      batchTotal: 1,
      fileRel: `src/VehicleCore/Assets/Translations/${language}/vehiclecore.json`,
      id: `fix:${language}`,
      keyCount: 5,
      language,
      payload: { language },
      shortFile: "VehicleCore/vehiclecore.json",
    }));

    const res = await runTranslationSwarm({
      execute: async (task) => ({
        acceptedCount: task.keyCount,
        failedCount: 0,
        result: task.language,
        tokPerSec: 60,
      }),
      mode: "translate",
      outputStream: mockOut.stream,
      tasks,
      useGui: true,
      workers,
    });

    expect(res.results).toHaveLength(6);
    const rendered = mockOut.output();
    // Each completed line must appear exactly once (no quadratic duplication from re-emitting full history).
    for (const language of languages) {
      const pattern = new RegExp(
        `\\[OK\\] ${language} · VehicleCore/vehiclecore\\.json`,
        "g",
      );
      const matches = rendered.match(pattern) ?? [];
      expect(matches.length).toBe(1);
    }
    const okLines = rendered
      .split(/\r?\n/)
      .filter((line) => line.includes("[OK]"));
    expect(okLines).toHaveLength(6);
    // Every output line emitted as a single entry keeps a consistent Listr2 output prefix (›).
    for (const line of okLines) {
      expect(line.trimStart().startsWith("›")).toBe(true);
    }
  });

  it("reports clear errors for Ollama stream error chunks and empty/truncated JSON responses", async () => {
    const emptyFetch: typeof fetch = async () =>
      makeJsonResponse({
        done_reason: "length",
        message: { content: "" },
      });

    await expect(
      translateBatchOllama({
        batch: { key_1: "Hello" },
        deps: { fetch: emptyFetch },
        model: "gemma4:12b",
        ollamaUrl: "http://127.0.0.1:11434",
        sourceLang: "English",
        targetLang: "German",
      }),
    ).rejects.toThrow(/empty JSON content.*done_reason: length/i);

    const streamErrFetch: typeof fetch = async () =>
      new Response(
        `${JSON.stringify({ error: "model runner stopped unexpectedly" })}\n`,
        { status: 200 },
      );

    await expect(
      translateBatchOllama({
        batch: { key_1: "Hello" },
        deps: { fetch: streamErrFetch },
        model: "gemma4:12b",
        ollamaUrl: "http://127.0.0.1:11434",
        onProgress: () => {},
        sourceLang: "English",
        targetLang: "German",
      }),
    ).rejects.toThrow(/Ollama stream error: model runner stopped unexpectedly/);
  });

  it("ignores tests/.results and shadow-bin copies during translation discovery", () => {
    const root = makeTempDir();
    try {
      const realEn = path.join(
        root,
        "src",
        "VehicleCore",
        "Assets",
        "Translations",
        "English",
        "vehiclecore.json",
      );
      const realDe = path.join(
        root,
        "src",
        "VehicleCore",
        "Assets",
        "Translations",
        "German",
        "vehiclecore.json",
      );
      const testResultShadow = path.join(
        root,
        "tests",
        ".results",
        "run-123",
        "VehicleCore.Tests",
        "shard-1",
        "shadow-bin",
        "Assets",
        "Translations",
        "English",
        "vehiclecore.json",
      );
      const directShadow = path.join(
        root,
        "shadow-bin",
        "Assets",
        "Translations",
        "English",
        "vehiclecore.json",
      );

      saveJsonDict(realEn, { hello: "Hello" });
      saveJsonDict(realDe, { hello: "Hallo" });
      saveJsonDict(testResultShadow, { hello: "Hello" });
      saveJsonDict(directShadow, { hello: "Hello" });

      const sets = discoverTranslationSets(root, "English");
      expect(sets).toHaveLength(1);
      expect(sets[0].sourcePath).toBe(realEn);
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });

  it("parses --changed and --changed-ref flags", () => {
    const defaults = parseCliArgs([]);
    expect(defaults.changed).toBe(false);
    expect(defaults.changedRef).toBe("HEAD");

    const custom = parseCliArgs(["--changed", "--changed-ref", "origin/main"]);
    expect(custom.changed).toBe(true);
    expect(custom.changedRef).toBe("origin/main");
  });

  it("diffChangedKeys identifies added and modified keys only", () => {
    const base = { same: "Same", edited: "Old Value", removed: "Gone" };
    const current = { same: "Same", edited: "New Value", added: "Brand New" };
    expect([...diffChangedKeys(base, current)].sort()).toEqual([
      "added",
      "edited",
    ]);
    expect([...diffChangedKeys(null, current)].sort()).toEqual([
      "added",
      "edited",
      "same",
    ]);
  });

  it("main --changed --verify --fix-verify only verifies and fixes changed keys", async () => {
    const root = makeTempDir();
    try {
      const enPath = path.join(root, "Translations", "English", "mod.json");
      const frPath = path.join(root, "Translations", "French", "mod.json");
      saveJsonDict(enPath, {
        same: "Hello",
        renamed: "Open Vehicle GUI",
      });
      saveJsonDict(frPath, {
        same: "Bonjour",
        renamed: "HUD de commandes",
      });

      const verifiedKeys: string[] = [];
      const fixedKeys: string[] = [];

      const code = await main(
        ["--root", root, "--changed", "--verify", "--fix-verify", "--no-gui"],
        {
          detectGpuVramBytesFn: async () => 16 * 1024 ** 3,
          getChangedKeysFn: () => new Map([[enPath, new Set(["renamed"])]]),
          listOllamaModelsFn: async () => ["gemma4:12b"],
          verifyTranslationsFn: async ({ sourceData }) => {
            verifiedKeys.push(...Object.keys(sourceData));
            return {
              renamed: {
                reason: "Outdated translation after English rename",
                suggestion: "Ouvrir l'interface du véhicule",
              },
            };
          },
          fixVerifiedFn: async ({ entries }) => {
            fixedKeys.push(...Object.keys(entries));
            return {
              fixed: { renamed: "Ouvrir l'interface du véhicule" },
              unfixed: [],
            };
          },
        },
      );

      expect(code).toBe(0);
      expect(verifiedKeys).toEqual(["renamed"]);
      expect(fixedKeys).toEqual(["renamed"]);
      expect(loadJsonDict(frPath)).toEqual({
        same: "Bonjour",
        renamed: "Ouvrir l'interface du véhicule",
      });

      // When no source keys changed, exits 0 without invoking Ollama.
      const verifySpy = vi.fn(async () => ({}));
      const listSpy = vi.fn(async () => ["gemma4:12b"]);
      const noopCode = await main(
        ["--root", root, "--changed", "--verify", "--fix-verify", "--no-gui"],
        {
          getChangedKeysFn: () => new Map([[enPath, new Set()]]),
          listOllamaModelsFn: listSpy,
          verifyTranslationsFn: verifySpy,
        },
      );
      expect(noopCode).toBe(0);
      expect(listSpy).not.toHaveBeenCalled();
      expect(verifySpy).not.toHaveBeenCalled();
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });

  it("sends think:false for thinking-capable models and falls back on HTTP 400", async () => {
    resetTranslationThinkSupportCache();
    const bodies: Array<Record<string, unknown>> = [];

    const mockFetch: typeof globalThis.fetch = async (_url, init) => {
      const parsed = JSON.parse(String(init?.body ?? "{}")) as Record<
        string,
        unknown
      >;
      bodies.push(parsed);
      if (parsed.model === "gemma4:12b" && parsed.think === false && bodies.length === 2) {
        return new Response('{"error":"model does not support think"}', {
          status: 400,
          statusText: "Bad Request",
        });
      }
      return new Response(
        JSON.stringify({
          done: true,
          done_reason: "stop",
          message: { content: JSON.stringify({ hello: "Bonjour" }) },
        }),
        { headers: { "Content-Type": "application/json" }, status: 200 },
      );
    };

    // 1. Non-thinking model omits `think`
    await translateBatchOllama({
      batch: { hello: "Hello" },
      deps: { fetch: mockFetch },
      model: "gemma3:12b",
      ollamaUrl: "http://127.0.0.1:11434",
      sourceLang: "English",
      targetLang: "French",
    });
    expect(bodies[0].think).toBeUndefined();

    // 2. Thinking-capable model sends `think: false`; if rejected with 400, retries without `think` and caches it
    const translated = await translateBatchOllama({
      batch: { hello: "Hello" },
      deps: { fetch: mockFetch },
      model: "gemma4:12b",
      ollamaUrl: "http://127.0.0.1:11434",
      sourceLang: "English",
      targetLang: "French",
    });
    expect(translated).toEqual({ hello: "Bonjour" });
    expect(bodies[1].think).toBe(false);
    expect(bodies[2].think).toBeUndefined();

    // 3. Subsequent call for the same cached model skips `think`
    await translateBatchOllama({
      batch: { hello: "Hello" },
      deps: { fetch: mockFetch },
      model: "gemma4:12b",
      ollamaUrl: "http://127.0.0.1:11434",
      sourceLang: "English",
      targetLang: "French",
    });
    expect(bodies[3].think).toBeUndefined();

    // 4. Other thinking-capable models (e.g. qwen4:35b-a3b) still send `think: false`
    await translateBatchOllama({
      batch: { hello: "Hello" },
      deps: { fetch: mockFetch },
      model: "qwen4:35b-a3b",
      ollamaUrl: "http://127.0.0.1:11434",
      sourceLang: "English",
      targetLang: "French",
    });
    expect(bodies[4].think).toBe(false);
    resetTranslationThinkSupportCache();
  });
});

describe("unused translation key detection & pruning", () => {
  it("handles empty key arrays cleanly", () => {
    const tmp = makeTempDir();
    try {
      expect(indexUnityAssetKeyUsage(tmp, []).size).toBe(0);
      expect(findUnusedTranslationKeys(tmp, []).size).toBe(0);
    } finally {
      fs.rmSync(tmp, { force: true, recursive: true });
    }
  });

  it("detects references in C#, Unity assets, and _desc siblings", () => {
    const tmp = makeTempDir();
    try {
      const csDir = path.join(tmp, "src", "Mod");
      const prefabDir = path.join(tmp, "src", "Mod.Unity", "Prefabs");
      fs.mkdirSync(csDir, { recursive: true });
      fs.mkdirSync(prefabDir, { recursive: true });

      fs.writeFileSync(
        path.join(csDir, "ModTranslations.cs"),
        'public static string Hull = SafeLocalize("$valheim_vehicles_hull");\n',
        "utf8",
      );
      fs.writeFileSync(
        path.join(prefabDir, "panel.prefab"),
        "m_Text: $mb_panel_cancel\n",
        "utf8",
      );

      const keys = [
        "valheim_vehicles_hull",
        "valheim_vehicles_hull_desc",
        "mb_panel_cancel",
        "valheim_vehicles_orphan_key",
        "valheim_vehicles_orphan_desc",
      ];

      const unityRefs = indexUnityAssetKeyUsage(tmp, keys);
      expect([...unityRefs]).toEqual(["mb_panel_cancel"]);

      const unused = findUnusedTranslationKeys(tmp, keys);
      expect([...unused].sort()).toEqual([
        "valheim_vehicles_orphan_desc",
        "valheim_vehicles_orphan_key",
      ]);
    } finally {
      fs.rmSync(tmp, { force: true, recursive: true });
    }
  });

  it("detects embedded multi-token $key strings and dynamic interpolated prefixes", () => {
    const tmp = makeTempDir();
    try {
      const csDir = path.join(tmp, "src", "Mod");
      fs.mkdirSync(csDir, { recursive: true });
      fs.writeFileSync(
        path.join(csDir, "Prefabs.cs"),
        [
          'var name = "$valheim_vehicles_hull_floor $valheim_vehicles_direction_left 2x2";',
          'var mat = $"$valheim_vehicles_material_{tier}";',
        ].join("\n"),
        "utf8",
      );

      const keys = [
        "valheim_vehicles_hull_floor",
        "valheim_vehicles_direction_left",
        "valheim_vehicles_material_wood",
        "valheim_vehicles_material_iron",
        "valheim_vehicles_really_unused",
      ];

      expect([...findUnusedTranslationKeys(tmp, keys)]).toEqual([
        "valheim_vehicles_really_unused",
      ]);
    } finally {
      fs.rmSync(tmp, { force: true, recursive: true });
    }
  });

  it("supports $-prefixed keys in findUnusedTranslationKeys and indexUnityAssetKeyUsage", () => {
    const tmp = makeTempDir();
    try {
      const prefabDir = path.join(tmp, "src", "Prefabs");
      fs.mkdirSync(prefabDir, { recursive: true });
      fs.writeFileSync(
        path.join(prefabDir, "ui.asset"),
        "label: $ui_ok\n",
        "utf8",
      );

      expect([...indexUnityAssetKeyUsage(tmp, ["$ui_ok", "$ui_dead"])]).toEqual(
        ["$ui_ok"],
      );
      expect([
        ...findUnusedTranslationKeys(tmp, ["$ui_ok", "$ui_dead"]),
      ]).toEqual(["$ui_dead"]);
    } finally {
      fs.rmSync(tmp, { force: true, recursive: true });
    }
  });

  it("parses --prune-unused and --dry-run CLI flags", () => {
    const args = parseCliArgs(["--prune-unused", "--dry-run"]);
    expect(args.pruneUnused).toBe(true);
    expect(args.dryRun).toBe(true);
    expect(formatHelpText()).toContain("--prune-unused");
    expect(formatHelpText()).toContain("--dry-run");
  });

  it("previews unused keys with --prune-unused --dry-run without modifying files", async () => {
    const tmp = makeTempDir();
    const logSpy = vi.spyOn(console, "log").mockImplementation(() => {});
    try {
      const srcDir = path.join(tmp, "src", "Mod");
      const enDir = path.join(srcDir, "Assets", "Translations", "English");
      const frDir = path.join(srcDir, "Assets", "Translations", "French");
      fs.mkdirSync(enDir, { recursive: true });
      fs.mkdirSync(frDir, { recursive: true });
      fs.writeFileSync(
        path.join(srcDir, "Feature.cs"),
        'const string k = "mod_used";\n',
        "utf8",
      );
      const enPath = path.join(enDir, "mod.json");
      const frPath = path.join(frDir, "mod.json");
      saveJsonDict(enPath, {
        mod_orphan: "Orphan",
        mod_used: "Used",
        mod_used_desc: "Used description",
      });
      saveJsonDict(frPath, {
        mod_orphan: "Orphelin",
        mod_used: "Utilisé",
        mod_used_desc: "Description",
      });

      const code = await main(["--root", tmp, "--prune-unused", "--dry-run"]);
      expect(code).toBe(0);
      expect(loadJsonDict(enPath)).toEqual({
        mod_orphan: "Orphan",
        mod_used: "Used",
        mod_used_desc: "Used description",
      });
      expect(loadJsonDict(frPath)).toEqual({
        mod_orphan: "Orphelin",
        mod_used: "Utilisé",
        mod_used_desc: "Description",
      });
      const output = logSpy.mock.calls.flat().join("\n");
      expect(output).toContain("DRY-RUN");
      expect(output).toContain("mod_orphan");
    } finally {
      fs.rmSync(tmp, { force: true, recursive: true });
    }
  });

  it("removes unused keys from source and target files with --prune-unused", async () => {
    const tmp = makeTempDir();
    const logSpy = vi.spyOn(console, "log").mockImplementation(() => {});
    try {
      const srcDir = path.join(tmp, "src", "Mod");
      const enDir = path.join(srcDir, "Assets", "Translations", "English");
      const frDir = path.join(srcDir, "Assets", "Translations", "French");
      fs.mkdirSync(enDir, { recursive: true });
      fs.mkdirSync(frDir, { recursive: true });
      fs.writeFileSync(
        path.join(srcDir, "Feature.cs"),
        'const string k = "mod_used";\n',
        "utf8",
      );
      const enPath = path.join(enDir, "mod.json");
      const frPath = path.join(frDir, "mod.json");
      saveJsonDict(enPath, {
        mod_orphan: "Orphan",
        mod_used: "Used",
        mod_used_desc: "Used description",
      });
      saveJsonDict(frPath, {
        mod_orphan: "Orphelin",
        mod_used: "Utilisé",
        mod_used_desc: "Description",
      });

      const code = await main(["--root", tmp, "--prune-unused", "--verbose"]);
      expect(code).toBe(0);
      expect(loadJsonDict(enPath)).toEqual({
        mod_used: "Used",
        mod_used_desc: "Used description",
      });
      expect(loadJsonDict(frPath)).toEqual({
        mod_used: "Utilisé",
        mod_used_desc: "Description",
      });
      const output = logSpy.mock.calls.flat().join("\n");
      expect(output).toContain("[PRUNE]");
      expect(output).toContain("mod_orphan");
      expect(output).toContain("[SYNC]");
    } finally {
      fs.rmSync(tmp, { force: true, recursive: true });
    }
  });

  it("reports when no unused keys are found", async () => {
    const tmp = makeTempDir();
    const logSpy = vi.spyOn(console, "log").mockImplementation(() => {});
    try {
      const srcDir = path.join(tmp, "src", "Mod");
      const enDir = path.join(srcDir, "Assets", "Translations", "English");
      const frDir = path.join(srcDir, "Assets", "Translations", "French");
      fs.mkdirSync(enDir, { recursive: true });
      fs.mkdirSync(frDir, { recursive: true });
      fs.writeFileSync(
        path.join(srcDir, "Feature.cs"),
        'const string k = "mod_used";\n',
        "utf8",
      );
      saveJsonDict(path.join(enDir, "mod.json"), { mod_used: "Used" });
      saveJsonDict(path.join(frDir, "mod.json"), { mod_used: "Utilisé" });

      const codeDry = await main([
        "--root",
        tmp,
        "--prune-unused",
        "--dry-run",
      ]);
      expect(codeDry).toBe(0);
      const code = await main(["--root", tmp, "--prune-unused"]);
      expect(code).toBe(0);
      const output = logSpy.mock.calls.flat().join("\n");
      expect(output).toContain("No unused English translation keys found.");
    } finally {
      fs.rmSync(tmp, { force: true, recursive: true });
    }
  });
});
