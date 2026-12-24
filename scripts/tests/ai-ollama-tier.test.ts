import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { afterEach, beforeEach, describe, it, vi } from "vitest";

const { execFileSyncMock } = vi.hoisted(() => ({
  execFileSyncMock: vi.fn(),
}));

vi.mock("node:child_process", () => ({
  execFileSync: execFileSyncMock,
}));

import {
  analyzeCrossFileConnections,
  appendAiRunLog,
  assignPrimaryAndSecondaryGpus,
  buildStaticCrossFileHints,
  computeVramSafeConcurrency,
  detectAllGpus,
  estimateKvCachePerSlotGb,
  estimateModelVramGb,
  formatChangeScopeSummary,
  formatCrossFileConnectionsContext,
  getChangedFileBreakdown,
  getDefaultRoutingTiers,
  getDiscreteNonNvidiaGpuVramInfo,
  getEffectiveFreeVramGb,
  getFileCategory,
  getIntegratedGpuVramInfo,
  getNvidiaGpuVramInfo,
  getOllamaHost,
  getRoutingTiers,
  getSecondaryOllamaHost,
  getSummaryIgnorePathspecs,
  invokeBatchedDiffSummary,
  invokePerFileDiffSummary,
  invokeTieredChat,
  isSecondaryPeerMode,
  isSimpleFileForSecondary,
  listOllamaModels,
  loadSummaryIgnorePatterns,
  matchGpuBySelector,
  normalizeOllamaHost,
  packFileDiffsIntoBatches,
  parseSummaryIgnoreContent,
  parseWindowsGpuAdapters,
  resolveAiRunLogPath,
  resolveSecondaryOllamaHost,
  resolveSummaryIgnoreFile,
  runCliBridge,
  selectPreferredOllamaModel,
  selectRoutingTier,
  shouldUseListrUi,
  sortDiffByPriority,
  splitUnifiedDiffByFile,
  toGitExcludePathspecs,
  writeAiStderr,
} from "../ai-ollama-tier.ts";

let stderrSpy: ReturnType<typeof vi.spyOn>;
let stdoutSpy: ReturnType<typeof vi.spyOn>;

beforeEach(() => {
  execFileSyncMock.mockReset();
  stderrSpy = vi.spyOn(process.stderr, "write").mockImplementation(() => true);
  stdoutSpy = vi.spyOn(process.stdout, "write").mockImplementation(() => true);
});

afterEach(() => {
  vi.restoreAllMocks();
});

describe("VRAM-aware concurrency calculation", () => {
  it("caps 14B FP16 KV cache on 16GB card (14.5GB free) to 2 parallel slots instead of 4", () => {
    const result = computeVramSafeConcurrency({
      freeVramGb: 14.5,
      kvCacheType: "f16",
      modelName: "qwen2.5-coder:14b",
      modelSizeBytes: Math.round(9.0 * 1024 ** 3),
      numCtx: 8192,
    });
    assert.equal(result.concurrency, 2);
  });

  it("allows 4 parallel slots for 14B on 16GB card when q8_0 KV cache is enabled", () => {
    const result = computeVramSafeConcurrency({
      freeVramGb: 14.5,
      kvCacheType: "q8_0",
      modelName: "qwen2.5-coder:14b",
      modelSizeBytes: Math.round(9.0 * 1024 ** 3),
      numCtx: 8192,
    });
    assert.equal(result.concurrency, 4);
  });

  it("allows 4 parallel slots for 7B on 16GB card", () => {
    const result = computeVramSafeConcurrency({
      freeVramGb: 14.0,
      kvCacheType: "f16",
      modelName: "qwen2.5-coder:7b",
      modelSizeBytes: Math.round(4.7 * 1024 ** 3),
      numCtx: 8192,
    });
    assert.equal(result.concurrency, 4);
  });

  it("clamps to 1 slot when VRAM is tight or CPU offload is active", () => {
    const tight = computeVramSafeConcurrency({
      freeVramGb: 10.2,
      modelName: "qwen2.5-coder:14b",
      modelSizeBytes: Math.round(9.0 * 1024 ** 3),
      numCtx: 8192,
    });
    assert.equal(tight.concurrency, 1);

    const cpu = computeVramSafeConcurrency({
      freeVramGb: 16.0,
      modelName: "qwen2.5-coder:7b",
      useCpuOffload: true,
    });
    assert.equal(cpu.concurrency, 1);
  });

  it("respects OLLAMA_NUM_PARALLEL cap and explicit overrides", () => {
    const capped = computeVramSafeConcurrency({
      freeVramGb: 14.0,
      modelName: "qwen2.5-coder:7b",
      ollamaNumParallel: "2",
    });
    assert.equal(capped.concurrency, 2);

    const explicit = computeVramSafeConcurrency({
      envConcurrency: "3",
      freeVramGb: 8.0,
      modelName: "qwen2.5-coder:14b",
    });
    assert.equal(explicit.concurrency, 3);
  });

  it("estimates model weights and KV cache cleanly across parameter sizes and quant types", () => {
    assert.ok(estimateModelVramGb("qwen2.5-coder:14b") >= 8.5);
    assert.equal(estimateModelVramGb("custom-untagged-model"), 5.0);
    assert.equal(estimateModelVramGb("any", 2 * 1024 ** 3), 2);

    assert.equal(estimateKvCachePerSlotGb("qwen3:32b", 8192, "f16"), 2.6);
    assert.equal(
      estimateKvCachePerSlotGb("qwen2.5-coder:14b", 8192, "f16"),
      1.6,
    );
    assert.equal(
      estimateKvCachePerSlotGb("qwen2.5-coder:7b", 8192, "f16"),
      0.5,
    );
    assert.equal(
      estimateKvCachePerSlotGb("qwen2.5-coder:3b", 8192, "f16"),
      0.35,
    );
    assert.equal(
      estimateKvCachePerSlotGb("qwen2.5-coder:1.5b", 8192, "f16"),
      0.2,
    );
    assert.equal(estimateKvCachePerSlotGb("untagged", 8192, "q4_0"), 0.18);
    assert.ok(
      estimateKvCachePerSlotGb("qwen2.5-coder:14b", 8192, "q8_0") <
        estimateKvCachePerSlotGb("qwen2.5-coder:14b", 8192, "f16"),
    );
  });
});

describe("writeAiStderr, routing tiers, and host normalization", () => {
  it("writes plain and colored messages to stderr", () => {
    writeAiStderr("plain message", "Default");
    writeAiStderr("colored message", "Cyan");
    assert.ok(
      stderrSpy.mock.calls.some((c: unknown[]) => c[0] === "plain message\n"),
    );
    assert.ok(
      stderrSpy.mock.calls.some(
        (c: unknown[]) => c[0] === "\x1b[36mcolored message\x1b[0m\n",
      ),
    );
  });

  it("returns default routing tiers for Commit, Analysis, and Translation profiles", () => {
    const commitTiers = getDefaultRoutingTiers("Commit");
    const analysisTiers = getDefaultRoutingTiers("Analysis");
    const translationTiers = getDefaultRoutingTiers("Translation");

    assert.equal(commitTiers.length, 4);
    assert.equal(analysisTiers[0].Model, "qwen2.5-coder:14b");
    assert.equal(analysisTiers[1].MinFreeVramGb, 8.0);
    assert.equal(translationTiers[0].Model, "qwen3:14b");
    assert.equal(translationTiers[2].Model, "gemma3:4b");
  });

  it("loads custom routing tiers from JSON file and falls back on malformed JSON", () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "ai-tiers-"));
    try {
      const validFile = path.join(tmpDir, "tiers.json");
      fs.writeFileSync(
        validFile,
        JSON.stringify([
          {
            MinFreeVramGb: 10,
            Model: "custom:14b",
            Name: "CustomHigh",
            UseGpu: true,
          },
          {
            MinFreeVramGb: 0,
            Model: "custom:7b",
            Name: "CustomFallback",
            NumCtx: 4096,
            UseGpu: false,
          },
        ]),
        "utf8",
      );
      const loaded = getRoutingTiers({ tiersFile: validFile });
      assert.equal(loaded.length, 2);
      assert.equal(loaded[0].Model, "custom:14b");
      assert.equal(loaded[0].NumCtx, 16384);
      assert.equal(loaded[1].NumCtx, 4096);

      const loadedViaEnv = getRoutingTiers({
        env: { AI_TIERS_FILE: validFile },
      });
      assert.equal(loadedViaEnv[0].Name, "CustomHigh");

      const badFile = path.join(tmpDir, "bad-tiers.json");
      fs.writeFileSync(badFile, "{not valid json", "utf8");
      const fallback = getRoutingTiers({
        logPrefix: "test",
        profile: "Commit",
        tiersFile: badFile,
      });
      assert.equal(fallback.length, 4);
      assert.ok(
        stderrSpy.mock.calls.some((c: unknown[]) =>
          String(c[0]).includes("Failed to load tiers"),
        ),
      );
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("normalizes Ollama host URLs", () => {
    assert.equal(
      normalizeOllamaHost("127.0.0.1:11434/"),
      "http://127.0.0.1:11434",
    );
    assert.equal(
      normalizeOllamaHost("https://ollama.local:11434///"),
      "https://ollama.local:11434",
    );
    assert.equal(getOllamaHost({}), "http://127.0.0.1:11434");
    assert.equal(getSecondaryOllamaHost({}), "");
    assert.equal(
      getSecondaryOllamaHost({ AI_SECONDARY_OLLAMA_HOST: "localhost:11435/" }),
      "http://localhost:11435",
    );
  });
});

