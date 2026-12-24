"""Ollama API client, GPU VRAM detection, auto-tiered model selection, and batch translate/verify."""

from __future__ import annotations

import http.client
import json
import subprocess
import sys
import threading
import time
import urllib.error
import urllib.request
from typing import Callable, Dict, Iterable, List, Optional, Sequence, Tuple

OLLAMA_REQUEST_ERRORS = (
    urllib.error.URLError,
    TimeoutError,
    OSError,
    http.client.HTTPException,
    ValueError,
    json.JSONDecodeError,
)

from .audit import extract_tokens
from .context import KeyUsageContext
from .glossary import format_glossary
from .ui import ANSI_CYAN, ANSI_DIM, ANSI_GREEN, ANSI_YELLOW, BatchSpinner, colorize, use_color

# Ollama's default context can be as low as 4096 tokens, which large verify batches with code_context exceed.
OLLAMA_NUM_CTX = 8192

DEFAULT_MODEL_TIERS: Tuple[str, ...] = (
    "qwen3.8:27b",
    "qwen3:32b",
    "qwen2.5:32b",
    "gemma3:27b",
    "qwen2.5:14b",
    "qwen3:14b",
    "gemma3:12b",
    "qwen3:8b",
    "qwen2.5:7b",
    "gemma3:4b",
    "llama3.1:8b",
    "mistral:7b",
    "qwen2.5:3b",
    "llama3.2:3b",
)

DEFAULT_SYSTEM_PROMPT = (
    "You are a professional game localization translator. "
    "Translate the provided JSON object values from {source_lang} into {target_lang}. "
    "Rules:\n"
    "1. Return ONLY a valid JSON object with the exact same keys as the input.\n"
    "2. Do NOT add, remove, or rename any keys.\n"
    "3. Preserve all formatting placeholders and tags verbatim "
    "(e.g. {{0}}, <color=...>, </color>, \\n, \\t, %s).\n"
    "4. Keep game/nautical terms natural and consistent "
    "(e.g. Raft, Karve, Longship, Mast, Sail, Anchor, Rudder, Boarding Ramp, Cultivatable).\n"
    "5. Keep UI labels concise so they fit in-game buttons and tooltips."
)

DEFAULT_FIX_PROMPT = (
    "You are a professional game localization translator fixing translations flagged by a QA reviewer. "
    "For each key you receive the {source_lang} `source`, the current {target_lang} `translation`, "
    "the reviewer's `reason`, an optional reviewer `suggestion` (a hint that may be imperfect), "
    "and optional `code_context` showing how the string is used in C# UI code.\n"
    "Rules:\n"
    "1. Return ONLY a valid JSON object mapping each input key to its corrected {target_lang} string.\n"
    "2. Do NOT add, remove, or rename keys.\n"
    "3. Preserve all formatting placeholders and tags verbatim "
    "(e.g. {{0}}, <color=...>, </color>, \\n, \\t, %s).\n"
    "4. Resolve the reviewer's `reason`; keep UI labels concise and keep unrelated wording unchanged.\n"
    "5. Match the length and type of `source`: short item/piece names and UI titles must remain short names—"
    "NEVER expand a short name into a full sentence or copy a neighboring `_desc` description."
)

DEFAULT_VERIFY_PROMPT = (
    "You are a strict game localization QA reviewer. "
    "Compare each {target_lang} translation against its {source_lang} source string, "
    "and use `code_context` (when provided) to verify how the string is interpolated or concatenated in C# UI code "
    "(e.g. partial phrases inserted mid-sentence must have natural grammar, case, and spacing). "
    "Flag ONLY entries that have real problems: wrong meaning, awkward mid-sentence concatenation, "
    "untranslated text that should be translated, garbled/nonsensical phrasing, or broken formatting placeholders/tags "
    "({{0}}, <color=...>, </color>, \\n, %s). "
    "Do NOT flag acceptable stylistic variations, word-choice preferences, or proper nouns/game terms. "
    "Never flag a string only because it could be phrased slightly more naturally.\n"
    "Return ONLY a JSON object mapping ONLY the problematic keys to "
    '{{"reason": "<short reason>", "suggestion": "<corrected translation>"}}. '
    "If every entry in the batch is accurate and natural, return an empty JSON object {{}}.\n"
    "Only flag an entry when your `suggestion` is a genuinely different and better translation than the current one; "
    "never flag a term that is already correctly translated in the sentence. "
    "Keep each `suggestion` proportionate in length and type to `source`—short item/piece names must remain short titles, "
    "never full sentences or descriptions from neighboring `_desc` keys."
)


