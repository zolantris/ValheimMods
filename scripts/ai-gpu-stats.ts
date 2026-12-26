#!/usr/bin/env node
/**
 * Fast SQLite-backed GPU benchmark stats database (using Node.js built-in node:sqlite)
 * and smart multi-GPU routing evaluator.
 *
 * Tracks per-GPU/model throughput (tok/s, chars/s, lines/s, elapsed_ms) and speculative
 * race outcomes so the AI commit/PR scripts can decide whether waking a slower secondary
 * GPU (e.g. AMD Radeon VII eGPU) actually saves wall-clock time vs letting the primary
 * GPU (e.g. RTX 5080) handle the workload alone.
 */

import fs from "node:fs";
import path from "node:path";
import { DatabaseSync } from "node:sqlite";
import { fileURLToPath } from "node:url";

export type GpuRoutingMode = "smart" | "force-all" | "primary-only";
export type WorkloadSizeTier = "small" | "medium" | "large" | "xlarge";
export type GpuRunOutcome =
  "completed" | "won-takeover" | "won-original" | "cancelled" | "error";

export function classifyWorkloadSizeTier(options: {
  totalChars: number;
  totalLines?: number;
  filesCount?: number;
  totalBatches?: number;
}): WorkloadSizeTier {
  const chars = options.totalChars || 0;
  const lines = options.totalLines || 0;
  const files = options.filesCount || 0;
  const batches = options.totalBatches || 0;
  if (chars >= 200_000 || lines >= 6000 || files >= 40 || batches >= 14) {
    return "xlarge";
  }
  if (chars >= 80_000 || lines >= 2500 || files >= 18 || batches >= 7) {
    return "large";
  }
  if (chars >= 30_000 || lines >= 900 || files >= 7 || batches >= 3) {
    return "medium";
  }
  return "small";
}

export interface GpuSlotConfig {
  largeModelMinParamsB: number;
  singleSlotMaxVramGb: number;
  singleSlotNumCtx: number;
  singleSlotBatchChars: number;
  multiSlotNumCtx: number;
  multiSlotBatchChars: number;
}

export interface GpuRoutingConfig {
  mode: GpuRoutingMode;
  minBenchmarksPerGpu: number;
  minSpeedRatio: number;
  maxCancelRate: number;
  minBatchesForSecondary: number;
  minQueueTokensForSecondary: number;
  recentWindowSize: number;
  busyUtilizationPct: number;
  idleUtilizationPct: number;
  slots?: Partial<GpuSlotConfig>;
}

export interface GpuRunStatInput {
  ts?: number;
  gpuName: string;
  gpuVendor: string;
  host: string;
  model: string;
  taskKind: "batch" | "chat";
  sizeTier?: WorkloadSizeTier;
  filesCount: number;
  diffLines: number;
  diffChars: number;
  fileTypes?: string;
  fileCategories?: string;
  promptTokens: number;
  evalTokens: number;
  elapsedMs: number;
  tokPerSec: number;
  outcome: GpuRunOutcome;
}

export interface GpuComboRunInput {
  ts?: number;
  logPrefix: string;
  comboLabel: string;
  sizeTier?: WorkloadSizeTier;
  filesCount: number;
  batchesCount: number;
  diffLines: number;
  diffChars: number;
  fileTypes?: string;
  fileCategories?: string;
  elapsedMs: number;
  primaryBatches: number;
  secondaryBatches: number;
  secondaryCancelled: number;
}

export interface GpuComboSummary {
  comboLabel: string;
  sizeTier: string;
  runs: number;
  avgFiles: number;
  avgLines: number;
  avgChars: number;
  avgElapsedMs: number;
  avgPrimaryBatches: number;
  avgSecondaryBatches: number;
  fileTypes: string;
}

export function summarizeFileTypes(filePaths: string[]): string {
  const counts = new Map<string, number>();
  for (const p of filePaths) {
    const ext = path.extname(p).toLowerCase() || "(no-ext)";
    counts.set(ext, (counts.get(ext) ?? 0) + 1);
  }
  return Array.from(counts.entries())
    .sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]))
    .slice(0, 5)
    .map(([ext, n]) => `${ext}:${n}`)
    .join(",");
}

export interface GpuBenchmarkSummary {
  gpuName: string;
  gpuVendor: string;
  model: string;
  totalRuns: number;
  completedRuns: number;
  cancelledRuns: number;
  cancelRate: number;
  avgTokPerSec: number;
  avgCharsPerSec: number;
  avgLinesPerSec: number;
  avgElapsedMs: number;
  totalFiles: number;
  totalLines: number;
  totalChars: number;
}

export interface SecondaryRoutingDecision {
  useSecondary: boolean;
  mode: GpuRoutingMode;
  reason: string;
  primaryStats: GpuBenchmarkSummary | null;
  secondaryStats: GpuBenchmarkSummary | null;
}

const DISABLED_VALUES = new Set(["none", "off", "false", "0", "disabled"]);

export const DEFAULT_GPU_SLOT_CONFIG: GpuSlotConfig = {
  largeModelMinParamsB: 12,
  multiSlotBatchChars: 16000,
  multiSlotNumCtx: 8192,
  singleSlotBatchChars: 28000,
  singleSlotMaxVramGb: 18,
  singleSlotNumCtx: 16384,
};

export const DEFAULT_GPU_ROUTING_CONFIG: GpuRoutingConfig = {
  busyUtilizationPct: 80,
  idleUtilizationPct: 25,
  maxCancelRate: 0.6,
  minBatchesForSecondary: 2,
  minBenchmarksPerGpu: 5,
  minQueueTokensForSecondary: 25000,
  minSpeedRatio: 0.25,
  mode: "smart",
  recentWindowSize: 40,
  slots: { ...DEFAULT_GPU_SLOT_CONFIG },
};

