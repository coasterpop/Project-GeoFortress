# Journal

## 2026-11-04 — native renderer phase 2: own Vulkan GS renderer (code), replay comparison mode
- Owner approved phase 2. Design deviation recorded in notes/native_hw_renderer.md (Phase 2): GS local memory
  is one storage buffer, draws without attachments, the fragment shader does the whole GS pixel pipeline on it
  (ROV/fragment interlock orders it), transfers/CLUT/clears/scanout are compute. Host targets + texture cache
  move to phase 3.
- New in PS2Recomp/ps2xRuntime: cmake/NativeGs.cmake, src/lib/gs/native/{rhi.h, rhi_vulkan.cpp,
  gs_native_backend.h, gs_native_backend.cpp, shaders/*.hlsl(i)}; gs_workload_replay --native compares the
  native backend with paraLLEl-GS per latch (displayed rects + whole VRAM, PNG dumps of failing latches).
- C++ checked with clang-cl (-fsyntax-only, stub shader headers): backend and replay tool compile clean.
- Blocker: Windows SDK dxc (10.0.26100) has no SPIR-V code generation ("SPIR-V CodeGen not available");
  downloading the official DXC release was refused by the session's permission check. The configure probe
  leaves gs_native out when no SPIR-V-capable dxc is found, so the runner and replay builds are unaffected.
  Shaders not compiled, renderer not run, no comparison numbers yet.
- Recording of the phase 2 reference corpus (record_gs.bat, PID 18212) still running; owner playing.

- Full corpus replay (paraLLEl, `--continue-state`): 678.9 M records, 127,845 latches, 125,187 match,
  2,658 miss (all after StateIo records; first 6765), 0 local->host / 0 clear mismatches, 605 s.
  The recorder now writes StateIo arg 1 for a save so later streams can tell save from load.
  The native files are in `patches/sfexa-gs-workload.patch` (16 sections, reverse check OK).

## 2026-11-04 — native renderer phase 1: GS workload recorder and offline replay
- Design: notes/native_hw_renderer.md (phase 1 section). Recording boundary = GSRasterBackend calls in
  consumption order (GS thread); producers and the GS command ring unchanged. Off unless PS2X_GS_RECORD is set.
- New: runtime/gs/gs_workload.h (format), gs_workload_recorder.cpp (decorator + writer thread), one hook line in
  GS::setRasterBackend, tool gs_workload_replay (target outside the runner build), tools/windows/record_gs.bat.
- Incremental clang build of runner + replay OK. Cold boot through record_gs.bat -> run_current.bat (PID 17988,
  logs run_manual_20261104_150852); owner playing. Raw stream (first build, no compression):
  ~1.1 MB per latch, 60-140 MB/s; first 3M records: PATH1 2.46M packets 606 MiB, PATH2 530k packets 613 MiB,
  PATH3 2.8k packets 7 MiB per 1177 latches. Too large for whole chapters -> zstd added (below).
- Replay of the first 1200 latches through the same paraLLEl-GS backend: 1200/1200 pixel hashes equal to the
  live run, 0 local->host and 0 clear mismatches, 243 latches/s (~4x real time). Frame 1100 = field hub, correct.
  The record is complete for this span.
- zstd 1.5.6 (FetchContent, cmake/Zstd.cmake) streaming compression with LDM, window 2^27, level 1, flushed per
  latch, on the writer thread; replay reads .gwl and .gwl.zst; --pack recompresses a plain stream offline.
  Packing the raw stream: 51.8 GB -> 7.64 GB (ratio 6.78), 336 MiB/s single-threaded.
- Owner closed the game; raw stream ended cleanly (26576 latches, 155.6M records). Runner relinked with the zstd
  recorder (build OK; the zstd recorder itself not yet exercised in a live run).
- Full replay of the compressed stream (packed while recording, so 26342 latches, no End record): 26342/26342
  pixel hashes match, 0 local->host / 0 clear mismatches, 135 s, 195 latches/s. Phase 1 record is complete.
- Test captures deleted afterwards (raw 52 GB, .zst 7.6 GB, .idx, PNG dumps).
- Patch: patches/sfexa-gs-workload.patch (export_gs_workload_patch.py, reverse check OK), build.bat and tools/build_runner.sh apply it
  after sfexa-runtime.patch.

## 2026-11-03 — owner-requested intermediate cold launch
- Owner asked to launch intermediate build. Authoritative process inventory showed no prior runner, so no owner-window close needed. Added optional explicit runner argument to run_current.bat; default stays accepted exe, STATE_LOAD still cleared,60fps/vsync/EE0 preserved.
- First candidatePID26488 exited before writing logs. Candidate directory lacks DLLs shipped beside accepted runner. Added that directory to child-process PATH only when explicit candidate supplied; no DLL moves/copies or accepted exe replacement.
- Second launchPID26056 verified live from generated/native_hw_candidate/ps2EntryRunner.exe via bat,PS2X_HOST_HW=1, normal disc boot, no state operations. Logs run_manual_20261103_102444. Frames/vsync advance, startup unsupported framebuffer format falls back to compute and complete clears recover host rendering. No visible image/menu/field/transition validation claimed. Game left running; owner closes it.

## 2026-11-03 — AF menu and staged input/frontend/backend consistency
- Prior goal turn made verified progress on runtime bridge/candidate. Continued real AF input/wiring rather than only offline sampler APIs.
- Project graphics menu header now has third AF row Off/4/8/16 and hardwareActive status. Input cycles3 rows, steps only on press, preserves R1+Select and swallowing. Expanded existing input test covers AF endpoints, held key at4x, row wrap and preservation of resolution/aspect. Test exe passes; no owner input sent.
- Staging copies one header overlay for all menu users and recompiles ps2_pad, ps2_runtime and GS backend. Frontend draws third row, larger257px panel and hardware status. Backend consumes requestedAnisotropy even when scale unchanged and initializes it on attach. Label explicitly hardware-only; accurate backend AF is not implemented.
- Added presentedScale to separate actual scanout from requested/applied rendering scale. Native compatibility fallback records1, so frontend minimum does not divide fallback pixels by requested8. Compiled path only; full boot behavior still unverified.
- Shared graphics_menu_rows.py prevents normal resolution installer from copying3-row input while leaving2-row drawing. Verified old->new and second-run idempotence with only extracted edit/menu calls against workspace fake runtime; no owner runtime changes. First runpy test lacked tool import path; corrected harness, source transformation matches compiled candidate exactly.
- Separate runner rebuilt successfully, SHA25641C78DC7C0F879CEAB6BE1B2E813187BD10348F4BFC9BD3598BB6B88B0D9E812. af_menu_verification.json. New frontend/pad objects replace previous staged runtime archive members. No full patch regeneration, installation, window operations, save-state access or cold boot. Actual UI appearance/game AF and mode selector/migration remain open.

## 2026-11-03 — staged runtime bridge and standalone runner candidate
- Previous turn made verified progress on target dimensions/lifetime. Continued actual runtime integration rather than only exercising the old replay adapter.
- Added device-keyed RuntimeBridge registry (weak entries) and RAII backend Connection owning Renderer. Callback lookup retains a strong lease; all renderer calls still require backend's existing serialized GS mutex. Staged GSRenderer callback hooks after texture binding, restores original bindings, forwards copy/host-write damage. Scoped connection unregisters on constructor failure/teardown before device lifetime ends.
- Staged ParallelBackend hardware branch selected only byPS2X_HOST_HW=1. Initializes requested scale explicitly (including backend recreation), consumes menu scale updates, keeps accurate compatibility GS1x, replaces scanout if coherent, forces staged Vulkan/GL GPU transport. AF remains0 and production menu/mode migration not wired. Normal launcher/exe/source unchanged.
- First vendor compile failed because original GSRenderer usesC++14 while host core needsC++20 span/bit_cast. Candidate builder now preserves original flags except that TU standard override. Both objects/context compile; lld links runner with staged interop/runtime objects. Existing raylib/Windows/SDL duplicate-symbol warnings only. Preserved original preimages and object freshness checked before linking. No source install or full sfexa-runtime.patch generation.
- Separate candidate generated/native_hw_candidate/ps2EntryRunner.exe SHA25663A808E1FA4DD4F9995DE89B6BB822C6C3E4B5450CB31829ACC42E8EA2931C62. Not cold-booted or installed.
- New --hw-runtime-bridge replay links the same staged GS renderer object, uses device Connection callbacks (not DirectReplay), normal feature context, real GPU textures and native1x compatibility. Captured output1x/8x byte-exact to frozen core. hw_runtime_replay/equivalence.json; GS renderer staged source SHA256787a7abd1bf45a91253d36ebaa29fbeeb864a43b3c6a37e9bc50980ba25f9e09. Full backend constructor/frontend/game behavior remains unverified. Diagnostic export timing is not game GPU budget.
- Remaining full objective: menuAF/renderer selection, Software migration,4:3 policy, VRAM partial seeding/feedback, broader precision, real cold boot/location transitions and total-frame GPU evidence. Owner closes game; no save-state or game-window operations this batch.

## 2026-11-03 — target dimensions and resize lifetime
- Previous goal turn was verified progress extracting Renderer API. Continued an actual integration gap: hardcoded684x416 storage and FBW11 would reject narrower4:3 targets.
- Added configureTargets(width,height), validates nonzero/scissor/device dimensions before mutation. Dimension changes invalidate/retire old target cache and bindings while keeping the same device/program/sampler state. New State receives requested width/height. Scanout validates original FBW against stored actual target stride, not hardcoded11.
- Extended owned-core GPU fixture:512->684->512, height416, same Renderer/device at1x and8x, verify allRGBA/depth-probe results and both output layouts. Prior output handles retained across changes. After reset GPU copies one control pixel from each retained output, all exact red. This upgrades earlier metadata-only lifetime check; not a full old-image comparison. Logs hw_dimensions_final_{1x,8x}.
- Existing captured684x416 scene remains byte-exact1/4/8x through direct/present paths, dimensions_equivalence.json. These synthetic512px tests prove resource dimensions/stride/lifetime, not real4:3 game camera geometry or menu behavior. No production installation, cold boot or state operations.

## 2026-11-03 — explicit renderer ownership/settings/output API
- Prior goal turn made verified progress adding PABE and combined alpha tests. Continued production boundary rather than only extending the same scene's metrics.
- Extracted State and command/target/cache handling into Renderer in native_hw/renderer.hpp. Owns state per instance, configure(scale,AF), write damage methods, render, present(resolvedFramebuffer,OutputLayout), reset. Calls belong to GS owner thread. No diagnostic getenv, file export, host mapping/readback or wait_idle in core. Replay adapter retains test injections, environment sequencing and export. No Granite migration.
- Added dualSrcBlend feature check on state creation and presentation-device/layout validation. Caller can request sampled or transfer-source layout for GPU frontend transport. Existing logical host FBP512 mapping is now outside packed console registers.
- Direct owned-instance GPU test initially failed: attempted mapping of512 into9-bit DISPFB truncated to0. Corrected API to take resolved ID separately. Tests now pass without SFEXA_HW_DIRECT_OUTPUT at1x/8x, both interleaved/grouped witness inputs, sampled/transfer layouts and reset retaining output image handle. Retained-handle metadata verified, not new GPU sampling after reset. Logs hw_renderer_owned_{1x,8x}.{out,err}.
- Rebuilt/replayed: captured outputs exact1/4/8x; scale1->8->4->1,AF Off->4->8->16->Off, real-write recovery and unsupported dithering fallback/recovery all byte-exact. renderer_core_equivalence.json. Core source scan has no diagnostic getenv or readback functions. No active runtime source/exe replacement or cold game start.
- Remaining production work includes controller lifecycle/menu/Software mode, native-memory seeding/feedback,4:3 dimensions, broader scene precision, real GPU transport/game boot/location transitions and complete frame timing. Do not equate extraction with installed renderer.

## 2026-11-03 — per-pixel blend enable and alpha-fail composition
- Previous goal turn made verified progress implementing alpha-fail policies. Continued combined state correctness.
- Implemented PABE with disjoint low/high alpha draws per primitive: alpha<128 bypasses blend, >=128 retains GS blend. Low subset disables both host blending and shader source-product preprocessing; alpha-fail pass/fail masks are nested inside each subset. Preserves primitive order and native host rasterization. Existing destination-alpha snapshots are reused only where already needed; no universal copies added.
- Expanded actual GPU test matrix: opaque, source-alpha additive, source-alpha additive+PABE, destination-alpha additive;8 alpha compare modes x4 write policies, alpha64/128/192 atAREF128. Verify every color/alpha pixel before/after lower-depth probe. All128 configurations pass1x and8x (256 scale/config cases). Logs hw_pabe_alpha_{1x,8x}.{out,err}.
- Existing captured frame remains byte-exact1/4/8x; no metric improvement claimed for it. Changed unsupported injection from PABE (now supported) to dithering (still unsupported). Injected frame matches independent compute reference; next frame recovers byte-exact hardware1/8x. Report pabe_equivalence.json.
- Broader textured/PABE/DATE combinations and real game validation remain open. No cold start, production source/exe replacement, or state operations.

## 2026-11-03 — alpha-test failure write semantics on host GPU
- Previous goal turn was verified progress (mixed-target scheduling). Continued a real unsupported-state gap rather than repeating existing precision checks.
- Added per-primitive passed/failed alpha subsets for GS FB_ONLY,ZB_ONLY,RGB_ONLY; KEEP retains single draw. Failed subset has inverted alpha predicate plus correct color/depth masks. Both subsets complete before any next primitive; no cross-primitive regrouping. ATE-disabled policies are ignored by the renderer as before. No framebuffer snapshots added by this feature; existing DATE path remains unchanged.
- New test_alpha_fail.hpp uses real geometry compiler, fragment shader and recorder. For all8 compare modes x4 policies, render alpha64/128/192 stripes against AREF128, verify allRGBA pixels, then draw a lower-depth blue probe with alpha masked to verify actual stored depth separately from stored color/alpha. Passes1x and8x,64 scale/config combinations; hw_alpha_fail_{1x,8x}.{out,err}.
- Rebuilt real replay. Existing captured output still exact to frozen1/4/8x; unsupported scanout matches normal compute. alpha_fail_equivalence.json. No precision metric improvement claimed for the existing capture; this adds universal state coverage. Textured/blended alpha-fail combinations need broader corpus validation.
- No production source/exe replacement, cold game launch or state manipulation. Production integration remains open.

## 2026-11-03 — mixed color targets retain shared-depth ordering
- Prior turn was verified progress (device features). Continued the real renderer scheduling gap; no architecture rewrite or owner runtime changes.
- Replaced whole mixed-buffer fallback with ordered primitive accumulation per complete instance. Runs remap instance bits and carry matching vertex/attribute arrays. Independent original native GS draws can be interleaved with host copies without splitting the host run. Skipped writes to a pending/cached shared ZBP flush and invalidate depth coherence.
- Initial contiguous-run implementation was rejected after actual replay exploded from5 to9524 Vulkan passes due original/host mirror alternation. Final capture stays5 passes/10415 primitives and exact previous output. Do not use intermediate timing logs as performance results.
- New GPU fixture uses two color targets sharing Z24: clear512,clear655,red100->512,green50->655,blue75->512. Correct order yields512red/655black. Explicitly regrouped witness yields512red/655green. All pixels checked1x/8x, both input orders. Logs hw_ordered_batched_{1,8}x.out.
- Real replay presented output matches frozen1/4/8x. External-write fallback then complete-clear recovery matches1/8x; unsupported PABE frame matches independent compute reference byte-for-byte and later hardware recovery matches1/8x. ordered_equivalence.json. First comparison script referenced a nonexistent benchmark-export file; corrected to preserved independent reference_draw_0 file and all comparisons passed.
- No cold game boot, production source/exe replacement, savestate manipulation, or whole-frame performance claim. Broader real multi-buffer scenes and production integration remain required.

## 2026-11-03 — supported device features and Granite bookkeeping
- Previous turn answered owner's architectural question; this continuation revalidated actual files/results and completed staged device negotiation work. Granite removal is not yet an instruction to rewrite the backend.
- Removed DualSourceFactory that silently altered VkDeviceCreateInfo but left Granite's enabled_features false. Explored external-instance API with required dualSrcBlend; actual test failed modern paraLLEl-GS feature requirements because this legacy API leaves the instance core version at1.1. Rejected it and stopped the isolated diagnostic, not owner's game.
- Added build_hw_context.py: preserve exact vendor context.cpp preimage, stage two-line normal feature selection for supported dualSrcBlend, compile with original flags and link replacement object before Granite archive. Vendor source/exe unchanged. Export patches/sfexa-host-device-features.patch relative to parallel_gs-src. git apply --check passes. Open-PR web search found no confirmed matching fix; not an exhaustive169-PR review.
- Modern Context now tracks the feature enabled in VkDevice. Trial asserts Context and Device visibility; all14 source-alpha/FIX additive/subtractive GPU configurations pass exhaustive65536-pair tests. Direct replay compiles/runs and matches prior frozen1x image byte-for-byte. Evidence hw_features_corrected{,_blend}.{out,err}. No full-game accuracy/performance or cold-boot claim.
- Z32 full-range precision remains unresolved: D32 cannot represent all32-bit integer depths. Ordered scheduling of mixed framebuffer batches is also still pending; source inspection identified current explicit fallback. No production installation or state operations this session.

## 2026-11-03 — STQ input precision
- Prior turn is verified progress: format-specific depth attachments and direct replay comparisons. Continued geometry/alpha investigation; found omitted input precision policy in STQ, independently useful across material classes.
- Quantized perspective interpolator inputs before host vertex interpolation: Q mantissa low8bits cleared; ST low-bit count follows exponent range relative to Q as in reference. Normalize uniform negative-Q signs, preserve constant sprite Q, guard invalid nonfinite/mixed-sign input. This matches a reference approximation, not a physical GS accuracy claim. No GS compute supersampling added.
- Frozen-frame RGB MAE0.145411606->0.128317589,RMSE0.490994684->0.463626755,exact78.4030%->81.0511%; >4 errors41->12,>16 errors9->8,max59 unchanged. stq_precision_final.json. Still one scene.
- Rebuilt direct texture path byte-exact at1x; presented4x/8x match frozen. Scale1->8->4->1 and AF Off->4->8->16->Off match independent frozen references byte-for-byte. stq_equivalence.json. Last boolean guard refinement only affects invalid-sign inputs absent from capture. No production game launch/source/exe change or cold-boot claim.

## 2026-11-03 — match host depth precision to GS storage
- Previous goal turn made verified progress (integer blending and GPU comparisons); continued actual outlier diagnosis.
- Added trace_hw_capture_pixel.py to inspect corpus bounding geometry, interpolated Z and state near a pixel. At299,223 two overlapping triangles have Z5513.2349 and5512.7395. Reference integer Z makes them equal; fractional D32 rejected the later triangle. Trace provides candidates, not definitive execution history.
- First experiment rounding gl_FragDepth reduced large errors but forced late depth behavior. Preserved shader_integer_depth_{1x,8x}.rgba as diagnostic evidence, then removed shader depth writes. Native D24 attachment gives equivalent/better precision with normal hardware depth testing. Z16/16S use D16, Z32 retains D32 with known integer precision limit. Capability checked explicitly. Cache tests verify format selection and storage identity, invalidation/recovery still pass.
- Current frozen-scene RGB MAE0.145411606,RMSE0.490994684,exact78.4030%,max59. >16 pixel errors46->9; >64:2->0. Report unorm_depth_precision.json. D24 and shader-rounded experiments differ by one RGB channel value on this scene. Timing logs are replay raster scopes only, not full game budgets.
- Real GPU-texture replay matches frozen corpus1/4/8x; write/fallback/next-full-clear recovery matches1/8x. Report generated/hw_direct_replay/unorm_depth_equivalence.json. Nine remaining outliers are recorded there; candidate trace at399,304 includes late alpha-mask geometry for follow-up. No cold game boot, runtime replacement or savestate operations this batch.

## 2026-11-03 — integer additive/subtractive hardware blending
- Identified GS signed floor before destination addition versus normalized hardware attachment rounding. Implemented shader-side floor for positive source products and ceil for reverse subtraction, using unit host source factor. Destination blending remains ordinary GPU hardware; no extra image snapshots. Source-alpha and FIX coefficients0..255 supported for these two equation families. Other blend equations unchanged.
- Added test_integer_blend.hpp exercising actual trial.frag and recorder: all65536 source/alpha pairs, both signs, source alpha and FIX0/1/127/128/129/255. All RGB values match independent CPU signed integer arithmetic. Build/test log generated/hw_integer_blend_exhaustive.out. Wrapper happened to repeat the same check for each trial scale; these are14 unique configurations, not42 distinct tests.
- Frozen scene MAE0.318873941 ->0.149542191,RMSE1.019526864 ->0.602883155, exact69.4697% ->78.3643%; errors>4:5103 ->122. Rare maximum78 ->81 and245 pixels worsen while34614 improve; retain this limitation rather than claiming every pixel improves. Outlier coordinates recorded in integer_blend_analysis.json for next diagnosis.
- Rebuilt real command replay:1x direct GPU textures exactly match frozen output;4x and8x presented output also exact to standalone. Unsupported scanout remains exact ordinary compute. No game start, state manipulation, production source/exe replacement or total-game performance claim.

## 2026-11-03 — staged GPU presentation candidate
- Continued native architecture work without replacing the owner's runtime or loading states.
- Compiled staged gs_gl_interop.cpp and ps2_runtime.cpp using original compile_commands flags. Linked a separate runner with replacement objects preceding library extraction; no WHOLEARCHIVE flags. Candidate SHA256 8BAF745C2451E048BE34A46092DD0660FE4920AE399CABD61BB9E28338F6A215. Only existing duplicate-symbol warnings (ShowCursor, MatrixIdentity, MatrixMultiply).
- Shared producer context, retained-frame-safe pool and shutdown lifetime changes staged in patches/sfexa-gs-interop.patch. Automatic producer context and six changing8x frames passed, retained first frame preserved.
- Extended hidden interop diagnostic to accept a full captured RGBA image with strict dimensions. Game capture1x684x416 and8x5472x3328 both pass all-pixel RGBA equality through Vulkan external memory and GL import on the producer/main context boundary; exit0. Logs generated/gs_interop_capture_1x and _8x. Test performs uploads/downloads for verification; production display is not benchmarked by this test.
- No cold start performed: active executable unchanged, candidate not installed. Hardware rasterizer remains offline; full production controller/menu/coherence and total-frame timing remain open.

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

## 2026-11-02 — live internal resolution / graphics menu (in progress)
- Owner cancelled allocator investigation: fixed separately, commit 1cd8abc. New request: internal 3D resolution up to8x,
  live gamepad menu, native UI/portraits/text, 4:3 or16:9. Final chord R1+SELECT (keyboard E+Tab), not Start.
- Sources/installers: tools/windows/{install_resolution.py,optimize_resolution_sampling.py,sfexa_graphics_menu.h}.
  Installer preserves preimages in generated/resolution_preimages; full runtime patch base remains unavailable.
- GS storage grids2/4/8 per axis; output integer1..8. 684x416 at6x=4104x2496, at8x=5472x3328.
  Non-PATH1 primitives keep native raster+attribute grid; game-owned RAM, texture assets and savestate schema unchanged.
  Presentation supports all multipliers, native movie/art crop, 4:3 center crop of existing expanded camera surface.
  Window minimum uses native dimensions, not the high-resolution framebuffer dimensions.
- Added real Vulkan GPU test test_resolution_gpu.cpp (build_gs_detail_replay.py --resolution-test), texture checkerboard UI
  compared pixel-for-pixel against1x; genuine mixed subpixel coverage on a depth-varying3D triangle. All1..8 and8->1->8 pass.
  Flat constant-Z triangle was correctly demoted by upstream UI heuristic; it was an inadequate3D fixture, corrected to varying Z.
  Menu input edge/hold/release/clamp and scaled aspect/movie tests pass.
- Cold run run_manual_20261102_200323.{log,err}, slot1 loaded130ms. Owner exercised resolution and aspect live.
  Owner reported excessive GPU load; NOT accepted yet. First implementation shaded full64-sample grid also at5..7,
  and each lane reduced64 colors. Fixed active NxN shading and phase-LUT exclusion of unused IDs;
  Wave32/Wave64 subgroup partial reductions combine once at converged workgroup end.
- RTX4070Ti SUPER synthetic GPU shading before/after8x:0.1156ms ->0.0578ms (about2x); UI pixel errors remain0.
  Logs generated/resolution_sampling_before.out, resolution_sampling_after_v3.out. Real-game performance still to verify.
  Optional PS2X_RESOLUTION_PROFILE emits per-stage GPU timing t0..t8 (Shading=t6, VSync=t8).
- Previous accepted runner backed up as previous.20261102_194046_008.exe; first resolution version backed up as
  previous.20261102_201629_148.exe. Owner closed first run. Current build/profile test ongoing; do not declare completion.
  Need package generated shader changes/build workflow, resolve installer coexistence with sfexa-side-gs.patch,
  cold-test optimized build and obtain owner's GPU/visual result. Nothing committed.

- Owner explicitly forbids agent-initiated savestate loads: launch original runtime from the beginning through bat. run_current.bat clears PS2X_STATE_LOAD. Restored pre-feature exe hash verified; the diagnostic rollback launch was still wrong because it auto-loaded slot1. Must restart normally after owner closes that window; no further state manipulation.

- Continued goal: owner still sees high load and slowdowns above3x after storage fix. Captured a live frame without input/state and replayed6982 packets: shading1x2.3265ms,3x10.6035ms,4x14.0657ms,8x45.8097ms. PCSX2 source investigation confirms enlarged hardware color/depth targets plus ordinary draw calls, unlike our compute SSAA path. Details/sources/verification limits: notes/resolution_rendering.md. Owner additionally requested AF Off/4/8/16; implementation pending. Current run run_manual_20261102_205102 boots normally, menu retained, no automatic savestate load. Goal remains incomplete.

- Owner reiterated binding architecture: native recompilation port; everything that can move to host must move. Recorded in AGENTS.md. Compute-GS SSAA is rejected as the architecture for high resolution. Offline corpus now contains actual positions, vertex attributes, textures metadata and83 state combinations over19946 primitives; 7663 host main opaque triangles share one state. Files generated/hw_trial_capture/frame.{bin,json}. Preparing native hardware rasterization prototype; current game binary is not changed by these offline tools.
# 2026-11-02 — renderer selection requirement and offline hardware diagnostics

GPU display transport investigation resolved two isolated defects. Original hidden interop source failed GL1285 for1x1..684x684 imports. Controlled image-usage/dedication variants did not fix it. Minimal raw Vulkan buffer and128x128 image exports, including matched dedicated allocation, imported successfully (gs_interop_raw*.out); the failure was not a general GPU capability or minimum image-size limit. Comparing call order found original GL::import closed the NT handle before checking GL import. Moving GetError before CloseHandle made actual GSGLInterop image/semaphore import work. A/B gs_interop_handle_order.out then proved imported RGBA exact but final alpha blending was black foralpha0 and half intensity foralpha128. Texture-local GL_TEXTURE_SWIZZLE_A=GL_ONE restores exact RGB, preserving internal GS alpha and avoiding global GL blend-state changes.

Staged narrow source fix in gs_interop_fix.py and patches/sfexa-gs-interop.patch, with preserved generated/gs_interop_fix/gs_gl_interop.original.cpp and idempotent source transform. Default command stages patch only; --install remains unused. git apply --check against actual external runtime tree succeeds. Open upstream PR search attempted for interop/Win32/OpenGL; no existing matching fix was confirmed, filtered GitHub pages unavailable. Nothing published or committed.

Verified exact full RGBA transfer at684x416 and5472x3328 with opaque final RGB foralpha0/128 (gs_interop_native.out,gs_interop_8x.out). Extended harness to6 changing-color frames,alpha0/128/255,2-slot reuse and repeated host-frame Acquire/Release. Separate producer-thread test uses its own shared hidden GL context and registers Granite thread index0, matching serialized runtime device entry. Clean8x run passes without GL/Granite errors (gs_interop_registered_8x.out); earlier thread-registration warnings were fixed. Machine-readable assertions in generated/gs_interop_fix/equivalence.json. Diagnostic GetTexImage/readPixels downloads are verification only, not proposed presentation operations.

Important integration boundary: actual gs_frontend.cpp invokes backend Present on GS latch thread; ps2_runtime.cpp acquires/releases GPU texture in main GL loop. Existing interop assumes a current GL context during creation/resize/copy. Hidden cross-thread test provides one explicitly, so production must integrate shared context ownership and retirement before enabling it. Fix not installed; no runtime exe, source, launch env, owner window or state operation changed. This GPU-resident path still copies one image locally on GPU; it removes CPU readback/alpha loop/GL upload, not all GPU copies. Full GPU-frame profiling remains pending and4.29ms raster timing is not a whole-game result.

Owner requested an architecture audit of the native recompilation approach. Retaining GS command semantics with host hardware draws, target/display-address tracking and swapchain presentation is compatible with static recompilation; direct game-material submission is not a mandatory prerequisite. Our late screen-space GS input is less high-level than matrix-level HLE and retains coordinate quantization. Existing static EE basis is solid; EE/IOP runtime-service parity is incomplete and not fully audited in this pass. No code copied from external projects.

Display-path audit found actual default runtime readback/map/CPU alpha loop/GL reupload;8x5472x3328 RGBA is72,843,264bytes. This must be included in performance work, so the4.29ms frozen-scene raster measurement cannot establish frame-budget success. Added build_gs_interop_test.py and test_gs_interop.cpp to test existing GSGLInterop in a self-owned hidden GLFW window, never the game. First run fails external import GL1285; instrumentation in a generated source copy identifies1x1 Vulkan external memory import(size512,offset0,global allocation), before semaphore import or sampling. Therefore alpha-swizzle explanation remains an unverified hypothesis. Probe outputs gs_interop_test.err/gs_interop_probe.err. No external runtime sources, owner process, launch settings or savestates modified. Original full-frame GPU profiling task remains pending; audit redirected the next step to GPU-resident display transport.

Recovery and frame lifecycle follow-up: recovery.hpp detects actual first complete overwrite from compiled DrawList, requiring full sprite geometry/scissor, unconditional tests, no texture/blending/discard and full relevant write masks. Dirty resources stay retained but blocked until this operation. New color/depth targets now start needing initialization too, preventing undefined content after scale changes. Negative tests against actual corpus clear reject partial scissor/geometry, DATE/textures, conditional depth and incomplete write policies. Real page512 write on first repeated frame falls back, next complete clear recovers exact hardware1x/8x (recovery_equivalence.json); initial-seed guard runs pass. Arbitrary partial memory seeding remains open.

Both-buffer/controller work: sidecar now compiles batches for host512 or655 and chooses the requested cached DISPFB with shared Z storage, not merely the most recently drawn image. Mixed-buffer single batches decline until correct primitive scheduling exists. Synthetic remapping of repeated captured frame512->655->512 and matching DISPFB passes1x/8x with all bytes identical to expected hardware outputs (alternate_equivalence.json). This is a resource/lifecycle test, not evidence from a real alternating animation.

State::configure changes scale/AF without device recreation and caches AF samplers. Corrected AF region clamp while retaining unsnapped gradients for host textureGrad. Offline same-device scale1->8->4->1 and AF Off->4->8->16->Off pass against independent frozen references; opaque portrait ROI unchanged for AF. Evidence live_settings_equivalence.json; these settings are not yet connected to game menu. Reference scope is still frozen scene/metadata replay.

Unsupported-state contract/fallback: explicitly flagged unimplemented framebuffer formats, scanmask, GS triangle-AA, AA-line depth writes, fixed non-sprite attributes,PABE,dithering,color-wrap plus existing unsupported states. Sidecar now declines those batches before recording, marks color/shared depth stale and keeps ordinary compute, rather than throwing from recorder or presenting partial hardware output. Recognized runtime_error from pass adaptation is treated similarly. Contract is not exhaustive. The stronger check exposed45 actual AA lines previously rendered through a plain-line approximation.

Implemented AA lines as dominant-axis two-native-pixel quads with triangular coverage, coverage alpha and forced GS blend policy; AA depth-write cases still decline. Current1x RGB MAE0.318873941,RMSE1.019526864,exact69.4697%,max78; >16 count73,>32 count25,>64 count2. Prior MAE0.333067/>16 count209 was before this fix. Warmed frozen8x GPU draw~4.29ms, not full-game cost. aa_line_precision.json and native_hw_aa_reference8.out retained.

Injected unsupported PABE only into sidecar metadata for diagnostic frame1 (ordinary GS unaffected), replaying3 frames at1x/8x. Frames0/2 match updated AA hardware reference byte-for-byte; frame1 matches ordinary compute reference byte-for-byte. Recovery occurs after actual complete clear. Assertions unsupported_equivalence.json; logs native_hw_unsupported_test.{out,err}. Known host-format pass before main clear still declines and then main5 passes recover/render. No owner game executable/process/state operations; no deployment or cold-start claim. STATUS active section rewritten to remove superseded contradictory resume claims.

VRAM write tracking: generated offline renderer now notifies copy_vram PageRect damage and flush_host_vram_copy's256-byte blocks. TargetCache computes CT32/24/Z32/24 page footprints(64x32) and16-bit footprints(64x64), including page stride/wrap. Unknown formats are conservative. Invalidated color/depth resources retain initialization/content but require seeding; presentation and further hardware draws decline stale resources until recovery. invalidateAll also marks outstanding shared entries dirty before dropping map ownership. Reseeding/recovery is still unimplemented; this fallback protects correctness and is not a completed performance solution.

Canonical alias review found actual existing sideContext remaps FBP0/104 to512/655 and ZBP208 to798 (generated gs_interface_transfer_tails.cpp around3133..3144). External writes to canonical color pages0..103/104..207 and depth208..311 now invalidate corresponding expanded targets. Initial independent-page test used300; that is canonical depth, so it was superseded by400 after this review. Generic physical-page cache tests still legitimately use300 outside physical expanded buffers; those do not claim alias behavior.

Real write tests use gs.map_vram_write/end_vram_write and a known CT32 pixel in offline replay VRAM only. Writing physical page512 invalidates hardware and fallback RGBA is byte-identical to ordinary-GS control with the same write; changed pixel17,13 is RGB171,52,18. Canonical page0 and208 writes also choose ordinary GS and match its full frame. Page400 texture-only write preserves exact hardware output. Checks in generated/hw_direct_replay/vram_alias_equivalence.json; logs native_hw_vram_alias_test.out. Normal captured frame still selects hardware. GPU cache page-damage/wrap/shared-depth tests pass at1x/4x/8x(native_hw_cache_damage_test.out). Owner game/executable/state remain untouched.

Scanout integration gate: added direct_replay::present to the generated offline player after ordinary gs.vsync. It resolves active DISPFB through the existing host-page mapping and accepts only the captured matching framebuffer, one enabled circuit, zero DBX/DBY, RGB-compatible PSM/stride and progressive matching internal dimensions. It preserves original CRTC mode metadata for aspect correction, transitions host color attachment to shader-read layout and substitutes the image. Multi-circuit/unsupported/missing-buffer cases preserve ordinary GS output. Added explicit restoration after offline readback and attachment transition before subsequent rendering; finish uses tracked layout.

Built and ran guarded1x/4x/8x scanout plus alternate front-buffer fallback (native_hw_present_guarded.out / native_hw_present_guarded_scales.out). Every presented RGBA byte matches corresponding hardware renderer output. For original frame.gs, DISPFB front104 maps655 while sidecar has only selected512; presentation correctly declines replacement. The fallback's entire ordinary GS output is byte-identical to a paired run with override disabled. Assertions recorded in generated/hw_direct_replay/scanout_equivalence.json. No claim of supporting both rendered buffers yet: current direct sidecar still builds selected captured512 target only. Actual frame sequencing, external VRAM writes/invalidation, resize seeding, both-buffer drawing, feedback and production runtime/menu integration remain open. Game untouched, no cold-start/state operation.

Target lifecycle preparation: added native_hw/target_cache.hpp. Color target identity includes framebuffer base/stride/format/native dimensions. Depth identity includes depth base/format AND framebuffer stride/native dimensions; shared depth is reused across different color buffers with matching storage. Current scale replaces prior entries rather than accumulating all past scales. Readiness gates presentation; explicit framebuffer/all invalidation prevents returning stale entries. Actual VRAM-write hooks and complete-frame seeding after resize remain pending. No claim those are solved by an API alone.

Command recorder now supports independent depth load/clear, allowing a newly allocated color target to load an existing shared depth buffer. Direct offline sidecar uses actual batch framebuffer/depth metadata to acquire cached resources and tracks initialization per resource. Native1x output remains byte-identical. Added offline test_target_cache.hpp verifying actual GPU resource identities, same-target reuse, color separation/shared depth, invalidation,1x->8x resource dimensions/readiness, scale sharing and stride isolation. All checks passed in1x/4x/8x runs (native_hw_cache_invariants.out);8x draw sample4.2476ms, not full-game timing.

Repeated cached direct GS replay1x/4x/8x (native_hw_cached_direct_scales.out): every hardware output byte matches corpus renderer and normal GS output remains byte-identical to original reference. Sidecar still draws selected captured buffer alongside compatibility compute. Proper scanout buffer selection, VRAM-write invalidation, resize seeding, frame lifecycle and actual presentation replacement are open. No changes to owner runtime/process/state.

Direct actual-texture gate: added native_hw/direct_replay.hpp, shared prototype device_features.hpp, and --hw-direct mode in build_gs_detail_replay.py. The mode compiles a generated copy of GSRenderer with a sidecar call after bind_textures, then binds GS textures again before normal compute work. Player requests dual-source blending through the existing prototype factory. Original vendor tree and game executable are untouched. Sidecar consumes actual RenderPass arrays/GPU image views and records ordinary host draws in the existing direct command buffer; only final offline image is downloaded for comparison. No game code, inputs or savestates execute.

Built custom offline replay successfully and ran drawn-buffer capture through direct1x,4x,8x. Every RGBA byte matches corresponding frozen-texture host renderer output. Separately enabled normal GS output and verified all RGBA bytes match original reference_draw_0_684x416.rgba. Assertions recorded in generated/hw_direct_replay/equivalence.json; logs native_hw_direct.out and native_hw_direct_scales.out.1x RGB metrics remain0.333067411,max78. This verifies actual texture ordering/binding coexistence on the captured frame, not live-game replacement or total GPU reduction. Sidecar still runs alongside native compute reference; no misleading whole-frame timing claim.

Located actual Software backend for requested selection: GSCpuBackend in ps2xRuntime/src/lib/gs/gs_cpu_backend.cpp with Submit/Present, transfers, VRAM snapshots and rasterization; gs_frontend.cpp includes it. Startup PS2X_GS_BACKEND=cpu handling in ps2_runtime.cpp around1002. Future in-menu Software mode can reuse this actual CPU renderer; live migration of frontend/register/VRAM/transfer state still requires implementation/verification. No runtime startup or owner process changes.

Extracted GPU command recording into tools/windows/native_hw/command_recorder.hpp. API takes caller-owned command buffer, DrawList, vertex buffer, target color/depth/snapshot images and program/samplers. Supports explicit clear vs load and one-time snapshot initialization. Validates dimensions/formats/scale and refuses DrawLists reporting unsupported states before recording. It neither submits nor waits nor maps/reads back resources. Device/context lifetime and queue synchronization remain caller responsibilities.

Trial now calls shared recorder. Rebuilt1x/4x/8x successfully in native_hw_trial_recorder.out. Added SFEXA_HW_TRIAL_SPLIT_PASSES diagnostic: each original captured GS pass gets its own DrawList/vertex buffer; all are recorded sequentially in a single frame command buffer, clearing only first active pass and loading color/depth thereafter. No per-pass CPU fence. All1x/4x/8x repeats succeeded in native_hw_trial_split_passes.out;1x byte-identical to pre-extraction native_coverage_precision.png.8x warm sample4.2476ms. This verifies preservation across corpus batch boundaries, not actual live GS queue/texture synchronization.

Inspected next hook point: GSRenderer::flush_rendering binds textures at gs_renderer.cpp:3261 before bind_frame_resources/allocate_scratch_buffers, original compute rendering follows. A hardware sidecar there must restore original compute descriptor/state after graphics recording and enable dual-source feature properly. Existing offline custom-renderer-object workflow in build_gs_detail_replay.py can test direct actual-texture replay without modifying vendor source/runtime executable. Actual hook/target cache/VRAM coherence/presentation/menu integration remain pending. No owner process or state changes.

Integration preparation: extracted the reusable state/geometry compiler into tools/windows/native_hw/draw_list.hpp. PassView borrows command arrays via spans; BuildSettings takes dimensions,1x..8x scale, AF and framebuffer base explicitly (the captured scene's684x416/FBP512 remain only trial arguments). Added input count/state bounds checks. Corpus IO and guest controls are absent from the module.

Added tools/windows/native_hw/live_pass.hpp to consume actual RenderPass metadata, original vertex/primitive arrays and existing host texture image/views. Image/view references are retained explicitly through Granite reference counting; original view is preserved rather than substituting the default image view. No texture pixels are downloaded or reuploaded by this adapter. Callers must retain adapter/source command arrays through command recording. Initial compile caught protected reference_from_this; fixed using public add_reference plus adopted intrusive handles before any execution.

Offline trial now reconstructs RenderPass metadata from the corpus and passes it through LivePassInput to the shared compiler, keeping adapters alive until recording completes. Rebuilt/replayed1x/4x/8x (native_hw_trial_live_adapter_verified.out);1x RGBA output is byte-identical to the pre-extraction native_coverage_precision.png. MAE remains0.333067411,max78;8x warmed sample4.2516ms. This proves adapter/refactor equivalence for the captured corpus only. Actual command recorder extraction, live hook/target cache, VRAM coherence, presentation and renderer/scale/aspect/AF switching remain. No game executable/process/state changed; no cold-start claim.

Native UI coverage at high scale: ordinary non-sprite triangles/parallelograms with native UI policy are now dispatched as host bounding-rectangle triangles. Flat original vertex positions feed exact integer edge tests at native-grid samples in the fragment shader, with top-left inclusion. Original STQ/color/fog planes remain intact; color input changed to float4 to avoid clipping extrapolated rectangle-corner colors. Sprite path retains prior native-grid coverage/STQ correction. No image-coordinate special cases or guest-memory changes.

Rebuilt and replayed1x/4x/8x successfully (native_hw_trial_native_coverage.out).1x output/metrics match prior coverage result exactly: MAE0.333067411,RMSE1.296029392,max78,exact69.4680%,2 pixels>64.8x warmed~4.25ms. Selected diagnostic native-grid comparisons: portrait ROI(290,24)-(329,60) all samples exactly match1x; arcB(367,15)-(368,19) exact; arcA(311,12)-(312,19) max1,92.19% exact samples; native text ROI max5 remains. These ROIs validate the specific corrected masks, not all UI or all game scenes. Native depth-plane sampling for sloped UI, other captures, alpha/blend precision and live backend integration remain open. Current runtime untouched; no cold boot or state operation.

Coverage precision follow-up: enumerated all15 pixels with max-channel error>64. Eleven were portrait-arc mask errors at x311/367,y12..18; per-primitive corpus inspection identified non-axis-aligned untextured UI triangles, whose geometry was incorrectly rounded. Restricted native coverage rounding and STQ-plane adjustment to sprites. Full-frame1x MAE0.333067411, RMSE1.296029392, exact69.4680%, maximum78; >16 count209, >32 count87, >64 count2, >128 count0. Remaining large errors at effect/edge pixels; no coordinate-specific runtime special cases introduced. Non-sprite UI triangles at high scales still need a native-grid coverage policy, so scope remains incomplete.

Ordinary float blending differs from GS integer arithmetic. Tested a source-color bias before fixed-function blending, compensating the blend coefficient. The experiment worsened MAE to0.856624 and exact fraction to9.18%, despite reducing some smaller high-error counts; rejected it rather than accepting a metric trade. Retained rejected shader under generated/native_hw_trial/rejected_blend_rounding.frag, restored the measured coverage implementation and launched its1x/4x/8x verification (native_hw_trial_coverage_verified.out). No game executable, process or state operation.

Further precision work: retained single-context initialization, added prototype DeviceFactory to enable dualSrcBlend on actual device creation without replacing queues. All1x/4x/8x repeats completed (native_hw_trial_alpha_factory.out). Fragment output0 now stores GS alpha byte/255 with FBA bit OR128; output1 supplies source alpha/128 independently. Destination-alpha blend draws use exact snapshot-based equation, preserving destination-alpha normalization. This reduced MAE1.094415->0.840972 and >64-error pixels1233->566. Integration must add proper Granite feature bookkeeping; prototype factory currently changes actual device features only.

Found native UI snapping displaced the texture-coordinate plane when rounding coverage vertices. Preserve the original affine STQ gradient and evaluate it at rounded coverage positions instead of stretching the atlas onto the new rectangle. Rebuilt1x/4x/8x successfully (native_hw_trial_ui_plane.out). Full RGB comparison: MAE0.340126659, RMSE1.579894741, exact69.4567%;90/95/99th pixel max-error percentiles1/2/7; >16 count274, >32 count105, >64 count15, >128 count11; maximum232. Complete error map retained; no masks/registration excluded any pixel. 8x warmed draw sample4.2445ms including DATE snapshots, frozen-texture scope only.

Native-grid diagnostic compares1x pixels to all64 corresponding8x samples: opaque portrait rectangle(290,24)-(329,60) matches exactly. Selected HP/MP rectangle has98.87% exact host pixels but maximum255; text rectangle has68.78% exact, maximum5 (background/transparency and edge work remain; no broad equivalence claim). The renderer remains offline and current game was not restarted/modified. Next: remaining blending/raster/edge precision and integration/resource lifetime, feature negotiation, live renderer/scale/aspect/AF switching, real cold boot/performance checks.

Owner precision requirement: reduce reference RGB error as far as possible. Added a reproducible comparison script (tools/windows/compare_native_hw_frame.py) reporting MAE, RMSE, exact pixels, maximum error, percentiles and threshold counts plus amplified error map; compares all pixels without masking or registration.

The dual-source blend experiment attempted exact GS alpha byte storage separate from source blend coefficient and FBA. DeviceFactory initialization first failed queue selection; separate-instance-owner initialization then stalled in submission (all diagnostic threads waiting; no new frame). Stopped only those explicitly identified offline native_hw_trial.exe processes and their launcher; no game operation. Experimental sources preserved under generated/native_hw_trial/experimental_alpha.*. Restored single-context renderer and verified1x/4x/8x in native_hw_trial_precision_baseline.out. Alpha fidelity remains open; no successful dual-source claim.

Implemented native coordinate quantization (four fractional bits), per-mip region clamp including texel centers, and explicit quantized trilinear interpolation in host fragment shader. Rebuilt/replayed1x/4x/8x successfully: native_hw_trial_texture_precision.out. RGB MAE1.094415, RMSE7.765622, exact68.1424%; pixel max-error percentiles90%=2,95%=5,99%=22;1233 pixels above64 and277 above128, maximum255. Prior DATE snapshot MAE2.684159, exact46.837%. Error map shows remaining strong effect/edge and shield-detail errors; do not declare visual equivalence. Warmed8x GPU draw ~4.38..4.41ms including snapshot passes, frozen textures only. No runtime installation or cold boot performed.

Follow-up experiment: corrected corpus flat-color selection (attribute0), sprite fog, texture-combiner clamps, and Vulkan unconditional depth writes. Flat-color correction alone did not resolve the frame's dark models (MAE remained9.964). Diagnostic omission of DATE primitives restored model brightness but broke radar/UI masks (MAE5.009), proving DATE semantics matter rather than permitting those passes to be dropped.

Implemented real destination-alpha test using a read-only host image snapshot. Each DATE primitive ends the render pass, copies only its clipped bounding region from the color target with explicit layout/access barriers, resumes loading color/depth, and samples destination alpha in its fragment test. DATE primitives cannot batch across overlapping alpha updates. Vertex data now lives in an explicit host-GPU vertex buffer so render-pass restarts restore bindings. No software raster loop was introduced.

Rebuilt and replayed1x/4x/8x successfully (generated/native_hw_trial_date_snapshot.out). Compared all684x416 RGB pixels to reference_draw_0_684x416.rgba: MAE2.684159/255, exact46.837%, any-channel error>64 at1.720% of pixels. Models are no longer dark; remaining visible shield/UI/edge differences prevent acceptance. Hardware8x GPU timings with DATE snapshots ~3.70..3.97ms (one4.19ms sample). This remains frozen-texture offline evidence; no claim about whole-game frame budget. FBA/alpha storage precision and framebuffer feedback still need explicit coverage before integration. No live game change, no savestate operation, no cold-start claim.

Owner requires retaining Software / Hardware selection in the graphics menu, alongside 1x..8x internal resolution, 4:3/16:9 and AF Off/4x/8x/16x. This is a pending requirement, not a working selector. Existing compute-GS must not be mislabeled as CPU software rendering.

Original offline Vulkan hardware trial uses ordinary triangle draws and color/depth targets. Warming and waiting for timestamp availability gives approximately 0.05ms at1x,0.61ms at4x,2.35ms at8x for the captured scene draw workload. Full-game costs are not included. Image correctness is not accepted: models are too dark and destination-alpha test is unimplemented. Five diagnostic outputs (texture identity, fog, texture color, vertex color, source alpha) completed; composite generated/native_hw_trial/diagnostics.png confirms textures contain model detail while model vertex-color output is dark. Further diagnosis is needed before assigning causality or integration. Current game executable was not changed by this offline experiment, and no savestate was loaded.



## 2026-11-03 � hardware front-buffer copy; live candidate REJECTED
Owner confirmed previous filterfix candidate still did not change resolution. Its run105411 rendered source512 but never presented host655. Native game copy is a textured sprite from canonical0 to104, host512 to655, before the new scene is drawn. One-frame frame_draw.gs tests selected512 and missed this actual presentation path.

Added source provenance at GSRenderer::create_cached_texture: view pointer+cookie, TBP0+host_base_offset, TBW, PSM, crop, levels and TEXA. Renderer resolves valid distinct cached CT32/24 targets and samples their actual GPU color image; unsupported/dirty/alpha-unknown sources retain compatibility. CT24 TEXA TA0 supported; AEM remains fallback. Full unconditional overwrites can recover validity after preceding partial draws; source-alpha128 copies recognized only with proven vertex/TCC/TEXA conditions. Added regression checks.

Crucial Vulkan bug: ImageCreateInfo::render_target does NOT include SAMPLED usage. Added VK_IMAGE_USAGE_SAMPLED_BIT for cached colors and recorder guard. Without this flag sampled descriptors were invalid (shader textureSize reported512x512 instead of2736x1664; legacy descriptor path returned0). Descriptor-set relocation, explicit views and prefix-draw omission did not fix it and were removed. No Granite change.

Offline sequence repeats validated dump event body four times without reloading state: sequence1/4/8 outputs host655 at684x416,2736x1664,5472x3328 from second frame. RGB frames2/3 stable;4x/8x contain275374/277478 native blocks with subpixel detail. Frozen point core images1x/8x byte-exact; cache/recovery tests pass. These are limited offline checks, NOT game acceptance or full accuracy proof. Diagnostic RGBA preview appeared black due CT24 alpha; RGB intact, frontend already disables blend for scanout.

Separate candidate native_hw_candidate_frontcopy SHA256192177A463745153B648B8D80EB3A252FD7D0D70465B5CDB6550C9BD5A34E974 launched through run_current.bat, no savestate, PID15208 logs run_manual_20261103_144627. Actual scales1..8 reached host scanout. Owner REJECTED visuals: seams everywhere, native texture filtering missing, window/game area grows instead of expected scale behavior. Do not mark this candidate accepted or promote it.

Live log confirms window grew to5177x2912. Frontend used global presentedScale while holding a previous GPU frame: during scale transition native fallback sets global1 while old high-res frame remains retained, inflating window minimum. Staged follow-up derives raster scale from retained frame dimensions, independent of requested/applied/current scale; invariant minimum test across1..8. Also removed menu Off -> forcePoint override of GS samplers. Game filtering must remain game-controlled; menu Output bilinear controls final GL output only (default Off). Seams not yet independently diagnosed on owner's live frame; computer-use snapshot attempt found no runtime window. Follow-up candidate being built, not launched/accepted. No owner window closure/input/savestate action performed by agent.

Upstream PR search attempted for framebuffer texture/descriptor fix; web tool returned403, no matching upstream fix verified. Full runtime patch not regenerated; active external source/exe untouched.


## 2026-11-03 � live seam diagnosis and hardware-frame counter
Presentationfix candidate5CBC01AD... launched PID20788 run_manual_20261103_145449. Owner still reports black seams and nonworking game FPS. Computer-use read-only screenshot confirmed numerous vertical/horizontal cracks in hub geometry at3x, game counter0. No game input sent. Captured actual GIF+initial/final GS state through generated/ctl_blockers/gif.req; copied to generated/seam_scene_capture. This is diagnostic GS capture, not loading/changing an EE savestate.

Confirmed second graphics defect: PrimitiveAttribute.bb is a native-sample tight bounding box intersected with SCISSOR, not the true SCISSOR. GSInterface ceil/floor native bounds clip subpixel host triangle coverage, opening seams at>1x. Staged GSRenderer header adds only a method (no fields/layout change); staged generated gs_interface_transfer_tails.cpp records actual per-primitive GS scissor into device-owned Renderer. Ordered host batches carry that metadata, consumed/erased after use. Host world geometry at>1x uses real scissor with conservative geometric ROI for DATE/mask snapshots; native1x and native-grid UI keep prior bounds. No blanket scissor expansion or guessed border padding.

Same captured sequence replayed with original GSInterface (no scissor metadata, native-bounds probe) vs staged interface. At3x94461pixels change,500 formerly near-black pixels become colored; before/after previews show wall/pillar cracks removed. Captured1x before/after RGBA byte-exact. Selected opaque portrait ROI at3x byte-exact. Tests also check true5..6 scissor remains restrictive and native/UI coverage unchanged. First-frame compatibility fallback remains expected until source buffer has real host content.

FPS root: GS::latchHostPresentationFrame increments distinctFrames only by hashing frame.pixels; GPU interop has empty CPU pixels. Added Renderer render-work epoch and notePresentation monotonic frame count; repeated host presents without new GS draws do not increment. Backend publishes this counter; hardware HUD/log/pacing use it, compatibility CPU path keeps old hash counter. This counts GS-drawn frame updates, not a GPU pixel-identity hash. Copy-only/movie frames not independently validated. Four-frame capture reports1,2,3,4; duplicate notePresentation assertion passes. No GPU->CPU readback added.

Upstream PR search through GitHub connector succeeded: open scissor results#185 and#152 concern privileged-register programming, not host fractional bounds; GPU fps query returns none. No matching fix identified.

Candidate generated/native_hw_candidate_scissorfix/ps2EntryRunner.exe SHA25616A816134F69D09F7B20BB7B7E77AE52822A012A6436859A04100A47472F65F9 built and linked separately, cache/recovery/scissor and retained-frame presentation minimum tests pass. Owner explicitly closed game; CIM empty; cold launched through run_current.bat with PS2X_HOST_HW1, no savestate, PID24676. Await live validation of seams, texture filtering, scale framing and counter. Do NOT mark accepted yet. Software/Hardware selector, full4:3 integration, accuracy/performance breadth remain open.


## 2026-11-03 � R2 map performance, high-resolution PSMT8H outlines, AF investigation
Owner confirms black seams gone on scissorfix16A81613..., but reports very low FPS, blocky outlines, R2 map slideshow, and no visible AF sharpening despite menu values changing. This supersedes earlier limited offline success: scissorfix is not an accepted renderer. Read-only computer-use capture of R2 showed ~6 host FPS/373ms and GPU100%; no input sent. Captured actual R2 native GIF/GS into generated/map_scene_capture; hub/character stream retained in seam_scene_capture. Captures contain multiple logical game updates (e.g.23 front-copy passes across3 repeats): do NOT divide counters by3 and call that per-game-frame cost.

Performance root: recorder copied destination and ended/restarted render pass before each DATE primitive, even when following primitives only wrote RGB and read unchanged alpha. Three repeats of captured R2 stream:253001 draw records,252103 snapshots,114948135 snapshot pixels, profiled CPU1374.284ms. Added conservative native8x8 tile per-channel snapshot validity: copy whole dirty tiles, invalidate only written channels. DATE reads A; destination-alpha arithmetic/partial masks conservatively read all channels. No frame reordering or disabled mask tests. Deferred GPU draw batching flushes before any snapshot refresh; compiler may merge adjacent equal states only if their writes cannot alter snapshot-read channels, updating union ROI. Final:3267 GPU draws,46 snapshots; tile-copy area21130560 pixels at3x. Output of snapshot/batch optimization BEFORE palette change is RGBA byte-exact for all3 captured repeats. GPU host-raster tag drops from~35.554ms/recorded iteration to~0.285ms; this is instrumented raster-region timing, NOT full-game FPS. Measured final map replay CPU52.956ms for the3-repeat stream after metadata batching, not per game frame.

CPU overhead: per-primitive map-node scissor storage replaced with per-reserved-buffer contiguous clip batches, indexed by primitive number. New callback signature adds a nonvirtual method only, no vendor class fields/ABI size changes. Batch removed after GS flush. Renderer serialized by backend. Output matches scalar scissor callback byte-for-byte on all3 established hub frames. Native1x coverage and UI remain unchanged.

Outline root: PSMT8H(27) texture at host framebuffer512 (TBP16384,TBW11) was still decoded from native compute-GS alpha; models/colors were high-resolution but their palettized alpha-mask effect was native-sized. Added generic host framebuffer PSMT8H+CPSMCT32 palette lookup. Snapshot1024-byte CLUT bank on GPU during native upload_texture at the actual palette generation; no CPU readback and no later reuse of mutable bank. CLUT is51216-bit entries: low256 then high256, CSA bank clamp mirrors native decoder. Fragment shader expands palette BEFORE bilinear filtering. A source feedback pass can use a full GPU color snapshot only when every primitive preserves alpha; otherwise retain compatibility. PSMT8H host effects use high-resolution alpha and stop native-grid snapping for that framebuffer postprocess; asset UI remains native-grid. Other palette formats stay compatibility.

GPU test: all256 indices exact RGBA for CSA0,1,15,31. Cache/recovery/true-scissor/channel-tile tests pass.256 alpha-test/AFAIL/PABE/destination-alpha/partial-mask/CT24/depth cases exact at1x and8x. Frozen ordinary corpus RGB remains MAE0.128317589 vs native reference, max59 as before. New palettized outline vs previous native-alpha path at1x has RGB MAE0.000319810, max2; opaque portrait ROI at3x byte-exact. Captured high-resolution contours visibly finer in diagnostic crops; owner acceptance pending.

AF: owner confirms menu values change but slanted texture sharpness does not improve. Backend replay atAF0/4/8/16 produces different images (1x143792/145540/145771 RGB pixels change fromOff) and selected opaque portrait stays exact; this alone does NOT resolve user's visible-quality complaint. Close-floor ROI at3x differs little and4/8/16 almost match there. Analytical triangle footprint diagnostic finds minification eligible triangles at1x/3x/6x; no conclusion that AF is unnecessary. Sampler setup verified anisotropy_enable true, supported feature enabled, max capped to device limit, actual replay logs requested16/effective16. Native stdout setting logs buffered and unsuitable for live proof. New unbuffered stderr host-sampler logging reports requested/effective AF. Host-output logging now also notices hardware-vs-compatibility changes at1x (previously both actual scales1 hid the change). Need owner AF16 and live applied-mode validation plus appropriate texture ROI comparison. Do not claim AF fixed.

Separate candidate native_hw_candidate_map_contour/ps2EntryRunner.exe SHA25635516626B2369BF834494F29D1B80C5473E773B6D547A46D1C7561D37BC8933C built with all above changes; active accepted exe/external source untouched. No launch yet as of this entry: asked owner to close current game. Next cold boot throughrun_current.bat only, then real FPS/R2/contour/AF checks with offline GPU tests stopped. Fullsfexa-runtime.patch not regenerated. No savestate loaded or owner window closed by agent.

Upstream follow-up: open search GS performance returns#285 (GS performance patch1); its paraLLEl-GS backend was already ported here (patches/README.md, older log entry). No matching fix for this custom host snapshot/palette path. Anisotropic search returns none. Owner explicitly confirms AF values change but slanted texture clarity does not improve; AF issue remains open beyond the instrumented backend checks.

2026-11-03 17:02 MSK: owner replied closed. CIM confirmed no runner; candidate35516626... hash verified. Cold launched native_hw_candidate_map_contour through run_current.bat, PS2X_HOST_HW1, no savestate, PID29204, logs C:/sfexa/run_manual_20261103_170203.{log,err}. Startup reports host hardware attached; native640x448 compatibility then actual684x416 hardware1. Await real R2 FPS/outline check and owner AF16 selection. No acceptance claim.

## 2026-11-03: character artifacts, depth experiment and presentation cadence
Owner reports artifacts on ALL characters (face/hair/clothes), AF still visibly ineffective, and GPU2700MHz even native; MSAA2/4/8 requested (pending, defaultOff). Live applied AF4/8/16 was logged, which does not prove visible-quality correctness.
Captured generated/toma_z_capture at17:24 via diagnostic GIF request. Inspection shows crouched player with face occluded, not the requested face-front pose; cannot use this capture to accept a face fix. Native1x hardware vs reference RGB MAE0.550781836,max50. Experimental integer-relative fragment Z rounding changed just one low-error pixel1x and no RGB pixels3x. Hypothesis not supported by this frame; reverted experiment from core (backup generated/depth_rounding_experiment; separate candidate_depth_probe never launched). Restored3x SHA25698AF9A6A... exact to pre-experiment capture.
Map replay profiling1x: host-hardware-raster0.038ms/iteration, compute shading0.113, binning0.018, triangle setup0.002; per-iteration scopes differ, not actual game-frame totals. Both native compute rendering and host raster remain active; naive compute removal would break texture/VRAM dependencies. No claim of native GPU-load fix.
Prior live logs confirm host~240 vs game~60. Candidate presentation cadence uses GLFW swap interval4 at240Hz (2 at120Hz,6 at360Hz), keeps interval1 on nonmatching monitor frequencies; adjusts measured swap duration back to physical refresh duration for existing guest-grid synchronizer. No timer-spin loop or driver power changes. Existing presentation/aspect/nativeUI checks + cadence cases60/120/144/165/240/360 pass. Full candidate links GLFW symbol. No matching upstream PR found for custom presentation cadence (open vsync search returned scheduler/movie/interlace unrelated PRs).
Candidate generated/native_hw_candidate_present60/ps2EntryRunner.exe SHA256C65865EA1ACF1AD60F8A2F33A3FC937DBEBD83D17C46E19D2F94F89C2C539D12 built separately. CIM confirmed previous runner absent; cold launched via run_current.bat, PS2X_HOST_HW1, PID11836, no savestate. Await cadence/GPU and visual validation. Owner closes window; external accepted exe untouched.

Owner rejects presentation candidate: smoothness WORSE. Live log confirms interval4 but host76-90 rather than60, guest pacing drifts61-64; most time moves into host.draw, indicating interop/presentation synchronization interaction. Candidate rejected. Removed interval changes/helper from production staging source. Do not reuse present60 candidate. Owner window remains untouched. Previous map_contour candidate is available to restore after owner closes.

Owner confirms game already closed; CIM shows no runner. Restored prior map_contour35516626... via run_current.bat, PS2X_HOST_HW1, from beginning, no savestate. Rejected present60 is not installed. Continue GPU-work/accuracy investigation, not interval changes.

Restore launch PID22416, logs C:/sfexa/run_manual_20261103_193223.{log,err}. New --omit-expanded-shadow-probe in build_gs_detail_replay.py compiles separate generated/hw_shadow_probe renderer; omits native compute shading only for expanded FBP512/655. Offline dependency experiment only, never linked into runner. Build passes; replay NOT run while owner game active (avoid GPU contention). User asked to leave actual face defect visible for a fresh diagnostic capture.

## 2026-11-03 19:36 capture and offline dependency/accuracy checks
Owner positioned scene; diagnostic GIF capture saved in generated/character_face_ready, captured19:36. Read-only sky screenshot shows player face-front live, NPC face and stippled silhouette visible, current8x; overlay host120, GPU73%,2685MHz,156.5W. This is8x evidence, not native-load evidence. No gameplay inputs. Owner then closed game, CIM confirmed no runner. Game remains closed.
GS capture spans multiple queued game steps: replay end pose is player bending; NPC face remains usable. Repeating event body three times corrupts textures on third replay even in unmodified native reference (VRAM transfer dependencies are not cyclic). Frame2 cannot prove accuracy of ordinary live scene. Frame1 reference and HW1 comparison RGB MAE0.651847635,max39, exact37.29%, only33 pixels error>16. This is image accuracy, not proof of highres character acceptance. Avoid repeat-body frame2 in future acceptance metrics; use single-pass captures/validated frame1.
Omitting expanded native shadow shading diagnostic changes2166557 RGB pixels on repeatedframe2, MAE23.66; textures/VRAM still depend on native writes. Not a production optimization. New --native-alpha-mask-probe holds native PSMT8H mask instead of hosthighres. NPC face unchanged; contour becomes coarser. This does not identify the face defect. Separate diagnostic include copy/renderer objects only; never linked to game.
Safe snapshot bounds optimization copies rectangle of dirty tiles within requested draw rather than entire draw. Channel read-mask now distinguishes partial-byte channels and actual destination blend operands. Character3x all3 replay outputs byte-exact to prior;1539 copies unchanged,20533824->20502720 pixels (~0.15% reduction). Not sufficient for reported load. Cache/channel tests rebuilt; GPU256 alpha/AFAIL/partialmask/DATE/CT24/depth combinations pass1x.8x pending. Sources not installed/cold tested; no new game candidate launch. All-character artifacts, native GPUload, AF quality and MSAA remain open.
Offline texture/primitive corpus generated/character_face_ready/passes.bin plus107 textures (~32MB). CPU trace near NPCface285,263: actual character triangles inpass2, FBP512, ZBP798,Z24, blend0x1a221a, flags0x200c3006, rawZ~17500-18100. These depths are far below24bit saturation; no basis to replace Z24 with Z32 as face fix.

Follow-up: map3x snapshot optimization outputs exact all3 vs final3 baseline; character outputs exact all3 vs pre-optimization (third repeated stream is known invalid for accuracy but equivalence still useful). GPU256 alpha/AFAIL/partialmask/DATE/CT24/depth combinations also PASS8x. Native-mask diagnostic does not remove NPC face features. trace_hw_capture_pixel.py now includes texture descriptor/info to identify actual source. Face candidate pass2 primitive24802 uses128x128 texture41; actual face artwork exported face_texture41.png. No source texture corruption identified. No production fix claimed.

## 2026-11-03: DATE constant-alpha mask batching
Owner supplied PCSX2 screenshot194956.png as desired appearance and reports12x with low GPUload. Full-STQ diagnostic changes pixels but does not remove captured NPC face defect; not integrated. Upscaled compute reference diagnostic also has artifacts/contour issues; it is not sufficient as acceptance against owner's emulator screenshot. No character fix claimed.
Found480 alpha-only DATE triangles in character corpus: blend0xa2380, FBMSK0x00ffffff, no depth writes, no texture; constant alpha mostly112(392triangles),0(44),35(24),17(20). Original snapshot cache conservatively copied before each overlapping alpha write. Repeating identical constant alpha is idempotent even if DATE would reject subsequent fragments: same final alpha, no RGB/depth side effects.
Implemented Draw.constantAlpha annotation only for untextured, fullalpha-only writes, uniform vertexalpha, no depth writes, no alpha-test/PABE/AAline. same() may batch identical-state/identical-output-alpha DATE draws. Different alpha, RGBwrites, depthwrites remain barriers; CPU invariants added. General alpha-mask batching, no character IDs or per-model hacks.
Character capture3-repeat: draws2011->697,snapshots1539->225; all outputs byte-exact1x/3x/8x (8x compare SHA hashes stored date_before8_hashes.json). R2 map3x all outputs byte-exact vsfinal3. Third repeated GS stream known not valid for accuracy acceptance, equivalence only. 8x host-raster GPUtag1.520->1.159ms/iteration (~24%); identical amount of work, not whole game-frame/FPS claim. CIM confirmed no runner/PCSX2 processes at measurement check. Full snapshot region/channel changes retained. GPU256 alpha/AFAIL/PABE/partial-mask/CT24/DATE/depth cases pass1x/8x; cache and presentation tests pass. No production face/AF/MSAA acceptance.
Separate candidate generated/native_hw_candidate_date_batch/ps2EntryRunner.exe SHA256F46833BD8BE404FA0D5FE99559FBD808AEDDA05E07034FC119681A7C222723F2 built, not installed over accepted exe. Previous swap-interval experiment stays reverted. Next cold start via run_current.bat, initial1x measurement and owner scene validation required.

Cold launched DATE batch candidateF46833BD... via run_current.bat after CIM no runner, PID27412, PS2X_HOST_HW1, no savestate. Requested owner ordinary game load and stationary1x field for actual GPU measurement. No offline GPU workloads left running. Character artifacts explicitly remain open.

Correction: nvidia-smi20:02:24..29 samples71-72%,2685MHz,150-153W were at8x per owner clarification, NOT1x. Earlier log1x read preceded setting changes. Do not cite these samples as native GPU-load evidence. Need contemporaneous applied-scale + GPU sample for native measurement.

CPU GIF transfer audit now maintains streaming tag bodies perpath across packet boundaries; native IMAGE uploads are not misread as tags. Synthetic split IMAGE with fake A+D/TRXDIR inside data and interleaved path1 real localcopy passes. Actual character capture11153packets has no incomplete tails:49TRXDIR host-to-local, zero local-to-local. Thus framebuffer copies in this capture are drawing commands, not native local-copy transfers. Earlier speculative canonical-framebuffer->snapshot VRAM-copy dependency unproven/not present here. Texture bindings include nativeCT24 block0/stride8, PSMT8H block0, reduced composite source6656/stride4; actual draw consumers still require profiled route/GS pass correlation. Owner runnerPID27412 remains open at last CIM; no offlineGPU replay run against live game.

Sampler audit: current captured textured primitives use maxMip0 (25773 maglinear and1910 nearest/untextured entries). Reference selects MIN filter only when mip LOD is active; missing MIN selection in trial.frag is a general future gap but does not explain this capture, so no unverified sampler change applied. Dependency_trace candidate and replay compile complete; livePID27412 still open at last CIM, offline replay deferred. Next action is actual source-route report after owner close, then replacing specific framebuffer consumers, not removing compute blindly.

Owner runner absent. Offline source-route trace character sequence3x found FBP512 direct CT24 and PSMT8H host substitutions; unresolved reduced-glow PSMCT24 source TBP30592 (FBP956), 3 draw groups, plus canonical CT24 TBP0 in 2 groups. FBP956 downsample reads expanded512 in compute-GS. Selective omission probe shows valid hardware frame1 byte-exact when omitting only FBP655 compute, and substantial error omitting FBP512. This isolates a redundant final-buffer compute write for this scene, not a production-safe global skip (native fallback still needs correct data).

Reduced-glow offline probe routes FBP956 through a native-sized 342x256 Vulkan target, with depth-independent overwrite and constant-alpha GT seed proof. Consumer CT24 TBP30592 now reports route2 (3 draw groups). Valid character frame1 at3x is byte-exact with and without expanded compute writes to both FBP512/655 when using host glow, SHA256 92879D72009821622732B6A1E0188CB77E53D072FD7AA422C66E2CD137D6B588. Against the old glow route it differs (RGB MAE1.74173, max168), so visual equivalence to desired appearance is unverified. Probe is offline opt-in. Canonical VRAM dependencies, fallback, GPU load and character artifacts remain open.

Reduced glow now preserves native-grid composite coverage, GS UV quantization and region clamps in offline mode. Character frame1 legacy-glow delta RGB MAE 0.278->0.195 at1x (max15->8), 1.742->1.190 at3x (max168->140). Selected face ROI3x MAE4.64->3.30, max120->79 vs legacy. Both character and R2 map frame1 at3x SHA exact with/without expanded512/655 compute writes under revised glow. Build/replay succeeded. Neither full visual acceptance nor end-to-end GPU load verified.

Retained snapshot state per color target across render passes. Clear/new snapshot invalidates all tiles; existing full feedback copy refreshes all. Character replay exact at1x/8x without host glow and character/map exact3x with host glow. Character8x incremental snapshot volume131690496->22425600 pixels, copies225->219 (full feedback copy outside counters). Warm host raster tags1.033->0.989 and0.988->0.949ms, first cold pair slower, no whole-game GPU claim. Map8x alpha-only snapshot reads account for all103817216 copied pixels, retained cache leaves map copy count unchanged. Offline expanded-write omission reduced map compute shading0.224->0.132ms/frame-context at1x and0.232->0.140 at8x while host raster essentially unchanged. No live candidate launched in this batch.

Reference distinction: owner's PCSX2 12x screenshot is a visual example for the reported defect. PCSX2 hardware output is a comparison implementation. Upstream GameIndex for SLUS-21567 enables halfPixelOffset=5 specifically for bloom alignment. For controlled GS checks use the same capture and native1x replay. Assess upscaled appearance separately.

Framebuffer coordinate audit (own GS captures only): matching native-grid samples at1x and3x on draw target512 differed RGB MAE0.123 whole image/0.291 face ROI, alpha exact. Final output increased to5.104/15.733. Tested general texel-center conversion using source target scale (native raster anchor at host texel x*scale, GS sample center x+0.5). 1x exact. Draw target improved to0.090/0.109; final face ROI5.778 max68 vs15.733 max138, but final whole frame5.362 vs5.104. HUD bands worse, apparent face artifact still visible. Source experiment remains uninstalled; no cold launch. Investigate compositing native-grid overlays separately before accepting.

Texture-source isolation uses a separate offline replay build. In first, unrepeated draw-target512 frame at3x, omitting reduced glow TBP30592 changes selected face ROI RGB MAE19.84 (max214); omitting source16384 removes much of the mask silhouette (ROI MAE1.74, max112). Dark eye/mouth detail remains visible in both. Baseline probe frame matches ordinary replay hash on repeated frame, but draw-target second repeat shows unrelated texture corruption in background, so visual comparisons use first frame. No glow/mask removal in runtime. Next verify exact rasterized contributor and sampled texels before attributing the face issue to Z or texture coordinates.

## Fractional triangle coverage

The native sample-grid bounding-box rejection in GSInterface dropped fractional world triangles before host rasterization. The staged bridge retains conservatively clipped coverage above 1x. Captured draw replay closes dark facial gaps at 8x and matches the baseline byte for byte at 1x. Candidate built separately. Cold start, live 8x GPU load, and scene-wide acceptance remain pending.

Cold start via run_current.bat using the separate fractional coverage candidate, PID 12032. Startup log run_manual_20261104_002828.log shows game and vsync near 60 Hz. Target scene at 8x and GPU load are pending.

At the 5472x3328 replay extent, the unconditional framebuffer-feedback snapshot in native_hw/renderer.hpp transfers about 69.5 MiB of RGBA8 data per invocation (about 139 MiB combined source and destination traffic before cache/compression). This is separate from the bounded destination snapshots in command_recorder.hpp. Live invocation frequency at 8x remains to be measured.

8x character sequence replay selected hardware FBP655 at 5472x3328 and counted 6 full feedback copies (109264896 pixels, 416.8 MiB RGBA8 payload) and 219 partial destination snapshots (22425600 pixels, 85.5 MiB). Counts are cumulative for the replay. Full feedback accounts for about 83% of the two paths' copied pixels. GPU timings are excluded from this comparison.

Feedback snapshot reuse compiled. At 8x the character sequence reduced feedback copies 6 to 3 and pixels 109264896 to 54632448. Partial copy volume stayed at 22425600. The earlier counter-only baseline suppressed raw frame output, so the new frame hash requires a matched fractional-coverage baseline before acceptance.

Matched 8x hardware scanout A/B on character sequence frame 1: full feedback (6 copies) and reuse (3 copies) match full RGBA SHA256 401B555A7DB9941ACE75869F92959F9B7175EA99BBCC9F91B4B6DA46CBACCF92. Temporary replay comparison switch removed from source. Live GPU and broader scene checks pending.

Matched 8x feedback reuse A/B on hardware FBP655 frame 1: R2 map RGBA identical, zero feedback copies in both modes. Seam-scene RGBA identical, full copies 8 to 4 and pixels 145686528 to 72843264. Map cost remains in other paths.

Owner confirmed seams and R2 map fixed in live fractional candidate. Runtime log run_manual_20261104_002828 shows sustained 12.6–13.8 game FPS with ~60 Hz vsync and 4.28–4.35 s VIF1 wall time per five-second interval. processVIF1Data measures outer elapsed time and can include downstream waits. Feedback reuse candidate built separately; live A/B pending.

Feedback-reuse candidate cold-started via run_current.bat, PID 11652, log run_manual_20261104_003639.log. Same-scene FPS comparison pending.

Feedback-reuse live run PID 11652: recent five-second gameplay windows 22.4 and 23.8 FPS, with a latest short sample near 14 FPS. Single process GPU engine reading 25% 3D, 2% Copy. Scale and exact scene need confirmation before comparison.

FPS triage: VU1 XGKICK submits PATH1 synchronously through submitGifPacket(drainImmediately=true), so processVIF1Data wall time includes the GS backend. Existing PS2X_GS_STATS instruments backend entry points and per-register VIF1 waits; use it on the next cold run to split the bottleneck.

Diagnostic run 003914 confirmed hardware 8x. Recent gameplay intervals showed 57–59 game5 FPS alongside 3.6–4.5 s VIF1 elapsed per five seconds. GS stats report roughly 0.8–1.15 s waiting at 0x12000090 per stats interval and one interval with 740654 PATH1 packets (196754128 bytes). These intervals do not reproduce the earlier 11–13 FPS.

GS register 0x12000090 is DISPFB2 (scanout buffer selection). Existing privileged-register access drains the VIF1 queue via timedVif1Wait before the access. The live log includes individual waits of 23.6 and 25.6 ms, above the 16.7 ms frame budget. Preserve register ordering and profile work ahead of the drain.

Live profile 004330 at hardware 8x reproduced about 14 FPS. VIF1 used 64.8% of one CPU core; 37.6% of samples were in ZwWaitForAlertByThreadId and 49.2% unresolved despite a candidate PDB on disk. Added an opt-in GPU timestamp interval for feedback copies, outside the existing raster interval. Pending rebuild and verification.

Offline character replay GPU timestamps at 1x vs 8x: host raster 0.084 vs 1.812 ms/iteration; feedback copy 0.005 vs 0.154. Other tags fluctuate between runs; these are single-capture per-pass timings, not live frame time.

Hitch trace 004330 during 8x slowdown shows GS queue up to 16711744 bytes against 16 MiB cap. GS worker processes individual GIF parts in gs.batch (6.4–9.3 ms observed for 64 KiB batches); latch reached 8.3 ms. This puts downstream GS worker throughput on the critical path. Split packet processing from render-pass flush before changing queue limits or synchronization.

GS sampler run 004923 reproduced 13.6–13.8 FPS at hardware 8x. GS worker CPU 68% of a core, kernel 16.1%; 21.2% sampled in condition-variable wait, 34.7% unresolved. Symbol sampling alone cannot attribute GS work. Existing gs.batch and gs.latch spans show where explicit timing should be split.

Owner A/B reports gameplay FPS unchanged when changing resolution scale. Prioritize shared GIF/GS worker CPU and synchronization costs over pixel throughput. Existing 8x GPU replay timing cannot explain the scale-independent live slowdown.

Single-target no-copy path and host pass result compiled. Three hardware 8x frame-1 RGBA outputs exactly match bind_reuse8 (character, R2 map, seam scene). Pass result counts source primitives in recorded groups; it does not establish VRAM ownership or prove that later consumers can skip compute.

Current 8x replay with reduced-glow opt-in unset: skipping compute shading for 512 alone, 655 alone, or both produces exact hardware scanout frame 1 RGBA on character, R2 map, and seam captures. Offline unconditional omission only; startup, fallback and other consumers remain unverified.

Verified hw_shadow_probe executable: 8x character frame 1 FBP=512 omitted=15 exact=False. Prior exclusive_both/512/655 runs invoked the wrong executable and are invalid.

Verified hw_shadow_probe executable: 8x character frame 1 FBP=655 omitted=3 exact=True. Prior exclusive_both/512/655 runs invoked the wrong executable and are invalid.

map_scene_capture hardware 8x FBP655 omitted=24 exact=True

seam_scene_capture hardware 8x FBP655 omitted=4 exact=True

Native glow 8x vs current hybrid baseline: mean absolute RGB channel error 1.468/255, 71.66% pixels changed, maximum channel delta 197. Exclusive vs mirrored with native glow matched exactly. Glow output precision still needs work.

8x native-grid source sampling for experimental glow compiled and replayed. Versus hybrid baseline, RGB MAE 1.468 to 1.249, max delta 197 to 139, fraction exceeding 32 levels in any channel 0.952% to 0.501%. Remaining differences and ownership unverified in game.

Fix host framebuffer source scale in shader constants. Character 8x final RGB MAE vs hybrid 1.249 to 0.237, max 139 to 30, no pixels over 32. FBP956 8x vs 1x now MAE 0.131 across RGB. Offline only; retest exclusive shading and game transitions.

Verified shadow-probe executable with corrected native glow source scale at hardware 8x: omitting compute FBP512 and FBP655 skipped 18, 73, and 24 passes on character, R2 map, and seam replays respectively. Frame-1 RGBA identical to each run with native glow and compute enabled. Runtime ownership and transitions remain pending.

8x native glow + compute omission versus hybrid baseline: character RGB MAE/max 0.237/30, R2 map 0.400/11, seam scene 0.283/41. Seam scene 0.00334% pixels exceeded a 32-level channel difference. All are offline frame-1 measurements.

8x replay character_face_ready coverage: full=2 partial=18 zero=4, counts across repeated capture. Full coverage is not proof of resource ownership.

8x replay map_scene_capture coverage: full=23 partial=95 zero=25, counts across repeated capture. Full coverage is not proof of resource ownership.

8x replay seam_scene_capture coverage: full=3 partial=24 zero=5, counts across repeated capture. Full coverage is not proof of resource ownership.

Original target indices retained in mixed hardware groups; three native-glow 8x frame-1 RGBA comparisons match indexed_target8 exactly. Geometry copying and full runtime ownership remain pending.

Contiguous mixed hardware groups now use source array ranges. Build passed and 8x native-glow frame-1 RGBA matched on character, R2 map, and seam replays. Discontiguous groups retain ordered gathers. Live speed and exclusive ownership remain open.

Verified full compute shading bypass on completely recorded host packets at 8x with native glow: character 2, R2 map 23, seam 3 skips, frame-1 RGBA exact against mixed_spans8. Full setup bypass still zero due to pending sampler analysis. Offline only.

Verified per-instance covered shading bypass with native glow at hardware 8x: 20 character, 118 R2 map, 27 seam dispatch calls omitted across replay. Frame-1 RGBA exactly matches mixed_spans8 in all three. Omitted targets 512, 655, 956. Offline only; live ownership not validated.

Paired R2 8x covered-instance benchmark: shading 0.232–0.233 to 0.137–0.138 ms/frame context; host raster stable 1.823–1.824. At 1x character/map/seam output exact with 20/118/27 covered skips. No live FPS result.

Offline hardware 8x with sampler feedback disabled: full compute setup bypass exercised 2/23/3 times on character/R2/seam, all frame-1 RGBA exact against mixed_spans8. Texture upload cost and live transitions still unmeasured.

Glow candidate cold boot via run_current.bat PID 21996, run_manual_20261104_012456.log, native glow opt-in enabled. Live transitions and FPS pending; compute mirror retained.

Exclusive hardware candidate built separately. With native glow and covered-instance compute omission enabled, character, R2 map and seam replay outputs match the native glow run with compute shading at 1x, 3x and 8x. At 8x the R2 replay saves 0.072 to 0.113 ms of compute shading per frame context. The bridge still runs texture analysis and compute setup. Automatic approval review rejected the cold-start process check and launch due to a usage limit. No live result for this candidate.

Exclusive Vulkan candidate cold-started through run_current.bat without a savestate. PID 14352 confirmed live with window PS2-Recomp | SLUS_215.67. run_manual_20261104_111836.log reports about 59.95 game FPS during startup. In-location GPU load and artifact validation pending.
Live exclusive candidate: after VU1 activity begins, two windows at 59.19/59.79 game FPS (VIF1 2048/2135 ms) are followed by 14.40/16.00 game FPS (VIF1 4298/4063 ms per 5 s). Vsync stays ~60 and reported host draw is 172/187 ms per window in the slow samples. Scale and scene not confirmed. VIF1 elapsed time can include downstream waits; profile before assigning CPU or GPU cause.
Cold-started the same exclusive candidate with PS2X_HOST_PROF_VIF1=lines after owner closed the game. PID 11220, run_manual_20261104_112100.log. Per-op instrumentation confirmed by vifops(ms/count) in startup. Awaiting in-location and R2 samples at 8x.
VIF1 opcode profiler truncated each command to whole microseconds before aggregation. Millions of sub-microsecond commands therefore appeared nearly free in the live profile. Patched the source patch to aggregate nanoseconds and convert to milliseconds when reporting. Existing profiled runner still has the old counter.
Profile run reproduced 13.0–13.6 game FPS. VIF1 opcode 0x17 (MSCNT) accounted for 1288–1505 ms per 5 s even with per-op truncation. Runtime callback invokes VU1 resume and increments vu1cnt; reported vu1ms times MSCAL only. Owner closed the game and confirms R2 map was already fixed. Focus live validation on FPS in world scenes.
All nine profiled VU1 images are present in the exclusive candidate link response. No missing-program report in the profile log. Dominant resume sites 77c803ef4dc70726:0x328 and 4bf109bea9158600:0x4b8 receive millions of calls per interval. The launcher forces PS2X_VU1_DUMP, enabling hash-map and steady-clock bookkeeping on every resume. Added SFEXA_SKIP_VU1_DUMP=1 as an opt-in control for paired cold runs. PowerShell syntax checked; gameplay A/B pending.
Control cold start via run_current.bat, exclusive candidate PID 5316, VU1 dump and opcode profiler disabled. Log: run_manual_20261104_112510.log. World-scene validation pending.
Control without VU1 dump/profile still shows 12.60 game FPS at 59.78 vsync with VU1 active (2.80 million MSCNT and 4.30 s VIF1 in a five-second window). Removing dump bookkeeping alone does not remove the slowdown. Host draw accumulates 4.52 s in that window; CPU-side wall time is not GPU timestamp time. Scale not confirmed.
Read stderr separately: no-dump run reached real hardware 8x at 5472x3328, and present.vsync spans reached 40.9 ms. These spans combine compute scanout and hardware presentation. Staged a lap between the two for attribution. Python check could not run: Windows Store aliases inaccessible in sandbox. Rebuild pending. The 12.60 FPS sample is not timestamp-aligned to a confirmed scale.
Python syntax check passed with bundled interpreter. Separate scanout trace candidate compiled and linked (generated/native_hw_candidate_scanout_trace/ps2EntryRunner.exe), active exe untouched. Existing control process 5316 confirmed live; waiting for owner close before cold test.
Scanout trace candidate cold-started via run_current.bat with no savestate and VU1 dump off. PID 25088, run_manual_20261104_112851.log.
Trace run 112851 reached actual 8x. The 60.9 ms compute-scanout-labelled hitch was between requested 8x fallback and first real 8x output. Code inspection shows the lap starts before scale reconfiguration, including device.wait_idle. Added present.configure boundary before gs.vsync so a future trace can distinguish them. This does not establish steady-state scanout cost.
Scanout trace 112851 later drops to 12.40–14.39 game FPS, VIF1 4301–4421 ms/5 s. Repeated GS privileged VIF1-drain waits at DISPFB2 (0x12000090), individual 8–15 ms, sampled total 209.1 ms/s. This identifies a guest-side blocking point. The trace tag does not distinguish read from write and no steady-state scanout hitch is shown in the same tail.
DISPFB2 is latched into GSPresentationRequest alongside render context and preferred framebuffer state. Scalar GS MMIO writes drain VIF1 before updating the shared register. Staged separate g (read) and G (write) tags in runtime patch, preserving the shared GS wait aggregate and synchronization. Build and live trace pending.
Native presentation now records and submits the image transition only if the image layout changes, avoiding an empty Vulkan command buffer when the image is already in the output layout. Separate candidate linked successfully. Cold start and performance validation pending.
Scanout-submit candidate cold-started via run_current.bat, no savestate, PID 18116. run_manual_20261104_113240.log. Gameplay comparison pending.
Scanout-submit cold test reached actual 8x. FPS still 13.20–13.97 in slow windows, VIF1 4231–4415 ms/5 s. Split trace places the 8x transition hitch (25.5 ms) in configure. Removing empty submits did not eliminate the slowdown.
Owner reproduced slowdown at 1x in the same section. Run 113240 only confirms the separately captured 8x mode. Slow samples sustain ~4.4 s VIF1/5 s and ~3.1 million MSCNT. DISPFB2 waits accumulate 198–257 ms/s with sampled queue occupancy ~4.94 MB, below the 16 MiB producer throttle.
Owner reported new flashes on scanout-submit build. Empty-submit change reverted in source. Previous scanout trace build cold-started via run_current.bat, no savestate, PID 10812. run_manual_20261104_113501.log. Flash comparison at fixed 1x pending.
Owner reported a black menu on scanout-trace after rollback. The same log later records direct output on host FBP655 through 8x, so the startup 1x line alone cannot establish the scale at the symptom. PID 10812 confirmed still open. Control with both experimental flags off is pending owner close.
Black-menu control cold-started via run_current.bat, no savestate, same trace candidate and hardware enabled, reduced glow/exclusive omission off. PID 24508. run_manual_20261104_113706.log. Visual confirmation pending.
Built-in output capture in no-glow/no-exclusive control shows Engineering Block gameplay and HUD (generated/menu_control_113706_engineering.png). The capture was taken after the menu and cannot establish whether menu blackness remains.
No-glow/no-exclusive control reached actual 8x and sampled 12.99 game FPS, 59.96 vsync. NVIDIA device-wide telemetry during the run commonly 91–99% utilization, ~115–119.5 W, 1410–1605 MHz. DISPFB2 waits 155–211 ms/s in slow samples. GPU utilization is device-wide and cannot attribute individual passes.
Verified original pre-resolution backup SHA256 C1C0689A71C7FF7CD43C26968AB0CCB4B75F0E740112FD68D2950580A116920F. Expanded launcher duplicate-process guard to include named backup executables because they share live control files. PowerShell parser passed. Control PID 24508 still open; baseline launch pending.
Historical pre-resolution run 20261101_220538 had 59.99 game FPS with VIF1 2491 ms / 3.52M MSCNT and 2300 ms / 3.31M MSCNT. Recent 113706 slow sample 12.99 FPS has 4322 ms / 2.96M MSCNT. Similar continuation volume with higher total VIF1 wall time argues for comparing cost per unit of work. Scene and renderer configuration are not paired. Current PID 24508 still open.
Verified pre-resolution backup cold-started via run_current.bat after owner closed the prior process. PID 13184, no savestate, log run_manual_20261104_114655.log. Paired world-scene comparison pending.
Owner confirms no FPS dips in the comparison section on the verified pre-resolution build. The slowdown is specific to the newer runtime in this comparison. Exact regressing change and visual status remain open.
Interop comparison cold-started with PS2X_PGS_INTEROP=1 after owner close, PID 10988, no savestate. run_manual_20261104_115123.log.
Same-scene interop-only comparison 115123: four stable 5 s windows at ~59.99 vsync, 1500 transfers, 3.661–3.662M MSCNT and VIF1 2329–2377 ms, comparable to pre-resolution baseline 2370–2470 ms with 3.656M MSCNT. game5 is zero in this candidate and cannot be used as a direct frame count. Sustained VIF1 overload is not reproduced with interop alone in these windows.
Hardware paletted framebuffer feedback used to scan every primitive alpha mask for each qualifying texture. Cache that predicate per render batch and short-circuit at the first alpha write. Preserves existing route/overwrite predicate. Separate alpha_batch runtime linked successfully. No live or replay timing yet.
Same scanout-trace executable with PS2X_HOST_HW=0 and PS2X_PGS_INTEROP=1: run 115407 last twelve windows VIF1 2433–2741 ms/5 s, ~3.66M MSCNT, 59.985–59.989 vsync. Sustained 4.3 s VIF1 seen with host rasterization enabled is absent here. game5 is unavailable on GL shared-image frames. This isolates the observed overload to activation of the hardware path or its interaction with presentation.
IOP sound drivers recompiled (tools/iop_recomp, opt-in PS2X_IOP_NATIVE=1). SNDF_Driver, CRI_ADX_Driver and sdr_driver translated to C++ with no unknown instructions or warnings (18159/12504/1052 instructions, CRI includes 197 swept words). Runtime: ps2xIOP src/native (fibers per activation, imports through dispatchImport, slice preemption at labels). Standalone ps2xIOP build passes import/compat/version/SPU2 tests; emulator_tests stops at "Non-resident IRX did not run", in a path not reached with native off. Runner built incrementally (build_blockers_local.cmd, 1:14).
Cold start via run_current.bat with PS2X_IOP_NATIVE=1, no savestate, run_manual_20261104_215726. All three modules bound ("runs recompiled"), started resident, registered SNDF 0x534e4446, SFSV 0x53465356, CRI 0x90000200 and sdrdrv 0x80000701 from native code. Over 10 minutes: no native errors, rpc-stuck, abandoned calls or unhandled imports. Run muted by default; audio by ear and chapter 1 not yet checked. libsd remains the interpreted disc IRX in this run; Sound_Device_Library also recompiles cleanly (4711 instructions) and is added to the build for the next run.

Native renderer phase 2 replay finished (2026-11-04). AA1 implemented in the native renderer (crosshair now byte-exact), UV soft-floor margin 1/64 -> 1/256 (stripes every 32 columns gone), error budget tolerance 4 / 0.5% made the replay default. Full corpus: 1258/1279 within budget; the 21 misses are the battle screen-tilt afterimage (scene buffer drawn onto itself with rotated STQ, alpha 79). Pixel traces showed paraLLEl's result there depends on where its render passes end (snapshot flushes changed it); with the new `--ref-flush-latches` (reference flushed per GIF record in the 300 latches before each) 1277/1279 pass, 103500/103600 at 0.502/0.505% from interpolation precision (mostly 5-8 step deltas), accepted. Patch regenerated, reverse check OK. Not committed.
Rebuilt with Sound_Device_Library recompiled too (libsd exports are called directly from the other native modules on the same fiber). Cold start via run_current.bat with PS2X_IOP_NATIVE=1, no savestate, run_manual_20261104_220735: all four sound modules bound, all sound RPC servers registered, no native errors at boot. The interpreter no longer runs any sound driver code. Previous run 215726 was closed through the window at 22:03 with no errors. By-ear check and chapter 1 pending with the owner.

Native renderer phase 3 started (2026-11-04): PS2X_GS_BACKEND=native selects CreateNativeGSBackend in ps2_runtime.cpp (fallback paraLLEl-GS), gs_native linked into ps2_runtime, run_native.bat launcher (side expansion off via check_blockers_local.ps1). Runner built at 22:13; a running game (PID 18292) held the exe, so the old exe was renamed to ps2EntryRunner.running_18292.exe before linking. Cold-boot test pending.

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

Native renderer phase 3, 16:9 (2026-11-04): the owner rejected the native path without side expansion and with a softer picture. Ported paraLLEl's scanout policy (anti_blur, PS2X_PCSX2_SCANOUT plan) and its 16:9 side expansion command policy into gs_native_backend.cpp on the shared sfexa_side_*.h headers: 8 MiB device memory with private wide surfaces (pages 512/655 FBW 11, Z 798, snapshot 944, light 956), 10-bit FBP/ZBP, texBase for side-copy texture reads, Present maps DISPFB 0/104 to the wide surfaces (684x416, 16/9). check_blockers_local.ps1 no longer turns side expansion off for the native backend. Replay compares presented frames when the stream had side expansion on (READBACK_SYNC forced). gs_workload_replay and ps2EntryRunner built (22:34); stream comparison needs a fresh recording, cold boot pending.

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
Owner confirmed chapter 1 sound (music, voices, SFX) and a savestate load with the native IOP modules (2026-11-05).
tools/build_runner.sh now applies sfexa-iop-native.patch and recompiles the IRX (bash -n only; not built on Linux).
Native 16:9 verification (2026-11-05): fresh cold-boot stream gs_20261105_150328 (record_gs.bat, 9 min, 6.8 GB). First 3000 latches: hub world with side expansion matches in the side columns; the menu-to-loading fade blacked the sides in native (26.7% of the frame). Cause: the full-frame triangle restore rule compares paraLLEl's PRIM register (0x5c), which holds the PRMODE attributes when PRMODECONT.AC=0; the port compared the raw PRIM (4). Fixed by comparing (attr & ~7) | PRIM type; loading sides now byte-exact. Remaining center differences (menu text 1.4%, hub 0.7%, mostly 5-8 step deltas) are paraLLEl's own: its wide surface differs from its canonical guest frame by 3152 px at latch 1780, while the native wide surface is closer to paraLLEl's guest frame (1461 px) than paraLLEl's wide surface is; guest frame buffers differ by about 200 px. Added PS2X_GSN_SIDE_TRACE=<from>:<to> (prints side-expansion rules and draws per present) to the native backend.
Native renderer performance work (2026-11-05, replay only, stream gs_20261105_150328): CLUT slot cache with
page/block write stamps, upload barriers moved to the next pass, CPU-built CLUTs from kept palette uploads,
deferred whole uploads read by draws straight from the staged payload (inverse CT32 table for T8 over CT32),
submitWork barrier bug fixed (dirty set cleared without a barrier). Hub GPU util 63.7% -> ~32%, barriers 114k ->
26.8k per 300 frames. Full stream: native 97-102 fps worst 60-latch window vs paraLLEl 107-114, mean 239-245 vs
241-253 latches/s, GPU busy 27-29k vs 31.5-33.6k MHz·s; correctness unchanged (129/159, worst 1.76%). Hub is
CPU-bound in native (35k primitives/frame); four per-primitive CPU caches gave nothing measurable. Owner chose
the render-target model next (scaling, CPU gap, generic 16:9). Details: notes/native_hw_renderer.md.

## 2026-11-05 — native GS render targets, milestone 1
- `PS2X_GSN_TARGETS=1`: frame/Z buffers in an atlas, page ownership, resolve/load by compute. Offline only.
- Correctness identical to the memory path (129/159, max_delta 98, worst 1.7639%).
- Found the Z buffer drawn at two widths per frame (bw 8 / bw 3; side bw 11 / bw 6): page-level hand-over instead of
  re-creating targets (25.8 -> 86.7 fps worst window). Still below the memory path (94.7) and paraLLEl (115.6) on CPU;
  GPU busy 26611 vs 24825 (memory) vs 31157 (paraLLEl). Default stays off. Details: notes/native_hw_renderer.md.

## 2026-11-05 — native GS render targets, round 2
Atlas sampling of framebuffer textures, Z-unused under ALWAYS+ZMSK, precise reach, cover skip. Correctness unchanged
(129/159, worst 1.7639%). Worst window: targets 88.3 / memory 89.8 / paraLLEl 95.9 fps; GPU busy 19989 / 27501 /
31542 MHz*s. Speed gate vs paraLLEl not met yet (CPU-bound fps). Details: notes/native_hw_renderer.md.

## 2026-11-05 — native GS render targets, round 3 (speed gate met offline)
Target memo (4 entries), rectangle pages for target-only draws, direct vertex writes, inline state compare, and
upload arenas in host-cached memory (the per-packet lock's xchg drained ReBAR write-combining buffers: 10% of the
GS thread). Fixed a write-after-read GPU race (clear after sampling in the same barrier generation) that made the
latch 6550 result nondeterministic. Correctness identical (129/159, worst 1.7639%). Worst window targets
109.6-116.6 vs paraLLEl 108.9-111.0 fps; GPU busy 24.6-26.3k vs 31.5-31.7k MHz*s. Hub and battle windows both
faster than paraLLEl. No live launch yet. Details: notes/native_hw_renderer.md.

## 2026-11-06 — native GS: host scale S>1 on render targets (offline only)
PS2X_GSN_SCALE=1/2/4/8 with targets on. Fixed the target-as-texture grid ((u - 0.5) S; the first cut shifted
every copy pass by (S-1)/2 samples: 63 % of the hub off at S=2), sample 0 keeps the exact GS filter, HUD
sprites with memory textures sample at the GS point with GS-snapped rectangles (dark seams gone), scanout reads
display targets at scale. Correctness: S=1 129/159 unchanged, S=2/4/8 128/159, worst 1.7639 % everywhere.
Speed (hub-bound worst window): S=2 107, S=4 66-67, S=8 18-21 fps; S=8 is per-sample shader ALU in sampleTexture
(not memory). No live launch. Details: notes/native_hw_renderer.md.

## 2026-11-06 — native GS: S=8 optimization round (offline only)
Added shader variants by specialization constant, a single fetch site, and the source stage before the interlock.
The main win is 16:9 guest elision: a mirrored primitive's 4:3 guest copy is no longer drawn. Its pixels are
copied from the middle of the wide target at host scale when the guest pages are next touched; before, every
primitive was drawn twice, ~45 % of fragments. The scanout now box-averages to PS2X_GSN_OUTPUT_SCALE (default
4x), so an S=8 frame reads back 18 MB instead of 73 MB.
- Correctness is unchanged at S=1/2/4/8 (129/128/128/128 of 159, worst 1.7639 %).
- Speed, worst window with readback:
  - S=1: 119-120 fps (was 114-118; paraLLEl 111-113);
  - S=4: 74 fps (was 66);
  - S=8: 42 fps (was 18-19).
- S=8 hub still short of 60, bound by full-screen post passes.
- No live launch. Details: notes/native_hw_renderer.md.

## 2026-11-06 — native GS S=8: expanded CPU CLUT
- Expanded CPU CLUT (texflags bit 11, `PS2X_GSN_XCLUT=0` off): hub GPU 15.8 -> 14.9 ms per present at S=8;
  gates unchanged (129/159, 1.7639%); replay S=8 worst 56.4-56.9 -> 58.7-59.6 fps.
- CPU-decoded T8 pending uploads (`PS2X_GSN_DECTEX=1`, opt-in): -0.6 ms GPU, but S=1 replay 120 -> 91 fps
  even with a content cache (70% hits); left off. Details in notes/native_hw_renderer.md.
- No live launch, no commit.

## 2026-11-07 — native GS: scanout handed to OpenGL on the GPU (offline only)
- The native renderer writes the scanout into Vulkan images shared with the frontend's GL (external memory +
  two binary semaphores per frame; every GL call on the window thread, import on first AcquireTexture, so no
  shared GL context). No CPU readback at S=8 (was ~18 MB / ~3.6 ms per present). `PS2X_GSN_GPU_PRESENT=0`
  restores the readback, `=verify` runs both.
- Distinct frames come from a GPU fingerprint of the scanout; the picture's output scale goes to ps2_runtime,
  so the 684x416 side check, movie crop and window minimum work at S>1 (they failed there before).
- Identity: GL texture == readback on all 7917 frames at S=1/S=8; same images as the old path, one present
  earlier. Gates 129/159 at S=1 and S=8 (OUTPUT_SCALE=8), worst 1.7639%.
- Speed A/B: S=8 worst 58.4 -> 62.0 fps, S=1 117-120 -> 119-122. No live launch, no commit.
  Details: notes/native_hw_renderer.md.
- Patches: sfexa-gs-workload.patch re-exported (gs_native_gl.* added to NEW_FILES; the exporter now also cuts the
  blank line after the ParallelGS.cmake replay block, without which the patch did not apply after
  sfexa-runtime.patch); the ps2_runtime/gs_frontend/gs_types edits went into sfexa-runtime.patch. The build.bat
  chain (PR set, runtime, gs-workload, iop-native) applies on eb8688b and reproduces the tree except the pending
  VIF1 timing edit (g_sfexaVif1OpNs, 'G' wait kind) that is in sfexa-runtime.patch but not in the tree.

## 2026-11-07 — in-game settings menu (R1+Select), settings file
- Host menu in the runner window (ps2xRuntime `src/lib/ps2_host_menu.cpp`, `include/runtime/ps2_host_menu.h`), not
  guest code. Opens and closes on R1+Select (pad), E+Tab (the keyboard's R1+Select) or F1; Circle / C / Esc /
  Backspace go back. Up/Down select, Left/Right or Cross change, text over a dark panel sized from the window height.
- While it is open the game keeps running but `PSPadBackend::readState` hands it a released pad (also while
  R1+Select is held, and after closing until every button is up, so the combination and the closing press never
  reach the game). No EE/IOP pause: stopping the scheduler would leave IOP sound streaming on its own.
- Entries: anti_blur (live, new `g_ps2xGsAntiBlur` in `runtime/gs/gs_scanout_options.h`, read per scanout by
  paraLLEl-GS `info.anti_blur` and the native `antiBlur()`; also `PS2X_ANTI_BLUR=0`), renderer scale S 1/2/4/8,
  output scale 1/2/4/8, XCLUT, GPU present (native renderer, after restart), 60 fps (after restart), audio mute
  (live, same flag as the M key), Reset to defaults, Close, Quit (second Cross confirms; the runner stops like a
  window close). Restart options show "after restart" while the chosen value differs from the running one.
- Settings file `ps2EntryRunner.settings.ini` next to the runner exe (`out/build-clang/ps2xRuntime/`), KEY=VALUE
  named after the env knobs, written on every change. A key in the file wins over the environment (the launchers
  always set PS2X_AUDIO_MUTE and PS2X_60FPS, so env-wins would never persist); keys not in the file keep the env
  value / built-in default. Read at the start of `PS2Runtime::initialize`, before the window, GS backend and the
  60 fps override read their knobs; each override is logged as `[menu] settings ...: KEY=V (environment: W)`.
- Closed-menu cost: one atomic load and one IsKeyPressed(F1) per host frame (the pad combination comes from the
  game's own pad reads). Esc stays raylib's exit key outside the menu, as before; inside it Esc is Back only.
- Packaged as `patches/sfexa-host-menu.patch` (export_host_menu_patch.py), applied last by build.bat and
  build_runner.sh; export_gs_workload_patch.py undoes the menu's edit of gs_native_backend.cpp, so its patch is
  byte-identical to before. The whole chain applies on eb8688b (checked in a temporary worktree).
- Built incrementally (ps2_runtime + relink, minutes; ps2_pad.h left untouched so the runner's unity blocks did not
  rebuild), runner 2026-11-07 15:09. Not yet launched: live check pending with the owner (open/close on R1+Select,
  values apply, file survives a restart).

## 2026-11-07 — host menu: aspect, native resolution, anisotropic filtering, post anti-aliasing (offline only)
- Menu entries added: "Native resolution" (S; with S > 1 the menu also sets `PS2X_GSN_TARGETS=1`, S works only on
  render targets), Anisotropic filtering off/4x/8x/16x (`PS2X_GSN_ANISO`, live, native renderer), Post
  anti-aliasing off/FXAA/SMAA 1x (`PS2X_POST_AA`, live, any backend), Aspect 4:3 / 16:9 (`PS2X_ASPECT`, after
  restart; expanded at start into the side-expansion knobs).
- AF (notes/native_hw_renderer.md "Anisotropic filtering"): AF off = the GS sampler exactly (S=1 gate 129/159,
  1.7639% @6550, unchanged; S=8 gate unchanged); AF 16x changes only 3D surfaces. Speed at S=8, worst per600
  window @5159: AF off 58.2 / 56.2, AF 16x 51.9 / 53.0 (~5 fps); S=1 no cost.
- MSAA: not added (no hardware attachments in the ROV renderer; native resolution S is SSAA already); reasoning
  in notes/native_hw_renderer.md "MSAA — why there is none".
- Post AA (src/lib/ps2_post_aa.cpp, SMAA from iryoku/smaa, MIT, vendored by tools/windows/gen_smaa_glsl.py):
  offline test tools/windows/test_post_aa.cpp on latch 2800: shaders build on the GL 3.3 context, orientation kept,
  alpha 1 everywhere; 684x416 FXAA 0.025 ms, SMAA 0.048 ms; 2736x1664 FXAA 0.06 ms, SMAA 0.16 ms per frame (far
  under the 16.7 ms budget). Off costs one atomic load per frame.
- Built incrementally (both.cmd, exit 0). Patches re-exported: sfexa-gs-workload.patch and sfexa-host-menu.patch,
  reverse checks OK. Not launched: live check by the owner pending (menu entries, AF / Post AA switching live).

## 2026-11-07 — native GS: hardware ROP on by default (offline only)

- Fixed lazy depth sync: a hardware Z write now invalidates other (frame, Z) pairs on the same Z (latch 4550 was
  10.4% wrong, characters over the bridge). Barrier tracking `hwWritten` survives scope ends.
- Atlas computes invalidate only the pairs on the targets they write (was: all); stores only when they touch newer
  depth. S=8 47 -> 55.4 fps.
- DATE on the stencil (D32S8 depth atlas, RHI stencil state + dynamic reference, DateSetupPS): S=8 65.4 fps
  (shader ROP 62.1); depth loads 2700 -> 600 per 600 latches.
- Blend: exact GS source term for additive/subtractive forms (5250 fire particles were ~10 too bright: the -0.4/k
  bias clamped at 0 for small k): gate 105 -> 127/159, worst 1.7839% @6550 (baseline 129/159, 1.7639%).
  Remaining gap: low-alpha alpha blends (latch 1700 fading menu 1.21%, 5150 0.50%), a fixed-function limit.
- AA1 on hardware tried (opt-in PS2X_GSN_HWAA=1): 70/159 and slower; left off.
- run_current.bat no longer sets PS2X_GSN_HWROP=0. Runner built (both.cmd, exit 0); sfexa-gs-workload.patch
  re-exported (now also hwdepth.hlsl and target.hlsl, which the exporter had missed), reverse check OK.
  Not launched: live check by the owner pending.

## 2026-11-07 — native GS: integer resolution x1..x8 (offline only)

- Host scale S is now any integer 1..8 (was 1 << scaleLog2: 1/2/4/8). Menu "Resolution" offers x1..x8, live
  (`g_ps2xGsScale`, S itself); replay `PS2X_GSN_SCALE_SCHEDULE=latch:S,...`.
- Shaders: shifts/masks by the scale became `*`, `/`, `%`; texture sample indices use floor division (negative
  indices left of / above a texture). AA1 coverage takes the sample at gFrag*16/S (rounded down to the GS 1/16 grid
  when S does not divide 16; sample 0 stays exact). Atlas: min(4096, 16384 / S) GS pixels per axis.
- Scanout box (down): the largest divisor of S within PS2X_GSN_OUTPUT_SCALE (default 4), none when that output is
  under S/2: S=3/5/7 present every sample, S=6 and 8 average 2x2.
- Gates (gs_20261105_150328): S=1 127/159, 1.7839% @6550 (unchanged). To latch 1600 shader ROP (HWROP=0): S=2 and
  S=3 both 33/33, 0.3346% @1450. Live switches 3,5,7,1,6,8,2 with HWROP=0: 3x/5x/7x like 1x; 6x/8x 12-20% over
  tolerance because the gate compares the averaged output (old switch gate ran with OUTPUT_SCALE=8); not re-checked.
- Found: hardware ROP at S>1 does not keep sample 0 GS-exact (S=2 4/33, 11.9%; S=3 2/33, 12.9%) — pre-existing
  (for powers of two the new code computes the same values); the HW ROP session is fixing it.
- Speed with HW ROP (per600 worst window): 3x 106, 5x 108, 7x 79, 8x 58 @5159 (65 measured before the change; a
  repeat was cut short, so noise vs the uint division in draw.hlsl is not settled).
- Built (both.cmd, exit 0); sfexa-gs-workload.patch and sfexa-host-menu.patch re-exported, reverse checks OK.
  Not launched.

## 2026-11-07 — Hardware ROP sample 0 at S>1

- Bug: with the hardware ROP at S>1 render target textures were sampled by the texture unit at sample 0 too, so
  sample 0 (memory, texture read-backs) drifted from the GS: S=2 4/33 (11.9%), S=3 2/33 (12.9%) to latch 1650.
- Fix in draw.hlsl: per-fragment gSub0 in the HW PS, `V_HWTEX && !gSub0`; shift paths for power-of-two S;
  floorDiv off the quotient boundaries for non-power-of-two S.
- Gates: S=1 and S=2 full 127/159, 1.7839% @6550; S=2/S=3 to 1650 34/34. S=8 63.0 fps worst window (shader ROP
  60.7 in the same build). Runner built, sfexa-gs-workload.patch re-exported (reverse OK). Not launched.
- Follow-up (after the HW ROP S>1 fix): live switches 3,5,7,1,6,8,2 with hardware ROP and PS2X_GSN_OUTPUT_SCALE=8
  -> 127/159, worst 1.7850% @6550, failing latches the same as the S=1 gate. The 6x/8x failures above were the
  averaged output (down=2), not the scale. Integer resolution x1..x8 closed offline.

## 2026-11-07 — native renderer, audit plan in order: gaps 1-2

- Live S=8 run (run_manual_20261107_221049): mostly 60, one stretch at game5 5-24 with vif1ms 2.3-2.7 s per 5 s;
  owner: S=8 unplayable. Offline S=8 hub windows (latch 1800-3000) are GPU bound at ~16 ms per present.
- Gap 1: render targets default on in the backend (PS2X_GSN_TARGETS=0 off). GPU timing now tags hardware draws
  and depth/DATE passes (it charged them to the next compute before).
- Fixed texHit (<< scale instead of * scale) and the hardware pipeline key dropping ROP bits 30-31.
- DATE writing alpha on the hardware in two stencil passes (exact; gate 127/159, 1.7839% @6550 at S=1 and S=2).
  Feedback with disjoint read/write bits on the hardware is slower, kept opt-in (PS2X_GSN_HWFB=1).
- Replay machine noise (HWiNFO/Afterburner polling) makes worst-window fps swing +-5; GPU ms per present is stable
  and used for A/B now. Details: notes/native_hw_renderer.md "Hardware ROP round 2".

## 2026-11-08 — native renderer gap 3: texture cache (phase A)

- T8 pending uploads with an expanded CLUT decoded on the GPU into an 8192^2 cache image (prologue command list,
  new RHI Device::prologue / copyBufferToImage), sampled exactly at sample 0 and with one hardware bilinear tap at
  the host samples. PS2X_GSN_TEXCACHE=0 off.
- Gate 127/159, 1.7839% @6550 at S=1/2/4/8. S=8 heavy window 16.0 -> 15.0 ms GPU per present; S=8 full stream
  worst 60.0 fps, 0 slow windows (was 55.5-59, 4-5); S=1 106 fps (baseline 106-107). Replay only, not launched.

## 2026-11-08 — native renderer gaps 4-7 (prewarm, no GPU waits, depth move, native default)

- Gap 4: pipeline cache file and key list next to the exe, parallel prewarm at start. The second replay run creates
  no pipeline during the stream (137 prewarmed in 14 ms).
- Gap 5: the shared present and FINISH no longer wait on the GPU (hash ring of 4; `PS2X_GSN_PRESENT_WAIT=1` old wait).
- Gap 6: D32 -> D32 depth move between frame targets sharing a Z instead of store + load
  (`PS2X_GSN_DEPTHMOVE=0` off). S=8 heavy window 15.04 -> 14.50 ms GPU; full stream worst 62.4 -> 63.9 fps.
- Gap 7: native is the runtime default (`PS2X_GS_BACKEND=parallel` for paraLLEl-GS). D3D12/D3D11 RHI still open.
- Gates 127/159 @1.7839% at all scales. S=1 A/B (features off vs on) equal. Replay only; runner rebuilt, not launched.

## 2026-11-08 — native renderer: partial depth stores, memory textures in the cache

- Guest-copy depth stores now cover only the copied rectangles (`PS2X_GSN_PARTIAL_STORE=0` off).
  S=8 heavy window: 15.98 -> 14.92 ms GPU; full stores 1200 -> 300 per 3000 presents.
- T8 / T8H memory textures with the expanded CLUT (51b, 71b) use texture cache entries, validated by write clocks
  (`PS2X_GSN_MEMTEX=0` off). Small gain at S=8: 51b + 71b 1.01 -> 0.92 ms; these draws are fill-bound.
- Gates 127/159 @1.7839% at all scales. S=1 CPU A/B equal. Replay only; runner rebuilt, not launched.

## 2026-11-08 — native renderer: shader ROP down to feedback

- On the hardware by default:
  - AA1 (`PS2X_GSN_HWAA=0` off);
  - AA1 lines without the Z write (`PS2X_GSN_HWAALINE=0`);
  - partial-byte frame mask, written when at most 4 bits are masked (`PS2X_GSN_HWPARTMASK=0`);
  - C = Ad, which reads Ad from the atlas (`PS2X_GSN_HWAD=0`), with a barrier after alpha writes to the same target.
- Shader primitives to latch 7900: 238k -> 23.9k (feedback only).
- Gates 126/159 @1.7881% at S=1 and S=8 (was 127 @1.7839%). S=8 GPU 19.25 -> 18.57 ms per present.
- Feedback on the hardware (`PS2X_GSN_HWFB=1`) is still slower: +1.5 ms, fill-bound. It stays opt-in.
- Replay only; runner rebuilt, not launched.

## 2026-11-08 — native renderer: feedback on the hardware, C = Ad > 128, hardware MSAA

- Hardware PS without depth export when Z is unused (`PS2X_GSN_HWNZ`): S=8 18.64 -> 17.62 ms.
- Feedback (73b glow) on the hardware by default: 0 shader-ROP primitives on the stream.
- Latch 1650: C = Ad with Ad > 128 blended exactly in the shader (the hardware factor clamps at 1). Gates back to
  127/159 @1.7892% at S=1 and S=8.
- Hardware MSAA `PS2X_GSN_MSAA` 2/4/8 (host menu), S <= 2 only. S=1 4x: +1.6 ms GPU, HUD exact, 3D edges smoothed.
- Seams (owner report): not located yet.
- Replay only; runner rebuilt, not launched.
- Live run 2026-11-08 10:03 (run_current, native, S=8 then 6/7/8 from the menu, MSAA off): ~5 min, no errors,
  shaderPrimWhy all zero, closed by the owner.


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

## 2026-11-11 - Hub slowdown at S=8 fixed on the hardware path

- Owner: S=8 stuttered in the hub since the glow (73b feedback) moved to the hardware. Shader feedback stays off.
- Glow: sample-0 GS-exact lanes in every wave. The stencil bit 7 sample-0 mask now splits textured
  render-target draws into two draws (`PS2X_GSN_HWSET`): 3.24 -> 2.22 ms.
- DATE setups after alpha writes are redone only over the written rectangles (`PS2X_GSN_DATEINC`): 1.07 -> 0.48 ms
  per present.
- Hardware glow + setups 2.73 ms vs 2.76 ms on the old shader path. Gates 127/159 @1.7892% at S=1/8.
- Per-run GPU totals drift by 1-1.5 ms between processes: compare per-pass timings.
- Replay only; runner rebuilt, not launched.

## 2026-11-11 - 16:9 main menu and cutscene side fills on the native renderer

- Owner: at 16:9 the main menu lost its aspect and cutscenes lost their side fills.
- Cause: the native backend kept its own `sidesFilled` member (boot art whose background reaches the expanded
  edges). The presenter (ps2_runtime.cpp `bootArtwork`) reads the shared `SfexaSideRaster::sidesFilled()`, which only
  paraLLEl-GS updated. On native it stayed 0, so every boot-art scene (main menu, scene 2 state 4) was cropped to 4:3.
  Broken since native became the default (1ea7972).
- Fix: the native backend uses the shared counter (set to 8 on boot-art side columns, -1 per present).
- Runner rebuilt; not checked live yet.

## 2026-11-11 - Aspect and 60 fps switch from the settings menu without a restart

- Owner: change aspect / frame rate from the menu at once, no restart.
- Aspect (native renderer): `SfexaSideRaster::enabled()` is now a live flag (`live()`, start value `atStart()` from
  the environment); the menu stores into it. The native backend latches it per scanout (`sideOn`,
  `applySideRequest`): on a change all targets are written back (16:9 -> 4:3 makes the guest copies the wide surfaces
  owe first), the side state is reset, and the next frame draws with the other policy. The wide surfaces are not
  re-seeded on 4:3 -> 16:9 (the game redraws colour, display and depth every frame).
- The main-camera and Warning hooks are installed on every start and check `ps2_host_menu::sideExpansion()` per
  call; switched off, the camera hook puts an expanded 684 main camera back to 512 (`SfexaSideCamera::restore`). The VU1
  viewport tag uses qword 0x2DA while 16:9 is on; the presenter reads the live flag (4:3 -> original 4:3 picture).
- paraLLEl-GS sizes its VRAM for 16:9 at start (`atStart()`), so there the aspect stays "after restart".
- 60 fps: every hook of sfexa_60fps.cpp is installed at start through `install` (42 sites) and recorded; with 60 fps
  off the game's functions go straight back into the table. `switch60` at the game's frame end (0x1A2360, now always
  hooked; without 60 fps / debug it only checks the switch) swaps the table: on at once (game interval -> 1, the asked
  one kept), off only on a frame that closes a requested interval and outside any hooked call (interval back to the
  asked value). The half-step state is reset from a snapshot of the savestate section taken at start.
- Menu: Aspect `Apply::LiveNative`, 60 fps `Apply::Live`; the settings file still saves both for the next start.
- Live run run_manual_20261111_193119 (cold, run_current, S=6, 16:9, 60 fps on at start): the main menu (scene 2
  states 1/3/4) is now `game ... output 1.778` (was 1.333 before the sidesFilled fix). The run ended at the main
  menu (~tick 2760, window closed, no fault); the settings menu was not opened, so no live switch is checked yet.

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



## 2026-11-11 - Pipeline compiles off the render thread (generic dynamic-ROP pipelines)

The owner asked for an ubershader so the game does not stutter while pipelines compile.

**Cause found first.** The live run of 2026-11-11 (run_manual_20261111_193119) had ~255 ms present hitches. They came from `savePipelines` writing the driver cache in Present. That cache was a single gsn_pipeline_cache.bin of 293 MB for 501 pipelines, and it grew with every build because old shaders' entries were never dropped.

**What changed (gs_native_backend.cpp, rhi.h, rhi_vulkan.cpp):**
- **Driver cache file.** It is now gsn_pipeline_cache_<shader hash>.bin. Other gsn_pipeline_cache* files are removed. A cold run makes about 8 MB.
- **Saving.** The cache and the key list are written by a saver thread; the write is synchronous only at shutdown.
- **Specialised pipelines.** Variant bits 0-11 and the ROP key compile on 2-4 worker threads. Draws use the generic pipeline (those bits off, run-time branches) until the specialised one is installed at the next miss or Present.
- **Generic hardware pipelines.** They have depth, stencil, blend enable/equation and write mask as dynamic state: Vulkan 1.3 plus VK_EXT_extended_dynamic_state3, rhi `setRop`, hw key bit 30 `kHwDyn`. Every generic pipeline of the current scale is made at start and after a scale or MSAA change (`prewarmGeneric`, 15 at 1x, 42 at 8x). The render thread never compiles during play.
- **Start-up.** Only the generic set compiles before the first frame; the listed specialised keys go to the workers.
- **Switches:**
  - `PS2X_GSN_PIPE_ASYNC=0`: old synchronous path.
  - `PS2X_GSN_DYNROP=0`: no dynamic ROP (per-key static generic pipelines).
  - `PS2X_GSN_PIPE_GENERIC=1`: check mode, generic pipelines only.
- **Stats line.** `[gsn:stats] pipelines background=… pending=… genericDraws=… renderThread=… (ms, max)`. Each render-thread compile of 1 ms or more is logged as `[gsn] pipeline compiled on the render thread`.

**Gate.** Every run is cold: an empty own cache and an empty NVIDIA disk cache via `__GL_SHADER_DISK_CACHE_PATH`. Stream gs_20261105_150328, compare every 50.
- **Picture.** All modes give 127/159 within budget, worst 1.7892% at latch 6550, shaderPrimWhy all 0. This includes generic-only, so the dynamic-state generic pipelines draw the same picture.
- **Render-thread compiles:**
  - old sync path: 83 at S=1 (4.8 s total, max 83 ms) and 90 at S=8 (5.5 s, max 95 ms); 89 compiles of 16 ms or more;
  - new path: 0 at S=1 and S=8.
- **Replay wall time:**
  - S=1: new 111 s, old 111 s;
  - S=8: new 329 s, old 367 s;
  - generic-only S=8: 378 s (generic shaders are ~3% slower; used only until the specialised pipeline arrives).
- **Cold start-up compile.** S=1: 501 ms against 617 ms before. S=8: 899 ms against 612 ms; the generic set at 8x is 42 pipelines.
- **Warm start-up.** About 15 ms (generic 3-4 ms, cache 8 MB). The specialised pipelines arrive in the background in about 72 ms.

**First async attempt, rejected.** It used static per-key generic pipelines. Each new hardware key still compiled on the render thread: 30 compiles, max 150 ms, worse than the old max, so it was replaced by dynamic ROP.

**Not verified yet.** Live run: the owner asked to clear every shader cache before it.

## 2026-11-11 - Consistent lettering halo

Reused the title halo for the subtitle and menu lettering. Moved the illustration 30 logical pixels right. Cold WPF render, launcher status regression and release ZIP checks passed.


## 2026-11-11 - Separate the illustrated characters

Restored the illustration placement and translated only the boar and rider 18 source pixels right, keeping Folkin in place. Reviewed the cold launcher render and verified the release ZIP.



## 2026-11-11 - Release shader caches in the user's folder

The owner asked for the final build to keep the shader caches in the user's own folder.

**Where the cache goes.** `tools/windows/run_portable.ps1` is the release entry of both GeoFortress.exe and `run_current.bat`. It now sets two variables for the runner:
- `PS2X_GSN_PIPELINE_CACHE` = `%LOCALAPPDATA%\ProjectGeoFortress\ShaderCache` (native: gsn_pipeline_cache_<hash>.bin and gsn_pipelines.txt);
- `PS2X_PGS_PIPELINE_CACHE` = `...\ShaderCache\pipeline_cache.bin` (paraLLEl-GS).

That folder is writable without admin rights and survives updates of the install folder.

**Path encoding.** The runner reads these paths through the ANSI code page. A path that does not round-trip through it (a user name in another script) is passed as its 8.3 short form. If the folder cannot be made, the caches stay next to the exe as before.

**Check.** A replay with the cache in a Cyrillic long path wrote the cache on run 1 and read it on run 2: 2.4 MB, 36 listed, generic set in 2 ms.

**Fix found by that check.** A process ending mid-save could lose gsn_pipelines.txt, because the old file was removed before the rename. The key list and the driver cache file now replace the old file in one step (`std::filesystem::rename`), so an interrupted save keeps the previous file.

**Dev runs are unchanged.** `run_current.bat` in the repo still keeps the caches next to the exe in out\build-clang.

**Not built yet.** The runner build that includes the rename fix comes after the native EE session's build.

## 2026-11-11 - Restore previous illustration placement

Reverted the separate boar and rider translation at the owner's request. Restored the prior whole-illustration placement and verified cold render and release ZIP.


## 2026-11-11 - Native EE threads (own host stack per guest thread)

Plan item "native EE threads". Design and rules: notes/native_ee.md.

**What changed (PS2Recomp, patches/sfexa-native-ee.patch, written by tools/windows/export_native_ee_patch.py).**
- The Run 71 fiber runtime is now the default EE model in the normal build (out\build-clang); no separate build
  dir. `PS2X_EE_FIBERS=0` in the environment runs the old unwinding dispatcher in the same exe.
- Blocking kernel calls park the host stack and return to their caller:
  SleepThread, WaitSema, WaitEventFlag, WaitVSyncTick (`blockCurrent` -> `suspendCurrentUnit`). Before, they threw
  `EeDispatcherTransfer` and the thread re-entered through the `switch (ctx->pc)` resume points.
- Thread switches inside kernel calls (`transferIfRequested`: SignalSema, WakeupThread, StartThread, ...) and
  `invokeCurrent` (RPC server / end callbacks, syscall overrides) park in place too.
- A thread that ends while parked is resumed once and leaves its stack by itself (`unwindFiber`);
  the old code deleted the fiber with live frames.
- Savestates work again with host stacks: `unwindHostStacksForState` before a save and a load. Same file format
  in both modes.
- `dispatchGuestBranch` runs a callee's continuation in place when it left through another function (the old
  "nonlocal" unwind).
- SleepThread no longer writes `$v0` after the wait (the waker's result was overwritten once the call returns).

**Checks (automated, private state folder C:\sfexa\ee_test_states, owner's slot 1 copied, never written).**

| Run (exe 21:13) | game5 | unwinds /5 s | dispatches /5 s | transfers /5 s |
|---|---|---|---|---|
| Field after slot 1, native threads | 59.98-59.99 | 0 | 943-947 | 0 |
| Field after slot 1, `PS2X_EE_FIBERS=0` | 59.99 | 577-588 | 8287-8347 | 1500 |

- Cold start, native threads, 50 s: boots through the intro to the memory card check, 0 unwinds, 0 transfers.
- Load slot 1 (made by the old dispatcher) -> save slot 2 at 15 s (64 ms) -> load slot 2 at 32 s (46 ms): the
  game goes on at 60, 0 late frames in the 5 s windows after each.
- Slot 2 (made on native threads) loads under `PS2X_EE_FIBERS=0`.
- The remaining ~190 dispatches per second are handler invocations (VBlank, timers), each one function entry.
- Longest frame in a 5 s window in the field: 19.9-26 ms native, 19-24 ms old dispatcher; no late frame in either.
  Not separated from noise.
- Not checked: a long play session, movies (CD / MPEG waits keep the unwind path), chapter play, the 60 fps
  overrides in battle. `[ee:state]` now ends with transfer and park-refusal counters for that.

Rollback: `out\build-clang\ps2xRuntime\ps2EntryRunner.pre-native-ee.exe` (20:09), or `PS2X_EE_FIBERS=0`.
build_fibers_local.cmd and run_fibers.bat moved to C:\sfexa\trash\native_ee_old_launchers.

## 2026-11-11 - IOP interpreter out of the steady state: pad and memory card IRX recompiled

- tools/iop_recomp now takes all ten disc IRX: sio2man, sio2d, Dbc_Manager, ds1o_d, mcman, mcserv added to the
  command lines in build.bat, build_runner.sh, build_blockers_local.cmd. Recompiler fix: an export table whose
  first entry is text offset 0 (a zero word with an R_MIPS_32 relocation) ended the table scan, so the rest of
  the table was swept as code (sio2man, sio2d, dbcman: "unknown insn"). Sound modules regenerate byte-identical.
- native_difftest on the six new modules: 152063 blocks compared against the interpreter, 0 mismatches.
- ps2xIOP: `[IOP:interp] N interpreted instructions, pc= ra=` is logged at 1, 4, 16, ... interpreted
  instructions (iop_emulator.cpp step()). No such line = the R3000A interpreter did not run at all.
- Found with it: modules were bound to recompiled code only when this process loaded the IRX, so a state loaded
  at start (PS2X_STATE_LOAD) ran the whole IOP, sound included, in the interpreter (67M instructions in 75 s).
  nativeStateLoaded now binds the restored modules by .iopmod name and size ("bound from the savestate").
- Runs (runner 21:3x, private state / control / shader cache dirs, muted):
  cold 75 s: 10 modules "runs recompiled", 0 interpreted instructions, same game5 sequence as before;
  cold + PS2X_PAD_SCRIPT 30=start: the press skips the intro movie (pad path sio2man/sio2d/dbcman/ds1o native);
  fresh card (private PS2X_MC_ROOT) + left, cross: BASLUS-21567-OPT 40 / icon.sys 964 / sficon.ico 10484 written;
  field from slot 1, save slot 2 at 30 s, load at 45 s: 59.99 fps, 0 interpreted, audio peaks equal to the
  earlier baseline run.
- patches/sfexa-iop-native.patch re-exported (13 files); sfexa-native-ee.patch unchanged.
- Left: SIO2 register emulation (iop_sio2.cpp), IOP slices and cycle charging are still there under the
  recompiled modules; the interpreter stays in the build for PS2X_IOP_NATIVE=0 and the difftest. Next: HLE the
  dbcman / mcserv RPC straight to SDL input and card files, then drop slices (true vsync gate).
- Not checked: the owner's live run with a real gamepad, in-game save / load screens, long session.
- C:\sfexa\trash no longer exists (not removed by this session), so the pre-native-EE source backups there are
  gone; the rollback exe and the patches remain.

## 2026-11-12 - Direct calls in generated EE code

- Recompiler: a JAL that leaves its function is emitted as `runtime->callGuest(rdram, ctx, target, source,
  fallthrough)` (control_flow_emitter.cpp); ps2xRecomp/CMakeLists.txt got the ps2xIOP include path (the tool did
  not build any more). Regenerated: 7754 of 11700 files differ, 39868 call sites, no other difference (checked by
  rewriting the old text and comparing). 38 unhandled-instruction lines as before.
- Runtime: inline `PS2Runtime::callGuest` (ps2_runtime.h), `guestCallCheckpoint`, `finishGuestCall` split out of
  `dispatchGuestBranch` (ps2_runtime.cpp), `EeScheduler::unitUnwindCountAddress`. Calls go through the function
  table slot, so game overrides still replace functions.
- `[ee:dormant-at-0]` is printed only for real threads now: thread -1 (carrier of interrupt handlers with no
  guest thread running) produced ~60 lines a second in every run (14500 in the owner 4 min run of 01:15).
- Runner 01:38. Runs (private dirs, muted): cold start + scripted Start skips the intro movie; field from
  slot 1 with save / load of slot 2: 59.99 fps, 0 unwinds, 944 dispatches, 0 transfers per 5 s, 0 interpreted
  IOP instructions, audio peaks as before.
- A/B against the 21:39 runner at the same render scale 8 (its settings ini copied for the test), two runs
  each, field: EE sleep per 5 s 3110-3170 ms before, 3270-3275 ms after (about 6 % less EE thread time).
- Seen in both runners at scale 8, not from this work: ~70 missed frames in the first 5 s after a state load
  at start and ~40 around a state save (told to the GS session).
- The runner settings ini is per exe name (ps2EntryRunner.settings.ini next to the exe): a backup exe with
  another name runs with defaults (scale 1); copy the ini for an A/B.
- Test script is now C:\sfexa\ee_test.ps1 (the session scratchpad was cleaned overnight).
- patches/sfexa-native-ee.patch re-exported (12 files). Owner live run on this runner pending.

## 2026-11-12 - Live run after async pipelines: no compile stutter, GPU-bound lags at 8x in scene 2 state 28

Owner run 01:15 (run_manual_20261112_011521, runner 21:39, cold shader caches, settings S=8 MSAA 1 AF on):
- Pipelines: renderThread=0 compiles; 122 compiled in the background (9.7 s total, max 259 ms); 1236 generic draws.
  Cache saved on exit (9.1 MB + list). Owner: no compile stutter.
- Owner saw strong GPU-like lags after scene changes, GPU at 100%. 200 [run:host-hitch] swap 50-120 ms, all in
  scene 2 state 28 (the game cycles states 17..28; each entry into 28 lags for a few seconds).
- In the worst 300-present window GS work doubles: draws 11.6M vs 6.6M, passes 30198 vs 15610, resolves 2063 vs
  1133, arenaWait 5.5 s (render thread waiting for the GPU). Copies are not the cost: replay GPU timestamps put
  targetCopy at 0.1 ms and resolve at 0.03 ms per present; hwDraw variants (bb, 52b, 73b, 7) take ~11 of 14 ms.
- Replay of the 11-05 stream at S=8 (--native-only --gpu-present, GPUTIME=1): worst window 14.2 ms GPU per present,
  worst fps 65.7 at latch 5159 (was 56-58 in the 11-06 notes), so not a regression; the stream has no state-28
  scene. The live scene simply needs ~2x the stream's fill at 8x and passes the 16.7 ms budget.
- Previous live run at S=6 (11-11 19:31) had 11 hitches.
- Next: record a GS stream of that scene (tools/windows/record_gs.bat) and profile hwDraw there.

## 2026-11-12 - Jumps and indirect calls inline, host pad library (pad / card IRX not loaded)

- Recompiler (control_flow_emitter.cpp): a J that leaves its function is `runtime->jumpGuest(...); return;`,
  JALR is `if (!runtime->callGuestIndirect(...)) { return; }`, JR through a register other than $ra is
  `runtime->jumpGuestIndirect(...); return;`. Generated code now has 39868 callGuest, 719 callGuestIndirect,
  1920 jumpGuest, 180 jumpGuestIndirect sites; `dispatchGuestBranch` is left only in the disabled strict JR $ra
  diagnostics. Runtime (ps2_runtime.h): the jumps compare the rewritten J word like the calls, go through the
  function table slot, and fall back to `dispatchGuestBranch` after 64 nested tail jumps (`g_sfexaTailDepth`,
  per fiber) so a guest loop made of tail jumps cannot grow the host stack.
- Runner 01:54: cold start + scripted pad, field slot 1 with save / load: 59.99 fps, 0 unwinds. EE sleep per
  5 s 3385-3440 ms against 3340-3380 ms for the 01:38 runner (JAL only): no worse, a small gain.
- `ctx->pc` stores, `in_delay_slot` / `branch_pc` and the `switch (ctx->pc)` resume entries stay, by decision:
  they are what a savestate, a thread end and the old dispatcher resume from, and a store to a context field
  costs nothing measurable next to the calls. Not a pending item any more.
- Pad library traced (overrides/sfexa_pad_trace.cpp, `PS2X_PAD2_TRACE=1`, off by default): the game code calls
  five entry points only (notes/functions.md "Pad library"); no vibration call exists in the game code.
- Host pad library (overrides/sfexa_pad_hle.cpp, on by default, `PS2X_PAD_HLE=0` = IRX path): those five
  functions are answered on the EE side from `PSPadBackend::readState`; the override also names the six pad /
  card IRX as host-served, and `IopEmulator::loadModuleBuffer` then does not load them (`IopHost::
  hostServesModule`, `PS2Runtime::setHostServedIopModules`; log line "[IOP] <name> not loaded: served by the
  host"). The memory card API was already served by the runtime stubs on the EE side, so mcman / mcserv were
  loaded for nothing. With this the SIO2 register emulation and the pad modules' IOP threads are not part of a
  run at all; only the four sound modules load.
- Runner 02:11. Runs (private dirs, muted, real DualShock 4 connected):
  - cold start, scripted Start: intro skipped, main menu, card files read (`[MC]` lines), 59.99 fps;
  - field from slot 1 (an old state, pad modules inside it idle) with save / load of slot 2: buttons arrive
    (Left `7f ff`, Cross `ff bf`, Triangle `ff ef`), 59.99 fps, 0 unwinds, EE sleep 3208-3401 ms per 5 s;
  - cold start, save in the menu, reload, pad after the reload works, audio in/out ~48000/s;
  - `PS2X_PAD_HLE=0`: all ten modules load recompiled, the traced calls return the same values and the same
    six data bytes (`ff ff 7a 81 7a 84` with the idle pad) as the host library;
  - 0 `[IOP:interp]` lines in all four runs.
- Savestates: a state made by a cold start of this build has no pad modules in it and needs the host pad library
  (the default); older states load in both modes.
- Patches re-exported: sfexa-native-ee.patch (12 files), sfexa-iop-native.patch (16 files: iop_host.h and
  ps2_iop_host.cpp/.h added to the exporter list). Not checked: applying the whole patch chain to a clean tree.
- Left on the IOP side: slices and cycle charging for the four sound modules; `iop_sio2.cpp` and the
  interpreter stay in the build for `PS2X_PAD_HLE=0` / `PS2X_IOP_NATIVE=0` and the difftest. Owner live run on
  this runner pending.

## 2026-11-12 - Native GS: attachment clears for flat full-cover sprites (review item 1)

- Flat untextured opaque sprites with whole-pixel edges are `vkCmdClearAttachments` instead of draws
  (`PS2X_GSN_HWCLEAR=0` off). Replay gate S=8 127/159 @1.7892% (unchanged); GPU S=8 -0.13 ms per present.
- A lean shader for flat sprites measured at no gain (class 7 is write/blend bound): dropped.
- Runner rebuilt 03:00 with it; patches/sfexa-gs-workload.patch re-exported. Live check by the owner pending.
- Details: notes/native_hw_renderer.md "Review item 1".

## 2026-11-12 - Native GS: glow / post-pass shader ceilings at S=8

- Constant-output ceilings: glow 2.34 -> 0.95 ms, post passes 4.68 -> 2.36 ms in the heavy windows (shader 60 % / 50 %).
  Both worth a cheaper shader path; details in notes/native_hw_renderer.md. Experiment code removed.

## 2026-11-12 - Native GS: glow through a CLUT pre-pass

- T8H render-target textures with an expanded CLUT are converted once per barrier generation into an RGBA8 image
  (glow.hlsl, texture slot 1); host samples take one bilinear tap. `PS2X_GSN_GLOWLUT=0` turns it off.
- Gate S=8 unchanged (127/159 @1.7892%). GPU S=8: glow 2.34 -> 1.83 ms heavy, conversion +0.2..0.4 ms; frame
  14.06 -> 13.55 ms heavy, worst fps 65.0 -> 66.9.
- Runner rebuilt; patches/sfexa-gs-workload.patch re-exported (reverse check OK). Live check pending.
- Live run_manual_20261112_035115 (clears + glow LUT, S=8): clean exit, glow looked right (owner). A ~35 s field
  stretch (not the fortress) at game5 10-11, eeframes ~88 / 5 s, vif1ms ~4550 (vs ~2050), presents ~1150: EE held
  back by the GS side. The reference stream has no field, so field cost is not measured offline yet; next: a
  field recording (record_gs.bat), then GLOWLUT / HWCLEAR on/off A/B on it.

## 2026-11-12 - Field slowdown at S=8: recorded and located (GPU bound)

- Stream generated/gs_streams/gs_20261112_035800.gwl.zst (cold boot, field at the end, live game5 ~10 for ~50 s).
- Replay S=8 (RTX 4070 Ti SUPER), per window: hub 4-17 ms per present, field window 59 ms per present, fragEstimate
  18.2M GS px per present (hub 1.4-7.8M). Worst 9.2 fps @3659 with the glow LUT, 9.5 without: not the glow change.
- Field window by pass: variant 51b (T8 textures from GS memory) 27.2 ms, bb (post) 11.5, 73b (glow) 8.4 (10.3
  without the LUT; LUT conversions +1.1), 7 (flat) 5.2, compute other 2.9, DATE setup 1.1.
- Drawdump @3700 (prims > 4096 px): big T8 triangles with texflags 1 (memory T8, GS CLUT, no CPU expanded CLUT:
  no texture cache, four swizzled memory taps + CLUT per sample) next to T8 with cache (68a5). Next: why these
  miss clutHost / the cache, and give them the cache path (one hardware tap).
- Correction: the field cost is not fill rate. Survey of present 3700 (field): the frame's draw list (clear of
  FBP 512, copy to display FBP 655, ~39k primitives) runs three times between two display latches: three full
  frames rendered per frame shown. Fortress present 2500 in the same stream: one frame (9.5k primitives).
  So the GS side does 3x the work in the field; per rendered frame the field costs ~20 ms GPU at S=8.
  HWCLEAR / GLOWLUT off change nothing (9.4 fps). CT24-palette host CLUT tried (0.7 ms), reverted.
  Open: why the field renders three frames per displayed one (frame pacing / flip), live eeframes ~88 per 5 s.

## 2026-11-12 - Field at 10 fps (S=8): cause found in the live metrics, GS frame fence

Recording run 03:57 (run_manual_20261112_035759 .log/.err) against the 60 fps run of 11-11 19:31, also at S=8 from
its menu switch (line 7340 of its .err):
- Per rendered frame the VU1 work is unchanged (vu1cnt ~21k). VIF1 thread wall time is 33 ms against 13 ms; it is
  91% busy, blocked on the full GS queue.
- GS render thread in the collapsed window (draws 29.3M per 300 presents): gif 9.2 s CPU, Present 11.7 s,
  arenaWait 12.2 s. The thread is busy all the time and mostly waits for the GPU. Rendered frames ~27/s; distinct
  frames shown ~10/s.
- EE: [ee:waits] gs=560 ms/s at 0x12000090 (DISPFB2, the flip). A GS privileged write waits until VIF1 drains, but
  nothing waits for the GS thread. The GS queue limit is 16 MiB and a field frame is ~5.7 MiB of GIF, so the game ran
  ~3 frames ahead of the GS thread. The GPU drew all three, while the host's one pending latch (requestPresentationLatch
  drops a latch while another is queued) showed only the newest. That is the "three frames per present" of the
  replay survey. A slip over 16.7 ms therefore locks in at 10 fps instead of costing a few frames.
- Fix (gs_frontend.cpp, ps2_vif1_interpreter.cpp): sfexaVif1FrameFence also waits until the GS thread has processed
  every GIF byte queued at the previous frame's fence (s_gsEnqueuedTotal / s_gsDoneTotal). PS2X_GS_FRAME_FENCE=0
  turns it off.
- New counters every 2 s: "[gs:waits] ms/s fence=… queueFull=… latchDrops/s=…".
- Still open: the GPU cost per field frame at S=8 (~20 ms replay, over the 16.7 ms budget), which the 11-11 runner
  apparently met. That is the next item after this live check.
- Live check 11:20 (run_manual_20261112_112016, runner 10:50, S=8, cold boot). Field windows (vu1cnt ~6.4M per 5 s,
  the heavy load that fell to 10 fps at 03:57) hold game5 57-62 and eeframes 170-186. [gs:waits]: fence mostly 0,
  up to 99 ms/s; queueFull 0; latchDrops 0-1/s. [ee:waits] gs at most 43 ms/s, was 560. Fixed.

## 2026-11-12 - Field at S=8 after the fence: the GS thread's CPU is the limit (profile)

- Live 11:20, field: the GS thread spends gif ~12.7 ms of CPU per frame (3.8 s per 300 presents, 43k primitives a
  frame) and arenaWait only 1-3 ms. The GPU is not the limit at S=8 any more.
- Replay profile of the field stream (gs_workload_replay --profile-from 1000, prof_field.log). Outside the GPU fence
  wait the cost is flat across per-primitive code: emitPrimitive 15.2% of all samples, ProcessGIF 3.4, sideAppend
  3.2, drawKick 2.7, vertexKick 1.7, markTargetRect 1.3, flushUpload 1.2, clutLoad 1.1. That is ~0.3 us per
  primitive.
- Why: emitPrimitive repeats every per-state step for each primitive: scissor, texture page set, guest aliases,
  targetPrimitive, own pages, pending-upload check, hazards, memTexFind, drawStateIndex. Present 3700 has 115,949
  primitives in 3,246 runs of the same state, ~36 per run.
- Plan (RT64 model: GS register writes delimit a draw, primitives append to it): do the per-state work once per run
  and per primitive only the vertex conversion and the run's rectangle union. Picture gate on the reference stream,
  timing on the field stream.

## 2026-11-12 - Primitive runs in the native GS backend (per-state work once per run)

- gs_native_backend.cpp: a "steady" primitive (target memo hit, no load/store/setup/break/barrier/feedback/upload,
  ROV) records a RunRecord. Its key covers the context bytes, attr, topology, register serial, target epoch,
  dirty/state generations, submit serial, CLUT slot, live targets, side base, and the DATE setup (dateFb, DATM, dirty
  list). The next primitive with the same key goes through runAppend: vertex conversion, bounds, arena copy,
  rectangle bookkeeping (hwPrimWritten, markTargetRect). The full path is unchanged. Texture: the same page set
  (TexKey incl. FST span), clean pages, no pending guest pages. Memory-cache textures: the same reach
  (memTexReach) and the same page write stamp (memTexStamp). Any other register write and every entry point
  (upload, flush, present, VRAM read/write, savestate) ends the run. PS2X_GSN_RUNS=0 turns it off. Stats:
  runPrims, runWhy (miss reasons).
- First cut excluded DATE and memory textures: only 227k of 29.3M primitives ran, and gif got slower. With both in
  the run: 25.2M of 29.3M.
- Field stream S=8, replay (runs_time.ps1): gif in the heavy window 3300-3600 is 8.2 s with runs vs 9.1 s without
  (-10%). Other windows are also 3-10% lower.
- Picture: the reference-field gate (gate_runs.ps1, compare-every 50, S=8) gives identical per-latch results with
  runs on and off (54 lines, worst 3.2726% @1550, max_delta 109).
- Profile after runs (--profile-from 3300): the GS thread waits on the GPU fence 55% of the time. CPU left:
  emitPrimitive 11.3% (runAppend 2.9, canonical-copy elision 2.0), ProcessGIF 3.7, sideAppend 2.9, drawKick 2.6,
  vertexKick 1.9. In this replay window the GPU is the limit, not the GS CPU.
- Runner built 2026-11-12 (build_runs.log). Not yet checked live.
- Live check 12:05 (run_manual_20261112_120529, cold boot, S=8). Field windows (vu1cnt ~6.0-6.5M per 5 s): gif
  3.1-3.2 s per 300 presents = 10.5-10.7 ms of GS CPU per frame (was 3.7-3.8 s, 12.4-12.7 ms at 11:20; -16%).
  runPrims ~10.8M of ~12.1M draws per window (88%). game5 58.5-60.2, eeframes 175-181, arenaWait 0.1-1.0 s per
  window. No crash, no visible change reported.
- Follow-up: the elided guest copy now stops after positions and the rectangle (attributes are converted only for
  drawn primitives); elideGuestPrimitive skips re-marking guest pages already marked since the last clear
  (guestMarked, guestPageClears); runAppend skips the guest-page and alias checks when the run's texture set is
  outside guest buffer pages 0-311. Field replay gif, heavy window: 9.1 s (no runs) -> 8.2 -> 7.6 s (-17%).
  Picture gate identical (54 latch lines). Runner rebuilt; not yet checked live.
- Live check 12:30 (run_manual_20261112_123047, cold boot, S=8). Field windows at ~12.2M draws: gif 2.95-3.15 s per
  300 presents = 9.8-10.5 ms of GS CPU per frame (12:05: 3.1-3.2 s; per draw 0.247 us vs 0.260, -5%; vs 11:20
  -20%). game5 59.6-60.0 in the field; two dips (56.3, 55.1) coincide with arenaWait 1.3-1.5 s per window (GPU
  side, a scene change for the second). No crash.

## 2026-11-12 - Native GS: conservative depth export keeps the early depth test (review item 3)

- Measured first (gputime_field.ps1, field stream, S=8, MSAA 1): GPU 12.2-14.9 ms per present in the field windows;
  the largest class is now variant 51b (T8 memory-cache textures, world geometry, depth tested) at 4.6-6.8 ms,
  then bb 2.3-3.0, 73b 1.9-2.2, 7 1.1-1.3.
- Cause: every depth-tested hardware state exports the exact GS Z (SV_Depth), which turns the early depth test off;
  hidden fragments paid texture, CLUT, fog and blend before rejection.
- Fix (draw.hlsl, NativeGs.cmake draw_ps_hw_cz, gs_native_backend.cpp hwDesc): the export is declared
  SV_DepthLessEqual and the vertex Z is raised by 4 units (clamped to 1.0), so the rasterized Z is never below the
  exported one (rounding adds at most half a unit, interpolation error about one ulp). GS depth tests are only
  GEQUAL / GREATER, so the early test rejects only fragments the exact test rejects; the written depth is the same
  exact value. MSAA moves the shader's Z to the sample point, so MSAA keeps the plain export. PS2X_GSN_CONSZ=0 off.
- Result: 51b 4.6-5.0 -> 3.3-3.8 ms (-25-30%); GPU per present in the steady field windows 12.2-12.8 ->
  10.7-11.3 ms (-12%). Picture gate (gate_runs.ps1, S=8): identical to the previous gate, all 54 latch lines.
- Runner rebuilt (build_cz.log); not yet checked live.

### 2026-11-12 12:56 — live check, conservative depth (SV_DepthLessEqual + vertex Z margin)
- run_manual_20261112_125638, cold boot via run_current.bat, owner closed the window. No crashes or device errors.
- Field windows (draws > 9M per 300 presents): gif 2.91–3.27 s per 300 presents (12:30 run: 2.71–3.15 s), so GS CPU is unchanged; arenaWait mostly 2–450 ms, with two spikes of 1.5–1.6 s (12:30: up to 1.27 s).
- game5 in the field and after it: 57.8–60.5. The lowest in-game value was 57.8 (12:30 dips: 56.3/55.1). The final 52.4/20.2 windows are the shutdown (vu1cnt=0).
- Verdict: no regression in fps or stability. The GPU saving measured in the replay (51b 4.6–5.0 → 3.3–3.8 ms per present) does not show as an fps change live, because the field already ran at ~60.

### 2026-11-12 — GPU program, review items 2 and 4: glow coarse shading, early tests for post sprites
Measured first: PS2X_GSN_POSTTRAP=1, a new trap that groups post / glow / untextured hardware primitives by state and geometry,
plus PS2X_GSN_GPUTIME=2, which splits hardware draws by sample set, Z write, blend and Z test. Field stream, S=8.
- Glow (73b): 4 blended full-screen sprites per present, about 284544 GS px each (≈18 M host px each at S=8).
  T8H render-target texture through the glow lookup.
- bb: mainly two blended full-screen copies of the frame (tbp 0) into fbp 143, 284544 + 212992 GS px,
  hw 838f (Z write, no Z test). Plus small unblended copies into fbp 432/504.
- The split showed the cost of bb's sample-0 pass (kHwSet0, 1/64 of the pixels): 1.22 ms against 0.76 ms
  for the 63/64 pass. The state writes Z, and the shader can discard, so the stencil ran after the shader:
  the GS-exact path was shaded on all 31.8 M host px, about 26 Gpx/s. The glow's sample-0 pass (no Z, early
  stencil) ran at about 172 Gpx/s.

Changes (PS2Recomp tree):
1. Coarse shading (VK_KHR_fragment_shading_rate, rhi DeviceCaps::maxShadingRate, DrawPipelineDesc::shadingRate):
   - only the glow's kHwSetRest pass (T8H render-target texture), one sample;
   - the GS sample point (kHwSet0) stays per pixel, so the GS-resolution gate is unchanged;
   - rate min(2, S/2). PS2X_GSN_COARSE=0 turns it off; PS2X_GSN_COARSE_RATE=4 allows 4x4.
   - Host-resolution check: new replay frame shots (PS2X_REPLAY_SHOTS) plus C:\sfexa\shotdiff.py, latch 1800.
     - 4x4: visibly steps the glow outline around characters. Display-res (1920/2560 box) max delta 81-102,
       0.10-0.13 % of px over 16. Rejected as the default.
     - 2x2: display-res max delta 25-35, 0.004-0.011 % of px over 16. Taken.
   - Glow 1.85 -> 0.80 ms per present (4x4 would be 0.62).
2. Early depth / stencil for sprite batches (kHwEarly):
   - applies to a batch that tests or writes Z, made only of sprites;
   - each sprite must lie inside its scissor, by the GS coverage rule (ceil of the edges above S=1);
   - the state must be discard-free: no alpha test (or ALWAYS), no AA1, no ZTST NEVER, no two-pass DATE.
   - Build: VS draw_vs_hw_ez (exact Z / 2^24, no +4 margin; a sprite's Z is constant, D32F holds Z24 exactly)
     plus the no-export PS (nz, [earlydepthstencil]).
   - PS2X_GSN_EARLY=0 turns it off. earlyDraws=1200 per 300 presents on the field.
   - bb Set0 1.22 -> 0.25 ms per present.

Result, GPU ms per present over steady field windows: 10.7-11.3 (after conservative depth) -> 8.8-9.2.
Menu windows: 5.0 -> 3.6.
Picture gate (gate_runs.ps1, S=8, 78 compares incl. VRAM/Z): identical in every latch line with the baseline.
Host-resolution frame 1800: bit-identical between the builds with and without kHwEarly.

### 2026-11-12 — "dirty" upscaled picture: diagnosis
Tools:
- Replay frame shots at output scale 8: PS2X_REPLAY_SHOTS=<dir>, PS2X_REPLAY_SHOT_EVERY, --from/--to.
- C:\sfexa\shots.ps1 drives them.
- C:\sfexa\gridnoise.py: mean |pixel - mean of its 4 neighbours| for each position inside the S x S block.

Result, field latch 1800, S=8:
- The GS sample point (block position 0,0) deviates 8.02 on average from its neighbours, against ~1.2-1.7 at
  every other position. 6.8 % of those pixels deviate by more than 24, against ~0.3-1.1 % elsewhere.
- Positions (0,1), (1,0), (0,7) and (7,0) carry ~3.0: bleed through the post passes' bilinear taps.
- The result is a dot grid every S host pixels over the whole frame, including flat HUD colours
  (crop C:\sfexa\s0_crop.png). At a downscaled display this reads as noise / micro-flicker.

Cause, verified with PS2X_GSN_EXP=8388608, which sends sample 0 of render-target textures through the texture unit:
- the grid vanishes (position 0,0 drops to 1.20; every other position unchanged);
- so the dots come from render-target-textured draws (post copies, glow), whose sample 0 takes the GS-exact
  filter on the 1x texel grid while the other 63 samples take the hardware filter on the 8x image.
- Memory-textured draws do not contribute.

That bit is not a fix: gate within_budget 24 -> 3 of 78, worst 3.27 % -> 74.08 %, max delta 109 -> 235. The exact
lane is what memory, the gate and the next exact reads depend on, and the error compounds through the post chain.

Structural fix to do (the RT64 split):
- the GS-exact lane leaves the host atlas and becomes its own 1x colour + depth target set;
- the host atlas gets all S x S samples from the host path;
- the exact pass of each hardware batch renders at 1x, which also replaces the full-resolution
  stencil-masked kHwSet0 pass (glow 0.42 ms, bb 0.25 ms per present today).
Users of sample 0 to move:
- resolve to memory, load (write both), clears, target copies, depth store;
- shader-ROP pass 1 (writes the exact lane) and pass 2 (now every host sample);
- DATE setup on both depth images, the glow lookup (host), the gate snapshot.

### 2026-11-12 — "dirty" upscaled picture: fixed (exact lane in its own 1x mirror)
Change (gs_native_backend.cpp mirror(), draw.hlsl gMirror / mirrorPixel; on at S > 1 without MSAA; PS2X_GSN_MIRROR=0 restores sample 0):
- The GS-exact lane is a 1x mirror of the atlas: host rows [atlasH (S-1), atlasH S), one pixel per GS pixel.
  - The shelf allocator keeps that corner (allocH()); the rest of its rows is a hole.
  - The host samples hold only host-path values.
- Writers and readers of the exact lane moved to the mirror:
  - resolve to memory reads it; target load writes host samples and the mirror;
  - the 16:9 target copy, hardware depth load / store / partial store / move, DATE setup and attachment clears
    act on both.
- Shader ROP:
  - pass 1 (1x raster) writes the mirror;
  - pass 2 now covers every host sample, sample 0 included.
- Hardware ROP:
  - every batch at S > 1 is two draws: set 1, all host samples (no stencil mask, coarse shading allowed);
  - set 2, kHwMirror: the 1x mirror (viewport unchanged, vertices at mirrorBase + origin / S + p, line width 1).
  - hwSample0Mask is no longer used.
- Exact texel reads of render-target textures (gSub0) read the mirror.
- The picture gate compared sample 0 of each host block, which no longer holds exact values.
  - New PS2X_GSN_SCANOUT_EXACT=1 scans out the exact lane at 1x; C:\sfexa\gate_runs.ps1 sets it.

Results:
- Gate (reference stream, S=8):
  - compared=78, within_budget=24, worst 3.2726 % at 1550, max delta 109: the baseline numbers.
  - Summed over the 54 listed latches: display pixels over tolerance 112825 -> 112820, vram bytes
    9568884 -> 9568889.
  - Per latch: +-1-6 pixels (1x raster interpolation vs host sample 0).
- Host-res grid noise, field latch 1800 (gridnoise.py):
  - position (0,0) mean deviation 8.02 -> 1.20, over-24 share 6.8 % -> 0.37 %;
  - the bleed at (0,1), (1,0), (0,7), (7,0) is gone; every position is now 1.1-1.8.
- GPU time on the field stream (PS2X_GSN_GPUTIME=2), per present:
  - steady field windows 8.8-9.2 -> 7.6-8.2 ms; menu 3.56/3.20/3.84 -> 3.38/3.11/3.59 ms;
  - heaviest window 47.0 -> 41.3 ms;
  - replay wall time 77.1 -> 68.8 s.
  - The exact pass now shades 1 pixel per GS pixel instead of S x S, stencil-masked.
- Draw calls about double (stats window 30450 -> 55390): every hardware batch gets its 1x mirror draw. That is
  ~185 per present.
- Live (run_current, runner 14:40, run_manual_20261112_144101, 240 s, closed by me, no input):
  - no errors; host 240 Hz, vsync 59.98, game5 30.6 (intro), earlyDraws=2400 per window.

## 2026-11-12 — GPU load at 8x: where the time goes (live + replay measurements)

- Trap (texWhy class counters per state, GS Mpx per present): live heavy scene had 8.5 Mpx/present of T8 memory
  textures with NO expanded CLUT (class 4) -> no texture cache, every host sample (64 per GS pixel, AF16 loop) ran
  the GS-exact decode; 51b = 12 ms of 18.8-20 ms per present. Cause: the CLUT was loaded on the GPU
  (hostClutMiss noUpload ~660 loads/present: palette source not a kept upload), and memTexFind required clutHost.
- Fix: memory-texture cache entries under a GPU CLUT slot. texcache.hlsl reads the GPU CLUT slot (CSA/CPSM/TEXA as
  draw.hlsl clutColor) when push.stride bit 29; key = clut load id + CPSM/CSA/TEXA; the state memo key includes the
  clut load id (hostClutWord field) so a reused slot never returns a stale cache position.
  PS2X_GSN_MEMTEX_GPUCLUT=0 = old path. Live: class 4 gone in every scene; heaviest window 18.8-20 -> ~15 ms per
  present, 51b 12 -> 7 ms. Picture gate on gs_20261112_191404 identical on/off (87 compares, same numbers).
- Floor measurement (replay of the field stream, heavy window, PS2X_GSN_EXP bit 30 = constant colour): 10.6 -> 8.0 ms.
  ~75% of GPU time is raster/depth/blend of the host samples, not shader. Bit 28 (no depth export): no change;
  bit 27 (no blend): ~-0.4 ms; bit 25 (no depth): 7.25 ms. Fragment invocations (PS2X_GSN_FRAGSTATS=1): ~440M per
  present (~6.9 Mpx GS x 64, ~30x screen overdraw by the game).
- Upload-queue barriers (~85 per present, overlap flushes): removing them changed nothing (11.7 vs 11.8 ms). Closed.
- Replay run-to-run noise is up to ~1 ms on the heavy window (10.6 / 11.7 for the same build): compare in one session.
- Removed coarse shading (VK_KHR_fragment_shading_rate) on the glow: hwShadingRate always 1 (owner rule: no VRS).

## 2026-11-13 — GPU load at 8x: colour compression ruled out, cost map per pass

- Colour compression hypothesis (atlas R32_UINT + STORAGE + MUTABLE_FORMAT seen as RGBA8 attachment): ruled out.
  Timing build rendering every hardware draw into a separate COLOR_ATTACHMENT-only RGBA8 image (no storage, no
  mutable format): heavy window 11.89 / 11.81 ms vs base 11.81 / 11.68 (interleaved) -> no gain. VkImageFormatList
  {R32_UINT, RGBA8}: 11.78 / 11.66 -> no gain. Both experiments removed again.
- Coarse shading plumbing removed from the RHI too (device feature, extension, pipeline state, DeviceCaps field,
  DrawPipelineDesc::shadingRate): the extension is no longer enabled on the device.
- Replay note: the stream's recorded PS2X_* settings override the environment. PS2X_GSN_SCALE in the environment
  did nothing (all earlier replay timings were at the recorded scale 8). Use PS2X_GSN_SCALE_SCHEDULE=1:<S>, or the
  new PS2X_REPLAY_KEEP=KEY1,KEY2 (keys keep the replay's environment, e.g. PS2X_GSN_ANISO).
- Short timing runs: floor_live.ps1 -Stop <latch> (191404 heavy from latch ~4019: --stop 4700 = 9 s;
  035800 heavy field windows 4-7: --stop 2200).
- Stream 191404 heavy window by scale: S=1 2.76 ms, S=4 6.8, S=8 11.8 per present; no colour write: S=4 5.6,
  S=8 8.4. The cost is per host sample, growing sublinearly (no L2-thrash cliff).
- Stream 191404 heavy (S=8), base / constant colour / no colour write, ms: bb (render-target texture, post)
  2.05 / 1.03 / 0.62; 73b (T8H CLUT over a render target, glow) 1.55 / 0.86 / 1.40; 52b 1.5 / 0.9 / 1.19;
  compute "other" split: depthMove (D32S8 copies between fb/z pairs) 0.55, glow LUT 0.36; dateSetup 0.43.
- Stream 035800 (field, 51b-heavy like the live heavy scene) windows 5-6: total 11.6 / 10.0, 51b 3.5 / 3.1,
  73b 2.0 / 1.7, bb 1.0 / 0.8. Constant colour: 51b 3.1 -> 1.7, 73b 1.7 -> 0.8 (shader ~3-3.5 ms of the window).
  51b textures are class 2 (cache tap, one hardware bilinear sample) except sample 0 of each GS pixel (GS-exact
  path incl. the AF loop). Sample 0 through the cache too (timing EXP 1048576): 51b -0.4 ms; AF 16 -> 1: same
  -0.4 ms. The sample-0 exact path (warp divergence) is ~0.4 ms; the HW fragment shader uses 72 registers, 22 KB.

## 2026-11-13 — Native sound, step 1: host voice mixer + native libsd

- New in the runtime (ps2xIOP/src/audio): `HostMixer` (2 cores x 24 voices, VAG decode, ADSR, pitch, sweeps,
  reverb, core input streams; driven by function calls, no registers, no DMA; the math is the SPU2 model's, noise
  voices stay silent as before) and `NativeLibSd` (every export of the disc's Sound_Device_Library 3.x by ordinal,
  semantics from its disassembly). The recompiled drivers (SNDF, CRI ADX, sdrdrv) import it instead of the disc IRX;
  the libsd IRX is not loaded and the SPU2 register model is out of a run.
- `PS2X_SOUND_NATIVE`: unset/1 = native (default), 0 = disc libsd on the SPU2 model, shadow = the disc libsd serves
  and the native one gets the same calls; both outputs are compared sample by sample.
- Shadow run (cold start, 150 s, intro skipped by the owner, title): 6.72 M frames, 11.33 M non-zero samples,
  0 differing samples (C:\sfexa\run_eetest_sndshadow.err).
- Native run (cold start, 150 s, save at 100 s, load at 125 s; run_eetest_sndnative.err): "Sound_Device_Library not
  loaded", no [libsd] warnings, no [IOP:interp] lines, audio in ~48000/s, 0-1 underruns, 0 dropped. First 15.02 s
  identical to the legacy dump sample for sample (after that the owner skipped the intro in the legacy run only);
  the intro movie's audio plays to its end (~95 s), then the title. State save / load keeps the sound.
- Savestates: the native sound state is appended to the "iop" section. An older state (libsd IRX in memory) keeps
  playing through the SPU2 model; native sound starts from a cold start.
- Not covered yet: field / battle SFX and SNDF reverb in native mode (shadow covered the title only), a long
  session, the owner's live run. Block transfers in the read direction and batch commands that write to EE memory
  are not implemented (not used so far: each logs once). Pacing is still IOP time.
- Patch: sfexa-iop-native.patch re-exported (20 files); the chain applies on a clean tree and reproduces the files.
- Host-lane HW shader variant (kVariantHostLane bit 16 + kVariantCacheTex bit 17, draw.hlsl V_HOSTLANE /
  V_CACHETEX; PS2X_GSN_HOSTLANE=0 off): set 1 of a mirrored batch never has sample 0 or the exact lane, so those
  are compile-time false there; when every state of the batch reads the memory-texture cache the texture read is
  compiled down to the one cache tap. hwPipes key: variant 18 bits | hw << 32. Result (interleaved, 2 rounds):
  035800 field windows 11.2-11.5 -> 9.4-9.5 ms, 9.6-10.0 -> 7.6 ms per present (51b 3.1-3.5 -> 1.9-2.3,
  73b 2.0 -> 1.25, bb 1.0 -> 0.8); 191404 heavy 11.85 -> 10.13 ms. Host-resolution frames (shots 1500-2100 of
  035800, 5472x3328) identical bit for bit on/off. Runner rebuilt; not yet run live.
- Sibling exchange: one series ran 2-3x slower in both variants (GPU busy elsewhere); discarded.

## 2026-11-13 — Native sound: field check, mixer follows the audio device

- Shadow run on the field (cold start, title, Start, hub, dungeon, attacks; run_eetest_sndshadow2.err): 5.28 M frames,
  7.91 M non-zero samples, 0 differing samples against the SPU2 model.
- Native run, same route, then ~13 min of the owner playing in it (run_eetest_sndnative2.err): no [libsd] warnings,
  no [IOP:interp] lines, 48000/s. Underruns / drops only around host-menu pauses ("[menu] closed", 363 ms frame).
- Host audio clock: `followAudioDevice` (iop_emulator.cpp). IOP time (already tied to the host steady clock) says
  how many samples are due; the cycles one sample costs are 768 +- 4, set every 100 ms from the average device
  queue (`IopHost::audioQueuedFrames`, `PS2AudioBackend::queuedPcmFrames`) against 1920 frames, one step per
  250 frames of error. Nothing is dropped or repeated. `PS2X_SOUND_CLOCK_LOG=1` prints the range every 5 s.
  Run (170 s, run_eetest_sndclock.err): the queue fell ~2.5 frames/s (device faster than the steady clock) until
  step 1 held it at 1650-1750 frames; 0 underruns, 0 dropped. Legacy / shadow paths are unchanged (768 fixed).
- Unattended note: ee_test.ps1 cold start + one Start press at the title reaches the hub in ~6 s (the card in
  PS2X_MC_ROOT has a save); pad.txt in the control folder drives the rest.
- Patch: sfexa-iop-native.patch re-exported (22 files, now with ps2_audio.cpp/.h); the chain applies on a clean tree.

## 2026-11-13 — Scanout switch renamed, dead switch removed

- `PS2X_PCSX2_SCANOUT` is now `PS2X_CIRCUIT_SCANOUT` (same meaning: show one display circuit raw when EXA points
  both PCRTC circuits at the same 512x416 buffer one line apart). Header `sfexa_pcsx2_scanout.h` ->
  `sfexa_circuit_scanout.h`, `sfexaPcsx2Plan` -> `sfexaCircuitPlan`, log tag `[sfexa:circuit-scanout]`,
  test `tools/windows/test_circuit_scanout.py`. The old name is not read any more.
- `PS2X_SHARP_SCANOUT` removed from run.bat, check_blockers_local.ps1, launcher/settings.ps1 and ee_test.ps1:
  no code read it.
- Patches sfexa-runtime, sfexa-gs-workload, sfexa-host-menu edited in place; the whole chain applies on a clean
  eb8688b. Older entries here and in STATUS.md keep the old name as history.
- gs_workload_replay maps the stored key `PS2X_PCSX2_SCANOUT` of older streams to `PS2X_CIRCUIT_SCANOUT`
  (checked on gs_20261112_191404: "env PS2X_CIRCUIT_SCANOUT=1"). Not yet in sfexa-gs-workload.patch (next export,
  together with PS2X_REPLAY_KEEP).
- Check: runner and replay rebuilt; 035800 host frames 1500-2100 at 8x bit-identical to the host-lane baseline.
- releases/ProjectGeoFortress-Win keeps the old name on purpose: it pairs with its own older exe.

## 2026-11-13 — Patches re-exported, chain reproduces the tree

- sfexa-gs-workload.patch: today's renderer work (VRS removal, host-lane variant, compute timer split,
  PS2X_REPLAY_KEEP, old scanout key in replay) plus files that were in the tree but not in the patch:
  shaders/msaa.hlsl, shaders/glow.hlsl (NativeGs.cmake already compiled them), tools/gs_replay_profiler.cpp.
- export_host_menu_patch.py: the push-constant edit's before text now has the mirror bit (1u << 24), so the
  gs-workload export undoes the menu's aniso edit again.
- sfexa-runtime.patch: sections of gs_frontend.cpp, ps2_runtime.cpp, ps2_vif1_interpreter.cpp and ps2_memory.cpp
  rewritten from the tree with the new tools/windows/export_runtime_sections.py: GS frame fence and [gs:waits]
  (11-12), host swap interval (PS2X_HOST_HZ_MAX) and the area present filter, VIF1 op counters in us and the
  'g' wait kind as the tree has them (the 11-07 drift is gone). sfexa-native-ee.patch re-exported on top.
- Check: pinned eb8688b + the build.bat chain = the PS2Recomp tree (diff -r over ps2xRuntime, ps2xIOP,
  ps2xRecomp, CMake; only generated code differs).
- Release folder releases/ProjectGeoFortress-Win refreshed from package-release.ps1 (staged, then copied over):
  runner 01:07 (host-lane variant, circuit scanout name), launcher, patches; the installed data/, saves/ and the
  owner's runtime/ps2EntryRunner.settings.ini kept. ProjectGeoFortress-Win.zip rebuilt from the fresh package
  (170 entries, fresh defaults, no data or saves), .sha256 updated.

## 2026-11-13 — Runtime window title

- The runner window is titled "Project GeoFortress | SLUS_215.67" (was "PS2-Recomp | SLUS_215.67"; the ELF name
  part is unchanged, the game is not in games_database). ps2xRuntime/src/main.cpp, new section at the end of
  sfexa-runtime.patch; the build.bat chain still reproduces the tree. Runner rebuilt; release folder exe, sums and
  ZIP updated.

## 2026-11-13 — Softer picture: the present area filter (cause found)

- The owner's "softer text since recently": the runner draws the frame into the window through an area (box) filter
  since the 11-12 18:53 build (ps2_runtime.cpp areaFilter, "[present] area filter on"; every run before 18:29 has
  no such line and drew nearest). PS2X_PRESENT_FILTER=0 restores nearest.
- The renderer does not blur the HUD: in the 8x frame (035800 latch 2000) 97-98 % of the strong edges of the
  HP/MP, "Lv. 3" and item-count text are 1 host pixel wide. Sprites are filtered as the game's TEX1 asks.
- At the owner's window (2434x1369 output from 5472x3328): the 99th percentile edge step falls from 154-170
  (nearest) to 129-130 (area): hard edges spread over two window pixels. Lanczos3 / bicubic do not get it back
  (125-129). Nearest keeps the step but drops rows and columns (the crawling stripes the filter was added for).
  Crops: generated/present_filter/present_compare.png.

## 2026-11-13 — Menu option "Output filter" (sharp by default)

- Host menu (R1+Select / F1): "Output filter" = sharp (default; nearest, as before 11-12) / smooth (the area filter).
  Live option: ps2_host_menu::presentSmooth() atomic, read by the present every host frame; PS2X_PRESENT_FILTER=1
  starts smooth. The area shader is always compiled; the log says "[present] area filter ready, output sharp at start".
- Two hidden ee_test runs from slot 1 (shot at 25 s): 99th percentile edge step 136/127 (sharp) vs 116/105 (smooth).
  The live toggle itself was not exercised in a test run.
- Patches: sfexa-host-menu.patch (menu files + 5 EDITS for ps2_runtime.cpp's present). Chain applies on a clean
  eb8688b worktree; touched files match the tree except ps2_runtime.cpp's IOP host-clock lines, which are the
  audio session's unfinished IOP-slice / VBlank work and stay out of these patches (it exports them itself).
- Release folder not refreshed: the runner exe in out\build-clang carries that unfinished IOP work.

## 2026-11-13 — IOP on a host thread, VBlank from a VI thread

- Design and code: notes/native_iop_time.md. Switches `PS2X_IOP_THREAD=0`, `PS2X_VI_THREAD=0` (both default on).
- Runner built 01:40 (build_iop_host_clock.log, exit 0). Hidden ee_test runs, cold start, Start at 25 s:
  - iophc (new, 120 s, save 70 / load 90): field at 59.9-60.1 fps from 50 s on; audio in/out 47970-48025 per s,
    queue ~1700-2100, one underrun line at start; [ee:vi] 1792-1799 VBlanks per 30 s, 0-4 merged; rpc-stuck 0;
    state saved 73 ms, loaded 45 ms, play continues at 60. Missed vsyncs over 120 s: 12.
  - iophc_vioff / iophc_iopoff (one switch off each, 80 s): 60 fps, missed 11 / 10, no rpc-stuck, no underruns.
  - iophc_old (both off): 30 fps in the end. Not a regression: the scripted Start landed between the two attract
    movies (aspect log: game scene 2 state 4 -> movie again), the movie plays at 30. Repeat iophc_old2: field
    at 60, missed 46 over 80 s.
- Seen in both paths, not from this change: 8 ms `host.swap` hitch lines (also in sndnative2 before it), the
  `vsync5=3.7e18` stat glitch on a state load.

## 2026-11-13 — Savestates remade from a cold start (native sound)

- The old slot 1 (generated/states, ee_test_states) held the SPU2-model sound state; moved to
  C:\sfexa\trash\states_spu2_20261113\. Only cold-made states are used from now on.
- Cold run, no state, private dirs, PS2X_PAD_SCRIPT="10=start;14=start;18=start;22=start": logos, title (cursor
  already on Load), Load list (save 20, Fortress Control Room, Cyrille Lv 40) and the field at ~46 s. Saved at
  60 s ([state] state saved, slot 2, 68 ms) -> generated/states/slot1.state (46 253 221 bytes) and
  ee_test_states/slot1.state. Loads in 71-92 ms, "3 modules stay recompiled".

## 2026-11-13 — Anti-aliasing "SMAA Extreme"; where the remaining stairs come from

- Menu "Anti-aliasing" gains "SMAA Extreme" (PS2X_POST_AA=smaa_extreme / 3): SMAA 1x with colour edges,
  threshold 0.05, 112 / 20 search steps, corner rounding 25 (HIGH: luma, 0.1, 16 / 8). ps2_post_aa.cpp builds
  a second pass set; sfexa-host-menu.patch re-exported, chain applies, files match the tree.
- Debug: PS2X_CONTROL/frame.req saves the frame after anti-aliasing at its own size (frame.png; the shot.req
  image is the window). Test runs must use a renamed exe copy (ps2EntryRunner_aatest.exe): the owner's
  ps2EntryRunner.settings.ini overrides PS2X_POST_AA / PS2X_PRESENT_FILTER otherwise.
- Field from the new slot 1, S=8 (output 2736x1664), three runs: off / SMAA / SMAA Extreme all 60 fps after the
  load window (0 late of 300 tick frames; Extreme 1 late of 300 in one window). Full frames: SMAA and Extreme
  change almost nothing visible (p99.9 edge step 102 / 94 / 95). The visible stairs are ~8 output pixels wide
  (2 GS pixels): the soft glow halo around bright objects comes from the game's reduced-size buffer (the
  downsample into page 504 reading frame 0), not from geometry edges, so no 1-pixel edge filter reaches them.
  Crops: generated/present_filter/aa_compare.png. Next: how the downsample / halo upscale is drawn.

## 2026-11-13 — Why the 60 fps picture judders: the frame grid never locks

- The owner's last live run (run_manual_20261112_194325) and a hidden run from the new slot 1 both print
  `frame 0.000 ms` in every [run:pace] line: g_sfexaFrameNs = 0, so the present takes a new picture whenever one
  is ready instead of on the 60 Hz grid. Pictures stay on screen 8-27 ms (only ~45 % in 14-18.5 ms) although
  the game makes 60 per second with 0 late frames.
- New always-on line `[present:swap]` (ps2_runtime.cpp, swap-to-swap histogram every 5 s): monitor 240 Hz,
  swap interval 2, but swaps return after ~4.2 ms (one refresh) about 25-35 % of the time and after ~8.3 ms the
  rest (e.g. <=5:221 <=9.5:466). The EWMA "refresh" of those returns is 5.9-7.5 ms, so 16.667 / refresh rounds
  to 2 refreshes = 14.4 ms, more than 1 ms from 16.667, and the grid stays off.
- So the refresh estimate taken from SwapBuffers return times is the broken part: the GL driver returns from a
  swap when its queue has room, not at a display refresh. Fix direction: take the refresh period and the
  vblank phase from the display itself (DWM composition timing: refresh period and last vblank QPC), drive the
  VI thread and the present grid from that; later the own Vulkan swapchain (FIFO + present_wait / present_id)
  gives exact present times.

## 2026-11-13 — IOP and VBlank on host time: no instruction counting, OS-timer waits

- Recompiled IRX code is no longer instrumented: `tools/iop_recomp` emits plain labels (no `tick()` per block,
  no `preempt`); a thread runs to its kernel calls and gives way there when an interrupt is due
  (`interruptDueAtKernelCall`). Host-thread waits (IOP host thread, VI thread, EE inside an RPC call) sleep on a
  high-resolution waitable timer (`ps2x::HostWaiter`, ps2xIOP/src/host_wait.cpp) instead of yield spins. The
  runtime turns the host clock on (`IopSubsystem::setHostClock`); `PS2X_IOP_THREAD` removed (the library
  default is now off, so the upstream tests keep EE-cycle IOP time). Design: notes/native_iop_time.md.
- Cold runs (ee_test, PS2X_PAD_SCRIPT=25=start, 120 s): 60 fps in the field, audio ~48000/s, save 93 ms / load
  44 ms, 0 rpc-stuck / call-abandoned. Missed vsyncs 24 and 15 (iopmodel, iopmodel2) vs 12 on the spin build
  (iophc); input from the owner during those runs is not logged, so they are not a clean comparison.
- Clean runs from slot 1, 60 s, no input: iopss1 missed 2, iopss2 missed 1, iopfinal (diagnostics removed)
  missed 6, all of them in the first 5 s window (state load); 0 in every later window, game5 59.6-60.1. Audio
  in/out ~48000/s, 0 underruns. `[IOP:host]` 32k passes / 30 s, 396 kernel-call yields, longest run without a
  kernel call 150 us. `[IOP:rpc-wait]` 0 waits. `[ee:vi]` OS timer late by ~290 us on average, ~1 ms at most,
  5-6 merged VBlanks / 30 s: no missed frames follow from it, so no spin tail was kept (a `PS2X_VI_SPIN_US` /
  `PS2X_IOP_SPIN_US` trial build existed only for this check).
- EE timers seen with a temporary log: T0 0x82, T1 0x82, T2 0x382 compare 0xffff (EE cycle count = host time).
- Patches: sfexa-iop-native.patch (+ host_wait.h/.cpp), sfexa-native-ee.patch re-exported; the six-patch chain
  on eb8688b reproduces the tree (203 files, 0 differ).
- Fix (built, hidden runs; not yet watched live): the frame grid runs on the display clock (first version below,
  phase-locked version after the regression further down).
  - src/lib/sfexa_display_timing.{h,cpp} (host-menu patch, CMake source line in the same patch): refresh period
    and last vblank from DwmGetCompositionTimingInfo, dwmapi loaded at run time. The period is the nominal
    rateRefresh: qpcRefreshPeriod jumped between 2.08 and 4.167 ms at 240 Hz (a first try with it gave a 17.475 ms
    grid). QPC is converted to steady_clock ns (same epoch under MSVC).
  - ps2_runtime.cpp: the grid is absolute 60 Hz slots whose boundaries sit on real vblanks; the origin is realigned
    to the latest vblank on every call. A new picture is taken at the first present of each slot, and the VI
    thread's anchor (g_sfexaSwapAnchorNs) is the slot boundary itself. g_sfexaRefreshNs = one display refresh.
    Without DWM timing the old CPU-time rule and the swap EWMA stay as the fallback.
  - A first attempt (new picture every N counted swaps) failed: ~84 pictures/s, lock swinging +-8 ms, because the
    driver does not hold every swap to two refreshes (~170 swaps/s at interval 2).
  - `[present:swap]` now also prints `refresh X ms (display|swap estimate, measured a..b)` and `pictures held
    1 frame:N 2:N 3:N 4:N more:N` per 5 s.
- Result, 60 s hidden runs from slot 1, S=8, 16:9 (vs1 = before, vs4 = after):
  - before: `frame 0.000 ms` in [run:pace], the grid never locked.
  - after: refresh 4.167 ms from the display, grid 16.667 ms; pictures held 1 frame 283-299 per 5 s, 2+ frames 0.
  - `[60fps:frames]` after the load window: 0 late of 300 tick frames, frame 16.7-17.0 ms avg; the first window
    after the state load has 8 late (the old build had 4-7 there).
  - `[ee:vi]` OS timer late ~294 us on average, as before.
  - A hidden window may swap differently from the visible one, so the owner's live run is the real check.
- Regression found (the IOP session's run, then confirmed in vs4): game5 59.0-59.99, mean ~59.4 (was ~59.9), VI posted
  1776-1786 VBlanks / 30 s instead of 1800; the owner saw the speed read 58-61 live.
  - Cause (trap build: per-line vblank-stamp phase error, VI re-aligned periods, steady_clock - QPC offset): 35-65%
    of DWM's qpcVBlank stamps sit half a refresh off the 240 Hz lattice (the 2.08 ms "measured" period). The grid
    origin was re-picked from every stamp, so the anchor jumped by up to a refresh; the VI thread re-aligned to it
    and dropped VBlanks. One sample also reported rateRefresh = 2.978 ms, which turned the grid off for 5 s.
  - Not a clock mismatch: steady_clock and the QPC time DWM stamps use agree to 0.0-0.5 us.
  - Fix: the grid origin is chosen once and phase-locked (each new stamp moves it by 1/16 of its error within one
    refresh; stamps off by more than a quarter refresh are ignored). A new DWM period is taken only after 1 s
    without a break.
  - Trap lines kept (always on): `[present:swap]` ... `vblank stamps N taken (err max X ms) N rejected;
    steady-QPC a..b us`; `[ee:vi]` ... `re-aligned periods N long N short`.
- Result (pll1, pll2: 60 s hidden from slot 1, S=8, 16:9):
  - game5 59.94-59.99 in every window after the load;
  - VI posts 1795-1796 + 4-5 merged = 1800 / 30 s;
  - 0 long/short VI periods; lock error 0..1-3 ms (was +-8 ms);
  - pictures held 1 frame 300/300 per 5 s;
  - 0 late tick frames after the load window.
- Overlay (F3): game and vblank rates are now averaged over 2 s (four 0.5 s windows), and the vblank rate is shown.
  One frame more or less in a lone 0.5 s window read as 58-61 at a steady 60.
- Owner's live run (run_manual_20261113_113426): the host rate jumped. 776-888 swaps / 5 s (155-178/s) at 240 Hz with
  swap interval 2: the windowed GL swap returned after 4.2 or 8.3 ms, as the driver queue had room, never a steady
  120. The 60 Hz picture grid stayed exact (300/300), but which swap reached the screen was the driver's choice.
- Fix: host present pacer (ps2_runtime.cpp, before EndDrawing; sfexa_display::sleepUntil = high-resolution
  waitable timer). Exactly one swap per host slot (2 refreshes at 240 Hz) on the phase-locked vblank grid,
  submitted 0.5 ms after the slot's vblank with GL swap interval 1, so it flips at the next vblank and the driver
  queue holds at most one. Two swaps never go into one slot; a swap more than 2 ms late goes to the next slot
  (counted). `PS2X_HOST_PACE=0` = the driver's interval as before. `[present:swap]` gained `host pacer N on time
  N late N slots skipped`.
- Result (hp1, 60 s hidden from slot 1, S=8): 600-601 swaps / 5 s, every swap-to-swap interval 7.5-9.5 ms, 0 late,
  0 skipped after the load window; pictures held 1 frame 300/300; VBlanks 1800 / 30 s; 0 late tick frames.
- Patches: sfexa-host-menu.patch and sfexa-native-ee.patch re-exported; the six-patch chain on eb8688b
  reproduces the tree (205 files, 0 differ, line endings aside).

## 2026-11-13 — Vulkan swapchain output, bound to the monitor's hardware vblank

**What.** The host frame goes out through our own Vulkan swapchain instead of the GL window swap
(ps2xRuntime/src/lib/sfexa_vk_present.{h,cpp}, built into gs_native; `SFEXA_VK_PRESENT`).
- Own device, own function table (vulkan-1.dll via LoadLibrary), VK 1.1, swapchain + external memory/semaphore
  (Win32), present_id/present_wait optional.
- Child HWND over raylib's window (click-through). GL draws the whole host frame into a shared R8G8B8A8 image
  (OPAQUE_WIN32 memory object, glDone/vkDone semaphores); Vulkan blits it flipped into a 3-image B8G8R8A8 swapchain.
- Present mode FIFO by default (`PS2X_VK_PRESENT_MODE=fifo|mailbox|immediate|fifo_relaxed`). `PS2X_VK_PRESENT=0` =
  old GL swap. Any init failure falls back to GL with a `[present:vk] off, ...: why` line.
- Picture checked: the screen grab of the window matches the FBO frame (orientation, colour).

**Hardware vblank (sfexa_display_timing: startVBlankThread / lastVBlank / waitVBlank / keepDisplayOn).**
- A TIME_CRITICAL thread waits on D3DKMTWaitForVerticalBlankEvent for the window's monitor (gdi32 entry points,
  structs declared locally) and stamps every vblank (steady ns).
- Raw dump (`PS2X_HW_VBLANK_DUMP=<file>`): the event fires again 30-80 us after a real vblank for most refreshes
  (2812 of 6000 intervals < 0.25 ms); real ones every 4.13 +- 0.05 ms. Repeats sooner than half a refresh are dropped.
- Period fitted over the last 512 kept stamps (~2 s): 4.16737-4.16752 ms. Started from the DWM nominal period
  (bootstrapping from the shortest interval once locked onto 1.389 ms = a third, then confirmed itself); a fit more
  than 1% off nominal is thrown away.
- The grid uses these stamps and this period. Its origin is moved forward by whole slots: from a fixed start-up
  origin a 0.1 us period error became 1 ms after 10000 refreshes (err max 0.36 -> 1.04 ms, then all stamps rejected).
  After 30 stamps in a row off the grid it re-locks in one step.
- A failed wait (seen once, 25 s into a run) or failed first open no longer stops it: the adapter is reopened every
  100 ms (`[display] hardware vblank ...` lines with the NTSTATUS); callers use the compositor path meanwhile.
- Monitor powered down (owner away): open fails with 0xC01E0006 every time, no vblank events at all. The runner now
  calls SetThreadExecutionState(display required) while it runs, as games do; it cannot wake a monitor already off.

**Present timing (vkPresentOnGrid).** Target vblank V = slot boundary + lead refreshes (`PS2X_VK_LEAD`, default 3).
- With hardware stamps: wait for the hardware vblank V - p, present half a refresh later
  (`PS2X_VK_AFTER_VBLANK_US`).
- Found on the exact grid: a present made 0.3 ms after a vblank sits on the compositor's pass and goes up one or two
  refreshes later (3/5 pairs, 6-12%); one made mid-refresh goes up at a fixed vblank every time.
- Without hardware stamps: present at V - p - 1.5 ms (`PS2X_VK_SUBMIT_US`), grid phase from present_wait minima.
- Shown refresh counts snap present_wait returns (wake-up jitter ~2.5 ms) to the grid vblank before them.
- Diagnostic: `PS2X_VK_SHOWN_DUMP=<file>` writes 900 presents (return, snapped, target, origin, period, previous,
  present call, waited vblank).

**Results (32-60 s hidden runs from slot 1, S=8, 240 Hz monitor, 60 fps game).**

| run | output | vblank source | pictures held 4 refreshes | grid err max | [run:long] |
|---|---|---|---|---|---|
| hw_vk (monitor on) | Vulkan | hardware | 900/900 | 0.04-0.08 ms | 0 |
| hw_gl (monitor on) | GL + host pacer | hardware | 300/300 per 5 s, 600 swaps / 5 s | 0.11-0.18 ms | 2 |
| r_vk1-3, hwmove (monitor off) | Vulkan | compositor fallback | 98-100% (rest 3/5 pairs) | - | 0-1 |
| before, DWM grid + present_wait phase | Vulkan | compositor | 97-100% | - | - |

- The one 95 ms host frame per 60 s run is the test harness's FBO screenshot.
- Patches: sfexa_vk_present.{h,cpp} in sfexa-host-menu.patch (NEW_FILES); the CMake block and the ps2_runtime.cpp wiring in
  sfexa-native-ee.patch. The VK frame setup sits a few lines below BeginDrawing so the host-menu edit keeps its own
  context. The six-patch chain on eb8688b reproduces ps2_runtime.cpp, sfexa_display_timing.*, sfexa_vk_present.*
  and CMakeLists.txt exactly.
- Open: the hardware path was measured only while the monitor was on (before the owner left); recheck live.

## 2026-11-13 — Render at 8x: dead depth-move bands, battle cost map, single-source blending

**Dead depth-move bands** (`PS2X_GSN_DEADDEPTH`, default on). A frame target sharing its Z with another frame target
(fb0 at 0,0 and fb2 at 0,416, both 704x416, z=1) moves the D32S8 pair twice per present. When the batch that needs
the move is a depth-writing sprite without depth test or DATE whose fragments are never discarded (stateEarly), the
rectangle it covers is overwritten anyway: hwMoveDepth copies only the bands outside it (inset by one pixel per side
that is not at the target edge; host-scale rounding). Trap `PS2X_GSN_MOVETRAP=N` prints the move sites.
- Battle window of stream 035800 (latches 2000-3000), S=8, interleaved: depthMove 0.517 -> 0.084 ms per present;
  steady windows 7.19/7.66/7.84/7.72 -> 6.78/7.25/7.43/7.31 ms.
- Host-resolution shots 1500-2700 every 150 (9 frames, 5472x3328): identical bit for bit on/off. Picture gate equals
  the baseline (78 compares, within_budget 24, worst 3.27 % @1550, max_delta 109). Live 40 s from slot 1:
  depthMoves 600 (dead 600) per 300 presents, 0 [run:long], 0 late swaps, frame avg 16.7 ms.
- Stats: `depthMoves=N(dead M)`; `dateFull(a/b/c/d)` = full DATE setups by reason (none live / other frame / other
  DATM / dirty area too large). In the battle window all full setups are needed work (600 dirty-too-large or list
  overflow, 300 DATM flips): a merged-rectangle experiment gave nothing and was reverted.
- Glow LUT (`PS2X_GSN_GLOWTRAP=N`): ~12 conversions per present at 5472x3328, duplicates because the glow sprites
  write into the frame the LUT reads (dirtyGeneration moves between sprites). Gain at most ~0.12 ms; validity
  tracking per rectangle is risky. Not taken.

**Battle cost map (035800 latches 2000-3000, S=8, 4070 Ti SUPER; ms per present).** Base 7.44:
51b (T8 memory texture through the cache tap, blend, Z test+write) 1.99, 73b (glow) 0.98, bb (render-target post
sprites) 0.62 + 0.31, 7 (untextured sprites) 0.54 + 0.36, dateSetup 0.43.
- Floor (EXP bit 30, constant colour): 6.08 (51b 1.75); no colour write on top (bit 24): 3.95 (51b 0.98);
  floor without depth (bit 25): 51b 1.99 (the Z test culls overdraw); no blend (bit 27): 51b 1.94.
  51b = raster + depth ~1.0, colour write ~0.77, shader ~0.25: fill of the game's overdraw at 64 samples per GS pixel.
- AF 16 -> 1 changes only set 2 (the 1x exact lane): 51b set 2 0.32 -> 0.18.
- Separate RGBA8 attachment (PS2X_GSN_HWCOLOR=1) again no gain on the draws, and 10.5 ms total from per-scope
  resolves (compression ruled out before too).
- Dual-source blending is the one waste found: timing bit EXP 31 (factors One / OneMinusSrcAlpha) took
  7 0.543 -> 0.346 and bb 0.626 -> 0.550 (total 7.40 -> 7.09).
- GPU time draw tags now carry hwtex / cache / early (path of the batch).
- Heavy window of 191404 (latches 4019-4700): last blocks ~8.9 ms per present; bb 0.70 + 0.59, 73b 0.44, 52b 0.42.

**From the IOP session (queued, present side):** in run_eetest_hwmove one 5 s window (log line ~400) had missed=5
with presents=295 while the game kept 59.989 fps: 5 game frames not presented, game side intact. Their runs before
the VK present had 0 after the load window. To check in the VK present path (monitor was off: compositor fallback).

**Single-source blending (`PS2X_GSN_SINGLESRC`, default on; hw key bits 25 kHwSrcOne, 26 kHwSrcA).**
- kHwSrcOne: destination factor Zero / One (dKc = 0): the shader's source coefficient is 1 at every fragment (the
  D-only branch, PABE), so the source factor is One instead of Src1Color.
- kHwSrcA: source term Cs (A = Cs, B != Cs, D != Cs), C = As or FIX, alpha not written, no PABE: the coefficient is
  min(C / 128, 1) = output 1's alpha; the shader writes it to output 0's alpha (push.blocks bit 25) and the factors
  are SrcAlpha / OneMinusSrcAlpha (Src1Alpha -> SrcAlpha).
- Host-resolution shots: 035800 1500-2700 every 150 (9) and 191404 4019-4619 every 100 (7): identical bit for bit
  on/off.
- Timing (interleaved, 2 rounds): battle 7.32/7.26 (off) vs 7.26/7.37 (on), within noise; 7 0.542 -> 0.516, 51b
  1.76 -> 1.70; heavy 5.77 -> 5.65 (7 0.384 -> 0.351, bb 0.698 -> 0.657).
- What stays dual-source (GPU time tags dual/dst/op/aw): only the standard form with alpha written
  (OneMinusSrc1Alpha, Add, aw=1): 7 0.44 ms in the battle window. Not convertible exactly: the written alpha
  (As / 255) and the factor (min(As / 128, 1)) are two values per pixel and output 0 has one alpha; a constant
  alpha scale breaks above As = 128.
- Clears (tag fff, 0.21 ms) are already vkCmdClearAttachments.
- Timing bit EXP 31 (factors One / OneMinusSrcAlpha everywhere, picture wrong) kept for triage.
- Runner rebuilt. Live 40 s from slot 1 (ps2EntryRunner_aatest): first run after the shader change read 0 bytes of
  pipeline cache, compiled 866 pipelines in the background (57.9 s of thread time, pending 0 after ~15 s) and had 34
  [run:long] (41-54 ms) only in the first three 5 s windows; presents went up after 3/4/5 refreshes (47/206/47).
  Second run, warm cache: 0 [run:long], 300/300 pictures held 4 refreshes in every window, depthMoves 600 (dead 600).
  The cold-cache stutter after every shader change also hits the owner's first launch after an update.
- Unattended recording of a crowded fight: slot 3 load = Chapter 2 story start (Start skips the intro, the hub
  dialogue needs ~25 s of Cross); in the hub the hero stands on the central device and walking did not move him off it
  nor open the warp menu. Stopped; retake when the owner drives a fight.
- sfexa-gs-workload.patch re-exported (dead depth bands, dateFull / glow traps, single-source blending, GPU time tag
  bits); reverse check OK.

## 2026-11-13 — 5 missed presents in one 5 s window: the control-folder screenshot

- Seen by the IOP session in run_eetest_hwmove (line 400: presents 295 in one window, host draw 148 ms instead of
  ~55 ms per window). The same window logs "shot_tmp.png File saved": a PS2X_CONTROL screenshot request.
- Cause: the shot (read-back, resize, PNG encode, rename) ran on the render thread; the PNG encode alone took ~95 ms,
  i.e. ~5 host frames, so 5 presents were missed. Only runs that take control-folder shots are affected.
- Fix (ps2_runtime.cpp, sfexa-runtime.patch): the read-back (LoadImageFromScreen) stays on the render thread; resize,
  ExportImage and the rename run on a detached worker. One shot at a time (atomic busy flag; the request file stays
  until the worker is free and is removed as soon as it is taken).
- Live 45 s from slot 1 (ps2EntryRunner_aatest, run_eetest_shotasync, 2 shots via ctl.sh): presents 300 in both shot
  windows, 0 [run:long], both shots valid.
- sfexa-runtime.patch re-exported (only this hunk changed); the full chain (PR set, runtime, gs-workload, iop-native,
  host-menu, native-ee) applied in a scratch worktree reproduces ps2_runtime.cpp exactly (CRLF aside).
- Separate, queued: run-to-run present phase on the same exe. hwmove and sslive2: target vblank -4.3..0.6 / 4.2..6.8 ms,
  294-300 of 300 pictures held 4 refreshes. sslive, shotasync, shotasync2: target 4.2..10.5 ms, the host frame ready
  up to ~6.7 ms into the slot, and pictures went up after 3/4/5 refreshes (~65/170/65 per 300). Reproduces without
  any shot (shotasync2), so it is not this change.

## 2026-11-13 — Movies on a host MPEG decoder (libmpeg HLE), IPU out of the default path

**What.** CRI Sofdec decodes video through Sony's libmpeg (0x113000-0x116800), which drove the emulated IPU
(`ps2_ipu.cpp`). `overrides/sfexa_movie_hle.cpp` now replaces the eight libmpeg entry points CRI calls (addresses
and semantics in notes/functions.md, "libmpeg entry points"):
- The elementary stream still arrives the game's way: CRI's vibuf ring feeds DMA ch.4.
- The override drains ch.4 itself (`PS2Memory::pullIpuDmaInput`), cuts the stream into pictures with the FFmpeg
  parser and decodes MPEG-1/2 with FFmpeg (one thread, no added delay).
- When ch.4 is dry it runs the guest NoData callback, as libmpeg's wait loop does.
- Pictures go out in display order, in libmpeg's macroblock **column** order, converted with the IPU CSC
  arithmetic (alpha 0x80).
- mp->width/height/frameCount are kept as libmpeg keeps them.
- Sequence end: flush. End flag plus no data: flush, then -1.

Runtime side (`ps2_memory.h/.cpp`, in sfexa-runtime.patch): `setIpuHostDecoder(true)` makes the IPU read idle
(all registers 0) and drops IPU writes, and a ch.4/ch.3 start no longer pumps the IPU. Switches:
- `PS2X_MOVIE_HLE=0`: the old IPU path.
- `PS2X_MOVIE_DUMP=<dir>`: dump every picture the game gets, from either path, for `movie_tools/movie_cmp.py`.

**Bugs found on the way (all in how the IPU model shared ch.4 with the host decoder):**
1. Stall after ~300 pictures. `Ps2Ipu::readBp()` pumps: CRI's vibuf stop read IPU_BP, the IPU pulled 10 qwords
   from ch.4, and the restart rewound MADR by (IFC+FP)*16 = 0xA0 each time. The host decoder then re-read
   duplicated data, and CRI's picture count fell below the 3 its can-decode check needs.
   Fix: IPU reads return 0 in host mode.
2. One corrupt macroblock row in picture 1. FFmpeg reported "mb incr damaged" and concealed 32 MBs of a B frame.
   The cause was an IPU_CTRL reset write still reaching the IPU model: its `pump()` filled the 10-qword FIFO from
   ch.4 between pictures 1 and 2 (MADR 0x15f73c0 -> 0x15f7460 with no pull from the decoder).
   Fix: no IPU writes in host mode.
3. A scrambled picture came from writing macroblocks in raster order; libmpeg's order is MB columns.

**Verified (cold boots, ee_test, native renderer):**
- Per-picture dump compare against the IPU path, 75 s:
  - 1535 HLE / 1536 IPU pictures;
  - mean abs diff 0.035 (max frame mean 0.089), largest byte difference 6;
  - no frame with >1% of bytes off by more than 4;
  - 0 FFmpeg errors.
- Decode time per picture: 0.8-0.9 ms on average (max 4.5 ms, the first picture) against 9.3 ms (max 12.5 ms) on
  the IPU model.
- 180 s runs on both paths:
  - The opening movie plays to its end: 2189 pictures, one flush, Reset, Delete.
  - Both paths then show the same title screen at 120 s.
  - The attract FMV that follows (second Create) runs in lockstep with the IPU run (3953 CRI decode calls on both).
  - Screenshots at 60/120/170 s match.
- `[run:fps]` is the same on both paths: missed 0-2 per 5 s, which is the screenshot-encode window the render
  session fixed, vsync 59.9-60.0.
- After removing the trap code: HLE 45 s compare again within 6 levels (805 pictures). The IPU path without a dump
  runs unwrapped and shows the movie.

**Patches.** sfexa-runtime.patch was re-exported for the ps2_memory.h/.cpp sections only
(export_runtime_sections.py). The full chain applies to a clean eb8688b and reproduces both files.
## 2026-11-13 — VK present cadence: 3/5 pairs from run to run; present a quarter refresh after the vblank

- Symptom: on the same exe some runs held every picture 4 refreshes at 240 Hz, others had 3/5 pairs for 10-40% of
  pictures ([present:vk] "went up after", "vs target vblank 4.2..10.5 ms").
- Trap (PS2X_VK_SHOWN_DUMP now writes 12 columns: + the picture's GS submit, its GPU done, the swapchain copy done, the
  scanout acquire; include/runtime/sfexa_pic_trace.h, fences waited on two watcher threads, off without the dump):
  the GS submits each frame ~7.9 ms before the slot boundary, its GPU work takes ~10 ms (8x), the swapchain copy is
  done ~2.6 ms into the slot (max ~7 ms), the present call comes ~8 ms later. Late and on-time pictures have the same
  GPU times: the GPU is not the cause. GPU clocks (nvidia-smi, 2685 MHz P0) and load (66%) were the same in good and
  bad runs. The raw present_wait returns are bimodal (gap 6.5-8 ms): real flips a refresh late, not wake-up noise.
- RTSS (MSI Afterburner) is injected into the runner (RTSSHooks64.dll, VK_LAYER_RTSS, OSD on); with the layer off
  for the process (DISABLE_RTSS_LAYER=1) the 3/5 pairs stay. PresentMon (FrameView SDK) needs admin: no screen truth.
- What moves it is where the present lands against the compositor's pickup, and that drifts over minutes. Clean
  interleaved sweep (3 runs x 840 presents each, share of pictures held 4 refreshes): a quarter refresh after the
  vblank before the target 100/100/99.5%; half a refresh (old default) 82/99.5/99.5%; 0.5 ms after 91/91/92%;
  1.5 ms before that vblank 88/90/81% (most of those go up a refresh earlier). In an earlier, worse stretch half a
  refresh had 24-30% pairs and a quarter 11-12%.
- Default now a quarter refresh, from the current period on every call (PS2X_VK_AFTER_VBLANK_US still overrides;
  negative = before that vblank). No [run:long], no late/no-time presents in the sweep runs.
- Pitfall: ee_test.ps1 sets the EE_TEST_EXTRA variables in the calling PowerShell process and never clears them;
  multi-run scripts inherit the previous run's settings unless they clear them (the first sweeps did, and an early
  "frozen period" explanation built on them was wrong).
- Patches re-exported: sfexa-gs-workload (new sfexa_pic_trace.h, backend / gl hooks), sfexa-host-menu
  (sfexa_vk_present.cpp), sfexa-native-ee (vkPresentOnGrid); the full chain on eb8688b reproduces the tree.
- Not solved: which vblank a windowed present lands on is up to the compositor; a residual 0-12% of pairs can come
  back in a bad stretch. Screen truth needs PresentMon run as admin.

## 2026-11-14 — Pipeline cache warmed right after the build (no cold first start)

- Where the frames went in the owner-style run of the intro (cold cache, the build had changed the shader hash):
  the end of the movie (40-45 s: 296 presents, one picture held >5 refreshes, a pause up to 113 ms) and the scene
  change after it (45-50 s: 7 long pictures, ~8 game frames lost, memory card syncs there too). A 133 ms game pause
  near 60 s is there on cold and warm runs alike: not the cache (queued). The missed=1 values elsewhere are the
  Monitor-pacing missed counter, not lost pictures (queued).
- Cold vs warm start, 30 s from boot, 8x (sum of background compile jobs / max one job / draws on generic pipelines):
  cold 46.8-57 s / up to 223 ms / 3600-4800, 3/5-refresh pairs 26-34 per 5 s window in the first ~10 s; warm
  0.26 s / 9 ms / 33, pairs 1-7.
- Two caches have to be warm, measured on fresh driver-cache folders (pipe_ab/run_flow.ps1):
  - the driver's own shader disk cache, filled only by a game process that compiles the pipelines: with it and a
    cache file holding only the start's generic pipelines, 2.2 s / 47 ms / 54;
  - gsn_pipeline_cache_<hash>.bin with every pipeline: with both, 0.26 s / 9 ms / 33. With the full file and a cold
    driver cache it stays cold (47.8 s).
- Bug fixed (gs_native_backend.cpp): the cache file was written only when a new pipeline key appeared or at a clean
  shutdown, so the listed pipelines compiled by the background workers after the start never reached it unless the
  window was closed normally. `pipeCacheDirty` now also triggers the 10 s save after background compiles.
- Pitfall that hid this for a while: ee_test.ps1 (and the drawdump/clutmiss scripts) set `__GL_SHADER_DISK_CACHE_PATH`
  to their own folder, so a test run never sees the driver cache an ordinary start filled and vice versa. The owner's
  launchers do not set it. The earlier conclusion "pipelines compiled by a separate tool process are not reused" was
  measured across these two folders and is not proven; the in-game prewarm below avoids the question.
- New tools/windows/prewarm_pipelines.ps1, run by build.bat after a successful build (both build paths): boots the
  new runner hidden and muted on private state, control and memory card folders (TEMP\geofortress_prewarm), waits
  until the `[gsn:stats]` line says pending=0, lets it run 15 s more so the cache file is written, then stops it
  (always, also on an error). Skipped when that exe is already running. Cold: done in 33 s; warm: 21 s.
- Verified in the owner's flow on a fresh exe name and empty driver cache folder: prewarm 33 s (702 pipelines,
  49.7 s of compiles), the next start 0.26 s / max 9.3 ms / 33 generic draws. The current runner was prewarmed
  (already warm: 0.3 s).

## 2026-11-14 — Crowded-fight drop at 8x: dead T8H texture cache entries

- Owner's live run (run_manual_20261114_010749, slot play into a fight, recording rec_battle/gs_20261114_010750,
  5303 latches): one 5 s window at 275 of 300 presents, 26 pictures held >5 refreshes, 41-47 ms frames. The EE
  slept (thread 0 at 102348); the GS thread waited on the GPU (gs:waits fence 31-90 ms/s, arenaWait 616 ms). GS
  pixels 8.55 M per present against ~4.4 M in calm fight windows.
- Replay at S=8 with PS2X_GSN_GPUTIME (prof_battle_20261114.log): the peak window cost 10.8 ms per present against
  5.5 calm; variant 71b (T8H memory texture, blend, Z test, no Z write) alone went 0.20 -> 5.07 ms. texWhy class 32
  (3.95 GS Mpx, 3565 primitives per present): memTexPos reason 2, the entry is "dead" (redecoded three times with
  fewer than two uses between), so every host sample decodes the index and the CLUT from GS memory.
- Fix (gs_native_backend.cpp memTexPos): no dead entries; a changed texture is redecoded on its next use.
  PS2X_GSN_TEXCACHE_EXP bit 128 brings the old rule back (timing).
- Timing (S=8, 4070 Ti SUPER, ms per present per 300 presents): this fight peak 10.85 -> 8.03 (71b 5.10 -> 2.19),
  worst replay window 66 -> 98 fps; memTex redecodes ~12 per present. Older streams not worse: 035800 to latch 3100
  9.86/7.92/8.29 -> 9.64/7.86/8.25; 191404 to 4800 8.58/8.81/9.08 -> 8.51/8.62/8.94.
- Picture: latches 3550/3600/3650 native dumps on/off: identical regions, single edge pixels of sprites differ
  (cache-tap bilinear vs per-sample decode, the path most textures already take); against the 1x reference the
  mismatch moves by -138..+612 of 284544 pixels per compared latch in either direction.
- Wrong first guess, reverted: 71b was read as PSMT4HH; PSM 0x1B is T8H, which the cache already covered.
- Live check by the owner, same fight with the new runner: the result is "excellent" (no measured run log).

## 2026-11-14 — Engine draw path mapped (static, no run)

Full Ghidra decompile of SLUS_215.67 (10814 functions, `tools/ghidra/DecompileAll.java`, output `C:\sfexa\decomp`)
and the direct-call graph. Result in notes/engine_draw_map.md, addresses in notes/functions.md ("Engine draw path").
- Three draw interfaces above the packet library:
  - models (0x1914B0: parts compiled to "PXVB" VIF packets at load by 0x19DD30, chained by DMA ref per frame);
  - immediate vertex batches (0x12EBE0 / 0x12EC00, ~200 effect / UI functions);
  - raw GS state / uploads.
- Shaders are VU1 programs per material: 0x1A50E0 -> table 0x3CF7B0 (122 entries) -> 0x12DE60 -> 12 tables,
  ~200 program packets at 0x357F00..0x3A7000.
- VU1 data layout: matrix 0x1FC, bones 0x180 + 4 * slot, light 0x3F8, double buffer 0 / 0x200.
- View matrix lives in VU0 vf15..vf18.
- No code change, no build, no run.

## 2026-11-14 — Draw counter by interface and shader (PS2X_DRAWSTATS=1)

`overrides/sfexa_draw_stats.cpp`, opt-in: wraps 10 entries (model draw, part, batch, custom, raw copy, GS flush,
frame end) and prints `[draw:stats]` per-frame averages every 10 s. Results in notes/engine_draw_map.md
("Measured").
- Cold ee_test runs:
  - A: New Game route, 300 s;
  - B: memory-card route to the field, 90 s;
  - C: B without the variable.
- Part packets carry 10..70 times the qwords of immediate batches. Peak 758 parts / 266k qw per frame (B #9);
  batches 200..750 per frame, ~14 qw each.
- Only shader indices 0 / 10 / 20 / 40 (codes 0x0 / 0x30 / 0x10 / 0x10000) draw models; 120 / 121 only small
  batches.
- Biggest batch producers:
  - 0x2B9DF0 (grid quads around an object, shader 40), 190..240 per frame in every scene;
  - 0x274D90 particles, 284 per frame in the field.
- Overhead: B and C both 60 fps, 0 late swaps; C prints nothing.
- Scenes of the late windows (layer draws 36..105 per frame) not identified.

## 2026-11-14 — 60 fps cosmetics: HUD blink, FX30 trap, charge bar colour

Owner's list: (1) the cannon gauge ("can't use") blinks twice as fast; (2) the ice ring spell runs at 30; (3) rock
throws at 30 (later); (4) the charge bar of Toma / Cyrille is plain white instead of a bluish glow. Fixes must be
universal.

- **HUD (1).** The field HUD update 0x2A7590 (draw 0x2A7630 runs separately) counts updates in every part: eases
  (0x2743D0), fades, message timers, blinks, halo pulses, the fortress gauge 0x33F6E0. At 60 fps all of them ran at
  double speed. Now it is gated to the game's own tick like the effect updates, and between ticks its state
  (`kHudRanges`: 0x4D3E90..0x4D4280, 0x4D9240..0x4D9250, 0x4D9988..0x4D9994) takes half of the last tick's change
  (`hudHalfStep` / `hudHalfTick` in overrides/sfexa_60fps.cpp), so eases and pulses still move every update while
  counters and blinks keep their 30 fps length. The old per-halo pulse fix (kPulseUpdates for 0x2AB7D0 / 0x2ADB90 /
  0x2AFB90) is covered by it. Built; live check by the owner pending.
- **FX30 trap (2, 3).** `PS2X_60FPS_FX30=1`: per field update, hashes the drawn data per key (immediate batch
  return address 0x12EBE0..0x12EC00 or model draw 0x1914B0 world matrices, plus the next return address up the
  stack). Every 300 updates `[fx30]` lists keys whose data changes on ticks only, `[fxblink]` keys that appear and
  vanish (shortest / longest on / off runs); `[fxhalf]` says per gated update why objectHalfStep did or did not half
  step. The ice ring is class 0x3D96E0 (update 0x1E7710, draw 0x1E7BC0); live run with the trap still to do.
- **Charge bar (4), root cause.** Stream rec_fx, latches 7649..7650. The bar is drawn into the scene buffer
  (TBP 96, CT24, bw 8) as ~9 untextured flat triangle strips, ABE, ALPHA_1 0x44 = (Cs - Cd) As + Cd with vertex
  alpha 0xFF, so As / 128 ~ 2: the GS overshoot gives the glow and the contrasting rim. The native hardware blend
  clamps the destination factor (1 - 2) at 0 and gives Cs * 2 = white. First divergence record 50314225: paraLLEl
  80000001, native 7f7f7f.
- **Fix (`PS2X_GSN_ASEXACT=0` = old clamped blend, timing only).** Hardware states with C = As from the vertex
  (no texture or TCC 0) and a form that scales the destination get ropflags bit 8 (`stateAs`). Their primitives
  with a vertex alpha above 0x80 take the existing exact path of C = Ad > 128: draw.hlsl reads Cd from the atlas
  and computes floor((A - B) C / 128) + D; the CPU ends the scope and takes a barrier when hardware writes since
  the last barrier lie under the primitive (`asHazard`, counted in adBreaks), and such primitives never join runs.
  Replay 7649..7650: native = paraLLEl at the bar pixel (record 50314225 both 80000001, present both 80ff8180).
- **Replay tool.** `--dump-records lo:hi file`: raw record headers + payloads (helpers C:\sfexa\fx_tools\gifstate.py
  for the GS register state before a record, ct32png.py for a CT32 sheet).
- **What else takes the exact path.** Trap `PS2X_GSN_ASTRAP=1` (`[gsn:astrap]` per stats window: ALPHA, PRIM,
  FBP, TBP0, max vertex alpha, prims, barriers, rect pixels). All are untextured ALPHA 0x44 primitives: per
  present 8 large ones (A 0xFF, ~36.7k GS pixels each) and 4 small ones (A 0xC0) in every scene, plus ~75 small ones
  (A 0xFF, ~480 pixels) in the effect scene of rec_fx (most of the new barriers: adBreaks ~11 -> ~91 per present
  there). Primitives that cannot take the path (textured with TCC 1) no longer stop runs.
- **Picture, native vs paraLLEl, every 5th latch, ASEXACT 0 vs 1:**

  | stream | latches | closer | further | same |
  |---|---|---|---|---|
  | rec_fx (effects, charge bar) | 1516 | 145 (up to -1078 px) | 0 | 1371 |
  | rec_battle | 1022 | 41 (up to -991 px) | 2 (+7, +1 px display; VRAM bytes closer there) | 979 |
  | field gs_20261112_191404 | 901 | 0 | 0 | 901 |

  Gate (gate_runs.ps1, S=8): 24/78, worst 3.2726 % @1550, max delta 109 = baseline.
- **GPU, S=8, ms per present per 300-present window (on / off, two runs each, first run of fx is cold):** fx sum of
  26 windows 161.8 vs 158.4..159.9; the heaviest effect windows +0.3..0.4 ms (6.7 -> 7.1); battle late windows
  +0.1 ms; field unchanged. Worst window 9.5 ms, far inside 16.7: not reduced further.

## 2026-11-14 — Charge bar flicker at double speed (owner: colour confirmed, flicker too fast)

- The bar is class 0x3D7E40 (descriptor 0x3D7E50: init 0x1CC710, update 0x1CC720, draw 0x1CC780 -> 0x1CC550: three
  layers through 0x1CC1E0, blue 40 80 FF, dark 40 40 40, grey 80 80 80 fill = ratio). 0x1CC650 creates it with a life
  (+0x40); 0x1CC800 (screen position of the charging character - 50) creates one with life 2 for 0x1CCCD0.
- 0x1CCCD0 runs every update at 60 (its charge limit is doubled by chargeTime60), so a bar was created every update,
  while its life counted ticks (0x1CC720 is gated). rec_fx latches 1..23: identical bars stacked 3 / 2 / 3 / 2 per
  latch (barpos.py: 60 / 40 vertices per colour, same rectangle), and with the GS overshoot blend each extra copy
  changes the brightness: a 60 Hz flicker.
- Fix (universal mechanism, overrides/sfexa_60fps.cpp `kTickSpawners`): spawners of gated classes called from
  per-update code run only on ticks (as particle spawning 0x274A90). First entry 0x1CC800. Debug: with
  `PS2X_60FPS_FX30=1`, 0x1A8860 ObjectCreate is wrapped and `[fxspawn]` prints every gated class created between
  ticks, with its caller, so the other such spawners can be listed from one live run.
- The first build of this fix did not contain it: overrides reach the runner only through the copy into
  PS2Recomp/ps2xRuntime/src/runner (build.bat robocopy); a bare `cmake --build` saw no change. Copied, rebuilt
  (03:3x); cold 60 s run with FX30 on: boots, 0 late presents. Live check of the bar by the owner pending.
- Tools: C:\sfexa\fx_tools\barcolors.py / barcount.py / barpos.py (vertex colours / positions of ALPHA 0x44 untextured
  primitives per latch from `--dump-records`).

## 2026-11-14 — Rock throws and ice ring at native 60 (owner: rocks fixed)

Owner's FX30 runs: `run_manual_20261114_033409` (rocks, no ice ring), `run_manual_20261114_015540` (ice ring).
- Rocks = PBOW projectiles (class 0x3D9630, update 0x1E4D80, draw 0x1E5110). Mode +0x150 == 1 is the rock model
  (+0xFC), drawn by 0x1914B0 at ra 0x1E5210. Its root is set only by the update: 0x1E4CA0 -> 0x190C70(model, root).
  The model lives outside the object, so objectHalfStep moved the object (words stepped) but the drawn nodes stayed
  at the tick: `[fx30] model ra 0x1e5210 ... between 0`.
  Fix (universal, any gated update): 0x190C70 called from a gated update on a tick keeps the root of the last two
  ticks per model (`s_rootPoses`). Between ticks the model draw 0x1914B0 first re-runs 0x190C70 with the root
  extrapolated by half the last tick's change: translation linear; axes linear, then rescaled to the extrapolated
  length. No step on a jump (> 400 units) or a turn > 60 degrees. Excluded:
  - world objects and warps (their own model half steps);
  - effect-model poses (0x2C3610);
  - roots set by any non-gated code (the record is dropped).
  `PS2X_60FPS_ROOTHALF=0` turns it off; `[fxroot]` (FX30) counts the half placements.
  Test from a copy of the owner's slot 1: 24..133 root half steps per 300 updates, key 0x1E5210 gone from `[fx30]`.
  Owner confirmed live: fixed.
- Ice ring = class 0x3D96E0 (size 0x16F0, made by 0x1E73C0, update 0x1E7710, draw 0x1E7BC0, 30 ticks).
  - Its look is a function of the integer time +0x16E4.
  - Sparkle and glow alpha: 0x1E7AB0(table, time).
  - Arc of 10 segments (0x1E77E0 at ra 0x1E8048): segment i shows while 0 <= time - i < 5, fade (time - i) / 5.
  - Sparkle motion is only 0.25 units per tick.
  - Both keys were tick-only (`batch ra 0x1e7dd4`, `ra 0x1e782c caller 0x1e8048`).
  Fix: between ticks (the ring's gated update ran on the last tick) the draw runs at time + 0.5.
  - Alphas: the mean of 0x1E7AB0 at time and time + 1.
  - Segments: the same set; alpha recomputed at (time - i + 0.5) / 5, same curve, 0.2 / 0.5 factor by mode +0x16E0.
  `PS2X_60FPS_ICEHALF=0` turns it off. Not yet checked live (the last run had no ice ring).
- WHST (class 0x3D9CD0, update 0x1EF840, draw 0x1EFD10): a ribbon trail.
  - History of 0xE0 entries at +0x8C, shifted per tick, so the trail moves at 30 (`batch ra 0x1f0864`).
  - Not fixed yet.
- 0x27EBA0 world-object model (ra 0x27EF48 via 0x285D60): still tick-only in some windows; not identified yet.
- ee_test fault at pc 0x102348 after unresolved sceCdRead (no CD image in the harness): seen in many earlier
  ee_test runs. Owner: it comes from loading the state blind right at boot (`PS2X_STATE_LOAD` before the game
  has started), not from this change; the owner's live run did not crash.

## 2026-11-14 — Owner trap run 034942: ring confirmed, dark spell trail, trap fixes

- Owner confirmed the ring. In this run the ring is MFZ1 (class 0x43EB80, update 0x2FC430, draw 0x2FC790), not
  class 0x3D96E0 (never created here). The model root half step ran exactly while MFZ1 / MGCC / CEFC lived
  (8 roots, 1200 half placements per 300 updates), so the ring was fixed by the root half step. The 0x3D96E0
  half-time draw stays (class tag INVS, seen in run 015540); it is not the ice ring.
- `[fx30] batch ra 0x2fe5a4 caller 0x2feb4c` (MFZ1 shards: 0x2FEAB0 -> 0x2FE4A0) was a false positive. The batch is a
  constant unit quad placed by its draw matrix, and only the number of live shards changed on ticks.
  The batch hash now mixes in the draw matrix last set by 0x1A7F80.
- `[fxblink] batch ra 0x281f44 / 0x2820dc` "on 1 off 1" (orb glow 0x281DE0): false positive. Between ticks
  orbDraw60 calls through a framed call, so the stack caller differs (0x282c78 on ticks, 0 / 0x274168 between);
  the two keys alternate.
- Dark spell trail = WHST ribbon (owner). Native 60:
  - between ticks the strip builder 0x1EFEB0 draws the history at tick time + 0.5;
  - head = node now, then the last ticks' samples, tail halfway between this tick's and the next tick's tail;
  - the history and +0x98 are put back after the strip;
  - `PS2X_60FPS_TRAILHALF=0` = off; `[fxroot] ... trail half draws` counts it.
- `[fxspawn]` tallies: HITE 255 of 946 created between ticks, DMTX 80 of 334. These are event spawns, not
  per-update spawners (the charge bar pattern would be about half).
- Next: dying mob animations (owner request); trap run 040506.

## 2026-11-14 — Dying mobs at native 60

- Trap run 040506 (owner killed mobs): no `[fx30]` hit on characters, because the trap does not hash model alpha.
- Death timer +0x4A4 (0x1D05D0 returns -timer): counted down by 0x1C6EA0, which kHeld already holds between ticks,
  so the corpse time and fade length were right. The draw 0x1C48E0 fades alpha +0x814 by 1 - (t - 0x5A) / 15 over
  t = 0x5A..0x68 and stops drawing above 0x68, so the fade stepped at 30.
- First guess was wrong: 0x1D1430 also decrements the timer for a dead character with +0x811 set, every update, but
  trap run 041058 showed 0 such decrements between ticks. That hook was dropped.
- Fix (all characters): between ticks the draw scales +0x814 so the fade is at t + 0.5.
  `PS2X_60FPS_DEATHHALF=0` = off; FX30 prints `[fxdeath] ... half step fade draws` (46..106 per 300 updates in 041058).
- Run 041058 also flagged `[fx30] model ra 0x282e2c caller 0x282ed0`: world object kind 0x54 (draw 0x282DC0: material
  animation 0x1A5560 with times +0x104 / +0x10C, model +0x128) changes on ticks only, drawn every update. Next candidate.
- `[fxspawn]`: MDA3 3 of 6 and MGNM 6 of 24 created between ticks (event spawns).

## 2026-11-14 — Dark rays on the ground (MGNM) at native 60

- Owner: dark rays (1 or 3, magic) running along the ground stay at 30. In run 041058 WHST was not created; the
  matching class is MGNM (0x43EB30, update 0x2FAA60, draw 0x2FAB40, 16..24 per 300 updates).
- MGNM update: 0x196EE0(model +0x40, 3) evaluates the skeletal pose at frame +0x18 and advances the frame, then
  0x190C70 places the model at a fixed root (+0x30). The material time +0x4C was already half stepped
  (materialAnim60); the root half step moves only the root, so the bones moved at 30.
- Fix (universal for models placed by gated updates through 0x190C70):
  - 0x196EE0 hooked: on a tick, inside a gated update, a call with mode 3 records the frame before and the step;
  - between ticks, before the model draw, the pose is evaluated at frame + step / 2 (0x196EE0 mode 1, locals 0x190B00);
  - then the root is placed (half root if it moves, else the current root);
  - FX30 `[fxroot]` counts it as "poses half stepped"; `PS2X_60FPS_ROOTHALF=0` turns off both.

## 2026-11-14 — Dark ground rays are MDA1 / MDA3 (run 041901)

- Owner: the MGNM pose half step (run 041901: 266..532 poses per 300 updates) did not fix the rays. The rays are
  MDA1 / MDA3 (class 0x43EAF0, size 0xC20, update 0x2F9940): one ray or three. MGNM pose, MGNS and MGCC half steps
  stay in the build (owner).
- Ray engine 0x2FBDD0(ray = object + 0x70), one call per tick: the head (+0x00, previous +0x10, direction +0x20,
  speed +0xB70) moves along the ground (height 0x288B60), then leaves one pillar (0x2FB240: ring of 16 at
  ray + 0x70, stride 0x30, base +0x10, life +0x2C = 15, animated by 0x2FB2D0, drawn by 0x319DC0) and one streak
  (0x2FB4D0: ring of 16 at ray + 0x670, stride 0x50, position +0x30, life +0x4C = 15, animated by 0x2FB5E0, drawn by
  0x2FB710 from the draw 0x2FC250). One element per tick, so the trail front jumped at 30.
- Fix: emission as at 60 Hz.
  - Each element is drawn with a copy half a tick older, halfway to the element of the tick before.
  - Between ticks the newest one also gets a copy half a step ahead.
  - Copies take half the alpha.
  - Between ticks the newest elements are drawn from the tick snapshot (objectHalfStep would extrapolate the respawn).
  - `PS2X_60FPS_RAYHALF=0` = off; FX30 `[fxroot] ... ray copies`.

- Run 042539: owner confirmed the dark ground rays at 60. Owner reports a new bug on transitions between locations
  inside the fortress (scene 2 states 17..23 -> 28); details pending.

## Location transitions: one lit frame after the load (recording 043050)
- Replay of `C:\sfexa\rec_transition\gs_20261114_043050.gwl.zst` (`--continue-state`, paraLLEl dumps): at every
  transition inside the fortress (latches 1681-1683, 1778-1780, 1901-1903, 2028-2030, 2161-2163, 2290-2292,
  2426-2428) the sequence is black -> one fully lit frame of the new location with "Now Loading" and the player
  only -> black -> fade-in. Game side, not the renderer.
- Scene machine 0x1B6DF0: state 0x17 (0x1B) loads the location and sets 0x1C; 0x1C runs the location every update,
  with the gated script 0x1B9B30 before the draws. Interval stays 2 through 17..23 -> 28, so the phase is not reset.
  Hypothesis: the first 0x1C update falls between ticks, the script (which sets the screen fade) is skipped, the new
  location is drawn unfaded.
- Screen fade is 0x495DF0 (update 0x1DF430 per update, draw 0x1DF560 only when level +0x44 >= rate +0x48);
  gp-0x6D08 (0x1DFB90) is the letterbox bar manager, not the fade.
- Also seen: the fade-in after the load changes brightness every other frame (30 Hz steps: 15,15,29,29,48 ...),
  while the fade-out before the load is smooth. Source not yet known; trap below.
- Build: the first update after a 0x17/0x1B -> 0x1C change is made a tick (`PS2X_60FPS_LOADTICK=0` = off).
  Trap (always on, transitions only): `[load] state a -> b update u tick t`, then 40 `[load] u ... fade a lvl rate
  dir bars light` lines after a load; `PS2X_60FPS_LOADDUMP=<dir>` saves 16 EE RAM dumps after the first load.

## Black line on the dialog box border (Toma dialog, same recording)
- Owner's report: a thin dark vertical line on the top border of the dialog window near the speech tail.
- Recording 043050 frame 1100 (paraLLEl, accurate GS): the line is there too, at the same spot. The game draws it;
  the owner also sees it on another emulator. Not a renderer bug; left as is unless a game-side patch is wanted.
- Run 044133: owner confirmed the lit frame is gone ("переход исправлен"). Trap: the first 0x1C update was a tick
  after the rephase; the screen fade 0x495DF0 stays at alpha 0 through transitions (not the transition fade).
- Fade-in at 30 Hz (recording 044134, paraLLEl dumps): brightness 1,5,5,9,9,15,16,23,23,... in pairs.
  `--trace-pixel 1282:0:8:0:256:300` -> the darkening record is a full-screen quad, black, alpha 0x53, drawn by
  0x334E80 from the RGBA bytes gp-0x6AE4. They are set by 0x334FE0, called by script command 0x21AE20: the location
  script writes the tint on each script step (ticks only). Cleared by 0x334E60 in scene state 0x17.
- Build: screenTint60 on 0x334E80. A tick draws the tint halfway between the previous tick's and its own, the
  next update the tick's own (half a tick later, never past the script's value); jumps over 0x20 per channel as they
  are. `PS2X_60FPS_TINTHALF=0` = off. `[load]` lines now also show `tint` and `half draws`.
- Run 044853 (recording 044854): the tint hook never fired (gp-0x6AE4 stayed 0, 0 half draws) and the fade-in still
  moved in pairs. Correction: the darkening quad has ST 0 / Z 0xFFFFFF, it is 0x1E03E0, the colour fade of the
  manager gp-0x6D08 (= *0x451268): colour +0..3 lerped from +8 to +0xC by step counter +0x10 / limit +0x14
  (0x1E01F0, ease curve 0x1E42B0), drawn while +0x18 is set (0x1E0090). fadeUpdate60 already held the counter
  between ticks, so the colour changed on ticks only.
- Build: between ticks fadeUpdate60 evaluates the colour at step + 0.5 (one 0x1E01F0 call with counter 2c + 1 of
  limit 2l). `PS2X_60FPS_FADEHALF=0` = off. `[load]` lines show `colour`, `on`, `step c/l`, `half` steps.
  screenTint60 (0x334E80) stays: correct for script tints, but not the transition fade.
- Run 050024 (recording rec_transition4, gs_20261114_050025): `[load]` watch lines show the colour alpha changing
  every update (0x78, 0x72, 0x6C, 0x64, 0x5C, 0x53, ...) with the half counter rising; the paraLLEl replay of the
  recording steps fade-in brightness 1, 3, 5, 7, 9, 12, 15, 20, 23 (was 1, 1, 5, 5, 9, 9). Verified.

## 2026-11-14 — Release folder refresh, workspace cleanup

- releases/ProjectGeoFortress-Win refreshed from package-release.ps1 (staged as -stage, then copied over): runner
  11-14 05:00 (native 60 fade/ray/trail/load fixes, commit 422da63), launcher, patches; installed data/, saves/,
  generated/ and the owner's runtime/ps2EntryRunner.settings.ini kept. ZIP rebuilt from the fresh package
  (170 entries), .sha256 updated; old ZIP and the stage folder are in C:\sfexa\trash.
- C:\sfexa root: 1130 scratch items (old run logs, recordings rec_*, dumps, shots_*, bak_*/backup_*, probes) moved
  to C:\sfexa\trash\workspace_20261114 (MANIFEST.txt lists them). Kept: PS2Recomp, Project-GeoFortress, disc,
  ee_test.ps1 and its ee_test_* dirs, check_strings.py, build_target.bat, tool dirs, decomp, third_party_dl,
  build_clang.log, run.log and today's run_manual logs.

## 2026-11-14 — Dialog box: black line next to the speech tail (game bug, fixed)

- Recording rec_dialog/gs_20261114_051049 (Toma dialog). Display frame: one black column (3,3,4) at FB x 193,
  rows 276-287 (the border rows), present in the paraLLEl frame as well.
- GIF parse of the frame (rec_dialog/tools/gifparse.py): the dialog frame packet has the left top-border sprite
  x 105..193 and the tail sprite x 193..241, y 240.5..288, S 0.65625 -> 0.28125 (mirrored), T 1/128 .. 48.5/128,
  texture 0x3CF8 (PSMT8 128x128, CLUT 0x3DF8). Decoded atlas (tools/t8.py): the tail art is columns 36..82;
  column 83 is opaque black (unused atlas area). Pixel 193 is the tail's first column and samples texel 83.
- Code: 0x1DDEA0 draws the frame; tail a5 = 1 (left, S 84 -> 36) or 2 (right, S 36 -> 84) through 0x1A8780.
  Both orientations put column 83 on the tail's border edge: the line is the game's own UV (also seen elsewhere).
- Fix: overrides/sfexa_dialog_tail.cpp hooks 0x1A8780; a call from 0x1DDEA0 with the tail's ST (S 36/84 of 128,
  T 1 and 48.5 of 128) gets S 83/128 instead of 84/128: the 47 art columns over the same 48 pixels, geometry and the
  other border sprites unchanged. `PS2X_DIALOG_TAIL_FIX=0` = off; first use prints `[sfexa:dialog-tail]`.

## 2026-11-14 — 16:9 side columns: stale world frame under 4:3 art (native)

- Recording rec_dialog2/gs_20261114_072431 (Toma dialog over the pre-rendered dome, latches ~11900-12700). The game
  draws this scene as 64x64 tiles over 0..512 only. paraLLEl presents black side columns; native showed an old,
  pale world frame there (the restore from display copy 0xD00 carries the side columns from frame to frame).
- PS2X_GSN_SIDE_TRACE=12500:12500 on native: every frame the full black clear (fbp 0, 0..512, rgba 0) fired
  side-clear, edge-layer and boot-art. boot-art set SfexaSideRaster::sidesFilled() = 8, which turns off the
  "blank-4:3" rule (top-left opaque tile blanks the side columns).
- Cause: sideAppend (gs_native_backend.cpp) computed `hud` (scissor 86..597) once at entry; side-clear widens the
  scissor to 0..683 first, so later rules still saw a native-screen layer. paraLLEl (gs_interface.cpp) tests the
  live scissor in every rule, so its boot-art never sees the widened clear.
- Fix (PS2Recomp tree, native backend): `hud` became `hudNow()`, evaluated at each rule (warning surround, edge
  layer, health bars, boot art). Replay: latch 12500 fires side-clear, edge-layer, blank-4:3 (no boot-art); native
  side columns black like paraLLEl (left column mean 163,172,172 -> 0,0,0).
- Live: confirmed by the owner (sides even under the dome dialog).

## 2026-11-14 — periodic stutter: host-thread stalls and the feed pacer (in progress)
- Old path (submit a quarter refresh after the vblank) sat on the compositor's pass: 3/5 refresh pairs in stretches (up to 81 per 300).
- Feed mode (PS2X_VK_FEED, default on; =0 restores the old path): one present per refresh, picture + repeats from private held images, each queued 1.5 refreshes before its vblank. First run: 4:296/300.
- Remaining hitch: every ~2 s (later ~4 s) the host loop thread stands still ~10 ms without running (QueryThreadCycleTime: ~1 ms of cycles in 11 ms; the stall lands on code with no calls), plus ~20 ms waits inside PollInputEvents. Not our CPU load (24 threads, other threads idle in the window). Closing HWiNFO64 changed the period 2 s -> ~4 s; closing Afterburner as well did not remove it. Cause still open (next: thread placement away from the interrupt core, DPC check).
- A stall makes the picture miss position 0. Presenting it at once added a present to the queue: latency stacked (lag 3 seen) and the loop slid behind a blocking present_wait.
- Rewrite in progress: late picture takes the next queue position at its own submit time (one refresh late, queue depth kept); measurement must not block the loop. A bounded wait (target + 0.75 refresh) timed out on most pictures (N rows, sheds every 3), so the next step is a present_wait watcher thread (as DXVK does) and shed only from its results.
- Traces: PS2X_PRESENT_TRACE (columns incl. wait/wake/upload/drawn/vkcall/endFrame steps), [run:gap] and [run:gap-threads] in stderr. Backups of pre-change sources: C:\sfexa\trash\stutter_backups_20261114.

## 2026-11-14 — periodic stutter found: 60 fps camera zoom walk, GS latch after the slot boundary, low GPU clocks

Owner symptom: "the frame shifts slightly at some period", independent of resolution, RTSS micro-spikes.
Findings in the order they were ruled in/out:
- RTSS micro-spikes in feed mode are the present call times (submitAt clamps the last repeat: 4.2/4.2/1/7.7 ms), not
  display timing. PS2X_VK_FEED=0 gives a flat graph. Display timing itself was right.
- 5 s suspects that were not it: [run:gap-threads] snapshot, [run:tick], gsn:stats report (1.3-12.5 ms on the GS
  thread). Kept as env gates (PS2X_GAP_THREADS=1, PS2X_RUN_TICK, PS2X_GSN_STATS=0).
- Latch after the boundary: the VI thread posts VBlankStart mid-slot; the latch is queued behind GIF packets on the GS
  thread and with a GS backlog ends after the host slot boundary -> that slot repeats the old picture and the next
  skips one. Host pick now waits for the slot's latch (g_sfexaViPostNs / g_sfexaLatchDoneNs, PS2X_LATCH_WAIT_US,
  default 3500; [run:latch] per 5 s). At 3.5 ms the heavy dome scene still had 15-16 of 300 picks not in time;
  10000 us -> 0.
- NVIDIA DVFS: in a vsync-paced game the driver holds the GPU ~92-95% busy at ~1500-1700 MHz (unpaced replay 2685 MHz).
  GS GPU frames then take ~15 of 16.7 ms and a slightly longer frame misses its vblank (~21 late presents/min).
  Locked clocks (nvidia-smi -lgc) removed them. VK_NV_low_latency2 lowLatencyBoost (sfexa_vk_present.cpp,
  PS2X_VK_BOOST=0 off) is accepted by the driver but does not raise the clock without full Reflex sleep markers.
  PS2X_VK_LEAD=7 (one guest frame more) -> 3 late presents in ~9 min.
- EE frames never cross a VBlank in the heavy scene ([60fps:cross] trap, 0 per 5 s; also logs EE thread cycles).
- The visible shift: overrides/sfexa_60fps.cpp cameraView60 zoom walk. The game's camera moves evenly every update
  (follows the half-stepped player), but camera height +0x158 changes on ticks while running, which turned the zoom
  walk on (view half a tick behind) and off about every 5 s: one update showed a 0 step, the switch back a double step
  (camera log: 16,16,32,16 / 16,0,16). Fix: the zoom walk only runs when the update between ticks moved less than
  0.8 of the tick's step (s_cameraNonTickStep2). Camera log after: 0 uneven steps in 7425 moving frames (6 in 2600
  before). Owner: "definitely better".
- Tools: PS2X_60FPS_CAMLOG=<file> (shown and true camera per view, mode, caller), [60fps:cross], [run:latch].
- Remaining "here and there" stutters (after the camera fix): bursts of 4-8 guest frames taking 2 VBlanks, mostly the
  fade-in after a load (state 28) and heavy effects. [60fps:cross] with EE wait split (GS queue full / GS idle / no
  guest event, monotonic counters in ps2_runtime.cpp) showed none of those; [gs:waits] showed the GS frame fence at
  50-93 ms/s in each burst. [gs:slow] (gs_frontend.cpp, GS thread per latch; rhi_vulkan.cpp thread_local waits) on
  frames over 14 ms of work: GPU fence waits up to 29 ms (arena ring), submit 0.04 ms, pipeline creation 0. GPU-bound
  at 1230-1500 MHz / 97-99% SM. NVIDIA "Prefer maximum performance" for ps2EntryRunner.exe did not change the clock.
  Next: GPU cost at 8x (render optimization), the real fix.
- Lead 4 with the 10 ms latch wait: up to 17 late presents per 300 again; run_current.bat now sets PS2X_VK_LEAD=7 and
  PS2X_LATCH_WAIT_US=10000 when not set (costs 16.7 ms of latency vs lead 3).

## 2026-11-14 — GPU load at low clock is the native GS renderer itself, not the output chain
- gs_workload_replay got PS2X_REPLAY_PACE_HZ=N: one latch per 1/N s of wall time from --from on (game cadence offline).
- rec_dialog2 stream, S=8, --native-only --gpu-present: unpaced the whole stream runs 300-460 fps, but latches
  8200-9480 (the dialog; stream latch numbers, not the game's ~11900) only ~100 fps at 2685 MHz = ~10 ms GPU per present.
- Same range paced at 60 Hz, no window/presenter/DWM: 1335-1605 MHz at 80-96% utilization, worst window 55 fps --
  the in-game picture reproduced without the output chain. The interop-chain hypothesis is refuted.
- In game from the owner's slot 1 (16:57 state): 1500-1560 MHz at 91-94%, ~8700 GS draws and fragEstimate 6.37M
  GS pixels per present (x64 at S=8 = ~400M fragments per frame).
- The driver holds the clock where utilization stays ~90%; the frame needs ~10 ms at max clock, so any spike at
  1.3-1.5 GHz exceeds 16.7 ms. Fix target: GS renderer cost per present (next: PS2X_GSN_GPUTIME breakdown on 8300-9400).
- Streams from a savestate are now replayable: on a state load the recorder writes StateIo arg 2 with the backend's
  own save right after the load (gs_workload_recorder.cpp), and gs_workload_replay restores it into the native
  backend (--native-only / --native). rec_slot1 (owner's slot 1, 2026-11-14 16:57; ee_test -LoadSlot 1, 40 s):
  "GS restored from the stream (4197064 bytes, ok)", 2365 latches.
- rec_slot1 at S=8, MSAA 1, unpaced: 87 latches/s at 2685 MHz. PS2X_GSN_GPUTIME=2: 8.3-8.5 ms GPU per present.
  ~10000 class-2 prims and 5.5 GS Mpx per present (x64 = ~350M fragments). Top: hwDraw 51b untextured, blend, Z
  test+write, dst=3: 2.27 ms; hwDraw 73b textured, blend, no Z, dst=3: 1.94 ms; hwDraw bb textured blend Z write:
  0.64 ms; compute dateSetup 0.48 ms. At the 1.3-1.5 GHz the driver picks this is ~15-17 ms: the stutter budget.

## 2026-11-14 — Glow LUT under a GPU-loaded CLUT (field scene from the owner's slot 1)

- Trap (new [gsn:stats] glowLut skip counters): in rec_slot1 every T8H render-target state of the glow (2380 per
  700 latches) had its CLUT loaded on the GPU (no CPU palette copy), so glowPos never ran (calls=0) and every host
  sample of the four blur sprites gathered four index bytes and four CLUT lookups.
- Fix (gs_native_backend.cpp glowPos, shaders/glow.hlsl): the conversion reads the GPU CLUT slot like
  texcache.hlsl (CPSM / CSA / TEXA in the push constants, flags bit 0); the memo is keyed by the CLUT load id and
  the lookup fields. PS2X_GSN_GLOW_GPUCLUT=0 = old path.
- Timing, rec_slot1, S=8, interleaved 2 rounds, ms per present (GPUTIME=2): total 8.20-8.41 -> 7.53-7.79;
  73b 1.92-1.97 -> 0.96-1.01. 2 conversions per present (the 4 sprites share 2 boxes).
- Picture: --native shots at host resolution (2736x1664), latches 0/300/600/900/1200, on vs off: 0 differing pixels
  (path confirmed active in that mode: calls=1180 vs 0).
- DATE setup measured (new [gsn:stats] dateArea): whole-target setups ~2.9 per present (864k GS px), the DATE
  draws after them reach a union box of 38 % of that. Restricting the setup to the draws' box would save ~0.3 ms
  but needs the setup after the batch bounds are known (scope order change): not done yet.
- Runner rebuilt; live check from slot 1 started (run 175106).
- Live from slot 1 (run_manual_20261114_175109, glow path active: ~2 conversions per present, 0 fallbacks):
  1455-1500 MHz at 88-91 % utilization, against 1500-1560 MHz at 91-94 % on the same spot before (run 173107).
  The driver took the ~8 % saving as a lower clock: it settles around ~90 % busy above its ~780 MHz floor (the light
  title replay sat at 780 MHz with 30-49 %). Less GPU work alone does not add headroom for heavier frames until the
  load falls toward that floor; the frame-to-frame spikes stay ~10 % above a 90 %-busy average.
- Repeat live run from slot 1 (run_manual_20261114_175717, owner: "no change overall"): 60 fps held, missed=0 in
  every 5 s window after the state load; GPU 1425-1650 MHz, mean 1512 MHz at 91 % busy. Against the 2685 MHz
  boost clock that is ~45 % headroom left on the table by DVFS, not a renderer limit.
- What is left on this scene without quality cuts: 51b is at its fill floor (raster + Z + colour write of the
  game's overdraw at 64 samples per GS pixel, shader ~0.25 ms of ~2 ms); DATE setup box ~0.3 ms (needs the setup
  moved after the batch bounds: scope order change); bb post copies ~1.0 ms. Together ~15 % of the frame, which
  the driver would again turn into a lower clock.

## 2026-11-14 — One Vulkan output path (raylib window, GL, interop and host pacer removed)

- Owner: remove every extra link from the output chain, direct output on Vulkan, SDL3 as the primary window, and
  PS2X_VK_LEAD / PS2X_LATCH_WAIT_US out of the code. Design and result: notes/vk_output.md.
- Chain now: SDL3 window -> GS native scanout image (gsn::OutputFrame, same VkDevice) -> post AA / scale passes
  -> capture readback -> ImGui (overlay, menu, debug panel) -> swapchain copy -> FIFO present. The GS latch
  (gs_frontend.cpp) notifies the window thread; the VI phase lock anchors on the display clock's own origin.
- Removed (files in C:\sfexa\trash\vk_output_2026-11-14): gs_native_gl, gs_gl_interop, ps2_post_aa GLSL, the GL
  capture header, sfexa_pic_trace (its only consumer was the old output), smaa_glsl.inc, rlImGui,
  /FORCE:MULTIPLE, presentPacing/hostSwapInterval/presentTrace and every PS2X_VK_* / PRESENT_PACING /
  PRESENT_TRACE / HOST_HZ_MAX / LATCH_WAIT_US / PGS_INTEROP knob (scripts too: run_current.bat,
  check_blockers_local.ps1 -MonitorPacing, package-release.ps1, ee_test.ps1).
- Build fixes: SDL3 Render/GPU/Camera off (duplicate MatrixIdentity/MatrixMultiply against raylib rcore);
  VkBufferImpl/VkImageImpl restored in rhi_vulkan.cpp; present pipelines use entry "main".
- Run vkdirect (slot 1, 40 s): 60 fps, missed 0, 300/300 shown per 5 s, present->screen 12.8 ms, DWM missed 0,
  clock err max 0.1 ms. Captures correct (gpu=true). AA modes fxaa / smaa_extreme build and draw.
- Patches: export_native_ee_patch.py carries the whole rewrite (53 files, deletions included); the full patch set
  reproduces the tree (checked by applying all six on the pinned commit).

## 2026-11-14 — Release folder refresh (VK output build), workspace cleanup

- releases/ProjectGeoFortress-Win refreshed from package-release.ps1 (staged as -stage, copied over): runner
  11-14 19:07 (one Vulkan output path, commit ec11020), launcher, patches; data/, saves/, generated/ and the
  owner's runtime/ps2EntryRunner.settings.ini kept. ZIP rebuilt from the fresh package (170 entries), .sha256
  updated; the old ZIP and the stage folder are in C:/sfexa/trash/vk_output_2026-11-14.
- Cleanup to C:/sfexa/trash/workspace_20261114b (MANIFEST.txt lists all 2178 files, 8.4 GB): C:/sfexa root run
  logs (run_manual_*, run_eetest_*, present traces), camlog/clocks/gputime/replay/reasons dumps, old build logs,
  rec_dialog/rec_dialog2 recordings, ee_test_ctl captures; 38 old runner exes from out/build-clang/ps2xRuntime
  (ps2EntryRunner.previous.*, pre-*, running_*, _1119, _aatest) and gs_workload_replay_scale.exe; stray
  gwl_replay_pipeline_cache.bin files (PS2Recomp root and source folders, project root, notes/); generated/
  heap_first_* dumps, vu_auto/hang/manual logs, generated/ctl_blockers/*.bin dumps.
- Kept: PS2Recomp, Project-GeoFortress, disc, rec_slot1 (today's replay gate recording), generated/gs_streams (perf
  gate streams), states and memory cards, ee_test harness and its dirs, tool dirs, build_clang.log, run.log.
- A leftover nvidia-smi clock logger from run 175717 was still writing; stopped.

## 2026-11-14 — Restore SDL3 gamepad input after the Vulkan output rewrite

- Windows saw the Bluetooth PS4 controller. A cold start via `run_current.bat` with `PS2X_SIO2_LOG=1`
  reported `port=0 sdl=0` (`run_manual_20261114_193228.err`). The SDL3 link survived the rewrite, but the
  `PS2X_HAS_SDL_GAMEPAD` definition was dropped and `ps2_pad_sdl.cpp` compiled its fallback.
- Restored the definition on that source file in CMake and `sfexa-native-ee.patch`. The incremental build
  rebuilt that object and linked the runner after the first window closed.
- Cold start (`run_manual_20261114_193516.err`) opened `PS4 Controller`; the port 0 input log showed START
  (`fff7`) and R1 (`f7ff`) alternating with released (`ffff`).

## 2026-11-14 — Separate display-thread delays and 8x GPU saturation

- `run_manual_20261114_193516.err`: two state 28 entries showed ~100 ms hitches. One EE frame at load end
  consumed 137.8 Mcyc vs 7.6 normally. The following GS burst included 23.19 ms of GPU fence wait.
  Later, a 92.2 ms picture interval had 75.1 ms in the host picture phase and 0.3 ms in present.
- Paced the same `rec_slot1` stream at 60 Hz with `--native-only --from 180 --to 1200 --stop 1200`.
  Last 60 telemetry samples averaged 1354 MHz / 81.5% utilization at 8x and 788 MHz / 45.8% at 4x.
  The final 600-frame segment reported ~60 fps on both. At 8x the worst window was 51.2 fps starting at
  latch 59, overlapping startup and the pacing boundary. At 4x it was 59.3 fps starting at 239.
  This is a workload measurement. Native-only hash mismatches against the recorded reference are expected.
- `UpdateDisplayClock` uses the hardware VBlank stamp and measured period when available. DWM timing is
  the fallback. Added `host.sdl-events` and `host.display-clock` markers to the hitch dump.
- Cold start via `run_current.bat` (`run_manual_20261114_194503.err`): hardware phase locked at 16.670 ms
  per guest frame. One 73.4 ms picture phase at window resize still occurred, without a detailed dump.
  Live telemetry showed 1185–1320 MHz at 72–79% in sampled gameplay. A location load still produced a
  ~101 ms hitch and the following GS frames waited on GPU fences up to 34.17 ms.
- The complete live log also contains 26–27 ms latch gaps with 2.7–3.8 ms GS work and no fence wait. The
  resize stall had a summary but no hitch dump, so the summary now includes separate SDL and display-clock
  durations directly. The post-load EE trace includes model node sorting and model part setup (functions.md).
- In an 8x paced/uncapped NVML diagnostic, the game window was also running. The final 60 samples in both
  legs showed no software power cap, software thermal slowdown or hardware slowdown. The run is unsuitable
  for comparing replay throughput or clock policy quantitatively because the game shared the GPU.
- In the complete live log, 18 of 20 zero-fence 26–27 ms GS gaps have an `[ee:clock-jump]` within four
  preceding or five following log lines. This is proximity in the merged log, and does not establish the EE
  wait responsible. The live runner still holds the executable open, so the revised hitch summary awaits linking.
- The full run's VI timer was at most 1.29 ms late in the reported 30 s windows, with zero phase realignments.
  The EE clock jumps often resume at interrupt callback entry points (0x155B78, 0x1A1DE0). This supports
  measuring VI delivery after the timer wakes. Added `[ee:vi-late]` for VBlank deadline-to-dispatch and
  DMA drain time, including the guest tick, to distinguish those two delays.
- Continued live log caught two stalls inside `host.sdl-events`: 99.3 ms (line 4794) and 63.2 ms (line 7310).
  SDL's event maintenance also calls `SDL_UpdateJoysticks` by default, alongside the dedicated pad worker.
  Disabled that automatic update at window initialization via `SDL_HINT_AUTO_UPDATE_JOYSTICKS`. A separate
  diagnostic runner links from the current Ninja objects and libraries while the main executable is in use.
- The main runner relinked after the old window closed. Cold start via `run_current.bat` at 19:57 detected
  the Bluetooth PS4 pad and logged START press/release. SDL still stalled 74.0 ms (clock and picture 0.0 ms).
  Tick 229 was dispatched 11.11 ms past its VI deadline, DMA drain 0.00 ms, paired with a 27.70 ms GS gap
  (1.16 ms work, 0.00 ms fence). In a separate heavy burst, EE dispatch reached 22.01 ms late alongside GS
  fence waits up to 28.78 ms. See `run_manual_20261114_195716.err` lines 239–242 and 733–742.
- The continued run paired zero-fence latch gaps with late EE VBlank dispatch repeatedly: ticks 2628, 2928,
  and 3002 were 9.83–11.14 ms late with 0.00 ms DMA drain, and the GS gaps were 26.06–27.84 ms. WPR CPU
  recording failed to start with Windows error 0xC5585011, so scheduler ready-versus-running time is still unknown.
- Live 200 ms NVML capture (`generated/perf_live_195716_gpu.csv`) and log polling (`perf_live_195716_events.log`):
  at 19:59:15.217 the GPU was at 780 MHz / 28%. At :15.434 and :15.638 it was at 855 MHz / 100%; by :15.842
  it was at 1605 MHz / 71%. Adjacent log batches showed GS fence waits of 24.86 and 31.17 ms. Software power,
  software thermal, and hardware slowdown flags were inactive throughout. Log times mark receipt of a batch,
  and NVML samples correlate with the burst at this granularity, not with individual frames.
- Grouped all 19 dispatch delays of at least 9 ms from the 19:57 run: 11 immediately followed `[ee:idle]`
  at tick modulo 300 = 228. Five immediately followed `[ee:state]` at phase 2. One more followed
  `[ee:idle]` at phase 229. The other two followed GS slow records. Both EE reports write synchronously
  to stderr on the EE thread after event wake and before the next dispatcher turn. Gated both behind
  `PS2X_EE_IDLE_LOG`; the library built. The current running game prevents relinking and a clean GPU
  replay until its window closes. Cold comparison is pending.
- As the 19:57 run continued, the same signature held: in the later snapshot, 32 of 36 dispatch delays
  of at least 9 ms were at phase 228 just after `[ee:idle]` (22), or phase 2 just after `[ee:state]` (10).
  The additional near-phase case at 229 also followed `[ee:idle]`.
- After the owner closed the window, the updated runner linked and cold started via `run_current.bat` at
  20:04:19. No `[ee:idle]` or `[ee:state]` reports. The user loaded slot 1 manually: the load took 44 ms,
  followed by two ~14.5 ms EE dispatch delays. The following full gameplay windows were ~60 fps with
  missed=0, and no `[ee:vi-late]` during the initial measured gameplay interval. `run:pace` still showed
  occasional 26–29 ms host picture intervals. An SDL startup stall of 55.7 ms was also logged. See
  `run_manual_20261114_200419.err` and `.log`.
- The same run later loaded a location normally (state 23 -> 28). The opening EE frame took 87.48 ms
  and 126.9 Mcyc versus 6.8 Mcyc for a usual frame. Samples include the ground height query and resource
  relocation (functions.md). The following fade-in had GS fence waits up to 28.67 ms and GS intervals
  up to 38.45 ms. The idle-report fix leaves both of these transition costs visible.
- The GS detailed report still ran synchronously every 300 presents. In 33 reports on this run it
  averaged 4.77 ms and reached 12.11 ms, which is enough to spend appreciable frame headroom.
  `run_current.bat` now defaults `PS2X_GSN_STATS` to 0 unless explicitly set or GPU timing is requested.
  The current window is running with the previous environment. The cold comparison is pending.
- The longer 20:04 session captured three normal location transitions. The first EE frames were
  87.48, 94.55 and 107.77 ms, with 121.6–129.9 Mcyc each versus 6.1–8.0 Mcyc normally. The lead
  frames repeatedly sample the ground-height path. This establishes repeatable CPU work at the
  transition independently of the GPU fence bursts that follow it.
- Paired each `run:pace` window in the longer 20:04 log with its last preceding GS report in that window.
  All 22 windows with a report of 8 ms or more had a host picture gap over 25 ms, versus 25 of 48 with
  a shorter report. This is window-level association. Isolated replay and cold launcher verification
  are blocked while the owner session (PID 20004) is still running.
- After the window closed, ran the same 1800-latch 8x replay with no game process, first paced at 60 Hz,
  then uncapped. In the last 45 NVML samples the paced leg averaged 1370 MHz / 81.7% and the uncapped leg
  1290 MHz / 78.1% (ranges 1245–1635 and 1005–1560 MHz). Overall rates were 60.5 and 68.0 latches/s.
  Power and thermal throttle flags were inactive throughout those samples. This pair did not reproduce the
  earlier 2685 MHz uncapped result, so the pacing cap alone is insufficient to explain the clock behavior.
  Results: `generated/perf_isolated_{paced,uncapped}.{csv,log}`.
- Cold launch at 20:14:38 via `run_current.bat` confirmed zero detailed GS reports. User loaded a slot and
  crossed a location boundary. GS fence waits still reached 22.52 ms, and SDL took 95 ms at the window resize.
  Later steady 5 s samples held 300 presents, missed=0. The cold run verifies report suppression.
- Complete 20:14 log: 14 FPS windows, five at 300 presents with missed=0, zero detailed GS reports.
  After normal location loads, lead EE frames took 72.68, 89.26 and 101.13 ms (102.1–148.8 Mcyc).
  GPU fence peaks reached 30.59 and 36.11 ms after load completion, and a separate 30.09 ms peak
  occurred on leaving state 31 for gameplay (update 13), before the next location load.
- Corrected the replay comparison: the current `gs_workload_replay` forces `PS2X_GSN_GPU_PRESENT=0`,
  which copies the full scanout to CPU memory and waits for its fence. The older 2685 MHz test used
  `--gpu-present`. The recent paced/uncapped pair is valid within its own readback path. To compare
  with GPU-resident gameplay, use `PS2X_GSN_TIMING_NO_READBACK=1`, which skips the full image copy
  but keeps scanout dispatch and a previous-frame fence. This is a renderer timing test, not a display
  test. The 20:14 game is still running and competes for the GPU, so the comparison remains pending.
- In a later snapshot of the 20:14 log, 42 of 240 individually logged slow GS frames spent more than
  16.67 ms waiting on a GPU fence; eight recorded zero fence wait. These counts cover the slow-frame
  diagnostic records only. Native submit can block when it reuses an arena whose fence is still pending,
  so these waits measure backpressure and can include work queued by earlier frames.
- With the game closed, ran the same 1200-latch stream at 8x with `PS2X_GSN_TIMING_NO_READBACK=1`.
  Paced from latch 180 at 60 Hz: 1319 MHz / 79.9% mean of the last 35 telemetry samples, worst paced
  window 59.5 fps. Uncapped: 2661 MHz / 97.3%, 115.5 latches/s overall. The renderer still dispatches
  scanout and waits on the previous fence; no window output or full image copy. Both logs report
  `compared=0`, as intended for timing. Artifacts: `generated/gpu_nocopy_{paced,uncapped}.{csv,log}`.
- The same paced replay with GPU timestamps (`gpu_nocopy_passes.log`) averaged 13.15–13.20 ms GPU
  per present in the later batches. Untextured blended draws with depth test/write (51b) took
  4.45–4.50 ms, textured blended 73b took 1.96–1.97 ms, DATE setup 0.51–0.54 ms, and glow conversion
  0.37–0.50 ms. The measured steady scene has ~3.5 ms of GPU budget left at 60 Hz. These are steady
  slot 1 measurements.
- The owner reproduced four transitions in the 20:24 cold run. Closed recording: 5037 latches,
  `generated/rec_frametime_transition/gs_20261114_202500.gwl.zst`. Transition EE frames took
  75.78–91.99 ms. The first transition's GS fence wait reached 28.70 ms after the lead EE frame.
- Replayed to latch 5000 at 8x without full readback, paced from 3300. The worst 60-latch window was
  56.2 fps at 3479, after the user's manual slot load. Later reported windows rounded to 60 fps.
  The later 300-present batches averaged 10.54–12.75 ms GPU per present, with 73b, 51b, 71b and bb
  among the most expensive draws. These averages do not identify individual peak passes. See
  `generated/gpu_transition_passes.log` and `run_manual_20261114_202459.err`.
- Rebuilt `gs_workload_replay` with `PS2X_GSN_GPUTIME_INTERVAL` (default 300). At interval 10,
  the paced 8x replay gives 21.31 ms average GPU time in the batch ending at native present 3490
  after the manual slot load, and 19.02, 18.65 and 20.52 ms in batches ending at 3630, 3750 and 3860
  after location transitions. In those three batches, the texture blend path bb without Z test/write
  and the 73b blend path together cost 6.3–6.8 ms. Other draws also contribute to the overruns. GPU
  timestamp results can lag by a submission; these are batch aggregates. `generated/gpu_transition_10.log`.

## 2026-11-15 — Native performance overlay and Clear settings

- F3 now cycles detailed, hidden and compact views in ImGui. Separate game-picture and successful
  window-present frame times, with 240 samples each. The game series shows P99-based 1% low and
  peak time. A worker samples Windows CPU/RAM and NVML for an unambiguous match to the Vulkan adapter.
- Moved the panel to the upper right. It displays the installed GS backend, selected GS scale,
  image dimensions and the 30/60 fps setting independently of measured FPS. Settings rendering
  uses the same translucent palette with the existing R1+Select input and option behavior.
- The patch applies after native-ee. Forward check on the reconstructed base and reverse check on
  the installed source passed. Incremental clang build and cold launch via run_current.bat passed.
  Visually checked the F3 cycle, GPU readings, the final right-side panel and the settings menu
  showing the same selected 8x as the panel, with a separate 2736 x 1664 image dimension reading.

## 2026-11-15 — Dialogue zoom cadence at 60 fps

- The reported dialogue uses follow-camera mode 0 throughout. The first scripted-camera
  modes 3–5 experiment did not affect it and was removed.
- Log `generated/dialog_camera_20261115.txt`: the original camera view showed return zoom
  increments +182/0 while position moved on both phases. The follow-camera FOV candidate
  made the return step +91/+91, but zoom-in in `generated/dialog_fov_20261115.txt`
  still showed -228/0, above its one-degree limit. One position step reached 12.6
  world units as the zoom walk switched off at frame 4399.
- CameraView now uses the native close-up rate at 0x4D2AE8 to recognize the larger
  tick-only FOV steps and keeps the tick-to-tick position walk for the same duration.
  Replay of the logged pose input predicts -114/-114 and paired position increments
  instead of the 12.6-unit switch. Candidate linked and cold started via run_current.bat.
- Owner confirmed smooth zoom in the live retest. `generated/dialog_zoom_20261115.txt`
  shows -114/-114 for all 19 sampled -228 ticks and +91/+91 for all 24 sampled +182 ticks.
- Updated the Windows release folder runner and verified that its SHA-256 matches the tested
  build. Removed 385.2 MiB of temporary files: duplicate VU1 staging (1513 payload files
  verified against canonical copies), raw eight-frame EE dumps and redundant test captures
  and build logs. Kept the camera traces and a 30/60 fps grass GIF pair.

## 2026-11-15 — Map foliage flicker in 60 fps mode

- FX30 and eight adjacent EE dumps in the owner's scene show that the grass clip clock advanced
  0.5 per 60 Hz update and the matrices changed on both parities. The apparent FX30 blink at
  0x281F44/0x2820DC is the previously identified orb caller-key artifact. Owner confirmed that
  the grass stopped flickering after switching to native 30 fps (verified 29.99 fps in the log).
- One 30 fps and eight 60 fps GIF captures each contain 61 submitted triangles for
  `mp44_kusa00` (TEX0 0x20056285DD30AAD4, TEST 0x5000D), with unchanged draw/visibility flags
  in the EE samples. This points to the intermediate poses, or their rasterization, rather
  than disappearance of the whole mesh from the command stream.
- The candidate uses the original tick cadence for looping map scenery models whose compiled
  parts all use the same textured cutout material mode. 0x286C30 is gated only at the 0x27AD70
  call site. Visibility, draw and material updates still run per render update. No asset/name
  match. The dump classifies 13 flower and 9 grass objects; the elevator already has even 0.5
  steps in both model and material time. Tornado and other map effects were static in the samples.
- Candidate linked and cold-booted via `run_current.bat` at 02:33:03. New dumps confirmed paired
  integer poses for grass and flowers while the elevator still advances by 0.5. The camera/view
  data was constant in the eight dumps. Owner still saw flicker, including at 1x.
- Sixteen more captures from the candidate run each submit 106 grass triangles at that camera
  placement, all with the same GS TEST/ZBUF/FRAME/ALPHA state. The different TEX0 allocation
  was confirmed against the new dump. These observations cover triangle submission.
- Removed the experimental pose gate from both source copies and rebuilt. Cold booted at
  02:37:52 via `run_current.bat` with `PS2X_GSN_HWROP=0`. Owner still saw flicker on this
  diagnostic path. The issue remains open. The release executable was not replaced.
- Rechecked the entire FX30 run at 02:19:55. Its 46 windows only flagged the four known
  orb caller keys in pairs. There were no genuine FX30 or FX30mix candidates. The probe
  covers 0x1914B0 model draws and immediate batches. Map scenery uses 0x191740 and was
  checked separately with EE and GIF captures. FX30 was off in the 02:50:50 run.

## 2026-11-15 — VU1 coverage build and release folder

- The 23:12 run recorded six interpreter fallbacks. All six 16 KiB dumps matched their full-image
  hashes. Resume PCs are in functions.md. The previous watcher had retained them but had not linked
  a new runner.
- Expanded the existing two overlay ranges to 774 candidates for 206 captured images. All 980
  generated successfully. Synced 176 new C++ files and rebuilt the clang Release runner. The final
  link contains all 980 VU1 objects, and the executable contains all six fallback hashes.
- Cold boot through `run_current.bat` at 00:36:44. The subsequent live log shows all six images
  with zero missing-program lines. Steady windows with VU1 active held ~60 fps with zero misses.
- Updated `releases/ProjectGeoFortress-Win/runtime/ps2EntryRunner.exe` and its SHA256SUMS entry.
  Verified the installed executable matches the build and all built DLLs already match the folder.
- Later in that run, seven more exact images fell back. Validated all 223 captured files against their
  hashes. Ten of the 17 new captures were already linked as candidates. The expansion guard stopped
  the automatic rebuild because 72 bases × 8 × 2 variants would yield 1152 images (limit 1024).
  Compiled and linked the seven missing captures against the existing set for 987 linked images.
  Updated the release folder executable and verified SHA-256. Cold started through `run_current.bat`
  at 00:42:36. Five of the seven appeared in that run with no missing-program messages for their hashes.
- At line 577 in the 00:42:36 log, nine different hashes fell back. The next FPS window reported
  9.38 game fps with 4596 ms in VIF1, after prior stable windows near 60 fps. All nine 16 KiB dumps
  match their hashes and have generated registrations. The automatic build exited 1. The corpus
  still expands to 1152 combinations, above the 1024 cap. The runner on disk is the 987-image build.
- Changed overlay generation to retain the existing candidates above the cap and continue with all
  exact captures. Checked normal expansion, over-cap retention and promotion to exact captures.
  The live corpus is 232 captures and 764 retained candidates. Recompiled and linked all nine missing
  images into the 996-image runner, replaced the release executable and verified SHA-256.
  Cold started through `run_current.bat` at 00:47:00. The live log shows all nine without fallback.
  A five-second window with VU1 active held 59.98 fps, 300 presents and zero misses.
- The 00:47 run later recorded four more fallbacks. Validated all four captures. After the window
  closed, the watcher used the capped candidate mode, completed the build with exit 0 and started
  `run_vu_auto_20261115_005046.log`. Verified all four new objects in the 1000-image link and updated
  and verified the release executable. The first live sample includes `11b4a8cadf6081d3` with no
  missing-program messages.
- The 00:50:46 run exercised all four of its new images without fallback and captured nine other
  missing hashes. Its final slow sample was 7.76 game fps with 4926 ms in VIF1. All nine dumps
  matched their full hashes. The watcher built successfully and cold started at 01:12:36.
  Verified all nine objects in the 1009-image link and updated the release executable and checksum.
  Four of the nine appeared in the first live sample without fallback, followed by stable ~60 fps
  windows with zero misses.
- The 01:12:36 run logged six new interpreter fallbacks. Game fps dropped to 15.56–16.58
  with 4525–4701 ms in VIF1 per five seconds. All six captures matched their hashes. The watcher
  linked 1015 images and cold started at 01:40:13. The sampled resume PCs are in functions.md.
- Raised the candidate expansion budget to 2048. The current 79 bases and 8 × 2 overlay choices
  give 1264 full hashes (258 exact captures and 1006 candidates). A separate staging directory
  generated all 249 missing candidate translations successfully. After the owner closed the
  window, the build linked the complete set of 1264 objects. Verified exact set equality against
  the source corpus and verified the release EXE SHA-256. Cold started at 01:45:33 via
  `run_current.bat`. The startup log has no VU1 missing-program messages.
- The 02:50:50 run logged four new VU1 fallbacks. Verified all four exact captures. With 83 bases
  and 8 × 2 overlay choices, the automatic build produced 1328 images (266 captures and 1062
  candidates), exited 0 and booted at 03:16:59. Verified the entire link set and the updated release
  EXE SHA-256. The finished run observed 73 images without missing-program messages. Three of the
  latest four were seen, while `ab4b2a69278e6d6f` remains confirmed by linking. The watcher found
  no new captures after the runner exited. Six slot-5 saves took 133–151 ms and each was followed by
  a 136–157 ms GS frame gap with zero GPU fence wait. The worst 156.0 ms picture gap followed the
  151 ms save and 139.97 ms late EE dispatch. A separate shorter GPU-bound burst near the end
  recorded fence waits up to 18.03 ms.

## 2026-11-14 — GPU clock trap on every launch

- The owner's Afterburner boost lock held ~2700 MHz on their own launches after the 22:20 reboot (22:21 run), then
  stopped holding (1150–1500 MHz at 70–90% load, NVML reason "idle", 60 fps with 0 misses) from the 22:32 launch
  on, for both the owner's and Claude's launches. Runner exe (20:04 build), settings ini (last written 22:28:03 by
  the owner's run) and launch path were unchanged. Started after the good run: Chrome 22:28, AmneziaVPN 22:30,
  Claude 22:31; Claude also ran nvidia-smi queries 22:35–22:42. Cause not established.
- `tools/windows/watch_gpu.py`, started by `check_blockers_local.ps1` with every launch, writes
  `C:/sfexa/run_<tag>.gpu.log`: launch parent chain, runner priority/EcoQoS, clock tools running, GPU process list,
  then each second graphics/memory clock, load, P-state, power, temperature and NVML clock-event reasons, focus
  changes, and a `[gpu:drop]` block (foreground owner, runner state, GPU processes) whenever the clock falls
  300 MHz below the highest clock seen under load. Read-only NVML, exits with the runner.
- Trap result: with VK_NV_low_latency2 boost the clock flipped between 2670 and 780 MHz (the idle clock, at
  40% load) on window focus changes and came back only with a swapchain re-creation. VK_NV_low_latency2 removed
  (rhi_vulkan device extension, swapchain latency info, sleep mode): the driver now ramps the clock with load
  (~1100–1400 MHz on light screens, 2700 MHz in game at 60–65% load), 60 fps, 0 missed. present->screen went
  from 4–8 ms to 8–13 ms.
- Periodic spike every ~5 s: the host frame's 5 s block lost 5–10 ms ([run:gap] stats 10.4 ms), one late picture
  (25–26 ms interval) each time. Timed on a separate thread, the culprit is the log file write itself: the
  [run:fps] line takes up to 10.3 ms to write now and then (DWM counters 0.09 ms, output stats 0.01 ms). All log
  writes of that block ([run:fps], [present:*], [run:pace], [run:gap]) now go through one background log thread
  (PostLogJob in ps2_runtime.cpp); the host frame only formats. 40 s check: no [run:gap] at all while the
  background write still hit 10.28 ms once. RTSS's async limiter had been hiding the same stall with its queue.

## Overlay resolution and game frame time (2026-11-15)

Native GS scanout can reduce 8x to 4x while preserving 7x, because box downsampling requires an integer divisor.
The overlay now multiplies the unscaled displayed area by the selected GS render scale. At the same
684 x 416 base, 7x gives 4788 x 2912 and 8x gives 5472 x 3328. Incremental Clang build passed.
A cold start through run_current.bat showed the corrected 8x value and 16.6 ms latest game frame time.
The output frame time graph was removed. Window FPS remains visible. The owner verified Alt+Enter in both directions.

## Overlay hardware counters (2026-11-15)

Hardware samples run off the render thread every 350 ms. CPU frequency uses the Windows PDH processor
frequency counter. CPU package watts come from Windows EMI when the meter exposes a package channel.
Game RAM is the process working set. Game VRAM is the DXGI local video-memory usage on the matching
Vulkan adapter. System RAM use comes from GlobalMemoryStatusEx and adapter VRAM use comes from NVML.
The Clang build passed. A cold start through run_current.bat showed 2400 MHz CPU, 0.9 / 11.3 GiB RAM,
3.5 / 4.8 GiB VRAM and 65 W GPU power during the intro. The CPU power field showed unavailable.

## CPU power and clock verification (2026-11-15)

The i9-12900 exposes a Windows EMI V2 meter with the package channel RAPL_Package0_PKG.
The overlay recognizes that channel and uses its energy and time deltas for package watts.
Windows Processor Frequency stayed at 2400 MHz while Processor Performance varied. The overlay
now estimates aggregate active CPU clock from the nominal CPU frequency and the uncapped PDH performance ratio.
The Clang rebuild and cold start passed. The two live overlays showed CPU package power 42 and 42.1 W,
and both showed 2700 MHz GPU graphics clock in gameplay. The built-in estimated CPU clock was about
4127 MHz while the external overlay displayed 4839 MHz.

## Direct CPU clock sensor (2026-11-15)

The overlay reads the global CPU clock entry from the installed MSI Afterburner MAHM v2.0
read-only mapping. The actual mapping exposed a global CPU clock entry and per-processor
entries. The built-in package sensor stays selected across refreshes. Absent or stale clock
samples display a dash. Incremental Clang build passed and run_current.bat cold-started with
1008 MHz CPU clock and 29 W CPU package power visible in the intro.

## VU1 coverage rebuild, release refresh and RAM check (2026-11-15)

The 14:58 watcher retained 38 exact images, including the previous three interpreter fallbacks.
The generator produced 1660 images from 324 captures and 1336 overlay candidates. The Ninja link
passed and all 38 retained hashes were verified in the rebuilt EXE. The watcher cold-started the
runner at 15:06:42. Gameplay reached about 60 fps with 87900 VU1 calls per five-second window and
no missing-program messages at verification. Refreshed the release runner and SHA256SUMS.txt and
verified the installed SHA-256. Runtime DLL hashes already matched.
Windows reported 0.960 GiB total working set, 0.876 GiB private working set, 4.537 GiB private
commit and 10.131 GiB of physical RAM in use system-wide. The overlay's game RAM number uses
the total resident working set.

## CPU clock without external monitoring (2026-11-15)

The CPU clock source is the built-in Windows Processor Performance counter with the nominal CPU
frequency as the reference. The MHz figure is an aggregate effective frequency for the sample interval.
Removed MAHM integration. An incremental Clang build and cold start via run_current.bat passed.
The intro showed about 1478 MHz and 9 W with MSI Afterburner closed.

2026-11-15: Removed the tilde from the CPU clock readout. Incremental Clang build passed and run_current.bat cold-started at 15:12:21.

## VU1 log reconciliation (2026-11-15)

The 15:12 gameplay log had 14 missing compiled VU1 hashes and the 15:25 run had six.
Both automatic rebuilds passed. All 20 exact dumps exist and all 20 hashes were verified in
the current executable. The 15:28 run ended during the intro and did not exercise VU1.
The current manifest lists 1680 images (344 captures and 1336 retained candidates).
The potential 3528 combinations exceeded the expansion guard. The latest runner cold-started
through run_current.bat at 16:35:09.

## VU1 overlay generator limit (2026-11-15)

Raised MAX_COMBINATIONS from 2048 to 4096. Running the generator produced 3672 exact hashes
from 102 bases and 12 by 3 overlay variants. The manifest lists 352 captures and
3320 candidates, with expansion_deferred=false. Eight missing hashes in the 16:35 run
were retained by the watcher before it started its incremental runner build.
The incremental build passed, all eight new hashes were verified in the executable, and the watcher cold-started it at 16:38:54. The full expanded set awaits compilation.

## Full VU1 expansion and release refresh (2026-11-15)

The 16:38 gameplay log recorded five interpreter fallbacks. The watcher retained all five exact
dumps and built the full 3852-image set under the 4096 limit. Ninja linked every expected
VU1 object and all five new exact hashes were verified in the runner. The watcher cold-started
the build at 16:54:16 and the startup log showed normal frame presents. Refreshed the Windows
release runner and SHA256SUMS.txt. Verified the release executable and all runtime DLL hashes.

## VU1 compiled chunk sharing and 8192 generator limit (2026-11-15)

Each static and dynamic emitted VU1 chunk now uses a link-once symbol derived from its complete
C++ definition. Image registrations and dispatch tables remain image-specific. Sample Clang COFF
objects confirmed that identical chunks share a COMDAT symbol and have matching section checksums.
The full build linked 3864 image objects. Checked the prior 3852 hashes and 12 new hashes both
against the link recipe and in the finished EXE. The cold start at 17:17:11 reached the intro.
The EXE fell from 396208128 to 159819776 bytes. The release runner was not replaced in this pass.
The new combination limit of 8192 allowed full generation of 4284 images from 371 exact captures
and 3913 candidates. The 4284-image set was generated after the 3864-image build started.

## 4500-image shared-chunk runner (2026-11-15)

The 17:17 playthrough recorded six VU1 interpreter fallbacks. The watcher retained all six and
completed the full 4500-image build (377 exact captures and 4123 candidates). Verified all 4500
hashes in the link recipe and the linked EXE, including all 3864 previous registrations.
The 173914112-byte runner cold-started at 17:29:10. The intro presented normally at verification.

## Sampled VU1 verification (2026-11-15)

The local launcher and automatic cold starts now use PS2X_VU1_VERIFY=2048 by default.
The runtime reports checked, mismatches and cycleDiffs after the first comparison and
each subsequent 100. PS2X_VU1_VERIFY=0 disables verification and -VerifyVu checks every run.
The build linked all 4680 image registrations and cold-started at 17:42:47.
All ten fallback hashes from the previous run were observed again with no matching fallback.
The comparison log reached checked=9800, mismatches=0, cycleDiffs=9800. The current comparison
mode reports cycle differences separately. Six other exact images fell back and were retained.
The ten previous full-image hashes were absent from the pre-rebuild EXE and from 68 earlier
runtime logs. Their closest earlier dumps differ by 25 to 38 instruction pairs, mainly outside
the two current overlay ranges.

## VU1 playthrough coverage markers (2026-11-15)

The local generated/vu1_coverage.csv report lists an encountered marker for each full image hash.
Runtime observations and exact captures count as encountered. Prior positive markers survive
log removal while the report is retained. The candidate generator refreshes the report, and
the watcher refreshes it after runs that require no rebuild. The initial snapshot marked 410
images as encountered and 4702 as unobserved. Tested short hash normalization and retention
after removal of a test log.

2026-11-15: Automatic VU1 builds now start in a separate visible console. Opened and verified the progress window for the already-running 5328-image build.

### 2026-11-15 18:29 — runtime freeze after VU1 rebuild
Cold run vu_auto_20261115_182250 stopped advancing guest frames while host presentation remained near 60 Hz. Hang trap captured generated/ctl_blockers/hang_25988.bin at EE PC 0x265a60, RA 0x264b94. Log ends with a window-close request and orderly loop exit. VU1 sampled 69,300 executions with zero state/output mismatches. Watcher queued seven new exact dumps and started the next build.

Hang root cause confirmed: stderr line 2087 reports guest-branch:missing-target for JALR 0x264B8C -> 0x265A60. Dump confirms valid guest instructions at target and return at 0x265AA8. The active fixed function map groups 0x265A60 under 0x265A10, whose registration does not expose the inner entry. Analysis only, runtime unchanged.

EE fix: split the code-reference map at 0x265A60, regenerated the fixed map and recompiled EE in a staging directory. Generated output comparison found four changed files: the two callback sources, registration, and declarations. The new callback returns through JR at 0x265AA8. The code-reference scanner on the original ELF reproduced the omission of 0x265A60. VU1 build completed successfully with a 5472-image manifest before the dedicated EE runner build.

The corrected runner linked at 18:39:20 and cold-started through run_current.bat (run_manual_20261115_183950). Repeating the original in-game trigger is still pending.

### 2026-11-15 19:31 — paraLLEl-GS startup
Two cold launches failed with access violation during Vulkan window initialization. Scoped window surface and physical-device dispatch to the host Vulkan instance in sfexa-native-ee.patch. Incremental runner built and cold-started with paraLLEl-GS, a working swapchain and steady 60 FPS (run_manual_20261115_193114). Live 1x GS source capture has black scenery with character models and HUD still visible. Separate rendering issue under investigation.

Live black scenery diagnosis: paraLLEl-GS rejected the GS payload when slot 1 loaded (4 MiB in state versus 8 MiB required by current widescreen mode), while the guest state load continued. The captured source image already lacks the scenery. Resolution menu is native-only and is independent of this payload mismatch.

### 2026-11-15 — cross-renderer savestate probe
Read-only examination: all five existing slots use a 4 MiB Native GS payload with 2760 bytes of serialized state alongside VRAM. Native and paraLLEl-GS serialize registers, GIF and CLUT differently. An isolated offline replay copied the native payload's guest VRAM into paraLLEl-GS at record 30352 using its normal Initialize path. A/B control at 1x: 54.87% of pixels over tolerance 4 without the copy versus 0.3293% worst across five 684x416 latches with the copy. Probe source and output are in generated. The ordinary replay executable was rebuilt from its original source. No live state slot was loaded or changed by this experiment. Full GS translation and the reciprocal direction remain open.

Reverse cross-renderer offline probe: serialized actual paraLLEl-GS state at latch 957 (8 MiB VRAM), imported the first 4 MiB guest VRAM through Native Initialize. On identical 684x416 images, RGB pixels over four steps decreased from 54.8151% before import to 0.1792-0.1817% over five latches 957-977. Native already had its replay register/GIF/CLUT state. Production runner, original replay source and live slots were untouched in the resulting state; ordinary replay rebuilt after probe. Artifacts generated/renderer_compare_live/reverse_probe.

### 2026-11-15 — cross-renderer GS import and Esc
Added sfexa-gs-cross-state.patch to the Windows patch chain. Existing matching GS formats still take their regular serializer. The experimental legacy cross-renderer path transfers guest VRAM, restores drawing registers and rebuilds the active palette from VRAM. It does not recover backend-private cache history, partial GIF packets or in-flight transfers. Esc toggles the existing host menu and was removed from keyboard Circle mapping. Started build_blockers_local.cmd with the 5580-image VU1 manifest. Runtime and menu verification pending.

20:09 retry: moved offline replay sources out of generated root and removed their identical runner copies, resolving zstd.h build error. Ninja exit 0 with 5580 VU1 sources. Cold start through run_current.bat with paraLLEl-GS succeeded, swapchain active and VU watcher online (run_manual_20261115_200934). Manual Esc and cross-renderer slot tests pending.

### 2026-11-15 20:14 — Restart game menu
Added the confirmed Restart game action in the host menu. Runner exits with code 75 after cleanup. The local VU1 watcher finishes any pending build before restarting via run_current.bat; the portable supervisor starts a fresh boot. Launcher observes replacement PID via a handoff file. Python and PowerShell parse checks passed; incremental build exit 0 and cold run run_manual_20261115_201427 succeeded. First scripted menu probe did not reach Restart, manual end-to-end verification pending.

### 2026-11-15 20:28 — dark character and ground
Native source and window capture have nearly identical RGB means. In the separate nearby GIF capture, primitive 5843 is a textured, alpha-blended black triangle (vertex alpha 95, PRIM 0x5C, TEST 0x5000D) covering sampled points on the dark patch near the characters. The sampled character point has different covering primitives. Coverage inspection does not simulate depth or texture alpha. Same-pose backend A/B remains open.

### 2026-11-15 — VU1 ACC diagnostics
The 20:31 run reported one AOT/interpreter ACC mismatch at verification 393196, entry 0xE8. Added bound full image hash and bit patterns for both ACC vectors, plus independent VU data and XGKICK equality to mismatch lines. No code-generation change. Incremental runner build is running; the header change invalidates dependent VU1 objects.

VU1 diagnostics build completed at 21:44 and cold-started through run_current.bat at 22:07 (run_manual_20261115_220735, Native). New diagnostic format awaits a repeated mismatch.

### 2026-11-15 — VU1 signed zero
Two mismatches in run_manual_20261115_220735 at 0xE8, hashes 4f5d5d63238e2a68 and 089f963810b734f5. ACC.x reference -0, AOT +0; VU data and XGKICK packet bytes matched. Fixed generator accumulator MADD/MSUB to use the existing exact-result helpers even when flags are dead. Standalone clang-cl probe under runner MXCSR reproduced +0 on the fast path and -0 after scalar/vector fixups; both regenerated images compiled in staging. Existing automatic coverage build already running before change. Post-fix runner replay pending.

- 2026-11-16: Reverted the transition-stutter experiments at the owner's request. The original transition code is restored.

## 2026-11-16 — Portrait image allocation after resource heap exhaustion

- Run vu_auto_20261116_053613 loaded slot 1 and stopped in scene state 36. The failing IBUF request was 4096 bytes with return address 0x1A97B8. The resource heap had 960 free bytes in total and a largest free block of 384 bytes. Both tracked portraits were in use. The spill allocator logged its first 32 successes, then returned zero on a later request. Its shared log cap prevents determining final occupancy from this run.
- On resource and legacy spill exhaustion, allocate IBUF through the guest general EE heap at 0x4511E0. The native guest allocator owns the block and the image keeps its 64-byte header and alignment. The paired resource free routes marked allocations through the guest general free and coalescing path. Legacy spill pointers retain their original layout.
- Offline replay executed the SLUS-21567 guest allocator and free routines on a copy of the 2026-11-16 04:13:34 pressure dump. 141 simultaneous 4096-byte images plus headers were distinct, 64-byte aligned and correctly tagged. Freeing alternating buffers and then the remaining ones restored the original heap chain.
- Incremental clang build exited 0. Cold start manual_20261116_105523 reached the title sequence and the owner manually loaded slot 1. Exact reproduction remains to be verified in gameplay. The earlier IOP EventFlag cleanup exception follows the resource exception and is tracked separately.

- A separate C++ harness compiled the actual portrait-pressure override against a stub EE runtime. It started with both pools unavailable and exercised the general allocation path across an EE suspension, verified the returned pointer and restored registers, and checked both the tagged general free and legacy spill free. This isolates dispatch and ownership behavior from the offline replay of the original EE allocator. Live gameplay has yet to exercise the recorded failure sequence.

- Live run manual_20261116_105523 advanced from the previous failed IBUF request to three live portraits. It stopped on a 1024-byte CBUF request at RA 0x1AAD08. The pool still had 960 bytes free, largest 384. The initial fallback only recognized IBUF.
- The paired overflow allocation and release now cover IBUF, CBUF and SLOT, keeping the original resource tag in the header. Both front and back resource allocation entries use the guard. The forced-exhaustion harness passed on the updated override for image, palette and slot allocation and release. Incremental clang build exited 0. Cold run manual_20261116_110256 launched for verification.

## 2026-11-16 — CPU clock in the performance overlay

- The i9-12900 reported a fixed 2400 MHz through the Windows Processor Frequency counter while a pinned workload drove per-logical-processor Processor Performance to 204%. Use the highest valid per-logical-processor performance sample and the existing nominal MHz reference. CPU frequency refreshes with the 350 ms hardware sampler. Aggregate instances are excluded and boost ratios are uncapped.
- The extracted production sampler showed 4854–5036 MHz during the pinned workload. Both incremental builds passed. Cold-started the final runner through run_current.bat and visually verified the shortened Peak / Power row in gameplay at 4569 MHz / 48 W, with space between label and values.

## 2026-11-16 — CPU load in the 8x fortress exterior

- The live host sample put VIF1 first by CPU time, ahead of GS and EE. VIF1 hot addresses included UNPACK vector stores, GIF parse and shared AOT VU1 chunks. WPR system capture failed with 0xc5585011; a short process-only instruction pointer sample supplied the evidence.
- The common UNPACK path now copies unmasked V4-32 in contiguous spans and specializes scalar decoding by lane count. It preserves V3 W, mask behavior, ROW updates, write cycles and VU RAM wrapping. Both the 100,000-case V4-32 test and the 100,000-case mixed format/state comparison passed.
- VU1 run counts now use cached pointers to the exact map counters and check the report clock once per 2048 dispatches. The periodic report, exact image dumps and comparison remain active. All three incremental builds cold-started successfully.
- With the owner confirming the same 8x/60 FPS view, the original log averaged 55.47 FPS over 54 high-MSCNT windows. Bulk UNPACK averaged 57.16 over 27, scalar specialization 56.86 over 17. The next build with the cached counters remained near 57 FPS and 4.6 s VIF1 per 5 s. No independent gain established for the last two edits. The third run passed 40900 VU result checks with no mismatch. The scene is still short of a consistent 60.
- Detailed run counters attribute 11.67 M continuations in one report to the image 1da87757b80357b4 at PC 0x328. This is a concrete entry point for examining the remaining AOT VU1 cost. No evidence yet that this change resolves the larger GPU-fence spikes from heavy combat.

- The same 22:23 run later recorded a separate 39.8–41.6 FPS interval with 87–98 VBlank crossings per five seconds. The GF/GS timer reported 17–22 slow frames and maximum work 18.7–22.5 ms. VIF1 still reported about 4.6 s/5 s despite fewer continuations per second. The remaining bottleneck therefore needs analysis beyond the UNPACK and statistics changes.

- Replaced the VU1 pipeline scan on MSCNT with the already-maintained earliest commit cycle and separate XGKICK check. This applies to all images. The dedicated PS2VU1 suite passed 41/41 in synchronous VIF1/GS mode. Two tests that inspect MSCAL immediately after enqueue fail in asynchronous mode. The ordinary test target separately has an unresolved runner-only g_sfexaShotBurst symbol; the isolated test executable supplied a zero definition.
- Cold run manual_20261116_223057 in the owner-confirmed fortress view measured 58.8–60.0 FPS and 0–6 VBlank crossings per measured five seconds, versus about 57 FPS and 11–19 crossings in the preceding run. In-game AOT comparison reached 34800 checks with no output or state mismatches, and the reported AOT cycle differences persist. Heavy-fight replay remains pending.

## 2026-11-16 — Local Windows release refresh

- Main commit 7a11055 includes the verified MSCNT/UNPACK work and the other pending source changes. No transition fade experiment code was present in the commit.
- Refreshed releases/ProjectGeoFortress-Win in place from a clean staging package. Verified all 173 inventory entries, verified runner SHA-256 19DA63303C21639180CDA024748EA0825FEFB03039A7E7E316F9622EE1FA245F against the clang build, and launcher --check exited 0. Local settings and installed data were preserved. No playable portable cold run was done in this refresh.
- Moved 32 temporary diagnostic entries to C:/sfexa/trash/geofortress_release_7a11055 and removed the duplicate release staging folder. Run logs and the VU1 corpus remain available for the ongoing performance analysis.

## 2026-11-16 — FMAC mask reuse candidate

- Profile hot samples included AOT FMAC in the shared VU1 chunks. Integrated the AVX mask candidate in sfexa-runtime.patch: narrow the existing exact-result comparison predicates for result blending. The exact double arithmetic, single-precision accumulation, active lanes and flag calculations still follow the same formulas.
- The extracted production helper passed 1,250,000 bit-for-bit comparisons across ADD, SUB, MUL, MADD and MSUB with randomized lane masks and runner Clang FP flags. A prior warm isolated measurement gave 5–8% faster kernel time. Runs concurrent with the full build are not performance evidence.
- The patched header matches the build checkout exactly. Runtime rebuild is recompiling 5982 jobs in generated/build_vu1_fmac.log. In-game A/B and VU1 verification are pending.

- FMAC build completed successfully and cold run manual_20261116_225929 reached the intro on Native GS. Waiting for an owner-driven replay of the fortress view at 8x; intro logs have no comparable MSCNT workload.

- The owner confirmed completion of the 8x/60 FPS in-game trial. The two high-load fortress windows in manual_20261116_225929.log:226–228 were 59.98–59.99 FPS with 7.84–7.85 M MSCNT and 4615–4642 ms VIF1 per five seconds. The preceding build in manual_20261116_223057.log:188–193 was 58.79–59.99 FPS with 7.59–7.73 M MSCNT and 4585–4609 ms VIF1. This shows the FMAC build holding the refresh ceiling in those samples, with a small throughput gain suggested by the mixed workload. It does not isolate the FMAC kernel's effect on frame cadence. The live verifier reached 35,200 checks without result/state mismatches. Heavy-fight A/B remains unpaired.

- The owner-confirmed heavy-fight run on FMAC showed a consecutive series of 25.58–35.44 ms GS intervals at err lines 6160–6174, with Vulkan fence waits of 18.36–26.35 ms and no pipeline creation. Worst five-second VBlank-cross count after slot 2 loaded was 7, versus 55 elsewhere in the previous run. The traces are not frame-identical, so the difference does not isolate FMAC. Live checks reached 227400 with no state/output mismatches.
- A process-only sample during the current 8x battle found AOT VU1 and GIF enqueue on the VIF1 thread, but the largest measured frame intervals still track GPU completion. At err line 7802, 24.88 ms of 34.55 ms was Vulkan fence wait, with zero new pipelines. The owner observed 99% GPU utilisation with dense alpha effects. Per-pass GPU timing is required to identify the costly blend variant for this battle.

## 2026-11-17 — VU1 recurring packed-vertex difference and new captures

- The 02:38 run recorded 404,000 sampled state/output matches and 13 unlinked image hashes. The watcher retained 26 exact dumps, including 13 hashes already registered in the previous EXE. The 13 unlinked images use 101 distinct emitted chunk symbols, all also present in other generated images. Expansion completed with 533 exact captures and 6,523 candidates.
- The first automatic build returned 0xC000013A. The next attempt found two local test sources in the generated runner input. Moved them into the isolated replay directory and rebuilt. The linked executable contains all 13 previously missing hashes.
- For the earlier 22:59 and 23:18 runs, all 23 logged state/output mismatches differed by bit 0x8000 in the packed W word. All started at PC 0x328 with cross-region returns 0x29A8 or 0x2A00 to 0x2D0. Several XGKICK outputs differ. Matching older mismatches in the 05:36 and 10:55 runs predate the FMAC mask change.
- Added opt-in PS2X_VU1_VERIFY_CAPTURE to preserve sampled entry state, input RAM, both output RAMs and both XGKICK streams for the first 16 mismatches. Cold start manual_20261117_032025 reproduced the difference. Capture 28888 confirms bit 111 of a packed XYZF2 payload differs (ADC). The first different branch is IBEQ at 0x278, downstream of FMAND at 0x268. The reference takes 0x338 and writes ADC through ISW at 0x348.
- Disabling FMAC flag elision restored exact RAM on the captured case. Disabling cross-region JR or known-normalized operand optimization independently did not. The old static generator still reports zero cycles on this case. Generating AOT with runtime pipeline timing and full FMAC/clip flags matched final registers, every RAM byte, both XGKICK streams and elapsed cycles for 13 replays (12 functional mismatches and one cycle-only capture, six images). One reference case takes 1,727 cycles and another takes 6,137. Those generator settings are now the defaults for all images. Full build, live coverage and performance comparison follow.
- The 03:20 run logged 90 distinct full hashes. Its watcher retained 28 new exact captures, including the one actually missing from the linked runner (ee3f9624d1c3c546). The coverage report now has 561 encountered and 6,537 candidate-only images (7,098 total). The watcher started the exact-mode rebuild when the owner closed the runner.
- The watcher completed the full build at 04:15 and cold-started vu_auto_20261117_041527. Verified all 7,098 full hashes are present in the new EXE (251,473,408 bytes). Live VU1 comparison reached 120,100 checks, zero state or output mismatches, zero cycle differences, and zero unlinked image reports. The PS2VU1 test suite passed 41/41.
- The owner reported slower gameplay in the exact runner. The same EXE ran at about 52–54 game FPS after disabling verifier sampling (manual_20261117_041737), up from about 48 FPS in the prior validation session but still below 60. These were owner-driven runs. VIF1 thread samples captured 116 in Vu1Exec::commitDue and 127 in AOT VU1 chunks out of 295 reported in-executable samples. A queue batching candidate is being evaluated independently of the working EXE.
- The local queue batching candidate passed all 13 captures with identical registers, RAM, packets and cycles. On capture 28888, the median of three 30,000-replay measurements was 154.66 ms against 166.87 ms for the exact build (7.3% lower isolated replay time). The candidate remains outside the game EXE and has no in-game FPS measurement.
- Ported the tested batching to the VU1 generator. A push-only pair batches up to seven entries. A pair with two pushes commits ready entries first, limiting the export queue to eight entries. With no scalar entries in flight, an operand stall advances the cycle and leaves ready flags for the next reader or queue check. The full exact-mode rebuild is running; cold gameplay verification and a comparable frame-time measurement are pending.
- Added deterministic parallel generation and shared C++ chunk definitions to the Windows full and automatic build paths. A 96-image sample took 22.24 s on one generator worker and 8.51 s on four, with identical generated files. The full corpus emitted 7,098 image registrations referencing exactly 1,657 unique definitions across 256 shared files. Two representative images linked and replayed against the interpreter. Adding a captured image with existing bodies preserved the timestamps of all prior sources.
- Stopped the old rebuild after 446 Ninja steps and used the accelerated path for the full 7,098-image build. It finished at 04:50 with 9:16 for C++ compilation and linking, versus about 35 minutes on the previous full build. The new 251,961,856-byte EXE contains all 7,098 hashes.
- Cold start manual_20261117_045114 verified 45,100 sampled runs with zero output, state or cycle differences and no interpreter fallback notices for missing images. In the owner-confirmed scene, the batch-enabled build initially measured about 53–54 FPS and later about 52–53 FPS. Runs were owner-driven and used different verifier sampling settings. The speed issue persists. VIF1 profile: 106 samples in commitDue and 111 in AOT chunks out of 268 retained executable samples.
- Tested grouping consecutive FMAC commits into a single sticky-flag update in isolation. Replay 28888 matched all outputs and timing, with a median 475.94 ms per 100,000 replays versus 491.22 ms for the queue-batched build. This experiment remains outside the game binary.
- Integrated grouped FMAC commits. The updated implementation passed all 13 recorded replays. A separate algebra check matched 200,000 mixed flag sequences, including partial commits and FSSET/CLIP boundaries. The visible rebuild finished successfully at 05:06. The cold run manual_20261117_050651 reached 23,300 strict comparisons with zero state, output or cycle differences. Recent five-second windows produced 283–300 game frames with 0–17 VBlank crossings. The exact scene still shows intermittent drops.
- Manual Windows builds now call run_current.bat on success with the freshly built runner path. The VU watcher requests --no-run from the build script because it starts the game itself after releasing its lock. A Windows cmd fixture verified success, failure, watcher suppression and propagation of launcher errors. The fixture did not perform a full rebuild.

- The 05:28 build linked and auto-started manual_20261117_052809. After the old-location transition, five-second windows fell to 33.16–39.35 game FPS with up to 4,859 ms in VIF1, while host output stayed around 60 Hz. One transition window averaged 21.40 game FPS with no VU1 runs. The verifier recorded 13,300 sampled matches and no cycle differences. A same-route control remains needed to isolate the regression.
- Windows full and incremental builds now compile exact gameplay captures by default. SFEXA_VU1_INCLUDE_CANDIDATES=1 adds the saved candidate inputs and is inherited by the automatic rebuild. The 561 generated image registrations matched the captured set exactly. All 6,537 candidate dumps remain in generated/vu1_overlay_candidates.

- The 05:37 captured-only runner linked and launched successfully. The registrar scan found all 561 captured hashes and zero of 6,537 candidate-only hashes. Its gameplay run had no missing images, 7,300 clean sampled comparisons and a 38.99 FPS window with 4,817 ms VIF1. Candidate removal reduced binary size and did not eliminate the slowdown.
- The owner reported the overlay missing. Found the performance overlay, Esc/cross-renderer state and Restart patch layers absent in the local dependency checkout. Restored these layers onto the current sources, keeping newer Vulkan presentation and VU1 changes. The incremental script now stops early if the overlay integration is absent, and the full script refreshes its patch stack in that case.
- The restored build returned 0 and booted as manual_20261117_054228. The 79,379,968-byte EXE contains all 561 captured registrars and no candidate registrars, versus 251,865,088 bytes for the previous full corpus. Owner verified overlay and menu, and is proceeding to the affected scene.

- In the owner-confirmed problematic scene, manual_20261117_054228 recorded 29.19 FPS on arrival and sustained roughly 32–34 FPS, with VIF1 at 4.5–4.8 seconds per five-second window and output usually near 60 Hz. No missing VU1 registrations or observed verifier mismatches. VIF1 consumed 13.22 s CPU in the live sampling interval, compared with 5.06 s for GS and 2.20 s for EE. Of 245 retained in-EXE VIF1 hits, commitDue took 67 and generated AOT chunks accounted for most of the remainder. The sample points to compiled VU1 execution, particularly flag-pipeline work, as the next optimization target.

- Compacted the AOT VU1 flag queue by deriving issueCycle from the existing readyCycle minus four. The entry is initialized as one aggregate, preserving MAC/status/clip writes. At 200,000 runs of capture 28888, median time was 1,010.29 ms versus 1,033.98 ms on the previous AVX2 layout (2.29% less time). All 13 recorded captures matched interpreter registers, RAM, GIF packets and cycles. The previous and compact layouts also produced the same checksum across 10,000 mixed FMAC/FSSET/CLIP/FCSET exports. The production change targets the same AVX2 runner configuration.

- Visible AVX2 build exited 0 and auto-started manual_20261117_055428 with 561 confirmed registrations. The owner reported the same slowdown. Matched high-load windows showed median 32.90 FPS and 4,768 ms VIF1, versus 33.16 FPS and 4,767 ms on manual_20261117_054228. The offline gain did not transfer measurably to this scene. The earlier 05:06 log did not contain windows matching both MSCNT count and guest cycles per dispatch.

- A second profile of the same low-FPS scene on manual_20261117_055428 mapped 87 of 245 retained in-executable VIF1 hits to commitDue and 67 to the two leading AOT chunks. The most sampled instruction group is the inner loop that advances across ready FMAC entries and checks the following entry. The CPU sample took 13.08 s on VIF1, with no new missing AOT image evidence.
- Isolated a generator trial that writes the VI branch backup at actual exports and chunk boundaries, and delays publishing the cycle for a pair whose only runtime call is a conditional commit. Generated backup synchronization sites fell from 428 to 226 in image f6e343da168051bd. Capture 28888 matched the interpreter in registers, RAM, packets and cycles. Median of five 200,000-replay timings was 1,014.20 ms versus 1,023.97 ms, within the observed trial spread. Production generator and runner were left unchanged by this trial.

- The follow-up build comparison traced the likely VU1 CPU regression to the exact-mode switch at 04:15, which replaced static scheduling with per-run dynamic readiness checks to repair recorded FMAC/ADC differences and the old static code's missing cycle counts. Direct comparison of the old and current executables in the same affected scene remains outstanding.
- Compacting the inner loop to process contiguous FMAC slots matched capture 28888 but was slower on the replay median (1,023.40 ms versus 1,007.33 ms). Kept it in the lab.
- Updated the existing VU1RECOMP_STATIC option to count issue, stall and drain cycles, schedule timed XGKICK transfers, export on a busy XGKICK, and export at the cycle budget on backward or indirect control flow. Static ready-cycle writes replace the previous deadline as in markPairWrites. The first variant generated 561/561 images and matched all 13 stored inputs. Capture 28888 matched an uninterrupted interpreter run after a compiled-to-interpreter handoff at all 13 initial budgets from 1 to 1400 cycles. The measured replay median on the first variant was 743.47 ms versus 922.87 ms with dynamic scheduling and the same FMAC flags (19.44% lower time).
- Started a visible AVX2 build with VU1RECOMP_STATIC=1 and strict live cycle comparison for the same-scene test. The normal generator default is still dynamic pending validation.

- The 06:07 timed-static comparison build started successfully. The owner rejected the result and requested rollback. The latest sample reached 4,900 checks with zero state and cycle differences, but the owner reported poor gameplay. Removed the VU1 runtime/generator experiments from the tracked execution paths and restored original generator defaults while retaining parallel generation and the captured-only build selection. Restored the archived 03:19:46 runner byte-for-byte and cold-started manual_20261117_061101. This archived EXE includes 560 of the current 561 captured images and 6,496 archived candidate-only registrations. The currently verified title-screen startup does not establish restored FPS in the affected scene.
- After rollback, generated the captured-only corpus in an isolated directory with the restored VU1 generator defaults. The 561 generated registrations exactly matched the capture directory. The restored executable is still the archived 03:19 build. Its 06:11 session had only intro frames and no MSCNT workload at the time of comparison.
- Checked the archived executable against every full VU1 hash logged in the 05:42, 05:54 and 06:07 comparison sessions. All are registered in the archived executable. It lacks only confirmed image ee3f9624d1c3c546, which was absent from those three sessions. The rollback is suitable for a same-route comparison without a new missing-image variable in the recorded workload.
- Rollback A/B with 13k–15k MSCNT per delivered frame: 03:19 original 59.989 FPS, 11.124 ms VIF1/frame; 05:42 dynamic 33.186 FPS, 28.768 ms/frame; 05:54 dynamic 32.097 FPS, 29.702 ms/frame; 06:11 archived rollback 59.986 FPS, 10.682 ms/frame (14 windows). Both dominant VU1 continuations were logged on rollback. The default switch bundled dynamic pipeline timing with full FMAC flags; generator logs show elision changing from 98/121 and 73/96 to zero in the two hot images. Live comparison measures the combined change. The static full-flag trial isolated scheduling on one replay, but retained full flag arithmetic and delivered only 37.395 FPS in its one matched workload window.
- Fixed flag-free OPMSUB value calculation in vu1recomp.py by using the existing exact-result msub helper while keeping the flag-elision decision. With dynamic scheduling in the standalone replay, all 13 saved inputs match VF/VI/ACC/Q/P/I/R, MAC, CLIP, RAM, GIF packets and elapsed cycles. The deliberately untracked STATUS sticky bit 0x200 still differs on 12 of the 13. With the default static generator all three tested 5748dd3a929549e2 captures match RAM and packets; pre-existing static cycle accounting remains zero. The running rollback EXE is unchanged. The VU1 watcher retained four new captures and has a rebuild queued for the owner-driven close.
- Instrumented the reference locally. First overflow originates at OPMULA 0x1A0 or 0x220 in all 12 mismatching replays. OPMSUB also supplies overflow from the result and the intermediate product. The generator now schedules both instructions' full flag writes through the existing queue. The six replay images retain elision for 69 of 96 FMACs, previously 73. All 13 captures match registers, RAM and GIF packets in static and dynamic modes. All 13 dynamic cycle counts match, while the default static mode still omits elapsed-cycle accounting. Shared static generation succeeded for all 568 gameplay captures. Started the visible Windows build at 06:58:35.
- Link succeeded at 06:59:52. run_current.bat cold-started the new runner at 06:59:53. Verified startup, presentation and VU capture watcher startup (runner PID 21960). The intro has no VU1 workload for the affected scene.
- Subsequent gameplay from the 06:59 runner reached 30,700 sampled comparisons with zero reported state or output mismatches and 30,700 cycle differences. It delivered about 60 FPS in the last 4-million-MSCNT windows. The static generator counted stalls for readiness but never advanced elapsed cycles and completed XGKICK immediately.
- Reworked static cycle accounting to carry elapsed cycles across chunks, advance through computed stalls and the final drain, and use the existing timed XGKICK. A new kick with PATH1 still active exports to the interpreter. The static output with OPMULA/OPMSUB fixes matches all 13 saved replays in state, packets, RAM and cycles, plus 13 forced handoffs of replay 28888. On seven interleaved batches of 100,000 repeats, the medians were 195.906 ms for the previous static mode, 200.621 ms for timed static, and 309.519 ms for dynamic. Generated all 568 captured images. Started the visible timed-static build at 07:04:43.
- Timed-static link succeeded at 07:06:13. Cold start through run_current.bat at 07:06:14 reached the intro. The VU1 watcher is attached to runner PID 21460. Live VU1 cycle and FPS comparisons need gameplay samples.
- Gameplay on the timed-static build reached 12,900 sampled comparisons with zero reported state, GIF or cycle differences. The owner reported substantially worse stutter. This run bundles cycle bookkeeping with timed XGKICK and cannot isolate the performance cost of either. The runtime counters consume the returned cycle count for telemetry. Reverted only the timed-static changes in the generator and runtime patch. Restored the 06:59:52 STATUS-fixed runner byte for byte, cold-launched at 07:07:49, and confirmed the VU1 watcher attached to PID 17276.
- Restored timed static at the owner's request. Linked and cold-started at 07:10:19 with the VU1 watcher attached to PID 17560. Initial gameplay reached 7,400 cycle and state comparisons without a reported difference. The first heavy windows were near 60 FPS. One presentation window had an 83.5 ms interval, so smoothness remains open.
- On 2026-11-18 reverted timed static again at the owner's request due to stutter. Verified the restored executable against the 06:59:52 STATUS-fixed backup by hash. Cold start at 01:10:34 showed active VU1 and the watcher attached to PID 19460.
- Read-only samples of the firewall scene near and far show that both map24_02_firewall variants advance their world-object material clocks by 11 whole units over 22–23 frame-counter intervals in both positions. These clocks belong to class 0x4371B0 and are written by gated update 0x27EBA0. Two instances of each variant share the same PXMB but differ by 29 animation units. The 60 FPS material hook stores only one time history per PXMB. Drawing another instance in the same tick can overwrite that history and clear the half-step, so interpolation depends on which instances reach the draw routine. The close/far draw lists themselves were not traced.
- Changed both world-object material call sites to keep half-step history by object and PXMB. Duplicate draws at the same time on the same tick preserve the step. Histories with a gap do not extrapolate, and loading a state clears the transient history without changing the savestate format. A standalone test of the hook passed with the observed phase difference, reversed draw order and both draw paths. Started the Windows build at 01:22:17.
- First build exposed two shared-chunk arguments accidentally removed by the earlier timing rollback. Restored the pool parameter and forwarded it from the static generator. The rebuild linked and cold-started at 01:26:15. The VU1 watcher is attached.
- The owner confirmed the firewall animation is fixed at the affected position. Nearby gameplay windows in the run log held 59.99 FPS.
- At the owner's request, reverted the uncommitted VU1 generator and verifier changes to the tracked versions. Removed shared generated sources and dropped their generator arguments from both build entry points. The watcher rebuilt the 606 captured images and cold-started the rollback executable at 02:00:37.

## 2026-11-18 — native rigid mesh input

- Added a C++ decoder of the game model loader's rigid source index rows and attribute arrays. An existing EE RAM capture yielded 54 textured rigid parts and 7,134 vertices. Reconstructed legacy PXVB payloads matched byte for byte. The C++ geometry output matched the corresponding position, normal, UV and primitive ranges. The test compiled with clang-cl /W4 /WX and also exercised the other supported rigid layouts with synthetic data. No runtime build or cold start was performed in this step because the decoder has no runtime caller yet.
- Added direct decoding of packed PXGB normal meshes from relocated RAM. Repeated the byte comparison on all 54 parts with /O2 /fp:fast /arch:AVX2, including the bounds tests for truncated source part headers. The draw trace through the decompile shows that skipping only the PXVB call would leave a preceding MSCAL queued. The renderer still needs a consumer for the decoded mesh, so this step was verified in the standalone comparison.
- Added the load mapping from relocated PXGB node to compiled part address and material slot. Shared attributes are decoded once per node. Verified all 54 associations and the corresponding mesh bytes against compiled addresses independently located through their legacy PXVB references. No executable was linked in this step.
- Added the runtime receiver bridge at the node compiler's 0x19DAC0 call. The original attributes are still available when the receiver is called. Checked the generated JAL through the overridable runtime table and compiled the bridge with clang-cl against the current runtime headers. The 54-part replay still passes. The bridge needs a Vulkan receiver before it is installed, so there was no new runtime build or cold run.
- Disassembled the base rigid-lit MPG at 0x358770 and wrote the Vulkan vertex shader for its matrix, light, UV, and fog inputs. Built SPIR-V with the pinned DXC and checked the 304-byte draw-data stride and interpolation decorations. No runtime draw or image comparison has been made for this shader yet.
- Added opaque MODULATE shading and the native RHI triangle-list adapter. Ran both shader stages in a headless Vulkan color/depth pass with a captured PXGB mesh (24 source vertices, 12 triangles) and a controlled test material. Readback matched all 1,305 covered pixels and confirmed the second, farther draw was occluded. The game executable was not linked for this test and game textures, live state and frame parity remain to be tested.
- Added packed vertex color and alpha decoding and the shader 40 vertex color path. Replayed 323 matched parts (56,768 vertices) against byte-exact PXVB references and verified both shader modes in offscreen Vulkan with controlled materials. Added the base lit uniform reader and exercised it with real EE dump values. The game executable has not been linked for these changes.
- Added an EE-side draw receiver for textured rigid shader 0/40 with flags zero. It copies matrix and constants by packet context, then forwards the compiled part and uniform block at the resolved material's draw site. Compiled against runtime headers. A standalone dispatch test passed copying from temporary data, context isolation, shader filtering and reset. No game run was performed because installation still needs a Vulkan receiver and queue binding.
- Extracted the hardware draw into the reusable RHI pass. Verified mesh upload, color readback at 1,305 covered pixels and depth rejection for both shader modes on the RTX 4070 Ti SUPER. The test still uses controlled render state. Identified source image and palette records in the live texture table, including separate sampled and uploaded formats. No game EXE was linked.
- Decoded the source image and palette from EE memory and uploaded RGBA directly to Vulkan. Verified all indices of the captured 128x128 PSMT4 font texture against its source palette and both rigid modes at 1,305 covered pixels with controlled transforms. The captured PSMT8 icon with CT32 upload decoded to 64x64. No pixel comparison was made for that conversion.
- Tracked TEX0_1 bindings from the engine texture table in the rigid draw receiver. The standalone test covers context isolation, passing the resolved record, replacement by a register-only binder and reset. Compiled the bridge against runtime and IOP headers. The Vulkan validation layer is absent on this PC. No game EXE was linked or cold-started in this step.
- Added the main-loop frame-end callback at 0x1A2360 before legacy DMA synchronization. The standalone hook test verifies the caller gate and that resuming inside the guest function does not submit twice. Draw callbacks now receive the EE memory span for synchronous texture snapshots. The bridge compiles against current runtime headers. No game executable was linked in this step.
- Connected loaded rigid parts, draw records, texture snapshots and fence-retained resources in the Vulkan frame renderer. Offscreen replay on the RTX 4070 Ti SUPER verified both shader paths at 1,305 expected pixels each, depth rejection, continued rendering after mesh replacement and mutation of the source texture, and an empty second submission. The replay uses controlled render state. This frame renderer is not yet registered in the game executable, so no cold start was performed for this change.
- Traced viewport construction in 0x1ABCE0 and added full-scene viewport extraction from the draw projection. Verified 684x416 using a real EE capture, synthetic 512x416, and rejection of a shifted rectangle. The controlled Vulkan readback still passes for both shader modes. The game EXE was not linked.
- Submitted the rigid pass directly into `gsn::OutputFrame` with the presenter ready semaphore. Readback verified 1,305 expected shaded pixels and depth rejection for both paths, and Acquire returned valid image, view, wait and signal handles. The test did not submit on the window queue. `rhi::Device` exposes one active producer command list, so the game hooks cannot submit on the same device concurrently with Native GS. No game EXE was linked or cold-started.
- Added a staged runtime patch to publish a ready GPU frame directly to the window loop. The handoff carries dimensions, scale and aspect, and wakes the presenter on new frames. Application and reverse checks passed on the staged source, and `ps2_runtime.cpp` compiled with the runtime build flags. The patch is not installed and the game EXE was not linked or cold-started.
- Connected the engine hooks to the optional native scene preview. At the main frame end it submits opaque rigid draws to a free Vulkan output image and publishes it to the window. It declines Native GS to keep command-list ownership exclusive, supports basic non-mip TEX1 filtering and uses full camera scissor, clamp-to-edge and no fog. Compiled the preview with clang-cl /W4 /WX and compiled the staged runtime with runner flags. The sources have not been staged into the production build or linked. No cold-start check yet.
- Linked the experimental runner in a separate workspace directory. Rebuilt the two affected unity objects locally, excluding standalone test mains and duplicate hook implementations. The runtime patch keeps the existing class layout. The restricted launch produced empty logs and no visible process in that session. In the user desktop session, the normal launcher declined the start because the regular GeoFortress runner was already open (PID 15348). No verified cold start of the preview yet.
- Cold-started preview PID 20068 through `run_current.bat` at 06:34:56 after owner closure. paraLLEl-GS initialized as the legacy path and the runtime registered the scene preview override. During gameplay a read-only sample of the published frame confirmed a non-null GPU image with 512x416 dimensions, 4:3 aspect and 1x scale. The symbol map came from an otherwise byte-identical relink outside the live EXE. Full-image parity was not checked.
- Replayed the 64x64 converted PSMT8 texture using the legacy GS address tables. The first standalone comparison had not initialized those tables. After initialization, all 4,096 decoded pixels matched the old address path with the same palette. No production texture code changed.
- Identified engine scene fog color setter 0x199480 and confirmed register 0x3D and RGB packing. Verified the existing Vulkan shader's RGB fog arithmetic on 1,305 pixels with a controlled constant fog factor and color. Per-draw fog enable and game-frame parity still need tracing. No production change or cold start was needed for the test.
- Disassembled both rigid programs and found the kick of their material PRMODE setup at VU1 0x1F8. The guest draw receiver now uses bit 0x20 from the validated packet and RGB from 0x199480. The hook test verifies the captured enable and packed color, and the Vulkan fog and prelit tests still pass. This assumes the rigid draws use PRMODE attributes as their topology-only geometry tag indicates. Live GS register and image parity were not checked. The running preview was not relinked.
- Parsed a stored GIF capture (generated/ctl_blockers/gif.bin). All 3,850 Path 1 topology-only triangle tags with register list 0x412 occur under PRMODECONT.AC=0. Of these, 3,746 have PRMODE 0x78, ALPHA 0x8000000044 and TEST 0x5000D. This confirms that the fog flag comes from PRMODE in this capture and shows source-alpha blend and alpha-test requirements for the prevalent material. The new preview EXE linked in generated/native_presentation_fog. No cold start of this revision while PID 20068 remains open.
- Added TEST_1 tracking for packed A+D submissions at 0x12F9F0 and Vulkan alpha comparison for AFAIL=KEEP. The hook forwards the captured 0x5000D alpha fields. The GPU test used a rejected nearer triangle at the reference threshold and verified that the farther triangle could still write all 1,305 pixels. Fog and prelit tests also passed. This path does not cover other TEST register writers, non-KEEP failure behavior or blending.
- Linked the alpha-test revision and staged its SPIR-V in generated/native_presentation_alpha. No cold start of this revision.
- Added Vulkan fixed-function blending for the prevalent ALPHA 0x44 equation, selected from PRMODE.ABE and packed ALPHA_1 submissions. Dual-source output supplies As/128 for RGB and writes the original source alpha to the target. The test's first mesh blended some pixels twice because it overlaps itself at equal depth. A single-triangle overlap test verified exact RGBA at all 2,102 covered pixels with As=64, and the alpha-test, fog and prelit regressions passed. The preview clamps As/128 at 1.0 and does not support other equations or hardware without dual-source blending in this mode. Rounding can differ from GS integer arithmetic away from the controlled values.
- Linked the blend revision with all three SPIR-V files in generated/native_presentation_blend. A cold start and game-frame comparison are pending.
- Cold-started the blend revision as PID 19356 at 06:56:12 and captured the user-entered scene. `present.json` reported the legacy presentation path and the read-only runtime sample showed the preview had no targets and stale ALPHA 0x54. The same session's GIF capture has 8,819 textured fogged topology tags with ALPHA 0x44. Found the frame draw-state restore at 0x198D70, which submits via 0x12F9D0. Added tracking for the referenced register block and passed a 0x54-to-0x44 restore regression.
- Linked and cold-started the corrected runtime as PID 19076. The fortress capture in generated/native_presentation_state/present_source.png reports gpu=true at 512x416. The direct image contains the textured rigid architecture. The earlier legacy image shows characters, HUD, effects and a different camera position, so it is a qualitative coverage comparison only. Do not use the image pair for pixel parity. Skinned draws and scene/UI passes remain to be ported.
- Added PXGB geometry and weights for textured normal meshes with one, two or four influences. The initial two-weight check isolated the coefficient: the EE builders use float bits 0x37800080, rather than 2^-16. With the actual coefficient all 119 successfully decoded parts (43,565 vertices) matched the vertex payload in captured PXVB packets: four one-influence, 114 two-influence, one four-influence. Other raw candidates did not pass source decoding. This step does not bind bone poses or draw the resulting meshes. No game build was linked or cold-started.
- Owner set the goal: remove the GS / VU1 / VIF1 / GIF path. Wrote the gap map (notes/engine_draw_map.md, "Removing the GS / VU1 / VIF1 / GIF path"): only rigid shader 0 / 40 parts are native today, so the legacy path stays until every producer row is native and image-checked. Next: skinned parts (row 2). No build or run in this step.
- Reviewed the uncommitted native draw prototype: mesh/texture decoders and engine hooks are kept; the separate Vulkan preview is not the base (own device, paraLLEl only, 1x, per-draw texture decode/upload, synchronous fence wait on the EE thread, host-draw queue patch unused and not in build.bat). Disassembled rigid lit program 0x358770 and its clipper at VU 0x2000 (tools/vu1recomp/vudis.py); findings in notes/engine_draw_map.md. No build or run.
- Static VU1 program inventory: 206 programs + stub + resident clipper, all from ELF tables (tools/vu1recomp/vu1_programs.py; notes/engine_draw_map.md). No build or run.
- Graphics hardware scan (VU0 micro unused, VIF0 init only, IPU via movie HLE except CRI DMA stop/restart) and VU1 program options table (rigid/skin 1/2/4, int format, lit/prelit, UV gen, 2-pass, clip, shell/offset/normal lines); tools/vu1recomp/vu1_families.py. No build or run.
- Generated the GPU vertex functions and CPU program table for all 205 VU1 programs (tools/vu1recomp/vu1_to_hlsl.py -> generated/sfexa_native_vu1.hlsli, sfexa_native_vu1_gen.h). Wrote the engine draw-list recorder and verifier (overrides/sfexa_native_list.cpp, PS2X_NATIVE_VERIFY=1): it records the engine's DMA list calls, expands each batch with the generated functions and compares against the packets VU1 kicks (VU1Interpreter::s_kickObserver, patches/sfexa-native-verify.patch).
- Build accident: running build.bat without the .sfexa-applied.patch mark reset C:\sfexa\PS2Recomp to eb8688b and failed applying the committed chain (sfexa-perf-overlay.patch context in sfexa_vk_present.h, changed by sfexa-native-ee.patch). Fixed the context line in sfexa-perf-overlay.patch, added sfexa-native-presentation.patch, sfexa-host-draw-queue.patch and sfexa-native-verify.patch to build.bat, restored the tree from the chain (verified file for file against a clean worktree apply) and wrote the mark. The 03:18 runner exe was untouched.

## 2026-11-18 — verifier tooling, quiet test runs
- PS2X_WINDOW_QUIET=1 (patches/sfexa-test-quiet.patch, exported by tools/windows/export_quiet_patch.py): window starts minimized and not focusable; ee_test.ps1 sets it. Test runs start from slot 1 with -LoadSlot 1.
- PS2X_NATIVE_VERIFY_DUMP=<file>: the list of frame 600 plus the next 4096 VU1 kicks; tools/vu1recomp/native_list_dump.py prints its VIF trace (--program, --kicks).
- build_blockers_local.cmd starts run_current.bat at the end: build with --no-run. Standalone test sources (main()) are excluded from the runner copy (/XF in build.bat and build_blockers_local.cmd); the copies left in the runner dir went to C:\sfexa\trash\runner_tests_20261118.
- Dump analysis: list batches and VU1 kicks line up 1:1 (NLOOP = header count, or fewer for the culling programs). The verifier's 5% match rate came from its FIFO drifting out of step with VU1 (first compared setup was the next program's), not from the data. Added a resync on setup kicks and a culled-subset compare.
- Verifier fixes (overrides/sfexa_native_list.cpp): resync on setup kicks; culled-subset compare; near compare (same sign, at most 32 integer steps: VU1 FMAC rounding vs IEEE in floats, one step in fixed XYZ); clipper lookahead (a batch sent whole to the clipper kicks nothing of its own: skip up to 15 expected packets of the same bind when a later one fits); VIF1 ROW seeded from the live register (no list sets it).
- Result, slot 1, 30 s, 1196 frames: expected 8.19M, kicked 8.23M; matched 440k, culled 1.37M, near 6.36M, mismatched 169 (all in the first frames after the state load; 0 from frame 596 to 1196), clipped 6029, unexpected 56.5k (clipper output). The generated program model reproduces VU1 output for every program in this scene.

## 2026-11-18 — native draw path (PS2X_NATIVE_DRAW=1): executor, fixes, gates
- Verify additions: ADC rule h0 (multiplier C*(-1)^(i+1), C = row 0x1FA.z) matched 99.998% on 0x3A4CA0 / 0x3A5F70 / 0x3A5010; hypotheses h1-h3 wrong. Host vertex functions vs the group functions: 0 real differences, ~14% ulp-level "near" (float operation order).
- Draw executor (overrides/sfexa_native_list.cpp, Mode::Draw): the engine's kicked list is translated on the EE thread (generated program model + clip/ADC), the frame goes to the Native GS through enqueueHostDraw; the engine kick runs with flags|1 (bookkeeping and buffer swap, no DMA). VU1, VIF1 and the D1 DMA do not run (vif1ms 0, vu1calls 0).
- Bug fixed: every kicked list opens with a CALL of its own body; walking it ran the body twice and then into tags of older frames (garbage BITBLTBUF/TRXREG, "transfer of 6307065 pixels truncated", dir=1 readbacks, 11 fps, GS fence 704 ms/s). CALLs into [first tag of the sub, sub+4 at kick) are now skipped (report "calls N (body M)").
- Clip planes are now read per batch from rows 0x1FA/0x1FB/0x2DA (the list uploads them): slot 1, 35 s: 11.66M batches at near 1 far 1e7 wScale 1, default planes only for the first frame (2 batches).
- PS2X_WINDOW_QUIET=2 (sfexa-test-quiet.patch): hidden + not focusable at creation, moved to -32000,-32000, then shown: frames are presented, so shot.req works in unattended runs. ee_test.ps1 -ShotAt "20,30" saves C:/sfexa/shot_<Tag>_<s>.png.
- Perf gate, slot 1, 35 s: old path game5 59.99, missed 0, vif1ms ~1455/5 s; native draw game5 59.99, missed 0, vif1ms 0, vu1calls 0; vifErrors / nonPacked / badTag / truncated transfers 0. eeframes 180 -> 120 (sceGsSyncPath is no longer waited on in the kick).
- Picture gate, slot 1 at 20 s and 30 s (shot_qold_* vs shot_qndraw2_*): HUD bar and minimap identical (max diff 1-3); the rest differs only where the scene animates (the old path differs from itself between 20 s and 30 s by a similar amount, 1.8% in the cliff crop).
- Still on the old chain (open, stated plainly): DIRECT / texture data goes through the Native GS GIF front end (ProcessGIFWithViewport path 2); GS privileged registers and vsync; IPU (CRI DMA); VIF0 init. Slow batches (a vertex outside the guard band, CPU clip): 17.8%.
- Direction corrected by the owner: the GS-packet producer above is not the native renderer; the renderer takes typed draws on the RHI with host targets/textures, no GIF/GS register/GS memory emulation.
- Measured the native draw path cost: EE thread 3.75 ms/frame avg (max 5.9) for translate + submit (old path: VIF1+VU1 4.85 ms/frame on its own thread); Native GS GIF front end 3.7 ms/frame either way.
- Survey + hardware trap build (overrides/sfexa_native_survey.h; runtime: g_sfexaHwObserver in PS2Runtime::Load*/Store*). Slot 1, 1200 frames: findings in notes/engine_draw_map.md ("Survey for the native renderer"). Survey parser first lost its place between PATH2 chunks (IMAGE tag in one chunk, data in the next); made stateful.
- ee_test.ps1 -ShotAt "20,30" (string; -File cannot pass int[]); C:\sfexa\qbuild.cmd = override sync + ninja ps2EntryRunner (no launch).

## 2026-11-19 — engine textures: GS lookups out of the builder, movie frames typed

- Removed from sfexa_engine_builder.h: texture-table scan by GS base (scanRecords), records by tbp / palettes by cbp, image-from-uploads by tbp (imageSource), the miss RAM scan. The old TEX0 path now serves render targets only. Cold run tex4: per-frame states record 173.5k / explicit 3.75k / untyped 3.57k, record misses 9, texture misses 253 (all tbp 0x2720); build 1.79 ms, renderer 2.22 ms, 0 missed vsync; picture same as tex1 (the journal text with missing glyphs is the same in tex1, not a regression).
- Trap run rt1 (hooks on 0x1A7C90, 0x1A7E00, 0x1A2580, 0x1A24E0, 0x19C8B0, 0x28A100; findings in functions.md): the 0x2720 miss is the intro movie frame; the untyped TEX0 is the display copy; the menu snapshot samples the main target.
- Movie frames typed: hooks 0x1B1C70 (frame upload: pixels kept by slot, columns rearranged into rows) and 0x26BB90 (movie draw: its explicit bind samples the slot). Run mov2: texture misses 0 (was 253), movies: 81 uploads, 253 states; build 1.82 ms, renderer 2.36 ms (uploads 127 MB incl. the movie frames), 0 missed vsync. The intro movie shows (shot 11 / 13 s; before it was a missed texture). Hub picture unchanged.
- Still GS-model in the builder: render-target identity by FRAME base (knownTargets_), T8H target palettes from IMAGE uploads by cbp (1537 uses), uploads_ / TEXA, GIF parser and register state, DISPFB.

## 2026-11-19 — GS emulation out of the engine path (targets, state, primitives)
- tgt2: Display target + swap copy (0x1A1880 packet as a typed sprite Main -> Display), glow buffer on the depth base. Target misses 0; picture as the emulation path; 0 missed vsync.
- src1 (PS2X_ENGINE_SOURCES survey): remaining register users were parts/batches PRIM, setup PRMODE, the screen block, nine effect producers, the movie line strip, upload chains.
- st1 (stage A): state only from the engine's state calls; leftover words TEXFLUSH / BITBLT / boot. Shots as tgt2; build 1.55 ms, renderer 2.36 ms.
- stB (stage B, primitives typed): journal panel and boss HP bar missing — the screen block has four writers, only 0x1A8780 was typed. Added 0x1A86E0 / 0x1A8730 / 0x1A87D0.
- stB2: journal 0.00% differing pixels vs st1, HUD same; build 1.48 ms, renderer 2.28 ms; untyped blocks 3 (boot).
- stE (stage E: gif()/reg()/packed()/survey/diagnostics removed; screen rows decoded as XYZF2): shots vs mov2 (emulation baseline) same apart from animation / movie timing; journal 0.00% vs st1; build 1.46 ms avg (15.2 max), renderer 2.42 ms avg (7.7 max), 0 missed vsync; program state packets 0, untyped blocks 3, record misses 9 (as before).

## 2026-11-19 — engine renderer: 16:9, AF, live scale, MSAA, alpha mask, in-place target reads
- sd9 (16:9, scale 8): boss framing, HUD, glow and side columns match n169 (Native GS); title white 16:9; movies 4:3; 0 missed.
- af1 (AF16): 0 missed; mipmapped states 0; boss shots match n169.
- ms1 (scale 2 + MSAA 4, PS2X_TEST_SCALE_AT=2000:8): "[engine] scale 2 -> 8, msaa 1"; title clean at MSAA 4; 0 missed.
- ab1 (alpha bits 7F applied, in-place target reads, scale 8): target copies 1537 (af1: 27868), in-place reads 10160,
  dest-alpha copies 17664; renderer CPU 1.47 ms avg (af1 3.49); journal vs sd9 0.01 mean diff; 0 missed.
- e6 / n6 (scale 6, 16:9, AF16): both 0 missed; journal diff 4-5 (sd9 vs n169 was 5.4).
- g8e / g8n (scale 8, PS2X_GSN_GPUTIME=1): boss GPU 8.1 ms per frame engine vs 13.5 ms per present Native GS; engine
  max 18.6 ms in one frame (no missed vsync); 0 missed both.
- nr8 (Native GS regression, scale 8): journal vs n169 1.0-1.2 mean diff, 0 missed.
- e43 / n43b (4:3): same content; ee_test's PS2X_ORIGINAL_43=0 leaves Native GS at the square-pixel 1.23 ratio,
  the menu's 4:3 sets PS2X_ORIGINAL_43=1 = 4:3 as the engine path. Note: ps2EntryRunner.settings.ini (PS2X_ASPECT=16:9)
  overrides PS2X_SIDE_EXPANSION=0 for runs of that exe; use another exe name for 4:3 runs.
- patches/sfexa-engine-renderer.patch re-exported (adds ps2_host_menu.h); patches 1-16 on eb8688b reproduce the tree.

## 2026-11-19 — engine renderer regression closed, EE frame pacing, CPU path
- GPU at scale 8 (PS2X_GSN_GPUTIME=1, boss field): g8e baseline 8.08 / 8.09 ms; after the GS-removal work 8.97 ms
  (g8p 8.21 / 8.23, g8t0 8.17 / 8.15 on the way). Table image pre-pass, no blend for alpha-only draws, fills as
  clears: g8f 7.94 / 7.91, g8g (final, TMPEXP removed) 7.95 / 7.98 ms. Tap stacks in the table draw measured no gain
  (8.21 vs 8.17) and were removed.
- pc1 / pc2 (scale 2, shots 11..60): static shots 24 / 32 identical to ab1-era baselines; field shots differ like run
  to run (animation); shot 13 is a different movie frame (movie phase vs wall clock moves between runs). Texture /
  palette / target misses 0, missed vsync 0. nr9 (Native GS, scale 8) vs nr8: same level of difference, 0 missed.
- [60fps:cross] (frames whose EE work ends after the next VBlank post: repeat + skip): cr1-cr3 / q runs showed 2-5
  per 30 s in the field, each with ~9-12 ms in which the EE thread neither ran nor waited in a counted wait.
  EE stack sampler (overrides/sfexa_ee_sampler.cpp, PS2X_EE_SAMPLER=1): the late frame's EE thread sat in
  fflush -> NtWriteFile, i.e. a periodic report ([ee:waits] every 2 s, 30 s summaries) blocked on the log file.
  High-QoS / above-normal priority for the EE thread changed nothing (q1/q0 A/B) and was dropped.
- Logs through a pipe (overrides/sfexa_host_log.cpp, main.cpp drains before std::_Exit; PS2X_SYNC_LOG=1 = old):
  quiet machine lg1/lg0/lg1b all 0 field crossings; under disk write load (scratch fsync writer) sync ds0 / ds0b
  +5 / +5 crossings beyond the boot and scene-change ones, async ds1 / ds1b +0 / +0.
- EE profile (PS2X_EE_SAMPLER=2, [ee:profile] every 20 s): engine frame build ~16% of the EE thread, of which ~3% was
  std::vector<Corner> growth + heap: every frame list now starts reserved at the last frame's size + 1/8. fdump.req
  was opened every frame on the EE thread: polled every 30th frame. Field after both: EE thread 13.6 Mcyc per
  frame (was 15.1), engine build 2.07 ms (was 2.63), idle ~67% of the EE thread. (A first version of the fdump poll
  dumped 32 MB of RAM per frame - pf3 / pf4 at ~28 fps - caught and fixed before pf5.)
- Non-render emulation on the EE thread in the field: scheduler checkpoints + EE cycle accounting ~2% (~0.15 ms per
  frame), IRQ dispatch 0.2-0.4%, SIF / IOP RPC below 0.1%. Left structurally: EE timers and time slices on the EE
  cycle clock, the IOP kernel layer under the recompiled sound IRX (sdrdrv, SNDF, CRI) with SIF DMA / RPC, CDVD
  through the IOP, CRI movie stream through DMA ch.4.
- Patches: sfexa-engine-renderer.patch refreshed (engine.hlsl / engine_mesh.hlsl / rhi / renderer / NativeGs.cmake /
  engine_frame.h), new sfexa-host-io.patch (main.cpp drain, EeScheduler pacing counter) as PATCH17 in build.bat;
  pinned commit + patches 1-17 reproduce the tree (round trip in a temporary worktree).

## 2026-11-20: renderer emulation leftovers removed; Native GS front end deleted

Texture binds, targets and image conversion of the engine path:
- Sampling arguments come from the engine calls (0x1A7B70 s3 / s0 / s2 at the 0x12FA70 call, 0x1A7C90 args + [sp],
  0x1A7E00 args; functions.md); texture alpha follows 0x1A9C10's rule (24-bit colour = no alpha), shadow pass
  bilinear. The bind entry carries BindArgs + descriptor value, no sampler words.
- Stored image forms moved to overrides/sfexa_asset_image.h (SfexaAsset): format codes, colour conversion, palette
  entry order, index images kept as 32-bit pixels -> one byte per index (unpackIndices, at upload time; the record
  capture stores plain rows). The builder's decode reads plain rows only.
- Targets: TargetInfo {key, size, alpha} by producer: the environment's draw / display buffers by identity, node
  buffers from 0x28A100 (desc, node, width, format), the glow passes' buffer (0x28ACE0 / 0x28B760 hooks). No frame
  buffer words are decoded (no base / width / format / mask fields).
- Diagnostics tb1 / tb2 (bind args vs the sampler words the game also wrote) found three mismatches, fixed: texture
  alpha rule, even row units of 8 / 4-bit images, shadow bilinear. Width mismatches = the 9 old record misses
  (entries 0x931000.., also in pr1). Mip levels 0, palette offset 0 in title + field: dropped.
- tb4 (no diagnostics, scale 2): misses 0 (texture, palette, conversion, target), target sets 9274, sampled 3527,
  shadow 1545; shots 11 / 13 / 32 identical to pr1, 24 max diff 12; field shots as run-to-run variance.

Native GS front end removed (gs_native_backend.cpp, 8.6k lines, and its draw / hwdepth / msaa / transfer / scanout /
target / texcache / glow shaders):
- ps2_runtime.cpp: any PS2X_GS_BACKEND but "parallel" / "cpu" = the engine renderer (NoGSBackend on the GS front end,
  0 [engine:gs-leak]); "parallel" = paraLLEl-GS backup. Host menu Renderer: engine / paraLLEl-GS (an old "native" in
  the settings file reads as engine); PS2X_GSN_TARGETS forcing gone. Perf overlay: Engine / paraLLEl-GS / Software.
- overrides/sfexa_native_list.cpp: the engine draw path starts whenever the engine renderer is the backend (no longer
  needs PS2X_NATIVE_DRAW=1 / PS2X_GS_BACKEND=engine); PS2X_NATIVE_DRAW=1 with paraLLEl-GS runs the survey.
- gs_workload_replay: the native comparison (--native, --native-only, --compare-every, --tolerance, --budget,
  --probe-record, --trace-pixel, --native-dump) removed; a paraLLEl-GS replay tool now. Builds.
- tools/windows/run_native.bat deleted; record_gs.bat records on paraLLEl-GS; package-release.ps1 default ini and
  C:\sfexa\ee_test.ps1 use engine.
- ng1 (default backend, no PS2X_NATIVE_DRAW, scale 2): engine on, 0 gs-leak, misses as tb4; shots 24 / 32 identical
  to pr1, 11 / 13 are other intro-movie frames (movie phase; tb3 had the same), field 40-60 animation variance.
- pg1 (PS2X_GS_BACKEND=parallel, PS2X_NATIVE_DRAW=0): paraLLEl-GS starts, title and field pictures correct.
- GPU at scale 8 (PS2X_GSN_GPUTIME=1, same pad script): ng2 field 7.51-7.57 ms per frame, max 14.4; ngb (the build
  before these changes, ps2EntryRunner_diag.exe) 7.93-7.97 ms, max 15.3. (st2's 6.1 ms had no mesh draws, shadow
  or node targets: not comparable.)
- Patches: new sfexa-engine-only.patch (PATCH18: these PS2Recomp edits plus the earlier engine renderer edits of this
  session; deletions included). Pinned commit + patches 1-18 reproduce the tree (round trip in a temporary
  worktree, files staged by build.bat excluded).
- Still on the engine path, not rendering: the GS front end object with the GS thread (privileged registers, vsync,
  FINISH) - part of the non-render emulation task.

## 2026-11-20: non-render emulation removed (timers, display registers, GS thread, movie DMA / IPU, boot init)

Census (PS2X_EMU_CENSUS=1: io / syscall / irq / iop from boot, guest-hw / stub from 2 s; overrides/sfexa_emu_census.cpp)
before / after, same pad script, 85 s cold runs at scale 2:
- tm1 (EE clock timers: frame meter, libkernel T2 system time / alarms as scheduler deadlines, CRI T1 clock;
  frame start without PMODE / DISPFB / DISPLAY / EXTWRITE; engine path without the GS thread, presentation latch and
  CSR toggle): timers 0 missing; io 22 entries, no T0 / T1 / T2 / GS privileged registers; irq only DMAC 5 (SIF0,
  ~208/s) and INTC 2 / 3 (VBlank, 61.5/s), INTC 11 (TIMER2) gone. 0 missed, vsync 60.
- vb1 (CRI vibuf ring native, movie HLE reads the ring blocks; no ch.3 / ch.4 / IPU / D_ENABLE): movie 84 pictures
  before the 14 s press, 0 NoData calls (as ng1); io 10 entries, all boot one-shots.
- bh1 (sceDmaReset, VU0 / VIF0 reset and the graphics init without registers): io 0 entries from boot, guest-hw 0,
  iop-hw 0. 0 missed (dwm 1201 / 1201). Shots vs ng1: 24 max diff 0, 32 max 1; 11 / 13 other intro-movie frames
  (timing, the picture is right), 60 field animation variance, as in every run since ng1.
What still runs is the kernel / library HLE layer, function level: EE syscalls (semaphores, threads, interrupt
handler registration), the guest's own VBlank / SIF0 handlers delivered by the scheduler, SIF RPC stubs, and the
IOP kernel imports under the recompiled IRX (intrman, thbase, sifman, libsd ...). No hardware register is read or
written by guest or runtime on the engine path.
Patches: sfexa-no-emulation.patch (PATCH19: GameDeadline scheduler API, engine-output gating of the GS thread /
latch / CSR, census observers); pinned commit + patches 1-19 reproduce the tree (round trip 0 differences).

## 2026-11-20: render optimisation at 8x (field scene, 5472x4096 target)
- Measured per pass and per draw (PS2X_GSN_GPUTIME=2/3). The heavy draws are post-effect composites: draw #213 and
  #199 are 4 textured, full-screen rectangles each, with an op-add blend, an alpha test and no depth. The other heavy
  ones are full-screen alpha-blend rectangles.
- Dual-source blending (src One / dst Src1Alpha on every blend) ran at half rate. Fixed factors for target factor
  one / zero, plus the target factor in output 0's alpha for draws that write no alpha, took the frame from 7.59 to
  6.21 ms GPU (−18%).
- Rectangle sets in one pass (EngineSumPS). The first version used per-pixel dynamic flag branches and was ALU
  bound. A diagnostic split gave an output-only floor of 0.33 ms for #213, 0.81 ms with no texture and 1.31 ms in
  full. Rows in a storage buffer instead of varyings made it worse (1.52 ms). Specialising per draw flags
  (constant 1, one pipeline per flags value) with an unrolled loop brought it to 1.06 ms (#213) and 0.84 ms (#199).
  Frame A/B at GPUTIME=1: 6.13 ms with sets against 6.29 ms without.
- Final: 6.04 ms GPU per frame at 8x, against the 7.59 ms baseline (−20%). SUMCHECK on #199 differs by at most
  2/255 (143k of 22.4M pixels; mean 85.232 vs 85.230). At scale 2 the max is 1.
- Picture gate at scale 2: shot 32 matches ng1 within 1. Shot 24 differs only in the menu's animated highlight
  line (1.6k pixels), and earlier runs (ec1) differ from ng1 the same way. The field shots with sets on and off
  match apart from animation.
- PS2Recomp edits: patches/sfexa-render-opt.patch (PATCH20, round trip 0 differences). The diagnostic SUMMODE knob
  was removed before export.

## 2026-11-21 — Engine FPS counter
- The HUD and run:fps sampled the inactive GS distinct-frame counter on the default Engine path. Use the existing host presentation frame counter for Engine and keep the GS counter for other backends. Fix carried in PATCH20.
- Incremental clang build passed. Cold run manual_20261121_003140 reported game=59.50 and game5=58.79 in the first window. No state loaded.

## 2026-11-21 — HUD and menu sprites
- Cold-loaded the normal memory-card save at Fortress Control Room. Engine baseline screenshot shows the four numeric fields absent from the circular menu while the labels and G/M icons are present. The untyped block count grows by four per frame with the menu open. Matched six single-block numeric producers to the existing typed screen-row layout and registered their block-end return addresses.
- Incremental compile passed. The first link hit a lingering diagnostic process after its window closed. After ending that process, link passed and the new runner cold-started. Equipment attributes are visible. Circular menu verification and battle HUD checks are tracked separately.
- Owner verified both gold and mithril values in the new Engine build. Inventory capture shows separators with both adjoining counts missing. Added paired-number record handling for 0x2B8120 (0x2B8220 return). The reported plus symbols still need a matched reference. Fortress Menu capture shows the central Flight Mode silhouette visible; the missing geometry report needs the affected view.
- Traced the enemy-gauge path from 0x1D2740 to the border and fill producers. Both return addresses were missing from the Engine screen-producer table. Registered them with the same typed sprite layout as the menu digits.
- Clang unity object containing the enemy-gauge and paired-count edits compiled successfully. Link waits for the open runner. Compared archived Engine and paraLLEl-GS field screenshots: the thin dark lines beside the quick slots exist in both captures, so that comparison does not identify the reported HUD bands.
- An isolated C++ harness exercised the production paired-number helper across 1089 length combinations, checking both digit spans and rejection of short and long records without appending partial output. All assertions passed.
- After the owner closed run 004150, its windowless process still held the EXE. Stopped that process, linked the gauge and paired-digit build successfully, and cold-launched PID 2296 through run_current.bat.
- Captured the linked build in the circular menu. Gold 32710097 and mithril 495489 are visible alongside level 106 and next-level 3750 (generated/hud_check/engine-menu-fixed.png).
- Linked build capture inventory-linked.png shows 22/50, 8/8 and 9/9 in previously empty paired counts. Owner still reports an inventory defect. The plus glyphs remain visible. Registered two additional inventory sprite producers for the modifier and equipped-item badges. These registrations are staged in source and have not reached the running EXE.
- Corrected four format classifications from the first numeric pass: 0x2B82A0 and 0x2B8350 emit a prefix and a number, while 0x2B8570 and 0x2B8640 emit a number and a suffix. Previously the second header was decoded as vertex data. All four now share the two-record decoder already verified for paired counts.
- Battle capture on run 005246 shows the projected enemy health gauge with a visible border and green fill, beside damage number 222 (generated/hud_check/engine-enemy-health-fixed.png). The linked build also shows both currency totals and paired inventory counts.

## 2026-11-21 — HUD sampling and inventory
- Added field HUD and enemy gauge draw scopes. Their typed pixel-texture sprites request nearest min/mag sampling. Keep individual HUD sprite rectangles distinct so the existing renderer can apply its atlas edge bounds to each rectangle. This targets atlas bleed and needs live image comparison.
- Linked and cold-started the new runner (PID 10968). The equipment capture shows complete modifiers +8 / +6 / +7 / +5, modifier dots, and equipped-item badges. The formerly isolated plus is now paired with its value.
- Owner confirmed the black sprite bands are gone in the point-sampling build. Current Fortress Menu capture shows two central prongs and green outlines, with missing body reported by the owner (generated/hud_check/fortress-runtime.png). This rendering defect needs a matched reference.
- Owner confirmed portraits look right and reported remaining filtering on circular-menu icons. Extended the point-sampled scope to 0x23D410, with metadata stored in existing screen-entry flags. Clang object compiled. The character equipment page was also reported to have a missing background behind the preview; that requires a reference capture.
- Circular-menu point sampling linked and cold-started as PID 7948. Owner verified icon sharpness and reported filtering in Options. Captured Options before broadening the point-sampled UI scope from 0x23D410 to the in-game menu dispatcher 0x23B190. The scope changes typed pixel sprite sampling only.
- The broader point-sampled in-game menu build linked and cold-started as PID 20996.
- Captured the owner's R2 map with filtered icons and compass. Both are submitted through the map draw dispatcher 0x2BFA40. Added it to the point-sampled screen UI scopes. Retained the existing mesh and render-target sample policies.
- R2 map build compiled, linked, and cold-started. Live Crimson Palace map captured with the compass and marker labels (generated/hud_check/map-point.png).
- Owner verified R2 map icon and compass filtering fixed. Captured the reported Equipment character preview in Engine with Cyrille over the dimmed field and no panel behind her (generated/hud_check/character-current.png). Reference run pending.
- Reference attempt 012643 was overridden by the Engine value in the saved ini. Copied the same runner into an isolated diagnostic directory and set paraLLEl-GS in its private ini. Run 012830 is confirmed paraLLEl-GS, but the slot 1 loaded during the session has 0 GS VRAM bytes, while paraLLEl-GS requires 8388608. The GS section was rejected, invalidating its grey field as reference. Cold boot followed by the normal memory-card Load is required for the comparison.
- Captured a valid paraLLEl-GS Equipment frame after normal Load in Fortress Control Room. Cyrille appears against the blurred field. Both backends show underline and shadow, with the current Engine draw appearing harder than the reference. Restored the requested texture sampling on the decorative 0x2B6070 row producer, keeping glyph and icon point sampling. Previous Engine capture is in Crimson Palace, so the background requires a same-location repeat.

## 2026-11-21 — Savestates across renderers
- Each state now carries renderer-independent sections. "engine-records" holds the plain texture rows. "engine-uploads" holds every captured record upload as the engine sent it: format, size and bytes. "engine-vu1" holds the VU1 program packets the engine bound and its constant rows. paraLLEl-GS and the software GS capture the same uploads (hooks 8/9/45/46/47 call the engine's function afterwards), so their states load on the engine renderer.
- Engine state on paraLLEl-GS: the GS section is empty, so the uploads of the records resident now are sent to the blocks the engine allocated (handle +0x14), oldest first. 369 uploads on the Fortress state. The VRAM of all 369 records then matched a cold paraLLEl-GS state, apart from the RGB bytes under the 8H (0x1B) records, which belong to the frame buffer.
- The room was still dark green with the textures in place. Cause: VU1 code and data were empty in the engine state, because the engine renderer runs no VU1. Draw programs are re-sent every frame, but the clipper image 0x35B1D0 (VU1 code 0x2000..0x3897) is sent once at init and was missing. The VU1 constant rows were missing as well.
- Fix: the engine renderer records the program packets bound at 0x12F4F0, last bound last (6 on the Fortress state, including the clipper), and saves s_vu.vu. A GS-memory renderer loading that state feeds the packets' MPG blocks through VIF1, writes the rows to VU1 data, and sets VIF1 ROW / COL to the engine's 0x12EC20 values. Loading on paraLLEl-GS and saving 8 s later gives VU1 code identical to a cold paraLLEl-GS state. Only data rows 0x130..0x139 differ: an XGKICK output buffer the programs write themselves.
- Engine renderer loading a paraLLEl-GS state takes s_vu.vu from the state's VU1 data memory.
- Cold states (pad script 10=start;14=start;18=start;26=cross;30=cross;34=cross, save at 45 s): slot 5 from the engine renderer, slot 6 from paraLLEl-GS. All four loads were tested: engine and paraLLEl-GS, each loading slot 5 and slot 6. Fortress Control Room is complete each time (shots shot_x5{ee,ep,pe,pp}_10.png). Engine-renderer shots are identical across builds; paraLLEl-GS shots vary run to run.
- States made before this build have no "engine-vu1" section. An old engine-made state loads on paraLLEl-GS without the clipper (empty room), so remake it.
- Working folder cleanup: 36.6 GB freed (stale gs_streams, labs, runner backups, MSVC build dir). backup_runner.ps1 keeps the newest 2 runner backups (-Keep).

## 2026-11-21 — Screen producers from the game's code
- Owner reports: no dark panel behind the gold pickup text, no Yes / No glyphs in the memory card load dialog, no "." / "%" in item and skill descriptions. The engine renderer read only the screen producers listed by hand; any other producer's block was dropped silently.
- Added an always-on log line per distinct unread block producer ("[engine:untyped]", once each). Gold panel: block end 0x2A8C4C (0x2A8900), Yes / No: 0x2305D4 (0x230290). A sweep of the owner's slots 1..9 found 0x2ABEC0 (0x2ABCA0) as well.
- Universal fix: tools/screen_producers.py reads every 0x12EB60 call site in SLUS_215.67 and derives each producer's primitive type, rows per vertex and record count from the header constants in its own code (and in the helpers it calls, three levels deep). Output: overrides/sfexa_screen_producers.h. 30 own-row producers. The other 279 block ends are VU1 batches (197), typed screen records through 0x1A8540 / 0x1A8580 (78) or the engine's own register blocks (4). All 21 hand entries are reproduced, including the five two-record number producers.
- The runtime now keys the generated table by the block end's return address. Blocks of more than one record are split by each record's count word, as before for the paired numbers. The hand tables (kScreenProducers, kTwoNumberRecordEnds) are gone. 0x2B6228 keeps filtered sampling.
- Check: all owner slots (1, 2, 3, 5, 6, 7, 9) show 0 unread blocks. Slot 1 shows the gold panel under 4700 G. The equipment description shows "351 % / x1.3" and "784 %" (shot_menu2_12.png). Slots 5 and 6 are old states (2026-11-15, before the cross-renderer sections): their HUD textures are grey after load, unrelated to this change.

## 2026-11-21 — Engine frame pacing
- Owner: RTSS 120 fps, game 60, frametime jitters. Run 060457 (240 Hz, frame grid 4 refreshes = 16.67 ms): host=120 presents/s, game 60. The host loop woke on the engine frame publish and also on every guest VBlank (sfexaNotifyVBlank from the EE scheduler, predicate vsyncTick != presentedTick), presenting the shown picture again between two frames. The `lock` of [run:pace] was stale on the engine path (g_sfexaLatchDoneNs comes from the GS latch, which is off).
- Fix 1: with g_sfexaEngineOutput the wait predicate ignores the GS latch / VBlank tick; publishHostDrawFrame stamps g_sfexaLatchDoneNs (lock = publish phase). Test pace1 (slot 1 copy, visible window): host 60.0, but flip intervals (present_wait watcher) 12-13 ms ~20%, 16-17 ms ~60%, 20-22 ms ~20%.
- Cause: the engine publishes right after its GPU submit; GPU-ready time varies over more than one 4.17 ms refresh, so FIFO puts frames on neighbouring refreshes.
- Fix 2: PresentationFrame::waitGpu (the engine's frame fence; VkFenceImpl::signaled made atomic). The host loop (PaceEngineFrame) waits for it, keeps the last 240 ready phases on the frame grid, targets the first refresh >= median-relative 98th percentile + 1.5 ms, and sleeps until 0.3 ms after the refresh before the target. Target moves later after 8 frames, earlier after 240. Late frames present at once. First version took the target from the first frame and sat half a frame off (297/300 late); now chosen from the distribution.
- Test pace3: [present:pace] target refresh 1 of 4, 298-300 of 300 held (avg 1.6 ms), 0-1 late, GPU wait avg 3.3 ms; [present:vk] intervals only 15..18 ms; [run:pace] 299-300 of 300 in <=18.5. present->screen 4.4 ms (from release). Latency publish->screen about 9.3 ms vs 6.8 before.
- Slots 2 / 3 (pace8 / pace9): intervals 15..18 ms. Slot 2 target refresh 3, frames ready inside the margin and presented at once, still on target; slot 3 target refresh 0, all held (avg 1.9 ms). The [present:pace] counter "late" renamed "at once" (it counts margin frames too).
- Seen: owner run 060457 did not exit after the window closed ("[run] exiting loop" printed, process alive, no window); killed with taskkill. Next task after this one.
- Pacer fix: a 15 s run (close10) sat on a target taken from the load-in frames: 256-280 of 300 presented at once, 12 / 21 ms intervals back. The move rule needed 240 frames in a row choosing the same other refresh, and the choice flickered at a refresh boundary. Now: 99th percentile; move at once when 2 of the last 60 frames were late, else after 240 frames choosing any other refresh; a target within half a refresh counts as the same one (the measured period drifts ~0.1 us). Runs p4a..p4e (slots 7, 7, 8, 9, 7) and p5 (40 s): after the first window all intervals 15..19 ms bar 1-2 per 300; 0-2 late per 300.

## 2026-11-21 — Exit hang
- Owner run 060457: after the window closed, "[run] exiting loop" was the last line and the process stayed alive with no window until killed. main.cpp after run(): flush, sfexaHostLogDrain(), std::_Exit.
- Close tests (close_test.ps1 = ee_test.ps1 that sends WM_CLOSE): the process ended 5 s after the close each time. With stamped steps ([exit] ... at ms) the whole shutdown took 37 ms, then the process stayed alive. tools/windows/dump_runner_threads.cpp (new, external stack dump) showed the main thread in sfexaHostLogDrain -> PeekNamedPipe -> ZwFsControlFile, and both log writer threads in ReadFile on the same pipe read handles. Synchronous I/O on one file object is serialized: PeekNamedPipe waits for the pending ReadFile, which returns only when a thread prints. Periodic reports (every ~5 s) released it; with none due, the process never ended.
- Fix (overrides/sfexa_host_log.cpp): the drain points fd 1 / 2 back at their original handles (closing the pipes' only write ends) and waits up to 2 s for each writer's end-of-pipe event. sfexaShutdownStep() stamps the exit steps and starts a 20 s watchdog (in-process stack dump "[exit:hang]", then TerminateProcess). sfexaHostExit() replaces std::_Exit with TerminateProcess after the drain. PS2Recomp side: patches/sfexa-exit.patch (main.cpp, ps2_runtime.cpp stamps).
- Check: close7..9, close10, p4a..p4e, p5: the process ends within 1 s of the close; "[exit] process end at 35-72 ms"; logs complete.

## 2026-11-21 — Local Windows release refresh (f0c9ebf)
- Refreshed releases/ProjectGeoFortress-Win in place from a clean package-release.ps1 staging build: runner (SHA-256 equal to the clang build with PATCH21/22), launcher, DiscInstaller.dll, release.json, all current patches in source/patches. The owner's settings ini, data, saves and launcher logs kept; its PS2X_GS_BACKEND=native (removed backend, already read as the engine renderer) written as engine. Stale runtime/gsn_pipelines.txt and three old source copies moved out. SHA256SUMS.txt: 185 entries, all verified; launcher --check exit 0.
- New ProjectGeoFortress-Win.zip from the clean package (186 entries, default settings, no data/saves; all entries read back) and its .sha256. No playable portable cold run in this refresh.
- Cleanup to C:/sfexa/trash/geofortress_release_f0c9ebf (workspace/MANIFEST.txt): 583 files, 267 MB of test logs, screenshots, texture dumps and old build logs from the C:/sfexa root, and the two intermediate runner backups; the old ZIP and the staging folder are there too.

## 2026-11-21 — Screen sampling: texel-for-pixel rule replaces the address lists
- Removed the point-sampled UI scopes (0x2A7630, 0x1D2740, 0x23B190, 0x2BFA40), the filtered exception 0x2B6228 and the per-sprite HUD draw split (overrides/sfexa_native_list.cpp).
- New rule in overrides/sfexa_engine_builder.h, for sprites and triangles over Pixels art (movies and render targets excluded):
  - A primitive counts as texel-for-pixel when du/dx = dv/dy = +-1 and the cross terms are 0 (1/256 tolerance).
  - For a triangle, both corners need equal q.
  - u and v shift by 0.5 - frac(u(p)) - dudx*15/32, so every host sample at scale N lands in the GS texel.
  - Bilinear with centres within 1/16 becomes point sampling (the GS result). Bilinear off centre stays bilinear.
  - Primitives the game already draws with point sampling only get the shift.
  - Report line: [engine:texel], with an offsets histogram.
- A/B from slot 5 against the previous exe (ps2EntryRunner_ref), same pad scripts:
  - Field HUD, circular menu, Equipment (the 0x2B6070 underline), item selection, Save screen portraits and the large map (select, l2) show identical icons, text, portraits and compass. The only differences are animation.
  - Large-map background: the old 0x2BFA40 scope point-sampled the scaled field copy behind the map, which came out blocky. It is now bilinear, as the game requests.
  - Census:
    - Field: 20895 texel-for-pixel primitives, all requested as point sampling by the game.
    - Menu run: 2325 bilinear-on-centre primitives, all at offset 8/16, became point; 0 stayed off centre.
  - Options was not reached by script (the circular menu takes directions as a selection). It shares the 0x23B190 dispatcher path, and the census shows no bilinear texel-for-pixel primitive left filtered.
- Timing equal: wall 16.67 ms, 0 late swaps, engine build 0.6-2.3 ms in both. Draw and state counters are identical.
- Not run: a battle with an enemy gauge (no cold battle state).
- Slot 8 of C:/sfexa/ee_test_states (Ruins hall, made 2026-11-21 06:24) is not a usable test state: grey placeholders instead of textures in both builds. Test files moved to C:/sfexa/trash/texel_rule_ab.

## 2026-11-21 — Enemy gauges past the 4:3 middle in 16:9
- Cause: the 16:9 camera hook (0x1ABE00) widens the main camera to +0xB8 = 684, so 0x1ABF00 projects screen points over 0..684. Every screen draw is placed as a 4:3 draw (the renderer adds 86 columns), so screen elements anchored to a world point (enemy gauges 0x290520, charge gauges, damage numbers) landed 86 columns right of their object and were cut at the 4:3 edge.
- Fix (overrides/sfexa_side_camera.cpp): 0x1ABF00 hook subtracts 86 from x for the widened camera, so points come back in 4:3 coordinates (-86..598 over the widened view). Each caller is logged once ("[sfexa:side-camera] screen point of the widened camera for <ra>").
  - 0x28FB20 (gauge visibility) with 16:9: x bounds -86..598 instead of 0..512; the other codes unchanged.
  - 0x286D60 (object on-screen test, callers 0x286E50 / 0x2C5AC0 / 0x2C91E0): v0 recomputed with x bounds -r-86..598+r, so objects in the left side column are not culled.
  - 0x1B0040 (sound panning) takes a difference of two projections; the shift cancels.
- Fix (overrides/sfexa_native_list.cpp, sfexa_engine_builder.h): records written inside 0x1D2740 carry kWorldOverlay; the builder keeps them as separate draws (Overlay mode): 4:3 placement, scissor over the whole 684 target. Fixed HUD keeps the 4:3 cut. Report line gains "world overlay primitives into the sides N".
- A/B against ps2EntryRunner_ref (slots 5 and 2, field and Ruins village; square hold): pictures identical apart from animation, HUD clip unchanged. Callers seen: 0x286D90, 0x1B00F0, 0x1B0108.
- Not run: a scene with enemy gauges (no cold battle state; the road walk by script did not reach enemies). Overlay census 0 in all runs.

## 2026-11-21 — Full-screen effects in 16:9: one screen-layer rule
- Census first ([engine:side-edge], always on, unique signatures): in 16:9 frames these screen draws covered the 4:3 width but stayed in the 4:3 middle, cut at its edges: a full-screen picture 512x512 (area entry flash), an effect grid over a 128 target (6656 triangles, blend), a 256x256 band running across the screen (y 301..333), the loading-screen dim / blur. Fixed HUD never appeared in it.
- Rule (overrides/sfexa_engine_builder.h, sideExpand), replacing the per-rectangle row rule: a draw is a screen layer when its triangles together reach both 4:3 edges (within 8 px) and its scissor spans the 4:3 width. The whole draw stretches by 684 / 512, its texture following the slope (target textures read their side columns). Pictures (Pixels art) stretch only over a frame already 16:9, so boot art, the title and menus on black keep their scale. Draws inside a menu panel scissor (sweeps, panel fills) are not layers.
- Report lines: "[engine:side] frame N: screen layer stretched to 16:9: <kind> ..." (first of each kind), "screen layers stretched to 16:9: N (pictures over a 16:9 frame M)", "screen layers kept in the 4:3 middle across its width: N (K 16:9 frames)" (left: panel-scissored fills and sweeps, 4:3 art).
- A/B against the previous exe (cold boot to the Fortress hall, 21 shots 28..48 s; slot 5 with the circular menu, Equipment, Save, large map): loading screen seam gone (side columns 71 vs middle 37 before, 49 flat now); no seam at the 4:3 edges in any other shot of either build; HUD, menus and map identical apart from animation timing.
- Not run: the death screen itself (no state with the hero dying); it is covered by the same rule if its layers span the 4:3 width.

## 2026-11-21 — Charge gauge white again on the engine renderer: blend weight above 1
- Owner: the charge gauge (charged attack, held X) is plain white again. The 2026-11-14 fix lived in the native GS (deleted 2026-11-20); the engine renderer had the same hardware clamp.
- Cause: 0x1CC550 draws the gauge layers untextured with vertex alpha 0xFF and the blend Cs W + Cd (1 - W), W = As / 128 ~ 2. The engine does not clamp 1 - W; hardware clamps the target factor at 0 and gives Cs W, white.
- Fix (patches/sfexa-blend-overshoot.patch, PATCH23, engine_renderer.cpp / engine.hlsl / engine_frame.h): draws of that blend form whose weight can exceed 1 (vertex alpha over 128, texture alpha, constant over 1) are drawn as fixed-function passes: ordinary pass for pixels with W < 1 (only when the draw has both), subtract pass min(Cs W, 1) - Cd (W - 1), add pass max(Cs W - 1, 0) (colour only, no depth / mark writes). Overlapping pieces of one draw (quads / strips sharing edges) go in separate groups so each sees the ones before it finished. Excluded from one-pass rectangle sets.
- Check, slot 7 (dungeon, attack held from 5 s), shots at 7 / 8 s: previous exe = solid white bar; new = cyan glow with the dark rim where the scene behind is bright; paraLLEl-GS (black scene behind in this state) = white over black, cyan / dark red over the characters, the same rule. Earlier slot 7 run with square held was the potion, not a charge (0x1CC800 not called).
- Cost at 8x, field: GPU 2.27 -> 2.74 ms per frame. Slot 7: weight-above-1 draws 65 per frame (80 groups).
- Not run: Avalon Nova (next task) and the other characters' gauges.

## 2026-11-21 — Cyrille special-attack charge spheres
- Owner reproduced colourless spheres around the weapon on Engine. The existing charge-gauge correction covers a separate draw. The requested frame capture did not complete, so the sphere draw state is still unverified. No renderer changes.

## 2026-11-21 — 16:9 render-target effects
- Engine stretched full-width layers using each triangle's own texture slope. Warped triangles can have different slopes at a common edge, so the stretch assigned different UVs to shared vertices.
- The full-width path now uses the source target's logical width, the texture width and the destination width to add one screen-space UV correction. The original distortion offsets are retained.
- Compiled the Engine draw source and ran the real sideExpand with two warped triangles sharing an edge and a 128-pixel target bound as a 256-pixel texture. Shared UVs match and the resulting coverage is 684 pixels. No in-game A/B yet. The charge-sphere capture remains open.
- Incremental clang link passed. Cold-started through run_current.bat with Engine; the owner reproduced the charge and the frame was captured in generated/charge_color_capture/cyrille-charge-engine.png. The rings are flat grey while the core glow remains coloured. Frame 4200 draw-state log is from a menu frame and cannot identify the ring draw. The 6656-triangle 128x128 layer traversed the full-width rule at boot.

## 2026-11-21 — Weapon-charge ring texture
- Matched 240 four-vertex strips in the paraLLEl-GS charge capture (TEX0 0x2006CB4556405F10, PSM 0x24) to four 360-corner untextured draws in the Engine charge capture. The bound record is efc_chain01, with image/upload code 0x24 and a 16-entry palette. The core glow uses separate textured draws.
- Engine texture records now decode native PSMT4HL and PSMT4HH uploads through the ordinary packed 4-bit index path. The raw upload format stays available for GS state transfer. Fixture verified capture, replay, palette application and nibble order for formats 0x14, 0x24 and 0x2C. Incremental build and link passed.
- Paired Fortress Menu captures saved. Engine target stays 16:9. Visual verification of the newly built rings and moving post-effects remains open.
- Cold verification of the format-only build still showed grey rings. The frame log now identifies efc_chain01 as 32x32 four-bit, but record 0x89D390 has no captured upload and its source pointer is zero. The format fix is required and insufficient. The guest 0x1AA870 upload-and-release path clears the image pointer after freeing the IBUF; trace where the renderer misses the source.
- The boot trace confirmed the native PSMT4HL record enters recordUpload with valid EE source 0x008E1F00 and no prior GS handle. A subsequent slot-1 state load replaces the boot captures with the 631 records from the old state. run_current.bat now clears inherited PS2X_STATE_LOAD. A fresh control directory still logged a slot-1 load, so the startup variable alone does not explain the later request. Temporary tracing was removed from the staged next-build source.
- Verified after a cold Engine launch with ordinary memory-card Load and an isolated empty host-state directory. No state loaded, no efc_chain01 record misses. Gold textured rings are visible in generated/charge_color_capture/cyrille-charge-engine-fixed.png, matching the separate paraLLEl-GS reference in the same room. Engine output was 16:9. Older slot 1 remains incompatible with the corrected boot texture cache.
- Fortress Menu trace frame 4224 contains a 416-triangle full-width layer sampling a 256x256 art atlas. Previous wide-layer UV extrapolation could make individual tiles sample adjacent sprites. Full-width art now keeps its original UVs while its positions extend to 16:9. The source-target correction for framebuffer effects remains active. Fixture checks atlas UV retention and continuity across warped framebuffer triangles.
- Linked and cold-started the atlas revision in Engine 16:9. Owner confirmed the unwanted Fortress Menu symbols were corrected. Kept the in-game water comparison and current paraLLEl-GS shutdown verification open.
- Owner also confirmed the menu water effect is corrected in the Engine 16:9 build from 16f4ad8.

## 2026-11-21 — IOP shutdown on Windows
- Reproduced c0000005 after closing the current paraLLEl-GS build from gameplay. PDB section contribution and disassembly mapped RVA 0x35EC427 to the current-fiber TLS store in iop_native_fiber.cpp. The optimized entry loop kept the original Windows thread's TLS address across SwitchToFiber.
- Windows stores now go through an out-of-line TLS setter so a resumed fiber stores to the executing thread. The focused two-thread migration test fails with the original code (corrupts the source thread's current fiber) and passes with the fix. Incremental clang build and application of the patch's fiber file were verified.
- Cold paraLLEl-GS start, ordinary Load into gameplay and window close completed in 253 ms. No host fault and the process was gone. Logs: generated/charge_color_capture/current-parallel/run_manual_20261121_132044.err and run_manual_20261121_132551.err.

## 2026-11-22 — Engine dialog tail UV

- The live Toma dialog exposed the old black border artifact again. Engine copies the 0x1A8780 sprite record before the original dialog-tail hook runs. Both paths now use the same scoped UV correction for calls from 0x1DDEA0, in both orientations. The Engine correction changes only its copy. Build and live verification pending.
- Owner also reported visible seams in 2D portraits. No portrait rendering change was made.
- Incremental clang-cl build linked successfully. Cold start through run_current.bat reached memory card reads and frame output (run_manual_20261122_082406). Visual verification of the Toma dialog remains pending.

## 2026-11-22 — Dialog tail edge and portrait seams

- Owner confirmed the original black column is gone. A fresh live crop shows a small step where the tail joins the top border. Engine now uses the original UV slope on the 47 art columns and gives the last column a separate strip sampling column 82. Both mirrored and normal records share the same detection.
- The unscaled portrait crop shows a horizontal break across Toma's hair and a vertical break near his right shoulder. Engine's screen sampling can adjust UV phase per primitive in Builder::texelPerPixel. Compare adjacent tiles' XY and resolved ST/Q in this path against paraLLEl-GS before changing portrait sampling.
- Live check: owner reports the single-column split made the dialog border worse. Reverted the split in source and restored the earlier UV correction that removed the black line. The remaining border alignment is open.
- Rollback rebuilt and cold-started successfully. Captured the same Toma line at Engine 8x and 1x. At 8x, sampled opaque portrait and border regions match the earlier black-column fix pixel-for-pixel. At 1x, the switch left the background black while the dialog and portrait remained visible. Started an isolated paraLLEl-GS 1x reference run using the same executable and ordinary Load.
- Same Toma line captured in Engine 8x, Engine 1x and paraLLEl-GS 1x. The portrait joins and frame step are most visible in Engine 8x. In the reference GIF the portrait includes a grid of 64x64 axis-aligned sprites with 0.5..63.5 texel endpoints. The 63/64 slope falls outside Engine Builder::texelPerPixel tolerance 1/256. High-resolution samples can choose a neighbouring texel inside a native pixel. The top-border sprite and tail also have different vertical UV slopes, so shrinking or splitting the horizontal tail UV does not address this. Preserve reference-scale sample positions for a targeted UI-layer experiment before changing production rendering.
- Staged a scoped Engine test for the top border and tail from 0x1DDEA0. It keeps the corrected horizontal UV and emits one strip per native row using that row's original T. The captured coordinates give identical sample positions at 1x; at 8x the extra vertical samples now use the same T as their native row. Portrait rendering is unchanged.
- The native-row candidate linked and cold-started as run_manual_20261122_083727. Restored the original Engine 8x setting after the reference capture. Waiting for the owner to show the same Toma line.
- Live 8x capture: the blue top edge now stays at the same output row across both joins (y949, previously y948/y949). Owner reported the black rim thinner. Pixel readback confirmed the first frame row lost dark samples adjacent to the blue line. The follow-up keeps original continuous T interpolation in the first row of the 11-pixel frame pieces, and retains native-row sampling for the rest. Rebuild pending.
- Rim follow-up linked and cold-started (run_manual_20261122_084022). In the live Toma 8x capture, all ten sampled columns across both joins retain the same dark rim RGB (35,34,55) at y943 and the blue stripe at y949. Earlier builds lost the dark samples on the frame pieces or stepped the stripe between y948 and y949.
- Owner identified a fractional step at the top of the rim and a thin vertical line on a right-tail dialog. The live right-tail frame (Hey, you caught one!) was captured before the next build. Read the actual PSMT8 atlas from the paraLLEl-GS VRAM capture: at the straight rim edge the index sequence 92,223,255,25,190,32 begins at V=1. Both tail edge ranges repeat it beginning at V=37. Staged phase alignment of that row using the exact +36 texel offset and the straight rim slope, in both orientations. Live confirmation pending.
- Cold 8x right-tail phase build aligned the upper rim samples but left the dark vertical line. Owner reported the 1x rim regressed. Added a scale guard using the same menu request and startup precedence as the Engine renderer. At 1x the sprite follows the original path with the accepted tail UV fix. The 8x candidate clamps the two outer half-texel strips while preserving the interior UV slope. Object compile and link succeeded; cold 1x check pending.
- The scale-guard build reached the title screen at confirmed Engine 1x. No dialog was visible during the check. The portrait investigation model shows that a 64-pixel centred-endpoint tile can select different texels at high-scale sub-samples for either native sample convention tested; any future fix should reproduce the measured 1x origin, not assume a half-pixel offset.
- Offline harness ran the real Engine Builder::emit on the captured left-tail screen rectangle and its mirrored counterpart. At 1x both emit the original rectangle, at high scale the 47 rows are continuous, all U samples stay in the outer texel centres, and the shared rim endpoints match the atlas phase. Harness exit 0; live visual result remains pending.
- Owner reported the 1x line persisted and the lower rim looked wrong. Removed the experimental per-row rendering and scale-specific guard. Current candidate changes U filtering only for the recognized dialogue tail, at all scales, with unchanged vertical geometry and UV. Both orientations passed the Builder geometry fixture. Linked and cold-started; latest observed frame is the 1x opening movie, so dialog appearance is still unverified.
- Live Engine 8x right-tail check on Gadfort: the blue stripe across the former x1347 defect is uniform (B=191 across x1344..1350 at y949; earlier B dipped to 128). The top border still changes height at a tail join, and 1x has not been verified on this build.
- Current UV-only build captured the left tail on Toma at Engine 1x. No vertical black sample was visible at that join. Staged a continuous two-section V mapping confined to tail: reaches T=37 at the top border Y, then T=48.5 over 11 pixels, the same slope as the neighbouring border plus 36 texels. The main frame and lower rim use their original draws. Both tail orientations passed the updated geometry fixture.
- Tail-local V join build linked and cold-started. Live Gadfort right-tail frame at Engine 1x shows the full lower rim and no obvious dark vertical line through the blue stripe. The top dark rim still has a short interruption immediately left of the tail. Height/continuity is not accepted; 8x coverage remains to check.
- Decoded the join texels from the GS VRAM capture. The right-tail straight continuation matches the frame at U=36..38, then the palette indices start changing at U=39..42 as the diagonal begins. The latest 1x gap extends into this transition. The left-tail reference is insufficient to tell which part of the right-tail interruption is authored; need a matching right-tail paraLLEl-GS frame before changing the diagonal art.
- Control Gadfort right-tail GIF and VRAM captured in paraLLEl-GS. Decoded exact 512px-wide PSMCT32 target from VRAM. On native y277 the rim is RGB (34,34,55) for x270..277, including both sides of x273 join. In Engine 1x the corresponding output row goes from dark frame to near-background across the tail. Added a 1/256 texel inward V bias at the join to avoid rounding to the transparent previous texel. The straight frame, tail geometry, and lower rim are untouched by this follow-up.
- The final join-bias build linked, cold-started (run_manual_20261122_090952), and displayed a right-tail Gadfort dialog at Engine 1x. The offline geometry fixture passed. The session ended before matched visual checks across modes. No portrait-rendering change was made.

## 2026-11-22 — Black sides for centered full-screen art

- Owner reported that the Chapter 1 card covers the original 4:3 area while the wider world remains visible in both side columns. Engine now checks for complete opaque 4:3 screen coverage after the last world mesh, including cards assembled from full-width bands. Those draws stay in the center and presentation selects the centered source rectangle. The existing presentation path supplies black bars. Partial and translucent overlays and subsequent world draws do not trigger it. No chapter number, output resolution, or frame-rate dependency.
- Builder fixture passed with three bands covering a 512x416 viewport over widened geometry, and rejected missing bands, transparency, and a later world mesh. The actual chapter card and live modes still need verification.
- The live build incorrectly forced ordinary gameplay to 4:3. Reverted the full-screen coverage heuristic. The chapter-card side columns remain open.
- Rollback linked and cold-started through run_current.bat (run_manual_20261122_152900). Engine builder is back to the committed presentation logic. No chapter-card replacement was installed.

## 2026-11-28 — Centered 4:3 side bars for chapter cards and full-screen still art

- Traced SLUS_215.67 (`decomp/00202250.c`, `002015a0.c`, `00275930.c`, `00202cf0.c`) and table `0x42A8F0`: IDs 1..90 are `456x416` character portraits, ID 91 is `1x1`, and IDs 92..118 (27 entries) are `512x416` full-screen stills/chapter cards drawn as 56 `64x64` sprites (`0x1A8540(0x58)`, `ABE=1`, vertex alpha `0x80`). Because each tile is `64x64`, `sideExpand` kept them in the 4:3 middle while `filled` remained `true` from the widened world/snapshot drawn earlier in the frame, leaving the world visible in the side columns.
- Implemented `SfexaEngine::Builder::hasCenteredFullScreenArt` in `overrides/sfexa_engine_builder.h`: after the last widened world mesh on `kMainTarget`, tests a 16×13 grid over the 4:3 viewport for complete coverage by strictly `Texture::Kind::Pixels` triangles under full-screen scissor with opaque blend or standard src-alpha blend (`vtxA >= 0x7F` and sampled `tex.rgba` alpha `>= 254` at each cell center). Rejects `Texture::Kind::Target` post-effect copies (which caused the prior heuristic to force gameplay to 4:3), untextured fades/clears, translucent overlays, `456x416` portraits, partial reveals, and 2D backdrops behind 3D meshes. When full coverage holds, `sideExpand` keeps pixel draws in the 4:3 middle (no stretch) and forces `filled = false`, so presentation crops to `x=86, w=512, aspect=4/3` with black side bars across all resolution scales and frame-rate modes.
- Added `tools/windows/test_centered_art.cpp` covering 8 scenarios (56 `64x64` tiles with half-height bottom row, 4 `512x128` bands, 2 `256x416` halves, `Target` post-effect copy, translucent `Pixels` overlays, `456x416` portrait, 2D backdrop before wide mesh, partial vertical reveal): all 8 passed.
- Incremental build via `qbuild.cmd` succeeded (`ps2EntryRunner.exe`). Verified ordinary 16:9 field gameplay on `ee_test_states/slot5` stays 16:9. Added direct `0x2015A0` / `0x202CF0` hooks in `overrides/sfexa_native_list.cpp` and lowered `hasCenteredFullScreenArt` alpha threshold to 250; live run `run_manual_20261128_190850.err` confirmed Chapter 1 card (`eventStill id=92 rect=0,0 512x416`) switched cleanly to `4:3 middle` while portrait dialogs in `state 36` stayed `16:9`.

## 2026-11-28 — Compass letter / fractional 1:1 sprite edge stripes

- Owner reported thin dark/grey stripes next to the minimap compass letters (`N/S/E/W`). Traced `0x2BB640 -> 0x2BB590 -> 0x2A8800 -> 0x275BB0` (`0x4399D0` IDs 7..10): `16x16` point-sampled sprites (`linear=0`) at fractional rotating coordinates (`520.4, 397.8`, etc.) with `u0..u0+16`.
- `texelPerPixel` anchored the UV shift to `floor(v[0].x)`, shifting fractional-position sprites into the adjacent atlas texel (e.g. texel 58 on the right edge of `S`, a vertical stripe from the neighboring sprite).
- Updated `SfexaEngine::Builder::emit` in `overrides/sfexa_engine_builder.h` so point-sampled 1:1 sprites (`!linear && n == 2`) keep their UV span strictly inside `[floor(min)+1e-3, floor(min)+round(span)-1e-3]` on each axis.
- Built `ps2EntryRunner.exe` (`qbuild.cmd`) and verified visually on `ee_test_states/slot5` at both Engine 8x and 1x: the vertical stripe next to `S` and edge bleed on `N/S/E/W` are completely gone.
