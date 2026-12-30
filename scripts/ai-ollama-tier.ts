#!/usr/bin/env node
/**
 * Shared VRAM-aware tiered Ollama GPU/CPU routing, dual-queue parallel
 * map-reduce summarization, and chat invocation helper (Node.js / TypeScript).
 *
 * Features:
 * - Accurate VRAM-aware concurrency calculation (accounts for /api/ps held VRAM,
 *   model weight size from /api/tags, GQA KV cache per slot, and compute buffer).
 * - Optional parallel secondary Ollama queue (e.g. a second `ollama serve`
 *   instance pinned to the builtin AMD iGPU on another port via
 *   AI_SECONDARY_OLLAMA_HOST) for simpler files (tests/docs/config/small diffs).
 * - Live out-of-order completion logging while preserving deterministic summary order.
 */

import { execFile, execFileSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { Listr, ListrLogger, ProcessOutput } from "listr2";
import {
  type DiscoveredOllamaWorker,
  discoverOllamaWorkers,
  lookupInventoryEndpointByUrl,
  runWorkStealingPool,
  type SleepFn,
  selectModelForWorker,
  type UdpSendFn,
  waitForAgentOnline,
  wakeRemoteAgents,
} from "./ai-agents.ts";
import {
  appendFileSummaryCacheEntry,
  classifyMechanicalAndFastPathDiffs,
  compactDiffStat,
  compactLargeFileDiff,
  computeFilePatchHash,
  groupFileDiffsByModule,
  loadFileSummaryCache,
  type ModuleReduceChunk,
  packModuleReduceChunks,
  resolveFileSummaryCachePath,
} from "./ai-diff-fastpath.ts";
import {
  computeDeferredGpuReadyThreshold,
  evaluateDeferredGpuReadiness,
  evaluateGpuUtilizationDelegation,
  evaluateSecondaryGpuRouting,
  loadGpuRoutingConfig,
  recordGpuComboRun,
  recordGpuRunStat,
  resolveGpuSlotConfig,
  summarizeFileTypes,
} from "./ai-gpu-stats.ts";

export type AnsiColor =
  "Default" | "Cyan" | "Green" | "Yellow" | "Red" | "DarkGray" | "Magenta";
export type RoutingProfile = "Commit" | "Analysis" | "Translation";
export type FileCategory = "Production" | "Tests" | "Other";
export type GpuVendor = "NVIDIA" | "AMD" | "Intel" | "Integrated";
export type SecondaryQueueMode = "auto" | "peer" | "simple-only";

export interface RoutingTier {
  Name: string;
  MinFreeVramGb: number;
  UseGpu: boolean;
  Model: string;
  NumCtx: number;
}

export interface GpuVramInfo {
  Index: number;
  Name: string;
  Vendor: GpuVendor;
  IsDiscrete?: boolean;
  FreeGb: number;
  TotalGb: number;
  UtilizationPct?: number;
}

export interface DetectedGpuInventory {
  discreteGpus: GpuVramInfo[];
  integratedGpus: GpuVramInfo[];
}

export interface FileDiff {
  Path: string;
  Diff: string;
}

export interface ConcurrencyResult {
  concurrency: number;
  reason: string;
  weightsGb: number;
  kvPerSlotGb: number;
}

export interface TieredChatResult {
  Success: boolean;
  Error: string;
  Content: string;
  RawContent: string;
  Model: string;
  Tier: string;
  Target: string;
}

export interface ChangedFileBreakdown {
  Production: string[];
  Tests: string[];
  Other: string[];
  HasMixedProdAndTests: boolean;
}

export type CrossFileConnectionType =
  | "api_contract"
  | "data_zdo"
  | "prefab_registry"
  | "config_sync"
  | "test_coverage"
  | "build_tooling"
  | "other";

export interface FileSummaryEntry {
  Path: string;
  ChangeType: string;
  Summary: string;
  UserImpact: string;
  RiskLevel: string;
  RiskArea: string;
  RiskText: string;
  Line: string;
}

export interface CrossFileConnection {
  Files: string[];
  ConnectionType: CrossFileConnectionType;
  Summary: string;
  Implication: string;
  RiskLevel: "None" | "Low" | "Medium" | "High";
}

export interface BatchedDiffSummaryResult {
  FormattedSummaries: string;
  ReducedSummaries?: string;
  FileEntries: FileSummaryEntry[];
  IntraConnections: CrossFileConnection[];
  ActionableRisks: Array<{
    File: string;
    Level: string;
    Area: string;
    Risk: string;
  }>;
  BatchCount: number;
  FastPathStats?: {
    cacheHits: number;
    docsManifests: number;
    mechanicalMoves: number;
    pureMoves: number;
    tests: number;
    translations: number;
  };
}

export interface CrossFileAnalysisResult {
  Success: boolean;
  Error: string;
  Connections: CrossFileConnection[];
  SystemImplications: string[];
  FormattedContext: string;
  Model: string;
  Tier: string;
  Target: string;
}

const ANSI_COLORS: Record<AnsiColor, string> = {
  Cyan: "\x1b[36m",
  DarkGray: "\x1b[90m",
  Default: "",
  Green: "\x1b[32m",
  Magenta: "\x1b[35m",
  Red: "\x1b[31m",
  Yellow: "\x1b[33m",
};

export function shouldUseListrUi(
  env: NodeJS.ProcessEnv = process.env,
): boolean {
  if (env.AI_NO_LISTR === "1" || env.AI_NO_LISTR?.toLowerCase() === "true") {
    return false;
  }
  if (
    env.AI_FORCE_LISTR === "1" ||
    env.AI_FORCE_LISTR?.toLowerCase() === "true"
  ) {
    return true;
  }
  if (env.VITEST || env.NODE_ENV === "test") {
    return false;
  }
  return Boolean(process.stderr.isTTY);
}

export const DEFAULT_AI_RUN_LOG_RETENTION_MS = 24 * 60 * 60 * 1000;

export function resolveAiRunLogPath(
  env: NodeJS.ProcessEnv = process.env,
): string {
  const raw = env.AI_RUN_LOG_PATH?.trim();
  if (raw) {
    if (DISABLED_HOST_VALUES.has(raw.toLowerCase())) return "";
    return path.resolve(raw);
  }
  if (process.env.VITEST || env.VITEST || env.NODE_ENV === "test") {
    return "";
  }
  const scriptDir = path.dirname(fileURLToPath(import.meta.url));
  return path.resolve(scriptDir, "..", ".pr-risks", "ai-runs.log");
}

function formatRunLogDetails(details?: Record<string, unknown>): string {
  if (!details) return "";
  const parts: string[] = [];
  for (const [k, v] of Object.entries(details)) {
    if (v === undefined || v === null || v === "") continue;
    const str = String(v).replace(/\r?\n/g, " ").trim();
    if (!str) continue;
    parts.push(/\s/.test(str) ? `${k}="${str}"` : `${k}=${str}`);
  }
  return parts.join(" ");
}

export function appendAiRunLog(
  entry: {
    logPrefix: string;
    event: string;
    details?: Record<string, unknown>;
  },
  options: {
    logPath?: string;
    nowMs?: number;
    retentionMs?: number;
    env?: NodeJS.ProcessEnv;
  } = {},
): void {
  const {
    logPath = resolveAiRunLogPath(options.env ?? process.env),
    nowMs = Date.now(),
    retentionMs = DEFAULT_AI_RUN_LOG_RETENTION_MS,
  } = options;
  if (!logPath) return;

  try {
    const dir = path.dirname(logPath);
    if (dir && !fs.existsSync(dir)) {
      fs.mkdirSync(dir, { recursive: true });
    }

    const cutoffMs = nowMs - Math.max(0, retentionMs);
    const keptLines: string[] = [];
    if (fs.existsSync(logPath)) {
      const existing = fs.readFileSync(logPath, "utf8").split(/\r?\n/);
      for (const line of existing) {
        const trimmed = line.trim();
        if (!trimmed) continue;
        const tsMatch = trimmed.match(/^(\d{4}-\d{2}-\d{2}T\S+)\s+/);
        if (tsMatch) {
          const parsedMs = Date.parse(tsMatch[1]);
          if (Number.isFinite(parsedMs) && parsedMs < cutoffMs) {
            continue;
          }
        }
        keptLines.push(trimmed);
      }
    }

    const iso = new Date(nowMs).toISOString();
    const detailStr = formatRunLogDetails(entry.details);
    const newLine = detailStr
      ? `${iso} [${entry.logPrefix}] ${entry.event} ${detailStr}`
      : `${iso} [${entry.logPrefix}] ${entry.event}`;
    keptLines.push(newLine);
    fs.writeFileSync(logPath, `${keptLines.join("\n")}\n`, "utf8");
  } catch {
    // Never fail a commit or PR if the local run log cannot be written
  }
}

export function writeAiStderr(
  message: string,
  color: AnsiColor = "Default",
): void {
  const code = ANSI_COLORS[color] ?? "";
  if (code) {
    process.stderr.write(`${code}${message}\x1b[0m\n`);
  } else {
    process.stderr.write(`${message}\n`);
  }
}

export const DEFAULT_TRANSLATION_MODEL_TIERS: readonly string[] = [
  "qwen4:35b-a3b",
  "qwen3.6:35b-a3b",
  "qwen3.5:35b",
  "gemma4:26b",
  "glm-4.7-flash",
  "qwen3.8:27b",
  "gpt-oss:20b",
  "gemma4:12b",
  "qwen3.5:9b",
  "qwen3:32b",
  "qwen2.5:32b",
  "gemma3:27b",
  "qwen3:14b",
  "qwen2.5:14b",
  "gemma3:12b",
  "qwen3:8b",
  "qwen2.5:7b",
  "gemma4:e4b",
  "gemma3:4b",
  "qwen2.5-coder:14b",
  "llama3.1:8b",
  "mistral:7b",
  "qwen2.5:3b",
  "llama3.2:3b",
];

export function getDefaultRoutingTiers(
  profile: RoutingProfile = "Commit",
): RoutingTier[] {
  if (profile === "Translation") {
    return [
      {
        MinFreeVramGb: 32.0,
        Model: "qwen4:35b-a3b",
        Name: "Ultra",
        NumCtx: 16384,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 18.0,
        Model: "gemma4:26b",
        Name: "High24",
        NumCtx: 16384,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 12.5,
        Model: "gemma4:12b",
        Name: "High",
        NumCtx: 8192,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 6.0,
        Model: "qwen3.5:9b",
        Name: "Medium",
        NumCtx: 8192,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 3.0,
        Model: "gemma4:e4b",
        Name: "Compact",
        NumCtx: 8192,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 0.0,
        Model: "qwen3.5:9b",
        Name: "Fallback",
        NumCtx: 8192,
        UseGpu: false,
      },
    ];
  }

  if (profile === "Analysis") {
    return [
      {
        MinFreeVramGb: 46.0,
        Model: "qwen4:35b-a3b",
        Name: "Flagship",
        NumCtx: 16384,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 32.0,
        Model: "qwen4:35b-a3b",
        Name: "Ultra",
        NumCtx: 16384,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 18.0,
        Model: "hf.co/bartowski/Nemotron-Labs-Cascade-3-30B-A3B-GGUF:Q4_0",
        Name: "High24",
        NumCtx: 16384,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 13.5,
        Model: "gemma4:12b",
        Name: "High",
        NumCtx: 16384,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 8.0,
        Model: "qwen3.5:9b",
        Name: "Medium",
        NumCtx: 8192,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 5.0,
        Model: "qwen3.5:9b",
        Name: "Compact",
        NumCtx: 8192,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 0.0,
        Model: "gemma4:12b",
        Name: "Fallback",
        NumCtx: 8192,
        UseGpu: false,
      },
    ];
  }

  return [
    {
      MinFreeVramGb: 46.0,
      Model: "qwen4:35b-a3b",
      Name: "Flagship",
      NumCtx: 16384,
      UseGpu: true,
    },
    {
      MinFreeVramGb: 32.0,
      Model: "qwen4:35b-a3b",
      Name: "Ultra",
      NumCtx: 16384,
      UseGpu: true,
    },
    {
      MinFreeVramGb: 18.0,
      Model: "hf.co/bartowski/Nemotron-Labs-Cascade-3-30B-A3B-GGUF:Q4_0",
      Name: "High24",
      NumCtx: 16384,
      UseGpu: true,
    },
    {
      MinFreeVramGb: 13.5,
      Model: "gemma4:12b",
      Name: "High",
      NumCtx: 16384,
      UseGpu: true,
    },
    {
      MinFreeVramGb: 5.5,
      Model: "qwen3.5:9b",
      Name: "Medium",
      NumCtx: 8192,
      UseGpu: true,
    },
    {
      MinFreeVramGb: 2.5,
      Model: "qwen3.5:4b",
      Name: "Compact",
      NumCtx: 8192,
      UseGpu: true,
    },
    {
      MinFreeVramGb: 0.0,
      Model: "qwen3.5:9b",
      Name: "Fallback",
      NumCtx: 8192,
      UseGpu: false,
    },
  ];
}

export function getRoutingTiers(
  options: {
    tiersFile?: string;
    profile?: RoutingProfile;
    logPrefix?: string;
    env?: NodeJS.ProcessEnv;
  } = {},
): RoutingTier[] {
  const {
    tiersFile = "",
    profile = "Commit",
    logPrefix = "ai",
    env = process.env,
  } = options;
  let tiers = getDefaultRoutingTiers(profile);
  const resolvedFile = tiersFile.trim() || env.AI_TIERS_FILE?.trim() || "";

  if (resolvedFile && fs.existsSync(resolvedFile)) {
    try {
      const parsed = JSON.parse(fs.readFileSync(resolvedFile, "utf8"));
      if (Array.isArray(parsed) && parsed.length > 0) {
        tiers = parsed.map((t: Record<string, unknown>) => ({
          MinFreeVramGb: Number(t.MinFreeVramGb),
          Model: String(t.Model),
          Name: String(t.Name),
          NumCtx: t.NumCtx != null ? Number(t.NumCtx) : 16384,
          UseGpu: Boolean(t.UseGpu),
        }));
      }
    } catch (err) {
      const msg = err instanceof Error ? err.message : String(err);
      process.stderr.write(
        `[${logPrefix}] Warning: Failed to load tiers from '${resolvedFile}' (${msg}). Using built-in tiers.\n`,
      );
    }
  }

  return tiers;
}

export function normalizeOllamaHost(
  rawHost: string | undefined,
  fallback = "http://127.0.0.1:11434",
): string {
  let host = (rawHost || fallback).trim().replace(/\/+$/, "");
  if (host && !/^https?:\/\//i.test(host)) {
    host = `http://${host}`;
  }
  return host;
}

export function getLocalLanIpv4s(): string[] {
  const ips: string[] = [];
  try {
    const interfaces = os.networkInterfaces();
    for (const entries of Object.values(interfaces)) {
      if (!entries) continue;
      for (const entry of entries) {
        if (entry.family !== "IPv4" || entry.internal) continue;
        if (
          entry.address.startsWith("169.254.") ||
          entry.address === "0.0.0.0"
        ) {
          continue;
        }
        if (!ips.includes(entry.address)) {
          ips.push(entry.address);
        }
      }
    }
  } catch {
    // Ignore interface enumeration failures and fall back to loopback.
  }
  return ips;
}

export function getOllamaHost(env: NodeJS.ProcessEnv = process.env): string {
  return normalizeOllamaHost(env.OLLAMA_HOST, "http://127.0.0.1:11434");
}

function isLocalOllamaHostname(
  hostname: string,
  localLanIps: string[],
): boolean {
  const lower = hostname.toLowerCase();
  if (lower === "127.0.0.1" || lower === "localhost" || lower === "0.0.0.0") {
    return true;
  }
  return localLanIps.includes(hostname);
}

export async function resolvePrimaryOllamaHost(
  options: {
    env?: NodeJS.ProcessEnv;
    fetchImpl?: typeof fetch;
    probeTimeoutMs?: number;
    localLanIps?: string[];
  } = {},
): Promise<string> {
  const {
    env = process.env,
    fetchImpl = fetch,
    probeTimeoutMs = 1000,
    localLanIps = getLocalLanIpv4s(),
  } = options;

  const explicit = env.OLLAMA_HOST?.trim();
  if (explicit) {
    return normalizeOllamaHost(explicit, "http://127.0.0.1:11434");
  }

  const loopback = "http://127.0.0.1:11434";
  try {
    await fetchJson(
      `${loopback}/api/tags`,
      { method: "GET" },
      probeTimeoutMs,
      fetchImpl,
    );
    return loopback;
  } catch {
    // Fall through to probe local LAN IPs (e.g. Ollama bound via start-ollama-egpu.ps1 -BindHost auto).
  }

  for (const ip of localLanIps) {
    const candidate = `http://${ip}:11434`;
    try {
      await fetchJson(
        `${candidate}/api/tags`,
        { method: "GET" },
        probeTimeoutMs,
        fetchImpl,
      );
      return candidate;
    } catch {
      // Try next local interface.
    }
  }

  return loopback;
}

const DEFAULT_WOL_WAIT_MS = 15_000;
const DEFAULT_WOL_POLL_INTERVAL_MS = 1_000;
const failedWakeRemoteAgentIds = new Set<string>();

export function resetFailedWakeRemoteAgentCache(): void {
  failedWakeRemoteAgentIds.clear();
}

export async function discoverRemoteOllamaPeers(
  options: {
    env?: NodeJS.ProcessEnv;
    knownUrls?: string[];
    configPath?: string;
    fetchImpl?: typeof fetch;
    probeTimeoutMs?: number;
    includeLocal?: boolean;
    logPrefix?: string;
    wakeRemote?: boolean;
    wakeWaitTimeoutMs?: number;
    wakePollIntervalMs?: number;
    sendWolFn?: UdpSendFn;
    sleepFn?: SleepFn;
    localLanIps?: string[];
  } = {},
): Promise<DiscoveredOllamaWorker[]> {
  const {
    env = process.env,
    knownUrls = [],
    configPath,
    fetchImpl = fetch,
    probeTimeoutMs = 800,
    includeLocal = false,
    logPrefix = "ai",
    wakeRemote,
    wakeWaitTimeoutMs,
    wakePollIntervalMs = DEFAULT_WOL_POLL_INTERVAL_MS,
    sendWolFn,
    sleepFn,
    localLanIps,
  } = options;
  const known = new Set(
    knownUrls
      .filter(Boolean)
      .map((u) => u.trim().replace(/\/+$/, "").toLowerCase()),
  );

  const autoWolEnv = env.AI_AUTO_WOL?.trim().toLowerCase();
  const autoWolDisabledByEnv = Boolean(
    autoWolEnv && DISABLED_HOST_VALUES.has(autoWolEnv),
  );
  const isTestEnv = Boolean(env.VITEST || process.env.VITEST);
  const shouldWake = autoWolDisabledByEnv
    ? false
    : wakeRemote !== undefined
      ? wakeRemote
      : Boolean(sendWolFn) || !isTestEnv;

  let resolvedWaitMs = DEFAULT_WOL_WAIT_MS;
  if (wakeWaitTimeoutMs !== undefined) {
    resolvedWaitMs = Math.max(0, wakeWaitTimeoutMs);
  } else if (env.AI_WOL_WAIT_SEC?.trim()) {
    const parsedSec = Number.parseFloat(env.AI_WOL_WAIT_SEC.trim());
    if (Number.isFinite(parsedSec) && parsedSec >= 0) {
      resolvedWaitMs = Math.round(parsedSec * 1000);
    }
  }

  let wakeResult: Awaited<ReturnType<typeof wakeRemoteAgents>> | null = null;
  if (shouldWake) {
    wakeResult = await wakeRemoteAgents({
      configPath,
      localLanIps,
      sendFn: sendWolFn,
    });
  }

  const filterWorkers = (workers: DiscoveredOllamaWorker[]) =>
    workers.filter(
      (w) =>
        (includeLocal || !w.isLocal) &&
        !known.has(w.url.trim().replace(/\/+$/, "").toLowerCase()),
    );

  let all = await discoverOllamaWorkers({
    configPath,
    env,
    fetchFn: fetchImpl,
    localLanIps,
    probeTimeoutMs,
  });

  if (
    shouldWake &&
    wakeResult &&
    wakeResult.woken.length > 0 &&
    resolvedWaitMs > 0
  ) {
    const onlineAgentIds = new Set(
      all.map((w) => w.agentId).filter((id): id is string => Boolean(id)),
    );
    const wokenIds = new Set(wakeResult.woken.map((w) => w.id));
    const missingAgents = wakeResult.agents.filter((agent) => {
      if (!wokenIds.has(agent.id)) return false;
      if (onlineAgentIds.has(agent.id)) return false;
      if (failedWakeRemoteAgentIds.has(agent.id)) return false;
      const allEndpointsKnown = (agent.endpoints || []).every((ep) =>
        known.has(ep.url.trim().replace(/\/+$/, "").toLowerCase()),
      );
      return !allEndpointsKnown;
    });

    if (missingAgents.length > 0) {
      const waitSecLabel = Math.max(1, Math.round(resolvedWaitMs / 1000));
      process.stderr.write(
        `[${logPrefix}] Waking sleeping LAN peer(s) (${missingAgents.map((a) => a.id).join(", ")}) via Wake-on-LAN (waiting up to ${waitSecLabel}s)...\n`,
      );
      const waitResults = await Promise.all(
        missingAgents.map(async (agent) => {
          const waited = await waitForAgentOnline(agent, wakeResult.defaults, {
            fetchFn: fetchImpl,
            pollIntervalMs: wakePollIntervalMs,
            sleepFn,
            timeoutMs: resolvedWaitMs,
          });
          return { agent, waited };
        }),
      );
      let anyWoke = false;
      for (const { agent, waited } of waitResults) {
        if (waited.online) {
          failedWakeRemoteAgentIds.delete(agent.id);
          anyWoke = true;
          process.stderr.write(
            `[${logPrefix}] LAN peer ${agent.id} woke up in ${(waited.elapsedMs / 1000).toFixed(1)}s\n`,
          );
        } else {
          failedWakeRemoteAgentIds.add(agent.id);
          process.stderr.write(
            `[${logPrefix}] LAN peer ${agent.id} did not respond within ${waitSecLabel}s; continuing with available workers.\n`,
          );
        }
      }
      if (anyWoke) {
        all = await discoverOllamaWorkers({
          configPath,
          env,
          fetchFn: fetchImpl,
          localLanIps,
          probeTimeoutMs,
        });
      }
    }
  }

  return filterWorkers(all);
}

export async function invokeDynamicSwarmPool<TItem, TResult>(options: {
  items: TItem[];
  preferredModels?: string[];
  env?: NodeJS.ProcessEnv;
  configPath?: string;
  fetchImpl?: typeof fetch;
  probeTimeoutMs?: number;
  execute: (
    item: TItem,
    index: number,
    worker: DiscoveredOllamaWorker,
    selectedModel: string,
  ) => Promise<TResult>;
  onWorkerFailed?: (worker: DiscoveredOllamaWorker, error: unknown) => void;
}) {
  const {
    items,
    preferredModels = [],
    env = process.env,
    configPath,
    fetchImpl = fetch,
    probeTimeoutMs = 800,
    execute,
    onWorkerFailed,
  } = options;
  const workers = await discoverOllamaWorkers({
    configPath,
    env,
    fetchFn: fetchImpl,
    probeTimeoutMs,
  });
  const poolResult = await runWorkStealingPool({
    execute: (item, index, worker) => {
      const model = selectModelForWorker(worker, preferredModels);
      return execute(item, index, worker, model);
    },
    items,
    onWorkerFailed,
    workers,
  });
  return {
    ...poolResult,
    workers,
  };
}

const DISABLED_HOST_VALUES = new Set(["none", "off", "false", "0", "disabled"]);

export function getSecondaryOllamaHost(
  env: NodeJS.ProcessEnv = process.env,
): string {
  const raw = env.AI_SECONDARY_OLLAMA_HOST?.trim();
  if (!raw || DISABLED_HOST_VALUES.has(raw.toLowerCase())) return "";
  return normalizeOllamaHost(raw, "");
}

export async function resolveSecondaryOllamaHost(options: {
  env?: NodeJS.ProcessEnv;
  primaryHost: string;
  discreteGpuCount: number;
  fetchImpl?: typeof fetch;
  probeTimeoutMs?: number;
  localLanIps?: string[];
}): Promise<{ host: string; autoDiscovered: boolean }> {
  const {
    env = process.env,
    primaryHost,
    discreteGpuCount,
    fetchImpl = fetch,
    probeTimeoutMs = 1500,
    localLanIps = getLocalLanIpv4s(),
  } = options;

  const raw = env.AI_SECONDARY_OLLAMA_HOST?.trim();
  if (raw) {
    if (DISABLED_HOST_VALUES.has(raw.toLowerCase())) {
      return { autoDiscovered: false, host: "" };
    }
    return { autoDiscovered: false, host: normalizeOllamaHost(raw, "") };
  }

  // When 2+ discrete GPUs are present (e.g. dedicated NVIDIA GPU + AMD eGPU) and primary
  // is on local port 11434 (loopback or local LAN IP), auto-discover a running secondary Ollama on 11435.
  const hostMatch = /^https?:\/\/([^:/]+):11434$/i.exec(primaryHost);
  if (
    discreteGpuCount >= 2 &&
    hostMatch &&
    isLocalOllamaHostname(hostMatch[1], localLanIps)
  ) {
    const primaryHostname =
      hostMatch[1] === "0.0.0.0" ? "127.0.0.1" : hostMatch[1];
    const candidates = [
      `http://${primaryHostname}:11435`,
      "http://127.0.0.1:11435",
      ...localLanIps.map((ip) => `http://${ip}:11435`),
    ].filter((value, idx, arr) => arr.indexOf(value) === idx);

    for (const candidate of candidates) {
      try {
        await fetchJson(
          `${candidate}/api/tags`,
          { method: "GET" },
          probeTimeoutMs,
          fetchImpl,
        );
        return { autoDiscovered: true, host: candidate };
      } catch {
        // Try next candidate.
      }
    }
  }

  return { autoDiscovered: false, host: "" };
}

function findNvidiaSmi(): string | null {
  const candidates = [
    "nvidia-smi",
    "C:\\Windows\\System32\\nvidia-smi.exe",
    "C:\\Windows\\Sysnative\\nvidia-smi.exe",
    "C:\\Program Files\\NVIDIA Corporation\\NVSMI\\nvidia-smi.exe",
  ];
  for (const candidate of candidates) {
    if (candidate === "nvidia-smi" || fs.existsSync(candidate)) {
      return candidate;
    }
  }
  return null;
}

export interface NvidiaCardSnapshot {
  index: number;
  name: string;
  uuid: string;
  utilizationPct: number;
  memoryUsedGb: number;
  memoryTotalGb: number;
  temperatureC: number;
  powerW: number;
  ollamaProcessCount: number;
}

export interface ScheduledGpuWorkSummary {
  gpuName: string;
  gpuIndex: number;
  host: string;
  model: string;
  batchesDone: number;
  filesDone: number;
  avgTokPerSec: number;
}

export interface CardTelemetrySummary {
  index: number;
  name: string;
  uuid: string;
  samples: number;
  avgUtilPct: number;
  peakUtilPct: number;
  startVramGb: number;
  peakVramGb: number;
  totalVramGb: number;
  peakPowerW: number;
  peakTempC: number;
  ollamaSeen: boolean;
  maxOllamaProcs: number;
  scheduledBatches: number;
  scheduledFiles: number;
  scheduledModel: string;
  scheduledHost: string;
  avgTokPerSec: number;
  mismatch: boolean;
  mismatchReason: string;
}

export function parseNvidiaTelemetryCsv(
  gpuCsv: string,
  appsCsv = "",
): NvidiaCardSnapshot[] {
  const ollamaCountByUuid = new Map<string, number>();
  for (const line of appsCsv.split(/\r?\n/)) {
    const trimmed = line.trim();
    if (!trimmed) continue;
    const parts = trimmed.split(",").map((p) => p.trim());
    if (parts.length < 3) continue;
    const uuid = parts[0];
    const procName = parts.slice(2).join(",").toLowerCase();
    if (procName.includes("llama-server") || procName.includes("ollama")) {
      ollamaCountByUuid.set(uuid, (ollamaCountByUuid.get(uuid) ?? 0) + 1);
    }
  }

  const snapshots: NvidiaCardSnapshot[] = [];
  for (const line of gpuCsv.split(/\r?\n/)) {
    const trimmed = line.trim();
    if (!trimmed) continue;
    const parts = trimmed.split(",").map((p) => p.trim());
    if (parts.length < 6) continue;
    const index = Number.parseInt(parts[0], 10);
    const name = parts[1];
    const uuid = parts[2];
    const util = Number.parseFloat(parts[3]);
    const usedMb = Number.parseFloat(parts[4]);
    const totalMb = Number.parseFloat(parts[5]);
    const tempC = parts.length >= 7 ? Number.parseFloat(parts[6]) : 0;
    const powerW = parts.length >= 8 ? Number.parseFloat(parts[7]) : 0;
    if (
      !Number.isFinite(index) ||
      !Number.isFinite(usedMb) ||
      !Number.isFinite(totalMb)
    ) {
      continue;
    }
    snapshots.push({
      index,
      memoryTotalGb: Math.round((totalMb / 1024) * 100) / 100,
      memoryUsedGb: Math.round((usedMb / 1024) * 100) / 100,
      name,
      ollamaProcessCount: ollamaCountByUuid.get(uuid) ?? 0,
      powerW: Number.isFinite(powerW) ? Math.round(powerW * 10) / 10 : 0,
      temperatureC: Number.isFinite(tempC) ? Math.round(tempC) : 0,
      utilizationPct: Number.isFinite(util) ? Math.round(util) : 0,
      uuid,
    });
  }
  return snapshots;
}

function execFileTextAsync(
  file: string,
  args: string[],
  timeoutMs = 2000,
): Promise<string> {
  return new Promise((resolve) => {
    execFile(
      file,
      args,
      { encoding: "utf8", timeout: timeoutMs },
      (err, stdout) => {
        if (err) {
          resolve("");
          return;
        }
        resolve(typeof stdout === "string" ? stdout : String(stdout ?? ""));
      },
    );
  });
}

export async function sampleNvidiaCardTelemetryAsync(): Promise<
  NvidiaCardSnapshot[]
> {
  const smiPath = findNvidiaSmi();
  if (!smiPath) return [];
  const [gpuCsv, appsCsv] = await Promise.all([
    execFileTextAsync(smiPath, [
      "--query-gpu=index,name,uuid,utilization.gpu,memory.used,memory.total,temperature.gpu,power.draw",
      "--format=csv,noheader,nounits",
    ]),
    execFileTextAsync(smiPath, [
      "--query-compute-apps=gpu_uuid,pid,process_name",
      "--format=csv,noheader",
    ]),
  ]);
  if (!gpuCsv.trim()) return [];
  return parseNvidiaTelemetryCsv(gpuCsv, appsCsv);
}

export function summarizeCardTelemetry(
  sampleBatches: NvidiaCardSnapshot[][],
  scheduledWork: ScheduledGpuWorkSummary[],
): CardTelemetrySummary[] {
  const byIndex = new Map<
    number,
    {
      index: number;
      name: string;
      uuid: string;
      totalVramGb: number;
      samples: number;
      utilSum: number;
      peakUtilPct: number;
      startVramGb: number;
      peakVramGb: number;
      peakPowerW: number;
      peakTempC: number;
      ollamaSeen: boolean;
      maxOllamaProcs: number;
    }
  >();

  for (const batch of sampleBatches) {
    for (const snap of batch) {
      const existing = byIndex.get(snap.index);
      if (!existing) {
        byIndex.set(snap.index, {
          index: snap.index,
          maxOllamaProcs: snap.ollamaProcessCount,
          name: snap.name,
          ollamaSeen: snap.ollamaProcessCount > 0,
          peakPowerW: snap.powerW,
          peakTempC: snap.temperatureC,
          peakUtilPct: snap.utilizationPct,
          peakVramGb: snap.memoryUsedGb,
          samples: 1,
          startVramGb: snap.memoryUsedGb,
          totalVramGb: snap.memoryTotalGb,
          utilSum: snap.utilizationPct,
          uuid: snap.uuid,
        });
      } else {
        existing.samples += 1;
        existing.utilSum += snap.utilizationPct;
        if (snap.utilizationPct > existing.peakUtilPct) {
          existing.peakUtilPct = snap.utilizationPct;
        }
        if (snap.memoryUsedGb > existing.peakVramGb) {
          existing.peakVramGb = snap.memoryUsedGb;
        }
        if (snap.powerW > existing.peakPowerW) {
          existing.peakPowerW = snap.powerW;
        }
        if (snap.temperatureC > existing.peakTempC) {
          existing.peakTempC = snap.temperatureC;
        }
        if (snap.ollamaProcessCount > 0) {
          existing.ollamaSeen = true;
          if (snap.ollamaProcessCount > existing.maxOllamaProcs) {
            existing.maxOllamaProcs = snap.ollamaProcessCount;
          }
        }
      }
    }
  }

  const anyOllamaSeen = Array.from(byIndex.values()).some((c) => c.ollamaSeen);
  const summaries: CardTelemetrySummary[] = [];

  for (const card of Array.from(byIndex.values()).sort(
    (a, b) => a.index - b.index,
  )) {
    const matched = scheduledWork.find(
      (w) =>
        (w.gpuIndex >= 0 && w.gpuIndex === card.index) ||
        w.gpuName.toLowerCase() === card.name.toLowerCase(),
    );
    const scheduledBatches = matched?.batchesDone ?? 0;
    const scheduledFiles = matched?.filesDone ?? 0;
    const avgUtilPct =
      card.samples > 0 ? Math.round(card.utilSum / card.samples) : 0;
    const vramDeltaGb = Math.max(0, card.peakVramGb - card.startVramGb);

    let mismatch = false;
    let mismatchReason = "";
    if (scheduledBatches > 0 && !card.ollamaSeen) {
      if (anyOllamaSeen && card.peakUtilPct < 20) {
        mismatch = true;
        mismatchReason =
          "scheduled work not observed on this card (llama-server ran on another GPU)";
      } else if (card.peakUtilPct < 15 && vramDeltaGb < 0.3) {
        mismatch = true;
        mismatchReason =
          "no llama-server process, GPU load, or VRAM growth observed on this card";
      }
    }

    summaries.push({
      avgTokPerSec: matched?.avgTokPerSec ?? 0,
      avgUtilPct,
      index: card.index,
      maxOllamaProcs: card.maxOllamaProcs,
      mismatch,
      mismatchReason,
      name: card.name,
      ollamaSeen: card.ollamaSeen,
      peakPowerW: card.peakPowerW,
      peakTempC: card.peakTempC,
      peakUtilPct: card.peakUtilPct,
      peakVramGb: card.peakVramGb,
      samples: card.samples,
      scheduledBatches,
      scheduledFiles,
      scheduledHost: matched?.host ?? "",
      scheduledModel: matched?.model ?? "",
      startVramGb: card.startVramGb,
      totalVramGb: card.totalVramGb,
      uuid: card.uuid,
    });
  }

  return summaries;
}

export function formatCardTelemetryReport(
  summaries: CardTelemetrySummary[],
  logPrefix: string,
): string[] {
  if (summaries.length === 0) return [];
  const lines = [
    `[${logPrefix}] Per-card GPU telemetry (scheduled vs observed):`,
  ];
  for (const s of summaries) {
    const schedStr =
      s.scheduledBatches > 0
        ? `scheduled ${s.scheduledBatches} batch(es) (${s.scheduledFiles} files, ${s.scheduledModel}${s.avgTokPerSec > 0 ? ` @ ${s.avgTokPerSec.toFixed(1)} tok/s` : ""})`
        : "scheduled 0 batches (idle/unscheduled)";
    const ollamaTag = s.ollamaSeen
      ? `ollama=YES (${s.maxOllamaProcs} proc${s.maxOllamaProcs === 1 ? "" : "s"})`
      : "ollama=NO";
    const statusTag = s.mismatch
      ? ` [MISMATCH: ${s.mismatchReason}]`
      : s.scheduledBatches > 0
        ? " [OK]"
        : "";
    lines.push(
      `  - [GPU ${s.index}] ${s.name}: ${schedStr} | observed: avg ${s.avgUtilPct}% / peak ${s.peakUtilPct}% util, VRAM ${s.startVramGb.toFixed(1)}->${s.peakVramGb.toFixed(1)}/${s.totalVramGb.toFixed(1)} GB, peak ${s.peakPowerW.toFixed(0)}W, ${s.peakTempC}C, ${ollamaTag}${statusTag}`,
    );
  }
  return lines;
}

export function getNvidiaGpuVramInfo(logPrefix = "ai"): GpuVramInfo[] {
  const smiPath = findNvidiaSmi();
  if (!smiPath) {
    process.stderr.write(
      `[${logPrefix}] Warning: nvidia-smi not found in PATH or standard locations.\n`,
    );
    return [];
  }

  try {
    const out = execFileSync(
      smiPath,
      [
        "--query-gpu=index,name,memory.free,memory.total,utilization.gpu",
        "--format=csv,noheader,nounits",
      ],
      { encoding: "utf8", stdio: ["ignore", "pipe", "ignore"], timeout: 5000 },
    );
    const gpus: GpuVramInfo[] = [];
    for (const line of out.split(/\r?\n/)) {
      const parts = line.split(",");
      if (parts.length < 4) continue;
      const idx = Number.parseInt(parts[0].trim(), 10);
      const freeMb = Number.parseInt(parts[2].trim(), 10);
      const totalMb = Number.parseInt(parts[3].trim(), 10);
      const utilRaw =
        parts.length >= 5 ? Number.parseInt(parts[4].trim(), 10) : Number.NaN;
      if (
        Number.isFinite(idx) &&
        Number.isFinite(freeMb) &&
        Number.isFinite(totalMb)
      ) {
        const gpu: GpuVramInfo = {
          FreeGb: Math.round((freeMb / 1024) * 100) / 100,
          Index: idx,
          IsDiscrete: true,
          Name: parts[1].trim(),
          TotalGb: Math.round((totalMb / 1024) * 100) / 100,
          Vendor: "NVIDIA",
        };
        if (Number.isFinite(utilRaw) && utilRaw >= 0 && utilRaw <= 100) {
          gpu.UtilizationPct = utilRaw;
        }
        gpus.push(gpu);
      }
    }
    return gpus;
  } catch (err) {
    const msg = err instanceof Error ? err.message : String(err);
    process.stderr.write(
      `[${logPrefix}] Warning: Failed to query nvidia-smi (${msg}).\n`,
    );
    return [];
  }
}

const WINDOWS_GPU_QUERY_PS = [
  "$code = @'",
  "using System;",
  "using System.Runtime.InteropServices;",
  "using System.Collections.Generic;",
  "public class VmDxgiGpuQuery {",
  "  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]",
  "  public struct DXGI_ADAPTER_DESC1 {",
  "    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;",
  "    public uint VendorId; public uint DeviceId; public uint SubSysId; public uint Revision;",
  "    public UIntPtr DedicatedVideoMemory; public UIntPtr DedicatedSystemMemory; public UIntPtr SharedSystemMemory;",
  "    public ulong AdapterLuid; public uint Flags;",
  "  }",
  "  [StructLayout(LayoutKind.Sequential)]",
  "  public struct DXGI_QUERY_VIDEO_MEMORY_INFO {",
  "    public ulong Budget; public ulong CurrentUsage; public ulong AvailableForReservation; public ulong CurrentReservation;",
  "  }",
  '  [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]',
  "  interface IDXGIFactory1 {",
  "    int a(); int b(); int c(); int d(); int e(); int f(); int g(); int h(); int i();",
  "    [PreserveSig] int EnumAdapters1(uint Adapter, out IntPtr ppAdapter);",
  "  }",
  '  [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]',
  "  interface IDXGIAdapter1 {",
  "    int a(); int b(); int c(); int d(); int e(); int f(); int g();",
  "    [PreserveSig] int GetDesc1(out DXGI_ADAPTER_DESC1 pDesc);",
  "  }",
  '  [ComImport, Guid("645967A4-1392-4310-A798-8053CE3E93FD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]',
  "  interface IDXGIAdapter3 {",
  "    int a(); int b(); int c(); int d(); int e(); int f(); int g(); int h(); int i(); int j(); int k();",
  "    [PreserveSig] int QueryVideoMemoryInfo(uint NodeIndex, uint MemorySegmentGroup, out DXGI_QUERY_VIDEO_MEMORY_INFO pInfo);",
  "  }",
  '  [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr ppFactory);',
  "  public static string QueryJson() {",
  '    Guid g = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); IntPtr fp;',
  '    if (CreateDXGIFactory1(ref g, out fp) != 0) return "";',
  "    var f = (IDXGIFactory1)Marshal.GetObjectForIUnknown(fp);",
  "    var items = new List<string>();",
  "    try {",
  "      for (uint i = 0; ; i++) {",
  "        IntPtr ap; if (f.EnumAdapters1(i, out ap) != 0) break;",
  "        try {",
  "          var a1 = (IDXGIAdapter1)Marshal.GetObjectForIUnknown(ap);",
  "          DXGI_ADAPTER_DESC1 d;",
  "          if (a1.GetDesc1(out d) == 0 && (d.Flags & 2) == 0) {",
  "            ulong total = d.DedicatedVideoMemory.ToUInt64(); ulong usage = 0; ulong budget = total;",
  "            try {",
  "              var a3 = (IDXGIAdapter3)Marshal.GetObjectForIUnknown(ap);",
  "              DXGI_QUERY_VIDEO_MEMORY_INFO info;",
  "              if (a3.QueryVideoMemoryInfo(0, 0, out info) == 0) { usage = info.CurrentUsage; budget = info.Budget; }",
  "            } catch {}",
  '            string n = (d.Description ?? "").Replace("\\\\", "\\\\\\\\").Replace("\\"", "\\\\\\"");',
  '            items.Add(string.Format("{{\\"Name\\":\\"{0}\\",\\"VendorId\\":{1},\\"TotalBytes\\":{2},\\"UsageBytes\\":{3},\\"BudgetBytes\\":{4},\\"SharedBytes\\":{5}}}", n, d.VendorId, total, usage, budget, d.SharedSystemMemory.ToUInt64()));',
  "          }",
  "        } finally { Marshal.Release(ap); }",
  "      }",
  "    } finally { Marshal.Release(fp); }",
  '    return "[" + string.Join(",", items) + "]";',
  "  }",
  "}",
  "'@",
  "$out = ''",
  "try { Add-Type -TypeDefinition $code -ErrorAction Stop; $out = [VmDxgiGpuQuery]::QueryJson() } catch { $out = '' }",
  "if ([string]::IsNullOrWhiteSpace($out) -or $out -eq '[]') {",
  "  $reg = Get-ItemProperty 'HKLM:\\SYSTEM\\ControlSet001\\Control\\Class\\{4d36e968-e325-11ce-bfc1-08002be10318}\\0*' -ErrorAction SilentlyContinue | Where-Object { $_.DriverDesc } | ForEach-Object {",
  "    $qw = $_.'HardwareInformation.qwMemorySize'; $m = $_.'HardwareInformation.MemorySize';",
  "    $bytes = if ($qw -and $qw -gt 0) { [uint64]$qw } elseif ($m -is [byte[]] -and $m.Length -ge 4) { [uint64][BitConverter]::ToUInt32($m, 0) } elseif ($m -and $m -gt 0) { [uint64]$m } else { 0 };",
  "    [PSCustomObject]@{ Name = $_.DriverDesc; TotalBytes = $bytes; MatchingDeviceId = $_.MatchingDeviceId }",
  "  }",
  "  if ($reg) { $out = $reg | ConvertTo-Json -Compress }",
  "}",
  "if ($out) { Write-Output $out }",
].join("\n");

const INTEGRATED_GPU_NAME_PATTERNS: readonly RegExp[] = [
  /\bAMD Radeon(?:\(TM\))? Graphics\b/i,
  /\bRadeon(?:\(TM\))?\s+Vega\s+\d+\s+Graphics\b/i,
  /\bIntel(?:\(R\))?\s+(?:UHD|HD|Iris)\b/i,
  /\biGPU\b/i,
  /\bIntegrated\b/i,
];

function inferGpuVendor(
  name: string,
  vendorId?: number,
  matchingDeviceId?: string,
): "NVIDIA" | "AMD" | "Intel" | "Integrated" {
  if (vendorId === 0x10de) return "NVIDIA";
  if (vendorId === 0x1002) return "AMD";
  if (vendorId === 0x8086) return "Intel";
  if (matchingDeviceId) {
    if (/ven_10de/i.test(matchingDeviceId)) return "NVIDIA";
    if (/ven_1002/i.test(matchingDeviceId)) return "AMD";
    if (/ven_8086/i.test(matchingDeviceId)) return "Intel";
  }
  if (/\b(?:nvidia|geforce|rtx|gtx|quadro)\b/i.test(name)) return "NVIDIA";
  if (/\b(?:amd|radeon)\b/i.test(name)) return "AMD";
  if (/\bintel\b/i.test(name)) return "Intel";
  return "Integrated";
}

export function parseWindowsGpuAdapters(rawOutput: string): {
  nvidiaFallback: GpuVramInfo[];
  discreteNonNvidia: GpuVramInfo[];
  integrated: GpuVramInfo[];
} {
  const trimmed = String(rawOutput || "").trim();
  if (!trimmed) {
    return { discreteNonNvidia: [], integrated: [], nvidiaFallback: [] };
  }

  let parsed: unknown;
  try {
    parsed = JSON.parse(trimmed);
  } catch {
    return { discreteNonNvidia: [], integrated: [], nvidiaFallback: [] };
  }

  const list = Array.isArray(parsed) ? parsed : [parsed];
  const nvidiaFallback: GpuVramInfo[] = [];
  const discreteNonNvidia: GpuVramInfo[] = [];
  const integrated: GpuVramInfo[] = [];

  for (const rawItem of list) {
    if (!rawItem || typeof rawItem !== "object") continue;
    const item = rawItem as Record<string, unknown>;
    const name = String(item.Name ?? item.DriverDesc ?? "").trim();
    if (!name || /microsoft basic render/i.test(name)) continue;

    const totalBytes = Number(
      item.TotalBytes ?? item.QwMemorySize ?? item.AdapterRAM ?? 0,
    );
    if (!Number.isFinite(totalBytes) || totalBytes <= 0) continue;

    const budgetBytes = Number(item.BudgetBytes ?? 0);
    const usageBytes = Number(item.UsageBytes ?? 0);
    const sharedBytes = Number(item.SharedBytes ?? 0);
    const vendorId = item.VendorId != null ? Number(item.VendorId) : undefined;
    const matchingDeviceId = item.MatchingDeviceId
      ? String(item.MatchingDeviceId)
      : undefined;

    const rawVendor = inferGpuVendor(name, vendorId, matchingDeviceId);
    const isLegacyWmi =
      item.AdapterRAM != null &&
      item.TotalBytes == null &&
      item.QwMemorySize == null;

    // Classify integrated vs discrete:
    // - Known iGPU names (e.g. "AMD Radeon(TM) Graphics", "Intel UHD")
    // - DXGI UMA signal: WDDM local segment budget exceeds dedicated VRAM (shared system RAM)
    // - Small non-NVIDIA VRAM (< 3.5 GiB) with large shared memory or legacy WMI AdapterRAM
    const matchesIntegratedName = INTEGRATED_GPU_NAME_PATTERNS.some((re) =>
      re.test(name),
    );
    const hasUmaBudgetSignal =
      budgetBytes > 0 && budgetBytes > totalBytes * 1.25;
    const hasSmallNonNvidiaVram =
      rawVendor !== "NVIDIA" &&
      totalBytes < 3.5 * 1024 ** 3 &&
      (sharedBytes > totalBytes * 4 || sharedBytes === 0);

    const isIntegrated =
      rawVendor !== "NVIDIA" &&
      (matchesIntegratedName ||
        hasUmaBudgetSignal ||
        hasSmallNonNvidiaVram ||
        (isLegacyWmi && rawVendor === "Integrated"));

    const totalGb = Math.round((totalBytes / 1024 ** 3) * 100) / 100;
    let freeGb = totalGb;
    if (!isIntegrated && budgetBytes > 0) {
      const availBytes = Math.min(
        totalBytes,
        Math.max(0, budgetBytes - Math.max(0, usageBytes)),
      );
      freeGb = Math.round((availBytes / 1024 ** 3) * 100) / 100;
    } else if (isIntegrated && budgetBytes > 0 && budgetBytes < totalBytes) {
      freeGb = Math.round((budgetBytes / 1024 ** 3) * 100) / 100;
    }

    if (isIntegrated) {
      integrated.push({
        FreeGb: freeGb,
        Index: integrated.length,
        IsDiscrete: false,
        Name: name,
        TotalGb: totalGb,
        Vendor: "Integrated",
      });
    } else if (rawVendor === "NVIDIA") {
      nvidiaFallback.push({
        FreeGb: freeGb,
        Index: nvidiaFallback.length,
        IsDiscrete: true,
        Name: name,
        TotalGb: totalGb,
        Vendor: "NVIDIA",
      });
    } else {
      discreteNonNvidia.push({
        FreeGb: freeGb,
        Index: discreteNonNvidia.length,
        IsDiscrete: true,
        Name: name,
        TotalGb: totalGb,
        Vendor: rawVendor,
      });
    }
  }

  return { discreteNonNvidia, integrated, nvidiaFallback };
}

function queryWindowsGpuInventory(): {
  nvidiaFallback: GpuVramInfo[];
  discreteNonNvidia: GpuVramInfo[];
  integrated: GpuVramInfo[];
} {
  if (process.platform !== "win32") {
    return { discreteNonNvidia: [], integrated: [], nvidiaFallback: [] };
  }
  try {
    const out = execFileSync(
      "powershell",
      ["-NoProfile", "-Command", WINDOWS_GPU_QUERY_PS],
      {
        encoding: "utf8",
        stdio: ["ignore", "pipe", "ignore"],
        timeout: 8000,
      },
    ).trim();
    return parseWindowsGpuAdapters(out);
  } catch {
    return { discreteNonNvidia: [], integrated: [], nvidiaFallback: [] };
  }
}

export function getIntegratedGpuVramInfo(): GpuVramInfo[] {
  return queryWindowsGpuInventory().integrated;
}

export function getDiscreteNonNvidiaGpuVramInfo(): GpuVramInfo[] {
  return queryWindowsGpuInventory().discreteNonNvidia;
}

export function detectAllGpus(logPrefix = "ai"): DetectedGpuInventory {
  const nvidiaGpus = getNvidiaGpuVramInfo(logPrefix);
  const winInventory = queryWindowsGpuInventory();
  const baseNvidia =
    nvidiaGpus.length > 0 ? nvidiaGpus : winInventory.nvidiaFallback;
  const discreteGpus: GpuVramInfo[] = [
    ...baseNvidia,
    ...winInventory.discreteNonNvidia,
  ].map((gpu, idx) => ({
    ...gpu,
    Index: idx,
    IsDiscrete: true,
  }));
  const integratedGpus: GpuVramInfo[] = winInventory.integrated.map(
    (gpu, idx) => ({
      ...gpu,
      Index: idx,
      IsDiscrete: false,
    }),
  );
  return { discreteGpus, integratedGpus };
}

export function matchGpuBySelector(
  gpus: GpuVramInfo[],
  selector?: string,
): GpuVramInfo | null {
  const raw = String(selector || "").trim();
  if (!raw || gpus.length === 0) return null;
  const lower = raw.toLowerCase();

  if (/^\d+$/.test(lower)) {
    const idx = Number.parseInt(lower, 10);
    return gpus.find((g) => g.Index === idx) ?? gpus[idx] ?? null;
  }
  if (lower === "egpu") {
    return gpus.find((g) => g.IsDiscrete && g.Vendor !== "NVIDIA") ?? null;
  }
  if (lower === "igpu" || lower === "integrated") {
    return (
      gpus.find((g) => g.Vendor === "Integrated" || g.IsDiscrete === false) ??
      null
    );
  }
  if (lower === "nvidia" || lower === "amd" || lower === "intel") {
    return gpus.find((g) => g.Vendor.toLowerCase() === lower) ?? null;
  }
  return gpus.find((g) => g.Name.toLowerCase().includes(lower)) ?? null;
}

export function assignPrimaryAndSecondaryGpus(options: {
  discreteGpus: GpuVramInfo[];
  integratedGpus: GpuVramInfo[];
  env?: NodeJS.ProcessEnv;
}): {
  primaryGpu: GpuVramInfo | null;
  secondaryGpu: GpuVramInfo | null;
  integratedGpu: GpuVramInfo | null;
} {
  const { discreteGpus, integratedGpus, env = process.env } = options;
  const allGpus = [...discreteGpus, ...integratedGpus];
  const primarySelector =
    env.AI_PRIMARY_GPU?.trim() || env.AI_PREFERRED_GPU?.trim() || "";
  const secondarySelector = env.AI_SECONDARY_GPU?.trim() || "";

  const primaryGpu =
    matchGpuBySelector(allGpus, primarySelector) ?? discreteGpus[0] ?? null;
  const secondaryGpu =
    matchGpuBySelector(allGpus, secondarySelector) ??
    discreteGpus.find((g) => g !== primaryGpu) ??
    integratedGpus[0] ??
    null;
  const integratedGpu = integratedGpus[0] ?? null;

  return { integratedGpu, primaryGpu, secondaryGpu };
}

export function isSecondaryPeerMode(
  secondaryGpu: GpuVramInfo | null,
  env: NodeJS.ProcessEnv = process.env,
): boolean {
  const mode = (env.AI_SECONDARY_MODE || "auto").trim().toLowerCase();
  if (mode === "peer") return true;
  if (mode === "simple-only" || mode === "igpu") return false;
  return Boolean(
    secondaryGpu &&
      secondaryGpu.IsDiscrete === true &&
      secondaryGpu.TotalGb >= 8,
  );
}

export function selectRoutingTier(options: {
  tiers: RoutingTier[];
  primaryGpu: GpuVramInfo | null;
  integratedGpu: GpuVramInfo | null;
}): RoutingTier {
  const { tiers, primaryGpu, integratedGpu } = options;
  const gpuFreeGb = primaryGpu != null ? Number(primaryGpu.FreeGb) : -1.0;
  const igpuFreeGb = integratedGpu != null ? Number(integratedGpu.FreeGb) : 0.0;

  for (const tier of tiers) {
    if (tier.UseGpu) {
      if (primaryGpu == null) continue;
      if (gpuFreeGb >= Number(tier.MinFreeVramGb) && gpuFreeGb >= igpuFreeGb) {
        return tier;
      }
    } else {
      return tier;
    }
  }
  return tiers[tiers.length - 1];
}

const KNOWN_MOE_PARAMS_B: ReadonlyArray<[RegExp, number]> = [
  [/nemotron-labs-cascade-3-30b/i, 30],
  [/qwen3-coder-next/i, 80],
  [/glm-4\.7-flash/i, 30],
  [/nemotron-3(?:\.5)?-super/i, 120],
  [/nemotron-3\.5-lightning/i, 30],
  [/nemotron-3-nano/i, 30],
];

const KNOWN_MOE_WEIGHT_GB: ReadonlyArray<[RegExp, number]> = [
  [/nemotron-labs-cascade-3-30b.*(?:iq4_xs|iq4_nl|q4_0)/i, 18.2],
  [/nemotron-labs-cascade-3-30b.*iq3_m/i, 19.5],
  [/nemotron-labs-cascade-3-30b.*q4_k_s/i, 22.4],
  [/nemotron-labs-cascade-3-30b/i, 18.5],
  [/qwen3-coder-next/i, 48.0],
  [/qwen4:35b-a3b/i, 36.5],
  [/qwen3\.6:35b-a3b/i, 21.5],
  [/qwen3-coder:30b/i, 18.6],
  [/glm-4\.7-flash/i, 19.0],
  [/nemotron-3\.5-lightning/i, 20.0],
  [/nemotron-3-nano/i, 19.0],
  [/gemma4:26b/i, 17.0],
  [/gpt-oss:20b/i, 13.8],
  [/gemma4:12b/i, 8.0],
  [/gemma4:e4b/i, 6.6],
];

/**
 * Estimates total model parameter count (in billions) including untagged MoE models.
 */
export function estimateModelParamsB(modelName: string): number {
  const name = String(modelName || "");
  for (const [pattern, paramsB] of KNOWN_MOE_PARAMS_B) {
    if (pattern.test(name)) {
      return paramsB;
    }
  }
  const match = name.match(/:(\d+(?:\.\d+)?)b\b/i);
  if (match) {
    return Number.parseFloat(match[1]);
  }
  return 0;
}

/**
 * Estimates model weights in GB from exact /api/tags size_bytes (preferred), known MoE
 * footprints, or model tag parameter count.
 */
export function estimateModelVramGb(
  modelName: string,
  modelSizeBytes = 0,
): number {
  if (modelSizeBytes > 0) {
    return Math.round((modelSizeBytes / 1024 ** 3) * 100) / 100;
  }
  const name = String(modelName || "");
  for (const [pattern, weightGb] of KNOWN_MOE_WEIGHT_GB) {
    if (pattern.test(name)) {
      return weightGb;
    }
  }
  const match = name.match(/:(\d+(?:\.\d+)?)b\b/i);
  if (match) {
    const paramsB = Number.parseFloat(match[1]);
    // Typical Q4_K_M quantization is ~0.64 GB per billion parameters
    return Math.round(paramsB * 0.64 * 100) / 100;
  }
  return 5.0;
}

/**
 * Estimates KV cache VRAM per parallel slot (GB) for dense GQA transformers and
 * sparse/hybrid-attention MoE models.
 */
export function estimateKvCachePerSlotGb(
  modelName: string,
  numCtx = 8192,
  kvCacheType = "f16",
): number {
  const ctxFactor = Math.max(1024, Number(numCtx) || 8192) / 8192;
  const name = String(modelName || "");

  let fp16At8k: number;
  if (/nemotron-labs-cascade-3-30b/i.test(name)) {
    // Hybrid 23 Mamba-2 + 23 MoE + 6 Attention layers -> very compact KV cache
    fp16At8k = 0.35;
  } else if (/qwen4:35b-a3b/i.test(name)) {
    // Hybrid linear + sparse attention MoE
    fp16At8k = 0.6;
  } else if (/qwen3-coder-next/i.test(name)) {
    fp16At8k = 0.85;
  } else if (/gpt-oss:20b/i.test(name)) {
    fp16At8k = 0.45;
  } else if (/gemma4:26b/i.test(name)) {
    fp16At8k = 0.65;
  } else if (
    /qwen3-coder:30b|qwen3\.6:35b-a3b|qwen3\.5:35b|glm-4\.7-flash|nemotron-3|-a\d+(?:\.\d+)?b\b/i.test(
      name,
    )
  ) {
    fp16At8k = 0.75;
  } else {
    const match = name.match(/:(\d+(?:\.\d+)?)b\b/i);
    const paramsB = match ? Number.parseFloat(match[1]) : 7;

    // Baseline FP16 KV cache at 8192 ctx for Qwen2.5 GQA architectures:
    // 32B ~ 2.6 GB, 14B ~ 1.6 GB, 7B ~ 0.5 GB, 3B ~ 0.35 GB, 1.5B ~ 0.2 GB
    if (paramsB >= 28) fp16At8k = 2.6;
    else if (paramsB >= 12) fp16At8k = 1.6;
    else if (paramsB >= 6) fp16At8k = 0.5;
    else if (paramsB >= 2.5) fp16At8k = 0.35;
    else fp16At8k = 0.2;
  }

  const type = String(kvCacheType || "f16")
    .trim()
    .toLowerCase();
  const quantMultiplier = type === "q4_0" ? 0.35 : type === "q8_0" ? 0.55 : 1.0;

  return Math.round(fp16At8k * ctxFactor * quantMultiplier * 100) / 100;
}

/**
 * Computes VRAM-safe parallel slot count so concurrent requests stay in GPU VRAM
 * without spilling to system RAM.
 */
export function computeVramSafeConcurrency(
  options: {
    freeVramGb?: number;
    modelName?: string;
    modelSizeBytes?: number;
    numCtx?: number;
    useCpuOffload?: boolean;
    maxConcurrencyOverride?: number;
    envConcurrency?: string;
    ollamaNumParallel?: string;
    kvCacheType?: string;
    computeBufferGb?: number;
    maxSlotsCap?: number;
  } = {},
): ConcurrencyResult {
  const {
    freeVramGb = 0,
    modelName = "",
    modelSizeBytes = 0,
    numCtx = 8192,
    useCpuOffload = false,
    maxConcurrencyOverride = 0,
    envConcurrency = "",
    ollamaNumParallel = "",
    kvCacheType = "f16",
    computeBufferGb = 1.0,
    maxSlotsCap = 4,
  } = options;

  let explicit = Number(maxConcurrencyOverride) || 0;
  if (explicit <= 0 && envConcurrency) {
    const parsed = Number.parseInt(String(envConcurrency), 10);
    if (Number.isFinite(parsed) && parsed > 0) explicit = parsed;
  }
  if (explicit > 0) {
    return {
      concurrency: Math.max(1, explicit),
      kvPerSlotGb: estimateKvCachePerSlotGb(modelName, numCtx, kvCacheType),
      reason: "explicit override",
      weightsGb: estimateModelVramGb(modelName, modelSizeBytes),
    };
  }

  const weightsGb = estimateModelVramGb(modelName, modelSizeBytes);
  const kvPerSlotGb = estimateKvCachePerSlotGb(modelName, numCtx, kvCacheType);

  if (useCpuOffload || !Number.isFinite(freeVramGb) || freeVramGb <= 0) {
    return {
      concurrency: 1,
      kvPerSlotGb,
      reason: "CPU offload / no GPU VRAM",
      weightsGb,
    };
  }

  const availableForKvGb = freeVramGb - weightsGb - computeBufferGb;
  let slots =
    availableForKvGb > 0 ? Math.floor(availableForKvGb / kvPerSlotGb) : 1;
  slots = Math.max(1, Math.min(maxSlotsCap, slots));

  let reason = `VRAM budget (${freeVramGb.toFixed(1)}GB free - ${weightsGb.toFixed(1)}GB weights - ${computeBufferGb.toFixed(1)}GB buf / ${kvPerSlotGb.toFixed(2)}GB KV)`;

  if (ollamaNumParallel) {
    const serverParallel = Number.parseInt(String(ollamaNumParallel), 10);
    if (
      Number.isFinite(serverParallel) &&
      serverParallel > 0 &&
      slots > serverParallel
    ) {
      slots = serverParallel;
      reason += `, capped by OLLAMA_NUM_PARALLEL=${serverParallel}`;
    }
  }

  return { concurrency: slots, kvPerSlotGb, reason, weightsGb };
}

/**
 * Resolves the safe maximum parallel slot cap for an Ollama host.
 *
 * Defaults to 1 slot unless:
 * - it is the local host (remote peers stay at 1 slot),
 * - single-slot mega-context mode is not active,
 * - no other GPU/peer workers are sharing the run (multi-GPU/peer runs keep
 *   1 slot per physical GPU so hardware parallelism replaces single-GPU queue
 *   contention), AND
 * - `OLLAMA_NUM_PARALLEL` is explicitly set to a value > 1 so the client does
 *   not pile multiple concurrent HTTP requests into a 1-slot Ollama server.
 */
export function resolveHostMaxSlotsCap(options: {
  isLocalHost: boolean;
  preferSingleMegaSlot?: boolean;
  hasPeerWorkers?: boolean;
  ollamaNumParallel?: string;
  maxSlotsCap?: number;
}): { maxSlotsCap: number; reason: string } {
  const {
    isLocalHost,
    preferSingleMegaSlot = false,
    hasPeerWorkers = false,
    ollamaNumParallel = "",
    maxSlotsCap = 4,
  } = options;

  if (!isLocalHost) {
    return { maxSlotsCap: 1, reason: "remote host" };
  }
  if (preferSingleMegaSlot) {
    return { maxSlotsCap: 1, reason: "single mega-slot mode" };
  }
  if (hasPeerWorkers) {
    return { maxSlotsCap: 1, reason: "multi-GPU/peer mode (1 slot per GPU)" };
  }

  const parsedParallel = Number.parseInt(
    String(ollamaNumParallel || "").trim(),
    10,
  );
  if (Number.isFinite(parsedParallel) && parsedParallel > 1) {
    const cap = Math.max(1, Math.min(maxSlotsCap, parsedParallel));
    return {
      maxSlotsCap: cap,
      reason: `OLLAMA_NUM_PARALLEL=${parsedParallel}`,
    };
  }

  return {
    maxSlotsCap: 1,
    reason: "OLLAMA_NUM_PARALLEL not verified > 1",
  };
}

/**
 * Caps a host's slot count so it never claims more initial slots than leave
 * at least 1 batch for each other active GPU/peer sharing the same queue.
 */
export function computeFairHostSlotCount(options: {
  requestedSlots: number;
  totalBatches: number;
  otherActiveHostCount: number;
  sharesQueueWithPeers: boolean;
}): number {
  const base = Math.max(1, Math.floor(options.requestedSlots));
  const batches = Math.max(0, Math.floor(options.totalBatches));
  const peers = Math.max(0, Math.floor(options.otherActiveHostCount));
  if (batches === 0) return 1;
  if (!options.sharesQueueWithPeers || peers === 0) {
    return Math.max(1, Math.min(base, batches));
  }
  const maxWithoutStarvingPeers = Math.max(1, batches - peers);
  return Math.max(1, Math.min(base, maxWithoutStarvingPeers));
}

/**
 * Interleaves worker specs round-robin across GPU/peer groups by slot index
 * (Slot 1 of every GPU/peer before Slot 2 of any GPU/peer) so no single GPU
 * greedily drains the shared queue before other GPUs start.
 */
export function interleaveWorkerSpecsRoundRobin<T>(
  groups: ReadonlyArray<{ workers: ReadonlyArray<T> }>,
): T[] {
  const maxSlots = groups.reduce(
    (max, group) => Math.max(max, group.workers.length),
    0,
  );
  const interleaved: T[] = [];
  for (let slotIdx = 0; slotIdx < maxSlots; slotIdx++) {
    for (const group of groups) {
      if (slotIdx < group.workers.length) {
        interleaved.push(group.workers[slotIdx]);
      }
    }
  }
  return interleaved;
}

/**
 * Determines whether a file diff is "simple" enough to route to a secondary
 * Ollama queue (e.g. builtin AMD iGPU running a smaller model) in parallel with
 * the primary NVIDIA GPU.
 */
export function isSimpleFileForSecondary(
  fileDiff: FileDiff,
  maxSimpleChars = 3500,
): boolean {
  if (!fileDiff?.Path) return false;
  const category = getFileCategory(fileDiff.Path);
  const chars = (fileDiff.Diff || "").length;
  if (category === "Other") {
    return chars <= maxSimpleChars * 2;
  }
  if (category === "Tests") {
    return chars <= maxSimpleChars * 1.5;
  }
  // Small production diffs (e.g. one-liner tweaks, constants, prefab names)
  return chars <= Math.floor(maxSimpleChars * 0.5);
}

const modelsWithoutThinkSupport = new Set<string>();

export function isThinkingCapableModel(modelName: string): boolean {
  return /gemma4|nemotron|qwen3|qwen4|deepseek-r1|qwq|gpt-oss|glm-4/i.test(
    String(modelName || ""),
  );
}

export function resetModelsWithoutThinkSupportCache(): void {
  modelsWithoutThinkSupport.clear();
}

function shouldDisableThinkForModel(modelName: string): boolean {
  return (
    isThinkingCapableModel(modelName) &&
    !modelsWithoutThinkSupport.has(modelName)
  );
}

function isBatchTimeoutOrTransportError(err: unknown): boolean {
  if (!err) return false;
  const name = err instanceof Error ? err.name : "";
  const msg = err instanceof Error ? err.message : String(err);
  if (name === "AbortError" || name === "TimeoutError") return true;
  return /\b(?:aborted|HTTP\s+404|ECONNREFUSED|ECONNRESET|ETIMEDOUT|fetch failed|network)\b/i.test(
    msg,
  );
}

function isPureConnectionError(errMsg: string): boolean {
  return /\b(?:ECONNREFUSED|ECONNRESET|ETIMEDOUT|fetch failed|network|ENOTFOUND|EHOSTUNREACH)\b/i.test(
    errMsg,
  );
}

function isPureHttp500Only(errMsg: string): boolean {
  return /\bHTTP\s+5\d\d\b/i.test(errMsg) && !isPureConnectionError(errMsg);
}

export function selectFallbackModelForHost(
  installedModels: Array<{ name: string; size: number }>,
  failedModels: Set<string>,
  freeVramGb: number | null,
  _profile: RoutingProfile,
): string | null {
  const failedLower = new Set(
    Array.from(failedModels, (m) => m.trim().toLowerCase()),
  );
  const candidates = installedModels.filter(
    (m) => m.name && !failedLower.has(m.name.trim().toLowerCase()),
  );
  if (candidates.length === 0) return null;
  const preferredTiers = [
    "gemma4:12b",
    "qwen3.5:9b",
    "qwen4:35b-a3b",
    "qwen3.6:35b-a3b",
    "qwen2.5-coder:14b",
    "qwen2.5-coder:7b",
    "gemma4:26b",
    "qwen3:14b",
    "qwen3:8b",
  ];
  return selectPreferredOllamaModel({
    availableVramGb: freeVramGb,
    installedModels: candidates,
    preferredTiers,
  });
}

export function assignQueueDirectionsByModelQuality(
  specs: Array<{
    model: string;
    pullFromBack: boolean;
    queueLabel: string;
    sharesPrimaryQueue: boolean;
  }>,
): void {
  const shared = specs.filter((s) => s.sharesPrimaryQueue);
  if (shared.length < 2) return;
  const paramCounts = shared.map((s) => estimateModelParamsB(s.model));
  const maxParamsB = Math.max(...paramCounts);
  if (maxParamsB < 12) return;
  const hasGap = paramCounts.some((p) => p > 0 && p < maxParamsB * 0.75);
  if (!hasGap) return;

  for (let i = 0; i < shared.length; i += 1) {
    const paramsB = paramCounts[i];
    if (paramsB >= maxParamsB * 0.75) {
      shared[i].pullFromBack = false;
    } else if (paramsB > 0) {
      shared[i].pullFromBack = true;
    }
  }
}

export function isWeakAnalysisWorker(options: {
  env?: NodeJS.ProcessEnv;
  maxPeerParamsB: number;
  profile: RoutingProfile;
  workerParamsB: number;
}): boolean {
  const { env = process.env, maxPeerParamsB, profile, workerParamsB } = options;
  if (profile !== "Analysis") return false;
  if (env.AI_ALLOW_WEAK_ANALYSIS_PROD === "1") return false;
  if (maxPeerParamsB < 12) return false;
  return workerParamsB > 0 && workerParamsB <= 8;
}

async function fetchOllamaChat(
  url: string,
  payload: Record<string, unknown>,
  timeoutMs: number,
  options: {
    signal?: AbortSignal;
    fetchImpl?: typeof fetch;
    onProgress?: (progress: {
      tokens: number;
      elapsedSec: number;
      tokPerSec: number;
      filesEmitted: number;
      phase?: "thinking" | "generating";
    }) => void;
  } = {},
): Promise<Record<string, unknown>> {
  const { signal: externalSignal, fetchImpl = fetch, onProgress } = options;
  const modelKey = String(payload.model || "");
  if (!onProgress) {
    try {
      return await fetchJson(
        url,
        {
          body: JSON.stringify(payload),
          headers: { "Content-Type": "application/json; charset=utf-8" },
          method: "POST",
          signal: externalSignal,
        },
        timeoutMs,
        fetchImpl,
      );
    } catch (err) {
      const msg = err instanceof Error ? err.message : String(err);
      if (payload.think === false && /400/.test(msg) && /think/i.test(msg)) {
        if (modelKey) modelsWithoutThinkSupport.add(modelKey);
        const { think: _omit, ...withoutThink } = payload;
        return fetchJson(
          url,
          {
            body: JSON.stringify(withoutThink),
            headers: { "Content-Type": "application/json; charset=utf-8" },
            method: "POST",
            signal: externalSignal,
          },
          timeoutMs,
          fetchImpl,
        );
      }
      throw err;
    }
  }

  const controller = new AbortController();
  let timedOut = false;
  const timer = setTimeout(() => {
    timedOut = true;
    controller.abort();
  }, timeoutMs);
  const onExternalAbort = () => controller.abort();
  if (externalSignal) {
    if (externalSignal.aborted) controller.abort();
    else
      externalSignal.addEventListener("abort", onExternalAbort, { once: true });
  }

  try {
    let activePayload = payload;
    let resp = await fetchImpl(url, {
      body: JSON.stringify({ ...activePayload, stream: true }),
      headers: { "Content-Type": "application/json; charset=utf-8" },
      method: "POST",
      signal: controller.signal,
    });
    if (!resp.ok && activePayload.think === false && resp.status === 400) {
      const errBody = await resp.text().catch(() => "");
      if (/think/i.test(errBody)) {
        if (modelKey) modelsWithoutThinkSupport.add(modelKey);
        const { think: _omit, ...withoutThink } = activePayload;
        activePayload = withoutThink;
        resp = await fetchImpl(url, {
          body: JSON.stringify({ ...activePayload, stream: true }),
          headers: { "Content-Type": "application/json; charset=utf-8" },
          method: "POST",
          signal: controller.signal,
        });
      } else {
        throw new Error(
          `HTTP ${resp.status} ${resp.statusText}${errBody ? `: ${errBody.slice(0, 200)}` : ""}`,
        );
      }
    }
    if (!resp.ok) {
      if (resp.status === 400) {
        const errBody = await resp.text().catch(() => "");
        throw new Error(
          `HTTP ${resp.status} ${resp.statusText}${errBody ? `: ${errBody.slice(0, 200)}` : ""}`,
        );
      }
      throw new Error(`HTTP ${resp.status} ${resp.statusText}`);
    }
    if (!resp.body) {
      return (await resp.json()) as Record<string, unknown>;
    }

    const reader = resp.body.getReader();
    const decoder = new TextDecoder();
    let buffer = "";
    let fullContent = "";
    let tokenChunks = 0;
    let thinkingChunks = 0;
    let firstTokenMs = 0;
    let firstThinkMs = 0;
    let lastChunk: Record<string, unknown> = {};
    let lastEmitMs = 0;

    while (true) {
      const { done, value } = await reader.read();
      if (done) break;
      buffer += decoder.decode(value, { stream: true });
      const lines = buffer.split("\n");
      buffer = lines.pop() ?? "";
      for (const line of lines) {
        const trimmed = line.trim();
        if (!trimmed) continue;
        let obj: Record<string, unknown>;
        try {
          obj = JSON.parse(trimmed) as Record<string, unknown>;
        } catch {
          continue;
        }
        lastChunk = obj;
        const msgObj = obj.message as
          | { content?: string; thinking?: string }
          | undefined;
        if (msgObj?.content) {
          fullContent += msgObj.content;
          tokenChunks += 1;
          const now = Date.now();
          if (!firstTokenMs) firstTokenMs = now;
          if (now - lastEmitMs >= 250) {
            lastEmitMs = now;
            const genSec = Math.max(0.05, (now - firstTokenMs) / 1000);
            const filesEmitted = (fullContent.match(/"path"\s*:/g) || [])
              .length;
            onProgress({
              elapsedSec: genSec,
              filesEmitted,
              phase: "generating",
              tokens: tokenChunks,
              tokPerSec: tokenChunks / genSec,
            });
          }
        } else if (msgObj?.thinking) {
          thinkingChunks += 1;
          const now = Date.now();
          if (!firstThinkMs) firstThinkMs = now;
          if (now - lastEmitMs >= 250) {
            lastEmitMs = now;
            const thinkSec = Math.max(0.05, (now - firstThinkMs) / 1000);
            onProgress({
              elapsedSec: thinkSec,
              filesEmitted: 0,
              phase: "thinking",
              tokens: thinkingChunks,
              tokPerSec: thinkingChunks / thinkSec,
            });
          }
        }
      }
    }

    const tail = buffer.trim();
    if (tail) {
      try {
        const obj = JSON.parse(tail) as Record<string, unknown>;
        lastChunk = obj;
        const msgObj = obj.message as { content?: string } | undefined;
        if (msgObj?.content) {
          fullContent += msgObj.content;
        }
      } catch {
        // ignore trailing partial line
      }
    }

    return {
      ...lastChunk,
      message: { content: fullContent, role: "assistant" },
    };
  } catch (err) {
    if (timedOut) {
      throw Object.assign(
        new Error(
          `Request timed out after ${Math.round(timeoutMs / 1000)}s (aborted)`,
        ),
        { name: "AbortError" },
      );
    }
    throw err;
  } finally {
    clearTimeout(timer);
    if (externalSignal) {
      externalSignal.removeEventListener("abort", onExternalAbort);
    }
  }
}

async function fetchJson(
  url: string,
  options: RequestInit = {},
  timeoutMs = 5000,
  fetchImpl: typeof fetch = fetch,
): Promise<Record<string, unknown>> {
  const controller = new AbortController();
  let timedOut = false;
  const timer = setTimeout(() => {
    timedOut = true;
    controller.abort();
  }, timeoutMs);
  const externalSignal = options.signal;
  const onExternalAbort = () => controller.abort();
  if (externalSignal) {
    if (externalSignal.aborted) controller.abort();
    else
      externalSignal.addEventListener("abort", onExternalAbort, { once: true });
  }
  try {
    const resp = await fetchImpl(url, {
      ...options,
      signal: controller.signal,
    });
    if (!resp.ok) {
      if (resp.status === 400) {
        const errBody = await resp.text().catch(() => "");
        throw new Error(
          `HTTP ${resp.status} ${resp.statusText}${errBody ? `: ${errBody.slice(0, 200)}` : ""}`,
        );
      }
      throw new Error(`HTTP ${resp.status} ${resp.statusText}`);
    }
    return (await resp.json()) as Record<string, unknown>;
  } catch (err) {
    if (timedOut) {
      throw Object.assign(
        new Error(
          `Request timed out after ${Math.round(timeoutMs / 1000)}s (aborted)`,
        ),
        { name: "AbortError" },
      );
    }
    throw err;
  } finally {
    clearTimeout(timer);
    if (externalSignal) {
      externalSignal.removeEventListener("abort", onExternalAbort);
    }
  }
}

export async function getEffectiveFreeVramGb(
  primaryGpu: GpuVramInfo | null,
  ollamaHost: string,
  logPrefix = "ai",
  fetchImpl: typeof fetch = fetch,
): Promise<GpuVramInfo | null> {
  if (!primaryGpu) return null;
  try {
    const psResp = await fetchJson(
      `${ollamaHost}/api/ps`,
      { method: "GET" },
      3000,
      fetchImpl,
    );
    let ollamaVramBytes = 0;
    const models = Array.isArray(psResp?.models)
      ? (psResp.models as Array<Record<string, unknown>>)
      : [];
    for (const m of models) {
      if (m.size_vram != null) {
        ollamaVramBytes += Number(m.size_vram);
      }
    }
    if (ollamaVramBytes > 0) {
      const ollamaVramGb =
        Math.round((ollamaVramBytes / 1024 ** 3) * 100) / 100;
      const effectiveFreeGb = Math.min(
        primaryGpu.TotalGb,
        Math.round((primaryGpu.FreeGb + ollamaVramGb) * 100) / 100,
      );
      process.stderr.write(
        `[${logPrefix}] Ollama already holds ${ollamaVramGb} GB VRAM; effective free VRAM: ${effectiveFreeGb} GB\n`,
      );
      return { ...primaryGpu, FreeGb: effectiveFreeGb };
    }
  } catch {
    // Ignore /api/ps errors; fall back to raw nvidia-smi FreeGb
  }
  return primaryGpu;
}

const HIGH_TIER_FALLBACK_PATTERNS: readonly RegExp[] = [
  /^qwen4(?::|$)/i,
  /nemotron-labs-cascade-3/i,
  /qwen3-coder-next/i,
  /^qwen3\.6(?::|$)/i,
  /qwen3-coder/i,
  /glm-4\.7-flash/i,
  /nemotron-3/i,
  /gemma4:26b/i,
  /qwen3\.5:(35b|27b)/i,
  /^qwen3\.8(?::|$)/i,
  /gemma4:12b/i,
  /qwen3\.5:9b/i,
  /devstral-small-2/i,
  /^gpt-oss(?::|$)/i,
  /deepseek-r1.*:(32b|14b)/i,
  /qwen3.*:(32b|30b|14b)/i,
  /qwen.*coder.*:(32b|30b|14b)/i,
  /qwen.*coder.*:(7b|3b)/i,
];

const COMPACT_TIER_FALLBACK_PATTERNS: readonly RegExp[] = [
  /qwen3\.5:(9b|4b)/i,
  /gemma4:(12b|e4b)/i,
  /qwen3:(8b|4b)/i,
  /qwen.*coder.*:(7b|3b|1\.5b)/i,
];

const HIGH_TIER_NAMES = new Set(["Flagship", "Ultra", "High24", "High"]);

async function resolveOllamaModel(options: {
  ollamaHost: string;
  desiredModel: string;
  preferredModels?: readonly string[];
  profile: RoutingProfile;
  useCpuOffload: boolean;
  tierName: string;
  freeVramGb?: number | null;
  logPrefix: string;
  fetchImpl?: typeof fetch;
}): Promise<{ model: string; sizeBytes: number }> {
  const {
    ollamaHost,
    desiredModel,
    preferredModels = [],
    profile,
    useCpuOffload,
    tierName,
    freeVramGb = null,
    logPrefix,
    fetchImpl = fetch,
  } = options;
  const tagsResp = await fetchJson(
    `${ollamaHost}/api/tags`,
    { method: "GET" },
    5000,
    fetchImpl,
  );
  const models = Array.isArray(tagsResp?.models)
    ? (tagsResp.models as Array<{ name: string; size?: number }>)
    : [];
  const availableNames = models.map((m) => m.name);

  let resolved = desiredModel;
  if (availableNames.length > 0 && !availableNames.includes(resolved)) {
    let candidateModels = models;
    if (!useCpuOffload && freeVramGb != null && freeVramGb > 0) {
      // Reserve realistic KV cache + compute buffer headroom so fallback models
      // never spill into Shared GPU memory (system RAM) on 16GB display GPUs.
      const budgetGb = Math.max(1, freeVramGb - 2.5);
      const fitting = models.filter((m) => {
        const weightGb = estimateModelVramGb(m.name, Number(m.size || 0));
        // Multimodal gemma4:12b loads vision encoder + larger KV cache (~11+ GB active).
        const effectiveGb = /gemma4:12b/i.test(m.name)
          ? Math.max(weightGb, 11.0)
          : weightGb;
        return effectiveGb <= budgetGb;
      });
      if (fitting.length > 0) {
        candidateModels = fitting;
      }
    }
    const candidateNames = candidateModels.map((m) => m.name);

    let fallback: string | undefined;
    for (const pref of preferredModels) {
      const exact = candidateNames.find(
        (n) => n.toLowerCase() === pref.toLowerCase(),
      );
      if (exact) {
        fallback = exact;
        break;
      }
    }

    if (!fallback && profile === "Translation") {
      const nonCoder = candidateNames.filter(
        (n) => !n.toLowerCase().includes("coder"),
      );
      const pool = nonCoder.length > 0 ? nonCoder : candidateNames;
      for (const tierModel of DEFAULT_TRANSLATION_MODEL_TIERS) {
        const match = pool.find(
          (n) => n.toLowerCase() === tierModel.toLowerCase(),
        );
        if (match) {
          fallback = match;
          break;
        }
      }
      if (!fallback) {
        fallback = pool[0];
      }
    } else if (!fallback && (useCpuOffload || !HIGH_TIER_NAMES.has(tierName))) {
      for (const pattern of COMPACT_TIER_FALLBACK_PATTERNS) {
        fallback = candidateNames.find((n) => pattern.test(n));
        if (fallback) break;
      }
    } else if (!fallback) {
      for (const pattern of HIGH_TIER_FALLBACK_PATTERNS) {
        fallback = candidateNames.find((n) => pattern.test(n));
        if (fallback) break;
      }
    }

    if (!fallback) {
      fallback =
        candidateNames.find((n) => /qwen.*coder/i.test(n)) ?? candidateNames[0];
    }
    if (fallback) {
      process.stderr.write(
        `[${logPrefix}] Model '${resolved}' not found; using '${fallback}'.\n`,
      );
      resolved = fallback;
    }
  }

  const matched = models.find((m) => m.name === resolved);
  return {
    model: resolved,
    sizeBytes: matched?.size ? Number(matched.size) : 0,
  };
}

function formatGpuTargetLabel(
  gpu: GpuVramInfo | null,
  useCpuOffload: boolean,
  hostLabel?: string,
): string {
  const base = useCpuOffload
    ? "CPU/iGPU fallback (num_gpu=0)"
    : gpu
      ? gpu.Index >= 0
        ? gpu.Name
        : gpu.Name
      : "Default GPU";
  return hostLabel ? `${base} @ ${hostLabel}` : base;
}

function logDetectedGpus(
  logPrefix: string,
  discreteGpus: GpuVramInfo[],
  integratedGpus: GpuVramInfo[],
): void {
  for (const gpu of discreteGpus) {
    process.stderr.write(
      `[${logPrefix}] GPU ${gpu.Index} (${gpu.Name}, ${gpu.Vendor}): ${gpu.FreeGb.toFixed(2)} GB available / ${gpu.TotalGb.toFixed(2)} GB total\n`,
    );
  }
  for (const igpu of integratedGpus) {
    process.stderr.write(
      `[${logPrefix}] iGPU ${igpu.Index} (${igpu.Name}): ${igpu.FreeGb.toFixed(2)} GB available / ${igpu.TotalGb.toFixed(2)} GB total\n`,
    );
  }
}

export function resolveAdaptiveNumCtx(options: {
  baseNumCtx: number;
  freeVramGb: number | null;
  modelName: string;
  numCtxOverride: number;
  promptChars: number;
  tierName: string;
  useCpuOffload: boolean;
}): number {
  const {
    baseNumCtx,
    freeVramGb,
    modelName,
    numCtxOverride,
    promptChars,
    useCpuOffload,
  } = options;
  if (numCtxOverride > 0) return numCtxOverride;
  if (useCpuOffload || freeVramGb == null || freeVramGb <= 0) {
    return baseNumCtx;
  }
  const neededTokens = Math.ceil(promptChars / 3.5) + 2500;
  if (neededTokens <= baseNumCtx) return baseNumCtx;

  const candidates =
    freeVramGb >= 46 ? [65536, 32768] : freeVramGb >= 22 ? [32768] : [];
  if (candidates.length === 0) return baseNumCtx;

  const weightsGb = estimateModelVramGb(modelName);
  const fitting = candidates
    .filter((ctx) => {
      const kvGb = estimateKvCachePerSlotGb(modelName, ctx, "f16");
      return weightsGb + kvGb + 1.5 <= freeVramGb;
    })
    .sort((a, b) => a - b);

  if (fitting.length === 0) return baseNumCtx;
  const smallestEnough = fitting.find((ctx) => ctx >= neededTokens);
  const chosen = smallestEnough ?? fitting[fitting.length - 1];
  return Math.max(baseNumCtx, chosen);
}

export async function invokeTieredChat(options: {
  systemPrompt: string;
  userPrompt: string;
  jsonSchema?: Record<string, unknown> | null;
  temperature?: number;
  timeoutSec?: number;
  modelOverride?: string;
  tiersFile?: string;
  profile?: RoutingProfile;
  logPrefix?: string;
  taskDescription?: string;
  keepAlive?: string | number;
  numCtxOverride?: number;
  verboseLog?: boolean;
  env?: NodeJS.ProcessEnv;
  fetchImpl?: typeof fetch;
  primaryGpuOverride?: GpuVramInfo | null;
  secondaryGpuOverride?: GpuVramInfo | null;
  preferSecondaryHost?: boolean;
  quietDiscovery?: boolean;
  remoteConfigPath?: string;
  disableThink?: boolean;
}): Promise<TieredChatResult> {
  const {
    systemPrompt,
    userPrompt,
    jsonSchema = null,
    temperature = 0.2,
    timeoutSec = 120,
    modelOverride = "",
    tiersFile = "",
    profile = "Commit",
    logPrefix = "ai",
    taskDescription = "Generating response",
    keepAlive = 0,
    numCtxOverride = 0,
    verboseLog = false,
    env = process.env,
    fetchImpl = fetch,
    primaryGpuOverride = undefined,
    secondaryGpuOverride = undefined,
    preferSecondaryHost = false,
    quietDiscovery = false,
    remoteConfigPath = undefined,
    disableThink = false,
  } = options;

  const primaryHost = await resolvePrimaryOllamaHost({ env, fetchImpl });
  const routingTiers = getRoutingTiers({ env, logPrefix, profile, tiersFile });

  let discreteGpus: GpuVramInfo[];
  let integratedGpus: GpuVramInfo[];
  if (primaryGpuOverride !== undefined || secondaryGpuOverride !== undefined) {
    discreteGpus = [primaryGpuOverride, secondaryGpuOverride].filter(
      (g): g is GpuVramInfo => Boolean(g),
    );
    integratedGpus = [];
  } else {
    const detected = detectAllGpus(logPrefix);
    discreteGpus = detected.discreteGpus;
    integratedGpus = detected.integratedGpus;
  }

  const assigned =
    primaryGpuOverride !== undefined || secondaryGpuOverride !== undefined
      ? {
          integratedGpu: null,
          primaryGpu: primaryGpuOverride ?? null,
          secondaryGpu: secondaryGpuOverride ?? null,
        }
      : assignPrimaryAndSecondaryGpus({ discreteGpus, env, integratedGpus });

  const primaryHostMatch = /^https?:\/\/([^:/]+)/i.exec(primaryHost);
  const primaryIsLocalHost =
    primaryGpuOverride !== undefined ||
    !primaryHostMatch ||
    isLocalOllamaHostname(primaryHostMatch[1], getLocalLanIpv4s());

  const remotePrimaryMeta = primaryIsLocalHost
    ? null
    : lookupInventoryEndpointByUrl(primaryHost, remoteConfigPath);
  const integratedGpu = primaryIsLocalHost ? assigned.integratedGpu : null;
  const primaryGpu = primaryIsLocalHost
    ? await getEffectiveFreeVramGb(
        assigned.primaryGpu,
        primaryHost,
        logPrefix,
        fetchImpl,
      )
    : {
        FreeGb: remotePrimaryMeta?.vramGb ?? 48,
        Index: -1,
        IsDiscrete: true,
        Name: remotePrimaryMeta?.gpu
          ? `${remotePrimaryMeta.gpu} [${remotePrimaryMeta.agentId}]`
          : (remotePrimaryMeta?.label ?? `Remote (${primaryHost})`),
        TotalGb: remotePrimaryMeta?.vramGb ?? 48,
        Vendor: "Integrated" as GpuVendor,
      };

  const secondaryHostInfo = await resolveSecondaryOllamaHost({
    discreteGpuCount: discreteGpus.length,
    env,
    fetchImpl,
    primaryHost,
  });
  const secondaryHost = secondaryHostInfo.host;
  let secondaryGpu: GpuVramInfo | null = assigned.secondaryGpu;
  if (secondaryHost && secondaryGpu) {
    secondaryGpu = await getEffectiveFreeVramGb(
      secondaryGpu,
      secondaryHost,
      `${logPrefix}:secondary`,
      fetchImpl,
    );
  }

  if (!quietDiscovery) {
    logDetectedGpus(logPrefix, discreteGpus, integratedGpus);
  }
  if (!quietDiscovery && secondaryHostInfo.autoDiscovered) {
    process.stderr.write(
      `[${logPrefix}] Auto-discovered secondary Ollama instance at ${secondaryHost}\n`,
    );
  } else if (
    !quietDiscovery &&
    discreteGpus.length >= 2 &&
    !secondaryHost &&
    !DISABLED_HOST_VALUES.has(
      (env.AI_SECONDARY_OLLAMA_HOST || "").trim().toLowerCase(),
    )
  ) {
    process.stderr.write(
      `[${logPrefix}] Tip: ${discreteGpus.length} discrete GPUs detected (${secondaryGpu?.Name ?? "secondary GPU"} idle); run '.\\mod.ps1 egpu' to start secondary Ollama on :11435 for dual-GPU mode.\n`,
    );
  }

  const primaryTier = selectRoutingTier({
    integratedGpu,
    primaryGpu,
    tiers: routingTiers,
  });

  interface ChatCandidate {
    host: string;
    gpu: GpuVramInfo | null;
    tier: RoutingTier;
    isSecondary: boolean;
    preferredModels?: readonly string[];
    isRemotePeer?: boolean;
  }

  const primaryCandidate: ChatCandidate = {
    gpu: primaryGpu,
    host: primaryHost,
    isSecondary: false,
    tier: primaryTier,
  };

  const candidates: ChatCandidate[] = [primaryCandidate];
  if (secondaryHost) {
    const secondaryTier = selectRoutingTier({
      integratedGpu,
      primaryGpu: secondaryGpu,
      tiers: routingTiers,
    });
    const secondaryCandidate: ChatCandidate = {
      gpu: secondaryGpu,
      host: secondaryHost,
      isSecondary: true,
      tier: secondaryTier,
    };

    const preferSecondaryByEnv =
      env.AI_PREFER_SECONDARY === "1" ||
      env.AI_PREFER_SECONDARY?.toLowerCase() === "true";
    const primaryTierIdx = routingTiers.indexOf(primaryTier);
    const secondaryTierIdx = routingTiers.indexOf(secondaryTier);
    const secondaryHasBetterTier =
      secondaryGpu != null &&
      secondaryTier.UseGpu &&
      (!primaryTier.UseGpu ||
        (secondaryTierIdx >= 0 &&
          primaryTierIdx >= 0 &&
          secondaryTierIdx < primaryTierIdx));

    const utilDelegation = evaluateGpuUtilizationDelegation({
      env,
      primaryUtilPct: primaryGpu?.UtilizationPct,
      secondaryUtilPct: secondaryGpu?.UtilizationPct,
    });
    const preferSecondaryByUtil =
      secondaryGpu != null &&
      secondaryTier.UseGpu &&
      utilDelegation.delegateToSecondary;

    if (
      preferSecondaryHost ||
      preferSecondaryByEnv ||
      secondaryHasBetterTier ||
      preferSecondaryByUtil
    ) {
      candidates.unshift(secondaryCandidate);
      if (
        !quietDiscovery &&
        preferSecondaryByUtil &&
        !preferSecondaryHost &&
        !preferSecondaryByEnv
      ) {
        process.stderr.write(
          `[${logPrefix}] Delegating to idle secondary ${formatGpuTargetLabel(secondaryGpu, false)} at ${secondaryHost} (${utilDelegation.reason})\n`,
        );
      } else if (
        !quietDiscovery &&
        secondaryHasBetterTier &&
        !preferSecondaryHost &&
        !preferSecondaryByEnv
      ) {
        process.stderr.write(
          `[${logPrefix}] Preferring secondary ${formatGpuTargetLabel(secondaryGpu, false)} at ${secondaryHost} (${secondaryGpu?.FreeGb.toFixed(2)} GB free -> ${secondaryTier.Name} tier vs primary ${primaryTier.Name})\n`,
        );
      }
    } else {
      candidates.push(secondaryCandidate);
    }
  }

  const shouldDiscoverRemotePeers =
    primaryGpuOverride === undefined &&
    secondaryGpuOverride === undefined &&
    (Boolean(remoteConfigPath) || !(env.VITEST || process.env.VITEST));
  if (shouldDiscoverRemotePeers) {
    const remotePeers = await discoverRemoteOllamaPeers({
      configPath: remoteConfigPath,
      env,
      fetchImpl,
      knownUrls: [primaryHost, secondaryHost],
      logPrefix,
    });
    const bestLocalIdx = candidates.reduce((bestIdx, cand) => {
      const idx = routingTiers.indexOf(cand.tier);
      return cand.tier.UseGpu && idx >= 0 && idx < bestIdx ? idx : bestIdx;
    }, routingTiers.length);

    for (const peer of remotePeers) {
      const peerVramGb = peer.vramGb ?? 0;
      const peerGpu: GpuVramInfo | null =
        peerVramGb > 0
          ? {
              FreeGb: peerVramGb,
              Index: -1,
              IsDiscrete: true,
              Name: peer.gpu ? `${peer.gpu} [${peer.id}]` : peer.label,
              TotalGb: peerVramGb,
              Vendor: peer.unifiedMemory ? "Integrated" : "NVIDIA",
            }
          : null;
      const peerTier = peerGpu
        ? selectRoutingTier({
            integratedGpu: null,
            primaryGpu: peerGpu,
            tiers: routingTiers,
          })
        : primaryTier;
      const peerPrefs = [
        peer.configuredModel,
        ...(peer.preferredModels ?? []),
      ].filter((m): m is string => Boolean(m));
      const peerCandidate: ChatCandidate = {
        gpu: peerGpu,
        host: peer.url,
        isRemotePeer: true,
        isSecondary: true,
        preferredModels: peerPrefs,
        tier: peerTier,
      };
      const peerTierIdx = routingTiers.indexOf(peerTier);
      const promoteRemotePeer =
        (profile === "Analysis" || profile === "Commit") &&
        (peerTier.Name === "Flagship" || peerTier.Name === "Ultra") &&
        peerTierIdx >= 0 &&
        peerTierIdx < bestLocalIdx;
      if (promoteRemotePeer) {
        candidates.unshift(peerCandidate);
        if (!quietDiscovery) {
          process.stderr.write(
            `[${logPrefix}] Preferring LAN peer ${peer.id} (${peer.url}, ${peerTier.Name} tier) for ${profile}\n`,
          );
        }
      } else {
        candidates.push(peerCandidate);
      }
    }
  }

  let activeCandidate = candidates[0];
  let model = modelOverride.trim() || activeCandidate.tier.Model;
  let lastResolveError = "";
  let resolvedOk = false;

  for (const candidate of candidates) {
    const candidateUseCpu = !candidate.tier.UseGpu;
    const candidateDesiredModel =
      modelOverride.trim() ||
      (candidate.isRemotePeer && candidate.preferredModels?.[0]
        ? candidate.preferredModels[0]
        : "") ||
      (candidate.isSecondary && !candidate.isRemotePeer
        ? env.AI_SECONDARY_MODEL?.trim()
        : "") ||
      candidate.tier.Model;
    try {
      const resolved = await resolveOllamaModel({
        desiredModel: candidateDesiredModel,
        fetchImpl,
        freeVramGb: candidate.gpu?.FreeGb ?? null,
        logPrefix: candidate.isSecondary ? `${logPrefix}:secondary` : logPrefix,
        ollamaHost: candidate.host,
        preferredModels: candidate.preferredModels,
        profile,
        tierName: candidate.tier.Name,
        useCpuOffload: candidateUseCpu,
      });
      activeCandidate = candidate;
      model = resolved.model;
      resolvedOk = true;
      break;
    } catch (err) {
      lastResolveError = err instanceof Error ? err.message : String(err);
      if (candidates.length > 1) {
        process.stderr.write(
          `[${logPrefix}] Note: Ollama at ${candidate.host} not reachable (${lastResolveError}); trying next host.\n`,
        );
      }
    }
  }

  const ollamaHost = activeCandidate.host;
  const selectedTier = activeCandidate.tier;
  const useCpuOffload = !selectedTier.UseGpu;
  const promptChars = systemPrompt.length + userPrompt.length;
  const numCtx = resolveAdaptiveNumCtx({
    baseNumCtx: selectedTier.NumCtx,
    freeVramGb: activeCandidate.gpu?.FreeGb ?? null,
    modelName: model,
    numCtxOverride,
    promptChars,
    tierName: selectedTier.Name,
    useCpuOffload,
  });
  const selectedTarget = formatGpuTargetLabel(
    activeCandidate.gpu,
    useCpuOffload,
    activeCandidate.isSecondary ? ollamaHost : undefined,
  );
  if (numCtxOverride <= 0 && numCtx > selectedTier.NumCtx) {
    process.stderr.write(
      `[${logPrefix}] Scaling num_ctx ${selectedTier.NumCtx} -> ${numCtx} for large prompt (${promptChars} chars) on ${selectedTarget}\n`,
    );
  }

  if (!resolvedOk) {
    return {
      Content: "",
      Error: `Ollama not reachable at ${ollamaHost} (${lastResolveError})`,
      Model: model,
      RawContent: "",
      Success: false,
      Target: selectedTarget,
      Tier: selectedTier.Name,
    };
  }

  if (!quietDiscovery) {
    process.stderr.write(
      `[${logPrefix}] Selected tier: ${selectedTier.Name} | Target: ${selectedTarget} | Model: ${model}\n`,
    );
  }
  appendAiRunLog(
    {
      details: {
        host: ollamaHost,
        model,
        num_ctx: numCtx,
        target: selectedTarget,
        task: taskDescription,
        tier: selectedTier.Name,
      },
      event: "chat:start",
      logPrefix,
    },
    { env },
  );

  const ollamaOptions = {
    num_ctx: numCtx,
    num_gpu: useCpuOffload ? 0 : 999,
    temperature,
  };

  const payload: Record<string, unknown> = {
    keep_alive: keepAlive,
    messages: [
      { content: systemPrompt, role: "system" },
      { content: userPrompt, role: "user" },
    ],
    model,
    options: ollamaOptions,
    stream: false,
  };
  if (jsonSchema != null) {
    payload.format = jsonSchema;
  }
  if (disableThink && shouldDisableThinkForModel(model)) {
    payload.think = false;
  }

  const startMs = Date.now();
  if (verboseLog) {
    writeAiStderr(
      `[${logPrefix}][verbose] Request: model=${model} num_ctx=${numCtx} num_gpu=${ollamaOptions.num_gpu} keep_alive=${keepAlive} sys_chars=${systemPrompt.length} user_chars=${userPrompt.length}`,
      "DarkGray",
    );
  }
  const timeStr = () => new Date().toTimeString().slice(0, 8);
  const useListr = shouldUseListrUi(env);

  let response: Record<string, unknown> = {};
  if (useListr) {
    let chatError: unknown = null;
    let chatAborted = false;
    const listr = new Listr(
      [
        {
          task: async (_ctx, task) => {
            let liveStatus = "prefilling prompt...";
            const tick = setInterval(() => {
              const sec = Math.round((Date.now() - startMs) / 1000);
              task.title = `[${selectedTarget} | ${model}] ${taskDescription} — ${liveStatus} (${sec}s)`;
            }, 500);
            if (typeof tick.unref === "function") tick.unref();
            try {
              response = await fetchOllamaChat(
                `${ollamaHost}/api/chat`,
                payload,
                timeoutSec * 1000,
                {
                  fetchImpl,
                  onProgress: ({ phase, tokens, tokPerSec }) => {
                    liveStatus =
                      phase === "thinking"
                        ? `thinking: ${tokens} tok @ ${tokPerSec.toFixed(1)} tok/s`
                        : `generating ${tokens} tok (${tokPerSec.toFixed(1)} tok/s)`;
                  },
                  signal: task.signal,
                },
              );
              const elapsedSec = (Date.now() - startMs) / 1000;
              const eTok = Number(response?.eval_count || 0);
              const eDurSec = Number(response?.eval_duration || 0) / 1e9;
              const tpsTag =
                eDurSec > 0 ? ` (${(eTok / eDurSec).toFixed(1)} tok/s)` : "";
              task.title = `[${selectedTarget} | ${model}] Completed '${taskDescription}' in ${elapsedSec.toFixed(2)}s${tpsTag}`;
            } catch (err) {
              chatError = err;
              chatAborted = Boolean(task.signal?.aborted);
              throw err;
            } finally {
              clearInterval(tick);
            }
          },
          title: `[${selectedTarget} | ${model}] ${taskDescription} — prefilling prompt...`,
        },
      ],
      {
        exitOnError: false,
        renderer: "default",
        rendererOptions: {
          logger: new ListrLogger({
            processOutput: new ProcessOutput(process.stderr, process.stderr),
          }),
        },
      },
    );
    await listr.run();
    if (chatError) {
      const msg =
        chatError instanceof Error ? chatError.message : String(chatError);
      const elapsedSec = (Date.now() - startMs) / 1000;
      const isAborted =
        chatAborted ||
        (chatError instanceof Error && chatError.name === "AbortError") ||
        /\baborted\b/i.test(msg);
      appendAiRunLog(
        {
          details: {
            elapsed_s: elapsedSec.toFixed(2),
            error: msg,
            host: ollamaHost,
            model,
            task: taskDescription,
            tier: selectedTier.Name,
          },
          event: isAborted ? "chat:cancelled" : "chat:error",
          logPrefix,
        },
        { env },
      );
      return {
        Content: "",
        Error: `Failed to generate response (${msg})`,
        Model: model,
        RawContent: "",
        Success: false,
        Target: selectedTarget,
        Tier: selectedTier.Name,
      };
    }
  } else {
    writeAiStderr(
      `[${logPrefix}] ${taskDescription} with ${model}... (start ${timeStr()})`,
      "Cyan",
    );

    const heartbeatIntervalMs = 10_000;
    const heartbeat = setInterval(() => {
      const elapsedSec = Math.round((Date.now() - startMs) / 1000);
      writeAiStderr(
        `[${logPrefix}] Still running '${taskDescription}' with ${model}... (${elapsedSec}s elapsed / ${timeoutSec}s timeout)`,
        "DarkGray",
      );
    }, heartbeatIntervalMs);
    if (typeof heartbeat.unref === "function") {
      heartbeat.unref();
    }

    try {
      response = await fetchJson(
        `${ollamaHost}/api/chat`,
        {
          body: JSON.stringify(payload),
          headers: { "Content-Type": "application/json; charset=utf-8" },
          method: "POST",
        },
        timeoutSec * 1000,
        fetchImpl,
      );
    } catch (err) {
      const msg = err instanceof Error ? err.message : String(err);
      const elapsedSec = (Date.now() - startMs) / 1000;
      const isAborted =
        (err instanceof Error && err.name === "AbortError") ||
        /\baborted\b/i.test(msg);
      appendAiRunLog(
        {
          details: {
            elapsed_s: elapsedSec.toFixed(2),
            error: msg,
            host: ollamaHost,
            model,
            task: taskDescription,
            tier: selectedTier.Name,
          },
          event: isAborted ? "chat:cancelled" : "chat:error",
          logPrefix,
        },
        { env },
      );
      process.stderr.write(
        `[${logPrefix}] Failed '${taskDescription}' after ${elapsedSec.toFixed(2)}s\n`,
      );
      return {
        Content: "",
        Error: `Failed to generate response (${msg})`,
        Model: model,
        RawContent: "",
        Success: false,
        Target: selectedTarget,
        Tier: selectedTier.Name,
      };
    } finally {
      clearInterval(heartbeat);
    }

    const elapsedSec = (Date.now() - startMs) / 1000;
    if (verboseLog && response) {
      const pTok = Number(response.prompt_eval_count || 0);
      const eTok = Number(response.eval_count || 0);
      const eDurSec = Number(response.eval_duration || 0) / 1e9;
      const lDurSec = Number(response.load_duration || 0) / 1e9;
      const tps = eDurSec > 0 ? (eTok / eDurSec).toFixed(1) : "n/a";
      writeAiStderr(
        `[${logPrefix}][verbose] Metrics: prompt_tokens=${pTok} eval_tokens=${eTok} speed=${tps} tok/s load=${lDurSec.toFixed(2)}s`,
        "Magenta",
      );
    }
    writeAiStderr(
      `[${logPrefix}] Completed '${taskDescription}' in ${elapsedSec.toFixed(2)}s (end ${timeStr()})`,
      "Green",
    );
  }

  const elapsedSec = (Date.now() - startMs) / 1000;
  const evalTok = Number(response?.eval_count || 0);
  const promptTok = Number(response?.prompt_eval_count || 0);
  const evalDurSec = Number(response?.eval_duration || 0) / 1e9;
  const tokPerSec = evalDurSec > 0 ? (evalTok / evalDurSec).toFixed(1) : "n/a";
  recordGpuRunStat(
    {
      diffChars: userPrompt.length,
      diffLines: userPrompt.split("\n").length,
      elapsedMs: Date.now() - startMs,
      evalTokens: evalTok,
      filesCount: 0,
      gpuName: activeCandidate.gpu?.Name ?? selectedTarget,
      gpuVendor: activeCandidate.gpu?.Vendor ?? "Unknown",
      host: ollamaHost,
      model,
      outcome: "completed",
      promptTokens: promptTok,
      taskKind: "chat",
      tokPerSec: evalDurSec > 0 ? evalTok / evalDurSec : 0,
    },
    { env },
  );
  appendAiRunLog(
    {
      details: {
        elapsed_s: elapsedSec.toFixed(2),
        eval_tok: evalTok || undefined,
        host: ollamaHost,
        model,
        prompt_tok: promptTok || undefined,
        target: selectedTarget,
        task: taskDescription,
        tier: selectedTier.Name,
        tok_s: tokPerSec,
      },
      event: "chat:done",
      logPrefix,
    },
    { env },
  );

  const messageObj = response?.message as { content?: string } | undefined;
  const rawContent = messageObj?.content ? String(messageObj.content) : "";
  let cleanContent = rawContent
    .replace(/<think>[\s\S]*?<\/think>/gi, "")
    .trim();
  if (jsonSchema != null) {
    const fence = cleanContent.match(/^```(?:json)?\s*([\s\S]*?)\s*```$/);
    if (fence) cleanContent = fence[1].trim();
  }

  return {
    Content: cleanContent,
    Error: "",
    Model: model,
    RawContent: rawContent,
    Success: true,
    Target: selectedTarget,
    Tier: selectedTier.Name,
  };
}

function extractAddedOrRemovedBody(
  chunk: string,
  kind: "added" | "deleted",
): string | null {
  const headerMarker =
    kind === "deleted" ? "deleted file mode " : "new file mode ";
  if (!chunk.includes(headerMarker)) return null;
  const lines = chunk.split("\n");
  const bodyLines: string[] = [];
  let inHunk = false;
  const prefix = kind === "deleted" ? "-" : "+";
  for (const line of lines) {
    if (line.startsWith("@@ ")) {
      inHunk = true;
      continue;
    }
    if (!inHunk) continue;
    if (line.startsWith(prefix)) {
      bodyLines.push(line.slice(1));
    } else if (line.startsWith("\\ No newline at end of file")) {
      bodyLines.push(line);
    } else if (line.length > 0) {
      return null;
    }
  }
  return bodyLines.length > 0 ? bodyLines.join("\n") : null;
}

export function compactPureMoveDiffs(diffText: string): string {
  if (!diffText?.trim()) return diffText;
  const normalized = diffText.replace(/\r\n/g, "\n");
  const parts = normalized
    .split(/(?=^diff --git )/m)
    .filter((p) => p.length > 0);
  if (parts.length === 0) return diffText;

  const deletedByBody = new Map<
    string,
    Array<{ index: number; path: string }>
  >();
  const addedEntries: Array<{ index: number; path: string; body: string }> = [];

  for (let i = 0; i < parts.length; i += 1) {
    const part = parts[i];
    if (!part.startsWith("diff --git ")) continue;
    const firstLine = part.split("\n", 1)[0];
    const m = firstLine.match(/^diff --git a\/(.+?) b\/(.+)$/);
    if (!m) continue;

    const deletedBody = extractAddedOrRemovedBody(part, "deleted");
    if (deletedBody !== null) {
      const list = deletedByBody.get(deletedBody) || [];
      list.push({ index: i, path: m[1].trim() });
      deletedByBody.set(deletedBody, list);
      continue;
    }

    const addedBody = extractAddedOrRemovedBody(part, "added");
    if (addedBody !== null) {
      addedEntries.push({ body: addedBody, index: i, path: m[2].trim() });
    }
  }

  const dropIndices = new Set<number>();
  const replacements = new Map<number, string>();

  for (const added of addedEntries) {
    const candidates = deletedByBody.get(added.body);
    if (!candidates || candidates.length === 0) continue;
    const matched = candidates.shift()!;
    dropIndices.add(matched.index);
    replacements.set(
      added.index,
      `diff --git a/${matched.path} b/${added.path}\nsimilarity index 100%\nrename from ${matched.path}\nrename to ${added.path}\n`,
    );
  }

  if (dropIndices.size === 0 && replacements.size === 0) {
    return diffText;
  }

  const out: string[] = [];
  for (let i = 0; i < parts.length; i += 1) {
    if (dropIndices.has(i)) continue;
    out.push(replacements.get(i) ?? parts[i]);
  }
  return out.join("");
}

export function parsePureMoveDiff(
  chunk: string,
): { fromPath: string; toPath: string } | null {
  if (!chunk || chunk.includes("\n@@ ") || chunk.startsWith("@@ ")) {
    return null;
  }
  const simMatch = chunk.match(/^similarity index 100%\s*$/m);
  const fromMatch = chunk.match(/^rename from (.+)$/m);
  const toMatch = chunk.match(/^rename to (.+)$/m);
  if (!simMatch || !fromMatch || !toMatch) {
    return null;
  }
  return {
    fromPath: fromMatch[1].trim(),
    toPath: toMatch[1].trim(),
  };
}

export function formatPureMoveGroupLines(
  moves: Array<{ fromPath: string; toPath: string }>,
): string[] {
  const groups = new Map<
    string,
    { fromDir: string; toDir: string; count: number; sample: string }
  >();
  for (const move of moves) {
    const fromDir = path.posix.dirname(move.fromPath.replaceAll("\\", "/"));
    const toDir = path.posix.dirname(move.toPath.replaceAll("\\", "/"));
    const key = `${fromDir} -> ${toDir}`;
    const existing = groups.get(key);
    if (existing) {
      existing.count += 1;
    } else {
      groups.set(key, {
        count: 1,
        fromDir,
        sample: `${move.fromPath} -> ${move.toPath}`,
        toDir,
      });
    }
  }
  return [...groups.values()].map((g) =>
    g.count === 1
      ? `- [refactor] Moved ${g.sample} (no content changes)`
      : `- [refactor] Moved ${g.count} files: ${g.fromDir} -> ${g.toDir} (no content changes)`,
  );
}

export function splitUnifiedDiffByFile(diffText: string): FileDiff[] {
  if (!diffText?.trim()) return [];
  const normalized = compactPureMoveDiffs(diffText).replace(/\r\n/g, "\n");
  const parts = normalized.split(/(?=^diff --git )/m);
  const files: FileDiff[] = [];
  for (const part of parts) {
    const trimmed = part.trim();
    if (!trimmed.startsWith("diff --git ")) continue;
    const firstLine = trimmed.split("\n", 1)[0];
    const m = firstLine.match(/^diff --git a\/(.+?) b\/(.+)$/);
    const filePath = m ? m[2].trim() : "unknown";
    files.push({ Diff: trimmed, Path: filePath });
  }
  return files;
}

const FILE_SYSTEM_PROMPT = `You are a senior software engineer summarizing the exact change in a SINGLE file diff.
Return ONLY valid JSON matching the schema.

Rules:
- analysis: brief 1-2 sentence step-by-step reasoning identifying what specific behavior, bug, or feature this diff actually changes (think before categorizing).
- change_type: one of feat, fix, refactor, test, docs, config, chore.
  - Use "fix" for bug fixes, broken triggers/combos, nil/crash guards, or correcting wrong behavior.
  - Use "feat" ONLY for genuinely new user-facing capabilities or options.
- user_impact: plain-language description of what players/users notice or can now do because of this file's change, or empty string "" if internal/test/refactor only.
- summary: 1-2 concise, concrete sentences explaining what actually changed in this file. NEVER use vague filler like "enhanced handling", "improved logic", or "various updates".
- risk_level: one of "None", "Low", "Medium", "High". Use "None" or "Low" for routine/safe/test/docs changes; reserve "Medium" and "High" ONLY for concrete, actionable risks (breaking config/schema changes, crash/nil deref, security/injection, data loss, serious regression, perf bottleneck).
- risk_area: if risk_level is Medium or High, name the specific function/block/line range from the diff (e.g. "StopAudioComponent (@@ -140,6 +145,12 @@)"); otherwise empty string "".
- risk: if risk_level is Medium or High, concise description of the concrete risk; otherwise empty string "". Do NOT invent risks.`;

const FILE_SCHEMA = {
  properties: {
    analysis: { type: "string" },
    change_type: {
      enum: ["feat", "fix", "refactor", "test", "docs", "config", "chore"],
      type: "string",
    },
    risk: { type: "string" },
    risk_area: { type: "string" },
    risk_level: { enum: ["None", "Low", "Medium", "High"], type: "string" },
    summary: { type: "string" },
    user_impact: { type: "string" },
  },
  required: [
    "analysis",
    "change_type",
    "user_impact",
    "summary",
    "risk_level",
    "risk_area",
    "risk",
  ],
  type: "object",
};

interface SingleFileSummaryResult {
  Entry: FileSummaryEntry;
  Line: string;
  RiskLevel: string;
  RiskArea: string;
  RiskText: string;
  ElapsedSec: number;
  PromptTokens: number;
  EvalTokens: number;
  TokensPerSec: string;
  ErrorMessage?: string;
}

const ALLOWED_CONNECTION_TYPES = new Set<CrossFileConnectionType>([
  "api_contract",
  "data_zdo",
  "prefab_registry",
  "config_sync",
  "test_coverage",
  "build_tooling",
  "other",
]);

function normalizeConnectionType(raw: unknown): CrossFileConnectionType {
  const val = String(raw || "other")
    .trim()
    .toLowerCase() as CrossFileConnectionType;
  return ALLOWED_CONNECTION_TYPES.has(val) ? val : "other";
}

function normalizeRiskLevel(raw: unknown): "None" | "Low" | "Medium" | "High" {
  const val = String(raw || "None").trim();
  if (val === "High" || val === "Medium" || val === "Low" || val === "None") {
    return val;
  }
  return "None";
}

function formatSingleFileSummaryEntry(
  filePath: string,
  parsed: Record<string, unknown>,
): FileSummaryEntry {
  const ctype = parsed.change_type
    ? String(parsed.change_type).trim().toLowerCase()
    : "chore";
  const fsum = parsed.summary
    ? String(parsed.summary).replace(/\r?\n/g, " ").trim()
    : "";
  const uimp = parsed.user_impact
    ? String(parsed.user_impact).replace(/\r?\n/g, " ").trim()
    : "";
  const friskLevel = normalizeRiskLevel(parsed.risk_level);
  const friskArea = parsed.risk_area
    ? String(parsed.risk_area).replace(/\r?\n/g, " ").trim()
    : "";
  const frisk = parsed.risk
    ? String(parsed.risk).replace(/\r?\n/g, " ").trim()
    : "";

  let line = `- \`${filePath}\` [${ctype}]: ${fsum}`;
  if (uimp) line += ` | User impact: ${uimp}`;
  if ((friskLevel === "Medium" || friskLevel === "High") && frisk) {
    const areaTag = friskArea ? ` [${friskArea}]` : "";
    line += ` | Risk (${friskLevel})${areaTag}: ${frisk}`;
  }

  return {
    ChangeType: ctype,
    Line: line,
    Path: filePath,
    RiskArea: friskArea,
    RiskLevel: friskLevel,
    RiskText: frisk,
    Summary: fsum,
    UserImpact: uimp,
  };
}

function parseCleanJsonObject(raw: string): Record<string, unknown> {
  let clean = raw.replace(/<think>[\s\S]*?<\/think>/gi, "").trim();
  const fence = clean.match(/^```(?:json)?\s*([\s\S]*?)\s*```$/);
  if (fence) clean = fence[1].trim();
  try {
    return JSON.parse(clean) as Record<string, unknown>;
  } catch (err) {
    const start = clean.indexOf("{");
    const end = clean.lastIndexOf("}");
    if (start >= 0 && end > start) {
      return JSON.parse(clean.slice(start, end + 1)) as Record<string, unknown>;
    }
    throw err;
  }
}

const BATCH_FILE_SYSTEM_PROMPT = `You are a senior software engineer summarizing multiple file diffs in a single batch AND identifying cross-file connections between them.
Return ONLY valid JSON matching the schema.

Rules for files:
- Emit ONE entry in "files" for EVERY file in the batch, using its exact path.
- analysis: brief 1-2 sentence reasoning identifying what specific behavior, bug, or feature the file diff changes.
- change_type: one of feat, fix, refactor, test, docs, config, chore.
- user_impact: plain-language user/player impact, or "" if internal/test/refactor only.
- summary: 1-2 concise, concrete sentences explaining what actually changed in that file. NEVER use vague filler.
- risk_level: one of "None", "Low", "Medium", "High". Reserve "Medium" and "High" ONLY for concrete, actionable risks.
- risk_area: if risk_level is Medium or High, name the specific function/block/line range; otherwise "".
- risk: if risk_level is Medium or High, concise description of the concrete risk; otherwise "".

Rules for intra_batch_connections:
- List concrete cross-file connections between files IN THIS BATCH (e.g. shared API/enum contract, ZDO/serialization key, prefab registry, config sync, or production code <-> test coverage). These document wiring and collaboration, not speculative future bugs.
- implication: describe the actual behavioral or compatibility effect observed in the batch diffs, or "" for routine, self-consistent wiring. Do NOT write hypothetical warnings such as "if X is renamed/removed/diverges/mismatches" or "if they fall out of sync".
- risk_level: default to "None" or "Low" for normal cross-file wiring (same-assembly calls, shared constants/ZDO keys, wrappers delegating to a controller, test updates). Reserve "Medium" and "High" strictly for concrete breaking changes, missing migrations, or real defects directly evidenced by the diff.
- Return [] if the files in this batch are unrelated.`;

const BATCH_FILE_SCHEMA = {
  properties: {
    files: {
      items: {
        properties: {
          analysis: { type: "string" },
          change_type: {
            enum: [
              "feat",
              "fix",
              "refactor",
              "test",
              "docs",
              "config",
              "chore",
            ],
            type: "string",
          },
          path: { type: "string" },
          risk: { type: "string" },
          risk_area: { type: "string" },
          risk_level: {
            enum: ["None", "Low", "Medium", "High"],
            type: "string",
          },
          summary: { type: "string" },
          user_impact: { type: "string" },
        },
        required: [
          "path",
          "analysis",
          "change_type",
          "user_impact",
          "summary",
          "risk_level",
          "risk_area",
          "risk",
        ],
        type: "object",
      },
      type: "array",
    },
    intra_batch_connections: {
      items: {
        properties: {
          connection_type: {
            enum: [
              "api_contract",
              "data_zdo",
              "prefab_registry",
              "config_sync",
              "test_coverage",
              "build_tooling",
              "other",
            ],
            type: "string",
          },
          files: { items: { type: "string" }, minItems: 2, type: "array" },
          implication: { type: "string" },
          risk_level: {
            enum: ["None", "Low", "Medium", "High"],
            type: "string",
          },
          summary: { type: "string" },
        },
        required: [
          "files",
          "connection_type",
          "summary",
          "implication",
          "risk_level",
        ],
        type: "object",
      },
      type: "array",
    },
  },
  required: ["files", "intra_batch_connections"],
  type: "object",
};

export function packFileDiffsIntoBatches<
  T extends { Path: string; Patch: string },
>(items: T[], maxBatchChars = 16000, maxFilesPerBatch = 12): T[][] {
  if (items.length === 0) return [];
  const effectiveBudget = Math.max(256, maxBatchChars);
  const effectiveMaxFiles = Math.max(1, maxFilesPerBatch);
  const batches: T[][] = [];
  let currentBatch: T[] = [];
  let currentChars = 0;

  for (const item of items) {
    const itemCost = item.Patch.length + item.Path.length + 64;
    if (
      currentBatch.length > 0 &&
      (currentBatch.length >= effectiveMaxFiles ||
        currentChars + itemCost > effectiveBudget)
    ) {
      batches.push(currentBatch);
      currentBatch = [];
      currentChars = 0;
    }
    currentBatch.push(item);
    currentChars += itemCost;
  }

  if (currentBatch.length > 0) {
    batches.push(currentBatch);
  }
  return batches;
}

async function summarizeSingleFile(options: {
  filePath: string;
  patch: string;
  ollamaHost: string;
  model: string;
  numCtx: number;
  useCpuOffload: boolean;
  timeoutSec: number;
  signal: AbortSignal;
  fetchImpl?: typeof fetch;
  onProgress?: (progress: {
    tokens: number;
    elapsedSec: number;
    tokPerSec: number;
    filesEmitted: number;
    phase?: "thinking" | "generating";
  }) => void;
}): Promise<SingleFileSummaryResult> {
  const {
    filePath,
    patch,
    ollamaHost,
    model,
    numCtx,
    useCpuOffload,
    timeoutSec,
    signal,
    fetchImpl = fetch,
    onProgress,
  } = options;
  const payload: Record<string, unknown> = {
    format: FILE_SCHEMA,
    keep_alive: "2m",
    messages: [
      { content: FILE_SYSTEM_PROMPT, role: "system" },
      { content: `File: ${filePath}\n\nDiff:\n${patch}`, role: "user" },
    ],
    model,
    options: {
      num_ctx: numCtx,
      num_gpu: useCpuOffload ? 0 : 999,
      num_predict: 1536,
      temperature: 0.2,
    },
    stream: false,
  };
  if (shouldDisableThinkForModel(model)) {
    payload.think = false;
  }

  const startMs = Date.now();
  try {
    const resp = await fetchOllamaChat(
      `${ollamaHost}/api/chat`,
      payload,
      timeoutSec * 1000,
      { fetchImpl, onProgress, signal },
    );
    const elapsedSec = (Date.now() - startMs) / 1000;

    const messageObj = resp?.message as { content?: string } | undefined;
    const raw = messageObj?.content ? String(messageObj.content) : "";
    const parsed = parseCleanJsonObject(raw);
    const entry = formatSingleFileSummaryEntry(filePath, parsed);

    const eTok = Number(resp?.eval_count || 0);
    const pTok = Number(resp?.prompt_eval_count || 0);
    const eDurSec = Number(resp?.eval_duration || 0) / 1e9;
    const tps = eDurSec > 0 ? (eTok / eDurSec).toFixed(1) : "n/a";

    return {
      ElapsedSec: elapsedSec,
      Entry: entry,
      EvalTokens: eTok,
      Line: entry.Line,
      PromptTokens: pTok,
      RiskArea: entry.RiskArea,
      RiskLevel: entry.RiskLevel,
      RiskText: entry.RiskText,
      TokensPerSec: tps,
    };
  } catch (err) {
    const errMsg = err instanceof Error ? err.message : String(err);
    const fallbackLine = `- \`${filePath}\`: [summary unavailable; see diff stat]`;
    return {
      ElapsedSec: (Date.now() - startMs) / 1000,
      Entry: {
        ChangeType: "chore",
        Line: fallbackLine,
        Path: filePath,
        RiskArea: "",
        RiskLevel: "None",
        RiskText: "",
        Summary: "[summary unavailable; see diff stat]",
        UserImpact: "",
      },
      ErrorMessage: errMsg,
      EvalTokens: 0,
      Line: fallbackLine,
      PromptTokens: 0,
      RiskArea: "",
      RiskLevel: "None",
      RiskText: "",
      TokensPerSec: "err",
    };
  }
}

function normalizeBatchFilePath(p: string): string {
  return p
    .trim()
    .replace(/\\/g, "/")
    .replace(/^[ab]\//, "");
}

function parseCrossFileConnectionsArray(
  rawList: unknown,
): CrossFileConnection[] {
  if (!Array.isArray(rawList)) return [];
  const results: CrossFileConnection[] = [];
  for (const item of rawList) {
    if (!item || typeof item !== "object") continue;
    const rec = item as Record<string, unknown>;
    const files = Array.isArray(rec.files)
      ? rec.files.map((f) => String(f || "").trim()).filter(Boolean)
      : [];
    const summary = String(rec.summary || "")
      .replace(/\r?\n/g, " ")
      .trim();
    const implication = String(rec.implication || "")
      .replace(/\r?\n/g, " ")
      .trim();
    if (files.length < 2 || (!summary && !implication)) continue;
    results.push({
      ConnectionType: normalizeConnectionType(rec.connection_type),
      Files: files,
      Implication: implication,
      RiskLevel: normalizeRiskLevel(rec.risk_level),
      Summary: summary,
    });
  }
  return results;
}

async function summarizeFileBatch<
  T extends { Path: string; Patch: string },
>(options: {
  batch: T[];
  ollamaHost: string;
  model: string;
  numCtx: number;
  useCpuOffload: boolean;
  timeoutSec: number;
  signal: AbortSignal;
  fetchImpl?: typeof fetch;
  onProgress?: (progress: {
    tokens: number;
    elapsedSec: number;
    tokPerSec: number;
    filesEmitted: number;
    phase?: "thinking" | "generating";
  }) => void;
}): Promise<{
  resultsByPath: Map<string, SingleFileSummaryResult>;
  intraConnections: CrossFileConnection[];
}> {
  const {
    batch,
    ollamaHost,
    model,
    numCtx,
    useCpuOffload,
    timeoutSec,
    signal,
    fetchImpl = fetch,
    onProgress,
  } = options;

  const resultsByPath = new Map<string, SingleFileSummaryResult>();
  if (batch.length === 0) {
    return { intraConnections: [], resultsByPath };
  }

  if (batch.length === 1) {
    const item = batch[0];
    const single = await summarizeSingleFile({
      fetchImpl,
      filePath: item.Path,
      model,
      numCtx,
      ollamaHost,
      onProgress,
      patch: item.Patch,
      signal,
      timeoutSec,
      useCpuOffload,
    });
    resultsByPath.set(item.Path, single);
    return { intraConnections: [], resultsByPath };
  }

  const fileListBlock = batch.map((item) => `- ${item.Path}`).join("\n");
  const diffsBlock = batch
    .map((item, idx) => `=== FILE ${idx + 1}: ${item.Path} ===\n${item.Patch}`)
    .join("\n\n");
  const userContent = `Files in batch (${batch.length}):\n${fileListBlock}\n\n${diffsBlock}`;

  const payload: Record<string, unknown> = {
    format: BATCH_FILE_SCHEMA,
    keep_alive: "2m",
    messages: [
      { content: BATCH_FILE_SYSTEM_PROMPT, role: "system" },
      { content: userContent, role: "user" },
    ],
    model,
    options: {
      num_ctx: numCtx,
      num_gpu: useCpuOffload ? 0 : 999,
      num_predict: Math.min(4096, batch.length * 512 + 512),
      temperature: 0.2,
    },
    stream: false,
  };
  if (shouldDisableThinkForModel(model)) {
    payload.think = false;
  }

  const startMs = Date.now();
  const deadlineMs = startMs + timeoutSec * 1000;
  try {
    const resp = await fetchOllamaChat(
      `${ollamaHost}/api/chat`,
      payload,
      timeoutSec * 1000,
      { fetchImpl, onProgress, signal },
    );
    const elapsedSec = (Date.now() - startMs) / 1000;
    const messageObj = resp?.message as { content?: string } | undefined;
    const raw = messageObj?.content ? String(messageObj.content) : "";
    const parsed = parseCleanJsonObject(raw);

    const eTok = Number(resp?.eval_count || 0);
    const pTok = Number(resp?.prompt_eval_count || 0);
    const eDurSec = Number(resp?.eval_duration || 0) / 1e9;
    const tps = eDurSec > 0 ? (eTok / eDurSec).toFixed(1) : "n/a";

    const parsedFiles = Array.isArray(parsed.files)
      ? (parsed.files as Array<Record<string, unknown>>)
      : [];
    const byNormalizedPath = new Map<string, Record<string, unknown>>();
    for (const f of parsedFiles) {
      if (!f || typeof f !== "object") continue;
      const p = normalizeBatchFilePath(String(f.path || ""));
      if (p) byNormalizedPath.set(p, f);
    }

    const missingItems: T[] = [];
    for (const item of batch) {
      const norm = normalizeBatchFilePath(item.Path);
      const match =
        byNormalizedPath.get(norm) ??
        parsedFiles.find((f) => {
          const fp = normalizeBatchFilePath(String(f?.path || ""));
          return (
            Boolean(fp) && (norm.endsWith(`/${fp}`) || fp.endsWith(`/${norm}`))
          );
        });
      if (!match) {
        missingItems.push(item);
        continue;
      }
      const entry = formatSingleFileSummaryEntry(item.Path, match);
      resultsByPath.set(item.Path, {
        ElapsedSec: elapsedSec / batch.length,
        Entry: entry,
        EvalTokens: Math.round(eTok / batch.length),
        Line: entry.Line,
        PromptTokens: Math.round(pTok / batch.length),
        RiskArea: entry.RiskArea,
        RiskLevel: entry.RiskLevel,
        RiskText: entry.RiskText,
        TokensPerSec: tps,
      });
    }

    for (const missing of missingItems) {
      if (signal.aborted || Date.now() >= deadlineMs) break;
      const remainingSec = Math.max(
        15,
        Math.ceil((deadlineMs - Date.now()) / 1000),
      );
      const single = await summarizeSingleFile({
        fetchImpl,
        filePath: missing.Path,
        model,
        numCtx,
        ollamaHost,
        onProgress,
        patch: missing.Patch,
        signal,
        timeoutSec: remainingSec,
        useCpuOffload,
      });
      resultsByPath.set(missing.Path, single);
    }

    const intraConnections = parseCrossFileConnectionsArray(
      parsed.intra_batch_connections,
    );
    return { intraConnections, resultsByPath };
  } catch (err) {
    const errMsg = err instanceof Error ? err.message : String(err);
    const shouldSkipSingleFallback =
      signal.aborted ||
      isBatchTimeoutOrTransportError(err) ||
      Date.now() >= deadlineMs - 5000;
    if (shouldSkipSingleFallback) {
      const elapsedSec = (Date.now() - startMs) / 1000;
      for (const item of batch) {
        const fallbackLine = `- \`${item.Path}\`: [summary unavailable; see diff stat]`;
        resultsByPath.set(item.Path, {
          ElapsedSec: elapsedSec / batch.length,
          Entry: {
            ChangeType: "chore",
            Line: fallbackLine,
            Path: item.Path,
            RiskArea: "",
            RiskLevel: "None",
            RiskText: "",
            Summary: "[summary unavailable; see diff stat]",
            UserImpact: "",
          },
          ErrorMessage: errMsg,
          EvalTokens: 0,
          Line: fallbackLine,
          PromptTokens: 0,
          RiskArea: "",
          RiskLevel: "None",
          RiskText: "",
          TokensPerSec: "err",
        });
      }
      return { intraConnections: [], resultsByPath };
    }
    for (const item of batch) {
      if (signal.aborted || Date.now() >= deadlineMs) break;
      const remainingSec = Math.max(
        15,
        Math.ceil((deadlineMs - Date.now()) / 1000),
      );
      const single = await summarizeSingleFile({
        fetchImpl,
        filePath: item.Path,
        model,
        numCtx,
        ollamaHost,
        onProgress,
        patch: item.Patch,
        signal,
        timeoutSec: remainingSec,
        useCpuOffload,
      });
      resultsByPath.set(item.Path, single);
    }
    return { intraConnections: [], resultsByPath };
  }
}

export function shouldSpeculativelyRaceBatch(options: {
  workerHost: string;
  candidateHost: string;
  queueLabel: string;
  secondaryPeerMode: boolean;
  workerDone: boolean;
  candidateDone: boolean;
  candidateRaced: boolean;
  hostTokPerSec: Map<string, number>;
}): boolean {
  const {
    workerHost,
    candidateHost,
    queueLabel,
    secondaryPeerMode,
    workerDone,
    candidateDone,
    candidateRaced,
    hostTokPerSec,
  } = options;
  if (
    workerDone ||
    candidateDone ||
    candidateRaced ||
    candidateHost === workerHost
  ) {
    return false;
  }
  const canSpeculate =
    queueLabel === "primary" || queueLabel === "deferred" || secondaryPeerMode;
  if (!canSpeculate) return false;

  const workerTps = hostTokPerSec.get(workerHost);
  const candidateTps = hostTokPerSec.get(candidateHost);
  if (workerTps !== undefined && candidateTps !== undefined) {
    // Only let a strictly faster GPU race a slower GPU's tail batch.
    return workerTps > candidateTps;
  }

  // Before both speeds are measured, allow local primary/secondary peer GPUs to race a tail batch,
  // but keep remote LAN peers from blindly piling onto an already-running local batch.
  return (
    queueLabel === "primary" ||
    queueLabel === "secondary" ||
    queueLabel === "deferred"
  );
}

const MODULE_REDUCE_SYSTEM_PROMPT = `You are a senior software engineer rolling up per-file change summaries grouped by module/directory into concise module summaries.
Return ONLY valid JSON matching the schema.

Rules:
- Emit ONE entry in "modules" per module section in the input (keep distinct subsystems separate).
- module_key: exact module key from the "### Module: <key>" header.
- area: concise subsystem/module name (<= 48 chars).
- summary: 1-2 crisp sentences capturing the net change in that module. Drop noise and repetitive churn.
- user_facing: 0-4 short bullets (<= 140 chars each) describing net user/player-facing changes. Return [] if internal only.
- technical: 0-3 short bullets (<= 140 chars each) describing architecture, refactors, scripts, or test updates.
- new_prefabs: any newly added player-facing prefabs/pieces evidenced in the summaries. Return [] if none.`;

const MODULE_REDUCE_SCHEMA = {
  properties: {
    modules: {
      items: {
        properties: {
          area: { type: "string" },
          module_key: { type: "string" },
          new_prefabs: {
            items: { type: "string" },
            maxItems: 6,
            type: "array",
          },
          summary: { type: "string" },
          technical: { items: { type: "string" }, maxItems: 3, type: "array" },
          user_facing: {
            items: { type: "string" },
            maxItems: 4,
            type: "array",
          },
        },
        required: [
          "module_key",
          "area",
          "summary",
          "user_facing",
          "technical",
          "new_prefabs",
        ],
        type: "object",
      },
      type: "array",
    },
  },
  required: ["modules"],
  type: "object",
};

interface ReduceWorkerSpec {
  host: string;
  label: string;
  model: string;
  numCtx: number;
  useCpuOffload: boolean;
}

function formatModuleReduceEntry(
  raw: Record<string, unknown>,
  fallbackKey: string,
  fallbackFileCount?: number,
): string {
  const modKey = String(raw.module_key || fallbackKey).trim();
  const area = String(raw.area || modKey).trim();
  const summary = String(raw.summary || "")
    .replace(/\r?\n/g, " ")
    .trim();
  const userFacing = Array.isArray(raw.user_facing)
    ? raw.user_facing.map((s) => String(s || "").trim()).filter(Boolean)
    : [];
  const technical = Array.isArray(raw.technical)
    ? raw.technical.map((s) => String(s || "").trim()).filter(Boolean)
    : [];
  const newPrefabs = Array.isArray(raw.new_prefabs)
    ? raw.new_prefabs.map((s) => String(s || "").trim()).filter(Boolean)
    : [];

  const countTag = fallbackFileCount ? `, ${fallbackFileCount} files` : "";
  const lines: string[] = [
    `- **${area}** (${modKey}${countTag}): ${summary || "Updated module files."}`,
  ];
  for (const u of userFacing) lines.push(`  - [user] ${u}`);
  for (const p of newPrefabs) lines.push(`  - [prefab] ${p}`);
  for (const t of technical) lines.push(`  - [tech] ${t}`);
  return lines.join("\n");
}

function formatChunkReduceOutput(
  content: string,
  chunk: ModuleReduceChunk,
): string[] {
  const parsed = parseCleanJsonObject(content);
  if (Array.isArray(parsed.modules) && parsed.modules.length > 0) {
    return parsed.modules
      .filter((m): m is Record<string, unknown> =>
        Boolean(m && typeof m === "object"),
      )
      .map((m, idx) =>
        formatModuleReduceEntry(
          m,
          chunk.moduleKeys[idx] || chunk.moduleKeys.join(", "),
        ),
      );
  }
  return [
    formatModuleReduceEntry(
      parsed,
      chunk.moduleKeys.join(", "),
      chunk.fileCount,
    ),
  ];
}

function formatChunkReduceFallback(chunk: ModuleReduceChunk): string {
  const fallbackSamples = chunk.entries.slice(0, 4).map((e) => `  ${e.Line}`);
  const label =
    chunk.moduleKeys.length <= 3
      ? chunk.moduleKeys.join(", ")
      : `${chunk.moduleKeys.slice(0, 3).join(", ")} +${chunk.moduleKeys.length - 3} more`;
  return `- **${label}** (${chunk.fileCount} files):\n${fallbackSamples.join("\n")}${chunk.entries.length > 4 ? `\n  ... and ${chunk.entries.length - 4} more files` : ""}`;
}

function packItemsByModule<T extends { Path: string; Patch: string }>(
  items: T[],
  maxBatchChars: number,
  maxFilesPerBatch: number,
): T[][] {
  const byModule = groupFileDiffsByModule(items);
  const fullBatches: T[][] = [];
  const singletons: T[] = [];
  for (const modItems of byModule.values()) {
    const modBatches = packFileDiffsIntoBatches(
      modItems,
      maxBatchChars,
      maxFilesPerBatch,
    );
    for (const batch of modBatches) {
      if (batch.length === 1) {
        singletons.push(batch[0]);
      } else {
        fullBatches.push(batch);
      }
    }
  }
  if (singletons.length > 0) {
    fullBatches.push(
      ...packFileDiffsIntoBatches(singletons, maxBatchChars, maxFilesPerBatch),
    );
  }
  return fullBatches;
}

async function buildHierarchicalReducedSummaries(options: {
  actionableRisks: Array<{
    Area: string;
    File: string;
    Level: string;
    Risk: string;
  }>;
  env: NodeJS.ProcessEnv;
  fastPathGroupLines: string[];
  fetchImpl?: typeof fetch;
  formattedSummaries: string;
  llmEntries: FileSummaryEntry[];
  logPrefix: string;
  maxFinalReduceChars: number;
  modelOverride: string;
  primaryGpuOverride?: GpuVramInfo | null;
  profile: RoutingProfile;
  pureMoveGroupLines: string[];
  reduceWorkers?: ReduceWorkerSpec[];
  tiersFile: string;
  timeoutSec: number;
  verboseLog: boolean;
}): Promise<string | undefined> {
  const {
    actionableRisks,
    env,
    fastPathGroupLines,
    fetchImpl = fetch,
    formattedSummaries,
    llmEntries,
    logPrefix,
    maxFinalReduceChars,
    modelOverride,
    primaryGpuOverride,
    profile,
    pureMoveGroupLines,
    reduceWorkers = [],
    tiersFile,
    timeoutSec,
    verboseLog,
  } = options;

  if (formattedSummaries.length <= maxFinalReduceChars) {
    return undefined;
  }

  const staticPrefixChars = [...pureMoveGroupLines, ...fastPathGroupLines].join(
    "\n",
  ).length;
  const plan = packModuleReduceChunks(llmEntries, {
    maxChunkChars: 12000,
    maxFinalChars: Math.max(256, maxFinalReduceChars - staticPrefixChars),
  });
  if (!plan.needsReduce) {
    return undefined;
  }

  const reduceStartMs = Date.now();
  const totalChunks = plan.chunks.length;
  const blocksByChunk = new Array<string[]>(totalChunks);
  let completedChunks = 0;

  if (reduceWorkers.length > 0) {
    const queue = [...plan.chunks];
    const useListr = shouldUseListrUi(env);
    const runPool = async (onChunkDone?: () => void) => {
      await Promise.all(
        reduceWorkers.map(async (worker) => {
          while (true) {
            const chunk = queue.shift();
            if (!chunk) break;
            const payload: Record<string, unknown> = {
              format: MODULE_REDUCE_SCHEMA,
              keep_alive: "2m",
              messages: [
                { content: MODULE_REDUCE_SYSTEM_PROMPT, role: "system" },
                {
                  content: `Modules in chunk (${chunk.moduleKeys.join(", ")}; ${chunk.fileCount} files):\n\n${chunk.text}`,
                  role: "user",
                },
              ],
              model: worker.model,
              options: {
                num_ctx: worker.numCtx,
                num_gpu: worker.useCpuOffload ? 0 : 999,
                num_predict: 1536,
                temperature: 0.2,
              },
              stream: false,
            };
            if (shouldDisableThinkForModel(worker.model)) {
              payload.think = false;
            }
            try {
              const resp = await fetchOllamaChat(
                `${worker.host}/api/chat`,
                payload,
                timeoutSec * 1000,
                { fetchImpl },
              );
              const messageObj = resp?.message as
                | { content?: string }
                | undefined;
              const raw = messageObj?.content ? String(messageObj.content) : "";
              blocksByChunk[chunk.chunkIndex] = formatChunkReduceOutput(
                raw,
                chunk,
              );
            } catch {
              blocksByChunk[chunk.chunkIndex] = [
                formatChunkReduceFallback(chunk),
              ];
            }
            completedChunks += 1;
            onChunkDone?.();
          }
        }),
      );
    };

    if (useListr) {
      const listr = new Listr(
        [
          {
            task: async (_ctx, task) => {
              await runPool(() => {
                task.title = `Rolling up ${llmEntries.length} file summaries (${completedChunks}/${totalChunks} chunks done, ${reduceWorkers.length} GPU${reduceWorkers.length === 1 ? "" : "s"})`;
              });
              const sec = ((Date.now() - reduceStartMs) / 1000).toFixed(1);
              task.title = `Rolled up ${llmEntries.length} file summaries in ${totalChunks} chunk(s) (${sec}s)`;
            },
            title: `Rolling up ${llmEntries.length} file summaries (0/${totalChunks} chunks done, ${reduceWorkers.length} GPU${reduceWorkers.length === 1 ? "" : "s"})`,
          },
        ],
        {
          exitOnError: false,
          renderer: "default",
        },
      );
      await listr.run();
    } else {
      process.stderr.write(
        `[${logPrefix}] Hierarchical reduce: rolling up ${llmEntries.length} file summaries in ${totalChunks} chunk(s) across ${reduceWorkers.length} GPU(s)...\n`,
      );
      await runPool();
      const sec = ((Date.now() - reduceStartMs) / 1000).toFixed(1);
      process.stderr.write(
        `[${logPrefix}] Hierarchical reduce done: ${totalChunks} chunk(s) in ${sec}s\n`,
      );
    }
  } else {
    process.stderr.write(
      `[${logPrefix}] Hierarchical reduce: rolling up ${llmEntries.length} file summaries in ${totalChunks} chunk(s)...\n`,
    );
    for (const chunk of plan.chunks) {
      process.stderr.write(
        `[${logPrefix}] Rolling up chunk ${chunk.chunkIndex + 1}/${totalChunks} (${chunk.moduleKeys.length} module(s), ${chunk.fileCount} files)...\n`,
      );
      const chatRes = await invokeTieredChat({
        env,
        fetchImpl,
        jsonSchema: MODULE_REDUCE_SCHEMA,
        logPrefix: `${logPrefix}:reduce`,
        modelOverride,
        primaryGpuOverride,
        profile,
        systemPrompt: MODULE_REDUCE_SYSTEM_PROMPT,
        taskDescription: `Rolling up chunk ${chunk.chunkIndex + 1}/${totalChunks}`,
        temperature: 0.2,
        tiersFile,
        timeoutSec,
        userPrompt: `Modules in chunk (${chunk.moduleKeys.join(", ")}; ${chunk.fileCount} files):\n\n${chunk.text}`,
        verboseLog,
      });
      if (chatRes.Success && chatRes.Content) {
        try {
          blocksByChunk[chunk.chunkIndex] = formatChunkReduceOutput(
            chatRes.Content,
            chunk,
          );
          continue;
        } catch {
          // Fall through to deterministic fallback
        }
      }
      blocksByChunk[chunk.chunkIndex] = [formatChunkReduceFallback(chunk)];
    }
  }

  const reducedModuleBlocks = blocksByChunk.flat().filter(Boolean);
  const riskLines = actionableRisks.map((r) => {
    const area = r.Area ? ` [${r.Area}]` : "";
    return `- [${r.Level}] \`${r.File}\`${area}: ${r.Risk}`;
  });
  const sections: string[] = [
    ...pureMoveGroupLines,
    ...fastPathGroupLines,
    ...reducedModuleBlocks,
    ...plan.passthroughLines.slice(0, 20),
  ];
  if (riskLines.length > 0) {
    sections.push("", "High/Medium Risks (preserved verbatim):", ...riskLines);
  }

  const combined = sections.join("\n").trim();
  if (combined.length <= maxFinalReduceChars) {
    return combined;
  }

  const riskBlock =
    riskLines.length > 0
      ? `\n\nHigh/Medium Risks (preserved verbatim):\n${riskLines.join("\n")}`
      : "";
  const bodyBudget = Math.max(256, maxFinalReduceChars - riskBlock.length - 48);
  const baseBody = [
    ...pureMoveGroupLines,
    ...fastPathGroupLines,
    ...reducedModuleBlocks,
    ...plan.passthroughLines.slice(0, 20),
  ].join("\n");
  return `${baseBody.slice(0, bodyBudget)}\n... [reduced summaries capped]${riskBlock}`;
}

export async function invokeBatchedDiffSummary(options: {
  diffText: string;
  modelOverride?: string;
  tiersFile?: string;
  profile?: RoutingProfile;
  logPrefix?: string;
  timeoutSec?: number;
  maxSinglePassChars?: number;
  maxCharsPerFile?: number;
  maxCharsPerBatch?: number;
  maxFilesPerBatch?: number;
  maxConcurrency?: number;
  maxFinalReduceChars?: number;
  enableFastPath?: boolean;
  useFileCache?: boolean;
  fileCachePath?: string;
  riskLogPath?: string;
  verboseLog?: boolean;
  env?: NodeJS.ProcessEnv;
  fetchImpl?: typeof fetch;
  primaryGpuOverride?: GpuVramInfo | null;
  secondaryGpuOverride?: GpuVramInfo | null;
  gpuTelemetrySampler?: () => Promise<NvidiaCardSnapshot[]>;
  deferredGpuPollIntervalMs?: number;
  workerRecoveryCooldownMs?: number;
}): Promise<BatchedDiffSummaryResult | null> {
  const {
    diffText,
    modelOverride = "",
    tiersFile = "",
    profile = "Commit",
    logPrefix = "ai",
    timeoutSec = 120,
    maxSinglePassChars = 24000,
    maxCharsPerFile = 12000,
    maxCharsPerBatch = 0,
    maxFilesPerBatch = 12,
    maxConcurrency = 0,
    maxFinalReduceChars = 18000,
    enableFastPath,
    useFileCache,
    fileCachePath = undefined,
    riskLogPath = "",
    verboseLog = false,
    env = process.env,
    fetchImpl = fetch,
    primaryGpuOverride = undefined,
    secondaryGpuOverride = undefined,
    gpuTelemetrySampler = undefined,
    deferredGpuPollIntervalMs = undefined,
    workerRecoveryCooldownMs = undefined,
  } = options;
  const effectiveRecoveryCooldownMs =
    workerRecoveryCooldownMs !== undefined
      ? Math.max(0, workerRecoveryCooldownMs)
      : Number.parseInt(env.AI_WORKER_RECOVERY_COOLDOWN_MS || "30000", 10) ||
        30000;
  const effectiveEnableFastPath =
    enableFastPath !== undefined
      ? enableFastPath
      : env.AI_FULL_DIFF !== "1" && env.AI_FULL_DIFF?.toLowerCase() !== "true";
  const effectiveUseFileCache =
    useFileCache !== undefined
      ? useFileCache
      : env.AI_NO_FILE_CACHE !== "1" &&
        env.AI_NO_FILE_CACHE?.toLowerCase() !== "true";
  const resolvedFileCachePath = effectiveUseFileCache
    ? (fileCachePath ?? resolveFileSummaryCachePath(env))
    : "";

  if (!diffText || diffText.length <= maxSinglePassChars) {
    if (verboseLog) {
      process.stderr.write(
        `[${logPrefix}][verbose] Single-pass mode: diff=${diffText?.length ?? 0} chars <= limit=${maxSinglePassChars} chars\n`,
      );
    }
    return null;
  }

  const allFileDiffs = splitUnifiedDiffByFile(diffText);
  const pureMoves: Array<{ fromPath: string; toPath: string }> = [];
  const fileDiffs: FileDiff[] = [];
  for (const fd of allFileDiffs) {
    const pureMove = parsePureMoveDiff(fd.Diff);
    if (pureMove) {
      pureMoves.push(pureMove);
    } else {
      fileDiffs.push(fd);
    }
  }

  const pureMoveEntries: FileSummaryEntry[] = pureMoves.map((m) => ({
    ChangeType: "refactor",
    Line: `- ${m.toPath} [refactor]: Moved from ${m.fromPath} (no content changes)`,
    Path: m.toPath,
    RiskArea: "",
    RiskLevel: "None",
    RiskText: "",
    Summary: `Moved from ${m.fromPath} (no content changes)`,
    UserImpact: "",
  }));
  const pureMoveGroupLines = formatPureMoveGroupLines(pureMoves);

  if (pureMoves.length > 0) {
    process.stderr.write(
      `[${logPrefix}] Skipped LLM for ${pureMoves.length} pure move(s) (summarized by folder move pattern)\n`,
    );
  }

  if (fileDiffs.length === 0 && pureMoves.length > 0) {
    return {
      ActionableRisks: [],
      BatchCount: 0,
      FastPathStats: {
        cacheHits: 0,
        docsManifests: 0,
        mechanicalMoves: 0,
        pureMoves: pureMoves.length,
        tests: 0,
        translations: 0,
      },
      FileEntries: pureMoveEntries,
      FormattedSummaries: pureMoveGroupLines.join("\n"),
      IntraConnections: [],
    };
  }

  if (fileDiffs.length < 2) {
    if (pureMoves.length === 0) {
      if (verboseLog) {
        process.stderr.write(
          `[${logPrefix}][verbose] Single-pass mode: only ${fileDiffs.length} file(s) in diff\n`,
        );
      }
      return null;
    }
  }

  const fastPath = classifyMechanicalAndFastPathDiffs(fileDiffs, {
    enableFastPath: effectiveEnableFastPath,
  });
  const fastPathTotal =
    fastPath.stats.mechanicalMoves +
    fastPath.stats.translations +
    fastPath.stats.tests +
    fastPath.stats.docsManifests;
  if (fastPathTotal > 0) {
    const parts: string[] = [];
    if (fastPath.stats.mechanicalMoves > 0) {
      parts.push(`${fastPath.stats.mechanicalMoves} mechanical move(s)`);
    }
    if (fastPath.stats.translations > 0) {
      parts.push(`${fastPath.stats.translations} translation(s)`);
    }
    if (fastPath.stats.tests > 0) {
      parts.push(`${fastPath.stats.tests} test(s)`);
    }
    if (fastPath.stats.docsManifests > 0) {
      parts.push(`${fastPath.stats.docsManifests} doc/manifest(s)`);
    }
    process.stderr.write(
      `[${logPrefix}] Fast-path collapsed ${fastPathTotal} file(s) (${parts.join(", ")})\n`,
    );
  }

  const llmFileDiffs = fastPath.llmFiles;
  if (llmFileDiffs.length === 0) {
    const allEntries = [...pureMoveEntries, ...fastPath.fastPathEntries];
    const formattedSummaries = [
      ...pureMoveGroupLines,
      ...fastPath.fastPathGroupLines,
    ].join("\n");
    return {
      ActionableRisks: [],
      BatchCount: 0,
      FastPathStats: {
        cacheHits: 0,
        docsManifests: fastPath.stats.docsManifests,
        mechanicalMoves: fastPath.stats.mechanicalMoves,
        pureMoves: pureMoves.length,
        tests: fastPath.stats.tests,
        translations: fastPath.stats.translations,
      },
      FileEntries: allEntries,
      FormattedSummaries: formattedSummaries,
      IntraConnections: [],
    };
  }

  interface WorkItem {
    Index: number;
    Path: string;
    Patch: string;
    PatchHash: string;
    TotalLines: number;
    AddedLines: number;
    RemovedLines: number;
    RawChars: number;
    Truncated: boolean;
    Simple: boolean;
  }

  const modelQualityBucket = (m: string): "small" | "standard" => {
    const paramsB = estimateModelParamsB(m);
    return profile === "Analysis" && paramsB > 0 && paramsB <= 8
      ? "small"
      : "standard";
  };

  const items: WorkItem[] = llmFileDiffs.map((f, index) => {
    const diffLines = f.Diff.split("\n");
    const addedLines = diffLines.filter((l) => /^\+[^+]/.test(l)).length;
    const removedLines = diffLines.filter((l) => /^-[^-]/.test(l)).length;
    const rawChars = f.Diff.length;
    const compacted = compactLargeFileDiff(f.Diff, maxCharsPerFile);
    return {
      AddedLines: addedLines,
      Index: index,
      Patch: compacted.patch,
      PatchHash: computeFilePatchHash(f.Path, compacted.patch, "standard"),
      Path: f.Path,
      RawChars: rawChars,
      RemovedLines: removedLines,
      Simple: isSimpleFileForSecondary(f),
      TotalLines: diffLines.length,
      Truncated: compacted.truncated,
    };
  });

  const summaryByIndex: Array<FileSummaryEntry | undefined> = new Array(
    items.length,
  );
  const intraConnections: CrossFileConnection[] = [];
  const actionableRisks: Array<{
    File: string;
    Level: string;
    Area: string;
    Risk: string;
  }> = [];

  const fileCache = resolvedFileCachePath
    ? loadFileSummaryCache(resolvedFileCachePath)
    : new Map<string, FileSummaryEntry>();
  const uncachedItems: WorkItem[] = [];
  let cacheHits = 0;

  for (const item of items) {
    const cached = fileCache.get(item.PatchHash);
    if (cached) {
      cacheHits += 1;
      summaryByIndex[item.Index] = cached;
      if (
        (cached.RiskLevel === "Medium" || cached.RiskLevel === "High") &&
        cached.RiskText
      ) {
        actionableRisks.push({
          Area: cached.RiskArea,
          File: item.Path,
          Level: cached.RiskLevel,
          Risk: cached.RiskText,
        });
      }
    } else {
      uncachedItems.push(item);
    }
  }

  if (cacheHits > 0) {
    process.stderr.write(
      `[${logPrefix}] Reused ${cacheHits}/${items.length} cached file summary entry(ies)\n`,
    );
  }

  if (uncachedItems.length === 0) {
    const llmEntries = summaryByIndex.filter((e): e is FileSummaryEntry =>
      Boolean(e),
    );
    const allEntries = [
      ...pureMoveEntries,
      ...fastPath.fastPathEntries,
      ...llmEntries,
    ];
    const formattedSummaries = [
      ...pureMoveGroupLines,
      ...fastPath.fastPathGroupLines,
      ...llmEntries.map((e) => e.Line),
    ].join("\n");
    const reducedSummaries = await buildHierarchicalReducedSummaries({
      actionableRisks,
      env,
      fastPathGroupLines: fastPath.fastPathGroupLines,
      fetchImpl,
      formattedSummaries,
      llmEntries,
      logPrefix,
      maxFinalReduceChars,
      modelOverride,
      primaryGpuOverride,
      profile,
      pureMoveGroupLines,
      tiersFile,
      timeoutSec,
      verboseLog,
    });
    return {
      ActionableRisks: actionableRisks,
      BatchCount: 0,
      FastPathStats: {
        cacheHits,
        docsManifests: fastPath.stats.docsManifests,
        mechanicalMoves: fastPath.stats.mechanicalMoves,
        pureMoves: pureMoves.length,
        tests: fastPath.stats.tests,
        translations: fastPath.stats.translations,
      },
      FileEntries: allEntries,
      FormattedSummaries: formattedSummaries,
      IntraConnections: [],
      ReducedSummaries: reducedSummaries,
    };
  }

  let ollamaHost = await resolvePrimaryOllamaHost({ env, fetchImpl });
  const routingTiers = getRoutingTiers({ env, logPrefix, profile, tiersFile });

  let discreteGpus: GpuVramInfo[];
  let integratedGpus: GpuVramInfo[];
  if (primaryGpuOverride !== undefined || secondaryGpuOverride !== undefined) {
    discreteGpus = [primaryGpuOverride, secondaryGpuOverride].filter(
      (g): g is GpuVramInfo => Boolean(g),
    );
    integratedGpus = [];
  } else {
    const detected = detectAllGpus(logPrefix);
    discreteGpus = detected.discreteGpus;
    integratedGpus = detected.integratedGpus;
  }

  const assigned =
    primaryGpuOverride !== undefined || secondaryGpuOverride !== undefined
      ? {
          integratedGpu: null,
          primaryGpu: primaryGpuOverride ?? null,
          secondaryGpu: secondaryGpuOverride ?? null,
        }
      : assignPrimaryAndSecondaryGpus({ discreteGpus, env, integratedGpus });

  const primaryHostMatch = /^https?:\/\/([^:/]+)/i.exec(ollamaHost);
  const primaryIsLocalHost =
    primaryGpuOverride !== undefined ||
    !primaryHostMatch ||
    isLocalOllamaHostname(primaryHostMatch[1], getLocalLanIpv4s());

  const remotePrimaryMeta = primaryIsLocalHost
    ? null
    : lookupInventoryEndpointByUrl(ollamaHost);
  const integratedGpu = primaryIsLocalHost ? assigned.integratedGpu : null;
  let primaryGpu = primaryIsLocalHost
    ? await getEffectiveFreeVramGb(
        assigned.primaryGpu,
        ollamaHost,
        logPrefix,
        fetchImpl,
      )
    : {
        FreeGb: remotePrimaryMeta?.vramGb ?? 48,
        Index: -1,
        IsDiscrete: true,
        Name: remotePrimaryMeta?.gpu
          ? `${remotePrimaryMeta.gpu} [${remotePrimaryMeta.agentId}]`
          : (remotePrimaryMeta?.label ?? `Remote (${ollamaHost})`),
        TotalGb: remotePrimaryMeta?.vramGb ?? 48,
        Vendor: "Integrated" as GpuVendor,
      };
  let secondaryGpu: GpuVramInfo | null = assigned.secondaryGpu;

  if (primaryGpuOverride === undefined && secondaryGpuOverride === undefined) {
    logDetectedGpus(logPrefix, discreteGpus, integratedGpus);
  }

  const secondaryHostInfo = await resolveSecondaryOllamaHost({
    discreteGpuCount: discreteGpus.length,
    env,
    fetchImpl,
    primaryHost: ollamaHost,
  });
  let secondaryHost = secondaryHostInfo.host;
  const hadSecondaryHostInitially = Boolean(secondaryHost);
  if (secondaryHostInfo.autoDiscovered) {
    process.stderr.write(
      `[${logPrefix}] Auto-discovered secondary Ollama instance at ${secondaryHost}\n`,
    );
  }
  let secondaryRemotePeer: DiscoveredOllamaWorker | null = null;
  let extraRemotePeers: DiscoveredOllamaWorker[] = [];
  if (primaryGpuOverride === undefined && secondaryGpuOverride === undefined) {
    const remotePeers = await discoverRemoteOllamaPeers({
      env,
      fetchImpl,
      includeLocal: !primaryIsLocalHost,
      knownUrls: [ollamaHost, secondaryHost],
      logPrefix,
    });
    if (remotePeers.length > 0) {
      const summary = remotePeers
        .map((p) => `${p.id} (${p.url}, ${p.models.length} models)`)
        .join(", ");
      process.stderr.write(
        `[${logPrefix}] Swarm: ${remotePeers.length} remote LAN peer(s) online: ${summary}\n`,
      );
      if (!secondaryHost) {
        secondaryRemotePeer = remotePeers[0];
        secondaryHost = secondaryRemotePeer.url;
        if (secondaryRemotePeer.vramGb && secondaryRemotePeer.vramGb > 0) {
          secondaryGpu = {
            FreeGb: secondaryRemotePeer.vramGb,
            Index: -1,
            IsDiscrete: true,
            Name: secondaryRemotePeer.gpu
              ? `${secondaryRemotePeer.gpu} [${secondaryRemotePeer.id}]`
              : secondaryRemotePeer.label,
            TotalGb: secondaryRemotePeer.vramGb,
            Vendor: secondaryRemotePeer.unifiedMemory ? "Integrated" : "NVIDIA",
          };
        }
        process.stderr.write(
          `[${logPrefix}] Using remote LAN peer ${secondaryRemotePeer.id} as secondary worker (${secondaryHost})\n`,
        );
        extraRemotePeers = remotePeers.slice(1);
      } else {
        extraRemotePeers = remotePeers;
      }
    }
  }

  const forceAllGpus =
    env.AI_FORCE_ALL_GPUS === "1" ||
    env.AI_FORCE_ALL_GPUS?.toLowerCase() === "true";
  let deferredBusyGpu: {
    gpu: GpuVramInfo;
    host: string;
    initialUtilPct: number;
    role: "primary" | "secondary";
  } | null = null;
  const utilDelegation = evaluateGpuUtilizationDelegation({
    env,
    primaryUtilPct: primaryGpu?.UtilizationPct,
    secondaryUtilPct: secondaryGpu?.UtilizationPct,
  });
  if (
    !forceAllGpus &&
    secondaryHost &&
    secondaryGpu &&
    utilDelegation.delegateToSecondary
  ) {
    const effSecGpu = await getEffectiveFreeVramGb(
      secondaryGpu,
      secondaryHost,
      logPrefix,
      fetchImpl,
    );
    const secTier = selectRoutingTier({
      integratedGpu,
      primaryGpu: effSecGpu,
      tiers: routingTiers,
    });
    if (secTier.UseGpu) {
      if (primaryGpu) {
        deferredBusyGpu = {
          gpu: primaryGpu,
          host: ollamaHost,
          initialUtilPct: primaryGpu.UtilizationPct ?? 0,
          role: "primary",
        };
      }
      const busyPrimaryName = primaryGpu?.Name ?? "primary GPU";
      process.stderr.write(
        `[${logPrefix}] Delegating batched summary to idle secondary ${formatGpuTargetLabel(effSecGpu, false)} at ${secondaryHost} (${utilDelegation.reason}; watching ${busyPrimaryName} to join if it frees up mid-run; set AI_FORCE_ALL_GPUS=1 to force all GPUs)\n`,
      );
      ollamaHost = secondaryHost;
      primaryGpu = effSecGpu;
      secondaryHost = "";
      secondaryGpu = null;
    }
  } else if (
    !forceAllGpus &&
    secondaryHost &&
    secondaryGpu &&
    utilDelegation.skipBusySecondary
  ) {
    deferredBusyGpu = {
      gpu: secondaryGpu,
      host: secondaryHost,
      initialUtilPct: secondaryGpu.UtilizationPct ?? 0,
      role: "secondary",
    };
    process.stderr.write(
      `[${logPrefix}] Deferring busy secondary ${secondaryGpu.Name} (${utilDelegation.reason}; watching to join if it frees up mid-run; set AI_FORCE_ALL_GPUS=1 to force all GPUs).\n`,
    );
    secondaryHost = "";
    secondaryGpu = null;
  }

  let selectedTier = selectRoutingTier({
    integratedGpu,
    primaryGpu,
    tiers: routingTiers,
  });
  let useCpuOffload = !selectedTier.UseGpu;
  let model = modelOverride.trim() || selectedTier.Model;
  let modelSizeBytes = 0;

  let primaryReachable = false;
  try {
    const resolved = await resolveOllamaModel({
      desiredModel: model,
      fetchImpl,
      freeVramGb: primaryGpu?.FreeGb ?? null,
      logPrefix,
      ollamaHost,
      profile,
      tierName: selectedTier.Name,
      useCpuOffload,
    });
    model = resolved.model;
    modelSizeBytes = resolved.sizeBytes;
    primaryReachable = true;
  } catch (err) {
    const msg = err instanceof Error ? err.message : String(err);
    if (secondaryHost) {
      process.stderr.write(
        `[${logPrefix}] Note: Primary Ollama at ${ollamaHost} not reachable (${msg}); falling back to secondary Ollama at ${secondaryHost}.\n`,
      );
      ollamaHost = secondaryHost;
      secondaryHost = "";
      primaryGpu = await getEffectiveFreeVramGb(
        secondaryGpu,
        ollamaHost,
        logPrefix,
        fetchImpl,
      );
      secondaryGpu = null;
      selectedTier = selectRoutingTier({
        integratedGpu,
        primaryGpu,
        tiers: routingTiers,
      });
      useCpuOffload = !selectedTier.UseGpu;
      const fallbackDesired =
        modelOverride.trim() ||
        secondaryRemotePeer?.configuredModel ||
        env.AI_SECONDARY_MODEL?.trim() ||
        selectedTier.Model;
      try {
        const resolved = await resolveOllamaModel({
          desiredModel: fallbackDesired,
          fetchImpl,
          freeVramGb: primaryGpu?.FreeGb ?? null,
          logPrefix,
          ollamaHost,
          preferredModels: secondaryRemotePeer?.preferredModels,
          profile,
          tierName: selectedTier.Name,
          useCpuOffload,
        });
        model = resolved.model;
        modelSizeBytes = resolved.sizeBytes;
        primaryReachable = true;
      } catch (secErr) {
        const secMsg =
          secErr instanceof Error ? secErr.message : String(secErr);
        process.stderr.write(
          `[${logPrefix}] Warning: Secondary Ollama also not reachable for per-file map-reduce (${secMsg}).\n`,
        );
      }
    } else {
      process.stderr.write(
        `[${logPrefix}] Warning: Ollama not reachable for per-file map-reduce (${msg}).\n`,
      );
    }
  }

  if (!primaryReachable) {
    return null;
  }

  const routingConfig = loadGpuRoutingConfig({ env });
  const slotConfig = resolveGpuSlotConfig(routingConfig);
  const modelParamsB = estimateModelParamsB(model);
  const preferSingleMegaSlot =
    !useCpuOffload &&
    !env.AI_MAP_CONCURRENCY &&
    maxConcurrency <= 0 &&
    modelParamsB >= slotConfig.largeModelMinParamsB &&
    primaryGpu != null &&
    primaryGpu.TotalGb <= slotConfig.singleSlotMaxVramGb;

  const perFileNumCtx = preferSingleMegaSlot
    ? slotConfig.singleSlotNumCtx
    : slotConfig.multiSlotNumCtx;
  const soloPrimarySlotCap = resolveHostMaxSlotsCap({
    hasPeerWorkers: false,
    isLocalHost: primaryIsLocalHost,
    ollamaNumParallel: env.OLLAMA_NUM_PARALLEL || "",
    preferSingleMegaSlot,
  });
  let concurrencyInfo = computeVramSafeConcurrency({
    envConcurrency: env.AI_MAP_CONCURRENCY || "",
    freeVramGb: primaryGpu ? primaryGpu.FreeGb : 0,
    kvCacheType: env.OLLAMA_KV_CACHE_TYPE || "f16",
    maxConcurrencyOverride: maxConcurrency,
    maxSlotsCap: soloPrimarySlotCap.maxSlotsCap,
    modelName: model,
    modelSizeBytes,
    numCtx: perFileNumCtx,
    ollamaNumParallel: env.OLLAMA_NUM_PARALLEL || "",
    useCpuOffload,
  });
  let primaryConcurrency = Math.max(
    1,
    Math.min(concurrencyInfo.concurrency, fileDiffs.length),
  );

  // Optional secondary Ollama instance (remote LAN peer, discrete eGPU peer like
  // RTX 3090 Ti 24GB / Radeon VII 16GB, or builtin iGPU via AI_SECONDARY_OLLAMA_HOST / :11435)
  const secondaryPeerMode =
    Boolean(secondaryRemotePeer) || isSecondaryPeerMode(secondaryGpu, env);
  let secondaryModel = "";
  let secondaryConcurrency = 0;
  let secondaryUseCpuOffload = false;
  let secondaryReason = "";
  if (secondaryHost) {
    try {
      if (secondaryGpu && !secondaryRemotePeer) {
        secondaryGpu = await getEffectiveFreeVramGb(
          secondaryGpu,
          secondaryHost,
          `${logPrefix}:secondary`,
          fetchImpl,
        );
      }

      if (secondaryPeerMode) {
        const secondaryTier = selectRoutingTier({
          integratedGpu,
          primaryGpu: secondaryGpu,
          tiers: routingTiers,
        });
        secondaryUseCpuOffload = secondaryRemotePeer
          ? false
          : !secondaryTier.UseGpu;
        const remotePrefs = secondaryRemotePeer
          ? [
              secondaryRemotePeer.configuredModel,
              ...(secondaryRemotePeer.preferredModels ?? []),
              secondaryTier.Model,
            ].filter((m): m is string => Boolean(m))
          : [];
        const desiredSecondary = secondaryRemotePeer
          ? modelOverride.trim() ||
            selectModelForWorker(
              secondaryRemotePeer,
              remotePrefs,
              secondaryTier.Model,
            ) ||
            secondaryTier.Model
          : env.AI_SECONDARY_MODEL?.trim() ||
            modelOverride.trim() ||
            secondaryTier.Model;
        const secResolved = await resolveOllamaModel({
          desiredModel: desiredSecondary,
          fetchImpl,
          freeVramGb: secondaryGpu?.FreeGb ?? null,
          logPrefix: `${logPrefix}:secondary`,
          ollamaHost: secondaryHost,
          preferredModels: remotePrefs,
          profile,
          tierName: secondaryTier.Name,
          useCpuOffload: secondaryUseCpuOffload,
        });
        secondaryModel = secResolved.model;
        const secConcInfo = computeVramSafeConcurrency({
          envConcurrency: env.AI_SECONDARY_CONCURRENCY || "",
          freeVramGb: secondaryGpu ? secondaryGpu.FreeGb : 0,
          kvCacheType: env.OLLAMA_KV_CACHE_TYPE || "f16",
          maxSlotsCap: env.AI_SECONDARY_CONCURRENCY ? 4 : 1,
          modelName: secondaryModel,
          modelSizeBytes: secResolved.sizeBytes,
          numCtx: perFileNumCtx,
          ollamaNumParallel: env.OLLAMA_NUM_PARALLEL || "",
          useCpuOffload: secondaryUseCpuOffload,
        });
        secondaryConcurrency = Math.max(
          1,
          Math.min(secConcInfo.concurrency, fileDiffs.length),
        );
        secondaryReason = secondaryRemotePeer
          ? `remote-peer, ${secConcInfo.reason}`
          : `peer, ${secConcInfo.reason}`;
      } else {
        const desiredSecondary = env.AI_SECONDARY_MODEL?.trim() || "qwen3.5:4b";
        const secResolved = await resolveOllamaModel({
          desiredModel: desiredSecondary,
          fetchImpl,
          freeVramGb: secondaryGpu?.FreeGb ?? null,
          logPrefix: `${logPrefix}:secondary`,
          ollamaHost: secondaryHost,
          profile: "Commit",
          tierName: "Compact",
          useCpuOffload: false,
        });
        secondaryModel = secResolved.model;
        const secConc = Number.parseInt(
          env.AI_SECONDARY_CONCURRENCY || "1",
          10,
        );
        secondaryConcurrency =
          Number.isFinite(secConc) && secConc > 0 ? secConc : 1;
        secondaryReason = "simple-only";
      }
    } catch (err) {
      const msg = err instanceof Error ? err.message : String(err);
      process.stderr.write(
        `[${logPrefix}] Note: Secondary Ollama at ${secondaryHost} not reachable (${msg}); using primary GPU only.\n`,
      );
    }
  }

  const defaultBatchChars = preferSingleMegaSlot
    ? slotConfig.singleSlotBatchChars
    : slotConfig.multiSlotBatchChars;
  const effectiveBatchChars =
    maxCharsPerBatch > 0
      ? maxCharsPerBatch
      : Number.parseInt(env.AI_MAP_BATCH_CHARS || "", 10) || defaultBatchChars;

  let primaryQueue: WorkItem[][];
  let secondaryQueue: WorkItem[][];
  let totalBatches: number;

  if (secondaryConcurrency > 0 && secondaryPeerMode) {
    // Peer dual-GPU mode: use a single dynamic shared queue packed by module so related files
    // stay together and faster GPUs pull batches immediately when free.
    const sharedQueue = packItemsByModule(
      uncachedItems,
      effectiveBatchChars,
      maxFilesPerBatch,
    );
    const totalDiffChars = uncachedItems.reduce(
      (acc, it) => acc + it.Patch.length,
      0,
    );
    const totalDiffLines = uncachedItems.reduce(
      (acc, it) => acc + it.TotalLines,
      0,
    );
    const decision = evaluateSecondaryGpuRouting({
      env,
      filesCount: uncachedItems.length,
      primaryConcurrency,
      primaryGpuName: primaryGpu?.Name ?? "Primary GPU",
      secondaryGpuName: secondaryGpu?.Name ?? "Secondary GPU",
      totalBatches: sharedQueue.length,
      totalChars: totalDiffChars,
      totalLines: totalDiffLines,
    });
    if (!decision.useSecondary) {
      secondaryConcurrency = 0;
      process.stderr.write(
        `[${logPrefix}] Smart GPU routing: skipping ${secondaryGpu?.Name ?? "secondary GPU"} (${decision.reason}; set AI_FORCE_ALL_GPUS=1 to force all GPUs).\n`,
      );
    } else if (verboseLog || decision.mode === "force-all") {
      process.stderr.write(
        `[${logPrefix}] Smart GPU routing: using ${secondaryGpu?.Name ?? "secondary GPU"} (${decision.reason}).\n`,
      );
    }
    primaryQueue = sharedQueue;
    secondaryQueue = sharedQueue;
    totalBatches = sharedQueue.length;
  } else {
    const primaryQueueItems: WorkItem[] = [];
    const secondaryQueueItems: WorkItem[] = [];
    for (const item of uncachedItems) {
      if (secondaryConcurrency > 0 && item.Simple) {
        secondaryQueueItems.push(item);
      } else {
        primaryQueueItems.push(item);
      }
    }
    primaryQueue = packItemsByModule(
      primaryQueueItems,
      effectiveBatchChars,
      maxFilesPerBatch,
    );
    secondaryQueue = packItemsByModule(
      secondaryQueueItems,
      effectiveBatchChars,
      maxFilesPerBatch,
    );
    totalBatches = primaryQueue.length + secondaryQueue.length;
  }

  // Resolve eligible extra remote LAN peers now so primary slot capping and fair
  // batch budgeting account for every active GPU/peer participating in the run.
  const activeExtraPeers: Array<{
    peer: DiscoveredOllamaWorker;
    model: string;
    displayLabel: string;
  }> = [];
  if (extraRemotePeers.length > 0 && totalBatches >= 2) {
    for (const peer of extraRemotePeers) {
      const preferredPeerModels = [
        peer.configuredModel,
        ...(peer.preferredModels ?? []),
        "qwen4:35b-a3b",
        "hf.co/bartowski/Nemotron-Labs-Cascade-3-30B-A3B-GGUF:Q4_0",
        "qwen3.6:35b-a3b",
        "qwen3-coder:30b",
        "qwen3-coder-next",
        "glm-4.7-flash",
        "gemma4:26b",
        "gemma4:12b",
        secondaryModel,
        model,
        "qwen2.5-coder:14b",
        "qwen2.5-coder:7b",
      ].filter((m): m is string => Boolean(m));
      const peerModel = selectModelForWorker(peer, preferredPeerModels, model);
      if (!peerModel) continue;
      const peerDisplayLabel = peer.gpu
        ? `${peer.gpu} [${peer.id}]`
        : peer.label || peer.id;
      activeExtraPeers.push({
        displayLabel: peerDisplayLabel,
        model: peerModel,
        peer,
      });
    }
  }

  const hasPeerWorkers =
    secondaryConcurrency > 0 || activeExtraPeers.length > 0;
  const finalPrimarySlotCap = resolveHostMaxSlotsCap({
    hasPeerWorkers,
    isLocalHost: primaryIsLocalHost,
    ollamaNumParallel: env.OLLAMA_NUM_PARALLEL || "",
    preferSingleMegaSlot,
  });
  concurrencyInfo = computeVramSafeConcurrency({
    envConcurrency: env.AI_MAP_CONCURRENCY || "",
    freeVramGb: primaryGpu ? primaryGpu.FreeGb : 0,
    kvCacheType: env.OLLAMA_KV_CACHE_TYPE || "f16",
    maxConcurrencyOverride: maxConcurrency,
    maxSlotsCap: finalPrimarySlotCap.maxSlotsCap,
    modelName: model,
    modelSizeBytes,
    numCtx: perFileNumCtx,
    ollamaNumParallel: env.OLLAMA_NUM_PARALLEL || "",
    useCpuOffload,
  });
  const peersSharingPrimaryQueue =
    (secondaryConcurrency > 0 && primaryQueue === secondaryQueue ? 1 : 0) +
    activeExtraPeers.length;
  primaryConcurrency = computeFairHostSlotCount({
    otherActiveHostCount: peersSharingPrimaryQueue,
    requestedSlots: concurrencyInfo.concurrency,
    sharesQueueWithPeers: peersSharingPrimaryQueue > 0,
    totalBatches: primaryQueue.length,
  });
  if (secondaryConcurrency > 1) {
    const peersSharingSecondaryQueue =
      primaryQueue === secondaryQueue ? 1 + activeExtraPeers.length : 0;
    secondaryConcurrency = computeFairHostSlotCount({
      otherActiveHostCount: peersSharingSecondaryQueue,
      requestedSlots: secondaryConcurrency,
      sharesQueueWithPeers: peersSharingSecondaryQueue > 0,
      totalBatches: secondaryQueue.length,
    });
  }

  const primaryConcurrencyReason =
    !env.AI_MAP_CONCURRENCY &&
    maxConcurrency <= 0 &&
    !useCpuOffload &&
    finalPrimarySlotCap.maxSlotsCap === 1
      ? `${concurrencyInfo.reason}, capped to 1 slot (${finalPrimarySlotCap.reason})`
      : concurrencyInfo.reason;

  const timeStr = () => new Date().toTimeString().slice(0, 8);
  const mapStartMs = Date.now();
  const secGpuTag = secondaryGpu ? ` ${secondaryGpu.Name},` : "";
  const secTag =
    secondaryConcurrency > 0
      ? ` + secondary=${secondaryHost} (${secGpuTag} ${secondaryModel}, concurrency=${secondaryConcurrency}, ${secondaryReason})`
      : "";
  if (
    discreteGpus.length >= 2 &&
    !secondaryHost &&
    !hadSecondaryHostInitially &&
    !DISABLED_HOST_VALUES.has(
      (env.AI_SECONDARY_OLLAMA_HOST || "").trim().toLowerCase(),
    )
  ) {
    process.stderr.write(
      `[${logPrefix}] Tip: ${discreteGpus.length} discrete GPUs detected (${secondaryGpu?.Name ?? "secondary GPU"} idle); run '.\\mod.ps1 egpu' to start secondary Ollama on :11435 for dual-GPU parallel mode.\n`,
    );
  }
  const cacheTag = cacheHits > 0 ? `, ${cacheHits} cached` : "";
  const fastTag = fastPathTotal > 0 ? `, ${fastPathTotal} fast-pathed` : "";
  writeAiStderr(
    `[${logPrefix}] Map-reduce: summarizing ${uncachedItems.length} files${cacheTag}${fastTag} with ${model} (concurrency=${primaryConcurrency}, ${primaryConcurrencyReason}, num_ctx=${perFileNumCtx}, gpu=${!useCpuOffload})${secTag}... (start ${timeStr()})`,
    "Cyan",
  );
  appendAiRunLog(
    {
      details: {
        files: fileDiffs.length,
        primary_conc: primaryConcurrency,
        primary_gpu: primaryGpu?.Name ?? "Default",
        primary_host: ollamaHost,
        primary_model: model,
        secondary_conc: secondaryConcurrency || undefined,
        secondary_gpu:
          secondaryConcurrency > 0
            ? (secondaryGpu?.Name ?? "Secondary")
            : undefined,
        secondary_host: secondaryConcurrency > 0 ? secondaryHost : undefined,
        secondary_mode:
          secondaryConcurrency > 0
            ? secondaryPeerMode
              ? "peer"
              : "simple-only"
            : undefined,
        secondary_model: secondaryConcurrency > 0 ? secondaryModel : undefined,
      },
      event: "map-reduce:start",
      logPrefix,
    },
    { env },
  );

  let doneCount = cacheHits;

  const abortController = new AbortController();
  const onSigInt = () => abortController.abort();
  process.once("SIGINT", onSigInt);

  const useListr = shouldUseListrUi(env);
  let batchSeq = 0;

  interface WorkerTaskHooks {
    onBenched?: (reason: string) => void;
    onBatchDone?: (
      filesInBatch: number,
      batchNum: number,
      filePaths: string[],
    ) => void;
    onModelSwitch?: (newModel: string) => void;
    setOutput: (output: string) => void;
    setTitle: (title: string) => void;
    skip?: (reason: string) => void;
  }

  interface InFlightBatch {
    id: number;
    batch: WorkItem[];
    batchDesc: string;
    host: string;
    controller: AbortController;
    racerController?: AbortController;
    raced: boolean;
    done: boolean;
  }

  const inFlightBatches = new Map<number, InFlightBatch>();
  const hostTokPerSec = new Map<string, number>();
  const activeWorkerHosts = new Set<string>();
  const hostParamsByUrl = new Map<string, number>();
  const activeModelByHost = new Map<string, string>();
  const benchedHosts = new Set<string>();
  const consecutiveErrorsByHost = new Map<string, number>();
  const failedModelsByHost = new Map<string, Set<string>>();
  const hostRecoveryCount = new Map<string, number>();
  const batchRequeueCount = new Map<string, number>();
  const MAX_CONSECUTIVE_HOST_ERRORS = 3;
  const MAX_BATCH_REQUEUES = 2;
  const MAX_HOST_RECOVERIES = 2;
  let totalPrimaryBatches = 0;
  let totalSecondaryBatches = 0;
  let totalDeferredBatches = 0;
  let totalSecondaryCancelled = 0;
  let totalDeferredCancelled = 0;
  let totalPrimaryFiles = 0;
  let totalSecondaryFiles = 0;
  let totalDeferredFiles = 0;
  const primaryTpsSamples: number[] = [];
  const secondaryTpsSamples: number[] = [];
  const deferredTpsSamples: number[] = [];
  let deferredLiveGpu: GpuVramInfo | null = null;
  let deferredResolvedModel = "";

  const waveCounts = new Map<number, number>();
  const waveResolvers = new Map<number, () => void>();
  const wavePromises = new Map<number, Promise<void>>();
  const markWaveClaimed = (wave: number) => {
    const remaining = (waveCounts.get(wave) ?? 0) - 1;
    waveCounts.set(wave, remaining);
    if (remaining <= 0) {
      waveResolvers.get(wave)?.();
    }
  };
  const releaseAllWaves = () => {
    for (const resolve of waveResolvers.values()) {
      resolve();
    }
  };
  abortController.signal.addEventListener("abort", releaseAllWaves, {
    once: true,
  });

  const runWorker = async (
    queue: WorkItem[][],
    fallbackQueue: WorkItem[][] | null,
    workerHost: string,
    workerModel: string,
    workerUseCpuOffload: boolean,
    queueLabel: string,
    workerDisplayName: string,
    pullFromBack: boolean,
    slotIndex: number,
    hooks?: WorkerTaskHooks,
    workerOpts?: { gpuLabel?: string; skipWaveSync?: boolean },
  ) => {
    const skipWaveSync = Boolean(workerOpts?.skipWaveSync);
    const titlePrefix = workerDisplayName ? `${workerDisplayName} — ` : "";
    const telemetryLabel =
      workerOpts?.gpuLabel || workerDisplayName || workerHost;
    let activeWorkerModel = workerModel;
    let workerBenchedReason: string | null = null;
    let workerDeferredWeakReason: string | null = null;
    let workerFilesDone = 0;
    let workerBatchesDone = 0;
    let workerSpecWins = 0;
    let workerSpecCancelled = 0;
    const workerStartMs = Date.now();
    let initialWaveSignaled = false;
    const signalInitialWave = () => {
      if (!skipWaveSync && !initialWaveSignaled) {
        initialWaveSignaled = true;
        markWaveClaimed(slotIndex);
      }
    };

    try {
      if (!skipWaveSync && slotIndex > 0 && !abortController.signal.aborted) {
        const prevWavePromise = wavePromises.get(slotIndex - 1);
        if (prevWavePromise) {
          await prevWavePromise;
        }
      }

      while (!abortController.signal.aborted) {
        if (benchedHosts.has(workerHost)) break;
        const nextFrom = (q: WorkItem[][]) =>
          pullFromBack ? q.pop() : q.shift();
        let batch =
          nextFrom(queue) ??
          (fallbackQueue ? nextFrom(fallbackQueue) : undefined);
        let speculativeTarget: InFlightBatch | null = null;

        if (!batch || batch.length === 0) {
          // Speculative straggler takeover: only let a faster GPU race a slower GPU's
          // remaining tail batch (never pile slower peers onto a faster GPU).
          for (const candidate of inFlightBatches.values()) {
            if (
              shouldSpeculativelyRaceBatch({
                candidateDone: candidate.done,
                candidateHost: candidate.host,
                candidateRaced: candidate.raced,
                hostTokPerSec,
                queueLabel,
                secondaryPeerMode,
                workerDone: abortController.signal.aborted,
                workerHost,
              })
            ) {
              candidate.raced = true;
              speculativeTarget = candidate;
              batch = candidate.batch;
              break;
            }
          }
          if (!batch || batch.length === 0) break;
        }

        // Weak-model Analysis guard: keep <=8B workers off complex Production C# when
        // unbenched >=12B peers are actively available in the run.
        const maxPeerParamsB = Math.max(
          0,
          ...Array.from(hostParamsByUrl.entries())
            .filter(([h]) => h !== workerHost && !benchedHosts.has(h))
            .map(([, p]) => p),
        );
        const workerParamsB = estimateModelParamsB(activeWorkerModel);
        if (
          !speculativeTarget &&
          isWeakAnalysisWorker({
            env,
            maxPeerParamsB,
            profile,
            workerParamsB,
          }) &&
          batch.some(
            (it) => !it.Simple && getFileCategory(it.Path) === "Production",
          )
        ) {
          queue.push(batch);
          workerDeferredWeakReason = `deferring complex C# to >=12B peers`;
          break;
        }

        const myBatchNum = speculativeTarget
          ? speculativeTarget.id
          : ++batchSeq;
        const batchStartMs = Date.now();
        const previewNames = batch
          .slice(0, 2)
          .map((b) => path.posix.basename(b.Path.replace(/\\/g, "/")))
          .join(", ");
        const moreSuffix = batch.length > 2 ? ` +${batch.length - 2} more` : "";
        const batchDesc = speculativeTarget
          ? `Speculative ${speculativeTarget.batchDesc}`
          : `Batch ${myBatchNum}/${totalBatches} (${batch.length} file${batch.length === 1 ? "" : "s"}: ${previewNames}${moreSuffix})`;

        const batchController = new AbortController();
        const onGlobalAbort = () => batchController.abort();
        abortController.signal.addEventListener("abort", onGlobalAbort, {
          once: true,
        });

        let ownInFlight: InFlightBatch | null = null;
        if (speculativeTarget) {
          speculativeTarget.racerController = batchController;
          if (speculativeTarget.done) {
            batchController.abort();
          }
        } else {
          ownInFlight = {
            batch,
            batchDesc,
            controller: batchController,
            done: false,
            host: workerHost,
            id: myBatchNum,
            raced: false,
          };
          inFlightBatches.set(myBatchNum, ownInFlight);
        }

        // Release the next slot wave now that this worker has synchronously claimed
        // its initial batch and registered it in `inFlightBatches`.
        signalInitialWave();

        let livePhase = "prefilling...";
        let tick: ReturnType<typeof setInterval> | null = null;
        if (hooks) {
          hooks.setTitle(`${titlePrefix}${batchDesc} [${livePhase}]`);
          tick = setInterval(() => {
            const sec = Math.round((Date.now() - batchStartMs) / 1000);
            hooks.setTitle(
              `${titlePrefix}${batchDesc} [${livePhase}] (${sec}s)`,
            );
          }, 500);
          if (typeof tick.unref === "function") tick.unref();
        }

        let batchOut: {
          resultsByPath: Map<string, SingleFileSummaryResult>;
          intraConnections: CrossFileConnection[];
        };
        try {
          batchOut = await summarizeFileBatch({
            batch,
            fetchImpl,
            model: activeWorkerModel,
            numCtx: perFileNumCtx,
            ollamaHost: workerHost,
            onProgress: hooks
              ? ({ phase, tokens, tokPerSec, filesEmitted }) => {
                  if (phase === "thinking") {
                    livePhase = `thinking: ${tokens} tok @ ${tokPerSec.toFixed(1)} tok/s`;
                    return;
                  }
                  const fileProg =
                    batch.length > 1 && filesEmitted > 0
                      ? `${Math.min(filesEmitted, batch.length)}/${batch.length} files, `
                      : "";
                  livePhase = `${fileProg}${tokens} tok @ ${tokPerSec.toFixed(1)} tok/s`;
                }
              : undefined,
            signal: batchController.signal,
            timeoutSec,
            useCpuOffload: workerUseCpuOffload,
          });
        } finally {
          if (tick) clearInterval(tick);
          abortController.signal.removeEventListener("abort", onGlobalAbort);
          if (ownInFlight) {
            inFlightBatches.delete(myBatchNum);
          }
          if (
            speculativeTarget &&
            speculativeTarget.racerController === batchController
          ) {
            speculativeTarget.racerController = undefined;
          }
        }

        const tracked = speculativeTarget ?? ownInFlight;
        const batchElapsedMs = Date.now() - batchStartMs;
        const batchDiffLines = batch.reduce(
          (acc, it) => acc + it.TotalLines,
          0,
        );
        const batchDiffChars = batch.reduce(
          (acc, it) => acc + it.Patch.length,
          0,
        );
        const batchFileTypes = summarizeFileTypes(batch.map((b) => b.Path));
        const batchCatBreakdown = getChangedFileBreakdown(
          batch.map((b) => b.Path),
        );
        const batchFileCategories = [
          batchCatBreakdown.Production.length > 0
            ? `Prod:${batchCatBreakdown.Production.length}`
            : "",
          batchCatBreakdown.Tests.length > 0
            ? `Tests:${batchCatBreakdown.Tests.length}`
            : "",
          batchCatBreakdown.Other.length > 0
            ? `Other:${batchCatBreakdown.Other.length}`
            : "",
        ]
          .filter(Boolean)
          .join(",");
        const workerGpuInfo =
          queueLabel === "secondary"
            ? secondaryGpu
            : queueLabel === "primary"
              ? primaryGpu
              : queueLabel === "deferred"
                ? (deferredLiveGpu ?? deferredBusyGpu?.gpu ?? null)
                : null;
        if (tracked?.done || batchController.signal.aborted) {
          workerSpecCancelled += 1;
          if (queueLabel === "secondary") totalSecondaryCancelled += 1;
          else if (queueLabel === "deferred") totalDeferredCancelled += 1;
          // Do not record user-initiated SIGINT aborts as GPU speculative cancellations.
          if (!abortController.signal.aborted) {
            recordGpuRunStat(
              {
                diffChars: batchDiffChars,
                diffLines: batchDiffLines,
                elapsedMs: batchElapsedMs,
                evalTokens: 0,
                fileCategories: batchFileCategories,
                filesCount: batch.length,
                fileTypes: batchFileTypes,
                gpuName: workerGpuInfo?.Name ?? telemetryLabel,
                gpuVendor: workerGpuInfo?.Vendor ?? "Unknown",
                host: workerHost,
                model: activeWorkerModel,
                outcome: "cancelled",
                promptTokens: 0,
                taskKind: "batch",
                tokPerSec: 0,
              },
              { env },
            );
          }
          appendAiRunLog(
            {
              details: {
                batch: `${myBatchNum}/${totalBatches}`,
                host: workerHost,
                model: activeWorkerModel,
                speculative: "cancelled",
                worker: telemetryLabel,
              },
              event: "map-reduce:batch",
              logPrefix,
            },
            { env },
          );
          continue;
        }
        const allFilesErrored =
          batch.length > 0 &&
          batch.every(
            (it) => batchOut.resultsByPath.get(it.Path)?.TokensPerSec === "err",
          );
        if (allFilesErrored) {
          const firstErr =
            batch
              .map((it) => batchOut.resultsByPath.get(it.Path)?.ErrorMessage)
              .find(Boolean) ?? "request failed";
          const errCount = (consecutiveErrorsByHost.get(workerHost) ?? 0) + 1;
          consecutiveErrorsByHost.set(workerHost, errCount);
          const otherHealthyHosts = Array.from(activeWorkerHosts).filter(
            (h) => h !== workerHost && !benchedHosts.has(h),
          );
          const batchKey = batch.map((b) => b.Path).join("|");
          const prevRequeues = batchRequeueCount.get(batchKey) ?? 0;

          if (
            otherHealthyHosts.length > 0 &&
            prevRequeues < MAX_BATCH_REQUEUES
          ) {
            recordGpuRunStat(
              {
                diffChars: batchDiffChars,
                diffLines: batchDiffLines,
                elapsedMs: batchElapsedMs,
                evalTokens: 0,
                fileCategories: batchFileCategories,
                filesCount: batch.length,
                fileTypes: batchFileTypes,
                gpuName: workerGpuInfo?.Name ?? telemetryLabel,
                gpuVendor: workerGpuInfo?.Vendor ?? "Unknown",
                host: workerHost,
                model: activeWorkerModel,
                outcome: "error",
                promptTokens: 0,
                taskKind: "batch",
                tokPerSec: 0,
              },
              { env },
            );
            appendAiRunLog(
              {
                details: {
                  batch: `${myBatchNum}/${totalBatches}`,
                  elapsed_s: (batchElapsedMs / 1000).toFixed(1),
                  error: firstErr,
                  files: batch.length,
                  host: workerHost,
                  model: activeWorkerModel,
                  requeued: prevRequeues + 1,
                  tok_s: "err",
                  worker: telemetryLabel,
                },
                event: "map-reduce:batch",
                logPrefix,
              },
              { env },
            );
            if (!speculativeTarget) {
              batchRequeueCount.set(batchKey, prevRequeues + 1);
              // Put back on the shared primary queue so a healthy worker summarizes it
              primaryQueue.unshift(batch);
            }
            if (errCount >= MAX_CONSECUTIVE_HOST_ERRORS) {
              const pureConnErr = isPureConnectionError(firstErr);
              const isTimeoutOrTransport =
                isBatchTimeoutOrTransportError(firstErr);

              // Step 1: Try falling back to another installed model on this same GPU host
              if (!pureConnErr) {
                const failedSet =
                  failedModelsByHost.get(workerHost) ?? new Set<string>();
                failedSet.add(activeWorkerModel);
                failedModelsByHost.set(workerHost, failedSet);
                try {
                  const installed = await listOllamaModels(
                    workerHost,
                    5000,
                    fetchImpl,
                  );
                  const fallbackModel = selectFallbackModelForHost(
                    installed,
                    failedSet,
                    workerGpuInfo?.FreeGb ?? null,
                    profile,
                  );
                  if (fallbackModel) {
                    const prevModel = activeWorkerModel;
                    activeWorkerModel = fallbackModel;
                    activeModelByHost.set(workerHost, fallbackModel);
                    hostParamsByUrl.set(
                      workerHost,
                      estimateModelParamsB(fallbackModel),
                    );
                    consecutiveErrorsByHost.set(workerHost, 0);
                    const switchMsg = `[${logPrefix}] Switching ${telemetryLabel} (${workerHost}) from ${prevModel} to ${fallbackModel} after ${errCount} consecutive errors (${firstErr}).`;
                    if (!hooks) {
                      writeAiStderr(switchMsg, "Yellow");
                    } else {
                      hooks.onModelSwitch?.(fallbackModel);
                      hooks.setTitle(
                        `${titlePrefix}Switched to ${fallbackModel} after ${errCount} errors on ${prevModel}`,
                      );
                    }
                    appendAiRunLog(
                      {
                        details: {
                          consecutive_errors: errCount,
                          error: firstErr,
                          fallback_model: fallbackModel,
                          host: workerHost,
                          prev_model: prevModel,
                          worker: telemetryLabel,
                        },
                        event: "map-reduce:worker-model-fallback",
                        logPrefix,
                      },
                      { env },
                    );
                    continue;
                  }
                } catch {
                  // Host unreachable; fall through to bench/cooldown logic
                }
              }

              // Step 2: Mark benched and optionally attempt bounded cooldown recovery
              benchedHosts.add(workerHost);
              workerBenchedReason = `${errCount} consecutive errors (${firstErr.slice(0, 60)})`;
              const benchMsg = `[${logPrefix}] Benching ${telemetryLabel} (${workerHost}) after ${errCount} consecutive batch errors (${firstErr}); reassigning remaining batches to healthy workers.`;
              if (!hooks) {
                writeAiStderr(benchMsg, "Yellow");
              } else {
                hooks.setTitle(
                  `⚠ ${titlePrefix}benched: ${workerBenchedReason}`,
                );
                hooks.onBenched?.(workerBenchedReason);
              }
              appendAiRunLog(
                {
                  details: {
                    consecutive_errors: errCount,
                    error: firstErr,
                    host: workerHost,
                    model: activeWorkerModel,
                    worker: telemetryLabel,
                  },
                  event: "map-reduce:worker-benched",
                  logPrefix,
                },
                { env },
              );

              const recoveriesSoFar = hostRecoveryCount.get(workerHost) ?? 0;
              if (
                isTimeoutOrTransport &&
                !isPureHttp500Only(firstErr) &&
                recoveriesSoFar < MAX_HOST_RECOVERIES &&
                effectiveRecoveryCooldownMs > 0 &&
                queue.length > 0 &&
                otherHealthyHosts.length > 0
              ) {
                const deadline = Date.now() + effectiveRecoveryCooldownMs;
                while (
                  Date.now() < deadline &&
                  !abortController.signal.aborted &&
                  queue.length > 0 &&
                  !allActiveWorkersDone
                ) {
                  await new Promise((r) =>
                    setTimeout(
                      r,
                      Math.min(250, Math.max(10, deadline - Date.now())),
                    ),
                  );
                }
                if (
                  !abortController.signal.aborted &&
                  queue.length > 0 &&
                  !allActiveWorkersDone
                ) {
                  try {
                    await fetchJson(
                      `${workerHost}/api/tags`,
                      { method: "GET" },
                      3000,
                      fetchImpl,
                    );
                    hostRecoveryCount.set(workerHost, recoveriesSoFar + 1);
                    benchedHosts.delete(workerHost);
                    consecutiveErrorsByHost.set(workerHost, 0);
                    workerBenchedReason = null;
                    appendAiRunLog(
                      {
                        details: {
                          host: workerHost,
                          model: activeWorkerModel,
                          recovery: recoveriesSoFar + 1,
                          worker: telemetryLabel,
                        },
                        event: "map-reduce:worker-recovered",
                        logPrefix,
                      },
                      { env },
                    );
                    if (hooks) {
                      hooks.setTitle(
                        `${titlePrefix}Recovered and rejoining queue (${activeWorkerModel})`,
                      );
                    }
                    continue;
                  } catch {
                    // Stay benched
                  }
                }
              }
              break;
            }
            continue;
          }
        } else {
          consecutiveErrorsByHost.set(workerHost, 0);
        }

        let specOutcome: "won-takeover" | "won-original" | undefined;
        if (tracked) {
          tracked.done = true;
          if (speculativeTarget) {
            workerSpecWins += 1;
            specOutcome = "won-takeover";
            speculativeTarget.controller.abort();
          } else if (tracked.raced) {
            workerSpecWins += 1;
            specOutcome = "won-original";
            tracked.racerController?.abort();
          }
        }

        workerBatchesDone += 1;
        if (queueLabel === "secondary") {
          totalSecondaryBatches += 1;
          totalSecondaryFiles += batch.length;
        } else if (queueLabel === "primary") {
          totalPrimaryBatches += 1;
          totalPrimaryFiles += batch.length;
        } else if (queueLabel === "deferred") {
          totalDeferredBatches += 1;
          totalDeferredFiles += batch.length;
        }
        if (batchOut.intraConnections.length > 0) {
          intraConnections.push(...batchOut.intraConnections);
        }

        const labelTag = secondaryConcurrency > 0 ? ` [${queueLabel}]` : "";
        const batchTag = batch.length > 1 ? ` [batch:${batch.length}]` : "";
        let lastTps = "";

        for (const item of batch) {
          const resObj = batchOut.resultsByPath.get(item.Path);
          if (!resObj) continue;

          doneCount += 1;
          workerFilesDone += 1;
          lastTps = resObj.TokensPerSec;
          summaryByIndex[item.Index] = resObj.Entry;
          if (resolvedFileCachePath && resObj.TokensPerSec !== "err") {
            const writeBucket = modelQualityBucket(activeWorkerModel);
            const writeHash =
              writeBucket === "standard"
                ? item.PatchHash
                : computeFilePatchHash(item.Path, item.Patch, writeBucket);
            appendFileSummaryCacheEntry(
              resolvedFileCachePath,
              writeHash,
              resObj.Entry,
              { model: activeWorkerModel },
            );
          }

          if (
            (resObj.RiskLevel === "Medium" || resObj.RiskLevel === "High") &&
            resObj.RiskText
          ) {
            actionableRisks.push({
              Area: resObj.RiskArea,
              File: item.Path,
              Level: resObj.RiskLevel,
              Risk: resObj.RiskText,
            });
          }

          if (!hooks) {
            if (verboseLog) {
              const truncTag = item.Truncated
                ? ` [TRUNCATED from ${item.RawChars} chars]`
                : "";
              const lineColor: AnsiColor = item.Truncated ? "Yellow" : "Green";
              writeAiStderr(
                `[${logPrefix}][verbose] (${doneCount}/${items.length})${labelTag}${batchTag} ${item.Path}: +${item.AddedLines}/-${item.RemovedLines} (${item.TotalLines} diff lines, ${item.RawChars} chars)${truncTag} | ${resObj.ElapsedSec.toFixed(2)}s | in=${resObj.PromptTokens} out=${resObj.EvalTokens} tok (${resObj.TokensPerSec} tok/s)`,
                lineColor,
              );
            } else {
              writeAiStderr(
                `[${logPrefix}] Summarized (${doneCount}/${items.length})${labelTag}${batchTag}: ${item.Path} (${resObj.ElapsedSec.toFixed(1)}s)`,
                "Green",
              );
            }
          }
        }

        const batchSec = ((Date.now() - batchStartMs) / 1000).toFixed(1);
        let batchPromptTok = 0;
        let batchEvalTok = 0;
        for (const item of batch) {
          const resObj = batchOut.resultsByPath.get(item.Path);
          if (resObj) {
            batchPromptTok += resObj.PromptTokens;
            batchEvalTok += resObj.EvalTokens;
          }
        }
        const parsedTps = Number.parseFloat(lastTps);
        if (Number.isFinite(parsedTps) && parsedTps > 0) {
          hostTokPerSec.set(workerHost, parsedTps);
          if (queueLabel === "secondary") secondaryTpsSamples.push(parsedTps);
          else if (queueLabel === "primary") primaryTpsSamples.push(parsedTps);
          else if (queueLabel === "deferred")
            deferredTpsSamples.push(parsedTps);
        }
        recordGpuRunStat(
          {
            diffChars: batchDiffChars,
            diffLines: batchDiffLines,
            elapsedMs: batchElapsedMs,
            evalTokens: batchEvalTok,
            fileCategories: batchFileCategories,
            filesCount: batch.length,
            fileTypes: batchFileTypes,
            gpuName: workerGpuInfo?.Name ?? telemetryLabel,
            gpuVendor: workerGpuInfo?.Vendor ?? "Unknown",
            host: workerHost,
            model: activeWorkerModel,
            outcome: specOutcome ?? "completed",
            promptTokens: batchPromptTok,
            taskKind: "batch",
            tokPerSec: Number.isFinite(parsedTps) ? parsedTps : 0,
          },
          { env },
        );
        appendAiRunLog(
          {
            details: {
              batch: `${myBatchNum}/${totalBatches}`,
              elapsed_s: batchSec,
              files: batch.length,
              host: workerHost,
              model: activeWorkerModel,
              speculative: specOutcome,
              tok_s: lastTps && lastTps !== "n/a" ? lastTps : undefined,
              worker: telemetryLabel,
            },
            event: "map-reduce:batch",
            logPrefix,
          },
          { env },
        );

        if (hooks) {
          hooks.onBatchDone?.(
            batch.length,
            myBatchNum,
            batch.map((b) => b.Path),
          );
          const tpsSuffix =
            lastTps && lastTps !== "n/a" ? `, ${lastTps} tok/s` : "";
          const specSuffix = specOutcome ? ` [${specOutcome}]` : "";
          hooks.setOutput(
            `Last: ${previewNames}${moreSuffix} (${batchSec}s${tpsSuffix})${specSuffix}`,
          );
        }
      }
    } finally {
      signalInitialWave();
    }

    if (hooks) {
      const workerSec = ((Date.now() - workerStartMs) / 1000).toFixed(1);
      const specNotes: string[] = [];
      if (workerSpecWins > 0) specNotes.push(`${workerSpecWins} race won`);
      if (workerSpecCancelled > 0)
        specNotes.push(`${workerSpecCancelled} cancelled — other GPU won`);
      const specTag = specNotes.length > 0 ? ` [${specNotes.join(", ")}]` : "";
      if (workerBenchedReason) {
        hooks.setTitle(
          `⚠ ${titlePrefix}benched: ${workerBenchedReason} (${workerFilesDone} file(s) in ${workerBatchesDone} batch(es), ${workerSec}s)`,
        );
        hooks.onBenched?.(workerBenchedReason);
        hooks.skip?.(workerBenchedReason);
      } else if (workerDeferredWeakReason) {
        hooks.setTitle(
          `${titlePrefix}${workerFilesDone} tail/simple file(s) done; ${workerDeferredWeakReason} (${workerSec}s)`,
        );
      } else {
        hooks.setTitle(
          workerBatchesDone > 0
            ? `${titlePrefix}${workerFilesDone} file(s) in ${workerBatchesDone} batch(es) (${workerSec}s)${specTag}`
            : `${titlePrefix}idle (${workerSec}s)${specTag}`,
        );
      }
    }
  };

  interface WorkerSpec {
    queue: WorkItem[][];
    fallbackQueue: WorkItem[][] | null;
    host: string;
    model: string;
    useCpuOffload: boolean;
    queueLabel: string;
    displayName: string;
    gpuLabel?: string;
    pullFromBack: boolean;
    slotIndex: number;
  }

  const primaryGpuLabel = primaryGpu
    ? primaryGpu.Name
    : `Ollama (${ollamaHost})`;
  const secondaryGpuLabel = secondaryRemotePeer
    ? secondaryRemotePeer.gpu
      ? `${secondaryRemotePeer.gpu} [${secondaryRemotePeer.id}]`
      : secondaryRemotePeer.label
    : secondaryGpu
      ? secondaryGpu.Name
      : `Ollama (${secondaryHost})`;

  interface GpuGroupSpec {
    title: string;
    workers: WorkerSpec[];
  }

  const gpuGroups: GpuGroupSpec[] = [];
  if (primaryConcurrency > 0) {
    const primaryWorkers: WorkerSpec[] = [];
    for (let i = 0; i < primaryConcurrency; i++) {
      primaryWorkers.push({
        displayName: primaryConcurrency === 1 ? "" : `Slot ${i + 1}`,
        fallbackQueue: primaryQueue === secondaryQueue ? null : secondaryQueue,
        gpuLabel: primaryGpuLabel,
        host: ollamaHost,
        model,
        pullFromBack: false,
        queue: primaryQueue,
        queueLabel: "primary",
        slotIndex: i,
        useCpuOffload,
      });
    }
    const slotSuffix =
      primaryConcurrency > 1 ? ` (${primaryConcurrency} slots)` : "";
    gpuGroups.push({
      title: `${primaryGpuLabel} | ${model}${slotSuffix}`,
      workers: primaryWorkers,
    });
  }
  if (secondaryConcurrency > 0) {
    const secondaryWorkers: WorkerSpec[] = [];
    for (let i = 0; i < secondaryConcurrency; i++) {
      secondaryWorkers.push({
        displayName: secondaryConcurrency === 1 ? "" : `Slot ${i + 1}`,
        fallbackQueue:
          primaryQueue === secondaryQueue
            ? null
            : secondaryPeerMode
              ? primaryQueue
              : null,
        gpuLabel: secondaryGpuLabel,
        host: secondaryHost,
        model: secondaryModel,
        pullFromBack: primaryQueue === secondaryQueue,
        queue: secondaryQueue,
        queueLabel: "secondary",
        slotIndex: i,
        useCpuOffload: secondaryUseCpuOffload,
      });
    }
    const slotSuffix =
      secondaryConcurrency > 1 ? ` (${secondaryConcurrency} slots)` : "";
    gpuGroups.push({
      title: `${secondaryGpuLabel} | ${secondaryModel}${slotSuffix}`,
      workers: secondaryWorkers,
    });
  }

  // Add all additional online remote LAN peers to the shared pull queue.
  for (const activePeer of activeExtraPeers) {
    gpuGroups.push({
      title: `${activePeer.displayLabel} | ${activePeer.model}`,
      workers: [
        {
          displayName: "",
          fallbackQueue:
            secondaryQueue !== primaryQueue ? secondaryQueue : null,
          gpuLabel: activePeer.displayLabel,
          host: activePeer.peer.url,
          model: activePeer.model,
          pullFromBack: true,
          queue: primaryQueue,
          queueLabel: "peer",
          slotIndex: 0,
          useCpuOffload: false,
        },
      ],
    });
  }

  const allSpecsForQuality: Array<
    WorkerSpec & { sharesPrimaryQueue: boolean }
  > = [];
  for (const group of gpuGroups) {
    for (const w of group.workers) {
      allSpecsForQuality.push(
        Object.assign(w, { sharesPrimaryQueue: w.queue === primaryQueue }),
      );
    }
  }
  assignQueueDirectionsByModelQuality(allSpecsForQuality);

  const workerSpecs: WorkerSpec[] = interleaveWorkerSpecsRoundRobin(gpuGroups);
  for (const spec of workerSpecs) {
    activeWorkerHosts.add(spec.host);
    activeModelByHost.set(spec.host, spec.model);
    hostParamsByUrl.set(
      spec.host,
      Math.max(
        hostParamsByUrl.get(spec.host) ?? 0,
        estimateModelParamsB(spec.model),
      ),
    );
    waveCounts.set(spec.slotIndex, (waveCounts.get(spec.slotIndex) ?? 0) + 1);
  }
  for (const wave of waveCounts.keys()) {
    let resolveWave!: () => void;
    const promise = new Promise<void>((r) => {
      resolveWave = r;
    });
    waveResolvers.set(wave, resolveWave);
    wavePromises.set(wave, promise);
  }
  const activeTelemetrySampler =
    gpuTelemetrySampler ??
    (!(env.VITEST || process.env.VITEST)
      ? sampleNvidiaCardTelemetryAsync
      : undefined);
  const shouldPollCardTelemetry =
    Boolean(activeTelemetrySampler) &&
    (primaryGpu?.Vendor === "NVIDIA" ||
      secondaryGpu?.Vendor === "NVIDIA" ||
      deferredBusyGpu?.gpu.Vendor === "NVIDIA" ||
      Boolean(gpuTelemetrySampler && deferredBusyGpu));
  const telemetryPollIntervalMs =
    deferredGpuPollIntervalMs && deferredGpuPollIntervalMs > 0
      ? deferredGpuPollIntervalMs
      : 2000;
  const deferredReadyThresholdPct =
    computeDeferredGpuReadyThreshold(routingConfig);
  const cardTelemetrySamples: NvidiaCardSnapshot[][] = [];
  const deferredSampleQueue: NvidiaCardSnapshot[][] = [];
  let deferredSampleWaiter:
    | ((snaps: NvidiaCardSnapshot[] | null) => void)
    | null = null;
  let remainingActiveWorkers = workerSpecs.length;
  let allActiveWorkersDone = remainingActiveWorkers === 0;
  const wakeDeferredWaiter = () => {
    if (deferredSampleWaiter) {
      const resolve = deferredSampleWaiter;
      deferredSampleWaiter = null;
      resolve(null);
    }
  };
  const pushDeferredSample = (snaps: NvidiaCardSnapshot[]) => {
    if (allActiveWorkersDone || abortController.signal.aborted) return;
    if (deferredSampleWaiter) {
      const resolve = deferredSampleWaiter;
      deferredSampleWaiter = null;
      resolve(snaps);
      return;
    }
    if (deferredSampleQueue.length >= 4) {
      deferredSampleQueue.shift();
    }
    deferredSampleQueue.push(snaps);
  };
  const waitForNextDeferredSample = (): Promise<
    NvidiaCardSnapshot[] | null
  > => {
    if (deferredSampleQueue.length > 0) {
      return Promise.resolve(deferredSampleQueue.shift() ?? null);
    }
    if (allActiveWorkersDone || abortController.signal.aborted) {
      return Promise.resolve(null);
    }
    return new Promise((resolve) => {
      deferredSampleWaiter = resolve;
    });
  };
  const markActiveWorkerDone = () => {
    remainingActiveWorkers -= 1;
    if (remainingActiveWorkers <= 0) {
      allActiveWorkersDone = true;
      wakeDeferredWaiter();
    }
  };
  abortController.signal.addEventListener("abort", wakeDeferredWaiter, {
    once: true,
  });
  let cardTelemetryInFlight = false;
  const pollCardTelemetry = () => {
    if (cardTelemetryInFlight || !activeTelemetrySampler) return;
    cardTelemetryInFlight = true;
    void activeTelemetrySampler()
      .then((snaps) => {
        if (snaps.length > 0) {
          cardTelemetrySamples.push(snaps);
          if (deferredBusyGpu) {
            pushDeferredSample(snaps);
          }
        }
      })
      .finally(() => {
        cardTelemetryInFlight = false;
      });
  };
  let cardTelemetryTimer: ReturnType<typeof setInterval> | null = null;
  if (shouldPollCardTelemetry) {
    pollCardTelemetry();
    cardTelemetryTimer = setInterval(
      pollCardTelemetry,
      telemetryPollIntervalMs,
    );
    if (typeof cardTelemetryTimer.unref === "function") {
      cardTelemetryTimer.unref();
    }
  }

  const runDeferredGpuStandby = async (
    hooks?: WorkerTaskHooks,
    setGroupTitle?: (title: string) => void,
  ) => {
    if (!deferredBusyGpu || !activeTelemetrySampler) return;
    const target = deferredBusyGpu;
    let consecutiveReadyPolls = 0;

    while (!allActiveWorkersDone && !abortController.signal.aborted) {
      const snaps = await waitForNextDeferredSample();
      if (allActiveWorkersDone || abortController.signal.aborted || !snaps) {
        break;
      }
      const snap = snaps.find(
        (s) =>
          (target.gpu.Index >= 0 && s.index === target.gpu.Index) ||
          s.name.toLowerCase() === target.gpu.Name.toLowerCase(),
      );
      if (!snap) continue;

      const hasWork =
        primaryQueue.length > 0 ||
        (secondaryQueue !== primaryQueue && secondaryQueue.length > 0);
      if (!hasWork) {
        if (hooks) {
          hooks.setTitle(
            `Standby — no queued batches left (${snap.utilizationPct}% util)`,
          );
        }
        continue;
      }

      const readiness = evaluateDeferredGpuReadiness({
        config: routingConfig,
        previousConsecutiveReadyPolls: consecutiveReadyPolls,
        utilizationPct: snap.utilizationPct,
      });
      consecutiveReadyPolls = readiness.consecutiveReadyPolls;

      const liveFreeGb = Math.max(
        0,
        Math.round((snap.memoryTotalGb - snap.memoryUsedGb) * 100) / 100,
      );
      if (!readiness.ready) {
        if (hooks) {
          hooks.setTitle(
            `Standby — ${readiness.reason}, VRAM ${liveFreeGb.toFixed(1)}/${snap.memoryTotalGb.toFixed(1)} GB free`,
          );
        }
        continue;
      }

      const refreshedBaseGpu: GpuVramInfo = {
        ...target.gpu,
        FreeGb: liveFreeGb,
        TotalGb:
          snap.memoryTotalGb > 0 ? snap.memoryTotalGb : target.gpu.TotalGb,
        UtilizationPct: snap.utilizationPct,
      };
      const effDeferredGpu =
        (await getEffectiveFreeVramGb(
          refreshedBaseGpu,
          target.host,
          `${logPrefix}:deferred`,
          fetchImpl,
        )) ?? refreshedBaseGpu;
      const deferredTier = selectRoutingTier({
        integratedGpu,
        primaryGpu: effDeferredGpu,
        tiers: routingTiers,
      });
      if (!deferredTier.UseGpu) {
        consecutiveReadyPolls = 0;
        if (hooks) {
          hooks.setTitle(
            `Standby — GPU idle (${snap.utilizationPct}%) but VRAM low (${effDeferredGpu.FreeGb.toFixed(1)}/${effDeferredGpu.TotalGb.toFixed(1)} GB free)`,
          );
        }
        continue;
      }

      const stillHasWork =
        primaryQueue.length > 0 ||
        (secondaryQueue !== primaryQueue && secondaryQueue.length > 0);
      if (
        !stillHasWork ||
        allActiveWorkersDone ||
        abortController.signal.aborted
      ) {
        continue;
      }

      let resolved: { model: string; sizeBytes: number };
      try {
        resolved = await resolveOllamaModel({
          desiredModel: modelOverride.trim() || deferredTier.Model,
          fetchImpl,
          freeVramGb: effDeferredGpu.FreeGb,
          logPrefix: `${logPrefix}:deferred`,
          ollamaHost: target.host,
          profile,
          tierName: deferredTier.Name,
          useCpuOffload: false,
        });
      } catch (err) {
        const msg = err instanceof Error ? err.message : String(err);
        if (hooks) {
          hooks.setTitle(
            `Standby — ${target.host} unreachable (${msg.slice(0, 60)})`,
          );
        } else {
          process.stderr.write(
            `[${logPrefix}] Note: Deferred GPU ${target.gpu.Name} at ${target.host} became idle but could not be reached (${msg}).\n`,
          );
        }
        return;
      }

      const readyForWork =
        primaryQueue.length > 0 ||
        (secondaryQueue !== primaryQueue && secondaryQueue.length > 0);
      if (
        !readyForWork ||
        allActiveWorkersDone ||
        abortController.signal.aborted
      ) {
        continue;
      }

      deferredLiveGpu = effDeferredGpu;
      deferredResolvedModel = resolved.model;
      activeWorkerHosts.add(target.host);
      setGroupTitle?.(
        `${effDeferredGpu.Name} | ${resolved.model} (1 slot, joined mid-run)`,
      );
      if (!hooks) {
        writeAiStderr(
          `[${logPrefix}] Deferred GPU ${effDeferredGpu.Name} at ${target.host} became available mid-run (${readiness.reason}, ${effDeferredGpu.FreeGb.toFixed(1)} GB VRAM free); joining with ${resolved.model}.`,
          "Cyan",
        );
      }
      appendAiRunLog(
        {
          details: {
            free_vram_gb: effDeferredGpu.FreeGb,
            gpu: effDeferredGpu.Name,
            gpu_idx: effDeferredGpu.Index,
            host: target.host,
            model: resolved.model,
            role: target.role,
            util_pct: snap.utilizationPct,
          },
          event: "map-reduce:gpu-joined-midrun",
          logPrefix,
        },
        { env },
      );
      await runWorker(
        primaryQueue,
        secondaryQueue !== primaryQueue ? secondaryQueue : null,
        target.host,
        resolved.model,
        false,
        "deferred",
        hooks ? "Slot 1" : `${effDeferredGpu.Name} (joined)`,
        true,
        0,
        hooks,
        { skipWaveSync: true },
      );
      return;
    }

    if (!deferredResolvedModel && hooks) {
      hooks.setTitle(
        `Standby — stayed busy (0 batches; started at ${target.initialUtilPct}% util)`,
      );
    }
  };

  try {
    if (useListr) {
      const totalIncludedChars = uncachedItems.reduce(
        (sum, item) => sum + item.Patch.length,
        0,
      );
      const totalIncludedEstTokens = Math.round(totalIncludedChars / 4);
      const formattedTotalTokens =
        totalIncludedEstTokens.toLocaleString("en-US");
      const completedBatchIds = new Set<number>();
      const completedFilePaths = new Set<string>();
      const suffixExtras: string[] = [];
      if (cacheHits > 0) suffixExtras.push(`${cacheHits} cached`);
      if (fastPathTotal > 0) suffixExtras.push(`${fastPathTotal} fast-path`);
      const extraTag =
        suffixExtras.length > 0 ? ` | ${suffixExtras.join(", ")}` : "";
      const formatOverallTitle = () =>
        `Progress: ${completedBatchIds.size}/${totalBatches} batches | ${completedFilePaths.size}/${uncachedItems.length} files | ~${formattedTotalTokens} tok${extraTag} (excl. ignored/moves)`;

      const listr = new Listr(
        [
          {
            task: (_rootCtx, rootTask) => {
              const refreshOverall = () => {
                rootTask.title = formatOverallTitle();
              };
              const listrGroups = gpuGroups.map((group) => {
                let groupTitle = group.title;
                let groupBatchesDone = 0;
                let groupFilesDone = 0;
                const formatGroupCounts = () =>
                  `${groupTitle} — ${groupBatchesDone} batch${groupBatchesDone === 1 ? "" : "es"}, ${groupFilesDone} file${groupFilesDone === 1 ? "" : "s"} done`;
                return {
                  task: (_ctx: unknown, parentTask: typeof rootTask) =>
                    parentTask.newListr(
                      group.workers.map((spec) => ({
                        task: async (
                          _subCtx: unknown,
                          task: {
                            output: string;
                            skip: (msg?: string) => void;
                            title: string;
                          },
                        ) => {
                          try {
                            await runWorker(
                              spec.queue,
                              spec.fallbackQueue,
                              spec.host,
                              spec.model,
                              spec.useCpuOffload,
                              spec.queueLabel,
                              spec.displayName,
                              spec.pullFromBack,
                              spec.slotIndex,
                              {
                                onBatchDone: (
                                  filesInBatch,
                                  batchNum,
                                  filePaths,
                                ) => {
                                  groupBatchesDone += 1;
                                  groupFilesDone += filesInBatch;
                                  completedBatchIds.add(batchNum);
                                  for (const fp of filePaths) {
                                    completedFilePaths.add(fp);
                                  }
                                  parentTask.title = formatGroupCounts();
                                  refreshOverall();
                                },
                                onBenched: (reason) => {
                                  parentTask.title = `${groupTitle} — BENCHED (${reason})`;
                                },
                                onModelSwitch: (newModel) => {
                                  groupTitle = `${spec.gpuLabel || group.title.split(" | ")[0]} | ${newModel}${group.workers.length > 1 ? ` (${group.workers.length} slots)` : ""}`;
                                  parentTask.title = formatGroupCounts();
                                },
                                setOutput: (out) => {
                                  task.output = out;
                                },
                                setTitle: (title) => {
                                  task.title = title;
                                },
                                skip: (reason) => {
                                  task.skip(reason);
                                },
                              },
                              { gpuLabel: spec.gpuLabel },
                            );
                          } finally {
                            markActiveWorkerDone();
                          }
                        },
                        title: spec.displayName
                          ? `${spec.displayName} — starting...`
                          : "Starting...",
                      })),
                      {
                        concurrent: true,
                        exitOnError: false,
                        rendererOptions: {
                          collapseSubtasks: false,
                        },
                      },
                    ),
                  title: `${groupTitle} — 0 batches, 0 files done`,
                };
              });
              if (deferredBusyGpu && activeTelemetrySampler) {
                const standbyGpu = deferredBusyGpu;
                let groupBatchesDone = 0;
                let groupFilesDone = 0;
                let standbyBaseTitle = `${standbyGpu.gpu.Name} | standby (busy ${standbyGpu.initialUtilPct}%, watching for <= ${deferredReadyThresholdPct}%)`;
                listrGroups.push({
                  task: (_ctx, parentTask) =>
                    parentTask.newListr(
                      [
                        {
                          task: async (
                            _subCtx: unknown,
                            task: { output: string; title: string },
                          ) => {
                            await runDeferredGpuStandby(
                              {
                                onBatchDone: (
                                  filesInBatch,
                                  batchNum,
                                  filePaths,
                                ) => {
                                  groupBatchesDone += 1;
                                  groupFilesDone += filesInBatch;
                                  completedBatchIds.add(batchNum);
                                  for (const fp of filePaths) {
                                    completedFilePaths.add(fp);
                                  }
                                  parentTask.title = `${standbyBaseTitle} — ${groupBatchesDone} batch${groupBatchesDone === 1 ? "" : "es"}, ${groupFilesDone} file${groupFilesDone === 1 ? "" : "s"} done`;
                                  refreshOverall();
                                },
                                setOutput: (out) => {
                                  task.output = out;
                                },
                                setTitle: (title) => {
                                  task.title = title;
                                },
                              },
                              (newTitle) => {
                                standbyBaseTitle = newTitle;
                                parentTask.title = `${standbyBaseTitle} — ${groupBatchesDone} batch${groupBatchesDone === 1 ? "" : "es"}, ${groupFilesDone} file${groupFilesDone === 1 ? "" : "s"} done`;
                              },
                            );
                          },
                          title: `Standby — watching ${standbyGpu.gpu.Name} (started at ${standbyGpu.initialUtilPct}% util)`,
                        },
                      ],
                      {
                        concurrent: true,
                        exitOnError: false,
                        rendererOptions: {
                          collapseSubtasks: false,
                        },
                      },
                    ),
                  title: standbyBaseTitle,
                });
              }
              return rootTask.newListr(listrGroups, {
                concurrent: true,
                exitOnError: false,
                rendererOptions: {
                  collapseSubtasks: false,
                },
              });
            },
            title: formatOverallTitle(),
          },
        ],
        {
          concurrent: false,
          exitOnError: false,
          renderer: "default",
          rendererOptions: {
            collapseSubtasks: false,
            logger: new ListrLogger({
              processOutput: new ProcessOutput(process.stderr, process.stderr),
            }),
          },
        },
      );
      await listr.run();
    } else {
      await Promise.all([
        ...workerSpecs.map((spec) =>
          (async () => {
            try {
              await runWorker(
                spec.queue,
                spec.fallbackQueue,
                spec.host,
                spec.model,
                spec.useCpuOffload,
                spec.queueLabel,
                spec.displayName,
                spec.pullFromBack,
                spec.slotIndex,
                undefined,
                { gpuLabel: spec.gpuLabel },
              );
            } finally {
              markActiveWorkerDone();
            }
          })(),
        ),
        ...(deferredBusyGpu && activeTelemetrySampler
          ? [runDeferredGpuStandby()]
          : []),
      ]);
    }
  } finally {
    if (cardTelemetryTimer) {
      clearInterval(cardTelemetryTimer);
      cardTelemetryTimer = null;
    }
    if (shouldPollCardTelemetry && activeTelemetrySampler) {
      const finalSnaps = await activeTelemetrySampler();
      if (finalSnaps.length > 0) cardTelemetrySamples.push(finalSnaps);
    }
    process.removeListener("SIGINT", onSigInt);
    const totalSec = (Date.now() - mapStartMs) / 1000;
    const joinedDeferredGpu = deferredLiveGpu as GpuVramInfo | null;
    const finalDeferredBusy = deferredBusyGpu as {
      gpu: GpuVramInfo;
      host: string;
      initialUtilPct: number;
      role: "primary" | "secondary";
    } | null;
    const comboLabel =
      secondaryConcurrency > 0
        ? `${primaryGpu?.Name ?? "Primary"} + ${secondaryGpu?.Name ?? "Secondary"}`
        : deferredResolvedModel && joinedDeferredGpu
          ? `${primaryGpu?.Name ?? "Primary"} + ${joinedDeferredGpu.Name} (mid-run)`
          : `${primaryGpu?.Name ?? "Primary"} (solo)`;
    const allPaths = items.map((i) => i.Path);
    const allBreakdown = getChangedFileBreakdown(allPaths);
    const allCategories = [
      allBreakdown.Production.length > 0
        ? `Prod:${allBreakdown.Production.length}`
        : "",
      allBreakdown.Tests.length > 0 ? `Tests:${allBreakdown.Tests.length}` : "",
      allBreakdown.Other.length > 0 ? `Other:${allBreakdown.Other.length}` : "",
    ]
      .filter(Boolean)
      .join(",");
    recordGpuComboRun(
      {
        batchesCount: totalBatches,
        comboLabel,
        diffChars: items.reduce((acc, it) => acc + it.RawChars, 0),
        diffLines: items.reduce((acc, it) => acc + it.TotalLines, 0),
        elapsedMs: Date.now() - mapStartMs,
        fileCategories: allCategories,
        filesCount: items.length,
        fileTypes: summarizeFileTypes(allPaths),
        logPrefix,
        primaryBatches: totalPrimaryBatches,
        secondaryBatches: totalSecondaryBatches + totalDeferredBatches,
        secondaryCancelled: totalSecondaryCancelled + totalDeferredCancelled,
      },
      { env },
    );
    appendAiRunLog(
      {
        details: {
          batches: totalBatches,
          elapsed_s: totalSec.toFixed(2),
          files: fileDiffs.length,
          risks: actionableRisks.length,
        },
        event: "map-reduce:done",
        logPrefix,
      },
      { env },
    );
    writeAiStderr(
      `[${logPrefix}] Map-reduce finished ${fileDiffs.length} files in ${totalBatches} batch(es) in ${totalSec.toFixed(2)}s (end ${timeStr()})`,
      "Cyan",
    );

    if (cardTelemetrySamples.length > 0) {
      const avg = (arr: number[]) =>
        arr.length > 0
          ? Math.round((arr.reduce((a, b) => a + b) / arr.length) * 10) / 10
          : 0;
      const scheduledWork: ScheduledGpuWorkSummary[] = [];
      if (primaryGpu && primaryGpu.Index >= 0) {
        scheduledWork.push({
          avgTokPerSec: avg(primaryTpsSamples),
          batchesDone: totalPrimaryBatches,
          filesDone: totalPrimaryFiles,
          gpuIndex: primaryGpu.Index,
          gpuName: primaryGpu.Name,
          host: ollamaHost,
          model,
        });
      }
      if (secondaryGpu && secondaryGpu.Index >= 0 && secondaryHost) {
        scheduledWork.push({
          avgTokPerSec: avg(secondaryTpsSamples),
          batchesDone: totalSecondaryBatches,
          filesDone: totalSecondaryFiles,
          gpuIndex: secondaryGpu.Index,
          gpuName: secondaryGpu.Name,
          host: secondaryHost,
          model: secondaryModel,
        });
      }
      if (
        joinedDeferredGpu &&
        joinedDeferredGpu.Index >= 0 &&
        deferredResolvedModel &&
        finalDeferredBusy
      ) {
        scheduledWork.push({
          avgTokPerSec: avg(deferredTpsSamples),
          batchesDone: totalDeferredBatches,
          filesDone: totalDeferredFiles,
          gpuIndex: joinedDeferredGpu.Index,
          gpuName: joinedDeferredGpu.Name,
          host: finalDeferredBusy.host,
          model: deferredResolvedModel,
        });
      }
      const cardSummaries = summarizeCardTelemetry(
        cardTelemetrySamples,
        scheduledWork,
      );
      const reportLines = formatCardTelemetryReport(cardSummaries, logPrefix);
      const hasMismatch = cardSummaries.some((c) => c.mismatch);
      for (const line of reportLines) {
        writeAiStderr(
          line,
          line.includes("[MISMATCH:")
            ? "Yellow"
            : hasMismatch
              ? "Default"
              : "DarkGray",
        );
      }
      for (const c of cardSummaries) {
        appendAiRunLog(
          {
            details: {
              avg_util: c.avgUtilPct,
              gpu: c.name,
              gpu_idx: c.index,
              mismatch: c.mismatch ? c.mismatchReason : undefined,
              ollama_procs: c.maxOllamaProcs,
              ollama_seen: c.ollamaSeen ? "yes" : "no",
              peak_power_w: c.peakPowerW,
              peak_util: c.peakUtilPct,
              peak_vram_gb: c.peakVramGb,
              scheduled_batches: c.scheduledBatches,
              scheduled_files: c.scheduledFiles,
              scheduled_model: c.scheduledModel || undefined,
            },
            event: "map-reduce:gpu-card",
            logPrefix,
          },
          { env },
        );
      }
    }
  }

  if (actionableRisks.length > 0) {
    const highCount = actionableRisks.filter((r) => r.Level === "High").length;
    const medCount = actionableRisks.filter((r) => r.Level === "Medium").length;
    const alertColor: AnsiColor = highCount > 0 ? "Red" : "Yellow";

    const sorted = [...actionableRisks].sort((a, b) => {
      const aRank = a.Level === "High" ? 0 : 1;
      const bRank = b.Level === "High" ? 0 : 1;
      return aRank - bRank || a.File.localeCompare(b.File);
    });

    if (riskLogPath.trim()) {
      const riskDir = path.dirname(riskLogPath);
      if (riskDir && !fs.existsSync(riskDir)) {
        fs.mkdirSync(riskDir, { recursive: true });
      }
      const md = [
        `# Per-File Risk Report (${new Date().toISOString().replace("T", " ").slice(0, 19)})`,
        "",
        `Found **${actionableRisks.length}** actionable risk(s): **${highCount} High**, **${medCount} Medium**.`,
        "",
        "| Severity | File | Area / Lines | Risk |",
        "| --- | --- | --- | --- |",
        ...sorted.map((r) => {
          const badge = r.Level === "High" ? "🔴 High" : "🟡 Medium";
          const areaCell = r.Area ? r.Area.replace(/\|/g, "\\|") : "—";
          const riskCell = r.Risk.replace(/\|/g, "\\|");
          return `| ${badge} | \`${r.File}\` | ${areaCell} | ${riskCell} |`;
        }),
      ];
      fs.writeFileSync(riskLogPath, `${md.join("\n")}\n`, "utf8");
      writeAiStderr(
        `[${logPrefix}] WARNING: Found ${actionableRisks.length} actionable risk(s) (${highCount} High, ${medCount} Medium) — full per-file report saved to: ${riskLogPath}`,
        alertColor,
      );
    } else {
      writeAiStderr(
        `[${logPrefix}] WARNING: Found ${actionableRisks.length} actionable risk(s) (${highCount} High, ${medCount} Medium) across changed files:`,
        alertColor,
      );
      for (const r of sorted) {
        const area = r.Area ? ` (${r.Area})` : "";
        writeAiStderr(
          `[${logPrefix}]   - [${r.Level}] ${r.File}${area}: ${r.Risk}`,
          r.Level === "High" ? "Red" : "Yellow",
        );
      }
    }
  }

  const fileEntries = summaryByIndex.filter((e): e is FileSummaryEntry =>
    Boolean(e),
  );
  if (
    fileEntries.length === 0 &&
    pureMoveEntries.length === 0 &&
    fastPath.fastPathEntries.length === 0
  ) {
    return null;
  }

  const allEntries = [
    ...pureMoveEntries,
    ...fastPath.fastPathEntries,
    ...fileEntries,
  ];
  const formattedLines = [
    ...pureMoveGroupLines,
    ...fastPath.fastPathGroupLines,
    ...fileEntries.map((e) => e.Line),
  ];
  const formattedSummaries = formattedLines.join("\n");
  const candidateReduceWorkers: ReduceWorkerSpec[] = [];
  const seenReduceHosts = new Set<string>();
  for (const spec of workerSpecs) {
    if (seenReduceHosts.has(spec.host) || benchedHosts.has(spec.host)) {
      continue;
    }
    seenReduceHosts.add(spec.host);
    candidateReduceWorkers.push({
      host: spec.host,
      label: spec.gpuLabel || spec.host,
      model: activeModelByHost.get(spec.host) || spec.model,
      numCtx: perFileNumCtx,
      useCpuOffload: spec.useCpuOffload,
    });
  }
  const strongReduceWorkers = candidateReduceWorkers.filter(
    (w) => estimateModelParamsB(w.model) >= 12,
  );
  const reduceWorkers =
    strongReduceWorkers.length > 0
      ? strongReduceWorkers
      : candidateReduceWorkers;

  const reducedSummaries = await buildHierarchicalReducedSummaries({
    actionableRisks,
    env,
    fastPathGroupLines: fastPath.fastPathGroupLines,
    fetchImpl,
    formattedSummaries,
    llmEntries: fileEntries,
    logPrefix,
    maxFinalReduceChars,
    modelOverride,
    primaryGpuOverride,
    profile,
    pureMoveGroupLines,
    reduceWorkers,
    tiersFile,
    timeoutSec,
    verboseLog,
  });

  return {
    ActionableRisks: actionableRisks,
    BatchCount: totalBatches,
    FastPathStats: {
      cacheHits,
      docsManifests: fastPath.stats.docsManifests,
      mechanicalMoves: fastPath.stats.mechanicalMoves,
      pureMoves: pureMoves.length,
      tests: fastPath.stats.tests,
      translations: fastPath.stats.translations,
    },
    FileEntries: allEntries,
    FormattedSummaries: formattedSummaries,
    IntraConnections: intraConnections,
    ReducedSummaries: reducedSummaries,
  };
}

export async function invokePerFileDiffSummary(options: {
  diffText: string;
  modelOverride?: string;
  tiersFile?: string;
  profile?: RoutingProfile;
  logPrefix?: string;
  timeoutSec?: number;
  maxSinglePassChars?: number;
  maxCharsPerFile?: number;
  maxCharsPerBatch?: number;
  maxFilesPerBatch?: number;
  maxConcurrency?: number;
  riskLogPath?: string;
  verboseLog?: boolean;
  env?: NodeJS.ProcessEnv;
  fetchImpl?: typeof fetch;
  primaryGpuOverride?: GpuVramInfo | null;
  secondaryGpuOverride?: GpuVramInfo | null;
}): Promise<string | null> {
  const res = await invokeBatchedDiffSummary(options);
  return res ? res.FormattedSummaries : null;
}

export function buildStaticCrossFileHints(filePaths: string[]): string[] {
  const normalized = filePaths
    .map((p) => p.trim().replace(/\\/g, "/"))
    .filter(Boolean);
  if (normalized.length < 2) return [];

  const hints: string[] = [];
  const baseMap = new Map<string, string[]>();
  for (const p of normalized) {
    const fileName = path.posix.basename(p);
    const stem = fileName
      .replace(/(Tests?|Spec)\.(cs|ts|js|py)$/i, "")
      .replace(/\.(cs|ts|js|py|ps1|md|json)$/i, "")
      .toLowerCase();
    if (!stem) continue;
    const list = baseMap.get(stem) ?? [];
    list.push(p);
    baseMap.set(stem, list);
  }

  for (const [stem, group] of baseMap.entries()) {
    if (group.length >= 2) {
      hints.push(`Shared symbol/test pair (${stem}): ${group.join(" <-> ")}`);
    }
  }

  const dirMap = new Map<string, string[]>();
  for (const p of normalized) {
    const dir = path.posix.dirname(p);
    if (dir === "." || !dir) continue;
    const list = dirMap.get(dir) ?? [];
    list.push(p);
    dirMap.set(dir, list);
  }
  for (const [dir, group] of dirMap.entries()) {
    if (group.length >= 2) {
      hints.push(`Co-changed directory (${dir}): ${group.join(", ")}`);
    }
  }

  return hints.slice(0, 16);
}

export function formatCrossFileConnectionsContext(
  connections: CrossFileConnection[],
  systemImplications: string[],
): string {
  const lines: string[] = [];
  if (connections.length > 0) {
    lines.push("Cross-file connections & implications:");
    for (const conn of connections) {
      const filePair = conn.Files.map((f) => `\`${f}\``).join(" <-> ");
      const riskTag =
        conn.RiskLevel && conn.RiskLevel !== "None"
          ? ` | ${conn.RiskLevel}`
          : "";
      const summaryPart = conn.Summary ? `: ${conn.Summary}` : "";
      const impPart = conn.Implication
        ? ` | Implication: ${conn.Implication}`
        : "";
      lines.push(
        `- [${conn.ConnectionType}${riskTag}] ${filePair}${summaryPart}${impPart}`,
      );
    }
  }
  if (systemImplications.length > 0) {
    if (lines.length > 0) lines.push("");
    lines.push("System-wide implications:");
    for (const imp of systemImplications) {
      lines.push(`- ${imp}`);
    }
  }
  return lines.join("\n");
}

const CROSS_FILE_SYSTEM_PROMPT = `You are a senior software architect analyzing cross-file connections and system-wide implications across a changeset.
Return ONLY valid JSON matching the schema.

Rules:
- connections: identify 0-10 concrete cross-file relationships observed in the changeset (shared API/enum/interface contracts, ZDO/serialization keys, prefab registration, config/build wiring, or production code <-> tests). These capture architectural coupling and wiring, not speculative future bugs.
  - files: 2+ exact file paths involved.
  - connection_type: one of api_contract, data_zdo, prefab_registry, config_sync, test_coverage, build_tooling, other.
  - summary: concise description of how these files connect.
  - implication: describe the actual behavioral, migration, or compatibility effect of this change, or "" if routine, self-consistent wiring. NEVER invent hypothetical future-mistake warnings such as "if X is renamed/removed/signature changes, throws MissingMethodException", "if X and Y diverge", "if a key/field mismatches", or "if they fall out of sync".
  - risk_level: default to "None" or "Low" for routine wiring (compile-checked calls within the same assembly, shared constants/ZDO keys, thin wrappers delegating to shared validation, test coverage). Reserve "Medium" and "High" ONLY for concrete breaking changes, unmigrated persisted data/prefabs, or real defects directly evidenced by the summaries.
- system_implications: 0-5 high-level architectural or behavioral implications across the changeset (never generic filler or hypothetical "what-if" warnings).`;

const CROSS_FILE_SCHEMA = {
  properties: {
    connections: {
      items: {
        properties: {
          connection_type: {
            enum: [
              "api_contract",
              "data_zdo",
              "prefab_registry",
              "config_sync",
              "test_coverage",
              "build_tooling",
              "other",
            ],
            type: "string",
          },
          files: { items: { type: "string" }, minItems: 2, type: "array" },
          implication: { type: "string" },
          risk_level: {
            enum: ["None", "Low", "Medium", "High"],
            type: "string",
          },
          summary: { type: "string" },
        },
        required: [
          "files",
          "connection_type",
          "summary",
          "implication",
          "risk_level",
        ],
        type: "object",
      },
      maxItems: 10,
      type: "array",
    },
    system_implications: {
      items: { type: "string" },
      maxItems: 5,
      type: "array",
    },
  },
  required: ["connections", "system_implications"],
  type: "object",
};

export async function analyzeCrossFileConnections(options: {
  changesContext: string;
  fileEntries?: FileSummaryEntry[];
  intraConnections?: CrossFileConnection[];
  diffStat?: string;
  filePaths?: string[];
  modelOverride?: string;
  tiersFile?: string;
  profile?: RoutingProfile;
  logPrefix?: string;
  timeoutSec?: number;
  verboseLog?: boolean;
  skipIfSingleBatch?: boolean;
  batchCount?: number;
  env?: NodeJS.ProcessEnv;
  fetchImpl?: typeof fetch;
  primaryGpuOverride?: GpuVramInfo | null;
}): Promise<CrossFileAnalysisResult> {
  const {
    changesContext,
    fileEntries = [],
    intraConnections = [],
    diffStat = "",
    filePaths = [],
    modelOverride = "",
    tiersFile = "",
    profile = "Analysis",
    logPrefix = "ai",
    timeoutSec = 180,
    verboseLog = false,
    skipIfSingleBatch = false,
    batchCount = 0,
    env = process.env,
    fetchImpl = fetch,
    primaryGpuOverride = undefined,
  } = options;

  if (skipIfSingleBatch && batchCount === 1 && intraConnections.length > 0) {
    return {
      Connections: intraConnections,
      Error: "",
      FormattedContext: formatCrossFileConnectionsContext(intraConnections, []),
      Model: "intra-batch",
      Success: true,
      SystemImplications: [],
      Target: "local",
      Tier: "Batch",
    };
  }

  const allPaths =
    filePaths.length > 0
      ? filePaths
      : fileEntries.map((e) => e.Path).filter(Boolean);
  const staticHints = buildStaticCrossFileHints(allPaths);

  const sections: string[] = [];
  const compactedDiffStat = compactDiffStat(diffStat);
  if (compactedDiffStat) {
    sections.push(`Diff stat:\n${compactedDiffStat}`);
  }
  if (staticHints.length > 0) {
    sections.push(`Static cross-file hints:\n- ${staticHints.join("\n- ")}`);
  }
  if (intraConnections.length > 0) {
    sections.push(
      `Intra-batch connections already observed:\n${formatCrossFileConnectionsContext(intraConnections, [])}`,
    );
  }
  const rawSummaryBody =
    fileEntries.length > 0
      ? fileEntries.map((e) => e.Line).join("\n")
      : changesContext;
  const MAX_CROSS_FILE_SUMMARY_CHARS = 18000;
  let summaryBody = rawSummaryBody;
  if (summaryBody.length > MAX_CROSS_FILE_SUMMARY_CHARS) {
    if (
      changesContext.trim() &&
      changesContext.length <= MAX_CROSS_FILE_SUMMARY_CHARS
    ) {
      summaryBody = changesContext;
    } else if (fileEntries.length > 0) {
      const riskLines = fileEntries
        .filter((e) => e.RiskLevel === "High" || e.RiskLevel === "Medium")
        .map((e) => e.Line);
      const prodLines = fileEntries
        .filter(
          (e) =>
            e.RiskLevel !== "High" &&
            e.RiskLevel !== "Medium" &&
            getFileCategory(e.Path) === "Production",
        )
        .map((e) => e.Line);
      const otherLines = fileEntries
        .filter(
          (e) =>
            e.RiskLevel !== "High" &&
            e.RiskLevel !== "Medium" &&
            getFileCategory(e.Path) !== "Production",
        )
        .map((e) => e.Line);
      const picked: string[] = [];
      let used = 0;
      for (const line of [...riskLines, ...prodLines, ...otherLines]) {
        if (used + line.length + 1 > MAX_CROSS_FILE_SUMMARY_CHARS) break;
        picked.push(line);
        used += line.length + 1;
      }
      const omitted = fileEntries.length - picked.length;
      summaryBody =
        picked.length > 0
          ? `${picked.join("\n")}${omitted > 0 ? `\n... and ${omitted} additional file summaries omitted to fit context window` : ""}`
          : `${rawSummaryBody.slice(0, MAX_CROSS_FILE_SUMMARY_CHARS)}\n... [truncated to fit context window]`;
    } else {
      summaryBody = `${rawSummaryBody.slice(0, MAX_CROSS_FILE_SUMMARY_CHARS)}\n... [truncated to fit context window]`;
    }
  }
  sections.push(`Per-file summaries / changes:\n${summaryBody}`);

  const chatRes = await invokeTieredChat({
    disableThink: true,
    env,
    fetchImpl,
    jsonSchema: CROSS_FILE_SCHEMA,
    logPrefix,
    modelOverride,
    primaryGpuOverride,
    profile,
    systemPrompt: CROSS_FILE_SYSTEM_PROMPT,
    taskDescription: "Analyzing cross-file connections & implications",
    temperature: 0.2,
    tiersFile,
    timeoutSec,
    userPrompt: sections.join("\n\n"),
    verboseLog,
  });

  if (!chatRes.Success || !chatRes.Content) {
    const fallbackFormatted = formatCrossFileConnectionsContext(
      intraConnections,
      [],
    );
    return {
      Connections: intraConnections,
      Error: chatRes.Error || "Empty cross-file analysis response",
      FormattedContext: fallbackFormatted,
      Model: chatRes.Model,
      Success: intraConnections.length > 0,
      SystemImplications: [],
      Target: chatRes.Target,
      Tier: chatRes.Tier,
    };
  }

  try {
    const parsed = parseCleanJsonObject(chatRes.Content);
    const connections = parseCrossFileConnectionsArray(parsed.connections);
    const systemImplications = Array.isArray(parsed.system_implications)
      ? parsed.system_implications
          .map((s) =>
            String(s || "")
              .replace(/\r?\n/g, " ")
              .trim(),
          )
          .filter(Boolean)
      : [];

    const mergedConnections =
      connections.length > 0 ? connections : intraConnections;

    return {
      Connections: mergedConnections,
      Error: "",
      FormattedContext: formatCrossFileConnectionsContext(
        mergedConnections,
        systemImplications,
      ),
      Model: chatRes.Model,
      Success: true,
      SystemImplications: systemImplications,
      Target: chatRes.Target,
      Tier: chatRes.Tier,
    };
  } catch (err) {
    const msg = err instanceof Error ? err.message : String(err);
    return {
      Connections: intraConnections,
      Error: `Failed to parse cross-file analysis JSON: ${msg}`,
      FormattedContext: formatCrossFileConnectionsContext(intraConnections, []),
      Model: chatRes.Model,
      Success: intraConnections.length > 0,
      SystemImplications: [],
      Target: chatRes.Target,
      Tier: chatRes.Tier,
    };
  }
}

export const DEFAULT_SUMMARY_IGNORE_PATTERNS: readonly string[] = [
  "*package-lock.json",
  "*pnpm-lock.yaml",
  "*yarn.lock",
  "*.min.js",
  "*.min.css",
  "*.lcov",
  "*.g.cs",
  "*.Designer.cs",
  "*/editor/dist/*",
  "*.meta",
  "*.asset",
  "*.unity",
  "*.prefab",
  "*.bundle",
  "*.assetbundle",
  "*.png",
  "*.jpg",
  "*.jpeg",
  "*.gif",
  "*.webp",
  "*.ico",
  "*.svg",
];

export function resolveSummaryIgnoreFile(ignoreFile = ""): string {
  const explicit = String(ignoreFile || "").trim();
  if (explicit) return path.resolve(explicit);
  const envPath = String(process.env.AI_SUMMARY_IGNORE_FILE || "").trim();
  if (envPath) return path.resolve(envPath);
  const scriptDir = path.dirname(fileURLToPath(import.meta.url));
  const repoRoot = path.resolve(scriptDir, "..");
  const aiIgnore = path.resolve(repoRoot, ".ai-ignore");
  if (fs.existsSync(aiIgnore)) return aiIgnore;
  return path.resolve(repoRoot, ".aisummaryignore");
}

export function parseSummaryIgnoreContent(content: string): string[] {
  const patterns: string[] = [];
  for (const rawLine of String(content || "").split(/\r?\n/)) {
    const trimmed = rawLine.trim();
    if (!trimmed || trimmed.startsWith("#")) continue;
    const normalized = trimmed.replace(/\\/g, "/").replace(/^\.\//, "");
    if (normalized) patterns.push(normalized);
  }
  return patterns;
}

export function loadSummaryIgnorePatterns(ignoreFile = ""): string[] {
  const explicit = Boolean(
    String(ignoreFile || "").trim() ||
      String(process.env.AI_SUMMARY_IGNORE_FILE || "").trim(),
  );
  const resolved = resolveSummaryIgnoreFile(ignoreFile);
  if (fs.existsSync(resolved)) {
    try {
      const fromFile = parseSummaryIgnoreContent(
        fs.readFileSync(resolved, "utf8"),
      );
      if (explicit) return fromFile;
      // Merge repo .ai-ignore with built-in image/lockfile/bundle defaults
      return Array.from(
        new Set([...fromFile, ...DEFAULT_SUMMARY_IGNORE_PATTERNS]),
      );
    } catch {
      // Fall back to defaults if unreadable
    }
  }
  return [...DEFAULT_SUMMARY_IGNORE_PATTERNS];
}

export function toGitExcludePathspecs(patterns: string[]): string[] {
  const specs: string[] = [];
  for (const raw of patterns) {
    const p = String(raw || "")
      .trim()
      .replace(/\\/g, "/");
    if (!p) continue;
    if (p.startsWith(":(exclude")) {
      specs.push(p);
      continue;
    }
    const anchored = p.startsWith("/");
    const stripped = anchored ? p.slice(1) : p;
    if (!stripped) continue;

    if (stripped.endsWith("/")) {
      const dirGlob = anchored ? `${stripped}**` : `**/${stripped}**`;
      specs.push(`:(exclude,glob)${dirGlob}`);
    } else if (anchored || stripped.includes("**")) {
      specs.push(`:(exclude,glob)${stripped}`);
    } else {
      specs.push(`:(exclude)${stripped}`);
    }
  }
  return specs;
}

export function getSummaryIgnorePathspecs(ignoreFile = ""): string[] {
  return toGitExcludePathspecs(loadSummaryIgnorePatterns(ignoreFile));
}

export function getFileCategory(filePath: string): FileCategory {
  const normalized = String(filePath || "")
    .replace(/\\/g, "/")
    .trim()
    .replace(/^\.\//, "");
  if (!normalized) return "Other";
  if (
    /(^|\/)tests\//i.test(normalized) ||
    /\.tests\//i.test(normalized) ||
    /(^|\/)scripts\/tests\//i.test(normalized)
  ) {
    return "Tests";
  }
  if (
    /^src\//i.test(normalized) &&
    !/\.(md|txt|json|yml|yaml|gitignore|editorconfig)$/i.test(normalized)
  ) {
    return "Production";
  }
  return "Other";
}

export function getChangedFileBreakdown(
  filePaths: string[] = [],
): ChangedFileBreakdown {
  const Production: string[] = [];
  const Tests: string[] = [];
  const Other: string[] = [];

  for (const p of filePaths) {
    if (!p || !String(p).trim()) continue;
    const normalized = String(p).replace(/\\/g, "/").trim();
    const cat = getFileCategory(normalized);
    if (cat === "Production") Production.push(normalized);
    else if (cat === "Tests") Tests.push(normalized);
    else Other.push(normalized);
  }

  return {
    HasMixedProdAndTests: Production.length > 0 && Tests.length > 0,
    Other,
    Production,
    Tests,
  };
}

export function formatChangeScopeSummary(filePaths: string[] = []): string {
  const breakdown = getChangedFileBreakdown(filePaths);
  if (
    breakdown.Production.length === 0 &&
    breakdown.Tests.length === 0 &&
    breakdown.Other.length === 0
  ) {
    return "";
  }

  const lines: string[] = ["Changed file breakdown:"];
  const appendSection = (label: string, list: string[]) => {
    if (list.length === 0) return;
    lines.push(`- ${label} (${list.length}):`);
    for (const f of list.slice(0, 20)) lines.push(`  - ${f}`);
    if (list.length > 20) lines.push(`  - ... and ${list.length - 20} more`);
  };

  appendSection("Production/implementation files", breakdown.Production);
  appendSection("Test files", breakdown.Tests);
  appendSection("Scripts/tooling/other files", breakdown.Other);

  if (breakdown.HasMixedProdAndTests) {
    lines.push(
      'IMPORTANT: This diff modifies BOTH production/implementation code AND tests. Inspect the production file diffs carefully for bug fixes or logic changes—do NOT classify this as a pure "test" change or omit the production fix even if test files have more changed lines.',
    );
  }

  return lines.join("\n");
}

export function sortDiffByPriority(diffText = ""): string {
  if (!diffText?.trim()) return diffText;

  const chunks = compactPureMoveDiffs(diffText).split(/(?=^diff --git )/m);
  const preamble: string[] = [];
  const prodChunks: string[] = [];
  const otherChunks: string[] = [];
  const testChunks: string[] = [];

  for (const chunk of chunks) {
    if (!chunk) continue;
    if (!chunk.startsWith("diff --git ")) {
      preamble.push(chunk);
      continue;
    }
    const m = chunk.match(/^diff --git a\/(.+?) b\/([^\r\n]+)/);
    const filePath = m ? m[2].trim() : "";
    const cat = getFileCategory(filePath);
    if (cat === "Production") prodChunks.push(chunk);
    else if (cat === "Tests") testChunks.push(chunk);
    else otherChunks.push(chunk);
  }

  return [...preamble, ...prodChunks, ...otherChunks, ...testChunks].join("");
}

export async function listOllamaModels(
  ollamaHost = getOllamaHost(),
  timeoutMs = 10000,
  fetchImpl: typeof fetch = fetch,
): Promise<Array<{ name: string; size: number }>> {
  const tagsResp = await fetchJson(
    `${ollamaHost}/api/tags`,
    { method: "GET" },
    timeoutMs,
    fetchImpl,
  );
  const models = Array.isArray(tagsResp?.models)
    ? (tagsResp.models as Array<{ name?: string; size?: number }>)
    : [];
  return models
    .filter((m) => Boolean(m?.name))
    .map((m) => ({ name: String(m.name), size: Number(m.size || 0) }));
}

/**
 * Selects the best installed Ollama model from a ranked preference list that fits
 * within available VRAM (leaving headroom for KV cache + runtime).
 */
export function selectPreferredOllamaModel(options: {
  installedModels: Array<{ name: string; size?: number }>;
  preferredTiers?: readonly string[];
  requestedModel?: string;
  availableVramGb?: number | null;
  vramHeadroomRatio?: number;
}): string | null {
  const {
    installedModels,
    preferredTiers = DEFAULT_TRANSLATION_MODEL_TIERS,
    requestedModel = "",
    availableVramGb = null,
    vramHeadroomRatio = 0.85,
  } = options;

  if (requestedModel.trim()) return requestedModel.trim();
  if (!installedModels || installedModels.length === 0) return null;

  const fitsVram = (m: { name: string; size?: number }) => {
    if (availableVramGb == null || availableVramGb <= 0) return true;
    const modelGb = estimateModelVramGb(m.name, Number(m.size || 0));
    return modelGb <= availableVramGb * vramHeadroomRatio;
  };

  for (const tierName of preferredTiers) {
    const match = installedModels.find(
      (m) => m.name === tierName && fitsVram(m),
    );
    if (match) return match.name;
  }
  const anyFitting = installedModels.find(fitsVram);
  return anyFitting ? anyFitting.name : installedModels[0].name;
}

export async function runCliBridge(
  argv: string[] = process.argv,
  stdinText?: string,
): Promise<void> {
  const cmd = argv[2];
  if (!cmd) return;

  let rawInput: string;
  if (stdinText !== undefined) {
    rawInput = stdinText.trim();
  } else {
    const stdinChunks: Buffer[] = [];
    for await (const chunk of process.stdin) {
      stdinChunks.push(Buffer.from(chunk));
    }
    rawInput = Buffer.concat(stdinChunks).toString("utf8").trim();
  }
  const input = rawInput
    ? (JSON.parse(rawInput) as Record<string, unknown>)
    : {};

  if (cmd === "tiered-chat") {
    const result = await invokeTieredChat({
      jsonSchema: (input.JsonSchema as Record<string, unknown> | null) ?? null,
      keepAlive:
        input.KeepAlive != null ? (input.KeepAlive as string | number) : 0,
      logPrefix: String(input.LogPrefix || "ai"),
      modelOverride: String(input.ModelOverride || ""),
      numCtxOverride:
        input.NumCtxOverride != null ? Number(input.NumCtxOverride) : 0,
      profile: (input.Profile as RoutingProfile) || "Commit",
      systemPrompt: String(input.SystemPrompt || ""),
      taskDescription: String(input.TaskDescription || "Generating response"),
      temperature: input.Temperature != null ? Number(input.Temperature) : 0.2,
      tiersFile: String(input.TiersFile || ""),
      timeoutSec: input.TimeoutSec != null ? Number(input.TimeoutSec) : 120,
      userPrompt: String(input.UserPrompt || ""),
      verboseLog: Boolean(input.VerboseLog),
    });
    process.stdout.write(JSON.stringify(result));
  } else if (cmd === "map-reduce") {
    const result = await invokePerFileDiffSummary({
      diffText: String(input.DiffText || ""),
      logPrefix: String(input.LogPrefix || "ai"),
      maxCharsPerBatch:
        input.MaxCharsPerBatch != null ? Number(input.MaxCharsPerBatch) : 0,
      maxCharsPerFile:
        input.MaxCharsPerFile != null ? Number(input.MaxCharsPerFile) : 12000,
      maxConcurrency:
        input.MaxConcurrency != null ? Number(input.MaxConcurrency) : 0,
      maxFilesPerBatch:
        input.MaxFilesPerBatch != null ? Number(input.MaxFilesPerBatch) : 12,
      maxSinglePassChars:
        input.MaxSinglePassChars != null
          ? Number(input.MaxSinglePassChars)
          : 24000,
      modelOverride: String(input.ModelOverride || ""),
      profile: (input.Profile as RoutingProfile) || "Commit",
      riskLogPath: String(input.RiskLogPath || ""),
      tiersFile: String(input.TiersFile || ""),
      timeoutSec: input.TimeoutSec != null ? Number(input.TimeoutSec) : 120,
      verboseLog: Boolean(input.VerboseLog),
    });
    process.stdout.write(JSON.stringify({ Result: result }));
  } else if (cmd === "batched-map-reduce") {
    const result = await invokeBatchedDiffSummary({
      diffText: String(input.DiffText || ""),
      logPrefix: String(input.LogPrefix || "ai"),
      maxCharsPerBatch:
        input.MaxCharsPerBatch != null ? Number(input.MaxCharsPerBatch) : 0,
      maxCharsPerFile:
        input.MaxCharsPerFile != null ? Number(input.MaxCharsPerFile) : 12000,
      maxConcurrency:
        input.MaxConcurrency != null ? Number(input.MaxConcurrency) : 0,
      maxFilesPerBatch:
        input.MaxFilesPerBatch != null ? Number(input.MaxFilesPerBatch) : 12,
      maxSinglePassChars:
        input.MaxSinglePassChars != null
          ? Number(input.MaxSinglePassChars)
          : 24000,
      modelOverride: String(input.ModelOverride || ""),
      profile: (input.Profile as RoutingProfile) || "Commit",
      riskLogPath: String(input.RiskLogPath || ""),
      tiersFile: String(input.TiersFile || ""),
      timeoutSec: input.TimeoutSec != null ? Number(input.TimeoutSec) : 120,
      verboseLog: Boolean(input.VerboseLog),
    });
    process.stdout.write(JSON.stringify({ Result: result }));
  } else if (cmd === "cross-file-connections") {
    const result = await analyzeCrossFileConnections({
      batchCount: input.BatchCount != null ? Number(input.BatchCount) : 0,
      changesContext: String(input.ChangesContext || ""),
      diffStat: String(input.DiffStat || ""),
      fileEntries: Array.isArray(input.FileEntries)
        ? (input.FileEntries as FileSummaryEntry[])
        : [],
      filePaths: Array.isArray(input.FilePaths)
        ? input.FilePaths.map(String)
        : [],
      intraConnections: Array.isArray(input.IntraConnections)
        ? (input.IntraConnections as CrossFileConnection[])
        : [],
      logPrefix: String(input.LogPrefix || "ai"),
      modelOverride: String(input.ModelOverride || ""),
      profile: (input.Profile as RoutingProfile) || "Analysis",
      skipIfSingleBatch: Boolean(input.SkipIfSingleBatch),
      tiersFile: String(input.TiersFile || ""),
      timeoutSec: input.TimeoutSec != null ? Number(input.TimeoutSec) : 180,
      verboseLog: Boolean(input.VerboseLog),
    });
    process.stdout.write(JSON.stringify(result));
  } else if (cmd === "file-category") {
    process.stdout.write(
      JSON.stringify({ Result: getFileCategory(String(input.FilePath || "")) }),
    );
  } else if (cmd === "file-breakdown") {
    const filePaths = Array.isArray(input.FilePaths)
      ? input.FilePaths.map(String)
      : [];
    process.stdout.write(JSON.stringify(getChangedFileBreakdown(filePaths)));
  } else if (cmd === "format-scope") {
    const filePaths = Array.isArray(input.FilePaths)
      ? input.FilePaths.map(String)
      : [];
    process.stdout.write(
      JSON.stringify({ Result: formatChangeScopeSummary(filePaths) }),
    );
  } else if (cmd === "sort-diff") {
    process.stdout.write(
      JSON.stringify({
        Result: sortDiffByPriority(String(input.DiffText || "")),
      }),
    );
  } else if (cmd === "ignore-pathspecs") {
    process.stdout.write(
      JSON.stringify({
        Result: getSummaryIgnorePathspecs(String(input.IgnoreFile || "")),
      }),
    );
  } else if (cmd === "gpu-info") {
    const inventory = detectAllGpus(String(input.LogPrefix || "ai"));
    const assigned = assignPrimaryAndSecondaryGpus({
      discreteGpus: inventory.discreteGpus,
      integratedGpus: inventory.integratedGpus,
    });
    process.stdout.write(
      JSON.stringify({
        ...inventory,
        ...assigned,
        secondaryPeerMode: isSecondaryPeerMode(assigned.secondaryGpu),
      }),
    );
  } else {
    process.stderr.write(`Unknown ai-ollama-tier CLI command: ${cmd}\n`);
    process.exit(1);
  }
}

if (
  process.argv[1] &&
  path.resolve(process.argv[1]) === path.resolve(fileURLToPath(import.meta.url))
) {
  await runCliBridge();
}
