/**
 * Multi-GPU / multi-host translation swarm scheduler and live Listr2 TUI dashboard.
 *
 * Distributes translation (`--fix`), verification (`--verify`), and verify-fix (`--fix-verify`)
 * batches across every online local GPU and LAN peer (e.g. RTX 5080, RTX 3090 Ti eGPU,
 * Mac Studio Apple Silicon) with per-worker VRAM-aware model selection, failover/requeue,
 * and per-GPU/host live task visibility.
 */

import fs from "node:fs";
import { Listr, ListrLogger, ProcessOutput } from "listr2";
import {
  type AgentsInventory,
  type DiscoveredOllamaWorker,
  extractEndpointPort,
  getDefaultInventoryPath,
  loadAgentsConfig,
} from "../ai-agents.ts";
import { shouldUseListrUi } from "../ai-ollama-tier.ts";
import {
  DEFAULT_FIX_MODEL_TIERS,
  DEFAULT_MODEL_TIERS,
  detectGpuVramBytes,
  isCoderModel,
  listOllamaModels,
  type OllamaClientDeps,
  type OllamaModelInfo,
  type OllamaStreamProgress,
  selectOllamaModel,
  UserInterruptError,
} from "./ollama-client.ts";
import {
  ANSI_CYAN,
  ANSI_DIM,
  ANSI_GREEN,
  ANSI_YELLOW,
  colorize,
} from "./ui.ts";

export type SwarmMode = "translate" | "verify" | "fix-verify";

export interface ResolvedTranslationWorker {
  agentId?: string;
  fixModel: string;
  gpu: string;
  id: string;
  isFixCoder: boolean;
  isLocal: boolean;
  isVerifyCoder: boolean;
  label: string;
  latencyMs: number;
  unifiedMemory?: boolean;
  url: string;
  verifyModel: string;
  vramGb: number | null;
}

export interface OfflineTranslationWorker {
  gpu: string;
  id: string;
  label: string;
  reason: string;
  url: string;
}

export interface SwarmTaskDescriptor {
  batchIndex: number;
  batchTotal: number;
  fileRel: string;
  id: string;
  keyCount: number;
  language: string;
  shortFile: string;
}

export interface SwarmTaskItem<TPayload> extends SwarmTaskDescriptor {
  payload: TPayload;
}

export interface SwarmTaskOutcome<TResult> {
  acceptedCount: number;
  detail?: string;
  failedCount: number;
  flaggedCount?: number;
  result: TResult;
  tokPerSec?: number;
}

export interface SwarmWorkerStats {
  avgTokPerSec: number | null;
  benched: boolean;
  elapsedSec: number;
  errors: number;
  gpu: string;
  id: string;
  keysDone: number;
  label: string;
  model: string;
  tasksCompleted: number;
  url: string;
}

export interface SwarmRunResult<TResult> {
  benchedWorkers: string[];
  elapsedSec: number;
  failedTasks: Array<{ error: string; task: SwarmTaskDescriptor }>;
  results: Array<{
    outcome: SwarmTaskOutcome<TResult>;
    task: SwarmTaskDescriptor;
    worker: ResolvedTranslationWorker;
  }>;
  workerStats: SwarmWorkerStats[];
}

export function normalizeWorkerUrl(url: string): string {
  return url.trim().replace(/\/+$/, "").toLowerCase();
}

export function formatShortTranslationLabel(fileRel: string): string {
  const normalized = fileRel.replace(/\\/g, "/");
  const modMatch = normalized.match(
    /(?:^|\/)src\/([^/]+)\/Assets\/Translations\/[^/]+\/([^/]+)$/i,
  );
  if (modMatch) {
    return `${modMatch[1]}/${modMatch[2]}`;
  }
  const parts = normalized.split("/").filter(Boolean);
  return parts.length >= 2
    ? `${parts[parts.length - 2]}/${parts[parts.length - 1]}`
    : normalized;
}

