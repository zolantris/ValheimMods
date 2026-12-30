/**
 * Ollama API client, GPU VRAM detection, auto-tiered model selection, and batch translate/verify.
 */

import { execFileSync } from "node:child_process";
import { isThinkingCapableModel } from "../ai-ollama-tier.ts";
import { extractTokens, type TranslationDict, tokensEqual } from "./audit.ts";
import type { KeyUsageContext } from "./context.ts";
import { formatGlossary } from "./glossary.ts";
import {
  ANSI_CYAN,
  ANSI_DIM,
  ANSI_GREEN,
  ANSI_YELLOW,
  BatchSpinner,
  colorize,
  useColor,
} from "./ui.ts";
import type { VerifyEntry, VerifyIssue } from "./verify-report.ts";

/** Ollama's default context can be as low as 4096 tokens, which large verify batches with code_context exceed. */
export const OLLAMA_NUM_CTX = 8192;

export const DEFAULT_MODEL_TIERS: readonly string[] = [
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
  "llama3.1:8b",
  "mistral:7b",
  "qwen2.5:3b",
  "llama3.2:3b",
];

/**
 * Preferred model tiers for `--fix` (direct translation generation).
 * Prioritizes Google's dedicated TranslateGemma family (auto-tiered by VRAM)
 * before falling back to general multilingual reasoning models.
 */
export const DEFAULT_FIX_MODEL_TIERS: readonly string[] = [
  "translategemma:27b",
  "translategemma:12b",
  "translategemma:4b",
  ...DEFAULT_MODEL_TIERS,
];

export const DEFAULT_SYSTEM_PROMPT =
  "You are a professional game localization translator. " +
  "Translate the provided JSON object values from {source_lang} into {target_lang}. " +
  "Rules:\n" +
  "1. Return ONLY a valid JSON object with the exact same keys as the input.\n" +
  "2. Do NOT add, remove, or rename any keys.\n" +
  "3. Preserve all formatting placeholders and tags verbatim " +
  "(e.g. {0}, <color=...>, </color>, \\n, \\t, %s).\n" +
  "4. Keep game/nautical terms natural and consistent " +
  "(e.g. Raft, Karve, Longship, Mast, Sail, Anchor, Rudder, Boarding Ramp, Cultivatable).\n" +
  "5. Keep UI labels concise so they fit in-game buttons and tooltips.";

export const DEFAULT_FIX_PROMPT =
  "You are a professional game localization translator fixing translations flagged by a QA reviewer. " +
  "For each key you receive the {source_lang} `source`, the current {target_lang} `translation`, " +
  "the reviewer's `reason`, an optional reviewer `suggestion` (a hint that may be imperfect), " +
  "and optional `code_context` showing how the string is used in C# UI code.\n" +
  "Rules:\n" +
  "1. Return ONLY a valid JSON object mapping each input key to its corrected {target_lang} string.\n" +
  "2. Do NOT add, remove, or rename keys.\n" +
  "3. Preserve all formatting placeholders and tags verbatim " +
  "(e.g. {0}, <color=...>, </color>, \\n, \\t, %s).\n" +
  "4. Resolve the reviewer's `reason`; keep UI labels concise and keep unrelated wording unchanged.\n" +
  "5. Match the length and type of `source`: short item/piece names and UI titles must remain short names—" +
  "NEVER expand a short name into a full sentence or copy a neighboring `_desc` description.";

export const DEFAULT_VERIFY_PROMPT =
  "You are a strict game localization QA reviewer. " +
  "Compare each {target_lang} translation against its {source_lang} source string, " +
  "and use `code_context` (when provided) to verify how the string is interpolated or concatenated in C# UI code " +
  "(e.g. partial phrases inserted mid-sentence must have natural grammar, case, and spacing). " +
  "Flag ONLY entries that have real problems: wrong meaning, awkward mid-sentence concatenation, " +
  "untranslated text that should be translated, garbled/nonsensical phrasing, or broken formatting placeholders/tags " +
  "({0}, <color=...>, </color>, \\n, %s). " +
  "Do NOT flag acceptable stylistic variations, word-choice preferences, or proper nouns/game terms. " +
  "Never flag a string only because it could be phrased slightly more naturally.\n" +
  "Return ONLY a JSON object mapping ONLY the problematic keys to " +
  '{"reason": "<short reason>", "suggestion": "<corrected translation>"}. ' +
  "If every entry in the batch is accurate and natural, return an empty JSON object {}.\n" +
  "Only flag an entry when your `suggestion` is a genuinely different and better translation than the current one; " +
  "never flag a term that is already correctly translated in the sentence. " +
  "Keep each `suggestion` proportionate in length and type to `source`—short item/piece names must remain short titles, " +
  "never full sentences or descriptions from neighboring `_desc` keys.";

export class UserInterruptError extends Error {
  constructor(message = "Interrupted by user") {
    super(message);
    this.name = "UserInterruptError";
  }
}

export class OllamaTimeoutError extends Error {
  constructor(message = "Ollama request timed out") {
    super(message);
    this.name = "OllamaTimeoutError";
  }
}

export class OllamaHttpError extends Error {
  readonly status: number;
  readonly statusText: string;
  readonly url: string;
  readonly bodyText: string;

  constructor(status: number, statusText: string, url: string, bodyText = "") {
    super(`HTTP ${status} ${statusText} (${url})`);
    this.name = "OllamaHttpError";
    this.status = status;
    this.statusText = statusText;
    this.url = url;
    this.bodyText = bodyText;
  }
}

const modelsWithoutThinkSupport = new Set<string>();

export function resetTranslationThinkSupportCache(): void {
  modelsWithoutThinkSupport.clear();
}

function shouldDisableThinkForModel(modelName: string): boolean {
  return (
    isThinkingCapableModel(modelName) &&
    !modelsWithoutThinkSupport.has(modelName)
  );
}

export interface OllamaModelInfo {
  name: string;
  size: number;
}

export interface OllamaStats {
  evalCount?: number;
  tokPerSec?: number;
}

export interface OllamaStreamProgress {
  elapsedSec: number;
  tokPerSec: number;
  tokens: number;
}

export type OllamaExecFn = (
  file: string,
  args: readonly string[],
  options: { encoding: "utf8"; timeout: number; windowsHide?: boolean },
) => string;

export interface OllamaClientDeps {
  fetch: typeof globalThis.fetch;
  execFileSync: OllamaExecFn;
  platform: NodeJS.Platform;
  env: NodeJS.ProcessEnv;
}

const defaultDeps: OllamaClientDeps = {
  env: process.env,
  execFileSync: (file, args, options) => execFileSync(file, args, options),
  fetch: (...args) => globalThis.fetch(...args),
  platform: process.platform,
};

