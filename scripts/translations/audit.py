"""Translation file discovery, JSON I/O, diffing, alignment, and reporting."""

from __future__ import annotations

import json
import os
import re
import time
from dataclasses import dataclass, field
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Tuple

from .context import IGNORED_DIR_NAMES
from .ui import ANSI_CYAN, ANSI_GREEN, ANSI_MAGENTA, ANSI_RED, ANSI_YELLOW, colorize

REPORT_MARKER = "<!-- valheim-mods-translations-audit -->"

TOKEN_PATTERN = re.compile(
    r"(\{\d+(?::[^}]+)?\}|</?[a-zA-Z]+(?:=[^>\s]+)?>|%[sdif]|\\n|\\t)"
)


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