def is_length_proportionate(source: str, candidate: str) -> bool:
    """Reject candidates that blow up a short label/name into a sentence or description."""
    src = source.strip()
    cand = candidate.strip()
    if not cand:
        return False
    if not src:
        return True
    if len(src) <= 40 and "\n" not in src:
        src_has_sentence_break = any(sep in src for sep in (". ", "! ", "? ")) or (
            "。" in src and not src.endswith("。")
        )
        cand_has_sentence_break = any(sep in cand for sep in (". ", "! ", "? ")) or (
            "。" in cand and not cand.endswith("。")
        )
        if not src_has_sentence_break and cand_has_sentence_break:
            return False
        if len(cand) > max(len(src) * 3, len(src) + 24):
            return False
    elif len(cand) > max(len(src) * 3, len(src) + 80):
        return False
    return True


def find_overlong_title_issues(
    source_data: Dict[str, str],
    target_data: Dict[str, str],
) -> Dict[str, Dict[str, str]]:
    """Deterministically flag non-_desc title keys whose translation is too long for a piece/UI label."""
    issues: Dict[str, Dict[str, str]] = {}
    for k, src in source_data.items():
        if k.endswith("_desc") or f"{k}_desc" not in source_data:
            continue
        tgt = target_data.get(k, "")
        if tgt.strip() and not is_length_proportionate(src, tgt):
            issues[k] = {
                "reason": (
                    f"Title key has sibling '{k}_desc', but translation ({len(tgt.strip())} chars) "
                    f"is too long or sentence-like for an in-game piece/UI name (source is {len(src.strip())} chars)."
                ),
                "suggestion": "",
            }
    return issues


def is_coder_model(model: str) -> bool:
    """Code-tuned models are poor at natural-language translation QA."""
    return "coder" in model.lower()


def discover_secondary_ollama_url(
    primary_url: str,
    explicit_secondary: Optional[str] = None,
    timeout: float = 0.8,
) -> Optional[str]:
    """Return a reachable secondary Ollama URL (e.g. eGPU on 127.0.0.1:11435), or None."""
    import os

    raw = (explicit_secondary if explicit_secondary is not None else os.environ.get("AI_SECONDARY_OLLAMA_HOST", "")).strip()
    if raw.lower() in {"none", "off", "false", "0", "disabled"}:
        return None
    if raw:
        candidate = raw if raw.startswith(("http://", "https://")) else f"http://{raw}"
        candidate = candidate.rstrip("/")
    else:
        norm_primary = primary_url.strip().rstrip("/").lower()
        if norm_primary not in {"http://127.0.0.1:11434", "http://localhost:11434"}:
            return None
        candidate = "http://127.0.0.1:11435"

    try:
        req = urllib.request.Request(f"{candidate}/api/tags", method="GET")
        with urllib.request.urlopen(req, timeout=timeout):
            return candidate
    except OLLAMA_REQUEST_ERRORS:
        return None


def list_ollama_models(ollama_url: str, timeout: float = 10.0) -> List[Tuple[str, int]]:
    """Return list of (model_name, size_bytes) from Ollama /api/tags."""
    url = f"{ollama_url.rstrip('/')}/api/tags"
    req = urllib.request.Request(url, method="GET")
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        payload = json.loads(resp.read().decode("utf-8"))
    models = payload.get("models", [])
    result: List[Tuple[str, int]] = []
    for m in models:
        if isinstance(m, dict) and "name" in m:
            size = int(m.get("size", 0) or 0)
            result.append((str(m["name"]), size))
    return result


