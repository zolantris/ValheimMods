#!/usr/bin/env python3
"""Package entrypoint: run via `python3 scripts/translations [options]`."""

from __future__ import annotations

import importlib.util
import sys
from pathlib import Path

_CLI_PATH = Path(__file__).resolve().parent / "sync-translations.py"
_SPEC = importlib.util.spec_from_file_location("sync_translations_cli", _CLI_PATH)
assert _SPEC and _SPEC.loader
_CLI = importlib.util.module_from_spec(_SPEC)
_SPEC.loader.exec_module(_CLI)

if __name__ == "__main__":
    try:
        raise SystemExit(_CLI.main())
    except KeyboardInterrupt:
        print("\n[ABORT] Interrupted by user.", file=sys.stderr)
        raise SystemExit(130)
