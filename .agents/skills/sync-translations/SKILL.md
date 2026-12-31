---
name: sync-translations
description: Audit, prune, and align mod translation JSON files against the English source of truth using scripts/translations/sync-translations.ts and a local Ollama model (with agent fallback when Ollama is unavailable). Use when adding/removing localization keys or verifying translation alignment.
---

# Sync Mod Translations

Keeps all `Translations/<Language>/*.json` files aligned with `Translations/English/*.json` (the single source of truth):
- Missing or empty keys are translated.
- Orphaned/stale keys removed from English are pruned.
- Key ordering is aligned to match English.
- Formatting tokens (`{0}`, `<color=...>`, `</color>`, `\n`, `%s`) are preserved and validated.

## Procedure

### 1. Audit Current Alignment
Run via `.\mod.ps1` (or directly with `node` on Linux/macOS / other projects). Exits `0` if aligned, `1` if misaligned:

```powershell
.\mod.ps1 translations
# or cross-platform: node scripts/translations/sync-translations.ts
```

### 2. Sync Using Local Ollama (Auto-Tiered Model Selection)
If any files report `[DIFF]`, run `--fix` to prune stale keys, align key order, and translate missing entries via Ollama:

```powershell
.\mod.ps1 translations --fix
```

- By default, the script queries `http://localhost:11434/api/tags` (or `$OLLAMA_HOST`) and automatically tiers up to the highest-ranked installed model that fits in GPU VRAM:
  - **`--fix` (translation generation):** prioritizes dedicated `translategemma` (`translategemma:27b` -> `translategemma:12b` -> `translategemma:4b`) before falling back to general multilingual models (`qwen4:35b-a3b` -> `qwen3.6:35b-a3b` -> `gemma4:26b` -> `gemma4:12b` -> ...).
  - **`--verify` / `--fix-verify` (QA over C# `code_context`):** prioritizes general multilingual reasoning models (`qwen4:35b-a3b` -> `qwen3.6:35b-a3b` -> `qwen3.5:35b` -> `gemma4:26b` -> `glm-4.7-flash` -> `qwen3.8:27b` -> `gpt-oss:20b` -> `gemma4:12b` -> `qwen3.5:9b` -> ...).
  - Code-tuned `*-coder` models are not in the tier list; if one is the fallback, the script warns and `--verify --fix` will not auto-apply its suggestions.
  - **16 GB VRAM (RTX 5080)**: `ollama pull translategemma:12b` (`--fix`) + `ollama pull gemma4:12b` (`--verify`)
  - **24 GB VRAM (RTX 3090 Ti)**: `ollama pull translategemma:27b` (`--fix`) + `ollama pull gemma4:26b` (`--verify`)
  - **64 GB Unified Memory (Mac Studio)**: `ollama pull qwen4:35b-a3b` (`--verify` & `--fix`)
- Prompts include a domain glossary (`scripts/translations/glossary.ts`: Vehicle, Wheel, Keel, Steer, Rail, Eitr plus preferred per-language terms). Add terms there when a model keeps mistranslating one.
- To override the model explicitly:
  ```bash
  node scripts/translations/sync-translations.ts --fix --model gemma4:12b
  ```
- To only prune stale keys and align key ordering without translating:
  ```bash
  node scripts/translations/sync-translations.ts --prune-only
  ```
- To remove orphaned/unused keys (not referenced in C# or Unity `.prefab`/`.unity`/`.asset` files, and not a `_desc` sibling of a referenced key) from both English source and sibling language files:
  ```bash
  # Preview first without modifying files:
  node scripts/translations/sync-translations.ts --prune-unused --dry-run
  # Apply removal and align sibling files:
  node scripts/translations/sync-translations.ts --prune-unused
  ```

### 3. Fallback When Ollama Is Unavailable or Fails Validation
If Ollama is not running (exit code `2`) or specific keys fail token validation:

1. Export the missing keys to a temporary JSON file:
   ```bash
   node scripts/translations/sync-translations.ts --export-missing .tmp-missing-translations.json
   ```
2. Translate the values directly in `.tmp-missing-translations.json`, preserving all `{0}`, `<color=...>`, `</color>`, `\n`, and `%s` tokens verbatim.
3. Import, prune, and align:
   ```bash
   node scripts/translations/sync-translations.ts --import-file .tmp-missing-translations.json
   ```
4. Delete `.tmp-missing-translations.json`.

### 4. Verify & Review
When **existing English keys are renamed or edited**, the standard audit will not catch the semantic drift in other languages. Use `--changed` to run targeted verification and fixes only on the keys that changed in git (defaulting to working tree + staged changes vs `HEAD`; pass `--changed-ref origin/main` for committed branch diffs):

```bash
# Fast targeted QA + fix on only changed/added keys:
node scripts/translations/sync-translations.ts --changed --verify --fix-verify
# or via mod.ps1:
.\mod.ps1 translations --changed --verify --fix-verify
```

For a full repo-wide QA pass across all keys, omit `--changed`:

```bash
node scripts/translations/sync-translations.ts --verify
node scripts/translations/sync-translations.ts --fix-verify
```

`--fix-verify` asks the model to rewrite each flagged key using the reviewer's reason/suggestion, accepts only fixes that keep the source's tokens, falls back to the reviewer's suggestion, and removes fixed entries from the report (deleting the file when empty). Entries edited since `--verify` are dropped as resolved. `--verify --fix-verify` runs both in one pass.

Re-run the audit and inspect the diff before finishing:

```bash
node scripts/translations/sync-translations.ts
git diff -- "**/Translations/**"
```
