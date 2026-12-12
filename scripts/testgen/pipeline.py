"""Agentic pipeline: resolve -> measure -> plan -> propose -> review -> apply -> verify -> rerun -> next."""
from __future__ import annotations

import json
from pathlib import Path
from typing import List

from . import agents, context, coverage, ollama, resolve, splice
from .config import Config, REPO_ROOT
from .sections import Section, make_sections


def log(msg: str) -> None:
    print(f"[agent] {msg}", flush=True)


def trace(cfg: Config, event: dict) -> None:
    """Append a structured event to tests/.results-testgen/agent-trace.jsonl for post-run inspection."""
    trace_path = cfg.results_dir / "agent-trace.jsonl"
    trace_path.parent.mkdir(parents=True, exist_ok=True)
    with trace_path.open("a", encoding="utf-8") as fh:
        fh.write(json.dumps(event) + "\n")


def extract_feedback(run: coverage.TestRun) -> str:
    """Extract actionable compile or test failure details from dotnet test output."""
    lines = run.output.splitlines()
    if not run.ok_build:
        errs = sorted({
            l.strip() for l in lines
            if any(tok in l for tok in ("error CS", "error MSB", "error :", "Build FAILED"))
        })
        if not errs:
            errs = [l.strip() for l in lines if l.strip()][-10:]
        return "compile errors:\n" + "\n".join(errs[:12])
    if run.failed_tests:
        fails = [
            l.strip() for l in lines
            if any(tok in l for tok in ("Failed ", "Error Message:", "Expected:", "But was:", "Assert"))
        ]
        if not fails:
            fails = [l.strip() for l in lines if l.strip()][-12:]
        return "tests failed:\n" + "\n".join(fails[:15])
    return "lines still uncovered after tests ran (no coverage gain in section)"


def approve(cfg: Config, model: str, sec: Section, proposal: dict) -> tuple[bool, str]:
    methods = [m for m in proposal.get("methods", []) if isinstance(m, str) and m.strip()]
    ok, reason = splice.review_proposal(methods)
    log(f"reviewer: {'accept' if ok else 'reject'} - {reason}")
    if not ok:
        return False, reason
    if cfg.approve == "user":
        print(json.dumps(proposal, indent=1))
        user_ok = input("[agent] apply this proposal? [y/N] ").strip().lower() == "y"
        return user_ok, reason if user_ok else "rejected by user"
    return True, reason


