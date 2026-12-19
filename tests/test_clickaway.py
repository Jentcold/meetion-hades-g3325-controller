from hades.clickaway import is_outside_click, reopen_blocked


def test_new_press_on_another_program_closes():
    assert is_outside_click(prev_down=False, down=True, clicked_pid=999, own_pid=1, since_shown=1.0)


def test_held_button_is_not_a_new_click():
    assert not is_outside_click(prev_down=True, down=True, clicked_pid=999, own_pid=1, since_shown=1.0)


def test_click_on_our_own_windows_keeps_it_open():
    assert not is_outside_click(prev_down=False, down=True, clicked_pid=1, own_pid=1, since_shown=1.0)


def test_the_click_that_opened_it_does_not_close_it():
    assert not is_outside_click(prev_down=False, down=True, clicked_pid=999, own_pid=1, since_shown=0.1)


def test_tray_click_that_closed_it_does_not_reopen_it():
    assert reopen_blocked(now=10.2, hidden_at=10.0)
    assert not reopen_blocked(now=11.0, hidden_at=10.0)
    assert not reopen_blocked(now=10.2, hidden_at=None)


def test_click_inside_the_panel_counts_as_ours():
    """The panel's page is a WebView2 child window owned by another process; its top-level window is ours."""
    import ctypes.wintypes as W
    from hades import clickaway

    class U32:
        def GetCursorPos(self, p): pass
        def WindowFromPoint(self, pt): return 222            # the WebView2 child window
        def GetAncestor(self, h, flag):
            assert flag == clickaway.GA_ROOT
            return 111 if h == 222 else h                      # our panel
        def GetWindowThreadProcessId(self, h, pid_ref):
            pid_ref._obj.value = {111: 500, 222: 900}[h]

    assert clickaway._pid_under_cursor(U32()) == 500
