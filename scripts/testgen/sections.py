"""Step 3/4 helpers: split uncovered lines into sections the planner can choose from."""
from __future__ import annotations

from dataclasses import dataclass
from typing import List

from .config import Config
from .context import group_ranges, read


@dataclass
class Section:
    id: int
    start: int
    end: int
    code: str
    intent: str = ""


def make_sections(cfg: Config, uncovered: List[int], max_span: int = 40) -> List[Section]:
    src = read(cfg.source_file).splitlines()
    out: List[Section] = []
    for a, b in group_ranges(uncovered):
        for s in range(a, b + 1, max_span):
            e = min(b, s + max_span - 1)
            lo, hi = max(1, s - 4), min(len(src), e + 1)
            code = "\n".join(f"{i}: {src[i-1]}" for i in range(lo, hi + 1))
            out.append(Section(len(out), s, e, code))
    return out
