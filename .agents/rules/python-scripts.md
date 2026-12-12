---
description: Use when creating, refactoring, or testing Python CLI tools and automation scripts under scripts/.
---

# Python Automation Script & Package Structure

Follow this template for all non-trivial Python CLI tools in `scripts/` (reference implementation: `scripts/translations/`):

## 1. Self-Contained Package Layout

Keep every tool self-contained under `scripts/<tool_name>/` so it is easy to maintain and portable to other repositories:

```text
scripts/
├── <tool_name>/
│   ├── __init__.py          # Package docstring / public exports
│   ├── __main__.py          # Standard runnable entrypoint (`python3 scripts/<tool_name>`)
│   ├── cli.py               # (or `<tool-name>.py`) Thin argparse + main() orchestration
│   ├── ui.py                # Optional: ANSI colors (TTY/NO_COLOR-aware) & single-line spinner
│   ├── ollama_client.py     # Optional: local Ollama API + GPU VRAM-aware model selection
│   └── <domain>.py          # Focused domain modules (e.g. audit.py, context.py, generator.py)
└── tests/
    └── test_<tool_name>.py  # Offline `unittest` suite (mocking HTTP/external calls)
```

## 2. Portability & Reliability Standards

- **Zero external pip dependencies**: Use Python 3.9+ standard library only (`pathlib`, `json`, `argparse`, `urllib.request`, `subprocess`, `unittest`) so scripts run on Windows, Linux, and macOS without a virtualenv.
- **Atomic file writes**: Write to a sibling `.tmp` file and swap with `os.replace()` (with short retry backoff for transient Windows file locks).
- **Clean `Ctrl+C` handling**: Catch `KeyboardInterrupt` at the top level and exit cleanly with code `130`. Use `daemon=True` for any spinner/helper threads.
- **Local AI (Ollama) guardrails**:
  - Auto-detect GPU VRAM (`nvidia-smi` / macOS `sysctl hw.memsize`) and filter installed models from `/api/tags` to those fitting within ~85% of VRAM so inference stays 100% on GPU.
  - Flush progress incrementally per batch so early `Ctrl+C` never loses completed work.

## 3. CLI & CI Integration

- **Root CLI (`mod.ps1`)**: Wire a subcommand in `mod.ps1` that resolves `python3` (falling back to `python`), maps positional `help` → `--help`, forwards all remaining flags, and propagates `$LASTEXITCODE`.
- **Unit tests in CI**: Run `python3 -m unittest scripts/tests/test_<tool_name>.py` in the corresponding `.github/workflows/*.yml` whenever `scripts/<tool_name>/**` or its test file changes.
