# PS2Recomp patch set

`ps2recomp-upstream-prs.patch` = **66 open upstream PS2Recomp pull requests** (plus the vfprintf commit of
#359) merged on top of the pinned commit `eb8688b2fd191129f103a39543002c005b33409c`
(107 files, +9871 / −1209). Applied automatically by `tools/windows/build.bat` and
`tools/build_runner.sh`, only when the patch file changes.

Verified on Linux/GCC 13: tools, runtime and the full PS2Recomp test suite build; **570/570 tests pass**.
The patch also applies on a CRLF (`core.autocrlf=true`) checkout, as on Windows.
Local edit: PR #353 `StackSizedThread.h` uses `__stdcall` instead of `WINAPI` (it never includes
windows.h, so MSVC failed).

## Our own runtime patch: `sfexa-runtime.patch`
Applied after the PR set. Mostly written by hand; `tools/windows/export_runtime_sections.py <files>` rewrites the
sections of the named files from the tree (later patches reversed, base = pinned commit + PR set; re-export
sfexa-native-ee.patch afterwards). Fixes found on this game (upstream candidates) — details in notes/log.md, run 8:
- **SPU2 AutoDMA input** (`iop_spu2.cpp`, `iop_memory.cpp`): with ADMAS set, DMA data (blocks of 256
  left then 256 right samples) is queued and played one L/R pair per output sample through the core's
  sound data input (MMIX 0x80/0x40, volume BVOL; mirrored into the 0x2000/0x2400 input area with IRQA
  checks). Before, it was written to sound RAM at TSA and never mixed: no movie/BGM audio (CRI ADX),
  and stray writes into sound RAM. The external input (core 0 into core 1) now uses AVOL, not BVOL.
  The data is pulled 256 samples at a time as playback reaches each half of the input area (the
  driver keeps filling its ring after starting the DMA), and a finished SPU2 DMA leaves MADR past the
  data and BCR's block count at 0 like the hardware: libsd's looping block transfer restarts the
  channel without rewriting MADR and expects the next half of its buffer.
- **SPU2 AutoDMA pacing** (`iop_memory.cpp`, `iop_spu2.h`): with ADMAS set, a RAM→SPU2 transfer completes
  after one 48 kHz sample per word instead of at bus speed (CRI ADX starved the IOP).
- **EE thread priority 0 is legal** (`EeScheduler.cpp`): CreateThread / ChangeThreadPriority accept 0..127.
- **ChangeThreadPriority returns the old priority** (`Syscalls/Thread.cpp`), as the EE kernel does
  (CRI ADXM_Lock/Unlock depend on it).
- **libgraph GS stubs build their packets host-side** (`Kernel/Stubs/GS.cpp`): sceGsExecLoadImage,
  sceGsExecStoreImage and sceGsResetGraph staged GIF packets in `guestMalloc` memory, which is title
  RAM; SLUS_215.67 runs its own heap from the end of the ELF there, so every texture upload overwrote
  its heap root and the dirinfo.bin table. They now go to `memory().processGIFPacket(host buffer)`.
- **paraLLEl-GS backend from upstream PR #285** (the GS part only; the PR is a WIP that also rewrites
  VU and IOP code): `cmake/ParallelGS.cmake` fetches Arntzen-Software/parallel-gs (LGPL-3.0-or-later,
  pinned commit, built as its own library) and `gs_parallel_backend.cpp` feeds it raw GIF packets
  (with the GIF path) and register writes; `gs_gl_interop.cpp` shares the scanout image with raylib's
  OpenGL context [removed 2026-11-14, see the native-ee section] (zero-copy; black on our window so far, opt-in with `PS2X_PGS_INTEROP=1`; by default the
  scanout is read back to host memory and presented like the software GS). `PS2X_GS_BACKEND=cpu` at run time keeps the software
  rasterizer (also the fallback if Vulkan/GL interop is unavailable); CMake `-DPS2X_GS_BACKEND=CPU`
  builds without it.
  Also from #285: SetGsCrt programs SMODE1 (LC, CMOD) besides SMODE2 (paraLLEl-GS derives the
  CRTC mode from them; without it every scanout was empty), and the sceGsResetGraph stub writes the
  privileged registers directly instead of an A+D packet with alias addresses 0x41/0x42/0x59.. that
  only the software frontend understood.
  PATH2 packets cut by a VIF1 DIRECT boundary were re-sent under a synthetic tag (the software
  frontend needs whole packets); a GS that keeps GIF path state (paraLLEl-GS, the real GIF) then saw
  an extra tag inside an IMAGE transfer and PATH2 fell out of step for good (title screen black).
  With paraLLEl-GS the continuation now goes out as plain data (`setGifPathsKeepState`).
- **Upstream PR #270 merged by hand** (context differs after the PR set): `dispatchGuestBranch` counts
  unwinds to the scheduler (due checkpoint, J it cannot follow in place, non-local return) instead of
  treating `ctx->pc == entry` as a return. Sofdec's frame fetch recurses through a tail call
  (0x185580 -> 0x186888 -> 0x173000 -> `j 0x185580`); the old test dropped the tail call, the caller ran on
  with its callee's stack frame and returned to 0, and the main thread went dormant at the movie start.
- **Upstream PR #373 merged by hand** (conflicts with #295 in the PR set): PATH2 GIF packets cut across
  DIRECTs. The old code read an IMAGE continuation from the raw qwords after a DIRECT, so the next
  DIRECTHL's VIFcodes became pixels; SLUS_215.67's texture uploads (header DIRECTHL + data DIRECTHL)
  desynced the VIF1 stream until CLUT bytes looked like a VIFcode with the i-bit and VIF1 stalled for
  good (the game has no VIF1 INTC handler). Also brings #373's toSPR chain and empty-chain fixes and tests.
- **Upstream PR #382** (translator part; the test hunk does not apply here): EE `SQRT.S fd, ft` takes the
  radicand from ft, not fs. CRI ADX's coefficient setup (0x134550) does `sqrt.s $f20, $f22` (sqrt 2)
  and `sqrt.s $f0, $f12`; reading fs gave sqrt(f0) / sqrt(f0), predictor coefficients 8553/-4465
  instead of 7400/-3342 (48 kHz), and every ADX stream (music, voices, movies) decoded into clipping.
