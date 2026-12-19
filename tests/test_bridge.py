from pathlib import Path

from hades.bridge import Api
from hades.macros import MacroStore
from hades.profiles import Store, import_vendor, State
from hades.protocol import descramble

VENDOR = Path(__file__).parent / 'fixtures' / 'vendor'


class FakeDevice:
    def __init__(self):
        self.submits = []

    def submit(self, key, packets):
        self.submits.append((key, packets))


def make(tmp_path):
    ps = import_vendor(VENDOR)
    st = State(ps, ps[0].id, ps[0].id)
    store = Store(tmp_path / 'profiles.json')
    store.save(st)
    dev = FakeDevice()
    api = Api(store, dev, MacroStore(tmp_path / 'macros.json'), debounce_s=0)
    return api, dev, store


def test_set_dpi_submits_latest(tmp_path):
    api, dev, store = make(tmp_path)
    for top in (800, 900, 1000):
        assert api.set_dpi([top, 1600, 2400], 3)['ok']
    assert [k for k, _ in dev.submits] == ['dpi'] * 3
    out = dev.submits[-1][1][1][1]
    assert out[:3] == bytes([9, 15, 23])
    assert store.load().profiles[0].dpi_levels[:3] == [1000, 1600, 2400]


def test_set_dpi_invalid(tmp_path):
    api, dev, _ = make(tmp_path)
    r = api.set_dpi([5100], 1)
    assert not r['ok'] and dev.submits == []


def test_binding_locked_refused(tmp_path):
    api, dev, _ = make(tmp_path)
    assert not api.set_binding(0, {'kind': 'disabled'})['ok']
    assert not api.set_binding(14, {'kind': 'disabled'})['ok']
    assert api.set_binding(2, {'kind': 'dpi', 'value': 3})['ok']
    assert dev.submits[-1][0] == 'matrix'


def test_delete_normal_refused(tmp_path):
    api, _, _ = make(tmp_path)
    normal = api.get_state()['normal_id']
    assert not api.delete_profile(normal)['ok']


def test_snap_values_validated(tmp_path):
    api, _, store = make(tmp_path)
    assert not api.set_snap_values([400, 5100])['ok']
    assert api.set_snap_values([1600, 400, 400, 800])['ok']
    assert store.load().snap_values == [400, 800, 1600]


def test_select_profile_applies_and_persists(tmp_path):
    api, dev, store = make(tmp_path)
    pid = api.get_state()['profiles'][2]['id']
    assert api.select_profile(pid)['ok']
    assert store.load().active_id == pid
    key, packets = dev.submits[-1]
    assert key == 'profile' and descramble(packets[0][1])[0] == 0x01


def test_games_are_exclusive(tmp_path):
    api, _, store = make(tmp_path)
    ids = [p['id'] for p in api.get_state()['profiles']]
    api.set_games(ids[1], ['Valorant.exe'])
    api.set_games(ids[2], ['valorant.exe'])
    st = store.load()
    assert st.get(ids[1]).games == [] and st.get(ids[2]).games == ['valorant.exe']


def test_save_macro_assigns_slot_and_uploads(tmp_path):
    api, dev, _ = make(tmp_path)
    r = api.save_macro({'name': 'AB', 'steps': [[1, 4], [2, 4]], 'repeat': 1})
    assert r['ok'] and r['slot'] == 1 and dev.submits[-1][0] == 'macro-1'
    assert not api.save_macro({'name': 'long', 'steps': [[1, 4], [2, 4]] * 40, 'repeat': 1})['ok']


def test_settings_and_status(tmp_path):
    ps = import_vendor(VENDOR)
    seen, opened = [], []
    api = Api(Store(tmp_path / 'p.json'), FakeDevice(), MacroStore(tmp_path / 'm.json'), debounce_s=0,
              settings={'autostart': False, 'dry_run': False}, on_setting=lambda k, v: seen.append((k, v)),
              status=lambda: {'present': True, 'dry_run': False}, on_open_main=lambda: opened.append(1))
    assert api.get_state()['settings'] == {'autostart': False, 'dry_run': False}
    assert api.set_setting('autostart', True)['ok'] and seen == [('autostart', True)]
    assert api.get_state()['settings']['autostart'] is True
    assert not api.set_setting('pointer_speed', 3)['ok']
    assert api.device_status() == {'ok': True, 'present': True, 'dry_run': False}
    api.open_main()
    assert opened == [1]


