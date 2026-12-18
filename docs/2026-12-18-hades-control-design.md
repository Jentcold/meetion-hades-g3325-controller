# Hades Control: a replacement app for the MeeTion Hades mouse — design

Date: 2026-12-18. Status: **approved by the owner, 2026-12-18.**

## Intent and why
The owner uses a MeeTion Hades gaming mouse (USB 04D9:A09F) on a Windows 11 laptop. The vendor app is slow, built on a 2014 toolkit, and has a confusing ugly blue UI. It hides 4 of the 8 per-DPI-level colours, so the logo shows colours the owner never picked ("random preset"). It has a profile-numbering bug, and its macro editor is hard enough to use that the owner forgot macros exist. The owner wants a fast, good-looking personal replacement: set things up once, switch quickly (including automatically per game), and stop fighting the lighting. It is for this one person and this one mouse.

Success = the owner uses this instead of the vendor app every day: lighting stays as set, profiles switch instantly or automatically when a game starts, and binding a side button to a key or macro is easy enough that they actually use macros.

## Goals
1. **Tray-first.** Starts with Windows as a tray icon only. The main window opens only from the tray, never by itself (like the owner's earbuds tray app).
2. **Tray quick panel.** Clicking the tray icon opens a small dark flyout with: a profile switcher, a DPI slider for the active level, a polling-rate slider, and an "Open Hades Control" button. Right-click gives a plain menu: Open, Pause auto-switching, Quit.
3. **Main window, dark theme**, using the MeeTion logo (taken from the installed vendor app's own logo file, for personal use). None of the vendor's blue. Pages: Profiles, Lighting, DPI & Polling, Buttons, Macros, Settings.
4. **3D mouse.** A real-time 3D model of the owner's Hades, shown at a diagonal side/front angle so every button is visible. Clicking a button on the model selects it for binding. It can be dragged to rotate a little. The model is built in Blender from the owner's photos (top, left, right, front). Until then, a generic stand-in mouse with the same button positions is used, and swapping in the real model changes only the model file.
5. **Profiles** live in the app (the mouse holds one active set). A profile contains lighting, the 8 DPI levels and the number in use, polling rate, 16 button bindings and macro references. Switching applies the whole profile in under a second.
6. **Automatic per-game profiles.** The owner assigns games (picked from running programs or by choosing an .exe) to profiles. When that game's window is in front, its profile is applied. When the owner leaves the game, the **"Normal use"** profile returns. Auto-switching can be paused from the tray.
7. **Lighting.** Effect, speed and brightness, plus **all 8 per-DPI-level colours** visible and editable, and a "same colour on every level" switch (on by default).
8. **DPI as sliders.** One slider per DPI level (up to 8), range 200–10000. Each slider **snaps** to preset values when dragged near them; the snap points are not drawn on the slider. A control sets how many levels are in use (1–8). **Polling rate** is a slider with 4 positions: 125 / 250 / 500 / 1000 Hz.
9. **Buttons.** Select a button on the 3D model, then choose: mouse action (left, right, middle, back, forward), keyboard key (press-to-capture), key combination, media key, DPI up / down / cycle, a macro, or disabled. Left click can't be unbound, and neither can wheel scrolling up/down (a safety rule, so the mouse can't be made unusable). The wheel *click* (middle button) can be rebound like any other button.
10. **Macros** stored on the mouse (12 slots, about 60 key events each). The recorder captures real timing by default, steps are shown as an editable list (key down/up, mouse down/up, wait), and there's a repeat count and run mode (once / loop until any button is pressed / loop while held). Saving uploads the macro to the mouse.
11. **Keeps settings applied.** When the mouse is plugged in, or the PC resumes from sleep, the app re-sends the active profile.
12. **First run** imports the owner's 5 existing profiles from the vendor app's files (read-only) and makes the one they use most often "Normal use".

## Non-goals
- No firmware updating, ever (the vendor's update\ tool reflashes the chip).
- No support for other mice, or the vendor app's "560"-family or 55328-family parts.
- No mouse-movement macros or PC-side macro engine (on-mouse macros only for now).
- No cloud, accounts, telemetry or network access.
- No changing Windows pointer speed, double-click or scroll settings (the vendor app does; this one won't).

## Anti-goals (a failure even if it works)
- The window popping up by itself, or a slow start.
- Anything that could brick the mouse or leave it unusable.
- Silently rewriting or deleting the vendor app's files.
- A UI that looks like the vendor's blue theme.

## Constraints and known facts
- Windows 11 Home; the owner is not technical, so installing should be one .exe.
- The protocol is fully recovered and verified on the wire. See the shared notes file `mouse-04d9-a09f-protocol.md` and the reference code `hades_proto.py` (scramble/descramble, checksum, macro encoder). Summary:
  - commands are 8 bytes `[cmd, p1..p6, ~sum]`, scrambled with key "2AD5BB" + "RoNgtEng", sent as a feature report (ID 0, 8 bytes) to interface MI_02 (usage page FF00);
  - bulk data follows as 32-byte output reports, with a 120–130 ms gap between packets;
  - commands used: 01 polling rate (8/4/2/1 ms), 0B current DPI level, 0D effect, 10 eight-level colours (24 bytes), 0C fixed colour, 11 DPI table (8 bytes), 12 key matrix (64 bytes), 13 macro (slot 1–12, 128 bytes);
  - the INI→wire key-type translation and the DPI encoding are documented in the notes.
- A full profile apply = about 6 commands plus their data, roughly 1.5 s at the vendor's pacing. "Under a second" may need shorter gaps, to be tested carefully; otherwise send only what changed.
- The vendor app should not run at the same time (both would write to the mouse). The new app detects it and offers to close it.
- Known unknown: on the owner's all-green "Standard" profile the logo still changes colour with DPI. That's probably the firmware's own DPI-colour indicator in certain effect modes. A deliberate first test should find which effect values keep one colour.

## Approaches considered (how it's built)
- **A. Python + WebView2 window (chosen).** The UI is HTML/CSS/JS drawn by the Edge WebView2 engine built into Windows 11 (via pywebview), with three.js for the 3D mouse. The mouse backend is Python + ctypes hid.dll (already proven on this device). Tray via pystray or a small Win32 tray. Packaged with PyInstaller as one .exe. Pros: proven backend, a modern look, real 3D, light enough for the tray. Cons: Python start-up time (kept small by starting hidden and loading the UI only on demand).
- B. Electron: the same look, but about 150 MB and slower to start. Rejected: works against "fast".
- C. Native Win32/WinUI controls: fast, but 3D and the custom dark look are much harder. Rejected: can't deliver the look the owner asked for.
- 3D model source: **from the owner's photos, modelled in Blender (chosen)**, with a generic stand-in until then. Rejected: generic-only (doesn't look like their mouse).

## Decided by the owner
Tray-only start; the window opens only from the tray. Tray quick panel with DPI slider, polling slider and profile switching. Dark theme with the MeeTion logo, no blue. A 3D diagonal side/front view with clickable buttons, modelled from their photos. DPI as sliders with invisible snapping; polling as a slider. Per-game automatic profiles plus a "Normal use" profile. Macros on the mouse, with a clearer editor. Approach A.
**Testing on the real mouse during development is allowed, one command at a time, each only after the owner's explicit OK in chat.** The owner reports what the logo or mouse does. This is how the lighting-effect list and the DPI-colour behaviour get mapped. Only whitelisted commands with in-range values may be tested, and after a test session the owner's current profile is re-applied.

## Calls made by Claude (owner can override)
- Name "Hades Control"; settings in `%APPDATA%\HadesControl\` (profiles.json, macros as JSON).
- Snap values default to 200, 400, 800, 1000, 1200, 1600, 2000, 2400, 3200, 3600, 4000, 5000, 6400, 8000, 10000 (snap within about 3% of the range). **The owner asked that these be editable**, like the vendor app's DPI value list: Settings has an editable snap-value list, and each DPI level also takes an exact typed value (valid steps: 100 up to 5000, then 200 up to 10000).
- The tray flyout's DPI slider edits the DPI level currently active on the mouse.
- Game switching follows the foreground window's process, checked about twice a second; leaving the game returns to "Normal use" after 2 s (avoids flicker when alt-tabbing briefly).
- "Same colour on every level" is on by default (it fixes the random-colour complaint).
- Safety layer: only the command bytes listed above can ever be sent; every value is range-checked; the first-ever write asks the owner to confirm; there's a "dry run" developer switch that logs packets instead of sending them.
- Imported vendor profiles are read once, and the vendor files are never written.

- **Macro slots are global.** The mouse's 12 slots are shared by every profile; a profile's bindings point at a slot. Switching profiles never re-uploads macros, which keeps switching fast. Editing a macro uploads it once.
- **Button map.** The vendor config says keyCount=8. Default matrix entries: 0 left (F0), 1 right (F1), 2 middle (F2), 3 back (F4), 4 forward (F3), 5 DPI+ (type 5/1), 6 DPI− (type 5/2), 7 = the eighth button (the owner's third side button); 14/15 = wheel up/down (type 255). Entries 8–13 are unused. The builder confirms each physical button during development by having the owner press it while the app reads normal mouse input (read-only), and matches it against the photos. Left click (0) and the wheel-scroll entries (14/15) are not editable; the wheel click (2) is editable.
- **Key encodings.** All button types listed in goal 9 are in v1. Their wire encodings come from the vendor app's key-assignment code (QML r010/r022 + FUN_00410180, already extracted). Each type not yet seen on the wire gets checked with one short USB capture of the vendor app, which the owner runs as admin, as already done twice. So the plan has a small "protocol confirmation" phase before the Buttons page is finished.
- **Reads are allowed:** 8B GetCurrentDPI and 83 GetKeyboardoption (both used by the vendor app) and the 00 echo check, alongside the write whitelist. When the vendor app is closed, the app also listens passively on the FF01 collection for button-driven changes. If no such reports exist, the tray re-reads the DPI level each time the flyout opens.
- **Manual vs automatic profiles.** A profile picked by hand wins until the foreground program changes to a different mapped game, or back to an unmapped program (which returns "Normal use"). Changes made in the tray (DPI, polling) are saved into the active profile.
- **Photos received** (37, all angles). Visible buttons: left, right, wheel and its click, two buttons behind the wheel (the DPI buttons), and two long buttons on the left side. The 8th button (the owner's "third side button") sits on the left side **below the two long side buttons, slightly toward the front**; the owner confirmed this. The press test confirms which matrix entry it is.
- **3D model** is in scope: Claude builds it in Blender from the owner's 6 photos (top, left, right, front, back, front-left diagonal) and exports glTF. The stand-in model ships first, using the same hotspot names.

## Left to the builder
Code layout, the JS framework (vanilla or a light one), the exact tray library, three.js scene details, the packaging details, test strategy (a unit test of the protocol encoder against the captured packets is expected), and pacing tuning for profile apply.