describe("GPU detection and tier selection", () => {
  it("parses nvidia-smi CSV output and handles errors", () => {
    execFileSyncMock.mockReturnValueOnce(
      "0, NVIDIA GeForce RTX 4080, 14336, 16384\nbad,line\n1, RTX 3060, 8192, 12288\n",
    );
    const gpus = getNvidiaGpuVramInfo("test");
    assert.equal(gpus.length, 2);
    assert.equal(gpus[0].FreeGb, 14);
    assert.equal(gpus[0].TotalGb, 16);
    assert.equal(gpus[1].Name, "RTX 3060");

    execFileSyncMock.mockImplementationOnce(() => {
      throw new Error("nvidia-smi failed");
    });
    const empty = getNvidiaGpuVramInfo("test");
    assert.deepEqual(empty, []);
    assert.ok(
      stderrSpy.mock.calls.some((c: unknown[]) =>
        String(c[0]).includes("Failed to query nvidia-smi"),
      ),
    );
  });

  it("parses integrated GPU info from PowerShell on Windows", () => {
    execFileSyncMock.mockReturnValueOnce(
      JSON.stringify({
        AdapterRAM: 4 * 1024 ** 3,
        Name: "AMD Radeon Graphics",
      }),
    );
    const single = getIntegratedGpuVramInfo();
    assert.equal(single.length, 1);
    assert.equal(single[0].Vendor, "Integrated");
    assert.equal(single[0].TotalGb, 4);

    execFileSyncMock.mockReturnValueOnce(
      JSON.stringify([
        { AdapterRAM: 2 * 1024 ** 3, Name: "Intel UHD" },
        { AdapterRAM: 4 * 1024 ** 3, Name: "AMD iGPU" },
      ]),
    );
    assert.equal(getIntegratedGpuVramInfo().length, 2);

    execFileSyncMock.mockReturnValueOnce("   ");
    assert.deepEqual(getIntegratedGpuVramInfo(), []);

    execFileSyncMock.mockImplementationOnce(() => {
      throw new Error("ps failed");
    });
    assert.deepEqual(getIntegratedGpuVramInfo(), []);
  });

  it("selects appropriate routing tier including CPU fallback and last-tier fallback", () => {
    const tiers = getDefaultRoutingTiers("Commit");
    const high = selectRoutingTier({
      integratedGpu: null,
      primaryGpu: {
        FreeGb: 14,
        Index: 0,
        Name: "GPU",
        TotalGb: 16,
        Vendor: "NVIDIA",
      },
      tiers,
    });
    assert.equal(high.Name, "High");

    const cpuFallback = selectRoutingTier({
      integratedGpu: null,
      primaryGpu: null,
      tiers,
    });
    assert.equal(cpuFallback.Name, "Fallback");
    assert.equal(cpuFallback.UseGpu, false);

    const gpuOnlyTiers = [
      {
        MinFreeVramGb: 24,
        Model: "huge:70b",
        Name: "Ultra",
        NumCtx: 8192,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 16,
        Model: "big:32b",
        Name: "High",
        NumCtx: 8192,
        UseGpu: true,
      },
    ];
    const lastResort = selectRoutingTier({
      integratedGpu: null,
      primaryGpu: {
        FreeGb: 4,
        Index: 0,
        Name: "Small",
        TotalGb: 6,
        Vendor: "NVIDIA",
      },
      tiers: gpuOnlyTiers,
    });
    assert.equal(lastResort.Name, "High");
  });

  it("computes effective free VRAM accounting for Ollama /api/ps held VRAM", async () => {
    assert.equal(
      await getEffectiveFreeVramGb(null, "http://127.0.0.1:11434"),
      null,
    );

    const gpu = {
      FreeGb: 6.0,
      Index: 0,
      Name: "RTX 4080",
      TotalGb: 16.0,
      Vendor: "NVIDIA" as const,
    };
    const mockFetch: typeof fetch = async () =>
      new Response(
        JSON.stringify({
          models: [{ size_vram: 8 * 1024 ** 3 }, { size_vram: 4 * 1024 ** 3 }],
        }),
        { status: 200 },
      );

    const effective = await getEffectiveFreeVramGb(
      gpu,
      "http://127.0.0.1:11434",
      "test",
      mockFetch,
    );
    // 6 + 12 = 18 -> capped at TotalGb 16
    assert.equal(effective?.FreeGb, 16);

    const failingFetch: typeof fetch = async () => {
      throw new Error("network down");
    };
    const unchanged = await getEffectiveFreeVramGb(
      gpu,
      "http://127.0.0.1:11434",
      "test",
      failingFetch,
    );
    assert.equal(unchanged?.FreeGb, 6);
  });
});

describe("invokeTieredChat", () => {
  it("invokes Ollama chat with GPU, strips <think> and json fences, and logs verbose metrics", async () => {
    execFileSyncMock
      .mockReturnValueOnce("0, RTX 4080, 14336, 16384\n")
      .mockReturnValueOnce(
        JSON.stringify({ AdapterRAM: 2 * 1024 ** 3, Name: "AMD iGPU" }),
      );

    const mockFetch: typeof fetch = async (input) => {
      const url = String(input);
      if (url.endsWith("/api/ps")) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen2.5-coder:14b", size: 9 * 1024 ** 3 }],
          }),
          { status: 200 },
        );
      }
      if (url.endsWith("/api/chat")) {
        return new Response(
          JSON.stringify({
            eval_count: 40,
            eval_duration: 1_000_000_000,
            load_duration: 500_000_000,
            message: {
              content: '<think>reasoning</think>\n```json\n{"ok":true}\n```',
            },
            prompt_eval_count: 100,
          }),
          { status: 200 },
        );
      }
      return new Response("not found", { status: 404 });
    };

    const result = await invokeTieredChat({
      fetchImpl: mockFetch,
      jsonSchema: { type: "object" },
      keepAlive: "5m",
      logPrefix: "chat-test",
      numCtxOverride: 4096,
      profile: "Commit",
      systemPrompt: "sys",
      taskDescription: "Unit test chat",
      userPrompt: "hello",
      verboseLog: true,
    });

    assert.equal(result.Success, true);
    assert.equal(result.Content, '{"ok":true}');
    assert.equal(result.Tier, "High");
    assert.match(result.Target, /GPU 0/);
  });

  it("handles Analysis model fallback, CPU fallback, unreachable tags, and chat HTTP errors", async () => {
    // 1. Analysis profile model fallback when desired model is missing
    execFileSyncMock
      .mockReturnValueOnce("0, RTX 4090, 20480, 24576\n")
      .mockReturnValueOnce("");
    const analysisFetch: typeof fetch = async (input) => {
      const url = String(input);
      if (url.endsWith("/api/ps")) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "deepseek-r1:32b", size: 18 * 1024 ** 3 }],
          }),
          { status: 200 },
        );
      }
      return new Response(JSON.stringify({ message: { content: "done" } }), {
        status: 200,
      });
    };
    const analysisRes = await invokeTieredChat({
      fetchImpl: analysisFetch,
      profile: "Analysis",
      systemPrompt: "sys",
      userPrompt: "analyze",
    });
    assert.equal(analysisRes.Success, true);
    assert.equal(analysisRes.Model, "deepseek-r1:32b");

    // 2. CPU offload fallback + generic qwen-coder fallback + chat 500 error
    execFileSyncMock
      .mockImplementationOnce(() => {
        throw new Error("no gpu");
      })
      .mockReturnValueOnce("");
    const chatErrFetch: typeof fetch = async (input) => {
      const url = String(input);
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen2.5-coder:3b", size: 2 * 1024 ** 3 }],
          }),
          { status: 200 },
        );
      }
      return new Response("internal error", {
        status: 500,
        statusText: "Internal Server Error",
      });
    };
    const errRes = await invokeTieredChat({
      fetchImpl: chatErrFetch,
      systemPrompt: "sys",
      userPrompt: "fail",
    });
    assert.equal(errRes.Success, false);
    assert.equal(errRes.Model, "qwen2.5-coder:3b");
    assert.match(errRes.Target, /CPU\/iGPU fallback/);
    assert.match(errRes.Error, /HTTP 500/);

    // 3. Unreachable Ollama (/api/tags throws)
    execFileSyncMock.mockReturnValueOnce("").mockReturnValueOnce("");
    const unreachableRes = await invokeTieredChat({
      fetchImpl: async () => {
        throw new Error("ECONNREFUSED");
      },
      systemPrompt: "sys",
      userPrompt: "hi",
    });
    assert.equal(unreachableRes.Success, false);
    assert.match(unreachableRes.Error, /Ollama not reachable/);
  });

  it("fires heartbeat timer during slow chat and uses generic qwen-coder fallback", async () => {
    vi.useFakeTimers();
    try {
      execFileSyncMock
        .mockReturnValueOnce("0, RTX 4080, 14336, 16384\n")
        .mockReturnValueOnce("");

      const slowFetch: typeof fetch = async (input) => {
        const url = String(input);
        if (url.endsWith("/api/ps")) {
          return new Response(JSON.stringify({ models: [] }), { status: 200 });
        }
        if (url.endsWith("/api/tags")) {
          return new Response(
            JSON.stringify({
              models: [{ name: "qwen2.5-coder:32b", size: 18 * 1024 ** 3 }],
            }),
            { status: 200 },
          );
        }
        await new Promise((resolve) => setTimeout(resolve, 11_000));
        return new Response(
          JSON.stringify({
            eval_count: 0,
            eval_duration: 0,
            message: { content: "" },
          }),
          { status: 200 },
        );
      };

      const promise = invokeTieredChat({
        fetchImpl: slowFetch,
        modelOverride: "missing-model:14b",
        profile: "Commit",
        systemPrompt: "sys",
        userPrompt: "slow",
        verboseLog: true,
      });

      await vi.advanceTimersByTimeAsync(11_500);
      const res = await promise;
      assert.equal(res.Success, true);
      assert.equal(res.Model, "qwen2.5-coder:32b");
      assert.equal(res.Content, "");
      assert.ok(
        stderrSpy.mock.calls.some((c: unknown[]) =>
          String(c[0]).includes("Still running"),
        ),
      );
    } finally {
      vi.useRealTimers();
    }
  });
});