export function resolveGpuSlotConfig(cfg?: GpuRoutingConfig): GpuSlotConfig {
  return {
    ...DEFAULT_GPU_SLOT_CONFIG,
    ...(cfg?.slots ?? {}),
  };
}

export function resolveGpuStatsDbPath(
  env: NodeJS.ProcessEnv = process.env,
): string {
  const raw = env.AI_GPU_STATS_DB?.trim();
  if (raw) {
    if (DISABLED_VALUES.has(raw.toLowerCase())) return "";
    return path.resolve(raw);
  }
  if (process.env.VITEST || env.VITEST || env.NODE_ENV === "test") {
    return "";
  }
  const scriptDir = path.dirname(fileURLToPath(import.meta.url));
  return path.resolve(scriptDir, "..", ".pr-risks", "ai-gpu-stats.sqlite");
}

export function resolveGpuRoutingConfigPath(
  env: NodeJS.ProcessEnv = process.env,
): string {
  const raw = env.AI_GPU_ROUTING_CONFIG?.trim();
  if (raw) return path.resolve(raw);
  const scriptDir = path.dirname(fileURLToPath(import.meta.url));
  return path.resolve(scriptDir, "ai-gpu-routing.config.json");
}

export function loadGpuRoutingConfig(
  options: { configPath?: string; env?: NodeJS.ProcessEnv } = {},
): GpuRoutingConfig {
  const env = options.env ?? process.env;
  const cfgPath = options.configPath ?? resolveGpuRoutingConfigPath(env);
  let cfg: GpuRoutingConfig = { ...DEFAULT_GPU_ROUTING_CONFIG };

  if (cfgPath && fs.existsSync(cfgPath)) {
    try {
      const parsed = JSON.parse(
        fs.readFileSync(cfgPath, "utf8"),
      ) as Partial<GpuRoutingConfig>;
      if (
        parsed.mode === "smart" ||
        parsed.mode === "force-all" ||
        parsed.mode === "primary-only"
      ) {
        cfg.mode = parsed.mode;
      }
      if (
        typeof parsed.minBenchmarksPerGpu === "number" &&
        Number.isFinite(parsed.minBenchmarksPerGpu) &&
        parsed.minBenchmarksPerGpu >= 1
      ) {
        cfg.minBenchmarksPerGpu = Math.floor(parsed.minBenchmarksPerGpu);
      }
      if (
        typeof parsed.minSpeedRatio === "number" &&
        Number.isFinite(parsed.minSpeedRatio) &&
        parsed.minSpeedRatio >= 0
      ) {
        cfg.minSpeedRatio = parsed.minSpeedRatio;
      }
      if (
        typeof parsed.maxCancelRate === "number" &&
        Number.isFinite(parsed.maxCancelRate) &&
        parsed.maxCancelRate >= 0 &&
        parsed.maxCancelRate <= 1
      ) {
        cfg.maxCancelRate = parsed.maxCancelRate;
      }
      if (
        typeof parsed.minBatchesForSecondary === "number" &&
        Number.isFinite(parsed.minBatchesForSecondary) &&
        parsed.minBatchesForSecondary >= 1
      ) {
        cfg.minBatchesForSecondary = Math.floor(parsed.minBatchesForSecondary);
      }
      if (
        typeof parsed.minQueueTokensForSecondary === "number" &&
        Number.isFinite(parsed.minQueueTokensForSecondary) &&
        parsed.minQueueTokensForSecondary >= 0
      ) {
        cfg.minQueueTokensForSecondary = Math.floor(
          parsed.minQueueTokensForSecondary,
        );
      }
      if (
        typeof parsed.recentWindowSize === "number" &&
        Number.isFinite(parsed.recentWindowSize) &&
        parsed.recentWindowSize >= 5
      ) {
        cfg.recentWindowSize = Math.floor(parsed.recentWindowSize);
      }
      if (
        typeof parsed.busyUtilizationPct === "number" &&
        Number.isFinite(parsed.busyUtilizationPct) &&
        parsed.busyUtilizationPct >= 1 &&
        parsed.busyUtilizationPct <= 100
      ) {
        cfg.busyUtilizationPct = Math.round(parsed.busyUtilizationPct);
      }
      if (
        typeof parsed.idleUtilizationPct === "number" &&
        Number.isFinite(parsed.idleUtilizationPct) &&
        parsed.idleUtilizationPct >= 0 &&
        parsed.idleUtilizationPct <= 100
      ) {
        cfg.idleUtilizationPct = Math.round(parsed.idleUtilizationPct);
      }
      if (parsed.slots && typeof parsed.slots === "object") {
        cfg.slots = { ...DEFAULT_GPU_SLOT_CONFIG, ...parsed.slots };
      }
    } catch {
      cfg = { ...DEFAULT_GPU_ROUTING_CONFIG };
    }
  }

  // Env overrides
  if (
    env.AI_FORCE_ALL_GPUS === "1" ||
    env.AI_FORCE_ALL_GPUS?.toLowerCase() === "true"
  ) {
    cfg.mode = "force-all";
  } else {
    const envMode = env.AI_GPU_ROUTING_MODE?.trim().toLowerCase();
    if (
      envMode === "smart" ||
      envMode === "force-all" ||
      envMode === "primary-only"
    ) {
      cfg.mode = envMode;
    }
  }

  const envMinBench = Number.parseInt(env.AI_GPU_MIN_BENCHMARKS || "", 10);
  if (Number.isFinite(envMinBench) && envMinBench >= 1) {
    cfg.minBenchmarksPerGpu = envMinBench;
  }
  const envMinRatio = Number.parseFloat(env.AI_GPU_MIN_SPEED_RATIO || "");
  if (Number.isFinite(envMinRatio) && envMinRatio >= 0) {
    cfg.minSpeedRatio = envMinRatio;
  }
  const envMaxCancel = Number.parseFloat(env.AI_GPU_MAX_CANCEL_RATE || "");
  if (Number.isFinite(envMaxCancel) && envMaxCancel >= 0 && envMaxCancel <= 1) {
    cfg.maxCancelRate = envMaxCancel;
  }
  const envMinTokens = Number.parseInt(env.AI_GPU_MIN_QUEUE_TOKENS || "", 10);
  if (Number.isFinite(envMinTokens) && envMinTokens >= 0) {
    cfg.minQueueTokensForSecondary = envMinTokens;
  }

  return cfg;
}

