"""Step 7/8: deterministic file edits and delta verification (no LLM trust needed)."""
from __future__ import annotations

import difflib
import re
from pathlib import Path
from typing import List, Tuple


def balanced(code: str) -> bool:
    return code.count("{") == code.count("}") and code.count("(") == code.count(")")


def skeleton(namespace: str, cls: str) -> str:
    return (f"using NUnit.Framework;\nusing NSubstitute;\nusing System;\n\nnamespace {namespace}\n{{\n"
            f"  [TestFixture]\n  public class {cls}\n  {{\n  }}\n}}\n")


def splice_methods(text: str, usings: List[str], methods: List[str]) -> str:
    """Insert methods before the fixture's closing braces; add missing usings at the top."""
    idx = text.rstrip().rfind("}")                      # namespace close (file-scoped ns: class close)
    close_cls = text.rfind("}", 0, idx) if text.count("namespace") and "namespace" in text and ";" not in \
        re.search(r"namespace[^\n]*", text).group(0) else idx
    body = "\n".join("    " + l if l.strip() else l for m in methods for l in (m.strip() + "\n").splitlines())
    text = text[:close_cls] + "\n" + body + "\n  " + text[close_cls:]
    for u in usings:
        if u.strip() and u.strip() not in text:
            text = u.strip() + "\n" + text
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