describe("Secondary queue (AMD iGPU) simple-file routing & map-reduce", () => {
  it("routes tests, docs/config, and small production diffs to secondary queue", () => {
    assert.equal(isSimpleFileForSecondary({ Diff: "", Path: "" }), false);
    assert.equal(
      isSimpleFileForSecondary({ Diff: "x".repeat(2000), Path: "README.md" }),
      true,
    );
    assert.equal(
      isSimpleFileForSecondary({
        Diff: "x".repeat(3000),
        Path: "tests/FooTests.cs",
      }),
      true,
    );
    assert.equal(
      isSimpleFileForSecondary({ Diff: "x".repeat(800), Path: "src/Small.cs" }),
      true,
    );
    assert.equal(
      isSimpleFileForSecondary({
        Diff: "x".repeat(6000),
        Path: "src/LargeComplex.cs",
      }),
      false,
    );
  });

  it("returns null in single-pass mode for short diffs or single-file diffs", async () => {
    const shortRes = await invokePerFileDiffSummary({
      diffText: "diff --git a/a.cs b/a.cs\n+1",
      maxSinglePassChars: 500,
      verboseLog: true,
    });
    assert.equal(shortRes, null);

    const singleFileRes = await invokePerFileDiffSummary({
      diffText: `diff --git a/a.cs b/a.cs\n+${"x".repeat(200)}`,
      maxSinglePassChars: 50,
      verboseLog: true,
    });
    assert.equal(singleFileRes, null);
  });

  it("returns null when primary Ollama is unreachable during map-reduce", async () => {
    const diff = [
      `diff --git a/src/A.cs b/src/A.cs\n+${"a".repeat(200)}`,
      `diff --git a/src/B.cs b/src/B.cs\n+${"b".repeat(200)}`,
    ].join("\n");

    const res = await invokePerFileDiffSummary({
      diffText: diff,
      fetchImpl: async () => {
        throw new Error("connection refused");
      },
      maxSinglePassChars: 50,
      primaryGpuOverride: null,
    });
    assert.equal(res, null);
  });

  it("runs primary and secondary queues in parallel and preserves deterministic output order", async () => {
    const diff = [
      `diff --git a/src/BigProd.cs b/src/BigProd.cs\n+${"a".repeat(4000)}`,
      `diff --git a/tests/SmallTest.cs b/tests/SmallTest.cs\n+${"b".repeat(200)}`,
      `diff --git a/docs/Notes.md b/docs/Notes.md\n+${"c".repeat(200)}`,
    ].join("\n");

    const routedHosts: Record<string, string> = {};
    const mockFetch: typeof fetch = async (input, init) => {
      const url = String(input);
      if (url.endsWith("/api/ps")) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (url.endsWith("/api/tags")) {
        const models = url.includes("11435")
          ? [{ name: "qwen2.5-coder:3b", size: 2 * 1024 ** 3 }]
          : [{ name: "qwen2.5-coder:14b", size: 9 * 1024 ** 3 }];
        return new Response(JSON.stringify({ models }), { status: 200 });
      }
      if (url.endsWith("/api/chat")) {
        const body = JSON.parse(String(init?.body || "{}")) as {
          messages: Array<{ content: string }>;
        };
        const userMsg = body.messages[1]?.content || "";
        const fileMatch = userMsg.match(/^File: (.+)/);
        const filePath = fileMatch ? fileMatch[1] : "unknown";
        routedHosts[filePath] = url.includes("11435") ? "secondary" : "primary";

        // Make primary slower than secondary so completion is out-of-order
        const delayMs = url.includes("11435") ? 5 : 40;
        await new Promise((r) => setTimeout(r, delayMs));

        const content = JSON.stringify({
          analysis: "ok",
          change_type: "chore",
          risk: "",
          risk_area: "",
          risk_level: "None",
          summary: `Summarized ${filePath}`,
          user_impact: "",
        });
        return new Response(JSON.stringify({ message: { content } }), {
          status: 200,
        });
      }
      return new Response("not found", { status: 404 });
    };

    const result = await invokePerFileDiffSummary({
      diffText: diff,
      env: {
        AI_SECONDARY_CONCURRENCY: "1",
        AI_SECONDARY_MODEL: "qwen2.5-coder:3b",
        AI_SECONDARY_OLLAMA_HOST: "http://127.0.0.1:11435",
        OLLAMA_HOST: "http://127.0.0.1:11434",
      },
      fetchImpl: mockFetch,
      maxFilesPerBatch: 1,
      maxSinglePassChars: 100,
      primaryGpuOverride: {
        FreeGb: 14.5,
        Index: 0,
        Name: "Mock 16GB GPU",
        TotalGb: 16.0,
        Vendor: "NVIDIA",
      },
    });

    assert.ok(result);
    const lines = result.split("\n");
    assert.equal(lines.length, 3);
    assert.match(lines[0], /src\/BigProd\.cs/);
    assert.match(lines[1], /tests\/SmallTest\.cs/);
    assert.match(lines[2], /docs\/Notes\.md/);
    assert.equal(routedHosts["src/BigProd.cs"], "primary");
    const secondaryCount = Object.values(routedHosts).filter(
      (h) => h === "secondary",
    ).length;
    assert.ok(
      secondaryCount >= 1,
      "Expected secondary queue to process at least one simple file",
    );
  });

  it("handles verbose logging, truncated diffs, actionable risks with riskLogPath, secondary failure, and per-file chat errors", async () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "ai-risk-log-"));
    const riskLogPath = path.join(tmpDir, "nested", "risk-report.md");
    try {
      const diff = [
        `diff --git a/src/Risky.cs b/src/Risky.cs\n+${"a".repeat(300)}\n-old`,
        `diff --git a/src/Medium.cs b/src/Medium.cs\n+${"b".repeat(100)}`,
        `diff --git a/src/Broken.cs b/src/Broken.cs\n+${"c".repeat(100)}`,
      ].join("\n");

      const mockFetch: typeof fetch = async (input, init) => {
        const url = String(input);
        if (url.includes("11435")) {
          throw new Error("secondary down");
        }
        if (url.endsWith("/api/ps")) {
          return new Response(JSON.stringify({ models: [] }), { status: 200 });
        }
        if (url.endsWith("/api/tags")) {
          return new Response(
            JSON.stringify({
              models: [{ name: "qwen2.5-coder:14b", size: 9 * 1024 ** 3 }],
            }),
            { status: 200 },
          );
        }
        if (url.endsWith("/api/chat")) {
          const body = JSON.parse(String(init?.body || "{}")) as {
            messages: Array<{ content: string }>;
          };
          const userMsg = body.messages[1]?.content || "";
          if (userMsg.includes("src/Broken.cs")) {
            return new Response("server error", { status: 500 });
          }
          if (userMsg.includes("src/Risky.cs")) {
            return new Response(
              JSON.stringify({
                eval_count: 20,
                eval_duration: 500_000_000,
                message: {
                  content: JSON.stringify({
                    analysis: "null deref",
                    change_type: "fix",
                    risk: "Potential null | deref",
                    risk_area: "Foo() | line 10",
                    risk_level: "High",
                    summary: "Fixed Foo",
                    user_impact: "Prevents crash",
                  }),
                },
                prompt_eval_count: 50,
              }),
              { status: 200 },
            );
          }
          return new Response(
            JSON.stringify({
              message: {
                content: JSON.stringify({
                  analysis: "medium",
                  change_type: "refactor",
                  risk: "Moderate perf impact",
                  risk_area: "",
                  risk_level: "Medium",
                  summary: "Refactored Medium",
                  user_impact: "",
                }),
              },
            }),
            { status: 200 },
          );
        }
        return new Response("not found", { status: 404 });
      };

      const result = await invokePerFileDiffSummary({
        diffText: diff,
        env: {
          AI_SECONDARY_OLLAMA_HOST: "http://127.0.0.1:11435",
          OLLAMA_HOST: "http://127.0.0.1:11434",
        },
        fetchImpl: mockFetch,
        maxCharsPerFile: 150,
        maxSinglePassChars: 50,
        primaryGpuOverride: {
          FreeGb: 14.5,
          Index: 0,
          Name: "Mock GPU",
          TotalGb: 16.0,
          Vendor: "NVIDIA",
        },
        riskLogPath,
        verboseLog: true,
      });

      assert.ok(result);
      assert.match(result, /Risk \(High\) \[Foo\(\) \| line 10\]/);
      assert.match(result, /User impact: Prevents crash/);
      assert.match(result, /Risk \(Medium\): Moderate perf impact/);
      assert.match(result, /\[summary unavailable; see diff stat\]/);
      assert.ok(fs.existsSync(riskLogPath));
      const report = fs.readFileSync(riskLogPath, "utf8");
      assert.match(report, /🔴 High/);
      assert.match(report, /🟡 Medium/);
      assert.match(report, /Potential null \\\| deref/);

      // Also test actionable risks without riskLogPath
      const noLogRes = await invokePerFileDiffSummary({
        diffText: diff,
        fetchImpl: mockFetch,
        maxSinglePassChars: 50,
        primaryGpuOverride: {
          FreeGb: 14.5,
          Index: 0,
          Name: "Mock GPU",
          TotalGb: 16.0,
          Vendor: "NVIDIA",
        },
      });
      assert.ok(noLogRes);

      // Test default GPU auto-detection (no primaryGpuOverride) and fenced empty JSON summary
      execFileSyncMock
        .mockReturnValueOnce("0, RTX 4080, 14336, 16384\n")
        .mockReturnValueOnce("");
      const fencedRes = await invokePerFileDiffSummary({
        diffText: [
          `diff --git a/src/X.cs b/src/X.cs\n+${"x".repeat(80)}`,
          `diff --git a/src/Y.cs b/src/Y.cs\n+${"y".repeat(80)}`,
        ].join("\n"),
        fetchImpl: async (input) => {
          const url = String(input);
          if (url.endsWith("/api/ps")) {
            return new Response(JSON.stringify({}), { status: 200 });
          }
          if (url.endsWith("/api/tags")) {
            return new Response(JSON.stringify({}), { status: 200 });
          }
          return new Response(
            JSON.stringify({
              message: {
                content: "<think>hmm</think>\n```json\n{}\n```",
              },
            }),
            { status: 200 },
          );
        },
        maxSinglePassChars: 50,
      });
      assert.ok(fencedRes);
      assert.match(fencedRes, /\[chore\]:/);
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });
});

