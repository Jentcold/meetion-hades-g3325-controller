"""Profiles: data model, JSON store (atomic, with backup), and read-only import of the vendor app's files."""
from __future__ import annotations

import json
import os
import re
import uuid
from dataclasses import asdict, dataclass, field
from pathlib import Path
from typing import Callable

from .bindings import Binding, from_wire, matrix_cmds
from .effects import EffectTable, effect_packet
from .protocol import Packet, colors_cmds, current_dpi_cmd, dpi_cmds, report_rate_cmd

DEFAULT_SNAPS = [200, 400, 800, 1000, 1200, 1600, 2000, 2400, 3200, 3600, 4000, 5000, 6400, 8000, 10000]
_RATE_IDX = {0: 125, 1: 250, 2: 500, 3: 1000}


@dataclass
class Lighting:
    effect: int = 0                     # index into the EffectTable
    speed: int = 2                      # 0..4
    brightness: int = 4                 # 1..4
    colors: list[tuple[int, int, int]] = field(default_factory=lambda: [(232, 70, 44)] * 8)
    same_color: bool = True


@dataclass
class Profile:
    id: str
    name: str
    polling_hz: int = 1000
    dpi_levels: list[int] = field(default_factory=lambda: [800, 1600, 2400, 3200, 4800, 6400, 8000, 10000])
    dpi_active: int = 4
    dpi_current: int = 1                # level the mouse is switched to (1-based)
    lighting: Lighting = field(default_factory=Lighting)
    buttons: dict[int, Binding] = field(default_factory=dict)
    games: list[str] = field(default_factory=list)


@dataclass
class State:
    profiles: list[Profile]
    normal_id: str
    active_id: str
    snap_values: list[int] = field(default_factory=lambda: list(DEFAULT_SNAPS))
    version: int = 1

    def get(self, pid: str) -> Profile | None:
        return next((p for p in self.profiles if p.id == pid), None)


def new_id() -> str:
    return uuid.uuid4().hex[:8]


def default_buttons() -> dict[int, Binding]:
    return {0: Binding("mouse", 0xF0), 1: Binding("mouse", 0xF1), 2: Binding("mouse", 0xF2),
            3: Binding("mouse", 0xF4), 4: Binding("mouse", 0xF3), 5: Binding("disabled"),
            6: Binding("dpi", 1), 7: Binding("dpi", 2)}


def default_state() -> State:
    p = Profile(new_id(), "Normal use", buttons=default_buttons())
    return State([p], p.id, p.id)


# -- device packets ------------------------------------------------------------

def profile_packets(p: Profile, effects: EffectTable) -> list[Packet]:
    lt = p.lighting
    colors = [tuple(lt.colors[0])] * 8 if lt.same_color else [tuple(c) for c in lt.colors]
    return [("feature", report_rate_cmd(p.polling_hz)),
            *matrix_cmds(p.buttons),
            *dpi_cmds(p.dpi_levels, p.dpi_active),
            current_dpi_cmd(max(1, min(p.dpi_current, p.dpi_active))),
            effect_packet(effects, lt.effect, lt.speed, lt.brightness),
            *colors_cmds(colors)]


# -- JSON store ---------------------------------------------------------------

def _to_json(st: State) -> dict:
    d = asdict(st)
    for p in d["profiles"]:
        p["buttons"] = {str(k): v for k, v in p["buttons"].items()}
    return d


def _from_json(d: dict) -> State:
    profiles = []
    for p in d["profiles"]:
        lt = p.get("lighting", {})
        lt["colors"] = [tuple(c) for c in lt.get("colors", [])] or Lighting().colors
        profiles.append(Profile(
            id=p["id"], name=p["name"], polling_hz=p.get("polling_hz", 1000), dpi_levels=p["dpi_levels"],
            dpi_active=p["dpi_active"], dpi_current=p.get("dpi_current", 1), lighting=Lighting(**lt),
            buttons={int(k): Binding(**v) for k, v in p.get("buttons", {}).items()}, games=p.get("games", [])))
    if not profiles:
        raise ValueError("no profiles")
    return State(profiles, d["normal_id"], d.get("active_id", d["normal_id"]),
                 d.get("snap_values", list(DEFAULT_SNAPS)), d.get("version", 1))