function resolveDeps(overrides?: Partial<OllamaClientDeps>): OllamaClientDeps {
  return overrides ? { ...defaultDeps, ...overrides } : defaultDeps;
}

function formatPrompt(
  template: string,
  sourceLang: string,
  targetLang: string,
): string {
  return template
    .replaceAll("{source_lang}", sourceLang)
    .replaceAll("{target_lang}", targetLang);
}

/**
 * Reject candidates that blow up a short label/name into a sentence or description.
 */
export function isLengthProportionate(
  source: string,
  candidate: string,
): boolean {
  const src = source.trim();
  const cand = candidate.trim();
  if (!cand) {
    return false;
  }
  if (!src) {
    return true;
  }
  if (src.length <= 40 && !src.includes("\n")) {
    const srcHasSentenceBreak =
      src.includes(". ") ||
      src.includes("! ") ||
      src.includes("? ") ||
      (src.includes("。") && !src.endsWith("。"));
    const candHasSentenceBreak =
      cand.includes(". ") ||
      cand.includes("! ") ||
      cand.includes("? ") ||
      (cand.includes("。") && !cand.endsWith("。"));
    if (!srcHasSentenceBreak && candHasSentenceBreak) {
      return false;
    }
    if (cand.length > Math.max(src.length * 3, src.length + 24)) {
      return false;
    }
  } else if (cand.length > Math.max(src.length * 3, src.length + 80)) {
    return false;
  }
  return true;
}

/**
 * Deterministically flag non-_desc title keys whose translation is too long for a piece/UI label.
 */
export function findOverlongTitleIssues(
  sourceData: TranslationDict,
  targetData: TranslationDict,
): Record<string, VerifyIssue> {
  const issues: Record<string, VerifyIssue> = {};
  for (const [k, src] of Object.entries(sourceData)) {
    if (k.endsWith("_desc") || !Object.hasOwn(sourceData, `${k}_desc`)) {
      continue;
    }
    const tgt = targetData[k] ?? "";
    if (tgt.trim().length > 0 && !isLengthProportionate(src, tgt)) {
      issues[k] = {
        reason:
          `Title key has sibling '${k}_desc', but translation (${tgt.trim().length} chars) ` +
          `is too long or sentence-like for an in-game piece/UI name (source is ${src.trim().length} chars).`,
        suggestion: "",
      };
    }
  }
  return issues;
}

/**
 * Code-tuned models are poor at natural-language translation QA.
 */
export function isCoderModel(model: string): boolean {
  return model.toLowerCase().includes("coder");
}

export function chunkRecord<T>(
  items: Record<string, T>,
  batchSize: number,
): Array<Record<string, T>> {
  const keys = Object.keys(items);
  const size = Math.max(1, batchSize);
  const chunks: Array<Record<string, T>> = [];
  for (let i = 0; i < keys.length; i += size) {
    const chunk: Record<string, T> = {};
    for (const k of keys.slice(i, i + size)) {
      chunk[k] = items[k];
    }
    chunks.push(chunk);
  }
  return chunks;
}

export async function requestJsonInterruptible(
  url: string,
  init: RequestInit,
  timeoutSec: number,
  options?: {
    signal?: AbortSignal;
    deps?: Partial<OllamaClientDeps>;
  },
): Promise<Record<string, unknown>> {
  const deps = resolveDeps(options?.deps);
  const externalSignal = options?.signal;
  if (externalSignal?.aborted) {
    throw new UserInterruptError();
  }

  const controller = new AbortController();
  let timedOut = false;
  let userAborted = false;

  const onExternalAbort = (): void => {
    userAborted = true;
    controller.abort();
  };
  externalSignal?.addEventListener("abort", onExternalAbort, { once: true });

  const timer = setTimeout(
    () => {
      timedOut = true;
      controller.abort();
    },
    Math.max(1, Math.round(timeoutSec * 1000)),
  );
  if (typeof timer.unref === "function") {
    timer.unref();
  }

  try {
    const resp = await deps.fetch(url, {
      ...init,
      signal: controller.signal,
    });
    if (!resp.ok) {
      const errBody = await resp.text().catch(() => "");
      throw new OllamaHttpError(resp.status, resp.statusText, url, errBody);
    }
    const payload: unknown = await resp.json();
    if (
      payload === null ||
      typeof payload !== "object" ||
      Array.isArray(payload)
    ) {
      throw new Error("Ollama response was not a JSON object");
    }
    return payload as Record<string, unknown>;
  } catch (err) {
    if (userAborted) {
      throw new UserInterruptError();
    }
    if (timedOut) {
      throw new OllamaTimeoutError(
        `Request to ${url} timed out after ${timeoutSec}s`,
      );
    }
    throw err;
  } finally {
    clearTimeout(timer);
    externalSignal?.removeEventListener("abort", onExternalAbort);
  }
}

/**
 * Issue an Ollama `/api/chat` POST request, streaming NDJSON progress when `onProgress` is supplied.
 */
