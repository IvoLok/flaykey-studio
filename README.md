# KeyGlow Studio

KeyGlow Studio by IvoLok, based on Sonix Keyboard Studio by donglover69 (MIT).

One open replacement app for the stock driver software of SONiX-based AJAZZ and AULA keyboards, built from their reverse-engineered USB protocol. Dark mode by default, nothing is sent to a keyboard when the app starts unless you turn that on, and each keyboard keeps its own settings.

## Supported keyboards

| Keyboard | USB (wired) | 2.4G dongle | Screen | Keys | Status |
|---|---|---|---|---|---|
| AJAZZ AK980 V2 | `0C45:8009` | `0C45:FEFE` | 240×135, 140 frames | 97 | everything below verified on the keyboard |
| AULA F108 Pro | `0C45:800A` | `05AC:024F` | 240×135, 141 frames | 104 | everything below verified on the keyboard |

Both stock apps are builds of the same SONiX `DeviceDriver.exe`. Their command code is byte-identical, so one protocol implementation and one app serve both; the differences are data (IDs, key layout, LCD frame limit, a few names), kept in `src/Sonix.Keyboard/KeyboardModel.cs`. Adding another keyboard from the same driver family is mostly a new entry there plus its layout.

The stock apps re-send the LCD clock **and a screen page number** every time they start (and at every boot with autostart), so the screen jumps to another page on every launch. KeyGlow Studio only does that when you ask.

## Run it

- Install: double-click `scripts\install.cmd` (needs the .NET 8 SDK; no admin rights). It runs the tests, builds, and installs to `%LOCALAPPDATA%\Programs\KeyboardStudio` with a Start menu shortcut; if "start with Windows" is on, that now starts the installed copy. Run it again after pulling changes to update, or press **Settings → Updates → Install update** in the app (it closes itself, runs install.cmd in a console window and starts again; the old copy restarts if the tests or build fail); `scripts\uninstall.cmd` removes it and keeps your settings.
- Setup file: `scripts\make-setup.cmd` makes `publish\KeyboardStudio-Setup.exe`, one file (about 1 MB) that installs the same way on any PC with the .NET 8 Desktop Runtime, adds KeyGlow Studio to Settings > Apps, and uninstalls from there (your settings are kept).
- App: `publish\KeyboardStudio\KeyboardStudio.exe` (needs the .NET 8 Desktop Runtime)
- CLI: `publish\cli\kbstudio.exe` (`models`, `list`, `read`, `lcd`, `preview`, `time`, `light`, `custom`, `options`, `side`, `battery`, `keys`, `remap`, `macros`, `raw`; `--model ak980|f108pro` when both keyboards are plugged in; `remap` and `macros` take `--dry` to print the bytes without sending)
- Build: `dotnet build`, then
  - `dotnet publish src/KeyboardStudio -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish/KeyboardStudio`
  - `dotnet publish src/kbstudio -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish/cli`
- Tests: `dotnet run --project tests/KeyboardStudio.Tests` checks every packet against the protocol tables below (through a fake keyboard, nothing is sent) plus the app's own logic

Don't run a stock app afterwards: it will reset the screen again.

Coming from AK980 Studio or F108 Studio: the first start takes over their settings, remaps, macros and animation library, and if you had "start with Windows" on, it replaces their autostart entry.

## Features

Pick the keyboard in the sidebar (both can be plugged in at once); every page works on that keyboard.

