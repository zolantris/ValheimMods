#!/usr/bin/env python3
"""
Cross-platform translation alignment and Ollama-powered sync tool.

Treats the source language (default: English) as the single source of truth,
audits sibling language JSON files for missing/orphaned/empty keys and broken
formatting tokens, prunes stale keys, and translates missing entries via a
local Ollama instance (with auto-tiered model selection) or JSON export/import.

Zero external dependencies (Python 3.9+ standard library only).
"""

from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys
import threading
import time
import urllib.error
import urllib.request
from dataclasses import dataclass, field
from pathlib import Path
from typing import Callable, Dict, Iterable, List, Optional, Sequence, Tuple

# Ordered from highest quality / multilingual fidelity to lightweight fallbacks.
DEFAULT_MODEL_TIERS: Tuple[str, ...] = (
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
)

IGNORED_DIR_NAMES = frozenset(
    {".git", "bin", "obj", "Library", "Temp", "node_modules", "__pycache__", ".venv", "venv"}
)

# Formatting tokens that must be preserved verbatim across translations.
TOKEN_PATTERN = re.compile(
    r"(\{\d+(?::[^}]+)?\}|</?[a-zA-Z]+(?:=[^>\s]+)?>|%[sdif]|\\n|\\t)"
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


DEFAULT_VERIFY_PROMPT = (
    "You are a strict game localization QA reviewer. "
    "Compare each {target_lang} translation against its {source_lang} source string. "
    "Flag ONLY entries that have real problems: wrong meaning, untranslated text that should be translated, "
    "garbled/nonsensical phrasing, or broken formatting placeholders/tags "
    "({{0}}, <color=...>, </color>, \\n, %s). "
    "Do NOT flag acceptable stylistic variations or proper nouns/game terms.\n"
    "Return ONLY a JSON object mapping ONLY the problematic keys to "
    '{{"reason": "<short reason>", "suggestion": "<corrected translation>"}}. '
    "If every entry in the batch is accurate and natural, return an empty JSON object {{}}."
)


@dataclass
class KeyUsageContext:
    variable: Optional[str] = None
    usages: List[str] = field(default_factory=list)

    def format_hint(self) -> str:
        parts: List[str] = []
        if self.variable:
            parts.append(f"C# var: {self.variable}")
        if self.usages:
            parts.append("usage: " + " | ".join(self.usages[:2]))
        return "; ".join(parts)


CSHARP_BINDING_RE = re.compile(
    r"\b([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(?:[A-Za-z0-9_.]*Localize)\s*\([^;]*?\$?([a-zA-Z0-9_]+)"
)


def extract_code_window(
    lines: Sequence[str],
    lineno_1based: int,
    before: int = 3,
    after: int = 4,
    max_chars: int = 450,
) -> str:
    """Return a compact multi-line snippet around lineno_1based showing surrounding string assembly."""
    idx = lineno_1based - 1
    start = max(0, idx - before)
    end = min(len(lines), idx + after + 1)
    window = [l.rstrip() for l in lines[start:end] if l.strip()]
    snippet = "\n".join(window)
    if len(snippet) > max_chars:
        snippet = snippet[:max_chars].rstrip() + " ..."
    return snippet


def index_csharp_key_usage(
    root: Path,
    keys: Sequence[str],
    max_usages: int = 2,
) -> Dict[str, KeyUsageContext]:
    """
    Scan C# files under `root/src` (or `root`) to map each translation key to:
      - its bound C# variable name (e.g. `EditMenu = SafeLocalize("$valheim_vehicles_...")`)
      - up to `max_usages` concise code snippets showing how the key or variable is used.
    """
    key_set = set(keys)
    # Also support keys that already start with '$'
    normalized_to_key: Dict[str, str] = {}
    for k in key_set:
        normalized_to_key[k] = k
        if k.startswith("$"):
            normalized_to_key[k[1:]] = k

    contexts: Dict[str, KeyUsageContext] = {k: KeyUsageContext() for k in key_set}
    scan_root = root / "src" if (root / "src").is_dir() else root

    cs_files: List[Path] = []
    for dirpath, dirnames, filenames in os.walk(scan_root):
        dirnames[:] = [d for d in dirnames if d not in IGNORED_DIR_NAMES]
        for fname in filenames:
            if fname.endswith(".cs"):
                cs_files.append(Path(dirpath) / fname)

    var_to_keys: Dict[str, List[str]] = {}
    file_lines_cache: List[Tuple[str, List[str]]] = []

    for cs_path in cs_files:
        try:
            text = cs_path.read_text(encoding="utf-8-sig", errors="ignore")
        except OSError:
            continue
        rel = cs_path.relative_to(root).as_posix()
        lines = text.splitlines()
        file_lines_cache.append((rel, lines))

        for lineno, line in enumerate(lines, start=1):
            m = CSHARP_BINDING_RE.search(line)
            if m:
                var_name, raw_key = m.group(1), m.group(2)
                matched_key = normalized_to_key.get(raw_key)
                if matched_key:
                    contexts[matched_key].variable = var_name
                    var_to_keys.setdefault(var_name, []).append(matched_key)
                    continue

            # Direct string reference to a translation key in C#
            if "$" in line or "Localize" in line or '"' in line:
                for token in re.findall(r'["\']\$?([a-zA-Z0-9_]+)["\']', line):
                    matched_key = normalized_to_key.get(token)
                    if matched_key and len(contexts[matched_key].usages) < max_usages:
                        snippet = extract_code_window(lines, lineno)
                        entry = f"{rel}:{lineno}\n{snippet}"
                        if entry not in contexts[matched_key].usages:
                            contexts[matched_key].usages.append(entry)

    # Second pass: find usages of bound C# variables (e.g. ModTranslations.EditMenu)
    if var_to_keys:
        var_pattern = re.compile(
            r"\b(" + "|".join(re.escape(v) for v in var_to_keys) + r")\b"
        )
        for rel, lines in file_lines_cache:
            if "ModTranslations." in rel:
                continue
            for lineno, line in enumerate(lines, start=1):
                for m in var_pattern.finditer(line):
                    var_name = m.group(1)
                    snippet = extract_code_window(lines, lineno)
                    entry = f"{rel}:{lineno}\n{snippet}"
                    for k in var_to_keys[var_name]:
                        if len(contexts[k].usages) < max_usages and entry not in contexts[k].usages:
                            contexts[k].usages.append(entry)

    return contexts


@dataclass
class FileAudit:
    source_path: Path
    target_path: Path
    language: str
    missing_keys: List[str] = field(default_factory=list)
    extra_keys: List[str] = field(default_factory=list)
    empty_keys: List[str] = field(default_factory=list)
    token_mismatches: Dict[str, Tuple[List[str], List[str]]] = field(default_factory=dict)
    order_mismatch: bool = False

    @property
    def is_aligned(self) -> bool:
        return not (
            self.missing_keys
            or self.extra_keys
            or self.empty_keys
            or self.token_mismatches
            or self.order_mismatch
        )

    @property
    def needs_translation(self) -> List[str]:
        seen = set()
        result: List[str] = []
        for k in self.missing_keys + self.empty_keys:
            if k not in seen:
                seen.add(k)
                result.append(k)
        return result


def extract_tokens(text: str) -> List[str]:
    """Extract sorted formatting tokens/tags that must survive translation."""
    return sorted(TOKEN_PATTERN.findall(text))


def load_json_dict(path: Path) -> Dict[str, str]:
    try:
        with path.open("r", encoding="utf-8-sig") as f:
            data = json.load(f)
    except json.JSONDecodeError as exc:
        raise ValueError(
            f"Invalid JSON in {path} (line {exc.lineno}, col {exc.colno}): {exc.msg}"
        ) from exc
    if not isinstance(data, dict):
        raise ValueError(f"Expected JSON object in {path}, got {type(data).__name__}")
    return {str(k): "" if v is None else str(v) for k, v in data.items()}


def save_json_dict(path: Path, data: Dict[str, str]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    content = json.dumps(data, ensure_ascii=False, indent=2) + "\n"
    tmp_path = path.with_name(f"{path.name}.{os.getpid()}.tmp")
    last_err: Optional[OSError] = None
    for attempt in range(5):
        try:
            with tmp_path.open("w", encoding="utf-8", newline="\n") as f:
                f.write(content)
            os.replace(tmp_path, path)
            return
        except OSError as exc:
            last_err = exc
            time.sleep(0.05 * (attempt + 1))
        finally:
            if tmp_path.exists():
                try:
                    tmp_path.unlink()
                except OSError:
                    pass
    if last_err is not None:
        raise last_err


def discover_translation_sets(
    root: Path,
    source_lang: str = "English",
    extra_languages: Optional[Sequence[str]] = None,
) -> List[Tuple[Path, List[Tuple[str, Path]]]]:
    """
    Find all `Translations/<source_lang>/*.json` files under `root` and pair each
    with its sibling language JSON files.
    """
    results: List[Tuple[Path, List[Tuple[str, Path]]]] = []
    extra_langs = [lang.strip() for lang in (extra_languages or []) if lang.strip()]

    for dirpath, dirnames, filenames in os.walk(root):
        dirnames[:] = sorted(d for d in dirnames if d not in IGNORED_DIR_NAMES)
        current = Path(dirpath)
        if current.name != source_lang or current.parent.name != "Translations":
            continue

        translations_dir = current.parent
        json_files = sorted(f for f in filenames if f.lower().endswith(".json"))
        for filename in json_files:
            source_path = current / filename
            targets: Dict[str, Path] = {}

            for sibling in sorted(translations_dir.iterdir()):
                if sibling.is_dir() and sibling.name != source_lang:
                    targets[sibling.name] = sibling / filename

            for lang in extra_langs:
                if lang != source_lang and lang not in targets:
                    targets[lang] = translations_dir / lang / filename

            results.append((source_path, sorted(targets.items(), key=lambda kv: kv[0])))

    return results


def audit_translation(
    source_data: Dict[str, str],
    target_data: Dict[str, str],
    source_path: Path,
    target_path: Path,
    language: str,
) -> FileAudit:
    audit = FileAudit(
        source_path=source_path,
        target_path=target_path,
        language=language,
    )

    source_keys = list(source_data.keys())
    target_keys = list(target_data.keys())
    source_key_set = set(source_keys)
    target_key_set = set(target_keys)

    audit.missing_keys = [k for k in source_keys if k not in target_key_set]
    audit.extra_keys = [k for k in target_keys if k not in source_key_set]

    for k in source_keys:
        if k not in target_key_set:
            continue
        src_val = source_data[k]
        tgt_val = target_data[k]
        if src_val.strip() and not tgt_val.strip():
            audit.empty_keys.append(k)
            continue
        src_tokens = extract_tokens(src_val)
        tgt_tokens = extract_tokens(tgt_val)
        if src_tokens != tgt_tokens:
            audit.token_mismatches[k] = (src_tokens, tgt_tokens)

    common_in_source_order = [k for k in source_keys if k in target_key_set]
    common_in_target_order = [k for k in target_keys if k in source_key_set]
    audit.order_mismatch = common_in_source_order != common_in_target_order

    return audit


def align_dictionary(
    source_data: Dict[str, str],
    target_data: Dict[str, str],
    prune: bool = True,
) -> Dict[str, str]:
    """Return a new dict ordered like source_data, optionally pruning extra keys."""
    aligned: Dict[str, str] = {}
    for k in source_data:
        if k in target_data:
            aligned[k] = target_data[k]
    if not prune:
        for k, v in target_data.items():
            if k not in aligned:
                aligned[k] = v
    return aligned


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


def detect_gpu_vram_bytes() -> Optional[int]:
    """
    Best-effort cross-platform detection of dedicated GPU VRAM (in bytes).
    Returns None if no supported GPU query tool is available.
    """
    # NVIDIA GPUs (Windows & Linux)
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
                return max(mib_values) * 1024 * 1024
    except (OSError, subprocess.SubprocessError):
        pass

    # macOS Apple Silicon unified memory (~75% usable by Metal)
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
    """
    Select the best available Ollama model that fits 100% in GPU VRAM.
    - If requested_model is provided, use it directly.
    - If available_vram_bytes is known, prefer models whose size <= VRAM * headroom_ratio
      (leaving room for KV cache and OS/display overhead) to avoid CPU offload.
    - Within the eligible set, pick the highest-ranked tier, falling back to the first match.
    """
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
        # Match tag variants like `qwen2.5:7b-instruct`
        for installed_lower, original in lower_map.items():
            if installed_lower.startswith(tier_lower):
                return original

    return candidates[0][0]


def translate_batch_ollama(
    batch: Dict[str, str],
    source_lang: str,
    target_lang: str,
    model: str,
    ollama_url: str,
    timeout: float = 120.0,
    stats_out: Optional[Dict[str, float]] = None,
    key_contexts: Optional[Dict[str, KeyUsageContext]] = None,
) -> Dict[str, str]:
    url = f"{ollama_url.rstrip('/')}/api/chat"
    system_prompt = DEFAULT_SYSTEM_PROMPT.format(
        source_lang=source_lang,
        target_lang=target_lang,
    )
    user_payload: str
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
        "options": {"temperature": 0.1},
        "messages": [
            {"role": "system", "content": system_prompt},
            {
                "role": "user",
                "content": user_payload,
            },
        ],
    }
    data = json.dumps(body).encode("utf-8")
    req = urllib.request.Request(
        url,
        data=data,
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        payload = json.loads(resp.read().decode("utf-8"))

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
    timeout: float = 120.0,
) -> Dict[str, Dict[str, str]]:
    url = f"{ollama_url.rstrip('/')}/api/chat"
    system_prompt = DEFAULT_VERIFY_PROMPT.format(
        source_lang=source_lang,
        target_lang=target_lang,
    )
    body = {
        "model": model,
        "stream": False,
        "format": "json",
        "options": {"temperature": 0.1},
        "messages": [
            {"role": "system", "content": system_prompt},
            {
                "role": "user",
                "content": json.dumps(batch, ensure_ascii=False, indent=2),
            },
        ],
    }
    data = json.dumps(body).encode("utf-8")
    req = urllib.request.Request(
        url,
        data=data,
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        payload = json.loads(resp.read().decode("utf-8"))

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
        if reason or suggestion:
            issues[k] = {"reason": reason, "suggestion": suggestion}
    return issues


def verify_translations_with_ollama(
    source_data: Dict[str, str],
    target_data: Dict[str, str],
    source_lang: str,
    target_lang: str,
    model: str,
    ollama_url: str,
    batch_size: int = 20,
    key_contexts: Optional[Dict[str, KeyUsageContext]] = None,
) -> Dict[str, Dict[str, str]]:
    """Run an LLM semantic QA pass comparing target_data against source_data."""
    pairs: Dict[str, Dict[str, str]] = {}
    for k in source_data:
        if k in target_data and target_data[k].strip():
            entry: Dict[str, str] = {"source": source_data[k], "translation": target_data[k]}
            if key_contexts and k in key_contexts:
                hint = key_contexts[k].format_hint()
                if hint:
                    entry["code_context"] = hint
            pairs[k] = entry
    all_issues: Dict[str, Dict[str, str]] = {}
    keys = list(pairs.keys())
    batches = [keys[i : i + batch_size] for i in range(0, len(keys), batch_size)]

    for idx, batch_keys in enumerate(batches, start=1):
        print(f"  verify batch {idx}/{len(batches)} ({len(batch_keys)} keys)...", flush=True)
        batch = {k: pairs[k] for k in batch_keys}
        try:
            issues = verify_batch_ollama(
                batch=batch,
                source_lang=source_lang,
                target_lang=target_lang,
                model=model,
                ollama_url=ollama_url,
            )
            all_issues.update(issues)
        except (urllib.error.URLError, ValueError, json.JSONDecodeError) as exc:
            print(f"  [warn] Ollama verify batch {idx} failed: {exc}", file=sys.stderr)

    return all_issues


def chunk_dict(items: Dict[str, str], batch_size: int) -> Iterable[Dict[str, str]]:
    keys = list(items.keys())
    for i in range(0, len(keys), batch_size):
        chunk_keys = keys[i : i + batch_size]
        yield {k: items[k] for k in chunk_keys}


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
) -> Tuple[Dict[str, str], List[str]]:
    """
    Translate missing_map in batches, validating formatting tokens and retrying
    any dropped or invalid keys up to max_retries times.
    If on_batch_done is provided, it is called after each batch with the newly
    accepted keys so callers can flush progress incrementally to disk.
    """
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
                        stats_out=stats,
                        key_contexts=key_contexts,
                    )
                except (urllib.error.URLError, ValueError, json.JSONDecodeError) as exc:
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


