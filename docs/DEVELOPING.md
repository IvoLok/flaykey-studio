# Developing

## Repo layout

- `src/Sonix.Keyboard`: HID transport (P/Invoke, no dependencies), the keyboard models, protocol, key remap and macro encoders, the key layouts (`Layout/*-layout.json`, generated from the stock XML by `re/layout2json.py`), LCD rendering and encoding
- `src/KeyboardStudio`: WPF app
- `src/kbstudio`: CLI
- `re/`: reverse-engineering helpers (rea wrapper, Ghidra dump script, capstone scripts, layout converter). `re/bin` and `re/out` are git-ignored because they hold vendor binaries, installers and decompiler output.
- `scripts/`: dev helpers that screenshot the running app (`shot.ps1`), switch pages or keyboards (`nav.ps1`) and press buttons or keys on the key picture (`invoke.ps1 key-115`) through UI Automation

This repo started as AK980 Studio; its history is kept.

## Where things are

- Live lighting (`src/KeyboardStudio/Services/Live`): `LiveSettings.cs` (every option), `LiveEngine.cs` (start, stop, public calls), `LiveEngine.Loop.cs` (the frame loop: effect, then flares on top), `LiveEngine.Base.cs` (the keyboard's own colors under flares, bars and meters), `LiveEngine.Effects.cs` (the effects), `LiveEngine.Interactive.cs` (typing effects), `FlareToggles.cs` (flares a layer key can turn on and off), `Spectrum.cs` (music analysis), `Rgb.cs`.
- Software layers (`src/KeyboardStudio/Services/Layers`): `LayerCore.cs` decides what each key press does (no Windows calls, fully tested), `SoftLayers.cs` hooks the keyboard, `KeyOutput.cs` sends the result.
- Layers page (`src/KeyboardStudio/Pages`): `LayersPage.xaml.cs` (tabs and options), `LayersPage.Steps.cs` (how to reach a layer, what keys do), `LayersPage.KeyEditor.cs` (the per-key editor), `LayersPage.Fn.cs` (Fn + 1–5 on the keyboard).