def run_section(cfg: Config, model: str, sec: Section, target: Path,
                baseline_uncovered: set[int]) -> tuple[bool, coverage.TestRun | None]:
    prior_attempts: list[dict] = []
    sec_lines = set(range(sec.start, sec.end + 1))
    before_sec_uncovered = len(sec_lines & baseline_uncovered)
    for attempt in range(1, cfg.attempts_per_section + 1):
        log(f"section lines {sec.start}-{sec.end} ({sec.intent}), attempt {attempt}/{cfg.attempts_per_section}")
        ctx = context.build_context(cfg, None)
        proposal = agents.ask(cfg, model, agents.PROPOSER, {
            "intent": sec.intent, "uncovered_section": sec.code, "context": ctx,
            "prior_attempts": [{k: v for k, v in p.items() if not k.startswith("_")} for p in prior_attempts]})
        methods = [splice.unwrap_method(m) for m in proposal.get("methods", []) if isinstance(m, str) and m.strip()]
        usings = [u for u in proposal.get("usings", []) if isinstance(u, str) and u.strip()]
        if cfg.verbose:
            log(f"proposal ({len(methods)} method(s), {len(usings)} using(s)):")
            for u in usings:
                print(f"  + {u}")
            for m in methods:
                for line in m.splitlines():
                    print(f"  | {line}")
        if not methods or not all(splice.balanced(m) for m in methods):
            feedback = "no valid/balanced methods returned; return complete balanced [Test] methods"
            prior_attempts.append({"attempt": attempt, "proposal": proposal, "failure": feedback})
            log(f"invalid proposal: {feedback}")
            trace(cfg, {"file": cfg.source_file.name, "section": f"{sec.start}-{sec.end}",
                        "attempt": attempt, "stage": "propose", "ok": False, "reason": feedback})
            continue
        norm_methods = ["\n".join(l.strip() for l in m.splitlines() if l.strip()) for m in methods]
        if any(p.get("_norm") == norm_methods for p in prior_attempts):
            log("duplicate proposal repeated; skipping remaining attempts for this section")
            trace(cfg, {"file": cfg.source_file.name, "section": f"{sec.start}-{sec.end}",
                        "attempt": attempt, "stage": "propose", "ok": False, "reason": "duplicate proposal"})
            return False, None
        accepted, review_reason = approve(cfg, model, sec, proposal)
        if not accepted:
            feedback = f"proposal rejected by reviewer: {review_reason}"
            prior_attempts.append({"attempt": attempt, "proposal": proposal, "failure": feedback, "_norm": norm_methods})
            trace(cfg, {"file": cfg.source_file.name, "section": f"{sec.start}-{sec.end}",
                        "attempt": attempt, "stage": "review", "ok": False, "reason": review_reason,
                        "proposal": proposal})
            continue
        before = target.read_text(encoding="utf-8") if target.exists() else \
            splice.skeleton(context.test_namespace(cfg), f"{cfg.source_file.stem}Tests", context.source_namespace(cfg))
        after = splice.splice_methods(before, usings, methods)
        diff_text = splice.unified(before, after, target.name)
        ok, why = splice.delta_ok(before, after, usings)
        if ok:  # LLM sanity check on top of deterministic check
            chk = agents.ask(cfg, model, agents.DELTA, {
                "intent": sec.intent, "diff": diff_text})
            ok, why = chk.get("ok", True), chk.get("reason", why)
        log(f"delta check: {'ok' if ok else 'FAIL'} - {why}")
        if cfg.verbose and diff_text:
            print(diff_text)
        if not ok:
            feedback = f"delta check failed: {why}"
            prior_attempts.append({"attempt": attempt, "proposal": proposal, "failure": feedback, "_norm": norm_methods})
            trace(cfg, {"file": cfg.source_file.name, "section": f"{sec.start}-{sec.end}",
                        "attempt": attempt, "stage": "delta", "ok": False, "reason": why, "diff": diff_text})
            continue
        if cfg.dry_run:
            log("dry-run: not writing")
            return False, None
        target.parent.mkdir(parents=True, exist_ok=True)
        existed = target.exists()
        target.write_text(after, encoding="utf-8")
        try:
            run = coverage.run_tests(cfg)
        except KeyboardInterrupt:
            if existed:
                target.write_text(before, encoding="utf-8")
            else:
                target.unlink(missing_ok=True)
            raise
        after_sec_uncovered = len(sec_lines & set(run.uncovered)) if run.coverage is not None else before_sec_uncovered
        made_progress = (
            run.ok_build and not run.failed_tests and run.coverage is not None
            and (after_sec_uncovered < before_sec_uncovered or after_sec_uncovered == 0)
        )
        if made_progress:
            log(f"rerun passed; file coverage {run.coverage:.1f}% "
                f"(section uncovered: {before_sec_uncovered} -> {after_sec_uncovered})")
            trace(cfg, {"file": cfg.source_file.name, "section": f"{sec.start}-{sec.end}",
                        "attempt": attempt, "stage": "test", "ok": True, "coverage": run.coverage,
                        "diff": diff_text})
            return True, run
        if existed:
            target.write_text(before, encoding="utf-8")
        else:
            target.unlink(missing_ok=True)
        feedback = extract_feedback(run)
        prior_attempts.append({"attempt": attempt, "proposal": proposal, "failure": feedback, "_norm": norm_methods})
        log("reverted; " + feedback.replace("\n", "\n  "))
        trace(cfg, {"file": cfg.source_file.name, "section": f"{sec.start}-{sec.end}",
                    "attempt": attempt, "stage": "test", "ok": False, "feedback": feedback, "diff": diff_text})
    return False, None