function openStatsDb(dbPath: string): DatabaseSync {
  const dir = path.dirname(dbPath);
  if (dir && !fs.existsSync(dir)) {
    fs.mkdirSync(dir, { recursive: true });
  }
  const db = new DatabaseSync(dbPath);
  db.exec(`
    PRAGMA journal_mode = WAL;
    PRAGMA synchronous = NORMAL;
    CREATE TABLE IF NOT EXISTS gpu_runs (
      id INTEGER PRIMARY KEY AUTOINCREMENT,
      ts INTEGER NOT NULL,
      gpu_name TEXT NOT NULL,
      gpu_vendor TEXT NOT NULL,
      host TEXT NOT NULL,
      model TEXT NOT NULL,
      task_kind TEXT NOT NULL,
      files_count INTEGER NOT NULL,
      diff_lines INTEGER NOT NULL,
      diff_chars INTEGER NOT NULL,
      prompt_tokens INTEGER NOT NULL,
      eval_tokens INTEGER NOT NULL,
      elapsed_ms INTEGER NOT NULL,
      tok_per_sec REAL NOT NULL,
      chars_per_sec REAL NOT NULL,
      outcome TEXT NOT NULL,
      size_tier TEXT NOT NULL DEFAULT 'small',
      file_types TEXT NOT NULL DEFAULT '',
      file_categories TEXT NOT NULL DEFAULT ''
    );
    CREATE INDEX IF NOT EXISTS idx_gpu_runs_lookup
      ON gpu_runs (gpu_name, task_kind, ts DESC);
    CREATE TABLE IF NOT EXISTS gpu_combo_runs (
      id INTEGER PRIMARY KEY AUTOINCREMENT,
      ts INTEGER NOT NULL,
      log_prefix TEXT NOT NULL,
      combo_label TEXT NOT NULL,
      size_tier TEXT NOT NULL,
      files_count INTEGER NOT NULL,
      batches_count INTEGER NOT NULL,
      diff_lines INTEGER NOT NULL,
      diff_chars INTEGER NOT NULL,
      file_types TEXT NOT NULL DEFAULT '',
      file_categories TEXT NOT NULL DEFAULT '',
      elapsed_ms INTEGER NOT NULL,
      primary_batches INTEGER NOT NULL,
      secondary_batches INTEGER NOT NULL,
      secondary_cancelled INTEGER NOT NULL
    );
    CREATE INDEX IF NOT EXISTS idx_gpu_combo_runs_lookup
      ON gpu_combo_runs (combo_label, size_tier, ts DESC);
  `);
  for (const alter of [
    `ALTER TABLE gpu_runs ADD COLUMN size_tier TEXT NOT NULL DEFAULT 'small';`,
    `ALTER TABLE gpu_runs ADD COLUMN file_types TEXT NOT NULL DEFAULT '';`,
    `ALTER TABLE gpu_runs ADD COLUMN file_categories TEXT NOT NULL DEFAULT '';`,
  ]) {
    try {
      db.exec(alter);
    } catch {
      // Column already exists
    }
  }
  return db;
}

export function recordGpuRunStat(
  stat: GpuRunStatInput,
  options: { dbPath?: string; env?: NodeJS.ProcessEnv } = {},
): boolean {
  const dbPath = options.dbPath ?? resolveGpuStatsDbPath(options.env);
  if (!dbPath) return false;

  const elapsedMs = Math.max(1, Math.round(stat.elapsedMs));
  const elapsedSec = elapsedMs / 1000;
  const charsPerSec =
    stat.diffChars > 0
      ? Math.round((stat.diffChars / elapsedSec) * 100) / 100
      : 0;
  const tokPerSec = Number.isFinite(stat.tokPerSec) ? stat.tokPerSec : 0;

  const sizeTier =
    stat.sizeTier ??
    classifyWorkloadSizeTier({
      filesCount: stat.filesCount,
      totalChars: stat.diffChars,
      totalLines: stat.diffLines,
    });

  let db: DatabaseSync | null = null;
  try {
    db = openStatsDb(dbPath);
    const stmt = db.prepare(`
      INSERT INTO gpu_runs (
        ts, gpu_name, gpu_vendor, host, model, task_kind,
        files_count, diff_lines, diff_chars, prompt_tokens, eval_tokens,
        elapsed_ms, tok_per_sec, chars_per_sec, outcome, size_tier,
        file_types, file_categories
      ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
    `);
    stmt.run(
      stat.ts ?? Date.now(),
      stat.gpuName,
      stat.gpuVendor,
      stat.host,
      stat.model,
      stat.taskKind,
      Math.max(0, Math.round(stat.filesCount)),
      Math.max(0, Math.round(stat.diffLines)),
      Math.max(0, Math.round(stat.diffChars)),
      Math.max(0, Math.round(stat.promptTokens)),
      Math.max(0, Math.round(stat.evalTokens)),
      elapsedMs,
      tokPerSec,
      charsPerSec,
      stat.outcome,
      sizeTier,
      stat.fileTypes ?? "",
      stat.fileCategories ?? "",
    );
    return true;
  } catch {
    return false;
  } finally {
    try {
      db?.close();
    } catch {
      // ignore close errors
    }
  }
}

