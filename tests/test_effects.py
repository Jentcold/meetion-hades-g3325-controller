from hades.effects import COLOR_SLOTS, DEFAULT_EFFECTS


def test_effect_rules_match_the_old_app():
    # (name, speed, brightness, own colours) from the vendor lighting screen (r013.qml)
    want = [("Static", 0, 1, 1), ("Breath", 1, 0, 1), ("Neon", 1, 0, 0), ("Off", 0, 0, 0),
            ("Twinkling", 0, 1, 1), ("Wave", 1, 1, 0), ("Gliding", 0, 0, 0), ("Finger moving", 0, 1, 0),
            ("Vertical flipping", 1, 1, 0), ("Yo-yo", 1, 1, 1), ("Spotlight", 1, 1, 1)]
    got = [(e.name, int(e.uses_speed), int(e.uses_brightness), int(e.uses_colors)) for e in DEFAULT_EFFECTS]
    assert got == want


def test_all_eight_colour_slots_are_editable():
    # the real mouse cycles through all 8 slots in an effect (owner, 2026-12-18), even though the
    # vendor screen only showed 4 of them
    assert COLOR_SLOTS == tuple(range(8))
