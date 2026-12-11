"""Generate -> test -> measure coverage -> repeat until threshold or max iterations."""
from __future__ import annotations

from . import context, coverage, ollama, prompts
from .config import Config


def run(cfg: Config) -> int:
    model = None if cfg.dry_run else ollama.pick_model(cfg)
    target = context.test_file_path(cfg)
    print(f"[testgen] source={cfg.source_file.name} tests={target} model={model}")
    last = None
    best_cov, best_text = -1.0, None
    for i in range(1, cfg.max_iterations + 1):
        ctx = context.build_context(cfg, last)
        cur = f"{last.coverage:.1f}%" if last and last.coverage is not None else "unknown"
        user = prompts.USER.format(threshold=cfg.threshold, current=cur, test_name=target.name, context=ctx)
        if cfg.dry_run:
            print(prompts.SYSTEM, "\n\n", user)
            return 0
        print(f"[testgen] iteration {i}/{cfg.max_iterations}: asking model (context ~{len(user)//4} tokens)")
        previous = target.read_text(encoding="utf-8") if target.exists() else None
        code = ollama.extract_csharp(ollama.chat(cfg, model, prompts.SYSTEM, user))
        if i == 1:
            print("[testgen] " + ollama.gpu_report(cfg, model))
        if not code:
            print("[testgen] no code block returned; retrying")
            continue
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(code, encoding="utf-8")
        last = coverage.run_tests(cfg)
        if not last.ok_build or last.failed_tests:
            print("[testgen] build/test failure; feeding errors back")
            if previous is not None and i == cfg.max_iterations:
                target.write_text(previous, encoding="utf-8")
            continue
        print(f"[testgen] coverage: {last.coverage}")
        if last.coverage is not None and last.coverage > best_cov:
            best_cov, best_text = last.coverage, code
        if last.coverage is not None and last.coverage >= cfg.threshold:
            print("[testgen] threshold reached")
            return 0
    # Keep the best passing version rather than a broken last attempt.
    if best_text is not None:
        target.write_text(best_text, encoding="utf-8")
        print(f"[testgen] threshold not reached; kept best passing version ({best_cov:.1f}%)")
    else:
        print("[testgen] no passing version produced")
    return 1
