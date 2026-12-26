#!/usr/bin/env node
/**
 * Cross-platform AI agents CLI, LAN health checker, Wake-on-LAN, model
 * priming/loading, and local eGPU Ollama delegation helper.
 *
 * Reads the gitignored inventory file `scripts/ai-agents.local.json` (template:
 * `scripts/ai-agents.example.json`) and supports:
 *   - `status` (default): probes configured endpoints (and loaded VRAM models)
 *   - `workers`: discovers all online Ollama workers (env + inventory + local scan)
 *   - `wake <id|all>`: sends IEEE 802.3 Wake-on-LAN magic packets (optionally `--wait`)
 *   - `prime [id|all]`: wakes sleeping agents, starts local eGPU, and preloads models
 *   - `load [id|all]` / `unload [id|all]`: loads or unloads models in VRAM
 *   - `egpu [start|restart|status|stop|stats|help]` (+ top-level `start|stop|restart|stats`)
 *   - `commit` / `pr` / `changelog`: delegates to repo AI scripts
 */

import { spawnSync } from "node:child_process";
import dgram from "node:dgram";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";

export interface AgentInterfaceConfig {
  name?: string;
  ip?: string | null;
  mac: string;
}

export interface AgentEndpointConfig {
  name: string;
  url: string;
  provider?: string;
  role?: string;
  healthPath?: string;
  gpu?: string;
  vramGb?: number;
  unifiedMemory?: boolean;
  model?: string;
  preferredModels?: string[];
  keepAlive?: string;
}

export interface LoadedModelInfo {
  name: string;
  sizeBytes: number;
  vramBytes: number;
  expiresAt: string | null;
}

export interface AgentWolTarget {
  name?: string;
  mac: string;
  broadcast?: string;
  localAddress?: string;
  port?: number;
}

export interface AgentWolConfig {
  enabled?: boolean;
  mac?: string;
  fallbackMac?: string;
  broadcast?: string;
  localAddress?: string;
  port?: number;
  targets?: AgentWolTarget[];
}

export interface AgentConfig {
  id: string;
  name?: string;
  enabled?: boolean;
  os?: string;
  host?: string;
  interfaces?: Record<string, AgentInterfaceConfig>;
  endpoints: AgentEndpointConfig[];
  wol?: AgentWolConfig;
  lanOnly?: boolean;
  notes?: string;
}

export interface AgentsDefaults {
  wolPort: number;
  broadcast: string;
  healthPath: string;
  healthTimeoutMs: number;
}

export interface AgentsInventory {
  defaults: AgentsDefaults;
  agents: AgentConfig[];
}

export interface EndpointStatus {
  name: string;
  url: string;
  role: string;
  online: boolean;
  latencyMs: number;
  modelCount: number | null;
  models?: string[];
  loadedModels?: LoadedModelInfo[];
  error: string | null;
}

export interface AgentStatus {
  id: string;
  name: string;
  host: string;
  enabled: boolean;
  online: boolean;
  endpoints: EndpointStatus[];
}

export interface WakeResult {
  id: string;
  name: string;
  mac: string;
  broadcast: string;
  port: number;
  bytesSent: number;
  target?: string;
  localAddress?: string;
  attempts?: WakeResult[];
  errors?: Array<{ target: string; mac: string; error: string }>;
}

export interface WakeRemoteAgentsResult {
  agents: AgentConfig[];
  defaults: AgentsDefaults;
  woken: WakeResult[];
  errors: Array<{ agentId: string; error: string }>;
}

export interface DiscoveredOllamaWorker {
  id: string;
  agentId?: string;
  role?: string;
  label: string;
  url: string;
  isLocal: boolean;
  source: "env" | "inventory" | "local-scan";
  models: string[];
  modelInfos?: Array<{ name: string; size: number }>;
  gpu?: string;
  configuredModel?: string;
  preferredModels?: string[];
  vramGb?: number;
  unifiedMemory?: boolean;
  latencyMs: number;
  maxConcurrency: number;
}

export interface WorkerCandidate {
  id: string;
  agentId?: string;
  role?: string;
  label: string;
  url: string;
  isLocal: boolean;
  source: "env" | "inventory" | "local-scan";
  gpu?: string;
  configuredModel?: string;
  preferredModels?: string[];
  vramGb?: number;
  unifiedMemory?: boolean;
  maxConcurrency?: number;
  healthPath?: string;
}

export interface WorkQueueItemResult<T> {
  index: number;
  value: T;
  workerId: string;
  workerUrl: string;
}

export interface RunWorkQueueResult<T> {
  results: WorkQueueItemResult<T>[];
  failedWorkers: Array<{ id: string; url: string; error: string }>;
  failedIndices: Array<{ index: number; error: string }>;
}

export interface ModelLoadResult {
  agentId: string;
  endpointName: string;
  url: string;
  model: string;
  keepAlive: string | number;
  ok: boolean;
  elapsedMs: number;
  error: string | null;
}

export interface WaitOnlineResult {
  online: boolean;
  elapsedMs: number;
  endpoints: EndpointStatus[];
}

export interface PrimeSummary {
  egpuStarted: boolean;
  woken: WakeResult[];
  loaded: ModelLoadResult[];
  offline: Array<{ agentId: string; name: string; reason: string }>;
  skipped: Array<{ agentId: string; endpointName: string; reason: string }>;
}

export interface EgpuParsedCommand {
  action: "help" | "stats" | "start" | "restart" | "status" | "stop";
  psArgs: string[];
  statsArgs: string[];
  port: string | null;
}

export interface ProcessRunResult {
  status: number;
  error?: Error;
}

export type ProcessRunner = (
  command: string,
  args: string[],
) => ProcessRunResult;

export type SleepFn = (ms: number) => Promise<void>;

export type FetchLike = typeof fetch;
export type UdpSendFn = (
  packet: Buffer,
  port: number,
  broadcast: string,
  localAddress?: string,
) => Promise<number>;

const DEFAULT_CONFIG_VALUES: AgentsDefaults = {
  broadcast: "255.255.255.255",
  healthPath: "/api/tags",
  healthTimeoutMs: 2000,
  wolPort: 9,
};

export function getDefaultInventoryPath(
  baseDir = path.dirname(fileURLToPath(import.meta.url)),
): string {
  return path.join(baseDir, "ai-agents.local.json");
}

export function parseMacAddress(mac: string): Buffer {
  const cleaned = mac
    .trim()
    .replaceAll(":", "")
    .replaceAll("-", "")
    .replaceAll(".", "");
  if (!/^[0-9a-fA-F]{12}$/.test(cleaned)) {
    throw new Error(`Invalid MAC address: "${mac}"`);
  }
  return Buffer.from(cleaned, "hex");
}

export function buildMagicPacket(mac: string): Buffer {
  const macBytes = parseMacAddress(mac);
  const packet = Buffer.alloc(6 + 16 * 6);
  packet.fill(0xff, 0, 6);
  for (let i = 0; i < 16; i += 1) {
    macBytes.copy(packet, 6 + i * 6);
  }
  return packet;
}

export function loadAgentsConfig(configPath: string): AgentsInventory {
  if (!fs.existsSync(configPath)) {
    throw new Error(
      `Agents inventory not found at "${configPath}". Copy scripts/ai-agents.example.json to scripts/ai-agents.local.json and fill in your LAN IPs/MACs.`,
    );
  }

  const raw = JSON.parse(
    fs.readFileSync(configPath, "utf8"),
  ) as Partial<AgentsInventory>;
  const defaults: AgentsDefaults = {
    broadcast: raw.defaults?.broadcast || DEFAULT_CONFIG_VALUES.broadcast,
    healthPath: raw.defaults?.healthPath || DEFAULT_CONFIG_VALUES.healthPath,
    healthTimeoutMs:
      typeof raw.defaults?.healthTimeoutMs === "number" &&
      raw.defaults.healthTimeoutMs > 0
        ? raw.defaults.healthTimeoutMs
        : DEFAULT_CONFIG_VALUES.healthTimeoutMs,
    wolPort:
      typeof raw.defaults?.wolPort === "number" && raw.defaults.wolPort > 0
        ? raw.defaults.wolPort
        : DEFAULT_CONFIG_VALUES.wolPort,
  };

  if (!Array.isArray(raw.agents)) {
    throw new Error(
      `Invalid inventory "${configPath}": "agents" must be an array.`,
    );
  }

  return {
    agents: raw.agents,
    defaults,
  };
}

export async function checkEndpointStatus(
  endpoint: AgentEndpointConfig,
  defaults: AgentsDefaults,
  fetchFn: FetchLike = fetch,
): Promise<EndpointStatus> {
  const baseUrl = endpoint.url.trim().replace(/\/+$/, "");
  const healthPath = endpoint.healthPath || defaults.healthPath;
  const probeUrl = `${baseUrl}${healthPath.startsWith("/") ? "" : "/"}${healthPath}`;
  const controller = new AbortController();
  const timeout = setTimeout(
    () => controller.abort(),
    defaults.healthTimeoutMs,
  );
  const startedAt = Date.now();

  try {
    const response = await fetchFn(probeUrl, {
      method: "GET",
      signal: controller.signal,
    });
    const latencyMs = Date.now() - startedAt;
    if (!response.ok) {
      return {
        error: `HTTP ${response.status}`,
        latencyMs,
        modelCount: null,
        name: endpoint.name,
        online: false,
        role: endpoint.role || "peer",
        url: baseUrl,
      };
    }

    let modelCount: number | null = null;
    let models: string[] = [];
    try {
      const body = (await response.json()) as {
        models?: Array<{ name?: string; model?: string }>;
      };
      if (Array.isArray(body?.models)) {
        modelCount = body.models.length;
        models = body.models
          .map((m) => String(m?.name || m?.model || "").trim())
          .filter(Boolean);
      }
    } catch {
      // Non-JSON health endpoint still counts as online.
    }

    const loadedModels = await fetchLoadedModels(
      baseUrl,
      defaults.healthTimeoutMs,
      fetchFn,
    );

    return {
      error: null,
      latencyMs,
      loadedModels,
      modelCount,
      models,
      name: endpoint.name,
      online: true,
      role: endpoint.role || "peer",
      url: baseUrl,
    };
  } catch (err) {
    const message = err instanceof Error ? err.message : String(err);
    return {
      error: message,
      latencyMs: Date.now() - startedAt,
      modelCount: null,
      name: endpoint.name,
      online: false,
      role: endpoint.role || "peer",
      url: baseUrl,
    };
  } finally {
    clearTimeout(timeout);
  }
}

