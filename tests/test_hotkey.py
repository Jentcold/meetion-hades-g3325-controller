import pytest
from hades.hotkey import parse


def test_parse_default():
    assert parse('ctrl+alt+h') == (0x2 | 0x1, ord('H'))


def test_parse_function_key():
    assert parse('Win+Shift+F9') == (0x8 | 0x4, 0x78)


@pytest.mark.parametrize('bad', ['h', 'ctrl+alt', 'ctrl+hyper+h', 'ctrl+alt+enter', ''])
def test_parse_rejects(bad):
    with pytest.raises(ValueError):
        parse(bad)
