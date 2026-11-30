<div align="center">

# Project Geo-Fortress

<img src="docs/shining-force-exa-banner.png" alt="Project Geo-Fortress — Shining Force EXA Recompiled" width="100%" />

Static recompilation and native PC port of _Shining Force EXA_ (PS2, Neverland / SEGA, 2007)

[![Version](https://img.shields.io/badge/Version-0.7.8%20Beta-C87A19?style=flat-square)](CHANGELOG.md)
[![Platform](https://img.shields.io/badge/Platform-Windows%20%26%20Linux%20x64-0078D6?style=flat-square)](https://github.com/coasterpop/Project-GeoFortress)
[![Renderer](https://img.shields.io/badge/Renderer-Vulkan%201.2%2B-AC162C?style=flat-square&logo=vulkan)](https://github.com/coasterpop/Project-GeoFortress)
[![Target](https://img.shields.io/badge/Disc-USA%20%26%20Japan-2E7D32?style=flat-square)](https://github.com/coasterpop/Project-GeoFortress)
[![License](https://img.shields.io/badge/License-GPL--3.0-blue?style=flat-square)](https://www.gnu.org/licenses/gpl-3.0)

<p>
<a href="https://recomplauncher.com/game/project-geofortress"><picture><source media="(prefers-color-scheme: dark)" srcset="https://recomplauncher.com/assets/press/launcher/badge-light.svg"><img alt="Get it on RecompLauncher" src="https://recomplauncher.com/assets/press/launcher/badge-dark.svg" height="44"></picture></a>
</p>

</div>

---

**Project Geo-Fortress** rebuilds _Shining Force EXA_ into a native x64 executable for Windows and Linux / Steam Deck on top of [PS2Recomp](https://github.com/ran-j/PS2Recomp). The game's Emotion Engine code and IOP sound drivers are statically recompiled to C++ and paired with a custom Vulkan 1.2+ Geo renderer that draws directly from engine-level geometry, textures, and UI.

> [!NOTE]
> **Status** — `0.7.8 Beta`, playable at native 60 FPS on Windows x64 (plus an experimental Linux x64 / Steam Deck build) for both USA (`SLUS-21567`) and Japan (`SLPM-66646`) releases. See [CHANGELOG.md](CHANGELOG.md) for recent changes. A full start-to-finish playthrough has not been verified yet.
>
> **Bring your own disc** — This repository and its releases contain no copyrighted game assets. You must supply your own USA (`SLUS-21567`) or Japan (`SLPM-66646`) copy of _Shining Force EXA_.

---

## Screenshots

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/screenshots/fortress-16x9.jpg" alt="Geo-Fortress exterior in 16:9" width="100%" /><br />
      <sub><b>Geo-Fortress</b> — Native 16:9 widescreen</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/screenshots/combat-volcano-16x9.jpg" alt="Volcanic dungeon combat in 16:9" width="100%" /><br />
      <sub><b>Dungeon Combat</b> — 60 FPS with world-space gauges</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <img src="docs/screenshots/combat-field-16x9.jpg" alt="Overworld combat effects in 16:9" width="100%" /><br />
      <sub><b>Field Combat</b> — High-resolution scaling &amp; crisp HUD</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/screenshots/dialogue-jp-16x9.jpg" alt="Japanese version SLPM-66646 dialogue scene" width="100%" /><br />
      <sub><b>Japan Release (<code>SLPM-66646</code>)</b> — Full dual-region parity</sub>
    </td>
  </tr>
</table>

<p align="center">
  <img src="docs/screenshots/fortress-hall-32x9.jpg" alt="Geo-Fortress main hall in 32:9 super-ultrawide" width="100%" /><br />
  <sub><b>32:9 Super-Ultrawide</b> — Expanded 3D viewport with unstretched HUD</sub>
</p>

<details>
<summary>More 32:9 screenshots</summary>
<br />
<p align="center">
  <img src="docs/screenshots/fortress-exterior-32x9.jpg" alt="Geo-Fortress exterior in 32:9 super-ultrawide" width="100%" /><br />
  <sub><b>Geo-Fortress Exterior</b> — 32:9</sub>
</p>
<p align="center">
  <img src="docs/screenshots/meadow-32x9.jpg" alt="Overworld meadow in 32:9 super-ultrawide" width="100%" /><br />
  <sub><b>Overworld Field</b> — 32:9</sub>
</p>
</details>

---

## Features

- **Dual-region support** — Full parity for USA (`SLUS-21567`) and Japan (`SLPM-66646`) releases, with automatic region detection and save import (`BASLUS-21567` and `BISLPM-66646`).
- **Vulkan Geo renderer** — Draws directly from game meshes, skinning, textures, and 2D screen producers. Supports live `1×–10×` (`~480p–~8K`) scaling, MSAA (`2×/4×/8×`), anisotropic filtering (`4×/8×/16×`), FXAA/SMAA, anti-blur, model outlines (`Original`, `Thin HD`, `Off`), distance culling, draw distance scaling (`1×–3×`), sprite filtering, persistent shader cache, and seamless live switching to `paraLLEl-GS`.
- **Widescreen & ultrawide** — Live `4:3`, `16:10`, `16:9`, `21:9`, and `32:9` camera expansion with world-space overlays extended to the full frame, unstretched HUD and portraits, and 4:3 framing preserved for FMVs and event cards.
- **Native 60 FPS & low-latency pacing** — 60 FPS rendering, camera, and animations with original game logic intact (30 FPS remains selectable). Defaults to tear-free `Mailbox` VSync with a low-latency frame pacer, with `FIFO` and `Off` modes available live.
- **In-game menu & quality of life** — 5-tab overlay (`Display`, `Graphics`, `Gameplay`, `States`, `System`) with a built-in save states manager (slots 1–9), instant intro skip (`Off`, `Logos`, `Intro movie`, `Logos & intro`), and lossless `F12` screenshots with automatic black-bar cropping.
- **Native audio, video & input** — Recompiled IOP sound drivers on a 48 kHz host mixer with PS2 reverb, FFmpeg-decoded FMVs (`libmpeg` HLE), SDL3 controllers with rumble, file-backed memory cards, and cross-renderer savestates.
- **Launcher & disc installer** — `GeoFortress.exe` verifies and extracts `.iso`, `.chd`, `.bin`/`.cue`, or disc folders without altering source files, runs a pre-launch system compatibility check, imports PS2 / PCSX2 saves (`.ps2`, `.mcd`, `.psu`, folder cards), and checks GitHub for updates.

---

## Quick Start

| Requirement | Details |
| --- | --- |
| **OS & GPU** | Windows 10 / 11 (64-bit) or Linux x64 / Steam Deck (experimental, glibc 2.35+ / SteamOS 3+) with a Vulkan 1.2+ GPU |
| **Game copy** | USA (`SLUS-21567`) or Japan (`SLPM-66646`) copy as `.iso`, `.chd`, `.bin`/`.cue`, or extracted folder |
| **Storage** | ~4.5 GB free for installed game data |
| **Input** | Any SDL3-compatible gamepad (with rumble) or keyboard |

### Windows x64
1. Download `ProjectGeoFortress-vX.Y.Z-Windows-x64.zip` from [Releases](https://github.com/coasterpop/Project-GeoFortress/releases) and extract it to a writable folder.
2. Run `GeoFortress.exe` and click `Play` (or `Settings → Install Image / Install Folder`).
3. Select your USA (`SLUS-21567`) or Japan (`SLPM-66646`) image or folder, wait for verification and extraction, then launch.

### Linux x64 / Steam Deck *(Experimental)*
1. Download `ProjectGeoFortress-vX.Y.Z-Linux-x64-Experimental.tar.gz` from [Releases](https://github.com/coasterpop/Project-GeoFortress/releases) and extract it to a writable folder.
2. Place your `.iso` or `.chd` disc image in `data/` or pass its path to `./GeoFortress.sh /path/to/disc.iso`. `GeoFortress.sh` extracts it via `GeoChdTool` and starts the matching runner. See `README_LINUX.txt` inside the archive for Steam Deck setup.

> [!TIP]
> **Undub support** — Community Undub patches applied to a clean USA (`SLUS-21567`) Redump ISO (keeping the original executable intact) work out of the box.
>
> **Upgrading** — Releases are self-contained. Keep `data/`, `saves/`, and `runtime/ps2EntryRunner.settings.ini` when updating to a newer build.

---

## Controls

| Shortcut | Action |
| --- | --- |
| `R1 + Select`, `Esc`, `F1` | Toggle in-game settings overlay |
| `Alt + Enter` | Toggle windowed / borderless fullscreen |
| `F3` | Cycle performance overlay (compact / detailed / off) |
| `F12` | Save lossless PNG screenshot to `screenshots/` |
| `M` | Toggle audio mute |
| `F5` / `F9` | Save / load savestate |
| `F6` / `F7` | Previous / next savestate slot |

Launcher and in-game settings stay synchronized in `ps2EntryRunner.settings.ini`.

---

## Architecture

Full breakdown: [notes/native_audit.md](notes/native_audit.md)

| Subsystem | Status | Implementation |
| --- | :---: | --- |
| **Game Code (EE)** | ✅ | Static C++ recompilation with inline direct calls (`JAL`, `J`, `JALR`, `JR`) |
| **Guest Threads** | ✅ | Native host fiber per guest thread and interrupt handler |
| **EE Kernel & Timing** | ✅ | HLE kernel, host-clocked EE and IOP threads, dedicated VBlank thread |
| **Graphics** | ✅ | Custom Vulkan 1.2+ Geo renderer drawing directly from game meshes and 2D producers (`paraLLEl-GS` available as live fallback) |
| **Sound** | ✅ | Recompiled IOP sound drivers (`SNDF`, `CRI ADX`, `sdrdrv`) with native `libsd` and 48 kHz host mixer |
| **FMV / Movies** | ✅ | `libmpeg` HLE decoded on the host via FFmpeg |
| **Input & Saves** | ✅ | Host pad HLE (`libdbc` / `libpad2` / `libvib` with SDL3 rumble), file-backed memory cards, cross-renderer savestates |

---

## Building from Source

Prerequisites: Git, CMake, Python 3, and Visual Studio 2022 or 2026 (CMake 4.2+ for VS 2026) with Desktop development with C++ and C++ Clang (`clang-cl`, Ninja, `lld-link`). Ghidra 12.x + JDK 21 + [ghidra-emotionengine-reloaded](https://github.com/chaoticgd/ghidra-emotionengine-reloaded) are optional; a cleaned function map is already committed.

1. Place your disc files (`SLUS_215.67`, `SYSTEM.CNF`, `DIRIMAGE.DAT`, `dirinfo.bin`, `sfbgm.afs`, `ioprp310.img`, `modules.bin`) in `Desktop\Shining Force EXA`.
2. Run `tools\windows\setup.bat` to initialize `C:\sfexa` with pinned `PS2Recomp` and linked disc files.
3. Run `tools\windows\build.bat` to apply patches, recompile EE and IOP modules, and build `ps2EntryRunner.exe`.
4. Run `tools\windows\run_current.bat` to start the game.

<details>
<summary>Environment variables</summary>

Set before launch (values saved in `ps2EntryRunner.settings.ini` take precedence):

| Variable | Effect |
| --- | --- |
| `PS2X_60FPS=0` | Run at original 30 FPS |
| `PS2X_ASPECT=21:9` | Aspect ratio (`4:3`, `16:10`, `16:9`, `21:9`, `32:9`) |
| `PS2X_GSN_SCALE=1` | Internal resolution scale (`1` = ~480p to `10` = ~8K) |
| `PS2X_DRAW_DISTANCE=1` | Draw distance scale (`1` = PS2 default, `1.5`, `2`, `3`) |
| `PS2X_DISTANCE_CULLING=original` | Distance haze/culling (`original`, `match`, `light`, `off`) |
| `PS2X_OUTLINES=1` | Model outlines (`1` = Original PS2, `thin` = Thin HD, `0` = Off) |
| `PS2X_GSN_SPRITE_FILTER=0` | Sprite filtering (`0` = nearest default, `1` = bilinear) |
| `PS2X_GS_BACKEND=parallel` | Use `paraLLEl-GS` instead of the default Geo renderer |
| `PS2X_WINDOW_MODE=borderless` | Window mode (`windowed` or `borderless`) |
| `PS2X_PRESENT_PACING=mailbox` | VSync mode (`mailbox` default, `vsync` FIFO, `0` off / 60 Hz timer) |
| `PS2X_SKIP_INTRO=all` | Intro skip (`off` default, `logos`, `movie`, `all`) |
| `PS2X_AUDIO_MUTE=1` | Start muted (`M` toggles in-game) |
| `PS2X_IOP_NATIVE=0` | Run interpreted sound IRX instead of recompiled modules |
| `PS2X_SOUND_NATIVE=0` | Use disc `libsd` + SPU2 model instead of host mixer |
| `PS2X_PAD_HLE=0` | Route pad input through disc IRX / SIO2 |
| `PS2X_MOVIE_HLE=0` | Decode movies via IPU path instead of FFmpeg `libmpeg` HLE |

</details>

<details>
<summary>Repository layout & notes</summary>

| Path | Contents |
| --- | --- |
| `config/` | `ps2_recomp` configs, jump tables, cleaned Ghidra function maps |
| `overrides/` | Game-specific hooks (Geo renderer, 60 FPS, widescreen, pad/rumble/movie HLE) |
| `patches/` | Patch set applied on top of pinned `PS2Recomp` (`eb8688b`) — see [patches/README.md](patches/README.md) |
| `launcher/` | Windows WPF launcher (`GeoFortress.exe`), disc installer, `GeoChdTool` |
| `tools/` | IOP recompiler, screen-producer extractor, build/packaging scripts, test harnesses |
| `notes/` | Architecture and development notes |

Reference notes: [native_audit.md](notes/native_audit.md) · [disc.md](notes/disc.md) · [functions.md](notes/functions.md) · [engine_draw_map.md](notes/engine_draw_map.md) · [native_audio.md](notes/native_audio.md) · [60fps.md](notes/60fps.md) · [widescreen-expansion.md](notes/widescreen-expansion.md) · [vk_output.md](notes/vk_output.md)

</details>

---

## Roadmap

- **Additional renderer backends** — D3D11 / OpenGL Geo renderer backends alongside Vulkan 1.2+ for broader hardware support.
- **HD HUD & texture packs** — High-resolution interface elements, fonts, and a texture replacement pipeline.
- **Linux & Steam Deck verification** — Real-hardware testing on Linux and Steam Deck plus AppImage packaging.
- **Low-spec profile** — Lightweight preset tuned for older CPUs and integrated GPUs.
- **Full campaign verification** — End-to-end playthrough testing across all chapters, cutscenes, and bosses.

---

## Legal & License

Project Geo-Fortress is an independent, non-commercial fan project and is not affiliated with, endorsed by, sponsored by, or approved by SEGA Corporation or Neverland Co., Ltd. _Shining Force EXA_ © 2007 SEGA was developed by Neverland Co., Ltd. and published by SEGA. All trademarks, characters, logos, and original assets belong to their respective owners.

This repository and its releases do not contain or distribute copyrighted game binaries, disc data, or BIOS files. You must provide your own legally obtained USA (`SLUS-21567`) or Japan (`SLPM-66646`) copy of _Shining Force EXA_.

- **Project license** — Source code is licensed under GNU GPL v3.0 ([LICENSE](LICENSE)), matching [PS2Recomp](https://github.com/ran-j/PS2Recomp).
- **Third-party components** — [PS2Recomp](https://github.com/ran-j/PS2Recomp) (GPL-3.0), [libchdr](https://github.com/rtissera/libchdr) (BSD-3-Clause), SDL3 (zlib), FFmpeg (LGPL/GPL), Dear ImGui (MIT), paraLLEl-GS (MIT), and SMAA (MIT). Full license texts are included in `licenses/` in each release package.