export function recordGpuComboRun(
  run: GpuComboRunInput,
  options: { dbPath?: string; env?: NodeJS.ProcessEnv } = {},
): boolean {
  const dbPath = options.dbPath ?? resolveGpuStatsDbPath(options.env);
  if (!dbPath) return false;

  const sizeTier =
    run.sizeTier ??
    classifyWorkloadSizeTier({
      filesCount: run.filesCount,
      totalBatches: run.batchesCount,
      totalChars: run.diffChars,
      totalLines: run.diffLines,
    });

  let db: DatabaseSync | null = null;
  try {
    db = openStatsDb(dbPath);
    db.prepare(`
      INSERT INTO gpu_combo_runs (
        ts, log_prefix, combo_label, size_tier, files_count, batches_count,
        diff_lines, diff_chars, file_types, file_categories, elapsed_ms,
        primary_batches, secondary_batches, secondary_cancelled
      ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
    `).run(
      run.ts ?? Date.now(),
      run.logPrefix,
      run.comboLabel,
      sizeTier,
      Math.max(0, Math.round(run.filesCount)),
      Math.max(0, Math.round(run.batchesCount)),
      Math.max(0, Math.round(run.diffLines)),
      Math.max(0, Math.round(run.diffChars)),
      run.fileTypes ?? "",
      run.fileCategories ?? "",
      Math.max(1, Math.round(run.elapsedMs)),
      Math.max(0, Math.round(run.primaryBatches)),
      Math.max(0, Math.round(run.secondaryBatches)),
      Math.max(0, Math.round(run.secondaryCancelled)),
    );
    return true;
  } catch {
    return false;
  } finally {
    try {
      db?.close();
    } catch {
      // ignore
    }
  }
}

export function listGpuComboSummaries(
  options: { dbPath?: string; env?: NodeJS.ProcessEnv } = {},
): GpuComboSummary[] {
  const dbPath = options.dbPath ?? resolveGpuStatsDbPath(options.env);
  if (!dbPath || !fs.existsSync(dbPath)) return [];

  let db: DatabaseSync | null = null;
  try {
    db = openStatsDb(dbPath);
    const rows = db
      .prepare(
        `SELECT combo_label, size_tier,
                COUNT(*) AS runs,
                AVG(files_count) AS avg_files,
                AVG(diff_lines) AS avg_lines,
                AVG(diff_chars) AS avg_chars,
                AVG(elapsed_ms) AS avg_elapsed_ms,
                AVG(primary_batches) AS avg_primary_batches,
                AVG(secondary_batches) AS avg_secondary_batches,
                MAX(file_types) AS sample_file_types
         FROM gpu_combo_runs
         GROUP BY combo_label, size_tier
         ORDER BY size_tier, combo_label`,
      )
      .all() as unknown as Array<Record<string, unknown>>;

    return rows.map((r) => ({
      avgChars: Math.round(Number(r.avg_chars || 0)),
      avgElapsedMs: Math.round(Number(r.avg_elapsed_ms || 0)),
      avgFiles: Math.round(Number(r.avg_files || 0) * 10) / 10,
      avgLines: Math.round(Number(r.avg_lines || 0)),
      avgPrimaryBatches:
        Math.round(Number(r.avg_primary_batches || 0) * 10) / 10,
      avgSecondaryBatches:
        Math.round(Number(r.avg_secondary_batches || 0) * 10) / 10,
      comboLabel: String(r.combo_label || ""),
      fileTypes: String(r.sample_file_types || ""),
      runs: Number(r.runs || 0),
      sizeTier: String(r.size_tier || "small"),
    }));
  } catch {
    return [];
  } finally {
    try {
      db?.close();
    } catch {
      // ignore
    }
  }
}

export function formatGpuComboTable(combos: GpuComboSummary[]): string {
  if (combos.length === 0) {
    return "No GPU combo runs recorded yet.";
  }
  const lines = [
    "GPU Combo                                | Tier   | Runs | Avg Files | Avg Lines | Avg Wall | Pri/Sec Batches | File Types",
    "-----------------------------------------|--------|------|-----------|-----------|----------|-----------------|----------------",
  ];
  for (const c of combos) {
    const combo = c.comboLabel.slice(0, 40).padEnd(40);
    const tier = c.sizeTier.padEnd(6);
    const runs = String(c.runs).padStart(4);
    const files = c.avgFiles.toFixed(1).padStart(9);
    const lns = String(c.avgLines).padStart(9);
    const wall = `${(c.avgElapsedMs / 1000).toFixed(1)}s`.padStart(8);
    const ps =
      `${c.avgPrimaryBatches.toFixed(1)}/${c.avgSecondaryBatches.toFixed(1)}`.padStart(
        15,
      );
    lines.push(
      `${combo} | ${tier} | ${runs} | ${files} | ${lns} | ${wall} | ${ps} | ${c.fileTypes}`,
    );
  }
  return lines.join("\n");
}

