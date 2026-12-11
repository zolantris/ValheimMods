"""Local-agent roles (all backed by Ollama). Each role = system prompt + JSON contract."""
from __future__ import annotations

import json
from typing import Any, List

from . import ollama
from .config import Config

RESOLVER = ("You map a user request to C# source files. Given the request and candidate paths, "
            'return JSON {"files": [<paths chosen from candidates>]}. Never invent paths.')
PLANNER = ("You plan unit tests. Given uncovered code sections of a C# file, pick which sections are testable "
           "offline (pure logic; NOT GameObject/Transform/ZNetView/ZDO/Physics) and order them. "
           'Return JSON {"sections": [{"id": <int>, "intent": "<what to test>"}], "skipped": [{"id": <int>, "reason": "<why>"}]}.')
PROPOSER = ("You write NUnit 3 test methods (C# .NET 8, NSubstitute allowed) for ONE uncovered code section. "
            "Use only members visible in the provided source/signatures. Assert real behavior, never buggy behavior. "
            'Return JSON {"usings": ["using X;"], "methods": ["<full [Test] method source>", ...]}. '
            "Return ONLY new methods, not the class or namespace.")
REVIEWER = ("You are a strict reviewer of proposed NUnit tests. Reject if: they call members not in the provided "
            "source/signatures, instantiate Unity native types (GameObject, Transform, MonoBehaviour, ZNetView), "
            "assert implausible values, use sleeps/randomness without seeds, or would not compile. "
            'Return JSON {"verdict": "accept" | "reject", "reason": "<short>"}.')
DELTA = ("You verify a code diff matches intent. Given the intent and a unified diff, return JSON "
         '{"ok": true|false, "reason": "<short>"}. ok=false if anything unrelated to the intent changed.')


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