export async function requestChatInterruptible(
  url: string,
  body: Record<string, unknown>,
  timeoutSec: number,
  options?: {
    deps?: Partial<OllamaClientDeps>;
    onProgress?: (progress: OllamaStreamProgress) => void;
    signal?: AbortSignal;
  },
): Promise<Record<string, unknown>> {
  const onProgress = options?.onProgress;
  const modelKey = typeof body.model === "string" ? body.model : "";
  if (!onProgress) {
    try {
      return await requestJsonInterruptible(
        url,
        {
          body: JSON.stringify(body),
          headers: { "Content-Type": "application/json" },
          method: "POST",
        },
        timeoutSec,
        { deps: options?.deps, signal: options?.signal },
      );
    } catch (err) {
      if (
        body.think === false &&
        err instanceof OllamaHttpError &&
        err.status === 400 &&
        /think/i.test(err.bodyText)
      ) {
        if (modelKey) modelsWithoutThinkSupport.add(modelKey);
        const { think: _omit, ...withoutThink } = body;
        return requestJsonInterruptible(
          url,
          {
            body: JSON.stringify(withoutThink),
            headers: { "Content-Type": "application/json" },
            method: "POST",
          },
          timeoutSec,
          { deps: options?.deps, signal: options?.signal },
        );
      }
      throw err;
    }
  }

  const deps = resolveDeps(options?.deps);
  const externalSignal = options?.signal;
  if (externalSignal?.aborted) {
    throw new UserInterruptError();
  }

  const controller = new AbortController();
  let timedOut = false;
  let userAborted = false;

  const onExternalAbort = (): void => {
    userAborted = true;
    controller.abort();
  };
  externalSignal?.addEventListener("abort", onExternalAbort, { once: true });

  const timer = setTimeout(
    () => {
      timedOut = true;
      controller.abort();
    },
    Math.max(1, Math.round(timeoutSec * 1000)),
  );
  if (typeof timer.unref === "function") {
    timer.unref();
  }

  try {
    let activeBody = body;
    let resp = await deps.fetch(url, {
      body: JSON.stringify({ ...activeBody, stream: true }),
      headers: { "Content-Type": "application/json" },
      method: "POST",
      signal: controller.signal,
    });
    if (!resp.ok && activeBody.think === false && resp.status === 400) {
      const errBody = await resp.text().catch(() => "");
      if (/think/i.test(errBody)) {
        if (modelKey) modelsWithoutThinkSupport.add(modelKey);
        const { think: _omit, ...withoutThink } = activeBody;
        activeBody = withoutThink;
        resp = await deps.fetch(url, {
          body: JSON.stringify({ ...activeBody, stream: true }),
          headers: { "Content-Type": "application/json" },
          method: "POST",
          signal: controller.signal,
        });
      } else {
        throw new OllamaHttpError(resp.status, resp.statusText, url, errBody);
      }
    }
    if (!resp.ok) {
      const errBody = await resp.text().catch(() => "");
      throw new OllamaHttpError(resp.status, resp.statusText, url, errBody);
    }
    if (!resp.body) {
      const payload: unknown = await resp.json();
      if (
        payload === null ||
        typeof payload !== "object" ||
        Array.isArray(payload)
      ) {
        throw new Error("Ollama response was not a JSON object");
      }
      return payload as Record<string, unknown>;
    }

    const reader = resp.body.getReader();
    const decoder = new TextDecoder();
    let buffer = "";
    let fullContent = "";
    let tokenChunks = 0;
    let firstTokenMs = 0;
    let lastEmitMs = 0;
    let lastChunk: Record<string, unknown> = {};

    const consumeLine = (rawLine: string, forceEmit: boolean): void => {
      const trimmed = rawLine.trim();
      if (!trimmed) return;
      let parsed: unknown;
      try {
        parsed = JSON.parse(trimmed);
      } catch {
        return;
      }
      if (
        parsed === null ||
        typeof parsed !== "object" ||
        Array.isArray(parsed)
      ) {
        return;
      }
      const chunk = parsed as Record<string, unknown>;
      if (typeof chunk.error === "string" && chunk.error.trim().length > 0) {
        throw new Error(`Ollama stream error: ${chunk.error.trim()}`);
      }
      lastChunk = chunk;
      const msgObj = chunk.message as { content?: string } | undefined;
      if (typeof msgObj?.content === "string" && msgObj.content.length > 0) {
        fullContent += msgObj.content;
        tokenChunks += 1;
        const now = performance.now();
        if (!firstTokenMs) {
          firstTokenMs = now;
        }
        if (forceEmit || now - lastEmitMs >= 200) {
          lastEmitMs = now;
          const elapsedSec = Math.max(0.05, (now - firstTokenMs) / 1000);
          onProgress({
            elapsedSec,
            tokens: tokenChunks,
            tokPerSec: tokenChunks / elapsedSec,
          });
        }
      }
    };

    while (true) {
      const { done, value } = await reader.read();
      if (done) break;
      buffer += decoder.decode(value, { stream: true });
      const lines = buffer.split("\n");
      buffer = lines.pop() ?? "";
      for (const line of lines) {
        consumeLine(line, false);
      }
    }
    const tail = buffer.trim();
    if (tail) {
      consumeLine(tail, true);
    }

    return {
      ...lastChunk,
      message: { content: fullContent, role: "assistant" },
    };
  } catch (err) {
    if (userAborted) {
      throw new UserInterruptError();
    }
    if (timedOut) {
      throw new OllamaTimeoutError(
        `Request to ${url} timed out after ${timeoutSec}s`,
      );
    }
    throw err;
  } finally {
    clearTimeout(timer);
    externalSignal?.removeEventListener("abort", onExternalAbort);
  }
}

/**
 * Return a reachable secondary Ollama URL (e.g. eGPU on 127.0.0.1:11435), or null.
 */
export async function discoverSecondaryOllamaUrl(
  primaryUrl: string,
  explicitSecondary?: string | null,
  timeoutSec = 0.8,
  deps?: Partial<OllamaClientDeps>,
): Promise<string | null> {
  const resolved = resolveDeps(deps);
  const raw = (
    explicitSecondary !== undefined && explicitSecondary !== null
      ? explicitSecondary
      : (resolved.env.AI_SECONDARY_OLLAMA_HOST ?? "")
  ).trim();

  if (["none", "off", "false", "0", "disabled"].includes(raw.toLowerCase())) {
    return null;
  }

  let candidate: string;
  if (raw) {
    candidate =
      raw.startsWith("http://") || raw.startsWith("https://")
        ? raw
        : `http://${raw}`;
    candidate = candidate.replace(/\/+$/, "");
  } else {
    const normPrimary = primaryUrl.trim().replace(/\/+$/, "").toLowerCase();
    if (
      normPrimary !== "http://127.0.0.1:11434" &&
      normPrimary !== "http://localhost:11434"
    ) {
      return null;
    }
    candidate = "http://127.0.0.1:11435";
  }

  try {
    await requestJsonInterruptible(
      `${candidate}/api/tags`,
      { method: "GET" },
      timeoutSec,
      { deps: resolved },
    );
    return candidate;
  } catch (err) {
    if (err instanceof UserInterruptError) {
      throw err;
    }
    return null;
  }
}

/**
 * Return list of { name, size } from Ollama /api/tags.
 */
export async function listOllamaModels(
  ollamaUrl: string,
  timeoutSec = 10.0,
  options?: {
    signal?: AbortSignal;
    deps?: Partial<OllamaClientDeps>;
  },
): Promise<OllamaModelInfo[]> {
  const url = `${ollamaUrl.replace(/\/+$/, "")}/api/tags`;
  const payload = await requestJsonInterruptible(
    url,
    { method: "GET" },
    timeoutSec,
    options,
  );
  const models = Array.isArray(payload.models) ? payload.models : [];
  const result: OllamaModelInfo[] = [];
  for (const m of models) {
    if (
      m !== null &&
      typeof m === "object" &&
      "name" in m &&
      typeof (m as Record<string, unknown>).name === "string"
    ) {
      const rec = m as Record<string, unknown>;
      const size = Number(rec.size ?? 0) || 0;
      result.push({ name: String(rec.name), size });
    }
  }
  return result;
}

