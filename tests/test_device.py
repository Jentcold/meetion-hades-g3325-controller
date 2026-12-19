import threading
import time

import pytest
from hades.device import DeviceGone, MouseDevice, NotAllowed
from hades.protocol import build, dpi_cmds, report_rate_cmd, scramble


class FakeTransport:
    def __init__(self, fail_at=None, gate=None):
        self.sent, self.fail_at, self.gate = [], fail_at, gate

    def _rec(self, kind, data):
        if self.gate is not None:
            self.gate.wait(2)
        if self.fail_at is not None and len(self.sent) == self.fail_at:
            raise DeviceGone("unplugged")
        self.sent.append((kind, data))

    def send_feature(self, b8):
        self._rec('feature', b8)

    def write_output(self, b32):
        self._rec('output', b32)

    def get_feature(self):
        return scramble(build(0x8B, 3))

    def close(self):
        pass


def make(t, **kw):
    sleeps = []
    d = MouseDevice(lambda: t, sleep=sleeps.append, log=lambda s: None, **kw)
    return d, sleeps


def test_rejects_unknown_cmd():
    t = FakeTransport()
    d, _ = make(t)
    with pytest.raises(NotAllowed):
        d.send([('feature', report_rate_cmd(1000)), ('feature', scramble(build(0x04, 1)))])
    assert t.sent == []


def test_dry_run_sends_nothing():
    t = FakeTransport()
    logs = []
    d = MouseDevice(lambda: t, dry_run=True, sleep=lambda s: None, log=logs.append)
    d.send([('feature', report_rate_cmd(1000))])
    assert t.sent == [] and any('26 8b c6 97' in line for line in logs)


def test_gap_respected():
    t = FakeTransport()
    d, sleeps = make(t, gap_s=0.13)
    d.send(dpi_cmds([800, 1600], 2))
    assert len(t.sent) == 2 and sleeps == [0.13]


def test_gap_floor():
    with pytest.raises(ValueError):
        MouseDevice(lambda: FakeTransport(), gap_s=0.01)


def test_read_whitelist():
    d, _ = make(FakeTransport())
    assert d.read(0x8B)[:2] == bytes([0x8B, 3])
    with pytest.raises(NotAllowed):
        d.read(0x8C)


def test_latest_wins():
    gate = threading.Event()
    t = FakeTransport(gate=gate)
    d, _ = make(t)
    for hz in (125, 250, 500, 1000, 125):
        d.submit('rate', [('feature', report_rate_cmd(hz))])
        time.sleep(0.02)
    gate.set()
    assert d.wait_idle(2)
    assert [p for _, p in t.sent] == [report_rate_cmd(125), report_rate_cmd(125)]


def test_gone_midway():
    t = FakeTransport(fail_at=1)
    d, _ = make(t)
    gone = []
    d.on_gone = lambda: gone.append(1)
    d.submit('dpi', dpi_cmds([800, 1600], 2) + [('feature', report_rate_cmd(1000))])
    assert d.wait_idle(2)
    assert len(t.sent) == 1 and gone == [1]


def test_requeued_key_moves_to_the_back():
    gate = threading.Event()
    t = FakeTransport(gate=gate)
    d, _ = make(t, gap_s=0.05)
    d.submit('busy', [('feature', report_rate_cmd(125))])          # holds the worker at the gate
    time.sleep(0.05)
    d.submit('lighting', [('feature', report_rate_cmd(250))])      # lighting(A)
    d.submit('profile', [('feature', report_rate_cmd(500))])       # profile(B)
    d.submit('lighting', [('feature', report_rate_cmd(1000))])      # lighting(B) must go after profile(B)
    gate.set(); assert d.wait_idle(3)
    from hades.protocol import descramble
    assert [descramble(x)[1] for _, x in t.sent] == [8, 2, 1]


def test_drop_pending_removes_queued_keys():
    gate = threading.Event()
    t = FakeTransport(gate=gate)
    d, _ = make(t, gap_s=0.05)
    d.submit('busy', [('feature', report_rate_cmd(125))])
    time.sleep(0.05)
    d.submit('dpi', [('feature', report_rate_cmd(250))])
    d.drop_pending(['dpi', 'lighting'])
    gate.set(); assert d.wait_idle(3)
    assert len(t.sent) == 1


def test_reads_are_blocked_like_writes():
    d, _ = make(FakeTransport())
    def no(): raise NotAllowed('vendor app running')
    d.write_guard = no
    with pytest.raises(NotAllowed):
        d.read(0x8B)