def _detect_windows_registry_vram_bytes() -> Optional[int]:
    """Read 64-bit dedicated VRAM sizes from Windows display adapter registry keys.

    Avoids Win32_VideoController.AdapterRAM's 32-bit (~4 GB) cap so 16 GB+ AMD/eGPU
    adapters (e.g. Radeon VII) are reported accurately alongside NVIDIA GPUs.
    """
    if sys.platform != "win32":
        return None
    try:
        import winreg  # type: ignore[import-not-found]
    except ImportError:
        return None

    class_path = r"SYSTEM\ControlSet001\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"
    max_bytes = 0
    try:
        with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, class_path) as root:
            idx = 0
            while True:
                try:
                    sub_name = winreg.EnumKey(root, idx)
                except OSError:
                    break
                idx += 1
                if not sub_name.isdigit():
                    continue
                try:
                    with winreg.OpenKey(root, sub_name) as sub:
                        val_bytes = 0
                        for key_name in (
                            "HardwareInformation.qwMemorySize",
                            "HardwareInformation.MemorySize",
                        ):
                            try:
                                raw_val, _ = winreg.QueryValueEx(sub, key_name)
                            except OSError:
                                continue
                            if isinstance(raw_val, int) and raw_val > 0:
                                val_bytes = raw_val
                                break
                            if isinstance(raw_val, (bytes, bytearray)) and len(raw_val) >= 4:
                                val_bytes = int.from_bytes(raw_val[:8] if len(raw_val) >= 8 else raw_val[:4], "little")
                                if val_bytes > 0:
                                    break
                        if val_bytes > max_bytes:
                            max_bytes = val_bytes
                except OSError:
                    continue
    except OSError:
        return None
    return max_bytes if max_bytes > 0 else None


def detect_gpu_vram_bytes() -> Optional[int]:
    """Best-effort cross-platform detection of dedicated GPU VRAM (in bytes)."""
    candidates: List[int] = []
    try:
        proc = subprocess.run(
            ["nvidia-smi", "--query-gpu=memory.total", "--format=csv,noheader,nounits"],
            capture_output=True,
            text=True,
            timeout=5,
            check=False,
        )
        if proc.returncode == 0 and proc.stdout.strip():
            mib_values = [
                int(line.strip())
                for line in proc.stdout.strip().splitlines()
                if line.strip().isdigit()
            ]
            if mib_values:
                candidates.append(max(mib_values) * 1024 * 1024)
    except (OSError, subprocess.SubprocessError):
        pass

    win_reg_bytes = _detect_windows_registry_vram_bytes()
    if win_reg_bytes:
        candidates.append(win_reg_bytes)

    if candidates:
        return max(candidates)

    if sys.platform == "darwin":
        try:
            proc = subprocess.run(
                ["sysctl", "-n", "hw.memsize"],
                capture_output=True,
                text=True,
                timeout=5,
                check=False,
            )
            if proc.returncode == 0 and proc.stdout.strip().isdigit():
                return int(int(proc.stdout.strip()) * 0.75)
        except (OSError, subprocess.SubprocessError):
            pass

    return None


def select_ollama_model(
    installed_models: Sequence[Tuple[str, int] | str],
    preferred_tiers: Sequence[str] = DEFAULT_MODEL_TIERS,
    requested_model: Optional[str] = None,
    available_vram_bytes: Optional[int] = None,
    vram_headroom_ratio: float = 0.85,
) -> str:
    """Select the highest-ranked Ollama model that fits 100% in GPU VRAM."""
    if requested_model:
        return requested_model

    if not installed_models:
        raise RuntimeError(
            "No Ollama models are installed. Pull one first (e.g. `ollama pull qwen2.5:14b`)."
        )

    normalized: List[Tuple[str, int]] = [
        (m, 0) if isinstance(m, str) else (m[0], int(m[1]))
        for m in installed_models
    ]

    candidates = normalized
    if available_vram_bytes is not None and available_vram_bytes > 0:
        usable_bytes = int(available_vram_bytes * vram_headroom_ratio)
        fitting = [item for item in normalized if item[1] == 0 or item[1] <= usable_bytes]
        if fitting:
            candidates = fitting

    lower_map = {name.lower(): name for name, _ in candidates}
    for tier in preferred_tiers:
        tier_lower = tier.lower()
        if tier_lower in lower_map:
            return lower_map[tier_lower]
        for installed_lower, original in lower_map.items():
            if installed_lower.startswith(tier_lower):
                return original

    return candidates[0][0]


