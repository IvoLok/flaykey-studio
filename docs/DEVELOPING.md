# Developing

## Repo layout

- `src/Sonix.Keyboard`: HID transport (P/Invoke, no dependencies), the keyboard models, protocol, key remap and macro encoders, the key layouts (`Layout/*-layout.json`, generated from the stock XML by `re/layout2json.py`), LCD rendering and encoding
- `src/KeyboardStudio`: WPF app
- `src/kbstudio`: CLI
- `re/`: reverse-engineering helpers (rea wrapper, Ghidra dump script, capstone scripts, layout converter). `re/bin` and `re/out` are git-ignored because they hold vendor binaries, installers and decompiler output.
- `scripts/`: dev helpers that screenshot the running app (`shot.ps1`), switch pages or keyboards (`nav.ps1`) and press buttons or keys on the key picture (`invoke.ps1 key-115`) through UI Automation

This repo started as AK980 Studio; its history is kept.
