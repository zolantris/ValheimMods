import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, it } from "vitest";
import {
  computeDeferredGpuReadyThreshold,
  evaluateDeferredGpuReadiness,
  evaluateGpuUtilizationDelegation,
  evaluateSecondaryGpuRouting,
  formatGpuComboTable,
  formatGpuStatsTable,
  getGpuBenchmarkSummary,
  listAllGpuBenchmarkSummaries,
  listGpuComboSummaries,
  loadGpuRoutingConfig,
  recordGpuComboRun,
  recordGpuRunStat,
  resolveGpuStatsDbPath,
  summarizeFileTypes,
} from "../ai-gpu-stats.ts";

describe("SQLite GPU benchmark stats and smart routing", () => {
  it("disables default DB path under VITEST and honors explicit AI_GPU_STATS_DB", () => {
    assert.equal(resolveGpuStatsDbPath({}), "");
    assert.equal(resolveGpuStatsDbPath({ AI_GPU_STATS_DB: "off" }), "");
    assert.match(
      resolveGpuStatsDbPath({ AI_GPU_STATS_DB: "custom.sqlite" }),
      /custom\.sqlite$/,
    );
  });

  it("loads routing config from JSON and applies env overrides including AI_FORCE_ALL_GPUS", () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "gpu-cfg-"));
    try {
      const cfgPath = path.join(tmpDir, "routing.json");
      fs.writeFileSync(
        cfgPath,
        JSON.stringify({
          maxCancelRate: 0.5,
          minBatchesForSecondary: 3,
          minBenchmarksPerGpu: 4,
          minSpeedRatio: 0.3,
          mode: "smart",
        }),
        "utf8",
      );

      const loaded = loadGpuRoutingConfig({ configPath: cfgPath, env: {} });
      assert.equal(loaded.mode, "smart");
      assert.equal(loaded.minBenchmarksPerGpu, 4);
      assert.equal(loaded.minSpeedRatio, 0.3);
      assert.equal(loaded.maxCancelRate, 0.5);
      assert.equal(loaded.minBatchesForSecondary, 3);

      const forced = loadGpuRoutingConfig({
        configPath: cfgPath,
        env: { AI_FORCE_ALL_GPUS: "1" },
      });
      assert.equal(forced.mode, "force-all");

      const primaryOnly = loadGpuRoutingConfig({
        configPath: cfgPath,
        env: { AI_GPU_ROUTING_MODE: "primary-only" },
      });
      assert.equal(primaryOnly.mode, "primary-only");
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("records per-GPU stats in SQLite, collects benchmarks, and skips secondary when primary outraces it", () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "gpu-stats-db-"));
    try {
      const dbPath = path.join(tmpDir, "stats.sqlite");

      // Before enough benchmarks are collected, smart mode runs both GPUs
      for (let i = 0; i < 3; i++) {
        recordGpuRunStat(
          {
            diffChars: 12000,
            diffLines: 300,
            elapsedMs: 8000, // 1500 chars/s
            evalTokens: 400,
            filesCount: 3,
            gpuName: "NVIDIA GeForce RTX 5080",
            gpuVendor: "NVIDIA",
            host: "http://127.0.0.1:11434",
            model: "qwen2.5-coder:14b",
            outcome: "completed",
            promptTokens: 2000,
            taskKind: "batch",
            tokPerSec: 74,
          },
          { dbPath },
        );
      }

      const collecting = evaluateSecondaryGpuRouting({
        config: {
          maxCancelRate: 0.6,
          minBatchesForSecondary: 2,
          minBenchmarksPerGpu: 5,
          minQueueTokensForSecondary: 0,
          minSpeedRatio: 0.25,
          mode: "smart",
          recentWindowSize: 40,
        },
        dbPath,
        primaryGpuName: "NVIDIA GeForce RTX 5080",
        secondaryGpuName: "AMD Radeon VII",
        totalBatches: 5,
        totalChars: 60000,
      });
      assert.equal(collecting.useSecondary, true);
      assert.match(collecting.reason, /collecting benchmarks/);

      // minQueueTokensForSecondary floor skips small/medium commits even before benchmarks finish
      const belowTokenFloor = evaluateSecondaryGpuRouting({
        config: {
          maxCancelRate: 0.6,
          minBatchesForSecondary: 2,
          minBenchmarksPerGpu: 5,
          minQueueTokensForSecondary: 25000,
          minSpeedRatio: 0.25,
          mode: "smart",
          recentWindowSize: 40,
        },
        dbPath,
        primaryGpuName: "NVIDIA GeForce RTX 5080",
        secondaryGpuName: "AMD Radeon VII",
        totalBatches: 4,
        totalChars: 42000, // ~12k tokens < 25k floor
      });
      assert.equal(belowTokenFloor.useSecondary, false);
      assert.match(belowTokenFloor.reason, /minQueueTokensForSecondary=25000/);

      // Add remaining benchmarks: RTX 5080 fast (1500 chars/s), Radeon VII very slow (150 chars/s = 10% ratio)
      for (let i = 0; i < 3; i++) {
        recordGpuRunStat(
          {
            diffChars: 12000,
            diffLines: 300,
            elapsedMs: 8000,
            evalTokens: 400,
            filesCount: 3,
            gpuName: "NVIDIA GeForce RTX 5080",
            gpuVendor: "NVIDIA",
            host: "http://127.0.0.1:11434",
            model: "qwen2.5-coder:14b",
            outcome: "completed",
            promptTokens: 2000,
            taskKind: "batch",
            tokPerSec: 74,
          },
          { dbPath },
        );
      }
      for (let i = 0; i < 5; i++) {
        recordGpuRunStat(
          {
            diffChars: 10500,
            diffLines: 250,
            elapsedMs: 70000, // 150 chars/s
            evalTokens: 300,
            filesCount: 2,
            gpuName: "AMD Radeon VII",
            gpuVendor: "AMD",
            host: "http://127.0.0.1:11435",
            model: "qwen2.5-coder:7b",
            outcome: "completed",
            promptTokens: 1800,
            taskKind: "batch",
            tokPerSec: 15,
          },
          { dbPath },
        );
      }

      const primarySummary = getGpuBenchmarkSummary({
        dbPath,
        gpuName: "NVIDIA GeForce RTX 5080",
      });
      assert.ok(primarySummary);
      assert.equal(primarySummary.completedRuns, 6);
      assert.equal(primarySummary.avgTokPerSec, 74);

      const smartSkip = evaluateSecondaryGpuRouting({
        config: {
          maxCancelRate: 0.6,
          minBatchesForSecondary: 2,
          minBenchmarksPerGpu: 5,
          minQueueTokensForSecondary: 0,
          minSpeedRatio: 0.25,
          mode: "smart",
          recentWindowSize: 40,
        },
        dbPath,
        filesCount: 8,
        primaryGpuName: "NVIDIA GeForce RTX 5080",
        secondaryGpuName: "AMD Radeon VII",
        totalBatches: 5,
        totalChars: 60000,
        totalLines: 1200,
      });
      assert.equal(smartSkip.useSecondary, false);

      // Even when small/medium commits skip Radeon VII, a massive xlarge PR/squash (20 batches, 260k chars)
      // still uses Radeon VII because primary est. all batches (~173s) > secondary est. 1 batch (~87s).
      const largePrDecision = evaluateSecondaryGpuRouting({
        config: {
          maxCancelRate: 0.6,
          minBatchesForSecondary: 2,
          minBenchmarksPerGpu: 5,
          minQueueTokensForSecondary: 25000,
          minSpeedRatio: 0.25,
          mode: "smart",
          recentWindowSize: 40,
        },
        dbPath,
        filesCount: 55,
        primaryGpuName: "NVIDIA GeForce RTX 5080",
        secondaryGpuName: "AMD Radeon VII",
        totalBatches: 20,
        totalChars: 260000,
        totalLines: 7500,
      });
      assert.equal(largePrDecision.useSecondary, true);
      assert.match(largePrDecision.reason, /\[xlarge\]/);

      // force-all overrides smart skip
      const forced = evaluateSecondaryGpuRouting({
        config: {
          maxCancelRate: 0.6,
          minBatchesForSecondary: 2,
          minBenchmarksPerGpu: 5,
          minQueueTokensForSecondary: 25000,
          minSpeedRatio: 0.25,
          mode: "force-all",
          recentWindowSize: 40,
        },
        dbPath,
        primaryGpuName: "NVIDIA GeForce RTX 5080",
        secondaryGpuName: "AMD Radeon VII",
        totalBatches: 5,
        totalChars: 60000,
      });
      assert.equal(forced.useSecondary, true);

      const all = listAllGpuBenchmarkSummaries({ dbPath });
      assert.equal(all.length, 2);
      const table = formatGpuStatsTable(all);
      assert.match(table, /NVIDIA GeForce RTX 5080/);
      assert.match(table, /AMD Radeon VII/);

      assert.equal(
        summarizeFileTypes(["src/A.cs", "src/B.cs", "scripts/c.ts"]),
        ".cs:2,.ts:1",
      );
      recordGpuComboRun(
        {
          batchesCount: 5,
          comboLabel: "NVIDIA GeForce RTX 5080 + AMD Radeon VII",
          diffChars: 65000,
          diffLines: 1400,
          elapsedMs: 42000,
          fileCategories: "Prod:4,Tests:2",
          filesCount: 6,
          fileTypes: ".cs:5,.ts:1",
          logPrefix: "ai-commit",
          primaryBatches: 4,
          secondaryBatches: 1,
          secondaryCancelled: 0,
        },
        { dbPath },
      );
      const combos = listGpuComboSummaries({ dbPath });
      assert.equal(combos.length, 1);
      assert.match(
        formatGpuComboTable(combos),
        /NVIDIA GeForce RTX 5080 \+ AMD Radeon VII/,
      );
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("uses tok/s on matching scope so truncated large diffs on primary never falsely skip a fast secondary GPU (e.g. RTX 3090 Ti)", () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "gpu-stats-3090-"));
    try {
      const dbPath = path.join(tmpDir, "stats.sqlite");

      // Reproduce the real-world bug: primary RTX 5080 has large-tier rows with
      // inflated raw diffChars (~110k chars truncated down to ~6k tokens in 8s -> 13k chars/s),
      // while secondary RTX 3090 Ti has normal small/medium batches (~17.6 tok/s, ~874 chars/s).
      for (let i = 0; i < 6; i++) {
        recordGpuRunStat(
          {
            diffChars: 110000,
            diffLines: 2600,
            elapsedMs: 8500,
            evalTokens: 420,
            filesCount: 2,
            gpuName: "NVIDIA GeForce RTX 5080",
            gpuVendor: "NVIDIA",
            host: "http://127.0.0.1:11434",
            model: "qwen2.5-coder:14b",
            outcome: "completed",
            promptTokens: 6500,
            taskKind: "batch",
            tokPerSec: 60,
          },
          { dbPath },
        );
      }
      for (let i = 0; i < 6; i++) {
        recordGpuRunStat(
          {
            diffChars: 35000,
            diffLines: 900,
            elapsedMs: 40000,
            evalTokens: 500,
            filesCount: 5,
            gpuName: "NVIDIA GeForce RTX 3090 Ti",
            gpuVendor: "NVIDIA",
            host: "http://127.0.0.1:11435",
            model: "qwen2.5-coder:14b",
            outcome: "completed",
            promptTokens: 5000,
            taskKind: "batch",
            tokPerSec: 17.6,
          },
          { dbPath },
        );
      }

      // 4-batch commit (large tier by totalChars/files): 3090 Ti (17.6 tok/s vs 60 tok/s -> 3.41x)
      // finishes 1 batch before 5080 finishes all 4 batches, so it MUST be used.
      const decision = evaluateSecondaryGpuRouting({
        config: {
          busyUtilizationPct: 80,
          idleUtilizationPct: 25,
          maxCancelRate: 0.6,
          minBatchesForSecondary: 2,
          minBenchmarksPerGpu: 5,
          minQueueTokensForSecondary: 1000,
          minSpeedRatio: 0.25,
          mode: "smart",
          recentWindowSize: 40,
        },
        dbPath,
        filesCount: 19,
        primaryConcurrency: 1,
        primaryGpuName: "NVIDIA GeForce RTX 5080",
        secondaryGpuName: "NVIDIA GeForce RTX 3090 Ti",
        totalBatches: 4,
        totalChars: 80000,
        totalLines: 1900,
      });

      assert.equal(decision.useSecondary, true);
      assert.match(decision.reason, /speeds up this workload/);
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("delegates to idle secondary when primary is >= 80% busy and skips busy secondary when primary is idle", () => {
    const offloadToSec = evaluateGpuUtilizationDelegation({
      config: { busyUtilizationPct: 80, idleUtilizationPct: 25 },
      primaryUtilPct: 85,
      secondaryUtilPct: 10,
    });
    assert.equal(offloadToSec.delegateToSecondary, true);
    assert.equal(offloadToSec.skipBusySecondary, false);
    assert.match(offloadToSec.reason, /primary GPU busy/);

    const skipBusySec = evaluateGpuUtilizationDelegation({
      config: { busyUtilizationPct: 80, idleUtilizationPct: 25 },
      primaryUtilPct: 5,
      secondaryUtilPct: 92,
    });
    assert.equal(skipBusySec.delegateToSecondary, false);
    assert.equal(skipBusySec.skipBusySecondary, true);
    assert.match(skipBusySec.reason, /secondary GPU busy/);

    // Both moderately active or both idle -> keep normal routing
    const bothIdle = evaluateGpuUtilizationDelegation({
      config: { busyUtilizationPct: 80, idleUtilizationPct: 25 },
      primaryUtilPct: 12,
      secondaryUtilPct: 4,
    });
    assert.equal(bothIdle.delegateToSecondary, false);
    assert.equal(bothIdle.skipBusySecondary, false);

    // Both busy -> do not swap
    const bothBusy = evaluateGpuUtilizationDelegation({
      config: { busyUtilizationPct: 80, idleUtilizationPct: 25 },
      primaryUtilPct: 90,
      secondaryUtilPct: 85,
    });
    assert.equal(bothBusy.delegateToSecondary, false);
    assert.equal(bothBusy.skipBusySecondary, false);
  });

  it("computes deferred GPU ready threshold with hysteresis and bounds", () => {
    assert.equal(
      computeDeferredGpuReadyThreshold({
        busyUtilizationPct: 80,
        idleUtilizationPct: 25,
      }),
      50,
    );
    assert.equal(
      computeDeferredGpuReadyThreshold({
        busyUtilizationPct: 60,
        idleUtilizationPct: 20,
      }),
      40,
    );
    assert.equal(
      computeDeferredGpuReadyThreshold({
        busyUtilizationPct: 80,
        idleUtilizationPct: 60,
      }),
      60,
    );
  });

  it("requires consecutive cooled polls for deferred GPU readiness and resets on spikes or invalid values", () => {
    const cfg = { busyUtilizationPct: 80, idleUtilizationPct: 25 };

    // Busy -> 0/2
    const busy1 = evaluateDeferredGpuReadiness({
      config: cfg,
      previousConsecutiveReadyPolls: 0,
      utilizationPct: 85,
    });
    assert.equal(busy1.ready, false);
    assert.equal(busy1.readyThresholdPct, 50);
    assert.equal(busy1.consecutiveReadyPolls, 0);
    assert.match(busy1.reason, /still busy/);

    // First cooled poll -> 1/2 (not ready yet)
    const cool1 = evaluateDeferredGpuReadiness({
      config: cfg,
      previousConsecutiveReadyPolls: busy1.consecutiveReadyPolls,
      utilizationPct: 40,
    });
    assert.equal(cool1.ready, false);
    assert.equal(cool1.consecutiveReadyPolls, 1);
    assert.match(cool1.reason, /1\/2/);

    // Busy spike resets streak -> 0/2
    const spike = evaluateDeferredGpuReadiness({
      config: cfg,
      previousConsecutiveReadyPolls: cool1.consecutiveReadyPolls,
      utilizationPct: 82,
    });
    assert.equal(spike.ready, false);
    assert.equal(spike.consecutiveReadyPolls, 0);

    // Two consecutive cooled polls -> ready
    const coolAgain1 = evaluateDeferredGpuReadiness({
      config: cfg,
      previousConsecutiveReadyPolls: spike.consecutiveReadyPolls,
      utilizationPct: 20,
    });
    assert.equal(coolAgain1.ready, false);
    assert.equal(coolAgain1.consecutiveReadyPolls, 1);

    const coolAgain2 = evaluateDeferredGpuReadiness({
      config: cfg,
      previousConsecutiveReadyPolls: coolAgain1.consecutiveReadyPolls,
      utilizationPct: 18,
    });
    assert.equal(coolAgain2.ready, true);
    assert.equal(coolAgain2.consecutiveReadyPolls, 2);
    assert.match(coolAgain2.reason, /cooled/);

    // Undefined / NaN reset safely
    const undefRes = evaluateDeferredGpuReadiness({
      config: cfg,
      previousConsecutiveReadyPolls: 1,
      utilizationPct: undefined,
    });
    assert.equal(undefRes.ready, false);
    assert.equal(undefRes.consecutiveReadyPolls, 0);

    const nanRes = evaluateDeferredGpuReadiness({
      config: cfg,
      previousConsecutiveReadyPolls: 1,
      utilizationPct: Number.NaN,
    });
    assert.equal(nanRes.ready, false);
    assert.equal(nanRes.consecutiveReadyPolls, 0);
  });
});
