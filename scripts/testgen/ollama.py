"""Ollama chat call with GPU settings; reuses model/VRAM selection from the translations package."""
from __future__ import annotations

import json
import re
import urllib.request
from typing import Optional

from translations.ollama_client import (DEFAULT_MODEL_TIERS, detect_gpu_vram_bytes,
                                        list_ollama_models, select_ollama_model)

from .config import Config

CODER_TIERS = (
    "qwen4:35b-a3b",
    "hf.co/bartowski/Nemotron-Labs-Cascade-3-30B-A3B-GGUF:Q4_0",
    "qwen3.6:35b-a3b",
    "qwen3-coder:30b",
    "qwen3-coder-next",
    "glm-4.7-flash",
    "gemma4:12b",
    "qwen3.5:9b",
    "qwen3.8:27b",
    "qwen2.5-coder:32b",
    "qwen2.5-coder:14b",
    "qwen2.5-coder:7b",
) + DEFAULT_MODEL_TIERS


def pick_model(cfg: Config) -> str:
    return select_ollama_model(list_ollama_models(cfg.ollama_url), CODER_TIERS, cfg.model,
                               detect_gpu_vram_bytes())


def _post(cfg: Config, path: str, body: Optional[dict]) -> dict:
    url = f"{cfg.ollama_url.rstrip('/')}{path}"
    req = urllib.request.Request(url, data=json.dumps(body).encode() if body is not None else None,
                                 headers={"Content-Type": "application/json"},
                                 method="POST" if body is not None else "GET")
    with urllib.request.urlopen(req, timeout=cfg.request_timeout) as r:
        return json.loads(r.read().decode())


def gpu_report(cfg: Config, model: str) -> str:
    """Report how much of the loaded model sits in VRAM (warn if CPU-spilled)."""
    for m in _post(cfg, "/api/ps", None).get("models", []):
        if m.get("name") == model or m.get("model") == model:
            size, vram = m.get("size", 0), m.get("size_vram", 0)
            pct = 100 * vram / size if size else 0
            return f"{model}: {pct:.0f}% in VRAM" + ("" if pct >= 99 else "  [WARN: partly on CPU, lower num_ctx or use smaller model]")
    return f"{model}: not reported by /api/ps"


def chat(cfg: Config, model: str, system: str, user: str, json_mode: bool = False) -> str:
    body = {"model": model, "stream": False, "keep_alive": cfg.keep_alive, **({"format": "json"} if json_mode else {}),
            "options": {"temperature": cfg.temperature, "num_ctx": cfg.num_ctx, "num_gpu": cfg.num_gpu},
            "messages": [{"role": "system", "content": system}, {"role": "user", "content": user}]}
    return _post(cfg, "/api/chat", body).get("message", {}).get("content", "")


def unload_model(cfg: Config, model: str) -> None:
    """Ask Ollama to unload the model (keep_alive=0) so GPU VRAM is freed immediately."""
    try:
        _post(cfg, "/api/chat", {"model": model, "keep_alive": 0, "messages": []})
    except Exception:
        pass


def extract_csharp(reply: str) -> Optional[str]:
    m = re.findall(r"```(?:csharp|cs|c#)?\s*\n(.*?)```", reply, re.S | re.I)
    return max(m, key=len).strip() + "\n" if m else None

