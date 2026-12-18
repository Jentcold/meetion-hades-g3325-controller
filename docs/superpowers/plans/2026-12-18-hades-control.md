# Hades Control Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A tray-first Windows app that replaces the MeeTion Hades vendor software: profiles (manual and per-game), lighting with all 8 DPI colours, DPI and polling sliders, button bindings on a clickable 3D model, and on-mouse macros.

**Architecture:** A Python package (`hades`) holds a pure protocol layer (encoding verified against captured packets), a ctypes HID transport behind a safety gate, a profile store, and the background services (game watcher, hot-plug re-apply). The UI is HTML/CSS/JS in pywebview (Edge WebView2), with three.js for the 3D mouse, and talks to Python through one bridge class. pystray provides the tray, and PyInstaller packages a single .exe.

**Tech Stack:** Python 3.13, ctypes (hid.dll, setupapi, user32, kernel32, psapi), pywebview 5 (EdgeChromium), pystray + Pillow, three.js (vendored, no CDN), pytest, PyInstaller. Blender (via MCP) for the model.

**Spec:** `docs/2026-12-18-hades-control-design.md`. Protocol reference: shared notes `mouse-04d9-a09f-protocol.md` and `hades_proto.py` (scratchpad `…\335602845850\scratchpad\`). Captures for test vectors: `mouse_capture.pcap`, `macro_capture.pcap` in the same scratchpad.

## Global Constraints
- Device: USB VID 0x04D9, PID 0xA09F, interface MI_02 (usage page 0xFF00). Commands = feature report ID 0, 8 bytes; data = output report ID 0, 32 bytes.
- Scramble key: bytes 1..6 = ASCII "2AD5BB"; constant "RoNgtEng". Checksum = `~sum(bytes[0..6]) & 0xFF`.
- Write whitelist (command byte): 0x01, 0x0B, 0x0C, 0x0D, 0x10, 0x11, 0x12, 0x13. Read whitelist: 0x00 (echo), 0x83, 0x8B. Anything else raises. Never touch the vendor `update\` folder or ISP DLLs.
- Packet gap default 130 ms (configurable, never below 40 ms).
- Polling slider: 125/250/500/1000 Hz → wire 8/4/2/1 ms.
- DPI: 200–10000; valid steps 100 up to 5000, 200 above 5000. Wire byte: `dpi/100-1` if ≤5000, else `(dpi//200)|0x40`; unused levels 0x80. Up to 8 levels, 1–8 active.
- Default snap values: 200, 400, 800, 1000, 1200, 1600, 2000, 2400, 3200, 3600, 4000, 5000, 6400, 8000, 10000. The snap window is 3% of the range. The list is user-editable.
- Left click (matrix 0) and wheel scroll (matrix 14/15) are never rebindable; wheel click (matrix 2) is.
- Macros: 12 global slots (wire slot 1–12), 128-byte payload, about 60 events. Recording timing is on by default.
- Settings in `%APPDATA%\HadesControl\` (`profiles.json`, `macros.json`, `settings.json`). Vendor files are read-only.
- Never change Windows pointer, double-click or scroll settings. No network access.
- The window never opens by itself: startup = tray only. Autostart via HKCU Run with `--tray`.
- Dark theme, no blue accents; MeeTion logo from the vendor `modules\img\logo.ico` (copied at build time, not committed).
- Every real-device test command during development needs the owner's OK in chat, one command at a time; re-apply the owner's profile afterwards.

## Review Focus
1. **Mouse unplugged, or asleep, during an apply:** no crash or hang; the apply is abandoned and redone automatically on reconnect (test in Task 4 and Task 8).
2. **Vendor app running at the same time:** detect `MeeTion Hades Gaming Mouse.exe`, warn in tray and UI, and don't write until the owner chooses (test in Task 8).
3. **Slider dragged fast or auto-switch firing mid-apply:** applies are serialized on one worker, the latest request wins, intermediate ones are dropped (test in Task 4).
4. **`profiles.json` missing, corrupt or from an older version:** fall back to imported or default profiles, keep a `.bak`, never crash (test in Task 5).
5. **Foreground process that can't be queried (elevated or anti-cheat games) or a quick alt-tab:** treated as "unknown", no switch; the 2 s leave delay prevents flicker (test in Task 7).

---

## File Structure
```
pyproject.toml                 deps + pytest config
src/hades/protocol.py          scramble, checksum, command + payload encoders (pure)
src/hades/bindings.py          Binding model <-> 4-byte wire entry, editability rules (pure)
src/hades/transport.py         ctypes HID: find path, feature/output I/O (Windows only)
src/hades/device.py            MouseDevice: whitelist gate, pacing, dry-run, apply worker
src/hades/profiles.py          Profile/Lighting/DpiSet dataclasses, JSON store, vendor import
src/hades/macros.py            Macro model, recorder timing, store, slot upload
src/hades/autoswitch.py        pure decision engine + foreground-process poller
src/hades/services.py          hot-plug/resume re-apply, vendor-app detection
src/hades/bridge.py            Api class exposed to JS
src/hades/app.py               entry point: tray, flyout, lazy main window, autostart
ui/main.html, ui/flyout.html, ui/css/theme.css, ui/js/{app,pages,sliders,mouse3d}.js
ui/vendor/three.module.js, ui/vendor/GLTFLoader.js, ui/models/hades.glb
tools/probe.py                 one-command confirmed sender for lighting discovery
tests/…                        one test file per module
packaging/hades.spec           PyInstaller
```

---

### Task 1: Project setup + protocol core

**Files:** Create `pyproject.toml`, `src/hades/__init__.py`, `src/hades/protocol.py`, `tests/test_protocol.py`, `.gitignore`. Run `git init` in the project root first.

**Interfaces — Produces:**
- `checksum(b7: bytes) -> int`
- `build(cmd: int, *params: int) -> bytes` (8 bytes, params padded to 6, checksum last)
- `scramble(b8: bytes) -> bytes`, `descramble(b8: bytes) -> bytes`
- `report_rate_cmd(hz: int) -> bytes` (scrambled 8 bytes; hz ∈ {125, 250, 500, 1000}, else `ValueError`)

- [ ] **Step 1: Failing tests** (vectors from `mouse_capture.pcap`):
```python
def test_scramble_rate_1ms(): assert scramble(build(0x01,1)).hex(' ') == '26 8b c6 97 e9 6e f6 76'
def test_scramble_rate_8ms(): assert scramble(build(0x01,8)).hex(' ') == '26 8b 9e 97 31 6e f6 76'
def test_descramble_idle(): assert descramble(bytes.fromhex('2688ee97f166f676')) == bytes(8)
def test_roundtrip(): assert all(descramble(scramble(build(c,1,2,3))) == build(c,1,2,3) for c in range(256))
def test_rate_hz(): assert report_rate_cmd(1000) == scramble(build(0x01,1)); pytest.raises(ValueError, report_rate_cmd, 300)
def test_more_vectors():
    for plain, wire in [('0d0300070000','268b2e97f9ce0e76'), ('11070800','268ad697d9eef6b6'),
                        ('10001800','268a9697f1e6f636'), ('12014008','268d0e97e9d63876'), ('13088000','26870e9731defa76')]:
        assert scramble(build(*bytes.fromhex(plain))).hex() == wire
```
- [ ] **Step 2:** `pytest tests/test_protocol.py -v` → FAIL (module missing).
- [ ] **Step 3:** Implement, porting `encrypt`/`decrypt` from `hades_proto.py` verbatim in behaviour.
- [ ] **Step 4:** `pytest tests/test_protocol.py -v` → PASS.
- [ ] **Step 5:** Commit "protocol core with captured test vectors".

### Task 2: Payload encoders (DPI, colours, effect, macro)

**Files:** Modify `src/hades/protocol.py`; Test `tests/test_payloads.py`.

**Interfaces — Produces:**
- `dpi_byte(dpi: int) -> int`; `encode_dpi_table(levels: list[int], active: int) -> bytes` (8 bytes; `ValueError` for an invalid dpi or for active ∉ 1..8 or > len(levels))
- `dpi_cmds(levels, active) -> list[Packet]`, where `Packet = tuple[Literal['feature','output'], bytes]` (feature = 8 scrambled bytes; output = 32 bytes, zero-padded)
- `colors_cmds(colors: list[tuple[int,int,int]]) -> list[Packet]` (exactly 8 colours → `10 00 18` + one 32-byte output)
- `effect_cmd(effect: int, opt1: int, opt2: int) -> Packet`
- `encode_macro(steps: list[tuple[int,int]], repeat: int) -> bytes` (128); `macro_cmds(slot: int, payload: bytes) -> list[Packet]` (`13 slot 80` + 4 outputs; slot 1..12)
- `MacroTooLong(Exception)` raised when the encoding exceeds 126 bytes

- [ ] **Step 1: Failing tests:**
```python
def test_dpi_table(): assert encode_dpi_table([600,1200,1600,2400,3600,5000,10000,2000],7).hex(' ') == '05 0b 0f 17 23 31 72 80'
def test_dpi_invalid(): pytest.raises(ValueError, dpi_byte, 5100); pytest.raises(ValueError, dpi_byte, 150)
def test_colors(): p = colors_cmds([(0,255,85)]*8); assert p[0] == ('feature', bytes.fromhex('268a9697f1e6f636')); assert p[1][1][:24] == bytes([0,255,85]*8) and len(p[1][1]) == 32
def test_macro_capture(): assert encode_macro([(1,4),(2,4),(1,5),(2,5)],2)[:12].hex(' ') == '00 02 01 04 81 04 01 05 81 05 00 00'
def test_macro_delay(): assert encode_macro([(1,4),(2,4),(0,1000),(1,5),(2,5)],2)[4] == 0xe4
def test_macro_long_delay(): assert encode_macro([(1,4),(2,4),(0,5000),(1,5),(2,5)],1)[:16].hex(' ') == '00 01 01 04 80 04 00 01 00 fa 01 05 81 05 00 00'
def test_macro_cmds_len(): assert [k for k,_ in macro_cmds(8, bytes(128))] == ['feature'] + ['output']*4
def test_macro_too_long(): pytest.raises(MacroTooLong, encode_macro, [(1,4),(2,4)]*40, 1)
```
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implement. `encode_macro` ports `hades_proto.encode_macro`.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit.

### Task 3: Bindings model

**Files:** Create `src/hades/bindings.py`; Test `tests/test_bindings.py`.

**Interfaces — Produces:**
- `@dataclass Binding(kind: str, value: int = 0, mods: int = 0, mode: int = 0)`, kind ∈ {'mouse','key','combo','media','dpi','macro','disabled','scroll','fire'}
- `MOUSE = {'left':0xF0,'right':0xF1,'middle':0xF2,'back':0xF4,'forward':0xF3}`; `DPI = {'up':1,'down':2,'cycle':3}`
- `to_wire(b: Binding) -> bytes` (4 bytes); `from_wire(b4: bytes) -> Binding`
- `BUTTONS: dict[int, str]` = {0:'left',1:'right',2:'wheel_click',3:'side_back',4:'side_forward',5:'dpi_up',6:'dpi_down',7:'side_third'} (positions confirmed in Task 10)
- `editable(index: int) -> bool` (False for 0, 14, 15)
- `encode_matrix(bindings: dict[int, Binding]) -> bytes` (64; unspecified indices = `01 00 00 00`; 14/15 forced to `04 00 01 00` / `04 00 02 00`); `matrix_cmds(bindings) -> list[Packet]` (`12 01 40 08` + 2 outputs)

- [ ] **Step 1: Failing tests** (the owner's real matrix from the capture, frames 16715/16717):
```python
CAPTURED = bytes.fromhex('0100f0000100f1000100f2000100f4000100f3000a060a010700010007000200'
                         '0100000001000000010000000100000001000000010000000400010004000200')
def test_roundtrip_captured(): assert encode_matrix({i: from_wire(CAPTURED[4*i:4*i+4]) for i in range(16)}) == CAPTURED
def test_macro_binding(): assert to_wire(Binding('macro', value=8, mode=0)) == bytes([9,0,8,0])
def test_dpi_binding(): assert to_wire(Binding('dpi', DPI['up'])) == bytes([7,0,1,0])
def test_locked(): assert not editable(0) and not editable(14) and not editable(15) and editable(2)
def test_scroll_forced(): m = encode_matrix({14: Binding('disabled')}); assert m[56:60] == bytes([4,0,1,0])
```
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. 'key', 'combo' and 'media' use the provisional encodings key = `00 mods usage 00`, media = `03 00 usage 00`; mark them `PROVISIONAL` in a constant until Task 10 confirms them. 'fire' round-trips `0a a b c` unchanged. **Step 4:** PASS. **Step 5:** Commit.

### Task 4: Transport + MouseDevice (safety gate, worker)

**Files:** Create `src/hades/transport.py`, `src/hades/device.py`; Test `tests/test_device.py` (fake transport only).

**Interfaces — Consumes:** Packet lists from Tasks 1–3. **Produces:**
- `class Transport(Protocol)`: `send_feature(b8: bytes) -> None`, `write_output(b32: bytes) -> None`, `get_feature() -> bytes`, `close() -> None`
- `HidTransport.open() -> HidTransport` (finds `vid_04d9&pid_a09f&mi_02` through setupapi, opens with `CreateFileW` read and write and shared access; `DeviceGone` if missing); sends with `HidD_SetFeature`, `WriteFile` and `HidD_GetFeature` (9-byte buffers with report ID 0)
- `class DeviceGone(Exception)`, `class NotAllowed(Exception)`
- `MouseDevice(transport_factory: Callable[[], Transport], gap_s: float = 0.13, dry_run: bool = False, log: Callable[[str], None] = print)`
  - `send(packets: list[Packet]) -> None` checks every feature packet's descrambled cmd against the whitelists (`NotAllowed`), sleeps `gap_s` between packets, and in dry-run logs the hex instead of sending.
  - `read(cmd: int) -> bytes` (descrambled reply, read whitelist)
  - `submit(key: str, packets: list[Packet]) -> None` queues onto a single worker thread; a newer submit with the same key replaces a pending one (latest wins).
  - `on_gone: Callable[[], None]` callback fired when the transport raises `DeviceGone` / `OSError`.
- [ ] **Step 1: Failing tests:** `test_rejects_unknown_cmd` (`build(0x04,…)` → NotAllowed, nothing sent); `test_dry_run_sends_nothing`; `test_gap_respected` (fake clock); `test_latest_wins` (submit 'dpi' ×5 quickly while the worker is blocked → only the first and the last run); `test_gone_midway` (fake raises on 2nd packet → remaining packets dropped, `on_gone` called once, no exception escapes the worker).
- [ ] **Step 2:** FAIL. **Step 3:** Implement; transport via ctypes (pattern proven in the earlier `hidmap.py`). **Step 4:** PASS.
- [ ] **Step 5: Read-only hardware smoke** (no OK needed: read only): `python -m hades.device --probe-read` opens the device and calls `read(0x8B)`; expect a valid checksum and print the DPI level. **Step 6:** Commit.

### Task 5: Profiles, store, vendor import

**Files:** Create `src/hades/profiles.py`, `src/hades/effects.py` (the `EffectTable`/`Effect` types and `DEFAULT_EFFECTS` seed defined in Task 9's Interfaces; Task 9 replaces the seed values with observed ones); Test `tests/test_profiles.py` + fixture `tests/fixtures/vendor/` (copies of `p1.bin`–`p5.bin`, `name.bin`, `apConfig.bin` from the earlier read-only copy).

**Interfaces — Produces:**
- `@dataclass Lighting(effect: int, speed: int, brightness: int, colors: list[tuple[int,int,int]], same_color: bool = True)`
- `@dataclass Profile(id: str, name: str, polling_hz: int, dpi_levels: list[int], dpi_active: int, lighting: Lighting, buttons: dict[int, Binding], games: list[str])` (games = lower-case exe names)
- `profile_packets(p: Profile, effects: EffectTable) -> list[Packet]` (order: rate, matrix, dpi, effect, colours; when `same_color` is on, all 8 colours = colours[0])
- `class Store(path: Path)`: `load() -> State`, `save(state)` (atomic write via temp + replace; keeps `profiles.json.bak`); `State(profiles: list[Profile], normal_id: str, active_id: str, snap_values: list[int], version: int = 1)`
- `import_vendor(setting_dir: Path) -> list[Profile]` (parses INI names, the name.bin slot digits, lightValue and colorValue; mouseKeyMatrix entries are converted via the translation in the protocol notes)
- [ ] **Step 1: Failing tests:** `test_import_five` (5 profiles named Standard, normal, Rainbow, MMO, MGRR, in slot order; Standard dpi = `[600,1200,1600,2400,3600,5000,10000,2000]`, active 7, polling 1000); `test_packets_order`; `test_same_color_fills_8`; `test_corrupt_json` (garbage file → load returns defaults/imported state, original moved to `.corrupt`); `test_atomic_save`.
- [ ] **Step 2–4:** FAIL → implement → PASS. **Step 5:** Commit.

### Task 6: Macros model and recorder

**Files:** Create `src/hades/macros.py`; Test `tests/test_macros.py`.

**Interfaces — Produces:** `@dataclass Macro(name: str, slot: int, steps: list[tuple[int,int]], repeat: int = 1)`; `MacroStore(path)` with `load/save`, `free_slot() -> int | None`; `Recorder(clock)` with `key(down: bool, usage: int)`, `mouse(down: bool, code: int)`, `stop() -> list[tuple[int,int]]` (inserts real delays in ms, rounded to 10 ms, `record_timing=True` by default); `upload_packets(m: Macro) -> list[Packet]` (via `macro_cmds`).
- [ ] **Step 1: Failing tests:** `test_recorder_timing` (fake clock: A down at 0, up at 50, B down at 1050 → steps `[(1,4),(0,50),(2,4),(0,1000),(1,5),…]`); `test_slots_global` (12 max; the 13th → None); `test_upload_matches_capture` (Macro 'x', slot 8, `[(1,4),(2,4),(1,5),(2,5)]`, repeat 2 → the first output equals the captured EP4 frame 7983).
- [ ] **Step 2–4.** **Step 5:** Commit.

### Task 7: Auto-switch engine + foreground poller

**Files:** Create `src/hades/autoswitch.py`; Test `tests/test_autoswitch.py`.

**Interfaces — Produces:**
- `decide(state: SwitchState, fg_exe: str | None, now: float, rules: dict[str, str], normal_id: str) -> tuple[SwitchState, str | None]` (pure; returns the profile id to apply or None). Rules: a mapped game in front → its profile (immediately). Leaving to an unmapped program or `None` → normal after 2.0 s continuously away. A manual pick sets `manual_id`, which holds until fg changes to a *different mapped game* or the leave timer fires. `paused=True` → never switches.
- `foreground_exe() -> str | None` (`GetForegroundWindow` → `GetWindowThreadProcessId` → `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)` → `QueryFullProcessImageNameW`; any failure → None)
- `Watcher(interval=0.5, on_switch: Callable[[str], None])` thread
- [ ] **Step 1: Failing tests:** `test_enter_game`, `test_alt_tab_under_2s_no_switch`, `test_leave_after_2s_normal`, `test_unqueryable_is_unknown` (None from the start → no switch to normal while already in normal; None while in a game → the timer starts), `test_manual_holds`, `test_paused`.
- [ ] **Step 2–4.** **Step 5:** Commit.

### Task 8: Services — re-apply and vendor-app guard

**Files:** Create `src/hades/services.py`; Test `tests/test_services.py`.

**Interfaces — Produces:** `PresenceMonitor(is_present: Callable[[], bool], on_arrive: Callable[[], None], interval=2.0, clock)`: fires `on_arrive` on an absent→present edge, and also when the wall-clock jumps more than 30 s between ticks (resume from sleep). `vendor_running() -> bool` (process `MeeTion Hades Gaming Mouse.exe`); `close_vendor() -> bool` (`taskkill /IM`, only when the user clicks).
- [ ] **Step 1: Failing tests:** `test_arrive_edge`, `test_resume_jump`, `test_no_repeat_while_present`, `test_vendor_blocks_writes` (with `vendor_running` faked True, the device gate refuses `send` and raises `VendorRunning` until cleared).
- [ ] **Step 2–4.** Add the `VendorRunning` check to `MouseDevice.send` (Task 4 file). **Step 5:** Commit.

### Task 9: Lighting discovery with the owner (live, one OK per command)

**Files:** Create `tools/probe.py`; Modify `src/hades/effects.py` (created in Task 5); Test `tests/test_effects.py`.

**Interfaces — Produces:** `EffectTable` = list of `Effect(name: str, effect: int, uses_speed: bool, uses_brightness: bool, speed_values: list[int], brightness_values: list[int], dpi_color_override: bool)`; `DEFAULT_EFFECTS` seeded from the FUN_0040c760 "colourful" table (effect ids 1..10; brightness 0x40/0x80/0xC0/0xFF; speed tables from the notes).
- [ ] **Step 1:** `tools/probe.py --effect E O1 O2` prints the plain and scrambled packet and sends **only** after typing `yes`. It always ends by re-applying the active profile.
- [ ] **Step 2 (owner in loop):** for each effect id 0..10, ask the owner in chat for OK, send it, and record the name and look they report, plus whether the logo colour changes when they press DPI. Then test `colors_cmds` with 8 distinct colours to see whether per-level colours show.
- [ ] **Step 3:** Write the observed table into `effects.py`, and set `dpi_color_override` for the effects where the logo follows the DPI level regardless. Test: `test_table_shape` (names unique, ids within 0..10, value lists non-empty).
- [ ] **Step 4:** Re-apply the owner's profile; commit.

### Task 10: Button map + key encodings confirmation (owner in loop)

**Files:** Modify `src/hades/bindings.py`; create `tools/buttontest.py`; Test `tests/test_bindings.py`.
- [ ] **Step 1:** `tools/buttontest.py` (read-only Raw Input + HID input on the mouse and keyboard collections) asks the owner to press each physical button and prints what arrives. With the current binding set known, this confirms indices 3/4/7 (third side button: left side, below the two long ones, slightly forward) and the DPI buttons.
- [ ] **Step 2:** One admin USB capture (owner runs the existing `usbcapture_macro.ps1` pattern) while the vendor app binds: a keyboard key, a Ctrl+key combo, a media key (Volume+) and DPI cycle. Decode with `hades_proto`.
- [ ] **Step 3:** Replace the `PROVISIONAL` encodings with the captured ones; add one test per captured entry (`assert to_wire(...) == bytes.fromhex(<captured>)`). Commit.

### Task 11: Bridge API

**Files:** Create `src/hades/bridge.py`; Test `tests/test_bridge.py` (fake device and store).

**Interfaces — Produces:** `class Api` (methods JSON-friendly, all return dicts):
`get_state()`, `select_profile(id)`, `save_profile(dict)`, `new_profile(name)`, `delete_profile(id)` (refuses the normal profile), `set_normal(id)`, `set_games(id, exes)`, `running_programs()`, `set_dpi(levels, active)`, `set_polling(hz)`, `set_lighting(dict)`, `set_binding(index, dict)` (refuses non-editable), `get_snap_values()`, `set_snap_values(list)` (validated by `dpi_byte`), `macros()`, `save_macro(dict)`, `start_record()`, `stop_record()`, `pause_autoswitch(bool)`, `vendor_status()`, `close_vendor()`. Slider calls are debounced 150 ms and submit with key = setting name.
- [ ] **Step 1: Failing tests:** `test_set_dpi_submits_latest`, `test_binding_locked_refused`, `test_delete_normal_refused`, `test_snap_values_validated`, `test_select_profile_applies_and_persists`.
- [ ] **Step 2–4.** **Step 5:** Commit.

### Task 12: UI — dark shell, pages, sliders, flyout

**Files:** Create `ui/main.html`, `ui/flyout.html`, `ui/css/theme.css`, `ui/js/app.js`, `ui/js/pages.js`, `ui/js/sliders.js`; Test `tests/ui/sliders.test.mjs` (`node --test`).

**Interfaces — Consumes:** the `Api` via `window.pywebview.api`. **Produces:** `snap(value, snaps, min=200, max=10000) -> number` (within 3% of the range → nearest snap; else round to a valid step), `pollingFromPos(pos) -> 125|250|500|1000`.
- Theme: background `#0f1012`, panels `#17191c`, text `#e6e6e6`, accent `#e8462c` (MeeTion orange-red, no blue), logo top-left.
- Pages: Profiles (list, Normal badge, games picker from `running_programs` or a file chooser), Lighting (effect picker from `EffectTable`, speed and brightness sliders, 8 colour swatches + "same colour on every level"), DPI & Polling (8 sliders with typed inputs, active-level count 1–8, polling 4-stop slider), Buttons (3D view + binding panel), Macros (list, record, step editor, repeat, mode), Settings (autostart toggle, snap list editor, pause auto-switch, dry-run hidden toggle).
- Flyout (320×420, frameless, bottom-right above the tray): profile chips, a DPI slider for the active level, the polling slider, an "Open Hades Control" button.
- [ ] **Step 1:** Failing `node --test` tests for `snap` (`snap(1590,[1600])==1600`, `snap(1450,[1600])==1500`, `snap(5300,[])==5400`) and `pollingFromPos`. **Step 2–4.** **Step 5:** Manual check with the dry-run device: every control logs the expected packet hex. Commit.

### Task 13: 3D mouse (stand-in, then real model)

**Files:** Create `ui/js/mouse3d.js`, `ui/models/hades.glb`; Blender source `assets/hades.blend` (not shipped).
**Interfaces — Produces:** `initMouse3D(canvas, onPick: (buttonName) => void)`; mesh names must equal the `BUTTONS` values (`left, right, wheel_click, side_back, side_forward, dpi_up, dpi_down, side_third`) plus `body` and `logo`. Hover highlights in accent; the selected button glows. The default camera is diagonal front-left (matches photo 1 / 29); drag rotates ±35°.
- [ ] **Step 1:** Stand-in glb: Blender (MCP) primitives with the correct named meshes; load it, check picking manually (each click logs the name).
- [ ] **Step 2:** Real model from the owner's 37 photos (`photos\` in the scratchpad): top 32–37, left 20–31, bottom 2–6, back 7–8. Proportions from the top view. Separate meshes for every button (third side button below the two long side buttons, slightly forward); emissive `logo` mesh coloured by the active profile's colour. Export glTF binary under 3 MB.
- [ ] **Step 3:** Show the owner a screenshot; adjust on feedback. Commit.

### Task 14: App shell — tray, lazy window, autostart, packaging

**Files:** Create `src/hades/app.py`, `packaging/hades.spec`; Test `tests/test_app.py` (autostart registry path builder + CLI flags only).
**Interfaces — Produces:** `main(argv)`: starts services, tray icon (logo); left-click → flyout; right-click menu Open / Pause auto-switching / Quit. The main `webview` window is created on first Open and hidden (not destroyed) on close. `set_autostart(enabled: bool)` writes or removes `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\HadesControl = "<exe>" --tray` (only from the Settings toggle, with the owner's click). On first run: import vendor profiles (Task 5) and ask for the first-write confirmation before any send.
- [ ] **Step 1:** Failing tests for `autostart_command(exe)` and `parse_args(['--tray'])`. **Step 2–4.** 
- [ ] **Step 5:** `pyinstaller packaging/hades.spec` → `dist/HadesControl.exe`; launch with `--tray`; verify no window appears and the tray icon is present; open, close, reopen the window; RAM in the tray under 80 MB.
- [ ] **Step 6:** Commit.

### Task 15: End-to-end acceptance on the real mouse (owner in loop)
- [ ] Close the vendor app. With the owner's OK: apply each imported profile and confirm the lighting stays (5 min watch), DPI levels and polling (browser test ≈1000 Hz), macro on the third side button, auto-switch with a game exe, unplug/replug re-apply, and sleep/resume re-apply.
- [ ] Record the results in the design doc's appendix; fix whatever fails in its owning task; final commit and tag `v1.0`.
