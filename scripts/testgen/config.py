"""Settings shared by all testgen modules. Edit defaults here."""
from __future__ import annotations

import os
from dataclasses import dataclass
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]


@dataclass
class Config:
    source_file: Path
    test_project: Path = REPO_ROOT / "tests" / "ValheimVehicles.Tests"
    new_tests_dir: str = "AiGenerated"
    threshold: float = 95.0
    max_iterations: int = 5
    model: str | None = None
    ollama_url: str = os.environ.get("OLLAMA_HOST", "http://localhost:11434")
    num_ctx: int = 16384        # tokens; raise if VRAM allows
    num_gpu: int = 999          # offload all layers to GPU
    keep_alive: str = "30m"
    temperature: float = 0.2
    request_timeout: float = 600.0
    max_context_chars: int = 40000   # budget for prompt context (~4 chars/token)
    max_uncovered_snippets: int = 25
    dry_run: bool = False       # print prompt, do not call model
    approve: str = "auto"    # auto | user
    attempts_per_section: int = 3
    results_dir: Path = REPO_ROOT / "tests" / ".results-testgen"
    only_gated: bool = False    # directories: restrict to test-coverage.json includePatterns
    verbose: bool = True        # print planner decisions, proposals, diffs, and full errors
    refactor: bool = False      # opt-in: allow behavior-preserving seam/helper extraction on skipped Unity sections