/**
 * Parse `reg query` output for 64-bit dedicated VRAM sizes (REG_QWORD, REG_DWORD, or little-endian REG_BINARY).
 */
export function parseWindowsRegistryVramOutput(
  rawOutput: string,
): number | null {
  let maxBytes = 0;
  for (const line of rawOutput.split(/\r?\n/)) {
    const match = line.match(
      /HardwareInformation\.(?:qwMemorySize|MemorySize)\s+(REG_QWORD|REG_DWORD|REG_BINARY)\s+(\S+)/i,
    );
    if (!match) {
      continue;
    }
    const regType = match[1].toUpperCase();
    const rawVal = match[2].trim();
    let valBytes = 0;

    if (regType === "REG_QWORD" || regType === "REG_DWORD") {
      try {
        const parsed = Number(BigInt(rawVal));
        if (Number.isFinite(parsed) && parsed > 0) {
          valBytes = parsed;
        }
      } catch {
        continue;
      }
    } else if (regType === "REG_BINARY" && rawVal.length >= 8) {
      const hex = rawVal.slice(0, rawVal.length >= 16 ? 16 : 8);
      if (/^[0-9a-fA-F]+$/.test(hex) && hex.length % 2 === 0) {
        let total = 0n;
        for (let i = 0; i < hex.length; i += 2) {
          const byteVal = BigInt(Number.parseInt(hex.slice(i, i + 2), 16));
          total += byteVal << BigInt((i / 2) * 8);
        }
        const parsed = Number(total);
        if (Number.isFinite(parsed) && parsed > 0) {
          valBytes = parsed;
        }
      }
    }

    if (valBytes > maxBytes) {
      maxBytes = valBytes;
    }
  }
  return maxBytes > 0 ? maxBytes : null;
}

/**
 * Read 64-bit dedicated VRAM sizes from Windows display adapter registry keys.
 * Avoids Win32_VideoController.AdapterRAM's 32-bit (~4 GB) cap.
 */
export function detectWindowsRegistryVramBytes(
  deps?: Partial<OllamaClientDeps>,
): number | null {
  const resolved = resolveDeps(deps);
  if (resolved.platform !== "win32") {
    return null;
  }

  const classPath =
    "HKLM\\SYSTEM\\ControlSet001\\Control\\Class\\{4d36e968-e325-11ce-bfc1-08002be10318}";
  let maxBytes = 0;

  for (const valueName of [
    "HardwareInformation.qwMemorySize",
    "HardwareInformation.MemorySize",
  ]) {
    try {
      const out = resolved.execFileSync(
        "reg",
        ["query", classPath, "/s", "/v", valueName],
        { encoding: "utf8", timeout: 5000, windowsHide: true },
      );
      const parsed = parseWindowsRegistryVramOutput(out);
      if (parsed && parsed > maxBytes) {
        maxBytes = parsed;
      }
    } catch {
      // Registry value may not exist on all adapters.
    }
  }

  return maxBytes > 0 ? maxBytes : null;
}

/**
 * Best-effort cross-platform detection of dedicated GPU VRAM (in bytes).
 */
export function detectGpuVramBytes(
  deps?: Partial<OllamaClientDeps>,
): number | null {
  const resolved = resolveDeps(deps);

  // Prefer live nvidia-smi output over Windows registry keys, because the display
  // adapter class registry retains historical/unplugged GPUs (e.g. a disconnected eGPU).
  try {
    const out = resolved.execFileSync(
      "nvidia-smi",
      ["--query-gpu=memory.total", "--format=csv,noheader,nounits"],
      { encoding: "utf8", timeout: 5000, windowsHide: true },
    );
    const mibValues = out
      .trim()
      .split(/\r?\n/)
      .map((line) => line.trim())
      .filter((line) => /^\d+$/.test(line))
      .map((line) => Number.parseInt(line, 10));
    if (mibValues.length > 0) {
      return Math.max(...mibValues) * 1024 * 1024;
    }
  } catch {
    // nvidia-smi not installed or no NVIDIA GPU.
  }

  const winRegBytes = detectWindowsRegistryVramBytes(resolved);
  if (winRegBytes) {
    return winRegBytes;
  }

  if (resolved.platform === "darwin") {
    try {
      const wiredLimitMb = resolved
        .execFileSync("sysctl", ["-n", "iogpu.wired_limit_mb"], {
          encoding: "utf8",
          timeout: 5000,
        })
        .trim();
      if (/^\d+$/.test(wiredLimitMb)) {
        const mb = Number.parseInt(wiredLimitMb, 10);
        if (mb > 0) {
          return mb * 1024 * 1024;
        }
      }
    } catch {
      // Ignore sysctl failures and fall back to hw.memsize.
    }

    try {
      const out = resolved
        .execFileSync("sysctl", ["-n", "hw.memsize"], {
          encoding: "utf8",
          timeout: 5000,
        })
        .trim();
      if (/^\d+$/.test(out)) {
        return Math.floor(Number.parseInt(out, 10) * 0.75);
      }
    } catch {
      // Ignore sysctl failures.
    }
  }

  return null;
}

/**
 * Select the highest-ranked Ollama model that fits 100% in GPU VRAM.
 */
export function selectOllamaModel(
  installedModels: readonly (OllamaModelInfo | string)[],
  options?: {
    preferredTiers?: readonly string[];
    requestedModel?: string | null;
    availableVramBytes?: number | null;
    vramHeadroomRatio?: number;
  },
): string {
  const preferredTiers = options?.preferredTiers ?? DEFAULT_MODEL_TIERS;
  const requestedModel = options?.requestedModel;
  const availableVramBytes = options?.availableVramBytes ?? null;
  const vramHeadroomRatio = options?.vramHeadroomRatio ?? 0.85;

  if (requestedModel) {
    return requestedModel;
  }

  if (installedModels.length === 0) {
    throw new Error(
      "No Ollama models are installed. Pull one first (e.g. `ollama pull gemma4:12b` for 16GB or `ollama pull gemma4:26b` for 24GB).",
    );
  }

  const normalized: OllamaModelInfo[] = installedModels.map((m) =>
    typeof m === "string"
      ? { name: m, size: 0 }
      : { name: m.name, size: Number(m.size || 0) },
  );

  let candidates = normalized;
  if (availableVramBytes !== null && availableVramBytes > 0) {
    const usableBytes = Math.floor(availableVramBytes * vramHeadroomRatio);
    const fitting = normalized.filter(
      (item) => item.size === 0 || item.size <= usableBytes,
    );
    if (fitting.length > 0) {
      candidates = fitting;
    }
  }

  const lowerMap = new Map<string, string>();
  for (const item of candidates) {
    lowerMap.set(item.name.toLowerCase(), item.name);
  }

  for (const tier of preferredTiers) {
    const tierLower = tier.toLowerCase();
    const exact = lowerMap.get(tierLower);
    if (exact) {
      return exact;
    }
    for (const [installedLower, original] of lowerMap.entries()) {
      if (installedLower.startsWith(tierLower)) {
        return original;
      }
    }
  }

  return candidates[0].name;
}

