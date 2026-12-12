"""C# translation key binding and multi-line usage snippet indexer."""

from __future__ import annotations

import os
import re
from dataclasses import dataclass, field
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Tuple

IGNORED_DIR_NAMES = frozenset(
    {
        ".git",
        "bin",
        "obj",
        "Library",
        "Temp",
        "node_modules",
        "__pycache__",
        ".venv",
        "venv",
        "mod-releases",
    }
)

CSHARP_BINDING_RE = re.compile(
    r"\b([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(?:[A-Za-z0-9_.]*Localize)\s*\([^;]*?\$?([a-zA-Z0-9_]+)"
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
      - up to `max_usages` multi-line code snippets showing how the key or variable is used.
    """
    key_set = set(keys)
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

            if "$" in line or "Localize" in line or '"' in line:
                for token in re.findall(r'["\']\$?([a-zA-Z0-9_]+)["\']', line):
                    matched_key = normalized_to_key.get(token)
                    if matched_key and len(contexts[matched_key].usages) < max_usages:
                        snippet = extract_code_window(lines, lineno)
                        entry = f"{rel}:{lineno}\n{snippet}"
                        if entry not in contexts[matched_key].usages:
                            contexts[matched_key].usages.append(entry)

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
