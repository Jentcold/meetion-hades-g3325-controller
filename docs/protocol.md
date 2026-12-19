# MeeTion Hades G3325: USB configuration protocol

Recovered for interoperability from the original Windows app and USB captures of it, then confirmed on a
real mouse. USB ID `04D9:A09F` (Holtek), configuration on interface 2 (usage page `FF00`).

Marks: **[V]** confirmed on the wire or on the mouse, **[D]** read from the original app, not yet seen on the wire.

## Transport [V]

- **Commands** are 8-byte HID *feature* reports, report ID 0 (`SET_REPORT`, wValue `0x0300`, wIndex 2,
  wLength 8). Reads are a feature write followed by a feature read of 8 bytes.
- **Bulk data** (colours, DPI table, key matrix, macros) follows as 32-byte *output* reports on EP `0x04`.
- The original app waits about 130 ms between reports; this app does the same.
- The mouse stores **one** active configuration. Switching profiles means uploading everything again.

## Command frame [V]

Plain: `[cmd, p1, p2, p3, p4, p5, p6, cs]` with `cs = ~(cmd + p1 + … + p6) & 0xFF`.

It is scrambled before sending (key `"2AD5BB"`, constant `"RoNgtEng"`):

1. swap bytes 0↔5, 1↔4, 2↔7, 3↔6;
2. XOR bytes 1..6 with the key;
3. rotate all 8 bytes left by 3 bits as one 64-bit big-endian number;
4. add the nibble-swapped constant byte by byte.

Example: polling rate 1000 Hz = plain `01 01 00 00 00 00 00 fd` → sent `26 8b c6 97 e9 6e f6 76`.
`src/hades/protocol.py` has `scramble` / `descramble`.

## Commands

| cmd | name | parameters | data |
|---|---|---|---|
| `01` | Polling rate [V] | p1 = interval in ms: 8 / 4 / 2 / 1 | – |
| `0B` | Current DPI level [V] | p1 = level, 1-based | – |
| `8B` | Read current DPI level [V] | – | reply `8b LL 00 00 00 00 00 00` (not scrambled, no checksum), LL 1-based |
| `0D` | Lighting effect [V] | p1 = effect, p2 = brightness, p3 = speed | – |
| `10` | Effect colours [V] | p1 = 0, p2 = 24 | 8 × RGB; the effect cycles through all 8 |
| `11` | DPI table [V] | p1 = number of levels, p2 = 8 | 8 bytes, one per level, unused = `80` |
| `12` | Key matrix [V] | p1 = 1, p2 = `40`, p3 = 8 | 16 buttons × 4 bytes |
| `13` | Macro [V] | p1 = slot 1..12, p2 = `80` | 128 bytes |
| `00`, `83` | handshake / options [D] | | |

**DPI byte:** `dpi/100 − 1` up to 5000, else `(dpi/200) | 0x40` (e.g. 10000 → `72`).

**Effects** (p1): 0 Off, 1 Static, 2 Twinkling, 3 Breath, 4 Neon, 5 Wave, 6 Gliding, 7 Finger moving,
8 Vertical flipping, 9 Yo-yo, 10 Spotlight. Brightness `40 80 c0 ff`. Speed is a per-effect step value;
a bigger value is slower (see `src/hades/effects.py`).

## Key matrix entries (4 bytes per button)

Button order: 0 left, 1 right, 2 wheel click, 3 back side, 4 forward side, 5 third side, 6 DPI+, 7 DPI−,
14/15 wheel up/down (left click and the wheel are always sent unchanged).

| bytes | meaning |
|---|---|
| `01 00 BB 00` | mouse button: `f0` left, `f1` right, `f2` middle, `f3` forward, `f4` back [V]; `01 00 00 00` = off |
| `00 MM KK 00` | keyboard key, HID usage KK [V]; MM = modifiers (1 Ctrl, 2 Shift, 4 Alt, 8 Win) [D] |
| `03 00 lo hi` | media key, consumer usage [D] |
| `07 00 NN 00` | DPI: 1 up, 2 down, 3 loop [V] |
| `09 MM SS 00` | macro slot SS, MM: 0 once, 1 while held, 2 until any button [V] |
| `0a KK RR NN` | burst fire: key/button KK, RR ms between shots, NN shots (0 = nonstop) [V] |
| `04 00 0D 00` | wheel scroll, D = 1 up / 2 down [V] |

## Macro payload (128 bytes) [V]

`[repeat hi, repeat lo]`, then one `(timing, key)` pair per press or release. Timing bit 7 = release;
bits 0–6 = delay *after* the event in 10 ms units (1..126). Longer delays: timing byte 0 (or `80`), then
`00 u` (u: 1 = ×20 ms, 2 = ×50 ms, 3 = ×100 ms) and `hi lo` = count. The last event has timing 1 (or
`81`), then `00 00`. About 60 events fit.

Mouse buttons in macros use `f0`–`f4`; keys use HID usages.

## Don't

The original app's `update` folder is a Holtek ISP firmware flasher. This project never touches it.
