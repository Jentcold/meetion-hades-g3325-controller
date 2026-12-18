"""Macros: model, global 12-slot store, recorder with real timing, upload packets."""
from __future__ import annotations

import json
import os
import time
from dataclasses import asdict, dataclass, field
from pathlib import Path
from typing import Callable

from .protocol import Packet, encode_macro, macro_cmds

SLOTS = range(1, 13)


@dataclass
class Macro:
    name: str
    slot: int
    steps: list[tuple[int, int]] = field(default_factory=list)   # (type, value): 0 delay ms, 1/2 key, 3/4 mouse
    repeat: int = 1


class MacroStore:
    def __init__(self, path: Path):
        self.path = Path(path)

    def load(self) -> list[Macro]:
        try:
            data = json.loads(self.path.read_text(encoding="utf-8"))
            return [Macro(m["name"], m["slot"], [tuple(s) for s in m["steps"]], m.get("repeat", 1)) for m in data]
        except (OSError, ValueError, KeyError, TypeError):
            return []

    def save(self, macros: list[Macro]) -> None:
        self.path.parent.mkdir(parents=True, exist_ok=True)
        tmp = self.path.with_name(self.path.name + ".tmp")
        tmp.write_text(json.dumps([asdict(m) for m in macros], indent=1), encoding="utf-8")
        os.replace(tmp, self.path)

    @staticmethod
    def free_slot(macros: list[Macro]) -> int | None:
        used = {m.slot for m in macros}
        return next((s for s in SLOTS if s not in used), None)


class Recorder:
    def __init__(self, clock: Callable[[], float] = time.monotonic, record_timing: bool = True):
        self._clock, self.record_timing = clock, record_timing
        self._steps: list[tuple[int, int]] = []
        self._last: float | None = None

    def _add(self, typ: int, value: int) -> None:
        now = self._clock()
        if self.record_timing and self._last is not None:
            ms = int(round((now - self._last) * 100)) * 10
            if ms > 0:
                self._steps.append((0, ms))
        self._last = now
        self._steps.append((typ, value))

    def key(self, down: bool, usage: int) -> None:
        self._add(1 if down else 2, usage)

    def mouse(self, down: bool, code: int) -> None:
        self._add(3 if down else 4, code)

    def stop(self) -> list[tuple[int, int]]:
        steps, self._steps, self._last = self._steps, [], None
        return steps


def upload_packets(m: Macro) -> list[Packet]:
    return macro_cmds(m.slot, encode_macro(m.steps, m.repeat))
