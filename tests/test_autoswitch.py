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
