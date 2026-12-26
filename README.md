# FlayKey Studio

An open replacement for the stock driver app of the **AULA F108 Pro** keyboard: lighting, live effects, key remaps, macros, software layers and the little screen, in one Windows app.

FlayKey Studio (formerly KeyGlow Studio) is by IvoLok, built on [Sonix Keyboard Studio](https://github.com/donglover69/sonix-keyboard-studio) by donglover69, who reverse-engineered the keyboards' USB protocol. MIT licensed.

## Supported keyboards

| Keyboard | Wired | 2.4G dongle | Live lighting |
|---|---|---|---|
| AULA F108 Pro | ✔ | battery and layers | ✔ (on the cable) |
| AJAZZ AK980 V2 | untested | battery only | – |

FlayKey Studio is built and tested on the AULA F108 Pro only. The AJAZZ AK980 V2 is still in the code from the original app, but none of the new features were tried on it: for the AK980 V2, [Sonix Keyboard Studio](https://github.com/donglover69/sonix-keyboard-studio) by donglover69 is the tested, lighter choice.

## Install

- **Setup file:** download the setup file from [the latest release](https://github.com/IvoLok/flaykey-studio/releases/latest) and run it (Windows may warn about an unknown publisher because it isn't code-signed: More info → Run anyway). It installs for your user only (no admin rights) and uninstalls from Settings → Apps; your settings are kept.
- **From source:** double-click `scripts\install.cmd` (needs the .NET 8 SDK). It runs the tests, builds and installs; run it again, or press Settings → Updates → Install update in the app, to update.

The app asks GitHub once a day whether a newer version is out and shows a Download button if so. Nothing installs by itself, and Settings → Updates turns it off.

Nothing is stored on a keyboard when the app starts unless you turn that on. Coming from the stock app or AK980/F108 Studio, the first start imports your remaps, macros and animations.

## Features

- **Effects:** all 19 built-in effects with their own controls, presets and lighting profiles.
- **Per-key colors:** paint the real layout live, saved layouts, color palettes with gradients, zones (your own zone shapes too), rows and scatter.
- **Live lighting** (F108 Pro): music visualizer, animations, screen glow, typing effects, CPU load. It picks up where you left off when the app starts.
- **Flares:** the keyboard reacts to what's going on: notifications, mic mute, volume, Caps Lock, colors for each software layer while it is on, Discord voice and pings, World of Warcraft keybinds, Steam downloads, PC stats, CPU temperature/voltage warnings (via HWiNFO), dimming when you're away or at night.
- **Remap keys and macros:** on the normal and Fn layers, stored on the keyboard, with a profile picker on both pages to switch sets.
- **Software layers:** five extra layers you reach by holding a key (double tap it to stay on the layer), tap/hold keys, macros, and keys that turn flares on and off. They work on the cable and in 2.4G, and nothing is written to the keyboard.
- **The volume knob:** a job of its own on every layer: one app's volume, the app in front, previous / next track, rewind / fast-forward, a timer, zoom, scroll, undo, brightness, effects or lighting profiles.
- **Key actions:** any layer key can mute the mic, push-to-talk, switch the sound output, change an app's volume, switch lighting profiles or effects, dim the lights, start a timer, open a program, or lock, sleep, restart or shut down the PC.
- **Profiles:** lighting and keys & macros profiles, switched by hand, from the tray or by the app in front; backups and undo for every write.
- **Screen:** animations, text banners and slideshows for the little LCD.
- **Also:** key tester with chatter detection, optional typing stats, battery history for 2.4G.


## Firmware-only controls

- AK980 V2: `Fn+Z` logo light, `Fn+Del` screen on/off, `Fn+X` all lights, `Fn`+knob press switches the knob between volume and the screen menu.
- F108 Pro: `` Fn+` `` 2.4G, `Fn+1/2/3` Bluetooth, `Fn+4` cable; `Fn+Tab` colors, `Fn+\` effects, `Fn+↑/↓` brightness, `Fn+←/→` speed; light bar `Fn+Left Shift/Ctrl/Alt/Z`; side light `Fn+Right Shift/Ctrl/Alt/?`; `Fn+knob` switches the knob; `Fn+Esc` held 3 s resets to factory settings.