describe("Diff priority, scope summary, and model selection helpers", () => {
  it("categorizes files and prioritizes Production before Other and Tests", () => {
    assert.equal(getFileCategory(""), "Other");
    assert.equal(getFileCategory("src/ValheimVehicles/Foo.cs"), "Production");
    assert.equal(
      getFileCategory("tests/ValheimVehicles.Tests/FooTests.cs"),
      "Tests",
    );
    assert.equal(getFileCategory("scripts/tests/foo.ts"), "Tests");
    assert.equal(getFileCategory("scripts/ai-commit-msg.ts"), "Other");

    const breakdown = getChangedFileBreakdown([
      "src/Foo.cs",
      "tests/FooTests.cs",
      "scripts/bar.ts",
      "",
    ]);
    assert.equal(breakdown.HasMixedProdAndTests, true);
    assert.equal(formatChangeScopeSummary([]), "");
    assert.match(
      formatChangeScopeSummary(["src/Foo.cs", "tests/FooTests.cs"]),
      /IMPORTANT:/,
    );

    const manyFiles = Array.from({ length: 22 }, (_, i) => `src/File${i}.cs`);
    assert.match(formatChangeScopeSummary(manyFiles), /\.\.\. and 2 more/);

    assert.equal(sortDiffByPriority(""), "");
    const sampleDiff = [
      "preamble line\n",
      "diff --git a/scripts/a.ts b/scripts/a.ts\n+1\n",
      "diff --git a/tests/b.cs b/tests/b.cs\n+2\n",
      "diff --git a/src/c.cs b/src/c.cs\n+3\n",
    ].join("");
    const sorted = sortDiffByPriority(sampleDiff);
    assert.ok(sorted.startsWith("preamble line"));
    assert.ok(sorted.indexOf("src/c.cs") < sorted.indexOf("scripts/a.ts"));
    assert.ok(sorted.indexOf("scripts/a.ts") < sorted.indexOf("tests/b.cs"));

    assert.deepEqual(splitUnifiedDiffByFile(""), []);
    assert.equal(
      splitUnifiedDiffByFile("preamble\ndiff --git weird-header\n+1")[0]?.Path,
      "unknown",
    );
    assert.equal(computeVramSafeConcurrency().concurrency, 1);
    assert.equal(getRoutingTiers().length, 4);
  });

  it("lists Ollama models and selects preferred model within VRAM budget", async () => {
    const emptyModels = await listOllamaModels(
      "http://127.0.0.1:11434",
      5000,
      async () => new Response(JSON.stringify({}), { status: 200 }),
    );
    assert.deepEqual(emptyModels, []);

    const models = await listOllamaModels(
      "http://127.0.0.1:11434",
      5000,
      async () =>
        new Response(
          JSON.stringify({
            models: [
              { name: "qwen3:32b", size: 20 * 1024 ** 3 },
              { name: "qwen3:8b", size: 5 * 1024 ** 3 },
              { name: "" },
            ],
          }),
          { status: 200 },
        ),
    );
    assert.equal(models.length, 2);

    assert.equal(
      selectPreferredOllamaModel({
        installedModels: models,
      }),
      "qwen3:32b",
    );

    assert.equal(
      selectPreferredOllamaModel({
        installedModels: models,
        requestedModel: "explicit:7b",
      }),
      "explicit:7b",
    );
    assert.equal(selectPreferredOllamaModel({ installedModels: [] }), null);
    assert.equal(
      selectPreferredOllamaModel({
        availableVramGb: 10,
        installedModels: models,
      }),
      "qwen3:8b",
    );
    assert.equal(
      selectPreferredOllamaModel({
        availableVramGb: 10,
        installedModels: [{ name: "custom:7b", size: 4 * 1024 ** 3 }],
      }),
      "custom:7b",
    );
    assert.equal(
      selectPreferredOllamaModel({
        availableVramGb: 1,
        installedModels: [{ name: "huge:70b", size: 40 * 1024 ** 3 }],
      }),
      "huge:70b",
    );
  });
});

describe("Summary ignore file (.aisummaryignore) support", () => {
  it("parses ignore file content skipping comments and blank lines", () => {
    const content = [
      "# Unity files",
      "*.meta",
      "",
      "  *.png  ",
      ".\\assets\\*.bundle",
      "AssetBundles/",
    ].join("\n");

    assert.deepEqual(parseSummaryIgnoreContent(content), [
      "*.meta",
      "*.png",
      "assets/*.bundle",
      "AssetBundles/",
    ]);
  });

  it("converts ignore patterns to git exclude pathspecs", () => {
    const specs = toGitExcludePathspecs([
      "",
      "/",
      "*.meta",
      "*.png",
      "**/AssetBundles/**",
      "dist/",
      "/build/",
      "/libs/*.dll",
      ":(exclude)*.custom",
    ]);

    assert.deepEqual(specs, [
      ":(exclude)*.meta",
      ":(exclude)*.png",
      ":(exclude,glob)**/AssetBundles/**",
      ":(exclude,glob)**/dist/**",
      ":(exclude,glob)build/**",
      ":(exclude,glob)libs/*.dll",
      ":(exclude)*.custom",
    ]);
  });

  it("loads repo .aisummaryignore by default, supports env/custom files, and falls back when missing", () => {
    const defaultSpecs = getSummaryIgnorePathspecs();
    assert.ok(defaultSpecs.includes(":(exclude)*.meta"));
    assert.ok(defaultSpecs.includes(":(exclude)*.png"));
    assert.ok(defaultSpecs.includes(":(exclude)*.assetbundle"));

    const prevEnv = process.env.AI_SUMMARY_IGNORE_FILE;
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "aisummaryignore-"));
    try {
      const customFile = path.join(tmpDir, ".aisummaryignore");
      fs.writeFileSync(customFile, "# custom\n*.foo\n*.bar\n", "utf8");
      process.env.AI_SUMMARY_IGNORE_FILE = customFile;
      assert.equal(resolveSummaryIgnoreFile(), path.resolve(customFile));

      assert.deepEqual(loadSummaryIgnorePatterns(customFile), [
        "*.foo",
        "*.bar",
      ]);
      assert.deepEqual(getSummaryIgnorePathspecs(customFile), [
        ":(exclude)*.foo",
        ":(exclude)*.bar",
      ]);

      const missingPatterns = loadSummaryIgnorePatterns(
        path.join(tmpDir, "does-not-exist"),
      );
      assert.ok(missingPatterns.includes("*.meta"));
    } finally {
      if (prevEnv === undefined) delete process.env.AI_SUMMARY_IGNORE_FILE;
      else process.env.AI_SUMMARY_IGNORE_FILE = prevEnv;
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });
});

