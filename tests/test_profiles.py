import json
from pathlib import Path

from hades.bindings import encode_matrix
from hades.effects import DEFAULT_EFFECTS
from hades.profiles import State, Store, default_state, import_vendor, profile_packets
from hades.protocol import descramble

VENDOR = Path(__file__).parent / 'fixtures' / 'vendor'
CAPTURED = bytes.fromhex('0100f0000100f1000100f2000100f4000100f3000a060a010700010007000200'
                         '0100000001000000010000000100000001000000010000000400010004000200')


def test_import_five():
    ps = import_vendor(VENDOR)
    assert [p.name for p in ps] == ['Standard', 'normal', 'Rainbow', 'MMO', 'MGRR']
    std = ps[0]
    assert std.dpi_levels == [600, 1200, 1600, 2400, 3600, 5000, 10000, 2000]
    assert std.dpi_active == 7 and std.polling_hz == 1000
    assert std.lighting.colors == [(0, 255, 85)] * 8 and std.lighting.same_color


def test_import_matrix_matches_capture():
    assert encode_matrix(import_vendor(VENDOR)[0].buttons) == CAPTURED


def test_packets_order():
    p = import_vendor(VENDOR)[0]
    cmds = [descramble(d)[0] for k, d in profile_packets(p, DEFAULT_EFFECTS) if k == 'feature']
    assert cmds == [0x01, 0x12, 0x11, 0x0B, 0x0D, 0x10]


def test_standard_effect_matches_capture():
    p = import_vendor(VENDOR)[0]
    eff = [d for k, d in profile_packets(p, DEFAULT_EFFECTS) if k == 'feature' and descramble(d)[0] == 0x0D][0]
    assert descramble(eff)[:4] == bytes([0x0D, 3, 0, 7])


def test_same_color_fills_8():
    p = import_vendor(VENDOR)[1]
    p.lighting.same_color = True
    out = [d for k, d in profile_packets(p, DEFAULT_EFFECTS) if k == 'output']
    assert out[-1][:24] == bytes(p.lighting.colors[0]) * 8


def test_roundtrip(tmp_path):
    s = Store(tmp_path / 'profiles.json')
    st = State(import_vendor(VENDOR), normal_id='', active_id='', snap_values=[400, 800])
    st.normal_id = st.active_id = st.profiles[0].id
    s.save(st)
    assert s.load() == st


def test_corrupt_json(tmp_path):
    f = tmp_path / 'profiles.json'
    f.write_text('{not json')
    st = Store(f, fallback=default_state).load()
    assert st.profiles and st.normal_id == st.profiles[0].id
    assert (tmp_path / 'profiles.json.corrupt').exists()


def test_missing_file(tmp_path):
    st = Store(tmp_path / 'x.json', fallback=default_state).load()
    assert st.profiles[0].name == 'Normal use'


def test_atomic_save_keeps_bak(tmp_path):
    f = tmp_path / 'profiles.json'
    s = Store(f)
    st = default_state()
    s.save(st)
    st.profiles[0].name = 'Changed'
    s.save(st)
    assert json.loads((tmp_path / 'profiles.json.bak').read_text())['profiles'][0]['name'] == 'Normal use'
    assert not list(tmp_path.glob('*.tmp'))
