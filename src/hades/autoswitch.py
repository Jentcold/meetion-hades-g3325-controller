"""Per-game automatic profiles: a pure decision engine plus a foreground-process poller."""
from __future__ import annotations

import ctypes
import ctypes.wintypes as W
import ntpath
import os
import threading
import time
from dataclasses import dataclass, replace
from typing import Callable

LEAVE_DELAY_S = 2.0


@dataclass(frozen=True)
class SwitchState:
    current_id: str
    manual_id: str | None = None
    game_exe: str | None = None       # mapped game currently "owning" the profile
    away_since: float | None = None
    paused: bool = False


def manual(st: SwitchState, profile_id: str) -> SwitchState:
    return replace(st, current_id=profile_id, manual_id=profile_id)


def decide(st: SwitchState, fg_exe: str | None, now: float, rules: dict[str, str],
           normal_id: str) -> tuple[SwitchState, str | None]:
    """rules: lower-case exe name -> profile id. Returns (new state, profile id to apply or None)."""
    if st.paused:
        return st, None
    fg = fg_exe.lower() if fg_exe else None
    rules = {k.lower(): v for k, v in rules.items()}
    if fg in rules:
        if fg != st.game_exe:
            st = replace(st, game_exe=fg, manual_id=None, away_since=None)
            target = rules[fg]
        else:
            st = replace(st, away_since=None)
            target = st.manual_id or rules[fg]
    elif st.game_exe is None:
        target = st.current_id
    elif st.away_since is None:
        st = replace(st, away_since=now)
        target = st.current_id
    elif now - st.away_since >= LEAVE_DELAY_S:
        st = replace(st, game_exe=None, manual_id=None, away_since=None)
        target = normal_id
    else:
        target = st.current_id
    if target != st.current_id:
        return replace(st, current_id=target), target
    return st, None


def match_rule(rules: dict[str, str], exe: str | None, title: str = "") -> str | None:
    """Which rule the foreground window matches. A rule is "game.exe", or "browser.exe|words" to match
    only windows of that program whose title contains the words (a browser tab or an installed web app).
    Title rules win over a plain rule for the same program."""
    if not exe:
        return None
    exe, title = exe.lower(), (title or "").lower()
    for key in rules:
        k = key.lower()
        if "|" in k:
            k_exe, words = k.split("|", 1)
            if k_exe == exe and words.strip() and words.strip() in title:
                return key.lower()
    return exe if exe in {k.lower() for k in rules} else None


def foreground_window() -> tuple[str | None, str]:
    """(exe name, window title) of the foreground window."""
    exe = foreground_exe()
    try:
        u32 = ctypes.WinDLL("user32")
        u32.GetForegroundWindow.restype = W.HWND
        hwnd = u32.GetForegroundWindow()
        n = u32.GetWindowTextLengthW(hwnd) if hwnd else 0
        buf = ctypes.create_unicode_buffer(n + 1)
        if n:
            u32.GetWindowTextW(hwnd, buf, n + 1)
        return exe, buf.value
    except OSError:
        return exe, ""


def foreground_is_own() -> bool:
    """True when one of Hades Control's own windows (tray panel, dashboard) is in front."""
    try:
        u32 = ctypes.WinDLL("user32")
        u32.GetForegroundWindow.restype = W.HWND
        hwnd = u32.GetForegroundWindow()
        pid = W.DWORD()
        if hwnd:
            u32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
        return bool(hwnd) and pid.value == os.getpid()
    except OSError:
        return False


def foreground_exe() -> str | None:
    """Lower-case exe file name of the foreground window's process, or None if it can't be read."""
    try:
        u32, k32 = ctypes.WinDLL("user32"), ctypes.WinDLL("kernel32")
        u32.GetForegroundWindow.restype = W.HWND
        k32.OpenProcess.restype = W.HANDLE
        hwnd = u32.GetForegroundWindow()
        if not hwnd:
            return None
        pid = W.DWORD()
        u32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
        h = k32.OpenProcess(0x1000, False, pid.value)   # PROCESS_QUERY_LIMITED_INFORMATION
        if not h:
            return None
        try:
            buf = ctypes.create_unicode_buffer(1024)
            n = W.DWORD(1024)
            if not k32.QueryFullProcessImageNameW(W.HANDLE(h), 0, buf, ctypes.byref(n)):
                return None
            return ntpath.basename(buf.value).lower()
        finally:
            k32.CloseHandle(W.HANDLE(h))
    except OSError:
        return None


class Watcher:
    """Polls the foreground process and calls on_switch(profile_id) when decide() says so."""

    def __init__(self, get_rules: Callable[[], tuple[dict[str, str], str]], on_switch: Callable[[str], None],
                 initial: str, interval: float = 0.5, probe: Callable[[], object] = foreground_window,
                 is_own: Callable[[], bool] = foreground_is_own):
        self.state = SwitchState(current_id=initial)
        self._get_rules, self._on_switch, self._interval, self._probe = get_rules, on_switch, interval, probe
        self._is_own = is_own
        self._lock = threading.Lock()
        self._stop = threading.Event()

    def set_manual(self, pid: str) -> None:
        with self._lock:
            self.state = manual(self.state, pid)

    def set_paused(self, paused: bool) -> None:
        with self._lock:
            self.state = replace(self.state, paused=paused)

    def tick(self, now: float | None = None) -> None:
        if self._is_own():                   # our own panel over a game: still "in" the game
            with self._lock:
                self.state = replace(self.state, away_since=None)
            return
        rules, normal = self._get_rules()
        got = self._probe()
        exe, title = got if isinstance(got, tuple) else (got, "")
        key = match_rule(rules, exe, title)
        with self._lock:
            self.state, apply = decide(self.state, key, time.monotonic() if now is None else now,
                                       rules, normal)
        if apply:
            self._on_switch(apply)

    def start(self) -> None:
        def loop():
            while not self._stop.wait(self._interval):
                try:
                    self.tick()
                except Exception:
                    pass
        threading.Thread(target=loop, daemon=True, name="hades-autoswitch").start()

    def stop(self) -> None:
        self._stop.set()