describe("runCliBridge", () => {
  it("dispatches CLI commands and handles unknown commands", async () => {
    await runCliBridge(["node", "ai-ollama-tier.ts"]);
    assert.equal(stdoutSpy.mock.calls.length, 0);

    await runCliBridge(
      ["node", "ai-ollama-tier.ts", "file-category"],
      JSON.stringify({ FilePath: "src/Foo.cs" }),
    );
    assert.equal(
      JSON.parse(String(stdoutSpy.mock.calls.at(-1)?.[0])).Result,
      "Production",
    );

    await runCliBridge(
      ["node", "ai-ollama-tier.ts", "file-breakdown"],
      JSON.stringify({ FilePaths: ["src/Foo.cs", "tests/FooTests.cs"] }),
    );
    assert.equal(
      JSON.parse(String(stdoutSpy.mock.calls.at(-1)?.[0])).HasMixedProdAndTests,
      true,
    );

    await runCliBridge(
      ["node", "ai-ollama-tier.ts", "format-scope"],
      JSON.stringify({ FilePaths: ["src/Foo.cs"] }),
    );
    assert.match(
      JSON.parse(String(stdoutSpy.mock.calls.at(-1)?.[0])).Result,
      /Changed file breakdown/,
    );

    await runCliBridge(
      ["node", "ai-ollama-tier.ts", "sort-diff"],
      JSON.stringify({ DiffText: "diff --git a/src/a.cs b/src/a.cs\n+1" }),
    );
    assert.match(
      JSON.parse(String(stdoutSpy.mock.calls.at(-1)?.[0])).Result,
      /src\/a\.cs/,
    );

    await runCliBridge(
      ["node", "ai-ollama-tier.ts", "ignore-pathspecs"],
      JSON.stringify({ IgnoreFile: "" }),
    );
    assert.ok(
      Array.isArray(
        JSON.parse(String(stdoutSpy.mock.calls.at(-1)?.[0])).Result,
      ),
    );

    await runCliBridge(
      ["node", "ai-ollama-tier.ts", "map-reduce"],
      JSON.stringify({
        DiffText: "short",
        MaxCharsPerFile: 5000,
        MaxConcurrency: 2,
        MaxSinglePassChars: 100,
        TimeoutSec: 60,
        VerboseLog: false,
      }),
    );
    assert.equal(
      JSON.parse(String(stdoutSpy.mock.calls.at(-1)?.[0])).Result,
      null,
    );

    await runCliBridge(["node", "ai-ollama-tier.ts", "file-breakdown"], "");
    assert.deepEqual(
      JSON.parse(String(stdoutSpy.mock.calls.at(-1)?.[0])).Production,
      [],
    );

    await runCliBridge(["node", "ai-ollama-tier.ts", "format-scope"], "{}");
    assert.equal(
      JSON.parse(String(stdoutSpy.mock.calls.at(-1)?.[0])).Result,
      "",
    );

    // tiered-chat via CLI bridge (mock global.fetch)
    execFileSyncMock.mockReturnValueOnce("").mockReturnValueOnce("");
    vi.spyOn(globalThis, "fetch").mockImplementation(async (input) => {
      const url = String(input);
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({ models: [{ name: "qwen2.5-coder:7b", size: 4e9 }] }),
          { status: 200 },
        );
      }
      return new Response(JSON.stringify({ message: { content: "ok" } }), {
        status: 200,
      });
    });
    await runCliBridge(
      ["node", "ai-ollama-tier.ts", "tiered-chat"],
      JSON.stringify({
        KeepAlive: "1m",
        NumCtxOverride: 4096,
        SystemPrompt: "s",
        Temperature: 0.1,
        TimeoutSec: 30,
        UserPrompt: "u",
      }),
    );
    assert.equal(
      JSON.parse(String(stdoutSpy.mock.calls.at(-1)?.[0])).Success,
      true,
    );

    const exitSpy = vi.spyOn(process, "exit").mockImplementation((() => {
      throw new Error("EXIT_1");
    }) as never);
    await assert.rejects(
      () => runCliBridge(["node", "ai-ollama-tier.ts", "unknown-cmd"], "{}"),
      /EXIT_1/,
    );
    assert.equal(exitSpy.mock.calls[0]?.[0], 1);
  });
});

