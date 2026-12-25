# USB protocol

How FlayKey Studio talks to the keyboards, worked out by donglover69 from the stock driver software. The tests check every packet the app sends against the tables here.


Sources: the stock `DeviceDriver.exe` and `mui.dll` of both keyboards (the AULA installer is Inno Setup and unpacks with innoextract, nothing has to be installed), analysed with [rea](https://github.com/morluto/rea) + Ghidra 12.1.4 (`re/ghidra/dump.ps1`) and capstone (`re/*.py`). `re/fdiff.py` shows every command function is byte-identical between the two builds, and `re/sigfind.py` finds the key dialog and encoders at shifted addresses with the same values. Addresses below are the AK980 build; `agents.md` maps them to the F108 build.

| Interface | Usage page | Reports | Role |
|---|---|---|---|
| MI_03 | FF13 | 65-byte feature (ID 0 + 64) | commands |
| MI_02 | FF68 | 4097-byte output (ID 0 + 4096), 65-byte input | LCD pages |

Each command is a 64-byte packet sent with `HidD_SetFeature` (report ID 0 prepended), followed by a `HidD_GetFeature` read-back. The reply echoes the packet, and report byte 4 is a status. The stock apps wait 35 ms before each packet.

A transaction looks like this: `04 18` (begin), then `04 OP ARG 00 00 00 00 00 COUNT_LO COUNT_HI`, then COUNT data packets, then `04 02` (commit), and for lighting `04 F0` (apply).

| Op | Data | Meaning | Verified |
|---|---|---|---|
| `F5` | no begin; after the echo, up to 9 × 64 bytes come through successive `HidD_GetFeature` calls (the first read repeats the echo), then `04 02` | read back the per-key table: `[idx R G B]` × 144 with the LEDs' *live* colors | F108 Pro |
| `72` | ARG = slot (stock: selected list item + 1), COUNT = 4 KiB pages, sent on MI_02, one ack per page | LCD upload. The keyboard keeps one animation: every upload replaces it whatever the slot, and switches the screen to it (F108 Pro, verified) | both |
| `28` | COUNT = 1: `00 PAGE 5A YY MM DD hh mm ss 00 DOW … [62]=AA [63]=55` | LCD clock; any clock sync switches the screen to its clock/battery view, whatever the page byte (stock: selected list item + 1; F108 Pro tested with 1, 2, 3) | both |
| `13` | `MODE R G B 0 0 0 0 RAINBOW BRIGHT SPEED DIR 0 0 AA 55` | backlight effect, modes 1–19, 0 = off | both |
| `13` | `80 … [9]=BRIGHT … AA 55` | switch to per-key mode | both |
| `23` | COUNT = 9: 576 bytes of `[idx R G B]` × 144, last two bytes `AA 55` | per-key colors | both |
| `13` | `20..29` | "side light" (hidden in both stock UIs) | sent, no visible effect on either |
| `17` | ARG = 1, COUNT = 1: `00 01 ALTTAB ALTF4 WIN FNSWAP SLEEP 00 RESPONSE … [62]=AA [63]=55` | firmware options | sent with unchanged values |
| `11` / `27` | COUNT = 9: 576 bytes, one 4-byte entry per key index, `AA 55` at 574; then `04 02` and `04 F0`, both acknowledged | key remap, normal layer / Fn layer | both |
| `19`, `15` | `04 19` (no begin), then `04 15 … [8]=PAGES`, 30 ms, PAGES × 64 bytes, 30 ms, `04 02` | macros | both |
| `20` | no begin; `04 20` with [8] = 8, read back (status 01); 8 × 64 bytes without read-back, 2 ms apart (the stock transport gives up after 100 ms, so raise the timer resolution like it does); `04 02`, read back (status FF, still works). Data: up to 128 × `[LED R G B]` (per-key LED indexes), channels × factor / 256, zero-filled | real-time lighting: live colors only, nothing stored. Shown only while frames keep coming (the stock music mode repeats it every 30 ms at most); about a second after the last frame the keyboard returns to its own lighting. A single frame shows nothing visible. The light bar and side lights are not in it: the 24 LED numbers below 128 that no key uses (0, 14–18, 35, 36, 53, 54, 71, 72, 89, 90, 107–111, 114, 124–127) lit white for 15 s showed nothing there (verified) | F108 Pro |

Key entries (stock 0x418030 / 0x4183e0; all zero = firmware default). A layer write replaces the whole layer.

| Entry | Meaning |
|---|---|
| `00 00 00 00` | default |
| `05 03 00 00` | disabled |
| `02 MODS CODE 00` | HID key with modifiers (MODS: 1 Ctrl, 2 Shift, 4 Alt, 8 Win); a bare modifier key is sent as `02 BIT 00` |
| `01 01 BTN 00` / `01 03 DIR 00` | mouse: BTN 1 left, 2 right, 4 middle, 3 double click, 10 button 4, 08 button 5; DIR 01 wheel up, FF wheel down |
| `03 LO HI 00` | consumer usage: CD play/pause, B7 stop, B6/B5 previous/next, E9/EA volume up/down, E2 mute, 0192 calculator, 018A mail, 0183 media player, 0194 My Computer, 0221–022A browser keys |
| `06 SLOT MODE COUNT` | macro: MODE 0 once, 1 COUNT times (1–255), 2 until pressed again, 3 while held, 4 click to play |
| `07 K1 K2 K3` | up to three keys pressed together |

After live frames (`04 20`) the keyboard needs a break before keys or macros are written: up to 4 s after the last frame every command is still acknowledged but the remap isn't used, after 5 s it works (F108 Pro, verified, 3 out of 3; saving twice or reading the colors back first doesn't help).

