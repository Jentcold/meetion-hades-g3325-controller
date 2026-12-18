from hades.bindings import BUTTONS, DPI, MOUSE, Binding, editable, encode_matrix, from_wire, matrix_cmds, to_wire

CAPTURED = bytes.fromhex('0100f0000100f1000100f2000100f4000100f3000a060a010700010007000200'
                         '0100000001000000010000000100000001000000010000000400010004000200')


def test_roundtrip_captured():
    assert encode_matrix({i: from_wire(CAPTURED[4 * i:4 * i + 4]) for i in range(16)}) == CAPTURED


def test_macro_binding():
    assert to_wire(Binding('macro', value=8, mode=0)) == bytes([9, 0, 8, 0])
    assert from_wire(bytes([9, 0, 8, 0])) == Binding('macro', value=8, mode=0)


def test_dpi_binding():
    assert to_wire(Binding('dpi', DPI['up'])) == bytes([7, 0, 1, 0])


def test_mouse_binding():
    assert to_wire(Binding('mouse', MOUSE['back'])) == bytes([1, 0, 0xF4, 0])


def test_locked():
    assert not editable(0) and not editable(14) and not editable(15) and editable(2)


def test_scroll_forced():
    m = encode_matrix({14: Binding('disabled')})
    assert m[56:60] == bytes([4, 0, 1, 0])


def test_left_forced():
    assert encode_matrix({0: Binding('disabled')})[0:4] == bytes([1, 0, 0xF0, 0])


def test_buttons_wire_order():
    assert BUTTONS[5] == 'side_third' and BUTTONS[6] == 'dpi_up' and BUTTONS[7] == 'dpi_down'


def test_matrix_cmds():
    p = matrix_cmds({i: from_wire(CAPTURED[4 * i:4 * i + 4]) for i in range(16)})
    assert p[0] == ('feature', bytes.fromhex('268d0e97e9d63876'))
    assert b''.join(d for _, d in p[1:]) == CAPTURED
