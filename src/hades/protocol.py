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
