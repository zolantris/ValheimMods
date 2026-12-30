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
  assignQueueDirectionsByModelQuality,
  buildStaticCrossFileHints,
  compactPureMoveDiffs,
  computeFairHostSlotCount,
  computeVramSafeConcurrency,
  detectAllGpus,
  discoverRemoteOllamaPeers,
  estimateKvCachePerSlotGb,
  estimateModelParamsB,
  estimateModelVramGb,
  formatCardTelemetryReport,
  formatChangeScopeSummary,
  formatCrossFileConnectionsContext,
  formatPureMoveGroupLines,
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
  interleaveWorkerSpecsRoundRobin,
  invokeBatchedDiffSummary,
  invokePerFileDiffSummary,
  invokeTieredChat,
  isSecondaryPeerMode,
  isSimpleFileForSecondary,
  isThinkingCapableModel,
  isWeakAnalysisWorker,
  listOllamaModels,
  loadSummaryIgnorePatterns,
  matchGpuBySelector,
  normalizeOllamaHost,
  packFileDiffsIntoBatches,
  parseNvidiaTelemetryCsv,
  parsePureMoveDiff,
  parseSummaryIgnoreContent,
  parseWindowsGpuAdapters,
  resetFailedWakeRemoteAgentCache,
  resetModelsWithoutThinkSupportCache,
  resolveAdaptiveNumCtx,
  resolveAiRunLogPath,
  resolveHostMaxSlotsCap,
  resolvePrimaryOllamaHost,
  resolveSecondaryOllamaHost,
  resolveSummaryIgnoreFile,
  runCliBridge,
  selectFallbackModelForHost,
  selectPreferredOllamaModel,
  selectRoutingTier,
  shouldSpeculativelyRaceBatch,
  shouldUseListrUi,
  sortDiffByPriority,
  splitUnifiedDiffByFile,
  summarizeCardTelemetry,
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

    // Late-2026 MoE parameter counts, weight footprints, and sparse KV cache
    assert.equal(
      estimateModelParamsB(
        "hf.co/bartowski/Nemotron-Labs-Cascade-3-30B-A3B-GGUF:Q4_0",
      ),
      30,
    );
    assert.equal(estimateModelParamsB("qwen3-coder-next"), 80);
    assert.equal(estimateModelParamsB("glm-4.7-flash"), 30);
    assert.equal(estimateModelParamsB("nemotron-3-nano"), 30);
    assert.equal(estimateModelParamsB("nemotron-3.5-lightning"), 30);
    assert.equal(estimateModelParamsB("nemotron-3-super"), 120);
    assert.equal(estimateModelParamsB("qwen4:35b-a3b"), 35);
    assert.equal(estimateModelParamsB("custom-untagged"), 0);

    assert.equal(
      estimateModelVramGb(
        "hf.co/bartowski/Nemotron-Labs-Cascade-3-30B-A3B-GGUF:Q4_0",
      ),
      18.2,
    );
    assert.equal(estimateModelVramGb("qwen3-coder-next"), 48.0);
    assert.equal(estimateModelVramGb("qwen4:35b-a3b"), 36.5);
    assert.equal(estimateModelVramGb("qwen3.6:35b-a3b"), 21.5);
    assert.equal(estimateModelVramGb("qwen3-coder:30b"), 18.6);
    assert.equal(estimateModelVramGb("glm-4.7-flash"), 19.0);
    assert.equal(estimateModelVramGb("gemma4:26b"), 17.0);
    assert.equal(estimateModelVramGb("gpt-oss:20b"), 13.8);

    const dense32Kv = estimateKvCachePerSlotGb("qwen3:32b", 8192, "f16");
    assert.equal(
      estimateKvCachePerSlotGb(
        "hf.co/bartowski/Nemotron-Labs-Cascade-3-30B-A3B-GGUF:Q4_0",
        8192,
        "f16",
      ),
      0.35,
    );
    assert.equal(estimateKvCachePerSlotGb("qwen4:35b-a3b", 8192, "f16"), 0.6);
    assert.equal(
      estimateKvCachePerSlotGb("qwen3-coder-next", 8192, "f16"),
      0.85,
    );
    assert.equal(estimateKvCachePerSlotGb("gpt-oss:20b", 8192, "f16"), 0.45);
    assert.equal(estimateKvCachePerSlotGb("gemma4:26b", 8192, "f16"), 0.65);
    assert.equal(
      estimateKvCachePerSlotGb("qwen3-coder:30b", 8192, "f16"),
      0.75,
    );
    assert.ok(
      estimateKvCachePerSlotGb("qwen4:35b-a3b", 8192, "f16") < dense32Kv,
    );
    assert.ok(
      estimateKvCachePerSlotGb("qwen3-coder-next", 8192, "f16") < dense32Kv,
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

    assert.equal(commitTiers.length, 7);
    assert.equal(commitTiers[0].Name, "Flagship");
    assert.equal(commitTiers[0].Model, "qwen4:35b-a3b");
    assert.equal(commitTiers[1].Name, "Ultra");
    assert.equal(commitTiers[1].Model, "qwen4:35b-a3b");
    assert.equal(commitTiers[2].Name, "High24");
    assert.equal(
      commitTiers[2].Model,
      "hf.co/bartowski/Nemotron-Labs-Cascade-3-30B-A3B-GGUF:Q4_0",
    );
    assert.equal(commitTiers[3].Name, "High");
    assert.equal(commitTiers[3].Model, "gemma4:12b");

    assert.equal(analysisTiers.length, 7);
    assert.equal(analysisTiers[0].Model, "qwen4:35b-a3b");
    assert.equal(analysisTiers[1].Model, "qwen4:35b-a3b");
    assert.equal(
      analysisTiers[2].Model,
      "hf.co/bartowski/Nemotron-Labs-Cascade-3-30B-A3B-GGUF:Q4_0",
    );
    assert.equal(analysisTiers[3].Model, "gemma4:12b");
    assert.equal(analysisTiers[4].MinFreeVramGb, 8.0);
    assert.equal(analysisTiers[4].Model, "qwen3.5:9b");

    assert.equal(translationTiers.length, 6);
    assert.equal(translationTiers[0].Model, "qwen4:35b-a3b");
    assert.equal(translationTiers[1].Model, "gemma4:26b");
    assert.equal(translationTiers[2].Model, "gemma4:12b");
    assert.equal(translationTiers[3].Model, "qwen3.5:9b");
    assert.equal(translationTiers[4].Model, "gemma4:e4b");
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
      assert.equal(fallback.length, 7);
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

    // 11.5 GB free on a 16 GB display GPU must drop to Medium instead of spilling gemma4:12b into RAM
    const mediumAvoidSpill = selectRoutingTier({
      integratedGpu: null,
      primaryGpu: {
        FreeGb: 11.5,
        Index: 0,
        Name: "RTX 5080",
        TotalGb: 16,
        Vendor: "NVIDIA",
      },
      tiers,
    });
    assert.equal(mediumAvoidSpill.Name, "Medium");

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
    assert.match(result.Target, /RTX 4080/);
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
    assert.equal(getRoutingTiers().length, 7);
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
    const capturedSystemPrompts: string[] = [];
    const mockFetch: typeof fetch = async (input, init) => {
      const url = String(input);
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen2.5-coder:14b", size: 8e9 }],
          }),
          { status: 200 },
        );
      }
      if (typeof init?.body === "string") {
        const body = JSON.parse(init.body) as {
          messages?: Array<{ role?: string; content?: string }>;
        };
        const sys = body.messages?.find((m) => m.role === "system")?.content;
        if (sys) capturedSystemPrompts.push(sys);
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
    assert.ok(capturedSystemPrompts.length >= 1);
    assert.match(capturedSystemPrompts[0], /default to "None" or "Low"/);
    assert.match(capturedSystemPrompts[0], /NEVER invent hypothetical/i);
    assert.match(capturedSystemPrompts[0], /fall out of sync/i);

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

  it("keeps the first discrete GPU (e.g. RTX 5080) as primary and assigns the eGPU (3090 Ti or Radeon VII) as secondary", () => {
    const rtx5080 = {
      FreeGb: 12.5,
      Index: 0,
      IsDiscrete: true,
      Name: "NVIDIA GeForce RTX 5080",
      TotalGb: 15.92,
      Vendor: "NVIDIA" as const,
    };
    const rtx3090Ti = {
      FreeGb: 23.5,
      Index: 1,
      IsDiscrete: true,
      Name: "NVIDIA GeForce RTX 3090 Ti",
      TotalGb: 23.99,
      Vendor: "NVIDIA" as const,
    };
    const radeonVii = {
      FreeGb: 15.5,
      Index: 2,
      IsDiscrete: true,
      Name: "AMD Radeon VII",
      TotalGb: 16.0,
      Vendor: "AMD" as const,
    };

    const dualNv = assignPrimaryAndSecondaryGpus({
      discreteGpus: [rtx5080, rtx3090Ti],
      integratedGpus: [],
    });
    assert.equal(dualNv.primaryGpu?.Name, "NVIDIA GeForce RTX 5080");
    assert.equal(dualNv.secondaryGpu?.Name, "NVIDIA GeForce RTX 3090 Ti");

    const nvPlusAmd = assignPrimaryAndSecondaryGpus({
      discreteGpus: [rtx5080, radeonVii],
      integratedGpus: [],
    });
    assert.equal(nvPlusAmd.primaryGpu?.Name, "NVIDIA GeForce RTX 5080");
    assert.equal(nvPlusAmd.secondaryGpu?.Name, "AMD Radeon VII");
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

  it("aborts the speculative racer immediately when the original worker wins the race", async () => {
    const diff = [
      `diff --git a/src/PrimaryBatch.cs b/src/PrimaryBatch.cs\n+${"a".repeat(4500)}`,
      `diff --git a/src/SecondaryBatch.cs b/src/SecondaryBatch.cs\n+${"b".repeat(4500)}`,
    ].join("\n");

    let secondaryChatCalls = 0;
    let speculativeAborted = false;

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
      if (url.includes("11435")) {
        secondaryChatCalls += 1;
        if (secondaryChatCalls === 1) {
          // Secondary finishes its own small batch quickly, then starts racing primary's batch
          await new Promise((r) => setTimeout(r, 10));
          return new Response(
            JSON.stringify({
              message: {
                content: JSON.stringify({
                  analysis: "fast",
                  change_type: "feat",
                  risk: "",
                  risk_area: "",
                  risk_level: "None",
                  summary: "Completed by secondary GPU",
                  user_impact: "",
                }),
              },
            }),
            { status: 200 },
          );
        }
        // Second call on secondary is the speculative race of primary's batch;
        // hang until aborted when primary wins.
        return await new Promise<Response>((_resolve, reject) => {
          init?.signal?.addEventListener("abort", () => {
            speculativeAborted = true;
            reject(new Error("aborted"));
          });
        });
      }
      // Primary takes slightly longer than secondary's first batch so secondary starts racing it,
      // then primary finishes first and wins the race.
      await new Promise((r) => setTimeout(r, 60));
      return new Response(
        JSON.stringify({
          message: {
            content: JSON.stringify({
              analysis: "won",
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
        FreeGb: 23.5,
        Index: 1,
        IsDiscrete: true,
        Name: "NVIDIA GeForce RTX 3090 Ti",
        TotalGb: 23.99,
        Vendor: "NVIDIA",
      },
    });

    assert.ok(res);
    assert.equal(secondaryChatCalls, 2);
    assert.equal(speculativeAborted, true);
    assert.match(res, /src\/PrimaryBatch\.cs/);
    assert.match(res, /src\/SecondaryBatch\.cs/);
  });

  it("resolvePrimaryOllamaHost falls back from unreachable loopback to local LAN IP and honors OLLAMA_HOST", async () => {
    const explicit = await resolvePrimaryOllamaHost({
      env: { OLLAMA_HOST: "100.13.37.54:11434" },
      fetchImpl: vi.fn(),
      localLanIps: ["100.13.37.62"],
    });
    assert.equal(explicit, "http://100.13.37.54:11434");

    const lanFallback = await resolvePrimaryOllamaHost({
      env: {},
      fetchImpl: async (input) => {
        if (String(input).startsWith("http://100.13.37.62:11434")) {
          return new Response(JSON.stringify({ models: [] }), { status: 200 });
        }
        throw new Error("ECONNREFUSED");
      },
      localLanIps: ["100.13.37.62"],
    });
    assert.equal(lanFallback, "http://100.13.37.62:11434");

    const defaultFallback = await resolvePrimaryOllamaHost({
      env: {},
      fetchImpl: async () => {
        throw new Error("ECONNREFUSED");
      },
      localLanIps: ["100.13.37.62"],
    });
    assert.equal(defaultFallback, "http://127.0.0.1:11434");
  });

  it("resolveSecondaryOllamaHost auto-discovers port 11435 on local LAN primary host", async () => {
    const res = await resolveSecondaryOllamaHost({
      discreteGpuCount: 2,
      env: {},
      fetchImpl: async (input) => {
        if (String(input) === "http://100.13.37.62:11435/api/tags") {
          return new Response(JSON.stringify({ models: [] }), { status: 200 });
        }
        throw new Error("ECONNREFUSED");
      },
      localLanIps: ["100.13.37.62"],
      primaryHost: "http://100.13.37.62:11434",
    });
    assert.deepEqual(res, {
      autoDiscovered: true,
      host: "http://100.13.37.62:11435",
    });
  });

  it("compactPureMoveDiffs collapses identical delete+add pairs into rename headers", () => {
    const rawDiff = [
      "diff --git a/src/Old/Foo.cs b/src/Old/Foo.cs",
      "deleted file mode 100644",
      "index 1111111..0000000",
      "--- a/src/Old/Foo.cs",
      "+++ /dev/null",
      "@@ -1,3 +0,0 @@",
      "-namespace Demo;",
      "-public class Foo {}",
      "-// end",
      "diff --git a/src/New/Foo.cs b/src/New/Foo.cs",
      "new file mode 100644",
      "index 0000000..1111111",
      "--- /dev/null",
      "+++ b/src/New/Foo.cs",
      "@@ -0,0 +1,3 @@",
      "+namespace Demo;",
      "+public class Foo {}",
      "+// end",
    ].join("\n");

    const compacted = compactPureMoveDiffs(rawDiff);
    assert.match(
      compacted,
      /diff --git a\/src\/Old\/Foo\.cs b\/src\/New\/Foo\.cs/,
    );
    assert.match(compacted, /similarity index 100%/);
    assert.match(compacted, /rename from src\/Old\/Foo\.cs/);
    assert.match(compacted, /rename to src\/New\/Foo\.cs/);
    assert.ok(!compacted.includes("public class Foo"));
  });

  it("compactPureMoveDiffs preserves modified files that are not identical moves", () => {
    const rawDiff = [
      "diff --git a/src/Old/Bar.cs b/src/Old/Bar.cs",
      "deleted file mode 100644",
      "index 1111111..0000000",
      "--- a/src/Old/Bar.cs",
      "+++ /dev/null",
      "@@ -1,2 +0,0 @@",
      "-public class Bar { int a = 1; }",
      "-// old",
      "diff --git a/src/New/Bar.cs b/src/New/Bar.cs",
      "new file mode 100644",
      "index 0000000..2222222",
      "--- /dev/null",
      "+++ b/src/New/Bar.cs",
      "@@ -0,0 +1,2 @@",
      "+public class Bar { int a = 2; }",
      "+// new",
    ].join("\n");

    assert.equal(compactPureMoveDiffs(rawDiff), rawDiff);
  });

  it("parsePureMoveDiff and invokeBatchedDiffSummary skip LLM calls for pure moves and group by directory", async () => {
    const pureMoveChunk = [
      "diff --git a/SharedScripts/Ammo.cs b/SharedScripts/Cannons/Ammo.cs",
      "similarity index 100%",
      "rename from SharedScripts/Ammo.cs",
      "rename to SharedScripts/Cannons/Ammo.cs",
    ].join("\n");
    const editedMoveChunk = [
      pureMoveChunk,
      "index 111..222 100644",
      "--- a/SharedScripts/Ammo.cs",
      "+++ b/SharedScripts/Cannons/Ammo.cs",
      "@@ -1 +1 @@",
      "-int a = 1;",
      "+int a = 2;",
    ].join("\n");

    assert.deepEqual(parsePureMoveDiff(pureMoveChunk), {
      fromPath: "SharedScripts/Ammo.cs",
      toPath: "SharedScripts/Cannons/Ammo.cs",
    });
    assert.equal(parsePureMoveDiff(editedMoveChunk), null);

    const grouped = formatPureMoveGroupLines([
      {
        fromPath: "SharedScripts/Ammo.cs",
        toPath: "SharedScripts/Cannons/Ammo.cs",
      },
      {
        fromPath: "SharedScripts/Cannon.cs",
        toPath: "SharedScripts/Cannons/Cannon.cs",
      },
      {
        fromPath: "SharedScripts/Anchor.cs",
        toPath: "SharedScripts/Water/Anchor.cs",
      },
    ]);
    assert.equal(grouped.length, 2);
    assert.match(
      grouped[0],
      /Moved 2 files: SharedScripts -> SharedScripts\/Cannons/,
    );
    assert.match(
      grouped[1],
      /Moved SharedScripts\/Anchor\.cs -> SharedScripts\/Water\/Anchor\.cs/,
    );

    const moveOnlyDiff = [
      "diff --git a/SharedScripts/Ammo.cs b/SharedScripts/Cannons/Ammo.cs",
      "similarity index 100%",
      "rename from SharedScripts/Ammo.cs",
      "rename to SharedScripts/Cannons/Ammo.cs",
      "diff --git a/SharedScripts/Cannon.cs b/SharedScripts/Cannons/Cannon.cs",
      "similarity index 100%",
      "rename from SharedScripts/Cannon.cs",
      "rename to SharedScripts/Cannons/Cannon.cs",
    ].join("\n");

    const fetchSpy = vi.fn();
    const result = await invokeBatchedDiffSummary({
      diffText: moveOnlyDiff,
      fetchImpl: fetchSpy,
      maxSinglePassChars: 10,
      primaryGpuOverride: {
        FreeGb: 12,
        Index: 0,
        IsDiscrete: true,
        Name: "RTX 5080",
        TotalGb: 16,
        Vendor: "NVIDIA",
      },
    });

    assert.ok(result);
    assert.equal(fetchSpy.mock.calls.length, 0);
    assert.equal(result.BatchCount, 0);
    assert.equal(result.FileEntries.length, 2);
    assert.match(
      result.FormattedSummaries,
      /Moved 2 files: SharedScripts -> SharedScripts\/Cannons/,
    );
  });

  it("shouldSpeculativelyRaceBatch only lets a faster GPU (or primary before speeds are known) race a slower tail batch", () => {
    const speeds = new Map<string, number>([
      ["http://fast:11434", 76.5],
      ["http://slow:11435", 49.0],
    ]);

    assert.equal(
      shouldSpeculativelyRaceBatch({
        candidateDone: false,
        candidateHost: "http://slow:11435",
        candidateRaced: false,
        hostTokPerSec: speeds,
        queueLabel: "primary",
        secondaryPeerMode: true,
        workerDone: false,
        workerHost: "http://fast:11434",
      }),
      true,
    );
    assert.equal(
      shouldSpeculativelyRaceBatch({
        candidateDone: false,
        candidateHost: "http://fast:11434",
        candidateRaced: false,
        hostTokPerSec: speeds,
        queueLabel: "secondary",
        secondaryPeerMode: true,
        workerDone: false,
        workerHost: "http://slow:11435",
      }),
      false,
    );
    // Before speeds are recorded, secondary/peer must not race primary.
    assert.equal(
      shouldSpeculativelyRaceBatch({
        candidateDone: false,
        candidateHost: "http://fast:11434",
        candidateRaced: false,
        hostTokPerSec: new Map(),
        queueLabel: "peer",
        secondaryPeerMode: true,
        workerDone: false,
        workerHost: "http://mac:11434",
      }),
      false,
    );
    assert.equal(
      shouldSpeculativelyRaceBatch({
        candidateDone: false,
        candidateHost: "http://mac:11434",
        candidateRaced: false,
        hostTokPerSec: new Map(),
        queueLabel: "primary",
        secondaryPeerMode: true,
        workerDone: false,
        workerHost: "http://fast:11434",
      }),
      true,
    );
  });

  it("applies VRAM-bounded fallback so 16GB RTX 5080 skips oversized 24GB MoE models while 3090 Ti uses them", async () => {
    const sharedTags = [
      { name: "qwen3-coder:30b", size: 19 * 1024 ** 3 },
      { name: "qwen3.8:27b", size: 17 * 1024 ** 3 },
      { name: "qwen2.5-coder:14b", size: 9 * 1024 ** 3 },
      { name: "qwen2.5-coder:7b", size: 4.5 * 1024 ** 3 },
    ];
    const mockFetch: typeof fetch = async (input) => {
      const url = String(input);
      if (url.endsWith("/api/ps")) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (url.endsWith("/api/tags")) {
        return new Response(JSON.stringify({ models: sharedTags }), {
          status: 200,
        });
      }
      return new Response(JSON.stringify({ message: { content: "ok" } }), {
        status: 200,
      });
    };

    const res5080 = await invokeTieredChat({
      env: {
        AI_SECONDARY_OLLAMA_HOST: "off",
        OLLAMA_HOST: "http://127.0.0.1:11434",
      },
      fetchImpl: mockFetch,
      primaryGpuOverride: {
        FreeGb: 15.0,
        Index: 0,
        IsDiscrete: true,
        Name: "NVIDIA GeForce RTX 5080",
        TotalGb: 16.0,
        Vendor: "NVIDIA",
      },
      profile: "Commit",
      systemPrompt: "sys",
      userPrompt: "diff",
    });
    assert.equal(res5080.Success, true);
    assert.equal(res5080.Model, "qwen2.5-coder:14b");

    const res3090 = await invokeTieredChat({
      env: {
        AI_SECONDARY_OLLAMA_HOST: "off",
        OLLAMA_HOST: "http://127.0.0.1:11435",
      },
      fetchImpl: mockFetch,
      primaryGpuOverride: {
        FreeGb: 23.0,
        Index: 1,
        IsDiscrete: true,
        Name: "NVIDIA GeForce RTX 3090 Ti",
        TotalGb: 24.0,
        Vendor: "NVIDIA",
      },
      profile: "Commit",
      systemPrompt: "sys",
      userPrompt: "diff",
    });
    assert.equal(res3090.Success, true);
    assert.equal(res3090.Model, "qwen3-coder:30b");
  });

  it("promotes 64GB Mac Studio remote peer for Analysis in invokeTieredChat", async () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "ai-mac-route-"));
    try {
      const cfgPath = path.join(tmpDir, "ai-agents.local.json");
      fs.writeFileSync(
        cfgPath,
        JSON.stringify({
          agents: [
            {
              endpoints: [
                {
                  model: "qwen4:35b-a3b",
                  name: "ethernet",
                  preferredModels: ["qwen4:35b-a3b", "qwen3-coder-next"],
                  role: "peer",
                  unifiedMemory: true,
                  url: "http://100.13.37.236:11434",
                  vramGb: 48,
                },
              ],
              id: "mac-studio",
              name: "Mac Studio 64GB",
            },
          ],
          defaults: {
            broadcast: "100.255.255.255",
            healthPath: "/api/tags",
            healthTimeoutMs: 500,
            wolPort: 9,
          },
        }),
        "utf8",
      );

      execFileSyncMock
        .mockReturnValueOnce("0, NVIDIA GeForce RTX 5080, 15000, 16384\n")
        .mockReturnValueOnce("");
      const chatHosts: string[] = [];
      const mockFetch: typeof fetch = async (input) => {
        const url = String(input);
        if (url.endsWith("/api/ps")) {
          return new Response(JSON.stringify({ models: [] }), { status: 200 });
        }
        if (url.includes("100.13.37.236") && url.endsWith("/api/tags")) {
          return new Response(
            JSON.stringify({
              models: [
                { name: "qwen4:35b-a3b", size: 36.5 * 1024 ** 3 },
                { name: "qwen3-coder:30b", size: 18.6 * 1024 ** 3 },
              ],
            }),
            { status: 200 },
          );
        }
        if (url.endsWith("/api/tags")) {
          return new Response(
            JSON.stringify({
              models: [{ name: "gpt-oss:20b", size: 13.8 * 1024 ** 3 }],
            }),
            { status: 200 },
          );
        }
        if (url.endsWith("/api/chat")) {
          chatHosts.push(url);
          return new Response(
            JSON.stringify({ message: { content: "from-mac" } }),
            {
              status: 200,
            },
          );
        }
        return new Response("not found", { status: 404 });
      };

      const res = await invokeTieredChat({
        env: {
          AI_SECONDARY_OLLAMA_HOST: "off",
          OLLAMA_HOST: "http://127.0.0.1:11434",
        },
        fetchImpl: mockFetch,
        profile: "Analysis",
        remoteConfigPath: cfgPath,
        systemPrompt: "sys",
        userPrompt: "analyze",
      });
      assert.equal(res.Success, true);
      assert.equal(res.Tier, "Flagship");
      assert.equal(res.Model, "qwen4:35b-a3b");
      assert.match(chatHosts[0], /100\.13\.37\.236:11434/);

      // Commit tasks also prefer remote Mac Studio 64GB (qwen4:35b-a3b) when online
      execFileSyncMock
        .mockReturnValueOnce("0, NVIDIA GeForce RTX 5080, 15000, 16384\n")
        .mockReturnValueOnce("");
      const commitRes = await invokeTieredChat({
        env: {
          AI_SECONDARY_OLLAMA_HOST: "off",
          OLLAMA_HOST: "http://127.0.0.1:11434",
        },
        fetchImpl: mockFetch,
        profile: "Commit",
        remoteConfigPath: cfgPath,
        systemPrompt: "sys",
        userPrompt: "commit msg",
      });
      assert.equal(commitRes.Success, true);
      assert.equal(commitRes.Model, "qwen4:35b-a3b");
      assert.match(chatHosts[1], /100\.13\.37\.236:11434/);
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("auto-sends Wake-on-LAN to remote peers and waits for a sleeping Mac Studio to come online", async () => {
    resetFailedWakeRemoteAgentCache();
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "ai-tier-wol-"));
    try {
      const cfgPath = path.join(tmpDir, "ai-agents.local.json");
      fs.writeFileSync(
        cfgPath,
        JSON.stringify({
          agents: [
            {
              endpoints: [
                {
                  model: "qwen4:35b-a3b",
                  name: "ethernet",
                  role: "peer",
                  unifiedMemory: true,
                  url: "http://100.13.37.236:11434",
                  vramGb: 48,
                },
              ],
              id: "mac-studio",
              name: "Mac Studio 64GB",
              wol: {
                broadcast: "100.255.255.255",
                enabled: true,
                mac: "a4:fc:14:17:4a:83",
                port: 9,
              },
            },
          ],
          defaults: {
            broadcast: "100.255.255.255",
            healthPath: "/api/tags",
            healthTimeoutMs: 500,
            wolPort: 9,
          },
        }),
        "utf8",
      );

      let wolCount = 0;
      let tagsAttempts = 0;
      const sendWolFn = async (packet: Buffer) => {
        wolCount += 1;
        return packet.length;
      };
      const mockFetch: typeof fetch = async (input) => {
        const url = String(input);
        if (url.includes("100.13.37.236") && url.endsWith("/api/tags")) {
          tagsAttempts += 1;
          // Offline on first probe (sleeping), online on second probe after WoL
          if (tagsAttempts === 1) {
            throw new Error("EHOSTUNREACH");
          }
          return new Response(
            JSON.stringify({ models: [{ name: "qwen4:35b-a3b" }] }),
            { status: 200 },
          );
        }
        if (url.endsWith("/api/ps")) {
          return new Response(JSON.stringify({ models: [] }), { status: 200 });
        }
        throw new Error("offline");
      };

      const peers = await discoverRemoteOllamaPeers({
        configPath: cfgPath,
        env: {},
        fetchImpl: mockFetch,
        localLanIps: ["100.13.37.62"],
        logPrefix: "ai-commit",
        sendWolFn,
        sleepFn: async () => {},
        wakePollIntervalMs: 10,
        wakeWaitTimeoutMs: 5000,
      });

      assert.equal(wolCount, 1);
      assert.equal(peers.length, 1);
      assert.equal(peers[0].agentId, "mac-studio");
      assert.equal(peers[0].url, "http://100.13.37.236:11434");

      // Respects AI_AUTO_WOL=off
      wolCount = 0;
      await discoverRemoteOllamaPeers({
        configPath: cfgPath,
        env: { AI_AUTO_WOL: "off" },
        fetchImpl: mockFetch,
        localLanIps: ["100.13.37.62"],
        sendWolFn,
        sleepFn: async () => {},
      });
      assert.equal(wolCount, 0);
    } finally {
      resetFailedWakeRemoteAgentCache();
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("caches failed remote WoL wake per-process so subsequent calls do not re-wait", async () => {
    resetFailedWakeRemoteAgentCache();
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "ai-tier-wol-fail-"));
    try {
      const cfgPath = path.join(tmpDir, "ai-agents.local.json");
      fs.writeFileSync(
        cfgPath,
        JSON.stringify({
          agents: [
            {
              endpoints: [
                {
                  name: "ethernet",
                  role: "peer",
                  url: "http://100.13.37.236:11434",
                },
              ],
              id: "mac-studio",
              wol: { enabled: true, mac: "a4:fc:14:17:4a:83" },
            },
          ],
          defaults: {
            broadcast: "100.255.255.255",
            healthPath: "/api/tags",
            healthTimeoutMs: 100,
            wolPort: 9,
          },
        }),
        "utf8",
      );

      let wolCount = 0;
      let sleepCalls = 0;
      const sendWolFn = async (packet: Buffer) => {
        wolCount += 1;
        return packet.length;
      };
      const alwaysOfflineFetch: typeof fetch = async () => {
        throw new Error("EHOSTUNREACH");
      };

      const first = await discoverRemoteOllamaPeers({
        configPath: cfgPath,
        env: {},
        fetchImpl: alwaysOfflineFetch,
        localLanIps: ["100.13.37.62"],
        sendWolFn,
        sleepFn: async () => {
          sleepCalls += 1;
        },
        wakePollIntervalMs: 5,
        wakeWaitTimeoutMs: 15,
      });
      assert.equal(first.length, 0);
      assert.equal(wolCount, 1);

      const sleepsBeforeSecond = sleepCalls;
      const second = await discoverRemoteOllamaPeers({
        configPath: cfgPath,
        env: {},
        fetchImpl: alwaysOfflineFetch,
        localLanIps: ["100.13.37.62"],
        sendWolFn,
        sleepFn: async () => {
          sleepCalls += 1;
        },
        wakePollIntervalMs: 5,
        wakeWaitTimeoutMs: 5000,
      });
      assert.equal(second.length, 0);
      // Still sends the 1ms WoL packet to keep active/wake, but does not block waiting again
      assert.equal(wolCount, 2);
      assert.equal(sleepCalls, sleepsBeforeSecond);
    } finally {
      resetFailedWakeRemoteAgentCache();
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("parses per-card nvidia-smi telemetry and flags scheduled-vs-observed mismatches", () => {
    const sample1 = parseNvidiaTelemetryCsv(
      [
        "0, NVIDIA GeForce RTX 5080, GPU-5080, 2, 4100, 16303, 30, 28.5",
        "1, NVIDIA GeForce RTX 3090 Ti, GPU-3090, 62, 17800, 24564, 61, 276.3",
      ].join("\n"),
      [
        "GPU-5080, 1000, C:\\Windows\\explorer.exe",
        "GPU-3090, 6320, C:\\Users\\fre\\AppData\\Local\\Programs\\Ollama\\lib\\ollama\\llama-server.exe",
        "GPU-3090, 6321, C:\\Users\\fre\\AppData\\Local\\Programs\\Ollama\\lib\\ollama\\llama-server.exe",
      ].join("\n"),
    );
    const sample2 = parseNvidiaTelemetryCsv(
      [
        "0, NVIDIA GeForce RTX 5080, GPU-5080, 4, 4120, 16303, 31, 30.0",
        "1, NVIDIA GeForce RTX 3090 Ti, GPU-3090, 88, 18200, 24564, 64, 295.0",
      ].join("\n"),
      [
        "GPU-3090, 6320, C:\\Users\\fre\\AppData\\Local\\Programs\\Ollama\\lib\\ollama\\llama-server.exe",
      ].join("\n"),
    );

    const summaries = summarizeCardTelemetry(
      [sample1, sample2],
      [
        {
          avgTokPerSec: 32.4,
          batchesDone: 3,
          filesDone: 8,
          gpuIndex: 0,
          gpuName: "NVIDIA GeForce RTX 5080",
          host: "http://127.0.0.1:11434",
          model: "qwen2.5-coder:7b",
        },
        {
          avgTokPerSec: 144.5,
          batchesDone: 1,
          filesDone: 3,
          gpuIndex: 1,
          gpuName: "NVIDIA GeForce RTX 3090 Ti",
          host: "http://100.13.37.62:11435",
          model: "nemotron",
        },
      ],
    );

    assert.equal(summaries.length, 2);
    // RTX 5080 was scheduled 3 batches but had 0 ollama procs and <=4% util -> MISMATCH
    assert.equal(summaries[0].index, 0);
    assert.equal(summaries[0].ollamaSeen, false);
    assert.equal(summaries[0].mismatch, true);
    assert.match(summaries[0].mismatchReason, /another GPU/);

    // RTX 3090 Ti actually ran llama-server at up to 88% util -> OK
    assert.equal(summaries[1].index, 1);
    assert.equal(summaries[1].ollamaSeen, true);
    assert.equal(summaries[1].maxOllamaProcs, 2);
    assert.equal(summaries[1].peakUtilPct, 88);
    assert.equal(summaries[1].mismatch, false);

    const lines = formatCardTelemetryReport(summaries, "ai-commit");
    assert.equal(lines.length, 3);
    assert.match(lines[1], /\[GPU 0\].*\[MISMATCH:/);
    assert.match(lines[2], /\[GPU 1\].*ollama=YES \(2 procs\).*\[OK\]/);
  });

  it("re-queues failed batches from an erroring secondary GPU to healthy workers and benches it after 3 consecutive errors", async () => {
    const fileDiffs = Array.from({ length: 6 }, (_, i) => {
      const name = `src/Module${i}.cs`;
      return `diff --git a/${name} b/${name}\n--- a/${name}\n+++ b/${name}\n@@ -1 +1,3 @@\n-old\n+new${i}\n+extra${i}\n`;
    }).join("\n");

    let secondaryChatHits = 0;
    let primaryChatHits = 0;
    const mockFetch: typeof fetch = async (input, init) => {
      const url = String(input);
      if (url.endsWith("/api/ps")) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen2.5-coder:7b", size: 4.4 * 1024 ** 3 }],
          }),
          { status: 200 },
        );
      }
      if (url.includes("11435") && url.endsWith("/api/chat")) {
        secondaryChatHits += 1;
        return new Response("Compute error", { status: 500 });
      }
      if (url.includes("11434") && url.endsWith("/api/chat")) {
        primaryChatHits += 1;
        const body = JSON.parse(String(init?.body || "{}")) as {
          messages?: Array<{ content?: string }>;
        };
        const userText = body.messages?.[1]?.content || "";
        const match = userText.match(/File:\s*(\S+)|-\s+(src\/Module\d+\.cs)/);
        const filePath = match?.[1] || match?.[2] || "src/Module0.cs";
        return new Response(
          JSON.stringify({
            eval_count: 30,
            eval_duration: 250_000_000,
            message: {
              content: JSON.stringify({
                analysis: "ok",
                change_type: "fix",
                risk: "",
                risk_area: "",
                risk_level: "None",
                summary: `clean summary for ${filePath}`,
                user_impact: "",
              }),
            },
            prompt_eval_count: 50,
          }),
          { status: 200 },
        );
      }
      return new Response("not found", { status: 404 });
    };

    const res = await invokeBatchedDiffSummary({
      diffText: fileDiffs,
      env: {
        AI_FORCE_ALL_GPUS: "1",
        AI_NO_LISTR: "1",
        AI_SECONDARY_OLLAMA_HOST: "http://127.0.0.1:11435",
        OLLAMA_HOST: "http://127.0.0.1:11434",
      },
      fetchImpl: mockFetch,
      logPrefix: "requeue-test",
      maxConcurrency: 1,
      maxFilesPerBatch: 1,
      maxSinglePassChars: 10,
      modelOverride: "qwen2.5-coder:7b",
      primaryGpuOverride: {
        FreeGb: 12,
        Index: 0,
        Name: "RTX 5080",
        TotalGb: 16,
        Vendor: "NVIDIA",
      },
      secondaryGpuOverride: {
        FreeGb: 20,
        Index: 1,
        Name: "RTX 3090 Ti",
        TotalGb: 24,
        Vendor: "NVIDIA",
      },
    });

    assert.ok(res);
    assert.equal(res.FileEntries.length, 6);
    // Every single file should have a real summary from the healthy 5080 — zero "[summary unavailable]"!
    for (const entry of res.FileEntries) {
      assert.doesNotMatch(entry.Summary, /summary unavailable/i);
      assert.match(entry.Summary, /clean summary for/);
    }
    assert.ok(primaryChatHits >= 6);
    // Secondary should have been benched after 3 consecutive errors (not burning through all 6)
    assert.ok(secondaryChatHits <= 3);
  });

  it("resolveHostMaxSlotsCap defaults to 1 unless OLLAMA_NUM_PARALLEL > 1 and no peer GPUs are active", () => {
    assert.equal(resolveHostMaxSlotsCap({ isLocalHost: true }).maxSlotsCap, 1);
    assert.equal(
      resolveHostMaxSlotsCap({
        isLocalHost: true,
        ollamaNumParallel: "1",
      }).maxSlotsCap,
      1,
    );
    assert.equal(
      resolveHostMaxSlotsCap({
        isLocalHost: true,
        ollamaNumParallel: "4",
      }).maxSlotsCap,
      4,
    );
    assert.equal(
      resolveHostMaxSlotsCap({
        isLocalHost: true,
        ollamaNumParallel: "8",
      }).maxSlotsCap,
      4,
    );
    // Multi-GPU / peer runs cap each GPU to 1 slot even when OLLAMA_NUM_PARALLEL > 1
    assert.equal(
      resolveHostMaxSlotsCap({
        hasPeerWorkers: true,
        isLocalHost: true,
        ollamaNumParallel: "4",
      }).maxSlotsCap,
      1,
    );
    assert.equal(
      resolveHostMaxSlotsCap({
        isLocalHost: false,
        ollamaNumParallel: "4",
      }).maxSlotsCap,
      1,
    );
    assert.equal(
      resolveHostMaxSlotsCap({
        isLocalHost: true,
        ollamaNumParallel: "4",
        preferSingleMegaSlot: true,
      }).maxSlotsCap,
      1,
    );
  });

  it("computeFairHostSlotCount and interleaveWorkerSpecsRoundRobin prevent primary from starving peer GPUs", () => {
    assert.equal(
      computeFairHostSlotCount({
        otherActiveHostCount: 2,
        requestedSlots: 4,
        sharesQueueWithPeers: true,
        totalBatches: 4,
      }),
      2,
    );
    assert.equal(
      computeFairHostSlotCount({
        otherActiveHostCount: 2,
        requestedSlots: 4,
        sharesQueueWithPeers: true,
        totalBatches: 2,
      }),
      1,
    );
    assert.equal(
      computeFairHostSlotCount({
        otherActiveHostCount: 0,
        requestedSlots: 4,
        sharesQueueWithPeers: false,
        totalBatches: 4,
      }),
      4,
    );

    const interleaved = interleaveWorkerSpecsRoundRobin([
      { workers: ["5080-s1", "5080-s2", "5080-s3"] },
      { workers: ["3090ti-s1"] },
      { workers: ["mac-s1"] },
    ]);
    assert.deepEqual(interleaved, [
      "5080-s1",
      "3090ti-s1",
      "mac-s1",
      "5080-s2",
      "5080-s3",
    ]);
  });

  it("defaults single-GPU 7B map-reduce to 1 concurrent slot unless OLLAMA_NUM_PARALLEL > 1", async () => {
    const fileDiffs = Array.from(
      { length: 4 },
      (_, i) =>
        `diff --git a/src/Solo${i}.cs b/src/Solo${i}.cs\n--- a/src/Solo${i}.cs\n+++ b/src/Solo${i}.cs\n@@ -1,1 +1,2 @@\n+public class Solo${i} {}\n`,
    ).join("\n");

    const runWithParallel = async (ollamaNumParallel?: string) => {
      let inFlight = 0;
      let maxInFlight = 0;
      const mockFetch: typeof fetch = async (input) => {
        const url = String(input);
        if (url.endsWith("/api/ps")) {
          return new Response(JSON.stringify({ models: [] }), { status: 200 });
        }
        if (url.endsWith("/api/tags")) {
          return new Response(
            JSON.stringify({
              models: [{ name: "qwen2.5-coder:7b", size: 4.7 * 1024 ** 3 }],
            }),
            { status: 200 },
          );
        }
        if (url.endsWith("/api/chat")) {
          inFlight += 1;
          maxInFlight = Math.max(maxInFlight, inFlight);
          await new Promise((r) => setTimeout(r, 20));
          inFlight -= 1;
          return new Response(
            JSON.stringify({
              eval_count: 20,
              eval_duration: 200_000_000,
              message: {
                content: JSON.stringify({
                  analysis: "ok",
                  change_type: "feat",
                  risk: "",
                  risk_area: "",
                  risk_level: "None",
                  summary: "solo summary",
                  user_impact: "",
                }),
              },
              prompt_eval_count: 50,
            }),
            { status: 200 },
          );
        }
        return new Response("not found", { status: 404 });
      };

      const env: NodeJS.ProcessEnv = {
        AI_NO_LISTR: "1",
        AI_SECONDARY_OLLAMA_HOST: "none",
        OLLAMA_HOST: "http://127.0.0.1:11434",
      };
      if (ollamaNumParallel) env.OLLAMA_NUM_PARALLEL = ollamaNumParallel;

      const res = await invokeBatchedDiffSummary({
        diffText: fileDiffs,
        env,
        fetchImpl: mockFetch,
        logPrefix: "solo-slot-test",
        maxFilesPerBatch: 1,
        maxSinglePassChars: 10,
        modelOverride: "qwen2.5-coder:7b",
        primaryGpuOverride: {
          FreeGb: 14.0,
          Index: 0,
          IsDiscrete: true,
          Name: "NVIDIA GeForce RTX 5080",
          TotalGb: 16.0,
          Vendor: "NVIDIA",
        },
        secondaryGpuOverride: null,
      });
      assert.ok(res);
      assert.equal(res.FileEntries.length, 4);
      return maxInFlight;
    };

    assert.equal(await runWithParallel(undefined), 1);
    assert.equal(await runWithParallel("4"), 4);
  });

  it("caps multi-GPU peers to 1 slot each and dispatches round-robin so secondary GPU is never starved", async () => {
    const fileDiffs = Array.from(
      { length: 4 },
      (_, i) =>
        `diff --git a/src/Fair${i}.cs b/src/Fair${i}.cs\n--- a/src/Fair${i}.cs\n+++ b/src/Fair${i}.cs\n@@ -1,1 +1,2 @@\n+public class Fair${i} { /* ${"x".repeat(600)} */ }\n`,
    ).join("\n");

    const runScenario = async (extraEnv: NodeJS.ProcessEnv) => {
      const dispatchOrder: string[] = [];
      let primaryInFlight = 0;
      let maxPrimaryInFlight = 0;
      let secondaryCalls = 0;
      const mockFetch: typeof fetch = async (input) => {
        const url = String(input);
        if (url.endsWith("/api/ps")) {
          return new Response(JSON.stringify({ models: [] }), { status: 200 });
        }
        if (url.endsWith("/api/tags")) {
          return new Response(
            JSON.stringify({
              models: [{ name: "qwen2.5-coder:7b", size: 4.7 * 1024 ** 3 }],
            }),
            { status: 200 },
          );
        }
        if (url.endsWith("/api/chat")) {
          const isSecondary = url.includes("11435");
          dispatchOrder.push(isSecondary ? "secondary" : "primary");
          if (isSecondary) {
            secondaryCalls += 1;
          } else {
            primaryInFlight += 1;
            maxPrimaryInFlight = Math.max(maxPrimaryInFlight, primaryInFlight);
          }
          await new Promise((r) => setTimeout(r, 25));
          if (!isSecondary) {
            primaryInFlight -= 1;
          }
          return new Response(
            JSON.stringify({
              eval_count: 20,
              eval_duration: 200_000_000,
              message: {
                content: JSON.stringify({
                  analysis: "ok",
                  change_type: "feat",
                  risk: "",
                  risk_area: "",
                  risk_level: "None",
                  summary: "fair summary",
                  user_impact: "",
                }),
              },
              prompt_eval_count: 50,
            }),
            { status: 200 },
          );
        }
        return new Response("not found", { status: 404 });
      };

      const res = await invokeBatchedDiffSummary({
        diffText: fileDiffs,
        env: {
          AI_FORCE_ALL_GPUS: "1",
          AI_NO_LISTR: "1",
          AI_SECONDARY_OLLAMA_HOST: "http://127.0.0.1:11435",
          OLLAMA_HOST: "http://127.0.0.1:11434",
          ...extraEnv,
        },
        fetchImpl: mockFetch,
        logPrefix: "fair-dispatch-test",
        maxFilesPerBatch: 1,
        maxSinglePassChars: 10,
        modelOverride: "qwen2.5-coder:7b",
        primaryGpuOverride: {
          FreeGb: 14.0,
          Index: 0,
          IsDiscrete: true,
          Name: "NVIDIA GeForce RTX 5080",
          TotalGb: 16.0,
          Vendor: "NVIDIA",
        },
        secondaryGpuOverride: {
          FreeGb: 20.0,
          Index: 1,
          IsDiscrete: true,
          Name: "NVIDIA GeForce RTX 3090 Ti",
          TotalGb: 24.0,
          Vendor: "NVIDIA",
        },
      });
      assert.ok(res);
      assert.equal(res.FileEntries.length, 4);
      return { dispatchOrder, maxPrimaryInFlight, secondaryCalls };
    };

    // Even with OLLAMA_NUM_PARALLEL=4, multi-GPU mode caps primary to 1 slot
    const capped = await runScenario({ OLLAMA_NUM_PARALLEL: "4" });
    assert.equal(capped.maxPrimaryInFlight, 1);
    assert.ok(capped.secondaryCalls >= 1);
    assert.deepEqual(capped.dispatchOrder.slice(0, 2), [
      "primary",
      "secondary",
    ]);

    // Even with explicit AI_MAP_CONCURRENCY=4 on 4 batches, round-robin wave
    // claiming ensures Slot 1 of secondary claims before Slot 2+ of primary,
    // and primary never spawns more than (4 - 1) = 3 slots.
    const forced = await runScenario({ AI_MAP_CONCURRENCY: "4" });
    assert.ok(forced.maxPrimaryInFlight <= 3);
    assert.ok(forced.secondaryCalls >= 1);
    assert.deepEqual(forced.dispatchOrder.slice(0, 2), [
      "primary",
      "secondary",
    ]);
  });

  it("suppresses spurious egpu tip on delegation and lets AI_FORCE_ALL_GPUS override delegateToSecondary", async () => {
    const fileDiffs = [1, 2, 3, 4]
      .map(
        (i) =>
          `diff --git a/src/File${i}.cs b/src/File${i}.cs\n--- a/src/File${i}.cs\n+++ b/src/File${i}.cs\n@@ -1,1 +1,2 @@\n+// line ${i}\n+public class File${i} { public int Val${i} = ${i}; }`,
      )
      .join("\n");

    const buildMockFetch = (onChat: (isSecondary: boolean) => void) => {
      return async (url: string | URL | Request) => {
        const u = String(url);
        const isSecondary = u.includes(":11435");
        if (u.includes("/api/ps")) {
          return new Response(JSON.stringify({ models: [] }), { status: 200 });
        }
        if (u.includes("/api/tags")) {
          return new Response(
            JSON.stringify({
              models: [{ name: "qwen2.5-coder:7b", size: 4_700_000_000 }],
            }),
            { status: 200 },
          );
        }
        if (u.includes("/api/chat")) {
          onChat(isSecondary);
          await new Promise((r) => setTimeout(r, 15));
          return new Response(
            JSON.stringify({
              eval_count: 20,
              eval_duration: 200_000_000,
              message: {
                content: JSON.stringify({
                  analysis: "ok",
                  change_type: "feat",
                  risk: "",
                  risk_area: "",
                  risk_level: "None",
                  summary: "ok summary",
                  user_impact: "",
                }),
              },
              prompt_eval_count: 50,
            }),
            { status: 200 },
          );
        }
        return new Response("not found", { status: 404 });
      };
    };

    // Case 1: Delegation happens (primary 85%, secondary 5%) -> no spurious egpu tip
    stderrSpy.mockClear();
    let delegatedPrimaryChats = 0;
    let delegatedSecondaryChats = 0;
    const delegatedRes = await invokeBatchedDiffSummary({
      deferredGpuPollIntervalMs: 10,
      diffText: fileDiffs,
      env: {
        AI_NO_LISTR: "1",
        AI_SECONDARY_OLLAMA_HOST: "http://127.0.0.1:11435",
        OLLAMA_HOST: "http://127.0.0.1:11434",
      },
      fetchImpl: buildMockFetch((isSec) => {
        if (isSec) delegatedSecondaryChats += 1;
        else delegatedPrimaryChats += 1;
      }),
      gpuTelemetrySampler: async () => [
        {
          index: 0,
          memoryTotalGb: 15.9,
          memoryUsedGb: 6.9,
          name: "NVIDIA GeForce RTX 5080",
          ollamaProcessCount: 0,
          powerW: 280,
          temperatureC: 55,
          utilizationPct: 85,
          uuid: "GPU-5080",
        },
        {
          index: 1,
          memoryTotalGb: 24,
          memoryUsedGb: 1,
          name: "NVIDIA GeForce RTX 3090 Ti",
          ollamaProcessCount: 1,
          powerW: 120,
          temperatureC: 48,
          utilizationPct: 45,
          uuid: "GPU-3090TI",
        },
      ],
      logPrefix: "delegation-tip-test",
      maxFilesPerBatch: 1,
      maxSinglePassChars: 10,
      modelOverride: "qwen2.5-coder:7b",
      primaryGpuOverride: {
        FreeGb: 9,
        Index: 0,
        IsDiscrete: true,
        Name: "NVIDIA GeForce RTX 5080",
        TotalGb: 15.9,
        UtilizationPct: 85,
        Vendor: "NVIDIA",
      },
      secondaryGpuOverride: {
        FreeGb: 23,
        Index: 1,
        IsDiscrete: true,
        Name: "NVIDIA GeForce RTX 3090 Ti",
        TotalGb: 24,
        UtilizationPct: 5,
        Vendor: "NVIDIA",
      },
    });
    assert.ok(delegatedRes);
    assert.equal(delegatedRes.FileEntries.length, 4);
    assert.equal(delegatedPrimaryChats, 0);
    assert.ok(delegatedSecondaryChats >= 4);
    const delegatedStderr = stderrSpy.mock.calls
      .map((c) => String(c[0]))
      .join("");
    assert.match(delegatedStderr, /Delegating batched summary/);
    assert.doesNotMatch(delegatedStderr, /run '\.\\mod\.ps1 egpu'/);

    // Case 2: AI_FORCE_ALL_GPUS=1 overrides delegateToSecondary so both GPUs run
    stderrSpy.mockClear();
    let forcedPrimaryChats = 0;
    let forcedSecondaryChats = 0;
    const forcedRes = await invokeBatchedDiffSummary({
      diffText: fileDiffs,
      env: {
        AI_FORCE_ALL_GPUS: "1",
        AI_NO_LISTR: "1",
        AI_SECONDARY_OLLAMA_HOST: "http://127.0.0.1:11435",
        OLLAMA_HOST: "http://127.0.0.1:11434",
      },
      fetchImpl: buildMockFetch((isSec) => {
        if (isSec) forcedSecondaryChats += 1;
        else forcedPrimaryChats += 1;
      }),
      logPrefix: "force-all-override-test",
      maxFilesPerBatch: 1,
      maxSinglePassChars: 10,
      modelOverride: "qwen2.5-coder:7b",
      primaryGpuOverride: {
        FreeGb: 9,
        Index: 0,
        IsDiscrete: true,
        Name: "NVIDIA GeForce RTX 5080",
        TotalGb: 15.9,
        UtilizationPct: 85,
        Vendor: "NVIDIA",
      },
      secondaryGpuOverride: {
        FreeGb: 23,
        Index: 1,
        IsDiscrete: true,
        Name: "NVIDIA GeForce RTX 3090 Ti",
        TotalGb: 24,
        UtilizationPct: 5,
        Vendor: "NVIDIA",
      },
    });
    assert.ok(forcedRes);
    assert.equal(forcedRes.FileEntries.length, 4);
    assert.ok(forcedPrimaryChats >= 1);
    assert.ok(forcedSecondaryChats >= 1);
    const forcedStderr = stderrSpy.mock.calls.map((c) => String(c[0])).join("");
    assert.doesNotMatch(forcedStderr, /Delegating batched summary/);
    assert.doesNotMatch(forcedStderr, /run '\.\\mod\.ps1 egpu'/);
  });

  it("joins a deferred busy primary GPU mid-run once cooled with sufficient VRAM and reports both cards in telemetry", async () => {
    const fileDiffs = [1, 2, 3, 4, 5, 6]
      .map(
        (i) =>
          `diff --git a/src/Item${i}.cs b/src/Item${i}.cs\n--- a/src/Item${i}.cs\n+++ b/src/Item${i}.cs\n@@ -1,1 +1,2 @@\n+// item ${i}\n+public class Item${i} { public int Id${i} = ${i}; }`,
      )
      .join("\n");

    const chatOrder: string[] = [];
    let pollCount = 0;

    const mockFetch = async (url: string | URL | Request) => {
      const u = String(url);
      const isSecondary = u.includes(":11435");
      if (u.includes("/api/ps")) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (u.includes("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen2.5-coder:7b", size: 4_700_000_000 }],
          }),
          { status: 200 },
        );
      }
      if (u.includes("/api/chat")) {
        chatOrder.push(isSecondary ? "secondary" : "primary");
        await new Promise((r) => setTimeout(r, isSecondary ? 40 : 10));
        return new Response(
          JSON.stringify({
            eval_count: 20,
            eval_duration: 200_000_000,
            message: {
              content: JSON.stringify({
                analysis: "ok",
                change_type: "feat",
                risk: "",
                risk_area: "",
                risk_level: "None",
                summary: `summary from ${isSecondary ? "3090ti" : "5080"}`,
                user_impact: "",
              }),
            },
            prompt_eval_count: 50,
          }),
          { status: 200 },
        );
      }
      return new Response("not found", { status: 404 });
    };

    const res = await invokeBatchedDiffSummary({
      deferredGpuPollIntervalMs: 10,
      diffText: fileDiffs,
      env: {
        AI_NO_LISTR: "1",
        AI_SECONDARY_OLLAMA_HOST: "http://127.0.0.1:11435",
        OLLAMA_HOST: "http://127.0.0.1:11434",
      },
      fetchImpl: mockFetch,
      gpuTelemetrySampler: async () => {
        pollCount += 1;
        // Poll 1: still busy; Polls 2+: cooled (15%) with 14.5 GB free VRAM
        const isStillBusy = pollCount === 1;
        return [
          {
            index: 0,
            memoryTotalGb: 15.9,
            memoryUsedGb: isStillBusy ? 6.9 : 1.4,
            name: "NVIDIA GeForce RTX 5080",
            ollamaProcessCount: isStillBusy ? 0 : 1,
            powerW: isStillBusy ? 280 : 140,
            temperatureC: 52,
            utilizationPct: isStillBusy ? 82 : 15,
            uuid: "GPU-5080",
          },
          {
            index: 1,
            memoryTotalGb: 24,
            memoryUsedGb: 10,
            name: "NVIDIA GeForce RTX 3090 Ti",
            ollamaProcessCount: 1,
            powerW: 210,
            temperatureC: 60,
            utilizationPct: 88,
            uuid: "GPU-3090TI",
          },
        ];
      },
      logPrefix: "midrun-join-test",
      maxFilesPerBatch: 1,
      maxSinglePassChars: 10,
      modelOverride: "qwen2.5-coder:7b",
      primaryGpuOverride: {
        FreeGb: 9,
        Index: 0,
        IsDiscrete: true,
        Name: "NVIDIA GeForce RTX 5080",
        TotalGb: 15.9,
        UtilizationPct: 85,
        Vendor: "NVIDIA",
      },
      secondaryGpuOverride: {
        FreeGb: 23,
        Index: 1,
        IsDiscrete: true,
        Name: "NVIDIA GeForce RTX 3090 Ti",
        TotalGb: 24,
        UtilizationPct: 5,
        Vendor: "NVIDIA",
      },
    });

    assert.ok(res);
    assert.equal(res.FileEntries.length, 6);
    assert.equal(chatOrder[0], "secondary");
    assert.ok(
      chatOrder.includes("primary"),
      `Expected deferred primary GPU to join mid-run; chatOrder=${chatOrder.join(",")}`,
    );
    const stderrText = stderrSpy.mock.calls.map((c) => String(c[0])).join("");
    assert.match(stderrText, /became available mid-run/);
    assert.match(
      stderrText,
      /\[GPU 0\] NVIDIA GeForce RTX 5080: scheduled [1-9]/,
    );
    assert.match(
      stderrText,
      /\[GPU 1\] NVIDIA GeForce RTX 3090 Ti: scheduled [1-9]/,
    );
    assert.doesNotMatch(stderrText, /\[MISMATCH:/);
  });

  it("does not join a cooled deferred GPU while its VRAM remains exhausted", async () => {
    const fileDiffs = [1, 2, 3, 4]
      .map(
        (i) =>
          `diff --git a/src/Vram${i}.cs b/src/Vram${i}.cs\n--- a/src/Vram${i}.cs\n+++ b/src/Vram${i}.cs\n@@ -1,1 +1,2 @@\n+// vram ${i}\n+public class Vram${i} { public int V${i} = ${i}; }`,
      )
      .join("\n");

    let primaryChats = 0;
    let secondaryChats = 0;

    const mockFetch = async (url: string | URL | Request) => {
      const u = String(url);
      const isSecondary = u.includes(":11435");
      if (u.includes("/api/ps")) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (u.includes("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen2.5-coder:7b", size: 4_700_000_000 }],
          }),
          { status: 200 },
        );
      }
      if (u.includes("/api/chat")) {
        if (isSecondary) secondaryChats += 1;
        else primaryChats += 1;
        await new Promise((r) => setTimeout(r, 25));
        return new Response(
          JSON.stringify({
            eval_count: 20,
            eval_duration: 200_000_000,
            message: {
              content: JSON.stringify({
                analysis: "ok",
                change_type: "feat",
                risk: "",
                risk_area: "",
                risk_level: "None",
                summary: "ok summary",
                user_impact: "",
              }),
            },
            prompt_eval_count: 50,
          }),
          { status: 200 },
        );
      }
      return new Response("not found", { status: 404 });
    };

    const res = await invokeBatchedDiffSummary({
      deferredGpuPollIntervalMs: 10,
      diffText: fileDiffs,
      env: {
        AI_NO_LISTR: "1",
        AI_SECONDARY_OLLAMA_HOST: "http://127.0.0.1:11435",
        OLLAMA_HOST: "http://127.0.0.1:11434",
      },
      fetchImpl: mockFetch,
      gpuTelemetrySampler: async () => [
        {
          index: 0,
          memoryTotalGb: 15.9,
          memoryUsedGb: 15.6, // only 0.3 GB free -> below any GPU tier
          name: "NVIDIA GeForce RTX 5080",
          ollamaProcessCount: 0,
          powerW: 50,
          temperatureC: 42,
          utilizationPct: 10,
          uuid: "GPU-5080",
        },
        {
          index: 1,
          memoryTotalGb: 24,
          memoryUsedGb: 10,
          name: "NVIDIA GeForce RTX 3090 Ti",
          ollamaProcessCount: 1,
          powerW: 210,
          temperatureC: 60,
          utilizationPct: 80,
          uuid: "GPU-3090TI",
        },
      ],
      logPrefix: "vram-guard-test",
      maxFilesPerBatch: 1,
      maxSinglePassChars: 10,
      modelOverride: "qwen2.5-coder:7b",
      primaryGpuOverride: {
        FreeGb: 9,
        Index: 0,
        IsDiscrete: true,
        Name: "NVIDIA GeForce RTX 5080",
        TotalGb: 15.9,
        UtilizationPct: 85,
        Vendor: "NVIDIA",
      },
      secondaryGpuOverride: {
        FreeGb: 23,
        Index: 1,
        IsDiscrete: true,
        Name: "NVIDIA GeForce RTX 3090 Ti",
        TotalGb: 24,
        UtilizationPct: 5,
        Vendor: "NVIDIA",
      },
    });

    assert.ok(res);
    assert.equal(res.FileEntries.length, 4);
    assert.equal(primaryChats, 0);
    assert.ok(secondaryChats >= 4);
  });

  it("fast-paths mechanical moves/translations, persists JSONL cache, and reuses cache hits", async () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "ai-tier-cache-"));
    try {
      const cachePath = path.join(tmpDir, "file-summary-cache.jsonl");
      const diffText = [
        `diff --git a/src/Old/Mech.cs b/src/New/Mech.cs
rename from src/Old/Mech.cs
rename to src/New/Mech.cs
@@ -1 +1 @@
-namespace Old;
+namespace New;`,
        `diff --git a/src/ValheimRAFT/Assets/Translations/English/mod.json b/src/ValheimRAFT/Assets/Translations/English/mod.json
@@ -1 +1 @@
+  "hello": "Hello"`,
        `diff --git a/src/VehicleCore/RealA.cs b/src/VehicleCore/RealA.cs
@@ -1 +1 @@
-public int Speed() => 1;
+public int Speed() => 2;`,
        `diff --git a/src/VehicleCore/RealB.cs b/src/VehicleCore/RealB.cs
@@ -1 +1 @@
-public int Mass() => 10;
+public int Mass() => 20;`,
      ].join("\n");

      let chatCalls = 0;
      const mockFetch: typeof fetch = async (input) => {
        const url = String(input);
        if (url.endsWith("/api/tags")) {
          return new Response(
            JSON.stringify({
              models: [{ name: "qwen2.5-coder:7b", size: 4_000_000_000 }],
            }),
            { status: 200 },
          );
        }
        if (url.endsWith("/api/ps")) {
          return new Response(JSON.stringify({ models: [] }), { status: 200 });
        }
        if (url.endsWith("/api/chat")) {
          chatCalls += 1;
          return new Response(
            JSON.stringify({
              eval_count: 30,
              eval_duration: 200_000_000,
              message: {
                content: JSON.stringify({
                  files: [
                    {
                      analysis: "speed doubled",
                      change_type: "fix",
                      path: "src/VehicleCore/RealA.cs",
                      risk: "May affect existing ship balance",
                      risk_area: "Speed()",
                      risk_level: "Medium",
                      summary: "Doubles ship speed",
                      user_impact: "Ships move faster",
                    },
                    {
                      analysis: "mass doubled",
                      change_type: "fix",
                      path: "src/VehicleCore/RealB.cs",
                      risk: "",
                      risk_area: "",
                      risk_level: "None",
                      summary: "Doubles ship mass",
                      user_impact: "Heavier ships",
                    },
                  ],
                  intra_batch_connections: [],
                }),
              },
              prompt_eval_count: 80,
            }),
            { status: 200 },
          );
        }
        return new Response("not found", { status: 404 });
      };

      const first = await invokeBatchedDiffSummary({
        diffText,
        env: { AI_NO_LISTR: "1", OLLAMA_HOST: "http://127.0.0.1:11434" },
        fetchImpl: mockFetch,
        fileCachePath: cachePath,
        logPrefix: "cache-test",
        maxSinglePassChars: 10,
        modelOverride: "qwen2.5-coder:7b",
        primaryGpuOverride: {
          FreeGb: 14,
          Index: 0,
          IsDiscrete: true,
          Name: "Test GPU",
          TotalGb: 16,
          Vendor: "NVIDIA",
        },
        secondaryGpuOverride: null,
        useFileCache: true,
      });

      assert.ok(first);
      assert.equal(chatCalls, 1);
      assert.equal(first.FastPathStats?.mechanicalMoves, 1);
      assert.equal(first.FastPathStats?.translations, 1);
      assert.equal(first.FastPathStats?.cacheHits, 0);
      assert.equal(first.ActionableRisks.length, 1);
      assert.equal(fs.existsSync(cachePath), true);

      // Second run should hit cache for both LLM files and make 0 chat calls
      const second = await invokeBatchedDiffSummary({
        diffText,
        env: { AI_NO_LISTR: "1", OLLAMA_HOST: "http://127.0.0.1:11434" },
        fetchImpl: mockFetch,
        fileCachePath: cachePath,
        logPrefix: "cache-test",
        maxSinglePassChars: 10,
        modelOverride: "qwen2.5-coder:7b",
        primaryGpuOverride: {
          FreeGb: 14,
          Index: 0,
          IsDiscrete: true,
          Name: "Test GPU",
          TotalGb: 16,
          Vendor: "NVIDIA",
        },
        secondaryGpuOverride: null,
        useFileCache: true,
      });

      assert.ok(second);
      assert.equal(chatCalls, 1);
      assert.equal(second.FastPathStats?.cacheHits, 2);
      assert.equal(second.ActionableRisks.length, 1);
      assert.equal(second.ActionableRisks[0].Level, "Medium");
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("performs hierarchical module reduce when FormattedSummaries exceeds maxFinalReduceChars", async () => {
    const fileDiffs = Array.from({ length: 5 }, (_, i) => {
      return `diff --git a/src/VehicleCore/Part${i}.cs b/src/VehicleCore/Part${i}.cs
@@ -1 +1 @@
-public int V${i}() => 1;
+public int V${i}() => ${i + 2};`;
    }).join("\n");

    let reduceCalled = false;
    const mockFetch: typeof fetch = async (input, init) => {
      const url = String(input);
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen2.5-coder:7b", size: 4_000_000_000 }],
          }),
          { status: 200 },
        );
      }
      if (url.endsWith("/api/ps")) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (url.endsWith("/api/chat")) {
        const body = JSON.parse(String(init?.body || "{}")) as {
          messages?: Array<{ content?: string }>;
        };
        const sys = body.messages?.[0]?.content || "";
        if (sys.includes("rolling up per-file change summaries")) {
          reduceCalled = true;
          return new Response(
            JSON.stringify({
              message: {
                content: JSON.stringify({
                  area: "Vehicle Core",
                  new_prefabs: [],
                  summary: "Updated 5 part value accessors.",
                  technical: ["Adjusted Part0-Part4 constants"],
                  user_facing: ["Tweaked vehicle part metrics"],
                }),
              },
            }),
            { status: 200 },
          );
        }
        return new Response(
          JSON.stringify({
            eval_count: 40,
            eval_duration: 200_000_000,
            message: {
              content: JSON.stringify({
                files: Array.from({ length: 5 }, (_, i) => ({
                  analysis: "value changed",
                  change_type: "fix",
                  path: `src/VehicleCore/Part${i}.cs`,
                  risk: i === 0 ? "Potential balance shift" : "",
                  risk_area: i === 0 ? "V0()" : "",
                  risk_level: i === 0 ? "High" : "None",
                  summary: `Updates Part${i} value accessor to return a higher integer constant`,
                  user_impact: "",
                })),
                intra_batch_connections: [],
              }),
            },
            prompt_eval_count: 100,
          }),
          { status: 200 },
        );
      }
      return new Response("not found", { status: 404 });
    };

    const res = await invokeBatchedDiffSummary({
      diffText: fileDiffs,
      env: { AI_NO_LISTR: "1", OLLAMA_HOST: "http://127.0.0.1:11434" },
      fetchImpl: mockFetch,
      logPrefix: "reduce-test",
      maxFinalReduceChars: 120,
      maxSinglePassChars: 10,
      modelOverride: "qwen2.5-coder:7b",
      primaryGpuOverride: {
        FreeGb: 14,
        Index: 0,
        IsDiscrete: true,
        Name: "Test GPU",
        TotalGb: 16,
        Vendor: "NVIDIA",
      },
      secondaryGpuOverride: null,
      useFileCache: false,
    });

    assert.ok(res);
    assert.equal(reduceCalled, true);
    assert.ok(res.ReducedSummaries);
    assert.match(res.ReducedSummaries, /High\/Medium Risks/);
    assert.match(res.ReducedSummaries, /Potential balance shift/);
  });

  it("compacts oversized diffStat and summaryBody in analyzeCrossFileConnections", async () => {
    let sentUserPrompt = "";
    const mockFetch: typeof fetch = async (input, init) => {
      const url = String(input);
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen2.5-coder:7b", size: 4_000_000_000 }],
          }),
          { status: 200 },
        );
      }
      if (url.endsWith("/api/ps")) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (url.endsWith("/api/chat")) {
        const body = JSON.parse(String(init?.body || "{}")) as {
          messages?: Array<{ content?: string }>;
        };
        sentUserPrompt = body.messages?.[1]?.content || "";
        return new Response(
          JSON.stringify({
            message: {
              content: JSON.stringify({
                connections: [],
                system_implications: ["Compact input fit context"],
              }),
            },
          }),
          { status: 200 },
        );
      }
      return new Response("not found", { status: 404 });
    };

    const bigStat = [
      ...Array.from({ length: 120 }, (_, i) => ` src/Mod/F${i}.cs | 50 ++`),
      " 120 files changed, 6000 insertions(+)",
    ].join("\n");
    const bigEntries = Array.from({ length: 200 }, (_, i) => ({
      ChangeType: "refactor",
      Line:
        i === 199
          ? `- \`src/Mod/F${i}.cs\` [refactor]: updated | Risk (High) [HotPath]: Critical regression risk`
          : `- \`src/Mod/F${i}.cs\` [refactor]: ${"detail ".repeat(20)}`,
      Path: `src/Mod/F${i}.cs`,
      RiskArea: i === 199 ? "HotPath" : "",
      RiskLevel: i === 199 ? "High" : "None",
      RiskText: i === 199 ? "Critical regression risk" : "",
      Summary: "updated",
      UserImpact: "",
    }));

    const conn = await analyzeCrossFileConnections({
      changesContext: "",
      diffStat: bigStat,
      env: { OLLAMA_HOST: "http://127.0.0.1:11434" },
      fetchImpl: mockFetch,
      fileEntries: bigEntries,
      logPrefix: "conn-compact",
      modelOverride: "qwen2.5-coder:7b",
      primaryGpuOverride: {
        FreeGb: 14,
        Index: 0,
        IsDiscrete: true,
        Name: "Test GPU",
        TotalGb: 16,
        Vendor: "NVIDIA",
      },
    });

    assert.equal(conn.Success, true);
    assert.match(sentUserPrompt, /By module\/directory/);
    assert.match(sentUserPrompt, /Critical regression risk/);
    assert.match(
      sentUserPrompt,
      /additional file summaries omitted to fit context window/,
    );
  });

  it("sends think:false in analyzeCrossFileConnections for thinking-capable models and reports timeout context", async () => {
    resetModelsWithoutThinkSupportCache();
    let sentThink: unknown = "unset";
    const mockFetch: typeof fetch = async (input, init) => {
      const url = String(input);
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen4:35b-a3b" }],
          }),
          { status: 200 },
        );
      }
      if (url.endsWith("/api/chat")) {
        const body = JSON.parse(String(init?.body || "{}")) as {
          think?: boolean;
        };
        sentThink = body.think;
        return new Response(
          JSON.stringify({
            message: {
              content: JSON.stringify({
                connections: [],
                system_implications: [],
              }),
            },
          }),
          { status: 200 },
        );
      }
      return new Response("not found", { status: 404 });
    };

    const conn = await analyzeCrossFileConnections({
      changesContext: "- src/A.cs [fix]: tweak",
      env: { OLLAMA_HOST: "http://127.0.0.1:11434" },
      fetchImpl: mockFetch,
      filePaths: ["src/A.cs", "src/B.cs"],
      logPrefix: "conn-think",
      modelOverride: "qwen4:35b-a3b",
      primaryGpuOverride: {
        FreeGb: 32,
        Index: 0,
        IsDiscrete: true,
        Name: "Test GPU",
        TotalGb: 64,
        Vendor: "Apple",
      },
    });

    assert.equal(conn.Success, true);
    assert.equal(sentThink, false);

    // Timeout produces a clear contextual AbortError message instead of generic "This operation was aborted"
    const hangingFetch: typeof fetch = async (input, init) => {
      const url = String(input);
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen4:35b-a3b" }],
          }),
          { status: 200 },
        );
      }
      return await new Promise<Response>((_resolve, reject) => {
        init?.signal?.addEventListener("abort", () => {
          reject(
            Object.assign(new Error("This operation was aborted"), {
              name: "AbortError",
            }),
          );
        });
      });
    };

    const timedOut = await invokeTieredChat({
      disableThink: true,
      env: { OLLAMA_HOST: "http://127.0.0.1:11434" },
      fetchImpl: hangingFetch,
      logPrefix: "conn-timeout",
      modelOverride: "qwen4:35b-a3b",
      primaryGpuOverride: {
        FreeGb: 32,
        Index: 0,
        IsDiscrete: true,
        Name: "Test GPU",
        TotalGb: 64,
        Vendor: "Apple",
      },
      quietDiscovery: true,
      systemPrompt: "sys",
      timeoutSec: 0.05,
      userPrompt: "usr",
    });

    assert.equal(timedOut.Success, false);
    assert.match(timedOut.Error, /timed out after .*s \(aborted\)/i);
  });

  it("handles thinking-capable models, think:false HTTP 400 retry, and batch timeout short-circuiting", async () => {
    resetModelsWithoutThinkSupportCache();
    assert.equal(isThinkingCapableModel("gemma4:12b"), true);
    assert.equal(
      isThinkingCapableModel(
        "hf.co/bartowski/Nemotron-Labs-Cascade-3-30B-A3B-GGUF:Q4_0",
      ),
      true,
    );
    assert.equal(isThinkingCapableModel("qwen4:35b-a3b"), true);
    assert.equal(isThinkingCapableModel("qwen2.5-coder:7b"), false);

    const seenThinkValues: Array<unknown> = [];
    let chatAttempts = 0;
    const mockFetch: typeof fetch = async (input, init) => {
      const url = String(input);
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "gemma4:12b", size: 8_000_000_000 }],
          }),
          { status: 200 },
        );
      }
      if (url.endsWith("/api/ps")) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (url.endsWith("/api/chat")) {
        chatAttempts += 1;
        const body = JSON.parse(String(init?.body || "{}")) as {
          options?: { num_predict?: number };
          think?: boolean;
        };
        seenThinkValues.push(body.think);
        assert.ok((body.options?.num_predict ?? 0) >= 1536);
        if (chatAttempts === 1) {
          return new Response("model does not support thinking", {
            status: 400,
          });
        }
        return new Response(
          JSON.stringify({
            eval_count: 25,
            eval_duration: 200_000_000,
            message: {
              content:
                'Here is the JSON:\n{"files":[{"analysis":"ok","change_type":"fix","path":"src/A.cs","risk":"","risk_area":"","risk_level":"None","summary":"Fixed A","user_impact":""},{"analysis":"ok","change_type":"fix","path":"src/B.cs","risk":"","risk_area":"","risk_level":"None","summary":"Fixed B","user_impact":""}],"intra_batch_connections":[]}',
            },
            prompt_eval_count: 60,
          }),
          { status: 200 },
        );
      }
      return new Response("not found", { status: 404 });
    };

    const res = await invokeBatchedDiffSummary({
      diffText: [
        "diff --git a/src/A.cs b/src/A.cs\n@@ -1 +1 @@\n-a\n+b",
        "diff --git a/src/B.cs b/src/B.cs\n@@ -1 +1 @@\n-c\n+d",
      ].join("\n"),
      env: { AI_NO_LISTR: "1", OLLAMA_HOST: "http://127.0.0.1:11434" },
      fetchImpl: mockFetch,
      logPrefix: "think-test",
      maxSinglePassChars: 10,
      modelOverride: "gemma4:12b",
      primaryGpuOverride: {
        FreeGb: 15,
        Index: 0,
        IsDiscrete: true,
        Name: "RTX 5080",
        TotalGb: 16,
        Vendor: "NVIDIA",
      },
      secondaryGpuOverride: null,
      useFileCache: false,
    });
    assert.ok(res);
    assert.equal(chatAttempts, 2);
    assert.deepEqual(seenThinkValues, [false, undefined]);
    assert.match(res.FormattedSummaries, /Fixed A/);

    // Batch HTTP 500 must NOT fan out into N sequential single-file fallback calls
    let timeoutChatCalls = 0;
    const failFetch: typeof fetch = async (input) => {
      const url = String(input);
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen2.5-coder:7b", size: 4_000_000_000 }],
          }),
          { status: 200 },
        );
      }
      if (url.endsWith("/api/ps")) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (url.endsWith("/api/chat")) {
        timeoutChatCalls += 1;
        throw Object.assign(new Error("The operation was aborted"), {
          name: "AbortError",
        });
      }
      return new Response("not found", { status: 404 });
    };

    const failRes = await invokeBatchedDiffSummary({
      diffText: [
        "diff --git a/src/A.cs b/src/A.cs\n@@ -1 +1 @@\n-a\n+b",
        "diff --git a/src/B.cs b/src/B.cs\n@@ -1 +1 @@\n-c\n+d",
        "diff --git a/src/C.cs b/src/C.cs\n@@ -1 +1 @@\n-e\n+f",
      ].join("\n"),
      env: { AI_NO_LISTR: "1", OLLAMA_HOST: "http://127.0.0.1:11434" },
      fetchImpl: failFetch,
      logPrefix: "batch-no-fallback",
      maxSinglePassChars: 10,
      modelOverride: "qwen2.5-coder:7b",
      primaryGpuOverride: {
        FreeGb: 15,
        Index: 0,
        IsDiscrete: true,
        Name: "RTX 5080",
        TotalGb: 16,
        Vendor: "NVIDIA",
      },
      secondaryGpuOverride: null,
      useFileCache: false,
    });
    assert.ok(failRes);
    assert.equal(timeoutChatCalls, 1);
  });

  it("falls back to another installed model on same GPU after 3 consecutive JSON failures", async () => {
    resetModelsWithoutThinkSupportCache();
    assert.equal(
      selectFallbackModelForHost(
        [
          { name: "broken-model:30b", size: 17_000_000_000 },
          { name: "gemma4:12b", size: 8_000_000_000 },
        ],
        new Set(["broken-model:30b"]),
        22,
        "Analysis",
      ),
      "gemma4:12b",
    );

    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "ai-fallback-log-"));
    try {
      const logPath = path.join(tmpDir, "ai-runs.log");
      const usedModelsOnSecondary: string[] = [];
      const mockFetch: typeof fetch = async (input, init) => {
        const url = String(input);
        if (url.endsWith("/api/tags")) {
          if (url.includes("11435")) {
            return new Response(
              JSON.stringify({
                models: [
                  {
                    name: "hf.co/bartowski/Nemotron-Labs-Cascade-3-30B-A3B-GGUF:Q4_0",
                    size: 17_000_000_000,
                  },
                  { name: "qwen2.5-coder:7b", size: 4_400_000_000 },
                ],
              }),
              { status: 200 },
            );
          }
          return new Response(
            JSON.stringify({
              models: [{ name: "qwen2.5-coder:7b", size: 4_400_000_000 }],
            }),
            { status: 200 },
          );
        }
        if (url.endsWith("/api/ps")) {
          return new Response(JSON.stringify({ models: [] }), { status: 200 });
        }
        if (url.endsWith("/api/chat")) {
          const body = JSON.parse(String(init?.body || "{}")) as {
            messages?: Array<{ content?: string }>;
            model?: string;
          };
          const userMsg = body.messages?.[1]?.content || "";
          const fileMatch = userMsg.match(/File:\s*(\S+)/);
          const fPath = fileMatch?.[1] || "src/M0.cs";
          if (url.includes("11435")) {
            usedModelsOnSecondary.push(String(body.model || ""));
            if (String(body.model || "").includes("Nemotron")) {
              return new Response(
                JSON.stringify({
                  message: { content: "{truncated" },
                }),
                { status: 200 },
              );
            }
          }
          await new Promise((r) => setTimeout(r, 10));
          return new Response(
            JSON.stringify({
              eval_count: 20,
              eval_duration: 200_000_000,
              message: {
                content: JSON.stringify({
                  analysis: "ok",
                  change_type: "fix",
                  risk: "",
                  risk_area: "",
                  risk_level: "None",
                  summary: `ok ${fPath}`,
                  user_impact: "",
                }),
              },
              prompt_eval_count: 50,
            }),
            { status: 200 },
          );
        }
        return new Response("not found", { status: 404 });
      };

      const fileDiffs = Array.from(
        { length: 8 },
        (_, i) =>
          `diff --git a/src/M${i}.cs b/src/M${i}.cs\n@@ -1 +1 @@\n-old${i}\n+new${i}`,
      ).join("\n");

      const res = await invokeBatchedDiffSummary({
        diffText: fileDiffs,
        env: {
          AI_FORCE_ALL_GPUS: "1",
          AI_NO_LISTR: "1",
          AI_RUN_LOG_PATH: logPath,
          AI_SECONDARY_OLLAMA_HOST: "http://127.0.0.1:11435",
          OLLAMA_HOST: "http://127.0.0.1:11434",
        },
        fetchImpl: mockFetch,
        logPrefix: "fallback-test",
        maxFilesPerBatch: 1,
        maxSinglePassChars: 10,
        primaryGpuOverride: {
          FreeGb: 14,
          Index: 0,
          IsDiscrete: true,
          Name: "RTX 5080",
          TotalGb: 16,
          Vendor: "NVIDIA",
        },
        secondaryGpuOverride: {
          FreeGb: 23,
          Index: 1,
          IsDiscrete: true,
          Name: "RTX 3090 Ti",
          TotalGb: 24,
          Vendor: "NVIDIA",
        },
        useFileCache: false,
      });

      assert.ok(res);
      assert.equal(res.FileEntries.length, 8);
      assert.ok(usedModelsOnSecondary.some((m) => m.includes("Nemotron")));
      assert.ok(usedModelsOnSecondary.includes("qwen2.5-coder:7b"));
      const logContent = fs.readFileSync(logPath, "utf8");
      assert.match(logContent, /map-reduce:worker-model-fallback/);
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("assigns queue directions by model quality and guards weak Analysis workers", () => {
    const specs = [
      {
        model: "qwen2.5-coder:7b",
        pullFromBack: false,
        queueLabel: "primary",
        sharesPrimaryQueue: true,
      },
      {
        model: "qwen4:35b-a3b",
        pullFromBack: true,
        queueLabel: "peer",
        sharesPrimaryQueue: true,
      },
    ];
    assignQueueDirectionsByModelQuality(specs);
    assert.equal(specs[0].pullFromBack, true);
    assert.equal(specs[1].pullFromBack, false);

    assert.equal(
      isWeakAnalysisWorker({
        env: {},
        maxPeerParamsB: 35,
        profile: "Analysis",
        workerParamsB: 7,
      }),
      true,
    );
    assert.equal(
      isWeakAnalysisWorker({
        env: { AI_ALLOW_WEAK_ANALYSIS_PROD: "1" },
        maxPeerParamsB: 35,
        profile: "Analysis",
        workerParamsB: 7,
      }),
      false,
    );
    assert.equal(
      isWeakAnalysisWorker({
        env: {},
        maxPeerParamsB: 35,
        profile: "Commit",
        workerParamsB: 7,
      }),
      false,
    );
  });

  it("excludes fast-path entries from reduce, packs small modules together, sends think:false, and skips per-chunk /api/tags", async () => {
    resetModelsWithoutThinkSupportCache();
    const diffText = [
      // Mechanical move (fast-pathed, must NOT appear in reduce prompt)
      `diff --git a/src/Old/MovedOnly.cs b/src/New/MovedOnly.cs
rename from src/Old/MovedOnly.cs
rename to src/New/MovedOnly.cs
@@ -1 +1 @@
-namespace Old;
+namespace New;`,
      // Translation (fast-pathed, must NOT appear in reduce prompt)
      `diff --git a/src/ValheimRAFT/Assets/Translations/English/mod.json b/src/ValheimRAFT/Assets/Translations/English/mod.json
@@ -1 +1 @@
+  "fastpath_key": "FastPath"`,
      // 4 distinct small production modules (must be packed together in reduce)
      ...Array.from(
        { length: 4 },
        (_, i) =>
          `diff --git a/src/SmallMod${i}/Svc.cs b/src/SmallMod${i}/Svc.cs\n@@ -1 +1 @@\n-public int V${i}() => 1;\n+public int V${i}() => 2;`,
      ),
    ].join("\n");

    let tagsCalls = 0;
    const reducePrompts: string[] = [];
    const reduceThinkValues: Array<unknown> = [];
    const mockFetch: typeof fetch = async (input, init) => {
      const url = String(input);
      if (url.endsWith("/api/tags")) {
        tagsCalls += 1;
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen4:35b-a3b", size: 22_000_000_000 }],
          }),
          { status: 200 },
        );
      }
      if (url.endsWith("/api/ps")) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (url.endsWith("/api/chat")) {
        const body = JSON.parse(String(init?.body || "{}")) as {
          messages?: Array<{ content?: string }>;
          think?: boolean;
        };
        const sys = body.messages?.[0]?.content || "";
        const user = body.messages?.[1]?.content || "";
        if (sys.includes("rolling up per-file change summaries")) {
          reducePrompts.push(user);
          reduceThinkValues.push(body.think);
          return new Response(
            JSON.stringify({
              message: {
                content: JSON.stringify({
                  modules: [
                    {
                      area: "Small Mods",
                      module_key: "src/SmallMod0",
                      new_prefabs: [],
                      summary: "Updated small modules.",
                      technical: [],
                      user_facing: [],
                    },
                  ],
                }),
              },
            }),
            { status: 200 },
          );
        }
        return new Response(
          JSON.stringify({
            eval_count: 40,
            eval_duration: 200_000_000,
            message: {
              content: JSON.stringify({
                files: Array.from({ length: 4 }, (_, i) => ({
                  analysis: "value changed",
                  change_type: "fix",
                  path: `src/SmallMod${i}/Svc.cs`,
                  risk: "",
                  risk_area: "",
                  risk_level: "None",
                  summary: `Updated SmallMod${i} service method value to 2 with extra descriptive text`,
                  user_impact: "",
                })),
                intra_batch_connections: [],
              }),
            },
            prompt_eval_count: 100,
          }),
          { status: 200 },
        );
      }
      return new Response("not found", { status: 404 });
    };

    const res = await invokeBatchedDiffSummary({
      diffText,
      env: { AI_NO_LISTR: "1", OLLAMA_HOST: "http://127.0.0.1:11434" },
      fetchImpl: mockFetch,
      logPrefix: "chunk-reduce-test",
      maxFinalReduceChars: 120,
      maxSinglePassChars: 10,
      modelOverride: "qwen4:35b-a3b",
      primaryGpuOverride: {
        FreeGb: 48,
        Index: 0,
        IsDiscrete: true,
        Name: "Mac Studio",
        TotalGb: 64,
        Vendor: "NVIDIA",
      },
      secondaryGpuOverride: null,
      useFileCache: false,
    });

    assert.ok(res);
    assert.ok(res.ReducedSummaries);
    // All 4 small modules packed into 1 single reduce chunk (not 4!)
    assert.equal(reducePrompts.length, 1);
    assert.deepEqual(reduceThinkValues, [false]);
    assert.doesNotMatch(reducePrompts[0], /MovedOnly\.cs/);
    assert.doesNotMatch(reducePrompts[0], /fastpath_key/);
    assert.match(reducePrompts[0], /SmallMod0/);
    assert.match(reducePrompts[0], /SmallMod3/);
    // /api/tags only called during initial host resolution/model check, NOT re-called for reduce
    assert.ok(tagsCalls <= 2);
  });

  it("scales num_ctx adaptively for high-VRAM Flagship hosts without overflowing smaller GPUs", () => {
    // Explicit override always wins
    assert.equal(
      resolveAdaptiveNumCtx({
        baseNumCtx: 16384,
        freeVramGb: 48,
        modelName: "qwen4:35b-a3b",
        numCtxOverride: 8192,
        promptChars: 200_000,
        tierName: "Flagship",
        useCpuOffload: false,
      }),
      8192,
    );

    // Small prompt stays at baseNumCtx
    assert.equal(
      resolveAdaptiveNumCtx({
        baseNumCtx: 16384,
        freeVramGb: 48,
        modelName: "qwen4:35b-a3b",
        numCtxOverride: 0,
        promptChars: 12_000,
        tierName: "Flagship",
        useCpuOffload: false,
      }),
      16384,
    );

    // CPU offload stays at baseNumCtx
    assert.equal(
      resolveAdaptiveNumCtx({
        baseNumCtx: 16384,
        freeVramGb: 48,
        modelName: "qwen4:35b-a3b",
        numCtxOverride: 0,
        promptChars: 150_000,
        tierName: "Fallback",
        useCpuOffload: true,
      }),
      16384,
    );

    // 64GB unified / Flagship (48GB free) scales to 32768 for medium-large prompt and 65536 for huge prompt
    assert.equal(
      resolveAdaptiveNumCtx({
        baseNumCtx: 16384,
        freeVramGb: 48,
        modelName: "qwen4:35b-a3b",
        numCtxOverride: 0,
        promptChars: 90_000,
        tierName: "Flagship",
        useCpuOffload: false,
      }),
      32768,
    );
    assert.equal(
      resolveAdaptiveNumCtx({
        baseNumCtx: 16384,
        freeVramGb: 48,
        modelName: "qwen4:35b-a3b",
        numCtxOverride: 0,
        promptChars: 160_000,
        tierName: "Flagship",
        useCpuOffload: false,
      }),
      65536,
    );

    // 24GB GPU scales up to 32768 when KV fits
    assert.equal(
      resolveAdaptiveNumCtx({
        baseNumCtx: 16384,
        freeVramGb: 23.5,
        modelName: "hf.co/bartowski/Nemotron-Labs-Cascade-3-30B-A3B-GGUF:Q4_0",
        numCtxOverride: 0,
        promptChars: 90_000,
        tierName: "High24",
        useCpuOffload: false,
      }),
      32768,
    );

    // 16GB GPU stays at 16384
    assert.equal(
      resolveAdaptiveNumCtx({
        baseNumCtx: 16384,
        freeVramGb: 15,
        modelName: "gemma4:12b",
        numCtxOverride: 0,
        promptChars: 90_000,
        tierName: "High",
        useCpuOffload: false,
      }),
      16384,
    );
  });
});
