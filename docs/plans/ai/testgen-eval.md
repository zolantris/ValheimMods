# Plan: Node.js Test + Coverage AI Agents & Multi-GPU Eval Suite

Migrate `scripts/testgen/` (Python) into **Node.js / TypeScript** under a single self-contained folder `scripts/ai-agents/` (keeping top-level `scripts/` clean alongside `scripts/translations/`, `scripts/launcher/`, and `scripts/mcp/`), wire it into the existing dual-GPU routing & stats infrastructure (`ai-ollama-tier.ts`, `ai-gpu-stats.ts`, `start-ollama-egpu.ps1`), and add a deterministic **`scripts/ai-agents/eval/`** refactor benchmark suite to compare:

- **`solo-14b`** — single `ollama serve` on `11434` pinned to RTX 5080 (16 GB)
- **`combined-32b`** — single `ollama serve` on `11434` seeing both GPUs (40 GB layer split)
- **`orchestrator-workers`** — dual servers (`11434` + `11435`), with the **32B orchestrator on the 3090 Ti (24 GB, no OCuLink split)** and **14B/7B workers on the 5080 (16 GB, ~62 tok/s)**

---

## Architecture Overview

```mermaid
flowchart LR
    CLI["mod.ps1 testgen / mod.ps1 egpu"] --> EGPU["start-ollama-egpu.ps1\n(solo | dual | combined)"]
    CLI --> TG["scripts/ai-agents/testgen/\n(Node.js TS agents)"]
    CLI --> EV["scripts/ai-agents/eval/\n(run-eval.ts)"]
    TG --> TIER["scripts/ai-ollama-tier.ts\n(VRAM, model, multi-endpoint)"]
    EV --> TIER
    TG --> STATS["scripts/ai-gpu-stats.ts\n(ai-gpu-stats.sqlite)"]
    EV --> STATS
    EV --> TASKS["scripts/ai-agents/eval/tasks/\n(workspace + hidden checks)"]
```

---

## Phase 1: Add `combined` GPU Mode (`start-ollama-egpu.ps1` + `mod.ps1`)

