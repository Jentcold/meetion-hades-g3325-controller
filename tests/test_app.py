from pathlib import Path

import pytest
from hades.app import Settings, autostart_command, first_write_guard, initial_state, parse_args
from hades.device import NotAllowed

VENDOR = Path(__file__).parent / 'fixtures' / 'vendor'


def test_autostart_command_frozen():
    assert autostart_command(r'C:\Apps\HadesControl.exe', frozen=True) == '"C:\\Apps\\HadesControl.exe" --tray'


def test_autostart_command_script():
    cmd = autostart_command(r'C:\Py\pythonw.exe', frozen=False)
    assert cmd == '"C:\\Py\\pythonw.exe" -m hades --tray'


def test_parse_args():
    a = parse_args(['--tray'])
    assert a.tray and not a.open and not a.dry_run and a.data_dir is None
    a = parse_args(['--dry-run', '--open', '--data-dir', 'x'])
    assert a.dry_run and a.open and a.data_dir == 'x'


def test_settings_roundtrip(tmp_path):
    s = Settings(tmp_path / 'settings.json')
    assert s.data == {'autostart': False, 'dry_run': False, 'first_write_ok': False, 'tray_hotkey': 'ctrl+alt+h', 'animate_bg': True}
    s.set('first_write_ok', True)
    assert Settings(tmp_path / 'settings.json').data['first_write_ok'] is True


def test_settings_corrupt(tmp_path):
    (tmp_path / 'settings.json').write_text('nope')
    assert Settings(tmp_path / 'settings.json').data['first_write_ok'] is False


def test_first_write_guard(tmp_path):
    s = Settings(tmp_path / 'settings.json')
    g = first_write_guard(s)
    with pytest.raises(NotAllowed):
        g()
    s.set('first_write_ok', True)
    g()


def test_initial_state_imports_vendor():
    st = initial_state(VENDOR)
    assert [p.name for p in st.profiles][:2] == ['Standard', 'normal']
    assert st.normal_id == st.profiles[0].id == st.active_id


def test_initial_state_no_vendor(tmp_path):
    st = initial_state(tmp_path / 'missing')
    assert st.profiles[0].name == 'Normal use'


def test_bridge_exposes_only_its_own_methods(tmp_path):
    """pywebview walks every public attribute of js_api; a link back to the App (windows, tray) froze the UI."""
    import inspect
    from hades.app import AppApi
    from hades.macros import MacroStore
    from hades.profiles import Store

    class Dev:
        def submit(self, k, p): pass

    api = AppApi(Store(tmp_path / 'p.json'), Dev(), MacroStore(tmp_path / 'm.json'), debounce_s=0)
    api.attach(object())
    public = [n for n in dir(api) if not n.startswith('_')]
    nested = [n for n in public if not callable(getattr(api, n)) and hasattr(getattr(api, n), '__module__')]
    assert nested == []
    assert 'quit' not in public and 'app' not in public


def test_window_buttons_reach_the_app(tmp_path):
    from hades.app import AppApi
    from hades.macros import MacroStore
    from hades.profiles import Store

    class Dev:
        def submit(self, k, p): pass

    calls = []

    class FakeApp:
        def win_minimize(self): calls.append('min')
        def win_toggle_maximize(self): calls.append('max')
        def win_close(self): calls.append('close')
        def hide_flyout(self): calls.append('hide')

    api = AppApi(Store(tmp_path / 'p.json'), Dev(), MacroStore(tmp_path / 'm.json'), debounce_s=0)
    api.attach(FakeApp())
    for f in (api.win_minimize, api.win_toggle_maximize, api.win_close, api.hide_flyout):
        assert f()['ok']
    assert calls == ['min', 'max', 'close', 'hide']


def test_window_size_fits_screen():
    from hades.app import window_size
    assert window_size(1920, 1080) == (1280, 800)
    assert window_size(1536, 864) == (1280, 750)      # 1080p at 125 % scaling
    assert window_size(1280, 720) == (1126, 618)


def test_settings_keep_the_shortcut_as_text(tmp_path):
    s = Settings(tmp_path / 'settings.json')
    s.set('tray_hotkey', 'ctrl+shift+f9')
    assert Settings(tmp_path / 'settings.json').data['tray_hotkey'] == 'ctrl+shift+f9'


def test_closing_the_dashboard_frees_it():
    """Closing the dashboard destroys its window (frees its browser memory); reopening makes a new one."""
    from hades.app import App

    class Win:
        destroyed = False
        def destroy(self): self.destroyed = True
        def hide(self): raise AssertionError("closing must not just hide the window")

    app = App.__new__(App)
    app.main, app.quitting, app._maximized = Win(), False, False
    w = app.main
    app.win_close()
    assert w.destroyed
    assert app._main_closing() is True
    app._main_closed()
    assert app.main is None


def test_lean_browser_flags_are_set_unless_overridden(monkeypatch):
    from hades.app import lean_browser_env
    monkeypatch.delenv("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", raising=False)
    env = {}
    lean_browser_env(env)
    flags = env["WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS"]
    assert "ElasticOverscroll" in flags and "--renderer-process-limit=1" in flags and "--disable-gpu" not in flags
    env = {"WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS": "--mine"}
    lean_browser_env(env)
    assert env["WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS"] == "--mine"


def test_idle_ui_is_shut_down_and_can_start_again():
    """With nothing on screen the browser engine is shut down; the next request starts it again."""
    import threading
    from hades.app import App

    class Win:
        destroyed = False
        def destroy(self): self.destroyed = True

    app = App.__new__(App)
    app._ui_lock, app._ui_needed = threading.RLock(), threading.Event()
    app._ui_needed.set()
    app.webview, app.flyout, app.main, app._flyout_shown = object(), Win(), None, True
    assert not app._ui_idle()                     # tray panel on screen
    app._stop_ui()
    assert app.webview is not None
    app._flyout_shown = False
    fly = app.flyout
    assert app._ui_idle()
    app._stop_ui()
    assert fly.destroyed and app.webview is None and app.flyout is None and not app._ui_needed.is_set()
    assert app._start_ui("flyout") is True and app._ui_needed.is_set() and app._want == "flyout"


def test_frameless_windows_get_their_size_back_after_loading():
    from hades.app import fit_size

    class Ev:
        def __init__(self): self.fns = []
        def __iadd__(self, fn): self.fns.append(fn); return self

    class Win:
        def __init__(self): self.events = type("E", (), {})(); self.events.loaded = Ev(); self.sized = None
        def resize(self, w, h): self.sized = (w, h)

    w = Win()
    fit_size(w, 320, 440)
    for fn in w.events.loaded.fns:
        fn()
    assert w.sized == (320, 440)
