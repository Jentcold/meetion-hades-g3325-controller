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
    assert s.data == {'autostart': False, 'dry_run': False, 'first_write_ok': False}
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
