import pytest
from hades.protocol import build, checksum, scramble, descramble, report_rate_cmd


def test_scramble_rate_1ms():
    assert scramble(build(0x01, 1)).hex(' ') == '26 8b c6 97 e9 6e f6 76'


def test_scramble_rate_8ms():
    assert scramble(build(0x01, 8)).hex(' ') == '26 8b 9e 97 31 6e f6 76'


def test_descramble_idle():
    assert descramble(bytes.fromhex('2688ee97f166f676')) == bytes(8)


def test_roundtrip():
    assert all(descramble(scramble(build(c, 1, 2, 3))) == build(c, 1, 2, 3) for c in range(256))


def test_checksum():
    assert checksum(bytes([0x01, 0x01, 0, 0, 0, 0, 0])) == 0xFD


def test_rate_hz():
    assert report_rate_cmd(1000) == scramble(build(0x01, 1))
    with pytest.raises(ValueError):
        report_rate_cmd(300)


def test_more_vectors():
    for plain, wire in [('0d0300070000', '268b2e97f9ce0e76'), ('11070800', '268ad697d9eef6b6'),
                        ('10001800', '268a9697f1e6f636'), ('12014008', '268d0e97e9d63876'),
                        ('13088000', '26870e9731defa76')]:
        assert scramble(build(*bytes.fromhex(plain))).hex() == wire
