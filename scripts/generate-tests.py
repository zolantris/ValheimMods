#!/usr/bin/env python3
"""Generate/extend NUnit tests for a C# file with a local Ollama model until coverage hits a threshold.

Example:
  python scripts/generate-tests.py src/Shared/Foo.cs --threshold 95 --iterations 5
"""
import argparse
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from testgen.config import Config  # noqa: E402
from testgen.loop import run  # noqa: E402


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("source_file", type=Path)
    ap.add_argument("--threshold", type=float, default=95.0)
    ap.add_argument("--iterations", type=int, default=5)
    ap.add_argument("--model")
    ap.add_argument("--num-ctx", type=int, default=16384)
    ap.add_argument("--test-project", type=Path)
    ap.add_argument("--dry-run", action="store_true", help="print the prompt only")
    a = ap.parse_args()
    cfg = Config(source_file=a.source_file.resolve(), threshold=a.threshold, max_iterations=a.iterations,
                 model=a.model, num_ctx=a.num_ctx, dry_run=a.dry_run)
    if a.test_project:
        cfg.test_project = a.test_project.resolve()
    return run(cfg)


if __name__ == "__main__":
    sys.exit(main())
