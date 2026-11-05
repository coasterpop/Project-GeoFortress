# Native IOP sound (2026-11-05)

The four sound IRX (SNDF_Driver, CRI_ADX_Driver, sdr_driver, Sound_Device_Library) are recompiled to C++
(tools/iop_recomp) and run natively by default (PS2X_IOP_NATIVE=0 = interpreter). The right-channel crackle is
fixed: the HLE IOP kernel keeps equal-priority threads FIFO (the CRI main thread had preempted the DTX copier
between its L and R copies, desyncing the EE PCM rings; notes/functions.md "CRI ADX PCM path"). Owner by ear on a
cold run_current.bat start: no crackle; a previous cold run lasted 5 h 19 min with no native IOP errors.
Packaged: patches/sfexa-iop-native.patch (export_iop_native_patch.py), IRX recompile step in build.bat,
tools/build_runner.sh and build_blockers_local.cmd. Owner confirmed chapter 1 sound and a savestate load with the
native modules (2026-11-05). Task done.
Field hang at frame 50091 (run 20261105_103854) was not sound: the 60 fps override effectModelUpdate60 returned
the entry pc 0x2C3610 after a checkpoint inside callToReturn, and the scheduler re-ran the call forever. It now
returns to $ra; cold run 20261105_110144 passed the area at 60 fps with no hang (notes/log.md).

# Current state (resume point)

## Latest session (2026-11-01, camera60; runner exited on resource pressure)
- Owner confirmed fortress camera rotation smooth at 60 fps, original speed and no zoom pulse. Native half
  yaw/pitch step in the common zones solver; wrapper tests, incremental build and cold slot-1 load passed.
- Later game stopped in state 36: resource heap request 4096, free 2816, largest 1856, no safe portrait retirement.
  SPILL WAS REFUSED, NOT FULL: guard logged packets reached pool. Dump proves packets occupy the proposed
  spill region 0x83BE00..0x89BE00 through 0x853A58. Prior 'unused packet tail' assumption is invalid.
  Keep guard; do not reuse that area without real reservation. Resource fix remains open; no allocator edit made.
- Logs C:/sfexa/run_manual_20261101_215338.{log,err}; dumps generated/heap_first_manual_20261101_215338.bin.
  pressure.bin and .exhausted.bin. Runner exited. Camera-change causality for resource pressure is not established.
- Previous accepted exe suffix previous.20261101_215249_250.exe. Slot 1 is owner's latest fortress save;
  diagnostic slots 8 and 9 retained. Changes uncommitted. Runtime patch unchanged; rebuild its base before regeneration.

## Latest fix (2026-11-01, enemywarp60)
- Golden enemy appearance: shared effect-model native half-pose evaluation added for all users of
  0x2C3610/0x2C3660; root matrices captured through 0x190C70. No instance/map binding or pose blending.
- Wrapper-state test and incremental build passed. Cold start and old slot 1 load passed; initial field pace
  16.7 ms, zero late frames and no faults. Owner confirmed appearance smooth, normal speed/shape.
- Current run C:/sfexa/run_manual_20261101_212330.{log,err}; slot 1 is before enemy appearance.
  Original play from slot 8 (21:13:53) restored after confirmation; slot 9 is the earlier hall save.
  Owner saved a newer slot 1 during testing; it is retained. Both old slots loaded successfully.
- Previous accepted exe suffix previous.20261101_212044_489.exe. Runner open; changes uncommitted.
- Test fixture sources moved into generated/diagnostic_tests, away from root *.cpp runner synchronization.
  sfexa-runtime.patch unchanged; its base still needs rebuilding before regeneration.

## Latest fix (2026-11-01, warp60)
- Owner confirmed the short blue teleport appearance is now smooth at 60 fps with unchanged duration/appearance.
- Shared model-based warp variants 0x53..0x56 (class 0x4372B0): native half ramp step and native model matrix
  rebuild between ticks. Covers appearance/disappearance and all instances; no map address binding.
- 40 wrapper-state cases passed, incremental build and cold start passed. Current runner launched with
  run_current.bat; owner's latest slot 1 loaded. Log C:/sfexa/run_manual_20261101_205915.{log,err}.
- Previous accepted orb60 exe retained as previous.20261101_205846_615.exe beside the current executable.
  Runner left open. Diagnostic slot 9 also exists (created without overwriting a slot). Changes uncommitted.
- Orb60 fix below remains. sfexa-runtime.patch unchanged; rebuild its base before full regeneration.

## Latest fix (2026-11-01, orb60)
- Owner confirmed teleport-platform orbiting lights are smooth at 60 fps with normal speed/appearance.
- Common 0x281DE0 glow renderer now evaluates native half-angle steps between ticks for every caller/variant;
  exact tick angles restore through the return-frame stack. No per-instance/map binding. See log.md and functions.md.
- Incremental clang build and cold start passed; owner's slot 1 loaded. Current run:
  C:/sfexa/run_manual_20261101_191356.{log,err}; runner left open. Previous exe saved beside the current exe
  with suffix previous.20261101_191244_616.exe. Changes uncommitted.
- sfexa-runtime.patch unchanged (override-only fix); its base still needs rebuilding before full regeneration.

## Current tasks (2026-11-01, build after gb79)
Runtime: `tools\windows\run_current.bat` (native 60 fps, vsync pacing, starts muted, M toggles). Binary:
`C:\sfexa\PS2Recomp\out\build-clang\ps2xRuntime\ps2EntryRunner.exe`. Set `PS2X_60FPS=0` first for the original rate. F5 save, F9 load,
F6/F7 slot. Owner's saves are in slot 1. Build: `tools\windows\build_blockers_local.cmd`. See the trap cleanup entry in notes/log.md.

Where the game is: chapters 1-3 passed by the owner at 60 fps, chapter 4 in progress. Interaction ring confirmed at 60 fps.