- **SIO2 + DualShock 2 on the IOP** (`ps2xIOP/src/emulator/core/iop_sio2.*`, `iop_memory.cpp`,
  `iop_emulator.cpp`, `IopHost::readPadInput`): the title's own sio2man/sio2d/Dbc_Manager/ds1o_d run
  unchanged. SIO2 registers 0x1F808200..0x1F808284 (SEND3 command list: port bits 0-1, TX length bits 8-16,
  RX length bits 18-26; PIO FIFOs; CTRL bit 0 start, bits 2/3 FIFO reset strobes; RECV1 0x1100 / 0x1D100 no
  device; ISTAT), IOP DMA channels 11/12 (one DMA block per command), interrupt 17. dmacman HLE now programs
  channels (dmac_request 28, dmac_transfer 32). A DualShock 2 sits on controller port 0 (poll 0x42, config
  0x43, 0x40/0x41/0x44/0x45/0x46/0x47/0x4C/0x4D/0x4F, digital/analog/pressure modes) fed from the runtime's
  PSPadBackend (raylib keyboard/gamepad); port 1 and the memory card slots answer "no device".
- **sifman sceSifSetDmaIntr (ordinal 32)** (`services/iop_rpc.*`, `iop_emulator.cpp`): was a return-0 stub, so
  Dbc_Manager's per-frame pad data DMA to the EE failed ("dbcman: sceSifSetDma faild"). Now the same transfer
  as sceSifSetDma, with the completion callback run as a scheduled IOP guest callback.
- **Keyboard and gamepad together** (`ps2_pad.cpp`): PSPadBackend ignored the keyboard whenever raylib saw
  gamepad 0 (here a "Wireless Controller"); both are merged now.
- **Gamepads through SDL3** (`ps2xRuntime/CMakeLists.txt` FetchContent SDL `release-3.2.10`, static, gamepad
  subsystem only; `ps2_pad_sdl.*`, `ps2_pad.cpp`): raylib/GLFW saw the Bluetooth DualShock 4 but got no data.
  SDL runs on its own thread (background events allowed, hot-plug), first pad = port 0. Sticks, triggers as
  L2/R2 with analog pressure (status bytes 8-19 → DualShock 2 0x79 mode), touchpad click = SELECT. Rumble:
  the DualShock 2 model turns the 0x42 poll's motor bytes (through the 0x4D mapping) into small on/off +
  large 0..255 → `IopHost::setPadRumble` → SDL_RumbleGamepad. raylib's gamepad stays as fallback, the
  keyboard always works. Option `PS2X_ENABLE_SDL_GAMEPAD` (ON).
- **Memory card** (`Kernel/Stubs/MemoryCard.*`, `ps2_call_list.h`): sceMcOpen with only SCE_CREAT (mode
  0x200) creates the file (was opened read-only → -4); sceMcReadFast/sceMcWriteFast handlers (same as
  Read/Write; bound in config/sfexa.toml) — the game saves with them, and its real libmc code went to the
  IOP mcserv, which never saw the HLE-opened file, so sceMcSync waited forever.
- **Upstream PR #342 merged** (top commit ba338f0; #315 is already in the set; its iop_import_tests hunk is
  dropped, the file differs here): IRX images and AllocSysMemory share one first-fit arena 0x10000-0x1F0000.
  Before, sysmem had only 0x120000-0x1F0000 (832 KiB) and the game's SNDF driver could not get its 0x30000
  buffer (largest block 0x27280), so its command 0x100 returned -2, the game skipped mwPlyInitSfdFx and
  Sofdec never initialised its decoder pool (no movies). Failed AllocSysMemory calls are now logged.
- **sceDmaRecvN** (`Kernel/Stubs/DMA.cpp`): normal-mode receive (fromSPR); CRI SFD copies scratchpad results
  with it. **markModified** logs one line per write (was one per word: Sofdec's DMA into data inside the ELF
  segment flooded stdout).
- **Thread syscalls return the thread id** (`Kernel/Syscalls/Thread.cpp`): SuspendThread, ResumeThread,
  (i)WakeupThread and (i)ReleaseWaitThread returned 0 on success; the EE kernel returns the target thread id.
  CRI ADXM (0x13B698, in ADXM_WaitVsync) only wakes its type-6 server thread when ResumeThread returned the
  id, so the Sofdec player server (CRI SVM type 6) never ran and movies stayed in PREP.
