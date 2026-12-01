# Native Architecture Audit

Overview of what runs natively in Project Geo-Fortress (`0.7.8 Beta`, default Geo renderer path) versus what remains behind optional fallback switches.

## Target Architecture

- **Recompiled CPU & sound code** — Emotion Engine game code and IOP sound drivers are statically recompiled to C++ with direct calls and zero CPU interpretation in steady state.
- **Native host fibers** — Guest threads run on native host fibers (Win32 fibers on Windows, POSIX `ucontext` on Linux), sleeping on OS timers with no cycle-counting spin loops.
- **Direct Vulkan 1.2+ rendering** — The Geo renderer draws directly from game meshes, skinning, textures, and 2D screen producers with zero VU / VIF / GIF / GS emulation in the default path.
- **Host-native I/O & media** — Audio, FMVs, controller input/rumble, disc reads, and memory cards are served by host-native HLE libraries.

---

## Subsystem Breakdown

| Subsystem | Default Implementation | Optional Fallback / Interface |
| --- | --- | --- |
| **EE Game Code** | Static C++ recompilation for USA (`SLUS-21567`) and Japan (`SLPM-66646`) with inline direct calls (`JAL`, `J`, `JALR`, `JR`) | `ctx->pc` stores, `switch (ctx->pc)` resume entries, and loop checkpoints are kept for savestates (`F5`/`F9`) |
| **EE Threads** | Native host fiber per guest thread and interrupt handler (Win32 fibers on Windows, POSIX `ucontext` on Linux) | Single GameThread scheduler |
| **EE Kernel & Timing** | HLE kernel (`EeScheduler`, `Kernel/Syscalls`), host-clocked EE (`PS2X_EE_CYCLE_SCALE=0`), dedicated VI VBlank thread | EE timers (`T0`–`T2`) and alarms run on host-time EE ticks; `PS2X_VI_THREAD=0` keeps the legacy VBlank path |
| **EE RAM & MMIO** | 32 MiB guest RDRAM + thin MMIO interface (`DMAC`, `INTC`, `SIF`) | Kept as the game's internal ABI for SIF RPCs, CRI video stream, and timers |
| **VU0** | Macro mode (`COP2`) translated inline by the recompiler | No VU0 microprograms (`VCALLMS`) are used by the game |
| **Graphics** | Vulkan 1.2+ Geo renderer (`sfexa_native_list.cpp`, `sfexa_engine_builder.h`, `engine_renderer.cpp`) with `1×–10×` scaling, MSAA, AF, FXAA/SMAA, ultrawide (`16:10`–`32:9`), Mailbox VSync default, and persistent pipeline cache | `paraLLEl-GS` + `VIF1` + `VU1` kept as an optional live fallback (`PS2X_GS_BACKEND=parallel` or in-game menu); `GSCpuBackend` only for `PS2X_GS_BACKEND=cpu` |
| **IOP Sound Drivers** | Recompiled to C++ (`SNDF`, `CRI ADX`, `sdrdrv`) running cooperatively on a host IOP thread at host time | `PS2X_IOP_NATIVE=0` keeps the IOP interpreter (`iop_cpu.cpp`) for diagnostics |
| **Audio / SPU2** | Native `libsd` HLE driving a 48 kHz stereo host voice mixer (`host_mixer.cpp`, `native_libsd.cpp`) with 2×24 ADPCM voices and 2-core PS2 reverb | `iop_spu2.cpp` unused by default (`PS2X_SOUND_NATIVE=0` / `shadow` only) |
| **FMVs / Movies** | `libmpeg` HLE decoded on the host via FFmpeg (`sfexa_movie_hle.cpp`), fed from CRI's stream ring | `ps2_ipu.cpp` unused by default (`PS2X_MOVIE_HLE=0` only) |
| **Controller & Rumble** | Host pad HLE (`libdbc` / `libpad2` / `libvib` in `sfexa_pad_hle.cpp`) backed by SDL3 with rumble | `iop_sio2.cpp` and pad IRX modules unused by default (`PS2X_PAD_HLE=0` only) |
| **Memory Cards & Saves** | Host file-backed HLE (`Stubs/MemoryCard.cpp`) storing folder-format saves (`BASLUS-21567-*`, `BISLPM-66646-*`) | Launcher includes `.ps2` / `.mcd` / `.psu` / folder save import |
| **Disc / CDVD** | Host HLE file reads directly from installed game data | No optical drive or sector-timing emulation |
| **Savestates** | Cross-renderer savestates (`F5`/`F9`, slots 1–9) | Uses EE resume entries in generated code |

---

## Summary

- **Default gameplay** — 0 interpreted EE instructions, 0 interpreted IOP instructions, 0 VU1/VIF1/GIF/GS emulation, and 0 SPU2/IPU/SIO2 hardware emulation.
- **Remaining guest-shaped layers** — 32 MiB RDRAM with thin `DMAC`/`INTC`/`SIF`/timer interfaces and `ctx->pc` resume points for savestates.
- **Optional fallback code** — `paraLLEl-GS` + `VIF1`/`VU1`, `iop_spu2.cpp`, `ps2_ipu.cpp`, `iop_sio2.cpp`, `iop_cpu.cpp`, and `GSCpuBackend`.
