"""Button bindings <-> the 4-byte key-matrix entries the mouse uses (wire order)."""
from __future__ import annotations

from dataclasses import dataclass

from .protocol import Packet, _feature, _outputs

MOUSE = {"left": 0xF0, "right": 0xF1, "middle": 0xF2, "back": 0xF4, "forward": 0xF3}
DPI = {"up": 1, "down": 2, "cycle": 3}

# Wire-order matrix indices (from the captured key matrix; confirmed by the press test).
BUTTONS: dict[int, str] = {0: "left", 1: "right", 2: "wheel_click", 3: "side_back", 4: "side_forward",
                           5: "side_third", 6: "dpi_up", 7: "dpi_down"}

# Encodings not yet confirmed on this mouse. A plain key (00 00 KK 00) was confirmed by the owner
# on 2026-12-18 (side button typed 'c'); shortcuts (modifier byte) and media keys are still unchecked.
PROVISIONAL = {"combo", "media"}

_FIXED = {0: bytes([0x01, 0, 0xF0, 0]), 14: bytes([0x04, 0, 1, 0]), 15: bytes([0x04, 0, 2, 0])}


@dataclass(frozen=True)
class Binding:
    """kind: mouse|key|combo|media|dpi|macro|disabled|scroll|fire|raw.
    fire: value=key, mods=rate, mode=times (vendor 'fire' entry, kept as-is).
    raw: value = the 4 wire bytes as a big-endian int (unknown types round-trip unchanged)."""
    kind: str
    value: int = 0
    mods: int = 0
    mode: int = 0


def to_wire(b: Binding) -> bytes:
    k = b.kind
    if k == "mouse":
        return bytes([0x01, 0, b.value, 0])
    if k == "disabled":
        return bytes([0x01, 0, 0, 0])
    if k in ("key", "combo"):
        return bytes([0x00, b.mods, b.value, 0])
    if k == "media":
        return bytes([0x03, 0, b.value & 0xFF, (b.value >> 8) & 0xFF])
    if k == "dpi":
        return bytes([0x07, 0, b.value, 0])
    if k == "macro":
        if not 1 <= b.value <= 12 or b.mode not in (0, 1, 2):
            raise ValueError("macro slot 1-12, mode 0-2")
        return bytes([0x09, b.mode, b.value, 0])
    if k == "scroll":
        return bytes([0x04, 0, b.value, 0])
    if k == "fire":
        return bytes([0x0A, b.value, b.mods, b.mode])
    if k == "raw":
        return b.value.to_bytes(4, "big")
    raise ValueError(f"unknown binding kind {k!r}")


def from_wire(b4: bytes) -> Binding:
    t, a, c, d = b4
    if t == 0x01:
        return Binding("disabled") if c == 0 and a == 0 and d == 0 else Binding("mouse", c) if a == 0 and d == 0 \
            else Binding("raw", int.from_bytes(b4, "big"))
    if t == 0x07 and a == 0 and d == 0:
        return Binding("dpi", c)
    if t == 0x09 and d == 0:
        return Binding("macro", value=c, mode=a)
    if t == 0x04 and a == 0 and d == 0:
        return Binding("scroll", c)
    if t == 0x0A:
        return Binding("fire", value=a, mods=c, mode=d)
    return Binding("raw", int.from_bytes(b4, "big"))


def editable(index: int) -> bool:
    return 0 <= index < 16 and index not in _FIXED


def encode_matrix(bindings: dict[int, Binding]) -> bytes:
    out = bytearray()
    for i in range(16):
        if i in _FIXED:
            out += _FIXED[i]
        else:
            out += to_wire(bindings.get(i, Binding("disabled")))
    return bytes(out)


def matrix_cmds(bindings: dict[int, Binding]) -> list[Packet]:
    return [_feature(0x12, 1, 0x40, 8), *_outputs(encode_matrix(bindings))]
