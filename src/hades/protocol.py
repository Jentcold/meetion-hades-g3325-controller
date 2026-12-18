"""Wire protocol of the MeeTion Hades (USB 04D9:A09F), recovered from the vendor app.

Commands are 8 bytes ``[cmd, p1..p6, checksum]``, scrambled, and sent as a
feature report (report ID 0) to interface MI_02. Bulk data follows as 32-byte
output reports. Everything in this module is pure computation.
"""
from __future__ import annotations

from typing import Literal

_CONST = b"RoNgtEng"
_KEY = b"\x00" + b"2AD5BB" + b"\x00"
_SWAPS = ((0, 5), (1, 4), (2, 7), (3, 6))

Packet = tuple[Literal["feature", "output"], bytes]

_RATE_MS = {125: 8, 250: 4, 500: 2, 1000: 1}


def _swapnib(b: int) -> int:
    return ((b << 4) | (b >> 4)) & 0xFF


def checksum(b7: bytes) -> int:
    return (~sum(b7[:7])) & 0xFF


def build(cmd: int, *params: int) -> bytes:
    if len(params) > 6:
        raise ValueError("at most 6 parameters")
    body = bytes([cmd, *params] + [0] * (6 - len(params)))
    return body + bytes([checksum(body)])


def scramble(b8: bytes) -> bytes:
    p = bytearray(b8)
    for a, b in _SWAPS:
        p[a], p[b] = p[b], p[a]
    for i in range(1, 7):
        p[i] ^= _KEY[i]
    v = int.from_bytes(p, "big")
    v = ((v << 3) | (v >> 61)) & (2**64 - 1)
    p = bytearray(v.to_bytes(8, "big"))
    for i in range(8):
        p[i] = (p[i] + _swapnib(_CONST[i])) & 0xFF
    return bytes(p)


def descramble(b8: bytes) -> bytes:
    p = bytearray(b8)
    for i in range(8):
        p[i] = (p[i] - _swapnib(_CONST[i])) & 0xFF
    v = int.from_bytes(p, "big")
    v = ((v >> 3) | (v << 61)) & (2**64 - 1)
    p = bytearray(v.to_bytes(8, "big"))
    for i in range(1, 7):
        p[i] ^= _KEY[i]
    for a, b in _SWAPS:
        p[a], p[b] = p[b], p[a]
    return bytes(p)


def report_rate_cmd(hz: int) -> bytes:
    if hz not in _RATE_MS:
        raise ValueError(f"polling rate must be one of {sorted(_RATE_MS)}")
    return scramble(build(0x01, _RATE_MS[hz]))


# --- payload encoders -------------------------------------------------------

def _feature(cmd: int, *params: int) -> Packet:
    return ("feature", scramble(build(cmd, *params)))


def _outputs(data: bytes) -> list[Packet]:
    return [("output", data[i:i + 32].ljust(32, b"\0")) for i in range(0, len(data), 32)]


def dpi_byte(dpi: int) -> int:
    if 200 <= dpi <= 5000 and dpi % 100 == 0:
        return dpi // 100 - 1
    if 5000 < dpi <= 10000 and dpi % 200 == 0:
        return (dpi // 200) | 0x40
    raise ValueError(f"invalid DPI {dpi}: 200-5000 in steps of 100, up to 10000 in steps of 200")


def encode_dpi_table(levels: list[int], active: int) -> bytes:
    if not 1 <= active <= 8 or active > len(levels) or len(levels) > 8:
        raise ValueError("active must be 1..8 and not exceed the number of levels")
    out = [dpi_byte(d) for d in levels[:active]] + [0x80] * (8 - active)
    return bytes(out)


def dpi_cmds(levels: list[int], active: int) -> list[Packet]:
    return [_feature(0x11, active, 8), *_outputs(encode_dpi_table(levels, active))]


# The real mouse answers 8B with `8b LL 00 00 00 00 00 00` (no checksum). Whether LL counts from
# 1 (like SetCurrentDPI) or from 0 is confirmed by the owner's reading of the mouse; 1 until then.
CURRENT_DPI_REPLY_BASE = 1


def parse_current_dpi(plain: bytes, active: int) -> int | None:
    """The level (1..active) in a GetCurrentDPI (8B) reply, or None if the reply doesn't look right."""
    if len(plain) != 8 or plain[0] != 0x8B or any(plain[2:]):
        return None
    level = plain[1] + 1 - CURRENT_DPI_REPLY_BASE
    return level if 1 <= level <= active else None


def current_dpi_cmd(level: int) -> Packet:
    """Switch the mouse to DPI level 1..8 (vendor SetCurrentDPI, FUN_00405730; 1-based as in the QML)."""
    if not 1 <= level <= 8:
        raise ValueError("DPI level must be 1..8")
    return _feature(0x0B, level)


def colors_cmds(colors: list[tuple[int, int, int]]) -> list[Packet]:
    if len(colors) != 8 or any(not 0 <= c <= 255 for rgb in colors for c in rgb):
        raise ValueError("exactly 8 RGB colours with components 0-255")
    return [_feature(0x10, 0, 24), *_outputs(bytes(c for rgb in colors for c in rgb))]


def effect_cmd(effect: int, opt1: int, opt2: int) -> Packet:
    if not (0 <= effect <= 10 and 0 <= opt1 <= 255 and 0 <= opt2 <= 255):
        raise ValueError("effect 0-10, options 0-255")
    return _feature(0x0D, effect, opt1, opt2)


class MacroTooLong(Exception):
    pass


def encode_macro(steps: list[tuple[int, int]], repeat: int) -> bytes:
    """Port of the vendor QML deCode(): steps are (type, value); type 0 = delay ms,
    1/2 = key down/up (HID usage), 3/4 = mouse down/up (0xF0..0xF4)."""
    if not 1 <= repeat <= 0xFFFF:
        raise ValueError("repeat must be 1..65535")
    out = {0: repeat >> 8, 1: repeat & 0xFF}
    i, n, di, t, info = 0, len(steps), 2, 0, 0
    while i < n and t == 0:
        t, info = steps[i]
        i += 1
    if t == 0:
        return bytes(128)
    out[di + 1] = info
    prev, tc = t, 0.0
    while i < n:
        t, info = steps[i]
        if t == 0:
            tc += info / 10
        else:
            rel = 0x80 if prev in (2, 4) else 0
            if tc < 127:
                out[di] = (int(tc) or 1) | rel
                di += 2
            else:
                out[di] = rel
                di += 2
                if tc < 100000:
                    unit, tc = 1, tc // 2
                elif tc < 300000:
                    unit, tc = 2, tc // 5
                else:
                    unit, tc = 3, tc // 10
                out[di], out[di + 1] = 0, unit
                di += 2
                out[di], out[di + 1] = int(tc) >> 8, int(tc) & 0xFF
                di += 2
            tc, prev = 0.0, t
            out[di + 1] = info
        i += 1
    out[di] = 1 | (0x80 if prev in (2, 4) else 0)
    di += 2
    out[di], out[di + 1] = 0, 0
    if di + 2 > 126:
        raise MacroTooLong(f"macro needs {di + 2} bytes; the mouse holds 126")
    buf = bytearray(128)
    for k, v in out.items():
        buf[k] = v & 0xFF
    return bytes(buf)


def macro_cmds(slot: int, payload: bytes) -> list[Packet]:
    if not 1 <= slot <= 12 or len(payload) != 128:
        raise ValueError("slot 1-12 and a 128-byte payload")
    return [_feature(0x13, slot, 0x80), *_outputs(payload)]