function recordEvalStats(
  payload: Record<string, unknown>,
  statsOut?: OllamaStats,
): void {
  if (!statsOut) {
    return;
  }
  const evalCount = Number(payload.eval_count ?? 0) || 0;
  const evalDurationNs = Number(payload.eval_duration ?? 0) || 0;
  if (evalCount > 0 && evalDurationNs > 0) {
    statsOut.evalCount = evalCount;
    statsOut.tokPerSec = evalCount / (evalDurationNs / 1e9);
  }
}

function extractMessageJson(
  payload: Record<string, unknown>,
  errorMessage: string,
): Record<string, unknown> {
  const message = payload.message as Record<string, unknown> | undefined;
  const content = typeof message?.content === "string" ? message.content : "";
  if (content.trim().length === 0) {
    const doneReason =
      typeof payload.done_reason === "string" && payload.done_reason.length > 0
        ? ` (done_reason: ${payload.done_reason})`
        : "";
    throw new Error(`Ollama returned empty JSON content${doneReason}`);
  }
  let parsed: unknown;
  try {
    parsed = JSON.parse(content);
  } catch (err) {
    const doneReason =
      typeof payload.done_reason === "string" && payload.done_reason.length > 0
        ? ` (done_reason: ${payload.done_reason})`
        : "";
    const detail = err instanceof Error ? err.message : String(err);
    throw new Error(`Invalid JSON from Ollama${doneReason}: ${detail}`);
  }
  if (parsed === null || typeof parsed !== "object" || Array.isArray(parsed)) {
    throw new Error(errorMessage);
  }
  return parsed as Record<string, unknown>;
}

export interface TranslateBatchOptions {
  batch: TranslationDict;
  sourceLang: string;
  targetLang: string;
  model: string;
  ollamaUrl: string;
  timeout?: number;
  statsOut?: OllamaStats;
  onProgress?: (progress: OllamaStreamProgress) => void;
  keyContexts?: ReadonlyMap<string, KeyUsageContext>;
  signal?: AbortSignal;
  deps?: Partial<OllamaClientDeps>;
}

export async function translateBatchOllama(
  options: TranslateBatchOptions,
): Promise<TranslationDict> {
  const {
    batch,
    sourceLang,
    targetLang,
    model,
    ollamaUrl,
    timeout = 180.0,
    statsOut,
    onProgress,
    keyContexts,
    signal,
    deps,
  } = options;

  const url = `${ollamaUrl.replace(/\/+$/, "")}/api/chat`;
  const systemPrompt = `${formatPrompt(DEFAULT_SYSTEM_PROMPT, sourceLang, targetLang)}\n${formatGlossary(targetLang)}`;

  const contextHints: Record<string, string> = {};
  if (keyContexts) {
    for (const k of Object.keys(batch)) {
      const hint = keyContexts.get(k)?.formatHint();
      if (hint) {
        contextHints[k] = hint;
      }
    }
  }

  const userPayload =
    Object.keys(contextHints).length > 0
      ? "Translate the `strings` JSON object. Use `code_context` only to understand " +
        "how each string/partial phrase is used in C# UI code; return ONLY a JSON object " +
        "mapping each key from `strings` to its translated string.\n" +
        JSON.stringify({ code_context: contextHints, strings: batch }, null, 2)
      : JSON.stringify(batch, null, 2);

  const body: Record<string, unknown> = {
    format: "json",
    messages: [
      { content: systemPrompt, role: "system" },
      { content: userPayload, role: "user" },
    ],
    model,
    options: { num_ctx: OLLAMA_NUM_CTX, temperature: 0.1 },
    stream: false,
  };
  if (shouldDisableThinkForModel(model)) {
    body.think = false;
  }

  const payload = await requestChatInterruptible(url, body, timeout, {
    deps,
    onProgress,
    signal,
  });

  recordEvalStats(payload, statsOut);
  let parsed = extractMessageJson(
    payload,
    "Ollama response was not a JSON object",
  );

  // Some models mirror the {"strings": {...}, "code_context": {...}} request wrapper.
  const batchKeys = Object.keys(batch);
  if (
    parsed.strings !== null &&
    typeof parsed.strings === "object" &&
    !Array.isArray(parsed.strings) &&
    !batchKeys.some((k) => Object.hasOwn(parsed, k))
  ) {
    parsed = parsed.strings as Record<string, unknown>;
  }

  const result: TranslationDict = {};
  for (const k of batchKeys) {
    const val = parsed[k];
    if (typeof val === "string" && val.trim().length > 0) {
      result[k] = val;
    }
  }
  return result;
}

export interface VerifyBatchItem {
  source: string;
  translation: string;
  key_role?: string;
  code_context?: string;
}

export interface VerifyBatchOptions {
  batch: Record<string, VerifyBatchItem>;
  sourceLang: string;
  targetLang: string;
  model: string;
  ollamaUrl: string;
  timeout?: number;
  statsOut?: OllamaStats;
  onProgress?: (progress: OllamaStreamProgress) => void;
  signal?: AbortSignal;
  deps?: Partial<OllamaClientDeps>;
}

export async function verifyBatchOllama(
  options: VerifyBatchOptions,
): Promise<Record<string, VerifyIssue>> {
  const {
    batch,
    sourceLang,
    targetLang,
    model,
    ollamaUrl,
    timeout = 180.0,
    statsOut,
    onProgress,
    signal,
    deps,
  } = options;

  const url = `${ollamaUrl.replace(/\/+$/, "")}/api/chat`;
  const systemPrompt = `${formatPrompt(DEFAULT_VERIFY_PROMPT, sourceLang, targetLang)}\n${formatGlossary(targetLang)}`;
  const body: Record<string, unknown> = {
    format: "json",
    messages: [
      { content: systemPrompt, role: "system" },
      { content: JSON.stringify(batch, null, 2), role: "user" },
    ],
    model,
    options: { num_ctx: OLLAMA_NUM_CTX, temperature: 0.1 },
    stream: false,
  };
  if (shouldDisableThinkForModel(model)) {
    body.think = false;
  }

  const payload = await requestChatInterruptible(url, body, timeout, {
    deps,
    onProgress,
    signal,
  });

  recordEvalStats(payload, statsOut);
  const parsed = extractMessageJson(
    payload,
    "Ollama verify response was not a JSON object",
  );

  const issues: Record<string, VerifyIssue> = {};
  for (const [k, info] of Object.entries(parsed)) {
    if (
      !Object.hasOwn(batch, k) ||
      info === null ||
      typeof info !== "object" ||
      Array.isArray(info)
    ) {
      continue;
    }
    const rec = info as Record<string, unknown>;
    const reason = String(rec.reason ?? "").trim();
    const suggestion = String(rec.suggestion ?? "").trim();
    const current = String(batch[k].translation ?? "").trim();
    if (suggestion && suggestion === current) {
      continue;
    }
    if (reason || suggestion) {
      issues[k] = { reason, suggestion };
    }
  }
  return issues;
}

