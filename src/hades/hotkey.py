"""A system-wide shortcut (default Ctrl+Alt+H) that opens or closes the tray panel."""
from __future__ import annotations

import ctypes
import ctypes.wintypes as W
import threading
from typing import Callable

MODS = {"ctrl": 0x2, "alt": 0x1, "shift": 0x4, "win": 0x8}
MOD_NOREPEAT = 0x4000
WM_HOTKEY = 0x0312


def parse(combo: str) -> tuple[int, int]:
    """'ctrl+alt+h' -> (modifier flags, virtual-key code)."""
    parts = [p.strip().lower() for p in combo.split("+") if p.strip()]
    if not parts or parts[-1] in MODS:
        raise ValueError("a shortcut needs a key, e.g. ctrl+alt+h")
    mods = 0
    for p in parts[:-1]:
        if p not in MODS:
            raise ValueError(f"unknown modifier {p!r}")
        mods |= MODS[p]
    key = parts[-1]
    if len(key) == 1 and key.isalnum():
        vk = ord(key.upper())
    elif key.startswith("f") and key[1:].isdigit() and 1 <= int(key[1:]) <= 12:
        vk = 0x6F + int(key[1:])
    else:
        raise ValueError(f"unsupported key {key!r}")
    if not mods:
        raise ValueError("a shortcut needs at least one of ctrl, alt, shift or win")
    return mods, vk


def start(combo: str, on_press: Callable[[], None], log: Callable[[str], None] = print) -> None:
    mods, vk = parse(combo)

    def loop() -> None:
        u32 = ctypes.WinDLL("user32", use_last_error=True)
        if not u32.RegisterHotKey(None, 1, mods | MOD_NOREPEAT, vk):
            log(f"shortcut {combo} is taken by another program (error {ctypes.get_last_error()})")
            return
        msg = W.MSG()
        while u32.GetMessageW(ctypes.byref(msg), None, 0, 0) > 0:
            if msg.message == WM_HOTKEY:
                try:
                    on_press()
                except Exception as e:      # never let a callback end the loop
                    log(f"shortcut action failed: {e}")
    threading.Thread(target=loop, daemon=True, name="hades-hotkey").start()