- **EE IPU** (`src/lib/ipu/ps2_ipu.*`, `ps2_memory.*`): written from the EE User's Manual ch. 8 and
  ISO/IEC 13818-2 (no PCSX2 code; upstream PR #345 only has IDEC and takes its CSC from PCSX2). All ten
  commands (BCLR, IDEC, BDEC, VDEC, FDEC, SETIQ, SETVQ, CSC, PACK, SETTH), MPEG-1 and MPEG-2 (escapes,
  oddification/mismatch, linear/non-linear quantiser, zigzag/alternate scan, intra VLC table one, frame/
  field DCT), double-precision IDCT, the manual's integer CSC, dither and VQ. IPU_CMD/CTRL/BP/TOP with
  32/64-bit reads (TOP busy below 32 bits), FIFOs 0x10007000/0x10007010, DMA ch.4 normal + source chain and
  ch.3, INT_IPU. A command that runs out of input waits (BUSY) and restarts when ch.4 brings more. The game's
  own libipu/libmpeg now run (config/sfexa.toml entry points instead of the MPEG HLE stubs, whose
  sceMpegCreate wrote another title's fixed addresses into SF EXA code).
- **Sign-tested branches compare 64 bits** (`ps2xRecomp/src/lib/control_flow_emitter.cpp`): BLEZ/BGTZ/BLTZ/BGEZ
  (and the likely/link forms) were emitted as `GPR_S32(...)`, testing bit 31; the R5900 tests bit 63 of the
  register (BEQ/BNE already compare 64 bits). libmpeg's `_sceMpegWaitIpuIdle64` loads IPU_CMD with `ld` and
  branches on its sign (BUSY = bit 63): any FDEC result with bit 31 set read as busy forever. Same fix as the
  closed, unmerged upstream PRs #114/#208.
- **IPU host-decoder mode** (`ps2_memory.h/.cpp`, 2026-11-13): `setIpuHostDecoder(true)` (turned on by
  overrides/sfexa_movie_hle.cpp, which serves libmpeg on FFmpeg) makes every IPU register read 0 (idle) and drops
  IPU writes. A ch.3/ch.4 start no longer pumps the IPU. `pullIpuDmaInput` hands ch.4 qwords to the host decoder.
  Without this the IPU model's pump on IPU_BP reads and IPU_CTRL writes took 10 qwords from ch.4 behind the
  decoder's back. Off by default; `PS2X_MOVIE_HLE=0` keeps the IPU path.
- **IOP interrupts respect CpuSuspendIntr** (`ps2xIOP/src/emulator/iop_emulator.cpp`): DMA-completion handlers,
  SIF DMA callbacks and timer callbacks ran after any IOP instruction even inside a CpuSuspendIntr critical
  section. CRI ADX's SJ chunk lists (IOP side of the movie audio DTX link) were reordered by the libsd transfer
  callback under the thread holding them; every chunk got lost and the movie clock never started. Handlers now
  wait while I_CTRL is off, and the interrupt enable is part of each IOP thread's context (saved/restored when
  the thread changes; enabled for new threads and when idle), as the COP0 status is on hardware. A thread
  with interrupts disabled is not preempted at the end of its slice (only interrupts switch threads on
  hardware); it runs until it enables them or blocks (a 50M-cycle runaway guard logs and preempts).

Env-gated diagnostics in the same patch (off by default):
- `PS2X_IOP_DUMP=1` — IOP threads, semaphores (signal/take/block counters, last caller) and event
  flags every 5 s; the same dump is always printed on `[IOP:rpc-stuck]`.
- FPS counter (on by default; F3 toggles; `PS2X_SHOW_FPS=0` starts hidden): `game` = GS display buffer flips
  per second (DISPFB1/2 changes), `vsync` = emulated vertical blanks per second, `host` = window refreshes;
  `[run:fps]` in the log every 5 s.
- `PS2X_RUN_TICK=1` — `[run:tick]` EE position every 120 host frames in any build, plus `[run:ee]`
  thread list and SLUS_215.67-specific CRI state words (`[run:dvci]`, `[run:adxsj]`, `[run:sifh]`).
- `[sfexa:sceCdRead]`, `[sfexa:sceCdCallback]`, `[sfexa:cdCallback] skipped` lines on stderr.
- `PS2X_FRAME_DUMP=C:/sfexa/frames` — saves the presented frame (before the debug UI) every 300 host
  frames as PNG and prints its non-black pixel count; `[run:present]` logs display-source changes.
- `PS2X_GS_STATS=1` — every 2 s: GS register writes, draws per FBP/prim type/texturing, written pixels
  per FBP (black or not), image transfers per DBP.
- `PS2X_PC_PROFILE=1` — samples the running EE pc/ra once per host frame; top 30 every 10 s.
- `PS2X_PEEK=493a00:40,*45120c+10:20` — dumps EE words every 120 host frames (`*addr` = through the
  pointer stored at addr, `+off` and `:len` in hex).
- `PS2X_HOST_PROF=1|lines|callers` — samples the host IP of the EE thread every 1 ms and prints the hottest
  runtime functions every 10 s (the runtime library is built with /Zi, the runner links a PDB).
- `[ee:dormant-at-0]` (always on, stderr) — an EE thread that branches to address 0 outside an interrupt
  invocation (null function pointer, clobbered `$ra`) used to go dormant silently; now logs the branch
  source, ra/sp, code addresses found on its stack and the last 64 control transfers (calls, scheduler entries/exits).
- `PS2X_WATCH=4d9d20` (or `4d9d20=6e6d0008` to arm once the word holds that value) — x86 hardware write
  breakpoint on that EE word in every host thread (`Kernel/DebugWatch.cpp`, Windows); the first 40
  writes print the new value, host RIP and EE pc/ra on stderr.
  `@N` arms after N seconds; `~V` (e.g. `PS2X_WATCH=1ff7c70@22~0`) reports only writes that leave value V, once per writing host instruction (stays armed).
- With `PS2X_GS_STATS=1` also: DMA starts per channel/CHCR (`dma.<chan>.chcr=`), VIF1 opcodes (`vif1.op=`),
  GIF packets/bytes per path, and `[sfexa:vif1-ibit]` (first 8 VIFcodes with the interrupt bit, with context).
- `PS2X_PAD_SCRIPT="20=left;22=cross"` — press pad buttons at given seconds after the first pad read
  (200 ms each; select l3 r3 start up right down left l2 r2 l1 r1 triangle circle cross square), `[pad:script]`.
- `PS2X_RAM_DUMP=C:/sfexa/ee.bin@90` — writes all 32 MiB of EE RAM once, N seconds after start (diff it
  against `tools/pine.py save 0 2000000 pcsx2.bin`).
- `PS2X_VIF1_THREAD=0` — keep VIF1/VU1/PATH1-2 GIF on the EE thread. By default (since run 26) they run on their own host thread, in parallel with the EE (run 25).
- `[run:fps]` also prints `game5`/`vsync5` (averages over the 5 s interval) and `eeframes` = sceGsSyncPath(0)
  calls per second (SLUS_215.67 calls it 3 times per frame: 90 = 30 fps).
- `PS2X_HOST_PROF=owncallers` — like `callers`, but the 4 callers shown are the nearest frames inside the
  runner (skips ntdll/C runtime: shows who waits). `PS2X_HOST_PROF_VIF1=1|lines|callers|owncallers` samples
  the VIF1/VU1 thread instead (`[host:prof:vif1]`).
- With `PS2X_GS_STATS=1` also `vif1wait:<r|w>:<address>` = host us the EE waited for the VIF1 thread per register.
  The stats themselves cost ~15% of the VIF1 thread: leave them off when measuring speed.
- `PS2X_CONTROL=C:/sfexa/ctl` — live control for tools (`tools/windows/ctl.ps1`): lines in `pad.txt`
  (`cross`, `start+cross 300`, `ldown 3000` = left stick down for 3 s, `wait 500`) are pressed in order;
  creating `shot.req` saves the next frame as `shot.png` (`PS2X_CONTROL_SHOT_WIDTH`, default 320 px).
- `PS2X_FRAME_DUMP_EVERY=<host frames>` — interval of `PS2X_FRAME_DUMP` (default 300).
- `PS2X_PGS_FRAME_CONTEXTS=<n>` — Vulkan frame contexts of paraLLEl-GS (default 4; was 2, which made the
  VIF1/GS thread wait for the GPU on every other submit). `PS2X_PGS_READBACK_SYNC=1` — present the current
  scanout (waits for the GPU); by default the frame copied one present earlier is shown (two readback slots,
  the copy waits outside the GS lock).
- GS thread (default since run 29; `PS2X_GS_THREAD=0` keeps it inline): GIF packets from the VIF1 thread and
  the EE are copied into a queue (16 MB cap) and processed in order on their own host thread; every other GS
  entry point waits for the queue first. The presentation frame is latched there too, once per emulated
  VBlank (queued by the EE scheduler), so the window never waits for GS or VIF1 work.
- Window pacing `PS2X_PRESENT_PACING`: default = vsync with the monitor (the window refreshes at the monitor
  rate and shows the newest latched frame); `1` = once per emulated VBlank (run 28; uneven when the EE
  stalls); `0` = raylib's 60 fps timer. `[run:fps]` `missed` = emulated ticks the window skipped (VBlank
  pacing), `presents` = window frames, `host` = window frames per second, `hostms(rest/upload/draw/swap)` =
  window loop time per step over the interval.
