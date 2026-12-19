"""Entry point: tray icon, tray flyout, lazily created main window, background services, autostart."""
from __future__ import annotations

import argparse
import json
import logging
import logging.handlers
import os
import sys
import threading
import time
from pathlib import Path
from typing import Any

from .bridge import Api
from .device import MouseDevice, NotAllowed
from .macros import MacroStore
from .profiles import State, Store, default_state, import_vendor

APP_NAME = "HadesControl"
HOTKEY = "ctrl+alt+h"                  # opens/closes the tray panel from anywhere
RUN_KEY = r"Software\Microsoft\Windows\CurrentVersion\Run"
VENDOR_SETTINGS = Path(r"C:\Program Files (x86)\MeeTionGaming\HadesG3325\modules\setting")
log = logging.getLogger("hades")


# -- small, testable pieces ----------------------------------------------------

FLY_W, FLY_H = 320, 440   # tray panel size

UI_IDLE_S = 60   # after this long with no window on screen, the browser engine is shut down to free memory

# WebView2 start-up flags: one page process, no background services the app never uses.
# (Software drawing was tried: less memory but several times the CPU while the background moves.)
LEAN_BROWSER_FLAGS = ("--disable-features=ElasticOverscroll,msSmartScreenProtection,OptimizationHints,Translate,"
                      "AutofillServerCommunication,MediaRouter --renderer-process-limit=1 --disable-background-networking "
                      "--disable-component-update --disable-extensions --disable-sync --no-pings")


def fit_size(win, w: int, h: int) -> None:
    """pywebview shrinks a frameless window by the size of the border and title bar it doesn't have
    (14 x 38 px here, which cut off the tray panel's button); set the size again once the page has loaded."""
    win.events.loaded += lambda *_: win.resize(w, h)


def lean_browser_env(env=os.environ) -> None:
    """WebView2 reads this variable in place of the flags pywebview sets; a value already set wins."""
    env.setdefault("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", LEAN_BROWSER_FLAGS)


def parse_args(argv: list[str]) -> argparse.Namespace:
    p = argparse.ArgumentParser(prog="HadesControl")
    p.add_argument("--tray", action="store_true", help="start in the tray (the default; used by autostart)")
    p.add_argument("--open", action="store_true", help="open the main window at start (for development)")
    p.add_argument("--dry-run", action="store_true", help="log commands instead of sending them to the mouse")
    p.add_argument("--data-dir", default=None, help="settings folder (default %%APPDATA%%\\HadesControl)")
    return p.parse_args(argv)


def autostart_command(exe: str, frozen: bool) -> str:
    return f'"{exe}" --tray' if frozen else f'"{exe}" -m hades --tray'


def data_dir(override: str | None) -> Path:
    return Path(override) if override else Path(os.environ.get("APPDATA", Path.home())) / APP_NAME


class Settings:
    DEFAULTS = {"autostart": False, "dry_run": False, "first_write_ok": False, "tray_hotkey": HOTKEY,
                "animate_bg": True}

    def __init__(self, path: Path):
        self.path = Path(path)
        self.data = dict(self.DEFAULTS)
        try:
            loaded = json.loads(self.path.read_text(encoding="utf-8"))
            self.data.update({k: type(self.DEFAULTS[k])(v) for k, v in loaded.items() if k in self.DEFAULTS})
        except (OSError, ValueError, AttributeError):
            pass

    def set(self, key: str, value: Any) -> None:
        self.data[key] = type(self.DEFAULTS.get(key, False))(value)
        self.path.parent.mkdir(parents=True, exist_ok=True)
        tmp = self.path.with_name(self.path.name + ".tmp")
        tmp.write_text(json.dumps(self.data, indent=1), encoding="utf-8")
        os.replace(tmp, self.path)


def first_write_guard(settings: Settings):
    def guard() -> None:
        if not settings.data["first_write_ok"]:
            raise NotAllowed("Open Hades Control and confirm before it changes the mouse")
    return guard


def initial_state(vendor_dir: Path = VENDOR_SETTINGS) -> State:
    """First run: the vendor app's profiles (read-only import), else one default profile."""
    try:
        profiles = import_vendor(vendor_dir)
    except (OSError, ValueError, KeyError):
        profiles = []
    if not profiles:
        return default_state()
    return State(profiles, profiles[0].id, profiles[0].id)


def set_autostart(enabled: bool) -> None:
    """Called only from the Settings toggle (the owner's click)."""
    import winreg
    frozen = getattr(sys, "frozen", False)
    exe = sys.executable if frozen else str(Path(sys.executable).with_name("pythonw.exe"))
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_KEY, 0, winreg.KEY_SET_VALUE) as k:
        if enabled:
            winreg.SetValueEx(k, APP_NAME, 0, winreg.REG_SZ, autostart_command(exe, frozen))
        else:
            try:
                winreg.DeleteValue(k, APP_NAME)
            except FileNotFoundError:
                pass