export interface FixBatchItem {
  source: string;
  translation: string;
  reason: string;
  suggestion?: string;
  code_context?: string;
}

export interface FixBatchOptions {
  batch: Record<string, FixBatchItem>;
  sourceLang: string;
  targetLang: string;
  model: string;
  ollamaUrl: string;
  timeout?: number;
  statsOut?: OllamaStats;
  onProgress?: (progress: OllamaStreamProgress) => void;
  signal?: AbortSignal;
  deps?: Partial<OllamaClientDeps>;
}

/**
 * Ask the model to rewrite flagged translations using the verify feedback in each entry.
 */
export async function fixBatchOllama(
  options: FixBatchOptions,
): Promise<TranslationDict> {
  const {
    batch,
    sourceLang,
    targetLang,
    model,
    ollamaUrl,
    timeout = 180.0,
    statsOut,
    onProgress,
    signal,
    deps,
  } = options;

  const url = `${ollamaUrl.replace(/\/+$/, "")}/api/chat`;
  const systemPrompt = `${formatPrompt(DEFAULT_FIX_PROMPT, sourceLang, targetLang)}\n${formatGlossary(targetLang)}`;
  const body: Record<string, unknown> = {
    format: "json",
    messages: [
      { content: systemPrompt, role: "system" },
      { content: JSON.stringify(batch, null, 2), role: "user" },
    ],
    model,
    options: { num_ctx: OLLAMA_NUM_CTX, temperature: 0.1 },
    stream: false,
  };
  if (shouldDisableThinkForModel(model)) {
    body.think = false;
  }

  const payload = await requestChatInterruptible(url, body, timeout, {
    deps,
    onProgress,
    signal,
  });

  recordEvalStats(payload, statsOut);

  const parsed = extractMessageJson(
    payload,
    "Ollama fix response was not a JSON object",
  );
  const result: TranslationDict = {};
  for (const k of Object.keys(batch)) {
    const val = parsed[k];
    if (typeof val === "string" && val.trim().length > 0) {
      result[k] = val;
    }
  }
  return result;
}

export interface TranslateKeysOptions {
  missingMap: TranslationDict;
  sourceLang: string;
  targetLang: string;
  model: string;
  ollamaUrl: string;
  batchSize?: number;
  maxRetries?: number;
  onBatchDone?: (batchAccepted: TranslationDict) => void;
  verbose?: boolean;
  keyContexts?: ReadonlyMap<string, KeyUsageContext>;
  timeout?: number;
  signal?: AbortSignal;
  deps?: Partial<OllamaClientDeps>;
  translateBatchFn?: (opts: TranslateBatchOptions) => Promise<TranslationDict>;
}

/**
 * Translate missingMap in batches, validating tokens and flushing per batch.
 */
export async function translateKeysWithValidation(
  options: TranslateKeysOptions,
): Promise<{ accepted: TranslationDict; failed: string[] }> {
  const {
    missingMap,
    sourceLang,
    targetLang,
    model,
    ollamaUrl,
    batchSize = 20,
    maxRetries = 1,
    onBatchDone,
    verbose = false,
    keyContexts,
    timeout = 180.0,
    signal,
    deps,
    translateBatchFn = translateBatchOllama,
  } = options;

  const accepted: TranslationDict = {};
  let pending: TranslationDict = { ...missingMap };
  const totalKeys = Object.keys(missingMap).length;
  const useSpinner = useColor() && !verbose;
  const spinner = new BatchSpinner(useSpinner);
  let lastTokS: number | null = null;
  const tokSamples: number[] = [];
  const overallStart = performance.now();

  try {
    for (let attempt = 0; attempt <= maxRetries; attempt++) {
      if (Object.keys(pending).length === 0) {
        break;
      }
      const nextPending: TranslationDict = {};
      const batches = chunkRecord(pending, batchSize);
      for (let idx = 0; idx < batches.length; idx++) {
        const batch = batches[idx];
        const batchKeys = Object.keys(batch);
        const batchLabel = colorize(
          `batch ${idx + 1}/${batches.length}`,
          ANSI_CYAN,
        );
        const doneCount = Object.keys(accepted).length;
        const tokSuffix =
          lastTokS !== null
            ? ` ${colorize(`(${lastTokS.toFixed(1)} tok/s)`, ANSI_GREEN)}`
            : "";

        if (useSpinner) {
          const status = `${batchLabel} (${doneCount}/${totalKeys} keys)${tokSuffix}`;
          if (!spinner.isRunning) {
            spinner.start(status);
          } else {
            spinner.update(status);
          }
        } else {
          process.stdout.write(
            `  ${batchLabel} (${batchKeys.length} keys)... `,
          );
          if (verbose) {
            process.stdout.write("\n");
            for (const k of batchKeys) {
              process.stdout.write(`    ${colorize(">", ANSI_DIM)} ${k}\n`);
            }
          }
        }

        const stats: OllamaStats = {};
        const t0 = performance.now();
        let translated: TranslationDict;
        try {
          translated = await translateBatchFn({
            batch,
            deps,
            keyContexts,
            model,
            ollamaUrl,
            signal,
            sourceLang,
            statsOut: stats,
            targetLang,
            timeout,
          });
        } catch (err) {
          if (err instanceof UserInterruptError) {
            throw err;
          }
          if (useSpinner) {
            spinner.stop();
          }
          const msg = err instanceof Error ? err.message : String(err);
          process.stderr.write(
            `\n  ${colorize("[warn]", ANSI_YELLOW)} Ollama batch failed (attempt ${attempt + 1}): ${msg}\n`,
          );
          Object.assign(nextPending, batch);
          continue;
        }

        const elapsed = (performance.now() - t0) / 1000;
        if (stats.tokPerSec !== undefined) {
          lastTokS = stats.tokPerSec;
          tokSamples.push(lastTokS);
        }

        if (!useSpinner) {
          const tokInfo =
            stats.tokPerSec !== undefined
              ? `, ${stats.tokPerSec.toFixed(1)} tok/s`
              : "";
          const summary = colorize(
            `done in ${elapsed.toFixed(1)}s${tokInfo}`,
            ANSI_GREEN,
          );
          if (verbose) {
            process.stdout.write(`    ${summary}\n`);
          } else {
            process.stdout.write(`${summary}\n`);
          }
        }

        const batchAccepted: TranslationDict = {};
        for (const [k, srcVal] of Object.entries(batch)) {
          const tgtVal = translated[k];
          if (!tgtVal) {
            nextPending[k] = srcVal;
            continue;
          }
          if (!tokensEqual(extractTokens(srcVal), extractTokens(tgtVal))) {
            nextPending[k] = srcVal;
            continue;
          }
          accepted[k] = tgtVal;
          batchAccepted[k] = tgtVal;
        }

        if (Object.keys(batchAccepted).length > 0 && onBatchDone) {
          onBatchDone(batchAccepted);
        }
      }
      pending = nextPending;
    }
  } finally {
    const totalElapsed = (performance.now() - overallStart) / 1000;
    const avgTok =
      tokSamples.length > 0
        ? `, avg ${(tokSamples.reduce((a, b) => a + b, 0) / tokSamples.length).toFixed(1)} tok/s`
        : "";
    const doneTag = colorize("[DONE]", ANSI_GREEN);
    const finalMsg = useSpinner
      ? `  ${doneTag} ${Object.keys(accepted).length}/${totalKeys} keys in ${totalElapsed.toFixed(1)}s${avgTok}`
      : null;
    spinner.stop(finalMsg);
  }

  return { accepted, failed: Object.keys(pending) };
}

