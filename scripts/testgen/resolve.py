"""Step 2: turn a user request (path, directory, or name) into concrete .cs files."""
from __future__ import annotations

import fnmatch
import json
from pathlib import Path
from typing import List

from . import agents
from .config import Config, REPO_ROOT

SKIP = {"obj", "bin", "Library", "PackageCache", "Packages"}


def _cs_under(root: Path) -> List[Path]:
    return [p for p in root.rglob("*.cs") if not SKIP & set(p.parts)]


def _included(p: Path) -> bool:
    cfg = json.loads((REPO_ROOT / "tests" / "test-coverage.json").read_text())
    rel = p.relative_to(REPO_ROOT).as_posix()
    inc = any(fnmatch.fnmatch(rel, g.replace("**/", "*").replace("/**", "/*")) or fnmatch.fnmatch(rel, g)
              for g in cfg["includePatterns"])
    exc = any(fnmatch.fnmatch(rel, g.replace("**/", "*")) for g in cfg["excludePatterns"])
    return inc and not exc


def resolve(cfg: Config, model: str, request: str) -> List[Path]:
    direct = (REPO_ROOT / request) if not Path(request).is_absolute() else Path(request)
    if direct.is_file():
        return [direct.resolve()]
    if direct.is_dir():
        return sorted(p for p in _cs_under(direct) if _included(p))
    stem = request.removesuffix(".cs")
    cands = [p for p in _cs_under(REPO_ROOT / "src") if stem.lower() in p.stem.lower()]
    if len(cands) <= 1:
        return cands
    rels = [p.relative_to(REPO_ROOT).as_posix() for p in cands][:60]
    ans = agents.ask(cfg, model, agents.RESOLVER, {"request": request, "candidates": rels})
    chosen = [REPO_ROOT / r for r in ans.get("files", []) if r in rels]
    return chosen or cands[:1]
