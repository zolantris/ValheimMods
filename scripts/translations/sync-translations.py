#!/usr/bin/env python3
"""
Cross-platform CLI for auditing, pruning, verifying, and syncing mod translation JSON files.

Implementation is split across the zero-dependency `scripts/translations/` package:
  - translations/audit.py         (discovery, JSON I/O, diffing, alignment, reporting)
  - translations/context.py       (C# variable bindings & multi-line usage snippets)
  - translations/ollama_client.py (GPU VRAM detection, auto-tiered model selection, translate/verify)
  - translations/ui.py            (ANSI color helpers & single-line TTY spinner)
"""

from __future__ import annotations

import argparse
import json
import os
import sys
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Tuple

# Ensure `scripts/` is on sys.path when invoked directly or via importlib.
_SCRIPTS_DIR = str(Path(__file__).resolve().parent.parent)
if _SCRIPTS_DIR not in sys.path:
    sys.path.insert(0, _SCRIPTS_DIR)

from translations.audit import (  # noqa: E402
    REPORT_MARKER,
    FileAudit,
    align_dictionary,
    audit_translation,
    build_export_payload,
    build_markdown_report,
    discover_translation_sets,
    extract_tokens,
    load_json_dict,
    print_audit_report,
    save_json_dict,
)
from translations.context import (  # noqa: E402
    KeyUsageContext,
    extract_code_window,
    index_csharp_key_usage,
)
from translations.ollama_client import (  # noqa: E402
    DEFAULT_MODEL_TIERS,
    chunk_dict,
    detect_gpu_vram_bytes,
    discover_secondary_ollama_url,
    fix_verified_translations,
    is_coder_model,
    is_length_proportionate,
    list_ollama_models,
    select_ollama_model,
    translate_batch_ollama,
    translate_keys_with_validation,
    verify_batch_ollama,
    verify_translations_with_ollama,
)
from translations.verify_report import (  # noqa: E402
    DEFAULT_VERIFY_FILE,
    build_file_entries,
    load_verify_report,
    remove_keys,
    save_verify_report,
)
from translations.ui import (  # noqa: E402
    ANSI_CYAN,
    ANSI_DIM,
    ANSI_GREEN,
    ANSI_RED,
    ANSI_YELLOW,
    BatchSpinner,
    colorize,
    use_color,
)


def parse_args(argv: Optional[Sequence[str]] = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="Audit and align mod translation JSON files against the source language."
    )
    parser.add_argument(
        "--root",
        type=Path,
        default=Path.cwd(),
        help="Repository root directory to scan (default: current directory).",
    )
    parser.add_argument(
        "--source-lang",
        default="English",
        help="Source-of-truth language folder name (default: English).",
    )
    parser.add_argument(
        "--only",
        "--lang",
        dest="only_languages",
        default="",
        help="Only audit/fix the specified comma-separated language(s) (e.g. --only Ukrainian or --only French,German).",
    )
    parser.add_argument(
        "--languages",
        default="",
        help="Optional comma-separated target languages to scaffold/ensure across all mods.",
    )
    parser.add_argument(
        "--fix",
        action="store_true",
        help="Prune extra keys, align key order, and translate missing keys via Ollama.",
    )
    parser.add_argument(
        "--verify",
        action="store_true",
        help="Run an Ollama semantic QA pass comparing translations against English (combine with --fix to auto-apply valid suggestions).",
    )
    parser.add_argument(
        "--verify-file",
        type=Path,
        default=None,
        help=f"Per-file verify feedback JSON written by --verify and read by --fix-verify (default: <root>/{DEFAULT_VERIFY_FILE}).",
    )
    parser.add_argument(
        "--fix-verify",
        action="store_true",
        help="Compose fixes via Ollama for the issues recorded in the --verify-file (run --verify first, or combine both flags).",
    )
    parser.add_argument(
        "--prune-only",
        action="store_true",
        help="Prune extra keys and align key order without calling Ollama.",
    )
    parser.add_argument(
        "--no-prune",
        action="store_true",
        help="Keep extra keys that are no longer in the source language.",
    )
    parser.add_argument(
        "--model",
        default=None,
        help="Explicit Ollama model name (default: auto-select best installed tier fitting in GPU VRAM).",
    )
    parser.add_argument(
        "--ollama-url",
        default=os.environ.get("OLLAMA_HOST", "http://localhost:11434"),
        help="Ollama base URL (default: http://localhost:11434 or $OLLAMA_HOST).",
    )
    parser.add_argument(
        "--secondary-ollama-url",
        default="off",
        help="Optional secondary Ollama URL (default: 'off' so everything runs on primary GPU / RTX 5080).",
    )
    parser.add_argument(
        "--batch-size",
        type=int,
        default=20,
        help="Keys per Ollama request (default: 20).",
    )
    parser.add_argument(
        "--timeout",
        type=float,
        default=180.0,
        help="Per-request Ollama HTTP timeout in seconds (default: 180).",
    )
    parser.add_argument(
        "--export-missing",
        type=Path,
        default=None,
        help="Write missing/empty keys to a JSON file for external/agent translation.",
    )
    parser.add_argument(
        "--import-file",
        type=Path,
        default=None,
        help="Merge translations from an exported JSON file, prune, and align.",
    )
    parser.add_argument(
        "--markdown-report",
        type=Path,
        default=None,
        help="Write a Markdown audit summary (for CI/PR comments) to the given file path.",
    )
    parser.add_argument(
        "--context",
        action="store_true",
        help="Show C# variable bindings and code usage snippets (or unused status) for each translation key.",
    )
    parser.add_argument(
        "-v",
        "--verbose",
        action="store_true",
        help="Print every missing, extra (to be pruned), empty, and token-mismatched key.",
    )
    return parser.parse_args(argv)