export async function checkAllAgentsStatus(
  inventory: AgentsInventory,
  options: { fetchFn?: FetchLike; filterId?: string } = {},
): Promise<AgentStatus[]> {
  const fetchFn = options.fetchFn || fetch;
  const selected = options.filterId
    ? inventory.agents.filter((a) => a.id === options.filterId)
    : inventory.agents;

  return Promise.all(
    selected.map(async (agent) => {
      const enabled = agent.enabled !== false;
      if (!enabled) {
        return {
          enabled: false,
          endpoints: [],
          host: agent.host || "",
          id: agent.id,
          name: agent.name || agent.id,
          online: false,
        };
      }
      const endpoints = await Promise.all(
        (agent.endpoints || []).map((ep) =>
          checkEndpointStatus(ep, inventory.defaults, fetchFn),
        ),
      );
      return {
        enabled: true,
        endpoints,
        host: agent.host || "",
        id: agent.id,
        name: agent.name || agent.id,
        online: endpoints.some((ep) => ep.online),
      };
    }),
  );
}

export function defaultUdpSend(
  packet: Buffer,
  port: number,
  broadcast: string,
  localAddress?: string,
): Promise<number> {
  return new Promise((resolve, reject) => {
    const socket = dgram.createSocket("udp4");
    socket.once("error", (err) => {
      socket.close();
      reject(err);
    });
    const onBound = () => {
      socket.setBroadcast(true);
      socket.send(packet, 0, packet.length, port, broadcast, (err, bytes) => {
        socket.close();
        if (err) {
          reject(err);
          return;
        }
        resolve(bytes);
      });
    };
    const bindIp = localAddress?.trim();
    if (bindIp) {
      socket.bind(0, bindIp, onBound);
    } else {
      socket.bind(onBound);
    }
  });
}

export function resolveWolTargets(
  agent: AgentConfig,
  defaults: AgentsDefaults,
  options: { useFallbackMac?: boolean } = {},
): Array<{
  name: string;
  mac: string;
  broadcast: string;
  localAddress?: string;
  port: number;
}> {
  const defaultBroadcast = agent.wol?.broadcast || defaults.broadcast;
  const defaultPort = agent.wol?.port || defaults.wolPort;
  const defaultLocalAddress = agent.wol?.localAddress?.trim() || undefined;

  if (Array.isArray(agent.wol?.targets) && agent.wol.targets.length > 0) {
    const configured = agent.wol.targets
      .filter((t) => Boolean(t?.mac?.trim()))
      .map((t, idx) => ({
        broadcast: t.broadcast || defaultBroadcast,
        localAddress: t.localAddress?.trim() || undefined,
        mac: t.mac.trim(),
        name: t.name?.trim() || `target-${idx + 1}`,
        port: t.port || defaultPort,
      }));
    if (configured.length > 0) {
      if (options.useFallbackMac) {
        const fallback = agent.wol.fallbackMac?.trim().toLowerCase();
        const match = fallback
          ? configured.find((t) => t.mac.toLowerCase() === fallback)
          : undefined;
        return [match ?? configured[configured.length - 1]];
      }
      return configured;
    }
  }

  const mac = options.useFallbackMac
    ? agent.wol?.fallbackMac || agent.wol?.mac
    : agent.wol?.mac || agent.wol?.fallbackMac;
  if (!mac) {
    throw new Error(`No MAC address configured for agent "${agent.id}".`);
  }

  return [
    {
      broadcast: defaultBroadcast,
      localAddress: defaultLocalAddress,
      mac,
      name: options.useFallbackMac ? "fallback" : "primary",
      port: defaultPort,
    },
  ];
}

export async function sendWakeOnLan(
  agent: AgentConfig,
  defaults: AgentsDefaults,
  options: { useFallbackMac?: boolean; sendFn?: UdpSendFn } = {},
): Promise<WakeResult> {
  if (agent.wol?.enabled === false) {
    throw new Error(`Wake-on-LAN is disabled for agent "${agent.id}".`);
  }

  const targets = resolveWolTargets(agent, defaults, {
    useFallbackMac: options.useFallbackMac,
  });
  const sendFn = options.sendFn || defaultUdpSend;
  const attempts: WakeResult[] = [];
  const errors: Array<{ target: string; mac: string; error: string }> = [];

  for (const target of targets) {
    const packet = buildMagicPacket(target.mac);
    try {
      const bytesSent = await sendFn(
        packet,
        target.port,
        target.broadcast,
        target.localAddress,
      );
      attempts.push({
        broadcast: target.broadcast,
        bytesSent,
        id: agent.id,
        localAddress: target.localAddress,
        mac: target.mac,
        name: agent.name || agent.id,
        port: target.port,
        target: target.name,
      });
    } catch (err) {
      errors.push({
        error: err instanceof Error ? err.message : String(err),
        mac: target.mac,
        target: target.name,
      });
    }
  }

  if (attempts.length === 0) {
    const detail = errors
      .map((e) => `${e.target} (${e.mac}): ${e.error}`)
      .join("; ");
    throw new Error(`Failed to send WoL packet to "${agent.id}": ${detail}`);
  }

  const primary = attempts[0];
  if (targets.length === 1 && errors.length === 0) {
    return primary;
  }
  return {
    ...primary,
    attempts,
    ...(errors.length > 0 ? { errors } : {}),
  };
}

export async function wakeRemoteAgents(
  options: {
    configPath?: string;
    inventory?: AgentsInventory | null;
    localLanIps?: string[];
    sendFn?: UdpSendFn;
    useFallbackMac?: boolean;
  } = {},
): Promise<WakeRemoteAgentsResult> {
  const {
    configPath = getDefaultInventoryPath(),
    localLanIps = getLocalLanIpv4Addresses(),
    sendFn,
    useFallbackMac = false,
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
    return {
      agents: [],
      defaults: DEFAULT_CONFIG_VALUES,
      errors: [],
      woken: [],
    };
  }

  const targetedAgents = (inventory.agents || []).filter((agent) => {
    if (agent.enabled === false) return false;
    if (agent.wol?.enabled === false) return false;
    const isLocalAgent = (agent.endpoints || []).some((ep) =>
      isLocalUrl(normalizeBaseUrl(ep.url), localLanIps),
    );
    if (isLocalAgent) return false;
    const hasTargets = Array.isArray(agent.wol?.targets)
      ? agent.wol.targets.some((t) => Boolean(t?.mac?.trim()))
      : false;
    const hasMac = Boolean(
      hasTargets || agent.wol?.mac?.trim() || agent.wol?.fallbackMac?.trim(),
    );
    return hasMac;
  });

  const woken: WakeResult[] = [];
  const errors: Array<{ agentId: string; error: string }> = [];

  await Promise.all(
    targetedAgents.map(async (agent) => {
      try {
        const res = await sendWakeOnLan(agent, inventory.defaults, {
          sendFn,
          useFallbackMac,
        });
        woken.push(res);
      } catch (err) {
        errors.push({
          agentId: agent.id,
          error: err instanceof Error ? err.message : String(err),
        });
      }
    }),
  );

  return {
    agents: targetedAgents,
    defaults: inventory.defaults,
    errors,
    woken,
  };
}

const DISABLED_HOST_VALUES = new Set(["none", "off", "false", "0", "disabled"]);

function normalizeBaseUrl(raw: string): string {
  const trimmed = raw.trim().replace(/\/+$/, "");
  if (!trimmed) return "";
  return /^https?:\/\//i.test(trimmed) ? trimmed : `http://${trimmed}`;
}

export function extractEndpointPort(url: string): string {
  try {
    const parsed = new URL(normalizeBaseUrl(url));
    if (parsed.port) return parsed.port;
    return parsed.protocol === "https:" ? "443" : "80";
  } catch {
    const match = /:(\d+)(?:$|\/)/.exec(url);
    return match ? match[1] : "11434";
  }
}

export function getLocalLanIpv4Addresses(): string[] {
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
    // Ignore interface enumeration failures.
  }
  return ips;
}

function isLocalUrl(url: string, localLanIps: string[]): boolean {
  const match = /^https?:\/\/([^:/]+)/i.exec(url);
  if (!match) return false;
  const host = match[1].toLowerCase();
  return (
    host === "127.0.0.1" ||
    host === "localhost" ||
    host === "0.0.0.0" ||
    localLanIps.includes(host)
  );
}