def run_refactor_section(cfg: Config, model: str, sec: Section, skip_reason: str, target: Path,
                         baseline_cov: float) -> tuple[bool, coverage.TestRun | None]:
    """Opt-in (--refactor): extract a behavior-preserving pure helper/seam + test, with atomic rollback."""
    prior_attempts: list[dict] = []
    for attempt in range(1, cfg.attempts_per_section + 1):
        log(f"refactor section lines {sec.start}-{sec.end} ({skip_reason}), attempt {attempt}/{cfg.attempts_per_section}")
        ctx = context.build_context(cfg, None)
        proposal = agents.ask(cfg, model, agents.REFACTORER, {
            "skip_reason": skip_reason, "uncovered_section": sec.code, "context": ctx,
            "prior_attempts": [{k: v for k, v in p.items() if not k.startswith("_")} for p in prior_attempts]})
        if proposal.get("unrefactorable"):
            log(f"refactor skipped (already thin adapter): {proposal.get('summary', '')}")
            return False, None
        edits = proposal.get("edits", [])
        source_usings = [u for u in proposal.get("source_usings", []) if isinstance(u, str) and u.strip()]
        methods = [splice.unwrap_method(m) for m in proposal.get("methods", []) if isinstance(m, str) and m.strip()]
        usings = [u for u in proposal.get("usings", []) if isinstance(u, str) and u.strip()]
        summary = proposal.get("summary", "")
        if not methods or not all(splice.balanced(m) for m in methods):
            feedback = "no valid/balanced test methods returned alongside refactor"
            prior_attempts.append({"attempt": attempt, "proposal": proposal, "failure": feedback})
            log(f"refactor invalid: {feedback}")
            continue
        norm_key = json.dumps({"edits": edits, "methods": methods}, sort_keys=True)
        if any(p.get("_norm") == norm_key for p in prior_attempts):
            log("duplicate refactor proposal repeated; skipping remaining attempts for this section")
            return False, None
        src_before = cfg.source_file.read_text(encoding="utf-8")
        ok_src, src_after, src_why = splice.apply_source_edits(src_before, edits, source_usings)
        if not ok_src:
            feedback = f"source edit failed: {src_why}"
            prior_attempts.append({"attempt": attempt, "proposal": proposal, "failure": feedback, "_norm": norm_key})
            log(f"refactor edit FAIL: {src_why}")
            continue
        ok_rev, rev_why = splice.review_proposal(methods)
        if not ok_rev:
            feedback = f"test review rejected: {rev_why}"
            prior_attempts.append({"attempt": attempt, "proposal": proposal, "failure": feedback, "_norm": norm_key})
            log(f"refactor reviewer: reject - {rev_why}")
            continue
        test_before = target.read_text(encoding="utf-8") if target.exists() else \
            splice.skeleton(context.test_namespace(cfg), f"{cfg.source_file.stem}Tests", context.source_namespace(cfg))
        test_after = splice.splice_methods(test_before, usings, methods)
        ok_delta, delta_why = splice.delta_ok(test_before, test_after, usings)
        if not ok_delta:
            feedback = f"test delta check failed: {delta_why}"
            prior_attempts.append({"attempt": attempt, "proposal": proposal, "failure": feedback})
            log(f"refactor delta FAIL: {delta_why}")
            continue
        src_diff = splice.unified(src_before, src_after, cfg.source_file.name)
        test_diff = splice.unified(test_before, test_after, target.name)
        if cfg.verbose:
            log(f"refactor proposal: {summary}")
            print(src_diff)
            print(test_diff)
        if cfg.approve == "user":
            if input("[agent] apply this behavior-preserving refactor + test? [y/N] ").strip().lower() != "y":
                log("refactor rejected by user")
                return False, None
        if cfg.dry_run:
            log("dry-run: not writing refactor")
            return False, None
        target.parent.mkdir(parents=True, exist_ok=True)
        test_existed = target.exists()
        cfg.source_file.write_text(src_after, encoding="utf-8")
        target.write_text(test_after, encoding="utf-8")
        try:
            run = coverage.run_tests(cfg)
        except KeyboardInterrupt:
            cfg.source_file.write_text(src_before, encoding="utf-8")
            if test_existed:
                target.write_text(test_before, encoding="utf-8")
            else:
                target.unlink(missing_ok=True)
            raise
        if run.ok_build and not run.failed_tests and run.coverage is not None and run.coverage > baseline_cov:
            log(f"refactor passed; file coverage {baseline_cov:.1f}% -> {run.coverage:.1f}%")
            trace(cfg, {"file": cfg.source_file.name, "section": f"{sec.start}-{sec.end}",
                        "attempt": attempt, "stage": "refactor", "ok": True,
                        "coverage": run.coverage, "summary": summary,
                        "source_diff": src_diff, "test_diff": test_diff})
            return True, run
        cfg.source_file.write_text(src_before, encoding="utf-8")
        if test_existed:
            target.write_text(test_before, encoding="utf-8")
        else:
            target.unlink(missing_ok=True)
        feedback = extract_feedback(run) if (not run.ok_build or run.failed_tests) else \
            f"coverage did not improve ({baseline_cov:.1f}% -> {run.coverage})"
        prior_attempts.append({"attempt": attempt, "proposal": proposal, "failure": feedback, "_norm": norm_key})
        log("refactor reverted; " + feedback.replace("\n", "\n  "))
        trace(cfg, {"file": cfg.source_file.name, "section": f"{sec.start}-{sec.end}",
                    "attempt": attempt, "stage": "refactor", "ok": False, "feedback": feedback,
                    "source_diff": src_diff, "test_diff": test_diff})
    return False, None


