import pytest
from hades.protocol import (MacroTooLong, colors_cmds, dpi_byte, dpi_cmds, effect_cmd, encode_dpi_table,
                            encode_macro, macro_cmds, scramble, build)


def test_dpi_table():
    assert encode_dpi_table([600, 1200, 1600, 2400, 3600, 5000, 10000, 2000], 7).hex(' ') == '05 0b 0f 17 23 31 72 80'


def test_dpi_invalid():
    for bad in (5100, 150, 10200, 650):
        with pytest.raises(ValueError):
            dpi_byte(bad)
    with pytest.raises(ValueError):
        encode_dpi_table([800], 2)
    with pytest.raises(ValueError):
        encode_dpi_table([800] * 8, 0)


def test_dpi_cmds():
    p = dpi_cmds([600, 1200, 1600, 2400, 3600, 5000, 10000, 2000], 7)
    assert p[0] == ('feature', bytes.fromhex('268ad697d9eef6b6'))
    assert p[1][0] == 'output' and p[1][1][:8].hex() == '050b0f1723317280' and len(p[1][1]) == 32


def test_colors():
    p = colors_cmds([(0, 255, 85)] * 8)
    assert p[0] == ('feature', bytes.fromhex('268a9697f1e6f636'))
    assert p[1][1][:24] == bytes([0, 255, 85] * 8) and len(p[1][1]) == 32
    with pytest.raises(ValueError):
        colors_cmds([(0, 0, 0)] * 7)


def test_effect():
    assert effect_cmd(3, 0, 7) == ('feature', bytes.fromhex('268b2e97f9ce0e76'))


def test_macro_capture():
    assert encode_macro([(1, 4), (2, 4), (1, 5), (2, 5)], 2)[:12].hex(' ') == '00 02 01 04 81 04 01 05 81 05 00 00'


def test_macro_delay():
    assert encode_macro([(1, 4), (2, 4), (0, 1000), (1, 5), (2, 5)], 2)[4] == 0xe4


def test_macro_long_delay():
    assert encode_macro([(1, 4), (2, 4), (0, 5000), (1, 5), (2, 5)], 1)[:16].hex(' ') == \
        '00 01 01 04 80 04 00 01 00 fa 01 05 81 05 00 00'


def test_macro_cmds_len():
    p = macro_cmds(8, bytes(128))
    assert [k for k, _ in p] == ['feature'] + ['output'] * 4
    assert p[0][1] == bytes.fromhex('26870e9731defa76')
    with pytest.raises(ValueError):
        macro_cmds(13, bytes(128))


def test_macro_too_long():
    with pytest.raises(MacroTooLong):
        encode_macro([(1, 4), (2, 4)] * 40, 1)


def test_current_dpi_cmd():
    from hades.protocol import current_dpi_cmd, descramble
    kind, data = current_dpi_cmd(2)
    assert kind == 'feature' and descramble(data)[:3] == bytes([0x0B, 2, 0])
    with pytest.raises(ValueError):
        current_dpi_cmd(0)
    with pytest.raises(ValueError):
        current_dpi_cmd(9)


def test_parse_current_dpi_reply():
    from hades.protocol import parse_current_dpi
    real = bytes.fromhex("8b05000000000000")                     # the real mouse's reply, 2026-12-18
    assert parse_current_dpi(real, active=7) == 5
    assert parse_current_dpi(bytes.fromhex("8b01000000000000"), active=7) == 1   # lowest level
    assert parse_current_dpi(real, active=4) is None                 # outside this profile's levels
    assert parse_current_dpi(bytes.fromhex("0b05000000000000"), active=7) is None
    assert parse_current_dpi(bytes.fromhex("8b05000000000011"), active=7) is None  # unexpected trailing bytes