interface RawStatRow {
  gpu_name: string;
  gpu_vendor: string;
  model: string;
  files_count: number;
  diff_lines: number;
  diff_chars: number;
  elapsed_ms: number;
  tok_per_sec: number;
  chars_per_sec: number;
  outcome: string;
}

function summarizeRows(rows: RawStatRow[]): GpuBenchmarkSummary | null {
  if (rows.length === 0) return null;
  const first = rows[0];
  let completedRuns = 0;
  let cancelledRuns = 0;
  let sumTokS = 0;
  let tokSamples = 0;
  let sumCharsS = 0;
  let sumLinesS = 0;
  let sumElapsedMs = 0;
  let totalFiles = 0;
  let totalLines = 0;
  let totalChars = 0;

  for (const r of rows) {
    if (r.outcome === "cancelled") {
      cancelledRuns += 1;
      continue;
    }
    if (r.outcome === "error") continue;
    completedRuns += 1;
    const sec = Math.max(0.01, r.elapsed_ms / 1000);
    sumElapsedMs += r.elapsed_ms;
    sumCharsS += r.chars_per_sec > 0 ? r.chars_per_sec : r.diff_chars / sec;
    sumLinesS += r.diff_lines / sec;
    if (r.tok_per_sec > 0) {
      sumTokS += r.tok_per_sec;
      tokSamples += 1;
    }
    totalFiles += r.files_count;
    totalLines += r.diff_lines;
    totalChars += r.diff_chars;
  }

  return {
    avgCharsPerSec:
      completedRuns > 0 ? Math.round((sumCharsS / completedRuns) * 10) / 10 : 0,
    avgElapsedMs:
      completedRuns > 0 ? Math.round(sumElapsedMs / completedRuns) : 0,
    avgLinesPerSec:
      completedRuns > 0 ? Math.round((sumLinesS / completedRuns) * 10) / 10 : 0,
    avgTokPerSec:
      tokSamples > 0 ? Math.round((sumTokS / tokSamples) * 10) / 10 : 0,
    cancelledRuns,
    cancelRate:
      rows.length > 0
        ? Math.round((cancelledRuns / rows.length) * 100) / 100
        : 0,
    completedRuns,
    gpuName: first.gpu_name,
    gpuVendor: first.gpu_vendor,
    model: first.model,
    totalChars,
    totalFiles,
    totalLines,
    totalRuns: rows.length,
  };
}

export function getGpuBenchmarkSummary(options: {
  gpuName: string;
  taskKind?: "batch" | "chat";
  sizeTier?: WorkloadSizeTier;
  recentWindowSize?: number;
  dbPath?: string;
  env?: NodeJS.ProcessEnv;
}): GpuBenchmarkSummary | null {
  const dbPath = options.dbPath ?? resolveGpuStatsDbPath(options.env);
  if (!dbPath || !fs.existsSync(dbPath)) return null;

  const taskKind = options.taskKind ?? "batch";
  const limit = Math.max(5, options.recentWindowSize ?? 40);

  let db: DatabaseSync | null = null;
  try {
    db = openStatsDb(dbPath);
    const rows = (options.sizeTier
      ? db
          .prepare(
            `SELECT gpu_name, gpu_vendor, model, files_count, diff_lines, diff_chars,
                      elapsed_ms, tok_per_sec, chars_per_sec, outcome
               FROM gpu_runs
               WHERE gpu_name = ? AND task_kind = ? AND size_tier = ?
               ORDER BY ts DESC
               LIMIT ?`,
          )
          .all(options.gpuName, taskKind, options.sizeTier, limit)
      : db
          .prepare(
            `SELECT gpu_name, gpu_vendor, model, files_count, diff_lines, diff_chars,
                      elapsed_ms, tok_per_sec, chars_per_sec, outcome
               FROM gpu_runs
               WHERE gpu_name = ? AND task_kind = ?
               ORDER BY ts DESC
               LIMIT ?`,
          )
          .all(options.gpuName, taskKind, limit)) as unknown as RawStatRow[];
    return summarizeRows(rows);
  } catch {
    return null;
  } finally {
    try {
      db?.close();
    } catch {
      // ignore
    }
  }
}

export function listAllGpuBenchmarkSummaries(
  options: {
    taskKind?: "batch" | "chat";
    dbPath?: string;
    env?: NodeJS.ProcessEnv;
  } = {},
): GpuBenchmarkSummary[] {
  const dbPath = options.dbPath ?? resolveGpuStatsDbPath(options.env);
  if (!dbPath || !fs.existsSync(dbPath)) return [];

  let db: DatabaseSync | null = null;
  try {
    db = openStatsDb(dbPath);
    const query = options.taskKind
      ? `SELECT DISTINCT gpu_name, model FROM gpu_runs WHERE task_kind = ? ORDER BY gpu_name, model`
      : `SELECT DISTINCT gpu_name, model FROM gpu_runs ORDER BY gpu_name, model`;
    const pairs = (options.taskKind
      ? db.prepare(query).all(options.taskKind)
      : db.prepare(query).all()) as unknown as Array<{
      gpu_name: string;
      model: string;
    }>;

    const summaries: GpuBenchmarkSummary[] = [];
    for (const pair of pairs) {
      const rows = (options.taskKind
        ? db
            .prepare(
              `SELECT gpu_name, gpu_vendor, model, files_count, diff_lines, diff_chars,
                        elapsed_ms, tok_per_sec, chars_per_sec, outcome
                 FROM gpu_runs
                 WHERE gpu_name = ? AND model = ? AND task_kind = ?
                 ORDER BY ts DESC LIMIT 100`,
            )
            .all(pair.gpu_name, pair.model, options.taskKind)
        : db
            .prepare(
              `SELECT gpu_name, gpu_vendor, model, files_count, diff_lines, diff_chars,
                        elapsed_ms, tok_per_sec, chars_per_sec, outcome
                 FROM gpu_runs
                 WHERE gpu_name = ? AND model = ?
                 ORDER BY ts DESC LIMIT 100`,
            )
            .all(pair.gpu_name, pair.model)) as unknown as RawStatRow[];
      const s = summarizeRows(rows);
      if (s) summaries.push(s);
    }
    return summaries;
  } catch {
    return [];
  } finally {
    try {
      db?.close();
    } catch {
      // ignore
    }
  }
}

