from hades.autoswitch import SwitchState, decide, manual

RULES = {'valorant.exe': 'fps', 'league of legends.exe': 'moba'}


def run(seq, st=None):
    st = st or SwitchState(current_id='normal')
    applied = []
    for fg, t in seq:
        st, a = decide(st, fg, t, RULES, 'normal')
        applied.append(a)
    return st, applied


def test_enter_game():
    st, a = run([('explorer.exe', 0), ('VALORANT.exe', 1)])
    assert a == [None, 'fps'] and st.current_id == 'fps'


def test_alt_tab_under_2s_no_switch():
    _, a = run([('valorant.exe', 0), ('discord.exe', 10), ('discord.exe', 11.5), ('valorant.exe', 11.9)])
    assert a == ['fps', None, None, None]


def test_leave_after_2s_normal():
    st, a = run([('valorant.exe', 0), ('discord.exe', 10), ('discord.exe', 11), ('discord.exe', 12.0)])
    assert a == ['fps', None, None, 'normal'] and st.current_id == 'normal'


def test_switch_between_games():
    _, a = run([('valorant.exe', 0), ('league of legends.exe', 5)])
    assert a == ['fps', 'moba']


def test_unqueryable_is_unknown():
    _, a = run([(None, 0), (None, 10)])
    assert a == [None, None]
    _, a = run([('valorant.exe', 0), (None, 1), (None, 3.1)])
    assert a == ['fps', None, 'normal']


def test_manual_holds_outside_games():
    st = manual(SwitchState(current_id='normal'), 'mmo')
    _, a = run([('explorer.exe', 0), ('explorer.exe', 100)], st)
    assert a == [None, None]


def test_manual_in_game_until_leave():
    st, _ = run([('valorant.exe', 0)])
    st = manual(st, 'mmo')
    st, a = run([('valorant.exe', 1), ('explorer.exe', 2), ('explorer.exe', 4.5)], st)
    assert a == [None, None, 'normal']


def test_paused():
    st = SwitchState(current_id='normal', paused=True)
    _, a = run([('valorant.exe', 0)], st)
    assert a == [None]


def test_rules_can_match_a_browser_tab_by_title():
    from hades.autoswitch import match_rule
    rules = {'brave.exe|old school runescape': 'mmo', 'leagueclientux.exe': 'lol'}
    assert match_rule(rules, 'brave.exe', 'Old School RuneScape - Play Now - Brave') == 'brave.exe|old school runescape'
    assert match_rule(rules, 'brave.exe', 'YouTube - Brave') is None              # other tabs don't switch
    assert match_rule(rules, 'leagueclientux.exe', 'League of Legends') == 'leagueclientux.exe'
    assert match_rule({'brave.exe': 'mmo'}, 'BRAVE.EXE', 'anything') == 'brave.exe'   # whole browser still works


def test_watcher_switches_only_on_the_matching_tab():
    from hades.autoswitch import Watcher
    seen, fg = [], ['brave.exe', 'YouTube - Brave']
    w = Watcher(lambda: ({'brave.exe|runescape': 'mmo'}, 'normal'), seen.append, 'normal', probe=lambda: tuple(fg), is_own=lambda: False)
    w.tick(0); assert seen == []
    fg[1] = 'RuneScape - Brave'; w.tick(1); assert seen == ['mmo']


def test_own_window_in_front_keeps_the_game_profile():
    """Opening the tray panel or dashboard over a game must not count as leaving the game."""
    from hades.autoswitch import Watcher
    fg = {"exe": "game.exe", "own": False}
    switched = []
    w = Watcher(lambda: ({"game.exe": "g"}, "normal"), switched.append, "normal",
                probe=lambda: (fg["exe"], ""), is_own=lambda: fg["own"])
    w.tick(0.0)
    assert switched == ["g"]
    fg.update(exe="explorer.exe")          # the tray click goes to the taskbar first
    w.tick(0.5)
    fg.update(exe="hadescontrol.exe", own=True)
    for t in (1.0, 3.0, 6.0, 10.0):
        w.tick(t)
    assert switched == ["g"]
    fg.update(exe="game.exe", own=False)
    w.tick(11.0)
    assert switched == ["g"] and w.state.current_id == "g"