export function lookupInventoryEndpointByUrl(
  url: string,
  configPath = getDefaultInventoryPath(),
): {
  agentId: string;
  agentName: string;
  gpu?: string;
  label: string;
  unifiedMemory?: boolean;
  vramGb?: number;
} | null {
  const normalized = normalizeBaseUrl(url).toLowerCase();
  if (!normalized || !configPath || !fs.existsSync(configPath)) return null;
  try {
    const inventory = loadAgentsConfig(configPath);
    for (const agent of inventory.agents || []) {
      if (agent.enabled === false) continue;
      for (const ep of agent.endpoints || []) {
        if (normalizeBaseUrl(ep.url).toLowerCase() === normalized) {
          return {
            agentId: agent.id,
            agentName: agent.name || agent.id,
            gpu: ep.gpu,
            label: `${agent.name || agent.id} / ${ep.name}`,
            unifiedMemory: ep.unifiedMemory,
            vramGb: ep.vramGb,
          };
        }
      }
    }
  } catch {
    return null;
  }
  return null;
}

export function collectWorkerCandidates(
  options: {
    env?: NodeJS.ProcessEnv;
    inventory?: AgentsInventory | null;
    localLanIps?: string[];
    localPorts?: number[];
  } = {},
): WorkerCandidate[] {
  const {
    env = process.env,
    inventory = null,
    localLanIps = getLocalLanIpv4Addresses(),
    localPorts = [11434, 11435],
  } = options;

  const seenUrls = new Set<string>();
  const candidates: WorkerCandidate[] = [];
  const add = (candidate: WorkerCandidate) => {
    const url = normalizeBaseUrl(candidate.url);
    if (!url || seenUrls.has(url)) return;
    seenUrls.add(url);
    candidates.push({ ...candidate, url });
  };

  const inventoryByUrl = new Map<
    string,
    {
      agentId: string;
      configuredModel?: string;
      gpu?: string;
      healthPath?: string;
      label: string;
      preferredModels?: string[];
      role: string;
      unifiedMemory?: boolean;
      vramGb?: number;
    }
  >();
  if (inventory?.agents) {
    for (const agent of inventory.agents) {
      if (agent.enabled === false) continue;
      for (const ep of agent.endpoints || []) {
        const url = normalizeBaseUrl(ep.url);
        if (!url) continue;
        inventoryByUrl.set(url.toLowerCase(), {
          agentId: agent.id,
          configuredModel: ep.model,
          gpu: ep.gpu,
          healthPath: ep.healthPath || inventory.defaults.healthPath,
          label: `${agent.name || agent.id} / ${ep.name}`,
          preferredModels: ep.preferredModels,
          role: ep.role || "peer",
          unifiedMemory: ep.unifiedMemory,
          vramGb: ep.vramGb,
        });
      }
    }
  }

  // 1. Explicit env overrides (highest priority)
  const primaryEnv = env.OLLAMA_HOST?.trim();
  if (primaryEnv && !DISABLED_HOST_VALUES.has(primaryEnv.toLowerCase())) {
    const url = normalizeBaseUrl(primaryEnv);
    const invMeta = inventoryByUrl.get(url.toLowerCase());
    add({
      agentId: invMeta?.agentId,
      configuredModel: invMeta?.configuredModel,
      gpu: invMeta?.gpu,
      healthPath: invMeta?.healthPath,
      id: "env:primary",
      isLocal: isLocalUrl(url, localLanIps),
      label: invMeta?.label ?? `OLLAMA_HOST (${url})`,
      preferredModels: invMeta?.preferredModels,
      role: invMeta?.role,
      source: "env",
      unifiedMemory: invMeta?.unifiedMemory,
      url,
      vramGb: invMeta?.vramGb,
    });
  }

  const secondaryEnv = env.AI_SECONDARY_OLLAMA_HOST?.trim();
  if (secondaryEnv && !DISABLED_HOST_VALUES.has(secondaryEnv.toLowerCase())) {
    const url = normalizeBaseUrl(secondaryEnv);
    const invMeta = inventoryByUrl.get(url.toLowerCase());
    add({
      agentId: invMeta?.agentId,
      configuredModel: invMeta?.configuredModel,
      gpu: invMeta?.gpu,
      healthPath: invMeta?.healthPath,
      id: "env:secondary",
      isLocal: isLocalUrl(url, localLanIps),
      label: invMeta?.label ?? `AI_SECONDARY_OLLAMA_HOST (${url})`,
      preferredModels: invMeta?.preferredModels,
      role: invMeta?.role,
      source: "env",
      unifiedMemory: invMeta?.unifiedMemory,
      url,
      vramGb: invMeta?.vramGb,
    });
  }

  const listEnv = env.AI_OLLAMA_HOSTS?.trim();
  if (listEnv && !DISABLED_HOST_VALUES.has(listEnv.toLowerCase())) {
    const parts = listEnv.split(/[\s,;]+/).filter(Boolean);
    for (let i = 0; i < parts.length; i += 1) {
      const url = normalizeBaseUrl(parts[i]);
      const invMeta = inventoryByUrl.get(url.toLowerCase());
      add({
        agentId: invMeta?.agentId,
        configuredModel: invMeta?.configuredModel,
        gpu: invMeta?.gpu,
        healthPath: invMeta?.healthPath,
        id: `env:host-${i + 1}`,
        isLocal: isLocalUrl(url, localLanIps),
        label: invMeta?.label ?? `AI_OLLAMA_HOSTS[${i}] (${url})`,
        preferredModels: invMeta?.preferredModels,
        role: invMeta?.role,
        source: "env",
        unifiedMemory: invMeta?.unifiedMemory,
        url,
        vramGb: invMeta?.vramGb,
      });
    }
  }

  // 2. Local inventory file (optional, gitignored)
  if (inventory?.agents) {
    for (const agent of inventory.agents) {
      if (agent.enabled === false) continue;
      for (const ep of agent.endpoints || []) {
        const url = normalizeBaseUrl(ep.url);
        if (!url) continue;
        add({
          agentId: agent.id,
          configuredModel: ep.model,
          gpu: ep.gpu,
          healthPath: ep.healthPath || inventory.defaults.healthPath,
          id: `${agent.id}:${ep.name}`,
          isLocal: isLocalUrl(url, localLanIps),
          label: `${agent.name || agent.id} / ${ep.name}`,
          preferredModels: ep.preferredModels,
          role: ep.role || "peer",
          source: "inventory",
          unifiedMemory: ep.unifiedMemory,
          url,
          vramGb: ep.vramGb,
        });
      }
    }
  }

  // 3. Local machine scan (loopback + active LAN IPv4s)
  for (const port of localPorts) {
    add({
      id: `local:127.0.0.1:${port}`,
      isLocal: true,
      label: `local:${port}`,
      source: "local-scan",
      url: `http://127.0.0.1:${port}`,
    });
    for (const ip of localLanIps) {
      add({
        id: `local:${ip}:${port}`,
        isLocal: true,
        label: `local:${ip}:${port}`,
        source: "local-scan",
        url: `http://${ip}:${port}`,
      });
    }
  }

  return candidates;
}

export async function discoverOllamaWorkers(
  options: {
    env?: NodeJS.ProcessEnv;
    configPath?: string;
    fetchFn?: FetchLike;
    localLanIps?: string[];
    localPorts?: number[];
    probeTimeoutMs?: number;
  } = {},
): Promise<DiscoveredOllamaWorker[]> {
  const {
    env = process.env,
    configPath = getDefaultInventoryPath(),
    fetchFn = fetch,
    localLanIps = getLocalLanIpv4Addresses(),
    localPorts = [11434, 11435],
    probeTimeoutMs = 800,
  } = options;

  let inventory: AgentsInventory | null = null;
  if (configPath && fs.existsSync(configPath)) {
    try {
      inventory = loadAgentsConfig(configPath);
    } catch {
      inventory = null;
    }
  }

  const candidates = collectWorkerCandidates({
    env,
    inventory,
    localLanIps,
    localPorts,
  });

  const probed = await Promise.all(
    candidates.map(
      async (candidate): Promise<DiscoveredOllamaWorker | null> => {
        const healthPath = candidate.healthPath || "/api/tags";
        const probeUrl = `${candidate.url}${healthPath.startsWith("/") ? "" : "/"}${healthPath}`;
        const controller = new AbortController();
        const timeout = setTimeout(() => controller.abort(), probeTimeoutMs);
        const startedAt = Date.now();
        try {
          const res = await fetchFn(probeUrl, {
            method: "GET",
            signal: controller.signal,
          });
          if (!res.ok) return null;
          const body = (await res.json()) as {
            models?: Array<{ name?: string; model?: string; size?: number }>;
          };
          const modelInfos = Array.isArray(body?.models)
            ? body.models
                .map((m) => ({
                  name: String(m?.name || m?.model || "").trim(),
                  size: Number(m?.size ?? 0) || 0,
                }))
                .filter((m) => m.name.length > 0)
            : [];
          const models = modelInfos.map((m) => m.name);
          return {
            agentId: candidate.agentId,
            configuredModel: candidate.configuredModel,
            gpu: candidate.gpu,
            id: candidate.id,
            isLocal: candidate.isLocal,
            label: candidate.label,
            latencyMs: Date.now() - startedAt,
            maxConcurrency: candidate.maxConcurrency ?? 1,
            modelInfos,
            models,
            preferredModels: candidate.preferredModels,
            role: candidate.role,
            source: candidate.source,
            unifiedMemory: candidate.unifiedMemory,
            url: candidate.url,
            vramGb: candidate.vramGb,
          };
        } catch {
          return null;
        } finally {
          clearTimeout(timeout);
        }
      },
    ),
  );

  // Sort: local workers first, env > inventory > local-scan, then lowest latency.
  const sourceRank = (source: DiscoveredOllamaWorker["source"]): number =>
    source === "env" ? 0 : source === "inventory" ? 1 : 2;
  const sorted = probed
    .filter((w): w is DiscoveredOllamaWorker => w !== null)
    .sort((a, b) => {
      if (a.isLocal !== b.isLocal) return a.isLocal ? -1 : 1;
      const rankDiff = sourceRank(a.source) - sourceRank(b.source);
      if (rankDiff !== 0) return rankDiff;
      return a.latencyMs - b.latencyMs;
    });

  // Deduplicate redundant aliases:
  // - Local machine daemons sharing the same port (e.g. 100.13.37.62:11434 + 127.0.0.1:11434)
  // - Remote NIC aliases per agent (e.g. Ethernet + Wi-Fi pointing at the same daemon on :11434)
  const seenLocalPorts = new Set<string>();
  const seenAgentPortRoles = new Set<string>();
  const deduped: DiscoveredOllamaWorker[] = [];
  for (const worker of sorted) {
    const port = extractEndpointPort(worker.url);
    if (worker.isLocal) {
      if (seenLocalPorts.has(port)) {
        continue;
      }
      seenLocalPorts.add(port);
    }
    if (worker.agentId) {
      const role = (worker.role || "peer").toLowerCase();
      const key = `${worker.agentId}|${role}|${port}`;
      if (seenAgentPortRoles.has(key)) {
        continue;
      }
      seenAgentPortRoles.add(key);
    }
    deduped.push(worker);
  }
  return deduped;
}

