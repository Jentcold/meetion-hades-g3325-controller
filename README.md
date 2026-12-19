# MeeTion G3325 Hades Control Software

An unofficial, open-source replacement for the **MeeTion Hades G3325** gaming mouse software on Windows.
It does everything the original app does (DPI, polling rate, lighting, button mapping, macros, profiles),
lives quietly in the tray, and switches profiles by itself when a game is in front.

> Not affiliated with or endorsed by MeeTion. Use at your own risk. The original app does not need to be
> uninstalled, but close it before using this one: both talk to the mouse.

## Features

- **DPI**: one slider that steps through your DPI levels (levels editable, up to 8). It follows the
  mouse's own DPI buttons.
- **Polling rate**: 125 / 250 / 500 / 1000 Hz.
- **Lighting**: all 11 effects (Static, Breath, Neon, Off, Twinkling, Wave, Gliding, Finger moving,
  Vertical flipping, Yo-yo, Spotlight), speed, brightness and 8 effect colours, with a colour picker that
  remembers recent colours. Changes are a draft until you press Save.
- **Buttons**: click a button on the mouse picture to set it to a mouse button, burst fire, a keyboard key
  or shortcut, a media key, a Windows action, DPI up/down/loop, a macro, or off. Left click and the
  wheel stay fixed so the mouse always works.
- **Macros**: record keys and clicks with timing; up to 12, stored on the mouse.
- **Profiles**: imported from the original app on first run. Link a profile to a game, or to a single
  browser tab or web app by its window title, and it switches on while that window is in front.
- **Tray panel**: DPI, polling rate and profile in a small panel. Open it from the tray icon or with a
  shortcut (Ctrl+Alt+H by default, changeable in Settings).
- **Background** glow and embers follow your saved lighting colours.

## Download

Get `HadesControl.exe` from [Releases](../../releases). It is a single file; run it and it appears in the
tray. Settings are kept in `%APPDATA%\HadesControl`. "Start with Windows" is in Settings.

The first time, the app shows a banner and changes nothing on the mouse until you click
**Start using Hades Control**.

## Build from source

Requires Windows 10/11 and Python 3.13.

```powershell
python -m pip install -e ".[dev]"
python -m pytest
node --test tests/ui/sliders.test.mjs tests/ui/glow.test.mjs tests/ui/colorpick.test.mjs
python -m hades --open --dry-run     # run without touching the mouse (commands go to the log)
pyinstaller packaging/hades.spec     # builds dist/HadesControl.exe
```

## How it works

The mouse (USB `04D9:A09F`, a Holtek controller) takes 8-byte commands as HID feature reports on
interface 2, scrambled with a fixed key, and bulk data (colours, DPI table, key matrix, macros) as
32-byte output reports. `src/hades/protocol.py` builds them; `src/hades/device.py` only lets through a
fixed list of known commands and spaces them ~130 ms apart. [`docs/protocol.md`](docs/protocol.md)
describes the format.

| Folder | What's in it |
|---|---|
| `src/hades/` | protocol, HID transport, device worker, profiles, macros, auto-switching, tray app |
| `ui/` | the window and tray panel (HTML/CSS/JS shown with pywebview) |
| `tests/` | Python and JS tests; `fixtures/vendor` holds sample profile files from the original app |
| `tools/` | `probe.py` sends one command for testing; image helpers |
| `packaging/` | PyInstaller spec |

## Status

Tested on one G3325. Confirmed on the real mouse: polling rate, DPI level switching and reading, plain
keyboard keys on buttons, profiles, lighting effects and colours. Not yet confirmed: shortcuts with
modifier keys and media keys on buttons. Issues and pull requests welcome.

## License

MIT
