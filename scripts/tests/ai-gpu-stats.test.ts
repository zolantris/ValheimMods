import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, it } from "vitest";
import {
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
});