def hotkey_label(combo: str) -> str:
    return "+".join(p.strip().capitalize() if len(p.strip()) > 1 else p.strip().upper() for p in combo.split("+"))


def window_size(screen_w: int, screen_h: int) -> tuple[int, int]:
    """Main window size: 1280x800, shrunk to fit smaller or scaled screens (taskbar included)."""
    return min(1280, int(screen_w * 0.88)), min(800, int((screen_h - 48) * 0.92))


def ui_dir() -> Path:
    base = Path(getattr(sys, "_MEIPASS", Path(__file__).resolve().parents[2]))
    return base / "ui"


def tray_image():
    from PIL import Image, ImageDraw
    logo = ui_dir() / "img" / "app-icon.png"
    if logo.exists():
        return Image.open(logo).convert("RGBA")
    im = Image.new("RGBA", (64, 64), (0, 0, 0, 0))   # fallback if the icon file is missing
    d = ImageDraw.Draw(im)
    d.regular_polygon((32, 32, 28), 6, fill=(232, 70, 44, 255))
    return im


# -- the running app --------------------------------------------------------------

class AppApi(Api):
    """Api plus the window-management calls the pages make.

    pywebview exposes every public attribute of this object to the page, walking into nested objects;
    the App link must stay private, or the walk reaches the windows and freezes the UI thread."""

    def attach(self, app: "App") -> None:
        self._app = app

    def hide_flyout(self) -> dict:
        self._app.hide_flyout()
        return {"ok": True}

    # the main window has no Windows title bar; the page draws its own buttons
    def win_minimize(self) -> dict:
        self._app.win_minimize()
        return {"ok": True}

    def win_toggle_maximize(self) -> dict:
        self._app.win_toggle_maximize()
        return {"ok": True}

    def win_close(self) -> dict:
        self._app.win_close()
        return {"ok": True}