export function evaluateSecondaryGpuRouting(options: {
  primaryGpuName: string;
  secondaryGpuName: string;
  totalBatches: number;
  totalChars: number;
  totalLines?: number;
  filesCount?: number;
  primaryConcurrency?: number;
  config?: GpuRoutingConfig;
  dbPath?: string;
  env?: NodeJS.ProcessEnv;
}): SecondaryRoutingDecision {
  const config = options.config ?? loadGpuRoutingConfig({ env: options.env });
  const sizeTier = classifyWorkloadSizeTier({
    filesCount: options.filesCount,
    totalBatches: options.totalBatches,
    totalChars: options.totalChars,
    totalLines: options.totalLines,
  });

  const primaryTierStats = getGpuBenchmarkSummary({
    dbPath: options.dbPath,
    env: options.env,
    gpuName: options.primaryGpuName,
    recentWindowSize: config.recentWindowSize,
    sizeTier,
    taskKind: "batch",
  });
  const secondaryTierStats = getGpuBenchmarkSummary({
    dbPath: options.dbPath,
    env: options.env,
    gpuName: options.secondaryGpuName,
    recentWindowSize: config.recentWindowSize,
    sizeTier,
    taskKind: "batch",
  });
  const primaryOverallStats = getGpuBenchmarkSummary({
    dbPath: options.dbPath,
    env: options.env,
    gpuName: options.primaryGpuName,
    recentWindowSize: config.recentWindowSize,
    taskKind: "batch",
  });
  const secondaryOverallStats = getGpuBenchmarkSummary({
    dbPath: options.dbPath,
    env: options.env,
    gpuName: options.secondaryGpuName,
    recentWindowSize: config.recentWindowSize,
    taskKind: "batch",
  });

  // Always compare both GPUs on the same scope (never pit one GPU's tier-specific
  // stats against the other GPU's overall stats, which can skew comparisons when
  // one GPU only has truncated mega-file batches in a tier).
  const useTierComparison =
    (primaryTierStats?.completedRuns ?? 0) >= config.minBenchmarksPerGpu &&
    (secondaryTierStats?.completedRuns ?? 0) >= config.minBenchmarksPerGpu;
  const primaryStats = useTierComparison
    ? primaryTierStats
    : primaryOverallStats;
  const secondaryStats = useTierComparison
    ? secondaryTierStats
    : secondaryOverallStats;

  if (config.mode === "force-all") {
    return {
      mode: config.mode,
      primaryStats,
      reason: `force-all mode enabled [${sizeTier} tier]`,
      secondaryStats,
      useSecondary: true,
    };
  }

  if (config.mode === "primary-only") {
    return {
      mode: config.mode,
      primaryStats,
      reason: "primary-only mode enabled",
      secondaryStats,
      useSecondary: false,
    };
  }

  if (options.totalBatches < config.minBatchesForSecondary) {
    return {
      mode: config.mode,
      primaryStats,
      reason: `only ${options.totalBatches} batch(es) (< minBatchesForSecondary=${config.minBatchesForSecondary})`,
      secondaryStats,
      useSecondary: false,
    };
  }

  const estQueueTokens = Math.round(options.totalChars / 3.5);
  if (
    config.minQueueTokensForSecondary > 0 &&
    estQueueTokens < config.minQueueTokensForSecondary
  ) {
    return {
      mode: config.mode,
      primaryStats,
      reason: `[${sizeTier}] est. ${estQueueTokens} queue tokens < minQueueTokensForSecondary=${config.minQueueTokensForSecondary}`,
      secondaryStats,
      useSecondary: false,
    };
  }

  const pSamples = primaryStats?.completedRuns ?? 0;
  const sSamples = secondaryStats?.totalRuns ?? 0;
  if (
    pSamples < config.minBenchmarksPerGpu ||
    sSamples < config.minBenchmarksPerGpu
  ) {
    return {
      mode: config.mode,
      primaryStats,
      reason: `collecting benchmarks [${sizeTier}] (primary=${pSamples}/${config.minBenchmarksPerGpu}, secondary=${sSamples}/${config.minBenchmarksPerGpu})`,
      secondaryStats,
      useSecondary: true,
    };
  }

  // Only apply cancel-rate skip within the SAME size tier so small-commit cancellations
  // never disable the secondary GPU on large/xlarge PRs or --squash runs.
  if (
    secondaryTierStats &&
    secondaryTierStats.totalRuns >= config.minBenchmarksPerGpu &&
    secondaryTierStats.cancelRate > config.maxCancelRate
  ) {
    return {
      mode: config.mode,
      primaryStats,
      reason: `secondary cancel rate in '${sizeTier}' tier is ${(secondaryTierStats.cancelRate * 100).toFixed(0)}% > ${(config.maxCancelRate * 100).toFixed(0)}%`,
      secondaryStats,
      useSecondary: false,
    };
  }

  if (primaryStats && secondaryStats) {
    const primaryConcurrency = Math.max(1, options.primaryConcurrency ?? 1);
    const hasTokStats =
      primaryStats.avgTokPerSec > 0 && secondaryStats.avgTokPerSec > 0;
    const hasCharStats =
      primaryStats.avgCharsPerSec > 0 && secondaryStats.avgCharsPerSec > 0;

    if (hasTokStats) {
      // Prefer token throughput (tok/s) over chars/s because diff truncation and
      // varying file counts per batch heavily distort chars/s, whereas tok/s
      // directly reflects GPU decode speed on the active model.
      const ratio = secondaryStats.avgTokPerSec / primaryStats.avgTokPerSec;
      const primaryBatchUnits = options.totalBatches / primaryConcurrency;
      const secondaryOneBatchUnits = 1 / ratio;
      if (primaryBatchUnits <= secondaryOneBatchUnits) {
        const unitSec =
          primaryStats.avgElapsedMs > 0 ? primaryStats.avgElapsedMs / 1000 : 1;
        const estPrimaryAllSec = primaryBatchUnits * unitSec;
        const estSecondaryOneSec = secondaryOneBatchUnits * unitSec;
        return {
          mode: config.mode,
          primaryStats,
          reason: `[${sizeTier}] primary est. ${estPrimaryAllSec.toFixed(1)}s for all ${options.totalBatches} batches <= secondary est. ${estSecondaryOneSec.toFixed(1)}s for 1 batch (${secondaryStats.avgTokPerSec} vs ${primaryStats.avgTokPerSec} tok/s)`,
          secondaryStats,
          useSecondary: false,
        };
      }

      if (
        (sizeTier === "small" || sizeTier === "medium") &&
        ratio < config.minSpeedRatio
      ) {
        return {
          mode: config.mode,
          primaryStats,
          reason: `[${sizeTier}] secondary ${secondaryStats.avgTokPerSec} tok/s is ${(ratio * 100).toFixed(0)}% of primary ${primaryStats.avgTokPerSec} tok/s (< ${(config.minSpeedRatio * 100).toFixed(0)}% threshold)`,
          secondaryStats,
          useSecondary: false,
        };
      }
    } else if (hasCharStats) {
      const avgBatchChars = Math.max(
        1,
        options.totalChars / Math.max(1, options.totalBatches),
      );
      const primaryEffSpeed = primaryStats.avgCharsPerSec * primaryConcurrency;
      const estPrimaryAllSec = options.totalChars / primaryEffSpeed;
      const estSecondaryOneSec = avgBatchChars / secondaryStats.avgCharsPerSec;
      if (estPrimaryAllSec <= estSecondaryOneSec) {
        return {
          mode: config.mode,
          primaryStats,
          reason: `[${sizeTier}] primary est. ${estPrimaryAllSec.toFixed(1)}s for all ${options.totalBatches} batches <= secondary est. ${estSecondaryOneSec.toFixed(1)}s for 1 batch`,
          secondaryStats,
          useSecondary: false,
        };
      }

      const ratio = secondaryStats.avgCharsPerSec / primaryStats.avgCharsPerSec;
      if (
        (sizeTier === "small" || sizeTier === "medium") &&
        ratio < config.minSpeedRatio
      ) {
        return {
          mode: config.mode,
          primaryStats,
          reason: `[${sizeTier}] secondary ${secondaryStats.avgCharsPerSec} chars/s is ${(ratio * 100).toFixed(0)}% of primary ${primaryStats.avgCharsPerSec} chars/s (< ${(config.minSpeedRatio * 100).toFixed(0)}% threshold)`,
          secondaryStats,
          useSecondary: false,
        };
      }
    }
  }

  return {
    mode: config.mode,
    primaryStats,
    reason: `smart mode [${sizeTier}]: secondary GPU speeds up this workload`,
    secondaryStats,
    useSecondary: true,
  };
}