class Store:
    def __init__(self, path: Path, fallback: Callable[[], State] = default_state):
        self.path, self.fallback = Path(path), fallback

    def load(self) -> State:
        if not self.path.exists():
            return self.fallback()
        try:
            return _from_json(json.loads(self.path.read_text(encoding="utf-8")))
        except (ValueError, KeyError, TypeError) as e:
            os.replace(self.path, self.path.with_name(self.path.name + ".corrupt"))
            st = self.fallback()
            st.version = 1
            return st

    def save(self, st: State) -> None:
        self.path.parent.mkdir(parents=True, exist_ok=True)
        tmp = self.path.with_name(self.path.name + ".tmp")
        tmp.write_text(json.dumps(_to_json(st), indent=1), encoding="utf-8")
        if self.path.exists():
            os.replace(self.path, self.path.with_name(self.path.name + ".bak"))
        os.replace(tmp, self.path)


# -- vendor import (read-only) -------------------------------------------------

def _ini(text: str) -> dict[str, list[tuple[str, str]]]:
    out: dict[str, list[tuple[str, str]]] = {}
    cur = None
    for line in text.splitlines():
        line = line.strip().lstrip("﻿")
        m = re.fullmatch(r"\[(\w+)\]", line)
        if m:
            cur = m.group(1)
            out.setdefault(cur, [])
        elif cur and "=" in line:
            k, v = line.split("=", 1)
            out[cur].append((k.strip(), v.strip()))
    return out


def _nums(v: str) -> list[int]:
    return [int(x) for x in v.replace(" ", "").split(",") if x != ""]


# vendor INI key index -> wire matrix index (observed: wire 5 = INI 7, wire 6 = INI 5, wire 7 = INI 6)
_INI_TO_WIRE = {i: i for i in range(16)} | {7: 5, 5: 6, 6: 7}


def ini_entry_to_wire(e: list[int]) -> bytes:
    """Vendor INI key-matrix entry -> wire entry (translation of FUN_00410180)."""
    t, a, b, c = (e + [0, 0, 0, 0])[:4]
    if t == 0:
        t = 0x0A if (b == 0x1E and c == 3) else 0x01
    elif t == 1:
        t = 0x0A
    elif t in (2, 6, 7):
        t = 0x00
    elif t == 3:
        t = 0x03
    elif t == 4:
        t, b = 0x09, b + 1
    elif t == 5:
        t = 0x07
        if b == 4:
            a, b, c = 0, 4, 1
    elif t == 8:
        t = 0x08
    elif t == 255:
        t = 0x04
    if ((b & 0xFD) == 0x21 and c == 2) or (b == 0x94 and c == 1):
        t = 0x03
    return bytes([t & 0xFF, a & 0xFF, b & 0xFF, c & 0xFF])


def import_vendor(setting_dir: Path) -> list[Profile]:
    setting_dir = Path(setting_dir)
    names = _ini((setting_dir / "name.bin").read_text(encoding="latin-1"))
    raw = dict(names.get("profile", [])).get("profileName", "")
    profiles = []
    for entry in [x.strip() for x in raw.split(",") if x.strip()]:
        name, slot = entry[:-1].strip(), int(entry[-1])
        f = setting_dir / f"p{slot + 1}.bin"
        if not f.exists():
            continue
        ini = _ini(f.read_text(encoding="latin-1"))
        m = dict(ini.get("mouse", []))
        km = dict(ini.get("mouseKeyMatrix", []))
        lv = _nums(m.get("lightValue", "0,2,4")) + [0, 0, 0]
        cv = _nums(m.get("colorValue", ""))
        colors = [tuple(cv[i:i + 3]) for i in range(0, 24, 3)] if len(cv) >= 24 else Lighting().colors
        buttons = {}
        for k, v in km.items():
            wi = _INI_TO_WIRE.get(int(k))
            if wi is not None and wi not in buttons:
                buttons[wi] = from_wire(ini_entry_to_wire(_nums(v)))
        dpis = _nums(m.get("dpiValueArray", "")) or Profile("", "").dpi_levels
        profiles.append(Profile(
            id=f"vendor-{slot}", name=name, polling_hz=_RATE_IDX.get(int(m.get("reportRate", 3)), 1000),
            dpi_levels=dpis[:8], dpi_active=int(m.get("currentDpiCount", m.get("dpiCount", len(dpis)))),
            lighting=Lighting(effect=lv[0], speed=lv[1], brightness=max(1, lv[2]), colors=colors,
                              same_color=len(set(colors)) == 1),
            buttons=buttons))
    return profiles
