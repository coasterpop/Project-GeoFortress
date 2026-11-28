# Tick-counted effects at native 60 fps (2026-11-21, in progress)
- Avalon Nova and similar effects change look only on game ticks: their draws read integer tick counters of the object. The recompiler now tracks, in the draws of the gated effect classes and their callees (tools/sub_tick_functions.py -> config/sub_tick_functions.txt, 623 functions), how many units per tick each register moves; cvt.s.w adds half of it between ticks (patches/sfexa-sub-tick.patch, PATCH24; runtime side in overrides/sfexa_60fps.cpp, PS2X_60FPS_SUBTICK=0 turns it off). Built; not yet tested in game.

# Charge gauge colour on the engine renderer (2026-11-21)
- Blends with a weight above 1 (vertex alpha 0xFF, as the charge gauge 0x1CC550) are drawn exactly with a subtract and an add pass instead of clamping to white. Slot 7 with the attack held: cyan glow as paraLLEl-GS. patches/sfexa-blend-overshoot.patch (PATCH23); +0.47 ms GPU at 8x in the field. Not committed.

# Full-screen effects in 16:9 (2026-11-21)
- One rule in the engine builder: any screen draw whose triangles span the 4:3 width under a full-width scissor stretches to 16:9 (pictures only over a 16:9 frame). Loading dim/blur, entry flash, effect grids over targets now reach the side columns; HUD/menus unchanged. Death screen not seen yet. Not committed.

# Enemy gauges in 16:9 (2026-11-21)
- Projected screen points of the widened camera (0x1ABF00) are returned in 4:3 coordinates; gauge and object visibility (0x28FB20, 0x286D60) use the widened bounds; gauges drawn by 0x1D2740 are not cut at the 4:3 middle, fixed HUD is. A/B in field scenes identical; not yet seen in a battle with enemy gauges. Not committed (with the texel-for-pixel rule).

# Engine frame pacing (2026-11-21)
- RTSS showed 120 fps at 60 game fps: on the engine path the window loop also woke on every guest VBlank and presented the shown picture again. It now presents only the engine's frames (host 60).
- Frametime jitter on the 240 Hz grid: the engine's frames are GPU-ready anywhere in a ~5 ms span, wider than one refresh, so FIFO showed them 12.5 / 16.7 / 20.8 ms apart (about 40% off). The window now waits for the frame's GPU fence and holds the present to one fixed refresh of the frame grid (99th percentile of ready times + 1.5 ms; moves at once after 2 late frames in 60, earlier after 240). Slots 1 / 2 / 3, eight runs: after the first 5 s all flip intervals 15..19 ms (watcher wake noise around 16.67), 0..2 late frames per 300, about +2.5 ms average latency. PS2X_PRESENT_PACE=0 turns the pacer off. patches/sfexa-engine-pacing.patch (PATCH21). Battle scenes not measured yet.
- Exit hang (window gone, process alive; owner run 060457): the log drain polled PeekNamedPipe on the pipe's read end, which queues behind the writer thread's synchronous ReadFile on the same handle, so it returned only when some thread printed again (~5 s, or never). The drain now closes the pipes' write ends and waits for the writers to reach end-of-pipe (overrides/sfexa_host_log.cpp). Exit takes ~40 ms, stamped as "[exit] <step> at <ms>"; a watchdog prints all thread stacks ("[exit:hang]") and ends the process if it is still alive 20 s after the close; the process ends with TerminateProcess (no DLL detach). patches/sfexa-exit.patch (PATCH22). Not committed.

# Screen producers from the game's code (2026-11-21)
- Missing 2D (gold pickup panel, Yes / No, "." / "%" in descriptions): the engine renderer read only hand-listed screen producers. tools/screen_producers.py now derives all 30 from SLUS_215.67 (overrides/sfexa_screen_producers.h); the other block ends are VU1 batches, typed records or engine register blocks. "[engine:untyped]" lines in the run log name any block producer still unread (none in slots 1..9). Not committed.