def build_export_payload(
    audits: Sequence[Tuple[Dict[str, str], FileAudit]],
    root: Path,
) -> Dict[str, Dict[str, str]]:
    """Build a relative-path keyed JSON map of missing/empty entries for manual/agent fill."""
    payload: Dict[str, Dict[str, str]] = {}
    for source_data, audit in audits:
        keys = audit.needs_translation
        if not keys:
            continue
        rel = audit.target_path.relative_to(root).as_posix()
        payload[rel] = {k: source_data[k] for k in keys}
    return payload


REPORT_MARKER = "<!-- valheim-mods-translations-audit -->"

ANSI_RESET = "\033[0m"
ANSI_RED = "\033[31m"
ANSI_GREEN = "\033[32m"
ANSI_YELLOW = "\033[33m"
ANSI_CYAN = "\033[36m"
ANSI_MAGENTA = "\033[35m"
ANSI_DIM = "\033[2m"


def use_color(stream=None) -> bool:
    if os.environ.get("NO_COLOR"):
        return False
    if os.environ.get("FORCE_COLOR"):
        return True
    target = stream if stream is not None else sys.stdout
    return hasattr(target, "isatty") and target.isatty()


def colorize(text: str, code: str, stream=None) -> str:
    if not use_color(stream):
        return text
    return f"{code}{text}{ANSI_RESET}"


