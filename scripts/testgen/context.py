"""Builds the per-iteration prompt context: source, uncovered code, deps, existing tests, errors."""
from __future__ import annotations

import re
from pathlib import Path
from typing import List

from .config import Config, REPO_ROOT
from .coverage import TestRun

_TYPE_RE = re.compile(r"\b[A-Z][A-Za-z0-9_]{3,}\b")
_DECL_RE = re.compile(r"^\s*(public|internal)\s+(static\s+|sealed\s+|abstract\s+|partial\s+)*"
                      r"(class|struct|interface|enum)\s+(\w+)", re.M)


def read(p: Path) -> str:
    return p.read_text(encoding="utf-8-sig", errors="replace")


def group_ranges(lines: List[int]) -> List[tuple]:
    out: list = []
    for n in lines:
        if out and n - out[-1][1] <= 2:
            out[-1][1] = n
        else:
            out.append([n, n])
    return [tuple(r) for r in out]


def uncovered_snippets(cfg: Config, uncovered: List[int]) -> str:
    src = read(cfg.source_file).splitlines()
    parts = []
    for a, b in group_ranges(uncovered)[: cfg.max_uncovered_snippets]:
        lo, hi = max(1, a - 3), min(len(src), b + 1)
        body = "\n".join(f"{i}: {src[i-1]}" for i in range(lo, hi + 1))
        parts.append(f"// uncovered lines {a}-{b}\n{body}")
    return "\n\n".join(parts)


def find_existing_test(cfg: Config) -> Path | None:
    name = cfg.source_file.stem
    for p in cfg.test_project.rglob(f"{name}Tests.cs"):
        if "obj" not in p.parts and "bin" not in p.parts:
            return p
    return None


def module_folder(cfg: Config) -> str:
    """Derive the matching test subfolder from src/<ModName>/... (falls back to cfg.new_tests_dir)."""
    try:
        rel = cfg.source_file.resolve().relative_to(REPO_ROOT / "src").parts
        if rel:
            return rel[0]
    except ValueError:
        pass
    return cfg.new_tests_dir


def test_file_path(cfg: Config) -> Path:
    return find_existing_test(cfg) or (
        cfg.test_project / module_folder(cfg) / f"{cfg.source_file.stem}Tests.cs")


def test_namespace(cfg: Config) -> str:
    mod = module_folder(cfg)
    return f"ValheimVehicles.Tests.{mod}" if mod else "ValheimVehicles.Tests"


def source_namespace(cfg: Config) -> str:
    """Extract the C# namespace declared in cfg.source_file (if any)."""
    m = re.search(r"^\s*namespace\s+([A-Za-z_][A-Za-z0-9_.]*)", read(cfg.source_file), re.M)
    return m.group(1) if m else ""


def dependency_signatures(cfg: Config, budget: int) -> str:
    """Public declarations of other types referenced by the source file (found under src/)."""
    text = read(cfg.source_file)
    wanted = set(_TYPE_RE.findall(text)) - {cfg.source_file.stem}
    found, used = [], 0
    for p in (REPO_ROOT / "src").rglob("*.cs"):
        if used >= budget or p == cfg.source_file or {"obj", "bin", "Library", "PackageCache", "Packages"} & set(p.parts):
            continue
        body = read(p)
        names = {m.group(4) for m in _DECL_RE.finditer(body)}
        if names & wanted:
            sigs = [l.strip() for l in body.splitlines()
                    if re.match(r"\s*(public|internal)\s", l) and "=" not in l.split("(")[0]]
            chunk = f"// {p.relative_to(REPO_ROOT).as_posix()}\n" + "\n".join(sigs[:60])
            found.append(chunk)
            used += len(chunk)
    return "\n\n".join(found)[:budget]


def build_context(cfg: Config, run: TestRun | None) -> str:
    rel = cfg.source_file.relative_to(REPO_ROOT).as_posix()
    budget = cfg.max_context_chars
    src = read(cfg.source_file)[: budget // 3]
    sections = [f"## Source under test: {rel}\n```csharp\n{src}\n```"]
    existing = find_existing_test(cfg)
    if existing:
        sections.append(f"## Existing test file ({existing.name})\n```csharp\n{read(existing)[: budget // 3]}\n```")
    if run and run.uncovered:
        sections.append(f"## Currently uncovered ({run.coverage:.1f}% covered)\n```\n"
                        f"{uncovered_snippets(cfg, run.uncovered)}\n```")
    if run and not run.ok_build:
        errs = [l for l in run.output.splitlines() if "error CS" in l]
        sections.append("## Compile errors from your last attempt (fix them)\n```\n"
                        + "\n".join(sorted(set(errs))[:20]) + "\n```")
    elif run and run.failed_tests:
        fails = [l for l in run.output.splitlines() if "Failed " in l or "Assert" in l or "Expected" in l]
        sections.append("## Failing tests from your last attempt (fix or remove)\n```\n"
                        + "\n".join(fails[:30]) + "\n```")
    used = sum(map(len, sections))
    deps = dependency_signatures(cfg, max(2000, budget - used))
    if deps:
        sections.append(f"## Signatures of referenced types\n```csharp\n{deps}\n```")
    return "\n\n".join(sections)