# Savestates across renderers (2026-11-21)
- States load both ways between the engine renderer and paraLLEl-GS. The new sections are "engine-uploads" (texture uploads as sent) and "engine-vu1" (bound VU1 program packets, the engine's constant rows). Remake states from a cold run: older engine states have no VU1 data for paraLLEl-GS.
- Test slots: ee_test_states slot 5 (engine, cold, Fortress) and slot 6 (paraLLEl-GS, cold, same point).
- backup_runner.ps1 keeps the newest 2 runner backups. The working folder was cleaned (36.6 GB freed).

# Render optimisation at 8x (2026-11-20)

The heavy field scene at scale 8 now takes 6.04 ms GPU per frame, down from 7.59 ms (−20%). There are two changes.
First, blends with target factor one or zero use fixed factors, and draws that write no alpha carry the target factor
in output 0's alpha; dual-source blending (half rate) is left only where it is needed. Second, post-effect rectangle
sets (2..4 full-screen rectangles, op add) are drawn as one pass, with a shader specialised per draw flags. Both were
checked against one-by-one drawing (max 2/255) and with picture shots. Per-draw GPU timing (PS2X_GSN_GPUTIME=3) and
the rectangle-set check (PS2X_GSN_SUMCHECK) stay as diagnostics. PS2Recomp edits are in
patches/sfexa-render-opt.patch (PATCH20). Nothing is committed.
Next: the remaining large costs at 8x are full-screen alpha-blend rectangles (#1 / #221 / #253, about 0.28 ms each,
near the output floor) and the table / output copies (about 0.3 ms each).

# No hardware emulation on the engine path (2026-11-20)

Besides the renderer, the engine path no longer emulates hardware: EE timers (frame meter, libkernel system time and
alarms, CRI clock) run on the EE clock through scheduler deadlines; the frame start writes no display registers; the
GS thread, presentation latch and CSR toggle are off with the engine renderer; CRI's movie ring is native and feeds
the host MPEG decoder without DMA ch.3 / ch.4 or the IPU; the boot DMA / VIF0 / GIF init writes are gone. The
emulation census reads 0 IO register accesses from boot, 0 guest hardware accesses and 0 IOP hardware accesses;
0 missed vsync, pictures as ng1, intro movie as before. What runs is the kernel / library HLE layer (syscalls,
VBlank / SIF0 handlers, SIF RPC, IOP kernel imports). PS2Recomp edits: patches/sfexa-no-emulation.patch (PATCH19).
Nothing is committed.
Next: render optimisation (heavy-scene fps at 8x).

# Engine renderer only; renderer emulation removed (2026-11-20)

The engine renderer is the default for any PS2X_GS_BACKEND but "parallel" / "cpu" and starts without
PS2X_NATIVE_DRAW. paraLLEl-GS stays as the backup for test runs. The Native GS front end (GIF -> GS registers ->
hardware draws, 8.6k lines plus its shaders) is deleted. Texture sampling comes from the engine calls' arguments,
targets from their producers, and stored images are converted at upload (overrides/sfexa_asset_image.h). No GS
sampler or frame words are read anywhere. Cold runs show 0 misses and pictures as pr1. At scale 8 the field takes
7.5 ms GPU per frame (7.9 before). PS2Recomp edits are in patches/sfexa-engine-only.patch (PATCH18, round trip
checked). Nothing is committed.
Next: the non-render emulation (the GS front end object with the GS thread: privileged registers / vsync / FINISH;
IOP kernel layer, EE timers, SIF), then render optimisation.

# Engine renderer headroom and EE frame pacing (2026-11-19, end of session)

Boss field at scale 8: 7.95 ms GPU per frame (was 8.08 before the GS removal, 8.97 at its worst), 0 missed vsync,
pictures as the baselines. Frames that missed their VBlank in the field came from log writes blocking the EE thread;
stdout / stderr now go through a pipe and a writer thread (PS2X_SYNC_LOG=1 = old). Under disk load that is 0 extra
late frames instead of 5 per minute. The EE thread spends 13.6 Mcyc per field frame (was 15.1) and idles ~67%.
Non-render emulation left on the EE path costs ~2% (scheduler checkpoints, EE cycle clock); structurally the IOP
kernel layer under the sound IRX, EE timers and SIF remain. Tools: PS2X_EE_SAMPLER=1 (late-frame stacks) / =2
(EE profile). Patches 1-17 reproduce the tree. Nothing is committed. Details: notes/log.md.

# Engine renderer: owner settings and host features (2026-11-19, later)

The engine path (PS2X_GS_BACKEND=engine) now covers the host settings: 16:9 side expansion, anisotropic filtering,
resolution changed live from the menu, MSAA (up to scale 2, like Native GS) and post-AA (presenter). The engine's
alpha write mask 7F is applied exactly, and targets read whole by other draws are sampled in place (target copies
27.9k -> 1.5k per 60 s run). At scale 8, 16:9, AF16 the boss scene takes 8.1 ms GPU per frame against 13.5 ms for
Native GS; every run has 0 missed vsync and shots match the Native GS baselines (log.md). PS2Recomp edits are in
patches/sfexa-engine-renderer.patch. Nothing is committed.
Still copies: destination alpha reads and draws reading their own target (needed without ROV). Queued: mesh shader
prewarm; one 18.6 ms GPU frame seen in the boss run (no missed vsync) is worth a look.

# Engine renderer without GS emulation (2026-11-19)

PS2X_GS_BACKEND=engine no longer parses GIF data or keeps GS registers. Targets come from the engine's
environment, state comes from its state calls, and screen primitives come from its screen-block writers and producers.
In the cold run stE, the picture matches the emulation baseline (mov2) and has no missed vsync. Frame build takes
1.46 ms and the renderer 2.42 ms. paraLLEl-GS remains the backup. Nothing is committed yet.
Next: the mesh shader prewarm (queued) and render optimisation for heavy scenes.

# Native draw path (2026-11-18)

PS2X_NATIVE_DRAW=1 draws from the engine's own draw lists: no VU1, VIF1 or D1 DMA run. Slot 1
holds 59.99 fps with missed 0, matching the old path, and the HUD and minimap are pixel-identical in
screenshots. DIRECT/texture data still goes through the Native GS GIF front end as a temporary measure.
Still open: GS privileged registers and vsync, IPU (CRI DMA), VIF0 init, the vu1_to_hlsl step in
build.bat, and GPU-side clipping (17.8% of batches are clipped on the CPU).
Test runs: ee_test.ps1 with EE_TEST_EXTRA='PS2X_WINDOW_QUIET=2' and -ShotAt "20,30" for screenshots.

# In-game performance overlay and settings (2026-11-15)

2026-11-17 VU1 correctness: exact flag generation and runtime pipeline timing are now
the AOT defaults. All 13 captured replays match registers, RAM, GIF packet bytes and cycle
counts. The cold-started 7,098-image build reported 120,100 sampled comparisons without
state, packet or cycle differences. The repeat without verification still shows FPS drops.
Coverage is 561 observed full hashes and 6,537 candidate-only hashes.

The next local runner kept all 7,098 exact registrations and uses 1,657 shared C++ chunk
definitions. The full C++ build took 9:16. Queue batching passed 45,100 strict live VU1
comparisons. The heavy scene remains near 52–54 FPS and commitDue remains a VIF1 hotspot.

Grouped FMAC commits are built and running. Cold comparison has zero VU1 mismatches in
23,300 checks. The latest windows are faster but still include frame drops. Manual Windows
build entry points now start the built runner automatically on success.

Automatic VU1 rebuilds now open a visible GeoFortress build console with the Ninja progress bar.

VU1 playthrough coverage is tracked per full hash in generated/vu1_coverage.csv.
The initial report has 410 observed images and 4702 candidates awaiting observation.
Candidate generation and the run watcher refresh the report.

Local and automatic VU1 validation now samples every 2048th compiled dispatch and reports
checked, mismatches and cycleDiffs on the first comparison and every 100 thereafter.
The 4680-image build cold-started at 17:42:47. All ten previous fallback hashes appeared
without fallback, and the live verification log reached 9800 comparisons with zero state or
output mismatches. Timing differences are reported independently.

The next shared-chunk runner links all 4500 current VU1 images, including the six recent fallback
hashes. The EXE is 173.9 MB and cold-started at 17:29:10.

Identical emitted VU1 chunks now share link-once symbols across image registrations. The rebuilt EXE
is 159.8 MB versus 396.2 MB, with all 3852 previous registrations and 12 additional ones verified.
It cold-started at 17:17:11. The candidate cap is now 8192, and the generator verified a complete
4284-image expansion for the next build.

The full VU1 build linked 3852 images (357 captures and 3495 candidates), including the five
fallback hashes from the 16:38 run. The rebuilt runner cold-started at 16:54:16, and the release
runner and SHA-256 entry were updated and verified.

Raised the VU1 overlay combination limit to 4096. The generator produced the complete
3672-image expansion (352 captures and 3320 candidates) with no deferral. The 16:35 run
logged eight interpreter fallbacks, and the watcher retained all eight exact dumps.

Two subsequent VU1 rebuilds covered 14 and 6 interpreter fallbacks. All 20 hashes are present in
the latest executable. The manifest lists 1680 images (344 captures and 1336 retained candidates).
The next cold start through run_current.bat began at 16:35:09.

The latest VU1 build generated 1660 images and linked all 38 newly retained hashes into the runner.
The rebuilt runner cold-started at 15:06:42 and reached 60 fps with active VU1 execution and no missing-program
lines at the time of verification. The Windows release runner and its SHA-256 entry were refreshed.
Windows reported 0.960 GiB process working set, 0.876 GiB private resident RAM and 4.537 GiB private commit.
The RAM overlay uses the process working set and total occupied physical RAM.

F3 cycles the Clear overlay in the upper-right corner through detailed, hidden and compact views.
The panel shows the latest game frame time, its recent peak and history, and names the active GS backend.
It shows the selected 30/60 fps mode and GS scale beside the internal scene dimensions. Windows CPU/RAM
and optional NVML GPU sensors are sampled off the render thread. R1+Select retains its input and
settings behavior with the matching Clear design. The final clang build and cold boot passed.
The cold-start load screen showed Native GS 8x, 5472 x 3328 px and a 16.6 ms game frame time.
Alt+Enter toggles fullscreen. The owner verified both directions.

CPU and GPU histories now sample every 350 ms. CPU clock is the effective average reported through Windows processor performance,
game and system RAM use, and game and adapter VRAM use. The cold boot verified both memory
breakdowns and the GPU power reading. CPU package power reads the Windows EMI RAPL package channel.
In gameplay the built-in overlay showed 42 W CPU package power and 2700 MHz GPU graphics clock,
while the external overlay showed 42.1 W and 2700 MHz on the same screen.
The Windows counter build cold-started with MSI Afterburner closed and displayed about 1478 MHz.
The CPU clock label now shows MHz without a tilde. The incremental rebuild and cold start passed.

# Dialogue zoom at 60 fps (2026-11-15)

The dialogue camera stays in mode 0. The second capture retained -228/0 FOV steps in the close-up
and showed a 12.6-unit position step at a zoom-walk switch. The new candidate uses the native
close-up clamp and pairs the position steps while smoothing the FOV. It built and cold started.
The owner confirmed smooth zoom in the live dialogue retest. The trace contains 19 maximum-rate
zoom-in ticks split into -114/-114 and 24 zoom-out ticks split into +91/+91.
The verified runtime was copied to the Windows release folder and its SHA-256 entry was updated.

# Foliage flicker at 60 fps (2026-11-15)

Owner sees grass flicker at 60 fps and reports that it clears at 30 fps. Grass and flower clip
clocks were verified at the correct rate. Holding the same integer pose for two frames worked
in the EE dumps but did not fix the appearance, so the experiment was removed and rebuilt.
The scene still flickers at 1x and with the hardware ROP disabled. Grass triangles remain present
in the GIF captures. No confirmed correction or other doubled scenery animation in this dump.

# VU1 coverage and Windows release folder (2026-11-15)

The 03:16:59 automatic build links 1328 images (266 exact captures and 1062 candidates),
including all four fallbacks from the 02:50:50 run. The release EXE SHA-256 matches the build.
The finished run observed 73 VU1 images with zero missing-program messages, including three of the
latest four captures. The watcher found no new images to build.

The current runner links the full 1264-image set (258 exact captures and 1006 candidates), including
all six fallbacks from the 01:12:36 run. The expansion budget is 2048. The release EXE matches the
build by SHA-256. Cold start through `run_current.bat` at 01:45:33 passed.

The next automatic build succeeded at 01:12:36. The current runner links 1009 images (245 captures,
764 retained candidates) and is copied to the release folder with a verified SHA-256. All four
additions from the preceding build were observed without fallback. Four of the latest nine are
observed so far in the new run, with five confirmed by linking only.

The automatic build after the 00:47 run succeeded with the capped overlay manifest. The current
runner links 1000 images (236 exact captures, 764 retained candidates), including the latest four
fallbacks. The release executable matches by SHA-256. Automatic cold boot at 00:50:46 passed.

The generator now retains existing candidates when overlay expansion exceeds the 1024 limit and
continues building exact captures. The current runner links 996 images (232 captures, 764 candidates),
including all nine fallbacks from the 00:42 run. The release executable matches the build by SHA-256.
Cold start passed at 00:47:00. All nine VU1 images appeared in the live log without fallback.

Follow-up: the same session produced seven more interpreter fallbacks. All seven are linked in the
987-image runner, copied to the release folder and cold started at 00:42:36. Five of the seven appeared
in the live log without falling back. Nine different hashes then fell back, with a subsequent 9.38 fps
window. All nine are retained and generated pending link. Full overlay expansion remains at 1152
combinations, above its 1024-image limit.

The clang Release runner includes six newly captured VU1 images and the expanded overlay candidates,
980 linked images in total (206 captures, 774 candidates). After cold start via `run_current.bat`,
all six appeared in `run_manual_20261115_003644.log` with no missing-program messages. The Windows
release folder contains the rebuilt executable and its verified SHA-256 entry.

# SDL3 gamepad restored (2026-11-14)

The Vulkan output rewrite dropped the compile definition for the SDL3 gamepad implementation, so the runner
reported no controller. `sfexa-native-ee.patch` restores it on `ps2_pad_sdl.cpp`. Cold start through
`run_current.bat` opened the Bluetooth PS4 Controller. Port 0 logged START and R1 press and release.

# Periodic stutter (2026-11-14)
- Isolated 8x timing replay without full image readback reproduced the clock split: paced at 60 Hz,
  1319 MHz / 80%; uncapped, 2661 MHz / 97%. The renderer replay has no window or compositor. This
  explains the low clocks under paced load and corroborates the live clock-ramp capture. Heavy live
  transitions and occasional SDL stalls remain open.
- In the 19:57 log, 16 EE delays of at least 9 ms shared two phases modulo 300, immediately after the
  synchronous idle or thread-state report. These reports now require `PS2X_EE_IDLE_LOG=1`. Cold start
  at 20:04 and manual slot 1 load: no recurring EE delivery delays in the measured gameplay interval.
  Full 5 s gameplay windows held ~60 fps, missed=0. Some host picture intervals still reached 26–29 ms.
- Live GPU telemetry at 19:59 captured clock ramp-up around a heavy burst: 780 MHz in the preceding light
  interval, then 855 MHz at 100% with GS fence waits reaching 31 ms, followed by 1605 MHz. NVML reported
  no software power cap, thermal slowdown or hardware slowdown in that capture.
- Follow-up: the 60 Hz slot 1 replay without a window averaged 1354 MHz / 81% at 8x and 788 MHz / 46% at
  4x. The window loop now takes hardware VBlank directly when its period is valid, with separate SDL and clock
  hitch markers. Live at 8x still reproduces the post-load EE hitch and GS fence bursts (up to 34 ms waiting).
  The intermittent window delay still needs a capture that identifies the blocking call.
- VI timer delivery stayed within 1.29 ms of its deadline in the live run. The new `[ee:vi-late]` probe
  measures deadline-to-EE-dispatch and DMA drain durations. `ps2_runtime.lib` built with the probe and
  split host hitch report. The runner was relinked and cold started at 19:57. SDL polls pads on the pad
  worker only. PS4 input passed, but a 74 ms SDL stall still occurred and a zero-fence GS gap matched
  a late EE dispatch (11.11 ms, DMA drain 0.00 ms).
- Visible periodic shift: 60 fps camera zoom walk switched on/off while running (0 / double steps); fixed in
  overrides/sfexa_60fps.cpp, camera log clean, owner: "definitely better".
- Output (2026-11-14 evening): one Vulkan path, no knobs (notes/vk_output.md). SDL3 window, the GS frame straight to
  the swapchain on the shared device, FIFO, the GS latch wakes the window thread. Host pacer, lead and latch wait
  are gone. Slot 1 run: 60.0 fps, missed 0, 300 of 300 pictures shown per 5 s, DWM missed 0, present->screen 12.8 ms.
- Still open: GPU-bound bursts (fade-in after loads, heavy effects) at the driver's ~1.3-1.5 GHz; next task is GPU cost
  at 8x. Traps: [60fps:cross], [gs:slow], [run:latch], PS2X_60FPS_CAMLOG. NV low latency boost is always on.

# 60 fps cosmetics (2026-11-14)

Owner's list: cannon gauge blink, ice ring at 30, rock throws at 30, white charge bar.
- Cannon gauge / HUD: the whole field HUD update 0x2A7590 gated to the tick, its state half steps between ticks
  (overrides/sfexa_60fps.cpp `hudHalfStep`). Built; live check by the owner pending.
- Charge bar: GS overshoot (C = As 0xFF) now blended exactly on the native renderer (`PS2X_GSN_ASEXACT=0` = old).
  Bar matches paraLLEl; 186 replay latches closer to the reference, none worse; gate = baseline; GPU +0.3..0.4 ms in
  the heaviest effect window at S=8. Colour confirmed live by the owner.
- Charge bar flicker at double speed: the bar object was spawned every update but lived 2 ticks (3 / 2 stacked
  copies alternating). Its spawner 0x1CC800 now runs on ticks only (`kTickSpawners`); `[fxspawn]` (FX30 trap) lists
  other gated classes spawned between ticks. Built; live check by the owner pending.
- Rock throws: model roots placed by gated updates (0x190C70) half step between ticks at the model draw.
  Confirmed live by the owner.
- Ice ring = MFZ1, fixed by the model root half step. Confirmed live by the owner. (Class 0x3D96E0 is INVS, also
  drawn at tick time + 0.5 between ticks.)
- Dark spell trail (WHST ribbon): strip at tick time + 0.5 between ticks. Built; live check pending.
- Dying mobs: death timer speed was right, the fade stepped at 30; the fade is now drawn at + 0.5 between ticks.
  Built; live check pending.
- Dark ground rays = MDA1 / MDA3: pillars and streaks now emitted as at 60 Hz (copies half a tick apart). Confirmed
  live by the owner (run 042539). Gated root models also half step their skeletal pose (MGNM), kept.
- Location transitions: one lit frame after a load (first 0x1C update between ticks); the first update after a
  load is now a tick. Confirmed live by the owner (run 044133).
- Location fade-in / fade-out at 30 Hz: colour fade of the manager gp-0x6D08 (0x1E01F0, draw 0x1E03E0) stepped on
  ticks only; between ticks it is now evaluated at step + 0.5 (fadeUpdate60). Verified: trap of run 050024
  shows the fade alpha changing every update; the replay of its recording has fade-ins stepping 1, 3, 5, 7, 9
  instead of 1, 1, 5, 5, 9. Script tint gp-0x6AE4 (0x334E80) also half steps (screenTint60), not the transition.
- Black line on the dialog box top border next to the speech tail: the game's tail UV samples one black atlas column
  (0x1DDEA0 -> 0x1A8780, S 84/128); fixed by overrides/sfexa_dialog_tail.cpp (S 83/128), verified live.
- 16:9 side columns under 4:3 art (Toma dialog over the dome picture): native showed the last world frame there.
  Native side rules tested the scissor once, before the frame clear widened it, so the clear also counted as boot
  art (sidesFilled) and the 4:3 blanking never ran. Rules now test the live scissor as paraLLEl does; replay of
  rec_dialog2 matches paraLLEl (black sides). Confirmed live by the owner.
- Left: world object kind 0x54 (draw 0x282DC0) tick-only; one 0x27EBA0 model key; batch 0x3505B4 (caller 0x350108).
  Details: notes/log.md.

# Engine draw path mapped (2026-11-14)

Static map for an engine-level HLE (draw meshes / materials on the native renderer instead of VU1 programs + GS
packets): notes/engine_draw_map.md.
- Three draw interfaces: models through prebuilt per-part packets (0x1914B0), immediate vertex batches (0x12EBE0,
  ~200 effect / UI functions), raw GS state.
- Shaders = ~200 VU1 programs picked per material (0x3CF7B0 -> 0x12DE60).
- Measured with the opt-in counter (`PS2X_DRAWSTATS=1`):
  - model parts carry 10..70 times the GIF qwords of immediate batches;
  - only four shader indices draw models (codes 0x0, 0x10, 0x30, 0x10000).
- Next steps:
  1. done: per-frame counters;
  2. read the VU1 programs of those four families;
  3. prototype one model family on the native renderer.

# Movies on a host MPEG decoder (2026-11-13)

The Sofdec movies no longer go through IPU emulation. The eight libmpeg entry points CRI calls are served by FFmpeg in
`overrides/sfexa_movie_hle.cpp`. The stream still comes through CRI's vibuf and DMA ch.4, and the NoData callback
runs as guest code.

Results against the IPU path:
- every picture within 6 levels (mean 0.035);
- 0.8-0.9 ms per picture instead of 9.3 ms;
- the opening movie plays to its end, then the title screen and the attract FMV match the IPU run;
- same frame pacing.

`PS2X_MOVIE_HLE=0` = old IPU path; `PS2X_MOVIE_DUMP=<dir>` + `C:\sfexa\movie_tools\movie_cmp.py` = per-picture
compare. Not yet watched live by the owner with sound. Details: notes/log.md.

# Render at 8x in battles: depth moves and single-source blending (2026-11-13)

The battle window of the field stream costs 7.3 ms of GPU per present at 8x (4070 Ti SUPER), the heaviest recorded
scene ~8.8 ms: both well inside 16.7 ms. Two exact cuts, both bit-identical in host-resolution frames:
- When a sprite overwrites the target anyway, depth moves between frame targets that share one Z copy only the bands
  outside it (`PS2X_GSN_DEADDEPTH`): 0.52 -> 0.08 ms.
- Blend forms that do not need the shader's second output skip dual-source blending (`PS2X_GSN_SINGLESRC`): a small
  gain (0.03-0.12 ms).
The rest of the alpha and post-effect passes (51b world/characters, 73b glow, bb post sprites) is fill of the game's
overdraw at 64 samples per GS pixel: colour write ~45%, raster/depth ~45%, shader ~10-15%. Blending itself is free,
colour compression is not the problem, and AF only costs on the 1x lane. The one form that remains dual-source (alpha
written, 0.44 ms) cannot be single-source exactly. Live from slot 1: 0 long frames and every picture held 4
refreshes, once the pipeline cache is warm. A shader change used to leave the owner's first start cold
(~48 s of background compiles, stalls up to ~220 ms, 3/5 pairs in the first ~10 s): build.bat now runs
tools/windows/prewarm_pipelines.ps1, a hidden muted start of the new runner on private folders that fills the driver
cache and the pipeline cache file (which now also takes the background-compiled pipelines); the next start then
compiles for 0.26 s, max 9 ms (2026-11-14).
Crowded fight recorded live 2026-11-14 (rec_battle/gs_20261114_010750): the drop there was GPU time on T8H
effect textures whose cache entries had been marked dead and fell to the per-sample memory path; without dead
entries the peak is 8.0 ms instead of 10.9 per present at 8x (worst replay window 98 fps, was 66). Owner live check
of the same fight 2026-11-14: "excellent". A crowded fight could not be recorded unattended (navigation from the saves is too slow): retake when the owner can
drive one. The 5 missed presents the IOP session saw in one 5 s window were the control-folder screenshot (PNG
encode ~95 ms on the render thread): the encode now runs on a worker, 0 missed with shots. The 3/5-refresh pairs some
runs showed are not the GPU (frames are copied ~8 ms before the present): they come from where the present lands
against the compositor's pickup, which drifts. The present now goes a quarter refresh after the vblank before the
target (was half): 99.5-100% of pictures held 4 refreshes in a clean interleaved sweep (half: 82-99.5%). A residual
of pairs can return in a bad stretch; screen truth needs PresentMon as admin.
Details: notes/log.md.

# Vulkan swapchain output on the monitor's hardware vblank (2026-11-13)

The host frame goes out through our own Vulkan swapchain (FIFO + present_wait) instead of the GL window swap.
The 60 Hz grid is bound to the monitor's own vblank: a D3DKMT vblank-event thread, repeat events dropped, period
fitted from the stamps. Grid error is now 0.04-0.08 ms (was up to 0.5 ms with DWM stamps). With the monitor on, 900 of
900 pictures held exactly 4 refreshes at 240 Hz and there were 0 long frames; GL output on the same grid is clean too.
When there are no hardware events (monitor off: 0xC01E0006), it falls back to the compositor path (98-100%) and
retries every 100 ms. `PS2X_VK_PRESENT=0` = GL swap, `PS2X_HW_VBLANK=0` = compositor stamps. Not yet watched live by
the owner. Next: alpha and post-effect cost at 8x in crowded battles, without VRS. Details: notes/log.md.

# Frame grid on the display clock (2026-11-13)

The 60 Hz picture grid now uses the compositor's refresh period and vblank times (DWM) instead of SwapBuffers return
times, which never let it lock at 240 Hz. Hidden 60 s runs from slot 1 at S=8: every picture held exactly one 60 Hz
frame, 0 late tick frames after the load window, game speed 59.99 and 1800 VBlanks / 30 s (the grid origin is
phase-locked; re-picking it from every DWM stamp had cost ~0.5 fps). Host presents are
timed on the same grid: exactly 120 swaps/s at 240 Hz (was 155-178, driver-queue dependent). Not yet watched live by the owner. Details: notes/log.md.

# IOP and VBlank on the host clock (2026-11-13)

The IOP runs on a host thread of its own at host time (36.864 MHz from the steady clock). Recompiled IRX code is
not instrumented: no instruction count, threads run to their kernel calls and give way there when an interrupt is
due. VBlank comes from a host VI thread on the monitor swap grid; IOP
VBlank waits follow its phase. Host waits sleep on high-resolution OS timers (no spinning). EE calls into the IOP
take a lock and stay synchronous; IOP -> EE SIF commands are posted to the EE thread. `PS2X_VI_THREAD=0` = old
VBlank path; the IOP host clock is always on in the game. Clean runs from slot 1: 60 fps, 0 missed vsyncs after
the state-load window, audio 48000/s, 0 underruns. Not yet played live by the owner on this build. Details:
notes/native_iop_time.md, notes/log.md.

# GPU load at 8x: host-lane shader variant (2026-11-13)

Heavy field windows at S=8 (replay, GPU time per present): 11.2-11.9 ms -> 9.4-10.1 ms, lighter ones 9.6 -> 7.6 ms;
host frames bit-identical. The host-sample draws of the mirror (set=1) get their own pipeline variant
(`kVariantHostLane`, bit 16): no exact-lane / sub-sample-0 code, and textured draws whose texture is in the cache
as bilinear level 0 (`kVariantCacheTex`, bit 17) take one hardware tap. `PS2X_GSN_HOSTLANE=0` = old shaders.
VRS / coarse shading removed from the renderer (no quality cuts). Compute "other" split in the GPU timer:
texDecode / glow / depthMove / rest. Target ~11.7 ms live from ~15 ms: the live run is pending; next costs are
depthMove 0.55, DATE setup 0.43, glow 0.36 ms, the bb post pass ~1 ms.
- `PS2X_PCSX2_SCANOUT` renamed `PS2X_CIRCUIT_SCANOUT` (header sfexa_circuit_scanout.h); dead `PS2X_SHARP_SCANOUT`
  removed. Replay maps the old key of older streams.
- Patches re-exported; the build.bat chain on eb8688b reproduces the PS2Recomp tree file for file (GS frame
  fence, swap interval / area filter, glow.hlsl, msaa.hlsl and gs_replay_profiler.cpp were missing before).
- Open: softer in-game text reported by the owner (frames of this build match the previous one; window size is
  the main suspect, a fullscreen check is pending).
Details: notes/log.md (same date).

# Native sound, step 1 (2026-11-13)

The host voice mixer and a native libsd (ps2xIOP/src/audio) replace the disc's libsd IRX and the SPU2 register
model: SNDF, CRI ADX and sdrdrv import the native library. `PS2X_SOUND_NATIVE=0` = old path, `=shadow` = old path
plus a sample-by-sample comparison (0 differences over 150 s: boot, intro, title). Native cold start: intro and
title sound, state save / load checked unattended. Field: shadow 0 differences over 110 s (hub, dungeon, attacks);
the owner played ~13 min on the native path. The mixer follows the audio device (queue held at ~1700 frames, no
drops). Audit item 4 is done; sdrdrv, SNDF and CRI stay recompiled IRX code on the native libsd.
Older savestates keep the SPU2 path; native sound starts from a cold start.

# Host pad library, jumps inline (2026-11-12)

The game's five pad calls are answered on the EE side from the host pad (overrides/sfexa_pad_hle.cpp); the pad
and memory card IRX (sio2man, sio2d, Dbc_Manager, ds1o_d, mcman, mcserv) are not loaded any more, so the SIO2
register emulation is out of a run. `PS2X_PAD_HLE=0` = the recompiled IRX path (same pad bytes, checked).
J, JALR and JR through a register are inline in generated code like JAL (`jumpGuest`, `callGuestIndirect`,
`jumpGuestIndirect`). `ctx->pc` stores and resume entries stay by decision (savestates resume from them).
Runner 02:11: cold start, menu, card read, field, save / load checked unattended at 59.99 fps; the owner live
run is pending. Left: IOP slices under the four sound modules. Details: notes/log.md (same date).

# Direct calls in generated EE code (2026-11-12)

A JAL in generated code is an inline direct call (`PS2Runtime::callGuest`: rewritten-word compare, safe point,
call through the function table slot so overrides hold). 39868 sites regenerated, nothing else changed.
Runner 01:38: cold start, pad, field, save / load checked unattended; about 6 % less EE thread time in the field
A/B. The owner live run is pending. `[ee:dormant-at-0]` log spam for thread -1 removed.
Details: notes/native_ee.md ("Direct calls"), notes/log.md. Left: pc stores / resume entries, tail jumps.

# IOP interpreter out of the steady state (2026-11-11)

All ten disc IRX (sound, pad, memory card) run recompiled; the R3000A interpreter executes 0 instructions on a
cold start and after a state load (`[IOP:interp]` lines report any that still run). Pad input, options data on
a fresh card, savestates and field fps checked in unattended runs; the owner live run is pending.
Left: SIO2 register emulation and IOP slices under the recompiled modules (HLE dbcman / mcserv next), then
direct calls in generated EE code. Details: notes/log.md (same date), notes/native_audit.md.

# Native EE threads (2026-11-11)

Every EE guest thread and handler invocation now keeps its own host stack (on Win32 fibers) in
the normal build: blocking kernel calls, thread switches and RPC invocations park in place instead of unwinding.
- Field after the owner's slot 1 (copy): 60 fps, 0 unwinds, 0 transfers, 190 scheduler dispatches per second
  (handlers only). Old dispatcher in the same exe: 115 unwinds, 300 transfers, 1660 dispatches per second.
- Savestates work in this mode (save, load, old states, states made here loaded by the old dispatcher).
- Cold start passes the intro. Not checked: a long play session, movies, battle; the owner's run decides.
- `PS2X_EE_FIBERS=0` = old dispatcher; rollback exe `ps2EntryRunner.pre-native-ee.exe`.
- Packaged: patches/sfexa-native-ee.patch (export_native_ee_patch.py), applied last by build.bat / build_runner.sh.

Runner built 21:13 (includes the GS session's async pipeline change), not launched by the owner yet.
Details: notes/native_ee.md, notes/log.md. What is still software against the target native model, with an order
of work (IOP interpreter for pad / card modules first): notes/native_audit.md. Left for the EE: direct calls in generated code (recompiler emitter,
full regenerate), completion waits (CD / MPEG) in place, a fiber backend for Linux.

# Hub at S=8: glow back to shader-path cost on the hardware (2026-11-11)

The S=8 hub slowdown came from the hardware glow (73b), which cost more than the old shader path:
- The glow now runs as two stencil-masked draws (sample 0 GS-exact, the rest on the texture unit): 3.24 -> 2.22 ms.
- DATE setups after alpha writes are redone only over the written rectangles: 1.07 -> 0.48 ms per present.
- Glow + setups: 2.73 ms on the hardware vs 2.76 ms on the shader path.
- Gates 127/159 @1.7892% at S=1/8.

Runner built, not launched. Next: the 16:9 settings report. Check the launcher's settings writer, which shares
ps2EntryRunner.settings.ini with the in-game menu.

# Shader ROP at zero, hardware MSAA (2026-11-08)

Feedback (the glow) now draws on the hardware too: 0 shader-ROP primitives on the stream; the hardware PS skips the
depth export when unused (S=8 -1 ms). C = Ad with Ad > 128 is blended exactly, so gates are back to 127/159
@1.7892% at S=1/8. New hardware MSAA (PS2X_GSN_MSAA, menu "MSAA (resolution x1-x2)") at S <= 2: S=1 4x costs
+1.6 ms GPU. Open: the seams the owner sees at 1x (need a screenshot); D3D12/D3D11 RHI. Runner built, not launched.

# Shader ROP down to feedback (2026-11-08)

AA1, AA1 lines, the partial alpha mask and C = Ad blending now draw on the hardware by default. Each has a
PS2X_GSN_HW*=0 switch to turn it off. Shader-ROP primitives to latch 7900: 238k -> 23.9k, all feedback (73b).
Gates are 126/159 @1.7881% at S=1/8 (was 127): one frame left the budget, an accepted small accuracy loss.
S=8 GPU: 19.25 -> 18.57 ms per present. Feedback on the hardware (PS2X_GSN_HWFB=1) is still 1.5 ms slower
(fill-bound) and stays opt-in. Runner built, not launched.

# Partial depth stores, memory textures in the cache (2026-11-08)

Guest copies of the elided 16:9 Z now store only the copied rectangles: S=8 heavy window 15.98 -> 14.92 ms GPU.
T8 / T8H memory textures (51b / 71b) now use the texture cache, validated by write clocks: a small gain
(1.01 -> 0.92 ms; these draws are fill-bound). Gates are 127/159 @1.7839% at S=1/2/4/8. Runner built, not
launched. Open: the D3D12 / D3D11 RHI backends.

# Native renderer audit gaps 3-7 (2026-11-08)

The native renderer is now the runtime default (PS2X_GS_BACKEND=parallel for paraLLEl-GS). Changes:
- texture cache for T8 + CLUT textures (gap 3);
- pipeline cache file and prewarm next to the exe (gap 4);
- no GPU waits on present / FINISH (gap 5);
- D32 depth move instead of store + load for frame targets sharing a Z (gap 6).

Gates are 127/159 @1.7839% at S=1/2/4/8. The S=8 replay worst window is 63.9 fps, with the heavy window at
14.5 ms GPU (16.0 before gap 3). Runner built, not launched. Open: D3D12/D3D11 RHI backends; the guest-copy
depth stores (16:9 elision); memory textures in the cache.

# Hardware ROP fixed at x2..x8 (2026-11-07)

The hardware ROP kept sample 0 GS-exact only at 1x; at 2x and up render-target textures drifted (S=2 4/33 frames
in budget). Fixed in draw.hlsl: S=1 and S=2 full gates now 127/159 (1.78%), S=3 34/34 to latch 1650, S=8 63 fps
worst window (shader ROP 60.7 in the same build). Runner built, not launched. Details: notes/native_hw_renderer.md.

# Native resolution x1..x8 (2026-11-07)

The menu's Resolution now offers every integer scale x1..x8, switched live (was x1/x2/x4/x8). S=1 gate unchanged
(127/159); S=3 on the shader ROP matches S=2 exactly. Hardware ROP at S>1 has a sample-0 exactness bug found on the
way (pre-existing, being fixed in the HW ROP session). Speed with HW ROP: 3x 106, 5x 108, 7x 79, 8x 58 fps worst
window. Runner built, not launched. Details: notes/log.md.

# Hardware ROP in the native renderer (2026-11-07)

The native renderer now draws ~95% of primitives with fixed-function depth (D32S8) and dual-source blending, DATE
on the stencil; the ROV shader ROP is left for AA1, C = Ad and a few rare states. Offline: S=8 65 fps worst window
(shader ROP 62), S=1 gate 127/159, worst 1.78% (baseline 129/159, 1.76%; the rest is low-alpha blend rounding).
On by default in run_current.bat (PS2X_GSN_HWROP=0 = old path). Runner built; live check by the owner pending.
Details: notes/native_hw_renderer.md "Hardware ROP".

# Graphics options in the host menu (2026-11-07)

Added to the R1+Select menu: Native resolution 1x-8x (S; turns render targets on), Anisotropic filtering
off/4x/8x/16x (live; ~5 fps at S=8 in the heaviest window, free at S=1), Post anti-aliasing off/FXAA/SMAA 1x
(live, any backend, < 0.2 ms per frame offline), Aspect 4:3 / 16:9 (after restart). MSAA is not offered: the
native renderer has no hardware attachments, and native resolution S already supersamples. Runner built, patches
re-exported; live check by the owner pending. Details: notes/log.md, notes/native_hw_renderer.md.

# In-game settings menu (2026-11-07)

R1+Select (or F1 / E+Tab) opens a host menu over the picture: anti_blur and audio mute apply at once; renderer scale
S, output scale, XCLUT, GPU present and 60 fps are saved and marked "after restart"; Reset to defaults, Close, Quit.
The game gets a released pad while it is open (it is not paused). Choices persist in
`out/build-clang/ps2xRuntime/ps2EntryRunner.settings.ini`, which overrides the env knobs it holds (delete a line or
use Reset to go back to the env value). Patch: patches/sfexa-host-menu.patch. Runner built 15:09, live check by the
owner pending. Details: notes/log.md.

# Native renderer performance and the render-target decision (2026-11-05)

Replay-only work on the memory-buffer renderer (CLUT cache, CPU CLUTs, deferred uploads read from the payload,
barrier fixes): native GPU load is now ~15% under paraLLEl-GS and both hold 60 fps in every 60-latch window of
the 7900-latch stream, but the hub is ~10% slower on CPU in native (97-102 vs 107-114 fps worst window), and the
design cannot scale resolution (per-pixel cost = whole GS pipeline). Owner chose the render-target model
(host color/depth targets at a scale, texture cache, generic wide-surface 16:9). Not launched, not committed.
Details: notes/native_hw_renderer.md "Phase 3 — performance work".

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

# Native renderer phase 3 (2026-11-04)

Runtime switch built: `PS2X_GS_BACKEND=native` (launcher `tools/windows/run_native.bat`) puts the native renderer
in the live runner; paraLLEl-GS stays the default. The native path now has the same 16:9 side expansion (port of
the paraLLEl command policy on the shared sfexa_side_*.h rules, private wide surfaces in an 8 MiB device memory)
and the same scanout policy (anti_blur, PS2X_PCSX2_SCANOUT circuit plan). Replay tool and runner built 22:34.
Verified on a fresh cold-boot stream (2026-11-05): one port bug fixed (restore rule must see PRMODE attributes in
PRIM, as paraLLEl does), side columns byte-exact; remaining center deltas are paraLLEl's own wide-surface
imprecision (the native wide frame is closer to paraLLEl's canonical guest frame than paraLLEl's wide frame is).
Runner rebuilt. Next: cold boot via run_native.bat; then a generic wide-surface 16:9 model, checked against the port.

# Native renderer phase 2 (2026-11-04)

Own Vulkan GS renderer (raw Vulkan 1.3 + volk/VMA, HLSL SM 5.0 via official DXC to SPIR-V) runs in the replay
tool: `gs_workload_replay --native` compares it with paraLLEl-GS at 1x (notes/native_hw_renderer.md, Phase 2).
Added AA1 (lines and triangles), fixed the UV soft-floor margin (1/256), set the error budget (tolerance 4,
0.5% of displayed pixels). Full cold-boot corpus (127,845 latches, every 100th compared): 1277 of 1279 within
budget once the reference is flushed per record around the screen-tilt afterimage (paraLLEl's feedback caching
depends on its render-pass boundaries); 103500/103600 at 0.502/0.505% from interpolation precision, accepted.
Corpus and dumps deleted. Code in patches/sfexa-gs-workload.patch, not committed. Next: owner review of the
phase boundary, then phase 3 (renderer in the live runtime).

# Native renderer phase 1 (2026-11-04)

GS workload recorder (PS2X_GS_RECORD, zstd .gwl.zst, ~1 GB/min) and offline replay tool gs_workload_replay are in
patches/sfexa-gs-workload.patch. A whole cold-boot stream replayed through paraLLEl-GS with 26342/26342 frame
hashes matching. Test streams deleted. Next: owner review of the phase boundary, then phase 2 (own Vulkan renderer).

# Fractional triangle coverage

The native sample-grid bounding-box rejection in GSInterface dropped fractional world triangles before host rasterization. The staged bridge retains conservatively clipped coverage above 1x. Captured draw replay closes dark facial gaps at 8x and matches the baseline byte for byte at 1x. Candidate built separately. Cold start, live 8x GPU load, and scene-wide acceptance remain pending.

# Artifact source isolation

Single-capture first draw frame at3x: eye/mouth defect persists when reduced glow or palette mask is independently omitted. Separate replay diagnostic only. Compare actual primitive/texel contributors next. Phase experiment still uninstalled. Active objective remains open.

# Framebuffer sampling phase experiment

Same-position native samples show error grows in framebuffer copy. General source-scale texel-center conversion improves face ROI but worsens whole-frame comparison, particularly HUD bands. Uninstalled experiment. No emulator as reference, no scene/character-specific workarounds.

# Retained framebuffer snapshots

Snapshot validity retained per color target. Character8x partial-copy volume reduced 83%, all captured outputs exact in tested1x/3x/8x and R2 at3x. Warm offline raster improvement about4%, map copies unchanged. Runtime GPU load and visual artifacts still open.

# Reduced-glow sampling follow-up

Offline host glow preserves native-grid composite and UV rules. Legacy delta RGB MAE0.195 at1x and1.190 at3x. Character and R2 map valid frame1 at3x remain exact when expanded512/655 compute writes are omitted. Production fallback/transition safety, whole GPU load and character artifact acceptance remain open.

# Reduced-glow offline probe

Host FBP956 composite proved independent of expanded512/655 compute writes for valid character frame1 at3x. Host glow differs from old glow, RGB MAE1.74, max168. Opt-in offline only. Validate image/transition and canonical dependencies before production removal.

# Dependency tracing in progress

- Live candidate_date_batch PID27412 remains open at last CIM. Pending owner-close request for offline route test; do not close game or run competing GPU replay.
- Diagnostic source-route + local-transfer logging built separately (candidate_dependency_trace); not launched. CPU GIF audit11153packets complete:49CPUuploads, no VRAM->VRAM commands. Image copies here are draw passes. Split IMAGE/interleaved-path regression passes.
- Owner corrects measured71–72% GPU/~151W to8x, NOT1x. Native-load measurement unverified. Triple original/expanded compute + expanded hardware processing confirmed. Need replace native framebuffer texture dependencies before removal. Character artifacts unresolved.

# Active test: DATE batching

Cold launched candidate_date_batch F46833BD... PID27412 through run_current.bat, no savestate. Await stationary1x field for native GPU measurement then8x. All-character artifacts remain explicit active work; no visual fix claimed.

# Latest: DATE batching candidate ready

- Separate candidate_date_batch F46833BD... built. General idempotent constant-alpha DATE mask batching reduces captured character copies1539->225,draws2011->697. Images byte-exact1x/3x/8x and map3x; mask/AFAIL/depth GPU tests256cases PASS1x/8x. Host-raster8x tag1.520->1.159ms/iteration, not whole-frame GPU claim.
- Not yet cold tested. No character artifact fix claimed. AF quality/MSAA/native GPUload remain pending. FullSTQ hypothesis not integrated; emulator screenshot194956.png is desired visual target.

# Current renderer investigation — game closed by owner

- New captured scene generated/character_face_ready at19:36, screenshot verifies face-front live. GS end pose differs; NPC face usable. Owner closed PID22416 for offline tests. No new runner launched.
- Native-shadow omission breaks textures; native alpha-mask fallback does not fix face. Character artifacts remain unresolved.
- Repeat-body third frame corrupts textures even native reference; exclude from accuracy acceptance. Valid frame1 native HW1 RGB MAE0.65185,max39.
- Snapshot dirty-bounds/channel dependency improvement: images byte-exact across character/map captures, only0.15% copy-pixel reduction in character scene. GPU256 mask/AFAIL/depth cases PASS1x/8x. Not installed/cold-tested; not a GPU-load solution.
- Existing pending: actual native GPU-load diagnosis, all-character artifacts, AF visible quality, MSAA implementation. Previous swap-interval experiment rejected and reverted. See newest log.md.

# Rejected latest experiment

Owner reports WORSE smoothness with present60 candidate PID11836. Rejected; interval changes reverted in staging source. Restored map_contour35516626 candidate cold launched PID22416 via run_current.bat, logs run_manual_20261103_193223. Actual live host76-90, not intended60; no GPU-load fix claimed. Character artifacts remain unresolved.

# Latest: renderer accuracy and GPU load (2026-11-03)

- All-character face/hair artifacts unresolved. Depth-rounding experiment inconclusive and reverted; backup generated/depth_rounding_experiment. Captured pose occludes face; need suitable scene before acceptance.
- AF applied levels logged but visible-quality issue unresolved. MSAA2/4/8 pending.
- Separate presentation-cadence candidate C65865EA... cold launched PID11836 through run_current.bat, no savestate. Intended interval4 on240Hz to reduce repeated fullscreen presents240->60; actual cadence/load not yet verified. Native compute compatibility still active alongside host raster.
- Existing map/performance/contour improvement retained; character artifacts not claimed fixed. Owner closes game.

# Current state (resume point)

## Latest pending test � map performance / palettized contours / AF
- Owner confirms seams fixed, rejects remaining performance and blocky outlines; R2 slideshow. AF menu changes but texture sharpness complaint unresolved.
- Ready candidate generated/native_hw_candidate_map_contour/ps2EntryRunner.exe SHA25635516626...; cold launched after owner-close confirmation, PID29204, logs run_manual_20261103_170203; not yet accepted. Use run_current.bat from beginning, no savestate. Offline GPU tests now finished.
- Snapshot channel/tile validity + safe batching reduce captured R2 stream252103 copies to46,253001 draws to3267, RGBA exact before separate contour change. Scissor per-primitive nodes replaced with contiguous indexed batches; frames byte-exact. Actual FPS not yet checked.
- PSMT8H framebuffer alpha-mask effect now uses host high-res alpha + immutable GPU CLUT snapshot (CPSMCT32 only); native1x change MAE0.00031981,max2. GPU all256 palette indices x4CSA exact;256 mask/AFAIL/depth cases exact1x/8x; frozen RGB accuracy unchanged. Owner high-res outline check pending.
- AF not declared fixed. Replay levels differ; actual sampler16 confirmed offline, little close-floor improvement. New live unbuffered sampler/effective-level and actual hardware/fallback logging will distinguish UI setting from applied render path. Ask owner to select16 for next live test. See newest log.md for evidence and limitations.

## Newest candidate � scissor fix, awaiting owner validation
- 2026-11-03: candidate generated/native_hw_candidate_scissorfix/ps2EntryRunner.exe SHA25616A81613... cold launched PID24676 after owner closed previous window. Through run_current.bat, no savestate. Not accepted yet.
- Read-only live screenshot reproduced black hub seams. Captured generated/seam_scene_capture. Actual GS SCISSOR now passed per primitive through staged GSInterface/GSRenderer bridge; world>1x no longer clips to native tight primitive BB. Captured1x unchanged byte-for-byte;3x before/after previews remove reproduced wall/pillar cracks, selected portrait unchanged. Scissor/native/UI invariants pass.
- Hardware frame counter uses GS-draw activity epochs instead of unavailable CPU pixel hash; repeated presentation does not inflate count. Four-frame replay1,2,3,4. Copy-only/movie scenes not independently validated. Field live FPS still requires check.
- Window-minimum race and native filter preservation fixes retained. Prior frontcopy and presentationfix builds were rejected; they are diagnostic artifacts, not accepted runtime. See newest log.md sections.

## Latest renderer work � 2026-11-03, owner rejected frontcopy candidate
- native_hw_candidate_frontcopy (192177A4...) cold launched PID15208 via bat, logs run_manual_20261103_144627. Host scanout now actually scales1..8, but owner reports severe seams, missing native filtering and window growth. NOT ACCEPTED; do not promote.
- Front-copy plumbing and Vulkan SAMPLED usage fix are in staged sources. Offline1/4/8x and stable RGB/frozen-core tests passed, but only captured scene coverage. See newest notes/log.md entry; do not equate dimensions with visual correctness.
- Follow-up in progress: derive frontend minimum scale from retained frame dimensions (global presentedScale raced retained high-res frame; live window grew5177x2912); preserve game's GS filter policy; menu bilinear becomes output-only. Build generated/build_hw_presentationfix.cmd, candidate generated/native_hw_candidate_presentationfix. No cold validation yet. User closes window; no savestate.
- Seams still require real scene comparison; no screenshot obtained because runtime window absent from returned desktop inventory. Previous frozen scene insufficient. Do not claim seam fix.


## Owner's launch rule (2026-11-02)
- Always launch the original runtime through run_current.bat from the beginning. Never set PS2X_STATE_LOAD or load a savestate without an explicit separate request. Owner repeated this requirement after today's regressions.
- run_current.bat clears inherited PS2X_STATE_LOAD. Original pre-resolution backup is retained (SHA256 C1C0689A71C7FF7CD43C26968AB0CCB4B75F0E740112FD68D2950580A116920F); menu-enabled normal boot was restored afterward. Host-hardware work below has not replaced the owner runtime.
- Do not claim GPU regression resolved: owner reports it remains. Automatic early state loads caused unresolved pseudo-LBNs today; normal boot must be checked before drawing conclusions.


## Active work (2026-11-02, internal resolution — not accepted yet)
- 2026-11-03 owner explicitly requested intermediate build launch. Candidate SHA41C78D... launched normally through run_current.bat with explicit exe argument andPS2X_HOST_HW=1, no savestate. First launch exited before logs due candidate DLL search; bat optional-candidate path now prepends accepted runner directory to process PATH. Second processPID26056 verified alive at10:24; logs C:/sfexa/run_manual_20261103_102444.{log,err}. Startup shows compatibility fallback for unsupported framebuffer formats and recovery after clear. This proves startup/liveness only; menu/field rendering/transitions/performance not accepted. Owner closes window. Accepted exe unchanged.

- 2026-11-03 AF menu candidate:3 rows(scale/aspect/AF), AF Off->4->8->16, active-low R1+Select and gameplay-input swallowing preserved. Runtime overlay labels AF as Hardware and indicates active hardware mode. Backend initializes/updates renderer with requestedAnisotropy independently of scale. Candidate recompiles ps2_pad and ps2_runtime with same staged header as backend, avoiding mixed2/3-row input code. Shared graphics_menu_rows.py used by staging and installer; installer menu upgrades verified idempotent on an isolated source copy, not run against owner checkout.
- Added presentedScale distinct from requested/applied settings: optional hardware backend records actual host scanout scale or1 for native compatibility fallback; staged frontend uses it for native presentation minimum. This path is compiled, not cold-game validated. AF sampler behavior itself was previously GPU-tested; new input/menu wiring passes unit test, UI appearance and actual game AF interaction remain unverified.
- Latest candidate generated/native_hw_candidate/ps2EntryRunner.exe SHA25641C78DC7C0F879CEAB6BE1B2E813187BD10348F4BFC9BD3598BB6B88B0D9E812. Build compiles staged renderer/backend/runtime/pad/context plus interop and links separately. af_menu_verification.json. Active sources/exe/launcher unchanged. Software/Hardware/accurate mode selector still pending; do not claim complete menu or in-game acceptance.

- 2026-11-03 staged runtime integration candidate built/linked: generated/native_hw_candidate/ps2EntryRunner.exe SHA25663A808E1FA4DD4F9995DE89B6BB822C6C3E4B5450CB31829ACC42E8EA2931C62. runtime_bridge.hpp adds device-scoped weak registry and RAII Connection owned by backend; backend mutex remains GS serialization boundary. Vendor callbacks consume real GPU textures and forward VRAM damage through this bridge. Optional candidate-only PS2X_HOST_HW=1 attaches renderer, uses requested scale with AF0; compatibility GS stays native1x, hardware scanout goes through staged GPU interop. Existing startup default and owner sources/exe/launcher unchanged.
- stage_hw_runtime.py/build_hw_runtime_candidate.py compile exact-flags staged vendor/backend copies, including C++20 for vendor hook TU (originalC++14 cannot compile core span/bit_cast). Link uses staged interop/runtime/context/bridge objects before archives. Checks active interop/runtime preimages and object freshness to avoid stale replacements. Existing raylib/SDL duplicate-symbol warnings remain. No full patch regeneration or install.
- Actual candidate GS renderer object replay via --hw-runtime-bridge matches frozen core all pixels1x/8x, without DirectReplay callbacks (hw_runtime_replay/equivalence.json). Backend constructor/settings/GL frontend and complete exe cold boot are not tested by replay. Candidate is not installed: renderer/AF menu, Software/Hardware migration,4:3 wiring, partial seeding/feedback and actual game transitions/performance remain open. AF currently0 in optional runtime branch; do not claim full feature completion.

- 2026-11-03 target dimensions explicit: Renderer::configureTargets(width,height), validates dimensions/device limit, retires cached color/depth entries on changes, retains shader/white/samplers/device. New State uses requested dimensions; scanout checks actual per-target FBW rather than hardcoded11. Default684x416 unchanged. Core now accommodates512x416 storage as well, but real4:3 camera/menu integration is not validated.
- GPU fixture passes512->684->512 at1x/8x on same Renderer, all current framebuffer RGBA pixels/depth-order probes exact; keeps prior image handles across resizes. After final reset, GPU copies one control pixel from each old output and verifies red. Existing real capture remains exact1/4/8x. dimensions_equivalence.json and hw_dimensions_final_{1x,8x}.out. No game launch/runtime replacement.

- 2026-11-03 instance-owned renderer core extracted: native_hw/renderer.hpp owns State per Renderer, explicit configure(scale,AF), render/write notifications, reset and present with explicit resolved framebuffer ID and OutputLayout. No diagnostic getenv/file export/readback/device wait in core. direct_replay.hpp is now only offline settings/injection/export adapter. Uses existing Granite abstraction; this is not the proposed Granite removal.
- Direct API test (no SFEXA_HW_DIRECT_OUTPUT) passes1x/8x, both mixed-order inputs, transfer-src and sampled output layouts, reset with retained image handle. Fixed extraction error caught by test: host FBP512 cannot fit console9-bit DISPFB; keep original registers and pass resolved host ID separately. Renderer/Device feature and presentation-device checks added. Real replay images exact1/4/8x; scale/AF sequences, write recovery and unsupported fallback exact (renderer_core_equivalence.json). Retained handle metadata checked after reset; GPU pixel sampling after reset not tested.
- Production integration remains pending: controller/backend ownership, host target/VRAM coherence and seeding, menu wiring/Software migration, actual presentation and cold-start/location-transition/total-frame checks. Owner runtime unchanged. Core accepts explicit target dimensions; connecting real4:3 camera/geometry/scanout policy remains part of integration work.

- 2026-11-03 PABE supported on host GPU: each blended primitive completes disjoint alpha<128 (blend bypass) and alpha>=128 (normal blend) subsets in primitive order. Alpha-fail write subsets compose with each; low-alpha draw disables blend and clears source-product preprocessing. No new framebuffer-copy requirement. Other unsupported blend equations still decline.
- Expanded alpha-fail GPU matrix:4 variants (opaque, source-alpha additive, source-alpha additive+PABE, destination-alpha additive) x8 comparisons x4 fail policies, alpha64/128/192; verify every RGBA pixel before/after depth probe.128 configurations per scale pass1x/8x; capture unchanged1/4/8x. Unsupported-state injector now uses dithering because PABE is supported; compute fallback/frame recovery still exact. pabe_equivalence.json and hw_pabe_alpha_{1x,8x}.out. Textured and further combined PABE/DATE cases need broader coverage; not game-validated or installed.

- 2026-11-03 alpha-fail policies implemented: GS KEEP plus FB_ONLY/ZB_ONLY/RGB_ONLY now render through host color/depth masks. ATE-enabled non-KEEP primitives finish disjoint passed/failed alpha subsets before the next primitive; fragment push flag inverts the alpha predicate for the failed subset. Ordinary KEEP/ATE-disabled path unchanged; no unconditional framebuffer copies added. Other unsupported states still decline.
- test_alpha_fail.hpp exercises actual compiler/shader/recorder on GPU:8 comparisons x4 policies, alpha64/128/192, checking every RGBA pixel before and after a depth-probe primitive. Passes1x/8x; existing frozen/live image equality1/4/8x and unsupported scanout fallback unchanged. Evidence alpha_fail_equivalence.json, hw_alpha_fail_{1x,8x}.out. This expands state coverage; no new single-scene accuracy gain or game acceptance claimed. Owner runtime unchanged.

- 2026-11-03 ordered mixed-target scheduling implemented in replay core. Preserves host primitive order, splits on complete instance changes, remaps local instance indices. Independent original-resolution commands interleaved with host mirror commands do not break batches; skipped writes sharing a pending/cached ZBP flush and invalidate depth. First naive run splitter produced9524 passes and was rejected; final real capture remains5 passes/10415 host primitives with unchanged image.
- New actual-GPU fixture test_ordered_targets.hpp verifies512->655->512->655->512 with shared Z at1x/8x: later green/blue draws fail, all pixels red/black. Regrouped input witness yields red/green as expected, proving test sensitivity to order. Direct replay/frozen equality1/4/8x; real-write recovery1/8x and unsupported-state fallback/recovery1/8x pass (ordered_equivalence.json). Still offline, production controller and broader real scenes unverified.

- 2026-11-03 device integration: removed DeviceFactory manipulation behind Granite's bookkeeping. Staged vendor feature-selection patch enables supported dualSrcBlend through normal selection, keeping VkDevice and Context/Device feature records consistent. build_hw_context.py compiles an exact-flags replacement context.obj; trial and replay link it before archive extraction. Feature assertion and all14 exhaustive blend configurations pass, actual replay image unchanged. Patch apply --check passes against parallel_gs-src root. No vendor source/runtime/exe installed. Legacy external-instance required-feature API was tested then rejected: it reports only Vulkan1.1 and loses required modern features in this Granite version.
- Granite removal was discussed as an architectural option, not authorized as a new rewrite. Current work continues on this renderer. Full-range32-bit integer depth fidelity remains open; D32 float cannot preserve every adjacent value at large Z. Mixed-buffer ordered replay is now implemented and tested as recorded above; partial seeding and production integration remain open.

- 2026-11-03 STQ precision: CPU geometry compiler now normalizes uniform negative Q and quantizes Q/ST mantissas to the reference interpolator input policy before host GPU interpolation; sprite Q stays constant. Invalid nonfinite/mixed-sign input declines. Reference policy is itself an approximation of GS hardware, so agreement is with paraLLEl-GS, not physical-PS2 proof. No added samples/readbacks. Latest single-scene RGB MAE0.128317589,RMSE0.463626755,exact81.0511%,max59,>4:12,>16:8. Report stq_precision_final.json.
- STQ live/offline consistency: byte-exact1/4/8x; live frame-boundary scale1->8->4->1 and AF Off->4->8->16->Off agree with independent frozen outputs (stq_equivalence.json). These are offline replay settings, not production menu acceptance. Remaining large outliers and production integration still open. Owner runtime unchanged.

- 2026-11-03 depth accuracy: replaced generic floating D32 with matching host UNORM attachments for GS Z24(D24_UNORM_S8_UINT) and Z16/Z16S(D16_UNORM); Z32 still D32 and cannot represent every32-bit integer. Capability checked before allocation; unavailable format declines rather than silently using another precision. Real depth target handles quantization with early-depth eligibility; rejected experimental gl_FragDepth rounding due late-test cost. Format-specific cache identity and recovery checks pass.
- Latest single-scene precision supersedes prior blend-only report: RGB MAE0.145411606,RMSE0.490994684,exact78.4030%,max59,>4:41,>16:9,>32:8,>64:0. Before depth correction max81,>16:46. Direct replay/frozen image agreement verified1/4/8x; external-write recovery after full clear verified1/8x (unorm_depth_equivalence.json). Normal cold boot still not performed: owner runtime unchanged. Remaining nine large-error pixels cluster in late overlay/alpha-mask geometry; trace_hw_capture_pixel.py exports candidate geometry/state, not authoritative GPU pixel history.

- 2026-11-03 accuracy progress: additive/reverse-subtractive GS equations now quantize the signed source product in fragment shader, retaining fixed-function destination blending (no extra snapshots/copies). Supports source alpha and FIX through255 for these equations; destination-alpha path remains separate. Full GPU test covers65536 source/alpha pairs for each sign and coefficient source or FIX0/1/127/128/129/255, all RGB exact against integer arithmetic. Test: SFEXA_HW_TRIAL_VALIDATE_BLEND=1 native_hw_trial.exe frame_v2.bin 1 unused.rgba.
- Current single-scene RGB precision: MAE0.1495421915/255,RMSE0.6028831551,exact78.3643%,99th pixel max-error2; >4 count122,>16 count46,>32 count25,>64 count2,max81. Prior AA baseline: MAE0.318874,exact69.4697%,max78.34614 pixels improve and245 worsen by summed RGB error; rare existing large outliers remain. Reports generated/native_hw_trial/integer_blend_{precision,analysis}.json. New direct GPU-texture replay is byte-exact to frozen trial at1/4/8x, unsupported scanout still byte-exact to reference compute (hw_direct_replay/integer_blend_equivalence.json). No active runtime replacement or cold boot in this batch.

- GPU presentation fix staged, not installed: patches/sfexa-gs-interop.patch and gs_interop_fix.py preserve exact preimage and support explicit --install. A/B test isolates Win32 CloseHandle-before-GetError causing GL1285; checking GL import before closing fixes it. Raw image/buffer imports work, ruling out basic capability/size. Separate GS alpha issue proven: alpha0 samples black,alpha128 halves RGB with frontend blending; texture-local GL alpha swizzleONE makes presentation opaque without touching GS memory or global blending state.
- Production-context boundary is now staged: interop creates a hidden shared producer context on the main GL thread, binds/restores it on the GS producer thread, serializes production, and protects frame slots. A bounded pool reuses only unowned slots; a retained first image survives six changing 8x frames. Runtime shutdown releases the frontend frame before backend/context destruction. Automatic-context 8x test passes without GL/Granite errors (generated/gs_interop_owned_context_8x.out).
- Separate candidate successfully compiled with original project flags and linked: generated/gs_interop_candidate/ps2EntryRunner.exe, SHA256 8BAF745C2451E048BE34A46092DD0660FE4920AE399CABD61BB9E28338F6A215. Two staged objects override archive members. Existing raylib/Windows/SDL duplicate-symbol linker warnings remain. No active source/exe/launcher replacement in this batch.
- Captured game images passed full RGBA byte equality through actual GSGLInterop from a producer thread without an initial GL context at684x416 and5472x3328. Evidence generated/gs_interop_capture_{1x,8x}.{out,err}. Diagnostic upload/readback verifies transport only; it is not a live game or full-frame performance benchmark. Candidate cold boot and actual frontend integration remain untested.
- Owner-requested native hardware architecture audit: corrected prior implication that retaining console commands violates recompilation (display-list interpretation and HLE are compatible). Current GS XY hook is later/more quantized than matrix input. Principal gaps remain diagnostic compute duplication, production integration/coherence, and default CPU readback/GL reupload. No game-engine rewrite is required.
- Frontend cost confirmed in runtime source: default copy_image_to_buffer -> map/assign -> CPU alpha loop -> GL upload,72,843,264bytes at8x. Staged interop fix addresses GPU import/context/opacity; default active path remains unchanged. Full GPU/frame accounting not completed;4.29ms is raster scope only.
- Goal: reduce high-resolution GPU cost with ordinary host hardware rasterization. Required: live1x..8x, native-grid UI/portraits/text,4:3/16:9,AF Off/4/8/16,Software/Hardware selection; retain paraLLEl-GS as accurate reference/compatibility. Menu chord R1+SELECT (E+Tab). No commits or state loads.
- Owner's current executable has NOT been replaced by the host renderer. Existing menu-enabled normal boot remains separate from all offline experiments. No whole-game performance improvement claimed.
- Architecture: original host Vulkan draws, real color/depth targets, independent shaders. Reuse paraLLEl command parsing/texture preparation; no PCSX2 code copied. This is a GS-command hardware backend, not direct game-level material/geometry submission yet.
- Native modules: draw_list.hpp compiles borrowed PassView arrays; live_pass.hpp retains actual GPU images AND original views; command_recorder.hpp records into caller-owned targets without submit/wait/readback. Offline loader stays in trial.cpp. device_features.hpp validates supported dual-source blending tracked by Granite; build_hw_context.py stages the normal feature-selection change without installing vendor sources.
- Offline adapter now calls instance-owned renderer.hpp. Direct offline hook: build_gs_detail_replay.py --hw-direct compiles generated GSRenderer/player copies. Actual uploaded texture views consumed after bind_textures, original bindings restored afterward. Compute still runs alongside the hardware sidecar at1x; this is not total replacement or full-game timing. Original ordinary GS output checked unchanged.
- Precision latest: AA-line coverage now implemented (triangular minor-axis coverage, separate source blend coefficient vs stored GS alpha). Full1x RGB MAE0.318873941/255,RMSE1.019526864,exact69.4697%;90/95/99th pixel-error percentiles1/2/6,max78; >16 count73,>32 count25,>64 count2. Prior0.333067 was before AA-line fix. Report generated/hw_direct_replay/aa_line_precision.json. One scene only; no whole-game accuracy claim. Warmed8x draw ~4.29ms, frozen textures, excludes full-game CPU/uploads/compatibility.
- Native UI: sprite coverage snaps without moving STQ planes; non-sprite triangles/parallelograms use host bounding quads with native-grid integer edge tests. Opaque portrait ROI matches every8x sample. Other regions/transparency and high-scale depth planes still need broader coverage.
- Target cache: color keyed FBP/FBW/PSM/dimensions, depth shared by ZBP/ZPSM/FBW/dimensions, scale replacement retires old targets. New/invalidated resources require a real complete overwrite before use. Partial draws do not clear unknown storage and pretend recovery. Native seeding of arbitrary partial VRAM content remains pending.
- External writes: generated copy_vram PageRect and host256-byte block hooks invalidate physical page footprints plus EXA canonical aliases0..103->512,104..207->655,208..311->Z798. Real map_vram_write tests verify visible modified framebuffer pixel/fallback and independent texture page400 preserving hardware. Page300 is canonical depth, not independent texture. Evidence vram_alias_equivalence.json, native_hw_vram_alias_test.out.
- Recovery: recovery.hpp recognizes full untextured unconditional sprite overwrite with complete scissor, color mask and/or depth writes. Negative tests reject partial geometry/scissor, DATE/textures, conditional depth and missing writes. Real write->fallback->full-next-frame-clear->hardware tests pass1x/8x (recovery_equivalence.json). Arbitrary partial-content seeding still open.
- Double buffer: sidecar accepts512 or655 and presents requested matching DISPFB, sharing depth. Mixed-host-buffer batches now retain primitive order through instance runs; independent mirror-source commands are skipped without splitting host batches. Shared-depth skipped writes invalidate coherence. Synthetic remap of repeated frame512->655->512 passes1x/8x with exact outputs (alternate_equivalence.json); this is not a real animation capture. Presentation requires one circuit, zero offsets, matching progressive dimensions/stride; CRTC aspect metadata preserved. Unsupported scanout remains ordinary GS.
- Live setting core: State::configure changes scale/AF without recreating device; samplers cached4/8/16. Tested scale1->8->4->1 and AF Off->4->8->16->Off against independent frozen references; opaque portrait unchanged (live_settings_equivalence.json). These are offline frame-boundary APIs, not integrated in-game menu behavior.
- Unsupported-state handling now declines before hardware commands, marks color/shared depth stale and retains accurate compute. Guards cover unsupported framebuffer format, scanmask, triangle-AA, AA-line depth writes, fixed non-sprite attributes,dithering,color-wrap plus earlier feedback/partial-mask/blend cases; alpha-fail write policies are now supported. New unimplemented cases may still exist; contract not exhaustive. PABE diagnostic frame in1x/8x falls back byte-exactly then recovers next clear (unsupported_equivalence.json). Current ordinary capture briefly declines a host-format pass before main complete clear, then renders all5 captured main passes.
- Remaining: production backend/controller and build packaging (including staged device feature object), GPU target/VRAM feedback coherence incl arbitrary partial seeding, broader real frame-ordering/multi-buffer validation, scanout variants, broader scene corpus and precision, Software/compute/hardware state migration/menu wiring, aspect/AF validation, normal cold boot and actual game GPU budgets/location transitions. Do not mark goal complete or install an unverified candidate. Owner closes game; launches only run_current.bat from beginning.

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

Rules that bind this work: goal is a native recompilation structure, no emulator pipelines. Native 60 fps without interpolation; halos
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
6. Later: sound instead of IOP then true vsync, VU1 interpreter out of release, own renderer. (Native EE threads: done 2026-11-11, top of this file.)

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

## Pipeline compile stutter removed (2026-11-11; built into the runner by the native EE session's build, live run pending)

- Specialised pipelines now compile on worker threads. Until each is ready, the draw uses a generic pipeline whose depth, stencil and blend state are dynamic (VK_EXT_extended_dynamic_state3).
- The render thread compiles nothing during play: 0 compiles against 83-90 before, cold gate.
- The picture gate is unchanged: 127/159 at 1.7892%.
- The driver cache is saved off the render thread. It is named after the shader hash, so the old 293 MB file goes away; it was causing ~255 ms present hitches.
- Details are in log.md, 2026-11-11 "Pipeline compiles off the render thread".
- Before the next live run, clear the shader caches next to the runner exe (owner request) and the NVIDIA disk cache.
- Next task: the "dirty" upscaled picture.

## Queued: "dirty" upscaled picture (owner, 2026-11-11; priority above ultrawide, next after the live menu switch)
Diagnosed 2026-11-12 (log.md "dirty upscaled picture: diagnosis"): a dot grid at every GS sample point. Render-target
textures took the GS-exact filter at sample 0 and the hardware filter at the other samples.
Fixed 2026-11-12 (log.md "dirty upscaled picture: fixed"): the exact lane now lives in its own 1x mirror of the atlas.
- Gate unchanged.
- Grid gone (8.02 -> 1.20).
- GPU per present on the field 8.8-9.2 -> 7.6-8.2 ms.
Still to check: the owner's eye on micro-flicker of small objects in motion (the grid was the measurable part).
Owner suspects extra aliasing and micro-flicker on small objects and characters even when upscaled; reference
screenshots at 6x from the owner. Suspects to check against them: texture LOD / mip selection at scale (the GS
picks the level from Q at 1x footprint, so upscaled textures may shimmer), render-target textures sampled at
the 1x footprint, sample-0 GS-exact lanes (hwSample0Mask) at S>1, half-pixel / rounding of upscaled vertex
and texel coordinates, settings (POST_AA was smaa on 11-08, the dev ini now has off).

## Queued: ultrawide aspect (owner, 2026-11-11; after the "dirty" upscaled picture task)
Native renderer only (paraLLEl-GS sizes its VRAM at start). 21:9 is ~896 px wide (192 per side), 32:9 ~1366.
1. Check 16:9 first: objects / effects vanishing at the expanded screen edges (the game's own frustum culling)
   in hub, field and battle. If present, ultrawide needs a culling hook in the game code as well.
2. One side-width parameter instead of the 16:9 constants (86, 684/683, 341, bw 11, wide pages 512/655/798,
   camera 684/512, `expandedWorld` viewport 342/-208/2134, Warning, SideLight and Snapshot passes, scanout width).
   Wider surfaces do not fit in 8 MB: `kDeviceBytes` -> 16 MB and the page arrays with it.
3. Full-screen 2D (fades, flashes, backgrounds) stretched to the new width; movies / boot art stay 4:3 pillarboxed.
4. Menu Aspect: 4:3 / 16:9 / 21:9 (live switch). Gate: 16:9 replays unchanged bit for bit, then live per scene.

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






















Cold start via run_current.bat using the separate fractional coverage candidate, PID 12032. Startup log run_manual_20261104_002828.log shows game and vsync near 60 Hz. Target scene at 8x and GPU load are pending.

Replay profiling now counts full framebuffer feedback copies separately from partial destination snapshots. New counters await a rebuilt replay and 8x capture measurement.

8x character sequence replay selected hardware FBP655 at 5472x3328 and counted 6 full feedback copies (109264896 pixels, 416.8 MiB RGBA8 payload) and 219 partial destination snapshots (22425600 pixels, 85.5 MiB). Counts are cumulative for the replay. Full feedback accounts for about 83% of the two paths' copied pixels. GPU timings are excluded from this comparison.

8x replay confirms feedback copy volume halved. Matched before/after RGBA equivalence and live GPU load remain open.

Matched 8x hardware scanout A/B on character sequence frame 1: full feedback (6 copies) and reuse (3 copies) match full RGBA SHA256 401B555A7DB9941ACE75869F92959F9B7175EA99BBCC9F91B4B6DA46CBACCF92. Temporary replay comparison switch removed from source. Live GPU and broader scene checks pending.

Matched 8x feedback reuse A/B on hardware FBP655 frame 1: R2 map RGBA identical, zero feedback copies in both modes. Seam-scene RGBA identical, full copies 8 to 4 and pixels 145686528 to 72843264. Map cost remains in other paths.

Owner confirmed seams and R2 map fixed in live fractional candidate. Runtime log run_manual_20261104_002828 shows sustained 12.6–13.8 game FPS with ~60 Hz vsync and 4.28–4.35 s VIF1 wall time per five-second interval. processVIF1Data measures outer elapsed time and can include downstream waits. Feedback reuse candidate built separately; live A/B pending.

Feedback-reuse live run PID 11652: recent five-second gameplay windows 22.4 and 23.8 FPS, with a latest short sample near 14 FPS. Single process GPU engine reading 25% 3D, 2% Copy. Scale and exact scene need confirmation before comparison.

FPS triage: VU1 XGKICK submits PATH1 synchronously through submitGifPacket(drainImmediately=true), so processVIF1Data wall time includes the GS backend. Existing PS2X_GS_STATS instruments backend entry points and per-register VIF1 waits; use it on the next cold run to split the bottleneck.

Cold diagnostic run with PS2X_GS_STATS=1, PID 23752, run_manual_20261104_003810.log. Awaiting same gameplay scene.

Live feedback candidate reached actual hardware 8x. The launcher cleared inherited PS2X_GS_STATS unless DetailedStats was passed. run_current.bat now forwards the existing explicit opt-in to the wrapper; requires a future cold boot to collect detailed timings.

GS register 0x12000090 is DISPFB2 (scanout buffer selection). Existing privileged-register access drains the VIF1 queue via timedVif1Wait before the access. The live log includes individual waits of 23.6 and 25.6 ms, above the 16.7 ms frame budget. Preserve register ordering and profile work ahead of the drain.

VIF1 host sampling and opcode profiling cold run launched, PID 15264, run_manual_20261104_004108.err.

Run 004108 reproduced 14 FPS at hardware 8x. Host thread banner is unconditional, and wrapper stripped inherited VIF sampling flags. run_current.bat now forwards explicit VIF profiler selections to the existing wrapper switches.

Corrected VIF1 sampler cold run PID 27932, run_manual_20261104_004330.err.

Feedback-copy GPU time now has a separate opt-in timestamp interval in source. Build and runtime validation pending.

Feedback GPU timing replay compiled and ran at 8x. Reports are in generated/character_face_ready/feedback_timing8.log. Live frame cost still unverified.

Offline character replay GPU timestamps at 1x vs 8x: host raster 0.084 vs 1.812 ms/iteration; feedback copy 0.005 vs 0.154. Other tags fluctuate between runs; these are single-capture per-pass timings, not live frame time.

Hitch trace 004330 during 8x slowdown shows GS queue up to 16711744 bytes against 16 MiB cap. GS worker processes individual GIF parts in gs.batch (6.4–9.3 ms observed for 64 KiB batches); latch reached 8.3 ms. This puts downstream GS worker throughput on the critical path. Split packet processing from render-pass flush before changing queue limits or synchronization.

Explicit GS host sampler mode forwarded by run_current.bat and restored after the wrapper clears inherited diagnostics. PowerShell syntax checked; live GS sampling pending.

GS sampler cold run PID 28844, run_manual_20261104_004923.err.

GS sampler run 004923 reproduced 13.6–13.8 FPS at hardware 8x. GS worker CPU 68% of a core, kernel 16.1%; 21.2% sampled in condition-variable wait, 34.7% unresolved. Symbol sampling alone cannot attribute GS work. Existing gs.batch and gs.latch spans show where explicit timing should be split.

Owner A/B reports gameplay FPS unchanged when changing resolution scale. Prioritize shared GIF/GS worker CPU and synchronization costs over pixel throughput. Existing 8x GPU replay timing cannot explain the scale-independent live slowdown.

Staged backend GS stats no longer map full VRAM each 120 presents. Source generation verified; runtime build and timing pending.

The staged backend gates previous GIF packet capture behind PS2X_PGS_TRACE, avoiding diagnostic packet-prefix copies on ordinary launches. Stage generation passed; runtime performance impact unmeasured.

Staged bridge skips duplicate texture binding when no hardware renderer is attached. Active hardware branch retains descriptor restoration. Build and runtime validation pending.

Single-target no-copy path and host pass result compiled. Three hardware 8x frame-1 RGBA outputs exactly match bind_reuse8 (character, R2 map, seam scene). Pass result counts source primitives in recorded groups; it does not establish VRAM ownership or prove that later consumers can skip compute.

Current 8x replay with reduced-glow opt-in unset: skipping compute shading for 512 alone, 655 alone, or both produces exact hardware scanout frame 1 RGBA on character, R2 map, and seam captures. Offline unconditional omission only; startup, fallback and other consumers remain unverified.

Verified 8x character omission FBP=512 count=15 exact=False. Earlier exact omission results invalid due to wrong executable.

Verified 8x character omission FBP=655 count=3 exact=True. Earlier exact omission results invalid due to wrong executable.

map_scene_capture hardware 8x FBP655 omitted=24 exact=True

seam_scene_capture hardware 8x FBP655 omitted=4 exact=True

Native glow 8x vs hybrid has RGB MAE 1.468/255 and max delta 197; keeping it experimental while investigating differences.

8x native-grid source sampling for experimental glow compiled and replayed. Versus hybrid baseline, RGB MAE 1.468 to 1.249, max delta 197 to 139, fraction exceeding 32 levels in any channel 0.952% to 0.501%. Remaining differences and ownership unverified in game.

Replay glow-target export verified at 342x256 for both 1x and 8x scene rendering. Raw FBP956 hashes differ before composite.

Fix host framebuffer source scale in shader constants. Character 8x final RGB MAE vs hybrid 1.249 to 0.237, max 139 to 30, no pixels over 32. FBP956 8x vs 1x now MAE 0.131 across RGB. Offline only; retest exclusive shading and game transitions.

Verified shadow-probe executable with corrected native glow source scale at hardware 8x: omitting compute FBP512 and FBP655 skipped 18, 73, and 24 passes on character, R2 map, and seam replays respectively. Frame-1 RGBA identical to each run with native glow and compute enabled. Runtime ownership and transitions remain pending.

8x native glow + compute omission versus hybrid baseline: character RGB MAE/max 0.237/30, R2 map 0.400/11, seam scene 0.283/41. Seam scene 0.00334% pixels exceeded a 32-level channel difference. All are offline frame-1 measurements.

Indexed host target selection built and matched RGBA exactly on three 8x native-glow replays. Mixed packet partition still copies and remaps primitives.

Original target indices retained in mixed hardware groups; three native-glow 8x frame-1 RGBA comparisons match indexed_target8 exactly. Geometry copying and full runtime ownership remain pending.

Contiguous mixed hardware groups now use source array ranges. Build passed and 8x native-glow frame-1 RGBA matched on character, R2 map, and seam replays. Discontiguous groups retain ordered gathers. Live speed and exclusive ownership remain open.

Verified full compute shading bypass on completely recorded host packets at 8x with native glow: character 2, R2 map 23, seam 3 skips, frame-1 RGBA exact against mixed_spans8. Full setup bypass still zero due to pending sampler analysis. Offline only.

Host pass result now records coverage per original render instance as groundwork for mixed-packet routing. No runtime bypass is enabled.

Verified per-instance covered shading bypass with native glow at hardware 8x: 20 character, 118 R2 map, 27 seam dispatch calls omitted across replay. Frame-1 RGBA exactly matches mixed_spans8 in all three. Omitted targets 512, 655, 956. Offline only; live ownership not validated.

Paired R2 8x covered-instance benchmark: shading 0.232–0.233 to 0.137–0.138 ms/frame context; host raster stable 1.823–1.824. At 1x character/map/seam output exact with 20/118/27 covered skips. No live FPS result.

Offline hardware 8x with sampler feedback disabled: full compute setup bypass exercised 2/23/3 times on character/R2/seam, all frame-1 RGBA exact against mixed_spans8. Texture upload cost and live transitions still unmeasured.

Glow candidate cold boot via run_current.bat PID 21996, run_manual_20261104_012456.log, native glow opt-in enabled. Live transitions and FPS pending; compute mirror retained.

Added first-success host glow marker after command recording. It distinguishes FBP956 work from successful scene scanout. Requires rebuild; current live binary predates the marker.

Exclusive candidate built. Replays linked with its staged renderer matched the offline covered-instance probe on all three 8x captures. Live verification pending.

Exclusive candidate staged renderer matched all three full-compute replay frames at 1x. Live launch awaits closure of prior glow candidate.

Exclusive staged renderer also matched full-compute output in all three 3x capture replays.

# Exclusive hardware candidate

Built generated/native_hw_candidate_exclusive/ps2EntryRunner.exe. Covered-instance shading omission with native glow matches the compute-enabled native glow output in the character, R2 map and seam replays at 1x, 3x and 8x. The R2 replay saves 0.072 to 0.113 ms per frame context at 8x. Texture analysis and compute setup remain in the bridge. Cold start through run_current.bat, live GPU load, transitions and artifact checks are pending. Automatic approval review rejected the process check and launch due to a usage limit.
Cold-start follow-up: exclusive candidate PID 14352 confirmed live after launch through run_current.bat from the beginning. Startup log run_manual_20261104_111836.log. Gameplay validation pending.
Live exclusive candidate still reaches 14–16 game FPS with ~60 vsync. VIF1 elapsed 4.06–4.30 s per 5 s in slow samples, versus 2.05–2.14 s near 60 FPS with VU1 active. Next split VIF1 work from downstream waits. See run_manual_20261104_111836.log.
VIF1 profile run active after owner closed prior window: PID 11220, run_manual_20261104_112100.log. Startup per-op metrics confirmed. In-location and R2 comparison at 8x pending.
VIF1 per-op timing fix staged in sfexa-runtime.patch. Build and cold-start validation pending. Old per-op samples systematically undercount sub-microsecond commands.
Profile session closed by owner. R2 map confirmed fixed. Slow world samples show VIF1 MSCNT at least 1.29–1.51 s/5 s. Determine compiled VU1 coverage and time inside resume before attributing the bottleneck.
All nine profile-run VU1 images linked. Use SFEXA_SKIP_VU1_DUMP=1 for a cold world-scene control against the same candidate; VU1 dump accounting otherwise runs at each MSCNT. R2 is already fixed.
Control run without VU1 dump active at launch PID 5316. run_manual_20261104_112510.log.
No-dump control reproduced 12.60 FPS. VIF1 elapsed 4.30 s/5 s and host draw wall time 4.52 s/5 s. Measure render submission waits and VU1 compiled completion/fallback separately.
No-dump run stderr confirms hardware 8x 5472x3328 and combined scanout spans up to 40.9 ms. Staging now splits compute scanout from host presentation for hitch tracing. Build pending.
Scanout trace candidate built. Current control PID 5316 confirmed open. Cold start pending owner close.
Scanout trace launched PID 25088. run_manual_20261104_112851.log. World 8x sample pending.
Scanout trace confirmed 8x. The scale-change 60.9 ms sample includes device-idle/reconfigure. Added boundary in staging, syntax verified. Need steady-state samples and rebuilt trace for isolated transition timing.
8x trace later reproduced 12–14 game FPS. Repeated 8–15 ms VIF1 drains at GS DISPFB2 access, around 209 ms/s in a sampled second. Audit read/write ordering and the VIF/GS queue dependency before changing the barrier.
DISPFB2 read/write disambiguation staged in runtime patch (g/G). Guest display register and renderer state are combined during present latch, so preserve the barrier until ordering is verified.
Scanout-submit candidate built at generated/native_hw_candidate_scanout_submit/ps2EntryRunner.exe. Skips empty command buffers on repeated direct presentation. Live validation pending.
Scanout-submit candidate launched as PID 18116. run_manual_20261104_113240.log.
Scanout-submit candidate cold tested. 13–14 FPS recurs and 8x transition shows 25.5 ms in configure. Continue with steady-state queue bottleneck.
Owner confirms slowdown also at 1x. Separate 8x log quantifies DISPFB2 waits 198–257 ms/s and sampled VIF1 backlog ~4.94 MB versus 16 MiB producer limit. Same-scene 1x baseline pending.
Previous scanout trace candidate launched after scanout-submit flash report, PID 10812, run_manual_20261104_113501.log. Fixed 1x comparison pending.
Black menu reported on scanout-trace. PID 10812 still open. Next control uses the same executable and hardware renderer with both reduced glow and exclusive omission off.
Black-menu control launched PID 24508. run_manual_20261104_113706.log.
No-glow/no-exclusive control reached Engineering Block; output capture confirms visible gameplay. Capture while affected menu is open still pending.
8x control without glow/exclusive still ~13 game FPS. Device-wide GPU telemetry commonly 91–99%, ~115–119.5 W. Need per-pass GPU times for attribution.
Baseline backup verified; launcher now also guards against a concurrently running previous.* runner. PID 24508 confirmed open at launch check.
Historical pre-resolution high-VU1 windows sustain ~60 FPS with 2.30–2.49 s VIF1/5 s at 3.31–3.52M MSCNT. Current slow window 4.32 s at 2.96M. Different captures; paired baseline pending owner close.
Pre-resolution baseline launched PID 13184, run_manual_20261104_114655.log. Engineering Block comparison pending.
Paired owner check: pre-resolution backup has no dips in the comparison section. Preserve as baseline and isolate the runtime regression.
Regression bisection: next use the existing gs_interop_candidate with PS2X_PGS_INTEROP=1 at 1x. It links only the GL interop and runtime objects, separating GPU presentation from the host rasterizer. Verify against the same Engineering Block location. Do not use rejected present60 candidate.
Interop comparison running PID 10988, run_manual_20261104_115123.log. Same-scene result pending.
Interop-only Engineering Block control: stable VIF1 2.33–2.38 s/5 s with ~3.66M MSCNT, near original baseline, versus 4.3 s in slow hardware runs. game5 reports zero in interop-only candidate. Investigate hardware bridge changes next.
Built native_hw_candidate_alpha_batch with one alpha-preservation scan per relevant batch instead of one per feedback texture. Runtime impact and visual verification pending. Prior control launch PID 17716.
Same-exe hardware-off control completed from log: VIF1 2.43–2.74 s/5 s, ~3.66M MSCNT, ~59.99 Hz versus ~4.3 s on slow hardware-enabled run. No further repeat needed for this split.
Owner requested rollback to pre-native-renderer build and cleanup. Default runner hash 536C9BD9261F93D556180D0DAC802513CEC26F09EAF066823C51C323C129DCFB is already the pre-native menu build. Removed inactive native_hw_candidate build directories. Running scanout_trace PID 17716 retained until owner closes window.
Owner requested removal of the native renderer experiments. Dedicated sources, build helpers and generated staging removed. Running scanout_trace PID 17716 retained until owner close. Original renderer, menu build and captures retained.
Cleanup continued: removed native trial capture tooling, generated trial input, architecture audit and experimental build logs. Remaining native candidate is in use by PID 17716.
Cleanup follow-up: PID 17716 exited and the last native test build directory was removed. Ordinary launcher retains the pre-native renderer build.


## 2026-11-10 — Launcher visual mockup

Created launcher/mockup.html and self-contained launcher/preview.html using the unchanged owner artwork (1122x1402, SHA-256 df89a1a716a8f68355fef020f17620d9f96d18a9f4c2f3bf100ade566e7e2d2c). No image generation or filters. Text-only regular serif menu, centered PS2 Recomp, no Project GeoFortress heading, SEGA/Neverland footer. Original transparent logo sourced from LaunchBox; source is only 279x203 and remains a quality limitation. Verified a fresh headless Chrome render at 1440x900 (launcher/mockup.png). Visual prototype only; game launch/settings are not wired. No runner or runtime changes; cold game boot not applicable to this visual-only batch.


## 2026-11-10 — Working WPF launcher prototype

Implemented launcher/launcher.ps1, launcher/launch-session.ps1, launcher/launch.bat and tools/windows/launcher.bat. Uses the exact newly selected image launcher-layout.png (SHA-256 C060675498FBAFCF5B8B691B6B5A776F449ADDCE758C7B0D49E8B0FBB32A3778) with interactive hit areas, not image generation. Settings persists 30/60 FPS and hide preference; existing run_current.bat is the sole game launch path. Session helper observes PID and never kills game, no savestate/pad automation. Tested settings open/save/reopen/cancel and WPF render at 1280x801. Fixed missing WINDIR in tool-hosted WPF, inherited output pipe hang, shared log read, and ShowDialog exiting on Hide (uses persistent dispatcher). Cold start session_20261110_031126_281.json: runner 23112, run_manual_20261110_031127.log, game window PS2-Recomp | SLUS_215.67 present, state running. Launcher restarted/reconnected as PID 3400 and confirmed alive with no visible window while game runs. Game remains for owner to close; actual return after manual close pending. No runtime modifications in this batch.


## 2026-11-10 — Launcher graphics/display settings

Added aspect 4:3/16:9, renderer native/parallel, windowed/borderless fullscreen, VSync on/off (timer value 0), native resolution 1-8x, AF, MSAA, post-AA, anti-blur, FPS, audio. Shared settings.ps1 validates menu values and native/MSAA availability. Native runtime INI takes precedence over env; use a byte-identical staged current runner and DLLs in generated/launcher/runtime, with the real R1+SELECT sidecar there. Optional SFEXA_LAUNCHER_RUNNER in run_current.bat selects it; normal batch behavior unchanged. Source build settings untouched. Tests passed: all 11 value mappings/persistence/reopen/cancel; native-only availability; MSAA off above2x; executable SHA equality; WPF settings render; borderless handler on disposable WPF window (style and exact monitor rectangle). Cold start via run_current.bat: session_20261110_032308_593.json, runner22064, run_manual_20261110_032309.log/.err confirmed all selected keys and local INI. Game log reports window close requested, Window closed successfully; session finished, launcher7876 visible title Shining Force EXA HWND2164614. Return after owner close now verified. No paraLLEl gameplay validation in this batch.


## 2026-11-11 - Launcher EXE and icon

Built launcher/ShiningForceEXA.exe as a .NET Windows GUI executable (no console), with multi-resolution launcher/assets/launcher.ico derived from the existing logo. WPF window/taskbar use the same ICO. Both launcher BAT entry points now start the EXE. Added reproducible Launcher.cs, build.ps1 and build_icon.py. EXE --check returned 0; ExtractAssociatedIcon confirmed the embedded 32x32 icon; executable launched. No game/runtime/settings changes; no new game boot for this packaging-only batch.

## 2026-11-11 - Portable release and NTSC-U ISO installer

Created releases/ShiningForceEXA-Windows-NTSC-U-test using copies of GUI EXE, runtime EXE/DLLs, approved artwork, fresh defaults, licenses and source/patch references. No disc files, saves, private settings, logs or caches copied. Root EXE and release.json select portable paths; no fallback to C:/sfexa/disc. Added ISO9660 importer (C# DLL, Windows PowerShell 5.1), USA SLUS-21567/SYSTEM.CNF plus ELF SHA-256 validation (82e4a390a0865699db094be1518bdb5b70994ba3e8c9d001c5cd626bff3afee3), fresh staging, no overwrite, input read-only, progress and cleanup. Play on fresh package selects ISO; Settings has Install ISO. Package run_current.bat launches relative runtime and extracted ELF only, fresh saves under package/saves; no pad/savestate automation. Synthetic non-game ISO tests passed: nested extraction, byte integrity, readonly input, region/hash/path/format rejection, no-overwrite, staging cleanup. Root EXE --check returned0; portable Prepare-Runner resolves package runtime; launch without data refused exit1. No retail ISO available in workspace, so full install + cold boot from retail disc remains owner test. SHA256SUMS inventories all copies. No GitHub publication performed.

## 2026-11-11 - Installation progress, readiness and attribution footer

Replaced baked static readiness/footer with live WPF status and the owner's exact attribution paragraph (italics retained). Added determinate installation bar and footer percentage; repeated installing-state JSON updates are processed before state-change short-circuit. Portable readiness checks install manifest region/serial/schema, all file sizes/presence, USA ELF SHA-256, runner and inventoried DLL presence. Missing/incomplete data or install/launch failure uses red; validated ready uses green. Idle readiness refreshes every3s. Tests passed: progress JSON 0/17/53/92, red missing-data, green ready-state visual, red install error, exact footer text; synthetic ISO importer regression suite passed. Launcher cold-render visually reviewed. No retail ISO available, no actual retail import/cold game boot claimed for this UI batch. Updated same release folder, ZIP and integrity records without including installed data/saves. Concrete folder: C:/sfexa/Project-GeoFortress/releases/ShiningForceEXA-Windows-NTSC-U-test.

## 2026-11-11 - Project branding and game-disc wording

Replaced customer-facing installation terminology with own game disc / local backup from that disc; documented that the current installer reads a backup file, not an optical drive. Neutral notices do not claim rights-holder permission or guaranteed legality. Renamed installer to DiscInstaller.cs/.dll and ExaDiscInstaller, updated DiscPath argument, build and packaging. Removed obsolete installer files from active/release locations. Unified backdrop using original-art paper and the untouched scaled character pixels, retained visible sword/crest pixels, moved Project / Geo-Fortress and Shining Force EXA Recompiled into outlined Georgia vector text layers; main menu text is now native. App metadata/window title use Project Geo-Fortress. No original art regeneration. Windows PowerShell tests passed: synthetic disc import/rejection/rollback, status/progress/footer, EXE --check; cold WPF render visually checked. Same release folder and archive refreshed without game data or saves. Real retail-disc installation remains unvalidated.

## 2026-11-11 - Red sword launcher icon

Created a transparent red Shining Force-inspired sword-sigil icon master, generated only for the icon (main launcher artwork unchanged). build_icon.py emits transparent 16/24/32/48/64/128/256px ICO. Rebuilt Windows GUI EXE with the new icon; WPF uses that ICO for window/taskbar. Embedded 32px icon extracted and visually verified; EXE --check returned0. Updated same release folder, source icon master/build helper, ZIP and checksums. No game/runtime behavior changes or new game boot in this icon-only batch.

## 2026-11-11 - Vertical sword icon

Aligned the red sword axis vertically in the ICO build, preserving the original icon master. Rebuilt EXE; embedded32px icon visually verified upright. Same release folder, source build helper, ZIP and checksums updated. No other launcher changes.

## 2026-11-11 - Icon refresh, lighter typography and clean emblem

Restored the emblem as an independent transparent asset to eliminate lettering-shaped holes; original character art unchanged. Title and Play/Settings/Exit share regular Baskerville Old Face (Georgia fallback), no bold outlines. Added ProjectGeoFortress.exe with new file identity/version0.1.1.0 and a distinct project-sword.ico path; legacy executable also updated. Windows Shell was notified of updated files without deleting caches or restarting Explorer. WPF cold render reviewed; status/progress/footer tests passed; new EXE --check passed. Same release folder/ZIP, source helpers and integrity inventory updated; no game data included. New primary launch path releases/ShiningForceEXA-Windows-NTSC-U-test/ProjectGeoFortress.exe.

## 2026-11-11 - Restore previous launcher font

Owner requested previous typography. Restored Georgia title lettering with its previous outline/weight and Georgia regular34 menu labels. Clean emblem, vertical sword icon and other UI unchanged. Cold WPF render passed; preview, release folder and archive updated.

## 2026-11-11 - Sole project executable and reference-like lettering

Removed legacy ShiningForceEXA.exe from working/release folders and ZIP. Build now emits ProjectGeoFortress.exe directly; package script ships only this launcher entry point. Replaced main branding/menu Georgia with Goudy Old Style (Book Antiqua fallback), with a much thinner title outline. No claim that this is an exact font file from the earlier image-generated mockup. Cold WPF render visually checked. Preview/release/source scripts/archive/checksums refreshed; no other artwork or game changes.

## 2026-11-11 - Original logo lettering reference

Owner supplied a higher-resolution original cover/logo reference. Research did not establish an authoritative typeface name; no exact-font-identification claim is made. Prepared six reference-matched transparent word-art assets (Project, Geo-Fortress, subtitle, Play/Settings/Exit) and integrated them in native buttons/branding with existing accessible names and handlers. No main-label dependency on substituted OS fonts or redistributed font programs. Source illustration, emblem and vertical sword icon unchanged. Windows PowerShell cold render reviewed; status/progress/footer regression checks passed; release EXE --check verified required assets. Build helper/source master, release folder/ZIP/checksums updated. Only ProjectGeoFortress.exe remains in the distribution.

## 2026-11-11 - Center main menu

Centered Play/Settings/Exit images and equal-width button hit areas on logical X=320, the existing logo/branding axis. Preserved heights, vertical positions, lettering assets and handlers. Cold WPF render visually verified; previews, release folder, ZIP and checksums updated.

## 2026-11-11 - Launcher executable renamed

Renamed the sole launcher entry point to GeoFortress.exe as requested. Build scripts, launcher batch entry points, README, release source copies and archive use the new name. Removed previous launcher filenames from the distribution; preserved embedded vertical sword icon and UI. Rebuilt launcher and checked startup assets with --check; ZIP integrity and all SHA256 inventory entries verified. No runtime/game changes, game data copies or game boot in this packaging-only batch.


## 2026-11-11 - CHD installation and launcher taskbar icon

Observed two release install errors: unsupported disc-backup format (latest install_20261111_022123_904.json). Added bundled native GeoChdTool using libchdr pinned to 47d794151b2b64f6aba60304e6480f4f5a2bc24b; all 63 vendored source blobs verified against upstream Git object hashes. Offline static decoder build, no downloaded game data or external decoder installation. Supports self-contained 2048-byte DVD CHDs; parent-dependent and CD/audio layouts rejected. Read-only input, exclusive temporary output, hunk CRC verification, disk-space checks, 0-35% decompression then 35-100% normal extraction, existing fixed NTSC-U ELF hash validation, owned temporary-file cleanup. Native .NET Process async streams retain reliable decoder exit status (Windows PowerShell Start-Process could return a null ExitCode for a fast helper).

Synthetic tests passed: compressed CHDv3/v4 and v5 uncompressed maps, Unicode/spaced paths, byte-for-byte decoding, corruption rejection, no overwrite, input unchanged, partial-output cleanup; copied production installer rejects synthetic ELF fingerprint, test-only copied installer accepts fixture fingerprint and extracts nested assets correctly, finished100 and cleanup verified. Existing disc installer and red/green/progress/footer tests passed. No retail CHD available; complete retail import remains unvalidated. No game boot in this launcher-only batch.

Taskbar fix: WPF host explicitly sets AppUserModelID ProjectGeoFortress.Launcher to avoid PowerShell grouping. Native WM_SETICON sets both small/large icons from the same project-sword.ico embedded in GeoFortress.exe; owned HICON handles released on close. OS integration test confirms explicit identity and returned WM_GETICON handle; native32px bitmap equals source ICO32 frame byte-for-byte. Release folder, source/licence copies, README, ZIP and SHA256 inventories updated; archive excludes installed game data and saves. Existing launcher windows require restart to pick up shell identity.

## 2026-11-11 - Broaden CHD sector-layout support

Owner's screenshot showed the decoder's own overly strict 2048-byte unit rejection, before game validation. No owner CHD is present under C:/sfexa, so its exact header/layout remains unknown. Removed this narrow restriction: generic contiguous DVD streams with 512/1-byte unit labels are accepted; added CHTR/CHT2 single data-track layouts with 2352/2448-byte frames (MODE1, MODE1_RAW, MODE2_FORM1, MODE2_RAW). Strip frame headers/subcode, trim padded frames using metadata, validate raw sync/mode and bounds. Nonzero gaps, multitrack/audio, parent-dependent CHDs remain rejected explicitly; unsupported unit errors include actual unit/hunk/logical values. Existing fixed retail ELF hash/region validation unchanged.

Rebuilt bundled decoder. Synthetic tests verified four 2448-byte layouts, 2352-byte raw frames, 512-unit contiguous DVD, both metadata formats, padding/subcode stripping, malformed sync/gaps/audio/bounds rejection and complete copied-script installer flow with synthetic fingerprint. Compressed v3/v4 and v5 map regressions passed. Retail CHD still requires owner's validation. Updated release folder, source decoder, README, ZIP and all SHA256 inventories; no game data added. No game boot for this decoder-only batch.

## 2026-11-11 - Status-file contention fix and borderless resizing

Owner saw a sharing violation on generated/launcher/install_*.json. Both PowerShell progress and C# extraction were replacing/deleting the same file while WPF Get-Content could hold it open. Added ExaLauncherStatus in DiscInstaller.dll for all installer, error, launch-session writes and WPF reads: synchronize with a named mutex keyed by normalized full-path SHA256, write the existing shared file without deletion/rename, set exact length, flush, read complete snapshots under the same mutex. Bounded sharing retries and abandoned-mutex recovery included. ReplaceFile/MoveFileEx approaches also failed against open handles on this workspace filesystem, so the final protocol does not rely on rename semantics. Error state uses the same writer; no alternate unsafe Set-Content path remains.

Tests passed: 1000 updates with 3769 concurrent complete JSON reads, persistent open shared readers including handles denying deletion, error/finished states and no missing/partial documents; separate PowerShell writer made 300 updates while another process parsed 22932 snapshots and reached finished100. Synthetic CHD full install/hash rejection/cleanup regression passed. No retail game boot in this launcher-only batch.

Removed baked perimeter frame in build_background.py, preserving original art and window control glyphs. Enabled CanResize with invisible 6px WindowChrome resize borders and Viewbox scaling. Native WM_NCHITTEST returns HTTOPLEFT at corner; resized-width check passed. Footer moved logical Y852->916, colour #62594F->#82786E; bottom973 within992, legal wording unchanged. Cold WPF render visually reviewed; status/progress/footer tests and release cold render passed.

Release folder/ZIP/source copies and SHA256 inventories updated; no game data/saves copied. Existing running bootstrap EXE was locked: preserved its exact distributed bytes after verifying Launcher.cs and embedded sword source unchanged; all changed scripts, installer DLL and artwork updated and matched to tested files. Existing launcher must be closed/reopened to load the new code.

## 2026-11-11 - Restore aspect launch baseline; rename Windows release

Owner reported 4:3 and16:9 looked identical. Retail portable logs game_20261111_025139_658.err show PS2X_ASPECT=16:9 read successfully but 640x448 source and gameplay aspect1.333. Portable entry omitted the accepted run_current/check_blockers video baseline: PS2X_PROGRESSIVE_TEST=1 and PS2X_PCSX2_SCANOUT=1. Main-camera side policy only expands the progressive512x416 camera to684x416; setting the menu preference alone cannot enable that surface. Added Get-RunnerLaunchEnvironment in launcher/settings.ps1: validated saved knobs/defaults, accepted progressive/scanout baseline, explicit side/GS-ready/original43/viewport flags, legacy PS2X_WIDESCREEN=0 and stale side trace removal. Launch-session exports the complete environment before spawning the runner; portable script also derives it on direct entry and logs *.launch.json. Developer run_current.bat passes -Original43 when the launcher selects4:3 rather than unconditionally using the diagnostic helper's default16:9. Runtime and overrides unchanged; no upstream/runtime patch required.

Tests passed:4:3->16:9->4:3 persistence and actual child process environment, stale/conflicting inherited variables cleared, production portable entry tested in an isolated synthetic fixture with only test-copy ELF fingerprint and process launch mocked, baseline/log values checked for both aspects; existing status/footer/progress regression passed. No new retail game boot or visual16:9 validation performed in this batch. Boot artwork/movies retain their intentional original presentation; gameplay expansion requires a new game process.

Renamed the existing release directory to releases/ProjectGeoFortress-Win (same parent paths verified before rename), preserving installed data/saves without copying them. Renamed ZIP/internal root/checksum to ProjectGeoFortress-Win.zip, updated package default and current updater; all archive entries/manifest hashes and ZIP integrity verified, archive still excludes data/saves. Updated scripts/source copies packaged. Close any old launcher/game and reopen GeoFortress.exe from the renamed directory to discard cached old paths.

## 2026-11-11 - Watercolor launcher artwork

Installed the approved art-2-soft-background PNG as the main launcher illustration. Kept the source image byte-identical and fitted it proportionally to the existing canvas. Extended the blank left background and narrowed the legal footer to avoid overlap. Reviewed the cold WPF render, passed launcher status/footer checks, and updated the release folder and ZIP with verified manifest hashes. No game boot for this artwork-only change.


## 2026-11-11 - Smaller and lighter launcher footer

Reduced the legal footer from 14 to 12 with 16 line height, lightened its color to #958D83, and placed it closer to the bottom. Cold launcher render and status/footer regression passed. Release ZIP and hashes updated. Artwork and runtime unchanged.


## 2026-11-11 - Compact launcher layout

Default window 1200x752. Illustration fitted proportionally at 950 logical pixels high and moved left. Footer reduced to 10.5 with 14 line height. Cold render reviewed, status and footer check passed, release ZIP and hashes verified.


## 2026-11-11 - Mirror lower emblem ornament

Completed the lower ring with a reflected copy of the upper arcs and curls behind the original sword and wings. Reviewed the cold launcher render and verified release ZIP and hashes.


## 2026-11-11 - Launcher attribution wording

Removed 'created by fans' from the footer and matching documentation. Lightened the footer to #A0988E. Cold WPF render, status/footer regression and ZIP manifest verification passed.


## 2026-11-11 - Preserve triangular emblem forms

Included angular wing tips in the lower reflected ornament. Reviewed the cold launcher render and verified release ZIP and hashes.


## 2026-11-11 - Simplify emblem silhouette

Restored the original triangular wing outlines and kept the mirrored ring behind them. Raised the emblem so the ring clears the title. Reviewed cold launcher render and verified release ZIP hashes.


## 2026-11-11 - Cover reference emblem

Replaced the mirrored ornament with an emblem reconstructed from the supplied cover reference. The isolated layer includes the full pastel seal, triangular wings, crescent and crimson sword. Reviewed cold WPF render and verified release ZIP hashes.


## 2026-11-11 - Larger emblem and title halo

Increased emblem height to 445 logical pixels. Lightened the title ink to a warm charcoal and added a soft white halo to the two title rows. Reviewed the cold render and verified release ZIP hashes.


## 2026-11-11 - Consistent lettering halo

Reused the title halo for the subtitle and menu lettering. Moved the illustration 30 logical pixels right. Cold WPF render, launcher status regression and release ZIP checks passed.


## 2026-11-11 - Separate the illustrated characters

Restored the illustration placement and translated only the boar and rider 18 source pixels right, keeping Folkin in place. Reviewed the cold launcher render and verified the release ZIP.


## 2026-11-11 - Restore previous illustration placement

Reverted the separate boar and rider translation at the owner's request. Restored the prior whole-illustration placement and verified cold render and release ZIP.


- 2026-11-15 18:29: cold run vu_auto_20261115_182250 froze at EE PC 0x265a60 / RA 0x264b94. Hang RAM captured; cause open. Watcher started rebuild for seven new VU1 dumps.

- Hang root cause confirmed: missing EE indirect dispatch entry 0x265A60 from JALR 0x264B8C. Expose the inner entry through its return at 0x265AA8 and cold-retest the same scene.

- EE map split at 0x265A60. Staged recompilation confirms the separate registration and correct return. Dedicated runner build in progress after VU1 completed.

- EE fix built and cold-launched at 18:39 (run_manual_20261115_183950). Original scene replay pending.

- paraLLEl-GS startup fixed with instance-local Vulkan presentation entry points, tested at 60 FPS. Black environment visible in the live 1x GS source, investigation ongoing.

- Black scenery after slot 1 traced to GS state restore being skipped (4 MiB vs. 8 MiB). Verify paraLLEl-GS with a normal memory-card load before changes to state compatibility.

- Cross-renderer offline probe: Native VRAM to paraLLEl restored the scenery, 5/5 matched within 0.5% at tolerance 4. The game runner has no cross-renderer state import yet. Register/GIF/CLUT conversion and paraLLEl-to-Native remain open.

- Reverse offline VRAM probe passed at 1x: paraLLEl-GS to Native, <=0.182% pixels over four RGB levels after transfer on five latches. Cross-backend full savestate loading still pending.

- Applied cross-renderer GS import and Esc menu toggle. VU1/runner build started with 5580 images; cold and cross-renderer verification pending.

- 20:09 build retry successful, 5580 VU1 images. Cold boot paraLLEl-GS successful. Offline probe sources isolated from runner build. Runtime checks of Esc and cross-renderer slot load pending.

- Restart game menu action built, cold boot successful. Restart supervisor and launcher handoff are implemented. Manual restart verification pending.

- Dark-character/ground report: darkening already present in native GS source. Nearby GIF capture has a black blended primitive on the ground patch. Same-frame comparison with paraLLEl-GS pending.

- Extended VU1 mismatch log with image hash, ACC.xyzw reference/AOT bits, independent data and XGKICK comparisons. Rebuild in progress. Reproduction pending.

- Extended VU1 diagnostic build linked and cold-started successfully on Native, run_manual_20261115_220735. Waiting for mismatch reproduction.

- VU1 ACC signed zero generator fix implemented and tested with actual helper and both affected emitted sources. Existing auto coverage build predates change; post-fix runtime verification pending.

- Signed-zero build started at 22:42. Local helper will cold-start via run_current.bat after a successful build with PS2X_VU1_VERIFY=2048. In-game recurrence still pending.

- Reverted the transition experiments and rebuilt the runner. Cold boot reached gameplay. A host exception in IOP event flag cleanup remains reproducible after closing the window. Removed default external GPU/hang probes and kept the VU1 capture, verification and automatic rebuild path.

## 2026-11-16 — Portrait allocation crash

- Gameplay stop in vu_auto_20261116_053613 was an exhausted IBUF allocation, followed by the known IOP teardown exception.
- The runner now routes overflow IBUF requests through the original guest general allocator and returns their memory through its free routine. Build succeeded and cold launch manual_20261116_105523 passed startup. Offline EE replay passed 141 simultaneous image allocations and full coalescing.
- Pending gameplay verification at the original failure point after the owner manually loads slot 1.
- The actual C++ override also passed a forced-exhaustion harness covering suspended allocation, resumed guest return, tagged free and legacy spill free.
- Live reproduction continued past IBUF and stopped on CBUF. The fallback now covers image, palette and slot buffers and both resource-heap allocation directions. Targeted harness passed and the rebuilt runner launched cold as manual_20261116_110256. Repeat of the failing sequence is pending.

## 2026-11-16 — CPU clock overlay

- CPU Peak / Power now shows the highest effective active clock among logical processors in the current sample interval, using Windows PDH and the CPU nominal reference. Tested on i9-12900 under a pinned workload. Final runner built and cold-started, and the label and live MHz readout were verified in-game.

## 2026-11-16 — VIF1/CPU optimization in dense scenes

- Generic V4-32 span copies, fixed-lane UNPACK decoding and cheaper VU1 run accounting are built in manual_20261116_222322. Mixed memory and ROW comparisons passed.
- The fortress scene remains around 57 FPS versus 55.47 FPS in the baseline sample, with recurring missed VBlank boundaries. Dominant continuation is image 1da87757b80357b4 at 0x328. Consistent 60 FPS and a separate heavy-combat verification remain open.
- MSCNT pipeline check now uses the scheduler's commit deadline plus XGKICK. 41 synchronous VU1 tests passed. Cold build manual_20261116_223057 reached 59–60 FPS in the same 8x fortress view, with 0–6 VBlank crossings per five seconds. Heavy-fight retest remains pending.

## 2026-11-16 — Local release

- Committed pending changes as 7a11055, refreshed ProjectGeoFortress-Win, verified 173 checksums and launcher --check, and archived temporary diagnostics. The fixed view reaches up to 60 FPS, but the latest live session still has windows around 49–50 FPS. Heavy combat performance remains open.

## 2026-11-16 — FMAC candidate

- Integrated exact-result comparison mask reuse. 1.25 million standalone comparisons passed. Full VU1 dependency rebuild is active; cold boot and like-for-like game measurements are pending.
- FMAC rebuild completed and cold-started as manual_20261116_225929. Same-view performance and in-game bit comparisons remain pending.
- FMAC game trial at Native 8x held 59.98–59.99 FPS in two high-MSCNT fortress windows. Live VU1 verifier reached 35,200 correct state/output checks. A comparable heavy-fight A/B is still pending.
- Heavy fight exercised with FMAC. Remaining 25.6–35.4 ms series tracks Vulkan fence waits of 18.4–26.4 ms. No new compiled-image misses or VU state/output mismatches were observed in the reviewed run.
- Reviewed live battle CPU samples and GS timings after FMAC. CPU changes are validated on 8x gameplay. Remaining long battle frames are dominated by GPU fence waits, with dense alpha effects reported by the owner. The costly GPU pass remains unidentified.

## 2026-11-17 — VU1 discrepancy investigation

- 26 exact dumps retained, 13 previously missing from the executable. Expansion lists 7,056 registrations. Build restarted after the previous cancellation.
- The 0x8000 discrepancy predates FMAC. The opt-in verifier now captures the full divergent entry data, outputs and packets for deterministic replay. Awaiting a capture from the rebuilt runner.

## 2026-11-17 — Captured-only VU1 builds

- Windows builds default to exact captured images. Set SFEXA_VU1_INCLUDE_CANDIDATES=1 to include the locally retained overlay candidates. VU1 capture and automatic rebuild stay enabled.
- The old-location session on the 05:28 build showed sustained 33–39 game FPS and up to 4.86 seconds of VIF1 work per five-second window. The cause of the performance regression still needs a same-route comparison.
- The 05:42 build restored the Clear performance overlay, Esc/cross-renderer patch layer and Restart menu. Owner confirmed overlay and menu in the cold start. Registrar scan: 561 captured, zero candidate-only; 6,537 candidate files retained. Same-route FPS measurement is pending.
- The same problematic scene reproduced about 32–34 FPS with 4.5–4.8 s VIF1 per 5 s and no AOT misses. Live sampling identified the VIF1 thread and compiled VU1 chunks plus commitDue as the main CPU load.
- Compact VU1 flag queue passed 13 captures and 10,000 mixed exports. Isolated replay time improved 2.29% on capture 28888. Visible AVX2 build and the next gameplay comparison are pending.
- Cold AVX2 build 05:54 succeeded. Compact queue showed no measurable gain in the same high-load scene. Median 32.90 FPS versus 33.16 FPS with equivalent VIF1 time. Further work targets the dominant AOT paths.
- Follow-up live profile localizes the largest single cost to the ready-FMAC loop inside commitDue. Moving VI branch backup writes out of ordinary pairs cut generated synchronization sites but gave less than 1% in an isolated replay, so that trial remains outside production.
- A controlled replay with full FMAC flags isolates dynamic scheduling as a material VU1 cost. Restored timing to the existing static option, with 13 matching captures and forced handoff checks. Visible AVX2 static-mode build and same-scene validation are in progress.
- Owner requested rollback after the timed-static trial. Restored the 03:19:46 EXE and original VU1 execution settings. Normal future builds still select gameplay captures only. Cold launch verified; scene performance remains unverified.
- Captured-only regeneration on the rollback generator succeeded for all 561 images. The 06:11 archived-run log still had no representative VU1 workload, so the affected-scene performance remains unverified.
- Traced the ADC error to flag-free OPMSUB arithmetic at VU1 PC 0x228. A targeted result fix keeps the previous scheduler and flag-elision behavior. Offline packets match, in-game performance of the fixed build is pending.
- Retained OPMULA and OPMSUB flag writes. All 13 saved replays now match registers (including STATUS), VU1 RAM and GIF packets in both schedules. Dynamic cycle counts match as well. Static elapsed-cycle accounting remains a separate discrepancy. All 568 captured images generate successfully.
- Timed static preserves the existing flag elision and matches cycles and data on all 13 saved replays and 13 forced handoffs on replay 28888. Isolated replay cost was +2.4% versus untimed static on that input. Visible build started at 07:04:43. Gameplay comparison is pending.
- Timed-static gameplay showed zero reported differences over 12,900 sampled comparisons, but the owner observed more stutter. Restored the STATUS-fixed untimed-static runner at 07:07:49. Timing remains open and the timed trial stays in the local replay workspace.
- Restored the previous timed-static fix at the owner's request and cold-started at 07:10:19. First 7,400 sampled VU1 calls report zero state, packet and cycle differences. Frame pacing still needs follow-up.
- On 2026-11-18 the owner reported stutter again and requested removal of the timed-static change. Reverted that change in the generator and runtime patch. Restored the STATUS-fixed runner and verified a cold start with active VU1 and the capture watcher.
- After the owner reported poor performance in complex scenes, isolated replay 28888 showed a 15.7% time increase from retaining OPMULA/OPMSUB flag writes versus the earlier OPMSUB-result-only fix. Medians over nine interleaved batches of 300,000 replays were 601.432 and 519.758 ms. Both variants match reference RAM in the benchmark. The measurement covers one captured workload. No change to the running build.
- Owner requested rollback. Restored the tracked VU1 generator and verification patch to HEAD, removed old shared generated sources, and adjusted both Windows build entry points to call the restored generator. Single-image generation passed. The active runner still uses the previous executable. Its watcher has retained new captures and will build on close.
- The 60 FPS world-object material hook now tracks animation history by object and material. The standalone firewall regression passed with a shared PXMB and different phases. The owner confirmed the wall stays smooth at the affected position on the 01:26:15 build.

## 2026-11-18 — native graphics path

- The rigid normal-mesh decoder reads relocated packed PXGB directly from EE RAM and associates each mesh with its compiled part address and material slot. Geometry and part association verified for 54 captured textured rigid parts (7,134 vertices) with release floating-point flags. Runtime registration, material and transform submission, and Vulkan image parity are pending. See engine_draw_map.md.
- The EE loader bridge can deliver completed model nodes to a renderer. It hooks 0x19DAC0 at the model compiler call site. It is compiled standalone against current runtime headers and awaits a Vulkan receiver before installation in a running game.
- The rigid lit shader and opaque MODULATE material ran on Vulkan with a captured mesh and test material state. Expected color at 1,305 covered pixels and depth rejection of a second draw were verified by readback. Live draw binding and game-frame parity are pending.
- PXGB color and alpha decoding now covers 323 independently matched rigid parts (56,768 vertices). Vulkan also passed the prelit vertex color test. The lit draw uniform reader accepts game addresses for runtime state binding.
- The EE draw receiver now assembles live uniforms by packet context at the rigid draw call. Runtime queue integration, target/texture binding and game-frame comparison remain pending.
- The reusable Vulkan rigid pass records ordered mesh draws with explicit color, depth and texture resources. Both shader modes passed the offscreen GPU test with a decoded game texture. The EE draw receiver now forwards a resolved texture record for the tracked binder. Live submission and whole-frame parity remain pending.
- The rigid receiver provides the main-loop frame boundary before legacy DMA synchronization. The hook test covers the caller guard and resume behavior. A Vulkan frame owner still needs to consume the draw and frame callbacks in the runner.
- The Vulkan frame renderer now consumes loader and draw records and retains resources until its fence. Offscreen readback passed for both shader paths after replacing the queued model and changing the source texture in RAM. Runner registration and actual game render state still need binding.
- The main viewport can now be inferred from the game's per-draw projection, with the real 684x416 capture and a 512x416 case checked. The runtime render target, scissor, sampler and fog still need binding.
- Rigid Vulkan draws can now write the existing scanout image type. Both offscreen shaders passed readback and acquisition exposed valid window image and semaphore handles. Actual window presentation and shared command-list ownership are pending.
- The native presentation patch compiles in a staged copy. It adds a game-to-window GPU frame handoff with wakeup and reference lifetime. It has no runtime publisher yet and has not been installed or linked into the game.
- The opt-in rigid scene preview now connects model load, draw and frame-end callbacks to Vulkan and the window handoff in source. The staged runtime and preview compile. This partial-scene path requires exclusive use of the host producer command list and refuses activation with the current Native GS backend. No game link or cold start yet.
- The separate preview EXE is linked in `generated/native_presentation_verify`. The runtime handoff now keeps the existing `PS2Runtime` object layout for the staged incremental link. Cold-start verification in the user's desktop is pending because the regular runner is open (PID 15348 at the check).
- Cold start verified after the owner closed the regular runner. The preview process reached gameplay and published a GPU frame at 512x416, 4:3, scale 1. The preview still covers only supported opaque rigid draws. Visual parity, other layers and removal of the legacy graphics workloads remain open.
- Identified the scene fog RGB setter and verified the shader's fog blend offscreen. The primitive flag that enables fog still needs tracing before binding it in the preview.
- The preview now takes fog enable from the rigid material's PRMODE setup at VU1 0x1F8 and uses the engine scene fog color. The receiver and Vulkan tests passed. This revision needs a game relink and image comparison.
- Linked the fog revision in `generated/native_presentation_fog`. Legacy GIF replay confirms that PRMODECONT selects PRMODE on the captured topology-only triangles. Most textured fogged tags also use source-alpha blending and an alpha test, which the preview still needs to implement. The preceding preview remains open.
- Added Vulkan alpha-test KEEP behavior for TEST_1 submitted through the engine's packed A+D helper. Receiver and GPU tests passed, including rejection before depth write. Blending and live comparison remain pending.
- Implemented fixed-function ALPHA 0x44 for the preview using dual-source output, with source alpha retained in the color attachment. The GPU overlap test passed with As=64. Coefficients above 1.0, other equations, and live image parity remain open.
- The first live blend test revealed that the preview missed the default draw-state restore and retained ALPHA 0x54 from a prior pass. The legacy capture shows 0x44 in the scene. The 0x12F9D0 reference-submit hook now tracks the restoration and passed the standalone regression. Live confirmation is pending.
- The corrected separate runner cold-started and produced a live 512x416 direct Vulkan capture in the fortress. Architecture is visible. Characters, HUD and effects are missing in this partial render, and parity still needs a synchronized comparison.
- Added the skinned PXGB geometry decoder. All 119 successfully decoded parts matched captured PXVB vertex bytes, including explicit weights and bone slots. Bone matrices and skinned Vulkan draws remain to be wired.

# GS / VU1 / VIF1 / GIF removal (2026-11-18)

Goal set by the owner. Gap map in notes/engine_draw_map.md (12 rows). Native today: rigid shader 0 / 40 parts in the
opt-in preview. Order: skinned parts -> other model shaders -> immediate batches -> raw GS state / textures ->
frame-buffer effects -> scene pass order -> movies -> presentation -> removal. Next: skinned draw receiver + shader.

- 2026-11-21: Engine FPS counter fixed and verified on a cold launch. Sprite rendering defects remain open. Existing Engine and paraLLEl-GS captures can serve as a comparison baseline; field captures need matched animation and camera.

- HUD investigation covers missing gold/mithril values, enemy health bars and black HUD bands. Engine capture session manual_20261121_003606 started from boot. The earlier enemy-bar fix in Native GS opened horizontal scissor and depth test for the projected sprite class. Capture the current Engine draws before restoring any equivalent rule.

- Menu numeric producers registered and runner rebuilt. Baseline captured at generated/hud_check/engine-menu.png. Verify circular menu and capture a battle before marking HUD work complete.
- Owner verified both currencies. Enemy gauge border and fill producers are registered in source. Paired inventory counts and battle HUD still require a cold-launch visual check.
- The gauge and paired-number build linked and cold-launched. Battle verification is pending.
- The linked inventory counter fix is visually verified. The next revision corrects the four prefixed/suffixed number formats and adds two inventory badge producers.
- Verified enemy health gauge on a live battle frame in the linked Engine build. Both currency totals also verified. Separate report about black HUD bands and additional inventory badge/prefix corrections remain open.
- New HUD point-sampling and per-rectangle atlas clamp build in progress. Inventory prefix/suffix and badge corrections are included.
- Linked and cold-started the point-sampling build. Live inventory image verifies paired counts, enhancement digits and item badges. HUD image comparison pending.
- Owner confirmed the black HUD bands are gone. Investigate the reported incomplete Geo-Fortress model separately from the now-visible inventory modifiers.
- Owner verified point-sampled portraits. Circular-menu scope now also requests point sampling and compiles. Link and visual comparison pending. Character-preview background report open.
- Circular-menu icon sampling is owner-verified. Options and other in-game menus now share the point-sampled UI scope in source. Build and live Options check pending.
- Extended scope to R2 map icons and compass. Build linked and cold-started as PID 17712. Awaiting visual confirmation.
- R2 map icons and compass are owner-verified. Current Equipment preview captured for matched backend comparison.
- paraLLEl-GS reference runner isolated from owner settings. Slot 1 has no GS VRAM and the comparison must use the normal Load menu from a cold start.
- Valid paraLLEl-GS Equipment capture obtained. Shadow/underline now exempt from UI point sampling in source. Need same-location Engine frame to determine background parity.

- 2026-11-21: Screen sampling moved from the HUD address lists to a universal texel-for-pixel rule (engine builder). A/B covered field HUD, menu, Equipment, Save and the large map: no regressions; the large-map background is no longer blocky. A battle enemy gauge has not been checked yet.

- 2026-11-21: Engine decodes packed PSMT4HL/PSMT4HH. Gold charge rings verified after a cold start and ordinary Load in 16:9. Older slot 1 reloads a texture cache that lacks the ring image.
- 2026-11-21: Full-width Engine layers now preserve atlas UVs and continuity across warped render-target triangles. The owner confirmed both the unwanted Fortress Menu symbols and the menu water effect were corrected in 16:9.
- paraLLEl-GS shutdown reproduced a native IOP fiber access violation. Windows now resolves the current thread TLS address at each fiber-state store. The optimized migration regression passed and paraLLEl-GS exited in 253 ms after a cold Load to gameplay.

### Dialog border and portrait seams (2026-11-22)

- Engine applies the dialog-tail UV correction before consuming the copied sprite record. Both tail orientations clamp horizontal filtering to the atlas art and share the frame's vertical UV slope over the join. The frame and lower border use their existing draws. The experimental per-row frame rendering and scale guard were removed.
- Both orientations passed the geometry fixture. The latest build linked and started cold as run_manual_20261122_090952. The right-tail dialog was captured at Engine 1x, but a matched visual check of this revision across modes is incomplete. The prior UV-only build removed the dark vertical stripe from the sampled right-tail blue edge at 8x. The matching paraLLEl-GS VRAM capture shows a continuous dark rim at native y277.
- Portraits use 64x64 tiled sprites with 0.5..63.5 texel endpoints. Engine's texel-per-pixel check rejects the 63/64 slope, so native-grid sampling remains a candidate for resolving the seams. Portrait rendering has not changed.

### Full-screen 4:3 art

- Traced full-screen 4:3 stills / chapter cards in SLUS_215.67: `0x202250 -> 0x2015A0 -> 0x275930` draws all 27 `512x416` stills (`0x42A8F0` IDs 92..118) as 56 `64x64` tiles with `ABE=1` (`0x1A8540(0x58)`), and `0x202CF0` draws two-half `256x416` cards via `0x275930`.
- Added `SfexaEngine::Builder::hasCenteredFullScreenArt` in `overrides/sfexa_engine_builder.h`: checks 16x13 grid coverage of the 4:3 main viewport after the last widened world mesh using strictly opaque `Texture::Kind::Pixels` triangles (verifying vertex alpha and sampled `tex.rgba` alpha for blended draws), excluding render targets, untextured fades/clears, translucent overlays, portraits (`456x416`), and 2D backdrops behind 3D. When covered, `sideExpand` keeps pixel draws in the 4:3 middle and sets `filled = false` so presentation crops to centered 4:3 with black side bars.
- Verified with `tools/windows/test_centered_art.cpp` (8/8 cases), incremental clang build (`qbuild.cmd`), a 10 s live 16:9 field check on `ee_test_states/slot5`, and live owner run `run_manual_20261128_190850.err` (`eventStill id=92` -> `4:3 middle` on Chapter 1 card; portrait dialog in `state 36` stayed `16:9`). Direct hooks on `0x2015A0` and `0x202CF0` in `overrides/sfexa_native_list.cpp` plus `hasCenteredFullScreenArt` (alpha threshold 250) cover all 27 full-screen stills (IDs 92..118), two-half shutters, and full-screen pixel bands.

### Fractional-position 1:1 sprite edge stripes (2026-11-28)

- Point-sampled 1:1 sprites drawn at fractional screen coordinates (such as rotating minimap compass letters `N/S/E/W` via `0x2BB590 -> 0x2A8800 -> 0x275BB0`) had their UV span shifted into the neighboring atlas texel by `texelPerPixel` anchoring to `floor(v[0].x)` (producing e.g. a vertical stripe on the right edge of `S` from texel 58).
- In `SfexaEngine::Builder::emit` (`overrides/sfexa_engine_builder.h`), point-sampled 1:1 sprites (`!linear && n == 2`) now snap their UVs strictly within their own integer texel span (`[lo + 1e-3, lo + span - 1e-3]`), eliminating neighbor-texel stripes at every scale and fractional position. Verified visually on `ee_test_states/slot5` at Engine 1x and 8x (stripe next to `S` gone).
