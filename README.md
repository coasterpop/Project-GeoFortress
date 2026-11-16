# Project GeoFortress

Static recompilation of **Shining Force EXA** (PS2, Neverland / Sega, 2007) into native PC code,
built on [PS2Recomp](https://github.com/ran-j/PS2Recomp). The goal is an N64Recomp-style native port:
recompiled game code, native renderer, native sound and native 60 fps — not an emulator.

## Status (2026-11-08)

> **Playable.** Chapters 1–3 have been played through at native 60 fps; chapter 4 is in progress.
> Windows only for now. Day-by-day details: [notes/STATUS.md](notes/STATUS.md) and [notes/log.md](notes/log.md).

## What is implemented

### Recompilation and runtime
- The whole `SLUS_215.67` EE executable is statically recompiled to C++ by `ps2_recomp` from a cleaned
  Ghidra function map (`config/ghidra/`), with manual function fixes, jump tables and game overrides.
- PS2Recomp runtime brought up for this game: 66 open upstream PRs merged into one patch set, plus our own
  fixes (SPU2 AutoDMA input and pacing, EE thread priorities, libgraph GS stubs that no longer overwrite the
  game heap, PATH2 GIF packets across VIF1 DIRECTs, `SQRT.S` operand, tail-call unwinding and more —
  see [patches/README.md](patches/README.md)).
- **VU1 ahead of time:** every VU1 microprogram the game uploads is compiled to C++ (`vu1recomp`), with the
  PS2 VU float model, pipeline/flag timing and a verifier against the interpreter.
- VIF1/VU1 and the GS run on their own host threads; host-time EE clock and scheduler fast paths.
- clang-cl + Ninja + lld-link build (VU1/EE code ~1.5x faster than MSVC), incremental builds in minutes.

### Boot and gameplay
- Intro movie (Sofdec video + CRI ADX audio), title screen, attract movie, main menu, new game, loading saves.
- Field, battles, menus and cutscenes through chapters 1–3, checked by playing them start to finish.
- Memory card saves (slots on disk) and savestates: F5 save, F9 load, F6/F7 change slot.

### Graphics — own native renderer
- Hardware GS renderer written for this project (raw Vulkan 1.3 + volk/VMA, HLSL compiled to SPIR-V with
  DXC), the default backend. Designed after the N64Recomp + RT64 model:
  - host render targets for color and depth, a texture cache (including T8 + CLUT textures);
  - ~95% of primitives drawn with fixed-function depth (D32S8) and dual-source blending, DATE on the
    stencil; a shader ROP only for the rare GS states;
  - pipeline cache file with prewarm, no GPU waits on present, zero-copy hand-off of the scanout to the window.
- Checked offline against paraLLEl-GS on a recorded cold-boot GS stream (workload recorder + replay tool):
  frames within a 0.5% pixel budget, 60 fps held in the heaviest window even at x8.
- paraLLEl-GS remains available as an alternative backend (`PS2X_GS_BACKEND=parallel`).

### Picture options
- Native resolution x1–x8, switched live.
- Real **16:9**: the scene is rendered wider on the sides, not stretched; 4:3 still available.
- Anisotropic filtering off/4x/8x/16x, post anti-aliasing off/FXAA/SMAA, anti-blur (removes the PS2
  field-blend blur).

### Native 60 fps
- The game runs at real 60 fps, **no frame interpolation**: frame counters, timers, camera, effects, particles,
  soft body physics, the interaction ring and animation steps were found and rewritten for a 60 Hz tick
  (overrides in `overrides/`). Monitor-locked frame pacing with vsync.
- The original 30 fps is one switch away (`PS2X_60FPS=0`).

### Sound
- The four sound IRX modules (SNDF driver, CRI ADX driver, sdr driver, Sound Device Library) are recompiled
  to C++ (`tools/iop_recomp`) and run natively on an HLE IOP kernel; BGM, voices, effects and movie audio.
- Right-channel crackle fixed (FIFO order for equal-priority IOP threads); 5+ hour sessions without errors.

### Settings menu
- In-game host menu over the picture: **R1+Select** (or F1): resolution, filtering, post AA, aspect,
  anti-blur, audio mute, 60 fps, reset to defaults, quit. Choices are saved next to the exe.
- **Alt+Enter** toggles fullscreen.
- **F3** cycles the translucent performance overlay in the upper-right corner through detailed,
  hidden and compact views. It shows the active GS renderer, the selected 30/60 fps mode and
  GS scale alongside the internal scene dimensions. The detailed view shows the latest game frame time,
  its recent peak and history. Window FPS counts successful presents. Windows CPU and RAM readings are sampled in the background.
  On a matching NVIDIA adapter, NVML adds GPU load, clock, temperature, power and VRAM.
  CPU clock shows the highest effective frequency among logical processors over the current sampling interval.

## Work in progress

- **Chapter 4 and later:** playing on, collecting the remaining 30 fps counters one chapter at a time.
- Radar event timer (the attack on the fortress): its rate at 60 fps is not verified yet.
- Resource heap exhaustion in chapter 4: a temporary overflow pool is in place, a proper allocation fix is pending.
- Stalls of 1–2.6 s when returning to the field after some scenes, and a few long frames on scene entry.
- Small visual issues: text window clipping, a water seam, intro movie stretch, a chest flash.
- Renderer: D3D12 and D3D11 backends, memory textures in the texture cache, depth copies in 16:9.
- Later: dropping the VU1 interpreter from release builds, a Linux build of the runner.

## Against the N64Recomp model

Checked subsystem by subsystem in [notes/n64recomp_audit.md](notes/n64recomp_audit.md) (2026-11-12).

| Subsystem | N64Recomp shape | Here |
|---|---|---|
| Game code (EE) | Recompiled, direct calls | ✅ Recompiled C++, JAL as direct calls; J / JR still dispatched, pc stores and resume entries left |
| Guest threads | Host stack per thread | ✅ Host fiber per thread and handler (Windows) |
| OS / kernel | HLE | ✅ HLE EE kernel |
| Microcode (RSP ↔ VU1) | Recompiled | ✅ VU1 compiled ahead of time; interpreter still runs leftover slices |
| VU0 micro programs | — | ✅ Not used by this game |
| Renderer | Hardware renderer (RT64) | ✅ Own hardware GS renderer |
| Sound drivers | Native | ✅ All IOP drivers recompiled, 0 interpreted instructions |
| Sound output | PCM to the host | ⚠️ SPU2 register emulation and mixer |
| Movies | — | ⚠️ IPU hardware emulation; target: HLE decode calls to a host decoder |
| Pad / memory card | HLE | ✅ Card files HLE; ⚠️ pad still over SIO2 emulation |
| Timing | Host time | ⚠️ Host-time EE clock, but VBlank, timers and IOP time still from EE cycles |

## Requirements

- Your own copy of the game: **Shining Force EXA, USA, SLUS-21567**. Addresses in the config are valid
  for this build only (SHA1 of `SLUS_215.67`: `88cb9d8f5fec9a565fff6d38d10defb2b73904df`).
- Windows 10/11 with a Vulkan 1.3 GPU.
- Git, CMake ("Add to PATH"), Python 3 ("Add to PATH") and Visual Studio 2022 or 2026
  (2026 needs CMake 4.2+) with the "Desktop development with C++" workload and the **C++ Clang** components
  (the default build uses clang-cl + Ninja + lld-link).
- Ghidra 12.x + JDK 21 + [ghidra-emotionengine-reloaded](https://github.com/chaoticgd/ghidra-emotionengine-reloaded)
  to regenerate the function map (optional — the cleaned map is committed).

**This repository does not and will not contain game files.** `game/` is in `.gitignore`.

## Quick start on Windows

1. Put the disc files (at least `SLUS_215.67`, `SYSTEM.CNF`, `DIRIMAGE.DAT`, `dirinfo.bin`,
   `sfbgm.afs`, `ioprp310.img`, `modules.bin`) into `Desktop\Shining Force EXA`.
2. `tools\windows\setup.bat` — creates `C:\sfexa` (PS2Recomp at the pinned commit, this repository,
   and a `disc` folder with hard links to the game files — no 3 GB copy and no non-ASCII build paths).
3. `tools\windows\build.bat` — pulls this repo, applies the patch set, recompiles the game and the sound
   IRX modules and builds the runner (`out\build-clang`) with a progress bar. The first build takes
   30–60 minutes, later ones are incremental.
4. `tools\windows\run_current.bat` — runs the game on the native renderer at 60 fps. Logs go to `C:\sfexa`.

Useful switches (set before the launcher):

| Variable | Effect |
|---|---|
| `PS2X_60FPS=0` | Original 30 fps |
| `PS2X_GS_BACKEND=parallel` | paraLLEl-GS instead of the native renderer |
| `PS2X_GSN_HWROP=0` | Shader ROP instead of the hardware ROP in the native renderer |
| `PS2X_IOP_NATIVE=0` | Interpreted sound IRX instead of the recompiled ones |
| `PS2X_SOUND_NATIVE=0` | Disc libsd on the SPU2 model instead of the native libsd and host mixer (`shadow` = both, compared) |
| `PS2X_PAD_HLE=0` | Pad through the disc IRX (SIO2 emulation) instead of the host pad library |
| `PS2X_AUDIO_MUTE=1` | Start muted (M toggles) |

Menu choices are saved to `ps2EntryRunner.settings.ini` next to the exe and override the variables they hold.

## Build (Linux / manual)

Linux is not a target yet; the recompiler and runtime tests build there.

```
# 1. Build PS2Recomp (once)
cd ../PS2Recomp
cmake -S . -B out/build -DCMAKE_BUILD_TYPE=Release   # on Linux add -DCMAKE_CXX_FLAGS=-msse4.2
cmake --build out/build --config Release

# 2. Recompile the game and build the runner
cd ../Project-GeoFortress
tools/build_runner.sh ../PS2Recomp Release
```

## PS2Recomp patches

PS2Recomp is pinned to `eb8688b`. On top of it `patches/` holds open upstream pull requests
(`ps2recomp-upstream-prs.patch`) and this project's runtime work: runtime fixes, the native GS renderer,
16:9 side expansion, resolution scaling, native IOP sound and the host menu. The build scripts apply them
automatically. See [patches/README.md](patches/README.md).

## Ghidra (Windows)

`tools/ghidra/run_ghidra.bat` installs ghidra-emotionengine-reloaded into Ghidra, runs a headless
analysis of `SLUS_215.67` as `r5900:LE:32:default` and exports the function map with a patched
`ExportPS2Functions.java`. Copy the resulting `sfexa_functions.csv` to `config/ghidra/`;
`tools/fix_ghidra_map.py` cleans it on every build.

## Layout

| Path | Contents |
|---|---|
| `config/sfexa.toml` | ps2_recomp config: stubs, patches, jump tables |
| `config/ghidra/` | Raw Ghidra export, cleaned map, manual function fixes |
| `overrides/` | Game overrides for ps2xRuntime (60 fps rewrites, address bindings) |
| `patches/` | PS2Recomp patch set: upstream PRs and this project's runtime work |
| `tools/` | MODULES.BIN unpacker, map cleanup, IOP recompiler, runner build, Ghidra and Windows scripts |
| `notes/` | Work journal, discovered functions, renderer design, 60 fps and widescreen notes |

## Notes

[notes/STATUS.md](notes/STATUS.md) (where we are), [notes/log.md](notes/log.md) (journal),
[notes/functions.md](notes/functions.md) (discovered functions),
[notes/native_hw_renderer.md](notes/native_hw_renderer.md) (native GS renderer),
[notes/native_audio.md](notes/native_audio.md), [notes/60fps.md](notes/60fps.md),
[notes/widescreen-expansion.md](notes/widescreen-expansion.md), [notes/disc.md](notes/disc.md),
[notes/accuracy.md](notes/accuracy.md).

Project code follows the PS2Recomp license (GPL-3.0).
