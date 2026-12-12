"""Local-agent roles (all backed by Ollama). Each role = system prompt + JSON contract."""
from __future__ import annotations

import json
from typing import Any, List

from . import ollama
from .config import Config, REPO_ROOT


def _load_skill_guidance() -> str:
    """Load the repo's csharp-coverage-audit skill so local agents stay aligned with repo standards."""
    skill_path = REPO_ROOT / ".agents" / "skills" / "csharp-coverage-audit" / "SKILL.md"
    if not skill_path.exists():
        return ""
    text = skill_path.read_text(encoding="utf-8", errors="replace").strip()
    if text.startswith("---"):
        parts = text.split("---", 2)
        if len(parts) == 3:
            text = parts[2].strip()
    return "\n\n## Repository Test Coverage & Quality Guidelines\n" + text


SKILL_GUIDANCE = _load_skill_guidance()

RESOLVER = ("You map a user request to C# source files. Given the request and candidate paths, "
            'return JSON {"files": [<paths chosen from candidates>]}. Never invent paths.')
PLANNER = ("You plan offline NUnit 3 unit tests for a Valheim/Unity C# mod repo. "
           "CORE RULE: We DO NOT test Unity/Valheim/BepInEx engine APIs directly — code MUST be pure C# or behind an interface/abstraction seam to be tested offline. "
           "Given class_declarations and uncovered code sections of a C# file, pick ONLY sections testable offline without a Unity runtime: "
           "pure logic, math, helpers, state machines, config parsing, and classes/methods with explicit C# interface seams (mockable with NSubstitute). "
           "SKIP any section that:\n"
           "- Is an instance method/property on a class inheriting from MonoBehaviour, BaseUnityPlugin, or ScriptableObject (unless it is a pure static helper with no engine types).\n"
           "- Takes, returns, or instantiates Unity/Valheim/BepInEx native or concrete engine types without an interface abstraction "
           "(GameObject, Transform, MonoBehaviour, BaseUnityPlugin, ScriptableObject, Rigidbody, Collider, Physics, ZNetView, ZDO, ZDOMan, ZNetScene, ZNet, ZRoutedRpc, Player, Piece, Harmony patches). "
           "Note: NSubstitute CANNOT mock concrete Unity/Valheim classes like ZDO or MonoBehaviour.\n"
           'Return JSON {"sections": [{"id": <int>, "intent": "<what to test>"}], "skipped": [{"id": <int>, "reason": "<why>"}]}.')
PROPOSER = ("You write NUnit 3 test methods (C# .NET 8, NSubstitute allowed) for ONE uncovered code section. "
            "Rules:\n"
            "- CORE RULE: We DO NOT test Unity/Valheim/BepInEx engine APIs directly; code must be pure C# or behind an interface abstraction. "
            "Real UnityEngine value types (Vector3, Quaternion, Bounds, Mathf, Matrix4x4, Color) work offline. "
            "NEVER instantiate or Substitute.For<T>() concrete Unity/Valheim/BepInEx types (GameObject, Transform, MonoBehaviour, BaseUnityPlugin, "
            "ScriptableObject, Rigidbody, Collider, Physics, ZNetView, ZDO, ZDOMan, ZNetScene, ZNet, ZRoutedRpc).\n"
            "- Use ONLY members/types visible in the provided source/signatures; never invent APIs.\n"
            "- Assert real intended behavior and edge cases (null/empty, NaN/infinity, boundaries, clamps) using Assert.That(...); "
            "never assert buggy behavior as correct.\n"
            "- Keep tests deterministic (fixed Random seeds; restore any static state in try/finally) and avoid duplicate method names.\n"
            "- If prior_attempts is non-empty, inspect the exact code and failure reason from earlier attempts and fix the root cause without repeating the same mistake.\n"
            "- Return ONLY new [Test]/[TestCase] method definitions (not the class, namespace, or duplicate usings).\n"
            'Return JSON {"usings": ["using X;"], "methods": ["<full [Test] method source>", ...]}.'
            + SKILL_GUIDANCE)
