"""Terminal color helpers and single-line TTY progress spinner."""

from __future__ import annotations

import os
import sys
import threading
import time
from typing import Optional

ANSI_RESET = "\033[0m"
ANSI_RED = "\033[31m"
ANSI_GREEN = "\033[32m"
ANSI_YELLOW = "\033[33m"
ANSI_CYAN = "\033[36m"
ANSI_MAGENTA = "\033[35m"
ANSI_DIM = "\033[2m"


def use_color(stream=None) -> bool:
    if os.environ.get("NO_COLOR"):
        return False
    if os.environ.get("FORCE_COLOR"):
        return True
    target = stream if stream is not None else sys.stdout
    return hasattr(target, "isatty") and target.isatty()


def colorize(text: str, code: str, stream=None) -> str:
    if not use_color(stream):
        return text
    return f"{code}{text}{ANSI_RESET}"


class BatchSpinner:
    """Single-line TTY progress loader that updates in place without spamming scrollback."""

    FRAMES = ("|", "/", "-", "\\")

    def __init__(self, enabled: bool) -> None:
        self.enabled = enabled
        self._stop = threading.Event()
        self._lock = threading.Lock()
        self._message = ""
        self._started_at = time.monotonic()
        self._thread: Optional[threading.Thread] = None

    def start(self, message: str) -> None:
        if not self.enabled:
            return
        self._message = message
        self._started_at = time.monotonic()
        self._stop.clear()
        self._thread = threading.Thread(target=self._run, daemon=True)
        self._thread.start()

    def update(self, message: str) -> None:
        with self._lock:
            self._message = message

    def _run(self) -> None:
        i = 0
        while not self._stop.is_set():
            with self._lock:
                msg = self._message
            elapsed = time.monotonic() - self._started_at
            frame = colorize(self.FRAMES[i % len(self.FRAMES)], ANSI_CYAN)
            timer = colorize(f"{elapsed:.1f}s", ANSI_DIM)
            sys.stdout.write(f"\r\033[2K  {frame} {msg} {timer}")
            sys.stdout.flush()
            i += 1
            self._stop.wait(0.1)

    def stop(self, final_line: Optional[str] = None) -> None:
        if not self.enabled:
            if final_line:
                print(final_line, flush=True)
            return
        self._stop.set()
        if self._thread is not None:
            self._thread.join(timeout=0.5)
        sys.stdout.write("\r\033[2K")
        if final_line:
            sys.stdout.write(final_line + "\n")
        sys.stdout.flush()