- `[run:host-hitch]` / `[gs:present-hitch]` (stderr, always on) — a host frame or GS present that took more
  than 50 ms, split by step (upload/draw/swap, flush/sync/present).
- VU1 compiled code (tools/vu1recomp): the runtime enters it only with every register write landed;
  `VU1RECOMP_ALL_STALLS=1` (generation time) keeps every interlock check, `VU1RECOMP_VECTOR=0` computes FMACs
  lane by lane instead of SSE/AVX.
- `PS2X_MC_ROOT=C:/sfexa/memcards` — memory card slot 1/2 folders (`mc0`/`mc1`) outside the disc folder.
- `PS2X_SIO2_LOG=1` — every SIO2 transfer (port, command word, TX/RX bytes, PIO/DMA state), dmacman calls,
  and `[pad:input]` lines (gamepad 0 name, every host button change).

## Recompiled IOP sound drivers: `sfexa-iop-native.patch` (2026-11-05)
Applied after `sfexa-runtime.patch` (and independent of `sfexa-gs-workload.patch`). Written by
`tools/windows/export_iop_native_patch.py`, which rebuilds the base (pinned commit + the PR set + sfexa-runtime) in a
temporary worktree and diffs the listed files against it.
- `ps2xIOP/src/native`: host side for the IRX modules recompiled by `tools/iop_recomp` (fibers per activation,
  imports through the HLE dispatcher, slice preemption at labels, savestate load drops parked fibers). The module
  sources are generated at build time into `ps2xIOP/src/native/generated` (disc-derived, never committed); without
  them `iop_native_none.cpp` builds the interpreter-only runtime. Native is the default; `PS2X_IOP_NATIVE=0` runs
  the disc IRX in the interpreter.
- IOP HLE kernel: threads are FIFO within a priority (a running thread is never preempted by an equal-priority
  one; RotateThreadReadyQueue requeues at the back). Fixes the CRI right-channel click (notes/log.md, 2026-11-05).
  `PS2X_IOP_FIFO=0` restores the old lowest-id order for A/B.
- `ps2x/iop/iop_trace.h` and SIF/RPC trace lines: the ordered `PS2X_CRI_TRACE=<file>` trace (off by default).
- 2026-11-11: the pad and memory card IRX are recompiled too (all ten disc modules). `[IOP:interp]` log lines count
  instructions the interpreter still runs (none in normal play). A savestate load binds the restored modules to
  their recompiled code by name and size (before, a state loaded at start ran the whole IOP interpreted).
