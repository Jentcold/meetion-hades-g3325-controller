from hades.macros import Macro, MacroStore, Recorder, upload_packets


class Clock:
    t = 0.0

    def __call__(self):
        return self.t


def test_recorder_timing():
    c = Clock()
    r = Recorder(c)
    r.key(True, 4); c.t = 0.05; r.key(False, 4); c.t = 1.05; r.key(True, 5); c.t = 1.104; r.key(False, 5)
    assert r.stop() == [(1, 4), (0, 50), (2, 4), (0, 1000), (1, 5), (0, 50), (2, 5)]


def test_recorder_no_timing():
    c = Clock()
    r = Recorder(c, record_timing=False)
    r.mouse(True, 0xF0); c.t = 0.3; r.mouse(False, 0xF0)
    assert r.stop() == [(3, 0xF0), (4, 0xF0)]


def test_slots_global(tmp_path):
    s = MacroStore(tmp_path / 'macros.json')
    ms = []
    for i in range(12):
        slot = s.free_slot(ms)
        assert slot == i + 1
        ms.append(Macro(f'm{i}', slot, [(1, 4), (2, 4)]))
    assert s.free_slot(ms) is None
    s.save(ms)
    assert s.load() == ms


def test_upload_matches_capture():
    p = upload_packets(Macro('x', 8, [(1, 4), (2, 4), (1, 5), (2, 5)], repeat=2))
    assert p[0] == ('feature', bytes.fromhex('26870e9731defa76'))
    assert p[1] == ('output', bytes.fromhex('00020104810401058105').ljust(32, b'\0'))
