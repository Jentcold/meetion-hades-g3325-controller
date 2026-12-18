"""Lighting effects: app-level mode -> wire command 0x0D (effect, opt1, opt2). Names from the vendor English.ini.

Seeded from the vendor app's "colourful" mapping (FUN_0040c760): opt1 carries brightness,
opt2 carries speed. Which controls each effect offers (speed, brightness, own colours) is copied
from the vendor lighting screen (r013.qml): effects without own colours use the mouse's built-in ones.
"""
from __future__ import annotations

from dataclasses import dataclass, field

from .protocol import Packet, effect_cmd

BRIGHT = [0x40, 0x80, 0xC0, 0xFF]   # brightness levels 1..4


@dataclass(frozen=True)
class Effect:
    name: str
    effect: int
    uses_speed: bool
    uses_brightness: bool
    speed_values: list[int] = field(default_factory=list)       # index = speed 0..4 (0 = slowest, 4 = fastest; checked on the real mouse)
    brightness_values: list[int] = field(default_factory=list)  # index = brightness 1..4 minus 1
    uses_colors: bool = False


# All 8 colour slots: the real mouse cycles through every one of them in an effect (the vendor
# screen only showed 4, which left the hidden ones playing old colours).
COLOR_SLOTS = tuple(range(8))


EffectTable = list[Effect]

_S = [0x0A, 0x07, 0x05, 0x03, 0x01]
DEFAULT_EFFECTS: EffectTable = [
    Effect("Static", 1, False, True, [], BRIGHT, True),
    Effect("Breath", 3, True, False, _S, [], True),
    Effect("Neon", 4, True, False, _S, []),
    Effect("Off", 0, False, False),
    Effect("Twinkling", 2, False, True, [], BRIGHT, True),
    Effect("Wave", 5, True, True, [10, 7, 5, 3, 1], BRIGHT),
    Effect("Gliding", 6, False, False),
    Effect("Finger moving", 7, False, True, [], BRIGHT),
    Effect("Vertical flipping", 8, True, True, [0x14, 0x11, 0x0F, 0x0D, 0x0B], BRIGHT),
    Effect("Yo-yo", 9, True, True, [0x0F, 0x0D, 0x0A, 0x07, 0x05], BRIGHT, True),
    Effect("Spotlight", 10, True, True, [0x1E, 0x1B, 0x18, 0x16, 0x14], BRIGHT, True),
]


def effect_packet(table: EffectTable, mode: int, speed: int, brightness: int) -> Packet:
    """mode = index into table; speed 0..4; brightness 1..4 (out-of-range values are clamped)."""
    e = table[max(0, min(mode, len(table) - 1))]
    o1 = e.brightness_values[max(0, min(brightness - 1, len(e.brightness_values) - 1))] if e.uses_brightness else 0
    o2 = e.speed_values[max(0, min(speed, len(e.speed_values) - 1))] if e.uses_speed else 0
    return effect_cmd(e.effect, o1, o2)