def run_file(cfg: Config, model: str) -> dict:
    target = context.test_file_path(cfg)
    log(f"target test file: {target.relative_to(REPO_ROOT).as_posix()}")
    run = coverage.run_tests(cfg)
    if not run.ok_build:
        log("test project failed to build/restore:\n" + "\n".join(run.output.splitlines()[-15:]))
        return {"file": str(cfg.source_file), "error": "build failed"}
    if run.coverage is None:
        # Untested file: not in the report at all. Treat every code-like line as uncovered (0%).
        run.uncovered = coverage.executable_lines(cfg.source_file)
        run.coverage = 0.0
        log(f"{cfg.source_file.name}: no coverage data; treating as untested (0%)")
    start_cov = run.coverage
    current_cov = run.coverage
    current_uncovered = set(run.uncovered)
    log(f"{cfg.source_file.name}: {current_cov:.1f}% ({len(run.uncovered)} uncovered lines)")
    if not run.uncovered or current_cov >= cfg.threshold:
        log(f"already at {current_cov:.1f}% (>= {cfg.threshold:.1f}%); skipping")
        return {"file": cfg.source_file.relative_to(REPO_ROOT).as_posix(), "start": start_cov,
                "end": current_cov, "covered_sections": [], "failed_sections": [], "skipped": {}}
    secs = make_sections(cfg, run.uncovered)
    class_decls = [
        l.strip() for l in context.read(cfg.source_file).splitlines()
        if any(tok in l for tok in ("class ", "struct ", "interface ")) and not l.strip().startswith("//")
    ]
    plan = agents.ask(cfg, model, agents.PLANNER, {
        "file": cfg.source_file.name,
        "class_declarations": class_decls,
        "sections": [{"id": s.id, "code": s.code} for s in secs],
    })
    chosen = {p["id"]: p.get("intent", "") for p in plan.get("sections", []) if isinstance(p, dict) and "id" in p}
    skipped = {p["id"]: p.get("reason", "") for p in plan.get("skipped", []) if isinstance(p, dict) and "id" in p}
    if not chosen and not skipped:
        chosen = {s.id: "cover these lines" for s in secs}
    if cfg.verbose:
        log(f"planner: {len(chosen)} section(s) selected, {len(skipped)} skipped")
        for sid, reason in skipped.items():
            log(f"  skip section {sid}: {reason}")
    done, failed = [], []
    for sec in secs:
        if current_cov is not None and current_cov >= cfg.threshold:
            log(f"threshold {cfg.threshold:.1f}% reached ({current_cov:.1f}%); stopping file")
            break
        if sec.id in chosen:
            sec.intent = chosen[sec.id]
            ok, new_run = run_section(cfg, model, sec, target, current_uncovered)
        elif cfg.refactor and sec.id in skipped:
            ok, new_run = run_refactor_section(cfg, model, sec, skipped[sec.id], target, current_cov or 0.0)
        else:
            continue
        if ok and new_run is not None:
            done.append(f"{sec.start}-{sec.end}")
            current_cov = new_run.coverage
            current_uncovered = set(new_run.uncovered)
        else:
            failed.append(f"{sec.start}-{sec.end}")
        if cfg.dry_run:
            break
    final = coverage.run_tests(cfg)
    return {"file": cfg.source_file.relative_to(REPO_ROOT).as_posix(), "start": start_cov,
            "end": final.coverage, "covered_sections": done, "failed_sections": failed,
            "skipped": {str(k): v for k, v in skipped.items()}}


def run(cfg: Config, request: str) -> int:
    model = ollama.pick_model(cfg)
    log(f"model: {model}")
    try:
        files = resolve.resolve(cfg, model, request)
        if not files:
            log(f"no files matched {request!r}"); return 2
        log("files: " + ", ".join(p.name for p in files))
        results = []
        for f in files:
            cfg.source_file = f
            results.append(run_file(cfg, model))
        cfg.results_dir.mkdir(parents=True, exist_ok=True)
        report = cfg.results_dir / "agent-report.json"
        report.write_text(json.dumps(results, indent=2), encoding="utf-8")
        log(f"summary written to {report}")
        for r in results:
            print(json.dumps(r))
        return 0
    finally:
        ollama.unload_model(cfg, model)


