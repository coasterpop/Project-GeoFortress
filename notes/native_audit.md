# Native Architecture Audit (Updated 2026-11-29)

This document tracks what runs natively in **Project Geo-Fortress** (default **Geo renderer** path) versus what remains in the binary solely as an interface layer or behind optional fallback switches.

## Target Architecture

- Emotion Engine (EE) game code and IOP sound drivers statically recompiled to C++ with direct calls and zero CPU interpretation in steady state.
- Guest threads backed by native host fibers (one host stack per guest thread), sleeping on OS timers with no cycle-counting spin loops.
- Graphics rendered directly from game-level meshes, skinning, textures, and screen producers through a native Vulkan 1.3 renderer (**Geo renderer**), with zero VU / VIF / GIF / GS hardware emulation in the default path.
- Audio, FMVs, controller input/rumble, disc reads, and memory cards served by host-native HLE libraries.

---

## Subsystem Breakdown (Default Geo Renderer Path)

| Subsystem | Default Runtime Implementation | Still Hardware-Shaped / Optional Fallback |
| --- | --- | --- |
| **EE Game Code** | Full static C++ recompilation with inline direct calls (`JAL`, `J`, `JALR`, `JR`); no EE interpreter | `ctx->pc` stores, `switch (ctx->pc)` resume entries, and loop checkpoints are kept intentionally so **savestates** (`F5`/`F9`) can unwind and resume cleanly |
| **EE Threads** | Native host Win32 fiber per guest thread and interrupt handler invocation | Windows fiber backend (portable `ucontext` / context-switch backend not yet implemented) |
| **EE Kernel & Timing** | HLE kernel (`EeScheduler`, `Kernel/Syscalls`), host-clocked EE (`PS2X_EE_CYCLE_SCALE=0`), dedicated VI VBlank thread on OS timers | EE timers (`T0`–`T2`) and alarms are served from host-time EE ticks; `PS2X_VI_THREAD=0` keeps the legacy VBlank path |
| **EE RAM & MMIO** | 32 MiB guest RDRAM + thin MMIO interface (`DMAC`, `INTC`, `SIF`) | Kept as the game's own internal ABI for SIF RPCs, CRI video DMA ch.4, and timers |
| **VU0** | Macro mode (`COP2`) translated inline by the recompiler | *Shining Force EXA* has no VU0 microprograms (`VCALLMS`); VU0 micro interpreter is unused |
| **Graphics (VU1 / VIF1 / GIF / GS)** | **Vulkan 1.3 Geo renderer** (`overrides/sfexa_native_list.cpp`, `overrides/sfexa_engine_builder.h`, `engine_renderer.cpp`) — draws directly from engine meshes, skinning, textures, and screen producers with live `1×–8×` scaling, MSAA, AF, FXAA/SMAA, ultrawide (`16:10`, `16:9`, `21:9`, `32:9`), and persistent pipeline cache. **Zero VU1 / VIF1 / GIF / GS emulation in the default path** | `paraLLEl-GS` + `VIF1` + `VU1` (**7,125** statically recompiled VU1 images + interpreter fallback for unseen images) is kept in the binary only as an optional reference backend with seamless live switching (`PS2X_GS_BACKEND=parallel` or in-game menu). `GSCpuBackend` is only a fallback for `PS2X_GS_BACKEND=cpu` |
| **IOP Sound Drivers** | Recompiled to C++ (`SNDF`, `CRI ADX`, `sdrdrv`) running cooperatively on a dedicated host IOP thread at host time with zero instruction counting | `PS2X_IOP_NATIVE=0` keeps the IOP interpreter (`iop_cpu.cpp`) for diagnostics |
| **Audio / SPU2** | Native `libsd` HLE driving a 48 kHz stereo host voice mixer (`ps2xIOP/src/audio/host_mixer.cpp`, `native_libsd.cpp`) with 2×24 ADPCM voices and **full 2-core PS2 reverb** (all 10 `libsd` effect presets) | `iop_spu2.cpp` register emulation is unused by default (`PS2X_SOUND_NATIVE=0` / `shadow` only) |
| **FMVs / Movies** | `libmpeg` HLE decoded on the host via **FFmpeg** (`overrides/sfexa_movie_hle.cpp`), fed directly from CRI's stream ring | `ps2_ipu.cpp` IPU hardware emulation is unused by default (`PS2X_MOVIE_HLE=0` only) |
| **Controller & Rumble** | Host pad HLE (`libdbc` / `libpad2` / `libvib` in `overrides/sfexa_pad_hle.cpp`) backed by **SDL3** with DualShock 4 / DualSense / Xbox rumble; pad IRX modules are not loaded | `iop_sio2.cpp` and recompiled pad IRX modules are unused by default (`PS2X_PAD_HLE=0` only) |
| **Memory Cards & Saves** | Host file-backed HLE (`Stubs/MemoryCard.cpp`) storing native PS2 / PCSX2 folder-format saves (`saves/mc0/BASLUS-21567-*`); `mcman`/`mcserv` are not loaded | Launcher includes a built-in `.ps2` / `.mcd` / `.psu` / folder save importer |
| **Disc / CDVD** | Host HLE file reads directly from the installed game data folder | No optical drive or sector-timing emulation |
| **Savestates** | Cross-renderer savestates (`F5`/`F9`, slots 1–9) | Relies on EE resume entries in generated code |

---

## Summary

- **Default gameplay (`Geo renderer`)**: 0 interpreted EE instructions, 0 interpreted IOP instructions, 0 VU1/VIF1/GIF/GS emulation, 0 SPU2/IPU/SIO2 hardware emulation.
- **Remaining emulator-shaped layers in default runs**: the 32 MiB RDRAM + thin `DMAC`/`INTC`/`SIF`/timer register interface that the game's own code writes to, and `ctx->pc` resume entries kept for savestate support.
- **Optional fallback code kept in the binary**: `paraLLEl-GS` + `VIF1`/`VU1` (for live A/B comparison and edge-case fallback), `iop_spu2.cpp`, `ps2_ipu.cpp`, `iop_sio2.cpp`, `iop_cpu.cpp`, and `GSCpuBackend`.
