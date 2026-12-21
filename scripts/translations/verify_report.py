"""Persisted `--verify` feedback (per translation file) consumed by `--fix-verify`."""

from __future__ import annotations

import json
from pathlib import Path
from typing import Dict, Iterable

from .audit import save_json_dict

DEFAULT_VERIFY_FILE = ".tmp-translation-verify.json"

# rel/path/to/lang.json -> key -> {"source", "translation", "reason", "suggestion"}
VerifyReport = Dict[str, Dict[str, Dict[str, str]]]


def load_verify_report(path: Path) -> VerifyReport:
    """Load a verify report; a missing file is an empty report, malformed content raises ValueError."""
    if not path.exists():
        return {}
    try:
        raw = json.loads(path.read_text(encoding="utf-8-sig"))
    except json.JSONDecodeError as exc:
        raise ValueError(f"Invalid verify report {path}: {exc}") from exc
    if not isinstance(raw, dict):
        raise ValueError(f"Invalid verify report {path}: expected a JSON object")
    report: VerifyReport = {}
    for rel, entries in raw.items():
        if not isinstance(entries, dict):
            continue
        clean = {k: v for k, v in entries.items() if isinstance(v, dict)}
        if clean:
            report[rel] = clean
    return report


def build_file_entries(
    source_data: Dict[str, str],
    target_data: Dict[str, str],
    issues: Dict[str, Dict[str, str]],
) -> Dict[str, Dict[str, str]]:
    return {
        k: {
            "source": source_data.get(k, ""),
            "translation": target_data.get(k, ""),
            "reason": info.get("reason", ""),
            "suggestion": info.get("suggestion", ""),
        }
        for k, info in issues.items()
    }


def save_verify_report(path: Path, report: VerifyReport) -> None:
    """Write the report, or delete the file when nothing is left to fix."""
    pruned = {rel: entries for rel, entries in report.items() if entries}
    if pruned:
        save_json_dict(path, pruned)  # type: ignore[arg-type]
    elif path.exists():
        path.unlink()


def remove_keys(report: VerifyReport, rel: str, keys: Iterable[str]) -> None:
    entries = report.get(rel)
    if not entries:
        return
    for k in keys:
        entries.pop(k, None)
    if not entries:
        report.pop(rel, None)
