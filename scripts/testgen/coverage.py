"""Run dotnet test with coverlet and parse Cobertura line coverage for one file."""
from __future__ import annotations

import os
import shutil
import subprocess
import xml.etree.ElementTree as ET
from dataclasses import dataclass, field
from pathlib import Path
from typing import List, Optional, Tuple

from .config import Config, REPO_ROOT


@dataclass
class TestRun:
    ok_build: bool
    output: str
    coverage: Optional[float] = None
    uncovered: List[int] = field(default_factory=list)
    failed_tests: bool = False


def run_tests(cfg: Config) -> TestRun:
    if cfg.results_dir.exists():
        shutil.rmtree(cfg.results_dir, ignore_errors=True)
    managed = (REPO_ROOT / "libs").as_posix()
    cmd = ["dotnet", "test", str(cfg.test_project), "--nologo", "-m:1",
           f"-p:SolutionDir={REPO_ROOT.as_posix()}/", f"-p:BepInExPath={managed}",
           f"-p:ManagedDataPath={managed}", "-p:DebugType=portable",
           "--collect:XPlat Code Coverage", "--results-directory", str(cfg.results_dir)]
    settings = REPO_ROOT / "tests" / "coverlet.runsettings"
    if settings.exists():
        cmd += ["--settings", str(settings)]
    env = {**os.environ, "VALHEIM_MANAGED_DATA_PATH": managed.replace("/", os.sep)}
    proc = subprocess.run(cmd, capture_output=True, text=True, cwd=REPO_ROOT, env=env)
    out = (proc.stdout or "") + (proc.stderr or "")
    ok_build = " error CS" not in out and "Build FAILED" not in out and "error :" not in out and "error MSB" not in out
    run = TestRun(ok_build=ok_build, output=out, failed_tests=proc.returncode != 0 and ok_build)
    reports = sorted(cfg.results_dir.rglob("coverage.cobertura.xml"))
    if reports:
        run.coverage, run.uncovered = file_coverage(reports, cfg.source_file)
    return run


def file_coverage(reports: List[Path], source: Path) -> Tuple[Optional[float], List[int]]:
    """Merge line hits across reports/classes for the file; return (percent, uncovered lines)."""
    target = source.resolve().as_posix().lower()
    hits: dict[int, int] = {}
    for rep in reports:
        for cls in ET.parse(rep).getroot().iter("class"):
            fn = (cls.get("filename") or "").replace("\\", "/").lower()
            if not fn or not (target.endswith(fn) or fn.endswith(target.split("/src/")[-1])):
                continue
            for ln in cls.iter("line"):
                n, h = int(ln.get("number")), int(ln.get("hits"))
                hits[n] = max(hits.get(n, 0), h)
    if not hits:
        return None, []
    unc = sorted(n for n, h in hits.items() if h == 0)
    return 100.0 * (len(hits) - len(unc)) / len(hits), unc




def executable_lines(source: Path) -> List[int]:
    """Heuristic list of code lines, used when a file is absent from the coverage report (0% / uninstrumented)."""
    out, in_block = [], False
    for n, raw in enumerate(source.read_text(encoding="utf-8-sig", errors="replace").splitlines(), 1):
        s = raw.strip()
        if in_block:
            in_block = "*/" not in s
            continue
        if s.startswith("/*"):
            in_block = "*/" not in s
            continue
        if not s or s.startswith(("//", "#", "using ", "namespace ", "[")) or s in {"{", "}", "};", "});"}:
            continue
        out.append(n)
    return out