REVIEWER = ("You are a strict reviewer of proposed NUnit 3 tests. Reject if they: "
            "(1) call members not in the provided source/signatures, "
            "(2) instantiate or Substitute.For<T>() concrete Unity/Valheim/BepInEx native types (GameObject, Transform, MonoBehaviour, BaseUnityPlugin, "
            "ScriptableObject, Rigidbody, Collider, Physics, ZNetView, ZDO, ZDOMan, ZNetScene, ZNet, ZRoutedRpc), "
            "(3) assert implausible or buggy values, are smoke-only (assertion-free), tautological, or mock the SUT itself, "
            "(4) use sleeps or unseeded randomness, or "
            "(5) have obvious C# syntax/compile errors or wrap methods in a class/namespace. "
            'Return JSON {"verdict": "accept" | "reject", "reason": "<short specific reason>"}.'
            + SKILL_GUIDANCE)
DELTA = ("You verify a code diff matches intent. Given the intent and a unified diff, return JSON "
         '{"ok": true|false, "reason": "<short>"}. ok=false if anything unrelated to the intent changed.')
REFACTORER = ("You perform STRICTLY BEHAVIOR-PRESERVING structural refactoring of C# Valheim/Unity mod code "
              "to make an untestable Unity-coupled section testable offline, AND write NUnit 3 tests for the extracted seam.\n"
              "Rules:\n"
              "- DO NOT change runtime behavior, return values, side effects, public method signatures, [SerializeField] fields, "
              "or Harmony patch targets/signatures.\n"
              "- Allowed structural refactoring patterns (choose the smallest one that fits):\n"
              "  (1) Callback/Delegate Seam: When a method calls an external engine/logger/IO API directly, add a 'public static' "
              "overload accepting an Action<...> or Func<...> sink/provider, and have the original public method delegate to it.\n"
              "  (2) Pure Value Extraction: When a method takes a concrete engine object (e.g. plugin, component, network object) "
              "just to read scalar fields and run logic, extract a 'public static' helper taking those plain C# values "
              "(bool, int, string, Vector3, etc.) and have the original method forward them.\n"
              "  (3) Interface / Coordinator Seam: When a MonoBehaviour/controller mixes orchestration state with engine singletons, "
              "extract a plain C# helper/coordinator or 'public interface' seam in the production file so the logic can be "
              "instantiated with 'new' and mocked with NSubstitute offline while the original class delegates to it.\n"
              "- Keep edits minimal and exact: each entry in 'edits' must have 'target' matching existing source text verbatim "
              "and 'replacement' as the drop-in replacement. Put any new 'public interface' or 'public static' seam in the "
              "PRODUCTION file (never in the test file), and keep the original public method signature intact.\n"
              "- Write NUnit 3 [Test] methods (in 'methods') that test the extracted pure helper or interface seam offline "
              "with explicit Assert.That(...) or .Received() assertions (NEVER instantiate or Substitute.For<T>() concrete Unity/Valheim/BepInEx types).\n"
              "- Example (external Logger API seam):\n"
              "  Production edit: change `public static void List(bool log = true) { if (log) Logger.LogInfo(x); }` to "
              "`public static void List(bool log = true) => List(log, Logger.LogInfo); public static void List(bool log, Action<string> sink) { if (log) sink(x); }`\n"
              "  Test method: `[Test] public void List_LogsEntries() { var logs = new List<string>(); MyClass.List(true, logs.Add); Assert.That(logs.Count, Is.GreaterThan(0)); }`\n"
              "- If the section is ALREADY a 1-line Unity/BepInEx adapter that simply delegates to an existing pure C# overload "
              "(nothing left to extract), return {\"unrefactorable\": true, \"summary\": \"<why>\"}.\n"
              "- If prior_attempts is non-empty, inspect the exact failure reason and fix the root cause.\n"
              'Return JSON {"summary": "<short>", "edits": [{"target": "<exact>", "replacement": "<new>"}], '
              '"usings": ["using X;"], "methods": ["<full [Test] method source>", ...]}.'
              + SKILL_GUIDANCE)


def ask(cfg: Config, model: str, system: str, payload: Any) -> dict:
    user = payload if isinstance(payload, str) else json.dumps(payload, indent=1)
    for _ in range(2):
        try:
            data = json.loads(ollama.chat(cfg, model, system, user, json_mode=True))
            if isinstance(data, dict):
                return data
        except (ValueError, json.JSONDecodeError):
            continue
    return {}