The stock apps' "open program", "open website" and "send text" functions only work while they run, so they are not offered. Keys that have their own firmware Fn function may ignore a Fn-layer remap (seen with Fn+Home on the AK980).

Macro image (stock 0x42d820): a 100 × 4-byte directory (macro offset LE16 + `00 00`; `FF FF FF FF` for an empty macro), then from offset 400 one record per macro: event count LE16, 6 × `00`, events. Each recorded step becomes two 4-byte events: `00 00 CODE TYPE` (TYPE `B0` key down, `30` key up, `90` mouse down, `10` mouse up; CODE is the HID usage or the mouse button mask) and `MS_LO MS_HI 00 50`, the pause after it (at least 10 ms). PAGES = size / 64 + 1, or + 2 when the size isn't a multiple of 64; the last two bytes are `AA 55`. The stock apps refuse more than 0xA8C bytes of (steps + macros) × 8.

LCD upload blob: `[0]` = frame count, `[1..n]` = per-frame delay in 2 ms units, then from offset 256 the frames as RGB565 little-endian, 240×135, top-down rows. The blob is padded with `FF` to a whole number of 4 KiB pages. Each page takes about 145 ms, because the keyboard acks every flash write.

### 2.4G dongles

MI_03, usage page FF60, 33-byte output reports: report ID 0, the command bytes, and a byte-sum checksum in the last byte. The reply echoes the first three command bytes.

- Battery (verified on both): request `20 01`, reply `20 01 00 LEVEL …` with LEVEL in percent. A keyboard only answers while it is switched to 2.4G mode, and in that mode its USB command interface disappears (the cable only charges).
- AK980 clock: `0C 10 00 00 SLOT 5A …`; LCD data: 28-byte chunks after a `7F 03 00 SLOT COUNT24` header.

Configuration commands (lighting, LCD, options, keys, macros) are only implemented over USB.

## What already existed

No VIA/QMK or upstream OpenRGB support for either keyboard. [hcode10/OpenRGB-With-AulaF108Pro-support](https://github.com/hcode10/OpenRGB-With-AulaF108Pro-support) (from [OpenRGB issue 5253](https://gitlab.com/CalcProgrammer1/OpenRGB/-/issues/5253)) drives the F108 Pro's LEDs through the `04 20` real-time stream only.

