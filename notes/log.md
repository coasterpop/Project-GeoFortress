# Journal

## 2026-10-21
- Project created. PS2Recomp built on Linux. Ghidra is unavailable in the cloud environment —
  first pass done with ps2_analyzer.

### First analyzer / recompiler pass
- ps2_analyzer (heuristics + embedded SCE SDK database): 8215 functions, 187 SDK functions bound to
  runtime stubs, 326 SDK functions without handlers (`untracked_stubs`), 40 patches, 8 jump tables.
  Config: config/sfexa.toml.
- Boot chain: `_start` 0x100008 → `_InitSys` (0x1001e8) → sub_001026A0 → sub_001A3F10 (probably main).
- ps2_recomp: 8233 C++ files, ~230 MB, 43,872 `[error] unhandled-instruction`.
- Almost all errors are **data mistaken for code** (the `main` section mixes code and data):
  - sub_003A7FA0 (32,118 errors), sub_00357E40 (7,939): start with a normal prologue, but their
    boundaries run into data.
  - 0x3A5010–0x3A7FA0: tables / probably VU microcode.
  - 0x43B700 onward: float constants and strings ("DiskReady ended", "DVD-ROM", "Size=%d[sector]") —
    the data part of the section.
- Conclusion: a Ghidra map (ExportPS2Functions.java) is needed for accurate function boundaries.
  The heuristic is only good for a first run.
- Building the runtime with GCC requires `-msse4.2` (otherwise `_mm_extract_epi64` fails in ps2_memory.cpp).

### Function map from Ghidra 12.1.4 (headless, JDK 25, without the R5900 extension)
- Export: 9393 functions + 5597 entry_* labels = 14,990 records (config/ghidra/sfexa_functions.csv).
- The raw map made things worse: 207,860 errors, 2.6 GB of C++. Cause — 969 functions with a
  discontiguous body: End points to the farthest chunk (FUN_001a85a0: size 500 bytes, End = 0x4A88D4),
  while ps2_recomp treats [Start, End) as contiguous.
- tools/fix_ghidra_map.py: End := min(End, Start+Size, next record); entry_* > 4096 bytes dropped.
  Result (sfexa_functions.fixed.csv): 14,970 records, **349 errors** (43,872 with the heuristic), 82 MB of C++.
  Threshold 2048 gives 211 errors but drops more labels — possibly real code.
- Ghidra on Windows: a non-ASCII user path breaks the log4j config → INFO logs are not written,
  but analysis and export work.
- TODO: install ghidra-emotionengine-reloaded (R5900: MMI, LQ/SQ, VU0 macro); plain MIPS Ghidra stops
  flow on R5900 instructions ("Pcode error ... Program does not contain referenced instruction").

### First ps2EntryRunner run (cleaned Ghidra/MIPS map)
- Runner build: OK (Linux, GCC 13, -msse4.2), binary ~32 MB.
- Run (xvfb, no audio): ELF loaded, segment 0x100000–0x4d9c80, start at 0x100008.
- **Blocker 1:** `[guest-branch:missing-target] kind=DirectJump source=0x10008c target=0x10008c`.
  Plain-MIPS Ghidra cut `entry` at 0x10008C; the next record is 0x100218, so 0x10008C–0x100218 was
  unmapped (it holds the calls to _InitSys 0x1001e8 and main). Expected fix: analysis with
  ghidra-emotionengine-reloaded (r5900:LE:32:default).

### Ghidra + ghidra-emotionengine-reloaded 12.1.4 (r5900:LE:32:default)
- Export: 10,814 functions + 36,766 labels; 53 kernel syscall wrappers identified by patterns.
- `entry` now spans 0x100008–0x100218 — blocker 0x10008C closed at the map level.
- tools/fix_ghidra_map.py rewritten: functions are clamped only by the next function; labels inside
  functions are dropped (ps2_recomp emits entry_ wrappers itself; keeping them produced 325 MB of duplicates).
- Result: 12,296 functions, 15,305 files, 164 MB of C++, **38 errors** (all in entry_0043ed80 — data).
- 0x1026A0 = FlushCache (not "a step towards main" as the heuristic suggested).
- Syscall wrappers were not added to stubs: patch_syscalls=false, SYSCALL is handled by the runtime.

### Run 2 (R5900 map)
- 0x10008C passed. Reached: _InitSys, CreateSema, AddIntcHandler, OSD config, [SetupHeap], [SifInitRpc].
- **Blocker 2:** endless loop in FUN_00116c58: sceSifBindRpc(client, 0x80000597) → server==0 → delay → retry.
  - Analyzer SDK DB: 0x116C58 = **sceCdLayerSearchFile** (in untracked_stubs — no handler).
  - libcdvd SIDs (PS2SDK): 0x592 init, 0x593 scmd, 0x595 ncmd, **0x597 searchfile**, 0x59A diskready, 0x59C poweroff.
  - Fix: `sceCdSearchFile@0x00116C58` (same arguments; DVD layer in a2 is ignored).
- RPC clients of the game (function → SID):
  0x107430 fileio 0x80000001 · 0x10a858 iopheap 0x80000003 · 0x10ada8 loadfile 0x80000006 ·
  0x1112c0/0x1117b8/0x1138e8 → **0x80004000** (probably SNDF) · 0x1182d0 libsd 0x80000701 ·
  0x1187b0 mcserv 0x80000400 · 0x11ab80–0x11bd4c dbcman 0x80001300–0x8000131d.
- Runtime CD root = ELF directory. DIRIMAGE.DAT (1 GB) and sfbgm.afs (2 GB) cannot be moved to the cloud
  (400 MB per-file limit) — sparse zero-filled placeholders of the right size are used for debugging.
  Full runs with real data happen on the owner's PC.
- tools/build_runner.sh: rsync --checksum instead of cp → only changed unity blocks are rebuilt.

### Run 3
- Blocker 2 passed: `[sceCdSearchFile:ok] \MODULES.BIN;1`, IRX modules sent to the IOP via SIF DMA.
- Boot chain: entry → FlushCache → 0x1a3f10 → 0x1a21d0 → 0x1a1af0 (SifInitRpc, sceCdInit,
  sceSifRebootIop("cdrom0:\IOPRP310.IMG") loop, sceSifSyncIop, iopheap, fileio, sceCdInit) → 0x1a1b90 (IRX loading).
- 0x1a2480 returns 0x481650 — the global game struct in BSS (zeros inside the LOAD segment).
- **Blocker 3:** the scheduler jumps to 0x481650 (pc=ra=s0). First cause found — **bug in fix_ghidra_map.py**:
  Ghidra `caseD_*` / `default*` labels (switch cases) were treated as functions and split FUN_001a3fb0
  into pieces; resuming a thread ran the caseD_4→…→caseD_0 chain and corrupted ra.
- Fix: caseD_, switchD_, default, LAB_ are labels. Function count is now exactly 10,814 (= Ghidra function_count).
- build.bat / build_runner.sh now run git pull before building.

## 2026-10-22

### Blocker 3 — the real cause (Windows run with the caseD_ fix)
- The jump to 0x481650 remained. Stack analysis: FUN_001a1b90 (IRX loader) returned without
  `addiu sp, 0xb0` → the epilogue of 0x1a1af0 read ra from the slot where 0x1a1b90 had saved s0 (=0x481650).
- Cause — fix_ghidra_map.py clamped functions to Start+Size: Ghidra's Size excludes the delay slot
  after `jr $ra` (End=0x1A1DBC, Start+Size=0x1A1DB8). Affected: 741 functions (last instruction)
  + 296 (up to 64 bytes).
- Fix: use Ghidra's End (clamped by the next function); Start+Size+4 only for the 33 functions
  with a discontiguous body (End-Start > Size+64).
- Screen: solid purple fill = the runtime has not received a single frame (gif=0, gsw=0) — the game
  dies before rendering.

### Run 4 (Windows, delay slot fixed)
- **Blocker 3 passed.** First GIF/GS packets (PRMODECONT, FRAME, SCISSOR…), sceGsSyncVCallback=0x1a1de0
  called every frame. dma=1 gif=1 vif=3. Screen still purple (no frames yet).
- **Blocker 4:** FUN_0018cf30 spins on sceSifBindRpc for SID 0x534E4446 ("SNDF"), then 0x53465356 ("SFSV") —
  the RPC servers of the SNDF_Driver.irx sound driver. No server exists because **no IRX was loaded**:
  - FUN_001a1b90 puts IRX images from MODULES.BIN into IOP RAM (sceSifSetDma → dst 0x120000…) and calls
    _sceSifLoadModuleBuffer@0x10AF70 with the IOP address (as the SDK intends);
  - the runtime HLE sceSifLoadModuleBuffer reads the ELF from **EE** memory at that address (game code
    lives there) → silent failure (-1), no log.
- Fix: overrides/sfexa_overrides.cpp — 0x10AF70: if IOP RAM holds an ELF, copy the image to a scratch
  EE area (0x1E00000), call the stock loader, restore memory; *modRes = 0.
  Log: `[sfexa:LoadModuleBuffer] iop=0x... (IOP RAM) id=N`.
- Upstream candidate for PS2Recomp (sceSifLoadModuleBuffer should read IOP RAM).
- Note: the recompiler strips a leading '_' from stub names (_sceSifLoadModuleBuffer → sceSifLoadModuleBuffer).

### Run 5 (Windows, LoadModuleBuffer override)
- **Blocker 4 passed.** The override works: all 10 IRX modules load and start on the emulated IOP
  (id 1–10: sio2man, sio2d, dbcman, ds1o_d, mcman, mcserv, libsd, sdrdrv "SDR driver version 4.0.1",
  CRI ADX "Ver.9.75" with sceSdInit(SD_INIT_COLD), SNDF). The game no longer waits for SNDF/SFSV.
- **Blocker 5:** `[guest-branch:missing-target] kind=IndirectCall op=JALR source=0x1459e0 target=0x14e9f8`.
  0x14E9F8 is a small callback setter (stores a0/a1 to globals) referenced only from a pointer table
  at 0x3C1014. Ghidra covered it with the label entry_0014e9d8, which starts inside FUN_0014e9a0 and
  runs past its end — the cleanup dropped the whole label.
- Fix (fix_ghidra_map.py): when a label starts inside a function but extends past its end, the part
  beyond the end becomes its own entry; with `--elf` the start skips nop padding so it matches the
  real target. 69 such tail entries added (entry_0014e9f8 among them). Recompiler errors unchanged (38).

### Run 6 (Windows, tail entries)
- **Blocker 5 passed.** File system init: \0FLIST.DIR, \SFBGM.AFS (2 GB), \DIRIMAGE.DAT (1 GB),
  \DIRINFO.BIN found; "EE Work Size 2624 / IOP Work Size 12416" printed (probably CRI ADX init).