Extend [start-ollama-egpu.ps1](file:///c:/Users/fre/dev/repos/ValheimMods/scripts/start-ollama-egpu.ps1) reusing existing `Stop-OllamaOnPort -StopTrayApp` and `Get-NvidiaCudaDevices`:

- Add `-Mode <dual|combined|solo>` (keep default `dual` for backwards compatibility).
- **`combined`**:
  1. Stop `11435` and `11434` (including tray app).
  2. Start a single `ollama serve` on `127.0.0.1:11434` with `CUDA_VISIBLE_DEVICES=<id1>,<id2>` (default faster GPU first, configurable via `-CombinedOrder`).
  3. Set `OLLAMA_VULKAN=0`, `OLLAMA_FLASH_ATTENTION=1`, `OLLAMA_KV_CACHE_TYPE` (default `f16`, pass `q8_0` for long contexts), `OLLAMA_NUM_PARALLEL=1`, and optional `-SchedSpread` (`OLLAMA_SCHED_SPREAD=1`).
- **`solo`**: stop `11435` and pin `11434` strictly to the primary GPU.
- Wire `.\mod.ps1 egpu combined|dual|solo` in [mod.ps1](file:///c:/Users/fre/dev/repos/ValheimMods/mod.ps1) and add unit tests in `scripts/tests/test-start-ollama-egpu.ps1`.

---

## Phase 2: Migrate `scripts/testgen/` (Python) → `scripts/ai-agents/testgen/` (Node.js TS)

Replace the Python modules in `scripts/testgen/` with clean TypeScript modules nested inside `scripts/ai-agents/` (no extra top-level `scripts/` folders, no external Python deps, built-in `node:sqlite`, `vitest` tests under `scripts/tests/`):

| Old Python module | New TS module | Key improvements |
| --- | --- | --- |
| `config.py` | `scripts/ai-agents/testgen/config.ts` | Support **separate role endpoints & models**: `orchestratorHost`/`orchestratorModel`, `workerHost`/`workerModel`, `reviewerHost`/`reviewerModel` |
| `ollama.py` | Reuse [ai-ollama-tier.ts](file:///c:/Users/fre/dev/repos/ValheimMods/scripts/ai-ollama-tier.ts) | Add a thin `ollamaChatJson()` helper capturing `load_duration`, `prompt_eval_count`, `prompt_eval_duration`, `eval_count`, `eval_duration`, and recording into [ai-gpu-stats.ts](file:///c:/Users/fre/dev/repos/ValheimMods/scripts/ai-gpu-stats.ts) |
| `agents.py` | `scripts/ai-agents/testgen/agents.ts` | **Update prompts to match current `AGENTS.md`:** allow testing real `MonoBehaviour` / Unity components via **`NUnity`** instead of blindly skipping them; remove stale "never test Unity APIs" prohibition |
| `sections.py` + `context.py` | `scripts/ai-agents/testgen/sections.ts` + `context.ts` | Keep C# class/method chunking and prompt budget trimming |
| `splice.py` | `scripts/ai-agents/testgen/splice.ts` | Deterministic edits (`applySourceEdits`, `spliceMethods`, `deltaOk`, `reviewProposal` updated for `NUnity` rules instead of banning `GameObject`/`MonoBehaviour` everywhere) |
| `coverage.py` | `scripts/ai-agents/testgen/coverage.ts` | Run `dotnet test --collect:"XPlat Code Coverage"` and parse `coverage.cobertura.xml` via lightweight regex/XML parser (zero npm deps) |
| `pipeline.py` + `resolve.py` | `scripts/ai-agents/testgen/pipeline.ts` | Preserve `resolve -> measure -> plan -> propose -> review -> apply -> verify -> rerun`, with **orchestrator/worker split** (orchestrator plans & reviews; workers propose & retry in parallel) |
| `loop.py` | `scripts/ai-agents/testgen/cli.ts` | CLI entry point with `--mode solo|combined|orchestrator-workers`, `--refactor`, `--dry-run`, `--threshold` |

**Verification for Phase 2:**
- Add `scripts/tests/ai-agents-testgen.test.ts` covering `splice`, `coverage` Cobertura parsing, `extractFeedback`, `reviewProposal`, and mocked orchestrator/worker loops.
- Keep `scripts/testgen/` intact until parity is verified, then deprecate/remove it in a follow-up cleanup step.

---

## Phase 3: Build `scripts/ai-agents/eval/` Refactor Benchmark Suite

Create a standalone, reproducible benchmark harness inside `scripts/ai-agents/` that measures **real refactoring correctness**, not just `tok/s`:

```text
scripts/ai-agents/
  testgen/                     # Migrated Node.js TS test + coverage agents
  eval/
    run-eval.ts                # Copies task workspace to temp dir, runs agent loop, applies hidden checks, grades & logs
    metrics.ts                 # Logs Pass@1, Pass@N, retries, wall time, tok/s, peak VRAM per GPU into SQLite
    tasks/
      01-extract-helper/       # TS/Vitest: extract pure helper from monolithic function (<2s verify)
        task.json
        workspace/
        checks/
      02-multi-file-contract/  # TS/Vitest: rename/reshape shared interface + update callers (tests orchestrator split)
      03-unity-fake-null/      # C# NUnit: replace `?.` / `??` / `is null` on UnityEngine.Object subclasses
      04-perf-no-alloc-loop/   # C# NUnit: remove LINQ/allocations in hot loop while preserving behavior
      05-bug-fix-regression/   # C# NUnit: fix edge-case bug + add regression test matching hidden check
```

### `task.json` contract
```json
{
  "id": "03-unity-fake-null",
  "title": "Fix Unity fake-null checks without changing behavior",
  "language": "csharp",
  "prompt": "...",
  "editableFiles": ["Target.cs"],
  "verifyCmd": "dotnet test --nologo -m:1",
  "maxTurns": 3,
  "timeoutSec": 120
}
```

### Grading & execution loop
1. Copy `tasks/<id>/workspace/` into a clean temp dir (never touch repo `src/` or `tests/`).
2. Run the selected topology (`solo-14b`, `combined-32b`, or `orchestrator-workers`) using the **same agent edit/feedback loop** from `scripts/ai-agents/testgen/`:
   - In `orchestrator-workers`, the orchestrator creates a plan JSON (subtasks per file) and reviews proposed edits before apply; workers execute file edits and compile/test retries in parallel.
3. After the agent finishes (or hits `maxTurns`), copy `tasks/<id>/checks/` into the temp dir and run `verifyCmd`.
4. Record results in a new `ai_eval_runs` table in `.pr-risks/ai-gpu-stats.sqlite`:
   - `pass_at_1`, `pass_at_n`, `attempts`, `wall_ms`
   - `orchestrator_tok_per_s`, `worker_tok_per_s`, `load_ms`
   - `prompt_tokens`, `eval_tokens`, `peak_vram_json`
5. Print a side-by-side summary table comparing topologies across all tasks.

### Recommended starter commands
- `node scripts/ai-agents/eval/run-eval.ts --topology solo-14b`
- `node scripts/ai-agents/eval/run-eval.ts --topology combined-32b --model qwen2.5-coder:32b`
- `node scripts/ai-agents/eval/run-eval.ts --topology orchestrator-workers --orchestrator-host http://127.0.0.1:11435 --orchestrator-model qwen2.5-coder:32b --worker-host http://127.0.0.1:11434 --worker-model qwen2.5-coder:14b`

---

## Risks & Open Decisions

1. **Folder structure:** Everything lives under a single top-level folder `scripts/ai-agents/` (`testgen/` and `eval/`), and Python `scripts/testgen/` is removed once parity tests pass.
2. **C# eval task speed:** Standalone minimal `.csproj` tasks referencing `libs/UnityEngine.CoreModule.dll` avoid rebuilding all of `ValheimVehicles.Tests` on every attempt (keeps verify cycles around ~2–5 s).
3. **`NUnity` rule alignment:** Confirm whether `testgen` should default to allowing `NUnity` tests for `MonoBehaviour` components (matching current `AGENTS.md`) instead of the older Python rule that skipped them.
4. **Orchestrator placement:** Default to **32B on 3090 Ti (24 GB)** + **14B on 5080 (16 GB)** in `orchestrator-workers`, and let `run-eval.ts` also benchmark the swapped order and `combined-32b`.

---

## Execution Order

1. Add `combined`/`solo`/`dual` mode to `scripts/start-ollama-egpu.ps1` + `mod.ps1` + PowerShell tests.
2. Implement `scripts/ai-agents/testgen/` (Node.js TS) reusing `ai-ollama-tier.ts` and `ai-gpu-stats.ts`, with `vitest` tests.
3. Implement `scripts/ai-agents/eval/` + starter TS & C# tasks + `vitest` tests.
4. Run all three topologies against the eval suite and tune `ai-gpu-routing.config.json` / default models from the measured results.