describe("Multi-file batching and cross-file connections API", () => {
  afterEach(() => {
    vi.restoreAllMocks();
    execFileSyncMock.mockReset();
  });

  it("packs small files into batches within char and file-count budgets", () => {
    const items = [
      { Patch: "a".repeat(300), Path: "src/A.cs" },
      { Patch: "b".repeat(300), Path: "src/B.cs" },
      { Patch: "c".repeat(300), Path: "src/C.cs" },
      { Patch: "d".repeat(1200), Path: "src/Large.cs" },
      { Patch: "e".repeat(200), Path: "src/D.cs" },
    ];
    const batches = packFileDiffsIntoBatches(items, 900, 2);
    assert.equal(batches.length, 4);
    assert.deepEqual(
      batches[0].map((b) => b.Path),
      ["src/A.cs", "src/B.cs"],
    );
    assert.deepEqual(
      batches[1].map((b) => b.Path),
      ["src/C.cs"],
    );
    assert.deepEqual(
      batches[2].map((b) => b.Path),
      ["src/Large.cs"],
    );
    assert.deepEqual(
      batches[3].map((b) => b.Path),
      ["src/D.cs"],
    );
    assert.deepEqual(packFileDiffsIntoBatches([], 900, 2), []);
  });

  it("summarizes multiple small files in a single batch call and falls back on omitted files", async () => {
    const diff = [
      `diff --git a/src/HullMaterial.cs b/src/HullMaterial.cs\n+${"a".repeat(120)}`,
      `diff --git a/src/ShipHullPrefabRegistry.cs b/src/ShipHullPrefabRegistry.cs\n+${"b".repeat(120)}`,
      `diff --git a/tests/HullTests.cs b/tests/HullTests.cs\n+${"c".repeat(120)}`,
    ].join("\n");

    let chatCallCount = 0;
    const mockFetch: typeof fetch = async (input, init) => {
      const url = String(input);
      if (url.endsWith("/api/ps")) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen2.5-coder:14b", size: 9 * 1024 ** 3 }],
          }),
          { status: 200 },
        );
      }
      if (url.endsWith("/api/chat")) {
        chatCallCount += 1;
        const body = JSON.parse(String(init?.body || "{}")) as {
          messages: Array<{ content: string }>;
        };
        const userMsg = body.messages[1]?.content || "";
        if (userMsg.startsWith("Files in batch")) {
          // Deliberately omit tests/HullTests.cs to test partial fallback
          return new Response(
            JSON.stringify({
              eval_count: 60,
              eval_duration: 1_000_000_000,
              message: {
                content: JSON.stringify({
                  files: [
                    {
                      analysis: "added enum value",
                      change_type: "feat",
                      path: "src/HullMaterial.cs",
                      risk: "",
                      risk_area: "",
                      risk_level: "None",
                      summary: "Added Ironwood hull material enum.",
                      user_impact: "New hull material option",
                    },
                    {
                      analysis: "registered prefab",
                      change_type: "feat",
                      path: "src/ShipHullPrefabRegistry.cs",
                      risk: "Missing prefab key if enum mismatches",
                      risk_area: "RegisterHulls",
                      risk_level: "Medium",
                      summary: "Registered Ironwood hull prefab.",
                      user_impact: "",
                    },
                  ],
                  intra_batch_connections: [
                    {
                      connection_type: "prefab_registry",
                      files: [
                        "src/HullMaterial.cs",
                        "src/ShipHullPrefabRegistry.cs",
                      ],
                      implication:
                        "New HullMaterial enum must have matching prefab registration.",
                      risk_level: "Medium",
                      summary: "Registry consumes HullMaterial enum",
                    },
                  ],
                }),
              },
              prompt_eval_count: 150,
            }),
            { status: 200 },
          );
        }
        // Single-file fallback for omitted tests/HullTests.cs
        return new Response(
          JSON.stringify({
            message: {
              content: JSON.stringify({
                analysis: "added unit test",
                change_type: "test",
                risk: "",
                risk_area: "",
                risk_level: "None",
                summary: "Added HullMaterial coverage.",
                user_impact: "",
              }),
            },
          }),
          { status: 200 },
        );
      }
      return new Response("not found", { status: 404 });
    };

    const res = await invokeBatchedDiffSummary({
      diffText: diff,
      fetchImpl: mockFetch,
      maxCharsPerBatch: 10000,
      maxSinglePassChars: 50,
      primaryGpuOverride: {
        FreeGb: 14.5,
        Index: 0,
        Name: "Mock GPU",
        TotalGb: 16.0,
        Vendor: "NVIDIA",
      },
    });

    assert.ok(res);
    assert.equal(res.BatchCount, 1);
    assert.equal(chatCallCount, 2); // 1 batch call + 1 fallback for omitted file
    assert.equal(res.FileEntries.length, 3);
    assert.equal(res.IntraConnections.length, 1);
    assert.equal(res.IntraConnections[0].ConnectionType, "prefab_registry");
    assert.match(res.FormattedSummaries, /HullMaterial\.cs/);
    assert.match(res.FormattedSummaries, /HullTests\.cs/);
  });

  it("builds static cross-file hints, formats context, and analyzes cross-file connections", async () => {
    const hints = buildStaticCrossFileHints([
      "src/ValheimVehicles/ServerPieceSyncHelper.cs",
      "tests/ValheimVehicles.Tests/ServerPieceSyncHelperTests.cs",
      "src/ValheimVehicles/OtherHelper.cs",
    ]);
    assert.ok(hints.some((h) => h.includes("serverpiecesynchelper")));
    assert.ok(hints.some((h) => h.includes("src/ValheimVehicles")));

    // Single-batch shortcut reuses intraConnections without extra network call
    const reused = await analyzeCrossFileConnections({
      batchCount: 1,
      changesContext: "- `src/A.cs`: changed",
      intraConnections: [
        {
          ConnectionType: "api_contract",
          Files: ["src/A.cs", "src/B.cs"],
          Implication: "Caller must pass new parameter",
          RiskLevel: "Medium",
          Summary: "Signature updated",
        },
      ],
      skipIfSingleBatch: true,
    });
    assert.equal(reused.Success, true);
    assert.equal(reused.Model, "intra-batch");
    assert.match(reused.FormattedContext, /\[api_contract \| Medium\]/);

    // Full follow-up API call
    execFileSyncMock.mockReturnValueOnce("").mockReturnValueOnce("");
    const mockFetch: typeof fetch = async (input) => {
      const url = String(input);
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen2.5-coder:14b", size: 8e9 }],
          }),
          { status: 200 },
        );
      }
      return new Response(
        JSON.stringify({
          message: {
            content: JSON.stringify({
              connections: [
                {
                  connection_type: "data_zdo",
                  files: ["src/A.cs", "src/B.cs"],
                  implication: "Old worlds need migration.",
                  risk_level: "High",
                  summary: "ZDO key renamed",
                },
              ],
              system_implications: [
                "Multiplayer clients must update together.",
              ],
            }),
          },
        }),
        { status: 200 },
      );
    };

    const full = await analyzeCrossFileConnections({
      changesContext: "- `src/A.cs`: renamed ZDO\n- `src/B.cs`: reads ZDO",
      diffStat: "2 files changed",
      fetchImpl: mockFetch,
      filePaths: ["src/A.cs", "src/B.cs"],
      primaryGpuOverride: null,
    });
    assert.equal(full.Success, true);
    assert.equal(full.Connections.length, 1);
    assert.equal(full.Connections[0].ConnectionType, "data_zdo");
    assert.equal(full.SystemImplications.length, 1);
    assert.match(full.FormattedContext, /System-wide implications:/);

    const formatted = formatCrossFileConnectionsContext(
      full.Connections,
      full.SystemImplications,
    );
    assert.match(formatted, /Old worlds need migration/);

    // CLI bridge cross-file-connections
    const stdoutSpy = vi
      .spyOn(process.stdout, "write")
      .mockImplementation(() => true);
    vi.spyOn(globalThis, "fetch").mockImplementation(mockFetch);
    execFileSyncMock.mockReturnValueOnce("").mockReturnValueOnce("");
    await runCliBridge(
      ["node", "ai-ollama-tier.ts", "cross-file-connections"],
      JSON.stringify({
        ChangesContext: "- `src/A.cs`: changed",
        FilePaths: ["src/A.cs", "src/B.cs"],
      }),
    );
    const cliOut = JSON.parse(String(stdoutSpy.mock.calls.at(-1)?.[0]));
    assert.equal(cliOut.Success, true);
    assert.equal(cliOut.Connections.length, 1);
  });
});