export function selectModelForWorker(
  worker: Pick<DiscoveredOllamaWorker, "models">,
  preferredModels: string[],
  fallbackModel = "",
): string {
  if (!worker.models.length) {
    return preferredModels[0] || fallbackModel;
  }
  const availableLower = new Map(
    worker.models.map((m) => [m.toLowerCase(), m]),
  );
  for (const preferred of preferredModels) {
    const exact = availableLower.get(preferred.toLowerCase());
    if (exact) return exact;
    const prefix = worker.models.find((m) =>
      m.toLowerCase().startsWith(`${preferred.toLowerCase()}:`),
    );
    if (prefix) return prefix;
  }
  return fallbackModel && availableLower.has(fallbackModel.toLowerCase())
    ? availableLower.get(fallbackModel.toLowerCase())!
    : worker.models[0];
}

export async function runWorkStealingPool<TItem, TResult>(options: {
  items: TItem[];
  workers: DiscoveredOllamaWorker[];
  execute: (
    item: TItem,
    index: number,
    worker: DiscoveredOllamaWorker,
  ) => Promise<TResult>;
  onWorkerFailed?: (worker: DiscoveredOllamaWorker, error: unknown) => void;
}): Promise<RunWorkQueueResult<TResult>> {
  const { items, workers, execute, onWorkerFailed } = options;
  if (items.length === 0) {
    return { failedIndices: [], failedWorkers: [], results: [] };
  }
  if (workers.length === 0) {
    return {
      failedIndices: items.map((_, index) => ({
        error: "No online Ollama workers available",
        index,
      })),
      failedWorkers: [],
      results: [],
    };
  }

  const queue: Array<{
    index: number;
    item: TItem;
    attemptedWorkers: Set<string>;
  }> = items.map((item, index) => ({
    attemptedWorkers: new Set<string>(),
    index,
    item,
  }));
  const results = new Array<WorkQueueItemResult<TResult> | undefined>(
    items.length,
  );
  const deadWorkers = new Set<string>();
  const failedWorkers: Array<{ id: string; url: string; error: string }> = [];
  const failedIndices: Array<{ index: number; error: string }> = [];
  let activeSlots = workers.reduce(
    (sum, w) => sum + Math.max(1, w.maxConcurrency || 1),
    0,
  );

  const workerLoops = workers.flatMap((worker) => {
    const slotCount = Math.max(1, worker.maxConcurrency || 1);
    return Array.from({ length: slotCount }, async () => {
      while (!deadWorkers.has(worker.id)) {
        const nextPos = queue.findIndex(
          (entry) => !entry.attemptedWorkers.has(worker.id),
        );
        if (nextPos === -1) {
          break;
        }
        const [entry] = queue.splice(nextPos, 1);
        entry.attemptedWorkers.add(worker.id);

        try {
          const value = await execute(entry.item, entry.index, worker);
          results[entry.index] = {
            index: entry.index,
            value,
            workerId: worker.id,
            workerUrl: worker.url,
          };
        } catch (err) {
          const message = err instanceof Error ? err.message : String(err);
          if (!deadWorkers.has(worker.id)) {
            deadWorkers.add(worker.id);
            failedWorkers.push({
              error: message,
              id: worker.id,
              url: worker.url,
            });
            onWorkerFailed?.(worker, err);
          }

          const hasRemainingWorker = workers.some(
            (w) => !deadWorkers.has(w.id) && !entry.attemptedWorkers.has(w.id),
          );
          if (hasRemainingWorker) {
            queue.unshift(entry);
          } else {
            failedIndices.push({ error: message, index: entry.index });
          }
          break;
        }
      }
      activeSlots -= 1;
      if (activeSlots === 0 && queue.length > 0) {
        while (queue.length > 0) {
          const orphan = queue.shift()!;
          failedIndices.push({
            error: "All Ollama workers failed before completing item",
            index: orphan.index,
          });
        }
      }
    });
  });

  await Promise.all(workerLoops);

  return {
    failedIndices: failedIndices.sort((a, b) => a.index - b.index),
    failedWorkers,
    results: results.filter(
      (r): r is WorkQueueItemResult<TResult> => r !== undefined,
    ),
  };
}

export const DEFAULT_PREFERRED_MODELS = [
  "qwen4:35b-a3b",
  "hf.co/bartowski/Nemotron-Labs-Cascade-3-30B-A3B-GGUF:Q4_0",
  "qwen3.6:35b-a3b",
  "qwen3-coder:30b",
  "qwen3-coder-next",
  "glm-4.7-flash",
  "gemma4:26b",
  "nemotron-3-nano",
  "gemma4:12b",
  "qwen3.5:9b",
  "qwen3.8:27b",
  "devstral-small-2:24b",
  "gpt-oss:20b",
  "qwen2.5-coder:14b",
  "qwen3:14b",
  "qwen2.5-coder:7b",
  "qwen3:8b",
  "qwen2.5-coder:3b",
];

export const DEFAULT_PRIME_KEEP_ALIVE = "15m";