def _request_json_interruptible(req: urllib.request.Request, timeout: float) -> Dict:
    """POST in a daemon thread so Ctrl+C is delivered while waiting.

    On Windows a blocking socket read is not interrupted by Ctrl+C, so the main
    thread polls with short joins instead. Exiting closes the socket, which makes
    Ollama abort the in-flight generation.
    """
    outcome: Dict[str, object] = {}

    def run() -> None:
        try:
            with urllib.request.urlopen(req, timeout=timeout) as resp:
                outcome["payload"] = json.loads(resp.read().decode("utf-8"))
        except BaseException as exc:  # re-raised on the calling thread
            outcome["error"] = exc

    worker = threading.Thread(target=run, daemon=True)
    worker.start()
    while worker.is_alive():
        worker.join(0.2)

    if "error" in outcome:
        raise outcome["error"]  # type: ignore[misc]
    return outcome["payload"]  # type: ignore[return-value]


def chunk_dict(items: Dict[str, str], batch_size: int) -> Iterable[Dict[str, str]]:
    keys = list(items.keys())
    for i in range(0, len(keys), batch_size):
        chunk_keys = keys[i : i + batch_size]
        yield {k: items[k] for k in chunk_keys}


def translate_batch_ollama(
    batch: Dict[str, str],
    source_lang: str,
    target_lang: str,
    model: str,
    ollama_url: str,
    timeout: float = 180.0,
    stats_out: Optional[Dict[str, float]] = None,
    key_contexts: Optional[Dict[str, KeyUsageContext]] = None,
) -> Dict[str, str]:
    url = f"{ollama_url.rstrip('/')}/api/chat"
    system_prompt = DEFAULT_SYSTEM_PROMPT.format(
        source_lang=source_lang,
        target_lang=target_lang,
    ) + "\n" + format_glossary(target_lang)
    context_hints = {
        k: key_contexts[k].format_hint()
        for k in batch
        if key_contexts and k in key_contexts and key_contexts[k].format_hint()
    }
    if context_hints:
        user_payload = (
            "Translate the `strings` JSON object. Use `code_context` only to understand "
            "how each string/partial phrase is used in C# UI code; return ONLY a JSON object "
            "mapping each key from `strings` to its translated string.\n"
            + json.dumps(
                {"strings": batch, "code_context": context_hints},
                ensure_ascii=False,
                indent=2,
            )
        )
    else:
        user_payload = json.dumps(batch, ensure_ascii=False, indent=2)

    body = {
        "model": model,
        "stream": False,
        "format": "json",
        "options": {"temperature": 0.1, "num_ctx": OLLAMA_NUM_CTX},
        "messages": [
            {"role": "system", "content": system_prompt},
            {"role": "user", "content": user_payload},
        ],
    }
    data = json.dumps(body).encode("utf-8")
    req = urllib.request.Request(
        url,
        data=data,
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    payload = _request_json_interruptible(req, timeout)

    if stats_out is not None:
        eval_count = float(payload.get("eval_count", 0) or 0)
        eval_duration_ns = float(payload.get("eval_duration", 0) or 0)
        if eval_count > 0 and eval_duration_ns > 0:
            stats_out["eval_count"] = eval_count
            stats_out["tok_per_sec"] = eval_count / (eval_duration_ns / 1e9)

    content = payload.get("message", {}).get("content", "")
    parsed = json.loads(content)
    if not isinstance(parsed, dict):
        raise ValueError("Ollama response was not a JSON object")

    # Some models mirror the {"strings": {...}, "code_context": {...}} request wrapper.
    if isinstance(parsed.get("strings"), dict) and not any(k in parsed for k in batch):
        parsed = parsed["strings"]

    result: Dict[str, str] = {}
    for k in batch:
        if k in parsed and isinstance(parsed[k], str) and parsed[k].strip():
            result[k] = parsed[k]
    return result


def verify_batch_ollama(
    batch: Dict[str, Dict[str, str]],
    source_lang: str,
    target_lang: str,
    model: str,
    ollama_url: str,
    timeout: float = 180.0,
    stats_out: Optional[Dict[str, float]] = None,
) -> Dict[str, Dict[str, str]]:
    url = f"{ollama_url.rstrip('/')}/api/chat"
    system_prompt = DEFAULT_VERIFY_PROMPT.format(
        source_lang=source_lang,
        target_lang=target_lang,
    ) + "\n" + format_glossary(target_lang)
    body = {
        "model": model,
        "stream": False,
        "format": "json",
        "options": {"temperature": 0.1, "num_ctx": OLLAMA_NUM_CTX},
        "messages": [
            {"role": "system", "content": system_prompt},
            {"role": "user", "content": json.dumps(batch, ensure_ascii=False, indent=2)},
        ],
    }
    data = json.dumps(body).encode("utf-8")
    req = urllib.request.Request(
        url,
        data=data,
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    payload = _request_json_interruptible(req, timeout)

    if stats_out is not None:
        eval_count = float(payload.get("eval_count", 0) or 0)
        eval_duration_ns = float(payload.get("eval_duration", 0) or 0)
        if eval_count > 0 and eval_duration_ns > 0:
            stats_out["eval_count"] = eval_count
            stats_out["tok_per_sec"] = eval_count / (eval_duration_ns / 1e9)

    content = payload.get("message", {}).get("content", "")
    parsed = json.loads(content)
    if not isinstance(parsed, dict):
        raise ValueError("Ollama verify response was not a JSON object")

    issues: Dict[str, Dict[str, str]] = {}
    for k, info in parsed.items():
        if k not in batch or not isinstance(info, dict):
            continue
        reason = str(info.get("reason", "")).strip()
        suggestion = str(info.get("suggestion", "")).strip()
        current = str(batch[k].get("translation", "")).strip()
        if suggestion and suggestion == current:
            continue
        if reason or suggestion:
            issues[k] = {"reason": reason, "suggestion": suggestion}
    return issues


def translate_keys_with_validation(
    missing_map: Dict[str, str],
    source_lang: str,
    target_lang: str,
    model: str,
    ollama_url: str,
    batch_size: int = 20,
    max_retries: int = 1,
    on_batch_done: Optional[Callable[[Dict[str, str]], None]] = None,
    verbose: bool = False,
    key_contexts: Optional[Dict[str, KeyUsageContext]] = None,
    timeout: float = 180.0,
) -> Tuple[Dict[str, str], List[str]]:
    """Translate missing_map in batches, validating tokens and flushing per batch."""
    accepted: Dict[str, str] = {}
    pending = dict(missing_map)
    total_keys = len(missing_map)
    use_spinner = use_color() and not verbose
    spinner = BatchSpinner(enabled=use_spinner)
    last_tok_s: Optional[float] = None
    tok_samples: List[float] = []
    overall_start = time.monotonic()

    try:
        for attempt in range(max_retries + 1):
            if not pending:
                break
            next_pending: Dict[str, str] = {}
            batches = list(chunk_dict(pending, batch_size))
            for idx, batch in enumerate(batches, start=1):
                batch_label = colorize(f"batch {idx}/{len(batches)}", ANSI_CYAN)
                done_count = len(accepted)
                tok_suffix = (
                    f" {colorize(f'({last_tok_s:.1f} tok/s)', ANSI_GREEN)}"
                    if last_tok_s is not None
                    else ""
                )
                if use_spinner:
                    status = f"{batch_label} ({done_count}/{total_keys} keys){tok_suffix}"
                    if spinner._thread is None:
                        spinner.start(status)
                    else:
                        spinner.update(status)
                else:
                    print(f"  {batch_label} ({len(batch)} keys)...", end=" ", flush=True)
                    if verbose:
                        print("", flush=True)
                        for k in batch:
                            print(f"    {colorize('>', ANSI_DIM)} {k}", flush=True)

                stats: Dict[str, float] = {}
                t0 = time.monotonic()
                try:
                    translated = translate_batch_ollama(
                        batch=batch,
                        source_lang=source_lang,
                        target_lang=target_lang,
                        model=model,
                        ollama_url=ollama_url,
                        timeout=timeout,
                        stats_out=stats,
                        key_contexts=key_contexts,
                    )
                except OLLAMA_REQUEST_ERRORS as exc:
                    if use_spinner:
                        spinner.stop()
                    print(
                        f"\n  {colorize('[warn]', ANSI_YELLOW)} Ollama batch failed (attempt {attempt + 1}): {exc}",
                        file=sys.stderr,
                    )
                    next_pending.update(batch)
                    continue

                elapsed = time.monotonic() - t0
                if "tok_per_sec" in stats:
                    last_tok_s = stats["tok_per_sec"]
                    tok_samples.append(last_tok_s)

                if not use_spinner:
                    tok_info = f", {last_tok_s:.1f} tok/s" if "tok_per_sec" in stats else ""
                    summary = colorize(f"done in {elapsed:.1f}s{tok_info}", ANSI_GREEN)
                    if verbose:
                        print(f"    {summary}", flush=True)
                    else:
                        print(summary, flush=True)

                batch_accepted: Dict[str, str] = {}
                for k, src_val in batch.items():
                    tgt_val = translated.get(k)
                    if not tgt_val:
                        next_pending[k] = src_val
                        continue
                    if extract_tokens(src_val) != extract_tokens(tgt_val):
                        next_pending[k] = src_val
                        continue
                    accepted[k] = tgt_val
                    batch_accepted[k] = tgt_val

                if batch_accepted and on_batch_done is not None:
                    on_batch_done(batch_accepted)

            pending = next_pending
    finally:
        total_elapsed = time.monotonic() - overall_start
        avg_tok = (
            f", avg {sum(tok_samples) / len(tok_samples):.1f} tok/s"
            if tok_samples
            else ""
        )
        done_tag = colorize("[DONE]", ANSI_GREEN)
        final_msg = (
            f"  {done_tag} {len(accepted)}/{total_keys} keys in {total_elapsed:.1f}s{avg_tok}"
            if use_spinner
            else None
        )
        spinner.stop(final_line=final_msg)

    return accepted, list(pending.keys())


def verify_translations_with_ollama(
    source_data: Dict[str, str],
    target_data: Dict[str, str],
    source_lang: str,
    target_lang: str,
    model: str,
    ollama_url: str,
    batch_size: int = 20,
    key_contexts: Optional[Dict[str, KeyUsageContext]] = None,
    verbose: bool = False,
    timeout: float = 180.0,
) -> Dict[str, Dict[str, str]]:
    """Run an LLM semantic QA pass comparing target_data against source_data."""
    pairs: Dict[str, Dict[str, str]] = {}
    for k in source_data:
        if k in target_data and target_data[k].strip():
            entry: Dict[str, str] = {"source": source_data[k], "translation": target_data[k]}
            if not k.endswith("_desc") and f"{k}_desc" in source_data:
                entry["key_role"] = "piece/item title (has sibling _desc key; must stay concise)"
            if key_contexts and k in key_contexts:
                hint = key_contexts[k].format_hint()
                if hint:
                    entry["code_context"] = hint
            pairs[k] = entry

    all_issues: Dict[str, Dict[str, str]] = find_overlong_title_issues(source_data, target_data)
    keys = list(pairs.keys())
    total_keys = len(keys)
    batches = [keys[i : i + batch_size] for i in range(0, total_keys, batch_size)]

    use_spinner = use_color() and not verbose
    spinner = BatchSpinner(enabled=use_spinner)
    last_tok_s: Optional[float] = None
    tok_samples: List[float] = []
    overall_start = time.monotonic()
    checked = 0

    try:
        for idx, batch_keys in enumerate(batches, start=1):
            batch_label = colorize(f"verify batch {idx}/{len(batches)}", ANSI_CYAN)
            tok_suffix = (
                f" {colorize(f'({last_tok_s:.1f} tok/s)', ANSI_GREEN)}"
                if last_tok_s is not None
                else ""
            )
            if use_spinner:
                status = f"{batch_label} ({checked}/{total_keys} keys, {len(all_issues)} flagged){tok_suffix}"
                if spinner._thread is None:
                    spinner.start(status)
                else:
                    spinner.update(status)
            else:
                print(f"  {batch_label} ({len(batch_keys)} keys)...", end=" ", flush=True)
                if verbose:
                    print("", flush=True)
                    for k in batch_keys:
                        print(f"    {colorize('>', ANSI_DIM)} {k}", flush=True)

            batch = {k: pairs[k] for k in batch_keys}
            stats: Dict[str, float] = {}
            t0 = time.monotonic()
            issues: Dict[str, Dict[str, str]] = {}
            try:
                issues = verify_batch_ollama(
                    batch=batch,
                    source_lang=source_lang,
                    target_lang=target_lang,
                    model=model,
                    ollama_url=ollama_url,
                    timeout=timeout,
                    stats_out=stats,
                )
                all_issues.update(issues)
            except (TimeoutError, urllib.error.HTTPError) as exc:
                if use_spinner:
                    spinner.stop()
                # HTTP 400 means the prompt exceeded the model context window; smaller batches fix it.
                if isinstance(exc, urllib.error.HTTPError) and exc.code != 400:
                    print(
                        f"\n  {colorize('[warn]', ANSI_YELLOW)} Ollama verify batch {idx} failed: {exc}",
                        file=sys.stderr,
                    )
                    continue
                if len(batch_keys) > 1:
                    mid = len(batch_keys) // 2
                    reason = "timed out" if isinstance(exc, TimeoutError) else "exceeded the context window"
                    print(
                        f"\n  {colorize('[warn]', ANSI_YELLOW)} Ollama verify batch {idx} {reason} ({exc}); retrying as 2 halves ({mid} + {len(batch_keys) - mid} keys)...",
                        file=sys.stderr,
                    )
                    sub_checked = 0
                    for sub_idx, sub_keys in enumerate((batch_keys[:mid], batch_keys[mid:]), start=1):
                        sub_batch = {k: pairs[k] for k in sub_keys}
                        try:
                            sub_issues = verify_batch_ollama(
                                batch=sub_batch,
                                source_lang=source_lang,
                                target_lang=target_lang,
                                model=model,
                                ollama_url=ollama_url,
                                timeout=timeout,
                                stats_out=stats,
                            )
                            issues.update(sub_issues)
                            all_issues.update(sub_issues)
                            sub_checked += len(sub_keys)
                        except OLLAMA_REQUEST_ERRORS as sub_exc:
                            print(
                                f"  {colorize('[warn]', ANSI_YELLOW)} Ollama verify batch {idx}.{sub_idx} failed: {sub_exc}",
                                file=sys.stderr,
                            )
                    checked += sub_checked
                    continue
                print(
                    f"\n  {colorize('[warn]', ANSI_YELLOW)} Ollama verify batch {idx} timed out: {exc}",
                    file=sys.stderr,
                )
                continue
            except OLLAMA_REQUEST_ERRORS as exc:
                if use_spinner:
                    spinner.stop()
                print(
                    f"\n  {colorize('[warn]', ANSI_YELLOW)} Ollama verify batch {idx} failed: {exc}",
                    file=sys.stderr,
                )
                continue

            checked += len(batch_keys)
            elapsed = time.monotonic() - t0
            if "tok_per_sec" in stats:
                last_tok_s = stats["tok_per_sec"]
                tok_samples.append(last_tok_s)

            if not use_spinner:
                tok_info = f", {last_tok_s:.1f} tok/s" if "tok_per_sec" in stats else ""
                flagged_info = f", {len(issues)} flagged" if issues else ""
                summary = colorize(f"done in {elapsed:.1f}s{tok_info}{flagged_info}", ANSI_GREEN)
                if verbose:
                    print(f"    {summary}", flush=True)
                else:
                    print(summary, flush=True)
    finally:
        total_elapsed = time.monotonic() - overall_start
        avg_tok = (
            f", avg {sum(tok_samples) / len(tok_samples):.1f} tok/s"
            if tok_samples
            else ""
        )
        done_tag = colorize("[DONE]", ANSI_GREEN)
        final_msg = (
            f"  {done_tag} verified {checked}/{total_keys} keys in {total_elapsed:.1f}s{avg_tok}"
            if use_spinner
            else None
        )
        spinner.stop(final_line=final_msg)

    return all_issues


def fix_batch_ollama(
    batch: Dict[str, Dict[str, str]],
    source_lang: str,
    target_lang: str,
    model: str,
    ollama_url: str,
    timeout: float = 180.0,
) -> Dict[str, str]:
    """Ask the model to rewrite flagged translations using the verify feedback in each entry."""
    url = f"{ollama_url.rstrip('/')}/api/chat"
    system_prompt = DEFAULT_FIX_PROMPT.format(
        source_lang=source_lang,
        target_lang=target_lang,
    ) + "\n" + format_glossary(target_lang)
    body = {
        "model": model,
        "stream": False,
        "format": "json",
        "options": {"temperature": 0.1, "num_ctx": OLLAMA_NUM_CTX},
        "messages": [
            {"role": "system", "content": system_prompt},
            {"role": "user", "content": json.dumps(batch, ensure_ascii=False, indent=2)},
        ],
    }
    req = urllib.request.Request(
        url,
        data=json.dumps(body).encode("utf-8"),
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    payload = _request_json_interruptible(req, timeout)
    parsed = json.loads(payload.get("message", {}).get("content", ""))
    if not isinstance(parsed, dict):
        raise ValueError("Ollama fix response was not a JSON object")
    return {
        k: parsed[k]
        for k in batch
        if isinstance(parsed.get(k), str) and parsed[k].strip()
    }


def fix_verified_translations(
    entries: Dict[str, Dict[str, str]],
    source_lang: str,
    target_lang: str,
    model: str,
    ollama_url: str,
    batch_size: int = 20,
    max_retries: int = 1,
    key_contexts: Optional[Dict[str, KeyUsageContext]] = None,
    timeout: float = 180.0,
) -> Tuple[Dict[str, str], List[str]]:
    """Compose fixes for verify-flagged entries; returns (accepted fixes, keys still unfixed).

    A fix is accepted only when it keeps the source's formatting tokens and differs from the
    current translation. If the model keeps failing, the reviewer's own suggestion is used when valid.
    """
    fixed: Dict[str, str] = {}
    pending = dict(entries)

    def is_valid(k: str, candidate: Optional[str]) -> bool:
        entry = entries[k]
        source = entry.get("source", "")
        return (
            bool(candidate)
            and candidate.strip() != entry.get("translation", "").strip()
            and extract_tokens(source) == extract_tokens(candidate)
            and is_length_proportionate(source, candidate)
        )

    for _ in range(max_retries + 1):
        if not pending:
            break
        next_pending: Dict[str, Dict[str, str]] = {}
        for batch in chunk_dict(pending, batch_size):
            request = {}
            for k, entry in batch.items():
                item = {
                    "source": entry.get("source", ""),
                    "translation": entry.get("translation", ""),
                    "reason": entry.get("reason", ""),
                }
                if entry.get("suggestion"):
                    item["suggestion"] = entry["suggestion"]
                hint = key_contexts[k].format_hint() if key_contexts and k in key_contexts else ""
                if hint:
                    item["code_context"] = hint
                request[k] = item
            try:
                composed = fix_batch_ollama(
                    batch=request,
                    source_lang=source_lang,
                    target_lang=target_lang,
                    model=model,
                    ollama_url=ollama_url,
                    timeout=timeout,
                )
            except OLLAMA_REQUEST_ERRORS as exc:
                print(
                    f"  {colorize('[warn]', ANSI_YELLOW)} Ollama fix batch failed: {exc}",
                    file=sys.stderr,
                )
                next_pending.update(batch)
                continue
            for k in batch:
                if is_valid(k, composed.get(k)):
                    fixed[k] = composed[k]
                else:
                    next_pending[k] = batch[k]
        pending = next_pending

    for k in list(pending):
        suggestion = pending[k].get("suggestion")
        if is_valid(k, suggestion):
            fixed[k] = suggestion  # type: ignore[assignment]
            del pending[k]
    return fixed, list(pending.keys())