class BatchSpinner:
    """Single-line TTY progress loader that updates in place without spamming scrollback."""

    FRAMES = ("|", "/", "-", "\\")

    def __init__(self, enabled: bool) -> None:
        self.enabled = enabled
        self._stop = threading.Event()
        self._lock = threading.Lock()
        self._message = ""
        self._started_at = time.monotonic()
        self._thread: Optional[threading.Thread] = None

    def start(self, message: str) -> None:
        if not self.enabled:
            return
        self._message = message
        self._started_at = time.monotonic()
        self._stop.clear()
        self._thread = threading.Thread(target=self._run, daemon=True)
        self._thread.start()

    def update(self, message: str) -> None:
        with self._lock:
            self._message = message

    def _run(self) -> None:
        i = 0
        while not self._stop.is_set():
            with self._lock:
                msg = self._message
            elapsed = time.monotonic() - self._started_at
            frame = colorize(self.FRAMES[i % len(self.FRAMES)], ANSI_CYAN)
            timer = colorize(f"{elapsed:.1f}s", ANSI_DIM)
            sys.stdout.write(f"\r\033[2K  {frame} {msg} {timer}")
            sys.stdout.flush()
            i += 1
            self._stop.wait(0.1)

    def stop(self, final_line: Optional[str] = None) -> None:
        if not self.enabled:
            if final_line:
                print(final_line, flush=True)
            return
        self._stop.set()
        if self._thread is not None:
            self._thread.join(timeout=0.5)
        sys.stdout.write("\r\033[2K")
        if final_line:
            sys.stdout.write(final_line + "\n")
        sys.stdout.flush()