export interface VerifyTranslationsOptions {
  sourceData: TranslationDict;
  targetData: TranslationDict;
  sourceLang: string;
  targetLang: string;
  model: string;
  ollamaUrl: string;
  batchSize?: number;
  keyContexts?: ReadonlyMap<string, KeyUsageContext>;
  verbose?: boolean;
  timeout?: number;
  signal?: AbortSignal;
  deps?: Partial<OllamaClientDeps>;
  verifyBatchFn?: (
    opts: VerifyBatchOptions,
  ) => Promise<Record<string, VerifyIssue>>;
}

/**
 * Run an LLM semantic QA pass comparing targetData against sourceData.
 */
export async function verifyTranslationsWithOllama(
  options: VerifyTranslationsOptions,
): Promise<Record<string, VerifyIssue>> {
  const {
    sourceData,
    targetData,
    sourceLang,
    targetLang,
    model,
    ollamaUrl,
    batchSize = 20,
    keyContexts,
    verbose = false,
    timeout = 180.0,
    signal,
    deps,
    verifyBatchFn = verifyBatchOllama,
  } = options;

  const pairs: Record<string, VerifyBatchItem> = {};
  for (const k of Object.keys(sourceData)) {
    if (Object.hasOwn(targetData, k) && targetData[k].trim().length > 0) {
      const entry: VerifyBatchItem = {
        source: sourceData[k],
        translation: targetData[k],
      };
      if (!k.endsWith("_desc") && Object.hasOwn(sourceData, `${k}_desc`)) {
        entry.key_role =
          "piece/item title (has sibling _desc key; must stay concise)";
      }
      const hint = keyContexts?.get(k)?.formatHint();
      if (hint) {
        entry.code_context = hint;
      }
      pairs[k] = entry;
    }
  }

  const allIssues: Record<string, VerifyIssue> = findOverlongTitleIssues(
    sourceData,
    targetData,
  );
  const keys = Object.keys(pairs);
  const totalKeys = keys.length;
  const size = Math.max(1, batchSize);
  const batches: string[][] = [];
  for (let i = 0; i < totalKeys; i += size) {
    batches.push(keys.slice(i, i + size));
  }

  const useSpinner = useColor() && !verbose;
  const spinner = new BatchSpinner(useSpinner);
  let lastTokS: number | null = null;
  const tokSamples: number[] = [];
  const overallStart = performance.now();
  let checked = 0;

  try {
    for (let idx = 0; idx < batches.length; idx++) {
      const batchKeys = batches[idx];
      const batchLabel = colorize(
        `verify batch ${idx + 1}/${batches.length}`,
        ANSI_CYAN,
      );
      const tokSuffix =
        lastTokS !== null
          ? ` ${colorize(`(${lastTokS.toFixed(1)} tok/s)`, ANSI_GREEN)}`
          : "";

      if (useSpinner) {
        const status = `${batchLabel} (${checked}/${totalKeys} keys, ${Object.keys(allIssues).length} flagged)${tokSuffix}`;
        if (!spinner.isRunning) {
          spinner.start(status);
        } else {
          spinner.update(status);
        }
      } else {
        process.stdout.write(`  ${batchLabel} (${batchKeys.length} keys)... `);
        if (verbose) {
          process.stdout.write("\n");
          for (const k of batchKeys) {
            process.stdout.write(`    ${colorize(">", ANSI_DIM)} ${k}\n`);
          }
        }
      }

      const batch: Record<string, VerifyBatchItem> = {};
      for (const k of batchKeys) {
        batch[k] = pairs[k];
      }
      const stats: OllamaStats = {};
      const t0 = performance.now();
      let issues: Record<string, VerifyIssue> = {};

      try {
        issues = await verifyBatchFn({
          batch,
          deps,
          model,
          ollamaUrl,
          signal,
          sourceLang,
          statsOut: stats,
          targetLang,
          timeout,
        });
        Object.assign(allIssues, issues);
      } catch (err) {
        if (err instanceof UserInterruptError) {
          throw err;
        }
        if (useSpinner) {
          spinner.stop();
        }
        const isTimeout = err instanceof OllamaTimeoutError;
        const isHttp400 = err instanceof OllamaHttpError && err.status === 400;
        const msg = err instanceof Error ? err.message : String(err);

        if (isTimeout || isHttp400) {
          if (batchKeys.length > 1) {
            const mid = Math.floor(batchKeys.length / 2);
            const reason = isTimeout
              ? "timed out"
              : "exceeded the context window";
            process.stderr.write(
              `\n  ${colorize("[warn]", ANSI_YELLOW)} Ollama verify batch ${idx + 1} ${reason} (${msg}); ` +
                `retrying as 2 halves (${mid} + ${batchKeys.length - mid} keys)...\n`,
            );
            let subChecked = 0;
            const halves = [batchKeys.slice(0, mid), batchKeys.slice(mid)];
            for (let subIdx = 0; subIdx < halves.length; subIdx++) {
              const subKeys = halves[subIdx];
              const subBatch: Record<string, VerifyBatchItem> = {};
              for (const k of subKeys) {
                subBatch[k] = pairs[k];
              }
              try {
                const subIssues = await verifyBatchFn({
                  batch: subBatch,
                  deps,
                  model,
                  ollamaUrl,
                  signal,
                  sourceLang,
                  statsOut: stats,
                  targetLang,
                  timeout,
                });
                Object.assign(issues, subIssues);
                Object.assign(allIssues, subIssues);
                subChecked += subKeys.length;
              } catch (subErr) {
                if (subErr instanceof UserInterruptError) {
                  throw subErr;
                }
                const subMsg =
                  subErr instanceof Error ? subErr.message : String(subErr);
                process.stderr.write(
                  `  ${colorize("[warn]", ANSI_YELLOW)} Ollama verify batch ${idx + 1}.${subIdx + 1} failed: ${subMsg}\n`,
                );
              }
            }
            checked += subChecked;
            continue;
          }
          process.stderr.write(
            `\n  ${colorize("[warn]", ANSI_YELLOW)} Ollama verify batch ${idx + 1} timed out: ${msg}\n`,
          );
          continue;
        }

        process.stderr.write(
          `\n  ${colorize("[warn]", ANSI_YELLOW)} Ollama verify batch ${idx + 1} failed: ${msg}\n`,
        );
        continue;
      }

      checked += batchKeys.length;
      const elapsed = (performance.now() - t0) / 1000;
      if (stats.tokPerSec !== undefined) {
        lastTokS = stats.tokPerSec;
        tokSamples.push(lastTokS);
      }

      if (!useSpinner) {
        const tokInfo =
          stats.tokPerSec !== undefined
            ? `, ${stats.tokPerSec.toFixed(1)} tok/s`
            : "";
        const issueCount = Object.keys(issues).length;
        const flaggedInfo = issueCount > 0 ? `, ${issueCount} flagged` : "";
        const summary = colorize(
          `done in ${elapsed.toFixed(1)}s${tokInfo}${flaggedInfo}`,
          ANSI_GREEN,
        );
        if (verbose) {
          process.stdout.write(`    ${summary}\n`);
        } else {
          process.stdout.write(`${summary}\n`);
        }
      }
    }
  } finally {
    const totalElapsed = (performance.now() - overallStart) / 1000;
    const avgTok =
      tokSamples.length > 0
        ? `, avg ${(tokSamples.reduce((a, b) => a + b, 0) / tokSamples.length).toFixed(1)} tok/s`
        : "";
    const doneTag = colorize("[DONE]", ANSI_GREEN);
    const finalMsg = useSpinner
      ? `  ${doneTag} verified ${checked}/${totalKeys} keys in ${totalElapsed.toFixed(1)}s${avgTok}`
      : null;
    spinner.stop(finalMsg);
  }

  return allIssues;
}

