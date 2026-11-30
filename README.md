<div align="center">

# Project Geo-Fortress

<img src="docs/shining-force-exa-banner.png" alt="Project Geo-Fortress — Shining Force EXA Recompiled" width="100%" />

**Static recompilation & native PC port of _Shining Force EXA_ (PS2, Neverland / SEGA, 2007)**

[![Version](https://img.shields.io/badge/Version-0.7.7%20Beta-C87A19?style=flat-square)](CHANGELOG.md)
[![Platform](https://img.shields.io/badge/Platform-Windows%20%26%20Linux%20x64-0078D6?style=flat-square)](https://github.com/coasterpop/Project-GeoFortress)
[![Renderer](https://img.shields.io/badge/Renderer-Vulkan%20Geo%20Renderer-AC162C?style=flat-square&logo=vulkan)](https://github.com/coasterpop/Project-GeoFortress)
[![Target](https://img.shields.io/badge/Disc-USA%20%26%20Japan-2E7D32?style=flat-square)](https://github.com/coasterpop/Project-GeoFortress)
[![License](https://img.shields.io/badge/License-GPL--3.0-blue?style=flat-square)](https://www.gnu.org/licenses/gpl-3.0)

<p>
<a href="https://recomplauncher.com/game/project-geofortress"><picture><source media="(prefers-color-scheme: dark)" srcset="https://recomplauncher.com/assets/press/launcher/badge-light.svg"><img alt="Get it on RecompLauncher" src="https://recomplauncher.com/assets/press/launcher/badge-dark.svg" height="48"></picture></a>
</p>

</div>

---

**Project Geo-Fortress** rebuilds _Shining Force EXA_ into a native Windows x64 (and Experimental Linux x64 / Steam Deck) executable on top of [PS2Recomp](https://github.com/ran-j/PS2Recomp). Rather than emulating PlayStation 2 hardware, the game's Emotion Engine code and IOP sound drivers are statically recompiled to C++, paired with a custom Vulkan 1.2+ **Geo renderer** that draws directly from engine-level geometry, textures, and UI.

> [!NOTE]
> **Status:** `0.7.7 Beta` — Playable on Windows x64 (plus an **Experimental Linux x64 / Steam Deck** build) at native 60 FPS with full support for **both USA (`SLUS-21567`) and Japan (`SLPM-66646`)** releases. See [CHANGELOG.md](CHANGELOG.md) for what's new. The game has not been fully tested from start to finish yet.
>
> **Bring Your Own Disc:** This repository and its releases contain **no copyrighted game assets**. You must provide your own USA (`SLUS-21567`) or Japan (`SLPM-66646`) copy of _Shining Force EXA_.

---

## Screenshots

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/screenshots/fortress-16x9.jpg" alt="Geo-Fortress exterior in 16:9" width="100%" /><br />
      <sub><b>Geo-Fortress</b> — Native 16:9 widescreen &amp; Vulkan Geo renderer</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/screenshots/combat-volcano-16x9.jpg" alt="Volcanic dungeon combat in 16:9" width="100%" /><br />
      <sub><b>Dungeon Combat</b> — 60 FPS action with world-space gauges &amp; effects</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <img src="docs/screenshots/combat-field-16x9.jpg" alt="Overworld combat effects in 16:9" width="100%" /><br />
      <sub><b>Field Combat</b> — High-resolution internal scaling &amp; crisp HUD grid</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/screenshots/dialogue-jp-16x9.jpg" alt="Japanese version SLPM-66646 dialogue scene" width="100%" /><br />
      <sub><b>Japan Release (<code>SLPM-66646</code>)</b> — Full dual-region parity</sub>
    </td>
  </tr>
</table>

<p align="center">
  <img src="docs/screenshots/fortress-hall-32x9.jpg" alt="Geo-Fortress main hall in 32:9 super-ultrawide" width="100%" /><br />
  <sub><b>True 32:9 Super-Ultrawide</b> — Expanded 3D viewport with unstretched HUD</sub>
</p>

<details>
<summary>More 32:9 Ultrawide Screenshots</summary>
<br />
<p align="center">
  <img src="docs/screenshots/fortress-exterior-32x9.jpg" alt="Geo-Fortress exterior in 32:9 super-ultrawide" width="100%" /><br />
  <sub><b>Geo-Fortress Exterior (32:9)</b></sub>
</p>
<p align="center">
  <img src="docs/screenshots/meadow-32x9.jpg" alt="Overworld meadow in 32:9 super-ultrawide" width="100%" /><br />
  <sub><b>Overworld Field (32:9)</b></sub>
</p>
</details>

---

## Key Features

- **Full Dual-Region Support (`SLUS-21567` USA & `SLPM-66646` Japan)** — Both NTSC-U and NTSC-J releases run at full feature parity (60 FPS, 16:9 / ultrawide, Vulkan Geo renderer, FFmpeg FMVs, seamless renderer switching, and save import for both `BASLUS-21567` and `BISLPM-66646`). `GeoFortress.exe` automatically detects your disc region on install and launch.
- **Native Geo Renderer (Vulkan 1.2+ + SDL3)** — Renders directly from game-level meshes, skinning, textures, and screen producers with zero VU / VIF / GIF / GS emulation. Includes live **1×–10× (~480p–~8K)** internal resolution scaling, live **MSAA (2×/4×/8×)**, **Anisotropic Filtering (4×/8×/16×)**, **Post AA (FXAA / SMAA)**, **Anti-Blur**, optimized **Model Outlines** (`Original (PS2)`, `Thin (HD)`, `Off`), **Distance Culling** (`Original (PS2)`, `Match draw distance`, `Light`, `Off`), **Output & Sprite Filtering**, **Draw Distance** (`1× PS2` default up to `3×`), **persistent cutscene/menu backgrounds** across savestates and live settings changes, a **persistent Vulkan shader cache**, **Intel Arc / Intel iGPU single-queue compatibility**, and **seamless in-place switching** to `paraLLEl-GS`.
- **Pre-Launch System Compatibility Check** — Built-in diagnostics in `GeoFortress.exe` verify 64-bit Windows, CPU AVX2, RAM, Vulkan driver, and GPU features before launch, reporting exact limitations or blocking issues with one-click **Copy Report**.
- **True Widescreen & Ultrawide (`16:10`, `16:9`, `21:9`, `32:9`)** — Expands the 3D viewport horizontally with live aspect switching and no stretching, extends world-space overlays (enemy health gauges, floating damage numbers, and the large `R2` map) into the wider frame, keeps HUD/portraits/text on their crisp native grid, and preserves 4:3 framing for FMVs, event illustrations, and chapter cards.
- **Native 60 FPS & Frame Pacing** — Native 60 FPS rendering, camera & animations while preserving original game logic, with smooth slope camera follow, display-locked pacing, and live VSync toggle (original 30 FPS and 4:3 remain available in Settings).
- **In-Game Overlay & Save States Manager** — Redesigned 5-tab settings overlay (**Display**, **Graphics**, **Gameplay**, **States**, **System**) with a built-in **Save States manager** (slots 1–9 with timestamps, sizes, save/load, and two-step delete).
- **Host-Native Audio, Video & Input** — Recompiled IOP sound drivers on a 48 kHz host voice mixer with full PS2 reverb (`libsd` HLE), FFmpeg-decoded FMVs (`libmpeg` HLE), SDL3 controller support (Xbox, DualShock 4, DualSense, etc.) with **gamepad rumble**, file-backed memory cards, and cross-renderer savestates.
- **Native WPF Launcher, Disc Installer & PS2 Save Import** — `GeoFortress.exe` verifies and extracts your local `.iso`, `.chd`, `.bin`/`.cue`, or extracted disc folder without modifying your original files, imports **PS2 / PCSX2 saves** (`.ps2`, `.mcd`, `.psu`, or PCSX2 Folder Memory Cards with automatic backups), offers tabbed settings including a **Debug** tab for hidden `PS2X_*` variables, and checks GitHub for new releases automatically.

---

## Quick Start

| Requirement | Details |
| --- | --- |
| **OS & GPU** | **Windows 10 / 11 (64-bit)** or **Linux x64 / Steam Deck (Experimental, glibc 2.35+ / Ubuntu 22.04+ / SteamOS 3+)** with a **Vulkan 1.2+**-capable GPU and current drivers (32-bit Windows and Windows 7/8 are not supported) |
| **Game Copy** | Original USA / NTSC-U (`SLUS-21567`) or Japan / NTSC-J (`SLPM-66646`) backup as `.iso`, `.chd`, `.bin`/`.cue`, or extracted folder |
| **Disk Space** | ~4.5 GB free for installed game data |
| **Input** | Any SDL3-compatible gamepad (recommended, with rumble) or keyboard |

### Playing a Release Build

#### Windows x64
1. Grab `ProjectGeoFortress-vX.Y.Z-Windows-x64.zip` from [Releases](https://github.com/coasterpop/Project-GeoFortress/releases) and extract it to a writable directory (e.g. `C:\Games\ProjectGeoFortress`).
2. Launch **`GeoFortress.exe`** and click **Play** (or **Settings → Install Image / Install Folder**).
3. Point the installer to your USA (`SLUS-21567`) or Japan (`SLPM-66646`) disc image or extracted folder, wait for hash verification and extraction, then click **Play**.

#### Linux x64 / Steam Deck *(Experimental)*
1. Grab `ProjectGeoFortress-vX.Y.Z-Linux-x64-Experimental.tar.gz` from [Releases](https://github.com/coasterpop/Project-GeoFortress/releases) and extract it to a writable directory.
2. Drop your `.iso` or `.chd` disc image (USA `SLUS-21567` or Japan `SLPM-66646`) into `data/` (or pass its path to `./GeoFortress.sh /path/to/disc.iso`) — `GeoFortress.sh` automatically extracts it via `GeoChdTool` and launches the matching runner. See `README_LINUX.txt` inside the archive for Steam Deck setup and options.

> [!TIP]
> **Undub support:** Community Undub patches applied to a clean USA (`SLUS-21567`) Redump ISO (keeping the original `SLUS_215.67` executable intact) work out of the box with `GeoFortress.exe`.
>
> **Upgrading to a newer release:** Releases are self-contained. Keep your `data/` (installed game files), `saves/` (memory cards), and `runtime/ps2EntryRunner.settings.ini` (preferences) when replacing the folder with a newer build.

---

## Controls & Hotkeys

| Shortcut | Action |
| --- | --- |
| **R1 + Select**, **Esc**, or **F1** | Open / close 5-tab in-game settings menu (**Display**, **Graphics**, **Gameplay**, **States** manager, **System**) |
| **Alt + Enter** | Toggle windowed / borderless fullscreen |
| **F3** | Cycle performance overlay (compact / detailed / hidden; cross-vendor NVIDIA, AMD & Intel GPU telemetry) |
| **M** | Toggle audio mute |
| **F5** / **F9** | Save / load savestate |
| **F6** / **F7** | Previous / next savestate slot |

Launcher and in-game menu settings stay synchronized in `ps2EntryRunner.settings.ini`.

---

## Architecture & Subsystem Status

Detailed breakdown: [notes/native_audit.md](notes/native_audit.md)

| Subsystem | Status | Implementation |
| --- | :---: | --- |
| **Game Code (EE)** | ✅ | Full static C++ recompilation with inline direct calls (`JAL`, `J`, `JALR`, `JR`) |
| **Guest Threads** | ✅ | Native host fiber per guest thread and interrupt handler invocation |
| **EE Kernel & Timing** | ✅ | HLE kernel, host-clocked EE & IOP threads, dedicated VI VBlank thread on OS timers |
| **Graphics & Geometry** | ✅ | Custom Vulkan 1.2+ **Geo renderer** intercepting game-level meshes, skinning, textures, and screen producers directly (no VU / VIF / GIF / GS emulation; `paraLLEl-GS` kept as an optional reference backend with seamless live switching) |
| **Sound** | ✅ | Recompiled IOP sound drivers (`SNDF`, `CRI ADX`, `sdrdrv`) + native `libsd` and host 48 kHz voice mixer |
| **FMV / Movies** | ✅ | `libmpeg` HLE decoded on the host via FFmpeg (replaces IPU hardware emulation) |
| **Controller & Memory Cards** | ✅ | Host pad library (`libdbc` / `libpad2` / `libvib` HLE with SDL3 rumble) and host file-backed memory cards + cross-renderer savestates |

---

## Building from Source

Additional build tools:
- **Git**, **CMake** (in `PATH`), **Python 3** (in `PATH`)
- **Visual Studio 2022 or 2026** (CMake 4.2+ for VS 2026) with _Desktop development with C++_ and **C++ Clang** components (`clang-cl` + Ninja + `lld-link`)
- *(Optional)* Ghidra 12.x + JDK 21 + [ghidra-emotionengine-reloaded](https://github.com/chaoticgd/ghidra-emotionengine-reloaded) to regenerate the function map (a cleaned map is already committed)

1. Place your disc files (`SLUS_215.67`, `SYSTEM.CNF`, `DIRIMAGE.DAT`, `dirinfo.bin`, `sfbgm.afs`, `ioprp310.img`, `modules.bin`) in `Desktop\Shining Force EXA`.
2. Run `tools\windows\setup.bat` to initialize `C:\sfexa` with pinned `PS2Recomp` and hard-linked disc files.
3. Run `tools\windows\build.bat` to apply the patch set, recompile the EE and IOP sound modules, and build `ps2EntryRunner.exe`.
4. Run `tools\windows\run_current.bat` to launch the game.

<details>
<summary><strong>Environment Variable Switches</strong></summary>

Set before launching (menu settings in `ps2EntryRunner.settings.ini` override matching variables):

| Variable | Effect |
| --- | --- |
| `PS2X_60FPS=0` | Run at original 30 FPS |
| `PS2X_ASPECT=21:9` | Set aspect ratio (`4:3`, `16:10`, `16:9`, `21:9`, `32:9`) |
| `PS2X_GSN_SCALE=1` | Internal resolution scale (`1` = ~480p up to `10` = ~8K) |
| `PS2X_DRAW_DISTANCE=1` | Set draw distance scale (`1` = PS2 default, `1.5`, `2`, `3`) |
| `PS2X_DISTANCE_CULLING=original` | Distance haze/culling (`original` = PS2 default, `match`, `light`, `off`) |
| `PS2X_OUTLINES=1` | Model cel-shading outlines (`1` = Original PS2 default, `thin` = Thin HD, `0` = Off) |
| `PS2X_GSN_SPRITE_FILTER=0` | Sprite texture filtering (`0` = crisp unfiltered default, `1` = bilinear) |
| `PS2X_GS_BACKEND=parallel` | Use `paraLLEl-GS` instead of the default Vulkan **Geo renderer** |
| `PS2X_WINDOW_MODE=borderless` | Start in windowed fullscreen (`windowed` for windowed mode) |
| `PS2X_PRESENT_PACING=0` | Disable VSync and use the 60 Hz software timer |
| `PS2X_IOP_NATIVE=0` | Run interpreted sound IRX instead of recompiled modules |
| `PS2X_SOUND_NATIVE=0` | Use disc `libsd` + SPU2 model instead of native `libsd` + host mixer (`shadow` compares both) |
| `PS2X_PAD_HLE=0` | Route pad input through disc IRX / SIO2 instead of host pad HLE |
| `PS2X_MOVIE_HLE=0` | Decode movies via IPU emulation instead of host FFmpeg `libmpeg` HLE |
| `PS2X_AUDIO_MUTE=1` | Start muted (`M` toggles in-game) |

</details>

<details>
<summary><strong>Repository Layout & Documentation</strong></summary>

| Path | Contents |
| --- | --- |
| `config/` | `ps2_recomp` configuration (`sfexa.toml`), jump tables, cleaned Ghidra function maps |
| `overrides/` | Game-specific overrides (Geo renderer hooks, 60 FPS rewrites, pad/rumble/movie HLE) |
| `patches/` | Patch set applied on top of pinned `PS2Recomp` (`eb8688b`) — see [patches/README.md](patches/README.md) |
| `launcher/` | Windows launcher (`GeoFortress.exe`), disc installer, and `GeoChdTool` |
| `tools/` | IOP recompiler, screen-producer extractor, Ghidra export scripts, build/packaging tools, verification tests |
| `notes/` | Development journal and architecture notes |

Key notes: [native_audit.md](notes/native_audit.md) · [disc.md](notes/disc.md) · [functions.md](notes/functions.md) · [engine_draw_map.md](notes/engine_draw_map.md) · [native_audio.md](notes/native_audio.md) · [60fps.md](notes/60fps.md) · [widescreen-expansion.md](notes/widescreen-expansion.md) · [vk_output.md](notes/vk_output.md)

</details>

---

## Roadmap

### Graphics & Rendering
- **D3D11 / OpenGL renderer backends** — Alternative native Geo Renderer backends alongside Vulkan 1.2+ for broader GPU, driver, and legacy hardware compatibility.
- **HD HUD** — High-resolution interface elements, fonts, and crisp scaled HUD assets.
- **HD textures** — Texture replacement / pack loading pipeline for characters, environments, and effects.
- ~~**Ultrawide screens (`16:10`, `21:9`, `32:9`)**~~ ✅ *(shipped in v0.7.1 Beta)*
- ~~**Draw distance scaling & crisp sprite filtering**~~ ✅ *(shipped in v0.7.2 Beta)*

### Platforms & Performance
- **Native Linux x64 / Steam Deck build** — Experimental native build shipped in v0.7.7 Beta; real-hardware Linux/Steam Deck verification and AppImage packaging planned next.
- **Low-spec PC build** — Lightweight build and performance profile tuned for older CPUs, integrated GPUs, and lower-end machines.

### Regions & Compatibility
- ~~**Japanese version (`SLPM-66646`) support**~~ ✅ *(shipped in v0.7.5 Beta — full NTSC-J parity with auto-detection in `GeoFortress.exe`)*
- ~~**Undub support**~~ ✅ *(Undub-patched USA `SLUS-21567` images work out of the box)*

### Quality of Life & QA
- ~~**Tabbed in-game menu & Save States manager**~~ ✅ *(shipped in v0.7.2 Beta)*
- **Full campaign verification** — End-to-end playthrough testing across all chapters, cutscenes, and boss encounters.

---

## Legal & License

Project Geo-Fortress is an independent, non-commercial fan project and is **not affiliated with, endorsed by, sponsored by, or approved by SEGA Corporation or Neverland Co., Ltd.** _Shining Force EXA_ © 2007 SEGA was developed by Neverland Co., Ltd. and published by SEGA. All trademarks, characters, logos, and original assets belong to their respective owners.

This repository and its release downloads **do not contain or distribute any copyrighted game binaries, disc data, or BIOS files**. You must provide your own legally obtained USA (`SLUS-21567`) or Japan (`SLPM-66646`) copy of _Shining Force EXA_. Requests for copyrighted game files or disc images will not be supported.

### Licensing & Third-Party Components

- **Project Geo-Fortress** source code is licensed under the **GNU General Public License v3.0** ([LICENSE](LICENSE)), matching [PS2Recomp](https://github.com/ran-j/PS2Recomp).
- **Third-party libraries** used in this repository and release builds include:
  - [PS2Recomp](https://github.com/ran-j/PS2Recomp) (GPL-3.0)
  - [libchdr](https://github.com/rtissera/libchdr) (`third_party/libchdr/`, BSD-3-Clause)
  - **SDL3** (zlib), **FFmpeg** (LGPL/GPL), **Dear ImGui** (MIT), **paraLLEl-GS** (MIT), and **SMAA** (MIT)
- Full license texts for all bundled dependencies are included in the `licenses/` folder of each release package.