def build_markdown_report(
    audits: Sequence[FileAudit],
    root: Path,
    unused_in_csharp: Optional[Sequence[str]] = None,
) -> str:
    """Build a GitHub PR comment markdown report with a stable HTML marker."""
    desynced = [a for a in audits if not a.is_aligned]
    lines: List[str] = [REPORT_MARKER]
    if not desynced:
        lines.append("### :white_check_mark: Translations Aligned")
        lines.append("")
        lines.append("All mod translation files are aligned with the `English` source of truth.")
    else:
        lines.append("### :warning: Mod Translations Out of Sync")
        lines.append("")
        lines.append("The following translation files are not aligned with `English`:")
        lines.append("")
        lines.append("| File | Missing | Extra (Prune) | Empty | Token Mismatch | Order |")
        lines.append("| :--- | :---: | :---: | :---: | :---: | :---: |")
        for a in desynced:
            rel = a.target_path.relative_to(root).as_posix()
            order_str = "drift" if a.order_mismatch else "ok"
            lines.append(
                f"| `{rel}` | {len(a.missing_keys)} | {len(a.extra_keys)} | "
                f"{len(a.empty_keys)} | {len(a.token_mismatches)} | {order_str} |"
            )

        orphaned_by_file = [
            (a.target_path.relative_to(root).as_posix(), a.extra_keys)
            for a in desynced
            if a.extra_keys
        ]
        if orphaned_by_file:
            lines.extend(
                [
                    "",
                    "<details>",
                    "<summary>:warning: Orphaned translation keys (removed from English, will be pruned)</summary>",
                    "",
                ]
            )
            for rel, keys in orphaned_by_file:
                lines.append(f"- **`{rel}`**: " + ", ".join(f"`{k}`" for k in keys))
            lines.extend(["", "</details>"])

        lines.extend(
            [
                "",
                "#### How to fix locally",
                "```powershell",
                "# Inspect all missing/extra keys:",
                r".\mod.ps1 translations --verbose",
                "",
                "# Prune stale keys, align order, and translate missing keys via local Ollama:",
                r".\mod.ps1 translations --fix",
                "",
                "# Or fix a single language:",
                r".\mod.ps1 translations --only French --fix",
                "```",
                "*(On Linux/macOS, run `python3 scripts/sync-translations.py --fix`.)*",
            ]
        )

    if unused_in_csharp:
        lines.extend(
            [
                "",
                "<details>",
                f"<summary>:information_source: Warning: {len(unused_in_csharp)} English key(s) have no C# reference (non-blocking; may be Unity prefab/UI-only or orphaned)</summary>",
                "",
                ", ".join(f"`{k}`" for k in unused_in_csharp),
                "",
                "</details>",
            ]
        )

    return "\n".join(lines) + "\n"