- Side issue: many `vfprintf error: Invalid file handle` lines — a stubbed vfprintf receives a stack
  buffer as the handle (likely the game's vsprintf). Not blocking yet.
- **Blocker 6:** IndirectCall from 0x145f58 to 0x14A2C0 with a0 = "dirinfo.bin" — a file-system driver
  callback from a function table at 0x3BB3F8. Same class as blocker 5.
- Systemic fix: tools/find_code_pointers.py scans the data part of the ELF for words that point into
  code, sit on a function boundary and look like a function (prologue or short leaf). 478 targets →
  config/ghidra/pointer_functions.csv, merged via fix_ghidra_map.py --manual (now repeatable).
  Recompiler errors unchanged (38) — none of the new entries decode data.

### Run 7 (Windows, pointer functions)
- **Blocker 6 passed**: no missing targets any more (tools/coverage.py: 0 runtime misses in this run).
- **Blocker 7:** FUN_001adcf0 loads `dirinfo.bin` through CRI ADXF / cvFs (open 0x1372c8, size 0x138600,
  alloc 0x1ac9b0, async read 0x137ff8) and spins on 0x138938 (server) / 0x13b680 (status) waiting for
  status 3 (read end). The CRI DVCI device reads the disc with EE libcdvd (FUN_001481f0: sceCdRead /
  sceCdSync / sceCdBreak) and FUN_001addd0 registers a completion callback with sceCdCallback.
  ps2xRuntime's sceCdCallback is a no-op → the callback never fires → the read never completes.
- ps2_log.txt reached 918 MB in this run (too large to transfer; trace logging needs throttling).

### Using other people's work: upstream PS2Recomp pull requests
- Fetched all PS2Recomp PR refs and searched them for our blockers. Open, unmerged PRs already fix:
  #354 sceCdCallback (blocker 7), #355 IRX from IOP RAM (blocker 4), #304 delay slot past function end
  (blocker 3, recompiler side), #359 vfprintf, plus IOP RPC/SIF fixes (#338, #339, #346).
- Merged #354, #355, #304, #338, #339, #346 cleanly onto the pin; exported as
  patches/ps2recomp-upstream-prs.patch (30 files). build.bat / build_runner.sh apply it automatically
  (only when the patch changes). #359, #356, #342, #266, #289 conflict — revisit.
- Verified the patch applies on a CRLF (core.autocrlf=true) checkout, as on Windows.

### Upstream patch set expanded to 66 PRs
- Reviewed all ~90 PRs opened since 2026-09. First pass: 48 merged cleanly; second pass: conflicts where
  both sides only inserted code at the same place resolved as "ours then theirs" (+15); real conflicts
  skipped. The vfprintf commit of #359 cherry-picked on its own.
- A naive line-union resolution was tried first and rejected: it shared closing braces between two
  inserted functions (would not compile).
- PS2Recomp test suite: 4 failures traced to two perf PRs that undo correctness fixes (#314 vs #300,
  #341 vs #295); both excluded → 570/570 pass. Details and the excluded list: patches/README.md.
- overrides/sfexa_overrides.cpp removed: PR #355 loads IRX from IOP RAM (falls back to EE).

### Run 8 (Windows, local Claude Code session, night of 2026-10-22)
- build.bat could not apply the 66-PR set over the 6-PR one: `git checkout -- .` leaves the files the
  old set added (iop_thfpool.cpp/.h) → "already exists in working directory". build.bat now runs
  `git clean -fdq -e ps2xRuntime/src/runner` before `git apply` (6ef9bef).
- MSVC failed on PR #353 StackSizedThread.h: it declares WaitForSingleObject/CloseHandle with WINAPI
  without windows.h. Patched to __stdcall inside patches/ps2recomp-upstream-prs.patch (6ef9bef).
- With 6 PRs and with 66 PRs the run stopped earlier than in run 7: `[IOP:rpc-stuck] server 0x4fd20
  rpc=0x400 thread=13` (CRI ADX IRX). Not a regression of the PRs — a chain of four problems, below.
- Diagnostics added to the local PS2Recomp tree (env-gated, see "Debug switches" in STATUS.md):
  IOP thread/semaphore dump on rpc-stuck and every 5 s (PS2X_IOP_DUMP=1), EE thread list + CRI state
  words in `[run:tick]` without a trace build (PS2X_RUN_TICK=1), sceCdRead / sceCdCallback logging.

#### 8a. SPU2 AutoDMA completed at bus speed (IOP)
- IOP thread 14 (CRI ADX, entry 0x54e90, prio 0x27) waits on sema 8, signalled by its libsd transfer
  interrupt handler 0x55340 (sceSdSetTransIntrHandler). The SPU2 DMA (PR #308) completed a 0x800-byte
  transfer in transferWords*2 cycles → 33,000 signals/s, thread 14 never slept and starved the ADX RPC
  server thread 13 (prio 0x30) → rpc-stuck.
- Fix (runtime, iop_memory.cpp): when ADMAS selects AutoDMA for the core, a RAM→SPU2 transfer completes
  after transferWords × 768 IOP cycles (one stereo sample per word at 48 kHz). Now ~93 interrupts/s,
  thread 14 sleeps, rpc 0x400 returns.

#### 8b. EE thread priority 0 rejected (EE runtime)
- CRI ADXPS2 creates its 4 server threads at priority 0 and then raises them. EeScheduler rejected
  priority 0 (`< 1` → KE_ILLEGAL_PRIORITY -403), so the thread ids stored at 0x3B0668.. were -403/0 and
  ADXM never ran its file-system server: the dirinfo.bin read was never even issued.
- Fix: CreateThread / ChangeThreadPriority accept 0..127 (0 is the highest EE priority; the runtime's
  own main thread starts there).

#### 8c. ChangeThreadPriority must return the old priority (EE runtime)
- ADXM_Lock (0x13a078) stores the result of ChangeThreadPriority(GetThreadId(), 1) at 0x3B7EF0 and
  ADXM_Unlock (0x13a100) passes it back as the priority. The runtime returned 0 (KE_OK), so the main
  thread ended at priority 0 and starved the ADXM threads. Fix: return the previous priority.
- After 8a–8c: `sceCdRead lbn=0x272745 sectors=0x13 buf=0x4da400` — the dirinfo.bin read is issued.

#### 8d. 40 bogus "self-modifying code" nops in config/sfexa.toml
- Next stop: ADXM fs thread 3 spun forever in 0x154c50 — CRI's deliberate `for(;;)` when its EE→IOP
  SIF transfer callback gets a NULL buffer. Transfer handle 0 (table 0x3BA7C0, 16 × 0x44) had buffer 0.
- Cause: the [patches] block from the first ps2_analyzer pass nopped `sw $s0, -0x4ee0($s1)` at
  0x154e8c ("Potential self-modifying code"). All 40 entries are ordinary `sw` stores to globals
  (code and data share one LOAD segment), incl. libcdvd state, the ADXM thread id (0x13a370) and the
  ADX transfer buffer. Removed all of them (32c01ce).

#### 8e. Callbacks registered by address built in code
- Then `[guest-branch:missing-target] IndirectCall source=0x149a78 target=0x150248`: the done-callback of
  the second ADX SIF transfer handle, registered as `lui a1,0x15; addiu a1,a1,0x248` (never stored in
  data, so find_code_pointers.py missed it; its NULL-check loop also hides an early `jr $ra`).
- tools/find_code_pointers.py --code-refs: lui+addiu/ori address pairs in code that land on a function
  boundary → 62 entries, config/ghidra/code_ref_functions.csv (merged by the build). 123 `entry_*`
  fragments are now covered by real functions; recompiler errors unchanged (38).

#### Result: blocker 7 passed
- dirinfo.bin read completes; the game then reads DIRIMAGE.DAT (lbn 0x271B6E.., 0x200-sector blocks),
  ADX streams to the IOP (both SIF handles past 11,000 acknowledged transfers in 2 min), the main loop
  runs (pc 0x1A3F74), dma=17668 gif=11882 after 2 min. No missing targets, no rpc-stuck.
- Not verified: whether anything is visible. PrintWindow captures of the window are plain white (it may
  not capture the GL surface). `gsw=0` in `[run:tick]` — no direct GS privileged-register writes yet.

## Run 9 (2026-10-22): black screen → heap overwritten by the sceGsExecLoadImage stub

#### 9a. Where the frame loop waited
- Trace build (`build.bat trace`, 25 s): every frame the scene task 0x1B2BA0 → 0x1B6960 (state 1) →
  0x1FBA00 → 0x1DEE40 waits for the game file loader (record 0x493A00, status 3 = done). The loader
  step 0x1ADFA0 stayed in state 1: 0x1ADF10 (ADXF_Seek 0x138408 + ADXF_ReadNw 0x137FF8) failed each
  frame with "'adxf' is NULL" — the archive's ADXF handle (archive struct +0x130) read as 0.
- `PS2X_PEEK` showed why: the dirinfo.bin buffer (0x4DA400) and the game heap root (0x4D9D20, heap
  starts at _end+0x60 = 0x4D9D00) held texture/CLUT bytes from DIRIMAGE.DAT entry 2400.

#### 9b. The writer
- `PS2X_WATCH=4d9d20` (hardware write breakpoint): after the heap init (0x1ACBE8, magic 0x6E6D0008)
  the word was rewritten byte by byte from host code with EE pc 0x19CEB4 — the return address of
  `jal sceGsExecLoadImage` (0x1018F8, a runtime stub) in 0x19CE60.
- The stub copied header + image into a `runtime->guestMalloc` block. guestMalloc's arena is the
  title's RAM after the ELF (SetupHeap), which this game manages with its own allocator (0x1AC9B0).
  sceGsExecStoreImage and sceGsResetGraph did the same. Fix (sfexa-runtime.patch): build the packets
  in host memory and submit them with `memory().processGIFPacket()`. No open upstream PR covers it
  (#347/#298 move other kernel records out of title RAM).

#### Result
- The heap stays intact (only the three init writes hit 0x4D9D20); the loader finishes: 8 more
  DIRIMAGE.DAT reads (lbn 0x1F5C0A.., 0x1F7478 × 0x134 sectors), SFBGM.AFS header, SPU2 voice uploads
  (core 1, 0x98000..0xFFF80). The frame loop now runs scene code (0x1A8780, 0x1DC790, 0x2E3DE0).
- Still black: GS gets only a sprite clear to FBP 0x0 and the textured copy to FBP 0x68 per frame.

## Run 10 (2026-10-22): first picture — VIF1 PATH2 stream fixed (upstream PR #373)

- Compared with PCSX2 over PINE (tools/pine.py, read-only): same addresses, loader done (0x493A00 = 3),
  the frame's VIF1 chain at 0x4E3E00 (CALL + REF tags, CHCR 0x145 with TTE, VIFcodes DIRECTHL/FLUSH in the
  tag halves). Ours built the same chain. GS dumps (tools/gsdump_stats.py): the first screen is the memory
  card check dialog; the frames just before it are clear + copy only, like ours.
- New counters (PS2X_GS_STATS): VIF1 DMA started every frame, but after the first seconds no VIFcode was
  parsed and no PATH2 packet sent. `[sfexa:vif1-ibit] cmd=80f1f1f1`: CLUT bytes parsed as a VIFcode with
  the i-bit → VIF1 stalled forever (no INTC 5 handler in the game; it only has VBlank, a timer and the
  DMAC ch1 handler 0x1A1DC0).
- Cause: texture uploads are DIRECTHL 6 (BITBLT + IMAGE tag, NLOOP = N) followed by DIRECTHL N with the
  pixels. The runtime took the bytes after the first DIRECT as raw image data — including the next
  DIRECTHL code — and lost VIFcode alignment. Upstream PR #373 fixes exactly this (PATH2 packets split
  across DIRECTs); merged by hand into sfexa-runtime.patch (it conflicts with #295).
- Result: VIF1 runs (7752 DIRECTHL/2 s, ~14,600 sprites), no i-bit stalls. First visible frame:
  "The DUALSHOCK®2 analog controller is not detected. Please attach ... and press X to continue."
  Next blocker: pad emulation must report a DualShock 2 in port 1.

## Run 11 (2026-10-22): SIO2 + DualShock 2 emulation on the IOP — pad and memory card checks pass

- ps2xIOP had no SIO2 at all (and dmacman was a return-0 stub), so the title's real sio2man / sio2d /
  Dbc_Manager / ds1o_d saw an empty port. Read from the IRX code: sio2man writes CTRL 0x3BC at init, per
  transfer PORT_CTRL1/2, 16 SEND3 words, PIO bytes to 0x1F808260 and/or dmac_request+dmac_transfer on
  channels 11/12, then CTRL |= 1; its interrupt-17 handler acks ISTAT (0x1F808280) and signals a sema;
  then it reads RECV1/2/3 and PIO bytes from 0x1F808264. sio2d accepts (RECV1 & 0xF000) == 0x1000.
- Added IopSio2 + a DualShock 2 model (see patches/README.md). First bug was ours: CTRL bits 2/3 are
  reset strobes; keeping them made the start write (CTRL |= 1 over 0x3BC) flush the PIO bytes.
- PS2X_SIO2_LOG shows ds1o_d's full handshake: 0x42 poll (digital 0x41) → 0x43 enter config → 0x45 model
  (0x03 DualShock 2) → 0x46 ×2 → 0x47 → 0x4C ×2 → 0x44 analog + lock → 0x4D motor map → 0x43 exit →
  analog polls (0x73, sticks 0x80). Port 1 answers no device.
- Result: the "DUALSHOCK 2 not detected" dialog is gone; the game shows "No game options data present
  on memory card (8MB) in MEMORY CARD slot 1. Would you like to create game options data? Yes / No"
  (memory card through the HLE mcserv service). Host input comes from PSPadBackend (raylib: keyboard and
  the first gamepad); not yet tried by hand.
- Hand test: no reaction to input. Two causes: (1) Dbc_Manager sends the pad state to the EE with
  sifman sceSifSetDmaIntr (ordinal 32, found at 0x3D0 in the IRX), a return-0 stub → "dbcman: sceSifSetDma
  faild" every frame; implemented. (2) PSPadBackend skipped the keyboard because raylib reports gamepad 0
  ("Wireless Controller" is connected on this PC); keyboard and gamepad are merged now. Synthetic key
  presses (SendKeys) do not reach the window from a background session, so verification is by hand.
- Hand test 2: keyboard works, the Bluetooth DualShock 4 does not: raylib (GLFW) lists "Wireless Controller"
  but its state never changes ([pad:raw] all axes 0.0 while buttons are pressed). Added an SDL3 gamepad
  backend (see patches/README.md): SDL opens it as "PS4 Controller" and the pad input switches to SDL.

## Run 12 (2026-10-22): DS4 works through SDL3; memory card save; movie; speed

- User: DS4 works. Options data on the memory card is not created; after it a few logos, then a black
  screen where the intro movie should play; the frame rate is very low.
- Memory card (scripted: PS2X_PAD_SCRIPT, fresh card in PS2X_MC_ROOT): "Yes" → sceMcMkdir
  'BASLUS-21567-OPT' ok → sceMcOpen '/BASLUS-21567-OPT/BASLUS-21567-OPT' mode 0x200 → -4. The HLE opened
  files with no access bits as "rb". Fixed (create-only = read/write). Then the game hung on "Creating game
  options data": it writes with sceMcWriteFast (0x11A6B8, called from 0x2E58F0; reads with sceMcReadFast
  0x11A5A8 from 0x2E5860), which had no handler, so real libmc talked to the IOP's mcserv while sceMcSync
  (HLE) reported nothing pending. Added handlers + config binding (needs a full rebuild).
- Movie: CRI SFD/PS2EE Ver.1.979 (Sofdec, mwPly*) on top of libmpeg (sceMpeg*, runtime stubs). Not looked at yet.
- After the full rebuild (eeeebfd): on a fresh card (PS2X_MC_ROOT, scripted "Yes") the game writes
  BASLUS-21567-OPT/BASLUS-21567-OPT (40 bytes), icon.sys (964), sficon.ico (10484) and goes on to the logos.
- Movie: after the logos the main loop keeps running (pc 0x1A2408 frame wait) with black frames, but no
  sceMpeg* call and no CD read happens at all — the player never opens the stream; to be traced.
- Speed: host ~48 fps; the EE is mostly inside sceDmaSend (0x1A2454, the frame's GIF chain) and the VIF1
  kick at 0x12F1C8 — i.e. waiting on the software GS rasterizer, which runs synchronously in the DMA call.
- Movie hunt (unfinished): the post-logo "black screen" runs above were not stuck on the movie. With
  PS2X_MC_ROOT=C:/sfexa/memtest (options already saved) the game shows "No game options data present ...
  create?" again and waits for input (boot state 0, sub-state 0xC, step 0x1E of the memory-card flow
  0x25C760; the 0x2E7xxx object is the memory card manager). So saved options are not recognised on the
  next boot (read side: GetDir / sceMcReadFast?) — check that first, then re-test the movie with input.
- Movie module map (for later): game movie slots 0x494F50 (8 x 0xF0), per-frame update 0x1B1DB0, request id
  at 0x495CBC (set 0x1E1280, start 0x1E12B0 → 0x26B930 create / 0x26BA60 start → mwPlyStartAfs 0x169418);
  Sofdec API: mwPlyCreateSofdec 0x165920, mwPlyStartFname 0x168DF8, mwPlyGetCurFrm 0x1668C8,
  ADXF_GetPtStat 0x136C18 (partition state at 0x3AD770..78, loaded = 3 in our runs).

## Run 13 (2026-10-22): why the movie never starts — IOP memory, then missing functions

- Correction: the "options not recognised" runs above used the default card (env vars do not carry over
  between my PowerShell calls); with PS2X_MC_ROOT=C:/sfexa/memtest the saved options load fine.
- With the right card: boot → logos → scene state 4 (title director, object [gp-0x6B40], sub-state 3) →
  it creates the title movie (game slot 0x494F60 filled: 512x416, work 0x1382500 / 0x589907), but
  mwPlyCreateSofdec returns NULL. Chain found with PS2X_WATCH/PEEK:
  - Sofdec error buffer 0x470440: "E20010703C mwPlyCreateSofdec: create error", "E2012 can't create SFD";
  - SFD_Create 0x180150 → SFD error 0xFF000D08 at 0x177304: decoder pool (ptr 0x3CBDD8) is empty;
  - the pool is set up by SFD_Init's video module init 0x175758, reached via mwPlyInitSfdFx 0x168100 →
    mwPlySfdInit 0x168640 → SFD_Init 0x175080; the game calls mwPlyInitSfdFx from 0x1AF970 only when
    0x18D110 (sound setup, 48 kHz) returns 0; it returned -2 = SNDF command 0x100 failing;
  - SNDF (10_SNDF_Driver.irx) AllocSysMemory(0, 0x30000) failed: largest free block 0x27280. The HLE
    sysmem heap was 0x120000-0x1F0000 while IRX images used a separate cursor from 0x10000.
- Fix: upstream PR #342 (one IOP arena). Then mwPlyInitSfdFx runs and hits a missing function 0x1632D0
  ("[guest-branch:missing-target] ... target=0x1632d0"): Ghidra left 0x1632D0-0x163400 unmapped.
  A static scan of all jal targets missing from the map (sources inside mapped functions, iterated to a
  fixed point) found 21: 0x15CF40, 0x1437C0, 0x1616F8, 0x1632D0, 0x1633A8, 0x1633F0, 0x1633F8, 0x1634D8,
  0x163568, 0x163B18, 0x177EE8, 0x2798B0, 0x27F310, 0x2819F0, 0x283390, 0x283690, 0x284690, 0x284770,
  0x284CC0, 0x286640, 0x2C47A0 → config/ghidra/manual_functions.csv.
- After the rebuild: mwPlyInitSfdFx runs (flag 0x3CBF28 = 1); next stop was the unimplemented
  sceDmaRecvN (CRI SFD, 0x169BA0, fromSPR) → implemented. Now the title director creates the player
  (slot handle 0x3CBF9C) and starts it: slot+0xE0 = 1 after mwPlyStartAfs(ply, partition 0, file 0) via
  0x1B2250. But the player stays in status 1 (PREP), no Sofdec error is reported and no CD read follows:
  the AFS stream is never read. Next: find why the ADXF/SJ input of the movie is not served (compare the
  player/ADXF state with PCSX2 over PINE at the title movie).
- The game runs at ~4 fps now (was ~12): EE time in sceDmaSend (frame GIF chain, software GS),
  a per-frame memset 0x1A3FC8 from 0x1DBEE0, the VIF1 kick 0x12F1C8 and 0x18F358.

## Run 14 (2026-10-22): PCSX2 diff → 80 switch cases split off as functions

- PCSX2 (PINE) at the same point (scene 4, title sub-state 3, movie request 0 → AFS file 0) has the
  player PLAYING with its header parsed (512x416, 48 kHz stereo); ours stays PREP with no input. Full EE
  RAM snapshots (PINE save vs new PS2X_RAM_DUMP) diffed: in ours the player's open request (handle+0x3F0,
  set by mwPlyStartAfs at 0x169680) is never consumed; the LSC stream object 0x3B8A70 never gets its file.
- The request is consumed by the PREP step 0x16E920, reached through the switch in the per-player server
  0x16ED30 (jump table 0x44C8F0). Ghidra has 0x16ED30-0x16EDA4 as one function with caseD_0/1/2 labels,
  but config/ghidra/pointer_functions.csv (find_code_pointers.py: code addresses stored in data) had
  taken the jump-table entries for function pointers and cut 0x16ED30 into PTR_FUN pieces, so code after
  the case (0x16ED80: stream status 0x16EDA8, server step 0x169D98) was lost.
- 80 of the 478 pointer functions were such caseD_ labels, across the whole game. find_code_pointers.py
  now skips caseD_/switchD_ labels; pointer_functions.csv regenerated (398 entries, 80 removed, none
  added); the fixed map has FUN_0016ED30 whole again; clamped functions 76 → 38; no missing jal targets.

## Run 15 (2026-10-22): PCSX2 diff → thread syscalls returned 0 instead of the thread id

- With the switch fix the server function 0x16ED30 is whole, but the open request (0x3CC38C) still stays 1:
  the player server never runs. The PCSX2 snapshot shows ply+0x68 = 1 (set by the server 0x16F2C8) and ours 0.
- CRI SVM callback tables (0x464220, 8 types x 6 x 12 bytes) are identical in both; the per-type exec
  counters (0x3CBC98 + 4*type) differ: type 5 135178 vs 6421, type 6 4735 vs 2. Type 6 = the Sofdec player
  server 0x16EE88 (via mwPlyExecServer 0x16F0F0); its ADXM thread (entry 0x13A5A8, id at 0x3B066C, prio
  0x19, loop counter 0x3B0640) ran twice. The idle thread counter 0x3B0620 is 91095 vs 0.
- `[run:ee]`: the ADXM type-6 thread sits WaitingSuspended. Each vsync the ADXM vsync thread (0x13A3B0)
  suspends it; ADXM_WaitVsync (0x13B7C8) → 0x13B698 resumes it and calls WakeupThread only if
  ResumeThread returned the thread id. Our ResumeThread returned KE_OK (0), so the wakeup never happened.
- Fix: SuspendThread/ResumeThread/(i)WakeupThread/(i)ReleaseWaitThread return the thread id on success
  (EE kernel behaviour). No open upstream PR covers it.


## Run 16 (2026-10-22): the ADXM type-6 thread now runs; movie stops in upstream sceMpegCreate HLE

- With the thread-id fix the type-6 ADXM thread runs every frame (0x3B0640 274 after 150 s), the open
  request 0x3CC38C is consumed and the movie file is read from the AFS (sceCdRead of large blocks).
- Then the run stops: `[smc:unhonoured] JAL at 0x00171820 ... now 0x00171BF0`. PS2X_WATCH=171820 shows
  the write happens in CRI SFD 0x17E1F0 → sceMpegCreate (0x113DC8, bound to the runtime's libmpeg HLE in
  config/sfexa.toml). Upstream `Kernel/Stubs/MPEG.cpp` sceMpegCreate writes fixed guest addresses
  (0x1717BC and 0x171800..0x171820, another title's libmpeg globals); in SLUS_215.67 that is CRI code.
  The HLE also decodes with FFmpeg, and the runtime has no IPU (0x10002000, DMA ch3/ch4) emulation.
- Options: (a) run the game's own libmpeg/libipu (remove the sceMpeg*/sceIpu* stubs) and emulate the IPU
  in the runtime; (b) rework the HLE for SLUS_215.67 (no fixed addresses, Sofdec's bitstream callbacks).

## Run 17 (2026-10-22): IPU in the game; two recompiler/map bugs on the way

- With the IPU and the game's own libmpeg the movie decoder starts (SETIQ/SETVQ/SETTH, then FDEC on the
  sequence header) and stopped with IPU_CMD reading busy forever, while `[run:ipu]` showed the IPU idle:
  the recompiler emitted BLEZ/BGTZ/BLTZ/BGEZ as 32-bit sign tests. `_sceMpegWaitIpuIdle64` loads IPU_CMD
  with `ld` and branches on bit 63 (BUSY); FDEC data with bit 31 set looked busy. Fixed in
  control_flow_emitter.cpp (GPR_S64, like BEQ/BNE). PCSX2 (breakpoint at 0x1114B8) never waits there.
- Then 1184 BDEC / 2376 VDEC / 431 FDEC ran (pictures decoding) until the ADXM type-6 thread died:
  `[guest-branch:missing-target] JR 0x1142A8 -> 0x114318`, a switch (table 0x442CE0, 5 cases) in the
  libmpeg picture decoder FUN_001141c8. fix_ghidra_map.py had clamped it to 0x1142F8 because Ghidra's Size
  leaves the case blocks out. Rule changed: a body is only discontiguous when another function starts
  inside it. 16 functions get their full single-exit body back (0x1141C8, 0x129EE8, 0x159320, 0x1AEA00,
  0x1C1D60, 0x1CAD80, 0x205470, 0x223F80, 0x2273C0, 0x22DA80, 0x234CB0, 0x24C340, 0x24C480, 0x273110,
  0x2A8D10, 0x2A8DA0); all added ranges decode as code. Clamped functions 38 -> 22.
- IPU unit check outside the game (scratch harness): I-pictures of the title movie (MPEG-1 512x416,
  AFS file 0 of sfbgm.afs) decoded through FDEC/VDEC/BDEC match FFmpeg within 1 level (IDCT rounding).

## Run 18 (2026-10-22): movie video decodes; the movie clock waits for its audio

- With the map fix the libmpeg decoder runs on the IPU without errors: ~2900 BDEC / 9100 VDEC / 2400 FDEC
  and 3 full-frame CSC (0x70000340 = 832 macroblocks, RGB32) in the first seconds, ECD never set.
  Player status 2 (PLAYING), no Sofdec error.
- Then decoding stops with 3 frames in the pool: the game's movie update 0x1B1DB0 calls mwPlyGetFrame
  0x1668C8 -> SFD 0x1813C0 -> 0x185580(sfd, 6, 0xB) and gets no frame (sfd+0x968 frames handed out:
  0 here, hundreds in PCSX2; found with a PCSX2 write watchpoint on 0x18E6768).
- SFD clock (sfd = 0x18E5E00): +0x1004 video time / +0x1008 unit, +0x1014 audio samples played (48 kHz,
  +0x1018 = 0xBB80). PCSX2: +0x1014 grows ~48000/s and +0x1004 follows. Here +0x1014 stops at 0x6D8D
  (0.58 s, the size of the audio buffer) and +0x1004 stays -5 (not started): the movie's ADX audio is
  never played out by the IOP side (CRI ADX driver -> SPU2), so frames never become due.
- Next: the IOP audio path for streamed ADX (CRI ADX Driver 9.75 on the IOP, libsd/SPU2 progress).

## Build time (2026-10-22): parallel compile

- build.bat ran MSBuild with /m but cl.exe without /MP: one compiler built all 498 unity blocks of
  ps2EntryRunner in sequence (20-60 min per full build). Now `CL=/MP%SFEXA_JOBS%` (default 16).
- Full build from scratch (all unity .obj deleted, incl. recompile + CMake configure), i9-12900, 32 GB:
  12 jobs 7:55 (13 cl.exe, 3.4 GB); 24 jobs 7:47 (25 cl.exe, peak 8.9 GB, 9.4 GB free). Beyond ~12 jobs
  the compile is no longer the bottleneck; 16 stays the default.

## Run 19 (2026-10-23): the intro movie plays (video + audio)

- What looked like "mwPlyGetFrame returns no frame" was the EE main thread dying: `[run:ee]` showed thread 1
  status 5 (Dormant) from the movie start, DMA/GIF counters frozen, no error in the log. The scheduler
  silently made a thread dormant when it reached pc 0 outside an interrupt invocation; it now logs
  `[ee:dormant-at-0]` with ra/sp, stack code addresses and the last 64 control transfers.
- The transfer ring showed: 0x1813C0 `jal 0x185580` -> `jalr 0x186888` -> `jal 0x173000` -> `j 0x185580`
  (tail call back into the same function), then a return to 0 with sp = 0x1813C0's frame.
  `dispatchGuestBranch` treated `ctx->pc == entry` after the callee as an implicit return: the unwound
  tail call left pc = 0x185580 = the outer call's entry, so the outer call "returned" to 0x18143C with
  the inner frames still on the guest stack (sp 0x20 too low); 0x1813C0's epilogue loaded $ra from a
  stale slot (0) and jumped to 0.
- Fix: open upstream PR #270 (unwind counter instead of the pc == entry guess), merged by hand into
  sfexa-runtime.patch. The movie now decodes and presents (654 CSC in 100 s at ~17 vsync/s), the SFD
  clock runs on the audio: sfd+0x1014 (48 kHz samples) and sfd+0x1004 video time agree (~40.7 s after
  40 s of movie), so the CRI ADX stream plays out through SPU2. No IOP-side audio fix was needed: the
  earlier "audio stops at 0.58 s" was the same main-thread death.
- PS2X_WATCH got `@seconds` and `~value` (report each host writer of that value once).

## Run 20 (2026-10-23): title screen, main menu, New Game, first gameplay scene

- After the intro movie: title screen ("Press START Button"), then the attract movie plays. Driven with
  PS2X_PAD_SCRIPT (start, up, cross): main menu (New Game / Load / Options), the Load screen (empty
  memory card), and New Game -> opening movie -> the first field scene with the tutorial window,
  HUD and minimap, rendered by the software GS at ~17 vsync/s.
- Stops were all functions missing from the map, reached by indirect calls:
  - 0x27F370 (and 0x27F360/0x27F380): vtable entries that are one-word tail-call thunks `j target`.
    find_code_pointers.py takes a `j` into code as a function shape (116 thunks).
  - 0x28E1F0: FPU leaf in a handler table (0x44F4B8, three pointers per entry) whose `jr $ra` is its
    28th instruction. A pointer target right after `jr $ra` + delay slot + zero padding is taken as a
    function whatever its first instruction (57 targets).
  - 0x1EFD10: stack-frame prologue right after a function that ends in a tail jump `j` + delay slot
    (6 pointer + 2 code-ref targets).

## Run 21 (2026-10-23): paraLLEl-GS backend; GS is no longer the bottleneck, VU1 is

- Ported the GS part of upstream PR #285 (ran-j's WIP "GS performance patch 1"): parallel-gs fetched
  by CMake (Arntzen-Software/parallel-gs, LGPL-3.0-or-later, own library), raw GIF/register routing in
  the GS frontend, GIF path ids through the arbiter, Vulkan/GL interop presentation.
  `PS2X_GS_BACKEND=cpu` keeps the software rasterizer.
- Fixes needed on the way:
  - Empty scanout: paraLLEl-GS derives the CRTC mode from SMODE1 (LC, CMOD), which nothing wrote.
    SetGsCrt now programs SMODE1 like the kernel (from #285), and the sceGsResetGraph stub writes
    PMODE/SMODE2/DISPFB/DISPLAY/BGCOLOR directly instead of an A+D packet with alias addresses
    0x41/0x42/0x59.. that only the software frontend decoded.
  - Black window: the Vulkan->GL shared texture stays black on our raylib window (NVIDIA). The
    scanout is now read back to host memory (~1 MiB per frame) and presented like the software GS;
    `PS2X_PGS_INTEROP=1` keeps the zero-copy path for later debugging.
  - Interlaced stripes: force_progressive + anti_blur (the host presents once per host frame).
  - Black title screen: PATH2 fell out of step. The VIF1 code re-sent the rest of a GIF packet cut by
    a DIRECT boundary under a synthetic tag (the software frontend needs whole packets); a stateful GIF
    then saw an extra tag inside an IMAGE transfer (found with `[gs:desync]`: a 96-byte packet ending
    in an IMAGE tag, then a 65552-byte packet starting with the same tag again). With paraLLEl-GS the
    continuation now goes out as plain data.
- Result: logos, movies, title, menus at a full 60 vsync/s (CPU backend: ~17); the gameplay scene renders
  correctly (the dark rectangle left of the minimap was a software-rasterizer bug) but runs at 4-8 vsync/s.
- Profile (new `[run:fps]` fields, PS2X_VIF_PROF): ~4.7 s of every 5 s are in VIF1 processing, 4.5 s
  of it in VIFcode 0x17 MSCNT, i.e. the VU1 microprogram interpreter (~18k MSCNT runs/s at ~50 us each,
  ~2300 per game frame). GS work (parallel-gs GIF + present) is ~0.3 s per 2 s. EE pc samples sit on
  the `sw 0x145 -> VIF1_CHCR` at 0x12F1C8 that starts the VIF1 chain.
- New debug switches: PS2X_GS_STATS (paraLLEl traffic, scanout size, host ms per entry point),
  PS2X_PGS_FBDUMP (DISPFB1 buffer decoded from VRAM), PS2X_PGS_TRACE=<present>[,<n>] (GIF tags of
  n frames), `[gs:desync]` (GIF packets that arrive mid-tag), PS2X_VIF_PROF.
- VU1 census (PS2X_VU1_DUMP, first field scene, images saved outside the repo in C:/sfexa/vu1dump):
  8 distinct 16 KiB VU1 code images. Hot entries per 10 s: image ..dc70726 MSCNT@0x328 ~70k,
  ..a5d0af6e MSCNT@0x328 ~55k, ..a9158600 MSCNT@0x4B8 ~37k, ..463fabe9 MSCNT@0x378 ~12k; MSCALs @0 a few
  thousand. A small, stable set: ahead-of-time recompilation of the VU1 microprograms is feasible.
- The VU1 interpreter is cycle-accurate (pipelines, hazards) with exact per-lane FMAC arithmetic
  (calculateFmacExactResult); ~50 us per MSCNT run. Recompiling with the same exact math removes
  decode/dispatch/hazard work only; 60 vsync/s needs about 10x.

## Run 22 (2026-10-23): VU1 AOT, brightness, FPS counter, sound
- VU1 microprograms recompiled ahead of time (tools/vu1recomp -> generated/vu1_*.cpp, registry keyed by
  an FNV-1a hash of the 16 KiB code image): exact FMAC math, flag FIFO, Q/P/XGKICK timing; falls back to
  the interpreter on budget or an unknown JR. PS2X_VU1_VERIFY compares against the interpreter: 0
  mismatches. Gameplay 4-8 -> ~15 vsync/s.
- Darker picture everywhere: the paraLLEl-GS readback kept the PS2 alpha (0x80) and was presented with
  blending. Alpha is forced to 0xFF. FPS overlay: "game" counts distinct presented frames (pixel hash).
- Sound, step 1: SPU2 AutoDMA. ADMA data is now queued as DMA regions and pulled block by block
  (256 L + 256 R samples) into the core input area (0x2000/0x2400 halfwords) when playback reaches each
  half; MMIX 0x80/0x40 x BVOL, external input x AVOL; finished IOP DMA leaves MADR past the data, BCR 0.
  Music became audible, but heavily distorted.
- Sound, step 2 (the distortion): the AutoDMA ring held clipped PCM (RMS ~23000 vs 2400-10000 in PCSX2).
  Traced backwards:
  - IOP CRI mixer 0x9B254 (PCSX2 copy at 0xB7884; PCSX2 also keeps an unrelocated file image of the
    module at 0xA48F4, do not break there): 2 sources, volume matrix FF/0, 0/FF - same as PCSX2, but our
    source buffers were already clipped (PS2X_IOP_MIXDUMP).
  - Sources are copied (0xA0DBC) from a ring that only SIF DMA writes (PS2X_IOP_WATCHREG: no IOP stores;
    PS2X_SIF_DESTLOG: EE buffers ~0x18DD000..0x18E5500).
  - EE writer (PS2X_WATCH): the stereo ADX decoder 0x1356B0. Its predictor coefficients (decoder struct
    0x3B9B00 +0x30/+0x32) were 0x2169/0xEE8F (8553/-4465); PCSX2 has 0x1CE8/0xF2F2 (7400/-3342, the ADX
    values for 48 kHz). They come from 0x134550, which uses `sqrt.s $f20, $f22`; the recompiler read the
    radicand from fs ($f0) instead of ft. Fix = upstream PR #382 (also #277).
  - After the fix: coefficients match PCSX2, the output has 0 clipped samples, RMS ~9000-11000.
- New debug switches: PS2X_IOP_MIXDUMP=pc,accptr; PS2X_IOP_WATCHREG=pc,reg,len (arms the IOP store watch
  from a register on the 4096th hit); PS2X_SIF_DESTLOG=start-end (SIF SetDma and host writes into an IOP
  range); PS2X_AUDIO_DUMP=<file> (raw s16le stereo 48 kHz).
- PCSX2 debug server notes: IOP memchecks are not supported; a breakpoint hit while a command is pending
  hangs that socket (reconnect, then read state / clear_breakpoints / resume).

## Run 23 (2026-10-23): clean audio, sound effects, reverb, inventory crash
- Audio clicks: the paced AutoDMA completion fired a full playback duration after the DMA start, leaving
  the CRI ADX driver no slack (5 ms silences). The transfer now completes when the SPU2 pulls its last
  block (one half-buffer before it plays). IOP time also followed the EE cycle estimate, which runs ~1.5%
  ahead of real time: it is now capped at 20 ms ahead of the host clock (in=48000/s, no dropped samples).
- Reference check: the intro movie / attract movie / field music decoded from the disc (reference ADX
  decoder, Sofdec demux) match our output with r=0.9999, SNR 36 dB, flat spectrum to ~19 kHz.
- No sound effects: config stubbed the game's libsdr (sceSdRemoteInit/sceSdRemote/sceSdTransToIOP)
  with runtime fakes that reported VoiceTrans done. SNDF streams its DTPK sample banks through
  sceSdRemote(rSdVoiceTrans 0x80D0) -> sdrdrv (SID 0x80000701) -> libsd VoiceTrans; nothing reached sound
  RAM. Removed the stubs; bank 0 now fills 0x10000-0x7F7C0 like PCSX2 (savestate SPU2.bin check).
- SPU2 reverb implemented (per-core unit at 24 kHz, ESA..EEA work area, 39-tap FIR, MMIX/VMIXEL wet
  sends, EVOL). PS2X_SPU_REVERB=0 for A/B.
- Field hang at 0x28C690 (J from 0x2813C0 into an unmapped function): 34 tail-jump targets past the end
  of a mapped function added to manual_functions.csv (scan of all direct J in code).
- Inventory crash (open menu, close -> [smc:unhonoured] / 32 MB memcpy): SetupThread with stack -1 put
  sp at RAM - stack_size (0x1FF8000), so the main stack grew into the game heap, which crt0 ends at
  RAM - stack_size - 0x1000 (0x1FF6FA0). Found with PS2X_CODE_GUARD (write-protects the EE program area:
  writer 0x2200A0 erase(k) with strlen-k = -1 on a widget pointing into a dead stack frame), a stack walk
  of the guard dump, and a watch on heap+0x1C (sentinel at 0x1FF6FA0). Fixed: sp = top of RAM.
- Note: ps2ResolveGuestPointer (stub helpers) maps 0x40000000-0x7FFFFFFF to address 0 while generated
  code masks with 0x1FFFFFF; only garbage pointers hit it, left as is.
- New debug: `PS2X_CODE_GUARD=<s>`, `PS2X_CODE_GUARD_DUMP=<file>`, PS2X_SPU_STATS key-on/upload logs,
  [iop:ee-code-write], [IOP:rpc] registrations, PS2X_SIF_DESTLOG, PS2X_IOP_WATCHREG.

## Run 24 (2026-10-24): VU1 speed, Ninja, clang
- VU1 AOT: helpers force-inlined; images with D/T bits compiled (export when FBRST enables them); the
  second microprogram at 0x2000 compiled (region_starts); programs split into 64-pair chunk functions
  with a dispatcher. Cross-block JR (0x2000 program -> low block) still exports to the interpreter: with
  it compiled, PS2X_VU1_VERIFY reported vf13.x mismatches (open bug).
- Profiling pitfalls: generated code had no PDB symbols, so samples landed on unrelated names
  ("std::atomic<long>::operator long", std::array::operator[]); fixed with /Z7 and no PCH for vu1_*.cpp.
  PS2X_VU1_AB=all A/B in one run: compiled ~2.5x faster than the interpreter.
- Build: ReleaseMode.cmake used /GL + /LTCG (+ /OPT:ICF): link.exe regenerated code for the whole game
  (20-40 min, partly single-threaded). New option PS2X_ENABLE_LTO (off in ninja/clang modes).
  VsDevCmd telemetry kept the log file locked after vcvars64 (VSCMD_SKIP_SENDTELEMETRY=1).
- clang-cl + Ninja + lld-link (VS components installed): field ~28-32 vsync/s vs ~16-20 for MSVC with
  LTCG, VU1 verify 0 mismatches over 2.1M runs; incremental build + link in ~3 min. Now the default.
- Runtime: M toggles audio mute, PS2X_AUDIO_MUTE=1 starts muted.
- Cross-block JR found with PS2X_VU1_VERIFY traces (VU1RECOMP_TRACE=1): not the JR itself but
  vu1recomp sign-extending the IADDIU/ISUBIU 15-bit immediate (IADDIU vi1, vi0, 0x47FF became -1 at
  0x2038, IBLEZ at 0x2060 went the wrong way). Then runs ended one cycle early: Vu1Exec::finish now waits
  for register writes in flight like flushPipelines. Result: 0 mismatches over 2.1M runs, every run
  compiled (the 0x2000 subroutine is called by JALR at 0x2C0 and returns by JR at 0x2A00), field
  ~46-48 vsync/s (clang, before the finish fix; final measurement pending).
- Clean clang build with the finish fix (incremental, 150 s), -Fast run 240 s: field ~40-48 vsync/s
  (game ~20-23 fps) with vif1ms ~3.6 s per 5 s window and vu1ms ~5-12 ms. A scene with the full-screen
  red blur effect (camp, rider in the foreground, frame dump frame_47) drops to ~8 vsync/s (game 4 fps),
  vif1ms ~4.5-4.8 s: VIF1/GS path, not VU1 code, is the bottleneck there.

## Run 25 (2026-10-24): VIF1/VU1 on their own host thread (PS2X_VIF1_THREAD=1, off by default)
- Profile of the blur scene (PS2X_VIF_PROF/PS2X_VU1_STATS): ~3.1 s of each 5 s is VU1 microcode run from
  MSCNT, ~0.37 s DIRECT; vu1ms in [run:fps] does not include MSCNT runs. So the bottleneck is VU1 itself,
  not the VIF1 unpack or the GS.
- Change (sfexa-runtime.patch): VIF1 DMA data is queued to a worker thread that runs VIF1 + VU1 + PATH1/2
  GIF; the EE waits for it (waitVif1Idle) on GIF/VIF1 register access, VIF1 FIFO, VU1 memory mapping,
  GS privileged registers, GIF DMA and gs() access. VIF1 DMA completes at kick time (deviation: an i-bit
  stall would see the DMA already done; not used by this game).
- Cold start, run_ng -Fast 180 s, blur/field scenes: on ~7-13 vsync/s (mostly 9.4-9.7), off ~8 vsync/s
  (flat). No crash or hang; vif1ms stays ~4.5 s per 5 s in both, i.e. the worker is busy almost all the
  time and the EE mostly waits for it: gain ~15-20%, noisy. Kept opt-in until graphics are checked frame by
  frame against the off path.
- Next: make VU1 itself faster in these scenes (the AOT code of the blur image, cycle bookkeeping), the
  thread only hides the EE share.
- Frames (run 25): vt_on dumped 20 frames, vt_off 35; dumps are time-based, so pairs are matched by scene, not pixel-diffed. vt_on frames 10/14/17/20 (field fight with tutorial box and damage numbers, forest, village, blur light shafts) look correct, same as the matching vt_off scenes (e.g. village: on 17 / off 20). No missing geometry, flicker or torn HUD seen.

## Run 26 (2026-10-24): all VU1 images compiled ahead of time; blur scenes ~8 -> ~36-46 vsync/s
- Host profile of the blur scene (PS2X_HOST_PROF, thread off): ~75% in the VU1 interpreter
  (calculatePairReadyCycle 34%, commitReadyPipelines 15%, VU1Interpreter::run 6.5%, ...). PS2X_VU1_STATS:
  noProgram grew ~240k per window: 9 code images had no AOT program, the hottest fd634147c057a335
  (MSCNT@0x328). Earlier dumps (game\vu1) had only the 8 images seen before the blur scenes.
- Fix: PS2X_VU1_DUMP over a full -Fast run -> 16 images; copied to game\vu1 (owner's data, not committed);
  vu1recomp: 8 of 8 new images compiled. No runtime code change (build.bat already compiles game\vu1\*.bin).
  c334413d85c15d85 was listed once in an earlier run but not dumped or seen again.
- Cold start, run_ng -Fast, PS2X_VU1_STATS=1:
  - thread off, 180 s: field/blur ~36 vsync/s (game 16-20 fps), was ~8; noProgram=0 over 19.5M runs.
  - PS2X_VIF1_THREAD=1, 180 s: ~42-46 vsync/s (game 19-22 fps), noProgram=0.
  - PS2X_VU1_VERIFY=1, 240 s: 0 mismatches over 590k+ verified runs (incl. the new images), no crash.
  - Frames (aot_on frame_25, aot_off frame_35, village with light shafts): identical-looking, correct.
- Rule: when a new scene logs "[run:vu1] no compiled program for image X", dump it with PS2X_VU1_DUMP,
  copy the .bin to game\vu1 and rebuild.
- vif1ms stays ~3.9 s (off) / ~4.3 s (on) per 5 s: VIF1+VU1 is still the busiest path; next targets are
  Vu1Exec per-instruction cycle bookkeeping and the XGKICK per-byte copy.
- Follow-up (run 26b): PS2X_VIF1_THREAD now defaults to on (sfexa-runtime.patch, ps2_memory.cpp;
  PS2X_VIF1_THREAD=0 turns it off). First cold run with the default: thread started, but a dialogue scene
  with a blurred background (Toma, frame_14) ran at ~11 vsync/s with 5 more uncompiled images
  (30ccbb672866ea31, 5a3fb8bf8deb467d, 5e23d974f4d7813c, c29e179a15130bed, c334413d85c15d85). Dumped,
  added to game\vu1 (21 images), compiled 5 of 5.
- Cold start, default settings, 200 s: ~53-57 vsync/s (game 20-24 fps) through field and Memory Stone
  tutorial (frame_34 correct), noProgram=0 over 18M runs. PS2X_VU1_VERIFY=1, 240 s: 0 mismatches over
  4.85M runs, no crash. vif1ms ~4.2 s per 5 s: VIF1/VU1 is still the limit for game fps.

## Run 27 (2026-10-24): stable 30 fps in gameplay (emulated); live control; VU1 flag liveness
- Live control (PS2X_CONTROL, tools/windows/ctl.ps1): the runner reads pad.txt (buttons, sticks, waits) and
  saves a 320 px shot.png on request. run_ng.ps1 -Load copies the reference save C:\sfexa\memsave (made by
  a -Fast run at the village Memory Stone; owner's data, not committed) and drives Title -> Load -> slot 1.
  village.ps1 = load + walk. In this game the left stick walks, the d-pad does not.
- Profiling (PS2X_HOST_PROF=owncallers on the EE, PS2X_HOST_PROF_VIF1 on the VIF1 thread):
  - EE 64-75% waiting in waitVif1Idle <- readIORegister(VIF1_STAT) <- sceGsSyncPath (the game syncs 3x per
    frame); the wait is correct, the VIF1/VU1/GS thread was too slow.
  - The profiler itself hung the game (user report "runtime fell"): it took heap locks while the sampled
    thread was suspended. Fixed: only GetThreadContext + unwind (SEH-guarded) while suspended.
  - PS2X_GS_STATS costs ~15% of the VIF1 thread (string-keyed counters): off for measurements.
- Fixes (sfexa-runtime.patch), village walk, game fps before -> after:
  1. paraLLEl-GS frame contexts 2 -> 4: every submit (pressure flush, present) waited for the GPU work of
     the context it reused (13.6% of the VIF1 thread). 25.3 -> 28.5.
  2. Present waits for the scanout copy outside the GS lock and shows the copy made one present earlier
     (two readback slots): the VIF1 thread no longer blocks on the window thread; host 30 -> 54-60 Hz.
  3. vu1recomp flag liveness: FMACs whose MAC flags no FMAND can see (walking back from each read until an
     FMAC >= 4 pairs back; program ends, JR/JALR and exits count as reads) compute value + clamp only (no
     double check, no flag queue). 64-97 of 91-121 FMACs per image. All 21 images read only FMAND/FCGET (in
     the shared 0x2000 code); status/clip stay exact. vif1ms 4.2 -> 3.5 s per 5 s, vsync 60.
- Measurements (cold start, defaults):
  - village walk (village.ps1): vsync5 = 60.0, eeframes = 90 (30 fps), game5 = 28.5-30.
  - run_ng -Fast 200 s (intro, tutorial, field, dialogues): every gameplay window vsync5 59.9-60.2,
    eeframes 89.6-90.4 (30 fps); menus/movies 180 (60 fps). Before this run the same blur scenes ran at
    ~8 vsync/s (run 25) and ~36 (run 26).
  - game5 (frames shown) stays ~29.3 of 30: the 60 Hz window loop is not locked to the emulated vsync, so
    about one game frame per second is never presented (display only; the game itself runs at 30).
  - PS2X_VU1_VERIFY=1 (village walk): 0 mismatches over 1.1M runs (flags excluded for programs without
    full flags, values/VI/memory/XGKICK packets compared).
  - PS2X_VU1_VERIFY=1 run_ng -Fast 240 s (cold start, New Game -> field): 0 mismatches over ~4.0M runs.

## Run 28 (2026-10-24): presentation locked to the emulated vsync; VU1 code ~36% faster
- Owner report: "not even close to a stable 30 fps", "a bottleneck somewhere else". Run 27 measured only
  the village load point; walking into denser views (cliffs, more NPCs/animals) dropped to 19-27 fps with
  the VIF1 thread saturated (~4.1-4.3 s busy per 5 s, ~83%; the rest is EE-only work between syncs).
- Presentation / frame pacing (sfexa-runtime.patch):
  - The window loop no longer runs on raylib's own 60 fps timer: the EE scheduler wakes it on every
    emulated VBlank (sfexaNotifyVBlank -> condition variable, 50 ms timeout keeps the window live), so each
    field is latched exactly once. PS2X_PRESENT_PACING=0 restores the timer.
  - [run:fps] gains missed= (emulated ticks the window skipped) and presents= (window frames); host= is now
    counted by the loop itself (GetFPS assumes raylib's timer). Result: presents = 300 per 5 s, missed = 0,
    game5 = 29.9-30.1 wherever the emulation holds 60 vsync (was ~29.3 shown with the timer).
  - [run:host-hitch] / [gs:present-hitch] (stderr): a host frame or GS present > 50 ms, by step. Seen only
    around loads (save -> field): GL swap 324-484 ms, paraLLEl-GS flush 74 ms. Not fixed yet.
- VIF1/VU1 thread (village load point, same 42,300 VU1 runs per 5 s: vif1ms 2.97 s -> 1.89 s):
  1. XGKICK runs lazily in the compiled code (Vu1Exec::syncKick): caught up to the current cycle only
     before a store into VU memory, at the XGKICK stall/next XGKICK and when leaving the code, instead of
     one progressXgkick call per cycle; progressXgkick copies a qword with one memcpy. (4.2 -> 3.0 s at
     the first view tested.)
  2. vu1recomp stall_bounds: forward analysis of max(ready - cycle) per register lane over the whole
     image; an interlock check is emitted only where a write can still be in flight (vf checks 18,413 ->
     2,818; vi/acc writes have latency 1 and never stall). The compiled code is entered only with every
     write landed (VU1Interpreter::run checks the ready arrays, else the interpreter runs that slice), and
     JR/JALR reach only entries and BAL/JALR return addresses in compiled code (others go to the
     interpreter). VU1RECOMP_ALL_STALLS=1 keeps every check.
  3. FMACs without flags on 2+ lanes compute all four lanes with SSE (Vu1Exec::V4, N4 = vector
     normalize); FMACs with flags use Vu1Exec::fmacExact4 (AVX: exact result in double, flags from compare
     masks; a product of two floats is exact in double, so FMA contraction cannot change it).
     VU1RECOMP_VECTOR=0 = per lane. 2.41 -> 2.19 (with 4) -> 1.89 s.
  4. Vu1Exec::nextDue: tick() compares one cycle instead of testing flags/Q/P queues; advanceTo and finish
     jump to the next commit instead of ticking through stalls.
  5. DMA chain buffers are reused (thread-local pool) instead of a new growing vector per chain (EE side).
- Measurements (cold start, defaults):
  - village walk, denser views: game5 29.9-30.1, VIF1 ~2.8 s busy per 5 s at ~62,000 VU1 runs (was 27 fps
    at 4.3 s); run_ng -Fast 240 s: every gameplay window 29.9-30.1, missed 0.
  - PS2X_VIF1_THREAD=0 still holds 30 (vif1ms 1.87 s).
  - PS2X_VU1_VERIFY=1 (village walk) after each step: 0 mismatches (0.9M, 1.5M, 1.77M, 1.1M, 1.1M runs);
    also with VU1RECOMP_EXACT_FLAGS=1 (mac/status/clip compared, fmacExact4 on every FMAC): 0 of 1.1M.
- Noise noticed, not new: thousands of "[ee:dormant-at-0] thread -1 from 0x0" lines per run on stderr
  (already in runs before 27).

## Run 29 (2026-10-24): heavy field 23 -> 28.5-30 fps; GS thread; window refresh at the monitor rate
- Owner report: (1) frame pacing in the RivaTuner overlay jumps between 30 and 60, (2) the open field past
  the village (also where New Game starts, run_ng -Fast) is heavier than every scene measured before:
  89,000-118,000 VU1 runs per 5 s, 23-24 fps, (3) the build needs AVX2 (/arch:AVX2 from upstream
  ReleaseMode.cmake, PR #107), too high for weak PCs - not done yet.
- Reference save C:\sfexa\memsave_heavy (village.ps1 -Save): loads at the village Memory Stone; the field
  is east along the cliff path (frames of the owner's walk, frames_route2_*).
- VIF1/VU1 thread, field, vif1 ms per frame ~37 -> ~30 (fps 23-24 -> 27.8):
  1. vu1recomp flag liveness counts stall cycles: a MAC flag write stays visible to an FMAND until 4 cycles
     after it, and a stalled pair delays it by up to the stall bound of its reads (max_stall, from
     stall_bounds; fdiv/efu/xgkick/WAITQ/WAITP pairs count as unbounded). 77c8: flagged FMACs 27 -> 23.
  2. VIF UNPACK fast path into VU1 memory (cl >= wl, every format except V3 with vn != 3 split rows):
     whole-run decode, mask/row/col applied only when set.
  3. Overheads: MXCSR rounding mode in VU1Interpreter::run instead of fegetround/fesetround; PS2X_GS_STATS
     checks cached; paraLLEl-GS stats timers only with PS2X_GS_STATS; observeGIF skips tags without A+D;
     GIF arbiter passes a packet straight through when nothing is queued; Vu1Exec::finish no longer ticks
     while an XGKICK drains.
- GS thread (PS2X_GS_THREAD, now default): GIF packets processing (paraLLEl-GS command stream, FINISH waits)
  moved off the VIF1 thread: field 27-28 -> 29.2-30 fps at ~116,000 VU1 runs per 5 s.
- Window pacing (owner: host 30-60 in RivaTuner):
  - Cause 1: the window presented once per emulated VBlank; VBlanks come in bursts when the EE waits for VIF1.
    Now the swap waits for the monitor (vsync) and shows the newest latched frame (PS2X_PRESENT_PACING).
  - Cause 2: the window then still ran at ~110-118 Hz on a 239 Hz monitor (and at 30 with the first GS
    thread build): each refresh went through PS2Runtime::gs(), which waits until the VIF1 thread has drained
    its queue (busy ~80% here), and latched the frame itself (GPU sync + readback while the GS thread works).
    Now the GS thread latches the frame in queue order at every emulated VBlank (the EE scheduler queues the
    request through gsNoVif1Wait()), and the window only copies the newest latched frame (latchCount).
    hostms showed the wait: upload 4.0 s per 5 s before, 0.05 s after.
  - Frame textures: ring of 3 (no measurable change, kept).
  - Periodic spikes in the overlay were PS2X_FRAME_DUMP (PNG every 300 window frames, ~46 ms each), a
    test-run setting only.
- Measurements (defaults, field):
  - heavy save, field: game5 28.4-28.6 (29.2-30 in earlier runs at a similar spot), host 240 (monitor 239 Hz),
    owner: fps and frame time graph fine now.
  - Host CPU: GS thread 86%, VIF1 82%, EE 35%, window 13% (~2.2 cores; was ~1.2 without the GS thread);
    owner sees the CPU package at > 65 W. Next: GS thread cost (packet copies into the queue, 60 latches/s
    with GPU sync + readback).
  - Cold start run_ng -Fast 100 s (New Game -> field): no errors, game5 26.3-26.6 at ~104,000 VU1 runs, host 240.
  - PS2X_VU1_VERIFY=1 run_ng -Fast 200 s (cold start, New Game -> field): 0 mismatches over ~4.46M runs.

## Run 30 (2026-10-24): host CPU - GS queue wakes the GS thread per batch, not per packet
- Cold-start memory card: C:\sfexa\memtest (run_ng's PS2X_MC_ROOT) was deleted in a cleanup by mistake and
  recreated empty (mc0, mc1); the game creates its options file on the first boot and run_ng -Fast reaches
  the field as before. A copy of memsave with only the options file (C:\sfexa\memtest_opt) gets stuck in an
  MC GetInfo loop at pc 0x1b2ba0 instead - keep the cold-start card empty.
- Measuring: HostProfiler prints each runner thread's id once at start ("[host:thread] host:prof:gs tid N",
  also :vif1 and the EE thread) so Get-Process thread CPU maps to them; with PS2X_HOST_PROF_GS each 10 s
  block also gives the sampled thread's own CPU and kernel share, and "[gs:queue]" items/s + sleeps/s.
  The sampler pauses its thread every ms, so CPU numbers are taken without it (Get-Process threads).
- Finding: the GS queue carried ~205,000 GIF packets/s (~52 MB/s) in the field, and the GS thread went to
  sleep ~160,000 times/s: every packet woke it (notify_one) and every processed packet notified the idle
  CV. The samples show this as "waiting" (ZwWaitForAlertByThreadId 66%, SleepConditionVariableSRW 22%),
  but each wake/sleep pair costs CPU on both sides.
- Change (gs_frontend.cpp, sfexa-runtime.patch): producers append packets to the newest queued batch (up to
  64 KB; each part keeps its size and GIF path, processed one by one as before), and only wake a sleeping
  GS thread once 32 KB are queued. The GS thread also wakes for a latch request (every emulated VBlank),
  waitGsIdle, a queue-full producer, a guest read of a GS privileged register (CSR FINISH/SIGNAL polls go
  through sfexaKickGsThread), or after a 4 ms timeout; it then drains the whole queue. The idle CV is
  notified only when someone waits on it. PS2X_GS_BATCH=0 wakes it for every packet again (comparison).
- Measurements (Get-Process per-thread CPU, 15 s windows, same build, PS2X_GS_BATCH=1 vs 0):
  - memsave_heavy at the village Memory Stone (~42,000 VU1 runs per 5 s, 30 fps both):
    total 1.07 -> 0.81 cores; GS 35% -> 14%, VIF1 31% -> 27%, EE 28% -> 27%.
  - run_ng -Fast, New Game field at 50-95 s (~28,000 VU1 runs per 5 s, 30 fps both):
    total 1.03-1.09 -> 0.78-0.81 cores; GS 35% -> 11-12%.
  - Not re-measured: the heaviest field spot (~100,000+ VU1 runs per 5 s, where run 29 saw GS 86% / VIF1
    82% / ~2.2 cores); today's -Fast route stopped at a lighter spot and the live walk east from the
    Memory Stone got stuck on the cliff path.
- PS2X_VU1_VERIFY=1 run_ng -Fast 120 s: 0 mismatches over ~1.57M runs. Cold start -Fast: no errors.

## Run 31 (2026-10-24): 60 fps experiment (PS2X_60FPS=1, overrides/sfexa_60fps.cpp)
- PCSX2 patch database (PCSX2/pcsx2_patches): SLUS-21567_C3F67CAF.pnach has only a widescreen hack
  (0x1ABBD8/0x1ABBE0 FOV words, 0x2B9560 minimap); no 60 fps patch for any region.
- Frame pacing: the VSync callback 0x1A1DE0 counts VBlanks at gp-0x6DF8; the main loop's frame wait 0x1A23F0
  spins until the count reaches the frame interval gp-0x7FEC. Set by 0x1A2660 (state machine 0x1B6DF0:
  1 in menus / some events, 2 in the field and battles), read by 0x1A2650 in 34 places as the frame's
  time step (timers subtract it, durations divide by it, speeds multiply by n/60).
- Override (game override, off by default): PS2X_60FPS=1 registers a host 0x1A2660 that clamps the
  interval to 1. Results:
  - field and battle run at game5 60 (VU1 runs per 5 s double, ~54,000 on the -Fast route); our host keeps up.
  - walking speed is right: same position after a 3 s stick hold at 30 and 60 (memsave_heavy, village).
  - NOT right yet: the -Fast route's tutorial battle (player mostly standing, cross every 20 frames) ends
    in GAME OVER after ~15-20 s of battle at 60 vs ~50 s at 30 (frames_d30_162719 / frames_d60_162859):
    some battle logic counts frames (enemy attack rate, contact damage per frame or invulnerability
    frames). Needs finding before 60 fps can be offered.
- Battle at 60 fps (run 31b). Player HP found by RAM snapshots (new: ctl.ps1 ram -> PS2X_CONTROL ram.req):
  0xC65E14 (copy 0xC661EC; actor struct, HP +0x14 / max +0x10 of the block at actor+0x480) in the -Fast
  tutorial battle (160 max). PS2X_WATCH (now with t= seconds and PS2X_WATCH_MAX) at 30 vs 60 fps:
  the HP write sequence is identical value for value (damage -4/-3 from 0x22ECE8 in the hit calculator
  0x22DA80, regen +1 from 0x1C8D98), but every event comes at exactly half the wall time at 60 fps
  (regen every 1.566 s -> 0.783 s; first hits 2.90/3.10/3.33 s -> 1.45/1.55/1.67 s).
  => the battle simulation (enemy AI and attack cadence, regen) advances once per update, not by the
  interval; only some systems (walking, the 34 readers of 0x1A2650) scale by it.
- Regen 0x1C8D10: accumulator (+0x166C of the 0x1B2D40 block + 0x2A40) += 0x2E3240() each update,
  HP += int(int(acc * 0.001) * 1/30) - hard-coded 30 updates/s (0x3D088889). Only 7 such 1/30 constants
  (13 functions) and 11 1/60 ones exist; the frame-counting parts (AI timers, motion playback) are not
  greppable and have to be found one by one (next: the motion/animation frame advance).

## Run 32 (2026-10-24): 60 fps, finding frame-locked code systematically
- Main loop 0x1A3F10: 0x1A2320 frame begin, 0x1A3BB0, 0x1A4090 (pad 0x1A3F80 twice, scene update
  0x1B2BA0 -> scene table 0x3CFC40, 16 bytes per scene: init / enter / update / exit; scene 2 = game,
  update 0x1B6DF0), 0x1A3BE0, 0x1A2360 frame end + wait 0x1A23F0 (also counts frames at gp-0x6DF4).
  Gameplay state 0x1C of 0x1B6DF0 (jump table 0x44DC10) = 0x1B85A0: ~100 subsystem calls, logic first
  (pad/AI/characters 0x1C4FE0/objects 0x1BDA40/scripts 0x1B9B30 ...), drawing after (0x1C5280 ...).
- Method (new debug tools, all in overrides/sfexa_60fps.cpp or the runtime patch):
  - <ctl>/fdump.req: EE RAM at the end of 8 consecutive updates (hook on 0x1A2360). fdiff8: words with
    a constant per-update step at 30 fps; same step at 60 fps = frame-locked, half step = time-scaled.
    Tutorial battle, before fixes: 34 frame-locked words (ints +1/-1, floats +1.0 / 0.25 / 1/600).
  - PS2X_WATCH="a+b+c+d@N": up to 4 words at once (DR0-DR3), each (word, writer) reported once.
  - PS2X_60FPS_TRACE=addr[r],...: one line per game tick keyed by the scene state timer, so 30 and 60 fps
    runs line up tick by tick (r = float).
- 60 fps mode now keeps the requested interval and ticks at it:
  - gated functions run on every 2nd update only (the game's 30 Hz), seeing step 2: scene state timer
    0x1B6D50, script tick 0x1B9B30 (event + enemy scripts; the VM 0x205350 does var += n per update),
    status/regen 0x1C8D10, status durations 0x2270D0, facial expressions 0x1D7FF0, effect managers
    0x292010 / 0x291580 / 0x293000 / 0x292AA0. PS2X_60FPS_GATE=addr,... adds more for experiments.
  - motion playback 0x196E40 (frame += speed) and blending 0x1963F0 (blend += rate) advance by
    speed * step / requested: animations keep their speed and end on time, drawn at 60.
  - 0x1A2650 returns the requested interval inside gated code.
- Results (tutorial battle, -Fast route, cold start):
  - state tick counts now match 30 fps (state 0x1C: 886 ticks in both runs, state 44: 321 vs 324);
    regen every 1.567 s (30 fps: 1.566 s, before: 0.783 s); fdump: 34 -> ~13 frame-locked words left
    (the rest: global counters 0x3CBCAC / gp-0x6DF4, thread stats, and enemy-side ones).
  - NOT matching yet: character movement. Per-tick trace of the boar (character 12 at 0xC6DA80, pos
    +0x520): 30 fps walks 20.26 units per tick from tick 66; 60 fps steps once at tick 60, waits ~40 ticks,
    then runs 38.5 per tick (2x). Position writers (0x1BEA50, 0x1C6040, 0x1CDE20, 0x1D03E0, 0x1F7060,
    0x1F8280) and the action handlers (0x1D1430 -> 0x1F7640 / 0x1F9750 ...) move a per-update distance
    with sub-stepped collision and keep their own per-update counters: dozens of action functions.
  - Cold start at 60: game5 59.99, no errors, battle reached.
- Conclusion: scaling every system by the step can only approximate the original (action timers,
  per-update RNG and collision sub-steps would all need patching). Exact behaviour needs the whole
  logic at the game's 30 Hz and 60 Hz drawing by interpolation (node matrices of model instances:
  instance +0x10, stride 0x60/0xA0/0xE0 by type +0xC, drawn by 0x1914B0; camera; positions +0x520).

## Run 33 (2026-10-24): native 60 fps, step 2 (owner: no interpolation, same game at 60 updates/s)
- Runtime finding: a recompiled function does not always return to its host caller. A due EE scheduler
  checkpoint or a jump into another function unwinds the host stack, and the guest resumes later from
  ctx->pc (dispatchGuestBranch). Wrappers that "undo after the call" silently broke for non-leaf functions
  (gating depth, scaled fields). Fix in overrides/sfexa_60fps.cpp: wrappers point the guest return address
  at a return pad (0x1B6D38, nop padding between two functions, own function-table slot) and undo their
  changes there, when the guest really returns (callFramed / Frame stack).
- New native-60 pieces (all in the override, PS2X_60FPS=1):
  - character physics 0x1C6040 (block chara+0x720: gravity +0x18 = 4.2, damping +0x1C = 0.86, vy +0x34,
    speed +0x14 with 0.93 ground friction, direction +0x30/+0x38): each update moves half of the tick's
    displacement through the game's collision code; velocities change once per tick with the game's own
    gravity / damping / friction, so positions and velocities at every tick equal 30 fps.
  - attack move 0x1F7060 (distance = attack +0x84 * motion speed (chara+0x20 -> +0x1C) * chara+0x554 per
    update): motion speed scaled for the call -> the boar's charge is 20.26 units per tick as at 30 fps.
  - enemy move 0x1F8280 (f12 > 0 = distance per update) scaled; enemy move action 0x1F9750 step counter
    (block +0x6F0: +6 steps / +8 duration) advances per tick.
  - event object update 0x1BC3A0 (class 0x190, descriptor 0x3CFCE0) gated: it ticks a script.
  - fade / caption manager 0x1DFB90 (gp-0x6D08): level +0x1C moves by half the rate per update (smooth),
    step counter +0x10 (calls 0x1E01F0 per step) and counter +0x28 advance per tick. Scripts wait on it: the
    boar's script started 6 ticks early because of it (found by gating halves of the state 0x1C calls).
- New debug tools: PS2X_60FPS_TRACE_RANGE=addr,bytes (changed words of a range per tick),
  PS2X_60FPS_CALLERS=addr (first 200 calls: return address, a0, scene state / timer, tick, gated depth).
- Result (tutorial battle, -Fast, tick traces 30 vs 60): scene timer, scripts, boar activation tick,
  boar AI counters, motion frames (0.5 per tick), charge speed and HP regen match. Still diverging: the
  charge starts one update (half a tick) early at 60, so the boar runs exactly 7.17 units (half a step)
  ahead, and later contacts / hits drift from there (973 of 1037 ticks differ in the trace; before this
  run the boar ran 2x).
- Next: find what starts the charge on a non-tick update (action change 0x1D1430 / 0x1F7640 decided per
  update; the decision functions must run on ticks only while movement stays per update), then repeat the
  trace comparison until positions match at every tick; then the player's actions, camera, object system
  (0x278900 classes), effects.

## Checkpoint (2026-10-25): save the native 60 fps experiment after run 33
- Reviewed C:\sfexa layout and notes; preserve the accumulated runs 31-33 changes: game override,
  runtime watch / RAM-dump diagnostics, ctl.ps1 ram command and the updated function map.
- Updated STATUS.md resume point and notes/60fps.md: native 60 without interpolation remains the owner's
  direction; next is the half-tick early boar charge start (0x1D1430 / 0x1F7640), then player actions,
  camera, object classes and effects. Existing run records retain their dates and measurements.
- Validation: runtime patch parses with git apply --numstat; ctl.ps1 passes the PowerShell parser.
  No new build or cold-start gameplay run in this documentation / checkpoint session; run 33 results
  are historical evidence, not a fresh validation of this checkpoint.

## Run 34 (2026-10-25): missing tail-call entries; manual verification pending
- Latest run.log stopped at JALR 0x2D8368 -> 0x2D8160, then game5 / eeframes fell to zero.
  find_code_pointers.py missed argument-setting thunks (lui aN, hi; j target; addiu aN, aN, lo).
  Added that shape and bounded these thunks after the delay slot; regenerated the pointer and fixed maps.
- Eight new entries: 0x113500, 0x113708, 0x2D8160..0x2D81A0 (step 0x10), 0x3214E0. Checked all eight
  against ELF instructions / map ends; 0x3214F0 stays separate. Coverage: 560542/642341 words (87.27%).
- Recompilation succeeded (same 38 errors in data at 0x43ED80); clang runner build succeeded.
  Cold start with a fresh card stayed in MC GetInfo; a second cold start with a copy of memsave reached
  a 3D scene (~30 fps in the last instantaneous samples), no missing-target reported during the test.
  Original failing route has not yet been reproduced; the owner is walking to that location manually.
- Owner: keep previous runners for rollback. tools/windows/backup_runner.ps1 saves a dated exe beside
  its DLLs before subsequent builds (build.bat and build_blockers_local.cmd).
- Owner: no automatic window close. Removed the 100-second close / kill timer from
  tools/windows/check_blockers_local.ps1; it now returns the PID and leaves the window running.
- Manual run (run_blockers_manual.log/.err): owner reports corrupted dialogue textures, then a black
  screen after rapidly skipping all dialogue with Start. No missing-target in this run; EE updates
  continue (~180 sceGsSyncPath/s), vsync ~60, game5=0 and vu1calls=0 after the transition.
- Two read-only RAM snapshots (tools/windows/dump_runner_ram.py, generated/ram_black*.bin) while the
  same process stays alive: scene 0x495800=2, game state [0xC657C0+0x14]=0x24, scene timer advances;
  loader 0x493A00=3. Transition script manager 0x4C4DC0 remains state 3; nested VM context 0x175ED40
  stays at PC 0x17564A8. Script native 0x0A maps to 0x207EF0 (yield one update); preceding native
  0x10A maps to 0x20ED70 -> 0x220910 (thunk to text/dialogue update 0x220290).
  This is a separate live script wait, not the earlier missing 0x2D8160 dispatch. Root cause of the
  dialogue corruption / wait remains under investigation; do not claim the original route verified.
- Owner requests manual input only in check_blockers_local.ps1. Removed all scripted button
  sequences (including save-load navigation / Start skips) and clear inherited PS2X_PAD_SCRIPT at launch;
  -DialogTrace enables diagnostics without pressing buttons. Existing processes retain their launch settings.

## Run 35 (2026-10-25): VIF DIRECT continuation across input buffers
- Owner also reports corrupted letters / dialogue frames and character sprites. Diagnostic Start-skip run
  (run_dialog_skip) returned from dialogue state 0x24 to gameplay 0x1C several times, then went black
  in menu state 0x1D (UI state 0 at 0x4C5D80). No missing-target; live GIF capture contained only the two
  PATH3 framebuffer copy / clear packets, no UI draws.
- Read-only inspection of PS2Memory (field offsets obtained with the build's clang-cl): VIF1 STAT=0xC00,
  CODE=0x800C1017, stalled=1, PATH2 cut remainder=0. Held data starts with RGBA-like texture words:
  the VIF parser has consumed pixels as commands and stalled on their high bit. Saved RAM / GIF / VRAM
  snapshots under generated/; closed the stalled diagnostic process after preserving them.
- Runtime defect: DIRECT/DIRECTHL clamped its requested qword count to the current input buffer and
  forgot the rest. A later buffer was parsed as VIFcodes unless the separate cut-GIF heuristic happened
  to recover it. Fix: persist the DIRECT byte count and mode, forward only payload until that count is
  exhausted, retain sub-qword fragments, delay an i-bit stall until the payload completes, clear the
  continuation on initialization / FBRST reset. Saved in sfexa-runtime.patch.
- Regression test: DIRECT and DIRECTHL split at 0/4/8/12/16/20/32/48/60 payload bytes; an RGBA word with
  the interrupt bit set must remain pixels, bytes arrive once, and the following MARK must execute.
  Before: fails (lost bytes, bogus VIF stall, missing MARK). After: all 18 variants pass.
- Local suite (sync VIF1/GS, CPU GS): 571/578 -> 572/578. Six pre-existing failures unchanged (three FPU,
  TEX0 dimensions, load/store image packet ownership, SetupThread metadata). Test-only link workaround
  /FORCE:MULTIPLE for duplicate MatrixIdentity/MatrixMultiply in raylib/SDL; runner uses normal linking.
- PS2X_DIALOG_TRACE=1 adds entry-only dialogue/state probes in the game override (no timing/logic fix).
  Previous runners saved beside their DLLs. Final clang runner build succeeded; exported patch checked
  by applying it to the reconstructed base and comparing all four modified files exactly.
- Started run_vif_direct_fixed (manual input only, copied reference card, no close timer, dialogue trace
  enabled). Owner's route confirmation pending; this run is not yet evidence that every UI defect is gone.

### Run 35 follow-up (2026-10-25)
- Owner confirms the black screen persists with the DIRECT continuation fix; it is not a verified fix for the gameplay blocker.
- Previous runner already exited before live inspection. Last log still shows EE/DMA activity but zero VU1 calls. Started a fresh manual-only run, run_black_followup.log, for a live memory snapshot. Updated diagnostic offsets against the current compiler record layout (PS2Memory size 1888).


### Run 36 black-screen snapshot (2026-10-25)
- Owner reproduced corrupt dialogue textures and black screen in PID 18400. Read-only live snapshot: VIF1 STAT=0xC00, CODE=0x800C1017, stalled=1, GIF continuation remaining=0; stalled queue already 903565076 bytes, beginning with pixel-like RGBA data. Previous DIRECT continuation fix does not resolve this route.
- Saved generated/ram_black_followup.bin and control GIF/frame captures. Closed the captured process to release the executable; preserved runner backups. Added opt-in PS2X_VIF_CAPTURE bounded history (64 blocks, max 512 KiB each), dumped on VIF IRQ with command offset metadata. Runtime patch reconstruction verified; runner build passed. Fresh manual-only diagnostic run: run_vif_capture.log. Root boundary loss remains under investigation.


### Run 37 captured VIF stream (2026-10-25)
- Bounded capture saved 64 input blocks (29174584 bytes). Offline command walk independently reaches the same IRQ as runtime: CODE C22B6000 at stream offset 4B234 in a 3278D8-byte input block. At 4B1DC a valid UNPACK 6C020200 consumes 32 bytes; offset 4B200 contains 55424300/00040046/0D188000/3152B100 instead of the expected next command sequence. This differs from the earlier pixel IRQ but confirms the parser encounters non-command data.
- CBUF marker 46554243 is used by guest buffer allocation wrappers (for example 1AACF4/1AAD04 -> 1A15F0). It is a source/provenance lead, not proof of an allocator bug. RAM snapshot from the same process saved as generated/ram_capture_same.bin. Added opt-in DMA source-span and RAM capture on matching header bytes (max eight records), preserved backups, rebuilt runner, verified runtime patch reconstruction. Manual-only source diagnostic launched as run_dma_sources.log.


### Run 38 exit on overwritten code (2026-10-25)
- Owner passed the previous black-screen section, still with corrupt character textures, then reported an exit at the next section. The log shows a caught execution error, not a Windows native crash: JAL at 0x00102D48 changed from 0x0C043198 (target 0x10C660) to 0x1E1E3C42. Runtime rejected the invalid rewritten branch and shut down cleanly. VU1 calls were still active shortly before exit.
- No matching DMA source capture files were produced in this run. Confirmed EE code corruption; relationship to texture and VIF corruption remains unproven. Existing hardware write watch now targets 0x102D48; existing code-page guard enabled after 15 seconds with first-write RAM dump. Manual-only runner restarted as run_codewatch.log; no rebuild or behavioral bypass.


### Run 39 DMA provenance (2026-10-25)
- Black screen again; DMA capture succeeded. Input stream offset 4B200 maps to EE RAM 01314E70, inside source span 01313640+2E60 referenced by DMA tag 006C0620 (raw tag QWC=02E6, ID=REF, ADDR=01313640). Snapshot already contains malformed 55424300/00040046/0D188000/3152B100 at 01314E70 before VIF parsing. Source corruption is confirmed; DMA address alignment is valid for this span.
- Code guard did not report code writes before this black screen. Saved live RAM despite split protected regions after adjusting the read-only snapshot scanner. Closed captured stalled process and restarted one manual runner with hardware watches on 01314E70, 01314E74 and 00102D48. No repair claimed.
- Owner requested autonomous monitoring. Enabled thread heartbeat geofortress-runner once per minute, quiet while unchanged and reporting actionable new captures/errors. Manual game inputs remain disabled in scripts.


### Run 40 monitoring result and session outcome (2026-10-25)
- Source-watch run initially recorded valid writes to 01314E70/74 (20000000/00000040 at EE PCs 1301C4/1301D8), then later valid command writes at 130110/130128. These observations did not identify a corrupting writer.
- Monitoring subsequently detected VIF1 IRQ 800B121B at input offset 3E2A8, with no DIRECT or GIF continuation outstanding, zero VU1 calls and a growing stalled queue. Saved generated/ram_sourcewatch_black.bin and generated/vif_sourcewatch_capture.bin. Offline walk reproduces the IRQ; a CBUF-like header occurs at stream offset 3E260 with a different preceding byte, so the narrow DMA marker trigger did not capture this instance.
- Blocker remains unresolved. No confirmed overall improvement; regression versus the starting runner has not been measured. Owner reported excessive token expenditure and dissatisfaction. Further experiments/builds stopped; geofortress-runner heartbeat deleted. No automatic rollback, no claim that the remaining diagnostic runner is stable.
- Notes had only been saved locally during runs 34-40, not committed/pushed. This notes-only checkpoint publishes the actual unresolved outcome; implementation experiments remain separate local changes.

### Run 41 resource-heap provenance (2026-10-25)
- Owner resumed blocker work, autonomous analysis without manual assistance. Previous runner was no longer present; started one cold diagnostic runner (PID 25316, run_heaproot.log/.err), watching 493648/49364C/89BE84. No button scripts, no close timer, no parallel runner. This uses the existing executable; no rebuild.
- Offline audit of run 39 DMA RAM: 376 raw CBUF occurrences, three unaligned actual linked headers at 1314E71/13156F1/1315B31. Descriptor 493640 has valid base 89BE80 / size 380000 / alignment 40, but invalid head 1040 and tail 31315B31. Rogue free block D1880 links to guest 31314E71 (physical 1314E71), explaining why allocator headers appear inside the VIF source. This is stronger provenance than the earlier isolated marker search.
- The original list from 89BE80 remains intact: 621 blocks, two free blocks, largest B6940. Do not infer simple heap exhaustion or an allocation leak from these snapshots. Cold-boot snapshot ram_heaproot_boot.bin instead has valid head 89BE80 / tail C1BA40, 524 blocks and largest free 13D140. Root watches so far show normal initialization/splits only.
- Added audit_buffer_heap.py and a bounded interpreter for the original ELF allocator instructions (replay_buffer_alloc.py). Healthy snapshot + request 1000 returns A44140 without changing the head. Controlled fault injection marks free blocks occupied only in an in-memory copy: the same request returns 40, writes the IBUF marker at zero and changes the head to exactly 1040, reproducing the observed invalid-head signature. An oversized 400000 request independently takes the same unchecked-zero path. These are mechanism tests, not a replay of the owner's actual allocation sequence.
- Added opt-in overrides/sfexa_buffer_heap.cpp (PS2X_BUFFER_HEAP_CAPTURE=path): inspect fresh entries to 1A1480/1A1530 and save the first invalid candidate before the original guest split writes RAM. It does not alter allocator logic and skips resumed entries. Compiler syntax check passed with the current clang-cl flags (only existing-style CRT deprecation warnings). Not built into the running runner, not a gameplay fix.
- Saved generated/heap_audit.json and RAM snapshots locally; no game data/captures staged. Initial cause of the invalid allocation result/root mutation remains unresolved. No repair or route validation claimed.

### Run 42 route result, audio and frame-rate regression (2026-10-25)
- Owner reports the previously failing section was passed without a hang, then a menu-selection-like sound while Toma swings his sword or stands idle, followed by a frame-rate drop. This is one successful traversal; the heap/texture corruption blocker is not considered fixed. Existing run_heaproot executable was used; no new build or behavioral change in this round.
- Inspected run_heaproot.log/.err through their latest available tails. EE ticks and DMA/GIF counters continue advancing (tick 187680, DMA 536047, GIF 51189). No new VIF IRQ or execution error appeared in the inspected tail; this does not establish that the whole run is error-free. No numeric FPS measurement is available from these excerpts.
- Earlier audio intervals had no underruns/drops, but later intervals do: up to 7 underruns and 2245 dropped audio frames per reported interval; latest line in=48088/s, out=47560/s, underruns=4, dropped=1973, queued=561. These are interval counters, not session totals. Audio starvation is confirmed; whether it causes the reported menu-like sound or follows the performance drop is unknown. SPU2 key-on tracing was not enabled, so no sound ID/source was identified.
- One warning reports synchronous compute compilation taking 8499.300 us, success=yes. This is evidence of a short compile stall, not proof of the sustained slowdown's cause. Repeated dormant-thread diagnostics and hardware-watch rearming remain possible overhead to measure, not an established explanation.
- Elevated process-state read did not execute: automatic approval review failed because of a usage limit, not an unsafe-action determination. No CPU/thread measurements were obtained and no approval bypass was attempted. Read-only log inspection remained available.
- Markdown correction: formatted `PS2X_CODE_GUARD=<s>` and `PS2X_CODE_GUARD_DUMP=<file>` as inline code in the historical debug-switch entry. The bare HTML s tag caused unintended strikethrough on GitHub; historical entries were not being withdrawn.
- No new guest function/address findings; notes/functions.md remains unchanged. Next investigation: correlate frame timing, audio buffering and diagnostic overhead, then capture key-on evidence for the unwanted sound. No scripted inputs, timer-based close or parallel runner introduced.

### Run 42 performance follow-up (2026-10-25)
- Full FPS-line extraction supersedes the earlier tail-only statement that numeric FPS was unavailable. Before the slowdown: game5 approximately 30, vsync5 approximately 60. Final seven intervals: game5 5.00 / 7.20 / 13.60 / 17.00 / 2.40 / 5.00 / 4.99; host loop stays approximately 230 Hz. In six of those intervals VIF1 processing occupies 3.29-4.69 seconds per approximately five-second interval. The low game rate is measured, not merely inferred from audio.
- Nine previously unrecognized VU1 image hashes appear near the transition to low FPS: ec8bff763f67cff9, a864497e421cdf33, cbe035f85cb97b7d, eb38d54cfe752650, 80c81bc66e940991, 82a7b0c7d20f0578, 3e88c2afffba584a, e66db2446a859452, 9223147fa34f0102. Runtime reports interpreter fallback. Whether these are legitimate new images or corrupted uploads is unknown; do not compile them blindly.
- Runtime source inspection: vu1ms/vu1calls instrument the MSCAL callback, but the MSCNT resume callback has no corresponding timing/count update. Low vu1ms therefore does not exclude expensive interpreted continuations. VIF1 elapsed time includes those continuations and any blocking inside processing; it is not a CPU-usage measurement.
- Added optional -Profile to tools/windows/check_blockers_local.ps1: enable VIF opcode timing, VIF1 sampling and VU image dumps; remove inherited hardware watch and pending watch request. Existing launch behavior remains the default. No game inputs or close timer added. Profile mode prepared only, not launched or gameplay-validated. Last run log ends with window-close request and normal shutdown.

### Run 43 missing VU1 coverage and runner rebuild (2026-10-25)
- Cold profile run_fps (PID 19696) reproduced low FPS without hardware watches or scripted inputs. Last interval game5=4.00, vsync5=8.00; VIF opcode 17 (MSCNT) consumed 4454 ms / 106294 calls per five-second interval. VIF1 sampling measured 90.8-91.7% CPU, dominated by VU1Interpreter::calculatePairReadyCycle (36.1-37.5%) and commitReadyPipelines (15.7-16.9%). Interpreter continuations, rather than the window's presentation loop, are the measured bottleneck.
- Saved all nine previously reported unknown images and additional variants: local corpus grew from 21 to 44 images. New images differ in low microcode regions; sampled instruction sequences also occur in the original ELF. All 44 images compile successfully with the existing generator. Stored disc-derived binaries only in ignored game/vu1 and generated/vu1_profile; no game data staged.
- Saved live RAM/frame via the control directory, then requested normal window close. Preserved old runner as ps2EntryRunner.previous.20261025_193434_625.exe. Incremental runner build succeeded with 44 registered VU1 programs; new exe size 69535744 bytes. No runtime guest-logic workaround or upstream runtime fix introduced.
- Verification cold start run_fps_aot_verify (PID 28108) reported at least 327680 compiled/interpreter comparisons with zero mismatches. This checks the programs reached so far, not every newly captured variant; verification executes the interpreter too and is not an FPS benchmark.
- Closed verification runner normally and launched one performance run_fps_aot_fixed (PID 28580), with image dumps/opcode profiling but no verification or hardware watches. Performance/coverage validation continues; no input script or close timer.
- Local incremental build now regenerates the complete saved VU corpus before syncing sources. Generator returns failure for empty input or partially unsupported corpus instead of silently succeeding with missing programs. Launcher adds optional -VerifyVu for comparison runs.
- Result: comparison log ultimately reached 786432 runs / zero mismatches. Performance run with the 44-image build reached the formerly missing images at approximately 30 game FPS / 60 vsync, versus approximately 4-5 FPS before. MSCNT fell from 4454 ms to approximately 745-1241 ms per interval. Five additional image variants appeared during continued traversal; saved and included them too. Final corpus/build: 49/49 compiled, successful normal link, old 44-image exe also backed up. Corrected local batch script to CRLF/ASCII with USERPROFILE expansion after its first retry failed to parse LF lines; successful 49-image build validates that correction.
- Final cold run: run_fps_final (PID 18444 at launch), without sampler, opcode profiler, hardware watches or interpreter comparison; image dumping retained for future coverage. Initial 3D intervals approximately 29.99 FPS / 59.99 vsync. Target-image coverage is being checked separately from startup FPS. Generator empty-corpus rejection tested: exit code 1 as intended. No claim that heap/texture corruption or unwanted sound is fixed.
- Final validation: all nine hashes associated with the original slowdown were reached in run_fps_final, with zero no-compiled-program/fallback reports. Last four five-second intervals game5=29.9947/29.9931/29.9951/29.9945 and vsync5=59.9893/59.9863/59.9903/59.9890. The measured missing-AOT slowdown is resolved on this traversal. Runner left open; no claim of exhaustive future-scene coverage or resolution of the independent corruption/audio bugs.

### Run 44 remaining VU1 variants / intermittent slowdown (2026-10-25)
- Continued run_fps_final later encountered four additional interpreter images: 3ac7a4e440173559, c64a6b6132e49ac5, d87c1d800c5fc7d5 and a1eb8d82f0ed556c. Earlier zero-fallback result applied only to the inspected prefix. Subsequent intervals include game5=27.1723 and short-window game=21.9973 near their first occurrence. After all four images, 20 logged intervals include four vsync5 values below 59.5, minimum 53.5888; minimum game5=26.5944. The residual performance issue is real.
- All four dumps retained in generated/vu1_profile and copied into ignored game/vu1. Entire corpus compiles 53/53. Incremental runner build succeeded; previous exe saved as ps2EntryRunner.previous.20261025_194410_894.exe. No runtime logic changes, button scripts or frame skipping.
- Cold performance validation started as run_fps53 (PID 6244 at launch), no watchpoints, sampler, opcode profiler or interpreter verification; image dumping retained. Early 3D intervals approximately 29.99 FPS / 59.99 vsync. Require all four target hashes and a sufficiently long later interval before claiming the rare dips resolved; validation remains in progress.
- Follow-up: the 53-image run reached all four requested images, then exposed three additional variants: 9ee32defb4c4e710, 074cac351d7f4f94 (log omits the leading zero), d405762885afbaa4. Later game5 dropped to 16.5972 / 19.5961, VIF1 processing 4419 / 4280 ms per interval, before recovering to 29.9945. Run ended with a normal window-close request, not a crash. Four-image coverage alone was insufficient.
- Added those three dumps as well; complete local corpus and successful runner build now 56/56. Previous 53-image runner backed up as ps2EntryRunner.previous.20261025_194802_881.exe. Started one cold run_fps56 (PID 18012), normal performance mode with image dumping, no automated input/timer/watch/profiler. Verification of later scene coverage continues.
- Build workflow now imports newly dumped local images before generation. Generator preserves identical output timestamps so adding a few images does not rebuild every existing VU unit; tested regeneration of 56 programs changes zero timestamps. This changes build behavior only, not game execution.
- Further traversal: the 56-image runner encountered nine additional variants and fell to approximately 5 FPS. Expanded to 65, but that run encountered nine more and reached game5=1.79969, vsync5=3.59938. Repeatedly compiling only the last seen images is insufficient; these intermediate builds are not a verified rare-dip repair.
- Structural finding: latest images differ from known ones only within VU code bytes 628..6AF (89 differing bytes). Two observed 136-byte variants occur verbatim in the ELF at file offsets 259848 and 2A89DC. Across the captured corpus, adjacent region 4E0..627 has three variants, and code outside 4E0..6AF has 37 variants. These are VU code offsets / ELF file offsets, not EE function addresses.
- Added tools/windows/expand_vu_overlays.py: construct exact full-image candidates using observed bytes in those two instruction-aligned regions, retaining every byte outside them. Current corpus: 74 captured images, 148 additional candidates, 222 unique images total. Runtime dispatch still requires its original full 16-KiB hash; no masked/fuzzy lookup, guest bypass or frame skip. Candidates stay under ignored generated/vu1_overlay_candidates. Bound candidate growth at 1024 and validate captured file lengths/hashes before generation.
- Validation of prediction: train on the earlier 65 images plus one newly observed overlay representative; all eight withheld later images are predicted exactly. Candidate file hashes, lengths and unchanged outer code checked. All 222 images generated and runner build succeeded. Standard/local Windows build paths now include this expansion; standard destructive reset/pull build was edited but not executed. Previous exe backed up as ps2EntryRunner.previous.20261025_195840_380.exe.
- Cold validation started as run_fps222 (PID 22740 at launch), image dumps enabled, no automated input, timer, watchpoints, sampler or interpreter comparison. FPS and actual coverage validation in progress; do not yet claim all rare dips eliminated.

### Run 45 actual allocation failure captured (2026-10-25)
- Owner reports crash. run_fps222 instead records repeated EE PC 1A1440 / RA 1A1618 with frozen DMA/GIF, followed by window close; no native exception established. Preserved logs locally. Added one-shot watcher for three matching allocator-PC/counter samples: request RAM/frame, save unique run-tagged copies, never press buttons or stop the process. Trigger/progress-reset/idle-exclusion tests passed. Existing invalid-split override now enabled by the diagnostic launcher.
- Cold run_heaploop (PID 24184) captured the first zero candidate before splitting: request 1000, alignment 40, resource heap 493640 with valid head 89BE80 / tail C1BA40. Audit: 746 linked blocks, no chain error or unaligned CBUF; only 1856 bytes free in the whole pool. Actual exhaustion is now proven. IBUF payload totals 3169792 bytes; CBUF 364608. First caller saved at stack 1FFFD40 is 1A97B8; parent return addresses 1A98BC, 1AAA5C, 1AAB64.
- Offline replay of the ACTUAL first-failure snapshot, without --exhaust, request 1000: return 40, head 89BE80 -> 1040, marker written at zero, split header at 1040. This replaces the earlier synthetic-only reproduction with a real captured input. Why the pool reaches this demand remains unresolved.
- Watcher automatically saved generated/hang_heaploop_ram.bin and frame after the later loop: head 3C00 / tail FFFFFC00, while original base chain already has 2750528 free bytes. Thus later releases leave substantial capacity but cannot repair root damage. First snapshot: generated/heap_first_heaploop.bin. Closed stalled runner normally after preserving both; no new runner started. No allocation bypass/pool enlargement or crash repair claimed. Owner then requested context compression; compact resume checkpoint added to STATUS.md.


### Run 46 image ownership comparison (2026-10-25)
- Added read-only compare_buffer_heaps.py; both 32 MiB snapshots pass contiguous-block geometry, alignment and backward-link validation from the original heap base. Report: generated/heap_compare.json (local only).
- Active image table at 493680 / count 493684, stride 30; record +18 payload, +1C owner, +20 flags, +22 signed reference count. TMPI owner 4D16E0 holds 1508352 IBUF bytes / 200 active records before failure, later 132096 / 11; FILD owner 4D1710 holds 1653248 / 57, later 393216 / 42. No duplicate active owner/16-byte-identity pairs in the first snapshot. Owner labels are literal four-byte fields, not inferred asset names.
- 2636288 bytes of previously allocated IBUF payload lie in later free spans. Snapshot comparison cannot establish precise release ordering or exclude intervening reuse. 1A98D0 decrements signed reference count and frees IBUF through 1A16C0 when zero; 1AA9F0 releases the target slot via 1A9F60 before acquiring its replacement. Therefore a simple missing per-slot release is not established.
- Opt-in buffer-heap diagnostic now retains the last 8192 acquire/release entry events (1A9880 / 1A98D0) without per-event file I/O; dumps them only at the first invalid split. Fresh entries only, original guest logic unchanged. New runner build started with previous executable backed up. No root fix or successful gameplay validation claimed.
- Validation: incremental build completed successfully (exit 0), 222/222 VU images compiled; previous executable saved as ps2EntryRunner.previous.20261025_202057_444.exe. Cold start run_image_lifetime, PID 25296, has advancing DMA/GIF counters and no buffer-heap-invalid event in the inspected startup prefix. Startup is not gameplay/crash validation. Launcher now rejects a second ps2EntryRunner process before touching shared control files.

### Run 47 additional VU coverage and automatic queue (2026-10-25)
- Inspected completed run_image_lifetime: 191 FPS intervals, median game5 29.9943, minimum 7.39861. Low intervals spend up to 4245 ms in MSCNT / five seconds. Window-close shutdown, no buffer-heap-invalid, VIF stall or exception text found. Of 87 observed image hashes, six lacked generated C++: f6e77cafe5421735, 3e4efe282fc759e8, 823a83ed1155567d, 81fcdd74c700c948, 7ee8230371ef46f4, f475e7b8f900fc24.
- Imported all saved captures: 100 observed images, 43 outer-code variants, same 3x2 overlay choices, 158 candidate-only images, total 258 exact registrations. All 258 generate; incremental C++ build/link succeeds (exit 0). Previous exe retained as ps2EntryRunner.previous.20261025_203952_065.exe. Game-derived binaries/generated C++ stay ignored. This closes the six identified coverage gaps; no claim that all future FPS dips are eliminated.
- Owner requested automatic additions after every new image. check_blockers_local.ps1 now always enables image dumping and starts watch_vu_coverage.py. Watcher validates full length/hash, retains each new image, generates missing exact C++ at below-normal priority, and rebuilds after its runner exits if coverage changed. No running executable replacement, game input, timer close or automatic restart. Bounded overlay expansion remains unchanged. Dedicated watcher lock prevents duplicate queue owners; failures appear in generated/vu_auto_<Tag>.err/log.
- Validation: Python syntax passes; local synthetic retention check rejects a partial image, accepts a valid full hash and skips an identical duplicate. Cold-start validation uses run_fps258_auto; automatic helper status inspected separately. Gameplay validation remains pending.

### Run 48 automatic rebuild restart (2026-10-25)
- Automatic queue from run_fps258_auto retained seven new images and completed the 360-image native build successfully (exit 0). Last run dipped to 2.79947 game5, with MSCNT up to 4759 ms / interval; no heap-failure capture or exception text found. New coverage performance remains unverified.
- Owner explicitly requested immediate launch after rebuilding. Watcher now starts the diagnostic launcher only after build success, releases its queue lock first, uses a unique log tag and preserves inherited memory-card directory via -KeepCards. Launcher still rejects parallel runners. Failed build or unchanged coverage does not start another game; no buttons or timed closing.
- Started ready 360-image runner as run_fps360_auto, PID 21008. Future successful coverage rebuilds restart automatically. Previous no-restart notes describe the superseded policy.

### Run 49 restore existing memory-card selection (2026-10-25)
- Owner reported missing saves after manual launch of the 360-image runner. Cause: launcher default selected generated/mc_blockers while prior runs used generated/mc_blockers_reference. Eight gsave.dat files G00..G07 remain in the reference working copy; empty default directory had none. No save deletion established.
- Corrected fresh-launch default to existing mc_blockers_reference/mc0 when present; automatic -KeepCards continues preserving inherited directory. Restart uses existing files directly, without -LoadReference or any copying/overwriting of saves. Stopped old helper if present and requested normal game-window close before relaunch. New tag run_fps360_saves.

## Run 53 (2026-10-25): additional VU samples
- Latest progressive run logged12 unique interpreter fallbacks; helper retained15 new exact images. Expanded450 ->570 registrations:131 captured +439 candidate-only,57 bases x5 x2 overlays. Confirmed generated source for each fallback hash.
- Automatic safe build/link exit0, automatic cold start run_vu_auto_20261025_213911. Progressive mode inherited, host~60Hz and guest VBlank~60Hz in startup; no fallback in inspected startup, helper error empty. Field replay/FPS improvement remains unverified. No inputs, parallel runner, save copying or timer close.

## Run 58 — retain pre-recovery pressure evidence (2026-10-26)
- Previous run closed normally, without a pressure-retirement marker. Restarted
  existing build as portrait_pressure_resume PID24312, the recorded test settings,
  existing working cards, no input/parallel runner. This does not validate the dialogue.
- Earlier null-split capture is bypassed by the recovery guard. Added one-shot
  RAM capture before retirement or no-candidate stop, using PS2X_BUFFER_HEAP_CAPTURE
  plus .pressure.bin; log includes request, RA, SP, byte count and close result.
  Original capture path stays separate. Invalid-chain errors before pressure detection
  are not covered by this new capture. No allocation/lifetime policy changed.
- Actual override compiled with dispatcher double; all prior cases pass. New
  fail-closed test checks all33554432 bytes equal pre-recovery RAM and repeated pressure
  does not overwrite the first snapshot. Native build/cold test of this diagnostic
  addition deferred to preserve the active game.
- Subsequent run58 log review confirms8 recovery markers, requests4096, entries
  42AEA0/42AED8/42A8F0/42AEF4/42AF2C/42AEA0/42A90C/42ADDC. Guest continues until
  requested window closure, normal shutdown; no pressure exception observed. This is
  live evidence of recovery, not proof of correct portraits or all cutscene transitions.
  FPS166 windows median29.1969/min11.9606/81 below28, mixed workload. VU watcher
  retained6 captures and started build after exit; no second build/runner launched.
- Next run vu_auto_20261026_105603 still has severe dips:137 windows,
  median29.9971,17 below10, min2.99934. Slow VIF1 totals4645-4828ms per5s, while
  host upload/draw are small. Unknown exact images: b7630cbdfa9b36e9,e09c005fc8c90a0a,
  6fcb91af38811ff8,dcfd1cee9fcb139d,d7d9ffd5957348e0,8e26dc0b291d32fc,
  98c72c2797999776,d71f9273e3b470e4. Same area can produce different16KiB hashes.
- Code review confirms MSCNT calls resume without contributing to vu1ms/calls;
  existing small MSCAL-only totals do not rule out expensive compiled/resumed VU.
  No per-slow-interval proof yet that coverage alone explains all dips. Auto rebuild
  exit0, manifest164 captured/756total; new run110911 PID6660 alive, no missing-program
  warning yet and recent FPS about30. No input/closure/redundant runner/build initiated.

## Confirmed original-aspect movie output in side mode (2026-10-28)
- Experimental side-expansion runner rebuilt and cold-launched PID15948,
  original interlaced guest, original filter, existing cards, no scripted input.
  Live movie presentation confirmed:684x416texture, source[86,0,512,416],
  destination[120,0,720,540] in960x540window, exactly4:3. This excludes stale
  host-side pixels without discarding any original movie columns/rows. Evidence
  generated/side_movie_20261028/present.json and captured source/window.
- The two observed framebuffer-copy ALPHA modes0/8000000044 pass GS fixture
  checks: unchanged central512x416, real varying86px sides. These are synthetic
  validations, NOT confirmation of live gameplay side coverage. Gameplay camera
  has not appeared in this run yet. Full16:9, effects/menus and regression remain
  open; experimental launch is tools/windows/run_side_expansion.ps1.
## Confirmed menu distortion across16:9 (2026-10-28)
- Owner confirms menu appearance corrected in PID18304. Final host copy
  now samples one expanded source across all684columns, eliminating the old
  canonical-center/host-side join. Canonical guest copy, original filter and
  existing cards remain available. This is a menu result, not whole-goal closure.
- Live Warning/red surround is still unverified. Owner additionally reports
  <1FPS in-game; investigation continues. Gameplay highlight post-effect still
  needs its own16:9 correction after the current task.

## Confirmed menu slowdown fix (2026-10-28)
- Owner confirms the menu slowdown corrected in PID25100. Physical host
  texture address now reaches feedback/equal-address/region hazard checks;
  logical page504 no longer falsely aliases host framebuffer512 when the actual
  texture is at944. Actual-format GS regression:13322 ->12renderpasses with
  identical13326primitives. Earlier menu appearance fix remains accepted.
- Continuing gameplay illumination coverage and Warning/red distortion;
  no completed16:9 gameplay-post-effect claim yet.


## Current graphics implementation cleanup (2026-10-28)
- Owner confirms Warning/red fill works in the latest iteration.
- Retained native-density16:9 camera, coherent framebuffer copies, expanded
  menu snapshot/wave, physical-address feedback fix, gameplay glow/gradient and
  original-art movie aspect. Removed superseded HUD-coordinate adjustments,
  projection/filter/detail experiments, installers and their journal entries.
- Retained the full VU corpus and generated registrations, automatic
  coverage workflow, resource-pressure recovery and VIF/GIF/stall/crash fixes.
  No game/disc files or memory-card contents were changed by this cleanup.
- Consolidated runtime/GS patches apply to clean pinned baselines. Same
  captured illumination frame preserves all central512columns; live illumination
  acceptance remains pending. Build/cold-start result follows after verification.
- Validation: incremental build/link succeeded; cleaned runner cold-started
  as PID25412 with existing cards. All927preserved VU/config/critical-source
  hashes match. Captured684x416 RGBA is byte-identical to the last iteration;
  Warning and glow GS regressions pass. Python/PowerShell syntax checks pass.

## Local obsolete graphics artifacts removed (2026-10-28)
- Removed1144obsolete experiment files (3779829200bytes) from C:/sfexa:
  old HUD/480p/sharp/detail/SSAA logs/captures, prototype replay directories,
  temporary source backups and15retired graphics EXEs. Shared PCSX2 resource
  junction removed without traversing or modifying its external destination.
- All983protected VU/config/override/patch/card/current-EXE hashes match.
  Runner25412remains open; no guest input or runtime rebuild was required.
- Retained only native camera scale, GS freeze and test headers required by
  current camera/menu fixtures under production_camera_fixture/support; tools
  now use that location. Camera fixture generation and Python syntax pass.

## Progressive output retained (2026-10-28)
- Owner accepted the progressive trial and requested retaining it. Current
  progressive adapter is included in the build; mode50/SMODE2=2 confirmed on
  cold-start PID28476. Both interlaced and progressive PCRTC cases pass tests.
- Normal/side launchers now default to progressive; VU rebuild restarts
  preserve the mode. Existing16:9/effect/VU/stall fixes, cards and samplers kept.
  Original4:3 comparison explicitly remains interlaced. No active game restart
  was needed: the latest open runner already uses the accepted progressive mode.

## IOP sound-bank transfer buffer release (2026-10-28)
- Found an asymmetric SDK binding:10A8E0 allocation used the host IOP
  allocator, while10A9D0 free remained guest code. With guest heap client
  3A7158=FFFFFFFF the latter returned0 without releasing anything. Bank
  transfer cleanup18F030 calls this routine through10AA48.
- Added matching host-backed release and the missing config binding.
  Incremental build/link and cold-start1156 succeeded with existing cards;
  progressive16:9, VU/critical fixes and original samplers are retained.
- Run_audio_20261028_205643 confirms actual releases (freed=1),
  repeated reuse of temporary buffer32840, registered hero bank7D in slot8,
  and resolved80000..8000C voice handles instead of zero. Live requests from
  1D7D94 now include bank8 and translate to7EA9-qualified hero sounds;
  no A9 common-bank requests from that caller in the inspected trace.
- Teleport/revisit verification remains pending. This establishes the
  buffer leak repair and restored voice loading, not full route acceptance.
  Failed voice-bank retry experiment is disabled; no game buttons scripted.
- Acceptance: owner subsequently confirmed the correction. The reported
  menu-sample substitution during hero attacks/voices is accepted as fixed.

## Transition fade coverage (2026-10-28)
- Live presentation and adjacent GS captures preserve the stale-side
  artifact. PRIM44 black transition triangles remained512columns; sprite
  clears and the separate PRIM4C illumination expansion did not cover them.
- Expanded the exact full-screen black geometry and scissor on private
  color targets, retaining RGBA/Y/blend/test and canonical guest geometry.
  Partial/colored/degenerate geometry is excluded. GS alpha0/64/128 replay
  passes: left/center/right all black at128, half-alpha rounding error<=1.
- Incremental build/cold-run17164 succeeded. Owner confirms character
  switching corrected; menu/obelisk/other transitions are not accepted yet.
- Owner reports remaining side/center appearance desynchronization.
  Captures transition_sync_20261028_211829 identify PRIM5C full-frame
  restoration TEX0264120D00 (display104->color0), plus PRIM4C/ALPHA44/
  TEST5000D color overlay. Added private655->512 restore with affineST
  extrapolation and full-width color coverage. Replay after deliberate clear
  restores all684columns within1RGB level; opaque color covers all columns.
  Black-fade and Warning regressions pass. Cold-run20564 launched with existing
  cards; live acceptance of menu/obelisk transitions remains pending.
- Acceptance: owner subsequently confirmed all corrections and explicitly
  answered that desynchronization disappeared. Character switching, menu and
  save-obelisk transitions are accepted as fixed in the latest build.

## Packet-trace lookup removed from GS hot path (2026-10-28)
- Owner reports another post-restart slowdown. Run213751 sustains
  about4.8-5FPS; VIF time includes backpressure and is not proof of missing
  compiled VU coverage. External GS sample:12/30 stacks in environment search
  from ProcessGIFWithViewport's per-packet PS2X_SIDE_PACKET_TRACE lookup.
- Changed the immutable startup setting to a cached bool, preserving
  the existing64-message trace limit and packet viewport provenance. Updated
  consolidated runtime patch; incremental build/link and cold-start1932 pass.
- Run_fps_cached_trace_20261028_214124 has consecutive gameplay
  windows29.999/29.9984/30.0992FPS. GS resample shows0/30 environment-search
  stacks and18/30 work waits. No graphics/audio/VU/card changes. Repeat-start
  acceptance and rare-dip coverage remain separate from this observed recovery.
- Owner requested recording all fixes. Retained the matching IOP free,
  accepted transition coverage, cached packet-trace setting and current launcher.
  Failed voice-bank retry source and unsuccessful stack-sampler experiment are
  excluded from the fix commit; unrelated root files527340/527340+703340 untouched.

## Authorized current-build cleanup (2026-10-28)
- Owner authorized removal of obsolete artifacts while retaining the current
  corrected build. Preserved compact JSON results and a representative transition
  capture before deleting bulk recordings. Every resolved target was checked to
  remain inside the project; reparse targets and protected directories excluded.
- Removed1960files /4688332951logical bytes from352targets: obsolete capture
  batches, RAM dumps, old logs/objects and two unsuccessful experiment sources.
  Root527340/527340+703340 were subsequently inspected: both contained only the
  obsolete watch-request path, so owner-authorized cleanup removed these too.
- Post-cleanup SHA256 verification passes18488/18488protected files,
  including current EXE/DLLs, all game/VU inputs, generated code, cards and test
  fixtures. Runner1932 remains live; disc unchanged. Detailed local manifest and
  results: generated/cleanup_plan.json, cleanup_result.json and
  cleanup_verification.json. Compact evidence: generated/verified_fixes.
- Current GS transition regression re-ran successfully after cleanup:
  alpha0/64/128, full-width restore(error<=1) and opaque color(min255) all pass.

## Run 59 (2026-10-28): native 60 fps on the current build; VU1 throughput limits gameplay
- run_current.bat with PS2X_60FPS=1 (PID 18372, current clang build, 16:9 + progressive): the override
  loads ("[sfexa] 60 fps: interval 1 ..."); logos / menus / lighter scenes hold game5 = vsync5 = 60.0.
- Gameplay dips to 42-49 game5, and vsync5 falls with it (the emulated clock slows, not dropped frames):
  vif1ms = 4350-4400 per 5 s, i.e. the VIF1/VU1 host thread is saturated (~88%; vu1calls 60-70k per 5 s).
- External sampling of the VIF1 thread (generated/sample_runner_thread.exe + llvm-symbolizer on the PDB,
  10 x 30 samples): 60-74% inside compiled VU1 programs, two images dominate: vu1_3b7a03b58269ad2d (~41%)
  and vu1_90728b9828e0773f (~28%); then VIF1 parsing, XGKICK / GIF submission, Vu1Exec::commitDue; ~12% idle.
  Line profile is flat across the programs: no single hotspot, cost is per-instruction bookkeeping
  (budget check, stall checks, vfReady stores, tick / nextDue) plus operand normalization (N4).
- Not the hybrid CPU (i9-12900): pinning the process to P-cores (affinity 0xFFFF) changed nothing; restored.
- Needed: ~1.4x faster VU1 AOT code (or less VU1 work) for a steady 60 in the heaviest field views.

## Run 60 (2026-10-28): faster VU1 AOT code (vu1recomp), 60 fps field check
- Cause found in the generated asm: clang-cl has no type-based alias analysis, so every store into
  x.vfReady/viReady/accReady reloaded x.cyc and the array pointers (an LQ pair: ~28 instructions of
  bookkeeping), and the cycle count went through memory from pair to pair.
- vu1recomp.py: each chunk function keeps cyc, budget end, ready-array pointers, data pointer and mask in
  locals; x.cyc is stored at the end of every pair and reloaded after advanceTo(). LQ pair ~14 instructions,
  full-lane ready stores become one 256-bit store.
- norm_analysis: forward dataflow of VF/ACC lanes known normalized (FMAC/MINI/MAX/ABS/ITOF results, vf0);
  their operand N()/N4() is left out (~half the pairs of the hot images, N4 124 -> 99, N 123 -> 87 in
  vu1_3b7a03b58269ad2d). Program starts and JR targets assume nothing; an outside entry at any other pair
  (resume after an export) checks its mask (normEntryOk, kNormEntry table) and otherwise leaves the slice
  to the interpreter. VU1RECOMP_NORM=0 turns it off. All 780 images compile.
- Build: two stale backups (audio_trace_*_before.cpp, copies of ps2xIOP sources from
  install_audio_trace.py) sat in ps2xRuntime/src/runner and broke the unity build after a CMake re-glob;
  moved to C:\sfexa\backups.
- PS2X_VU1_VERIFY=1: run_ng -Fast 0 mismatches / 327k runs (stopped early); run_current.bat (field)
  0 mismatches / 1.97M runs.
- run_current.bat + PS2X_60FPS=1, no verify: first field area holds 59-60 game5 at ~84k vu1calls / 5 s
  (before: 42-49 at 60-70k), vif1ms still ~4350. A heavier view later: 40-44 game5, 45k vu1calls / 5 s
  (calls about twice as heavy), vif1ms 4380 (saturated).
- Sampling there (10 x 30): 65% in VU1 AOT code (vu1_90728b9828e0773f, vu1_3b7a03b58269ad2d,
  vu1_dcd5dcb51d8108d8), ~13% idle; leaf lines now mostly N4 and fmacExact4 / laneFlags4 (FMACs whose
  MAC flags are read), i.e. the arithmetic itself. Still ~1.5x short for 60 in that view.

## Run 61 (2026-10-28): VU float model, cheaper N4 / lane writes, lazy pipeline commit
- Found: EnableFastReleaseMode builds with /fp:fast /arch:AVX2, so ACC + a * b was contracted into one FMA
  (one rounding) in both the interpreter and the AOT programs. The VU (and PCSX2) round the product, then
  the sum. patches/sfexa-vu1.patch gives ps2_vu1_core/upper/lower.cpp and all vu1_*.cpp
  /fp:precise /clang:-ffp-contract=off (Release); installed by tools/windows/install_vu1_patch.py from
  build.bat and build_blockers_local.cmd. Accuracy gain, not a speed change.
- N()/N4(): branch-free (magnitude < 0x00800000 -> signed 0, else min(magnitude, 0x7F7FFFFF) | sign);
  exhaustive check against the old form over all 2^32 inputs: identical.
- vu1recomp.py: consecutive lane writes into one VF/ACC merge into a 16-byte memcpy or put4<mask> blend
  (no 4-byte stores feeding a 16-byte load); bc broadcast operands use splat + N4.
- Lazy commit: the due flags/Q/P queue is committed only before a pair that reads or queues pipeline state
  (s.q/p/mac/status/clip, x.queueQ/queueP/fmacFlags/clipFlags/fsset/fcset) and before finish();
  advanceTo/exportAt still commit on the way, so the interpreter sees the same state.
  VU1RECOMP_LAZY_COMMIT=0 turns it off.
- XGKICK: catch-up and finish() step the transfer in one loop (Vu1Exec::progressKickCycles, static member,
  so ps2_vu1.h and the game code are not rebuilt) instead of per cycle through the generic path.
- Counters: [run:fps] prints vu1cnt (MSCNT runs) and vu1kcyc (VU1 kcycles). Heavy view: ~640k-750k MSCNT
  runs/s of ~465 cycles each; MSCNT is ~72% of the VIF1 thread.
- PS2X_VU1_VERIFY=1 after every step: 0 mismatches (1.05M, 786k, 655k runs).
- run_current.bat + PS2X_60FPS=1, no verify, same heavy view: 45.6-47.2 game5 (Run 60: 40-44) with more
  VU1 work done (vu1cnt 3.64-3.77M / 5 s vs 3.0-3.2M, vu1kcyc ~1.72M vs ~1.45M); vif1ms ~4360 (still
  saturated). Per VU1 kcycle about 18% faster than Run 60. Still ~1.3x short of 60 there.

## Run 62 (2026-10-29): block XGKICK copy, x.cyc / branch hazard in chunk locals
- Vu1Exec::progressKickCycles copies the qwords inside a GIFtag in one memcpy (up to the tag's last
  qword, the end of data memory and the cycles left); cycles stepped = 2n - credit, credit 0 after,
  so bytes and timing are those of the per-cycle progressXgkick. Tag starts and ends still go through it.
- vu1recomp.py (VU1RECOMP_LAZY_CYC, default 1): x.cyc and x.bvReg / x.bvValue live in chunk locals
  (cyc, bv, bvv) and are stored only at the budget exit, at the start of a pair that calls into Vu1Exec,
  before exports / finish and before returning to the dispatcher. Branch conditions read bv/bvv inline.
- PS2X_VU1_VERIFY=1 (run_current.bat, field): 0 mismatches / 786k runs.
- run_current.bat + PS2X_60FPS=1, same heavy view: 46.8-47.2 game5, vif1ms ~4315 (Run 61: 45.6-47.2,
  ~4360). About 1%: within noise.
- Profile there (VIF1 thread, 10 x 30): 71% in VU1 AOT code (flat), commitDue 6%, finish 11% incl.
  (XGKICK end + GIF submit), VIF unpack ~10%, idle 12%. EE thread: 58% waiting for VIF1 in
  sceGsSyncPath (waitVif1Idle), so VIF1/VU1 is still the limit.

## Run 63 (2026-10-29): budget checks at block entries, dead ready-cycle stores dropped
- vu1recomp.py (VU1RECOMP_BLOCK_BUDGET, default 1): the host cycle budget is checked only at program
  entries, branch targets and JR targets (every loop passes one; a slice overruns by at most one straight
  run of pairs). Branch delay-slot copies have none. Hot image vu1_90728b9828e0773f: 74 checks, was ~1040.
- drop_dead_ready (VU1RECOMP_READY_DSE, default 1): a vfR/viR/accR store overwritten by a later store of
  the same entry, with no interlock check of it and no line that may leave the straight run (export,
  finish, return, non-fall-through goto, switch) in between, is left out. 315 of 1337 stores in
  vu1_90728b9828e0773f, 218 in vu1_3b7a03b58269ad2d / vu1_dcd5dcb51d8108d8. Runner exe 217 -> 187 MB.
- PS2X_VU1_VERIFY=1 (run_current.bat, field): 0 mismatches / 524k runs.
- run_current.bat + PS2X_60FPS=1, same heavy view: 49.0-50.6 game5 (Run 62: ~47), vif1ms ~4300 with
  ~6% more VU1 cycles done (vu1kcyc ~1.80M / 5 s vs 1.70M). Still ~1.2x short of 60 there.

## Run 64 (2026-10-29): vector ready-cycle scans
- Vu1Exec::maxReady / lastReady: the 148 ready cycles (VF lanes, VI, ACC) are scanned with AVX2
  (signed 64-bit compare + blend; cycles stay below 2^63) in finish() and in the interpreter's
  writesLanded() entry check; both were scalar loops (AVX2 has no unsigned 64-bit max).
- PS2X_VU1_VERIFY=1: 0 mismatches / 459k runs.
- Same heavy view, steady state over ~50 s: 46.8-47.4 game5, vif1ms ~4335, vu1kcyc ~1.75M / 5 s.
  Correction to Run 63: its 49-50 were taken while the frame rate was still falling into the view
  (52.2, 50.6, 49.8, 49.0); the steady value there is ~47 as well. Throughput is the better measure:
  VU1 kcycles per VIF1-busy ms 0.394 (Run 61), 0.393 (62), 0.413 (63), 0.403 (64): Run 63 gained
  ~4%, Run 64 nothing measurable.
- Profile: VIF1 thread 62% in VU1 AOT code (flat), idle 18%, commitDue 6%, VIF unpack ~10%;
  EE thread 55% waiting in sceGsSyncPath -> waitVif1Idle. EE and VIF1 work are serialized by the
  game's own GS sync, so frame time ~ EE prep + VIF1 work.

## Run 65 (2026-10-29): FTZ + DAZ for the VU, cheaper operand/result normalization
- VU1Interpreter::run sets MXCSR to chop rounding plus flush-to-zero and denormals-are-zero (0xE040; was
  0x6000), as PCSX2 runs its VUs: a denormal product or sum is a signed zero (also the product inside
  MADD/MSUB before the add, which used to take part in the add), a denormal operand reads as a signed zero.
  Interpreter and compiled code run under the same MXCSR, so PS2X_VU1_VERIFY still compares like with like.
- Vu1Exec::NR / NR4 (identity on x64): with chop + FTZ an add, sub, multiply or acc +- a * b of normalized
  operands is never denormal or infinite, so FMACs without flags skip N() on the result.
  Vu1Exec::NI / NI4: their operands only need inf/NaN -> signed max, DAZ does the denormal half
  (4 instructions instead of 9). MAX/MINI and the exact-flag paths keep the full N().
- Checked on the host (scratchpad ftztest / daztest, 10^9 results each): results of normalized operands
  are their own N(); op(NI(a), NI(b)) == op(N(a), N(b)) bitwise for raw inputs incl. denormals, inf, NaN.
- Hot FMAC pair (vu1_90728b9828e0773f 0x228 MADDbc): 31 -> 16 instructions. Runner exe 187 -> 183 MB.
- PS2X_VU1_VERIFY=1: 0 mismatches / 459k runs.
- Same heavy view, steady state: 51.0-51.6 game5 (Run 64: ~47), vif1ms ~4330, VU1 kcycles per
  VIF1-busy ms 440 (Run 64: 403, +9%).

## Run 66 (2026-10-29): in-flight write check without the max scan, fewer flag commits
- Profile per pair (Run 65 build): Vu1Exec::maxReady ~6% of the VIF1 thread (the AVX2 max is a chain of
  37 dependent blends, twice per run), commitDue + nextCommit ~7%, EeScheduler::currentContext ~2-3%
  (unordered_map lookup in the MSCNT callback; left alone, it is EE scheduler state).
- Vu1Exec::anyReadyAfter: compares ORed in four accumulators (no chain). writesLanded() uses it, and
  finish() takes the full maximum only when a write is still in flight (advanceTo of a cycle not past
  cyc does nothing).
- vu1recomp.py: a pair that only adds flag entries (FMAC with flags, CLIP) commits due entries only once
  4 or more are queued (PUSH_CHECK); readers of q/p/mac/status/clip and Q/P/FSSET/FCSET still commit
  first. Entries commit in the same order; the queue stays at <= ~6 (16 slots, exportAt hands 8).
  Hot image vu1_90728b9828e0773f: 32 of 64 commit sites became push checks.
- PS2X_VU1_VERIFY=1: 0 mismatches / 262k runs.
- Same heavy view, steady state: 56.0-56.6 game5 (Run 65: 51.0-51.6), VU1 kcycles per VIF1-busy ms 472
  (Run 65: 440, +7%).

## Run 67 (2026-10-29): branch-free flag commit, parallel ready max, UNPACK mask table
- Vu1Exec::commitDue: walks the queue with local head/count and cmov selects for mac/status/clip
  (the write bits mispredicted), stores them once, and finds the next due cycle (q/efu included) in the
  same pass instead of a separate nextCommit scan. Same entries, same order.
- Vu1Exec::maxReady: four independent max accumulators instead of one dependent chain (used by finish()
  only when a write is still in flight).
- ps2_vif1_interpreter.cpp fast UNPACK path: the 2-bit MASK specs are decoded once per UNPACK into a
  4x4 table (MASK cannot change inside one UNPACK) instead of per field. sfexa-vu1.patch now also covers
  this file.
- PS2X_VU1_VERIFY=1: 0 mismatches / 1.18M runs.
- Same heavy view, steady state: 58.0-58.6 game5 (Run 66: 56.0-56.6) at a slightly heavier VU1 load
  (~2.11M vs ~2.0M kcycles per 5 s); VU1 kcycles per VIF1-busy ms 487-490 (Run 66: 472, +3.5%).

## Run 68 (2026-10-29): commitDue inlined (reverted), VU1 image hash cache
- Profile (Run 67 build, heavy view, VIF1 thread): compiled VU1 code 62%, waiting ~14%, VIF unpack ~11%,
  Vu1Exec::commitDue ~6% (mostly entry/prologue: one or two entries per call), finish ~3% self,
  EeScheduler::currentContext ~2% (left alone), FNV hash of the 16 KiB VU1 code on every upload ~1%.
- sfexaNoteVu1Run: on a code upload, compares the code with the last 4 images (memcmp) and reuses
  their hash; FNV only for a new image. Same hash, same program lookup.
- commitDue as VU1X_INLINE (Q/P moved to commitQP): runner 183 -> 290 MB; PS2X_VU1_VERIFY=1 0 mismatches
  / 786k runs, but steady state 57.4-58.4 game5, 478-484 kcycles per VIF1 ms (Run 67: 487-490) - the
  code growth costs more than the call. Reverted to out of line (commitQP split kept).
- Rebuilt with commitDue out of line again (runner 183 MB): PS2X_VU1_VERIFY=1 0 mismatches / 852k runs.
  Same heavy view, steady state: 59.2-60.0 game5 and vsync5 (Run 67: 58.0-58.6), VU1 kcycles per
  VIF1-busy ms 506-510 (Run 67: 487-490, +4%) at ~2.17M kcycles per 5 s. The heavy view holds 60 in
  PS2X_60FPS=1; its judder (guest VBlanks at 57-58/s against 60 Hz presents, a repeated frame 2-3 times
  per second) is gone with it.

## Run 69 (2026-10-29): 60 fps drop in a busy field spot - EE clock and the frame wait
- Spot found by the owner: 30-48 game5 at 60 fps while vsync5 stays 60 and no new VU1 image appears.
  Threads: EE ~55-61% busy, VIF1 ~36-40%, GS ~34%. EE host waits: EeScheduler::waitForEvent and
  processDueDeadlines (the guest clock is paced to host time at events).
- Frame wait 0x1A23F0 always calls the VBlank wait 0x1A23A0 once (ra 0x1A2408: ADX hook gp-0x6DEC =
  ADXM_WaitVsync, else sceGsSyncV), then waits while the VBlank counter gp-0x6DF8 < interval, then sends
  the swap packet 0x481540 and sceGsSyncPath. At interval 1 a frame that ran past a VBlank waits one more.
- [60fps:frames] (overrides/sfexa_60fps.cpp, every 600 frames: VBlanks counted when the frame reached the
  wait, ms per frame) + [60fps:vsync-waits] (ADXM_WaitVsync / sceGsSyncV per return address): at the spot
  the frames reach the wait 1-2 VBlanks late (21-28 ms), no other VBlank wait inside the frame; only
  ra 0x1A23BC (the frame wait) calls ADXM_WaitVsync.
- Cause: the game needs more EE cycles per frame there than one VBlank period (the field runs at 30 on
  the PS2); the scheduler keeps the emulated clock from running ahead of host time, so the frame took that
  long on the host too.
- PS2X_EE_CYCLE_SCALE (EeScheduler::accountCycles, in sfexa-vu1.patch): 1 = accounted cycles (default),
  0 < s < 1 = scaled, 0 = the EE clock follows the TSC while guest code runs (native-port model; the idle
  wait still accounts the cycles it skipped exactly). Owner's decision: 0 is the default (30 and 60 fps);
  PS2X_EE_CYCLE_SCALE=1 restores the accounted-cycle clock for comparisons.
  Result at the spot: worst 10 s window 17.2 ms per frame (~58 fps; was 24-28 ms), elsewhere 16.7 ms.
  What is left is host EE time (~17 ms per frame there).
- Late swap (0x1A23A0 skipped at ra 0x1A2408 when the counter already reached the interval): with it the
  spot ran ~58 fps but the owner saw an occasional flicker; without it the flicker is gone (owner) and the
  spot drops to ~41 (24.2 ms per frame window). Now off by default, PS2X_60FPS_LATE_SWAP=1 enables it.
- Also seen: in calm places 600 frames took 650 ADX waits (frame 18.1 ms avg) - a frame wait sometimes
  waits twice (counter still 0 after the first wait). Not explained yet.
- Next: EE host time at the spot (~17 ms per frame): runtime overhead (dispatchGuestBranch / lookupFunction,
  scheduler events with heap allocation, SRW locks, log fflush on the EE thread) before game code.
- Scheduler (EeScheduler.cpp, in sfexa-vu1.patch): processPendingEvents keeps one event deque across calls
  (a new one allocated / freed its block map every checkpoint); processDueDeadlines returns before the lock
  and the clock read when no deadline cycle is reached; host-time clock reads the TSC once per >= 256
  accounted cycles. [ee:idle] (EE idle ms per main-thread wait, every 5 s): at the spot the only idle is
  the frame-end VBlank wait (sleep ra 0x13B7F0). Late frames at the spot: 166 -> 3-58 of 600.
- 4:3 (-Original43, no camera side expansion) at the same spot: 37-52 of 600 late (16:9: 3-58) - the
  wider camera is not the cause. Each late frame shows for two VBlanks (owner: momentary dips to 30).
- Left: the generated game code itself (~50% of the EE thread's busy time). It stores ctx->pc and has a
  switch case / label for every instruction (each is a possible resume point), which keeps the compiler
  from optimizing across instructions.

### Run 70 — leaner generated code (recompiler change, in sfexa-vu1.patch)
- ps2_recomp emitted `ctx->pc = <addr>` before every instruction. Now (codegen_helpers.h `codeObservesPc`):
  pure register code gets none; a load/store whose only pc reader is the access uses the new
  READn_AT / WRITEn_AT macros (ps2_runtime_macros.h), which store pc only on the MMIO slow path
  (isSpecialAddress) before runtime->LoadN/StoreN; anything with a runtime call, throw or pc write keeps
  the eager store. Delay slots drop pc / in_delay_slot / branch_pc when their code cannot observe them.
  Block exits (branches, calls, checkpoints, returns) still publish pc as before.
- control_flow_analyzer: an unresolved JALR no longer promotes every instruction of its function to an
  entry point (labels, a switch case per instruction, function-table registrations). JALR is a call; its
  return already has a resume point at +8. Only an unresolved JR keeps that fallback.
- Generated totals: pc stores 859580 -> 403372 (the rest are branch/call exits), labels 109199 -> 80162,
  resume cases 80539 -> 49982, register_functions.cpp 88150 -> 57991 lines.
- Run 70 at the drop spot (16:9, PS2X_60FPS=1): still 106-148 of 600 late, frame 20-21 ms avg. EE thread
  ~6% less busy per frame than Run 69 (~15.8 vs ~16.9 ms); profile: 34% waiting for VBlank, 34% game code,
  rest dispatch/scheduler; VIF1 thread ~50% busy, GS thread mostly waiting.
- Late frames by logic tick (s_tick, new in [60fps:frames]): 74/300 and 112/300 tick frames late vs 33/300
  and 36/300 other frames - the frame that runs the game-rate logic tick misses its VBlank about 3x as often
  (the late others are partly knock-on: a late swap leaves the next frame less than a full interval).
  Two frames together fit in 33 ms; one tick frame does not fit in 16.7 ms.
- Rollback point before the fiber-based EE runtime: commit c0fbb13, tag rollback-pre-fibers,
  out/build-clang/ps2xRuntime/ps2EntryRunner.pre-fibers.exe.
- Unwind counters ([run:fps] unwinds / dispatches / transfers) at the drop spot: up to 2.5M guest unwinds and
  6.9M scheduler dispatches per 5 s (~500k and ~1.4M per second), EeDispatcherTransfer throws ~300 per second.
  The EE thread runs through the scheduler loop on most guest transfers, not only on yields - the main
  structural cost. Breakdown by reason / source pc: PS2X_UNWIND_STATS=1 ([ee:unwind] lines).
- [ee:unwind] at the spot: j (direct tail jump to another function) 1.0-1.75M per 5 s, callee-yield (the same
  unwind passing through each caller) 1.7-2.9M, call checkpoints ~500, loop checkpoints ~100, jr ~100,
  nonlocal ~3k. Top sources are plain tail calls / thunks: 0x12E570 (j 0x12F540), 0x12EB54 (j 0x12F2A0),
  0x12EB64 (j 0x12F420), 0x155278 (j 0x155178), 0x155290 (j 0x1551D8), 0x151F14 (j 0x155268),
  0x1BDA60 thunk (j 0x288B40), 0x12EC14 (j 0x12F7B0), 0x1A7AAC (j 0x12F8A0).
- Fix (ps2_runtime.cpp dispatchGuestBranch): a J/JR to a known function runs the target in place (host call,
  then the caller returns), up to 64 nested tail jumps; past that, or for an unknown target, the old unwind.
- Tail jump fix at the drop spot: late frames 2-3 of 600 (was 106-236), game5 ~60, EE idle 2.0-3.3 s per 5 s
  (was 1.4-1.9). Unwinds 3-10k per 5 s (was up to 2.5M), scheduler dispatches 50-160k (was up to 6.9M).
  Left: nonlocal@0x20542C ~12.6k per 5 s with its callee-yield chain (0x204CE4, 0x204D58, 0x1C83EC).
- Second drop spot (heavy VU1 scene, owner): steady 30 fps - frame 31-33 ms avg yet "vblanks at wait 0"
  (frames are not late at the wait), vif1ms ~2200 per 5 s (~14.7 ms VIF1 thread per frame),
  vu1kcyc ~1.1M per 5 s (~7M VU1 cycles per frame, ~1.7x the first spot). Threads: VIF1 44% busy, EE ~20%,
  GS mostly waiting. EE profile: 34% in sceGsSyncPath -> readIORegister(D1_CHCR) -> waitVif1Idle, 48% in
  the VBlank wait. EE build and VIF1/VU1 work run one after the other: ~5 ms + ~14.7 ms > 16.7 ms, so every
  frame takes two VBlanks. VIF1 data is already copied at the kick (enqueueVif1), but D1_CHCR stays busy
  until the VIF1 thread finishes, and GS privileged register accesses and PATH3 kicks wait for it too.
  Candidate: PCSX2 MTVU/MTGS-style pipeline - report D1 done once queued, put GS privileged register
  writes and PATH3 packets into the same ordered queue, sync only on reads (CSR, VIF1/VU1 state, downloads).

## Run 71 - fiber EE runtime (PS2X_EE_FIBERS, out/build-clang-fibers)
- Separate runtime: CMake option PS2X_EE_FIBERS, built by tools/windows/build_fibers_local.cmd, run by
  tools/windows/run_fibers.bat (sets PS2X_60FPS=1). Each guest execution unit (thread base context or
  interrupt/callback invocation depth) runs on its own Win32 fiber; a due checkpoint switches to the scheduler
  fiber and resumes in place instead of unwinding the host stack. Single OS thread, same scheduling order.
- First run (30 fps mode by mistake: the launcher did not set PS2X_60FPS): game ~30, no errors.
- Second run (60 fps): hang right after the memory card load. Thread 3 stayed Running with only its VBlank
  handler 0x1A1DE0 (callback via gp-0x6DF0, then jal 0x1B2960, counter gp-0x6DF8) re-dispatched; eeframes 0.
- Cause: dispatchGuestBranch tells "callee yielded" from "callee returned" by comparing the scheduler's
  unwind counter across the call. With fibers other units run (and unwind) while a unit is suspended in a
  nested call, so a normal return looked like a yield: the caller unwound with ctx->pc at the callee's entry
  and the scheduler re-ran the callee forever. Fix: per-unit counter (EeScheduler::unitUnwindCount, saved and
  restored per fiber like the tail-jump depth); guestUnwindCount stays the global total for [run:fps].
- The per-unit unwind counter fix alone did not stop the hang (third run hung the same way, unwinds 0).
  A fourth fiber run with the [ee:fibers] idle dump loaded the same save fine, but frame rate dropped
  in light places too: EE idle or waiting VIF1 in sceGsSyncPath, the VIF1 thread idle ~60%; fiber
  switching itself ~2% of EE samples.
- A/B with the regular build (out/build-clang, tail-jump fix, 10:13 exe, PS2X_60FPS=1): the SAME hang after
  reading G10 gsave.dat (game5 0, EE idle 4.3 s of 5 s, sleep at 0x13B7F0). The hang is not fiber-specific;
  the same exe loaded this save 4 times in run 101347_tail. Startup config lines are identical, the save is
  unchanged since 07:20 - the hang is timing dependent (suspect: host-time EE clock since c0fbb13).
- The [run:ee] thread lines can be stale during idling (thread 1 shown Ready while the idle key says it
  sleeps at 0x13B7F0); [ee:fibers] is taken at the idle point itself.
- Regular build with [ee:state] (scheduler state at the idle point, both builds) and [ee:clock-jump]
  (host-time EE clock step over one VBlank): G10 loaded fine this time; 32 "Stalled compile" warnings as in
  the hung runs, only 3 clock jumps of 17-19 ms (thread 1 at WaitVBlank 0x1A23A0). Large guest clock jumps
  from host stalls are not confirmed as the hang trigger. The second drop spot is 30 fps in the regular
  build too (vblanks at wait 1 for 582 of 600 frames) - not a fiber regression.
- Same run: opening the field menu froze the game (no new game frames, EE ~95% idle, all threads sleeping
  in the usual places, no semaphore waiters, no pending invocations) - the game loop keeps polling something
  that never completes. Single ~100 ms frames on menu open before that (owner: these hitches are new).
  Earlier runs today (09:16-10:13) also had single 100-117 ms frames, place unknown.
- Same regular exe with PS2X_EE_CYCLE_SCALE=1 (accounted EE clock instead of host time): owner reports no
  hang on G10 load and no menu hitches (2 loads, several menu opens). The host-time EE clock (c0fbb13) is
  the prime suspect for both the load/menu freeze and the ~100 ms menu-open frames; mechanism not found yet
  (logged clock jumps were only 17-19 ms, so it is not a single large jump).
- Freeze caught with [ee:hot] + ram.req (host-time clock): all ADX threads asleep (main thread 1 in
  ADXM_WaitVsync, SleepThread at 0x13B7F0); the VBlank handler still calls the ADXM VSync callback
  0x13B668 -> 0x13B540 60 times per second, but 0x13B540 returns at once: its reentrancy flag 0x3B06DC is 1
  (set at 0x13B58C, cleared at 0x13B628). 9896 callback calls (0x3AF918), 1006 full passes (0x3B0650).
  One callback invocation was dropped between setting and clearing the flag, so nothing wakes the ADX
  threads any more. The guarded section: iReferThreadStatus + iWakeupThread (0x13A7B8) for 0x3B0660 /
  0x3B0664 / 0x3B065C, then the ADXM server pass 0x139E90 (long; with the host-time clock deadlines come due
  inside it, so the handler checkpoints mid-way).
- Correction: the "freeze" is a ~205 s stall that ends by itself, and it is the 60 fps override, not the
  EE clock. Repro (owner): stand inside the glowing teleport orb in the middle of the room and open the menu.
  During the stall [60fps:frames] reports "0 of 0 tick frames, 0 of 600 others": no game tick at all, so
  every gated (frame-counting) function stops. [60fps:interval] showed the menu switching the requested
  interval 2 -> 1 (SetFrameInterval call at 0x1B8BC0); s_tick is recomputed only in frameEnd (0x1A2360),
  which this menu path does not call, so s_tick stayed at the last non-tick value from interval 2.
  The earlier runs with the "stuck" ADX flag had the same tickless stretches; the 0x3B06DC = 1 reading was
  most likely taken while the callback was mid-pass, not a dropped invocation (no invocation was ever
  abandoned: [ee:invocation-abandoned] never fired; the [ee:adx-flag-stuck] trap fired on a timer handler
  0x1A1DC0 completing during a main-thread ADXM pass).
  Fix: setFrameInterval60 recomputes s_tick when the interval changes (a new interval starts on a tick).
  The [ee:adx-flag-stuck] trap is removed again; still in: Q/D/P/R transfer tags, 512-entry ring,
  [60fps:interval].

## Run 72 (2026-10-30): static VU1 pipeline, post-load hang found in the EE clock

- tools/vu1recomp VU1RECOMP_STATIC=1 (default): the generator runs the pipeline model itself. Code per
  (pc, pipeline state), stalls and flag / Q commits fixed at generation time, no cycle budget, XGKICK sends
  its packet at once (x.kickNow), a guard on backward jumps exports to the interpreter. Exe 182 -> 124 MB.
- Hall with static VU1: ~60 fps, VIF1 busy ~40% (was ~45%), VU1 code ~27% of the time (was ~36%); commitDue,
  finish and pushFlag gone from the profile. Owner: input lag better.
- PS2X_VU1_VERIFY over a hall-sized load: 524288 runs, 0 mismatches; cycle counts differ (not compared by
  default since nothing reads them; PS2X_VU1_VERIFY_CYCLES=1 for strict). A checked run costs ~47 us against
  ~0.65 us, which gives ~1 fps in the hall: that is the verify, not the game. PS2X_VU1_VERIFY=N now checks
  every Nth run.
- Post-load hang (frequent, right after [60fps:interval] 1 -> 2; also in the 08:41 exe and with
  PS2X_VU1_COMPILED=0, so not VU1): the game kept running at ~15 dispatches/s with [ee:clock-jump] of 133 and
  266 ms. processDueDeadlines waits with wait_until for host time to catch up with the EE clock, and in
  host-time mode that sleep was counted as guest time: each wait pushed the clock further ahead of the host
  deadlines, so the next one grew. Fix: the wait resets the clock's lastTsc and carry. Result: no hang, hall
  60 fps, 0 clock jumps.
- The ADX trap (overrides/sfexa_adx_trap.cpp, still in) showed the VBlank handler on thread 1 being switched
  to thread 3 mid-way after waking a thread: preemption inside an interrupt handler, which the PS2 does not
  do. EeScheduler::inHandlerContext now defers that switch to the handler's end (applyPendingPreemption, run,
  checkpointDue, which renews the slice instead of returning forever). Correct but not the hang's cause.
- Step 3: compiled static programs keep no cycle count (cyc stays at the entry value, an export's ready
  cycles are relative to it); only vu1kcyc and verify read it. The guard is now x.loopsLeft, 2^24 backward
  jumps. vu1kcyc reads ~0 from here on. EFU ops are not compiled, so no cycle-based P timing is lost.
- run_current.bat starts muted (M toggles).
- Open: dark tint on entering a fortress area (new in these builds, owner; 0 VU1 mismatches so not a VU1
  computation error as far as verified), menu-open ~100 ms hitch.

## Interpolation over native 30 fps (2026-10-30)

Decision: native 30 fps stays untouched; in-between frames are built from finished frame chains (RT64 model).
Baseline: shop window present in 60/60 screenshots at native 30 fps (PS2X_60FPS unset).
Menu flicker with PS2X_60FPS=1: ListMenuDraw 0x222590 (block 0x4C4FC0) draws only with one-shot flag 0x2, set by 0x222980 from tick logic. Not fixed: the mode is dropped.

Frame chain (slot of manager 0x461430, entries of 16 bytes, about 1700 per frame): DMA tag, address, two VIF words. REF to packet data, CALL (0x5000) to lists at 0xC1xxxx/0xC2xxxx.
VU1 uploads (UNPACK V4-32) per draw: 508/4 = projection and camera; 496/4 = lighting colours; 504/2, 506/2; 384..492 step 4 = bone matrices (up to 28, orthonormal 3x3, world translation in row 3); then geometry at 0/512 (V3-16 0x78, V2-16 0x74, V4-5 0x7E).
Kick: 0x12F110 (D2_TADR, CHCR 0x145). Flip and wait: 0x1A23F0.
First attempt failed (PS2X_INTERP=2, off by default, code in ps2_memory.cpp): image and sprites broke, still 30 fps. Assumption was wrong: frames do not alternate between two buffers, every chain renders to FBP 0 and ends with copies to other targets (FBP 208, 504), so the in-between chain overwrites the same target. Why sprites break is not measured yet.
Fallback also failed (in-between chain sent before N+1, shown at VBlank, then N+1): owner reports a bad image. Cause not measured. Runtime hook removed; re-running a finished frame chain is not known to be safe in this game.

## Frame counter survey for native 60 fps (2026-10-30)
Direction (owner): logic really runs at 60, every frame counter rewritten, no interpolation, menus must work.
- Method: 15 sets of 8 consecutive updates on the clean 30 fps build (fortress hall, Fortress Menu, field battles).
  Words / halfwords with a constant step of up to 4 per update, floats with a linear step.
- Result: 228-1027 int and up to 841 float values per set; 4903 distinct int entries overall (each word often
  counted as word and halfword). Town about 250, battle 500-1000, Fortress Menu (state 36, interval 1) only 10.
- Most live values sit in heap pools. 0x188AB0C..: stride 0x30, -1 per update (values 65554+). Elements at
  0x173xxxx hold -2329 while 0x188AA54 holds +2329: same clock, so these may share one source (unverified).
  Float timers +1.0 per update exist at 0x16Bxxxx-0x16Dxxxx.
- Static scan of load / add / store: 1236 tight sites in 614 functions, 1580 wide sites in 844 game functions.
  It finds no writer for the pool fields at +0xC / +0x2C, so address-to-writer mapping needs a write watchpoint.
- Holding a counter for two updates is not enough: an equality check fires twice. Each counter kind needs its own fix.
- Not covered yet: dialogue, shop, cutscenes.

Write watch pass (runner watch.req, no rebuild, tag manual_20261030_232907_watch): 3703 counter kinds seen (region,
low address bits, type, step), 178 requests covered at most 712 words, mostly state 28. 768 tagged hits, 377 distinct
ee pc values in 286 functions. The ee pc is the last synced pc, so it can lag the real writer. Top: 0x2D6F50, 0x1AC9B0,
0x1A3FB0, 0x274AF0, 0x2270D0, 0x1A68F0, 0x1A7580, 0x23C6A0, 0x196E40, 0x2CEAA0, 0x205470. The list also holds CRI / kernel
code (0x13Axxx, 0x155xxx, 0x102320) and has not been classified. Generated functions have no host symbols (rip gives ??).
Owner saw cutscene flicker during this run; cause unchecked, the collector is a suspect.

Writer filter: of 286 functions seen by the watch, 215 have no field update (helpers, derived data), 55 are below
0x190000 (system / CRI, overlapping the helpers), 56 game functions update fields (heuristic, 20% of the kinds).
First rewrite: particlePool60 (0x274AF0): half move and half fade between ticks, undone before the original on the tick.
Elements spawned between ticks get a small position error. Not tested in the game yet.

## 60 fps: save window and pad edges (2026-10-31)

- Save prompt flicker: `PS2X_60FPS_CALLERS=1a7b70` showed three tick-only, gated callers in state 28, all under
  script command 0x273A10. It draws the window through 0x273B30 from gated script code. 0x273B30 only reads state,
  so it is replayed on the next skipped update of the same gated function (Fix::Skipped keeps v0 = 0).
  Owner confirmed the flicker is gone.
- textReset60 (0x1DBE00) removed: it did not fix the window and left tick text in the buffer between ticks.
- Yes/No selection lost presses: pad edges live one update and 0x273A10 reads them on ticks only. Edges of
  skipped updates are collected at frame end and merged into the pad word for gated code on the next tick.
  Owner confirmed selection works.
- Still tick-only and unchecked: the other window script commands in the 0x23B190 switch.

## 60 fps: character counters, first pass (2026-10-31)

- Reach of 0x1C4FE0: 910 functions, 48 with +-1 read-modify-write sites. Most in 0x1CCCD0 are event counters.
- Gated: timers 0x1FAC20, 0x1FAC80, 0x1FACE0, 0x1FB1E0; history ring 0x1FEB60.
- Charge: 0x1CCCD0 counts block +0x34 per update up to 0x1D9B00; that result is doubled, so the equality that
  starts the charged effect still fires once. All callers compare with per-update counters (HUD 0x349DF0).
- Held between ticks (Fix::Held): 0x1C6EA0 chara+0x788, +0x4A4; 0x1F7640 chara+0x6B0. Physics timers block +0xC,
  +0x10, +0x20 are held in the physics frame. Their checks may pass up to half a tick early.
- Open: 0x1F9220 +0x10, chara+0x5D0 in 0x1C4FE0, character effects 0x2B3940 / 0x2B3A80, 0x28E360 family.
- Not verified in game yet.

## 60 fps: character counters, second pass (2026-10-31)

- Owner on the first pass: better, no specific issue named.
- Gated 0x2B3940, character effect manager 0x4D4280; nothing under it reaches the draw functions checked.
- Not time counters: 0x28E360 / 0x28D530 / 0x28EDC0 (collision iterators), chara+0x5D0 (only compared between
  characters in 0x1D9880). 0x1C85F0 registers hit volumes per update; hit timing there is unchecked.
- 0x1F9220 chara+0x700 (+1 per update): no reader found yet.

## Movie flicker: decoder output compared with the disc (2026-10-31)

- The title movie is Sofdec, scene state 4, requested interval 1; it does not depend on game ticks.
- PS2X_60FPS_MOVIE=path records frames at 0x1B1C70 (sparse sample; pixels are stored as 16x16 macroblocks).
- Single-frame flashes at frames 1147 (white), 1531 and 1533 (pink) exist in the same positions in AFS file 0
  of sfbgm.afs when decoded by ffmpeg. They are part of the video.
- Presentation after 0x1B1C70 (texture upload, draw) was not compared.

## Movie glitch frames: host latch between DISPLAY writes (2026-10-31)

- Symptom: about one host frame in 800 showed the picture shifted right and clipped; the next frame was normal.
- PS2X_FRAME_RAW=path (ps2_runtime.cpp) writes a reduced RGB copy of each presented frame, each with a {w,h} header
  because the size changes with the window.
- Cause: 0x1A1F10 writes DISPLAY with MAGH 4 (19f9ff0204327c), then the override in sfexa_progressive.cpp rewrites
  it to the DTV value after the guest return (19f3ff008431be). latchHostPresentationFrame runs on the host thread
  and can read the raw value in between. sfexaPcsx2Plan is then inactive and the frame goes out with CRTC offsets.
- First theory (circuits disagree mid-swap) was wrong: that check never fired.
- Fix in the latch: when the plan drops out, up to two latches keep the last set with a plan. It sits in the latch,
  so it covers all movies and every other screen on that plan.
- Check, run manual_20261031_104956_plan, 9969 frames: 18 single-latch drops logged, A-B-A frames 0
  (8 and 6 in the runs before). Owner saw nothing abnormal.
- [sfexa:scanout] logs each change of the register set with its latch number (first 512).

## 2026-10-31: title side fill (run sides3)

Title background is eight untextured full-height 64-wide sprites, drawn with alpha blending
(`prim=46`) over a `prim=6` full-screen sprite; the GS trace of another boot frame showed `prim=6`, which
misled the first rule. The outer columns now extend to host edges 0/684 on the private surface, and
`SfexaSideRaster::sidesFilled()` keeps the 16:9 presentation for 8 scanouts after the last such column.
Art keeps its native scale. Checked by screenshot: title white to all 684 columns, ESRB logo unchanged,
aspect log shows no 4:3/16:9 flicker. The narrow bars left in a 2560x1369 window are the window
pillarbox of a 16:9 image. Stretching the title was rejected by the owner and reverted.

## 2026-10-31: enemy health bars past the 4:3 edge (run bars5)
Live `gif.req` capture of a battle frame settled it. Enemy bars (`prim=56`, tbp 7168) and damage digits
(`prim=de`, tbp 15312) use `test=0x5000d` and `zbuf=0x100031e`: bit 32 is ZMSK, so they write depth. Every
earlier rule required ZMSK=1 and never fired; the Z24/Z32 explanation was wrong. Nothing writes colour to
the side columns after the bars, so no overdraw either. Frame order in a battle: digits, then eight 64-wide
colour-masked `prim=46` columns that rewrite depth over the native area, then the bars. Those columns also
satisfy the boot art rule, so `sidesFilled()` stays set during battle. The fixed HUD shares tbp 14112/15312
with `test` 5800d/5c00d (the latter with DATE), so the rule keys on `test`.
The rule now lifts the HUD scissor and sets ZTST=always for these sprites. Checked by screenshot: a bar
crosses host column 598 on the right with its end cap. Digits and the left side not yet seen in a frame.

## 2026-10-31: effect object classes count updates (run fx1)
Mithril chest flash looked glitchy at 60 fps; capture showed intact textures, palettes and F=255, and the
owner suggested sped-up animation. Static check: 160 object classes in descriptors {size, init, update,
message, draw}; 0x285C60 calls class +4 (update) and ignores the result. None of the 48 classes with code in
0x2C4000-0x2DF800 (descriptors 0x43AA40-0x43B890) calls the frame step 0x1A2650, so lifetimes, fades and sizes
ran at 2x. Their update functions are now gated to the 30 Hz tick (`kGatedEffects`), draw still runs every
update. Particle pools inside them lose the half steps, so these effects move at 30 Hz. The other ~110
classes (0x2E0000-0x35FFFF) are not audited. Result in game pending.

## Particle half steps in gated effects (run fx2)
- Run fx1: owner confirmed effect speed and the chest flash are correct with the 48 update functions on the tick,
  but effect animation is visibly 30 fps.
- Particle pools updated inside a gated function lost their half step. `s_gatePools` now records them per
  (gated function, a0) on the tick; the skipped call between ticks applies the half step, and the tick takes it back.
  Pools with a callback (+0xA0) stay at the tick.
- Still at 30 Hz: non-particle fields in effect updates (fade block 0x27C920 +0xC, rotation phases, emitter
  positions, lights 0x279340). Those need per-class work.
- Run fx2: owner reports worse flashes. 0x274AF0 clamps colour at 0 (`vmaxx`), `particleHalfStep` did not, so a fading
  element could go negative between ticks. Half step clamped (run fx3).
- Owner reports a residual trail after flashes. 0x274C50 spawns before updating the pool, so the tick took the half
  step back from elements spawned that tick too: half a step behind, half a fade brighter. The half now comes back
  before the spawn (run fx4). Only 0x274A90 calls the spawner 0x2749C0.
- Run fx4: owner confirmed flash glitch and trail are gone; particles are smooth, but some animations stay at 30 fps.
- Queued (owner, run ob2): the automatic camera in cutscenes moves at 30 fps.
- Run ob2, fountain in the deserted village: owner reports a fast approach / recede effect. Six live shots show orbs and
  sparkles of changing size around the fountain; no object class seen in that scene clearly owns them (classes
  0x279990..0x2958F0 are field gimmicks). Link between the two not confirmed.
- Correction: owner says the fast approach / recede effect is not the fountain orbs. Not identified yet; the shots came after it.
- Owner on that effect: the whole image shrinks and expands very fast, roughly at 30 Hz. Six later shots keep one size. If
  the rate is right, tick and between-tick frames differ in screen scale or projection; not captured or verified yet.
- Run ob2, image pulsing 3.5% between two zooms: confirmed live. fdump shows FOV +0xA2 0x14C3/0x140D, height +0x158 210/202.5 and
  byte 0x4D2AD8 1/0 alternating per update. 0x295CF0 (camera zones) clears that close-up request every update, and script command 0x20BA90 -> 0x296090
  sets it once per tick. The request is now kept for the missed update (run cz1). Not verified in game.
- Open: the same function smooths with gain 0.2 and clamps per update, so camera approach runs faster at 60 updates.
- Queued (owner): input is swallowed in the merchant menu again.
- Run cz1: owner confirmed the camera pulsing is gone; merchant menu input is still bad.
- Merchant menu: list cursors (0x222980, 0x220290) read pad +8 = block +0x144, press or auto-repeat edges, one update long. Only
  +0x13C was collected for gated code, so cursor presses between ticks were lost. +0x144 is now collected too (run pd1).
- Run pd1: owner confirmed merchant menu input works.
- Run pd1, teleport to the arena and enemy appearance: the object list probe shows only field classes (0x279990..0x2958F0), no effect
  class 0x2C.... So these two effects do not run as objects of 0x285C60. Candidates: gated managers 0x2B3940, 0x292010,
  0x291580, 0x293000, 0x292AA0; not measured. Next: fdump during the effect.
- Queued (owner): popup window animations to 60 fps; camera movement in cutscenes to 60 fps.
- fdump in battle (run pd1, one set of 8 updates): 18267 tick-only words, nearly all in frame packet buffers 0x52xxxx/0x70xxxx, which swap
  per frame (false positives). Heap state left: 12 words. Rotation +0xA8 +0x5B0 per tick on three objects of class
  0x2C92F0 (descriptor 0x43ACA0, word at object +4, one 0xC80 apart), phase 0x1744A58 +0x2D8, fade 0x114EEFC +1/30, counters
  0xEE890C / 0xEE894C / 0x17441C4. Their link to enemy appearance is not shown: the capture moment is unconfirmed.
- Correction: the object probe reads the class at +0 only, while object 0x171F760 keeps descriptor 0x43ACA0 at +4, so "not objects of 0x285C60" above is unproven.
- Burst fdump during teleport (run pd1, tool scratchpad fxburst): the live pools have no callback (+0xA0 = 0), so their elements take half steps;
  life counters on ticks are expected. Manager 0x4D4280 and lights 0x4C79xx step on ticks. A 'PXMB' block (magic bytes 50 58 4D 42, name "1 - Default",
  here at 0xFA9650) holds +0x10 length 35.0, +0x18 frame +1.0 per tick; a sibling at 0xFA9700 keeps fade +0x2C = frame / length. The enemy capture
  had the same shape (0x114EEFC, +1/30). Writer not found; 0x196E40 matches the offsets, but +0x1C speed reads 0 here. Link to the effect is likely, not proven.
- Write watch on the PXMB frame (run pd1, 33 ms per hit): writer is 0x1A5560, which samples material curves at a float time given by its caller; 94
  blocks in memory, 5 advancing, all looping. New materialAnim60 samples half a step ahead between ticks when the time advanced on the last tick; the
  tick stays the game's value. Rule at the time: a looping time wrap gives step <= 0 and skips one half step (run ma1). Not verified in game.
- Run ma1, materialAnim60: owner reports teleport and enemy appearance still 30 fps, so material time was not the main cause.
- Effect objects found in fdump by descriptor word (a0 + 0x24, descriptors 0x43A000..0x43C000): this also explains why the class probe missed them. Class 0x2D74A0 (50 objects, 18 active): pool at a0 + 0x30, elements step every update (position and colour at half steps), so its particles are 60 fps; only a0 + 0x12C (light level, 0x2D3ED0 -> 0x279380) stays tick-only. The dump moment is not tied to the effect; live capture tool: scratchpad fxwatch.py.
- Live capture of the arena arrival (run ma2, fxwatch): the "teleport" and enemy appearance are the beams right after loading, about 2.5 s, classes 0x2C76B0 (size 0x6C0), 0x2C7FC0, 0x2CBAA0, 0x2D39E0, 0x2C92F0, 0x2C4A70. Their positions, fade +0x8C and 16-bit angles live inside the object and step on ticks only: 137 tick-only words inside objects; the largest runs outside are frame packets, the small remainder was not reviewed.
- objectHalfTick / objectHalfStep (gated<I>, descriptor checked at a0 + 0x24): between ticks floats and 16-bit angles of a0 + 0x30 .. a0 + size take half of the last tick's change, the tick restores exact values. Pointers, small counters and jumps stay. Not verified yet.
- Run ob1: owner reports arena beams "стало получше" and moves on to popup windows and cutscene camera. Lights of these effects stay on ticks.
- ui trace (run ui1, PS2X_60FPS_UILOG, written per update): cutscene camera mode 2 moves only on ticks (distance 2319 on ticks, 0 between); mode 3 is even. Windows at interval 2: open / close counter +8 steps by 2 on ticks only, from gated script code (0x1A2650 returns the requested interval there), while the kept bit makes 0x220EC0 skip its own animation.
- cameraView60 on 0x1DB1B0: an update that moves the camera after one that did not shows the midpoint of position and target, all modes; jumps over 200 stay as cuts; frameEnd restores. windowsUpdate60: between ticks a kept animating window sees counter - 1, restored in frameEnd. Not verified yet.
- Run cv1: owner confirms cutscenes and popup windows are smooth ("стали плавными"). cameraView60 and the window counter midpoint stand.
- Capture cw1 (context windows in the field): window target +0x98 / +0x9C moves on ticks only (52, 52, 50, 50, 49, 49, 48, 48) while the window follows its anchor. windowTargetHalf (windowsUpdate60) shows the midpoint on the update that moved it, as the camera does; jumps of 64 or more stay. Run cw2: owner confirms context windows ("все отлично").
- Run cn1, PS2X_60FPS_COUNTERS=C:\sfexa\counters.txt: 66 bursts, nearly all state 28, about 1030 keys. Largest attributed tick-only groups: 0x43B7E0 (update 0x2DBF80), 0x43B1E0, 0x43AEC0 (update 0x2D2F70), 0x3DAF40, 0x43FCC0 (update 0x336CD0, not gated). Candidate for double speed: 0x43FD20 (update 0x3380C0) +0x70 steps every update. Large unattributed tick-only areas 0x524000.. and 0x70E000..0x731000. Not analysed further yet.
- Run cn1, owner report in the grass field: black rectangle behind the plants around the character (generated/cn1_glitch.png) and an fps drop. Frame time rose from 16.7 to 18-20 ms in the last 6 of 18 reports, with one host hitch draw=166.6 ms. The collector ran during the 16.7 ms reports too, so it is unlikely to be the cause. Cause not known.
- Grass field black blocks (cn1 glitch) fixed: a paraLLEl-GS pass of exactly 65536 primitives loses whole coarse tiles. Live limit test: 65535..4000 clean, 65536 black. MaxPrimitivesPerFlush = 64K-1 (gs_renderer.hpp). Run gb5: owner confirms the blocks are gone. Why 65536 fails was not traced.
- Grass field drop (25 ms frames) sampled from outside the live process (RIP + stack scan, llvm-symbolizer). GS thread: 23% fence wait, 16.6% compute_page_rect. Fixed compute_page_rect with a thread-local cache (down to 2.5%) and frame contexts 4 -> 32 (paraLLEl-GS flushes every 4096 primitives). Run gb5: frame still 25 ms and the whole fence wait moved to Present, shown.fence->wait() on the synchronous readback; GS thread was then 30% idle, so GS CPU time was not the limit.
- Run gb6, same build, PS2X_PGS_READBACK_ASYNC=1 and no PS2X_VU1_VERIFY: 16.7 ms frames at the spot, 60 fps, owner confirms. Both changed together, so their shares are not separated. How the GS side wait reaches the EE frame loop is not explained. Async readback is now the default (PS2X_PGS_READBACK_SYNC=1 for the old path), one host frame of extra latency; VU1 verify was only in the debug launch.
- Same scene, gif.bin capture: triangle culling works. VU1 culls with ADC (17564 triangles not kicked, 29%), kept triangles 39938 cw vs 2415 ccw, 42.7K drawn. 51% of drawn triangles are under 4 px, 3.66 Mpx fill estimated on a 0.2 Mpx target, 63% of it from 382 large primitives.

## 2026-10-31 — gb7: a second, transient 30 fps state at the grass spot
- gb7 (async readback default, same env as gb6) stood at 33.2-33.7 ms for about a minute at the grass spot (15:23:45-15:25:15), then went back to 16.7 ms by itself at the same spot, no change made. gb6 did not show it.
- Not overload: during the drop VIF1 idle 51%, GS work 31%, GPU 36-39% at 510-555 MHz; at 60 fps VIF1 idle 20%, GS work 48%, GPU 43% at 780 MHz. Main thread only sleeps in the timer (PS2X_PRESENT_PACING=0), so it is not what holds the rate.
- `[ee:clock-jump]` lines appear only in the drop windows: gb7 101, gb5 4, gb6 0. The EE thread is held in host code for 17-26 ms; the printed pc is only the first checkpoint after the hold (0x169AC8 / 0x169CC0, DMA channels 8 and 9 helper, called from 0x169908). In the drop EE samples sit in waitVif1Idle (34%) under sceGsSyncPath. Cause not established.
- Added always-on `[vif1:long-wait]` (>= 8 ms) in timedVif1Wait to pair with clock-jump.
- Cause found (run gb8, drop caught live): GSRenderer's background pre-prime of all shader variants (gs_renderer.cpp, std::async on half the logical cores, 12 threads here at about 50% in create_pipeline / the NVIDIA compiler). With a warm driver cache it is instant (gb4-gb6: 0 `Stalled compile`); cold (gb3, gb7, gb8: 35) it runs about 130 s from launch. The drop ended the moment those threads went quiet (15:34:36: 33.5 -> 28.5 -> 17 ms, GPU back to 780 MHz). What makes the driver cache cold after some rebuilds and not others is unknown. Long VIF1 waits (10-12 ms on 0x10003C00) were a symptom. Change: 2 threads at background priority, remainder of the task split no longer dropped.
- Correction: 2 background threads did not cure the drop (gb9: 32 ms at the grass while they ran), so it is not the number of busy cores; how the compile slows the frame is not established. gb10 with no precompile at all (PGS_SKIP_COMPILATION_TASKS=1): owner confirmed 60 fps at the grass. The pre-prime is a paraLLEl-GS default, never asked for by this project. Now off unless PGS_COMPILATION_TASKS=1; pipelines build on first use.
- Pipeline cache file: gs_gl_interop loads pipeline_cache.bin next to the executable at device creation (PS2X_PGS_PIPELINE_CACHE overrides) and writes it when it grew, every 600 presents under the backend lock and at shutdown, replaced through a .tmp. Granite's own handling needs GRANITE_VULKAN_SYSTEM_HANDLES, which is off, so before this nothing was saved by the runtime. Log lines `[pgs:cache]`. Measured: gb12 (no file) 38 Stalled compile, 1255 ms total, 127.8 ms max, saved 1602739 bytes; gb13 (same exe, no rebuild) loaded 1602739 of 1602739 bytes, 0 Stalled compile for the whole run. gb13 ran about a minute; whether a new shader appears on later scenes is not covered, those still compile on first use and extend the file.

## 60 fps: player speed and the Charge Attack tutorial (2026-10-31)

- Owner in gb14: the script cannot finish Toma's tutorial technique; Toma runs noticeably too fast.
- Writers of chara+0x520 by write watch: 0x1C25E4 / 0x1C2644 in 0x1C1D60 (stick run), 0x1BFE30 (move to target).
- 0x1C1D60 and 0x1CC870 move by 0x1D2800 per update, with no frame step, so the player ran at 2x. Fix: both call sites get half.
- 0x1BFE30 moves toward +0x5E0 by +0x600 per update when +0x611 is set (setters 0x1BFBB0..0x1BFD60). Fix: +0x600 scaled for the call.
- Owner: the fix must cover all characters, enemies included. 0x1F8280 walks by 0x1D2800 * block +0xA percent on every update; its f12 is an arrival distance, so the run 33 note calling it a distance was wrong and the old enemyMove60 only shrank that distance. Removed; 0x1D2800 is now halved for 0x1F8280 too. 0x1F9750 aims 10 steps ahead with it (kept), 0x1F9220 drops it.
- Other position writers not yet classified: 0x1C2890, 0x1CF730, 0x1D3914 / 0x1D39D0, 0x1D8BD8 / 0x1D8C5C, 0x1F8DE8.
- The tutorial script text is the Charge Attack lesson (box broken only by a Charge Attack). Whether the speed caused the failure is not established: test in game.

- gb15, owner: Toma walks instead of running. Halving 0x1D2800 was wrong: 0x1C1D60, 0x1CC870 and 0x1F8280 compare that distance with the motion thresholds (0x1D7E80 table, 0x1D7F30 / 0x1D7F50) to pick walk or run and derive the motion speed from it. The speed stays now and only the position change is halved: in 0x1F8280 after the call (Fix::HalfMove, jumps of 200 units or more left alone), in the player movers at their 0x1AB810 calls (return addresses 0x1C24D8, 0x1CCA2C).
- gb17 (60 fps) vs gb18 (30 fps, our runner with PS2X_60FPS off), PS2X_CHARA_SPEED log: Toma's full run is 12.000 units per update at 60 and 24.000 at 30, both 720 units/s (steady stretches 719-720, about 4-8 s each). Enemies and the tutorial were not measured here.

## 60 fps: combo window and scripted walk (2026-10-31)

- The speed fix did not change the tutorial. Comparing gb20 (60) and gb21 (30): at 30 fps the actions run 23, 24, 27, 30
  (attack state 1, then 4); at 60 fps action 23 played out and returned to 20.
- Script trace (PS2X_SCRIPT_TRACE, every native of table 0x42D480): gb22 and gb23 run the same natives on every tick, and
  none of them sets action 24. The script is not the cause. Natives 0x212620 / 0x212720 can set an action, but not here.
- Cause: 0x1CCCD0 advances the combo when motion frame >= table +4 and 0x1B5350 sees the button. 0x1B5350 reads 0x495A50,
  rebuilt by 0x1B5250 from 8-bit shift registers shifted per update, so the window was 0.27 s at 30 fps and 0.13 s at 60.
  Fix: 0x1B5250 gated, with collected edges, so it counts ticks again. Applies to every combo, 0x1C1D60 reads it too.
- gb24 (60): press at 31.10 s, action 24 at 31.25 s, 0.15 s later, outside the old window. Then 27 / state 1 while held.
  Released 0.08 s into the charge: action 28, state 2, charge 5, back to 20. Charge to the end not exercised at 60.
- gb24 actions follow pad bits at 0x49383C (X = 0x40), but those are not the player's: 0x1AD070 replays recorded input into
  the pad state (mode 0x4936C0 == 2, 0x20-byte records at 0x4936CC, one per pad read). At 60 fps it ran twice as fast, which
  is why the demonstration broke. Fix: padReplay60 advances records on ticks only, holds buttons and stick between them.
- Scripted walk: 0x1BFE30 picks action 1 or 2 by its step +0x600, so scaling the step gave walk instead of jog. Step kept,
  only the position change halved (0x1AB810 call at ra 0x1BFED8; the last step to the target stays whole). gb22: action 2.

- Owner confirmed in gb25: the Charge Attack demonstration completes at 60 fps with the replay paced by ticks.

## 60 fps: counter run, chapter 1 (2026-10-31)

Counter run gb26, 315 bursts. None of the update functions of 18 classes reads the frame step except 0x34FDC0, and all of them
stepped life or phase counters per update (descriptor: update): 0x43FC10: 0x3356D0, 0x43FC30: 0x335AB0, 0x43FC50: 0x336130,
0x43FD00: 0x3379A0, 0x43FD20: 0x3380C0, 0x43FDA0: 0x339A10, 0x3D9630: 0x1E4D80, 0x3D9680: 0x1E5930, 0x3D96A0: 0x1E5FF0,
0x3D96C0: 0x1E6860, 0x3D9CD0: 0x1EF840, 0x43E7E0: 0x2EB690, 0x43E800: 0x2EBA20, 0x43E9B0: 0x2F3300, 0x43EB80: 0x2FC430,
0x43F1F0: 0x3079D0, 0x43F2B0: 0x30C140, 0x441D80: 0x34FDC0. All added to kGatedEffects with half steps. Not classified yet:
0x495BF0, 0x4C4F64, 0xC5607C, 0xEE09C4, 0x496114, 0x1FF6EC8, 0xC67600.

## 60 fps: counter run gb27, chapter 1 (2026-10-31)

- Gating the 18 classes of gb26: update lines 527 -> 246, those classes at zero in `counters_gb27.txt`.
- 182 of the 246 are live particles (+0xC life, +0xE = 1, stride 0x40), mostly attributed to false classes by the
  backward owner search. Their updater is 0x2C4150 (class 0x437550, update 0x284470, single caller), which walks the
  elements through 0x274910 and so never reached the 0x274AF0 gate. Fix: 0x284470 gated, 0x2C4150 feeds its pool
  (a0 + 0x50) to the existing half-step path. The element spin +0x30/+0x32 stays at the tick.
- Gated too: 0x1CC720, 0x336CD0, 0x338FE0: plain lifetime counters (`+= 1` per update, delete at limit).
- Correct per update, left alone: 0x45117C (frame counter of 0x1A23F0), 0x451224 (play time from the VSync callback
  0x1A1DE0 -> 0x1B2960).
- Not resolved, no static writer found, need a watch in game: 0x461434, 0x45DFD0, 0x495BF0, 0x493860, 0x4C4F64
  (reset 0x203200, read 0x2032E0), 0xC5607C, 0x1FF6EC8, 0x495CE0, the 11 words of form 0x0002xxxx at +0x14.
- Class 0x43E5B0 +0xFC0 is a false owner: 0x2EAA70 reads that field as a float.
- Not verified in game.

## 60 fps: counter run gb29, chapter 1 (2026-10-31)

- gb28 hung once: saved ra of 0x1A4090 at 0x1FFFFC0 overwritten with 0x64, main thread jumped to 0x64; textures were
  already gone in a capture about 40 s before. Cause unknown. gb29, same code plus `stackTrap`, did not reproduce it:
  the trap logged only its first line, no missing target, no report of lost textures.
- Counters: 187 bursts, 99 update lines (gb27: 367 bursts, 246 lines). Live particles of 0x2C4150 (+0xC, flag 1) are gone.
- New: class 0x4333D0 (update 0x26C820, size 0x1FA0): element timers +0xA8 at stride 0x50, follows the character
  position through +0x30 every update. Elements of form 0x0002xxxx at +0x14: possibly 0x289D30 (caller 0x27E500), not verified.
- Effect fixes not confirmed in game by the owner yet.

## 60 fps: gb34, ring and texture loss (2026-10-31)

- Owner: ring fixed. The same run then lost all textures; the game kept running at 60 fps (captures in `C:\sfexa\notex_gb34`).
- Not the pipeline cache and not the GS: the game itself sends TEX0 = 0x10 in its draw lists (a good list has real TEX0 values
  at the same place, e.g. 0x5270A8) and no valid TEX0 records remain for the materials in use.
- Guest memory was stomped: words of the code image differ from the ELF (0x100040, 0x1A95E0, 0x2C0020), plus 0x440054, 0x4400A4,
  0x4400F4 and records of stride 0x28 at 0x1A60020, 0x1BD0010. The values are {0x60 (TEX1), TEX0}, written through wrong
  pointers. The gb33 dump matches the ELF exactly. Writer not found. Recompiled code does not read the code image, so these
  stomps are silent. Same family as gb28 (0x64 on the stack, textures gone); cause unknown.
- gb35: `codeTrap` logs the first update that changes the code image. The matrix half step no longer touches pointers
  (+0x88 model of 0x27EBA0 objects lies in +0x60..+0x9F); whether that was the cause is not known.

- Owner report: broken barrels and crates, and the pulsing ring on items and interaction spots, look double speed.
  Gated 0x2811A0, 0x282990, 0x283F30 (fade 0x286EA0 +-0.1 per update, stage timers). Which class is the barrel or the ring
  is not established; 0x280430, 0x27F9D0, 0x285220 (through 0x27EBA0) are not gated.

- gb31/gb32: 0x285C60 clears bit 0 of +0x18 before each update, the update sets it: skipped updates now keep the last tick's bit.
  Pickups are class 0x437220 (group 0x4C7800). Their drawn matrix +0x60 gets its own half step.
- Owner (compared with the reference): pulsing ring and waterfalls double speed. 0x286A80 WrapTime is fed 1 per update by
  class 0x436FD0 (49 objects) and 0x27EBA0; its step now follows the frame step. 0x27EBA0 gated too. Waterfall link not verified.
- gb33, owner report: waterfalls, chimney smoke and crate break speed fixed, textures held. Pulsing ring still double speed, item pickup still jerks, crate break animation runs at 30 fps.
  Ring source not found: not the frame counter 0x45117C (read only by the main loop), not the collision query list 0x4D17D0 readers 0x28D530/0x28E360/0x28EDC0. Next: fdump at a ring.
- Ring found with an 8-frame dump at the fountain: 0x294AA0 updates state 0x4D2A70 (0.32 ease, pulse angle +0x30 += 0x71C per update), 0x294D00 draws it with two models 0x157B300, 0x157B540.
  Target 0x4C79A0/A4 alternated 1 / -1 per update, so position and fade sat in a two-value cycle (441 <-> 412). It is reset in 0x278900 and set on ticks after 0x294AA0 has run, so only the update after a tick sees it. ringUpdate60 runs the game code on that update and adds half the pulse on each update.
  Class 0x4375D0 (update through 0x27EBA0) added to worldObject: bit 0 of +0x18 alternated 1/0.

## 60 fps: pickups and the interaction target (gb36, gb37)

- Pickup flicker: half step extrapolated jumps of class 0x437220. objectHalfStep now skips an update where state +0x120 changed, and an update at rest where y moved (0x280DB0 puts the item on the rest position one tick after landing, a 40 unit jump). gb36 log still showed matrix y +20 for one update after landing; the second condition is for that.
- Description of the selected item flickered at 30 Hz. fdump gb36 at a pickup: the grid 0x4D17D0 alternates 0x10 / 2 entries and target 0x4C79A0 alternates 1 / -1. The target is scanned at every update by 0x2788F0 -> 0x294530 -> 0x294410 (called at 0x1B86D0 after 0x278900), but gated objects enter the grid (0x28C3A0) on ticks only. 0x2788F0 added to kGated: the target of the tick holds to the next tick. Other grid readers still see the short grid between ticks.
- Open: in the gb36 log pos +0x30 differs from matrix by a power of two (2, 8, 32) on some half updates. The drawn matrix is right.

## 60 fps: debris spin, HUD halos, map arrow (gb38)

- Debris of breakable objects: 0x283B00 spawns effect 0x284470 (descriptor 0x437558, list pool at +0x70+0x50). Position and fade were half stepped, spin +0x30/+0x32 stayed on ticks. particleHalfStep now takes half the spin for pools of 0x2C4150.
- HUD halos: three parts add 0x444 per update to their angle: 0x2AB7D0 (0x4D40C2), 0x2ADB90 (0x4D4162), 0x2AFB90 (0x4D4272), all from 0x2A7590. kPulseUpdates takes half back when the interval is 2. The eases in the same functions still run per update.
- gb38 owner report: map arrow fixed; debris and halos not. Debris spin half step did not change what the owner sees, so a dump at the break is added ([break] line, first object that reaches 0 hit points).
- Map arrow (R2): angle 0x4D4E16 (state 0x4D4D00 +0x116) +0x5B0 per update in 0x2BC990. kPulseUpdates takes half back. Ease +0x124 in the same function still runs per update.

## 2026-10-31: ogres stuck standing at 60 fps (runs gb40, gb41, gb41o)
- Character script variables live at chara +0x300.. (+0x310 state, +0x354 time in state). State 1 (action 0x24) times out after 128 ticks into 0, 0x1A or 0xB.
- At 30 fps: state 0xB, action 0x11 for 24 updates, then 0xC, 0xD, 0. At 60 fps the same state never left: action fell to 0 after 50 updates and the script kept waiting.
- Cause: the clip-end flag chara +0x7A8 is written by 0x1C0E80 on every update, character scripts read it on ticks after 0x1C4FE0. An end between ticks was lost. charaMotion60 reports it on the next tick.
- Confirmed in gb42: the owner saw ogres react after standing away; log shows slot 21 going 0xB -> 0xC (update 2409) -> 0xD (update 2531).
- Debris of breakables in gb40 ([debris]): element 0 moves and spins by a half step on every update, so the 0x284470 pool itself runs at 60 fps. The 30 fps look of breaking objects is not explained by this pool.
- gb39 froze after guest code was overwritten at 0x1A95D0 and 0x310690..0x310714 (updates 4331, 4335), thread pc 0xA8C496A4. Writer not found; gb40 onward run with the code pages read only ([code:guard]).
- gb42 caught the code writer once: 0x19C3F0 (block split) with node a3 = 0x30305F31 ("1_00"), owner s0 = 0x10000, callback 0x1A95D0, about 150 updates after a scene start. Blocks are texture blocks: 0x19C520(heap, size, callback, texture), nodes at 0x47C520 (0x400 of 0x14 bytes: +0 offset | 0x8000 used, +2 size, +4 callback, +8 owner, +C prev, +10 next). The same text sits alone at 0x10014 and in the name m14_1_00 at 0x12A3A90. Owner 0x10000 is not a texture object: caller unknown, [block:alloc] added in gb43. Same writer as the gb39 records {0x8008, 0x1A95D0, 0x3D, 0x47E5DC}.
- gb43 trap: block list check at each allocation and frame end ([block:bad], [block:last], one fdump), bad calls with guest stack ([block:alloc]), page 0x10000 read only ([code:guard] with write 10xxx).
- Breakables, gb42 dump at the break of 0x1646D40: no field of the object or its debris pool steps only on ticks. 0x2C3300 reads pos +0x10, colour +0x20 and angles +0x30/+0x32 of each element on every draw, so the debris is 60 fps in guest data. Tick-only data in the same dumps belongs to other pools (stride 0x30 emitters tagged INV0, block 0x174F040 at 7546, 5, 748; pool 0x15EA5xx): velocity and colour step on ticks, position on every update. Their position step was not compared with 30 fps.

## 2026-10-31: freeze in gb43, material table overwritten
- [block:alloc] fired at update 1200 from text drawing: 0x2A8800 -> 0x275BB0 -> 0x1A7B70 -> 0x1AA9A0 -> 0x1AA4E0 -> 0x1AA290, then other draws. 0x1AA9A0(sheet, index) reads the table [0x493654] = 0x89BEC0 (8 byte entries, +4 materials of 0x28 bytes), which held code words, so the owners were garbage and the block lists were damaged afterwards. The writes over guest code are a consequence.
- RAM 0x700000..0x940000 was being rewritten over and over, about 0x50000+ per frame, with pieces of guest code and zero gaps (16 byte runs). Pool at 0x89BE80, size 0x380000 (0x493640). Writer unknown: gb44 guards the table page and logs each new host instruction with host registers.

## 2026-10-31: writer of RAM 0x700000..0x940000 found (gb45)

- gb44 crashed at boot with the trap; handler and red loop fixed, cause not proven.
- gb45 froze at update 440 with the full trap. First write on the table page: 0x274D90 (particle pool draw), into the
  packet buffer. Buffer 1 of context 0x461430: tags 0x6BFE00, data 0x6FFE00, capacity 0x19C000, end 0x89BE00, right
  below the texture pool 0x89BE80.
- Chain tag at 0x71F0B0 shows qwc 0x16BC, next data at 0x935C70: the real size was 0x216BC, the 16-bit tag field
  (0x12F330) cut it. One draw wrote 2.1 MB.
- Cause: pool 0x17520F0 (block tag BOMB, spawn callback 0x2D1FD0, 8 live elements) has live count +0x60 = 0xFFFC.
  0x274D90 walks elements until it has found that many live ones, with no limit, wraps RAM and copies code into the
  packet. This explains code words over 0x700000..0x940000, the material table damage and the text freeze.
- Who wrote 0xFFFC is open. The game only changes the count as a word by one; high half 0 means a 16-bit write. The
  debris spin half step (element +0x30) was checked and refuted: floats of that element are untouched.
- gb46: 0x274D90 recounts live elements and corrects the count ([pool:live]); [pool:writer]/[pool:jump] trap on the
  count page of the last 16 drawn pools.
- The crate test of gb45 had no [break] and no [debris] lines, so red paint says nothing yet.
- Owner broke crates in gb45: pieces not red, and 0 [break], 0 [debris] in that run, so these pieces did not come from 0x283B00/0x2C3300. gb46 paints BOMB pools (spawn 0x2D1FD0) red and other 0x274D90 pools blue, and logs each spawn callback.
- gb46: crates, pots and chests paint blue: their pieces are 0x274D90 pools but not BOMB. Spawn callbacks seen: 0x2C4270, 0x2D1890, 0x2D6F50 (all with +0xA0 = 0 at setup 0x2C45C0; drawn by 0x27CE20, updated through 0x274C50). gb47 traces the first live element at every draw instead of painting.
- gb47 crate trace (3 pools, 332 lines, updates 144..207): spawn 0x2C4270/0x2D1890/0x2D6F50 are all drawn on every update, half 1 between ticks, positions advance evenly (0x2C4270: 14.75, 14.75, 13.28, 13.27), colour fades every update. 0x274D90 reads no life or age, so no tick-rate flipbook there. Particle data is 60 fps. Not checked: origin matrix of draw mode 3 pools (0x2D6F50, local coordinates).
- Hitch at crate hit: gb42/gb45 (no pool guard) show 0..2 late frames per 600 with crate hits; gb46/gb47 (pool page guard, each element write two exceptions) show up to 91. The hitch measured there is the trap. Separately every 5 s window has one 70..90 ms frame, also idle (queued). gb48 removes the guard and trace, keeps the count correction and [pool:live]. The writer of 0xFFFC stays unknown.
- Owner asked to keep the pool guard: restored in gb48 (only the position trace is gone). Late frames at crate hits in gb46..gb48 are the guard, not the game.

### Particle live count corruption: root cause (gb48)
- gb48 pool guard caught `[pool:jump] count 175ae10 c to 4 host +0x2380af`, then `[pool:live] pool 175adb0 live 4 actual 12`. Host function 0x237ce0 is `objectHalfStep`, gate of BOMB update 0x2D2340 (object 0x175AD80, embedded pool at +0x30).
- `angleMotion` took the pool live count for an angle: count falling by 16 on two ticks gives to + step / 2, so 12 -> 4 and 4 -> 0xFFFC. High half stays 0, as seen. This is the 0xFFFC that ran 0x274D90 over the packet buffer.
- Fix: `objectHalfStep` skips header (+0..+0xB0) and elements of the pools registered under the object's gate key. `particleDraw60` correction stays as a check; `[pool:live]` now should never fire.
- Page guard of the pool count caused the late frames at hits (two exceptions per element write on the page); now only with PS2X_POOL_GUARD=1.

### Crate break on screen (gb50)
- 24-frame burst at a crate hit: particles move on every frame (data and screen agree), but the crate panels and lid stand still for two frames: the 30 fps part is the crate mesh, not the 0x274D90 pools. No [break] line in that run, so this crate does not go through 0x283B00. gb51 adds 8 fdumps 10 updates after the hit to find the mesh state.
- gb51 fdumps: crate pieces are a soft body. Object class 0x437180 (update 0x27EBA0), body at +0x170, solver 0x289D30 (tick), matrices 0x289E20, nodes and springs in pieces of 0x260 bytes, 0x27DFF0 node collision. gb52 half-steps the nodes between ticks, rebuilds the matrices, restores exact positions at the tick.

## gb52: soft body half step on screen

Three crate/pot breaks captured at 60 Hz (24-frame bursts). The hottest tiles change on every step and no longer alternate between change and no change; `[pool:live]` and `[host:fault]` are absent from the run. One burst holds one fully repeated frame (step 7 of burst 2), which belongs to the queued periodic long frame, not to the soft bodies.

## Generator glow at 30 Hz, gb53

Generator is character table entry 8 at (833, 404, -1000). Model, crystals and skeleton change every update. A 24-frame capture with a still camera shows the big glow blobs changing on one parity only. Effect object tags ME21 (class 0x43AB60) and ME24 (class 0x43ABC0) hold emitters with an embedded pool; draw 0x2CD790 puts a billboard quad at the pool position, spun by the halfword 0xC before it. The update moves that position on ticks. The gb49 pool exclusion in objectHalfStep also skipped pool +0x00..+0x0B, so the regression came from that fix. gb54 keeps the exclusion from pool +0x0C.

## Metal Core at 30 Hz, gb55
Generator glow confirmed at 60 by the owner in gb54. Metal Core: objects of classes 0x4371E0 (0x165F280) and 0x437180 (0x1664B00), update through 0x27EBA0, model at +0x88. A 24-frame burst shows the rings and the sphere changing on one parity only, the rest of the scene on both. Gating 0x27EBA0 left the model pose on ticks. 0x196EE0(model, flags): bit 0 evaluates the pose at frame +0x18 (0x196D50), bit 1 adds step +0x1C (0x196E40); the update calls it with 3. gb55 `modelHalfStep` evaluates the real pose at the middle of the last step between ticks (0x196EE0 with 1, 0x190B00, 0x190B90 at object +0xD0) and restores the frame. Covers every animated model of 0x27EBA0 objects. Not verified in game yet.

Owner confirmed Metal Core at 60 in gb55.

## Chapter 2 run, gb56
Fatal trap added, always on and passive: `[trap:fault]` on the first host faults (also illegal instruction, division,
heap corruption; stack overflow is logged only) and `[trap:hang]` when field frames stop for 10 s. Each logs tick, gate
key, guest registers and code addresses on the stack, and writes RAM to `generated/ctl_blockers/<kind>_<update>.bin`
(8 files at most). Code guard report limit raised from 40 to 200. Counters go to `C:\sfexa\counters_ch2.txt`.

Zoom pulse again in chapter 2 (mounted knight fight, gb56): 24-frame burst, step diff 9.1, two-step diff 0.3, camera +0x158
70 / 86.116 per update, close-up byte 0. 0x295CF0 smoothed every update while scripts write the same values on ticks. gb57
runs 0x295CF0 on ticks only (replaces the close-up request hack) and leaves the half steps to cameraView60. Also fixes the
double gain noted earlier. Not verified yet.

gb57 result: pulse stays, camera +0x158 is now 70 at every frame end, but the view still alternates. Order of a tick: 0x295CF0
(base + zones), view, then a script back to the preset (0x20B2C0 -> 0x1DA830 -> 0x1DA9D0). Without zones between ticks the
view gets the bare base. gb58: 0x295AC0 wrapper keeps the values of the tick, non-tick updates show them, frameEnd restores
the base. Fields: +0x184 roll, +0x188 yaw, +0x18A pitch, +0x18E fov, +0x158 height. Not verified yet.

## gb58 camera confirmed; resource heap crash in chapter 2, gb59 (2026-11-01)

gb58 fixed the zoom pulse (owner: the screen no longer jerks). The same run then stopped with
`[sfexa:resource-pressure] exhausted; no safely retired portrait`, in scene state 36, about 22 minutes
after the first recovery (retired 42AB04, request 4096). Not caused by the camera or by a trap.
Resource heap 493640: 0x380000 bytes at 89BE80, at the first pressure 1664 bytes free, 3.17 MB IBUF,
0.36 MB CBUF, 1 live/1 retired/1 live portrait. A portrait takes up to 56 images of 4096+64 bytes.
No dump exists of the failing moment, so which check failed is unknown: no portrait with ticks 1, or busy DMA.
201470 (the retirement tick) runs through 2021F0 only from 1B8114/1B8724, so not in every scene state.
gb59: any zero-ref portrait with ticks>0 qualifies, nearest to its end first; busy DMA is drained for up to
about 100 ms instead of failing at once; a failure logs `[sfexa:resource-exhausted]` (request, ra, heap, DMA,
portraits) and writes `<heap capture>.exhausted.bin`. Early retirement could show one stale frame of a portrait.

## Chapter 2 counters, first pass, gb60 (2026-11-01)

The counter files hold 126 update-kind fields. A net change of 5 over a burst is a real counter; a net change of 1 over
the same 5 steps is a word flipping between two values. Worked with cnt2.py logic on counters_ch2*.txt, all state 28.

Closed in gb60, skipped between ticks by tickOnly:
- 0x1E3470: low health pulse, block 0x495C40: +0 / +4 fade to 30, +8 wraps at 60, +C wraps at 20, +0x10 fade to 20, result +0x14.
- 0x203590: battle music hold 0x4C4F64, 150 updates after 0x495BAC (count made by 0x1C5380) falls to 0, then 0x1E1860 fades.
- 0x1E1E00: sound fade 0x495D9C, +1 up to +4 and lerp, then voice volumes.

Fine as they are:
- 0x45117C, 0x451224: frame counter and play time. 0x45DFD0, 0x461434: library code around 0x11B000 and 0x12E000.
- 0x495B64, 0x495B68: 0x1BCCB0 adds the frame step 0x1A2650, the counter run shows step 1 per update.
- chara+0x4A4: already in kHeld. 0x4D17D0: grid known. 0x1754498 and class 0x437180 +0x18: bit 0 is the world active flag,
  set by our half step and cleared by the game, so the flip is ours.
- 0x495BF0: read by the text drawer 0x1DC1D0, flips per update. Looks harmless, writer not found.

Left open:
- chara+0x810: lock fade 0..10 in 0x1C5380, +0x814 = value / 10. Runs at double speed. Not gated: the function also counts
  0x495BAC and calls camera code 0x1DAE30, so gating it blind could break something.
- No writer found: chara+0x700 (read by 0x1D8C80), chara+0x7A8, 0x493860, 0x4C4D30, 0x4C4D58, 0x4D4168, 0x4D40CC, 0x495CE0, 0x495CF8,
  0x495D0C, 0xC5607C, 0xC55E5C, 0x1FF5348 / 0x1FF5688 / 0x1FF5888 / 0x1FF6EC8, 0x15652C0, 0x17B7FD4, class 0x432560 +0x40, class 0x432540 +0x11FC.

## Level up animation at double speed, gb61 (2026-11-01)

Owner report: the level up animation runs twice as fast. Its class is not identified. Open counters pointed at effect classes outside the
gate list (0x43E5B0 +0xFC0, 0x441BC0 +0x54). A scan of the descriptors {size, init, update, message, draw} in 0x3D9600..0x3DA000
and 0x43A000..0x442000 found 103 update functions not gated: 12 call the frame step 0x1A2650 and stay out, the other 91 joined
kGatedEffects, kMaxGated 200. This should cover spell effects too. Only direct calls of 0x1A2650 were checked, callees were not.

NPC talk zoom, gb62 trap: fov +0x18E and height +0x158 change on ticks by 228 / 8-11, while the update after a tick still moves
position and target (y 309.3, 306.2, 301.4, 298.9, ...) because the camera update runs with the new pitch. Both updates move, so the
midpoint test (moved after an update that did not) failed and fov stepped at 30 Hz with uneven y; half=1 only at the end of the zoom.
gb63: between ticks that changed fov or height the view walks tick to tick (midpoint on the tick, the tick's values on the next update).
Owner confirmed in gb63: talk zoom is smooth.

Frame pacing: guest frames are even (16.7 ms avg, 0 late) but the picture stuttered in places. The launch used the raylib 60 fps timer next
to the free guest VBlank clock (16667 us). gb64: monitor vsync (239.97 Hz) and [run:pace] (time each new picture stayed on screen); owner:
better. The log shows the beat: 300 of 300 frames even, then up to 70 pairs of 12.5 / 20.8 ms, then even again, a cycle of about 40 s. gb65:
the host deadline of the VBlank slews to half a refresh after a swap on a grid of 4 refreshes (max 0.5 ms per frame); only when a whole
number of refreshes is within 1 ms of 16.667 ms. Launch default is vsync now. Separate: single frames of 60-85 ms every 5-40 s remain.

gb65 log: lock near 0, frame 16.66, but the 12.5 / 20.8 pairs became constant (about 75 of 300). The lock aligned the wrong moment: the GS
latch ends some ms after the VBlank, close to a swap, and the host loop took any new picture on any swap. gb66: on the swap grid a new picture
is taken only once per frame (the other swaps repeat it), and the slew now targets the end of the latch midway between two grid swaps
(filtered error / 16, max 0.5 ms). [run:pace] counts pictures at the grid and prints lock (min..max) for the raw latch phase.
gb66 log: 300 of 300 frames in the 18.5 ms bucket, lock range about +-2 ms; owner: good.

Hill drop in gb66: 36 fps, frames alternate 16.7 / 33 ms, vsync5 60. External sample at the spot: EE 33% in waitVif1Idle under the first
sceGsSyncPath of frame end 0x1A2360 (ra 0x1A2374), 30% in the VBlank wait; VIF1 thread 55% idle, GS thread 56% idle. Nobody is saturated:
EE (about 10 ms) and the VIF1 tail (about 9 ms) run in series and miss the VBlank by little, then a whole VBlank is lost. gb67: that one
sync returns at once (PS2X_FRAME_QUEUE=0 restores it). enqueueVif1 keeps its own copy of the packets, and the swap packet after the frame
wait still waits for VIF1 in submitGifPacket, so frame order holds. Expected: one frame more of latency at the spot.
Owner in gb67: the hill is even. Log: game5 60, 300 of 300 frames in most windows, no fault lines. Left: single frames of 66 ms.

Single long frames, gb66 and gb67 logs: the 66-83 ms frames ([60fps:frames] 3+) come right after a scene entry, the [sfexa:aspect] states 17..23 ->
28 and [60fps:class] then [sfexa:side-camera]; long field play between entries has none. Two swaps took 110 and 507 ms inside EndDrawing
in gb67 (guest frames normal, cause not known). gb68: passive trap [run:long], the EE pc, ra and stack return addresses at every swap, printed
for any picture held 40..390 ms (first 60 only).

NPC talk zoom not smooth since gb57 (owner report). 0x295CF0 now runs on ticks and the view midpoint covered position and target only, while
0x1DB1B0 also reads the field of view +0xA2 (copied from +0x18E). cameraView60 now takes the midpoint of +0xA2 too, restored in cameraRestore.
Roll +0x184 goes through the matrix +0x20 and is still stepped on ticks.

## gb69 - one work stream for VIF1 and PATH3
VIF1 and PATH3 packets go through one ordered stream on the worker thread; a GIF kick no longer waits. sceGsSyncPath(0) is a
frame fence (the EE stays at most one frame ahead), which replaces the gb67 return-address check and PS2X_FRAME_QUEUE. A CSR read no
longer waits. `[ee:waits]` reports EE blocking every 2 s. Owner: hill, saves, transitions and menu OK; EE waits 0.3-0.5 ms/s, fence 0.

River flicker (pre-existing, not gb69): water brightness pulses by about 15% (blue 126..148) with a period of about 2.5 s, measured from
live frames at two sampling steps. The frames repeat exactly, so it is a looping animation. 2.5 s = 150 frames at 60 fps, so a doubled
counter is suspected but not proven; 75 frames at 60 fps would be 5 s at the original rate. Queued after timing.

## gb70: VBlank placed on the monitor swap grid

EeScheduler: the lock filter and slew limit are gone. Each VBlank now lands on the midpoint of the
swap grid, so a stall recovers in one frame. The EE cycle deadline is scaled to the same host period.
The emulated VBlank stays as an event because IOP still runs on EE cycles. Without a measured frame
period it falls back to 16.667 ms. Built and launched; in-game result pending.

## gb71, gb72: water loop seam

The water UV curve (0x192FA0 keys 0, 75, 76, 150, ...) jumps 1 to 0 in a one frame key. gb71 stopped half steps
landing inside the jump: owner reports much better, seam still not perfect. Frames paired with animation time showed
the seam pause. gb72 removes it on linear curves whose jump is a whole number: the jump is taken at once and the next
segment starts a frame early. Other one frame keys still hold. RAM plus frame capture costs about 190 ms per sample.
gb70 and gb72 confirmed by the owner: pacing, hill, menu and transitions smooth, river seam clean, no microstutter.

## 2026-11-01: gb72 hang in chapter 2, stray jump to 0x1219770

Thread 1 died at pc=ra=0x1219770 (data; `[guest-branch:missing-target]`), the rest of the game kept presenting.
Cause: `modelHalfStep` called 0x196EE0, 0x190B00 and 0x190B90 from the host one after another. A timer checkpoint
(cbTimerHandler 0x10D510) unwound 0x196EE0 inside 0x197720; the wrapper went on and ran 0x190B90 on the interrupted
registers. Its frame (entry sp 0x1FFFB30, ra 0x1977A4) overwrote the saved ra of 0x197720 with the caller's s3.
Fix: `callToReturn` resumes a wrapped guest call to its real return; used by `modelHalfStep` and `softBodyHalfStep`.
Fix not yet verified in game. Crash dump: generated/ctl_blockers/ram_crash_gb72.bin.

gb73: savestate works in game (F5/F9, saves 61-105 ms, loads 35-63 ms, 20 uses). Broken crystals turned red: leftover debug
paint in `debrisDraw60` from gb44-gb46; removed for gb74, [break] and [debris] logs stay. Debris check on the [debris] log
(10 pools, 800 updates, first live element only): ticks alternate with no gaps, 728 steps are half velocity, 26 are a
change of the logged element, 36 hold still for one update after a tick at the end of an element's life.

gb73 frame times (287 windows of 5 s, 84521 frames): 18.5 ms or less in 99.5%. 226 frames of 33 ms, mostly in stretches of
interval 1 (0x1B8BC4 sets it, 0x1B7C70 / 0x1B81D4 put 2 back). No gameplay frame above 180 ms. Open, cause unknown: 170.7 ms host draw
(run:long line 217761, guest in 0x27D414 under 0x27EF50), two 50 ms frames with 33 ms clock jumps at the first crystal
hit only (guest at frame end 0x1A2360), 66-100 ms frames in field without a save or load near them. Pipeline cache size did
not change in runs gb69-gb73 (no "[pgs:cache] saved"), so these are not Vulkan pipeline builds on that evidence.

## 2026-11-01 gb74: hitch trap
- New `runtime/sfexa_hitch.h`: spans in Present, GS thread, VIF1, EE waits and the host loop, 1 kHz EE sampler, dump after `[run:long]`.
- `[run:long]` counts distinct picture hashes, so a repeated picture is not a stall: 38 of 48 dumps show the EE asleep at its VBlank wait (pc 0x102348, ra 0x13B7F0) with no long span. 50 ms state 4 dumps are mostly these.
- Render side is clear in the field: no Present, GPU fence, GS or VIF span over 13 ms, sampler gap never over 3.7 ms, so no whole-process stall.
- Real field stall: state 28, 83-97 ms, one or two times per 600 frames (`[60fps:frames]` 3+:1). The update counter barely moves across it. EE work from 0x2B93C8 > 0x2B9018 > 0x2966xx / 0x27B7A0 for ~25 ms, then mostly asleep; which thread holds the frame is not known yet.
- One host swap of 96 ms (state 4, line 1793): EndDrawing itself, cause unknown.
- gb75 adds to the dump: running thread, gp-0x6DF8 VBlank counter, 0x3B061C, 0x3B0630 and frame count per change.

## 2026-11-01 gb75: hitch timeline
- Three of the four field stalls are our own savestates: F5/F9 stops VBlank for 62-101 ms (`[state]` 2-20 lines before each dump, passes counter unchanged). Not a game hitch.
- The real one: one guest update on thread 1 spanning 5 VBlanks (frame 5199, `[60fps:frames]` 101.5 ms max), pure CPU, no EE wait, no render span. Same pc chain as the gb74 83-97 ms stalls.
- Call chain: 0x2786D0 field frame > 0x2BBBF0 > 0x2B93B0 > 0x2B8DB0. 0x2B8DB0 allocates through 0x1AC9B0, has a loop of 16 (`slti t1, t0, 0x10`) and calls a function pointer from gp-0x6C14 (0x2965E0 / 0x2966B4 > 0x27C2A0 > 0x27B7A0). The result goes to +0x3C of the object. Trigger not known yet.
- gb74's 83-97 ms stalls in state 28 had no `[state]` line nearby, so they are this class.

## 2026-11-01 Heavy update found: field minimap build
- 0x2B8DB0 builds the minimap: 256x256 4-bit texture (0x8000 bytes) and a 16-colour palette (0x40 bytes), two ground lookups per byte through gp-0x6C14, height band from 0x278260. 65536 lookups, one per pixel.
- Runs once per field entry: 0x288AB0 > 0x2786D0 (field setup) > 0x2BBBF0 > 0x2B93B0 > 0x2B8DB0. Not a periodic stall.
- In gb74 and gb75 the 83-112 ms state 28 dumps either follow a `[sfexa:aspect]` change to state 28 within 4-11 log lines or a `[state]` line. The picture hash also stays the same for the frames after, so the screen is static there; black screen not verified.
- No fix made. The game itself does this work in one frame at this point.

## 2026-11-01 gb75 counters
- 163 bursts, all state 28, 18 update keys. One key not seen before: 0x451398 (gp-0x6BD8), with 0x45139C (gp-0x6BD4). Both only count collision tests: 0x28D530 / 0x28E360 add 1 per test before the handler call, 0x28C7A0 resets them. Not a timing counter.
- All other update keys were in earlier runs. Still open, net +5 over 5 updates, no writer found: chara+0x700 (0xC66B40), 0x493860, 0xC55E5C.
- 16 "new" classes have hits equal to offsets, so each was seen in one burst (0x43000C and similar are not aligned class pointers). Attribution noise, not counters.

## 60 fps: interaction ring on every update (gb77)

- Owner: the ring looks like 30 fps. ringUpdate60 ran the game code on every second update, so position and fade of 0x294AA0 moved at 30 Hz and only the pulse angle ran at 60. The target 0x4C79A0/A4 has one writer, 0x294410 (through gated 0x2788F0), so it holds between ticks and the old alternation no longer applies. ringUpdate60 now runs the game code on each update and scales the change of the eight eased values by 0.548059 (0.1754 per update, same 0.32 over two updates), restores the fade copy +4C, takes half of the pulse back.
- gb77, owner: ring runs at 60 fps, chapter 3 passed. Chapter 4 continues in counters_ch3_gb77.txt from byte 384620. Script for filtering integer steppers was ad hoc; 532 new against chapter 2, mostly heap buffers 0x13F0000..0x1880000 with values 0x1000x, no symptom reported.

## Resource heap exhausted in chapter 4, overflow pool (gb77 crash, gb78)

- gb77 stopped with `[sfexa:resource-pressure] exhausted` in scene state 36, map m35. The dump heap_first_gb77.bin.exhausted.bin is the first of the failing moment: 2944 bytes free in two pieces, request 4096, DMA idle. Portraits fPC01_10 and fPC03_06 live (refs 1, 47 images each), fPC00_08 loading, 39 of 47 images in. No portrait to retire. No leak: no duplicate image names, FILD 1.66 MB equal in both dumps, all of pc00..pc09, npc, menu_image present. Whether the original survives this moment is unknown; 0x1A1480 splits without a null check.
- The two frame packet buffers end at 0x6BFE00 and 0x89BE00, stride 0x1DC000. Both dumps, 80 minutes apart, are zero above 0x63928B and 0x815C1B.
- gb78: 92 slots of 4096+64 at 0x83BE00..0x89BE00. Used only when the block does not fit and no portrait can be retired. 0x1A16C0 override frees slots. Slot state is the tag word in guest memory, so it follows savestates. The page below the pool must be zero or the pool refuses (`[sfexa:resource-spill]`). Not verified in play yet.

- gb77 log, chapters 3 end and 4 start. Field (state 28, interval 2): 243451 frames in 818 windows, 147 at <=22.5 ms, 2 at <=27, 271 at <=35, 136 longer; late 27 of 191036 tick frames. State 4 (movies and title) took all 300 `[run:long]` dumps by line 7818, so field stalls of gb77 have no dump. ps2_runtime.cpp now skips state 4; effective from the next build after gb78. 2633.9 ms holds repeat with the same length on return to state 28 after states 34, 31 (also 2350, 1166 ms), followed by up to 29 frames of 33 ms: fixed length, cause not established. Chapter 4 counters: split at byte 384620 into counters_ch4_part_gb77.txt. Low-address keys new against chapters 2, 3: 0x468xxx matrix floats and single hits at 0x451170, 0x4512AC, 0x4513B4, none a counter. Heap keys (class 0x43AAA0 at 0x195FA94: +0x114 steps 2 per tick, array stride 0x30 of 0x1000x stepping -2) not identified.

## Event timer of the radar (gb79 trap)

- Not found by reading code. Ruled out: 0x1A2650 users are covered by getFrameStep60; 0x1BCCB0 (0x495B60) is a fade; 0x2E8390 `%03d:%02d` formats 220 records of save +0x13398; 0x257AE0 +0x6DBC/+0x6DC0 is a menu cursor; 0x1B2960 play time counts VBlanks.
- overrides/sfexa_rate_trap.h: once per second copies 0x3B0000..0x4F0000 and 0xC1BE80..0xD41000 in state 28, a thread tracks int, half and float values moving one way for 30 s or more, `[rate]` lines every 60 field seconds, countdowns first. No result yet.
- Owner: the timer is global, runs on every open location, stops in the fortress. Save block pointer is at 0x4957F4 (accessor 0x1B2D40), value 0xC51DE0 in the gb77 dump, inside the trap range. 0x26A380 +0x7330 is a menu cursor. It may also be a difference against the VBlank play time, which would make its rate correct by itself. Leaving state 28 resets the trap, so a reading needs 90 s or more without a menu.
- gb79 ran about a minute in the intro: no `[rate]` report, no result. Rate of the timer not verified.

## Trap cleanup, build after gb79 (2026-11-01)

- Removed from overrides/sfexa_60fps.cpp (closed bugs, always on): stackTrap, pickupLog, zoom trap and its six wrappers, block list check and 0x19C520 wrapper, 0x283B00 and 0x2C3300 wrappers, codeTrap, code/low/table page guards, pool guard, shard capture, ogreLog. Removed overrides/sfexa_adx_trap.cpp.
- Kept: `[host:fault]` and `[trap:hang]` reports, `[pool:live]` correction in particleDraw60, passive `[run:long]`, `[run:pace]`, hitch trap, heap pressure dumps. On demand by env: PS2X_60FPS_COUNTERS, PS2X_SCRIPT_TRACE, PS2X_60FPS_UILOG, PS2X_60FPS_OBJECTS, PS2X_60FPS_CALLERS, PS2X_60FPS_TRACE, PS2X_RATE_TRAP (new, the `[rate]` trap is now off by default), fdump.req.
- g_sfexaShotBurst stays as a definition: the runtime reads it, nothing raises it now.
- tools/windows/run_current.bat now sets 60 fps, vsync pacing and PS2X_EE_CYCLE_SCALE=0 unless already set.
- Build checked: boots to the title at 60 fps mode through run_current.bat, no faults in the first 20 s. Field not played on this build.
- The scratchpad patch base was lost, so sfexa-runtime.patch got the `gameState != 4u` change as a direct edit of its one added line. The base must be rebuilt (upstream pin plus ps2recomp-upstream-prs.patch) before the next full regeneration.
- Old logs, counters of chapters 2 and 3, gb77 heap dumps and fdumps moved to C:\sfexa\trash\cleanup_20261101.

## Teleport platform glow at native 60 fps (2026-11-01, orb60)

- Owner identified the red orbiting lights beside the character on the Cantore Village teleport platform.
  Attached through generated/ctl_blockers; captured eight consecutive EE updates before changing code.
- Instance 0x1656300, class 0x4372B0, update 0x282990, subtype +0x130 = 0x51. Shared glow block at +0x160:
  position (-1034.9465, 2.9, -971.4243), colour bytes FF 50 50 78. Its four angle halfwords at +0x178..+0x17E
  changed only on ticks: pulse +0xDA, orbit angles +0x38E in this state. Existing effectObjectSize returns 0x160
  for this class, excluding the entire glow block from objectHalfStep. Ordinary particle positions already half-step;
  their tick-only velocities are expected and were left alone.
- Shared functions: 0x281AD0 initializes the glow block; 0x281C30 updates it; 0x281DE0 draws the central glow and
  three orbiting lights. Update advances pulse +0x18 by 0xDA and angles +0x1A/+0x1C/+0x1E by
  int16(cvt.w.s((3 + 2 * block[+0x24]) * float(0x43360B61))). All three variants drawn by
  0x282BA0/0x282C00/0x282C90 use this mechanism.
- orbDraw60 wraps the common 0x281DE0 renderer, covering every instance/caller rather than one class or map address.
  Between ticks it evaluates half of the native angular step. Both exact angle words are restored by the existing
  return-frame mechanism, including scheduler unwinds. Original ticks, RNG, object update, fades and other pools unchanged.
  No frame blending or pose interpolation. No runtime-tree fix or sfexa-runtime.patch regeneration required.
- Incremental clang build succeeded (23 s). Previous executable retained as
  C:/sfexa/PS2Recomp/out/build-clang/ps2xRuntime/ps2EntryRunner.previous.20261101_191244_616.exe.
  Owner closed the old window. Cold start through run_current.bat, then loaded the owner's slot 1 (saved 19:05).
  Runtime log: C:/sfexa/run_manual_20261101_191356.{log,err}. Field runs at ~16.7 ms per guest update.
- Two 24-picture captures in generated/ctl_blockers/burst_{0,1}_*.png. Capture samples host presentation at
  ~120 Hz (second burst 24 frames / 0.19675 s), so identical pairs are expected at 60 Hz. Glow changes about every
  second host sample; some whole-picture extra repeats remain and are not specific to this effect. ROI data in
  generated/orb60_capture{,2}.json and contact sheets generated/orb60_frames{,2}.png.
- Owner confirmed: lights are smooth and speed/appearance are normal. Runner left open; nothing committed.

## Teleport model appearance at native 60 fps (2026-11-01, warp60)

- Owner clarified the target: the short appearance animation of the blue teleport in the hall, not the idle column.
  Initial screenshot and 8-update memory capture retained in generated/teleport60_20261101_204835 (directory
  timestamp may differ; see generated/teleport60_*). The captured column was already idle. A later 55 s observer
  did not catch a transition; no claim of a baseline appearance video. Known particle effects absent from those dumps.
- Live hall objects use class 0x4372B0, subtype +0x130 = 0x53. Active instance 0x1599DC0, model +0x128 =
  0x159BC80, world position (0, -498, -3199); nine siblings inactive. These addresses are diagnostic only.
- Common appearance update 0x282680 approaches the script flag (0x2832F0) at 1/12 per tick in object+0x150.
  0x2827C0 (variants 0x53/0x54) rebuilds rotation and uniform scale from that ramp, copying matrices into the
  external model with 0x190C70. 0x282890 (0x55/0x56) uses the squared ramp. Existing objectHalfStep affects
  object fields, but does not rebuild those external model matrices: the visible appearance stayed on ticks.
- warpHalfStep covers all four variants of this shared mechanism, not one map/instance. Between ticks it reads
  the same active flag, applies a native half rate (1/24), clamps at the target, records exact tick restoration in
  ObjectHalf::written, and evaluates the game's 0x2827C0 matrix builder. Squared variants pass the squared ramp.
  The helper's incidental +0x154 material-clock advance is restored; no extra model animation or script tick.
  All guest calls use callToReturn, avoiding post-call work on an unwound context. Original-rate mode unchanged.
- Extracted-helper C++ check passed 40 cases: four variants, both directions, endpoints, squared ramp, preserved
  material clock and restoration records. This checks wrapper state handling, not rendering. Source/binary locally
  in generated/warp_half_test.*; driver generated/test_warp_half.cmd.
- Incremental clang compilation succeeded; final link 3 s. Previous accepted orb60 exe saved beside the runner as
  ps2EntryRunner.previous.20261101_205846_615.exe. No runtime patch changes needed.
- Owner closed the old runner. Cold launch via run_current.bat, loaded the owner's freshly saved slot 1 (20:58).
  Log C:/sfexa/run_manual_20261101_205915.{log,err}, no host:fault / trap:hang in initial field check.
  Owner reproduced the short appearance and confirmed it is fixed. Runner left open. No commit.
- Diagnostic slot 9 was created at 20:49:51 without overwriting any existing slot; owner's slot 1 retained.
  Old hardware watch ended with the previous process; current launch has no watch armed.

## Teleporting enemies: shared model effect poses (2026-11-01, enemywarp60)

- Owner identified the short golden appearance of enemies in the corridor. First individual screenshots missed
  the effect; 120 consecutive host pictures caught it (generated/enemywarp60_series_20261101_210812,
  overview generated/enemywarp60_contact.png). Gold ROI changes alternate large/small on successive guest
  pictures, while the player advances evenly. Do not infer the effect rate from duplicate host pictures alone.
- Owner confirmed slot 1 (21:05:50) is before the appearance. Current play was preserved into previously absent
  slot 8 at 21:13:53 before replaying slot 1. Slot 9 remains the prior hall diagnostic save.
- Correct synchronized capture: generated/enemywarp60_event_20261101_211409 (trigger RAM, eight fdumps,
  and burst_3_*.png). Early automatic captures at 21:09 and 21:11 were loading/ordinary combat, not this effect.
- Golden models are SPN0, descriptor 0x43AA40, update 0x2C4A70, size 0xA0. Observed instances
  0x1A80780 / 0x1A98E80 / 0x1AA4540, model pointers +0x98 = 0x1A93C80 / 0x1AA4140 / 0x1A94400.
  Model controls 0x40002, speed +0x1C = 1; frame +0x18 steps 3,4,4,5,5,6,6,7. Object fields already half-step,
  but external model pose/matrices still tick. Chara IDs 0x35..0x37: +0x89C/+0x8A0 are constant dimensions
  (112/313.6 or 63/180), not the missing appearance step.
- Shared path: 0x2C3610(block) -> 0x196EE0(block+4 model, flags 3) samples pose then advances clock.
  SPN0 0x2C4830 builds the root transform and calls 0x190C70. Shared draw 0x2C3660(block) samples material
  curves using model+0x18 and draws the model. Other effect classes also use these helpers.
- Fix covers the shared helpers, without binding SPN0 instance addresses. effectModelUpdate60 records sampled
  time and actual positive clock advance; effectModelMatrix60 retains the subsequently supplied root matrix.
  Between ticks effectModelDraw60 evaluates the native pose at sampledTime+halfStep with flags 1, rebuilds local
  and world matrices, then draws normally. Exact clock, complete guest context, and temporary stack bytes restore.
  Only models updated in gated effects participate; stale/root-less/zero-step entries bypass it. Loop-wrap updates
  with nonpositive measured step currently bypass the extra sample (same limitation as the prior world-model helper).
- Render caches clear on state load; the 60fps save-section byte layout is unchanged. No runtime patch changes.
- Extracted-helper test passed native half pose, exact clock, root matrix, full register/stack restoration, plus
  tick/stale/original-rate bypasses. Source in generated/diagnostic_tests/enemywarp_half_test.cpp; driver
  generated/test_enemywarp_half.cmd. This checks wrapper behavior, not pixel correctness.
- First full link attempt exposed the identical prior warp_half_test.cpp inside runtime/src/runner. Its SHA256
  matched our fixture; moved (not deleted) to generated/diagnostic_tests/warp_half_test.from_runner.cpp.saved.
  Local standalone test sources now live under generated/diagnostic_tests so root *.cpp sync cannot include them.
  Retry build passed in 32 s including configure. Previous accepted exe saved as
  ps2EntryRunner.previous.20261101_212044_489.exe beside the current exe.
- Owner closed old window. Cold launch through run_current.bat; old slot 1 loads successfully. Current log
  C:/sfexa/run_manual_20261101_212330.{log,err}; initial field check: 16.7 ms average, zero late tick/other frames,
  no host:fault/trap:hang. Owner's appearance check pending; current progress can be restored from slot 8.

- Final enemywarp60 result: owner reproduced the golden enemy appearance and confirmed it is fixed, with normal
  speed/shape. New-build synchronized capture: generated/enemywarp60_event_20261101_212728; use its
  native_frames/burst_0_0..47.png only (higher-index root burst files are stale tails from the prior 120-frame
  control capture and are not part of this verification). Trigger RAM retained there too.
- After confirmation restored original play from slot 8; log confirms state loaded slot 8 in 97 ms. Both old
  slot 1 and slot 8 load successfully with the new render cache. Owner also saved a newer slot 1 during testing;
  it was retained. Runner left open at restored slot 8. No commit, no game/disc files modified.

## Camera zone rotation at native 60 fps; resource-pressure stop (2026-11-01, camera60)

- Owner reported rough camera in the fortress hall. Baseline eight-update capture and frame:
  generated/camera60_20261101_214435. Camera 0x10FD680, mode 0. Target moves each update but yaw/pitch
  +0x188/+0x18A move only every other update (yaw +146 units/tick). View rotation matrix repeats in pairs.
  Example camera X: -959.1054, -946.4172, -947.0706, -934.8112; target X advances each frame. Thus the
  existing view movement heuristic misses angular stepping while target position is already moving.
- cameraZones60 now evaluates the native 0x295CF0 solver between ticks from the last zone result.
  cameraZonesSet60 takes half of its native gain/clamped yaw/pitch step before angle quantization; roll, height,
  and FOV retain the held tick values. Snapshot/restoration of the 0x30-byte zone manager preserves accumulated
  targets and tick semantics; one-tick close-up request is retained for the evaluation. Existing camera base
  restoration remains in use. Applies to the common zone path, no map/instance binding; mode 2 excluded as before.
- Corrected the cached degrees-to-angle multiplier to the native float 0x43360B61. All positive signed angles
  round-trip exactly through native getter/setter factors. New transient evaluation state resets on load;
  existing 60fps save-section layout unchanged.
- Extracted native-wrapper check passed: half yaw/pitch, exact tick cache, accumulated targets/close-up and
  temporary values restored, base-camera restore, mode/stale bypass. Test source under
  generated/diagnostic_tests/camera_zone_half_test.cpp; driver generated/test_camera_zone_half.cmd.
- Owner saved slot 1 and closed the old runner. Incremental clang build passed (23 s). Previous accepted exe
  saved as ps2EntryRunner.previous.20261101_215249_250.exe beside the runner. Cold launch run_current.bat,
  old slot 1 loads in 81 ms. Current log C:/sfexa/run_manual_20261101_215338.{log,err}. Field after load:
  16.7 ms average, zero late ticks/others in two consecutive windows. Owner confirmed camera smooth,
  normal speed and no zoom pulse.
- Later owner reported the game exited. This log ends in scene state 36 with a protected resource-heap
  exhaustion: request 4096, RA 0x1A97B8, SP 0x1FFFD50, 732 blocks, 2816 bytes free, largest free 1856,
  DMA idle. Two live portraits 0x42ACC4 / 0x42ADF8 (refs 1, lists 117/118, ticks 0), none safe to retire.
- IMPORTANT: spill pool was refused, not filled. '[sfexa:resource-spill] packets reached the pool' precedes
  '[sfexa:resource-pressure] exhausted; no safely retired portrait (null split prevented)'. Offline exhausted
  dump has 736 nonzero words in guard page 0x83AE00..0x83BE00 and packet data INSIDE the proposed pool,
  through 0x853A58. Thus the prior assumption that 0x83BE00..0x89BE00 stays unused is disproven.
  Guard prevented unsafe fallback. Do not merely disable it or treat the spare region as reserved memory.
- Preserved 32 MiB dumps: generated/heap_first_manual_20261101_215338.bin.{pressure,exhausted}.bin.
  Resource heap descriptor is valid (0x89BE80, size 0x380000, alignment 64); this is the protected exhaustion
  path, not a reported host:fault. No proof that the camera change caused the pressure. Runtime exited.
  No resource allocator changes in this session; current crash triage is recorded for the next fix.

## Overflow pool moved to the EE kernel area (2026-11-01)

- run_manual_20261101_215338: the pool at 0x83BE00 refused itself, packets reach 0x853A5C. The packet buffers have no free tail to take.
- Pool now at 0x20000..0x70000, 76 slots of 4096+64, any request up to 4096. The game has no allocator there, five dumps show 0x13000..0x73000 zero, the runtime callback stacks start at 0x90000. A free slot must be all zero, a freed slot is cleared, other data gives `[sfexa:resource-spill] foreign data`. Log line now shows the request and the slots in use.
- Build boots, no faults at start. The dialog in state 36 has not been replayed on it. Whether the original fits the same three portraits is still unknown.

IOP sound drivers recompiled (tools/iop_recomp, opt-in PS2X_IOP_NATIVE=1). SNDF_Driver, CRI_ADX_Driver and sdr_driver translated to C++ with no unknown instructions or warnings (18159/12504/1052 instructions, CRI includes 197 swept words). Runtime: ps2xIOP src/native (fibers per activation, imports through dispatchImport, slice preemption at labels). Standalone ps2xIOP build passes import/compat/version/SPU2 tests; emulator_tests stops at "Non-resident IRX did not run", in a path not reached with native off. Runner built incrementally (build_blockers_local.cmd, 1:14).

Cold start via run_current.bat with PS2X_IOP_NATIVE=1, no savestate, run_manual_20261104_215726. All three modules bound ("runs recompiled"), started resident, registered SNDF 0x534e4446, SFSV 0x53465356, CRI 0x90000200 and sdrdrv 0x80000701 from native code. Over 10 minutes: no native errors, rpc-stuck, abandoned calls or unhandled imports. Run muted by default; audio by ear and chapter 1 not yet checked. libsd remains the interpreted disc IRX in this run; Sound_Device_Library also recompiles cleanly (4711 instructions) and is added to the build for the next run.

Rebuilt with Sound_Device_Library recompiled too (libsd exports are called directly from the other native modules on the same fiber). Cold start via run_current.bat with PS2X_IOP_NATIVE=1, no savestate, run_manual_20261104_220735: all four sound modules bound, all sound RPC servers registered, no native errors at boot. The interpreter no longer runs any sound driver code. Previous run 215726 was closed through the window at 22:03 with no errors. By-ear check and chapter 1 pending with the owner.

Native IOP sound, crackle hunt (2026-11-04). Owner on run 220735 (all four sound IRX native): music fine at
first, then crackles; after a savestate load only a hum (fibers were not reset on load). New
tools/iop_recomp/native_difftest: every block of SNDF/CRI/sdrdrv/libsd native vs interpreter from random
state, 0 mismatches in registers/RAM - the translation is exact. Unattended -AudioTrace cold boots, same
216 s: audio_native1 (PS2X_IOP_NATIVE=1) vs audio_interp2 (interpreter). Left channel bit-exact (60-sample
shift); right channel from 34.4 s: 96 wrong samples every 8192 (periodic click), and the native run never
issued the title screen's SNDF bank commands (interpreted: 115 s). Cause: native cycle accounting charged
blocks to the next label in address order and preempted blocks twice, so the IOP ran on another schedule
and lost the EE/IOP PCM ring race. Fixed: labels at every fall-through (blocks straight-line, charged
exactly; difftest also checks the charged count = interpreter steps), clock sync on hardware access, slices
end at the next pending DMA interrupt/callback, savestate load drops parked fibers. Rebuilt; A/B pending.

Native IOP sound, right-channel click root cause (2026-11-05). PS2X_CRI_TRACE now also logs every SJ get/unget/put
(3 classes), the SIF sender 0x148ea0 and the ADX decode step (overrides/sfexa_cri_trace.cpp). Run native9 (cold,
PS2X_IOP_NATIVE=1): the R ring started replaying stale samples at 187.7 s and never recovered. Chain: the CRI
main thread (IOP thread 10, prio 0x27) built its consumed-chunk status report between the DTX thread's (14, prio
0x27) L and R copier calls; L reported 0x800 consumed, R 0x400; the EE sender then sent R less than L, the EE L/R
rings left lockstep (the ADX feeder 0x13cc20 writes R at L's offset) and SJRBF's extra-area copy replayed stale
data at the R ring head. The HLE kernel broke equal-priority ties by lowest thread id at every 256-cycle slice
end, so a woken thread 10 preempted thread 14. Real IOP threads are FIFO within a priority. Fix in
ps2xIOP iop_kernel: per-thread ready order, a running thread keeps its place at slice end, RotateThreadReadyQueue
requeues at the back; PS2X_IOP_FIFO=0 restores the old order for A/B. CreateThread and thread switches are traced.
Run native10 (cold, 115 s, window closed): 0 status replies inside an L/R copier pair (native9: 13 over 6 min,
first at 187 s); the only switches inside a pair are to SNDF (thread 15, prio 0x1a, higher). Long run native11
pending.
Owner by-ear check on cold start run_manual_20261105_101322 (run_current.bat, PS2X_IOP_NATIVE=1, FIFO kernel): no
crackle. Previous cold run 20261105_022603 ran 5 h 19 min with no native IOP errors, rpc-stuck or abandoned calls.
Native IOP sound made the default (PS2X_IOP_NATIVE=0 = interpreter). patches/sfexa-iop-native.patch exported
(13 files; verified: applies on pinned + PR set + sfexa-runtime and reproduces the live files). build.bat applies
it and recompiles the IRX into ps2xIOP/src/native/generated. Rebuilt without IOP_RECOMP_PROBES (no probes in the
generated code). Cold start via run_current.bat with no IOP env, run_manual_20261105_103854: all four modules
"runs recompiled", no native errors.
Owner confirmed chapter 1 sound (music, voices, SFX) and a savestate load with the native IOP modules (2026-11-05).
tools/build_runner.sh now applies sfexa-iop-native.patch and recompiles the IRX (bash -n only; not built on Linux).
Run run_manual_20261105_103854 (native sound default) hung at field frame 50091 ([trap:hang], RAM in
generated/ctl_blockers/hang_15944.bin). Not sound: IOP/SIF counters and audio kept running (48000/s). The EE main
thread spins (~30M dispatches per 5 s) under the 60 fps override effectModelUpdate60 (0x2C3610 -> 0x196EE0) for SPN0
object 0x1916840 (model 0x191ce00, time 7.0, clip 0xfa35d0 length 31); the object list (+0x1c/+0x20) has no
cycle. The nested guest loop under callToReturn is not located yet. Not seen in runs 022603 (5 h) and 101322.
Root cause of the frame-50091 hang (2026-11-05): no guest loop. effectModelUpdate60 ran 0x2C3610 through
callToReturn, which resumes the call after a scheduler checkpoint unwind and then puts back the entry pc
(0x2C3610). The caller's dispatchGuestBranch (ps2_runtime.cpp) reads a moved unitUnwindCount as a yielded callee
and unwinds; the scheduler resumed at ctx->pc = 0x2C3610 with ra 0x2C4A88 and ran the finished update again from
its start. The SPN0 update for model 0x191CE00 is heavier than the checkpoint budget, so every re-run hit a
checkpoint again: ~300 unwinds/s with ~20k dispatches each, matching [run:fps] (unwinds ~1480 per 5 s, dispatches
~30M), and the trap pc/ra are exactly the JAL target/return. Lighter updates only ran 0x2C3610 twice now and then
(model time advanced twice). Fix: effectModelUpdate60 returns to ra (ctx->pc = $ra) after the call, as the
other callToReturn-final overrides (gated 0x295AC0, cameraZones60) already do; the remaining callToReturn users
call the original afterwards. Debug [trap:rerun] logs the same model/ra entered twice in one update. Rebuilt (build_blockers_local.cmd, 11:01).
Cold start run_manual_20261105_110144 (run_current.bat, native IOP sound default), owner played through the area
of the hang: ~26 min, 314 [run:fps] samples all at game5 ~60, no game5=0 stretch, no [trap:hang] and no
[trap:rerun]; dispatches per 5 s back to ~60k-130k (hung run: ~30M). Fixed.
