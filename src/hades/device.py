"""MouseDevice: the only path to the mouse. Enforces the command whitelist, pacing,
dry-run, and serialises work on one worker thread where the latest request per key wins."""
from __future__ import annotations

import threading
import time
from collections import OrderedDict
from typing import Callable, Protocol

from .protocol import Packet, build, checksum, descramble, scramble
from .transport import DeviceGone

WRITE_CMDS = frozenset({0x01, 0x0B, 0x0C, 0x0D, 0x10, 0x11, 0x12, 0x13})
READ_CMDS = frozenset({0x00, 0x83, 0x8B})
MIN_GAP_S = 0.04

__all__ = ["DeviceGone", "NotAllowed", "MouseDevice", "Transport", "WRITE_CMDS", "READ_CMDS"]


class NotAllowed(Exception):
    """A command outside the whitelist, or writes are blocked."""


class Transport(Protocol):
    def send_feature(self, b8: bytes) -> None: ...
    def write_output(self, b32: bytes) -> None: ...
    def get_feature(self) -> bytes: ...
    def close(self) -> None: ...


class MouseDevice:
    def __init__(self, transport_factory: Callable[[], Transport], gap_s: float = 0.13, dry_run: bool = False,
                 log: Callable[[str], None] = print, sleep: Callable[[float], None] = time.sleep):
        if gap_s < MIN_GAP_S:
            raise ValueError(f"packet gap must be at least {MIN_GAP_S} s")
        self._factory, self.gap_s, self.dry_run, self._log, self._sleep = transport_factory, gap_s, dry_run, log, sleep
        self._t: Transport | None = None
        self._io = threading.Lock()
        self.on_gone: Callable[[], None] = lambda: None
        self.write_guard: Callable[[], None] = lambda: None   # raises to block writes (e.g. vendor app running)
        self._pending: "OrderedDict[str, list[Packet]]" = OrderedDict()
        self._cv = threading.Condition()
        self._busy = False
        threading.Thread(target=self._worker, daemon=True, name="hades-device").start()

    # -- synchronous API ---------------------------------------------------
    def _transport(self) -> Transport:
        if self._t is None:
            self._t = self._factory()
        return self._t

    def _drop(self) -> None:
        if self._t is not None:
            try:
                self._t.close()
            except OSError:
                pass
        self._t = None

    @staticmethod
    def _check(packets: list[Packet]) -> None:
        for kind, data in packets:
            if kind == "feature":
                plain = descramble(data)
                if plain[0] not in WRITE_CMDS or checksum(plain) != plain[7]:
                    raise NotAllowed(f"command 0x{plain[0]:02x} is not allowed")
            elif kind != "output" or len(data) != 32:
                raise NotAllowed("bad packet")

    def send(self, packets: list[Packet]) -> None:
        self._check(packets)
        self.write_guard()
        with self._io:
            for n, (kind, data) in enumerate(packets):
                if n:
                    self._sleep(self.gap_s)
                if self.dry_run:
                    self._log(f"[dry-run] {kind}: {data.hex(' ')}")
                    continue
                try:
                    t = self._transport()
                    t.send_feature(data) if kind == "feature" else t.write_output(data)
                except (DeviceGone, OSError) as e:
                    self._drop()
                    raise DeviceGone(str(e)) from e

    def read(self, cmd: int) -> bytes:
        if cmd not in READ_CMDS:
            raise NotAllowed(f"read 0x{cmd:02x} is not allowed")
        self.write_guard()                       # a read is still traffic: same blocks as writes
        with self._io:
            try:
                t = self._transport()
                t.send_feature(scramble(build(cmd)))
                return descramble(t.get_feature())
            except (DeviceGone, OSError) as e:
                self._drop()
                raise DeviceGone(str(e)) from e

    # -- worker --------------------------------------------------------------
    def submit(self, key: str, packets: list[Packet]) -> None:
        self._check(packets)
        with self._cv:
            self._pending.pop(key, None)         # a newer request goes to the back of the queue
            self._pending[key] = packets
            self._cv.notify_all()

    def drop_pending(self, keys) -> None:
        """Forget queued requests that a full profile upload will overwrite anyway."""
        with self._cv:
            for k in keys:
                self._pending.pop(k, None)
            self._cv.notify_all()

    def wait_idle(self, timeout: float = 5.0) -> bool:
        end = time.monotonic() + timeout
        with self._cv:
            while self._pending or self._busy:
                left = end - time.monotonic()
                if left <= 0:
                    return False
                self._cv.wait(left)
        return True

    def _worker(self) -> None:
        while True:
            with self._cv:
                while not self._pending:
                    self._cv.wait()
                key, packets = self._pending.popitem(last=False)
                self._busy = True
            try:
                self.send(packets)
            except DeviceGone as e:
                self._log(f"mouse not reachable: {e}")
                try:
                    self.on_gone()
                except Exception as cb_err:  # never let a callback kill the worker
                    self._log(f"on_gone failed: {cb_err}")
            except Exception as e:
                self._log(f"apply '{key}' failed: {e}")
            finally:
                with self._cv:
                    self._busy = False
                    self._cv.notify_all()