| Page | What it does |
|---|---|
| Screen | Library of animations, shared by all keyboards (first run imports the stock apps' saved ones, with their timings). Make text banners (scrolling or still, in your colors) and slideshows (pictures one after another, up to about 70 s) with a live preview; both become normal library entries. Fit/Fill/Stretch, zoom + pan, mirror/flip, brightness/contrast/saturation, speed, fixed delay, trim, frame step, text overlay, dithering. The preview shows the exact 16-bit colors the panel will display. Clock sync is opt-in. |
| Effects | All 19 effects plus off, with the keyboard's own effect names. Each effect only shows the controls it supports (brightness, speed, direction, color, rainbow). Live apply, presets, optional re-apply on connect. Lists the keyboard's firmware-only light combos. |
| Per-key colors | Paint the real key layout, save named layouts and switch between them with one click, eyedropper, rainbow/gradient fills, WASD preset. Labels shrink to fit narrow keys. |
| Live lighting | F108 Pro, USB: effects the app draws while it runs (also from the tray), nothing stored on the keyboard. Music visualizer (bars, pulse, color by loudness, or bars + color; from what the PC plays via WASAPI loopback at the Windows volume; nothing recorded; optionally only while sound plays), rainbow wave, breathing, starlight, ripples, CPU load as a meter filling the keyboard from the left, screen glow (the main screen shrunk to 48×14 with GDI HALFTONE about 20 times a second, made more vivid, nothing saved; exclusive-fullscreen games come out black), typing effects (glow, ripples, color splash, typing speed with a words-per-minute bar on F1–F12, typing heat as a cooling heatmap; a low-level keyboard hook installed only while one plays, which passes every key on and reports only which key went down), Windows accent color (read from HKCU\Software\Microsoft\Windows\DWM every 2 s); live preview; optional start with the app; optional Ctrl+Alt+→ / ← to switch between chosen effects and off (RegisterHotKey; Fn combos can't be used, the keyboard never reports Fn). Alerts on top: microphone muted (F1–F12 pulse red), volume level on 1–0 when it changes (flashing white at 100%), Caps Lock (letters amber), remapped keys (cyan), an app asking for attention (taskbar button blinking: a pulse in that app's color, set per app), Discord messages in games (Discord stops blinking its taskbar button while you play, so its message sound is detected instead: short bursts on the level meter of Discord's audio-service process only, where voice chat never plays; levels only, nothing recorded), shortcut helper (hold Ctrl, Win or Alt: its shortcuts light up on a dimmed keyboard; choose the shortcuts, colors and dimming), not on the main input language (the language-switch keys light up in that language's color), copy (C flashes), Num Lock off (number pad lights up), CPU temperature and voltage from HWiNFO64's shared memory (no driver of our own; "Set up HWiNFO" runs KeyGlow once as administrator to back up HWiNFO64.INI and set SensorsSM=1 and SensorsOnly=1, then starts HWiNFO): the keyboard pulses red when either stays at its limit for two readings, default 1.50 V and 95 °C, logged to live-lighting.log, PC stats on the number pad while Scroll Lock is on (with HWiNFO also CPU temperature on - + Enter; columns 1 4 7 Num, 2 5 8 / and 3 6 9 * fill with CPU, GPU and RAM use, from the low to the high color; GPU like Task Manager from the "GPU Engine" counters: per engine the processes add up, the busiest engine counts), when you're away (Windows locked, the screen off from GUID_CONSOLE_DISPLAY_STATE, or no input for a chosen time from GetLastInputInfo: the keyboard dims, or goes dark at 0%; any input brings it back), dim at night (chosen hours, everything dimmed), someone talking in Discord voice chat (the number pad as a scrolling level meter: each column fills from the bottom, the right one with the voice now and each one to its left about 120 ms older; in Discord's app color, one color, or two colors from bottom to top; from the level meter of Discord's other audio streams), World of Warcraft keybinds while the game is in front (read from WTF\Account\...\bindings-cache.wtf, which stores only changes from the defaults, so the main bar's 1–= come first; each action bar in its own color, other keys dimmed; holding Shift, Ctrl or Alt shows those binds instead of the Windows shortcuts; the game itself is never touched), each with its own color or level, a timer that counts down on F1–F12 and flashes the keyboard when the time is up, Steam downloads as a bar filling F1–F12 that flashes when the download is done (Steam writes its appmanifest files only when an update starts and ends, so the progress is the disk space its files in steamapps\downloading really use, from the sparse files Steam preallocates and the numbers in its content_log.txt; the bar and flash colors are yours to pick). "Save this look as my key colors" stores a still frame as per-key colors (backed up). |
| Remap keys | Find a key by name or by what it does; copy remaps between the normal and Fn layers. Remap any key, on its own or while Fn is held: another key or shortcut (with Ctrl/Shift/Alt/Win), a mouse button or wheel, a media or launcher key, a macro (once, N times, toggle, while held, click), up to three keys at once, or nothing. Capture a key by pressing it, Windows-shortcut presets, a list of everything remapped. First run imports the stock app's remaps. |
| Macros | Export and import macro libraries (.kbmacros; imports are added after your macros so remaps keep their slots). Up to 100 macros in the keyboard's macro memory, with a live usage meter. Record by typing (with or without your timing), type text, add keys and mouse clicks, edit each pause, reorder; keys follow their macro when the list changes. |
| Key tester | Press every key on a picture of the real layout: each turns green with its press count, held keys light up, and chatter (a second press within a set time of the release, 30 ms by default, a sign of a worn switch) turns the key red and is listed with its timing. Keys not tested yet are listed; the knob and media keys show too. While the page is in front, keys (Win, Alt+Tab, Alt+F4 too) only count there, optional. Fn can't be tested: the keyboard never reports it. Nothing is sent to the keyboard. |
| Typing stats | Off until turned on: counts presses per key per day (only counts, never the order of keys, so nothing typed can be read back) in typing-stats.json in the data folder. Today, 7 days, 30 days or all time as a heatmap on the keyboard picture, the top 10 keys and presses per day. Clear deletes the file. |
| Keyboard options | Win / Alt+Tab / Alt+F4 locks, Fn swap, sleep timer, debounce level (with the stock latency figures). |
| Profiles & backup | Shows which parts (lighting, key remaps, macros, keyboard options) are on the keyboard and which were changed but not sent; the sidebar shows the count too. Every write that changes something keeps a backup of what was there before (last 50), with undo and restore. Named profiles (switch on the page or from the tray; only the parts that differ are written), optionally picked by the app in the foreground (pick it from your installed Steam, Epic, GOG, Xbox, Battle.net, Rockstar and other games, from the apps open now, or browse for the program). Export and import a setup as a `.kbsetup` file; imported files are checked so they can only hold values the app itself sends. |
| Battery | Sidebar charge level and tray tooltip per keyboard, read through its 2.4G dongle every 15 s (configurable), low-battery notifications. Click the battery box for a 7-day history graph and a time-left estimate from the drain since the last charge (kept for 30 days in `devices\<id>-battery.csv`). The keyboards only report their charge in 2.4G mode; in wired mode the last reading and its age are shown. |
| Settings | Dark/light theme, accent color, UI size, start with Windows (hidden), close to tray, battery alerts, command gap. |

The app was called Keyboard Studio before; its program (`KeyboardStudio.exe`), data folder, autostart and uninstall entries keep that name, so updating keeps everything. Data lives in `%LOCALAPPDATA%\KeyboardStudio`: `settings.json` (app), `devices\<model>.json` (per keyboard, including its profiles), `devices\<model>-backups\` (automatic backups), `library\`.

### Firmware-only controls

- AK980 V2: `Fn+Z` logo light, `Fn+Del` screen on/off, `Fn+X` all lights, `Fn`+knob press toggles the knob between volume and screen menu. The red Fn key while charging and the Num Lock highlight are drawn by the firmware.
- F108 Pro (manual): backlight `Fn+Tab` colors, `Fn+\` effects, `Fn+↑/↓` brightness, `Fn+←/→` speed; light bar `Fn+Left Shift/Ctrl/Alt/Z`; side light `Fn+Right Shift/Ctrl/Alt/?`; `Fn+knob` toggles the knob between screen menu and volume; `Fn+Esc` held 3 s resets to factory settings. The connection mode is picked in the screen menu with the knob.

## Protocol (wired)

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

## Repo layout

- `src/Sonix.Keyboard`: HID transport (P/Invoke, no dependencies), the keyboard models, protocol, key remap and macro encoders, the key layouts (`Layout/*-layout.json`, generated from the stock XML by `re/layout2json.py`), LCD rendering and encoding
- `src/KeyboardStudio`: WPF app
- `src/kbstudio`: CLI
- `re/`: reverse-engineering helpers (rea wrapper, Ghidra dump script, capstone scripts, layout converter). `re/bin` and `re/out` are git-ignored because they hold vendor binaries, installers and decompiler output.
- `scripts/`: dev helpers that screenshot the running app (`shot.ps1`), switch pages or keyboards (`nav.ps1`) and press buttons or keys on the key picture (`invoke.ps1 key-115`) through UI Automation

This repo started as AK980 Studio; its history is kept.