export interface GpuUtilizationDelegation {
  delegateToSecondary: boolean;
  skipBusySecondary: boolean;
  reason: string;
}

export function evaluateGpuUtilizationDelegation(options: {
  primaryUtilPct?: number;
  secondaryUtilPct?: number;
  config?: Pick<GpuRoutingConfig, "busyUtilizationPct" | "idleUtilizationPct">;
  env?: NodeJS.ProcessEnv;
}): GpuUtilizationDelegation {
  const cfg = options.config ?? loadGpuRoutingConfig({ env: options.env });
  const busyThreshold = cfg.busyUtilizationPct ?? 80;
  const idleThreshold = cfg.idleUtilizationPct ?? 25;
  const pUtil = options.primaryUtilPct;
  const sUtil = options.secondaryUtilPct;

  if (
    typeof pUtil === "number" &&
    Number.isFinite(pUtil) &&
    typeof sUtil === "number" &&
    Number.isFinite(sUtil)
  ) {
    if (pUtil >= busyThreshold && sUtil <= idleThreshold) {
      return {
        delegateToSecondary: true,
        reason: `primary GPU busy (${pUtil}% >= ${busyThreshold}%) while secondary is idle (${sUtil}% <= ${idleThreshold}%)`,
        skipBusySecondary: false,
      };
    }
    if (sUtil >= busyThreshold && pUtil <= idleThreshold) {
      return {
        delegateToSecondary: false,
        reason: `secondary GPU busy (${sUtil}% >= ${busyThreshold}%) while primary is idle (${pUtil}% <= ${idleThreshold}%)`,
        skipBusySecondary: true,
      };
    }
  }

  return {
    delegateToSecondary: false,
    reason: "",
    skipBusySecondary: false,
  };
}

