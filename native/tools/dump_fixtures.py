"""Record the exact packets the Python app makes, so the native app can be checked byte for byte.

Run from the repo root:  python native/tools/dump_fixtures.py
Writes native/fixtures/packets.json. Only synthetic data and the test copies of the vendor files are used.
"""
from __future__ import annotations

import json
import random
import sys
from dataclasses import asdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "src"))

from hades import protocol as P                      # noqa: E402
from hades.bindings import Binding, encode_matrix, from_wire, matrix_cmds  # noqa: E402
from hades.effects import DEFAULT_EFFECTS, effect_packet  # noqa: E402
from hades.macros import Macro, upload_packets       # noqa: E402
from hades.profiles import (Lighting, Profile, _to_json, import_vendor, ini_entry_to_wire,  # noqa: E402
                            profile_packets)


def pk(packets):
    return [[k, d.hex()] for k, d in packets]


def main() -> None:
    rnd = random.Random(3325)
    out: dict = {}

    # scramble / descramble of raw 8-byte blocks
    blocks = [bytes(rnd.randrange(256) for _ in range(8)) for _ in range(60)]
    out["scramble"] = [[b.hex(), P.scramble(b).hex()] for b in blocks]
    out["build"] = [[[c, *ps], P.build(c, *ps).hex()] for c, ps in
                    [(0x01, [1]), (0x0B, [3]), (0x11, [4, 8]), (0x12, [1, 0x40, 8]), (0x8B, []), (0x0D, [5, 0xFF, 7])]]
    out["rate"] = {str(hz): P.report_rate_cmd(hz).hex() for hz in (125, 250, 500, 1000)}

    dpi_cases = [([800, 1600, 2400, 3200, 4800, 6400, 8000, 10000], 4), ([200, 5000, 5200, 10000], 4),
                 ([400], 1), ([1000, 1200, 1600, 2000, 2400, 3200, 3600, 4000], 8)]
    out["dpi"] = [[lv, a, pk(P.dpi_cmds(lv, a))] for lv, a in dpi_cases]
    out["dpi_byte"] = {str(d): P.dpi_byte(d) for d in (200, 300, 1600, 5000, 5200, 6400, 10000)}
    out["current_dpi"] = {str(l): pk([P.current_dpi_cmd(l)]) for l in range(1, 9)}
    out["parse_current_dpi"] = [["8b0000000000000000"[:16], 4, P.parse_current_dpi(bytes.fromhex("8b00000000000000"), 4)],
                                ["8b01000000000000", 4, P.parse_current_dpi(bytes.fromhex("8b01000000000000"), 4)],
                                ["8b05000000000000", 4, P.parse_current_dpi(bytes.fromhex("8b05000000000000"), 4)],
                                ["8b04000000000000", 4, P.parse_current_dpi(bytes.fromhex("8b04000000000000"), 4)],
                                ["8b02000000000001", 4, P.parse_current_dpi(bytes.fromhex("8b02000000000001"), 4)]]

    cols = [(rnd.randrange(256), rnd.randrange(256), rnd.randrange(256)) for _ in range(8)]
    out["colors"] = [[cols, pk(P.colors_cmds(cols))]]

    out["effects_table"] = [asdict(e) for e in DEFAULT_EFFECTS]
    out["effect"] = [[m, s, b, pk([effect_packet(DEFAULT_EFFECTS, m, s, b)])]
                     for m in range(-1, len(DEFAULT_EFFECTS) + 1) for s in range(-1, 6) for b in range(0, 6)]

    macro_cases = [
        ([(1, 4), (2, 4)], 1),
        ([(0, 30), (1, 4), (0, 50), (2, 4), (0, 120), (3, 0xF0), (0, 10), (4, 0xF0)], 3),
        ([(1, 0x1E), (0, 2000), (2, 0x1E), (0, 15000), (1, 0x1F), (0, 2_000_000), (2, 0x1F), (0, 4_000_000), (1, 5), (2, 5)], 65535),
        ([(0, 100)], 1),
        ([(1, k) for k in range(4, 20)] + [(2, k) for k in range(4, 20)], 2),
    ]
    out["macro"] = []
    for steps, rep in macro_cases:
        try:
            enc = P.encode_macro(steps, rep).hex()
        except P.MacroTooLong:
            enc = "too_long"
        out["macro"].append([[list(s) for s in steps], rep, enc])
    long_steps = [(1, 4), (2, 4)] * 40
    try:
        P.encode_macro(long_steps, 1)
        out["macro"].append([[list(s) for s in long_steps], 1, "ok?"])
    except P.MacroTooLong:
        out["macro"].append([[list(s) for s in long_steps], 1, "too_long"])
    out["macro_upload"] = [[5, [[1, 4], [2, 4]], 1, pk(upload_packets(Macro("m", 5, [(1, 4), (2, 4)], 1)))]]

    bind_sets = [
        {},
        {0: Binding("mouse", 0xF0), 1: Binding("mouse", 0xF1), 2: Binding("mouse", 0xF2), 3: Binding("mouse", 0xF4),
         4: Binding("mouse", 0xF3), 5: Binding("disabled"), 6: Binding("dpi", 1), 7: Binding("dpi", 2)},
        {3: Binding("key", 0x06), 4: Binding("combo", 0x16, 0x01), 5: Binding("media", 0x00E9), 6: Binding("macro", 3, 0, 2),
         7: Binding("scroll", 1), 8: Binding("fire", 0xF0, 30, 3), 9: Binding("raw", 0x0B112233), 10: Binding("dpi", 3)},
    ]
    out["matrix"] = [[{str(k): asdict(v) for k, v in bs.items()}, pk(matrix_cmds(bs))] for bs in bind_sets]
    wires = ["010000f0", "01000000", "0700010000"[:8], "09020300", "04000100", "0af01e03", "00011600", "0300e900",
             "0b112233", "01020000", "07000101"]
    out["from_wire"] = [[w, asdict(from_wire(bytes.fromhex(w)))] for w in wires]
    ini_entries = [[0, 0, 0xF0, 0], [0, 0, 0x1E, 3], [1, 0, 0xF0, 3], [2, 1, 6, 0], [3, 0, 0xE9, 0], [4, 1, 2, 0],
                   [5, 0, 1, 0], [5, 0, 4, 0], [8, 0, 1, 0], [255, 0, 1, 0], [6, 0, 0x21, 2], [7, 0, 0x94, 1], [9, 1, 2, 3]]
    out["ini_entry"] = [[e, ini_entry_to_wire(e).hex()] for e in ini_entries]

    # whole profiles
    profs = [
        Profile("p1", "One", 500, [400, 800, 1600, 3200, 6400, 8000, 9000, 10000], 5, 3,
                Lighting(5, 1, 3, cols, False), bind_sets[2], ["game.exe"]),
        Profile("p2", "Two", 125, [800, 1600], 2, 9, Lighting(0, 2, 4, [(10, 20, 30)] * 8, True), bind_sets[1]),
    ]
    out["profile_packets"] = [[_to_json_profile(p), pk(profile_packets(p, DEFAULT_EFFECTS))] for p in profs]

    vendor = import_vendor(ROOT / "tests" / "fixtures" / "vendor")
    out["vendor_import"] = [_to_json_profile(p) for p in vendor]
    out["vendor_packets"] = [pk(profile_packets(p, DEFAULT_EFFECTS)) for p in vendor]

    dest = ROOT / "native" / "fixtures" / "packets.json"
    dest.write_text(json.dumps(out, indent=0), encoding="utf-8")
    print(f"wrote {dest} ({dest.stat().st_size} bytes)")


def _to_json_profile(p: Profile) -> dict:
    d = asdict(p)
    d["buttons"] = {str(k): v for k, v in d["buttons"].items()}
    d["lighting"]["colors"] = [list(c) for c in d["lighting"]["colors"]]
    return d


if __name__ == "__main__":
    main()