export interface FixVerifiedOptions {
  entries: Record<string, VerifyEntry>;
  sourceLang: string;
  targetLang: string;
  model: string;
  ollamaUrl: string;
  batchSize?: number;
  maxRetries?: number;
  keyContexts?: ReadonlyMap<string, KeyUsageContext>;
  timeout?: number;
  signal?: AbortSignal;
  deps?: Partial<OllamaClientDeps>;
  fixBatchFn?: (opts: FixBatchOptions) => Promise<TranslationDict>;
}

/**
 * Compose fixes for verify-flagged entries; returns { fixed, unfixed }.
 *
 * A fix is accepted only when it keeps the source's formatting tokens and differs from the
 * current translation. If the model keeps failing, the reviewer's own suggestion is used when valid.
 */
export async function fixVerifiedTranslations(
  options: FixVerifiedOptions,
): Promise<{ fixed: TranslationDict; unfixed: string[] }> {
  const {
    entries,
    sourceLang,
    targetLang,
    model,
    ollamaUrl,
    batchSize = 20,
    maxRetries = 1,
    keyContexts,
    timeout = 180.0,
    signal,
    deps,
    fixBatchFn = fixBatchOllama,
  } = options;

  const fixed: TranslationDict = {};
  let pending: Record<string, VerifyEntry> = { ...entries };

  const isValid = (k: string, candidate?: string | null): boolean => {
    if (!candidate) {
      return false;
    }
    const entry = entries[k];
    const source = entry.source ?? "";
    return (
      candidate.trim() !== (entry.translation ?? "").trim() &&
      tokensEqual(extractTokens(source), extractTokens(candidate)) &&
      isLengthProportionate(source, candidate)
    );
  };

  for (let attempt = 0; attempt <= maxRetries; attempt++) {
    if (Object.keys(pending).length === 0) {
      break;
    }
    const nextPending: Record<string, VerifyEntry> = {};
    for (const batch of chunkRecord(pending, batchSize)) {
      const request: Record<string, FixBatchItem> = {};
      for (const [k, entry] of Object.entries(batch)) {
        const item: FixBatchItem = {
          reason: entry.reason ?? "",
          source: entry.source ?? "",
          translation: entry.translation ?? "",
        };
        if (entry.suggestion) {
          item.suggestion = entry.suggestion;
        }
        const hint = keyContexts?.get(k)?.formatHint();
        if (hint) {
          item.code_context = hint;
        }
        request[k] = item;
      }

      let composed: TranslationDict;
      try {
        composed = await fixBatchFn({
          batch: request,
          deps,
          model,
          ollamaUrl,
          signal,
          sourceLang,
          targetLang,
          timeout,
        });
      } catch (err) {
        if (err instanceof UserInterruptError) {
          throw err;
        }
        const msg = err instanceof Error ? err.message : String(err);
        process.stderr.write(
          `  ${colorize("[warn]", ANSI_YELLOW)} Ollama fix batch failed: ${msg}\n`,
        );
        Object.assign(nextPending, batch);
        continue;
      }

      for (const k of Object.keys(batch)) {
        const candidate = composed[k];
        if (isValid(k, candidate)) {
          fixed[k] = candidate;
        } else {
          nextPending[k] = batch[k];
        }
      }
    }
    pending = nextPending;
  }

  for (const k of Object.keys(pending)) {
    const suggestion = pending[k].suggestion;
    if (isValid(k, suggestion)) {
      fixed[k] = suggestion;
      delete pending[k];
    }
  }

  return { fixed, unfixed: Object.keys(pending) };
}