def print_audit_report(
    audits: Sequence[FileAudit],
    root: Path,
    verbose: bool = False,
) -> None:
    for audit in audits:
        rel = audit.target_path.relative_to(root).as_posix()
        if audit.is_aligned:
            tag = colorize("[OK]  ", ANSI_GREEN)
            print(f"{tag} {rel}")
            continue
        parts: List[str] = []
        if audit.missing_keys:
            parts.append(colorize(f"missing={len(audit.missing_keys)}", ANSI_YELLOW))
        if audit.extra_keys:
            parts.append(colorize(f"extra={len(audit.extra_keys)}", ANSI_RED))
        if audit.empty_keys:
            parts.append(colorize(f"empty={len(audit.empty_keys)}", ANSI_MAGENTA))
        if audit.token_mismatches:
            parts.append(colorize(f"token_mismatch={len(audit.token_mismatches)}", ANSI_RED))
        if audit.order_mismatch:
            parts.append(colorize("order_drift", ANSI_CYAN))
        tag = colorize("[DIFF]", ANSI_YELLOW)
        print(f"{tag} {rel} ({', '.join(parts)})")
        if verbose:
            for k in audit.missing_keys:
                print(f"  {colorize('+ missing:', ANSI_YELLOW)} {k}")
            for k in audit.extra_keys:
                print(f"  {colorize('- extra:  ', ANSI_RED)} {k}")
            for k in audit.empty_keys:
                print(f"  {colorize('~ empty:  ', ANSI_MAGENTA)} {k}")
            for k, (expected, actual) in audit.token_mismatches.items():
                print(f"  {colorize('! tokens: ', ANSI_RED)} {k} (expected={expected}, actual={actual})")