def main(argv: Optional[Sequence[str]] = None) -> int:
    args = parse_args(argv)
    root = args.root.resolve()
    extra_langs = [x.strip() for x in args.languages.split(",") if x.strip()]
    prune = not args.no_prune

    sets = discover_translation_sets(root, args.source_lang, extra_langs)
    if not sets:
        print(f"No Translations/{args.source_lang}/*.json files found under {root}")
        return 0

    only_set = {x.strip().lower() for x in args.only_languages.split(",") if x.strip()}
    if only_set:
        sets = [
            (src, [(lang, path) for lang, path in targets if lang.lower() in only_set])
            for src, targets in sets
        ]

    all_audits: List[Tuple[Dict[str, str], Dict[str, str], FileAudit]] = []
    parse_errors: List[str] = []
    for source_path, targets in sets:
        try:
            source_data = load_json_dict(source_path)
        except ValueError as exc:
            parse_errors.append(str(exc))
            continue
        for lang, target_path in targets:
            try:
                target_data = load_json_dict(target_path) if target_path.exists() else {}
            except ValueError as exc:
                parse_errors.append(str(exc))
                continue
            audit = audit_translation(source_data, target_data, source_path, target_path, lang)
            all_audits.append((source_data, target_data, audit))

    if parse_errors:
        for err in parse_errors:
            print(f"[ERROR] {err}", file=sys.stderr)
        return 1

    if args.export_missing:
        payload = build_export_payload([(s, a) for s, _, a in all_audits], root)
        args.export_missing.parent.mkdir(parents=True, exist_ok=True)
        args.export_missing.write_text(
            json.dumps(payload, ensure_ascii=False, indent=2) + "\n",
            encoding="utf-8",
        )
        print(f"Exported missing keys for {len(payload)} file(s) to {args.export_missing}")
        return 0

    if args.import_file:
        imported = json.loads(args.import_file.read_text(encoding="utf-8-sig"))
        for source_data, target_data, audit in all_audits:
            rel = audit.target_path.relative_to(root).as_posix()
            updates = imported.get(rel, {})
            if isinstance(updates, dict):
                for k, v in updates.items():
                    if k in source_data and isinstance(v, str) and v.strip():
                        if extract_tokens(source_data[k]) == extract_tokens(v):
                            target_data[k] = v
                        else:
                            print(
                                f"  [warn] Skipped {rel}:{k} due to token mismatch",
                                file=sys.stderr,
                            )
            aligned = align_dictionary(source_data, target_data, prune=prune)
            save_json_dict(audit.target_path, aligned)
        print("Imported translations and aligned files.")
        return 0

    if args.context and not (args.fix or args.prune_only or args.verify):
        all_keys: List[str] = []
        seen_keys = set()
        for source_data, _, _ in all_audits:
            for k in source_data:
                if k not in seen_keys:
                    seen_keys.add(k)
                    all_keys.append(k)
        contexts = index_csharp_key_usage(root, all_keys)
        for k in all_keys:
            ctx = contexts.get(k)
            if ctx and (ctx.variable or ctx.usages):
                var_str = colorize(ctx.variable, ANSI_CYAN) if ctx.variable else colorize("(direct)", ANSI_DIM)
                print(f"{colorize(k, ANSI_GREEN)} -> {var_str}")
                for u in ctx.usages:
                    for uline in u.splitlines():
                        print(f"  {colorize(uline, ANSI_DIM)}")
            else:
                print(f"{colorize(k, ANSI_YELLOW)} -> {colorize('[unused in C#]', ANSI_RED)}")
        return 0

    if args.prune_only or args.fix or args.verify or args.fix_verify:
        model: Optional[str] = None
        any_failed = False
        verify_path = args.verify_file or (root / DEFAULT_VERIFY_FILE)
        try:
            verify_report = (
                load_verify_report(verify_path) if (args.verify or args.fix_verify) else {}
            )
        except ValueError as exc:
            print(f"[ERROR] {exc}", file=sys.stderr)
            return 1

        has_unresolved_verify = False
        if args.fix_verify and verify_report:
            for source_data, target_data, audit in all_audits:
                rel = audit.target_path.relative_to(root).as_posix()
                recorded = verify_report.get(rel)
                if not recorded:
                    continue
                if any(
                    k in source_data
                    and k in target_data
                    and target_data[k] == v.get("translation", target_data[k])
                    for k, v in recorded.items()
                ):
                    has_unresolved_verify = True
                    break

        needs_ollama = (
            args.verify
            or has_unresolved_verify
            or (args.fix and any(a.needs_translation for _, _, a in all_audits))
        )
        verify_ollama_url = args.ollama_url
        if needs_ollama:
            secondary_url = discover_secondary_ollama_url(
                args.ollama_url, args.secondary_ollama_url
            )
            if secondary_url:
                verify_ollama_url = secondary_url
                print(
                    f"Dual-GPU translations active: primary={args.ollama_url} (--fix), secondary={secondary_url} (--verify)"
                )
            try:
                installed = list_ollama_models(args.ollama_url)
                vram_bytes = detect_gpu_vram_bytes()
                model = select_ollama_model(
                    installed,
                    requested_model=args.model,
                    available_vram_bytes=vram_bytes,
                )
                if vram_bytes:
                    vram_gb = vram_bytes / (1024 ** 3)
                    print(f"Using Ollama model: {model} (detected GPU VRAM: {vram_gb:.1f} GB)")
                else:
                    print(f"Using Ollama model: {model}")
                if is_coder_model(model):
                    print(
                        f"[warn] '{model}' is a code-tuned model and is unreliable for translation QA; "
                        "verify suggestions will NOT be auto-applied. Try `ollama pull qwen2.5:14b` or `ollama pull gemma3:12b`.",
                        file=sys.stderr,
                    )
            except Exception as exc:
                print(
                    f"[error] Could not connect to Ollama at {args.ollama_url}: {exc}\n"
                    "Tip: start Ollama or use --export-missing / --import-file.",
                    file=sys.stderr,
                )
                return 2

        for source_data, target_data, audit in all_audits:
            rel = audit.target_path.relative_to(root).as_posix()
            original_target_data = dict(target_data)
            if args.fix and audit.needs_translation and model:
                missing_map = {k: source_data[k] for k in audit.needs_translation}
                key_contexts = index_csharp_key_usage(root, list(missing_map.keys()))
                print(f"Translating {len(missing_map)} key(s) for {rel}...")

                def flush_batch(
                    batch_updates: Dict[str, str],
                    _src: Dict[str, str] = source_data,
                    _tgt: Dict[str, str] = target_data,
                    _path: Path = audit.target_path,
                ) -> None:
                    _tgt.update(batch_updates)
                    save_json_dict(_path, align_dictionary(_src, _tgt, prune=prune))

                translated, failed = translate_keys_with_validation(
                    missing_map=missing_map,
                    source_lang=args.source_lang,
                    target_lang=audit.language,
                    model=model,
                    ollama_url=args.ollama_url,
                    batch_size=args.batch_size,
                    on_batch_done=flush_batch,
                    verbose=args.verbose,
                    key_contexts=key_contexts,
                    timeout=args.timeout,
                )
                target_data.update(translated)
                if failed:
                    any_failed = True
                    print(
                        f"  [warn] {len(failed)} key(s) failed validation for {rel}: {', '.join(failed[:5])}",
                        file=sys.stderr,
                    )

            if args.verify and model:
                verify_contexts = index_csharp_key_usage(root, list(source_data.keys()))
                print(f"Verifying translations for {rel}...")
                issues = verify_translations_with_ollama(
                    source_data=source_data,
                    target_data=target_data,
                    source_lang=args.source_lang,
                    target_lang=audit.language,
                    model=model,
                    ollama_url=verify_ollama_url,
                    batch_size=args.batch_size,
                    key_contexts=verify_contexts,
                    verbose=args.verbose,
                    timeout=args.timeout,
                )
                if not issues:
                    print(f"{colorize('[QA OK]', ANSI_GREEN)} {rel}")
                    verify_report.pop(rel, None)
                else:
                    print(f"{colorize('[QA]  ', ANSI_YELLOW)} {rel} ({len(issues)} issue(s))")
                    verify_report[rel] = build_file_entries(source_data, target_data, issues)
                    applied_keys: List[str] = []
                    for k, info in issues.items():
                        reason = info.get("reason", "")
                        suggestion = info.get("suggestion", "")
                        print(f"  ? {k}: {reason}")
                        if args.verbose:
                            print(f"      EN:  {source_data[k]}")
                            print(f"      CUR: {target_data.get(k, '')}")
                        if suggestion:
                            print(f"      ->   {suggestion}")
                            if (
                                args.fix
                                and not is_coder_model(model)
                                and extract_tokens(source_data[k]) == extract_tokens(suggestion)
                                and is_length_proportionate(source_data[k], suggestion)
                            ):
                                target_data[k] = suggestion
                                applied_keys.append(k)
                    remove_keys(verify_report, rel, applied_keys)
                    if args.fix and applied_keys:
                        print(f"  Applied {len(applied_keys)} verified suggestion(s) to {rel}")
                    elif not (args.fix or args.fix_verify):
                        any_failed = True

            if args.fix_verify and rel in verify_report:
                recorded = verify_report[rel]
                # Entries whose key vanished or whose translation was edited since --verify are already resolved.
                resolved = [
                    k
                    for k, v in recorded.items()
                    if k not in source_data
                    or k not in target_data
                    or target_data[k] != v.get("translation", target_data[k])
                ]
                remove_keys(verify_report, rel, resolved)
                recorded = verify_report.get(rel, {})
                if recorded and model and is_coder_model(model):
                    print(
                        f"[warn] Skipping --fix-verify for {rel}: '{model}' is a code-tuned model.",
                        file=sys.stderr,
                    )
                    any_failed = True
                elif recorded and model:
                    print(f"Fixing {len(recorded)} verify issue(s) for {rel}...")
                    fixed, unfixed = fix_verified_translations(
                        entries=recorded,
                        source_lang=args.source_lang,
                        target_lang=audit.language,
                        model=model,
                        ollama_url=args.ollama_url,
                        batch_size=args.batch_size,
                        key_contexts=index_csharp_key_usage(root, list(recorded.keys())),
                        timeout=args.timeout,
                    )
                    total_recorded = len(recorded)
                    for k, value in fixed.items():
                        target_data[k] = value
                        if args.verbose:
                            print(f"  {k}: {value}")
                    remove_keys(verify_report, rel, fixed.keys())
                    print(f"  Fixed {len(fixed)}/{total_recorded} key(s) for {rel}")
                    if unfixed:
                        any_failed = True
                        print(
                            f"  [warn] {len(unfixed)} key(s) could not be fixed for {rel}: {', '.join(unfixed[:5])}",
                            file=sys.stderr,
                        )

            if args.verify or args.fix_verify:
                save_verify_report(verify_path, verify_report)

            if args.prune_only or args.fix or args.fix_verify:
                aligned = align_dictionary(source_data, target_data, prune=prune)
                if aligned != original_target_data or not audit.target_path.exists():
                    save_json_dict(audit.target_path, aligned)
                    print(f"{colorize('[SYNC]', ANSI_CYAN)} {rel}")

        if (args.verify or args.fix_verify) and verify_report:
            remaining = sum(len(v) for v in verify_report.values())
            print(
                f"{remaining} verify issue(s) recorded in {verify_path}"
                + ("" if args.fix_verify else " (run with --fix-verify to fix them)")
            )

        return 1 if any_failed else 0

    audits_only = [a for _, _, a in all_audits]
    print_audit_report(audits_only, root, verbose=args.verbose)
    if args.markdown_report:
        all_source_keys: List[str] = []
        seen_source_keys = set()
        for source_data, _, _ in all_audits:
            for k in source_data:
                if k not in seen_source_keys:
                    seen_source_keys.add(k)
                    all_source_keys.append(k)
        cs_contexts = index_csharp_key_usage(root, all_source_keys)
        unused_keys = [
            k
            for k in all_source_keys
            if not (cs_contexts[k].variable or cs_contexts[k].usages)
        ]
        args.markdown_report.parent.mkdir(parents=True, exist_ok=True)
        args.markdown_report.write_text(
            build_markdown_report(audits_only, root, unused_in_csharp=unused_keys),
            encoding="utf-8",
        )
    return 0 if all(a.is_aligned for a in audits_only) else 1


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except KeyboardInterrupt:
        print("\n[ABORT] Interrupted by user.", file=sys.stderr)
        raise SystemExit(130)
