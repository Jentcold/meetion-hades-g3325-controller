"""Api: the one object the UI (JavaScript, via pywebview) talks to. Every method returns a JSON-friendly dict."""
from __future__ import annotations

import copy
import json
import os
import threading
from dataclasses import asdict
from pathlib import Path
from typing import Any, Callable

from .bindings import BUTTONS, Binding, editable, matrix_cmds
from .effects import COLOR_SLOTS, DEFAULT_EFFECTS, EffectTable, effect_packet
from .macros import Macro, MacroStore, upload_packets
from .profiles import Lighting, Profile, State, Store, _to_json, new_id, profile_packets
from .protocol import MacroTooLong, colors_cmds, current_dpi_cmd, parse_current_dpi, dpi_byte, dpi_cmds, encode_dpi_table, report_rate_cmd
from . import services

# Asking the mouse which DPI level it is on (read 8B): confirmed on the real mouse 2026-12-18
# (lowest level answers 1, fifth answers 5).
CURRENT_DPI_READ_VERIFIED = True

# Queue keys a full profile upload makes stale.
PARTIAL_KEYS = ("rate", "dpi", "dpi-current", "lighting", "matrix")

# Seconds per colour measured on the real mouse, per effect index at one speed; the owner's
# measurements (light_timing.json) take precedence. Filled in from those measurements.
BUILTIN_TIMING: dict[str, dict] = {}


def _ok(**kw) -> dict:
    return {"ok": True, **kw}


def _err(msg: str) -> dict:
    return {"ok": False, "error": msg}