def parse_args(argv: Optional[Sequence[str]] = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="Audit and align mod translation JSON files against the source language."
    )
    parser.add_argument(
        "--root",
        type=Path,
        default=Path.cwd(),
        help="Repository root directory to scan (default: current directory).",
    )
    parser.add_argument(
        "--source-lang",
        default="English",
        help="Source-of-truth language folder name (default: English).",
    )
    parser.add_argument(
        "--only",
        "--lang",
        dest="only_languages",
        default="",
        help="Only audit/fix the specified comma-separated language(s) (e.g. --only Ukrainian or --only French,German).",
    )
    parser.add_argument(
        "--languages",
        default="",
        help="Optional comma-separated target languages to scaffold/ensure across all mods.",
    )
    parser.add_argument(
        "--fix",
        action="store_true",
        help="Prune extra keys, align key order, and translate missing keys via Ollama.",
    )
    parser.add_argument(
        "--verify",
        action="store_true",
        help="Run an Ollama semantic QA pass comparing translations against English (combine with --fix to auto-apply valid suggestions).",
    )
    parser.add_argument(
        "--prune-only",
        action="store_true",
        help="Prune extra keys and align key order without calling Ollama.",
    )
    parser.add_argument(
        "--no-prune",
        action="store_true",
        help="Keep extra keys that are no longer in the source language.",
    )
    parser.add_argument(
        "--model",
        default=None,
        help="Explicit Ollama model name (default: auto-select best installed tier).",
    )
    parser.add_argument(
        "--ollama-url",
        default=os.environ.get("OLLAMA_HOST", "http://localhost:11434"),
        help="Ollama base URL (default: http://localhost:11434 or $OLLAMA_HOST).",
    )
    parser.add_argument(
        "--batch-size",
        type=int,
        default=20,
        help="Keys per Ollama request (default: 20).",
    )
    parser.add_argument(
        "--export-missing",
        type=Path,
        default=None,
        help="Write missing/empty keys to a JSON file for external/agent translation.",
    )
    parser.add_argument(
        "--import-file",
        type=Path,
        default=None,
        help="Merge translations from an exported JSON file, prune, and align.",
    )
    parser.add_argument(
        "--markdown-report",
        type=Path,
        default=None,
        help="Write a Markdown audit summary (for CI/PR comments) to the given file path.",
    )
    parser.add_argument(
        "--context",
        action="store_true",
        help="Show C# variable bindings and code usage snippets (or unused status) for each translation key.",
    )
    parser.add_argument(
        "-v",
        "--verbose",
        action="store_true",
        help="Print every missing, extra (to be pruned), empty, and token-mismatched key.",
    )
    return parser.parse_args(argv)


