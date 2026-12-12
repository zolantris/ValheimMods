"""Step 7/8: deterministic file edits and delta verification (no LLM trust needed)."""
from __future__ import annotations

import difflib
import re
import textwrap
from pathlib import Path
from typing import List, Tuple


def balanced(code: str) -> bool:
    return code.count("{") == code.count("}") and code.count("(") == code.count(")")


def skeleton(namespace: str, cls: str, source_ns: str = "") -> str:
    src_using = f"using global::{source_ns};\n" if source_ns else ""
    return (f"using NUnit.Framework;\nusing NSubstitute;\nusing System;\n{src_using}\nnamespace {namespace}\n{{\n"
            f"  [TestFixture]\n  public class {cls}\n  {{\n  }}\n}}\n")


def splice_methods(text: str, usings: List[str], methods: List[str]) -> str:
    """Insert new methods before the fixture's closing brace line; skip duplicate method names; add missing usings."""
    existing_names = set(re.findall(r"\b(?:public|private|internal)\s+(?:async\s+)?(?:void|Task)\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(", text))
    idx = text.rstrip().rfind("}")                      # namespace close (file-scoped ns: class close)
    ns_match = re.search(r"namespace[^\n]*", text)
    if ns_match and ";" not in ns_match.group(0):
        close_cls = text.rfind("}", 0, idx)
    else:
        close_cls = idx
    # Insert before the start of the line containing close_cls so the existing '}' line is untouched.
    line_start = text.rfind("\n", 0, close_cls) + 1
    # Split multi-method blobs (when the LLM returns several [Test] methods in one string)
    expanded: List[str] = []
    for m in methods:
        parts = [p.strip("\r\n") for p in re.split(r"(?m)(?=^\s*\[Test(?:Case)?\b)", m) if p.strip()]
        expanded.extend(parts or [m])
    formatted = []
    for m in expanded:
        dedented = textwrap.dedent(m.strip("\r\n"))
        m_names = re.findall(r"\b(?:public|private|internal)\s+(?:async\s+)?(?:void|Task)\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(", dedented)
        if m_names and all(n in existing_names for n in m_names):
            continue
        existing_names.update(m_names)
        indented = "\n".join("    " + l if l.strip() else "" for l in dedented.splitlines())
        formatted.append(indented)
    if formatted:
        body = "\n\n".join(formatted)
        prefix = text[:line_start]
        sep = "" if prefix.endswith("\n\n") else "\n"
        text = prefix + sep + body + "\n" + text[line_start:]
    for u in usings:
        u_clean = u.strip()
        if u_clean and u_clean not in text:
            text = u_clean + "\n" + text
    return text


def diff_lines(before: str, after: str) -> Tuple[List[str], List[str]]:
    added, removed = [], []
    for l in difflib.unified_diff(before.splitlines(), after.splitlines(), lineterm="", n=0):
        if l.startswith("+") and not l.startswith("+++"):
            added.append(l[1:])
        elif l.startswith("-") and not l.startswith("---"):
            removed.append(l[1:])
    return added, removed


def unified(before: str, after: str, name: str) -> str:
    return "\n".join(difflib.unified_diff(before.splitlines(), after.splitlines(), name, name, lineterm="", n=2))


_BANNED_TYPES = (
    "GameObject|Transform|MonoBehaviour|BaseUnityPlugin|ScriptableObject|"
    "Rigidbody|Collider|Physics|ZNetView|ZDO|ZDOMan|ZNetScene|ZNet|ZRoutedRpc"
)
_BANNED_INST_RE = re.compile(
    rf"\b(?:new\s+(?:{_BANNED_TYPES})\b|Substitute\.For\s*<\s*(?:{_BANNED_TYPES})\s*>)"
)
_WRAPPER_RE = re.compile(r"^\s*(?:\[TestFixture\]|namespace\s+|(?:public|internal)\s+(?:sealed\s+|partial\s+)?class\s+)", re.M)
_SLEEP_RE = re.compile(r"\b(?:Thread\.Sleep|Task\.Delay)\s*\(")
_UNSEEDED_RNG_RE = re.compile(r"\bnew\s+(?:System\.)?Random\s*\(\s*\)")
_ASSERT_RE = re.compile(r"\b(?:Assert\.|StringAssert\.|CollectionAssert\.|Received\s*\(|DidNotReceive\s*\()")


