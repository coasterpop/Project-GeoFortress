# Project Geo-Fortress Launcher

Windows WPF desktop launcher (`GeoFortress.exe`) and disc installer for Project Geo-Fortress.

## Using your game disc

You need your own legally obtained copy of Shining Force EXA:
- USA / NTSC-U (`SLUS-21567`, including Undub)
- Japan / NTSC-J (`SLPM-66646`)

Supply a local backup file or extracted folder from your own disc, where permitted by applicable law and your licence. The installer reads your source read-only and never modifies it.

Run `GeoFortress.exe`, then click Play or open Data & Saves > Install Image / Install Folder:
- Standard `.iso`, raw `.bin`/`.cue`/`.img` (2048, 2336, 2352, or 2448-byte sectors), `.chd` (via bundled `GeoChdTool.exe` / libchdr), and extracted folders are supported.
- Both NTSC-U and NTSC-J can be installed side by side (`data/game` and `data/game_jp` / `data/game_us`) and switched without affecting saves.
- Existing installations prompt before replacing; failed installations clean up only their temporary staging folder.

No original disc files or personal saves are included.

## Features

- Dual Light (default) / Dark / Auto themes and embedded OFL fonts (Cinzel, Plus Jakarta Sans, JetBrains Mono) synchronized with the in-game `F1` menu and overlays.
- 7-language localization (Auto, English, Chinese, French, Japanese, Portuguese, Russian, Spanish).
- Quick quality presets (PS2 Authentic, HD Classic, Handheld, Geo RT) synchronized with `ps2EntryRunner.settings.ini`.
- Full Display (including Sharp / Smooth / Lanczos AR / FSR 1.0 EASU output filters and Hybrid RCAS sharpening), Graphics, RT & Upscaling (including Normal / High RT quality and one-click downloaders for official AMD FidelityFX FSR and NVIDIA Streamline/DLSS libraries), Audio & QoL, and Data & Saves controls.
- One-time v0.9.0 settings and shader cache migration from v0.8.x (automatically backs up previous configs to `.v08.bak` while preserving language, saves, save states, and upscalers).
- Built-in PS2 / PCSX2 save importer (`.ps2`, `.mcd`, `.psu`, or folder memory cards) with automatic backup.
- Pre-launch System Compatibility Check (`--check-gpu`) and RecompLauncher CLI integration (`--prepare`, `--play`).

## Building & Packaging

- Rebuild the launcher binary: `launcher/build.ps1` (compiles `Launcher.cs`, `LauncherI18n.cs`, `DiscInstaller.cs`, `Ps2SaveImporter.cs`, and `MainWindow.xaml` into `launcher/GeoFortress.exe`).
- Rebuild the CHD/ISO helper: `launcher/chd/build.ps1` (builds `launcher/tools/GeoChdTool.exe` offline from `third_party/libchdr`).
- Package a portable Windows release: `tools/windows/package-release.ps1` (writes into `releases/`, generating `release.json`, `recomplauncher.json`, `SHA256SUMS.txt`, and third-party license notices).

## Portable Layout

- Installed disc files: `data/game/` (and `data/game_jp/` or `data/game_us/`)
- Memory cards: `saves/mc0` and `saves/mc1`
- Save states & thumbnails: `states/slot1.state` .. `slot9.state` (+ `slotN.png`)
- Screenshots: `screenshots/`
- Settings: `runtime/ps2EntryRunner.settings.ini` (and `ps2EntryRunner_jp.settings.ini`), `generated/launcher/settings.json`
- Logs: `generated/launcher/`

## Attribution

Project Geo-Fortress is a non-commercial fan project. The original game Shining Force EXA (© 2007 SEGA) was developed by Neverland Co., Ltd. and published by SEGA. Shining Force, all related characters, logos, and original assets are trademarks or registered trademarks of SEGA Corporation. This project is not affiliated with, endorsed, sponsored, or approved by SEGA.