def main(argv: Optional[Sequence[str]] = None) -> int:
    args = parse_args(argv)
    root = args.root.resolve()
    extra_langs = [x.strip() for x in args.languages.split(",") if x.strip()]
    prune = not args.no_prune

    sets = discover_translation_sets(root, args.source_lang, extra_langs)
    if not sets:
        print(f"No Translations/{args.source_lang}/*.json files found under {root}")
        return 0

    only_set = {x.strip().lower() for x in args.only_languages.split(",") if x.strip()}
    if only_set:
        sets = [
            (src, [(lang, path) for lang, path in targets if lang.lower() in only_set])
            for src, targets in sets
        ]

    all_audits: List[Tuple[Dict[str, str], Dict[str, str], FileAudit]] = []
    parse_errors: List[str] = []
    for source_path, targets in sets:
        try:
            source_data = load_json_dict(source_path)
        except ValueError as exc:
            parse_errors.append(str(exc))
            continue
        for lang, target_path in targets:
            try:
                target_data = load_json_dict(target_path) if target_path.exists() else {}
            except ValueError as exc:
                parse_errors.append(str(exc))
                continue
            audit = audit_translation(source_data, target_data, source_path, target_path, lang)
            all_audits.append((source_data, target_data, audit))

    if parse_errors:
        for err in parse_errors:
            print(f"[ERROR] {err}", file=sys.stderr)
        return 1

    if args.export_missing:
        payload = build_export_payload([(s, a) for s, _, a in all_audits], root)
        args.export_missing.parent.mkdir(parents=True, exist_ok=True)
        args.export_missing.write_text(
            json.dumps(payload, ensure_ascii=False, indent=2) + "\n",
            encoding="utf-8",
        )
        print(f"Exported missing keys for {len(payload)} file(s) to {args.export_missing}")
        return 0

    if args.import_file:
        imported = json.loads(args.import_file.read_text(encoding="utf-8-sig"))
        for source_data, target_data, audit in all_audits:
            rel = audit.target_path.relative_to(root).as_posix()
            updates = imported.get(rel, {})
            if isinstance(updates, dict):
                for k, v in updates.items():
                    if k in source_data and isinstance(v, str) and v.strip():
                        if extract_tokens(source_data[k]) == extract_tokens(v):
                            target_data[k] = v
                        else:
                            print(
                                f"  [warn] Skipped {rel}:{k} due to token mismatch",
                                file=sys.stderr,
                            )
            aligned = align_dictionary(source_data, target_data, prune=prune)
            save_json_dict(audit.target_path, aligned)
        print("Imported translations and aligned files.")
        return 0

    if args.context and not (args.fix or args.prune_only or args.verify):
        all_keys: List[str] = []
        seen_keys = set()
        for source_data, _, _ in all_audits:
            for k in source_data:
                if k not in seen_keys:
                    seen_keys.add(k)
                    all_keys.append(k)
        contexts = index_csharp_key_usage(root, all_keys)
        for k in all_keys:
            ctx = contexts.get(k)
            if ctx and (ctx.variable or ctx.usages):
                var_str = colorize(ctx.variable, ANSI_CYAN) if ctx.variable else colorize("(direct)", ANSI_DIM)
                print(f"{colorize(k, ANSI_GREEN)} -> {var_str}")
                for u in ctx.usages:
                    for uline in u.splitlines():
                        print(f"  {colorize(uline, ANSI_DIM)}")
            else:
                print(f"{colorize(k, ANSI_YELLOW)} -> {colorize('[unused in C#]', ANSI_RED)}")
        return 0

    if args.prune_only or args.fix or args.verify:
        model: Optional[str] = None
        any_failed = False

        needs_ollama = args.verify or (args.fix and any(a.needs_translation for _, _, a in all_audits))
        if needs_ollama:
            try:
                installed = list_ollama_models(args.ollama_url)
                vram_bytes = detect_gpu_vram_bytes()
                model = select_ollama_model(
                    installed,
                    requested_model=args.model,
                    available_vram_bytes=vram_bytes,
                )
                if vram_bytes:
                    vram_gb = vram_bytes / (1024 ** 3)
                    print(f"Using Ollama model: {model} (detected GPU VRAM: {vram_gb:.1f} GB)")
                else:
                    print(f"Using Ollama model: {model}")
            except Exception as exc:
                print(
                    f"[error] Could not connect to Ollama at {args.ollama_url}: {exc}\n"
                    "Tip: start Ollama or use --export-missing / --import-file.",
                    file=sys.stderr,
                )
                return 2

        for source_data, target_data, audit in all_audits:
            rel = audit.target_path.relative_to(root).as_posix()
            if args.fix and audit.needs_translation and model:
                missing_map = {k: source_data[k] for k in audit.needs_translation}
                key_contexts = index_csharp_key_usage(root, list(missing_map.keys()))
                print(f"Translating {len(missing_map)} key(s) for {rel}...")

                def flush_batch(
                    batch_updates: Dict[str, str],
                    _src: Dict[str, str] = source_data,
                    _tgt: Dict[str, str] = target_data,
                    _path: Path = audit.target_path,
                ) -> None:
                    _tgt.update(batch_updates)
                    save_json_dict(_path, align_dictionary(_src, _tgt, prune=prune))

                translated, failed = translate_keys_with_validation(
                    missing_map=missing_map,
                    source_lang=args.source_lang,
                    target_lang=audit.language,
                    model=model,
                    ollama_url=args.ollama_url,
                    batch_size=args.batch_size,
                    on_batch_done=flush_batch,
                    verbose=args.verbose,
                    key_contexts=key_contexts,
                )
                target_data.update(translated)
                if failed:
                    any_failed = True
                    print(
                        f"  [warn] {len(failed)} key(s) failed validation for {rel}: {', '.join(failed[:5])}",
                        file=sys.stderr,
                    )

            if args.verify and model:
                verify_contexts = index_csharp_key_usage(root, list(source_data.keys()))
                print(f"Verifying translations for {rel}...")
                issues = verify_translations_with_ollama(
                    source_data=source_data,
                    target_data=target_data,
                    source_lang=args.source_lang,
                    target_lang=audit.language,
                    model=model,
                    ollama_url=args.ollama_url,
                    batch_size=args.batch_size,
                    key_contexts=verify_contexts,
                )
                if not issues:
                    print(f"{colorize('[QA OK]', ANSI_GREEN)} {rel}")
                else:
                    print(f"{colorize('[QA]  ', ANSI_YELLOW)} {rel} ({len(issues)} issue(s))")
                    applied = 0
                    for k, info in issues.items():
                        reason = info.get("reason", "")
                        suggestion = info.get("suggestion", "")
                        print(f"  ? {k}: {reason}")
                        if args.verbose:
                            print(f"      EN:  {source_data[k]}")
                            print(f"      CUR: {target_data.get(k, '')}")
                        if suggestion:
                            print(f"      ->   {suggestion}")
                            if args.fix and extract_tokens(source_data[k]) == extract_tokens(suggestion):
                                target_data[k] = suggestion
                                applied += 1
                    if args.fix and applied:
                        print(f"  Applied {applied} verified suggestion(s) to {rel}")
                    elif not args.fix:
                        any_failed = True

            if args.prune_only or args.fix:
                aligned = align_dictionary(source_data, target_data, prune=prune)
                if aligned != target_data or not audit.target_path.exists():
                    save_json_dict(audit.target_path, aligned)
                    print(f"{colorize('[SYNC]', ANSI_CYAN)} {rel}")

        return 1 if any_failed else 0

    # Default: audit / check mode
    audits_only = [a for _, _, a in all_audits]
    print_audit_report(audits_only, root, verbose=args.verbose)
    if args.markdown_report:
        all_source_keys: List[str] = []
        seen_source_keys = set()
        for source_data, _, _ in all_audits:
            for k in source_data:
                if k not in seen_source_keys:
                    seen_source_keys.add(k)
                    all_source_keys.append(k)
        cs_contexts = index_csharp_key_usage(root, all_source_keys)
        unused_keys = [
            k
            for k in all_source_keys
            if not (cs_contexts[k].variable or cs_contexts[k].usages)
        ]
        args.markdown_report.parent.mkdir(parents=True, exist_ok=True)
        args.markdown_report.write_text(
            build_markdown_report(audits_only, root, unused_in_csharp=unused_keys),
            encoding="utf-8",
        )
    return 0 if all(a.is_aligned for a in audits_only) else 1


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except KeyboardInterrupt:
        print("\n[ABORT] Interrupted by user.", file=sys.stderr)
        raise SystemExit(130)