function defaultSleep(ms: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

function defaultProcessRunner(
  command: string,
  args: string[],
): ProcessRunResult {
  const res = spawnSync(command, args, {
    stdio: "inherit",
    windowsHide: false,
  });
  if (res.error) {
    return { error: res.error, status: 1 };
  }
  return { status: typeof res.status === "number" ? res.status : 0 };
}

export async function fetchLoadedModels(
  baseUrl: string,
  timeoutMs = 2000,
  fetchFn: FetchLike = fetch,
): Promise<LoadedModelInfo[]> {
  const normalized = baseUrl.trim().replace(/\/+$/, "");
  const controller = new AbortController();
  const timeout = setTimeout(() => controller.abort(), timeoutMs);
  try {
    const res = await fetchFn(`${normalized}/api/ps`, {
      method: "GET",
      signal: controller.signal,
    });
    if (!res.ok) return [];
    const body = (await res.json()) as {
      models?: Array<{
        name?: string;
        model?: string;
        size?: number;
        size_vram?: number;
        expires_at?: string;
      }>;
    };
    if (!Array.isArray(body?.models)) return [];
    return body.models
      .map((m) => ({
        expiresAt: m?.expires_at ? String(m.expires_at) : null,
        name: String(m?.name || m?.model || "").trim(),
        sizeBytes: typeof m?.size === "number" ? m.size : 0,
        vramBytes: typeof m?.size_vram === "number" ? m.size_vram : 0,
      }))
      .filter((m) => m.name.length > 0);
  } catch {
    return [];
  } finally {
    clearTimeout(timeout);
  }
}

export function resolvePreferredModels(
  endpoint: Pick<AgentEndpointConfig, "model" | "preferredModels">,
  explicitModel = "",
  env: NodeJS.ProcessEnv = process.env,
): string[] {
  const ordered: string[] = [];
  const pushUnique = (value?: string) => {
    const trimmed = value?.trim();
    if (!trimmed) return;
    if (!ordered.some((m) => m.toLowerCase() === trimmed.toLowerCase())) {
      ordered.push(trimmed);
    }
  };
  pushUnique(explicitModel);
  pushUnique(endpoint.model);
  for (const preferred of endpoint.preferredModels ?? []) {
    pushUnique(preferred);
  }
  pushUnique(env.OLLAMA_MODEL);
  for (const fallback of DEFAULT_PREFERRED_MODELS) {
    pushUnique(fallback);
  }
  return ordered;
}

export function isLocalEgpuEndpoint(
  endpoint: Pick<AgentEndpointConfig, "name" | "role" | "url">,
  localLanIps: string[] = getLocalLanIpv4Addresses(),
): boolean {
  const normalized = normalizeBaseUrl(endpoint.url);
  if (!isLocalUrl(normalized, localLanIps)) return false;
  if (endpoint.role?.toLowerCase() === "secondary") return true;
  if (endpoint.name.toLowerCase().includes("egpu")) return true;
  return /:11435(?:$|\/)/.test(normalized);
}

export async function waitForAgentOnline(
  agent: AgentConfig,
  defaults: AgentsDefaults,
  options: {
    timeoutMs?: number;
    pollIntervalMs?: number;
    fetchFn?: FetchLike;
    sleepFn?: SleepFn;
  } = {},
): Promise<WaitOnlineResult> {
  const {
    timeoutMs = 60_000,
    pollIntervalMs = 2_000,
    fetchFn = fetch,
    sleepFn = defaultSleep,
  } = options;
  const startedAt = Date.now();
  let lastEndpoints: EndpointStatus[] = [];

  while (true) {
    lastEndpoints = await Promise.all(
      (agent.endpoints || []).map((ep) =>
        checkEndpointStatus(ep, defaults, fetchFn),
      ),
    );
    if (lastEndpoints.some((ep) => ep.online)) {
      return {
        elapsedMs: Date.now() - startedAt,
        endpoints: lastEndpoints,
        online: true,
      };
    }
    const elapsed = Date.now() - startedAt;
    if (elapsed >= timeoutMs) {
      return {
        elapsedMs: elapsed,
        endpoints: lastEndpoints,
        online: false,
      };
    }
    await sleepFn(Math.min(pollIntervalMs, Math.max(10, timeoutMs - elapsed)));
  }
}

export async function loadModelOnEndpoint(
  agentId: string,
  endpoint: AgentEndpointConfig,
  options: {
    model: string;
    keepAlive?: string | number;
    timeoutMs?: number;
    fetchFn?: FetchLike;
  },
): Promise<ModelLoadResult> {
  const {
    model,
    keepAlive = endpoint.keepAlive ?? DEFAULT_PRIME_KEEP_ALIVE,
    timeoutMs = 120_000,
    fetchFn = fetch,
  } = options;
  const baseUrl = normalizeBaseUrl(endpoint.url);
  const controller = new AbortController();
  const timeout = setTimeout(() => controller.abort(), timeoutMs);
  const startedAt = Date.now();

  try {
    const res = await fetchFn(`${baseUrl}/api/generate`, {
      body: JSON.stringify({
        keep_alive: keepAlive,
        model,
        prompt: "",
        stream: false,
      }),
      headers: { "Content-Type": "application/json" },
      method: "POST",
      signal: controller.signal,
    });
    const elapsedMs = Date.now() - startedAt;
    if (!res.ok) {
      let detail = `HTTP ${res.status}`;
      try {
        const text = (await res.text()).trim();
        if (text) detail = `${detail}: ${text.slice(0, 160)}`;
      } catch {
        // Ignore body read failures.
      }
      return {
        agentId,
        elapsedMs,
        endpointName: endpoint.name,
        error: detail,
        keepAlive,
        model,
        ok: false,
        url: baseUrl,
      };
    }
    return {
      agentId,
      elapsedMs,
      endpointName: endpoint.name,
      error: null,
      keepAlive,
      model,
      ok: true,
      url: baseUrl,
    };
  } catch (err) {
    return {
      agentId,
      elapsedMs: Date.now() - startedAt,
      endpointName: endpoint.name,
      error: err instanceof Error ? err.message : String(err),
      keepAlive,
      model,
      ok: false,
      url: baseUrl,
    };
  } finally {
    clearTimeout(timeout);
  }
}

export async function loadAgentsModels(
  inventory: AgentsInventory,
  options: {
    filterId?: string;
    model?: string;
    keepAlive?: string | number;
    env?: NodeJS.ProcessEnv;
    fetchFn?: FetchLike;
    timeoutMs?: number;
  } = {},
): Promise<{
  loaded: ModelLoadResult[];
  skipped: Array<{ agentId: string; endpointName: string; reason: string }>;
}> {
  const fetchFn = options.fetchFn ?? fetch;
  const env = options.env ?? process.env;
  const selected = selectEnabledAgents(inventory, options.filterId);
  const loaded: ModelLoadResult[] = [];
  const skipped: Array<{
    agentId: string;
    endpointName: string;
    reason: string;
  }> = [];

  await Promise.all(
    selected.map(async (agent) => {
      const handledPortRoles = new Map<string, string>();
      for (const ep of agent.endpoints || []) {
        const portRoleKey = `${extractEndpointPort(ep.url)}|${(ep.role || "peer").toLowerCase()}`;
        const priorName = handledPortRoles.get(portRoleKey);
        if (priorName) {
          skipped.push({
            agentId: agent.id,
            endpointName: ep.name,
            reason: `redundant interface (already handled via ${priorName})`,
          });
          continue;
        }
        const status = await checkEndpointStatus(
          ep,
          inventory.defaults,
          fetchFn,
        );
        if (!status.online) {
          skipped.push({
            agentId: agent.id,
            endpointName: ep.name,
            reason: status.error ? `offline (${status.error})` : "offline",
          });
          continue;
        }
        handledPortRoles.set(portRoleKey, ep.name);
        const available = status.models ?? [];
        const preferred = resolvePreferredModels(ep, options.model || "", env);
        const chosen = selectModelForWorker(
          { models: available },
          preferred,
          options.model || "",
        );
        if (!chosen) {
          skipped.push({
            agentId: agent.id,
            endpointName: ep.name,
            reason: "no installed models found",
          });
          continue;
        }
        const result = await loadModelOnEndpoint(agent.id, ep, {
          fetchFn,
          keepAlive: options.keepAlive,
          model: chosen,
          timeoutMs: options.timeoutMs,
        });
        loaded.push(result);
      }
    }),
  );

  return { loaded, skipped };
}

export async function unloadAgentsModels(
  inventory: AgentsInventory,
  options: {
    filterId?: string;
    model?: string;
    fetchFn?: FetchLike;
    timeoutMs?: number;
  } = {},
): Promise<{
  unloaded: ModelLoadResult[];
  skipped: Array<{ agentId: string; endpointName: string; reason: string }>;
}> {
  const fetchFn = options.fetchFn ?? fetch;
  const selected = selectEnabledAgents(inventory, options.filterId);
  const unloaded: ModelLoadResult[] = [];
  const skipped: Array<{
    agentId: string;
    endpointName: string;
    reason: string;
  }> = [];

  await Promise.all(
    selected.map(async (agent) => {
      const handledPortRoles = new Map<string, string>();
      for (const ep of agent.endpoints || []) {
        const portRoleKey = `${extractEndpointPort(ep.url)}|${(ep.role || "peer").toLowerCase()}`;
        const priorName = handledPortRoles.get(portRoleKey);
        if (priorName) {
          skipped.push({
            agentId: agent.id,
            endpointName: ep.name,
            reason: `redundant interface (already handled via ${priorName})`,
          });
          continue;
        }
        const status = await checkEndpointStatus(
          ep,
          inventory.defaults,
          fetchFn,
        );
        if (!status.online) {
          skipped.push({
            agentId: agent.id,
            endpointName: ep.name,
            reason: status.error ? `offline (${status.error})` : "offline",
          });
          continue;
        }
        handledPortRoles.set(portRoleKey, ep.name);
        const modelsToUnload = options.model?.trim()
          ? [options.model.trim()]
          : (status.loadedModels ?? []).map((m) => m.name);
        if (modelsToUnload.length === 0) {
          skipped.push({
            agentId: agent.id,
            endpointName: ep.name,
            reason: "already idle (no models loaded)",
          });
          continue;
        }
        for (const model of modelsToUnload) {
          const res = await loadModelOnEndpoint(agent.id, ep, {
            fetchFn,
            keepAlive: 0,
            model,
            timeoutMs: options.timeoutMs,
          });
          unloaded.push(res);
        }
      }
    }),
  );

  return { skipped, unloaded };
}

function selectEnabledAgents(
  inventory: AgentsInventory,
  filterId?: string,
): AgentConfig[] {
  if (filterId && filterId !== "all") {
    const matched = inventory.agents.filter((a) => a.id === filterId);
    if (matched.length === 0) {
      throw new Error(`No matching agent found for "${filterId}".`);
    }
    return matched.filter((a) => a.enabled !== false);
  }
  return inventory.agents.filter((a) => a.enabled !== false);
}

export async function primeAgents(
  inventory: AgentsInventory,
  options: {
    filterId?: string;
    model?: string;
    keepAlive?: string | number;
    wake?: boolean;
    startEgpu?: boolean;
    waitTimeoutMs?: number;
    pollIntervalMs?: number;
    fallbackMac?: boolean;
    egpuArgs?: string[];
    env?: NodeJS.ProcessEnv;
    fetchFn?: FetchLike;
    sendFn?: UdpSendFn;
    sleepFn?: SleepFn;
    runEgpuFn?: (args: string[]) => ProcessRunResult;
    localLanIps?: string[];
    loadTimeoutMs?: number;
  } = {},
): Promise<PrimeSummary> {
  const {
    filterId,
    model = "",
    keepAlive = DEFAULT_PRIME_KEEP_ALIVE,
    wake = true,
    startEgpu = true,
    waitTimeoutMs = 60_000,
    pollIntervalMs = 2_000,
    fallbackMac = false,
    egpuArgs = [],
    env = process.env,
    fetchFn = fetch,
    sendFn,
    sleepFn = defaultSleep,
    runEgpuFn = (args) => runEgpuCommand(args),
    localLanIps = getLocalLanIpv4Addresses(),
    loadTimeoutMs = 120_000,
  } = options;

  const selected = selectEnabledAgents(inventory, filterId);
  const initialStatuses = await checkAllAgentsStatus(
    { agents: selected, defaults: inventory.defaults },
    { fetchFn },
  );
  const statusById = new Map(initialStatuses.map((s) => [s.id, s]));

  let egpuStarted = false;
  const woken: WakeResult[] = [];
  const wokenIds = new Set<string>();
  const offline: Array<{ agentId: string; name: string; reason: string }> = [];
  const loaded: ModelLoadResult[] = [];
  const skipped: Array<{
    agentId: string;
    endpointName: string;
    reason: string;
  }> = [];

  // 1. Start local eGPU Ollama if any targeted local eGPU endpoint is offline
  if (startEgpu) {
    const needsEgpu = selected.some((agent) => {
      const st = statusById.get(agent.id);
      return (agent.endpoints || []).some((ep, idx) => {
        const epSt = st?.endpoints[idx];
        return !epSt?.online && isLocalEgpuEndpoint(ep, localLanIps);
      });
    });
    if (needsEgpu) {
      const egpuRes = runEgpuFn(["start", ...egpuArgs]);
      if (egpuRes.status === 0) {
        egpuStarted = true;
      }
    }
  }

  // 2. Wake sleeping remote agents via WoL
  if (wake) {
    for (const agent of selected) {
      const st = statusById.get(agent.id);
      if (st?.online) continue;
      const isLocalAgent = (agent.endpoints || []).some((ep) =>
        isLocalUrl(normalizeBaseUrl(ep.url), localLanIps),
      );
      if (isLocalAgent) continue;
      if (agent.wol?.enabled === false) continue;
      const hasMac = Boolean(
        fallbackMac
          ? agent.wol?.fallbackMac || agent.wol?.mac
          : agent.wol?.mac || agent.wol?.fallbackMac,
      );
      if (!hasMac) continue;
      const wakeRes = await sendWakeOnLan(agent, inventory.defaults, {
        sendFn,
        useFallbackMac: fallbackMac,
      });
      woken.push(wakeRes);
      wokenIds.add(agent.id);
    }
  }

  // 3. Re-probe (waiting for woken agents to come online) and load models
  await Promise.all(
    selected.map(async (agent) => {
      let endpointsStatus: EndpointStatus[];
      if (wokenIds.has(agent.id)) {
        const waited = await waitForAgentOnline(agent, inventory.defaults, {
          fetchFn,
          pollIntervalMs,
          sleepFn,
          timeoutMs: waitTimeoutMs,
        });
        endpointsStatus = waited.endpoints;
      } else {
        endpointsStatus = await Promise.all(
          (agent.endpoints || []).map((ep) =>
            checkEndpointStatus(ep, inventory.defaults, fetchFn),
          ),
        );
      }

      if (!endpointsStatus.some((ep) => ep.online)) {
        offline.push({
          agentId: agent.id,
          name: agent.name || agent.id,
          reason: wokenIds.has(agent.id)
            ? `still offline after ${Math.round(waitTimeoutMs / 1000)}s wait`
            : "offline",
        });
        return;
      }

      const handledPortRoles = new Map<string, string>();
      for (let idx = 0; idx < (agent.endpoints || []).length; idx += 1) {
        const ep = agent.endpoints[idx];
        const portRoleKey = `${extractEndpointPort(ep.url)}|${(ep.role || "peer").toLowerCase()}`;
        const priorName = handledPortRoles.get(portRoleKey);
        if (priorName) {
          skipped.push({
            agentId: agent.id,
            endpointName: ep.name,
            reason: `redundant interface (already handled via ${priorName})`,
          });
          continue;
        }
        const epSt = endpointsStatus[idx];
        if (!epSt?.online) {
          skipped.push({
            agentId: agent.id,
            endpointName: ep.name,
            reason: epSt?.error ? `offline (${epSt.error})` : "offline",
          });
          continue;
        }
        handledPortRoles.set(portRoleKey, ep.name);
        const available = epSt.models ?? [];
        const preferred = resolvePreferredModels(ep, model, env);
        const chosen = selectModelForWorker(
          { models: available },
          preferred,
          model,
        );
        if (!chosen) {
          skipped.push({
            agentId: agent.id,
            endpointName: ep.name,
            reason: "no installed models found",
          });
          continue;
        }
        const loadRes = await loadModelOnEndpoint(agent.id, ep, {
          fetchFn,
          keepAlive,
          model: chosen,
          timeoutMs: loadTimeoutMs,
        });
        loaded.push(loadRes);
      }
    }),
  );

  return { egpuStarted, loaded, offline, skipped, woken };
}

const EGPU_VALUE_FLAGS: Record<string, string> = {
  "--backend": "-Backend",
  "--bind-host": "-BindHost",
  "--cuda-device": "-CudaDevice",
  "--gpu-filter": "-GpuFilter",
  "--kv-cache-type": "-KvCacheType",
  "--num-parallel": "-NumParallel",
  "--port": "-Port",
  "--vulkan-index": "-VulkanIndex",
  "-backend": "-Backend",
  "-bindhost": "-BindHost",
  "-cudadevice": "-CudaDevice",
  "-gpufilter": "-GpuFilter",
  "-kvcachetype": "-KvCacheType",
  "-numparallel": "-NumParallel",
  "-port": "-Port",
  "-vulkanindex": "-VulkanIndex",
};

const EGPU_SWITCH_FLAGS: Record<string, string> = {
  "--flash-attention": "-FlashAttention",
  "--foreground": "-Foreground",
  "--skip-pin-primary": "-SkipPinPrimary",
  "-flashattention": "-FlashAttention",
  "-foreground": "-Foreground",
  "-skippinprimary": "-SkipPinPrimary",
};

export function buildEgpuCommandArgs(rawArgs: string[]): EgpuParsedCommand {
  let action: EgpuParsedCommand["action"] = "start";
  let actionExplicit = false;
  let port: string | null = null;
  const psArgs: string[] = [];
  const statsArgs: string[] = [];

  let i = 0;
  while (i < rawArgs.length) {
    const tok = rawArgs[i];
    const lower = tok.toLowerCase();

    if (
      lower === "help" ||
      lower === "-help" ||
      lower === "--help" ||
      lower === "-h" ||
      lower === "-?"
    ) {
      return { action: "help", port, psArgs: [], statsArgs: [] };
    }

    if (lower === "-status" || lower === "--status") {
      action = "status";
      actionExplicit = true;
      i += 1;
      continue;
    }

    if (lower === "-stop" || lower === "--stop") {
      action = "stop";
      actionExplicit = true;
      i += 1;
      continue;
    }

    if (lower in EGPU_SWITCH_FLAGS) {
      psArgs.push(EGPU_SWITCH_FLAGS[lower]);
      i += 1;
      continue;
    }

    const colonTrimmed = lower.endsWith(":") ? lower.slice(0, -1) : lower;
    if (colonTrimmed in EGPU_VALUE_FLAGS) {
      if (i + 1 >= rawArgs.length) {
        throw new Error(`Missing value after "${tok}".`);
      }
      const canonical = EGPU_VALUE_FLAGS[colonTrimmed];
      const val = rawArgs[i + 1];
      if (canonical === "-Port") {
        port = val;
      }
      psArgs.push(canonical, val);
      i += 2;
      continue;
    }

    if (!tok.startsWith("-") && !actionExplicit) {
      if (
        lower === "start" ||
        lower === "restart" ||
        lower === "status" ||
        lower === "stop" ||
        lower === "stats"
      ) {
        action = lower;
        actionExplicit = true;
        i += 1;
        if (lower === "stats") {
          while (i < rawArgs.length) {
            statsArgs.push(rawArgs[i]);
            i += 1;
          }
          break;
        }
        continue;
      }
      throw new Error(
        `Unknown egpu subcommand "${tok}". Use: start, restart, status, stop, stats, or help.`,
      );
    }

    psArgs.push(tok);
    i += 1;
  }

  if (action === "status" && !psArgs.includes("-Status")) {
    psArgs.push("-Status");
  } else if (action === "stop" && !psArgs.includes("-Stop")) {
    psArgs.push("-Stop");
  }

  return { action, port, psArgs, statsArgs };
}

export function formatEgpuHelp(): string {
  return [
    "ValheimMods eGPU Ollama CLI (delegated via `ai-agents.ts`)",
    "",
    "Usage:",
    "  .\\mod.ps1 ai egpu [subcommand] [options]",
    "  .\\mod.ps1 egpu [subcommand] [options]",
    "",
    "Subcommands:",
    "  start                Start secondary Ollama pinned to the detected secondary discrete GPU (default)",
    "  restart              Stop and restart the secondary Ollama server",
    "  status               Show GPU inventory, VRAM usage, CUDA/Vulkan devices, and Ollama endpoint status",
    "  stop                 Stop the secondary Ollama server on the target port",
    "  stats [reset]        Show (or reset) dual-GPU AI routing performance stats",
    "  help                 Show this help message (also: -Help, --help, -h)",
    "",
    "Options (PowerShell -Flag or POSIX --flag):",
    "  -Port / --port <n>                     Secondary Ollama port (default: 11435)",
    "  -BindHost / --bind-host <auto|ip>      Bind IP for Ollama server(s) (default: auto)",
    "  -Backend / --backend <auto|cuda|vulkan> Compute backend (default: auto)",
    '  -GpuFilter / --gpu-filter <regex>      Select GPU by name regex (e.g. "3090 Ti", "Radeon VII")',
    "  -CudaDevice / --cuda-device <id|uuid>  Explicit NVIDIA CUDA device index or GPU UUID",
    "  -VulkanIndex / --vulkan-index <n>      Explicit Vulkan physical device index",
    "  -NumParallel / --num-parallel <n>      OLLAMA_NUM_PARALLEL value (default: 1)",
    "  -KvCacheType / --kv-cache-type <type>  OLLAMA_KV_CACHE_TYPE value (default: f16)",
    "  -FlashAttention / --flash-attention    Explicitly toggle OLLAMA_FLASH_ATTENTION",
    "  -SkipPinPrimary / --skip-pin-primary   Do not repin primary Ollama (11434) on dual-NVIDIA setups",
    "  -Foreground / --foreground             Run ollama serve attached to the current terminal",
    "  -Status / -Stop / -Help                Flag equivalents of status / stop / help subcommands",
  ].join("\n");
}

export function formatAgentsHelp(): string {
  return [
    "ValheimMods AI Agents CLI (`.\\mod.ps1 ai` / `node scripts/ai-agents.ts`)",
    "",
    "Usage:",
    "  .\\mod.ps1 ai [command] [target] [options]",
    "",
    "Agent Lifecycle Commands:",
    "  status [agent-id|all]    Probe configured AI agents, loaded VRAM models, and endpoints (default; add --gpu for local GPU inventory)",
    "  workers                  Discover all online Ollama workers (env + inventory + local scan)",
    "  wake <agent-id|all|--all>  Send Wake-on-LAN magic packet to sleeping agent(s) (alias: awake; add --wait to wait until online)",
    "  prime [agent-id|all]     Wake sleeping agents, start local eGPU if offline, and preload models into VRAM (alias: warmup)",
    "  load [agent-id|all]      Preload model(s) into VRAM on online agent endpoints",
    "  unload [agent-id|all]    Unload model(s) from VRAM on online agent endpoints (keep_alive=0)",
    "",
    "Local eGPU & Stats Commands:",
    "  egpu [subcommand]        Manage secondary eGPU Ollama server (start|restart|status|stop|stats|help)",
    "  start [egpu-options]     Shortcut for `ai egpu start`",
    "  restart [egpu-options]   Shortcut for `ai egpu restart`",
    "  stop [egpu-options]      Shortcut for `ai egpu stop`",
    "  stats [summary|reset]    Show or reset dual-GPU AI routing performance stats",
    "",
    "AI Workflow Passthrough Commands:",
    "  commit [args...]         Delegate to scripts/ai-commit-msg.ts (auto-commits unless --dry-run)",
    "  pr [args...]             Delegate to scripts/create-pr.ts",
    "  changelog [args...]      Delegate to scripts/ai-changelog.ts",
    "",
    "Common Options:",
    "  --config <path>          Path to inventory JSON (default: scripts/ai-agents.local.json)",
    "  --model <name>           Explicit Ollama model to load/unload during prime/load/unload",
    "  --keep-alive <dur>       Ollama keep_alive duration for prime/load (default: 15m)",
    "  --wait                   Wait for woken agent(s) to come online (`wake`)",
    "  --timeout <sec>          Max seconds to wait for agent wake/online (default: 60)",
    "  --no-wake                Skip Wake-on-LAN during `prime`",
    "  --no-egpu                Skip starting local eGPU during `prime`",
    "  --gpu                    Include local GPU/VRAM inventory in `status`",
    "  --fallback-mac           Use wol.fallbackMac when waking an agent",
    "  --json                   Output structured JSON",
  ].join("\n");
}

export function runEgpuCommand(
  rawArgs: string[],
  options: {
    baseDir?: string;
    runProcess?: ProcessRunner;
    platform?: NodeJS.Platform;
  } = {},
): ProcessRunResult {
  const baseDir =
    options.baseDir ?? path.dirname(fileURLToPath(import.meta.url));
  const runProcess = options.runProcess ?? defaultProcessRunner;
  const platform = options.platform ?? process.platform;
  const parsed = buildEgpuCommandArgs(rawArgs);

  if (parsed.action === "help") {
    console.log(formatEgpuHelp());
    return { status: 0 };
  }

  if (parsed.action === "stats") {
    const statsScript = path.join(baseDir, "ai-gpu-stats.ts");
    const statsCmd =
      parsed.statsArgs.length > 0 ? parsed.statsArgs : ["summary"];
    return runProcess(process.execPath, [statsScript, ...statsCmd]);
  }

  if (platform !== "win32") {
    throw new Error(
      `Local eGPU Ollama management (start-ollama-egpu.ps1) is only supported on Windows (current platform: ${platform}).`,
    );
  }

  const egpuScript = path.join(baseDir, "start-ollama-egpu.ps1");
  const psExe = "powershell";
  const basePsFlags = [
    "-NoProfile",
    "-ExecutionPolicy",
    "Bypass",
    "-File",
    egpuScript,
  ];

  if (parsed.action === "restart") {
    const stopArgs = [...basePsFlags, "-Stop"];
    if (parsed.port) {
      stopArgs.push("-Port", parsed.port);
    }
    const stopRes = runProcess(psExe, stopArgs);
    if (stopRes.status !== 0) return stopRes;
    const startArgs = [...basePsFlags, ...parsed.psArgs];
    return runProcess(psExe, startArgs);
  }

  return runProcess(psExe, [...basePsFlags, ...parsed.psArgs]);
}

export function runDelegatedAiScript(
  kind: "commit" | "pr" | "changelog",
  rawArgs: string[],
  options: {
    baseDir?: string;
    runProcess?: ProcessRunner;
  } = {},
): ProcessRunResult {
  const baseDir =
    options.baseDir ?? path.dirname(fileURLToPath(import.meta.url));
  const runProcess = options.runProcess ?? defaultProcessRunner;

  if (kind === "commit") {
    const scriptPath = path.join(baseDir, "ai-commit-msg.ts");
    let isDryRun = false;
    const forwardArgs: string[] = [];
    for (const arg of rawArgs) {
      const lower = arg.toLowerCase();
      if (lower === "--dry-run" || lower === "-dryrun") {
        isDryRun = true;
        continue;
      }
      forwardArgs.push(arg);
    }
    if (!isDryRun && !forwardArgs.includes("--commit")) {
      forwardArgs.push("--commit");
    }
    return runProcess(process.execPath, [scriptPath, ...forwardArgs]);
  }

  if (kind === "pr") {
    const scriptPath = path.join(baseDir, "create-pr.ts");
    return runProcess(process.execPath, [scriptPath, ...rawArgs]);
  }

  const scriptPath = path.join(baseDir, "ai-changelog.ts");
  return runProcess(process.execPath, [scriptPath, ...rawArgs]);
}

export function formatStatusTable(statuses: AgentStatus[]): string {
  const lines: string[] = [];
  for (const agent of statuses) {
    if (!agent.enabled) {
      lines.push(`[DISABLED] ${agent.id} (${agent.name})`);
      continue;
    }
    const badge = agent.online ? "[ONLINE] " : "[OFFLINE]";
    lines.push(`${badge} ${agent.id} - ${agent.name} (${agent.host})`);
    for (const ep of agent.endpoints) {
      if (ep.online) {
        const models =
          ep.modelCount !== null ? `, ${ep.modelCount} models` : "";
        let loadedSuffix = "";
        if (ep.loadedModels && ep.loadedModels.length > 0) {
          const loadedDesc = ep.loadedModels
            .map((m) => {
              const vramGb =
                m.vramBytes > 0
                  ? ` ${(m.vramBytes / 1024 ** 3).toFixed(1)}GB`
                  : "";
              return `${m.name}${vramGb}`;
            })
            .join(", ");
          loadedSuffix = `, loaded: ${loadedDesc}`;
        }
        lines.push(
          `   + ${ep.name} [${ep.role}] ${ep.url} (${ep.latencyMs}ms${models}${loadedSuffix})`,
        );
      } else {
        const err = ep.error ? ` - ${ep.error}` : "";
        lines.push(`   - ${ep.name} [${ep.role}] ${ep.url} (down${err})`);
      }
    }
  }
  return lines.join("\n");
}

export interface ParsedAgentsCliArgs {
  command: string;
  target: string;
  configPath: string;
  json: boolean;
  fallbackMac: boolean;
  wait: boolean;
  timeoutSec: number;
  model: string;
  keepAlive: string;
  wake: boolean;
  startEgpu: boolean;
  includeGpu: boolean;
  passthroughArgs: string[];
}

export function parseCliArgs(argv: string[]): ParsedAgentsCliArgs {
  const rawFirst = argv[0]?.toLowerCase() ?? "";
  if (
    rawFirst === "egpu" ||
    rawFirst === "start" ||
    rawFirst === "stop" ||
    rawFirst === "restart" ||
    rawFirst === "stats" ||
    rawFirst === "commit" ||
    rawFirst === "c" ||
    rawFirst === "pr" ||
    rawFirst === "changelog"
  ) {
    return {
      command: rawFirst === "c" ? "commit" : rawFirst,
      configPath: getDefaultInventoryPath(),
      fallbackMac: false,
      includeGpu: false,
      json: false,
      keepAlive: DEFAULT_PRIME_KEEP_ALIVE,
      model: "",
      passthroughArgs: argv.slice(1),
      startEgpu: true,
      target: "",
      timeoutSec: 60,
      wait: false,
      wake: true,
    };
  }

  let command = "status";
  let target = "";
  let configPath = getDefaultInventoryPath();
  let json = false;
  let fallbackMac = false;
  let wait = false;
  let timeoutSec = 60;
  let model = "";
  let keepAlive = DEFAULT_PRIME_KEEP_ALIVE;
  let wake = true;
  let startEgpu = true;
  let includeGpu = false;
  let all = false;
  const positional: string[] = [];

  for (let i = 0; i < argv.length; i += 1) {
    const arg = argv[i];
    const lower = arg.toLowerCase();
    if (lower === "--json" || lower === "-json") {
      json = true;
    } else if (lower === "--all" || lower === "-all") {
      all = true;
    } else if (lower === "--fallback-mac" || lower === "-fallbackmac") {
      fallbackMac = true;
    } else if (lower === "--wait" || lower === "-wait") {
      wait = true;
    } else if (lower === "--no-wake" || lower === "-nowake") {
      wake = false;
    } else if (lower === "--no-egpu" || lower === "-noegpu") {
      startEgpu = false;
    } else if (lower === "--gpu" || lower === "-gpu") {
      includeGpu = true;
    } else if (
      (lower === "--config" || lower === "-config") &&
      i + 1 < argv.length
    ) {
      configPath = path.resolve(argv[i + 1]);
      i += 1;
    } else if (
      (lower === "--model" || lower === "-model") &&
      i + 1 < argv.length
    ) {
      model = argv[i + 1];
      i += 1;
    } else if (
      (lower === "--keep-alive" || lower === "-keepalive") &&
      i + 1 < argv.length
    ) {
      keepAlive = argv[i + 1];
      i += 1;
    } else if (
      (lower === "--timeout" || lower === "-timeout") &&
      i + 1 < argv.length
    ) {
      const parsed = Number.parseFloat(argv[i + 1]);
      if (Number.isFinite(parsed) && parsed > 0) {
        timeoutSec = parsed;
      }
      i += 1;
    } else if (
      lower === "-h" ||
      lower === "--help" ||
      lower === "-help" ||
      lower === "-?"
    ) {
      command = "help";
    } else {
      positional.push(arg);
    }
  }

  if (positional.length > 0 && command !== "help") {
    command = positional[0].toLowerCase();
    target = positional[1] || (all ? "all" : "");
  } else if (all && command !== "help") {
    target = "all";
  }

  return {
    command,
    configPath,
    fallbackMac,
    includeGpu,
    json,
    keepAlive,
    model,
    passthroughArgs: [],
    startEgpu,
    target,
    timeoutSec,
    wait,
    wake,
  };
}

async function main(): Promise<void> {
  const args = parseCliArgs(process.argv.slice(2));
  if (args.command === "help") {
    console.log(formatAgentsHelp());
    return;
  }

  if (args.command === "egpu") {
    const res = runEgpuCommand(args.passthroughArgs);
    if (res.status !== 0) process.exitCode = res.status;
    return;
  }

  if (
    args.command === "start" ||
    args.command === "stop" ||
    args.command === "restart" ||
    args.command === "stats"
  ) {
    const res = runEgpuCommand([args.command, ...args.passthroughArgs]);
    if (res.status !== 0) process.exitCode = res.status;
    return;
  }

  if (
    args.command === "commit" ||
    args.command === "pr" ||
    args.command === "changelog"
  ) {
    const res = runDelegatedAiScript(args.command, args.passthroughArgs);
    if (res.status !== 0) process.exitCode = res.status;
    return;
  }

  if (args.command === "workers") {
    const workers = await discoverOllamaWorkers({
      configPath: args.configPath,
    });
    if (args.json) {
      console.log(JSON.stringify(workers, null, 2));
    } else if (workers.length === 0) {
      console.log("No online Ollama workers discovered.");
    } else {
      for (const w of workers) {
        const locality = w.isLocal ? "local" : "remote";
        console.log(
          `[ONLINE] ${w.id} (${locality}, ${w.source}) ${w.url} - ${w.latencyMs}ms, ${w.models.length} models`,
        );
      }
    }
    return;
  }

  const inventory = loadAgentsConfig(args.configPath);

  if (args.command === "status") {
    const statuses = await checkAllAgentsStatus(inventory, {
      filterId: args.target && args.target !== "all" ? args.target : undefined,
    });
    if (args.json) {
      console.log(JSON.stringify(statuses, null, 2));
    } else {
      console.log(formatStatusTable(statuses));
      if (args.includeGpu && process.platform === "win32") {
        console.log("");
        const gpuRes = runEgpuCommand(["status"]);
        if (gpuRes.status !== 0) process.exitCode = gpuRes.status;
      }
    }
    return;
  }

  if (args.command === "wake" || args.command === "awake") {
    if (!args.target) {
      throw new Error(
        'Specify an agent id or "all" (e.g. `.\\mod.ps1 ai wake mac-studio`).',
      );
    }
    const targets =
      args.target === "all"
        ? inventory.agents.filter(
            (a) => a.enabled !== false && a.wol?.enabled !== false,
          )
        : inventory.agents.filter((a) => a.id === args.target);
    if (targets.length === 0) {
      throw new Error(`No matching agent found for "${args.target}".`);
    }

    const results: WakeResult[] = [];
    for (const agent of targets) {
      results.push(
        await sendWakeOnLan(agent, inventory.defaults, {
          useFallbackMac: args.fallbackMac,
        }),
      );
    }

    let waited: Array<{ id: string; online: boolean; elapsedMs: number }> = [];
    if (args.wait) {
      waited = await Promise.all(
        targets.map(async (agent) => {
          const w = await waitForAgentOnline(agent, inventory.defaults, {
            timeoutMs: Math.round(args.timeoutSec * 1000),
          });
          return { elapsedMs: w.elapsedMs, id: agent.id, online: w.online };
        }),
      );
    }

    if (args.json) {
      console.log(
        JSON.stringify(
          args.wait ? { waited, woken: results } : results,
          null,
          2,
        ),
      );
    } else {
      for (const r of results) {
        const list = r.attempts && r.attempts.length > 0 ? r.attempts : [r];
        for (const a of list) {
          const targetTag = a.target ? ` [${a.target}]` : "";
          const bindTag = a.localAddress ? ` from ${a.localAddress}` : "";
          console.log(
            `Sent WoL packet (${a.bytesSent} bytes) to ${a.id}${targetTag} (${a.mac}) via ${a.broadcast}:${a.port}${bindTag}`,
          );
        }
        if (r.errors && r.errors.length > 0) {
          for (const err of r.errors) {
            console.warn(
              `[warn] WoL target ${err.target} (${err.mac}) failed for ${r.id}: ${err.error}`,
            );
          }
        }
      }
      for (const w of waited) {
        const state = w.online ? "ONLINE" : "TIMEOUT";
        console.log(`[${state}] ${w.id} (${(w.elapsedMs / 1000).toFixed(1)}s)`);
      }
    }
    return;
  }

  if (args.command === "prime" || args.command === "warmup") {
    const summary = await primeAgents(inventory, {
      fallbackMac: args.fallbackMac,
      filterId: args.target || "all",
      keepAlive: args.keepAlive,
      model: args.model,
      startEgpu: args.startEgpu,
      waitTimeoutMs: Math.round(args.timeoutSec * 1000),
      wake: args.wake,
    });
    if (args.json) {
      console.log(JSON.stringify(summary, null, 2));
    } else {
      if (summary.egpuStarted) {
        console.log("[PRIME] Started local eGPU Ollama server.");
      }
      for (const w of summary.woken) {
        console.log(
          `[WAKE] Sent WoL packet to ${w.id} (${w.mac}) via ${w.broadcast}:${w.port}`,
        );
      }
      for (const l of summary.loaded) {
        if (l.ok) {
          console.log(
            `[LOADED] ${l.agentId}/${l.endpointName} -> ${l.model} (keep_alive=${l.keepAlive}, ${(l.elapsedMs / 1000).toFixed(1)}s)`,
          );
        } else {
          console.log(
            `[LOAD-FAILED] ${l.agentId}/${l.endpointName} -> ${l.model}: ${l.error}`,
          );
        }
      }
      for (const s of summary.skipped) {
        console.log(`[SKIP] ${s.agentId}/${s.endpointName}: ${s.reason}`);
      }
      for (const o of summary.offline) {
        console.log(`[OFFLINE] ${o.agentId} (${o.name}): ${o.reason}`);
      }
    }
    if (summary.loaded.some((l) => !l.ok)) {
      process.exitCode = 1;
    }
    return;
  }

  if (args.command === "load") {
    const res = await loadAgentsModels(inventory, {
      filterId: args.target || "all",
      keepAlive: args.keepAlive,
      model: args.model,
    });
    if (args.json) {
      console.log(JSON.stringify(res, null, 2));
    } else {
      for (const l of res.loaded) {
        if (l.ok) {
          console.log(
            `[LOADED] ${l.agentId}/${l.endpointName} -> ${l.model} (keep_alive=${l.keepAlive}, ${(l.elapsedMs / 1000).toFixed(1)}s)`,
          );
        } else {
          console.log(
            `[LOAD-FAILED] ${l.agentId}/${l.endpointName} -> ${l.model}: ${l.error}`,
          );
        }
      }
      for (const s of res.skipped) {
        console.log(`[SKIP] ${s.agentId}/${s.endpointName}: ${s.reason}`);
      }
    }
    if (res.loaded.some((l) => !l.ok)) {
      process.exitCode = 1;
    }
    return;
  }

  if (args.command === "unload") {
    const res = await unloadAgentsModels(inventory, {
      filterId: args.target || "all",
      model: args.model,
    });
    if (args.json) {
      console.log(JSON.stringify(res, null, 2));
    } else {
      for (const u of res.unloaded) {
        if (u.ok) {
          console.log(
            `[UNLOADED] ${u.agentId}/${u.endpointName} -> ${u.model} (${(u.elapsedMs / 1000).toFixed(1)}s)`,
          );
        } else {
          console.log(
            `[UNLOAD-FAILED] ${u.agentId}/${u.endpointName} -> ${u.model}: ${u.error}`,
          );
        }
      }
      for (const s of res.skipped) {
        console.log(`[SKIP] ${s.agentId}/${s.endpointName}: ${s.reason}`);
      }
    }
    if (res.unloaded.some((u) => !u.ok)) {
      process.exitCode = 1;
    }
    return;
  }

  throw new Error(
    `Unknown command "${args.command}". Run with --help for usage.`,
  );
}

const isMain =
  process.argv[1] &&
  path.resolve(process.argv[1]) === fileURLToPath(import.meta.url);
if (isMain) {
  main().catch((err) => {
    console.error(
      `[ai-agents] ${err instanceof Error ? err.message : String(err)}`,
    );
    process.exitCode = 1;
  });
}