describe("Multi-GPU (NVIDIA + AMD eGPU + builtin iGPU) detection and dual-GPU peer routing", () => {
  const THREE_GPU_DXGI_JSON = JSON.stringify([
    {
      BudgetBytes: 15947792384,
      Name: "NVIDIA GeForce RTX 5080",
      SharedBytes: 49040093184,
      TotalBytes: 16753098752,
      UsageBytes: 0,
      VendorId: 4318,
    },
    {
      BudgetBytes: 16298786816,
      Name: "AMD Radeon VII",
      SharedBytes: 49040093184,
      TotalBytes: 17104093184,
      UsageBytes: 0,
      VendorId: 4098,
    },
    {
      BudgetBytes: 50354761728,
      Name: "AMD Radeon(TM) Graphics",
      SharedBytes: 49040093184,
      TotalBytes: 2119974912,
      UsageBytes: 0,
      VendorId: 4098,
    },
    {
      BudgetBytes: 0,
      Name: "Microsoft Basic Render Driver",
      SharedBytes: 49040093184,
      TotalBytes: 0,
      UsageBytes: 0,
      VendorId: 5140,
    },
  ]);

  it("classifies 16GB AMD Radeon VII eGPU as discrete AMD (not 4GB iGPU) and separates 2GB builtin iGPU", () => {
    const parsed = parseWindowsGpuAdapters(THREE_GPU_DXGI_JSON);
    assert.equal(parsed.nvidiaFallback.length, 1);
    assert.equal(parsed.nvidiaFallback[0].Name, "NVIDIA GeForce RTX 5080");
    assert.equal(parsed.discreteNonNvidia.length, 1);
    assert.equal(parsed.discreteNonNvidia[0].Name, "AMD Radeon VII");
    assert.equal(parsed.discreteNonNvidia[0].Vendor, "AMD");
    assert.equal(parsed.discreteNonNvidia[0].IsDiscrete, true);
    assert.ok(parsed.discreteNonNvidia[0].TotalGb > 15.5);
    assert.ok(parsed.discreteNonNvidia[0].FreeGb > 15.0);

    assert.equal(parsed.integrated.length, 1);
    assert.equal(parsed.integrated[0].Name, "AMD Radeon(TM) Graphics");
    assert.equal(parsed.integrated[0].Vendor, "Integrated");
    assert.equal(parsed.integrated[0].IsDiscrete, false);
    assert.ok(parsed.integrated[0].TotalGb < 2.5);
  });

  it("parses 64-bit registry fallback output cleanly", () => {
    const regJson = JSON.stringify([
      {
        MatchingDeviceId: "PCI\\VEN_1002&DEV_66AF",
        Name: "AMD Radeon VII",
        TotalBytes: 17163091968,
      },
      {
        MatchingDeviceId: "PCI\\VEN_1002&DEV_13C0",
        Name: "AMD Radeon(TM) Graphics",
        TotalBytes: 2147483648,
      },
    ]);
    const parsed = parseWindowsGpuAdapters(regJson);
    assert.equal(parsed.discreteNonNvidia.length, 1);
    assert.equal(parsed.discreteNonNvidia[0].TotalGb, 15.98);
    assert.equal(parsed.integrated.length, 1);
    assert.equal(parsed.integrated[0].TotalGb, 2);
  });

  it("detects all 3 GPUs, assigns primary + secondary eGPU, and enables peer mode automatically", () => {
    execFileSyncMock
      .mockReturnValueOnce("0, NVIDIA GeForce RTX 5080, 12852, 16303\n")
      .mockReturnValueOnce(THREE_GPU_DXGI_JSON);

    const inv = detectAllGpus("test");
    assert.equal(inv.discreteGpus.length, 2);
    assert.equal(inv.discreteGpus[0].Name, "NVIDIA GeForce RTX 5080");
    assert.equal(inv.discreteGpus[0].Vendor, "NVIDIA");
    assert.equal(inv.discreteGpus[1].Name, "AMD Radeon VII");
    assert.equal(inv.discreteGpus[1].Vendor, "AMD");
    assert.equal(inv.discreteGpus[1].Index, 1);
    assert.equal(inv.integratedGpus.length, 1);

    const assigned = assignPrimaryAndSecondaryGpus({
      discreteGpus: inv.discreteGpus,
      integratedGpus: inv.integratedGpus,
    });
    assert.equal(assigned.primaryGpu?.Name, "NVIDIA GeForce RTX 5080");
    assert.equal(assigned.secondaryGpu?.Name, "AMD Radeon VII");
    assert.equal(isSecondaryPeerMode(assigned.secondaryGpu), true);
    assert.equal(isSecondaryPeerMode(assigned.integratedGpu), false);
    assert.equal(
      isSecondaryPeerMode(assigned.secondaryGpu, {
        AI_SECONDARY_MODE: "simple-only",
      }),
      false,
    );

    // Explicit AI_PRIMARY_GPU=egpu swaps Radeon VII into primary and RTX 5080 into secondary
    const swapped = assignPrimaryAndSecondaryGpus({
      discreteGpus: inv.discreteGpus,
      env: { AI_PRIMARY_GPU: "egpu" },
      integratedGpus: inv.integratedGpus,
    });
    assert.equal(swapped.primaryGpu?.Name, "AMD Radeon VII");
    assert.equal(swapped.secondaryGpu?.Name, "NVIDIA GeForce RTX 5080");

    assert.equal(
      matchGpuBySelector(inv.discreteGpus, "radeon vii")?.Vendor,
      "AMD",
    );
    assert.equal(matchGpuBySelector(inv.discreteGpus, "1")?.Vendor, "AMD");

    execFileSyncMock.mockReturnValueOnce(THREE_GPU_DXGI_JSON);
    assert.equal(getDiscreteNonNvidiaGpuVramInfo()[0]?.Name, "AMD Radeon VII");
  });

  it("auto-discovers secondary Ollama on 127.0.0.1:11435 when 2+ discrete GPUs exist and respects disable flags", async () => {
    assert.equal(
      getSecondaryOllamaHost({ AI_SECONDARY_OLLAMA_HOST: "off" }),
      "",
    );
    const disabled = await resolveSecondaryOllamaHost({
      discreteGpuCount: 2,
      env: { AI_SECONDARY_OLLAMA_HOST: "none" },
      primaryHost: "http://127.0.0.1:11434",
    });
    assert.equal(disabled.host, "");

    const discovered = await resolveSecondaryOllamaHost({
      discreteGpuCount: 2,
      env: {},
      fetchImpl: async () =>
        new Response(JSON.stringify({ models: [] }), { status: 200 }),
      primaryHost: "http://127.0.0.1:11434",
    });
    assert.equal(discovered.host, "http://127.0.0.1:11435");
    assert.equal(discovered.autoDiscovered, true);

    // Single GPU skips auto-probe
    let probed = false;
    const singleGpu = await resolveSecondaryOllamaHost({
      discreteGpuCount: 1,
      env: {},
      fetchImpl: async () => {
        probed = true;
        return new Response("ok", { status: 200 });
      },
      primaryHost: "http://127.0.0.1:11434",
    });
    assert.equal(singleGpu.host, "");
    assert.equal(probed, false);
  });

  it("runs peer dual-GPU map-reduce across RTX 5080 and Radeon VII eGPU for large production files using full 14B tier", async () => {
    const diff = [
      `diff --git a/src/ProdA.cs b/src/ProdA.cs\n+${"a".repeat(5000)}`,
      `diff --git a/src/ProdB.cs b/src/ProdB.cs\n+${"b".repeat(5000)}`,
      `diff --git a/src/ProdC.cs b/src/ProdC.cs\n+${"c".repeat(5000)}`,
      `diff --git a/src/ProdD.cs b/src/ProdD.cs\n+${"d".repeat(5000)}`,
    ].join("\n");

    const hostModels: Record<string, string[]> = { primary: [], secondary: [] };
    const mockFetch: typeof fetch = async (input, init) => {
      const url = String(input);
      if (url.endsWith("/api/ps")) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen2.5-coder:14b", size: 9 * 1024 ** 3 }],
          }),
          { status: 200 },
        );
      }
      if (url.endsWith("/api/chat")) {
        const body = JSON.parse(String(init?.body || "{}")) as {
          model: string;
          messages: Array<{ content: string }>;
        };
        const bucket = url.includes("11435") ? "secondary" : "primary";
        hostModels[bucket].push(body.model);
        await new Promise((r) => setTimeout(r, 10));
        return new Response(
          JSON.stringify({
            message: {
              content: JSON.stringify({
                analysis: "prod change",
                change_type: "feat",
                risk: "",
                risk_area: "",
                risk_level: "None",
                summary: `Processed on ${bucket}`,
                user_impact: "",
              }),
            },
          }),
          { status: 200 },
        );
      }
      return new Response("not found", { status: 404 });
    };

    const result = await invokePerFileDiffSummary({
      diffText: diff,
      env: {
        AI_GPU_MIN_QUEUE_TOKENS: "0",
        OLLAMA_HOST: "http://127.0.0.1:11434",
      },
      fetchImpl: mockFetch,
      maxFilesPerBatch: 1,
      maxSinglePassChars: 100,
      primaryGpuOverride: {
        FreeGb: 13.0,
        Index: 0,
        IsDiscrete: true,
        Name: "NVIDIA GeForce RTX 5080",
        TotalGb: 15.92,
        Vendor: "NVIDIA",
      },
      secondaryGpuOverride: {
        FreeGb: 15.18,
        Index: 1,
        IsDiscrete: true,
        Name: "AMD Radeon VII",
        TotalGb: 15.93,
        Vendor: "AMD",
      },
    });

    assert.ok(result);
    assert.ok(
      hostModels.primary.length >= 1,
      "Expected primary RTX 5080 to process production files",
    );
    assert.ok(
      hostModels.secondary.length >= 1,
      "Expected secondary Radeon VII eGPU to process large production files in peer mode",
    );
    assert.ok(
      hostModels.secondary.every((m) => m === "qwen2.5-coder:14b"),
      "Expected 16GB Radeon VII eGPU to run full 14b model instead of 3b",
    );
  });

  it("routes invokeTieredChat to Radeon VII eGPU when RTX 5080 is low VRAM or primary host is down", async () => {
    const calledHosts: string[] = [];
    const mockFetch: typeof fetch = async (input) => {
      const url = String(input);
      if (url.endsWith("/api/ps")) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [
              { name: "qwen2.5-coder:14b", size: 9 * 1024 ** 3 },
              { name: "qwen2.5-coder:3b", size: 2 * 1024 ** 3 },
            ],
          }),
          { status: 200 },
        );
      }
      if (url.endsWith("/api/chat")) {
        calledHosts.push(url);
        return new Response(
          JSON.stringify({ message: { content: "from-egpu" } }),
          { status: 200 },
        );
      }
      return new Response("not found", { status: 404 });
    };

    // RTX 5080 busy in game (3.0 GB free -> Compact) while Radeon VII eGPU has 15.18 GB free -> High
    const res = await invokeTieredChat({
      env: { OLLAMA_HOST: "http://127.0.0.1:11434" },
      fetchImpl: mockFetch,
      primaryGpuOverride: {
        FreeGb: 3.0,
        Index: 0,
        IsDiscrete: true,
        Name: "NVIDIA GeForce RTX 5080",
        TotalGb: 15.92,
        Vendor: "NVIDIA",
      },
      secondaryGpuOverride: {
        FreeGb: 15.18,
        Index: 1,
        IsDiscrete: true,
        Name: "AMD Radeon VII",
        TotalGb: 15.93,
        Vendor: "AMD",
      },
      systemPrompt: "sys",
      userPrompt: "commit msg",
    });

    assert.equal(res.Success, true);
    assert.equal(res.Tier, "High");
    assert.equal(res.Model, "qwen2.5-coder:14b");
    assert.match(res.Target, /AMD Radeon VII/);
    assert.match(calledHosts[0], /11435/);

    // Primary host down -> seamless failover to secondary eGPU
    const failoverRes = await invokeTieredChat({
      env: {
        AI_SECONDARY_OLLAMA_HOST: "http://127.0.0.1:11435",
        OLLAMA_HOST: "http://127.0.0.1:11434",
      },
      fetchImpl: async (input) => {
        const url = String(input);
        if (url.includes("11434")) throw new Error("ECONNREFUSED");
        return mockFetch(input);
      },
      primaryGpuOverride: {
        FreeGb: 14.0,
        Index: 0,
        IsDiscrete: true,
        Name: "NVIDIA GeForce RTX 5080",
        TotalGb: 15.92,
        Vendor: "NVIDIA",
      },
      secondaryGpuOverride: {
        FreeGb: 15.18,
        Index: 1,
        IsDiscrete: true,
        Name: "AMD Radeon VII",
        TotalGb: 15.93,
        Vendor: "AMD",
      },
      systemPrompt: "sys",
      userPrompt: "failover",
    });

    assert.equal(failoverRes.Success, true);
    assert.match(failoverRes.Target, /AMD Radeon VII/);
  });

  it("supports gpu-info CLI command", async () => {
    execFileSyncMock
      .mockReturnValueOnce("0, NVIDIA GeForce RTX 5080, 12852, 16303\n")
      .mockReturnValueOnce(THREE_GPU_DXGI_JSON);
    await runCliBridge(["node", "ai-ollama-tier.ts", "gpu-info"], "{}");
    const out = JSON.parse(String(stdoutSpy.mock.calls.at(-1)?.[0]));
    assert.equal(out.discreteGpus.length, 2);
    assert.equal(out.secondaryGpu.Name, "AMD Radeon VII");
    assert.equal(out.secondaryPeerMode, true);
  });

  it("writes structured AI run logs and prunes entries older than 24 hours", () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "ai-run-log-"));
    try {
      const logPath = path.join(tmpDir, "ai-runs.log");
      const now = Date.parse("2026-12-23T16:00:00.000Z");
      const oldMs = now - 25 * 60 * 60 * 1000;
      const recentMs = now - 2 * 60 * 60 * 1000;

      appendAiRunLog(
        {
          details: { model: "old-model" },
          event: "chat:start",
          logPrefix: "ai-commit",
        },
        { logPath, nowMs: oldMs },
      );
      appendAiRunLog(
        {
          details: {
            model: "qwen2.5-coder:14b",
            target: "GPU 1 (AMD Radeon VII)",
          },
          event: "chat:done",
          logPrefix: "pr-squash",
        },
        { logPath, nowMs: recentMs },
      );
      appendAiRunLog(
        {
          details: { batches: 2, files: 7 },
          event: "map-reduce:done",
          logPrefix: "pr",
        },
        { logPath, nowMs: now },
      );

      const lines = fs.readFileSync(logPath, "utf8").trim().split(/\r?\n/);
      assert.equal(lines.length, 2);
      assert.doesNotMatch(lines.join("\n"), /old-model/);
      assert.match(lines[0], /\[pr-squash\] chat:done/);
      assert.match(lines[0], /target="GPU 1 \(AMD Radeon VII\)"/);
      assert.match(lines[1], /\[pr\] map-reduce:done batches=2 files=7/);

      // Under VITEST, resolveAiRunLogPath must return "" even when a custom env omits VITEST,
      // unless AI_RUN_LOG_PATH is explicitly provided.
      assert.equal(
        resolveAiRunLogPath({ OLLAMA_HOST: "http://127.0.0.1:11434" }),
        "",
      );
      assert.equal(resolveAiRunLogPath({ AI_RUN_LOG_PATH: "off" }), "");
      assert.equal(
        resolveAiRunLogPath({ AI_RUN_LOG_PATH: logPath }),
        path.resolve(logPath),
      );

      // Listr UI guardrails
      assert.equal(shouldUseListrUi({}), false);
      assert.equal(shouldUseListrUi({ AI_FORCE_LISTR: "1" }), true);
      assert.equal(shouldUseListrUi({ AI_NO_LISTR: "1" }), false);
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("records both primary RTX 5080 and secondary Radeon VII workers in AI_RUN_LOG_PATH during peer map-reduce", async () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "ai-dual-log-"));
    try {
      const logPath = path.join(tmpDir, "ai-runs.log");
      const diff = [
        `diff --git a/src/A.cs b/src/A.cs\n+${"a".repeat(4500)}`,
        `diff --git a/src/B.cs b/src/B.cs\n+${"b".repeat(4500)}`,
      ].join("\n");

      const mockFetch: typeof fetch = async (input) => {
        const url = String(input);
        if (url.endsWith("/api/ps")) {
          return new Response(JSON.stringify({ models: [] }), { status: 200 });
        }
        if (url.endsWith("/api/tags")) {
          return new Response(
            JSON.stringify({
              models: [{ name: "qwen2.5-coder:14b", size: 9 * 1024 ** 3 }],
            }),
            { status: 200 },
          );
        }
        return new Response(
          JSON.stringify({
            eval_count: 30,
            eval_duration: 500_000_000,
            message: {
              content: JSON.stringify({
                analysis: "ok",
                change_type: "feat",
                risk: "",
                risk_area: "",
                risk_level: "None",
                summary: "Updated file",
                user_impact: "",
              }),
            },
            prompt_eval_count: 100,
          }),
          { status: 200 },
        );
      };

      const res = await invokePerFileDiffSummary({
        diffText: diff,
        env: {
          AI_GPU_MIN_QUEUE_TOKENS: "0",
          AI_RUN_LOG_PATH: logPath,
          OLLAMA_HOST: "http://127.0.0.1:11434",
        },
        fetchImpl: mockFetch,
        logPrefix: "ai-commit",
        maxFilesPerBatch: 1,
        maxSinglePassChars: 100,
        primaryGpuOverride: {
          FreeGb: 12.5,
          Index: 0,
          IsDiscrete: true,
          Name: "NVIDIA GeForce RTX 5080",
          TotalGb: 15.92,
          Vendor: "NVIDIA",
        },
        secondaryGpuOverride: {
          FreeGb: 15.18,
          Index: 1,
          IsDiscrete: true,
          Name: "AMD Radeon VII",
          TotalGb: 15.93,
          Vendor: "AMD",
        },
      });

      assert.ok(res);
      const logContent = fs.readFileSync(logPath, "utf8");
      assert.match(
        logContent,
        /\[ai-commit\] map-reduce:start .*secondary_host=http:\/\/127\.0\.0\.1:11435/,
      );
      assert.match(logContent, /secondary_mode=peer/);
      assert.match(logContent, /NVIDIA GeForce RTX 5080/);
      assert.match(logContent, /AMD Radeon VII/);
      assert.match(
        logContent,
        /map-reduce:batch .*host=http:\/\/127\.0\.0\.1:11434/,
      );
      assert.match(
        logContent,
        /map-reduce:batch .*host=http:\/\/127\.0\.0\.1:11435/,
      );
      assert.match(
        logContent,
        /\[ai-commit\] map-reduce:done batches=2 elapsed_s=\S+ files=2/,
      );
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("speculatively takes over a stalled secondary GPU batch on the faster primary GPU and aborts the slow request", async () => {
    const diff = [
      `diff --git a/src/Fast.cs b/src/Fast.cs\n+${"a".repeat(4500)}`,
      `diff --git a/src/Stalled.cs b/src/Stalled.cs\n+${"b".repeat(4500)}`,
    ].join("\n");

    let secondaryAborted = false;
    let primaryChatCalls = 0;

    const mockFetch: typeof fetch = async (input, init) => {
      const url = String(input);
      if (url.endsWith("/api/ps")) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [
              { name: "qwen2.5-coder:14b", size: 9 * 1024 ** 3 },
              { name: "qwen2.5-coder:7b", size: 4.5 * 1024 ** 3 },
            ],
          }),
          { status: 200 },
        );
      }
      if (url.includes("11435")) {
        // Simulate stalled secondary GPU that would hang until aborted
        return await new Promise<Response>((_resolve, reject) => {
          init?.signal?.addEventListener("abort", () => {
            secondaryAborted = true;
            reject(new Error("aborted"));
          });
        });
      }
      primaryChatCalls += 1;
      await new Promise((r) => setTimeout(r, 15));
      return new Response(
        JSON.stringify({
          message: {
            content: JSON.stringify({
              analysis: "fast",
              change_type: "feat",
              risk: "",
              risk_area: "",
              risk_level: "None",
              summary: "Completed by primary GPU",
              user_impact: "",
            }),
          },
        }),
        { status: 200 },
      );
    };

    const res = await invokePerFileDiffSummary({
      diffText: diff,
      env: {
        AI_GPU_MIN_QUEUE_TOKENS: "0",
        OLLAMA_HOST: "http://127.0.0.1:11434",
      },
      fetchImpl: mockFetch,
      maxFilesPerBatch: 1,
      maxSinglePassChars: 100,
      primaryGpuOverride: {
        FreeGb: 12.5,
        Index: 0,
        IsDiscrete: true,
        Name: "NVIDIA GeForce RTX 5080",
        TotalGb: 15.92,
        Vendor: "NVIDIA",
      },
      secondaryGpuOverride: {
        FreeGb: 15.18,
        Index: 1,
        IsDiscrete: true,
        Name: "AMD Radeon VII",
        TotalGb: 15.93,
        Vendor: "AMD",
      },
    });

    assert.ok(res);
    assert.equal(primaryChatCalls, 2);
    assert.equal(secondaryAborted, true);
    assert.match(res, /src\/Fast\.cs/);
    assert.match(res, /src\/Stalled\.cs/);
  });
});