def test_set_current_dpi(tmp_path):
    api, dev, store = make(tmp_path)
    assert api.set_current_dpi(3)['ok']
    key, packets = dev.submits[-1]
    assert key == 'dpi-current' and descramble(packets[0][1])[:2] == bytes([0x0B, 3])
    assert store.load().profiles[0].dpi_current == 3
    assert not api.set_current_dpi(8)['ok']          # Standard has 7 active levels


def test_fewer_levels_clamps_current(tmp_path):
    api, dev, store = make(tmp_path)
    api.set_current_dpi(7)
    api.set_dpi([800, 1600], 2)
    assert store.load().profiles[0].dpi_current == 2


def test_profile_packets_select_current_level(tmp_path):
    from hades.effects import DEFAULT_EFFECTS
    from hades.profiles import profile_packets
    api, _, store = make(tmp_path)
    api.set_current_dpi(4)
    p = store.load().profiles[0]
    cmds = [descramble(d)[:2] for k, d in profile_packets(p, DEFAULT_EFFECTS) if k == 'feature']
    assert bytes([0x0B, 4]) in cmds


class ReadingDevice(FakeDevice):
    dry_run = False

    def __init__(self, reply):
        super().__init__()
        self.reply, self.reads = reply, []

    def read(self, cmd):
        self.reads.append(cmd)
        return self.reply


def _reading_api(tmp_path, reply, dry_run=False):
    api, _, store = make(tmp_path)
    dev = ReadingDevice(bytes([0x8B, reply, 0, 0, 0, 0, 0, 0]))
    dev.dry_run = dry_run
    api._dev = dev
    return api, dev, store


def test_mouse_dpi_buttons_update_the_profile(tmp_path, monkeypatch):
    api, dev, store = _reading_api(tmp_path, 2)
    r = api.read_current_dpi()
    assert r == {'ok': True, 'level': 2, 'changed': True}
    assert dev.reads == [0x8B] and dev.submits == []                 # reads only, never writes back
    assert store.load().get(store.load().active_id).dpi_current == 2


def test_no_reading_in_test_mode_or_when_switched_off(tmp_path, monkeypatch):
    import hades.bridge as b
    monkeypatch.setattr(b, 'CURRENT_DPI_READ_VERIFIED', False)
    api, dev, _ = _reading_api(tmp_path, 2)
    assert api.read_current_dpi()['level'] is None and dev.reads == []
    monkeypatch.setattr(b, 'CURRENT_DPI_READ_VERIFIED', True)
    api, dev, _ = _reading_api(tmp_path, 2, dry_run=True)
    assert api.read_current_dpi()['level'] is None and dev.reads == []


def test_deleting_a_macro_switches_off_buttons_that_used_it(tmp_path):
    api, dev, store = make(tmp_path)
    slot = api.save_macro({'name': 'AB', 'steps': [[1, 4], [2, 4]], 'repeat': 1})['slot']
    assert api.set_binding(3, {'kind': 'macro', 'value': slot, 'mode': 0})['ok']
    dev.submits.clear()
    r = api.delete_macro(slot)
    assert r == {'ok': True, 'buttons_cleared': 1}
    st = store.load()
    assert st.get(st.active_id).buttons[3].kind == 'disabled'
    assert [k for k, _ in dev.submits] == ['matrix']         # the mouse gets the updated buttons
    assert api.macros()['macros'] == []


def test_light_timing_is_measured_saved_and_scaled(tmp_path):
    from hades.bridge import Api
    ps = import_vendor(VENDOR)
    store = Store(tmp_path / 'profiles.json'); store.save(State(ps, ps[0].id, ps[0].id))
    path = tmp_path / 'light_timing.json'
    api = Api(store, FakeDevice(), MacroStore(tmp_path / 'm.json'), debounce_s=0, timing_path=path)
    assert api.set_light_timing(1, 2, [1.0, 1.1, 0.9, 1.0, 5.0])['seconds'] == 1.0   # median ignores a missed tap
    assert not api.set_light_timing(1, 2, [1.0])['ok']                               # needs a few taps
    again = Api(store, FakeDevice(), MacroStore(tmp_path / 'm.json'), debounce_s=0, timing_path=path)
    assert again.get_state()['light_timing']['1'] == {'speed': 2, 'seconds': 1.0, 'measured': True}


