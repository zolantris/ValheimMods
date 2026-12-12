---
name: sync-translations
description: Audit, prune, and align mod translation JSON files against the English source of truth using scripts/translations/sync-translations.py and a local Ollama model (with agent fallback when Ollama is unavailable). Use when adding/removing localization keys or verifying translation alignment.
---

# Sync Mod Translations

Keeps all `Translations/<Language>/*.json` files aligned with `Translations/English/*.json` (the single source of truth):
- Missing or empty keys are translated.
- Orphaned/stale keys removed from English are pruned.
- Key ordering is aligned to match English.
- Formatting tokens (`{0}`, `<color=...>`, `</color>`, `\n`, `%s`) are preserved and validated.

## Procedure

### 1. Audit Current Alignment
Run via `.\mod.ps1` (or directly with `python3` on Linux/macOS / other projects). Exits `0` if aligned, `1` if misaligned:

```powershell
.\mod.ps1 translations
# or cross-platform: python3 scripts/translations/sync-translations.py
```

### 2. Sync Using Local Ollama (Auto-Tiered Model Selection)
If any files report `[DIFF]`, run `--fix` to prune stale keys, align key order, and translate missing entries via Ollama:

```powershell
.\mod.ps1 translations --fix
```

- By default, the script queries `http://localhost:11434/api/tags` (or `$OLLAMA_HOST`) and automatically picks the highest-ranked installed model from its multilingual tier list (`qwen2.5:32b` -> `gemma3:27b` -> `qwen2.5:14b` -> `gemma3:12b` -> `qwen2.5:7b` -> `gemma3:4b` -> fallback).
- To override the model explicitly:
  ```bash
  python3 scripts/translations/sync-translations.py --fix --model qwen2.5:14b
  ```
- To only prune stale keys and align key ordering without translating:
  ```bash
  python3 scripts/translations/sync-translations.py --prune-only
  ```

### 3. Fallback When Ollama Is Unavailable or Fails Validation
If Ollama is not running (exit code `2`) or specific keys fail token validation:

1. Export the missing keys to a temporary JSON file:
   ```bash
   python3 scripts/translations/sync-translations.py --export-missing .tmp-missing-translations.json
   ```
2. Translate the values directly in `.tmp-missing-translations.json`, preserving all `{0}`, `<color=...>`, `</color>`, `\n`, and `%s` tokens verbatim.
3. Import, prune, and align:
   ```bash
   python3 scripts/translations/sync-translations.py --import-file .tmp-missing-translations.json
   ```
4. Delete `.tmp-missing-translations.json`.

### 4. Verify & Review
Re-run the audit and inspect the diff before finishing:

```bash
python3 scripts/translations/sync-translations.py
git diff -- "**/Translations/**"
```
