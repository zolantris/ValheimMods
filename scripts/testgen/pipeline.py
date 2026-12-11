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


def approve(cfg: Config, model: str, sec: Section, proposal: dict) -> bool:
    review = agents.ask(cfg, model, agents.REVIEWER, {
        "section": sec.code, "proposal": proposal, "intent": sec.intent,
        "source": context.read(cfg.source_file)[: cfg.max_context_chars // 3],
        "signatures": context.dependency_signatures(cfg, cfg.max_context_chars // 4)})
    verdict, reason = review.get("verdict", "reject"), review.get("reason", "")
    log(f"reviewer: {verdict} - {reason}")
    if cfg.approve == "user":
        print(json.dumps(proposal, indent=1))
        return input("[agent] apply this proposal? [y/N] ").strip().lower() == "y"
    return verdict == "accept"


def run_section(cfg: Config, model: str, sec: Section, target: Path) -> bool:
    feedback = ""
    for attempt in range(1, cfg.attempts_per_section + 1):
        log(f"section lines {sec.start}-{sec.end}, attempt {attempt}/{cfg.attempts_per_section}")
        ctx = context.build_context(cfg, None)
        proposal = agents.ask(cfg, model, agents.PROPOSER, {
            "intent": sec.intent, "uncovered_section": sec.code, "context": ctx, "previous_failure": feedback})
        methods = [m for m in proposal.get("methods", []) if isinstance(m, str) and m.strip()]
        if not methods or not all(splice.balanced(m) for m in methods):
            feedback = "no valid/balanced methods returned"
            continue
        if not approve(cfg, model, sec, proposal):
            feedback = "proposal rejected by reviewer/user; propose something different"
            continue
        before = target.read_text(encoding="utf-8") if target.exists() else \
            splice.skeleton("ValheimVehicles.Tests.AiGenerated", f"{cfg.source_file.stem}Tests")
        after = splice.splice_methods(before, proposal.get("usings", []), methods)
        ok, why = splice.delta_ok(before, after, proposal.get("usings", []))
        if ok:  # LLM sanity check on top of deterministic check
            chk = agents.ask(cfg, model, agents.DELTA, {
                "intent": sec.intent, "diff": splice.unified(before, after, target.name)})
            ok, why = chk.get("ok", True), chk.get("reason", why)
        log(f"delta check: {'ok' if ok else 'FAIL'} - {why}")
        if not ok:
            feedback = f"delta check failed: {why}"
            continue
        if cfg.dry_run:
            log("dry-run: not writing"); return False
        target.parent.mkdir(parents=True, exist_ok=True)
        existed = target.exists()
        target.write_text(after, encoding="utf-8")
        run = coverage.run_tests(cfg)
        covered = run.ok_build and not run.failed_tests and not (
            set(range(sec.start, sec.end + 1)) & set(run.uncovered)) and run.coverage is not None
        if covered:
            log(f"rerun passed; file coverage {run.coverage:.1f}%")
            return True
        if existed:
            target.write_text(before, encoding="utf-8")
        else:
            target.unlink(missing_ok=True)
        feedback = ("compile errors:\n" + "\n".join(sorted({l for l in run.output.splitlines() if 'error CS' in l})[:10])
                    if not run.ok_build else
                    "tests failed:\n" + "\n".join([l for l in run.output.splitlines() if 'Failed ' in l][:10])
                    if run.failed_tests else "lines still uncovered after tests ran")
        log(f"reverted; feedback: {feedback.splitlines()[0]}")
    return False


def run_file(cfg: Config, model: str) -> dict:
    target = context.test_file_path(cfg)
    run = coverage.run_tests(cfg)
    if run.coverage is None:
        log("no coverage data for this file (not instrumented?)"); return {"file": str(cfg.source_file), "error": "no coverage"}
    log(f"{cfg.source_file.name}: {run.coverage:.1f}% ({len(run.uncovered)} uncovered lines)")
    secs = make_sections(cfg, run.uncovered)
    plan = agents.ask(cfg, model, agents.PLANNER, {"sections": [{"id": s.id, "code": s.code} for s in secs]})
    chosen = {p["id"]: p.get("intent", "") for p in plan.get("sections", []) if isinstance(p, dict) and "id" in p}
    skipped = {p["id"]: p.get("reason", "") for p in plan.get("skipped", []) if isinstance(p, dict) and "id" in p}
    if not chosen:
        chosen = {s.id: "cover these lines" for s in secs if s.id not in skipped}
    done, failed = [], []
    for sec in secs:
        if run.coverage is not None and run.coverage >= cfg.threshold:
            break
        if sec.id not in chosen:
            continue
        sec.intent = chosen[sec.id]
        (done if run_section(cfg, model, sec, target) else failed).append(f"{sec.start}-{sec.end}")
        if cfg.dry_run:
            break
    final = coverage.run_tests(cfg)
    return {"file": cfg.source_file.relative_to(REPO_ROOT).as_posix(), "start": run.coverage,
            "end": final.coverage, "covered_sections": done, "failed_sections": failed,
            "skipped": {str(k): v for k, v in skipped.items()}}


def run(cfg: Config, request: str) -> int:
    model = ollama.pick_model(cfg)
    log(f"model: {model}")
    files = resolve.resolve(cfg, model, request)
    if not files:
        log(f"no files matched {request!r}"); return 2
    log("files: " + ", ".join(p.name for p in files))
    results = []
    for f in files:
        cfg.source_file = f
        results.append(run_file(cfg, model))
    cfg.results_dir.mkdir(parents=True, exist_ok=True)
    report = cfg.results_dir.parent / "agent-report.json"
    report.write_text(json.dumps(results, indent=2), encoding="utf-8")
    log(f"summary written to {report}")
    for r in results:
        print(json.dumps(r))
    return 0