class App:
    def __init__(self, args: argparse.Namespace):
        from . import services, transport
        from .autoswitch import Watcher

        self.webview = None                               # imported on first use: keeps the tray light
        self._ui_needed = threading.Event()
        self._ui_lock = threading.RLock()
        self._want = None                                 # what to show when the UI first starts
        self.dir = data_dir(args.data_dir)
        self.dir.mkdir(parents=True, exist_ok=True)
        _setup_logging(self.dir / "hades.log")
        self.settings = Settings(self.dir / "settings.json")
        if args.dry_run:
            self.settings.data["dry_run"] = True          # this run only; not saved

        store = Store(self.dir / "profiles.json", fallback=initial_state)
        self.device = MouseDevice(transport.HidTransport.open, dry_run=self.settings.data["dry_run"], log=log.info)
        vendor = services.vendor_guard()
        first = first_write_guard(self.settings)

        def guard() -> None:
            first()
            vendor()
        self.device.write_guard = guard
        self._present = False

        self.api = AppApi(store, self.device, MacroStore(self.dir / "macros.json"),
                          on_manual_select=lambda pid: self.watcher.set_manual(pid),
                          on_pause=lambda p: (self.watcher.set_paused(p), self._update_menu()),
                          settings=self.settings.data, on_setting=self._on_setting,
                          status=lambda: {"present": self._present, "dry_run": self.device.dry_run},
                          on_open_main=self.open_main, timing_path=self.dir / "light_timing.json")
        self.api.attach(self)
        if not (self.dir / "profiles.json").exists():
            store.save(self.api._st)                       # keep the first-run import
        self.watcher = Watcher(self.api.game_rules, self._auto_switch, self.api._st.active_id)

        self.presence = services.PresenceMonitor(self._probe, self._resend_all)
        self.device.on_gone = self.presence.rearm      # a failed write is redone on the next check
        self._vendor_was = False
        self.main = None
        self.flyout = None
        self._flyout_shown = False
        self._flyout_shown_at = 0.0
        self._flyout_hidden_at = None
        self._maximized = False
        self.icon = None
        self._hotkey = None
        self.quitting = False
        self.open_at_start = args.open

    def _resend_all(self) -> None:
        log.info("mouse ready; sending the active profile and macros")
        if self.settings.data["first_write_ok"]:
            self.api.apply_active()
            self.api.upload_all_macros()

    def _probe(self) -> bool:
        from . import services
        from .transport import is_present
        self._present = is_present()
        vendor = services.vendor_running()
        if self._vendor_was and not vendor and self._present:
            self._resend_all()                       # the MeeTion app closed: put our settings back
        self._vendor_was = vendor
        return self._present

    # settings and switching
    def _on_setting(self, key: str, value: Any):
        if key == "tray_hotkey":                          # swap shortcuts; keep the old one if the new is taken
            from . import hotkey
            new = hotkey.start(value, self.toggle_flyout, log.warning)
            if not new.ok:
                return False
            if self._hotkey is not None:
                self._hotkey.stop()
            self._hotkey = new
            self.settings.set(key, value)
            self._update_menu()
            return True
        self.settings.set(key, value)
        if key == "autostart":
            set_autostart(value)
        elif key == "dry_run":
            self.device.dry_run = value
        elif key == "first_write_ok" and value:
            self.api.apply_active()

    def _auto_switch(self, pid: str) -> None:
        log.info("auto-switch to %s", pid)
        self.api.select_profile(pid, manual=False)
        self.refresh_windows()
        self._update_menu()

    def refresh_windows(self) -> None:
        for w in (self.main, self.flyout):
            if w is not None:
                try:
                    w.evaluate_js("window.hadesRefresh && window.hadesRefresh()")
                except Exception:  # window not loaded yet
                    pass

    # windows (the web engine starts on first use, on the main thread)
    def _url(self, page: str) -> str:
        return str(ui_dir() / page)

    def _start_ui(self, want: str) -> bool:
        """Ask the main thread to start the UI; returns False if it was already running."""
        with self._ui_lock:
            if self.webview is not None:
                return False
            if not self._ui_needed.is_set():
                self._want = want
                self._ui_needed.set()
            return True

    def _flyout_pos(self) -> tuple[int, int]:
        scr = self.webview.screens[0]
        return scr.width - FLY_W - 12, scr.height - FLY_H - 56

    def _create_main(self) -> None:
        w, h = window_size(self.webview.screens[0].width, self.webview.screens[0].height)
        self.main = self.webview.create_window("Hades Control", self._url("main.html"), js_api=self.api,
                                               width=w, height=h, min_size=(min(1000, w), min(620, h)), frameless=True,
                                               easy_drag=False, background_color="#0b0b0d")
        fit_size(self.main, w, h)
        self.main.events.closing += self._main_closing
        self.main.events.closed += self._main_closed

    def open_main(self) -> None:
        if self._start_ui("main"):
            return
        self.hide_flyout()
        if self.main is None:
            self._create_main()
        else:
            self.main.show()
            self.main.restore()
            self.refresh_windows()

    def win_minimize(self) -> None:
        if self.main is not None:
            self.main.minimize()

    def win_toggle_maximize(self) -> None:
        if self.main is None:
            return
        if self._maximized:
            self.main.restore()
        else:
            self.main.maximize()
        self._maximized = not self._maximized

    def win_close(self) -> None:
        if self.main is not None:
            self.main.destroy()                          # back to the tray; frees the window's browser memory

    def _main_closing(self):
        return True                                      # let it close; reopening builds a new window (about a second)

    def _main_closed(self):
        self.main, self._maximized = None, False

    def toggle_flyout(self) -> None:
        if self._start_ui("flyout") or self.flyout is None:
            return
        from . import clickaway
        from .clickaway import reopen_blocked
        if self._flyout_shown:
            self.hide_flyout()
            return
        if reopen_blocked(time.monotonic(), self._flyout_hidden_at):
            return                                       # this tray click already closed it
        self.flyout.move(*self._flyout_pos())
        self._flyout_shown_at = time.monotonic()
        self.flyout.show()
        self._flyout_shown = True
        clickaway.wake()
        self.refresh_windows()

    def hide_flyout(self) -> None:
        if self.flyout is not None and self._flyout_shown:
            self.flyout.hide()
            self._flyout_shown = False
            if self.main is not None:
                self.refresh_windows()

    def _click_away(self) -> None:
        self._flyout_hidden_at = time.monotonic()
        self.hide_flyout()

    # tray
    def _menu(self):
        import pystray
        st = self.api._st
        profiles = pystray.Menu(*[pystray.MenuItem(p.name, (lambda pid: lambda: self._tray_select(pid))(p.id),
                                                   checked=(lambda pid: lambda _i: self.api._st.active_id == pid)(p.id),
                                                   radio=True) for p in st.profiles])
        return pystray.Menu(
            pystray.MenuItem("Quick settings", lambda: self.toggle_flyout(), default=True, visible=False),
            pystray.MenuItem("Open Hades Control", lambda: self.open_main()),
            pystray.MenuItem(f"Quick panel ({hotkey_label(self.settings.data['tray_hotkey'])})", lambda: self.toggle_flyout()),
            pystray.MenuItem("Profile", profiles),
            pystray.MenuItem("Pause automatic profiles", lambda: self._toggle_pause(), checked=lambda _i: self.api.paused),
            pystray.Menu.SEPARATOR,
            pystray.MenuItem("Quit", lambda: self.quit()))

    def _update_menu(self) -> None:
        if self.icon is not None:
            self.icon.menu = self._menu()
            self.icon.update_menu()

    def _tray_select(self, pid: str) -> None:
        self.api.select_profile(pid)
        self.refresh_windows()

    def _toggle_pause(self) -> None:
        self.api.pause_autoswitch(not self.api.paused)
        self.refresh_windows()

    def quit(self) -> None:
        self.quitting = True
        self.presence.stop()
        self.watcher.stop()
        if self.icon is not None:
            self.icon.stop()
        for w in (self.main, self.flyout):
            if w is not None:
                w.destroy()
        self._ui_needed.set()                            # wake the main thread if the UI never started

    def run(self) -> None:
        import pystray
        self.icon = pystray.Icon(APP_NAME, tray_image(), "Hades Control", self._menu())
        self.icon.run_detached()
        self.presence.start()
        self.watcher.start()
        from . import hotkey
        self._hotkey = hotkey.start(self.settings.data["tray_hotkey"], self.toggle_flyout, log.warning)
        from . import clickaway
        clickaway.watch(lambda: self._flyout_shown, lambda: self._flyout_shown_at, self._click_away)
        if self.open_at_start:
            self._start_ui("main")
        threading.Thread(target=self._idle_watch, daemon=True, name="hades-ui-idle").start()
        while True:
            self._ui_needed.wait()                       # the tray runs on its own; wait until a window is wanted
            if self.quitting:
                os._exit(0)
            self._run_ui()
            if self.quitting:
                os._exit(0)
            log.info("windows closed; browser engine shut down")

    def _run_ui(self) -> None:
        """Start the browser engine with the tray panel (and the dashboard if wanted); returns when every
        window is gone, so the tray goes back to using almost no memory."""
        lean_browser_env()
        import webview
        from . import clickaway
        with self._ui_lock:
            self.webview = webview
            x, y = self._flyout_pos()
            self.flyout = webview.create_window("Hades Control", self._url("flyout.html"), js_api=self.api,
                                                width=FLY_W, height=FLY_H, x=x, y=y, frameless=True,
                                                hidden=self._want != "flyout", on_top=True, resizable=False,
                                                easy_drag=False, background_color="#0f1012")
            fit_size(self.flyout, FLY_W, FLY_H)
            self._flyout_shown = self._want == "flyout"
            self._flyout_shown_at = time.monotonic()
            if self._flyout_shown:
                clickaway.wake()
            if self._want == "main":
                self._create_main()
        webview.start(gui="edgechromium", private_mode=False, storage_path=str(self.dir / "webview"),
                      http_server=True)          # keeps small UI memory such as recent colours

    def _ui_idle(self) -> bool:
        return self.webview is not None and self.main is None and not self._flyout_shown

    def _idle_watch(self) -> None:
        """Shut the browser engine down once nothing has been on screen for UI_IDLE_S."""
        since = None
        while not self.quitting:
            time.sleep(5)
            if not self._ui_idle():
                since = None
            elif since is None:
                since = time.monotonic()
            elif time.monotonic() - since >= UI_IDLE_S:
                since = None
                self._stop_ui()

    def _stop_ui(self) -> None:
        with self._ui_lock:
            if not self._ui_idle():
                return
            wins = [w for w in (self.flyout, self.main) if w is not None]
            self.webview, self.flyout, self.main, self._flyout_shown = None, None, None, False
            self._ui_needed.clear()                      # the next tray click or shortcut starts it again
        for w in wins:
            try:
                w.destroy()
            except Exception:
                log.exception("closing a window")


def _setup_logging(path: Path) -> None:
    h = logging.handlers.RotatingFileHandler(path, maxBytes=1_000_000, backupCount=1, encoding="utf-8")
    h.setFormatter(logging.Formatter("%(asctime)s %(levelname)s %(message)s"))
    log.addHandler(h)
    log.setLevel(logging.INFO)


_mutex = None


def _single_instance() -> bool:
    global _mutex
    import ctypes
    k32 = ctypes.WinDLL("kernel32", use_last_error=True)
    _mutex = k32.CreateMutexW(None, False, "Local\\HadesControlSingleInstance")
    return ctypes.get_last_error() != 183                     # ERROR_ALREADY_EXISTS


def main(argv: list[str] | None = None) -> None:
    args = parse_args(sys.argv[1:] if argv is None else argv)
    if not _single_instance():
        return
    App(args).run()
