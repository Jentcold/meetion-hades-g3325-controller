"""Background services: re-apply on plug-in / resume, and the vendor-app guard."""
from __future__ import annotations

import ctypes
import ctypes.wintypes as W
import subprocess
import threading
import time
from typing import Callable

from .device import NotAllowed

VENDOR_EXE = "meetion hades gaming mouse.exe"
RESUME_JUMP_S = 30.0


class VendorRunning(NotAllowed):
    """The MeeTion vendor app is running; writes are blocked so the two apps don't fight."""


class PresenceMonitor:
    """Calls on_arrive when the mouse appears (including the first sighting) and after a sleep/resume."""

    def __init__(self, is_present: Callable[[], bool], on_arrive: Callable[[], None], interval: float = 2.0,
                 wall: Callable[[], float] = time.time):
        self._is_present, self._on_arrive, self.interval, self._wall = is_present, on_arrive, interval, wall
        self._was = False
        self._last_wall: float | None = None
        self._stop = threading.Event()

    def tick(self) -> None:
        now = self._wall()
        jumped = self._last_wall is not None and now - self._last_wall > self.interval + RESUME_JUMP_S
        self._last_wall = now
        present = self._is_present()
        if present and (not self._was or jumped):
            self._on_arrive()
        self._was = present

    def start(self) -> None:
        def loop():
            while True:
                try:
                    self.tick()
                except Exception:
                    pass
                if self._stop.wait(self.interval):
                    return
        threading.Thread(target=loop, daemon=True, name="hades-presence").start()

    def stop(self) -> None:
        self._stop.set()


class _PE32(ctypes.Structure):
    _fields_ = [("dwSize", W.DWORD), ("cntUsage", W.DWORD), ("th32ProcessID", W.DWORD),
                ("th32DefaultHeapID", ctypes.c_size_t), ("th32ModuleID", W.DWORD), ("cntThreads", W.DWORD),
                ("th32ParentProcessID", W.DWORD), ("pcPriClassBase", W.LONG), ("dwFlags", W.DWORD),
                ("szExeFile", W.WCHAR * 260)]


def running_exes() -> set[str]:
    k32 = ctypes.WinDLL("kernel32")
    k32.CreateToolhelp32Snapshot.restype = W.HANDLE
    snap = k32.CreateToolhelp32Snapshot(0x2, 0)
    out: set[str] = set()
    if not snap or snap == W.HANDLE(-1).value:
        return out
    try:
        e = _PE32()
        e.dwSize = ctypes.sizeof(_PE32)
        ok = k32.Process32FirstW(W.HANDLE(snap), ctypes.byref(e))
        while ok:
            out.add(e.szExeFile.lower())
            ok = k32.Process32NextW(W.HANDLE(snap), ctypes.byref(e))
    finally:
        k32.CloseHandle(W.HANDLE(snap))
    return out


def vendor_running() -> bool:
    try:
        return VENDOR_EXE in running_exes()
    except OSError:
        return False


def vendor_guard(check: Callable[[], bool] = vendor_running, cache_s: float = 2.0) -> Callable[[], None]:
    last = [0.0, False]

    def guard() -> None:
        now = time.monotonic()
        if cache_s <= 0 or last[0] == 0.0 or now - last[0] > cache_s:
            last[0], last[1] = now, check()
        if last[1]:
            raise VendorRunning("Close the MeeTion app first")
    return guard


def close_vendor() -> bool:
    """Only called when the user clicks 'Close MeeTion app'."""
    r = subprocess.run(["taskkill", "/IM", "MeeTion Hades Gaming Mouse.exe"], capture_output=True)
    return r.returncode == 0