export interface DeferredGpuReadinessConfig {
  busyUtilizationPct?: number;
  idleUtilizationPct?: number;
  readyUtilizationPct?: number;
  requiredConsecutivePolls?: number;
}

export interface DeferredGpuReadinessResult {
  consecutiveReadyPolls: number;
  ready: boolean;
  readyThresholdPct: number;
  reason: string;
  requiredConsecutivePolls: number;
}

export function computeDeferredGpuReadyThreshold(
  config: Pick<
    DeferredGpuReadinessConfig,
    "busyUtilizationPct" | "idleUtilizationPct"
  >,
): number {
  const busyThreshold = config.busyUtilizationPct ?? 80;
  const idleThreshold = config.idleUtilizationPct ?? 25;
  return Math.max(idleThreshold, Math.min(busyThreshold - 20, 50));
}

export function evaluateDeferredGpuReadiness(options: {
  utilizationPct?: number;
  previousConsecutiveReadyPolls: number;
  config?: DeferredGpuReadinessConfig;
  env?: NodeJS.ProcessEnv;
}): DeferredGpuReadinessResult {
  const baseCfg = options.config ?? loadGpuRoutingConfig({ env: options.env });
  const readyThresholdPct =
    options.config?.readyUtilizationPct ??
    computeDeferredGpuReadyThreshold(baseCfg);
  const requiredConsecutivePolls = Math.max(
    1,
    options.config?.requiredConsecutivePolls ?? 2,
  );
  const util = options.utilizationPct;

  if (typeof util !== "number" || !Number.isFinite(util)) {
    return {
      consecutiveReadyPolls: 0,
      ready: false,
      readyThresholdPct,
      reason: "GPU utilization unavailable",
      requiredConsecutivePolls,
    };
  }

  if (util <= readyThresholdPct) {
    const nextCount = Math.max(0, options.previousConsecutiveReadyPolls) + 1;
    const ready = nextCount >= requiredConsecutivePolls;
    return {
      consecutiveReadyPolls: nextCount,
      ready,
      readyThresholdPct,
      reason: ready
        ? `GPU utilization cooled (${util}% <= ${readyThresholdPct}%, ${nextCount}/${requiredConsecutivePolls} consecutive polls)`
        : `GPU cooling (${util}% <= ${readyThresholdPct}%, ${nextCount}/${requiredConsecutivePolls} consecutive polls)`,
      requiredConsecutivePolls,
    };
  }

  return {
    consecutiveReadyPolls: 0,
    ready: false,
    readyThresholdPct,
    reason: `GPU still busy (${util}% > ${readyThresholdPct}%)`,
    requiredConsecutivePolls,
  };
}

export function formatGpuStatsTable(summaries: GpuBenchmarkSummary[]): string {
  if (summaries.length === 0) {
    return "No GPU benchmark stats recorded yet. Run a commit or PR to collect samples.";
  }
  const lines = [
    "GPU                                | Model               | Runs (Done/Canc) | Avg tok/s | Avg chars/s | Avg lines/s | Avg batch",
    "-----------------------------------|---------------------|------------------|-----------|-------------|-------------|----------",
  ];
  for (const s of summaries) {
    const gpu = s.gpuName.slice(0, 34).padEnd(34);
    const model = s.model.slice(0, 19).padEnd(19);
    const runs =
      `${s.totalRuns} (${s.completedRuns}/${s.cancelledRuns})`.padEnd(16);
    const tok = s.avgTokPerSec.toFixed(1).padStart(9);
    const chars = s.avgCharsPerSec.toFixed(0).padStart(11);
    const linesS = s.avgLinesPerSec.toFixed(1).padStart(11);
    const ms = `${(s.avgElapsedMs / 1000).toFixed(1)}s`.padStart(9);
    lines.push(
      `${gpu} | ${model} | ${runs} | ${tok} | ${chars} | ${linesS} | ${ms}`,
    );
  }
  return lines.join("\n");
}

if (
  process.argv[1] &&
  path.resolve(process.argv[1]) === path.resolve(fileURLToPath(import.meta.url))
) {
  const cmd = process.argv[2] || "summary";
  const dbPath = resolveGpuStatsDbPath();
  if (cmd === "reset") {
    if (dbPath && fs.existsSync(dbPath)) {
      fs.unlinkSync(dbPath);
      process.stdout.write(`Cleared GPU stats database: ${dbPath}\n`);
    } else {
      process.stdout.write("No GPU stats database found.\n");
    }
  } else {
    const cfg = loadGpuRoutingConfig();
    const summaries = listAllGpuBenchmarkSummaries({ dbPath });
    const combos = listGpuComboSummaries({ dbPath });
    process.stdout.write(
      `GPU Routing Config: mode=${cfg.mode}, minBenchmarks=${cfg.minBenchmarksPerGpu}, minSpeedRatio=${cfg.minSpeedRatio}, maxCancelRate=${cfg.maxCancelRate}, minQueueTokens=${cfg.minQueueTokensForSecondary}\n`,
    );
    process.stdout.write(`Stats DB: ${dbPath || "(disabled)"}\n\n`);
    process.stdout.write("=== Per-GPU & Model ===\n");
    process.stdout.write(`${formatGpuStatsTable(summaries)}\n\n`);
    process.stdout.write("=== Per-GPU Combo (by Size Tier) ===\n");
    process.stdout.write(`${formatGpuComboTable(combos)}\n`);
  }
}