def test_tray_shortcut_is_checked_then_handed_to_the_app(tmp_path):
    seen = []
    ps = import_vendor(VENDOR)
    store = Store(tmp_path / 'p.json'); store.save(State(ps, ps[0].id, ps[0].id))
    api = Api(store, FakeDevice(), MacroStore(tmp_path / 'm.json'), debounce_s=0,
              settings={'tray_hotkey': 'ctrl+alt+h'}, on_setting=lambda k, v: seen.append((k, v)) or True)
    assert api.set_hotkey('Ctrl+Shift+F9') == {'ok': True, 'hotkey': 'ctrl+shift+f9'}
    assert seen == [('tray_hotkey', 'ctrl+shift+f9')]
    assert not api.set_hotkey('ctrl+alt')['ok']                    # no key
    api2 = Api(store, FakeDevice(), MacroStore(tmp_path / 'm.json'), debounce_s=0,
               settings={'tray_hotkey': 'ctrl+alt+h'}, on_setting=lambda k, v: False)
    assert not api2.set_hotkey('ctrl+alt+j')['ok']                 # taken by another program


def test_preview_lighting_reaches_the_mouse_but_is_not_saved(tmp_path):
    api, dev, store = make(tmp_path)
    before = store.load().get(store.load().active_id).lighting
    d = {'effect': 5, 'speed': 4, 'brightness': 4, 'colors': [[1, 2, 3]] * 8, 'same_color': True}
    assert api.preview_lighting(d)['ok']
    assert dev.submits[-1][0] == 'lighting'
    assert store.load().get(store.load().active_id).lighting == before
    api.end_preview()
    assert dev.submits[-1][0] == 'lighting'                       # the saved lighting goes back


def test_builtin_timing_is_used_until_measured(tmp_path, monkeypatch):
    import hades.bridge as b
    monkeypatch.setattr(b, 'BUILTIN_TIMING', {'1': {'speed': 2, 'seconds': 0.8}})
    api, _, _ = make(tmp_path)
    assert api.get_state()['light_timing']['1'] == {'speed': 2, 'seconds': 0.8, 'measured': False}


def test_animation_setting_is_allowed(tmp_path):
    api, _, _ = make(tmp_path)
    assert api.set_setting('animate_bg', False)['ok']


def test_profile_switch_cancels_pending_partial_changes(tmp_path):
    ps = import_vendor(VENDOR)
    store = Store(tmp_path / 'p.json'); store.save(State(ps, ps[0].id, ps[0].id))

    class Dev(FakeDevice):
        def __init__(self): super().__init__(); self.dropped = []
        def drop_pending(self, keys): self.dropped += list(keys)
    dev = Dev()
    api = Api(store, dev, MacroStore(tmp_path / 'm.json'), debounce_s=5)   # long debounce: still pending
    api.set_polling(500)
    api.select_profile(ps[1].id)
    assert not api._timers                                        # the debounced polling change is cancelled
    assert {'rate', 'dpi', 'lighting', 'matrix', 'dpi-current'} <= set(dev.dropped)
    assert [k for k, _ in dev.submits] == ['profile']


def test_read_current_dpi_is_quiet_while_writes_are_blocked(tmp_path):
    api, dev, _ = _reading_api(tmp_path, 2)
    def blocked(): raise RuntimeError('blocked')
    dev.write_guard = blocked
    assert api.read_current_dpi()['level'] is None and dev.reads == []


def test_light_timing_rejects_bad_input(tmp_path):
    api, _, _ = make(tmp_path)
    assert not api.set_light_timing(1, 2, ['x', 1, 2, 3])['ok']


def test_all_macros_can_be_sent_again(tmp_path):
    api, dev, _ = make(tmp_path)
    api.save_macro({'name': 'A', 'steps': [[1, 4], [2, 4]], 'repeat': 1})
    api.save_macro({'name': 'B', 'steps': [[1, 5], [2, 5]], 'repeat': 1})
    dev.submits.clear()
    api.upload_all_macros()
    assert [k for k, _ in dev.submits] == ['macro-1', 'macro-2']