export function formatWorkerHeader(
  worker: ResolvedTranslationWorker,
  model: string,
): string {
  const vramTag =
    worker.vramGb && worker.vramGb > 0
      ? ` [${worker.vramGb.toFixed(0)}GB${worker.unifiedMemory ? " Unified" : ""}]`
      : "";
  const gpuLabel = worker.gpu || worker.label;
  const hostTag = worker.url.replace(/^https?:\/\//i, "");
  return `${worker.label} | ${gpuLabel}${vramTag} | ${model} @ ${hostTag}`;
}

export function getWorkerModelForMode(
  worker: ResolvedTranslationWorker,
  mode: SwarmMode,
): string {
  return mode === "verify" ? worker.verifyModel : worker.fixModel;
}

function getTierRank(model: string, tiers: readonly string[]): number {
  const lower = model.toLowerCase();
  for (let i = 0; i < tiers.length; i += 1) {
    const tierLower = tiers[i].toLowerCase();
    if (lower === tierLower || lower.startsWith(tierLower)) {
      return i;
    }
  }
  return tiers.length + 1;
}

/**
 * Order workers so the strongest model/GPU for the active mode claims work first
 * (e.g. highest-tier reasoning model for --verify, dedicated TranslateGemma / highest VRAM for --fix).
 */
export function sortWorkersForMode(
  workers: readonly ResolvedTranslationWorker[],
  mode: SwarmMode,
): ResolvedTranslationWorker[] {
  const tiers =
    mode === "verify" ? DEFAULT_MODEL_TIERS : DEFAULT_FIX_MODEL_TIERS;
  return [...workers].sort((a, b) => {
    const modelA = getWorkerModelForMode(a, mode);
    const modelB = getWorkerModelForMode(b, mode);
    const coderA = isCoderModel(modelA) ? 1 : 0;
    const coderB = isCoderModel(modelB) ? 1 : 0;
    if (coderA !== coderB) return coderA - coderB;

    const rankA = getTierRank(modelA, tiers);
    const rankB = getTierRank(modelB, tiers);
    if (rankA !== rankB) return rankA - rankB;

    const vramA = a.vramGb ?? 0;
    const vramB = b.vramGb ?? 0;
    if (vramA !== vramB) return vramB - vramA;

    return a.latencyMs - b.latencyMs;
  });
}

/**
 * When multiple workers are online and there are fewer batches than workers (e.g. a single
 * file with 14 keys across 3 GPUs), auto-shard the batch size so every GPU participates.
 */
export function computeEffectiveBatchSize(options: {
  batchSize: number;
  batchSizeExplicit: boolean;
  fileKeyCounts: readonly number[];
  minKeysPerShard?: number;
  workerCount: number;
}): number {
  const {
    batchSize,
    batchSizeExplicit,
    fileKeyCounts,
    minKeysPerShard = 4,
    workerCount,
  } = options;

  if (batchSizeExplicit || workerCount <= 1 || batchSize <= minKeysPerShard) {
    return batchSize;
  }

  const totalKeys = fileKeyCounts.reduce((sum, n) => sum + n, 0);
  const initialBatches = fileKeyCounts.reduce(
    (sum, n) => sum + (n > 0 ? Math.ceil(n / batchSize) : 0),
    0,
  );
  if (
    initialBatches >= workerCount ||
    totalKeys < workerCount * minKeysPerShard
  ) {
    return batchSize;
  }

  const sharded = Math.max(minKeysPerShard, Math.ceil(totalKeys / workerCount));
  return Math.min(batchSize, sharded);
}

/**
 * Identify configured inventory endpoints that did not come online so the GUI can display them.
 */
export function findOfflineInventoryWorkers(
  onlineWorkers: readonly DiscoveredOllamaWorker[],
  options: {
    configPath?: string;
    inventory?: AgentsInventory | null;
    reason?: string;
  } = {},
): OfflineTranslationWorker[] {
  const {
    configPath = getDefaultInventoryPath(),
    reason = "offline / unreachable",
  } = options;

  let inventory = options.inventory ?? null;
  if (!inventory && configPath && fs.existsSync(configPath)) {
    try {
      inventory = loadAgentsConfig(configPath);
    } catch {
      inventory = null;
    }
  }
  if (!inventory) {
    return [];
  }

  const onlineUrls = new Set(
    onlineWorkers.map((w) => normalizeWorkerUrl(w.url)),
  );
  const onlineAgentPortRoles = new Set<string>();
  for (const w of onlineWorkers) {
    if (w.agentId) {
      const key = `${w.agentId}|${(w.role || "peer").toLowerCase()}|${extractEndpointPort(w.url)}`;
      onlineAgentPortRoles.add(key);
    }
  }

  const offline: OfflineTranslationWorker[] = [];
  const seenOfflineKeys = new Set<string>();

  for (const agent of inventory.agents || []) {
    if (agent.enabled === false) continue;
    for (const ep of agent.endpoints || []) {
      const normalized = normalizeWorkerUrl(ep.url);
      if (!normalized || onlineUrls.has(normalized)) continue;

      const role = (ep.role || "peer").toLowerCase();
      const portRoleKey = `${agent.id}|${role}|${extractEndpointPort(ep.url)}`;
      if (onlineAgentPortRoles.has(portRoleKey)) {
        // Another NIC (e.g. Ethernet vs Wi-Fi) for this same agent daemon is already online.
        continue;
      }
      if (seenOfflineKeys.has(portRoleKey)) {
        continue;
      }
      seenOfflineKeys.add(portRoleKey);

      offline.push({
        gpu: ep.gpu || ep.name,
        id: `${agent.id}:${ep.name}`,
        label: `${agent.name || agent.id} / ${ep.name}`,
        reason,
        url: ep.url.trim().replace(/\/+$/, ""),
      });
    }
  }

  return offline;
}

/**
 * Resolve installed models, VRAM budget, and optimal fix/verify models for every online worker.
 */
export async function resolveTranslationWorkers(options: {
  deps?: Partial<OllamaClientDeps>;
  detectGpuVramBytesFn?: typeof detectGpuVramBytes;
  listOllamaModelsFn?: typeof listOllamaModels;
  requestedModel: string | null;
  signal?: AbortSignal;
  workers: readonly DiscoveredOllamaWorker[];
}): Promise<{
  errors: Array<{ error: string; worker: DiscoveredOllamaWorker }>;
  resolved: ResolvedTranslationWorker[];
}> {
  const {
    deps,
    detectGpuVramBytesFn = detectGpuVramBytes,
    listOllamaModelsFn = listOllamaModels,
    requestedModel,
    signal,
    workers,
  } = options;

  let cachedLocalVramBytes: number | null | undefined;
  const getLocalVramBytes = (): number | null => {
    if (cachedLocalVramBytes === undefined) {
      cachedLocalVramBytes = detectGpuVramBytesFn(deps);
    }
    return cachedLocalVramBytes;
  };

  const resolved: ResolvedTranslationWorker[] = [];
  const errors: Array<{ error: string; worker: DiscoveredOllamaWorker }> = [];

  await Promise.all(
    workers.map(async (worker) => {
      try {
        let installed: OllamaModelInfo[];
        if (worker.modelInfos && worker.modelInfos.length > 0) {
          installed = worker.modelInfos;
        } else if (worker.models.length > 0) {
          installed = worker.models.map((name) => ({ name, size: 0 }));
        } else {
          installed = await listOllamaModelsFn(worker.url, 10.0, {
            deps,
            signal,
          });
        }

        const vramBytes =
          worker.vramGb && worker.vramGb > 0
            ? worker.vramGb * 1024 ** 3
            : worker.isLocal
              ? getLocalVramBytes()
              : null;

        const fixModel = selectOllamaModel(installed, {
          availableVramBytes: vramBytes,
          preferredTiers: DEFAULT_FIX_MODEL_TIERS,
          requestedModel,
        });
        const verifyModel = selectOllamaModel(installed, {
          availableVramBytes: vramBytes,
          preferredTiers: DEFAULT_MODEL_TIERS,
          requestedModel,
        });

        resolved.push({
          agentId: worker.agentId,
          fixModel,
          gpu: worker.gpu || worker.label,
          id: worker.id,
          isFixCoder: isCoderModel(fixModel),
          isLocal: worker.isLocal,
          isVerifyCoder: isCoderModel(verifyModel),
          label: worker.label,
          latencyMs: worker.latencyMs,
          unifiedMemory: worker.unifiedMemory,
          url: worker.url,
          verifyModel,
          vramGb:
            worker.vramGb && worker.vramGb > 0
              ? worker.vramGb
              : vramBytes
                ? vramBytes / 1024 ** 3
                : null,
        });
      } catch (err) {
        if (err instanceof UserInterruptError) {
          throw err;
        }
        errors.push({
          error: err instanceof Error ? err.message : String(err),
          worker,
        });
      }
    }),
  );

  // Restore deterministic order matching input worker order before mode-specific sorting.
  const orderMap = new Map(workers.map((w, i) => [w.id, i]));
  resolved.sort(
    (a, b) => (orderMap.get(a.id) ?? 0) - (orderMap.get(b.id) ?? 0),
  );

  return { errors, resolved };
}

export function formatSwarmRosterSummary(
  workers: readonly ResolvedTranslationWorker[],
  offlineWorkers: readonly OfflineTranslationWorker[],
  mode: SwarmMode,
): string[] {
  const lines: string[] = [];
  const modeLabel =
    mode === "translate"
      ? "--fix"
      : mode === "verify"
        ? "--verify"
        : "--fix-verify";
  lines.push(
    `Translation swarm (${modeLabel}): ${workers.length} active GPU/host(s)` +
      (offlineWorkers.length > 0 ? `, ${offlineWorkers.length} offline` : ""),
  );
  for (const w of workers) {
    const model = getWorkerModelForMode(w, mode);
    lines.push(`  [ONLINE]  ${formatWorkerHeader(w, model)}`);
  }
  for (const off of offlineWorkers) {
    const hostTag = off.url.replace(/^https?:\/\//i, "");
    lines.push(
      `  [OFFLINE] ${off.label} | ${off.gpu} @ ${hostTag} (${off.reason})`,
    );
  }
  return lines;
}

export function formatSwarmCompletionSummary(
  stats: readonly SwarmWorkerStats[],
  offlineWorkers: readonly OfflineTranslationWorker[],
  elapsedSec: number,
  mode: SwarmMode,
): string[] {
  const lines: string[] = [];
  const verb =
    mode === "translate"
      ? "translated"
      : mode === "verify"
        ? "verified"
        : "fixed";
  const totalTasks = stats.reduce((s, w) => s + w.tasksCompleted, 0);
  const totalKeys = stats.reduce((s, w) => s + w.keysDone, 0);
  lines.push(
    `Swarm summary (${elapsedSec.toFixed(1)}s wall): ${totalTasks} batch(es), ${totalKeys} keys ${verb}`,
  );
  for (const w of stats) {
    const hostTag = w.url.replace(/^https?:\/\//i, "");
    const tpsTag =
      w.avgTokPerSec !== null ? `, avg ${w.avgTokPerSec.toFixed(1)} tok/s` : "";
    const statusTag = w.benched
      ? " [BENCHED]"
      : w.tasksCompleted === 0
        ? " [IDLE]"
        : "";
    const errTag = w.errors > 0 ? `, ${w.errors} err` : "";
    lines.push(
      `  - ${w.label} (${w.gpu} | ${w.model} @ ${hostTag}): ${w.tasksCompleted} batch(es), ${w.keysDone} keys${tpsTag}${errTag}${statusTag}`,
    );
  }
  for (const off of offlineWorkers) {
    const hostTag = off.url.replace(/^https?:\/\//i, "");
    lines.push(
      `  - ${off.label} (${off.gpu} @ ${hostTag}): [OFFLINE: ${off.reason}]`,
    );
  }
  return lines;
}

interface WorkerUiHooks {
  appendHistoryLine: (line: string) => void;
  onWorkerTotals: (summary: string) => void;
  setActiveTitle: (title: string) => void;
}

export interface RunTranslationSwarmOptions<TPayload, TResult> {
  env?: NodeJS.ProcessEnv;
  execute: (
    task: SwarmTaskItem<TPayload>,
    worker: ResolvedTranslationWorker,
    hooks: {
      onProgress?: (progress: OllamaStreamProgress) => void;
    },
  ) => Promise<SwarmTaskOutcome<TResult>>;
  maxConsecutiveWorkerErrors?: number;
  maxTaskRequeues?: number;
  mode: SwarmMode;
  offlineWorkers?: readonly OfflineTranslationWorker[];
  onTaskComplete?: (
    task: SwarmTaskItem<TPayload>,
    outcome: SwarmTaskOutcome<TResult>,
    worker: ResolvedTranslationWorker,
  ) => void;
  outputStream?: NodeJS.WriteStream;
  signal?: AbortSignal;
  tasks: readonly SwarmTaskItem<TPayload>[];
  useGui?: boolean;
  verbose?: boolean;
  workers: readonly ResolvedTranslationWorker[];
}

function formatTaskLabel(task: SwarmTaskDescriptor): string {
  const batchPart =
    task.batchTotal > 1
      ? ` [batch ${task.batchIndex}/${task.batchTotal}, ${task.keyCount} keys]`
      : ` [${task.keyCount} keys]`;
  return `${task.language} · ${task.shortFile}${batchPart}`;
}

/**
 * Execute translation/verify/fix-verify batch tasks across all online AI GPUs/hosts
 * with live Listr2 per-GPU/host progress UI and automatic failover/requeue.
 */
export async function runTranslationSwarm<TPayload, TResult>(
  options: RunTranslationSwarmOptions<TPayload, TResult>,
): Promise<SwarmRunResult<TResult>> {
  const {
    env = process.env,
    execute,
    maxConsecutiveWorkerErrors = 2,
    maxTaskRequeues = 1,
    mode,
    offlineWorkers = [],
    onTaskComplete,
    outputStream = process.stderr,
    signal,
    tasks,
    verbose = false,
    workers,
  } = options;

  const startedAt = performance.now();
  const modeLabel =
    mode === "translate"
      ? "--fix"
      : mode === "verify"
        ? "--verify"
        : "--fix-verify";

  if (tasks.length === 0) {
    return {
      benchedWorkers: [],
      elapsedSec: 0,
      failedTasks: [],
      results: [],
      workerStats: workers.map((w) => ({
        avgTokPerSec: null,
        benched: false,
        elapsedSec: 0,
        errors: 0,
        gpu: w.gpu,
        id: w.id,
        keysDone: 0,
        label: w.label,
        model: getWorkerModelForMode(w, mode),
        tasksCompleted: 0,
        url: w.url,
      })),
    };
  }

  const orderedWorkers = sortWorkersForMode(workers, mode);
  const useGui =
    options.useGui !== undefined
      ? options.useGui
      : !verbose && shouldUseListrUi(env);

  const queue: Array<{
    attemptedWorkerIds: Set<string>;
    requeues: number;
    task: SwarmTaskItem<TPayload>;
  }> = tasks.map((task) => ({
    attemptedWorkerIds: new Set<string>(),
    requeues: 0,
    task,
  }));

  const totalTasks = tasks.length;
  const totalKeys = tasks.reduce((sum, t) => sum + t.keyCount, 0);
  let completedTasks = 0;
  let completedKeys = 0;
  const benchedWorkerIds = new Set<string>();
  const results: SwarmRunResult<TResult>["results"] = [];
  const failedTasks: SwarmRunResult<TResult>["failedTasks"] = [];
  const workerStatsMap = new Map<string, SwarmWorkerStats>();
  const workerTpsSamples = new Map<string, number[]>();

  for (const w of orderedWorkers) {
    workerStatsMap.set(w.id, {
      avgTokPerSec: null,
      benched: false,
      elapsedSec: 0,
      errors: 0,
      gpu: w.gpu,
      id: w.id,
      keysDone: 0,
      label: w.label,
      model: getWorkerModelForMode(w, mode),
      tasksCompleted: 0,
      url: w.url,
    });
    workerTpsSamples.set(w.id, []);
  }

  let refreshRootTitle: (() => void) | null = null;
  let abortedByUser = false;

  const runWorkerLoop = async (
    worker: ResolvedTranslationWorker,
    hooks?: WorkerUiHooks,
  ): Promise<void> => {
    const model = getWorkerModelForMode(worker, mode);
    const stats = workerStatsMap.get(worker.id);
    const tpsSamples = workerTpsSamples.get(worker.id);
    if (!stats || !tpsSamples) {
      return;
    }
    const workerStart = performance.now();
    let consecutiveErrors = 0;

    const updateParentTotals = (): void => {
      const avgTps =
        tpsSamples.length > 0
          ? tpsSamples.reduce((a, b) => a + b, 0) / tpsSamples.length
          : null;
      stats.avgTokPerSec = avgTps;
      const tpsStr = avgTps !== null ? `, avg ${avgTps.toFixed(1)} tok/s` : "";
      const errStr = stats.errors > 0 ? `, ${stats.errors} err` : "";
      hooks?.onWorkerTotals(
        `${formatWorkerHeader(worker, model)} — ${stats.tasksCompleted} batch(es), ${stats.keysDone} keys${tpsStr}${errStr}`,
      );
    };

    while (!signal?.aborted && !benchedWorkerIds.has(worker.id)) {
      const nextIdx = queue.findIndex(
        (entry) => !entry.attemptedWorkerIds.has(worker.id),
      );
      if (nextIdx === -1) {
        break;
      }

      const [entry] = queue.splice(nextIdx, 1);
      entry.attemptedWorkerIds.add(worker.id);
      const { task } = entry;
      const taskLabel = formatTaskLabel(task);
      const taskStart = performance.now();

      if (!hooks) {
        const tag = colorize(`[${worker.gpu} | ${model}]`, ANSI_CYAN);
        process.stdout.write(`  ${tag} Starting ${taskLabel}...\n`);
      }

      let livePhase = "prefilling...";
      let tick: ReturnType<typeof setInterval> | null = null;
      if (hooks) {
        hooks.setActiveTitle(`${taskLabel} — ${livePhase}`);
        tick = setInterval(() => {
          const sec = ((performance.now() - taskStart) / 1000).toFixed(1);
          hooks.setActiveTitle(`${taskLabel} — ${livePhase} (${sec}s)`);
          refreshRootTitle?.();
        }, 250);
        if (typeof tick.unref === "function") {
          tick.unref();
        }
      }

      try {
        const outcome = await execute(task, worker, {
          onProgress: hooks
            ? (prog) => {
                livePhase = `${prog.tokens} tok @ ${prog.tokPerSec.toFixed(1)} tok/s`;
              }
            : undefined,
        });

        consecutiveErrors = 0;
        const taskSec = (performance.now() - taskStart) / 1000;
        stats.tasksCompleted += 1;
        stats.keysDone += task.keyCount;
        completedTasks += 1;
        completedKeys += task.keyCount;
        if (outcome.tokPerSec !== undefined && outcome.tokPerSec > 0) {
          tpsSamples.push(outcome.tokPerSec);
        }

        results.push({ outcome, task, worker });
        onTaskComplete?.(task, outcome, worker);

        const tpsInfo =
          outcome.tokPerSec !== undefined && outcome.tokPerSec > 0
            ? `, ${outcome.tokPerSec.toFixed(1)} tok/s`
            : "";
        const extraDetail = outcome.detail ? ` — ${outcome.detail}` : "";
        const badge =
          outcome.failedCount > 0
            ? colorize("[WARN]", ANSI_YELLOW)
            : colorize("[OK]", ANSI_GREEN);
        const countLabel =
          mode === "verify"
            ? `${task.keyCount} checked${outcome.flaggedCount ? `, ${outcome.flaggedCount} flagged` : ""}`
            : `${outcome.acceptedCount}/${task.keyCount} keys`;
        const summaryLine = `${badge} ${taskLabel} -> ${countLabel} (${taskSec.toFixed(1)}s${tpsInfo})${extraDetail}`;

        if (hooks) {
          hooks.appendHistoryLine(summaryLine);
          updateParentTotals();
          refreshRootTitle?.();
        } else {
          const tag = colorize(`[${worker.gpu} | ${model}]`, ANSI_DIM);
          process.stdout.write(`  ${tag} ${summaryLine}\n`);
        }
      } catch (err) {
        if (err instanceof UserInterruptError || signal?.aborted) {
          abortedByUser = true;
          throw err instanceof UserInterruptError
            ? err
            : new UserInterruptError();
        }

        const msg = err instanceof Error ? err.message : String(err);
        consecutiveErrors += 1;
        stats.errors += 1;

        const otherHealthyExists = orderedWorkers.some(
          (w) =>
            w.id !== worker.id &&
            !benchedWorkerIds.has(w.id) &&
            !entry.attemptedWorkerIds.has(w.id),
        );
        const willRequeue =
          otherHealthyExists && entry.requeues < maxTaskRequeues;

        if (willRequeue) {
          entry.requeues += 1;
          queue.unshift(entry);
        } else {
          completedTasks += 1;
          failedTasks.push({ error: msg, task });
        }

        const errLine = `${colorize("[ERR]", ANSI_YELLOW)} ${taskLabel} — ${msg}${willRequeue ? " (requeued to another GPU/host)" : ""}`;
        if (hooks) {
          hooks.appendHistoryLine(errLine);
          updateParentTotals();
          refreshRootTitle?.();
        } else {
          process.stderr.write(`  [${worker.gpu} | ${model}] ${errLine}\n`);
        }

        if (
          consecutiveErrors >= maxConsecutiveWorkerErrors &&
          orderedWorkers.some(
            (w) => w.id !== worker.id && !benchedWorkerIds.has(w.id),
          )
        ) {
          benchedWorkerIds.add(worker.id);
          stats.benched = true;
          if (hooks) {
            hooks.setActiveTitle(
              `Benched after ${consecutiveErrors} consecutive error(s): ${msg.slice(0, 80)}`,
            );
          }
          break;
        }
      } finally {
        if (tick) {
          clearInterval(tick);
        }
      }
    }

    stats.elapsedSec = (performance.now() - workerStart) / 1000;
    if (tpsSamples.length > 0) {
      stats.avgTokPerSec =
        tpsSamples.reduce((a, b) => a + b, 0) / tpsSamples.length;
    }

    if (hooks && !stats.benched) {
      const avgTag =
        stats.avgTokPerSec !== null
          ? `, avg ${stats.avgTokPerSec.toFixed(1)} tok/s`
          : "";
      if (stats.tasksCompleted > 0) {
        hooks.setActiveTitle(
          `Done: ${stats.tasksCompleted} batch(es), ${stats.keysDone} keys in ${stats.elapsedSec.toFixed(1)}s${avgTag}`,
        );
      } else {
        hooks.setActiveTitle("Idle — no remaining tasks");
      }
      updateParentTotals();
    }
  };

  if (useGui) {
    const formatRootTitle = (): string => {
      const elapsed = ((performance.now() - startedAt) / 1000).toFixed(1);
      const activeCount = orderedWorkers.length - benchedWorkerIds.size;
      const offTag =
        offlineWorkers.length > 0 ? `, ${offlineWorkers.length} offline` : "";
      return `Translation Swarm (${modeLabel}) — ${completedTasks}/${totalTasks} batches | ${completedKeys}/${totalKeys} keys | ${activeCount}/${orderedWorkers.length} GPUs/hosts${offTag} (${elapsed}s)`;
    };

    const listrLogger = new ListrLogger({
      processOutput: new ProcessOutput(outputStream, outputStream),
    });

    const listr = new Listr(
      [
        {
          task: (_rootCtx, rootTask) => {
            refreshRootTitle = () => {
              rootTask.title = formatRootTitle();
            };

            const onlineTasks = orderedWorkers.map((worker) => {
              const model = getWorkerModelForMode(worker, mode);
              const header = formatWorkerHeader(worker, model);
              return {
                task: (_ctx: unknown, parentTask: typeof rootTask) =>
                  parentTask.newListr(
                    [
                      {
                        rendererOptions: {
                          bottomBar: 4,
                          persistentOutput: true,
                        },
                        task: async (_subCtx, subTask) => {
                          await runWorkerLoop(worker, {
                            appendHistoryLine: (line) => {
                              subTask.output = line;
                            },
                            onWorkerTotals: (summary) => {
                              parentTask.title = summary;
                            },
                            setActiveTitle: (title) => {
                              subTask.title = title;
                            },
                          });
                        },
                        title: "Starting...",
                      },
                    ],
                    {
                      concurrent: false,
                      exitOnError: false,
                      rendererOptions: {
                        collapseSubtasks: false,
                      },
                    },
                  ),
                title: `${header} — 0 batches, 0 keys`,
              };
            });

            const offlineTasks = offlineWorkers.map((off) => {
              const hostTag = off.url.replace(/^https?:\/\//i, "");
              return {
                task: (_ctx: unknown, task: typeof rootTask) => {
                  task.skip(off.reason);
                },
                title: `${off.label} | ${off.gpu} @ ${hostTag}`,
              };
            });

            return rootTask.newListr([...onlineTasks, ...offlineTasks], {
              concurrent: true,
              exitOnError: false,
              rendererOptions: {
                collapseSubtasks: false,
              },
            });
          },
          title: formatRootTitle(),
        },
      ],
      {
        concurrent: false,
        exitOnError: false,
        fallbackRendererOptions: {
          logger: listrLogger,
        },
        renderer: "default",
        rendererOptions: {
          collapseSubtasks: false,
          logger: listrLogger,
        },
      },
    );

    await listr.run();
  } else {
    for (const line of formatSwarmRosterSummary(
      orderedWorkers,
      offlineWorkers,
      mode,
    )) {
      console.log(line);
    }
    await Promise.all(orderedWorkers.map((worker) => runWorkerLoop(worker)));
  }

  if (abortedByUser || signal?.aborted) {
    throw new UserInterruptError();
  }

  // Drain any orphaned tasks left if all workers were benched.
  while (queue.length > 0) {
    const orphan = queue.shift();
    if (!orphan) break;
    failedTasks.push({
      error: "All Ollama workers failed before completing batch",
      task: orphan.task,
    });
  }

  const elapsedSec = (performance.now() - startedAt) / 1000;
  const workerStats = orderedWorkers
    .map((w) => workerStatsMap.get(w.id))
    .filter((s): s is SwarmWorkerStats => s !== undefined);

  for (const line of formatSwarmCompletionSummary(
    workerStats,
    offlineWorkers,
    elapsedSec,
    mode,
  )) {
    console.log(line);
  }

  return {
    benchedWorkers: [...benchedWorkerIds],
    elapsedSec,
    failedTasks,
    results,
    workerStats,
  };
}