- 2026-11-13: `ps2xIOP/src/audio` - `HostMixer` (voices, reverb, input streams by function calls) and `NativeLibSd`
  (the disc libsd's exports on it). `dispatchImport` sends "libsd" imports there when no libsd IRX is resolved;
  `Sound_Device_Library` is not loaded. `PS2X_SOUND_NATIVE=0` = disc libsd + SPU2 model, `shadow` = both with a
  sample comparison in `advanceSpu`. The native state is appended to the "iop" savestate section. The mixer follows
  the audio device queue (`IopHost::audioQueuedFrames`, `PS2AudioBackend::queuedPcmFrames`; `PS2X_SOUND_CLOCK_LOG=1`).
- 2026-11-13: IOP on a host thread at host time (notes/native_iop_time.md): `IopSubsystem` (host thread, entry
  lock, pause / resume for savestates), `IopEmulator::runHost` / `runHostPass` / `noteVblank`, no cycle charge in
  `accountNative`, vblank imports on the EE VBlank phase (`iop_vblank`), IOP -> EE SIF commands posted to the EE
  thread (`ps2_iop_host.cpp`). The EE side (VI thread, `EeEventType::HostTask`, `advanceIopEeCycles`, savestate
  pause) is in sfexa-native-ee.patch. `PS2X_IOP_THREAD=0` / `PS2X_VI_THREAD=0` = old EE-cycle paths.
- Debug probes: `IOP_RECOMP_PROBES="cri:a8bc,..."` at recompile time; normal builds have none.

## In-game settings menu: `sfexa-host-menu.patch` (2026-11-07)
Applied last (after sfexa-iop-native). Host menu of the runner window, R1+Select / F1 (`ps2_host_menu.cpp/.h`), the
pad gate in `ps2_pad.cpp`, the live anti_blur flag (`runtime/gs/gs_scanout_options.h`, used by
`gs_parallel_backend.cpp` and `gs_native_backend.cpp`) and the settings file read at the start of
`PS2Runtime::initialize`. Regenerate with `tools/windows/export_host_menu_patch.py` (its EDITS list holds every
edit of an existing file as exact before/after text; `export_gs_workload_patch.py` undoes them for the whole files it
takes). Details: notes/log.md, 2026-11-07.
Later the same day: Aspect 4:3 / 16:9 (`PS2X_ASPECT`, expanded at start into the side-expansion knobs), the
"Native resolution" label for S, and anisotropic filtering off/4x/8x/16x (live; `g_ps2xGsAniso` in
`gs_scanout_options.h`, pushed in draw push bits 8-12 by `gs_native_backend.cpp`; the shader side is in
`sfexa-gs-workload.patch`, draw.hlsl `sampleTexture`).
Post anti-aliasing off / FXAA / SMAA 1x (`PS2X_POST_AA`, live, any GS backend): `ps2_post_aa.cpp/.h` runs on the
presented frame through rlgl on the window's GL 3.3, hooked in `ps2_runtime.cpp` right before `BeginDrawing`.
SMAA is vendored under `src/lib/third_party/smaa/` (iryoku/smaa, MIT; AreaTex.h, SearchTex.h, LICENSE.txt and
`smaa_glsl.inc` = SMAA.hlsl as a string, written by `tools/windows/gen_smaa_glsl.py`).

## Why these PRs
Most of them are small, test-backed correctness fixes by other people porting their own games:
- **Directly fixing our blockers**: #354 sceCdCallback (blocker 7, CRI ADXF read never completes),
  #355 IRX from IOP RAM (blocker 4), #304 delay slot past a function's end (blocker 3), #359 vfprintf
  (`vfprintf error: Invalid file handle` spam).
- **EE FPU / VU0 accuracy** (non-IEEE PS2 floats): #316, #317, #318, #319, #320, #321, #322, #357, #292,
  #293, #310, #312, #291.
- **Interrupts, DMA, VIF, GIF**: #294–#303, #343, #350, #372, #327, #328, #332.
- **GS / libgraph**: #311, #331, #333, #334, #336, #340, #344, #364, #366.
- **IOP**: #290, #307, #308 (SPU2 emulation — the game's own LIBSD.IRX produces sound), #315, #325, #337,
  #338, #339, #346, #349, #356, #289.
- **Recompiler / runtime control flow**: #323, #330, #347, #348, #352, #353, #368, #369, #371.

## Included
| PR | Author | Title |
|---|---|---|
| [#289](https://github.com/ran-j/PS2Recomp/pull/289) | Peter J De Sousa | ps2xIOP: forward a pending load into LWL/LWR |
| [#290](https://github.com/ran-j/PS2Recomp/pull/290) | Peter J De Sousa | ps2xIOP: warn when a guest call runs out of budget, allow raising it |
| [#291](https://github.com/ran-j/PS2Recomp/pull/291) | Peter J De Sousa | Fix the lane order of eight MMI permutation instructions |
| [#292](https://github.com/ran-j/PS2Recomp/pull/292) | Peter J De Sousa | Set VU0 macro-mode MAC flags and keep VF0 constant |
| [#293](https://github.com/ran-j/PS2Recomp/pull/293) | Peter J De Sousa | Fix the VU0 macro VCLIP judgement bits and compare against \|w\| |
| [#294](https://github.com/ran-j/PS2Recomp/pull/294) | Peter J De Sousa | Read VIF1 registers from the VIF state |
| [#295](https://github.com/ran-j/PS2Recomp/pull/295) | Peter J De Sousa | Raise INTC VIF1 and stall VIF1 on the VIFcode interrupt bit |
| [#296](https://github.com/ran-j/PS2Recomp/pull/296) | Peter J De Sousa | Latch INTC/DMAC causes raised while masked |
| [#297](https://github.com/ran-j/PS2Recomp/pull/297) | Peter J De Sousa | Raise the DMA chain tag limit and warn when it is hit |
| [#298](https://github.com/ran-j/PS2Recomp/pull/298) | Peter J De Sousa | Allocate interrupt/callback stacks below the ELF instead of from game RAM |
| [#299](https://github.com/ran-j/PS2Recomp/pull/299) | Peter J De Sousa | Drain GIF arbiter packets in submission order |
| [#300](https://github.com/ran-j/PS2Recomp/pull/300) | Peter J De Sousa | Fix VIF UNPACK V4-5 channel scaling and V2 z/w lanes |
| [#301](https://github.com/ran-j/PS2Recomp/pull/301) | Peter J De Sousa | Treat GIF tags with FLG=3 as IMAGE |
| [#302](https://github.com/ran-j/PS2Recomp/pull/302) | Peter J De Sousa | Hold interrupts while the guest has them disabled |
| [#303](https://github.com/ran-j/PS2Recomp/pull/303) | Peter J De Sousa | Route all four VU memories through the special-address path |
| [#304](https://github.com/ran-j/PS2Recomp/pull/304) | Peter J De Sousa | Decode a delay slot that lies past the function's end |
| [#305](https://github.com/ran-j/PS2Recomp/pull/305) | Peter J De Sousa | VU: don't hide a VI write in a taken branch's delay slot from the target |
| [#306](https://github.com/ran-j/PS2Recomp/pull/306) | Peter J De Sousa | VU1: skip commitReadyPipelines until the next entry is due |
| [#307](https://github.com/ran-j/PS2Recomp/pull/307) | Peter J De Sousa | ps2xIOP: keep IOP time from falling behind the host clock |
| [#308](https://github.com/ran-j/PS2Recomp/pull/308) | Peter J De Sousa | ps2xIOP: emulate the SPU2 so a game's own LIBSD.IRX produces sound |
| [#310](https://github.com/ran-j/PS2Recomp/pull/310) | Yan Moura | Fix VU0 macro LQI/LQD/SQI/SQD/ILWR/ISWR field decoding and memory target |
| [#311](https://github.com/ran-j/PS2Recomp/pull/311) | Yan Moura | Write SDK sceGsLoadImage/sceGsStoreImage packets in sceGsSetDef*Image |
| [#312](https://github.com/ran-j/PS2Recomp/pull/312) | Yan Moura | Fix VU1 EFU sub-opcode numbering (ERSQRT/ESIN/EATAN/EEXP) |
| [#315](https://github.com/ran-j/PS2Recomp/pull/315) | Gustavo Cruz | Reuse freed IOP heap blocks (first fit) |
| [#316](https://github.com/ran-j/PS2Recomp/pull/316) | abilliontokens | fix(runtime): truncate and saturate FPU CVT.W.S like the EE FPU |
| [#317](https://github.com/ran-j/PS2Recomp/pull/317) | abilliontokens | fix(recomp): give VU0 DIV/SQRT/RSQRT the hardware FDIV-unit rules |
| [#318](https://github.com/ran-j/PS2Recomp/pull/318) | abilliontokens | fix(recomp): saturate VU0 macro-mode VFTOI conversions by sign |
| [#319](https://github.com/ran-j/PS2Recomp/pull/319) | abilliontokens | fix(recomp): mask the low four address bits of quadword accesses |
| [#320](https://github.com/ran-j/PS2Recomp/pull/320) | abilliontokens | fix(runtime): keep VU0 vf0 hardwired to (0, 0, 0, 1) |
| [#321](https://github.com/ran-j/PS2Recomp/pull/321) | abilliontokens | fix(recomp): order PS2 floats as sign-magnitude for compares, MIN/MAX and VU MAX/MINI |
| [#322](https://github.com/ran-j/PS2Recomp/pull/322) | abilliontokens | fix(recomp): give the MMI HI/LO family both pipelines' registers |
| [#323](https://github.com/ran-j/PS2Recomp/pull/323) | abilliontokens | fix(recomp): dispatch jumps that leave a function instead of tail-calling |
| [#324](https://github.com/ran-j/PS2Recomp/pull/324) | abilliontokens | fix(runtime): remove per-title hardcoded guest addresses from the IPU stubs |
| [#327](https://github.com/ran-j/PS2Recomp/pull/327) | abilliontokens | fix(runtime): size a VIF packet builder's DMA tag once, at terminate |
| [#328](https://github.com/ran-j/PS2Recomp/pull/328) | abilliontokens | perf(runtime): flush EE timers and IOP service in 4096-cycle quanta |
| [#329](https://github.com/ran-j/PS2Recomp/pull/329) | abilliontokens | fix(runtime): progress libpad request and connect states frame by frame |
| [#330](https://github.com/ran-j/PS2Recomp/pull/330) | abilliontokens | fix(runtime): require function starts for runtime-initiated guest entries |
| [#331](https://github.com/ran-j/PS2Recomp/pull/331) | abilliontokens | fix(runtime): read GS stub trailing arguments from t0-t2 per the EE ABI |
| [#332](https://github.com/ran-j/PS2Recomp/pull/332) | abilliontokens | fix(runtime): cap VBlank pacing debt so a slow phase is not repaid above real time |
| [#333](https://github.com/ran-j/PS2Recomp/pull/333) | abilliontokens | fix(runtime): implement sceGsSetDefClear like libgraph |
| [#334](https://github.com/ran-j/PS2Recomp/pull/334) | abilliontokens | fix(runtime): send sceGsPutDrawEnv's GIFtag packet on GIF DMA like libgraph |
| [#336](https://github.com/ran-j/PS2Recomp/pull/336) | abilliontokens | fix(runtime): lay out sceGsSetDefDBuff, sceGsSetDefDispEnv and sceGszbufaddr like libgraph |
| [#337](https://github.com/ran-j/PS2Recomp/pull/337) | abilliontokens | fix(runtime): give IOP-side SIF RPC servers a handle, not an EE descriptor in title RAM |
| [#338](https://github.com/ran-j/PS2Recomp/pull/338) | abilliontokens | fix(ps2xIOP): run RPC servers on their sceSifRpcLoop thread under the IOP scheduler |
| [#339](https://github.com/ran-j/PS2Recomp/pull/339) | abilliontokens | fix(runtime): deliver EE sceSifSendCmd to the IOP and implement SIF_CMD_SET_SREG |
| [#340](https://github.com/ran-j/PS2Recomp/pull/340) | abilliontokens | fix(runtime): sample TEX1 mip levels at the GS level of detail |
| [#343](https://github.com/ran-j/PS2Recomp/pull/343) | abilliontokens | fix(runtime): deliver DMAC completions after 8/16/64/128-bit stores too |
| [#344](https://github.com/ran-j/PS2Recomp/pull/344) | abilliontokens | fix(runtime): present interlaced FRAME-mode fields at half height and FIELD-mode buffers whole |
| [#346](https://github.com/ran-j/PS2Recomp/pull/346) | abilliontokens | fix(ps2xIOP): block AllocateFpl on an empty pool until FreeFpl or DeleteFpl |
| [#347](https://github.com/ran-j/PS2Recomp/pull/347) | abilliontokens | fix(runtime): keep kernel records out of title RAM |
| [#348](https://github.com/ran-j/PS2Recomp/pull/348) | abilliontokens | fix(runtime): follow J/JAL the guest rewrites at dispatched sites |
| [#349](https://github.com/ran-j/PS2Recomp/pull/349) | abilliontokens | fix(ps2xIOP): reject AllocSysMemory requests that wrap past 4 GiB |
| [#350](https://github.com/ran-j/PS2Recomp/pull/350) | abilliontokens | fix(runtime): store the GS download on a VIF1 DMA with CHCR.DIR=0 |
| [#352](https://github.com/ran-j/PS2Recomp/pull/352) | u0rhs | ps2xRecomp: chunk generated function-table initializer |
| [#353](https://github.com/ran-j/PS2Recomp/pull/353) | u0rhs | ps2xRuntime: give GameThread an explicit stack size |
| [#354](https://github.com/ran-j/PS2Recomp/pull/354) | lfsayrn | Implement sceCdCallback |
| [#355](https://github.com/ran-j/PS2Recomp/pull/355) | lfsayrn | Load IRX module buffers from IOP RAM |
| [#356](https://github.com/ran-j/PS2Recomp/pull/356) | lfsayrn | Implement sceSifSearchModuleByName against loaded IOP modules |
| [#357](https://github.com/ran-j/PS2Recomp/pull/357) | Kieran Williames | Keep zero results of ADD.S/SUB.S/MUL.S on the fast path |
| [#363](https://github.com/ran-j/PS2Recomp/pull/363) | Daniel Freitas | Fix sceVu0MulMatrix operand order to match libvu0 |
| [#364](https://github.com/ran-j/PS2Recomp/pull/364) | Daniel Freitas | Apply the top-left fill rule to GS CPU triangle rasterization |
| [#366](https://github.com/ran-j/PS2Recomp/pull/366) | Daniel Freitas | Keep the sub-pixel part of XYZ and XYOFFSET for GS sprites and points |
| [#368](https://github.com/ran-j/PS2Recomp/pull/368) | Daniel Freitas | Never start a function at a delay slot named by a data pointer table |
| [#369](https://github.com/ran-j/PS2Recomp/pull/369) | lfsayrn | Advance COP0 Count with the EE cycle clock |
| [#371](https://github.com/ran-j/PS2Recomp/pull/371) | lfsayrn | Skip heuristic function starts that land in a delay slot |
| [#372](https://github.com/ran-j/PS2Recomp/pull/372) | Pablo | Implement DMAC MFIFO (fromSPR ring + VIF1/GIF drain) and D_ENABLER readback |
| #359 (commit 8f0d5a7 only) | David Alen | Format vfprintf into guest newlib string FILEs and read va_list as doubleword slots |

## Excluded, and why
| PR | Reason |
|---|---|
| #314 | Perf fast path for VIF UNPACK bypasses the V2/V4-5 fixes of #300 (2 tests fail together). |
| #341 | Perf: resume stalled VIF1 stream in place; breaks the VIF1 stall semantics of #295 (test fails). |
| #313 | Overlaps #297 (long DMA chains) — conflicting edits of the same code. |
| #367, #373 | Overlap #295 (VIF interrupt bit / stalls) — conflicting edits. |
| #375 | Variant of #344 (interlaced FRAME-mode presentation). |
| #377 | Built on another branch; overlaps #366 (sprite sub-pixel). |
| #335, #378 | Overlap #334/#336 and #327 (same GS packet / terminate QWC fixes). |
| #326, #266, #342 | Real conflicts in ps2xIOP (ioman host files, WaitSema, sysmem arena); not needed yet. |
| #359 (rest) | Stacked on other branches (IOP arena, SearchModuleByAddress) that conflict with #315/#356. |

## Regenerating
```
cd PS2Recomp
git fetch origin '+refs/pull/*/head:refs/remotes/pr/*'
git checkout -B sfexa eb8688b
# merge the PRs listed above in ascending order; for conflicts where both sides only insert
# code at the same place, keep both insertions (ours, then theirs); skip real conflicts
git cherry-pick 8f0d5a7
git diff --binary eb8688b HEAD > ../Project-GeoFortress/patches/ps2recomp-upstream-prs.patch
```
Re-run the PS2Recomp test suite (`out/build/ps2xTest/ps2x_tests`, from the repo root) after regenerating.
When PRs land upstream, bump the pinned commit and drop them from the set.

## Current graphics packaging (2026-10-28)

Sfexa-runtime.patch is the consolidated diff after the pinned upstream PR
set. It includes runtime fixes, video-mode display, native packed scanout,
viewport metadata transport and diagnostics. No old HUD/projection overrides,
point/sharp switches or ordered2x2 detail rendering are installed.

Sfexa-side-gs.patch is the sole paraLLEl-GS patch, against its pinned vendor
commit. It contains the current private surfaces, raster/copy/feedback handling,
menu wave, Warning and illumination passes. install_current_gs.py checks the
complete patch or its reverse and reconfigures CMake to regenerate the actual
transfer-tail translation unit. No sequence of historical installers is needed.

Since 2026-10-31 it also holds the VU1 and recompiler changes of the former
sfexa-vu1.patch; there is no separate VU1 install step.

## Native EE threads: `sfexa-native-ee.patch` (2026-11-11)
Applied last (after `sfexa-host-menu.patch`). Written by `tools/windows/export_native_ee_patch.py`: base = pinned
commit + the five patches above in a temporary worktree, the listed files diffed against it, `git apply --check`
on the result. Hunks with the VIF1 per-op profiler counter rename are left out (tree-only drift, not this work).
- `EeScheduler.cpp`, `ee_scheduler.h`: every guest thread and handler invocation on its own host stack (Win32
  fibers) by default; blocking kernel calls, thread switches and `invokeCurrent` park in place; a thread that ends
  or a savestate request unwinds parked stacks on their own fiber. `PS2X_EE_FIBERS=0` (environment) = the old
  unwinding dispatcher; CMake `PS2X_EE_UNWIND_RUNTIME=ON` builds without native threads.
- `ps2_runtime.cpp` (`dispatchGuestBranch`): a callee that left through another function continues in place.
- `ps2_savestate.cpp`: `unwindHostStacksForState` before a save or a load.
- `Syscalls/Thread.cpp`, `Interrupt.cpp`, `RPC.cpp`, `System.cpp`: call sites end right after the parking call.
- 2026-11-12, direct calls: `ps2xRecomp/src/lib/control_flow_emitter.cpp` emits `runtime->callGuest(...)` for a JAL
  (inline `PS2Runtime::callGuest` in `ps2_runtime.h`, `finishGuestCall` / `guestCallCheckpoint` in
  `ps2_runtime.cpp`); `ps2xRecomp/CMakeLists.txt` adds the ps2xIOP include path the tool needs to build. The
  generated code must be regenerated with this recompiler (old generated code still builds and runs).
- `[ee:dormant-at-0]` is printed for real threads only (thread -1 logged ~60 lines a second).
Model, rules and what is left: notes/native_ee.md.

### 2026-11-14: one Vulkan output path (notes/vk_output.md)
- sfexa-native-ee.patch also carries the window output rewrite, as whole-file diffs against the five patches
  before it (it deletes files those patches add): SDL3 owns the window and input (`ps2_host_window.*`); the GS
  frame goes to the swapchain on the shared `rhi::hostVulkanDevice()` (`sfexa_vk_present.*`, shaders
  `present.hlsl`, `smaa.hlsl`); ImGui draws through imgui_impl_vulkan. Removed: raylib window and rlgl,
  `gs_gl_interop.*`, `gs_native_gl.*`, `ps2_post_aa.cpp` (GLSL), `sfexa_present_capture.h`, `sfexa_pic_trace.h`,
  `smaa_glsl.inc`, rlImGui, `/FORCE:MULTIPLE`, the host present pacer and its knobs (`PS2X_PRESENT_PACING`,
  `PS2X_PRESENT_TRACE`, `PS2X_HOST_HZ_MAX`, `PS2X_VK_*`, `PS2X_LATCH_WAIT_US`, `PS2X_PGS_INTEROP`). paraLLEl-GS keeps
  its own Granite device (`gs_parallel_device.*`) and hands CPU pixels to the window. raylib stays for audio only;
  SDL3 is built without its Render, GPU and Camera subsystems (its D3D math clashed with raylib's rcore).
- The exporter now skips a profiler-rename hunk only when the rename is on a changed line (it used to drop any
  hunk with the name in its context, which lost a ps2_runtime.cpp hunk).

### 2026-11-12: host pad library
- sfexa-iop-native.patch also carries `IopHost::hostServesModule` (iop_host.h), its adapter
  (ps2_iop_host.cpp/.h) and the skip in `IopEmulator::loadModuleBuffer`; sfexa-native-ee.patch carries
  `PS2Runtime::setHostServedIopModules` (ps2_runtime.h) and the inline `jumpGuest` / `callGuestIndirect` /
  `jumpGuestIndirect`. The game side is overrides/sfexa_pad_hle.cpp (`PS2X_PAD_HLE=0` = IRX path).

## `sfexa-host-io.patch` (PATCH17)
- `src/main.cpp`: `sfexaHostLogDrain()` before each `std::_Exit` (the runner's stdout / stderr go through a pipe and a
  writer thread, `overrides/sfexa_host_log.cpp`; `PS2X_SYNC_LOG=1` writes directly).
- `src/lib/Kernel/EeScheduler.cpp`: `g_sfexaEePacingUs`, the EE thread's pacing waits, read by `[60fps:cross]`.

## `sfexa-engine-only.patch` (PATCH18)
Applied last. Written by diffing the live tree against pinned commit + patches 1-17 in a temporary worktree (files
build.bat stages from the project - generated code, `sfexa_native_vu1.hlsli`, `mesh_shader_sets.py`, the IOP
generated code - excluded); a second worktree with patch 18 applied must match the live tree.
- Deletes the native GS front end: `src/lib/gs/native/gs_native_backend.cpp/.h` and the shaders only it used
  (`draw`, `hwdepth`, `msaa`, `transfer`, `scanout`, `target`, `texcache`, `glow`, `common.hlsli`); `NativeGs.cmake`
  builds the engine renderer and the window output's shaders only; `ParallelGS.cmake` no longer defines
  `PS2X_GS_NATIVE`.
- `ps2_runtime.cpp`: the engine renderer for any `PS2X_GS_BACKEND` but `parallel` / `cpu`; `hostDrawDeviceAvailable`
  removed. Host menu: Renderer engine / paraLLEl-GS; no `PS2X_GSN_TARGETS`. Perf overlay backends Engine / Parallel /
  Software.
- `gs_workload_replay.cpp`: paraLLEl-GS replay only (native comparison options removed).
- Engine renderer edits of 2026-11-20 (`engine_renderer.cpp`, `engine.hlsl`, `engine_frame.h`, `rhi.h`,
  `rhi_vulkan.cpp`): bind arguments instead of sampler words, typed targets.


## `sfexa-no-emulation.patch` (PATCH19)
Applied last, written and round-trip checked like PATCH18 (pinned commit + patches 1-19 = live tree).
- `ee_scheduler.h` / `EeScheduler.cpp`: game deadlines on the EE clock (`setGameDeadlineHandler`,
  `scheduleGameDeadline`, `cancelGameDeadline`, event type `GameDeadline`): the libkernel alarms of the timer
  override run on them.
- `ps2_runtime.cpp` / `EeScheduler.cpp`: `g_sfexaEngineOutput` (set when the engine renderer is the backend): no GS
  thread, no presentation latch request and no CSR field toggle at VBlank, the host loop shows the engine's frames
  only.
- Emulation census observers (null unless `PS2X_EMU_CENSUS=1` installs them): EE syscalls, scheduler interrupts,
  EE IO register reads / writes (`ps2_memory.cpp`), IOP kernel imports (`iop_emulator.cpp`,
  `iop_native_bridge.inl`), IOP hardware accesses (`iop_memory.cpp`).

## `sfexa-render-opt.patch` (PATCH20)
Applied last, written and round-trip checked like PATCH19 (pinned commit + patches 1-20 = live tree).
- `engine.hlsl` / `engine_renderer.cpp` (`ropOf`, `factorInAlpha`): blends with target factor one or zero use fixed
  factors; draws that write no alpha carry the target factor in output 0's alpha (`kFactorInAlpha`, blend
  `SrcAlpha`). Only the remaining ones use dual-source blending, which runs at half rate.
- One-pass rectangle sets (`sumRects`, `EngineSumVS` / `EngineSumPS`): a draw of 2..4 axis-aligned rectangles with
  an op-add blend that composes without an intermediate clamp is drawn as one pass over its bounding box. The CPU
  sends the rectangles as rows after the frame's vertices (storage buffer 0). There is one pipeline per draw-flags
  value (specialization constant 1), so the shader keeps only the steps the draw uses. `PS2X_GSN_SUM=0` turns the
  sets off (A / B). `PS2X_GSN_SUMCHECK=n` draws the n-th set from frame 3000 both ways and prints the per-pixel
  difference (`[engine:sumcheck]`).
- `PS2X_GSN_GPUTIME`: 1 = frame total, 2 = sections (scopes, table passes, copies, output, clears), 3 = also one
  section per draw with its state (this serializes the GPU, so use it for relative costs only). `rhi_vulkan.cpp`
  accepts 1..3 and passes fragment specialization constants 0 and 1.
- `PS2X_GSN_DUMPDRAW=i,j`: the listed draws' state, texture and vertices at frame 3000.
- `engine_frame.h`: `Stats::sumDraws` (the "one-pass rectangle sets" count in the `[engine] frames` line).

## `sfexa-engine-pacing.patch` (PATCH21)
Applied last; diff of the four files against the tree after patches 1-20 (reverse-checked on the live tree).
- `ps2_runtime.cpp`: with the engine renderer the host loop wakes only for a new engine frame (no repeat present per
  guest VBlank: RTSS showed 120); `publishHostDrawFrame` stamps `g_sfexaLatchDoneNs`. `PaceEngineFrame`: waits for the
  frame's GPU fence and holds the present to one fixed refresh of the frame grid, chosen from the 99th percentile of
  the last 240 ready times (`[present:pace]` every 5 s, `PS2X_PRESENT_PACE=0` off).
- `gs_types.h`: `PresentationFrame::waitGpu`. `engine_renderer.cpp`: sets it from the frame's fence. `rhi_vulkan.cpp`:
  `VkFenceImpl::signaled` atomic (the fence is waited on from two threads).

## `sfexa-exit.patch` (PATCH22)
Applied after PATCH21 (round-trip checked: reversing 22 then 21 gives the pre-PATCH21 files back).
- `main.cpp`: the process ends through `sfexaHostExit` (overrides/sfexa_host_log.cpp: log drain, then TerminateProcess)
  instead of `sfexaHostLogDrain` + `std::_Exit`.
- `ps2_runtime.cpp`: `sfexaShutdownStep` stamps after the close request and each shutdown step ("[exit] <step> at <ms>";
  the first one starts the 20 s hang watchdog).

## `sfexa-blend-overshoot.patch` (PATCH23)
Applied after PATCH22 (checked: reverses cleanly on the patched tree).
- `engine_renderer.cpp`: `overshoot()` finds draws blending Cs W + Cd (1 - W) with a weight above 1 (vertex or
  texture alpha over 128, or a constant over 1; the charge gauge 0x1CC550 draws with vertex alpha 0xFF). Hardware
  clamps the target factor at 0 (white); the engine does not. Such draws go in groups of non-overlapping pieces
  (`overshootGroups`), each group as: ordinary pass for pixels below 1 (only when the draw has both), a subtract pass
  (min(Cs W, 1) - Cd (W - 1)) and an add pass (max(Cs W - 1, 0), colour only, no depth / mark writes). They never
  join one-pass rectangle sets. Report: "weight-above-1 draws N (G groups)".
- `engine.hlsl`: `kOverShift` (push flags bits 28..29) selects the pass outputs.
- `engine_frame.h`: `FrameStats::overshootDraws` / `overshootGroups`.

## `sfexa-sub-tick.patch` (PATCH24)
Applied after PATCH23 (checked: reverses cleanly on the patched tree). Native 60 fps for effects whose look is a
function of integer tick counters (Avalon Nova and every similar draw), without interpolation.
- `types.h` / `config_manager.cpp`: `[general] sub_tick_list` (one hex function address per line), written by
  `tools/sub_tick_functions.py`: the draws of the gated effect classes and their direct callees.
- `code_generator.cpp`: `CodeGenerator::wrapSubTick` wraps every instruction of a listed function. Each register
  carries a coefficient (units per game tick): loads ask `sfexaSubTickLoad` (the game override: the drawn
  object's field change on the last tick), add / subtract / move / small shifts / wrap masks carry it, other
  writers clear it, and `cvt.s.w` adds half of it to the float.
- `control_flow_emitter.cpp`: after a call to an unlisted, indirect or stub target, the caller-saved
  coefficients are cleared (`subTickCallReturn`).
- `function_emitter.cpp` / `ps2_recompiler.cpp`: the listed set and the per-function flag.
- `ps2_runtime_macros.h`: declarations of `g_subTickGpr`, `g_subTickFpr`, `g_subTickOn`,
  `g_subTickConversions`, `sfexaSubTickLoad` (defined in `overrides/sfexa_60fps.cpp`).
No open PS2Recomp PR covers this (game-specific).