class Api:
    def __init__(self, store: Store, device, macro_store: MacroStore, effects: EffectTable = DEFAULT_EFFECTS,
                 debounce_s: float = 0.15, on_manual_select: Callable[[str], None] = lambda pid: None,
                 on_pause: Callable[[bool], None] = lambda p: None, on_change: Callable[[], None] = lambda: None,
                 settings: dict | None = None, on_setting: Callable[[str, Any], None] = lambda k, v: None,
                 status: Callable[[], dict] = lambda: {"present": False, "dry_run": False},
                 on_open_main: Callable[[], None] = lambda: None, timing_path=None):
        self._store, self._dev, self._mstore, self._effects = store, device, macro_store, effects
        self._debounce_s = debounce_s
        self._on_manual_select, self._on_pause, self._on_change = on_manual_select, on_pause, on_change
        self._lock = threading.RLock()
        self._st: State = store.load()
        self._timers: dict[str, threading.Timer] = {}
        self.paused = False
        self._settings = settings if settings is not None else {"autostart": False, "dry_run": False}
        self._on_setting, self._status, self._on_open_main = on_setting, status, on_open_main
        # How long the real mouse shows each colour, measured by the owner (effect -> one speed + seconds).
        self._timing_path = Path(timing_path) if timing_path else None
        self._timing: dict[str, dict] = {}
        if self._timing_path:
            try:
                self._timing = json.loads(self._timing_path.read_text(encoding="utf-8"))
            except (OSError, ValueError):
                self._timing = {}

    # -- helpers -----------------------------------------------------------
    def _active(self) -> Profile:
        return self._st.get(self._st.active_id) or self._st.profiles[0]

    def _save(self) -> None:
        self._store.save(self._st)
        self._on_change()

    def _submit(self, key: str, packets) -> None:
        if self._debounce_s <= 0:
            self._dev.submit(key, packets)
            return
        old = self._timers.pop(key, None)
        if old:
            old.cancel()
        t = threading.Timer(self._debounce_s, self._dev.submit, (key, packets))
        t.daemon = True
        self._timers[key] = t
        t.start()

    def apply_active(self) -> None:
        """Send the whole active profile (used on launch, plug-in, resume, profile switch).
        Pending partial changes are dropped first: the full upload replaces them."""
        with self._lock:
            for t in self._timers.values():
                t.cancel()
            self._timers.clear()
            drop = getattr(self._dev, "drop_pending", None)
            if drop:
                drop(PARTIAL_KEYS)
            self._dev.submit("profile", profile_packets(self._active(), self._effects))

    # -- state ---------------------------------------------------------------
    def get_state(self) -> dict:
        with self._lock:
            d = _to_json(self._st)
            d["effects"] = [asdict(e) for e in self._effects]
            d["color_slots"] = list(COLOR_SLOTS)
            timing = {k: {**v, "measured": False} for k, v in BUILTIN_TIMING.items()}
            timing.update({k: {**v, "measured": True} for k, v in self._timing.items()})
            d["light_timing"] = timing
            d["buttons"] = {str(k): v for k, v in BUTTONS.items()}
            d["paused"] = self.paused
            d["settings"] = dict(self._settings)
            return d

    def select_profile(self, pid: str, manual: bool = True) -> dict:
        with self._lock:
            if not self._st.get(pid):
                return _err("unknown profile")
            self._st.active_id = pid
            self._save()
            self.apply_active()
        if manual:
            self._on_manual_select(pid)
        return _ok()

    def save_profile(self, d: dict) -> dict:
        with self._lock:
            p = self._st.get(d.get("id", ""))
            if not p:
                return _err("unknown profile")
            p.name = str(d.get("name", p.name))[:40] or p.name
            self._save()
            return _ok()

    def new_profile(self, name: str) -> dict:
        with self._lock:
            p = copy.deepcopy(self._active())
            p.id, p.name, p.games = new_id(), (name or "New profile")[:40], []
            self._st.profiles.append(p)
            self._save()
            return _ok(id=p.id)

    def delete_profile(self, pid: str) -> dict:
        with self._lock:
            if pid == self._st.normal_id:
                return _err("The Normal use profile can't be deleted")
            p = self._st.get(pid)
            if not p:
                return _err("unknown profile")
            self._st.profiles.remove(p)
            if self._st.active_id == pid:
                self._st.active_id = self._st.normal_id
                self.apply_active()
            self._save()
            return _ok()

    def set_normal(self, pid: str) -> dict:
        with self._lock:
            if not self._st.get(pid):
                return _err("unknown profile")
            self._st.normal_id = pid
            self._save()
            return _ok()

    def set_games(self, pid: str, exes: list[str]) -> dict:
        with self._lock:
            target = self._st.get(pid)
            if not target:
                return _err("unknown profile")
            exes = sorted({e.strip().lower() for e in exes if e.strip()})
            for p in self._st.profiles:
                p.games = [g for g in p.games if g not in exes]
            target.games = exes
            self._save()
            return _ok()

    def game_rules(self) -> tuple[dict[str, str], str]:
        with self._lock:
            return {g: p.id for p in self._st.profiles for g in p.games}, self._st.normal_id

    def running_programs(self) -> dict:
        """Open programs (with a window) for the game picker: games first, then other apps."""
        try:
            progs = [{k: p[k] for k in ("exe", "title", "kind")} for p in services.windowed_programs()]
        except OSError:
            progs = []
        return _ok(programs=progs)

    # -- settings that go to the mouse -----------------------------------------
    def set_dpi(self, levels: list[int], active: int) -> dict:
        with self._lock:
            levels = [int(x) for x in levels]
            try:
                encode_dpi_table(levels, int(active))
            except ValueError as e:
                return _err(str(e))
            p = self._active()
            p.dpi_levels = (levels + p.dpi_levels[len(levels):])[:8]
            p.dpi_active = int(active)
            p.dpi_current = max(1, min(p.dpi_current, p.dpi_active))
            self._save()
            self._submit("dpi", dpi_cmds(p.dpi_levels, p.dpi_active))
            return _ok()

    def set_current_dpi(self, level: int) -> dict:
        """Switch the mouse to one of the profile's DPI levels (the Home slider)."""
        with self._lock:
            p = self._active()
            level = int(level)
            if not 1 <= level <= p.dpi_active:
                return _err(f"this profile has {p.dpi_active} DPI levels")
            p.dpi_current = level
            self._save()
            self._submit("dpi-current", [current_dpi_cmd(level)])
            return _ok()

    def set_light_timing(self, effect: int, speed: int, gaps: list[float]) -> dict:
        """Save the measured time per colour for one effect at one speed (median of the tapped gaps)."""
        try:
            gaps = sorted(g for g in (float(x) for x in gaps) if 0.05 <= g <= 30)
            effect, speed = int(effect), int(speed)
        except (TypeError, ValueError):
            return _err("Bad timing")
        if len(gaps) < 3:
            return _err("Tap at least 4 colour changes")
        seconds = round(gaps[len(gaps) // 2], 3)
        with self._lock:
            self._timing[str(effect)] = {"speed": speed, "seconds": seconds}
            if self._timing_path:
                try:
                    tmp = self._timing_path.with_name(self._timing_path.name + ".tmp")
                    tmp.write_text(json.dumps(self._timing, indent=1), encoding="utf-8")
                    os.replace(tmp, self._timing_path)
                except OSError as e:
                    return _err(f"Couldn't save the timing: {e}")
        return _ok(seconds=seconds)

    def read_current_dpi(self) -> dict:
        """Follow the mouse's own DPI buttons: ask the mouse which level it is on (read only)."""
        if not CURRENT_DPI_READ_VERIFIED or getattr(self._dev, "dry_run", True):
            return _ok(level=None, changed=False)
        try:
            getattr(self._dev, "write_guard", lambda: None)()   # vendor app open / not confirmed yet: stay quiet
        except Exception:
            return _ok(level=None, changed=False)
        with self._lock:
            active = self._active().dpi_active
        try:
            level = parse_current_dpi(self._dev.read(0x8B), active)
        except Exception:
            return _ok(level=None, changed=False)
        if level is None:
            return _ok(level=None, changed=False)
        with self._lock:
            p = self._active()
            changed = p.dpi_current != level
            if changed:
                p.dpi_current = level
                self._save()
        return _ok(level=level, changed=changed)

    def set_polling(self, hz: int) -> dict:
        with self._lock:
            try:
                pkt = report_rate_cmd(int(hz))
            except ValueError as e:
                return _err(str(e))
            self._active().polling_hz = int(hz)
            self._save()
            self._submit("rate", [("feature", pkt)])
            return _ok()

    @staticmethod
    def _lighting_from(d: dict, n_effects: int) -> Lighting:
        lt = Lighting(effect=int(d["effect"]), speed=int(d.get("speed", 2)), brightness=int(d.get("brightness", 4)),
                      colors=[tuple(int(x) for x in c) for c in d["colors"]], same_color=bool(d.get("same_color", True)))
        if not 0 <= lt.effect < n_effects or len(lt.colors) != 8:
            raise ValueError("bad effect or colours")
        return lt

    def _lighting_packets(self, lt: Lighting):
        colors = [lt.colors[0]] * 8 if lt.same_color else lt.colors
        return [effect_packet(self._effects, lt.effect, lt.speed, lt.brightness), *colors_cmds(colors)]

    def set_lighting(self, d: dict) -> dict:
        with self._lock:
            try:
                lt = self._lighting_from(d, len(self._effects))
                packets = self._lighting_packets(lt)
            except (KeyError, ValueError, TypeError) as e:
                return _err(str(e))
            self._active().lighting = lt
            self._save()
            self._submit("lighting", packets)
            return _ok()

    def preview_lighting(self, d: dict) -> dict:
        """Show a lighting on the mouse without saving it (used while measuring an effect's speed)."""
        with self._lock:
            try:
                packets = self._lighting_packets(self._lighting_from(d, len(self._effects)))
            except (KeyError, ValueError, TypeError) as e:
                return _err(str(e))
            self._submit("lighting", packets)
            return _ok()

    def end_preview(self) -> dict:
        """Put the saved lighting back on the mouse."""
        with self._lock:
            self._submit("lighting", self._lighting_packets(self._active().lighting))
            return _ok()

    def set_binding(self, index: int, d: dict) -> dict:
        with self._lock:
            index = int(index)
            if not editable(index):
                return _err("This button can't be changed")
            try:
                b = Binding(str(d["kind"]), int(d.get("value", 0)), int(d.get("mods", 0)), int(d.get("mode", 0)))
                p = self._active()
                buttons = dict(p.buttons)
                buttons[index] = b
                packets = matrix_cmds(buttons)
            except (KeyError, ValueError, TypeError) as e:
                return _err(str(e))
            p.buttons = buttons
            self._save()
            self._submit("matrix", packets)
            return _ok()

    def get_snap_values(self) -> dict:
        return _ok(values=list(self._st.snap_values))

    def set_snap_values(self, values: list[int]) -> dict:
        with self._lock:
            try:
                vals = sorted({int(v) for v in values})
                for v in vals:
                    dpi_byte(v)
            except (ValueError, TypeError) as e:
                return _err(str(e))
            self._st.snap_values = vals
            self._save()
            return _ok()

    # -- macros ----------------------------------------------------------------
    def macros(self) -> dict:
        return _ok(macros=[asdict(m) for m in self._mstore.load()])

    def save_macro(self, d: dict) -> dict:
        with self._lock:
            ms = self._mstore.load()
            slot = d.get("slot")
            existing = next((m for m in ms if m.slot == slot), None) if slot else None
            if not existing:
                slot = MacroStore.free_slot(ms)
                if slot is None:
                    return _err("All 12 macro slots are in use")
            try:
                m = Macro(str(d.get("name", "Macro"))[:40], int(slot), [tuple(int(x) for x in s) for s in d["steps"]],
                          int(d.get("repeat", 1)))
                packets = upload_packets(m)
            except MacroTooLong:
                return _err("This macro is too long for the mouse (about 60 key presses max)")
            except (KeyError, ValueError, TypeError) as e:
                return _err(str(e))
            ms = [x for x in ms if x.slot != m.slot] + [m]
            self._mstore.save(sorted(ms, key=lambda x: x.slot))
            self._dev.submit(f"macro-{m.slot}", packets)
            return _ok(slot=m.slot)

    def upload_all_macros(self) -> None:
        """Send every saved macro again (after the mouse comes back or the MeeTion app closes),
        so a macro saved while writes were blocked still reaches the mouse."""
        with self._lock:
            for m in self._mstore.load():
                try:
                    self._dev.submit(f"macro-{m.slot}", upload_packets(m))
                except Exception:
                    pass

    def delete_macro(self, slot: int) -> dict:
        """Delete a macro; any button (in any profile) that played it is switched off."""
        with self._lock:
            slot = int(slot)
            ms = [m for m in self._mstore.load() if m.slot != slot]
            self._mstore.save(ms)
            cleared, active_changed = 0, False
            for p in self._st.profiles:
                for i, b in list(p.buttons.items()):
                    if b.kind == "macro" and b.value == slot:
                        p.buttons = {**p.buttons, i: Binding("disabled")}
                        cleared += 1
                        active_changed |= p is self._active()
            if cleared:
                self._save()
            if active_changed:
                self._submit("matrix", matrix_cmds(self._active().buttons))
            return _ok(buttons_cleared=cleared)

    # -- misc ------------------------------------------------------------------
    def pause_autoswitch(self, paused: bool) -> dict:
        self.paused = bool(paused)
        self._on_pause(self.paused)
        return _ok()

    def vendor_status(self) -> dict:
        return _ok(running=services.vendor_running())

    def close_vendor(self) -> dict:
        return _ok(closed=services.close_vendor())

    SETTING_KEYS = ("autostart", "dry_run", "first_write_ok", "animate_bg")

    def set_hotkey(self, combo: str) -> dict:
        """Change the shortcut that opens the tray panel."""
        from .hotkey import parse
        combo = "+".join(p.strip().lower() for p in str(combo).split("+") if p.strip())
        try:
            parse(combo)
        except ValueError as e:
            return _err(str(e))
        if self._on_setting("tray_hotkey", combo) is False:
            return _err("Another program already uses that shortcut. Try a different one.")
        self._settings["tray_hotkey"] = combo
        return _ok(hotkey=combo)

    def set_setting(self, key: str, value: Any) -> dict:
        if key not in self.SETTING_KEYS:
            return _err(f"unknown setting {key!r}")
        self._settings[key] = bool(value)
        self._on_setting(key, bool(value))
        return _ok()

    def device_status(self) -> dict:
        return _ok(**self._status())

    def open_main(self) -> dict:
        self._on_open_main()
        return _ok()
