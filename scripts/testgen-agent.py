#!/usr/bin/env python3
"""Local-agent test pipeline: request (file, dir or name) -> proposals -> review -> apply -> verify -> rerun."""
import argparse
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from testgen.config import Config  # noqa: E402
from testgen.pipeline import run  # noqa: E402


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("request", help="path, directory, or class/file name")
    ap.add_argument("--approve", choices=["auto", "user"], default="auto",
                    help="auto: reviewer agent decides; user: you confirm each proposal")
    ap.add_argument("--threshold", type=float, default=95.0)
    ap.add_argument("--attempts", type=int, default=3, help="attempts per section")
    ap.add_argument("--model")
    ap.add_argument("--num-ctx", type=int, default=16384)
    ap.add_argument("--dry-run", action="store_true", help="propose/review only; never write files")
    a = ap.parse_args()
    cfg = Config(source_file=Path("."), threshold=a.threshold, model=a.model, num_ctx=a.num_ctx,
                 dry_run=a.dry_run, approve=a.approve, attempts_per_section=a.attempts)
    return run(cfg, a.request)


if __name__ == "__main__":
    sys.exit(main())
