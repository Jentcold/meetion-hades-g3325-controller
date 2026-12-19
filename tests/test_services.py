import pytest
from hades.device import MouseDevice
from hades.protocol import report_rate_cmd
from hades.services import PresenceMonitor, VendorRunning, vendor_guard, vendor_running


class Clocks:
    def __init__(self):
        self.wall = 1000.0


def mk(present):
    c = Clocks()
    arrivals = []
    m = PresenceMonitor(lambda: present[0], lambda: arrivals.append(1), wall=lambda: c.wall)
    return m, c, arrivals


def test_arrive_edge():
    present = [False]
    m, c, arr = mk(present)
    m.tick(); c.wall += 2
    present[0] = True
    m.tick(); c.wall += 2
    assert arr == [1]


def test_no_repeat_while_present():
    present = [True]
    m, c, arr = mk(present)
    for _ in range(5):
        m.tick(); c.wall += 2
    assert arr == [1]   # first sighting at start counts as an arrival (apply on launch)


def test_resume_jump():
    present = [True]
    m, c, arr = mk(present)
    m.tick(); c.wall += 2
    m.tick(); c.wall += 600      # laptop slept
    m.tick()
    assert arr == [1, 1]


def test_vendor_blocks_writes():
    sent = []

    class T:
        def send_feature(self, b): sent.append(b)
        def write_output(self, b): sent.append(b)
        def get_feature(self): return bytes(8)
        def close(self): pass

    d = MouseDevice(lambda: T(), sleep=lambda s: None, log=lambda s: None)
    d.write_guard = vendor_guard(lambda: True)
    with pytest.raises(VendorRunning):
        d.send([('feature', report_rate_cmd(1000))])
    assert sent == []
    d.write_guard = vendor_guard(lambda: False)
    d.send([('feature', report_rate_cmd(1000))])
    assert len(sent) == 1


def test_vendor_running_real_call():
    assert vendor_running() in (True, False)


def test_classify_programs():
    from hades.services import classify_program as c
    assert c(r"C:\Program Files (x86)\Steam\steamapps\common\Apex Legends\r5apex.exe") == "game"
    assert c(r"D:\SteamLibrary\steamapps\common\Elden Ring\Game\eldenring.exe") == "game"
    assert c(r"C:\Program Files\Epic Games\Fortnite\FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe") == "game"
    assert c(r"C:\Riot Games\VALORANT\live\VALORANT.exe") == "game"
    assert c(r"C:\XboxGames\Forza Horizon 5\Content\ForzaHorizon5.exe") == "game"
    assert c(r"C:\Program Files (x86)\Steam\steam.exe") == "app"                 # the launcher itself
    assert c(r"C:\Program Files\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe") == "app"
    assert c(r"C:\Riot Games\Riot Client\RiotClientServices.exe") == "app"
    assert c(r"C:\Windows\System32\notepad.exe") == "system"
    assert c(r"C:\Users\x\AppData\Local\Discord\app-1.0\Discord.exe") == "app"


def test_windowed_programs_real_call():
    from hades.services import windowed_programs
    progs = windowed_programs()
    assert isinstance(progs, list) and all({"exe", "title", "kind"} <= set(p) for p in progs)


def test_presence_rearm_reapplies_on_next_tick():
    calls = []
    m = PresenceMonitor(lambda: True, lambda: calls.append(1), wall=lambda: 0.0)
    m.tick(); m.tick()
    assert calls == [1]
    m.rearm()                       # a write failed while the mouse stayed connected
    m.tick()
    assert calls == [1, 1]