def unwrap_method(method: str) -> str:
    """If the LLM wrapped [Test] methods in a class/namespace/[TestFixture], extract the inner body."""
    if not _WRAPPER_RE.search(method):
        return method
    first = method.find("{")
    last = method.rfind("}")
    if first != -1 and last > first:
        inner = method[first + 1:last].strip()
        # Handle namespace { class { ... } }
        if _WRAPPER_RE.search(inner):
            return unwrap_method(inner)
        if "[Test" in inner:
            return inner
    return method


def review_proposal(methods: List[str]) -> Tuple[bool, str]:
    """Deterministic pre-compile review (no LLM hallucinations)."""
    for m in methods:
        # Strip single-line comments so comments don't trigger false positives
        code = re.sub(r"//[^\n]*", "", m)
        if _WRAPPER_RE.search(code):
            return False, "proposal wraps methods in a class/namespace/[TestFixture]; return ONLY [Test] methods"
        hit = _BANNED_INST_RE.search(code)
        if hit:
            return False, f"instantiates or mocks concrete Unity/Valheim type: {hit.group(0)}"
        if _SLEEP_RE.search(code):
            return False, "uses Thread.Sleep or Task.Delay"
        if _UNSEEDED_RNG_RE.search(code):
            return False, "uses unseeded new Random(); pass a fixed seed"
        if not _ASSERT_RE.search(code):
            return False, "smoke-only test with no Assert / Received verification"
    return True, "deterministic checks passed"


def apply_source_edits(source: str, edits: List[dict], source_usings: List[str] | None = None) -> Tuple[bool, str, str]:
    """Deterministically apply exact target->replacement edits to a production C# file."""
    if not edits:
        return False, source, "no source edits provided"
    updated = source
    for idx, edit in enumerate(edits):
        if not isinstance(edit, dict):
            return False, source, f"edit #{idx} is not an object"
        target = edit.get("target", "")
        replacement = edit.get("replacement", "")
        if not isinstance(target, str) or not target.strip() or not isinstance(replacement, str):
            return False, source, f"edit #{idx} missing valid target/replacement"
        count = updated.count(target)
        if count == 0:
            return False, source, f"edit #{idx} target not found verbatim in source"
        if count > 1:
            return False, source, f"edit #{idx} target matched {count} places (ambiguous)"
        updated = updated.replace(target, replacement, 1)
    # Auto-add using System; if Action< / Func< was introduced without it
    needed_usings = list(source_usings or [])
    if re.search(r"\b(?:Action|Func)\s*<", updated) and "using System;" not in updated:
        needed_usings.append("using System;")
    for u in needed_usings:
        u_clean = u.strip()
        if u_clean and u_clean not in updated:
            updated = u_clean + "\n" + updated
    if updated == source:
        return False, source, "edits produced no change"
    if not balanced(updated):
        return False, source, "refactored source has unbalanced braces/parens"
    return True, updated, f"{len(edits)} edit(s) applied"


def delta_ok(before: str, after: str, allowed_usings: List[str]) -> Tuple[bool, str]:
    """Only additions allowed (plus new usings); any removed non-blank line is a violation."""
    added, removed = diff_lines(before, after)
    removed = [r for r in removed if r.strip()]
    if removed:
        return False, f"{len(removed)} existing line(s) removed/changed, e.g. {removed[0].strip()!r}"
    if not added:
        return False, "no lines added"
    if not balanced(after):
        return False, "unbalanced braces/parens"
    return True, f"{len(added)} line(s) added"