Rules that bind this work: goal is N64Recomp-style native structure, no emulator pipelines. Native 60 fps without interpolation; halos
are slowed, not removed. Owner's in-game observation decides. One chapter per counter run, fixes before the next chapter. Commit only
when asked. Never commit `game/`, never edit `C:\sfexa\disc\`. The owner closes game windows. Nothing is deleted, it goes to
`C:\sfexa\trash`. The original for comparison is this runner with PS2X_60FPS off. New findings are queued, the current problem first.

1. Radar event timer, the attack on the fortress. Global, runs on every open location, stops in the fortress. Not found, rate not
   verified. Run with `PS2X_RATE_TRAP=1`, stay 90 s or more on an open location without menus (leaving state 28 resets the trap), read
   `[rate]` lines from the .err log, compare with two radar readings. Save block at 0xC51DE0 (pointer 0x4957F4) is inside the trap range.
   Already ruled out: see "Event timer of the radar" in notes/log.md. If it is double speed, gate or halve its writer.
2. Resource overflow pool: camera60 state-36 stop proved packets reach 0x853A58 inside the proposed spill area.
   Guard refused spill, resource heap exhausted. See latest session above; real reservation/allocation fix required.
3. Chapter 4 counters: counters_ch4_part_gb77.txt done, C:\sfexa\counters_ch4_gb78.txt and script_ch4_gb78.txt not analysed. Continue
   chapter 4 with PS2X_60FPS_COUNTERS and PS2X_SCRIPT_TRACE. Open: class 0x43AAA0 (+0x114 steps 2 per tick).
4. 2633.9 ms hold on return to the field after states 34 and 31 (also 2350, 1166 ms), then up to 29 frames of 33 ms. Cause unknown,
   `[run:long]` now keeps its dumps for field stalls (state 4 skipped).
5. Queue: chara+0x700, 0x493860, 0xC55E5C; 33 ms interval 1 stretches; curveSegment60 and ringUpdate60 post-call after an unwind; text
   window clipping; position writers; banner; sprites tbp=15572; intro movie stretch; VU1 mismatches; menu-open hitch; water seam;
   `[ee:dormant-at-0]` spam; chest flash.
6. Later: sound instead of IOP then true vsync, native EE threads, VU1 interpreter out of release, own renderer.

Patch base note: the working runtime tree is C:\sfexa\PS2Recomp. sfexa-runtime.patch is current, but its base tree for regeneration must
be rebuilt from the pin plus ps2recomp-upstream-prs.patch.

## Chapter 3 done, chapter 4 next (2026-11-01, build gb77)
- Owner passed chapter 3 with no problems. Interaction ring confirmed 60 fps in gb77: `ringUpdate60` runs the game code on each
  update with the ease cut to 0.548 of its step.
- Chapter 3 counters: counters_ch3_gb76.txt and the first 384620 bytes of counters_ch3_gb77.txt (gb77 was not restarted, chapter
  4 continues in the same file from that offset). Integer steppers new against chapter 2 sit in heap buffers 0x13F0000..0x1880000
  and object dumps (0x43AF00, 0x43FC50); no symptom, none identified as a timing counter.
- Next: chapter 4; queue unchanged from below.

## Chapter 2 done, chapter 3 next (2026-11-01, build gb75)
- Owner passed chapter 2 with no problems at native 60 fps and is going into chapter 3.
- Savestates work: F5 save, F9 load, F6/F7 slot 1-9, `PS2X_STATE_LOAD=<slot>`, files in generated/states. Not saved: movies,
  memory card file table, audio ring, mid-primitive state. A save or load stops VBlank for 60-100 ms.
- Runtime Debugger no longer opens at start, F1 toggles it. gb72 crash fixed by `callToReturn` (guest calls in a sequence
  after a timer unwind). Red crystal marker removed; the owner's check of crystals in gb74 was not reported separately.
- Hitch trap `runtime/sfexa_hitch.h` is passive and stays on. Long field frames: the minimap build 0x2B8DB0 on field entry
  (5 VBlanks, once) and our own savestates; render side clean. Whether the minimap frame is visible was not confirmed.
- `[run:long]` counts distinct picture hashes, so a repeated picture also appears there.
- Chapter 2 counters: no new timing counter in gb75. Open: chara+0x700, 0x493860, 0xC55E5C (no writer found).
- Cleanup: 618 MB of old logs and captures moved to C:\sfexa\trash for the owner to delete.
- Next: chapter 3 counter run, file `counters_ch3_<tag>.txt`. Queued: 33 ms interval 1 stretches, curveSegment60 / ringUpdate60
  post-call after an unwind, text window clipping, chest flash, `[ee:dormant-at-0]` spam. Later: sound instead of IOP then
  true vsync, native EE threads, VU1 interpreter out of release, own renderer.

## Render stream, timing, water seam (2026-11-01, build gb72)
- Owner confirmed: VIF1 stream with one ordered queue and a frame fence (gb69), VBlank on the monitor swap grid (gb70),
  water loop seam at half steps (gb72). The emulated VBlank stays as an event because IOP still runs on EE cycles.
- Still in the runtime: the `[run:long]` trap and `[ee:waits]` line.
- Next: scene entry frames of 66-83 ms (`[run:long]`), level-up animation and spells unconfirmed, chapter 2 counters.

## Native 60 fps, chapter 1 (2026-10-31, build gb53)
- Owner confirmed in game: breakable crate shards at 60 fps (soft body half step on 0x27EBA0, all callers covered).
- 0xFFFC particle live count corruption: root cause fixed (embedded BOMB pool treated as an angle by objectHalfStep);
  `particleDraw60` correction stays as a safeguard. Owner is now testing the area of the old runtime crash; result not in yet.
- Patches consolidated: sfexa-runtime.patch now holds all runtime and recompiler changes on top of the upstream PR set
  (sfexa-vu1.patch folded in, install step removed); sfexa-side-gs.patch regenerated from the vendor tree.
- Debug still in this commit, to remove at the end of the chapter work: shard capture (PS2X_SHARD_CAPTURE), red paint,
  block trap, table and pool guards, ogreLog, debrisDraw60, stackTrap, codeTrap, pickupLog, breakableHit60 dump,
  flat binning, tile5, skip/flush knobs, wide dump, vif1 long wait, speedLog, nativeTrace.
- Next: result of the crash area, single 70-90 ms frame every 5 s, text window clipping, remaining chapter 1 counters.

## Grass field blocks and drop fixed (2026-10-31)
- Blocks: MaxPrimitivesPerFlush 64K-1. Drop: async readback by default, page rect cache, 32 frame contexts.
  Owner confirmed runs gb5 (blocks) and gb6 (60 fps). Default async build is not yet verified (gb6 used the env).
- Not synced to patches yet: gs_util.cpp, gs_renderer.hpp, gs_interface.cpp, gs_gl_interop.cpp, gs_parallel_backend.cpp.
  Debug to remove first: tile5, skip/flush knobs, flat binning, wide dump. Nothing committed.
- Next: frame counter collection run (PS2X_60FPS_COUNTERS).

## Movie glitch frames fixed (2026-10-31)
- Host latch could read DISPLAY between 0x1A1F10 and the progressive override;
  fixed in GS::latchHostPresentationFrame. Run _plan: 0 glitch frames, owner clean.
- Not synced to patches yet: gs_frontend.cpp, ps2_runtime.cpp, ps2_runtime.h
  (sfexa-runtime.patch). Nothing committed.

## Queued 16:9 tasks (owner, 2026-10-31; start after the movie glitch fix)
1. Done: title background fills the side regions at native art scale, no stretch (see log.md).
2. Done (owner confirmed): sprites that fall outside the 4:3 area (enemy health bars): in the side
   regions the texture looks sunk in.
3. Open: flash effect glitch when mithril chests appear after a boss kill (owner, 2026-10-31); possibly caused by the bar/digit rule, unverified.

## Current-build artifacts preserved; obsolete captures removed (2026-10-28)
- Owner authorized cleanup after retaining everything needed by the current
  build. Removed1960files /4688332951logical bytes from352explicit project targets:
  obsolete audio/transition/RAM dumps, duplicate captures, old logs/object files,
  disabled voice-bank retry and unsuccessful actor-stack sampler. Two22-byte
  root artifacts were confirmed to contain only an obsolete watch-request path.
- All18488protected SHA256 hashes match after cleanup: current EXE/DLLs,
  game/VU data, generated sources, cards, production fixtures and current fixes.
  Runner1932 stayed open. Current control files and compact verification records
  in generated/verified_fixes retained. No disc files touched.
- Post-cleanup GS transition replay passes all fade/restore/color cases.

## Repeated cold-start FPS drop (2026-10-28)
- Restart_20261028_213751 repeated4.8-5FPS with VIF1~4.1s/5s.
  External GS sampling found12/30 stacks in environment search under
  ProcessGIFWithViewport: packet tracing called getenv for every valid packet,
  even after its64 diagnostic messages had finished.
- Cache PS2X_SIDE_PACKET_TRACE once; updated sfexa-runtime.patch and
  rebuilt the runner. Cold-run1932 / fps_cached_trace_20261028_214124
  reports29.998-30.099FPS over consecutive gameplay windows. After sampling:
  0/30 environment-search stacks,18/30 GS work waits. Existing graphics/audio,
  VU coverage and cards retained. Owner accepted retaining the fixes. Longer
  repeated-launch/rare-dip coverage is not established by this cold-run sample.

## Transition fade coverage (2026-10-28)
- Captured black512x416 center with stale86-column sides. Captured
  transition uses two PRIM44 triangles, ALPHA8000000044/TEST3800D; the
  existing sprite-clear and illumination rules did not cover this state.
- Expanded only uniform black full-screen transition triangles on the
  private684-column targets. GS replay passes alpha0/64/128 in all three
  regions; half-alpha error<=1, opaque result RGB0. Build/cold-run17164 passes.
- Owner confirms character-switch transition corrected. Menu/obelisk
  still showed side/center appearance desynchronization. New captures identify
  PRIM5C full-frame104->0 restore and PRIM4C/ALPHA44/TEST5000D color transition.
- Added coherent private655->512 triangle restore with original affine
  texture mapping, and full-width color-transition geometry. GS replay restores
  the cleared frame within1RGB level and covers all684columns with opaque color.
  Black-fade and Warning regressions pass. Cold-run20564 includes both fixes.
- Acceptance: owner confirms all transition corrections, explicitly that
  side/center desynchronization disappeared. Character/menu/obelisk transitions
  are accepted as fixed; transition goal complete.

## IOP voice-bank loading repair (2026-10-28)
- Matched host AllocIopHeap with host FreeIopHeap at10A9D0. Previously
  the guest free silently returned0 with an uninitialized RPC client, leaking
  temporary bank-transfer buffers across loads. Config binding added too.
- Cold-run1156 / run_audio_20261028_205643 confirms successful
  frees, buffer reuse, bank7D registration and nonzero hero voice handles.
  Actual1D7D94 requests reach7EA9-qualified sounds; the inspected trace has
  no common soundA9 from that caller. Owner confirmed the audio correction
  after the verification request; unwanted menu-sample substitution is fixed.
  Bank-retry experiment disabled.
- Renderer/progressive/VU fixes/cards unchanged; no automated game input.

## Progressive output accepted (2026-10-28)
- Owner accepted the current progressive run and requested it be retained.
  Default launchers and automatic coverage restarts now select DTV480p/SMODE2=2.
  Current16:9 camera/GS, Warning and illumination paths, VU registrations and
  stall/crash fixes are retained. Filtering/render density/cards are unchanged.
- Cold-start PID28476 confirmed SMODE2=2. PCRTC tests cover both original
  interlaced and exact two-clock progressive rectangles, preserving exclusions.
  This acceptance does not establish that every route or rare FPS dip is fixed.
- Run_side_expansion.ps1 selects progressive by default; explicit
  -Progressive:$false keeps an interlaced comparison. run_original_43.ps1 remains
  the original4:3/interlaced comparison. No rebuild or game interruption needed
  to change launcher defaults; the open runner is already the progressive build.

## Current16:9 and preserved runtime fixes (2026-10-28)
- C:/sfexa local cleanup complete:1144obsolete graphics files removed;
 983protected hashes unchanged, latest runner25412retained.
- Only the latest native-density684x416 camera/GS implementation remains.
  Original guest HUD layout is retained; progressive timing is now the default.
  Current pipeline:
  patches/sfexa-runtime.patch + patches/sfexa-side-gs.patch; install_current_gs.py.
- Owner confirms red Warning fill works; menu wave appearance/performance
  and original-art4:3 movie output are confirmed. Vertical gameplay illumination
  gradient now extends to both sides; same-capture replay preserves the center
  exactly. Live acceptance of illumination remains pending.
- All captured VU images, generated registrations, automatic additions,
  restart-after-build and runtime stall/crash/resource-pressure fixes retained.
  Existing memory cards are used directly, no scripted game buttons/timed close.
- Obsolete graphics implementation, launch options and iteration records
  removed at owner's request. Current architecture: widescreen-expansion.md.

## Severe VIF/VU dips after coverage rebuild (2026-10-26)
- Run vu_auto_20261026_105603 has137 FPS windows, median29.9971,
  17 below10, minimum2.99934. Slow windows spend4645-4828ms/5s inside VIF1;
  host upload/draw remain small. Eight exact full-image hashes lack compiled programs.
  A previously visited area therefore does not guarantee exact-image coverage.
- Vu1ms/vu1calls count MSCAL only; MSCNT resume is not timed by those counters.
  Small vu1ms cannot exclude slow VU continuations, even with a compiled program.
  Current evidence does not separate interpreted variants from compiled-code/export
  costs for each slow interval; do not label adding coverage a complete performance fix.
- Automatic rebuild exit0, coverage manifest164 captured/756 total. Restart
  vu_auto_20261026_110911 PID6660 observed alive, no unknown-image warnings yet,
  latest samples about30FPS. Same-scene comparison still pending; runner untouched.

## Live pressure recovery observed (2026-10-26; run 58 log review)
- Portrait_pressure_resume.err records8 successful original-destructor
  retirements for4096-byte requests (7 distinct cache entries). Execution continues
  afterward; final log reports requested window closure and normal shutdown. No
  resource-pressure exception/null-split capture observed. This validates live recovery,
  but does not establish visual correctness or complete cutscene regression coverage.
- 166 five-second FPS samples: median29.1969, minimum11.9606,81 below28;
  scene/menu/loading windows mixed, so this is not a field-only performance measure.
  VU watcher retained6 images and reports rebuilding after exit; completion not verified.

## Pressure evidence follow-up (2026-10-26; run 58)
- Previous portrait_pressure ended with normal window closure; no observed
  recovery marker. Cold restart portrait_pressure_resume PID24312 uses the same
  built recovery and working cards, the recorded test settings; no game inputs.
- Source now captures first exhausted-pool RAM before retirement/fail-closed stop
  when PS2X_BUFFER_HEAP_CAPTURE is set, to a separate .pressure.bin suffix. Existing
  invalid-split capture cannot see this earlier guard. Dispatcher tests verify exact
  32MiB pre-recovery bytes and no overwrite on repeated exhaustion; all prior tests pass.
  Diagnostic addition is NOT in the active executable: native rebuild deferred while
  owner gameplay remains open; live blocker validation remains open.

## Critical portrait resource pressure first (2026-10-26; run 57)
  sfexa_portrait_pressure.cpp intercepts resource allocation1A15F0 before null split.
  On exhaustion only: original2011C0 retires a zero-reference portrait on the last of
  three deferred ticks, with VIF0/VIF1/GIF DMA idle. Original3.5MiB pool unchanged;
  active portraits and earlier retirement ticks excluded. Other unhandled exhaustion
  stops explicitly before guest RAM corruption; this is a bounded recovery.
- Run56 snapshot had portrait entry42A998 (index6), references0, delay1,
  resource list116. All image reference counts matched SLOT references. Original ELF
  replay reproduces bad pointer40/head1040 without recovery; original destructor then
  allows all35 remaining4096-byte image allocations. Valid719-block heap afterward,
  56960 bytes free; active portrait cache records unchanged. Palette/upload/render
  stages are not covered by this allocation replay.
- Dispatcher-double tests cover synchronous/yielded/interleaved returns and
  active/delay/DMA/invalid-chain exclusions. Native incremental build/link exit0;
  cold start portrait_pressure PID22452, the recorded test settings, same cards.
  Startup movie frame inspected. Live regression transition/recovery not yet observed;
  do not call the full blocker resolved until that passes. No inputs/window closure.

## Open regressions / current diagnostic run (2026-10-26; run 56)
- Owner's hero/tower health sprites and menu gold/mithril alignment defects remain
  unresolved.
- Latest hud_alignment PID23036 contains bounded SCISSOR/XYOFFSET tracing.
  Native build passed. Agent closed preceding run during cutscene for rebuild (normal
  shutdown recorded); do not close active gameplay again for diagnostic iterations.
- New corrupted-dialogue capture confirms resource pool exhaustion before frame:
  valid733 blocks,1600 bytes free vs4096 requested; null split at1A1480 corrupts roots
  to1040/FFFFFC00. First-failure, dialogue and later RAM snapshots retained locally.
  Same prior resource-lifetime blocker, not a confirmed new native crash. Process remained
  alive at last check. Fix pending; no scripted input/card changes/window interruption.

## VU fallback coverage expanded (2026-10-25; run 53)
- Run_video480p_centered observed12 unique no-compiled hashes and retained15
  new captures. Automatic queue expanded450 ->570 exact registrations (131 captured,
  439 candidates;57 outer bases x5 x2 variants). All12 fallback C++ sources exist.
- Automatic safe build exited0 and cold-started run_vu_auto_20261025_213911.
  Progressive inherited; initial host ~60Hz, guest vsync ~60Hz, no startup fallback
  observed. Startup/menu FPS is not a field performance result. Helper error log empty.
  No scripted input, timer close, parallel runner or memory-card copying.


## Memory-card selection corrected (2026-10-25; run 49)
- Saves were hidden by wrong launch directory, not deleted: eight gsave.dat files
  G00..G07 remain under generated/mc_blockers_reference/mc0. Fresh launcher now selects
  this existing working copy by default. Restart tag fps360_saves; no -LoadReference,
  save copying or overwriting. Automatic restart preserves inherited card directory.

## Automatic restart enabled (2026-10-25; run 48)
- 360-image automatic build completed successfully (exit 0). Ready runner started
  as run_fps360_auto, PID 21008. Watcher now restarts immediately after a successful
  coverage rebuild, per owner request; supersedes earlier no-restart policy. Unique logs,
  inherited memory cards preserved on automatic restart; no buttons/timer/parallel runner.
  Queue ownership released before launching the next watcher. FPS validation pending.

## Additional VU coverage and automatic additions (2026-10-25; run 47)
- Run_image_lifetime ended by window close, no captured heap failure. Median
  game5 29.9943, dips to 7.39861; six observed hashes lacked AOT C++. All six are now
  included. 100 captured images + 158 overlay candidates = 258 exact registrations;
  generator and native incremental build/link passed. Rare-dip elimination unproven.
- Cold start run_fps258_auto, PID 23624, counters advancing. No scripted input,
  close timer or second runner. Helper error log empty in inspected startup prefix.
- Diagnostic launcher always dumps images and starts watch_vu_coverage.py. Each
  new valid image is retained and missing C++ generated at below-normal priority. After
  that runner exits, changed coverage triggers the safe local build. No automatic game
  restart; active executable remains unchanged. Logs: generated/vu_auto_<Tag>.log/.err.
  Watcher never modifies disc files. Source generation alone does not update a live runner.

## Compact resume checkpoint (2026-10-25)
- Continuation: compare_buffer_heaps.py validates both original-base chains and maps
  active image records (table 0x493680, count 0x493684, stride 0x30). First failure:
  TMPI owner 0x4D16E0 holds 1508352 IBUF bytes / 200 records; FILD 0x4D1710 holds
  1653248 / 57. Later 132096 / 11 and 393216 / 42 respectively. No duplicate active
  (owner, 16-byte identity) pairs. 2636288 formerly allocated IBUF bytes lie in later free
  spans; this does not establish release ordering or exclude intervening reuse.
  Added bounded 8192-event acquisition/release history to opt-in heap capture; dumps only
  at first invalid split, leaves guest logic unchanged. Incremental build passed (exit 0).
  Cold start run_image_lifetime (PID 25296): advancing counters, latest startup
  interval game5=49.19 / vsync5=59.99; no allocation failure in inspected prefix.
  This is startup/movie/menu validation only, not a successful replay of the blocker.
  Published implementation and run-44/45/46 notes in commit 7eed7e8 (main).
- Latest user report: crash after run_fps222. Log shows allocator search looping at
  0x1A1440, DMA/GIF counters frozen, then window close; no native exception established.
- Added automatic one-shot hang snapshots (watch_runner_hang.py) and enabled existing
  PS2X_BUFFER_HEAP_CAPTURE in check_blockers_local.ps1. No game inputs or timer-based close.
- Reproduced in run_heaploop, PID 24184. First invalid split captured BEFORE corruption:
  generated/heap_first_heaploop.bin, request 0x1000, candidate zero, heap 0x493640,
  valid head 0x89BE80 / tail 0xC1BA40, 746 valid blocks, only 1856 free bytes. Actual resource
  pool exhaustion now confirmed; this supersedes earlier uncertainty based on later snapshots.
- Original-ELF offline replay of this actual snapshot, WITHOUT fault injection, returns 0x40,
  changes head to 0x1040 and writes below the heap. Failed caller saved at SP 0x1FFFD40:
  0x1A97B8 inside 0x1A9740; stack also contains 0x1A98BC / 0x1AAA5C / 0x1AAB64.
  Occupied payload: IBUF 3169792 bytes, CBUF 364608; 28 blocks of 0x10000, 196 of 0x1000.
- Automatic later snapshot generated/hang_heaploop_ram.bin: head 0x3C00, tail 0xFFFFFC00;
  original base chain now has 2750528 free bytes. Later frees do not repair the corrupted roots.
  Frame saved as hang_heaploop_shot.png. Both snapshots and logs remain ignored/local.
- Closed the stalled PID 24184 normally AFTER saving snapshots. No runner intentionally left
  running. Next: determine why IBUF allocations reach transient pool exhaustion (lifetime /
  release order / allocation sizing); do not claim a crash fix or enlarge the pool blindly.
- FPS work: 222 exact VU1 images built (74 captured + 148 overlay combinations); zero fallback
  in inspected run_fps222 prefix, but subsequent allocator hang invalidates a stability claim.
  expand_vu_overlays.py: ranges 0x4E0..0x627 and 0x628..0x6AF, preserve outer bytes, full hash
  dispatch unchanged. Withheld-image prediction 8/8; all 222 compile/link successfully.
- Former publication checkpoint was 5ddf418; superseded by 7eed7e8 above. Other old
  experiments remain separate and uncommitted; never stage all.
- Owner requests autonomous work, minimal token use, no scripted buttons,
  no close timer, no parallel runner. Resume by reading this checkpoint, not the whole journal.

## Exact VU overlay coverage built (2026-10-25; run 44)
- Four requested images are covered. Continued traversal exposed more image combinations;
  intermediate 56/65-image builds still fell to approximately 5/2 FPS. They were insufficient.
- Latest differences isolate to VU code overlay 0x628..0x6AF. Two observed blocks occur verbatim
  in the ELF; adjacent 0x4E0..0x627 has three variants. Preserve 37 outer-code variants and
  precompile combinations: 74 captured + 148 candidates = 222 exact full-image registrations.
- expand_vu_overlays.py validates length/hash, preserves all outer bytes, bounds growth, and
  emits only ignored generated data. Runtime still matches its exact full-image hash.
- Prediction test: all 8 withheld later images recovered exactly from 65 earlier images plus
  one overlay representative. All 222 images generated and runner linked successfully.
- Current normal cold run_fps222, PID 22740 at launch. No automatic input, close timer,
  hardware watch, sampler or interpreter verification. Final performance validation pending.

## Continued rare-dip repair (2026-10-25; run 44 follow-up)
- Requested four VU images compiled and reached in the 53-image run. Three additional images
  then fell back to interpretation, with game5 minimum 16.5972; rare dips remained.
- Added all three as well: local corpus and successful build now 56/56. Normal cold validation
  run_fps56, PID 18012 at launch, no buttons, timer, watchpoints or profiler.
- Build imports local VU dumps automatically; unchanged generated C++ preserves timestamps.
  Do not claim rare dips fixed until the later formerly slow image set has been reached.

## Four more VU1 images built; rare dips under validation (2026-10-25; run 44)
- Later run 43 exposed four more uncompiled hashes, with residual game5 dips to 26.59 and
  short-window game approximately 22. Earlier zero-fallback observation covered only its prefix.
- Added all four images locally; successful build now contains 53 compiled VU1 images.
- Current cold validation run_fps53, PID 6244 at launch. No scripted input, close timer,
  hardware watch, sampler or interpreter comparison. Early gameplay approximately 29.99 FPS.
- Rare-dip resolution still requires reaching all four target hashes and checking later intervals.
  Independent texture/heap corruption and unwanted sound remain unresolved.

## FPS repair result (2026-10-25; run 43 follow-up)
- Captured missing VU1 programs and rebuilt: formerly slow images now run at approximately
  30 game FPS / 60 vsync in the 44-image validation, versus approximately 4-5 FPS beforehand.
  MSCNT processing falls from 4.45 s to approximately 0.75-1.24 s per five-second interval.
- Added five more encountered variants: final successful build contains 49 saved/compiled images.
  Local game-derived images/generated C++ remain ignored, never committed. Incremental build
  regenerates the full local corpus; unsupported/empty generation now fails explicitly.
- Interpreter comparison reached 786432 runs / zero mismatches for reached programs; not an
  exhaustive comparison of every new image. Final run_fps_final (PID 18444 at launch)
  has no sampling/opcode/verification overhead or hardware watches; no automated game input.
  Final run reached all nine formerly slow image hashes, zero interpreter-fallback reports;
  last four measured intervals game5=29.9931-29.9951, vsync5=59.9863-59.9903.
- Black-screen/heap corruption and unwanted sound remain unresolved; this repair targets the
  confirmed VU1 interpreter bottleneck. Prior investigation sections below are historical.

## VU1 coverage fix built (2026-10-25; run 43)
- Low FPS reproduced without hardware watches: approximately 4 FPS; MSCNT takes 4.45 s/5 s.
  VIF1 thread uses approximately 91% CPU, dominated by VU1 interpreter scheduling/pipelines.
- Captured 23 missing image variants, including all nine hashes from the failed run. Local
  ignored corpus now contains 44 images; all compiled and included in a successful runner build.
  Old executable preserved as ps2EntryRunner.previous.20261025_193434_625.exe.
- Comparison run reported at least 327680 runs / zero mismatches for reached programs;
  not proof that every new variant was compared. Verification deliberately lowers FPS.
- Current performance validation: run_fps_aot_fixed, PID 28580 at launch, no verification,
  hardware watches, scripted inputs or close timer. Await measured post-fix route/coverage results.
- Black-screen/heap corruption and unwanted sound remain separate unresolved issues.

## Measured FPS follow-up (2026-10-25)
- Full log extraction confirms game5 falls from approximately 30 to approximately 5 FPS,
  minimum 2.40; host loop remains approximately 230 Hz. This supersedes the tail-only
  statement below that no numeric FPS measurement was captured.
- VIF1 processing reaches 4.69 seconds per five-second interval. Nine unknown VU1 images
  switch to interpretation near the onset. Legitimate new code versus corruption is unresolved.
- vu1ms omits MSCNT continuation time, so its low value cannot rule out VU1 interpretation.
- Prepared check_blockers_local.ps1 -Profile for opcode timing, VIF1 sampling and image dumps
  without inherited hardware watchpoints. Not launched; no FPS fix verified. Last run exited
  normally after a window-close request.

## Latest route / audio / performance result (2026-10-25; run 42)
- Owner reports passing the previously failing section without a hang in run_heaproot.
  This is a successful traversal, not confirmation that the corruption blocker is fixed.
- New reports: a menu-selection-like sound while Toma swings his sword or stands idle, then
  a frame-rate drop. Both remain unresolved; no new runner build or gameplay fix was made.
- Latest audio intervals contain underruns and dropped frames (up to 7 underruns and 2245
  dropped frames per reported interval). Audio starvation is confirmed; its relationship to
  the unwanted sound and FPS drop is not established. No measured FPS value was captured.
- Latest inspected tail still advances EE/DMA/GIF counters. One synchronous compute compile
  took 8499.300 us and succeeded; this alone does not explain a sustained slowdown.
- Elevated process inspection was not executed: automatic approval review failed due to a
  usage limit. Live process CPU/thread state therefore remains unverified.
- Next: correlate frame timing with audio starvation and diagnostic overhead; identify actual
  SPU2 key-on events before attributing the menu-like sound to a guest sound command.
- Fixed an unescaped HTML `<s>` placeholder in notes/log.md by formatting it as inline code;
  it caused unintended strikethrough on GitHub. No newly discovered guest addresses this round.

## Resource-heap investigation (2026-10-25; run 41)
- Owner resumed blocker work and requested no manual assistance. No gameplay buttons were pressed.
- Captured black-screen RAM has a damaged resource-heap descriptor at 0x493640: base 0x89BE80,
  size 0x380000, head 0x1040, tail 0x31315B31. Its original list at the base remains traversable
  (621 blocks, largest free block 0xB6940); ordinary exhaustion is not established.
- Three unaligned CBUF headers in the DMA source belong to the rogue list rooted below the ELF;
  the link from 0xD1880 points to 0x31314E71, physically 0x1314E71. This connects allocator-list
  corruption to the captured DMA corruption; the initial invalid write/search result is unknown.
- Replayed original ELF allocator instructions offline: healthy 0x1000 request succeeds; marking
  free blocks occupied in a disposable snapshot makes the same request return 0x40 and changes
  the heap head to exactly 0x1040, matching the failed runs. This proves a failure mechanism,
  not the trigger in actual gameplay. See tools/windows/replay_buffer_alloc.py.
- Cold start run_heaproot (PID 25316 at launch) has a valid heap head/tail; RAM snapshot saved.
  No new runner build. Added opt-in first-invalid-split capture override, syntax checked only;
  it is not included in the running executable. No verified gameplay fix yet.

## Session outcome (2026-10-25; runs 34-40)
- Gameplay blocker remains unresolved: corrupt character/dialogue textures, black screens and one
  exit after EE code corruption. No verified improvement over the starting runner; regression
  versus that runner has not been measured. Diagnostic builds must not be treated as stable.
- DIRECT/DIRECTHL continuation tests pass, but the change did not fix the owner's route.
- DMA capture proves malformed bytes already exist in EE RAM 0x01314E70 before VIF parsing.
  A later run hit a different pixel IRQ (0x800B121B); the writer remains unidentified.
- Local source/patch/script experiments remain uncommitted separately from this notes checkpoint.
  Runner backups and ignored RAM captures are retained locally. No rollback has been performed.
- Further builds/experiments stopped after owner feedback. Automatic monitoring was deleted.
  Last launched runner: PID 22596; its window was not closed as part of stopping monitoring.

Update this file at the end of each working session. To start a new session: read this file
plus the tail of notes/log.md.

## Where we are (2026-10-23)
- Function map: Ghidra 12.1.4 + ghidra-emotionengine-reloaded (r5900), cleaned by
  tools/fix_ghidra_map.py → 10,814 functions, 38 recompiler errors (all in data at 0x43ED80).
- Blockers passed:
  1. 0x10008C — map (plain-MIPS Ghidra cut `entry` short).
  2. sceCdLayerSearchFile 0x116C58 — bound to sceCdSearchFile.
  3. Jump to 0x481650 — map cleanup bugs: caseD_ labels treated as functions, and the delay slot
     after `jr $ra` dropped from 741 functions (fixed in 196e384).
  4. SNDF RPC wait — IRX images loaded from IOP RAM (override, now also upstream PR #355).
  5./6. Indirect calls into unmapped code — tail entries + 478 pointer functions.
  7. dirinfo.bin via CRI ADXF (run 8, notes/log.md 8a–8e): SPU2 AutoDMA pacing, EE priority 0,
     ChangeThreadPriority return value, 40 bogus SMC nops removed from sfexa.toml, 62 code-built
     callbacks added to the map.
- The game reaches: IOP bring-up → all 10 IRX → CRI file system → dirinfo.bin → DIRIMAGE.DAT reads,
  ADX streaming to the IOP, main loop, startup file list loaded (run 9: the sceGsExecLoadImage stub no
  longer overwrites the game heap), SFBGM.AFS header, SPU2 voice uploads, scene code running per frame.
- Runs 19-20: movie fixed by upstream PR #270 (tail-call recursion unwound wrongly); title, menus and
  the first gameplay scene work; 179 more indirect-call targets in pointer_functions.csv.
- Runs 11-12: SIO2 + DualShock 2 on the IOP, SDL3 gamepads (DS4 over Bluetooth works), memory card
  options save works (sceMcReadFast/WriteFast). Logos play; the intro movie plays since run 19.
- Run 11: SIO2 + DualShock 2 emulated on the IOP (the title's own pad modules run); the pad and memory card
  checks pass and the game asks whether to create game options data on the memory card (Yes / No).
- PS2Recomp now = pin eb8688b + patches/ps2recomp-upstream-prs.patch (66 open upstream PRs + #359 vfprintf
  commit) + patches/sfexa-runtime.patch (our fixes + env-gated diagnostics).

## Debug switches (sfexa-runtime.patch)
- `set PS2X_RUN_TICK=1` before run.bat: EE position, EE threads and CRI state every 120 frames.
- `set PS2X_IOP_DUMP=1`: IOP threads / semaphores / event flags every 5 s.
- `PS2X_FRAME_DUMP`, `PS2X_GS_STATS`, `PS2X_PC_PROFILE`, `PS2X_PEEK`, `PS2X_WATCH` (hardware write
  breakpoint on an EE word) — see patches/README.md.
- `PS2X_HOST_PROF[_VIF1|_GS]=1|lines|callers|owncallers`: sampling profiler of the EE / VIF1 / GS thread
  (plus that thread's CPU share); every run prints "[host:thread] ... tid N" for per-thread CPU tools.
- `PS2X_GS_BATCH=0`: wake the GS thread for every GIF packet (old behaviour, for comparison).
- `PS2X_WATCH="a+b+c+d@N"`: up to 4 words at once, each (word, writer) reported once.
- 60 fps (overrides/sfexa_60fps.cpp): `PS2X_60FPS=1` (experimental), `PS2X_60FPS_GATE=addr,...` (gate more
  functions to the 30 Hz tick), `PS2X_60FPS_TRACE=addr[r],...` (one line per tick), `PS2X_60FPS_TRACE_RANGE=addr,bytes`,
  `PS2X_60FPS_CALLERS=addr`, `<ctl>/fdump.req`
  (EE RAM after 8 consecutive updates).

## Resume point (2026-10-25; after run 33)
- (run 35): Identified VIF1 stalled on texture word 0x800C1017. Fixed DIRECT/DIRECTHL continuation
  across input buffers, including partial qwords, in sfexa-runtime.patch. Regression: 18 split variants
  pass; suite 572/578 (six unchanged baseline failures). Final build passed, run_vif_direct_fixed launched;
  owner's manual route check pending;
  check_blockers_local.ps1 now has no automated buttons and no close timer.
- (run 34): Rebuilt the clang runner with eight missing argument-setting tail-call entries,
  including 0x2D8160 (JALR from 0x2D8368). Cold start with a copy of memsave reached 3D; original failing
  route awaits the owner's manual check. check_blockers_local.ps1 leaves the game running without a timer.
- Manual check hit a different blocker: corrupted dialogue textures, then black after repeated
  Start skips. No missing-target; scene 2 / state 0x24 keeps ticking, loader done, transition script
  remains active (nested VM PC 0x17564A8; native 0x10A -> dialogue update). See run 34; live RAM captured.
- Checkpoint of the existing runs 31-33 work; no new gameplay run in this session. Native 60 fps
  remains experimental and off by default (PS2X_60FPS=1). Next: the half-tick early boar charge start
  (0x1D1430 / 0x1F7640), then tick-by-tick checks of player actions, camera, object classes and effects.
- Default build: clang-cl + Ninja + lld-link, no LTO (tools/windows/build.bat; `msbuild` for the old path).
- VU1 AOT complete for all 8 images incl. the 0x2000 subroutine and cross-block JALR/JR; verify: 0
  mismatches. Field ~40-48 vsync/s (was ~12-20), clean build measured.
- Run 26: the blur scenes were slow (~8 vsync/s) because 8 VU1 images had no AOT program and ran in the
  interpreter. 13 images (21 in total now) dumped (PS2X_VU1_DUMP) into game\vu1 and compiled. The VIF1 thread is
  on by default (PS2X_VIF1_THREAD=0 turns it off). Field / blur / dialogue scenes ~53-57 vsync/s (game
  ~20-24 fps), every VU1 run compiled; verify 0 mismatches over 4.85M runs. If "[run:vu1] no compiled
  program" appears in a new scene: dump, copy the .bin to game\vu1, rebuild.
- Run 27: gameplay runs at a stable 30 fps in emulation (vsync5 60.0, eeframes 90 = 3 sceGsSyncPath per
  frame) in the village and the whole -Fast route: paraLLEl-GS 4 frame contexts, present readback outside
  the GS lock (one frame late), vu1recomp flag liveness. The window shows ~29.3 of them (host loop not locked
  to the emulated vsync). Live control: tools/windows/run_ng.ps1 -Load (reference save C:\sfexa\memsave),
  ctl.ps1 press/shot/log/stop, village.ps1. Walk with the left stick (lup/ldown/lleft/lright).
- Run 28: the window presents once per emulated VBlank (shown fps = 30.0, missed 0); VU1 compiled code
  ~36% faster (lazy XGKICK, stall_bounds, SSE/AVX FMACs, nextDue). Dense village views 19-27 -> 30 fps,
  VIF1 ~56% busy there. Verify 0 mismatches (also with VU1RECOMP_EXACT_FLAGS=1).
- Run 29: the open field (New Game start, heavy save C:\sfexa\memsave_heavy) 23 -> 28.5-30 fps: flag liveness
  with stall cycles, VIF UNPACK fast path, overhead trims, GS thread (default; PS2X_GS_THREAD=0 off). The
  window syncs to the monitor (240 Hz) and shows the frame the GS thread latches each emulated VBlank.
- Run 30: host CPU - the GS queue wakes the GS thread per 32 KB batch (and on latch / wait / CSR poll)
  instead of per packet (~200,000/s): GS thread 35% -> 12-14%, total ~1.05 -> ~0.8 cores at 30 fps
  (village and New Game field); PS2X_GS_BATCH=0 = old behaviour. Cold-start card C:\sfexa\memtest must be
  empty (recreated this session).
- Next candidates: host CPU in the heaviest field spot (re-measure; VIF1 / EE threads next, ~27% each
  in lighter scenes); AVX2 build requirement (/arch:AVX2 from upstream ReleaseMode.cmake) -> SSE4.1 option for weak
  PCs; field still 26-28.5 in places; load hitches; "[ee:dormant-at-0] thread -1" stderr spam; EXP Freeze
  fix; graphics options menu (anti_blur).

## Upstream PR candidates (PS2Recomp; one PR each, after they settle; publish only with the owner's OK)
- SetupThread: stack -1 = top stack_size bytes of RAM, sp at the top (heap/stack overlap).
- SPU2: AutoDMA input via the core input area; transfer completes when the last block is pulled; IOP time
  capped to the host clock; reverb units; MMIX/BVOL/AVOL.
- IOP DMA completion leaves MADR past the data and the block count at 0.
- EE SQRT.S ft operand (already upstream #382/#277: help them land).
- VU1 AOT recompiler (tools/vu1recomp + Vu1Exec + verify mode), once chunking/JR are done.
- Debug tooling: PS2X_CODE_GUARD, host profiler with callers, IOP watch/regdump switches.
- Game-specific parts (config stubs, libsdr) stay here.

## Game fixes backlog (original game bugs; patch/override, each behind an option)
- EXP glitch ("EXP Freeze", GameFAQs board 934417 + Kamatari47 Supplemental Guide): from lead level
  ~180-185, NPCs 2+ levels behind the lead get 1 EXP per kill; 3+ behind get reduced EXP and then freeze
  too; typical result: four NPCs stuck at 197. Original workaround: keep all 8 NPCs within one level of
  the lead. Separate, intended rule: normal EXP only while below the area level.
  Plan: find the NPC EXP function (PS2X_WATCH on an NPC's EXP/level field during a kill), locate the
  level-difference clamp, fix via override behind an option (original / fixed).

## Next steps
1. Reached (runs 19-20): intro movie (video + audio), title screen, attract movie, main menu, Load
   screen, New Game -> opening movie -> first field scene with tutorial, combat works (damage numbers).
   Gameplay runs at ~4 vsync/s (software GS). Visual bug to check against PCSX2: a dark translucent
   rectangle left of the minimap in the field scene (frames_ng4 frame_122).
   Unattended runs: PS2X_PAD_SCRIPT="212=start;222=start;232=up;240=cross;..." reaches the field
   in ~8 min (scratchpad run_ng.ps1 in the session that wrote this).
2. Speed / GS (decided 2026-10-22, same order as ico-recomp):
   - Done (run 21): paraLLEl-GS is the GS backend (GS part of upstream PR #285). Movies/menus run at
     60 vsync/s. Open: the zero-copy GL interop presents black (readback is used). Brightness fixed
     in run 22 (readback alpha forced opaque). anti_blur stays on; it must become an on/off option in a
     future graphics settings menu.
   - Done (run 22): VU1 microprograms are recompiled ahead of time (tools/vu1recomp, exact FMAC,
     verified against the interpreter with PS2X_VU1_VERIFY: 0 mismatches). Gameplay ~15 vsync/s.
     Next: memcpy/memset hotspots, cost of exact arithmetic, the 2 images with D/T bits, faster hashing.
   - Sound (run 22): fixed. SPU2 AutoDMA input reworked (blocks pulled into the 0x2000/0x2400 input
     area, MMIX/BVOL/AVOL); the heavy distortion was the EE SQRT.S translation (upstream PR #382),
     which broke CRI ADX's predictor coefficients. Run 23: IOP time capped to the host clock, AutoDMA
     completion on pull (no clicks), sound effects via the game's own libsdr, SPU2 reverb. Output matches
     the disc ADX (r=0.9999).
   - Run 23: inventory crash fixed (main thread stack placement in SetupThread). Unattended runs:
     scratchpad run_ng.ps1 -Fast (start, start, up, start, start, then cross) reaches the field in ~1 min;
     -Repro opens and closes the menu (start, cross, circle, circle).
   - Later, when the rest works: our own GPU renderer, checked frame by frame against paraLLEl-GS and
     PCSX2.
1a. Other runtime stubs that stage data in guestMalloc memory (Font.cpp, MPEG.cpp, Thread.cpp stacks)
   can hit the same title-heap overlap; upstream candidate together with the GS stub fix.
2. Upstream candidates from sfexa-runtime.patch: SPU2 AutoDMA pacing, EE priority 0,
   ChangeThreadPriority return value (check open PRs first).
3. Throttle the per-frame `[sceDmaSend]` log lines (thousands per minute).
3a. Revisit conflicting upstream PRs (#359 vfprintf first). Check upstream PRs before writing new fixes.
4. 60 fps (native, no interpolation — owner's decision) — notes/60fps.md "Direction", log.md run 33:
   scripts / timers / regen / animations / physics / boar charge speed match 30 fps tick by tick; next is
   the charge starting half a tick early, then player actions, camera, object classes, effects.
4b. Accuracy metrics — plan in notes/accuracy.md; track tools/coverage.py after each map change.
5. Consider upstreaming the sceSifLoadModuleBuffer IOP-RAM fix to PS2Recomp.

## Environment
- Owner's Windows PC: C:\sfexa (PS2Recomp @ eb8688b, this repo, disc\ — hard links to the disc files).
  Scripts: tools/windows/setup.bat, build.bat (git pull + incremental build with progress bar,
  VS 2026), run.bat. Logs: C:\sfexa\build*.log, C:\sfexa\run.log, C:\sfexa\disc\ps2_log.txt.
- Ghidra: Desktop\ghidra\ghidra_12.1.4_PUBLIC (+ extension in Ghidra\Extensions); run
  Desktop\Shining Force EXA\ghidra_export\run_ghidra_r5900.bat → out_r5900\sfexa_functions.csv
  → copy to config/ghidra/sfexa_functions.csv.
- Cloud (while the session is alive): /root/PS2Recomp (Linux build, -msse4.2), /root/run (ELF + sparse
  placeholders for DIRIMAGE.DAT / sfbgm.afs), run via xvfb-run.

### Black-screen follow-up (2026-10-25)
Owner reproduced black screen after run 35. Blocker remains open. Manual-only diagnostic runner restarted; awaiting reproduction with process left open for memory inspection.


### Run 36 (2026-10-25)
Live black-screen snapshot confirms repeated VIF1 pixel-as-IRQ stall (CODE 800C1017, STAT C00), despite DIRECT continuation fix. Bounded input capture added and diagnostic runner built/launched; awaiting manual reproduction to locate original stream boundary loss.


### Run 37 (2026-10-25)
Offline replay of captured command boundaries matches IRQ C22B6000 at offset 4B234. CBUF allocator marker appears where next VIF commands were expected. DMA source mapping diagnostic built and launched; no gameplay fix claimed.


### Run 38 (2026-10-25)
Previous black-screen section passed with corrupt character textures. Later exit is confirmed overwritten EE code: instruction 102D48 changed 0C043198 -> 1E1E3C42. Existing write-watch and code guard enabled in fresh manual run to locate writer. Root cause unresolved.


### Run 39 (2026-10-25)
DMA provenance confirms bad VIF bytes originate in EE RAM 01314E70 before transfer (REF tag 006C0620 -> 01313640). Watching buffer writes and previous corrupted instruction in run_sourcewatch.log. Autonomous quiet heartbeat enabled; manual navigation still required.



