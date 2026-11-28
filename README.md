<div align="center">

# Project GeoFortress

**Static recompilation and native PC port of _Shining Force EXA_ (PS2, Neverland / SEGA, 2007)**

Built on [PS2Recomp](https://github.com/ran-j/PS2Recomp) · Native Vulkan Engine Renderer · Native 60 FPS · True 16:9 Widescreen

[![Platform](https://img.shields.io/badge/Platform-Windows%20x64-0078D6?style=flat-square&logo=windows)](https://github.com/coasterpop/Project-GeoFortress)
[![Graphics](https://img.shields.io/badge/Graphics-Vulkan%201.3%20%2B%20SDL3-AC162C?style=flat-square&logo=vulkan)](https://github.com/coasterpop/Project-GeoFortress)
[![Target](https://img.shields.io/badge/Game-SLUS--21567%20(NTSC--U)-2E7D32?style=flat-square)](https://github.com/coasterpop/Project-GeoFortress)
[![License](https://img.shields.io/badge/License-GPL--3.0-blue?style=flat-square)](https://www.gnu.org/licenses/gpl-3.0)

</div>

---

> [!NOTE]
> **Current Status:** Playable on Windows x64 at native 60 FPS with the Engine Vulkan renderer. Chapters 1–3 have been played through start to finish; Chapter 4 and beyond are actively in progress.
>
> **No copyrighted game files are included.** You must supply your own original USA (`SLUS-21567`) copy of _Shining Force EXA_.

## Highlights

- **Full Static Recompilation, Zero Hardware Emulation** — The entire `SLUS_215.67` Emotion Engine executable and IOP sound drivers are statically recompiled to native C++ with direct calls, host-stack guest threads, and zero hardware register emulation on the default Engine path.
- **Native Engine Renderer (Vulkan 1.3 + SDL3)** — Intercepts meshes, skinning, textures, and screen producers directly at the game-engine level (no VU / VIF / GIF / GS pipeline) and presents straight to the Vulkan swapchain, with live **1×–8×** internal resolution scaling, **MSAA**, **Anisotropic Filtering** (4×/8×/16×), **FXAA / SMAA**, and **Anti-Blur**.
- **True 16:9 Widescreen** — Wider 3D scene rendering without stretching, crisp native-grid UI/portraits/text, and proper 4:3 framing for full-screen chapter cards and event art.
- **Native 60 FPS** — Rewritten game timers, camera, particles, material interpolation, and sub-tick effects running at real 60 Hz with display-locked frame pacing (original 30 FPS remains one toggle away).
- **Host-Native Audio, Video & Input** — Recompiled sound drivers on a native host voice mixer (`libsd` HLE), FFmpeg-backed MPEG-2 movie decoding (`libmpeg` HLE), host pad library, and HLE memory cards + savestates.
- **Windows Launcher & Disc Installer** — `GeoFortress.exe` installs and verifies your local `.iso` or `.chd` backup (via bundled `GeoChdTool` / `libchdr`) without modifying the source image.

---

## Architecture & Subsystem Status

Detailed breakdown: [notes/native_audit.md](notes/native_audit.md)

| Subsystem | Status | Implementation |
| --- | :---: | --- |
| **Game Code (EE)** | ✅ | Full static C++ recompilation with inline direct calls (`JAL`, `J`, `JALR`, `JR`) |
| **Guest Threads** | ✅ | Native host fiber per guest thread and interrupt handler invocation |
| **EE Kernel & Timing** | ✅ | HLE kernel, host-clocked EE & IOP threads, dedicated VI VBlank thread on OS timers |
| **Graphics & Geometry** | ✅ | Custom Vulkan 1.3 **Engine** renderer intercepting game-level meshes, skinning, textures, and screen producers directly (no VU / VIF / GIF / GS emulation; `paraLLEl-GS` kept only as an optional reference backend) |
| **Sound** | ✅ | Recompiled IOP sound drivers (`SNDF`, `CRI ADX`, `sdrdrv`) + native `libsd` and host 48 kHz voice mixer |
| **FMV / Movies** | ✅ | `libmpeg` HLE decoded on the host via FFmpeg (replaces IPU hardware emulation) |
| **Controller & Memory Cards** | ✅ | Host pad library (`libdbc`/`libpad2` HLE) and host file-backed memory cards + cross-renderer savestates |

---

## Controls & Hotkeys

| Shortcut | Action |
| --- | --- |
| **R1 + Select** or **F1** | Open / close in-game settings menu (resolution, aspect, AA, AF, anti-blur, 60 FPS, audio) |
| **Alt + Enter** | Toggle fullscreen |
| **F3** | Cycle performance overlay (detailed / compact / hidden) |
| **M** | Toggle audio mute |
| **F5** / **F9** | Save / load savestate |
| **F6** / **F7** | Previous / next savestate slot |

Settings chosen in the menu are saved to `ps2EntryRunner.settings.ini` next to the executable.

---

## Getting Started (Windows)

### Requirements

- Your own original copy of **Shining Force EXA (USA / NTSC-U, `SLUS-21567`)**
  - Expected `SLUS_215.67` SHA-1: `88cb9d8f5fec9a565fff6d38d10defb2b73904df`
- Windows 10 / 11 (x64) with a **Vulkan 1.3**-capable GPU.

### Using a Release Package

1. Extract the release folder to a writable directory.
2. Run **`GeoFortress.exe`** and choose **Play** (or **Settings → Install game disc**).
3. Point the installer to your local `.iso` or `.chd` backup of `SLUS-21567`.
4. After hash verification and extraction complete, select **Play**.

### Building from Source

Additional build requirements:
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
| `PS2X_GS_BACKEND=parallel` | Use `paraLLEl-GS` instead of the default Engine Vulkan renderer |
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
| `overrides/` | Game-specific overrides (Engine renderer hooks, 60 FPS rewrites, pad/movie HLE) |
| `patches/` | Patch set applied on top of pinned `PS2Recomp` (`eb8688b`) — see [patches/README.md](patches/README.md) |
| `launcher/` | Windows launcher (`GeoFortress.exe`), disc installer, and `GeoChdTool` |
| `tools/` | IOP recompiler, screen-producer extractor, Ghidra export scripts, build/packaging tools, verification tests |
| `notes/` | Development journal and architecture notes |

Key notes: [STATUS.md](notes/STATUS.md) · [log.md](notes/log.md) · [functions.md](notes/functions.md) · [native_audit.md](notes/native_audit.md) · [native_hw_renderer.md](notes/native_hw_renderer.md) · [native_audio.md](notes/native_audio.md) · [60fps.md](notes/60fps.md) · [widescreen-expansion.md](notes/widescreen-expansion.md)

</details>

---

## Roadmap & Known Work in Progress

- **Chapter 4+ playthrough:** auditing and converting remaining 30 FPS counters chapter by chapter.
- **Radar fortress attack timer:** verifying 60 FPS rate accuracy.
- **Resource heap allocation:** replacing the temporary Chapter 4 overflow guard with a proper allocation fix.
- **Long-term:** D3D12 / D3D11 RHI backends and Linux runner support.

---

## Legal & License

Project GeoFortress is an independent, non-commercial fan project. _Shining Force EXA_ © 2007 SEGA was developed by Neverland Co., Ltd. and published by SEGA. All trademarks, characters, logos, and original assets belong to their respective owners. This repository does not contain or distribute any copyrighted game data.

Project source code follows the [PS2Recomp](https://github.com/ran-j/PS2Recomp) license (**GPL-3.0**).
