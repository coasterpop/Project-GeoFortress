# Project against the N64Recomp model: what is still software (2026-11-11, re-checked 2026-11-12)

N64Recomp's shape: game code recompiled to C and called directly; the OS (libultra) replaced by a host runtime
with one host stack per guest thread; RSP microcode recompiled (RSPRecomp); graphics by a hardware renderer that
reads the game's display lists (RT64); no CPU interpreter, no cycle counting, no hardware register emulation in
the steady state.

"Checked" = read in the code or seen in a run log on 2026-11-11 / 2026-11-12. "Notes" = taken from notes/*.md, not re-read.

| Subsystem | N64Recomp | Here now | Still software / emulator-shaped | Source |
|---|---|---|---|---|
| EE game code | C functions, direct calls | Recompiled C++; no EE interpreter | JAL, J, JALR and JR through a register are direct inline transfers since 2026-11-12 (`callGuest` / `jumpGuest` / `callGuestIndirect` / `jumpGuestIndirect`, notes/native_ee.md); kept by decision for savestates: `ctx->pc` stores (~400k), `in_delay_slot` / `branch_pc` flags, `switch (ctx->pc)` resume entries, loop checkpoints with cycle accounting | Checked |
| EE threads | Host stack per thread, park in place | Same on Win32 fibers (notes/native_ee.md) | Waits with a host completion (CD stream, MPEG picture), exit handlers and savestates unwind; Windows only | Checked |
| EE kernel (threads, semaphores, alarms, INTC/DMAC handlers) | HLE of libultra | HLE (`EeScheduler`, `Kernel/Syscalls`) | Nothing to change in kind; handlers are real guest code, run as invocations | Checked |
| EE clock, timers, VBlank | Host time, VI thread | Host-time EE clock (`PS2X_EE_CYCLE_SCALE=0`); since 2026-11-13 VBlank comes from a host VI thread (`EeScheduler::viLoop`, monitor swap grid) and the IOP runs on a host thread of its own at host time (notes/native_iop_time.md) | EE timers (the game runs T0, T1, T2) and alarms are served from the EE cycle count, which is host time with `PS2X_EE_CYCLE_SCALE=0`; `PS2X_VI_THREAD=0` keeps the old VBlank path. Host waits sleep on OS timers, no spinning | Checked 2026-11-13 (runs iopss1, iopss2, iopfinal) |
| VU0 macro mode (COP2 ops) | n/a (no coprocessor like it) | Translated inline by the recompiler | - | Notes |
| VU0 micro programs (VCALLMS) | RSP microcode is recompiled | Not used by this game | None in the steady state. The ELF has no VCALLMS and one VCALLMSR word at 0x444E4C, past the last mapped function (0x43EF10), i.e. data; generated code contains no `vu0StartMicroProgram` call. The VU0 interpreter is dead code here | Checked 2026-11-12 (ELF scan, generated code) |
| VU1 micro programs | RSP microcode is recompiled | Static recompiler `tools/vu1recomp` (780 images, per pipeline state) | Every image seen so far has a compiled program (`noProgram=0` over 18-19.5M runs). The interpreter still runs a slice when the compiled code exports (2^24 backward jumps), when a run starts in a branch / E-bit state, or with register writes still in flight (`ps2_vu1_core.cpp` run entry); that share is not measured (`PS2X_VU1_STATS=1` counts it). In release builds | Checked 2026-11-12 (code) / Notes |
| VIF1 | RT64 walks display lists | `ps2_vif1_interpreter.cpp` on its own host thread: unpacks VIF packets into VU1 memory, runs MSCNT | A packet walker, not CPU emulation; same role as RT64's list processing. The D1 channel registers around it are emulated | Checked (exists) / Notes |
| GIF / GS | RT64 hardware renderer | Native hardware renderer (typed targets, fixed-function depth/blend, texture cache), default | `GSCpuBackend` is only the placeholder from the `GS` constructor until `PS2Runtime::initialize` swaps in the native backend (`setRasterBackend`), and the fallback for `PS2X_GS_BACKEND=cpu` / no Vulkan: it draws nothing in the steady state. GS local memory is a 4 MiB hand-off buffer for uploads and readbacks; paraLLEl-GS kept as an alternative backend | Checked 2026-11-12 (code) |
| DMAC, INTC, SIF registers | Not emulated | Register-level emulation in `ps2_memory.cpp` drives VIF1 / GIF / SIF | The game's own DMA kicks are the interface, so the registers stay; only the cost matters | Notes |
| IOP sound drivers (libsd, sdrdrv, CRI ADX, SNDF) | (audio microcode recompiled) | Recompiled to C++ (`tools/iop_recomp`), fibers, HLE IOP kernel; since 2026-11-13 on an IOP host thread at host time; generated code has no instruction count, threads switch at kernel calls (a due interrupt takes over there) | None in kind: IOP threads are fibers on the one host thread (same one-runs-at-a-time rule as ultramodern); the SIF protocol is the game's CPU-to-CPU interface | Checked (log: 4 modules bound) |
| IOP pad and memory card modules (sio2man, sio2d, dbcman, ds1o_d, mcman, mcserv) | HLE controller / pak | Not loaded since 2026-11-12: the game's five pad calls are served on the EE side (overrides/sfexa_pad_hle.cpp), the card API by the runtime stubs. `PS2X_PAD_HLE=0` loads the recompiled IRX | Nothing in a default run; the recompiled modules, `iop_sio2.cpp` and the interpreter stay in the build for the switches and the difftest | Checked (IRX ids 1-5 loaded, `[IOP] slice ended` lines) / Notes |
| SIO2 (pad / card bus) | - | `iop_sio2.cpp` hardware emulation under those modules | Not reached in a default run since 2026-11-12 (modules not loaded) | Checked (exists) |
| SPU2 | Audio is PCM from recompiled code to the host device | Since 2026-11-13: `ps2xIOP/src/audio` host voice mixer driven by calls from a native libsd, following the host audio device; the libsd IRX is not loaded | `iop_spu2.cpp` is reached only with `PS2X_SOUND_NATIVE=0` / `shadow` and by older savestates | Checked (shadow: 0 differing samples) |
| CD / files | HLE | HLE file reads from the disc folder | - | Checked (log) |
| Movies | - | Since 2026-11-13: the eight libmpeg entry points CRI Sofdec calls (sceMpegInit/Create/AddCallback/GetPicture/GetPictureRAW8/end/Reset/Delete) are served by a host MPEG decoder (FFmpeg, `overrides/sfexa_movie_hle.cpp`); the elementary stream still comes through CRI's vibuf and DMA ch.4, the NoData callback runs as guest code. The IPU reads idle and takes no writes in this mode | `ps2_ipu.cpp` is reached only with `PS2X_MOVIE_HLE=0` (kept for comparison). DMA ch.4 stays: it is how the game hands over the stream | Checked 2026-11-13 (dump compare: 1535 pictures within 6 levels of the IPU path, mean 0.035; 0.8-0.9 ms per picture vs 9.3 ms) |
| Memory card files | HLE | `Stubs/MemoryCard.cpp` serves files (`[MC]` lines) | None: all 21 `sceMc*` entry points are stubs in config/sfexa.toml, so card file I/O never reaches mcman / mcserv on the IOP. Those two modules are loaded (recompiled) but idle for files | Checked 2026-11-12 (config, run log) |
| Savestates | None | Kept | Needs the resume entries in generated code | Checked |

## Order of work (largest structural gap first)

1. **IOP interpreter out** (done: six IRX recompiled 2026-11-11, then not loaded at all 2026-11-12 with a host pad library; cycle charging and the per-block instruction count under the four sound modules gone 2026-11-13: IOP host thread on the host clock, switches at kernel calls): pad and memory card modules through `tools/iop_recomp` (the tool already takes any
   IRX) or HLE RPC servers straight to SDL input and the card files. Removes `iop_cpu.cpp`, `iop_sio2.cpp` and
   the slice scheduler from the steady state; this is the gate for true vsync named in STATUS.
2. **Direct calls in generated EE code** (done 2026-11-12 for JAL, J, JALR, JR; pc stores kept by decision, savestates resume from them): JAL to a known function becomes `func(rdram, ctx, runtime)` with the
   rewritten-word compare inline; `dispatchGuestBranch` stays for indirect targets. Recompiler emitter change,
   full regenerate, ~45 min runner build. Then drop `ctx->pc` stores that only fed the unwind.
3. **VU1 interpreter out of release** (already in the plan): first measure the interpreted share with
   `PS2X_VU1_STATS=1` (exported / branchState / pipelinesPending), then make the compiled code handle those
   entries. VCALLMS checked 2026-11-12: the game has no VU0 micro programs; the VU0 interpreter can leave the build.
4. **Host voice mixer** (done 2026-11-13, notes/log.md) instead of SPU2 register emulation (notes/native_audio.md layers 1-2), paced by the
   host audio clock.
5. **Movies through an HLE decoder** (done 2026-11-13: libmpeg entry points on FFmpeg, `PS2X_MOVIE_HLE=0` = IPU) instead of IPU emulation (sceMpeg* calls to a host MPEG-2 decoder), since
   the IPU path is in use. `GSCpuBackend` checked 2026-11-12: only a placeholder and fallback, can stay out of
   release once the native backend is the only one.
6. Fiber backend for Linux / Android (ucontext or a small context switch), completion waits in place.

## Where it stands (2026-11-12)

Already in the N64Recomp shape: EE game code (recompiled, direct JAL calls), EE threads (host stack per thread),
EE kernel (HLE), VU0 macro ops (inline), VU1 (ahead-of-time; interpreter only for leftover slices), all IOP drivers
(recompiled, 0 interpreted instructions), graphics (native hardware renderer), CD and memory card files (HLE).

Still emulator-shaped, by size: pc stores / resume entries / loop checkpoints in generated code; DMAC / VIF1 register emulation (kept on
purpose: the game's DMA kicks are its interface).
