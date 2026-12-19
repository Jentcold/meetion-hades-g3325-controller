"""Close the tray panel when you click anywhere outside Hades Control.

Windows focus is unreliable for a panel opened from the tray or a shortcut (the taskbar or a
released Alt key takes focus back), so instead watch the mouse buttons and see which program
is under the pointer when one goes down."""
from __future__ import annotations

import ctypes
import ctypes.wintypes as W
import os
import threading
import time
from typing import Callable

GRACE_S = 0.25        # ignore the click that opened the panel
REOPEN_BLOCK_S = 0.5  # a tray click that closed the panel must not reopen it on release
VK_BUTTONS = (0x01, 0x02, 0x04)  # left, right, middle


def is_outside_click(prev_down: bool, down: bool, clicked_pid: int, own_pid: int, since_shown: float) -> bool:
    return down and not prev_down and clicked_pid != own_pid and since_shown > GRACE_S


def reopen_blocked(now: float, hidden_at: float | None) -> bool:
    return hidden_at is not None and now - hidden_at < REOPEN_BLOCK_S


GA_ROOT = 2


def _pid_under_cursor(u32) -> int:
    """Process owning the top-level window under the pointer. The panel's page is drawn by a WebView2
    process inside our window, so the window directly under the pointer isn't ours: its top-level one is."""
    pt = W.POINT()
    u32.GetCursorPos(ctypes.byref(pt))
    hwnd = u32.GetAncestor(u32.WindowFromPoint(pt), GA_ROOT)
    pid = W.DWORD()
    u32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
    return pid.value


_wake = threading.Event()


def wake() -> None:
    """Call when the panel opens: the watcher sleeps (no polling at all) while the panel is closed."""
    _wake.set()


def watch(is_shown: Callable[[], bool], shown_at: Callable[[], float], close: Callable[[], None]) -> None:
    """Poll the mouse buttons every 30 ms on a daemon thread, only while the panel is open."""
    def loop() -> None:
        u32 = ctypes.WinDLL("user32")
        u32.WindowFromPoint.argtypes = [W.POINT]
        u32.WindowFromPoint.restype = W.HWND
        u32.GetAncestor.argtypes = [W.HWND, ctypes.c_uint]
        u32.GetAncestor.restype = W.HWND
        own, prev = os.getpid(), False
        while True:
            if not is_shown():
                prev = False
                _wake.wait()                         # asleep until the panel opens
                _wake.clear()
                continue
            time.sleep(0.03)
            down = any(u32.GetAsyncKeyState(vk) & 0x8000 for vk in VK_BUTTONS)
            if down and not prev and is_outside_click(prev, down, _pid_under_cursor(u32), own,
                                                      time.monotonic() - shown_at()):
                try:
                    close()
                except Exception:
                    pass
            prev = down
    threading.Thread(target=loop, daemon=True, name="hades-clickaway").start()
