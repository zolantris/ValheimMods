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

import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

export type AnsiColor =
  "Default" | "Cyan" | "Green" | "Yellow" | "Red" | "DarkGray" | "Magenta";
export type RoutingProfile = "Commit" | "Analysis" | "Translation";
export type FileCategory = "Production" | "Tests" | "Other";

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
  Vendor: "NVIDIA" | "Integrated";
  FreeGb: number;
  TotalGb: number;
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
  FileEntries: FileSummaryEntry[];
  IntraConnections: CrossFileConnection[];
  ActionableRisks: Array<{
    File: string;
    Level: string;
    Area: string;
    Risk: string;
  }>;
  BatchCount: number;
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
  "qwen3.8:27b",
  "qwen3:32b",
  "qwen2.5:32b",
  "gemma3:27b",
  "qwen3:14b",
  "qwen2.5:14b",
  "gemma3:12b",
  "qwen3:8b",
  "qwen2.5:7b",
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
        MinFreeVramGb: 11.0,
        Model: "qwen3:14b",
        Name: "High",
        NumCtx: 8192,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 6.0,
        Model: "qwen3:8b",
        Name: "Medium",
        NumCtx: 8192,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 3.0,
        Model: "gemma3:4b",
        Name: "Compact",
        NumCtx: 8192,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 0.0,
        Model: "qwen2.5:7b",
        Name: "Fallback",
        NumCtx: 8192,
        UseGpu: false,
      },
    ];
  }

  if (profile === "Analysis") {
    return [
      {
        MinFreeVramGb: 11.0,
        Model: "qwen2.5-coder:14b",
        Name: "High",
        NumCtx: 8192,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 8.0,
        Model: "qwen2.5-coder:14b",
        Name: "Medium",
        NumCtx: 8192,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 5.0,
        Model: "qwen2.5-coder:7b",
        Name: "Compact",
        NumCtx: 8192,
        UseGpu: true,
      },
      {
        MinFreeVramGb: 0.0,
        Model: "qwen2.5-coder:14b",
        Name: "Fallback",
        NumCtx: 8192,
        UseGpu: false,
      },
    ];
  }

  return [
    {
      MinFreeVramGb: 11.0,
      Model: "qwen2.5-coder:14b",
      Name: "High",
      NumCtx: 8192,
      UseGpu: true,
    },
    {
      MinFreeVramGb: 5.5,
      Model: "qwen2.5-coder:7b",
      Name: "Medium",
      NumCtx: 8192,
      UseGpu: true,
    },
    {
      MinFreeVramGb: 2.5,
      Model: "qwen2.5-coder:3b",
      Name: "Compact",
      NumCtx: 8192,
      UseGpu: true,
    },
    {
      MinFreeVramGb: 0.0,
      Model: "qwen2.5-coder:7b",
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

export function getOllamaHost(env: NodeJS.ProcessEnv = process.env): string {
  return normalizeOllamaHost(env.OLLAMA_HOST, "http://127.0.0.1:11434");
}

export function getSecondaryOllamaHost(
  env: NodeJS.ProcessEnv = process.env,
): string {
  const raw = env.AI_SECONDARY_OLLAMA_HOST?.trim();
  if (!raw) return "";
  return normalizeOllamaHost(raw, "");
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
        "--query-gpu=index,name,memory.free,memory.total",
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
      if (
        Number.isFinite(idx) &&
        Number.isFinite(freeMb) &&
        Number.isFinite(totalMb)
      ) {
        gpus.push({
          FreeGb: Math.round((freeMb / 1024) * 100) / 100,
          Index: idx,
          Name: parts[1].trim(),
          TotalGb: Math.round((totalMb / 1024) * 100) / 100,
          Vendor: "NVIDIA",
        });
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

export function getIntegratedGpuVramInfo(): GpuVramInfo[] {
  if (process.platform !== "win32") return [];
  try {
    const psCmd =
      "Get-CimInstance -ClassName Win32_VideoController -ErrorAction SilentlyContinue | Where-Object { $_.Name -and $_.Name -notmatch 'NVIDIA' -and $_.AdapterRAM -gt 0 } | Select-Object Name, AdapterRAM | ConvertTo-Json -Compress";
    const out = execFileSync("powershell", ["-NoProfile", "-Command", psCmd], {
      encoding: "utf8",
      stdio: ["ignore", "pipe", "ignore"],
      timeout: 5000,
    }).trim();
    if (!out) return [];
    const raw = JSON.parse(out);
    const list: Array<{ Name: string; AdapterRAM: number }> = Array.isArray(raw)
      ? raw
      : [raw];
    return list.map((adapter, idx) => {
      const totalGb =
        Math.round((Number(adapter.AdapterRAM) / 1024 ** 3) * 100) / 100;
      return {
        FreeGb: totalGb,
        Index: idx,
        Name: String(adapter.Name).trim(),
        TotalGb: totalGb,
        Vendor: "Integrated",
      };
    });
  } catch {
    return [];
  }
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

/**
 * Estimates model weights in GB from exact /api/tags size_bytes (preferred) or model tag name.
 */
export function estimateModelVramGb(
  modelName: string,
  modelSizeBytes = 0,
): number {
  if (modelSizeBytes > 0) {
    return Math.round((modelSizeBytes / 1024 ** 3) * 100) / 100;
  }
  const match = String(modelName || "").match(/:(\d+(?:\.\d+)?)b\b/i);
  if (match) {
    const paramsB = Number.parseFloat(match[1]);
    // Typical Q4_K_M quantization is ~0.64 GB per billion parameters
    return Math.round(paramsB * 0.64 * 100) / 100;
  }
  return 5.0;
}

/**
 * Estimates KV cache VRAM per parallel slot (GB) for GQA transformer models (e.g. Qwen2.5).
 */
export function estimateKvCachePerSlotGb(
  modelName: string,
  numCtx = 8192,
  kvCacheType = "f16",
): number {
  const ctxFactor = Math.max(1024, Number(numCtx) || 8192) / 8192;
  const match = String(modelName || "").match(/:(\d+(?:\.\d+)?)b\b/i);
  const paramsB = match ? Number.parseFloat(match[1]) : 7;

  // Baseline FP16 KV cache at 8192 ctx for Qwen2.5 GQA architectures:
  // 32B ~ 2.6 GB, 14B ~ 1.6 GB, 7B ~ 0.5 GB, 3B ~ 0.35 GB, 1.5B ~ 0.2 GB
  let fp16At8k: number;
  if (paramsB >= 28) fp16At8k = 2.6;
  else if (paramsB >= 12) fp16At8k = 1.6;
  else if (paramsB >= 6) fp16At8k = 0.5;
  else if (paramsB >= 2.5) fp16At8k = 0.35;
  else fp16At8k = 0.2;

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

async function fetchJson(
  url: string,
  options: RequestInit = {},
  timeoutMs = 5000,
  fetchImpl: typeof fetch = fetch,
): Promise<Record<string, unknown>> {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);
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
      throw new Error(`HTTP ${resp.status} ${resp.statusText}`);
    }
    return (await resp.json()) as Record<string, unknown>;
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

async function resolveOllamaModel(options: {
  ollamaHost: string;
  desiredModel: string;
  profile: RoutingProfile;
  useCpuOffload: boolean;
  tierName: string;
  logPrefix: string;
  fetchImpl?: typeof fetch;
}): Promise<{ model: string; sizeBytes: number }> {
  const {
    ollamaHost,
    desiredModel,
    profile,
    useCpuOffload,
    tierName,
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
    let fallback: string | undefined;
    if (profile === "Analysis") {
      for (const pattern of [
        /qwen.*coder.*:(30b|32b)/i,
        /deepseek-r1.*:(32b|14b)/i,
        /qwen3.*:(30b|32b|14b)/i,
        /qwen.*coder.*:(14b|7b)/i,
      ]) {
        fallback = availableNames.find((n) => pattern.test(n));
        if (fallback) break;
      }
    } else if (useCpuOffload || tierName !== "High") {
      fallback = availableNames.find((n) =>
        /qwen.*coder.*:(7b|3b|1\.5b)/i.test(n),
      );
    }
    if (!fallback) {
      fallback = availableNames.find((n) => /qwen.*coder/i.test(n));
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
  fetchImpl?: typeof fetch;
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
    fetchImpl = fetch,
  } = options;

  const ollamaHost = getOllamaHost();
  const routingTiers = getRoutingTiers({ logPrefix, profile, tiersFile });

  const nvidiaGpus = getNvidiaGpuVramInfo(logPrefix);
  const igpus = getIntegratedGpuVramInfo();
  let primaryGpu: GpuVramInfo | null =
    nvidiaGpus.length > 0 ? nvidiaGpus[0] : null;
  const integratedGpu: GpuVramInfo | null = igpus.length > 0 ? igpus[0] : null;

  primaryGpu = await getEffectiveFreeVramGb(
    primaryGpu,
    ollamaHost,
    logPrefix,
    fetchImpl,
  );

  for (const gpu of nvidiaGpus) {
    process.stderr.write(
      `[${logPrefix}] GPU ${gpu.Index} (${gpu.Name}): ${gpu.FreeGb.toFixed(2)} GB available / ${gpu.TotalGb.toFixed(2)} GB total\n`,
    );
  }
  for (const igpu of igpus) {
    process.stderr.write(
      `[${logPrefix}] iGPU ${igpu.Index} (${igpu.Name}): ${igpu.FreeGb.toFixed(2)} GB available / ${igpu.TotalGb.toFixed(2)} GB total\n`,
    );
  }

  const selectedTier = selectRoutingTier({
    integratedGpu,
    primaryGpu,
    tiers: routingTiers,
  });
  const useCpuOffload = !selectedTier.UseGpu;
  let model = modelOverride.trim() || selectedTier.Model;
  const numCtx = numCtxOverride > 0 ? numCtxOverride : selectedTier.NumCtx;
  const selectedTarget = useCpuOffload
    ? "CPU/iGPU fallback (num_gpu=0)"
    : primaryGpu
      ? `GPU ${primaryGpu.Index} (${primaryGpu.Name})`
      : "Default GPU";

  try {
    const resolved = await resolveOllamaModel({
      desiredModel: model,
      fetchImpl,
      logPrefix,
      ollamaHost,
      profile,
      tierName: selectedTier.Name,
      useCpuOffload,
    });
    model = resolved.model;
  } catch (err) {
    const msg = err instanceof Error ? err.message : String(err);
    return {
      Content: "",
      Error: `Ollama not reachable at ${ollamaHost} (${msg})`,
      Model: model,
      RawContent: "",
      Success: false,
      Target: selectedTarget,
      Tier: selectedTier.Name,
    };
  }

  process.stderr.write(
    `[${logPrefix}] Selected tier: ${selectedTier.Name} | Target: ${selectedTarget} | Model: ${model}\n`,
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

  const startMs = Date.now();
  if (verboseLog) {
    writeAiStderr(
      `[${logPrefix}][verbose] Request: model=${model} num_ctx=${numCtx} num_gpu=${ollamaOptions.num_gpu} keep_alive=${keepAlive} sys_chars=${systemPrompt.length} user_chars=${userPrompt.length}`,
      "DarkGray",
    );
  }
  const timeStr = () => new Date().toTimeString().slice(0, 8);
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

  let response: Record<string, unknown>;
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

export function splitUnifiedDiffByFile(diffText: string): FileDiff[] {
  if (!diffText?.trim()) return [];
  const normalized = diffText.replace(/\r\n/g, "\n");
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
  const val = String(raw || "other").trim().toLowerCase() as CrossFileConnectionType;
  return ALLOWED_CONNECTION_TYPES.has(val) ? val : "other";
}

function normalizeRiskLevel(
  raw: unknown,
): "None" | "Low" | "Medium" | "High" {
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
  return JSON.parse(clean) as Record<string, unknown>;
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
- List concrete cross-file connections between files IN THIS BATCH (e.g. shared API/enum contract, ZDO/serialization key, prefab registry, config sync, or production code <-> test coverage).
- implication: explain WHY the connection matters (e.g. breaking contract if one side changes, missing test coverage, multiplayer sync dependency).
- Return [] if the files in this batch are unrelated.`;

const BATCH_FILE_SCHEMA = {
  properties: {
    files: {
      items: {
        properties: {
          analysis: { type: "string" },
          change_type: {
            enum: ["feat", "fix", "refactor", "test", "docs", "config", "chore"],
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
  } = options;
  const payload = {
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
      temperature: 0.2,
    },
    stream: false,
  };

  const startMs = Date.now();
  try {
    const resp = await fetchJson(
      `${ollamaHost}/api/chat`,
      {
        body: JSON.stringify(payload),
        headers: { "Content-Type": "application/json; charset=utf-8" },
        method: "POST",
        signal,
      },
      timeoutSec * 1000,
      fetchImpl,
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
  } catch {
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
  return p.trim().replace(/\\/g, "/").replace(/^[ab]\//, "");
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
    const summary = String(rec.summary || "").replace(/\r?\n/g, " ").trim();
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
    .map(
      (item, idx) =>
        `=== FILE ${idx + 1}: ${item.Path} ===\n${item.Patch}`,
    )
    .join("\n\n");
  const userContent = `Files in batch (${batch.length}):\n${fileListBlock}\n\n${diffsBlock}`;

  const payload = {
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
      temperature: 0.2,
    },
    stream: false,
  };

  const startMs = Date.now();
  try {
    const resp = await fetchJson(
      `${ollamaHost}/api/chat`,
      {
        body: JSON.stringify(payload),
        headers: { "Content-Type": "application/json; charset=utf-8" },
        method: "POST",
        signal,
      },
      timeoutSec * 1000,
      fetchImpl,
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
          return Boolean(fp) && (norm.endsWith(`/${fp}`) || fp.endsWith(`/${norm}`));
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
      if (signal.aborted) break;
      const single = await summarizeSingleFile({
        fetchImpl,
        filePath: missing.Path,
        model,
        numCtx,
        ollamaHost,
        patch: missing.Patch,
        signal,
        timeoutSec,
        useCpuOffload,
      });
      resultsByPath.set(missing.Path, single);
    }

    const intraConnections = parseCrossFileConnectionsArray(
      parsed.intra_batch_connections,
    );
    return { intraConnections, resultsByPath };
  } catch {
    for (const item of batch) {
      if (signal.aborted) break;
      const single = await summarizeSingleFile({
        fetchImpl,
        filePath: item.Path,
        model,
        numCtx,
        ollamaHost,
        patch: item.Patch,
        signal,
        timeoutSec,
        useCpuOffload,
      });
      resultsByPath.set(item.Path, single);
    }
    return { intraConnections: [], resultsByPath };
  }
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
  riskLogPath?: string;
  verboseLog?: boolean;
  env?: NodeJS.ProcessEnv;
  fetchImpl?: typeof fetch;
  primaryGpuOverride?: GpuVramInfo | null;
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
    riskLogPath = "",
    verboseLog = false,
    env = process.env,
    fetchImpl = fetch,
    primaryGpuOverride = undefined,
  } = options;

  if (!diffText || diffText.length <= maxSinglePassChars) {
    if (verboseLog) {
      process.stderr.write(
        `[${logPrefix}][verbose] Single-pass mode: diff=${diffText?.length ?? 0} chars <= limit=${maxSinglePassChars} chars\n`,
      );
    }
    return null;
  }

  const fileDiffs = splitUnifiedDiffByFile(diffText);
  if (fileDiffs.length < 2) {
    if (verboseLog) {
      process.stderr.write(
        `[${logPrefix}][verbose] Single-pass mode: only ${fileDiffs.length} file(s) in diff\n`,
      );
    }
    return null;
  }

  const ollamaHost = getOllamaHost(env);
  const routingTiers = getRoutingTiers({ env, logPrefix, profile, tiersFile });
  const nvidiaGpus =
    primaryGpuOverride !== undefined
      ? primaryGpuOverride
        ? [primaryGpuOverride]
        : []
      : getNvidiaGpuVramInfo(logPrefix);
  const igpus =
    primaryGpuOverride !== undefined ? [] : getIntegratedGpuVramInfo();
  let primaryGpu: GpuVramInfo | null =
    nvidiaGpus.length > 0 ? nvidiaGpus[0] : null;
  const integratedGpu: GpuVramInfo | null = igpus.length > 0 ? igpus[0] : null;

  primaryGpu = await getEffectiveFreeVramGb(
    primaryGpu,
    ollamaHost,
    logPrefix,
    fetchImpl,
  );

  const selectedTier = selectRoutingTier({
    integratedGpu,
    primaryGpu,
    tiers: routingTiers,
  });
  const useCpuOffload = !selectedTier.UseGpu;
  let model = modelOverride.trim() || selectedTier.Model;
  let modelSizeBytes = 0;

  try {
    const resolved = await resolveOllamaModel({
      desiredModel: model,
      fetchImpl,
      logPrefix,
      ollamaHost,
      profile,
      tierName: selectedTier.Name,
      useCpuOffload,
    });
    model = resolved.model;
    modelSizeBytes = resolved.sizeBytes;
  } catch (err) {
    const msg = err instanceof Error ? err.message : String(err);
    process.stderr.write(
      `[${logPrefix}] Warning: Ollama not reachable for per-file map-reduce (${msg}).\n`,
    );
    return null;
  }

  const perFileNumCtx = 8192;
  const concurrencyInfo = computeVramSafeConcurrency({
    envConcurrency: env.AI_MAP_CONCURRENCY || "",
    freeVramGb: primaryGpu ? primaryGpu.FreeGb : 0,
    kvCacheType: env.OLLAMA_KV_CACHE_TYPE || "f16",
    maxConcurrencyOverride: maxConcurrency,
    modelName: model,
    modelSizeBytes,
    numCtx: perFileNumCtx,
    ollamaNumParallel: env.OLLAMA_NUM_PARALLEL || "",
    useCpuOffload,
  });
  const primaryConcurrency = Math.max(
    1,
    Math.min(concurrencyInfo.concurrency, fileDiffs.length),
  );

  // Optional secondary Ollama instance (e.g. builtin AMD iGPU on another port via AI_SECONDARY_OLLAMA_HOST)
  const secondaryHost = getSecondaryOllamaHost(env);
  let secondaryModel = "";
  let secondaryConcurrency = 0;
  if (secondaryHost) {
    try {
      const desiredSecondary =
        env.AI_SECONDARY_MODEL?.trim() || "qwen2.5-coder:3b";
      const secResolved = await resolveOllamaModel({
        desiredModel: desiredSecondary,
        fetchImpl,
        logPrefix: `${logPrefix}:secondary`,
        ollamaHost: secondaryHost,
        profile: "Commit",
        tierName: "Compact",
        useCpuOffload: false,
      });
      secondaryModel = secResolved.model;
      const secConc = Number.parseInt(env.AI_SECONDARY_CONCURRENCY || "1", 10);
      secondaryConcurrency =
        Number.isFinite(secConc) && secConc > 0 ? secConc : 1;
    } catch (err) {
      const msg = err instanceof Error ? err.message : String(err);
      process.stderr.write(
        `[${logPrefix}] Note: Secondary Ollama at ${secondaryHost} not reachable (${msg}); using primary GPU only.\n`,
      );
    }
  }

  const timeStr = () => new Date().toTimeString().slice(0, 8);
  const mapStartMs = Date.now();
  const secTag =
    secondaryConcurrency > 0
      ? ` + secondary=${secondaryHost} (${secondaryModel}, concurrency=${secondaryConcurrency})`
      : "";
  writeAiStderr(
    `[${logPrefix}] Map-reduce: summarizing ${fileDiffs.length} files with ${model} (concurrency=${primaryConcurrency}, ${concurrencyInfo.reason}, num_ctx=${perFileNumCtx}, gpu=${!useCpuOffload})${secTag}... (start ${timeStr()})`,
    "Cyan",
  );

  interface WorkItem {
    Index: number;
    Path: string;
    Patch: string;
    TotalLines: number;
    AddedLines: number;
    RemovedLines: number;
    RawChars: number;
    Truncated: boolean;
    Simple: boolean;
  }

  const items: WorkItem[] = fileDiffs.map((f, index) => {
    const diffLines = f.Diff.split("\n");
    const addedLines = diffLines.filter((l) => /^\+[^+]/.test(l)).length;
    const removedLines = diffLines.filter((l) => /^-[^-]/.test(l)).length;
    const rawChars = f.Diff.length;
    const truncated = rawChars > maxCharsPerFile;
    const patch = truncated
      ? `${f.Diff.slice(0, maxCharsPerFile)}\n... [file diff truncated at ${maxCharsPerFile} chars]`
      : f.Diff;
    return {
      AddedLines: addedLines,
      Index: index,
      Patch: patch,
      Path: f.Path,
      RawChars: rawChars,
      RemovedLines: removedLines,
      Simple: isSimpleFileForSecondary(f),
      TotalLines: diffLines.length,
      Truncated: truncated,
    };
  });

  const effectiveBatchChars =
    maxCharsPerBatch > 0
      ? maxCharsPerBatch
      : Number.parseInt(env.AI_MAP_BATCH_CHARS || "16000", 10) || 16000;

  const primaryQueueItems: WorkItem[] = [];
  const secondaryQueueItems: WorkItem[] = [];
  for (const item of items) {
    if (secondaryConcurrency > 0 && item.Simple) {
      secondaryQueueItems.push(item);
    } else {
      primaryQueueItems.push(item);
    }
  }

  const primaryQueue = packFileDiffsIntoBatches(
    primaryQueueItems,
    effectiveBatchChars,
    maxFilesPerBatch,
  );
  const secondaryQueue = packFileDiffsIntoBatches(
    secondaryQueueItems,
    effectiveBatchChars,
    maxFilesPerBatch,
  );
  const totalBatches = primaryQueue.length + secondaryQueue.length;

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
  let doneCount = 0;

  const abortController = new AbortController();
  const onSigInt = () => abortController.abort();
  process.once("SIGINT", onSigInt);

  const runWorker = async (
    queue: WorkItem[][],
    fallbackQueue: WorkItem[][] | null,
    workerHost: string,
    workerModel: string,
    workerUseCpuOffload: boolean,
    queueLabel: string,
  ) => {
    while (!abortController.signal.aborted) {
      const batch =
        queue.shift() ?? (fallbackQueue ? fallbackQueue.shift() : undefined);
      if (!batch || batch.length === 0) break;

      const batchOut = await summarizeFileBatch({
        batch,
        fetchImpl,
        model: workerModel,
        numCtx: perFileNumCtx,
        ollamaHost: workerHost,
        signal: abortController.signal,
        timeoutSec,
        useCpuOffload: workerUseCpuOffload,
      });

      if (batchOut.intraConnections.length > 0) {
        intraConnections.push(...batchOut.intraConnections);
      }

      const labelTag = secondaryConcurrency > 0 ? ` [${queueLabel}]` : "";
      const batchTag = batch.length > 1 ? ` [batch:${batch.length}]` : "";

      for (const item of batch) {
        const resObj = batchOut.resultsByPath.get(item.Path);
        if (!resObj) continue;

        doneCount += 1;
        summaryByIndex[item.Index] = resObj.Entry;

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
  };

  try {
    const workers: Array<Promise<void>> = [];
    for (let i = 0; i < primaryConcurrency; i++) {
      // Primary GPU workers can also steal remaining simple batches once primaryQueue is empty
      workers.push(
        runWorker(
          primaryQueue,
          secondaryQueue,
          ollamaHost,
          model,
          useCpuOffload,
          "primary",
        ),
      );
    }
    for (let i = 0; i < secondaryConcurrency; i++) {
      // Secondary (AMD iGPU) workers only pull from secondaryQueue (simpler files)
      workers.push(
        runWorker(
          secondaryQueue,
          null,
          secondaryHost,
          secondaryModel,
          false,
          "secondary",
        ),
      );
    }
    await Promise.all(workers);
  } finally {
    process.removeListener("SIGINT", onSigInt);
    const totalSec = (Date.now() - mapStartMs) / 1000;
    writeAiStderr(
      `[${logPrefix}] Map-reduce finished ${fileDiffs.length} files in ${totalBatches} batch(es) in ${totalSec.toFixed(2)}s (end ${timeStr()})`,
      "Cyan",
    );
  }

  if (actionableRisks.length > 0) {
    const highCount = actionableRisks.filter((r) => r.Level === "High").length;
    const medCount = actionableRisks.filter((r) => r.Level === "Medium").length;
    const alertColor: AnsiColor = highCount > 0 ? "Red" : "Yellow";

    if (riskLogPath.trim()) {
      const riskDir = path.dirname(riskLogPath);
      if (riskDir && !fs.existsSync(riskDir)) {
        fs.mkdirSync(riskDir, { recursive: true });
      }
      const sorted = [...actionableRisks].sort((a, b) => {
        const aRank = a.Level === "High" ? 0 : 1;
        const bRank = b.Level === "High" ? 0 : 1;
        return aRank - bRank || a.File.localeCompare(b.File);
      });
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
        `[${logPrefix}] WARNING: Found ${actionableRisks.length} actionable risk(s) (${highCount} High, ${medCount} Medium) across changed files.`,
        alertColor,
      );
    }
  }

  const fileEntries = summaryByIndex.filter((e): e is FileSummaryEntry =>
    Boolean(e),
  );
  if (fileEntries.length === 0) return null;

  return {
    ActionableRisks: actionableRisks,
    BatchCount: totalBatches,
    FileEntries: fileEntries,
    FormattedSummaries: fileEntries.map((e) => e.Line).join("\n"),
    IntraConnections: intraConnections,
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
      hints.push(
        `Shared symbol/test pair (${stem}): ${group.join(" <-> ")}`,
      );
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
- connections: identify 0-10 concrete cross-file relationships where changes in one file affect or depend on another file (shared API/enum/interface contracts, ZDO/serialization keys, prefab registration, config/build wiring, or production code <-> tests).
  - files: 2+ exact file paths involved.
  - connection_type: one of api_contract, data_zdo, prefab_registry, config_sync, test_coverage, build_tooling, other.
  - summary: concise description of how these files connect.
  - implication: concrete consequence or risk if they fall out of sync, break assumptions, or affect runtime behavior.
  - risk_level: None, Low, Medium, or High.
- system_implications: 0-5 high-level architectural or behavioral implications across the whole changeset (never generic filler).`;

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
      Target: "local",
      Tier: "Batch",
      SystemImplications: [],
    };
  }

  const allPaths =
    filePaths.length > 0
      ? filePaths
      : fileEntries.map((e) => e.Path).filter(Boolean);
  const staticHints = buildStaticCrossFileHints(allPaths);

  const sections: string[] = [];
  if (diffStat.trim()) {
    sections.push(`Diff stat:\n${diffStat.trim()}`);
  }
  if (staticHints.length > 0) {
    sections.push(`Static cross-file hints:\n- ${staticHints.join("\n- ")}`);
  }
  if (intraConnections.length > 0) {
    sections.push(
      `Intra-batch connections already observed:\n${formatCrossFileConnectionsContext(intraConnections, [])}`,
    );
  }
  const summaryBody =
    fileEntries.length > 0
      ? fileEntries.map((e) => e.Line).join("\n")
      : changesContext;
  sections.push(`Per-file summaries / changes:\n${summaryBody}`);

  const chatRes = await invokeTieredChat({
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
          .map((s) => String(s || "").replace(/\r?\n/g, " ").trim())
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
  return path.resolve(scriptDir, "..", ".aisummaryignore");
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
  const resolved = resolveSummaryIgnoreFile(ignoreFile);
  if (fs.existsSync(resolved)) {
    try {
      return parseSummaryIgnoreContent(fs.readFileSync(resolved, "utf8"));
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

  const chunks = diffText.split(/(?=^diff --git )/m);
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
