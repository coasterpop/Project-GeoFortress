# Native hardware renderer — design checked against the N64Recomp model (2026-11-04)

Status: phase 1 (workload capture) implemented and validated on a whole cold-boot stream (2026-11-04); phase 2 renderer running in the replay tool (2026-11-04), comparison against paraLLEl-GS in progress (see Phase 2). The previous native_hw experiment was removed
at the owner's request (see STATUS.md, 2026-11-04 cleanup); this design starts clean.

## Reference model: N64Recomp + RT64

N64Recomp recompiles the CPU code only. Graphics go through RT64, a separate renderer:

| RT64 piece | What it does |
| --- | --- |
| Display-list interpreter (HLE of the RSP graphics microcode) | Reads GBI commands, does the vertex/matrix work itself, builds host draw calls. No LLE RDP runs next to it. |
| Workload queue | The game thread only records a frame workload; a separate render thread turns it into GPU commands. The game never waits on the GPU. |
| Framebuffer manager | Tracks guest framebuffers at native address/size, renders them at a host scale, resolves to guest RDRAM only when the CPU or a texture actually needs the bytes. |
| Texture cache | Hashes guest texture memory (TMEM) loads, uploads once, reuses; framebuffer-as-texture comes from the framebuffer manager, not RDRAM. |
| Own shaders | Color combiner/blender emulated in host shaders; resolution, aspect, MSAA, filtering are renderer settings. |
| Game patches | Widescreen/60 fps handled in recompiled game code or matrix hints, not in the rasterizer. |

## Mapping to Shining Force EXA on PS2Recomp

| RT64 | GeoFortress equivalent |
| --- | --- |
| GBI display list | GIF packets (PATH1 from VU1 XGKICK, PATH2/PATH3) reaching the GS. VU1 is already AOT-recompiled, so it plays the "RSP" role; its output has 12.4 sub-pixel XY and 24-bit Z, enough for high resolution without matrix-level input. |
| LLE RDP (not used by RT64) | paraLLEl-GS compute rasterizer. Kept as a selectable **alternative**, never run alongside the hardware path. |
| Workload queue | GS command ring already exists (single render stream, commit 35e9448). The renderer thread consumes it; the producer (VIF1/EE) only appends. |
| Framebuffer manager | Per (FBP, FBW, PSM) host color target + per ZBP depth target at native size x scale; valid-rect and dirty tracking; resolve to 4 MiB GS VRAM only on GS→EE transfer or on a texture read of a format the host target cannot alias. |
| Texture cache | Keyed by TBP0/TBW/PSM/CLUT hash with page-level invalidation from GS local writes; textures keep their asset resolution. |
| Combiner/blender shaders | GS TEX0 TFX/TCC, ALPHA (A-B)*C+D, ATE/AFAIL, DATE, PABE, FOG, depth test as host shader/fixed-function state. |
| Game patches | Already where they belong: 60 fps and widescreen live in overrides/recompiled code, not in the renderer. |

## What went wrong last time, and the rule that fixes it

| Failure (STATUS.md 2026-11-03/04) | Rule |
| --- | --- |
| Hardware path ran as a sidecar; paraLLEl compute still shaded every pass ("triple" work, 91–99 % GPU at 8x). | One renderer per session. Hardware path owns the frame; paraLLEl-GS only when selected. |
| Game slowed even at 1x: VIF1 4.3 s/5 s vs 2.4 s, DISPFB2 waits ~200 ms/s, alpha scans on the producer. | Producer does append only. No GPU waits, no scans, no barriers on the EE/VIF1 side. Display registers are latched into the workload, not read back. |
| CPU readback + GL re-upload per frame (72 MiB at 8x). | GPU-only present (Vulkan image to frontend through the staged interop, or a Vulkan swapchain). |
| Patchwork of fallbacks per unsupported state, discovered one by one. | Cover the full GS state set up front from the GS manual; an unsupported combination is logged loudly, not silently routed to compute. |
| Validation only on single captured frames. | Offline replay of whole recorded GIF streams, compared frame by frame to paraLLEl-GS at 1x (memory: gs-renderer-plan), then cold boot via run_current.bat. |

## Phases

1. **Workload capture boundary.** Define the frame workload record (GIF packets + privileged register latch + VRAM transfers) on the existing ring; record a few chapters' streams to disk for replay. No rendering change in the game.
2. **Standalone renderer, offline.** Vulkan draw-based renderer (project-owned code, no PCSX2 code) with framebuffer manager, texture cache, full GS pipeline state. Replay recorded streams; 1x must match paraLLEl-GS within a stated error budget on every recorded frame.
3. **Runtime switch** (owner, 2026-11-04: before scaling). `PS2X_GS_BACKEND=native` selects the renderer at
   startup, paraLLEl-GS stays the default and the fallback. Cold-boot tests at 1x, FPS and GPU load against the
   pre-native baseline (hash 536C9BD9...); then GPU-only present and a live switch at a frame boundary.
4. **Scale, aspect, AF, MSAA** as renderer settings; native-grid UI rule (sprite/HUD passes stay at 1x grid)
   defined generally, not per scene. Host render targets and a texture cache on top of the VRAM buffer.
5. Later, only if needed: VU1-level hints (matrices) for features GS-level data cannot give.

## API decision: raw Vulkan 1.3 (volk + VMA), not Granite

- RT64 runs on its own thin RHI over the native API, independent of any LLE emulator. Granite is
  paraLLEl-GS's internal layer, vendored at a fixed version and not meant for outside users.
- Last attempt hit Granite limits: dualSrcBlend needed a vendor context patch; the external-instance
  path reported only Vulkan 1.1 and dropped modern features.
- The GS state space is large. Dynamic rendering plus extended dynamic state (depth test/write,
  color write mask, blend equation where supported) keeps the pipeline count small; that needs
  direct control of device features.
- Software and Hardware never run at the same time, so the renderer owns its own VkDevice.
  Presentation goes through external memory (the staged GL interop works with any VkDevice).
- Cost: own command/descriptor/sync layer (~2–3k lines). Debug builds run with validation and
  synchronization validation layers on.

## Backends: thin RHI from day one; Vulkan, then D3D12, then D3D11

- Like RT64 (one renderer over Vulkan/D3D12/Metal), the renderer talks to a small project-owned RHI:
  device, buffers/images, pipelines, command lists, barriers, external-memory export for present.
  Renderer logic (framebuffer manager, texture cache, GS state translation) never sees API types.
- D3D11 is in scope for old systems (owner, 2026-11-04): GPUs with D3D11 but no usable Vulkan or
  D3D12 on Windows (NVIDIA Fermi, AMD TeraScale, Intel Haswell and older). The game is CPU-bound,
  so these GPUs are enough at 1x.
- RHI rules that keep D3D11 possible without hurting Vulkan:
  - slot-based binding (fixed per-draw tables), no bindless/descriptor indexing in the core path;
  - explicit barriers in the RHI; the D3D11 backend implements them as no-ops;
  - core pipeline uses only D3D11.0-level features (dual-source blend, D24S8/D16, MRT, compute 5.0).
- Shaders: one HLSL source kept within Shader Model 5.0 for the core path. FXC → DXBC for D3D11,
  DXC → DXIL for D3D12 and SPIR-V for Vulkan. Optional extras (wave ops, ROV/fragment interlock for
  exact blending) are capability-gated; D3D11 uses the copy-based fallback, with lower blending
  accuracy reported in the settings menu.
- Order: Vulkan until the Hardware path is accepted in-game, then D3D12, then D3D11. Each new
  backend must match Vulkan output on the replay corpus.

## Phase 1 — workload capture (implemented 2026-11-04)

Boundary: the `GSRasterBackend` interface, i.e. exactly what a raw-command renderer (paraLLEl-GS now, the
native renderer later) consumes, in consumption order. Producers (EE/VIF1) are untouched; the GS command
ring (`GS::processGIFPacket` queue → GS thread) is unchanged.

| Piece | File (PS2Recomp tree) |
| --- | --- |
| Record format (header-only) | `ps2xRuntime/include/runtime/gs/gs_workload.h` (`gwl::`) |
| Recorder (decorator around the backend, writer thread) | `ps2xRuntime/src/lib/gs/gs_workload_recorder.cpp` |
| Hook | `GS::setRasterBackend` wraps the backend when `PS2X_GS_RECORD=<folder>` is set |
| Offline replay through paraLLEl-GS | `ps2xRuntime/src/tools/gs_workload_replay.cpp`, target `gs_workload_replay` (not built with the runner) |
| Cold-boot launcher | `tools/windows/record_gs.bat` (sets `PS2X_GS_RECORD=generated\gs_streams`, calls `run_current.bat`) |

Records (`gwl::Rec`): Initialize (initial 4 MiB GS memory), Reset, Gif (path 1..3 + optional per-packet
viewport provenance + raw qwords), Register (raw A+D/privileged alias writes), UploadImage, Flush,
TextureFlush, Sync(reason), Present (latch number, guest vsyncTick, host ns, PMODE, SMODE1/2, SYNCV,
DISPFB1/2, DISPLAY1/2, BGCOLOR, field — the values the backend scanned out after the frontend's latch
policy), PresentResult (live frame size + 64-bit pixel hash), WriteVram, ClearFramebuffer (+live result),
LocalToHost (requested size + bytes the live run returned), StateIo (savestate: stream ends being
replayable), End / Dropped. The file header carries the run's `PS2X_*` environment (side expansion and
scanout policy change what the backend draws).

Cost rules: off by default (no wrapper at all). When on, the GS thread copies each call into a 4 MiB chunk
and hashes the presented pixels once per latch; a writer thread does all disk I/O. If the writer falls
1 GiB behind the GS thread, recording stops with a Dropped record instead of stalling the game.

Validation: `gs_workload_replay` replays a stream through the same paraLLEl-GS backend code and compares
every latch's pixel hash with the live one (also local→host bytes and clear results). Exact match on every
latch proves the record is complete; it is then the reference for phase 2 (`--dump` writes PNG frames,
`--index` writes `<stream>.idx` = (latch, file offset) pairs for random access). Keyframes for starting a
replay mid-stream are to be produced offline by the replay tool, never by the live recorder.

Storage: the file is one zstd stream (`gs_YYYYMMDD_HHMMSS.gwl.zst`; zstd 1.5.6 via `cmake/Zstd.cmake`, LDM,
window 2^27, level 1 or `PS2X_GS_RECORD_LEVEL`, flushed once per latch so a killed run stays decodable).
Measured: 51.8 GB raw → 7.6 GB (ratio 6.8) for ~26k latches, i.e. roughly 1 GB per minute of play.
`--pack` recompresses a plain stream offline. Runtime changes ship as `patches/sfexa-gs-workload.patch`
(regenerated by `tools/windows/export_gs_workload_patch.py`, applied by `build.bat` after sfexa-runtime.patch).

Validation result (2026-11-04): whole compressed stream, 26342 latches (opening, menus, field hub), replay
matched 26342/26342 pixel hashes, 0 local→host and 0 clear mismatches, 195 latches/s (~3x real time).
Test streams are deleted after validation (multi-GB); record a fresh corpus with `record_gs.bat` when needed.

## Phase 2 — standalone renderer (written and run 2026-11-04)

Files (PS2Recomp tree, `ps2xRuntime/`): `cmake/NativeGs.cmake` (pins Vulkan-Headers and volk at
vulkan-sdk-1.3.296.0, VMA v3.2.1; shader build; library `gs_native`), `src/lib/gs/native/rhi.h` +
`rhi_vulkan.cpp` (thin RHI), `gs_native_backend.{h,cpp}` (`CreateNativeGSBackend`, a `GSRasterBackend`
taking raw GIF/register input like paraLLEl), `shaders/{common.hlsli,draw.hlsl,transfer.hlsl,scanout.hlsl}`.
The replay tool links it when the library exists (`PS2X_GS_NATIVE=1`); the runner does not use it yet.

Architecture, a deliberate change from the attachment-based plan above (decided while writing phase 2):
- GS local memory is one 4 MiB storage buffer, the only copy. Draws use dynamic rendering with no
  attachments (viewport 2048x2048, vertices shifted +0.5 so the GS integer sample point is the Vulkan pixel
  centre). The fragment shader runs the whole GS pixel pipeline on that buffer: texture fetch with the GS
  swizzle (tables generated on the CPU from `GSMem`, so both agree by construction), CLUT, TFX, fog, alpha /
  destination-alpha / depth tests, blend, dither, COLCLAMP, FBA, masks, 16/24/32-bit formats.
  Why: bit-exact GS semantics at 1x (formats, masks, PSM aliasing, feedback) without a framebuffer manager
  or texture cache, so the 1x comparison against paraLLEl tests GS semantics, not cache heuristics. Host
  render targets, scaling and a texture cache are phase 3 and sit on top of this as an accelerator.
- Ordering: fragment shader interlock (ROV, `PS2X_GSN_NO_ROV=1` disables) orders fragments per pixel in
  primitive order across draws. Without it the CPU splits primitives whose rectangles overlap with barriers.
  16-bit formats write through atomics on an aliased binding.
- Hazards: pages (8 KiB) written since the last barrier are tracked; a primitive whose texture pages
  (FST: its UV rectangle; otherwise the whole texture and its mips) intersect them gets a barrier first.
  Feedback draws therefore get one barrier per primitive that reads its own output.
- Transfers, CLUT loads (paraLLEl's CLD 0-5 semantics, CSM1/CSM2, CSA, CT32 halves; a slot ring), clears,
  VRAM pokes and the CRTC scanout are compute dispatches on the same queue. Host->local data is staged
  per 96-bit boundary so every PSM starts on a whole pixel. Local->host waits for the GPU at TRXDIR.
- Front end: GIF PACKED/REGLIST/IMAGE, PRE, Q reset per tag, ADC, XYZ3/XYZF3, all 7 primitive kicks,
  PRMODECONT, flat shading from the last vertex, sprite z/colour/fog from v1, TEX2, SIGNAL/FINISH/LABEL
  into CSR/SIGLBLID exactly like the paraLLEl backend, GSTransferSnapshot semantics copied from it.

Comparison: `gs_workload_replay <stream> --native [--compare-every N] [--tolerance D] [--budget F]
[--native-dump <dir>]` feeds every record to both backends and, at each compared latch, diffs the displayed
DISPFB rects (pixels with any channel off by more than D) and the whole 4 MiB memory. A latch passes when
the differing fraction is within F; the first 64 failing latches get native/paraLLEl/diff PNGs. The error
budget was set from the first corpus run (target was tolerance 0, budget 0; the accepted budget and the
causes of every accepted difference are listed below).

DXC (2026-11-04): the Windows SDK `dxc.exe` has no SPIR-V code generation (the configure probe then
leaves the renderer out). The owner approved the official release: DirectXShaderCompiler v1.9.2609
(`dxc_2026_09_29.zip`, SHA256 ad31b1fc8443175d204f77a611fdb3ef2ec42759bdc2f1167368de24a4a7e7f1), unpacked to
`C:\sfexa\tools\dxc-v1.9.2609`, configure with `-DPS2X_DXC=C:/sfexa/tools/dxc-v1.9.2609/bin/x64/dxc.exe`.
All ten shaders compile.

First runs (2026-11-04), bugs found and fixed:
- One volk per process. paraLLEl-GS brings Granite's volk (header 352); a second pinned copy (296) linked
  as one and corrupted Granite's tables (crash in paraLLEl device creation). gs_native now uses Granite's
  volk and Vulkan headers when Granite is in the build, and never calls volkLoadDevice (its globals are
  shared): the instance-level loads are loader trampolines that serve every device.
- Compute pipelines were created without their layout (driver crash in vkCreateComputePipelines).
- Interlock: DXC's RasterizerOrdered* types emit a begin/end interlock pair around each access, but
  SPIR-V allows one pair per invocation; the pixel pipeline now runs inside one hand-placed pair
  (vk::ext_instruction OpBegin/EndInvocationInterlockEXT, execution mode PixelInterlockOrderedEXT).
- VRAM must be `globallycoherent` in the draw shader: without the Coherent decoration a fragment can read
  its pixel from a stale per-SM cache line even though the interlock ordered it after the previous write
  (seen as nondeterministic runs: RGB restored from stale data by an alpha-only masked draw).
- Feedback primitives (texture pages overlap their own output pages) sample a copy of their texture pages
  taken right before them (`texSnap`), so neighbouring fragments of one primitive cannot see each other.
- Bilinear filtering rounds halves up, matching the hardware sampler paraLLEl-GS uses (round-to-even left
  1.7% of the first text screen one step off).
After these the renderer is deterministic run to run (4 identical runs through latch 112).

Comparison fixes (2026-11-04, latches 0-1205):
- Side expansion: the stream was recorded with `PS2X_SIDE_EXPANSION=1`, so the paraLLEl replay rendered
  684-pixel-wide frames and every gameplay latch differed by 80-92%. With `--native` the replay now turns
  side expansion (and widescreen) off for the reference, so both render the same commands at 1x.
- AA1 was missing. The minimap crosshair is two AA1 lines (PRMODE AA1); paraLLEl draws AA1 lines as a band
  two pixels wide with coverage 128 - 128*|distance from the ideal line| replacing the source alpha. The
  native renderer now implements AA1 the same way: lines become a quad one pixel either side across the
  minor axis; triangles draw their box grown by one pixel, with the triangle's planes evaluated at the
  corners, and the fragment shader keeps inside pixels (coverage 128) and pixels outside exactly one edge by
  less than a pixel along that edge's major axis (feathered, at most 127). AA1 always blends; coverage
  replaces alpha when alpha is 128 or ABE is off; Z is written only at full coverage, never by AA1 lines.
  After this the crosshair matches byte for byte.
- UV soft floor margin 1/64 -> 1/256. The game ends each frame with a full-screen bilinear STQ blit at a
  half-texel offset; its exact texel coordinate falls 1/64 of a sixteenth short of a snap boundary every
  32 columns, so the old margin flipped those columns (vertical stripes in the diff).

Error budget (phase 2 acceptance): per channel tolerance 4, at most 0.5% of displayed pixels over it per
latch (`--tolerance 4 --budget 0.005`, now the replay's defaults). What remains is accepted with these causes:
- Interpolation precision: the hardware rasterizer interpolates S/T/Q, colour and Z in fp32 barycentrics,
  paraLLEl in its own fixed/float setup. Perspective-textured, bilinear 3D surfaces land on the other side
  of a 1/16-texel snap now and then (typically 1-2 steps; seen tracing a ground triangle strip), and the
  game's full-screen passes spread each such pixel to its neighbours. In gameplay this is ~9% of pixels at
  tolerance 0 and under 0.2% at tolerance 4.
- Depth ties: nearly coplanar triangles (character over ground) can flip which one wins a pixel when the
  interpolated Z differs by a step; a handful of pixels per frame, deltas up to ~90.
Latches 0-1205: 98 bit-exact, all 1205 within budget, worst 0.1657% (latch 1201), at tolerance 16 at most
14 pixels (0.0033%) in any latch.

`--trace-pixel L:bp:bw:psm:x:y` prints every record of latch L that changes one pixel in either renderer
(and with `--native-dump`, writes those records' payloads); with the GIF decoder it pins a difference to
one primitive in a single run.

Debug aids in the replay tool: a crash trap (gs_replay_trap.cpp: exception, current record, symbolized
stack; the tool links with debug info), raw memory dumps of both backends for the first 8 failing latches,
PNGs only when the difference changes, and `--probe-record N [--probe-range lo:hi]`, which stops after
record N, prints the differing bytes and writes both memories plus the record payload. Bisecting with it
finds the first divergent GIF packet in a few seconds per step.

Corpus (2026-11-04): `gs_20261104_152325.gwl.zst` (cold boot, 678,884,078 records, 127,845 latches,
18 StateIo records) replays through paraLLEl with `--continue-state`: 125,187 latches match the recorded
hashes, 2,658 do not, 0 local->host and 0 clear mismatches. The misses start right after StateIo records
(pairs 6765-6766, 53490-53491, 55615-55616, 75387-75388, then a long run from 81896): the replay cannot
reproduce what the live backend did at a savestate, and this stream predates the recorder's save flag
(arg 1 = save, written from now on), so save and load cannot be told apart. This does not affect the
native comparison, which diffs native against the paraLLEl replay of the same records, not against the
recorded hashes. The 33 GB corpus is deleted after the first native run.

### Full corpus result (2026-11-04)
Full corpus (127,845 latches, every 100th compared, 745 s): 1258 of 1279 within budget, 2 exact, worst latch
103600 at 0.831% (max delta 200). The 21 over-budget latches (7400, 29100, 47400, 51600, 53300, 54400, 54900,
56000, 59500, 61200, 61400, 62100, 63100, 65400, 68100, 77300, 97200, 100500, 103500, 103600, 117000) are all
battle scenes with the screen-tilt afterimage: each frame the game draws the scene buffer (bp 0) onto itself as
a full-screen strip with rotated STQ and alpha 79, so the corners sample outside the texture (diagonal wedges
in the diff) and every pixel difference is smeared on frame after frame. (The final scene-to-display blit is an
axis-aligned 512x416 sprite blended over the previous display, not rotated.)

The wedges are the reference's own artefact: the afterimage samples pages its own render pass writes, and
paraLLEl-GS's feedback texture caching (potential-feedback short-term textures, reused until a hazard ends the
render pass) depends on where its render passes end. Tracing showed paraLLEl's corner pixels change when only
the snapshot points (which flush it) change; flushed after every GIF record, paraLLEl draws exactly what the
native renderer draws there. The replay's `--ref-flush-from N` / `--ref-flush-latches a,b,...` flush the
reference after every record (from latch N, or in the 300 latches up to each listed latch); slow, a few latches
a second. Full corpus with flushing before the 21 latches: 1277 of 1279 within budget. Latches 7300-7400 with
flushing from 7100: all 101 within budget, worst 0.486% (was 0.81%), max delta 87 (was 156).

Left over: latches 103500 (0.502%) and 103600 (0.505%), unchanged with a 1000-latch flush window. Wedges gone;
what remains are scattered pixels on an additive flash, 1076 of 212,992 display pixels over tolerance, 739 of
them 5-8 steps, 79 over 16: the accepted interpolation-precision class, amplified by the afterimage. Phase 2
accepts them as is, budget unchanged (0.5%).

## Phase 3 — runtime switch (started 2026-11-04)

- `ps2_runtime.cpp`: `PS2X_GS_BACKEND=native` creates `CreateNativeGSBackend` in place of paraLLEl-GS (null,
  i.e. no suitable Vulkan device, falls back to paraLLEl-GS); `cpu` still selects the software GS.
  `cmake/ParallelGS.cmake` links `gs_native` into `ps2_runtime` (`PS2X_GS_NATIVE=1`) when DXC is available.
- `tools/windows/run_native.bat`: cold boot through run_current.bat with the native renderer, with the same
  16:9 side expansion and scanout settings as the paraLLEl-GS path (the first build turned side expansion off;
  the owner rejected that: the native path must give the same 16:9 picture and the same sharp output).
- Present runs the CRTC scanout compute and reads the image back to host memory (synchronously, no extra frame
  of latency); GPU-only present comes after the cold-boot test.
- Scanout policy, same as paraLLEl's Present: with `PS2X_CIRCUIT_SCANOUT=1` and an active
  `sfexaPcsx2Plan` (sfexa_pcsx2_scanout.h) the plan's PMODE/DISPFB/DISPLAY are used (circuit 2 alone); else the
  `anti_blur` rules (layer 0 when both circuits show the same buffer offset by under one display pixel, or one
  circuit by DBY/DY parity under alternative interlace sampling), ported as `antiBlur()`.
- 16:9 side expansion, faithful port of the paraLLEl-GS command policy (gs_interface.cpp drawing_kick_primitive /
  drawing_kick_append) using the same `sfexa_side_*.h` headers, so both renderers follow one set of rules:
  - Device memory is 8 MiB: the guest's 4 MiB (buffers based below block 16384 wrap there, as on the GS) plus
    private surfaces in the upper half: wide frame buffers at pages 512 and 655 (FBW 11, 704 px, game pixels at
    x+86), wide Z at page 798, snapshot (page 944) and light/glow (page 956) targets. FBP/ZBP are read as
    10-bit fields; `DrawState.texBase` adds the side-copy base offset to texture reads.
  - Each primitive is drawn at its guest place and mirrored to the wide surface (scissor widened, 4:3 blanking
    columns, snapshot/light remaps, boot art columns counted per present in a per-backend `sidesFilled`).
  - Present maps DISPFB pages 0/104 to 512/655 with FBW 11 and DW 684*MAG-1; the frame is 684x416 with aspect
    16/9.
  - Replay: when the stream was recorded with side expansion on, `--native` compares the presented frames
    (`compareFrames`, RGB delta, same budget) and forces `PS2X_PGS_READBACK_SYNC=1` so paraLLEl returns the
    same latch's scanout.
- Verification 2026-11-05 on a fresh cold-boot stream (gs_20261105_150328, replayable up to latch 7918 where a
  savestate load touched the GS):
  - Port bug found: paraLLEl's PRIM register holds the PRMODE attributes when PRMODECONT.AC = 0, so the
    restore rule's `prim == 0x5c` must compare `(attr & ~7) | PRIM type`; without it the menu-to-loading fade
    blacked the side columns (26.7% of the frame). Fixed; the sides are byte-exact there now.
  - Every 50th latch: 129/159 within budget, all others under 2% (5-8 step deltas, 32-px column stripes on
    full-frame copies). These are paraLLEl's: its wide surface differs from its own canonical guest frame
    (latch 6550: 5401 px over tolerance, latch 1780: 3152), while the native wide frame matches paraLLEl's
    guest frame to 226 / 1461 px; the guest frame buffers of both renderers differ by about 200 px. The native
    renderer draws the canonical and the mirrored primitive identically; paraLLEl rasterizes the 86-px-shifted
    copy slightly differently. Accepted.
  - `PS2X_GSN_SIDE_TRACE=<from>:<to>` prints the side rules that fire and every draw, per present.
  - Runner rebuilt with the fix (2026-11-05); cold boot via run_native.bat pending.

## Phase 3 — performance work on the memory-buffer design (2026-11-05)

Measured on stream gs_20261105_150328 (cold boot; hub 1800-3200, battle later; replayable to latch 7918).
GPU load from nvidia-smi sampled every 50 ms during the replay (utilization x graphics clock x seconds = busy
MHz·s); the Windows per-process "GPU Engine" counters are unreliable for paraLLEl (0% on some runs).
Speed gate: the replay prints `windows: worst_fps=... per600_worst_fps:...` — the wall time of every 60-latch
window (one game second) as fps, unthrottled.

Changes, in order, with their effect (latches 0-2700, 300-frame windows, native only):
- Barrier causes counted (`[gsn:stats] barriers hazard/feedback/compute/host/other`, compute by pipeline).
- CLUT slot cache: 1024 slots keyed by (CBP, CPSM, CSM, CSA, 4-bit, TEXCLUT, previous slot id for partial
  loads), validity from write stamps: draws stamp pages (`pageWrite`), transfers and fills stamp blocks
  (`blockWrite`, block geometry derived from the swizzle tables); `unchangedSince(t, bp, bw, psm, rect)`.
  GPU util 63.7% -> 42%.
- Upload barriers: a host->local dispatch takes no barrier; the next render pass begin does
  (`pendingComputeWrite`). Barriers 114k -> 49k.
- CPU CLUT: a CLUT whose source is a CT32 palette uploaded whole at x=y=0 (bytes of uploads <= 4 KiB kept by
  BP) and not written since is built on the CPU and staged in the payload arena; the shader reads it through
  binding 8 (`texflags` bit 7). Partial GPU loads materialize it into a slot first. 41k barriers, 34% util.
- Deferred uploads: whole host->local transfers are queued; a draw that samples only blocks wholly owned by
  one queued upload reads the texels from the staged payload (`texflags` bit 8, `DrawState.hostTex`):
  linearly for the same layout, or through an inverse CT32 table (swz[45056 + word], appended to the swizzle
  tables) when a CT32 upload holds a T8/T4/CT16 texture. Anything else that touches queued pages, compute,
  submit, savestates flush the queue. Barriers 26.8k (~89 per frame), 73 passes per frame.
- Bug fixed: submitWork cleared the dirty-page set without a barrier; command buffers are not ordered with
  each other, so each now ends with one.
- CPU per primitive: texture page set kept per (texture, FST page span of the UV rectangle), the queued-upload
  test reuses it, draw state memoized on its raw inputs, written-page list kept per (buffers, page span).
  No measurable change: these were not the hub cost.

Result, full stream (7900 latches), two runs each:

| | paraLLEl-GS | native |
| --- | ---: | ---: |
| Mean latches/s | 241-253 | 239-245 |
| Worst 60-latch window | 107-114 fps | 97-102 fps |
| GPU busy MHz·s | 31.5-33.6k | 27-29k |
| Correctness (every 50th latch) | reference | 129/159 within budget, worst 1.76% (latch 6550), unchanged |

Both hold 60 fps in every window; native GPU work is ~15% lower, but native CPU is ~10% slower in the hub,
where ~35k small primitives per frame arrive (arenaWait and finishWait 0 ms: the GPU keeps up). Profile of the
hub: emitPrimitive 23%, driver 14-17% (passes and barriers), zstd 12% (replay input, common to both), page
walks 7.5%, GIF parsing 6%.

Resolution: this design has no internal scaling, and its per-pixel cost is the whole GS pipeline under
interlock, so cost grows with the pixel count (8x per axis = 64x pixels; the earlier compute SSAA attempt
measured 45.8 ms shading per frame at 8x, notes/resolution_rendering.md). Owner decision 2026-11-05: move to the
render-target model (next section), which is also the planned fix for the hub CPU gap and a generic 16:9.

## Render-target model — design (2026-11-05)

### Frame survey (PS2X_GSN_SURVEY=<from>:<to>, stream gs_20261105_150328, side expansion on)

| | hub, latch 2500 | battle, latch 5200 |
| --- | ---: | ---: |
| Primitives | 36,211 | 20,056 |
| State runs (consecutive primitives with one surface + pipeline state) | 32,734 | 18,493 |
| Transfers | 98 host->local | 22 host->local |

- Surfaces: the 3D scene goes to FBP 0 (FBW 8, CT32) with Z24 at ZBP 208; the port of the side expansion draws
  every primitive a second time into the wide copy FBP 512 (FBW 11) / ZBP 798. The two alternate primitive by
  primitive, which is why there is about one primitive per state run. Display buffers are CT24 at 104 / 655.
- Pipeline state of ~95% of primitives: ZTST GEQUAL (Z24, often ZMSK for effects), ABE with ALPHA 0x44
  ((Cs-Cd)*As+Cd), additive 0x48 and subtractive 0x42 for effects, ATE GREATER 0 with AFAIL KEEP, COLCLAMP on,
  FBA on some, no dither, no FBMSK. DATE appears only in a shadow-like pass (~480 primitives, ZTST ALWAYS,
  ZMSK).
- "Texture reads pages drawn this frame": 160-1000 primitives per frame, all of them T8H textures (TBW 1,
  32x32/64x64) stored in the top byte of the Z24 buffer's pages (ZBP 208-311). Drawing Z24 never writes that
  byte, so these are not render-to-texture at all; a page-level model would resolve the depth buffer for them
  every time. The ownership model must be per bit: Z24/CT24 targets own bits 0-23 of their pages.

### Model

1. Targets. A target is (base page, buffer width, PSM family, kind color|depth) with an image at scale S
   (1..8): color RGBA8 UNORM (usage color attachment + storage + sampled), depth D32_SFLOAT (Z24/Z16 exact as
   z * 2^-24; Z32 is rounded to 24 bits, logged). It owns a page rectangle and a bit mask per page (CT32 all,
   CT24/Z24 bits 0-23, CT16/Z16 its halves). A draw finds or creates the targets of FRAME/ZBUF; a target
   whose pages are written by an incompatible format is resolved and dropped.
2. GS memory stays the 4 MiB (8 MiB with private surfaces) storage buffer and the truth for everything not
   owned by a live target. Transfers, CLUT loads and textures keep working on it unchanged.
3. Resolve (target -> memory, compute, writes only owned bits, takes the sample at the GS pixel centre) when a
   local->host transfer, a local->local copy source, a texture of a format the target cannot serve, a CLUT
   load or a savestate reads owned bits. Load (memory -> target) when a target is created over pages whose
   owned bits hold data, and for host->local writes into owned bits (the target region is reloaded, not
   resolved). Both are tracked per page so only touched pages move.
4. Framebuffer as texture. A texture whose (TBP, TBW, PSM) is a live color target's own layout (CT32/CT24 at
   the same base and width) samples the target image directly at scale (the scene -> display copy, glow,
   afterimage): this is where higher resolution reaches the screen. Other formats over target bits
   (e.g. T8H over CT32 alpha) resolve first.
5. Draw pipeline. Fixed-function where the GS state maps exactly or within the error budget, the
   interlocked shader on the target images otherwise:
   - depth: hardware depth test/write always (NEVER/ALWAYS/GEQUAL/GREATER, ZMSK); AFAIL FB_ONLY = two
     draws (color without depth write, then depth only for passing fragments);
   - alpha test: discard in the shader; AFAIL KEEP/ZB_ONLY/RGB_ONLY via write masks and the two-draw rule;
   - blend: (Cs-Cd)*As+Cd, Cs*As+Cd, Cd-Cs*As, Cs, and FIX variants through dual-source blending
     (the shader outputs Cs*C and C; factors ONE/ONE_MINUS_SRC1, ONE/ONE, REVERSE_SUBTRACT); the GS floor()
     becomes round-to-nearest (at most one step per layer, inside the tolerance-4 budget). C > 128
     (source or FIX alpha above 1.0) cannot be a blend factor: those states, DATE, dither, partial-bit
     FBMSK, PABE and 16-bit targets go to the interlocked shader on the same images (storage access,
     no swizzle).
   - The state key is small (blend equation, depth state, write masks), so pipelines are cached and draws
     batch by target pair, not by GS state: per-primitive state still goes through the DrawState index.
6. Scanout reads the display target directly at scale; only a display buffer that is not a target is read
   from memory.
7. 16:9 as a wide target. A target's image covers the guest width plus side bands (FBW 8 scene: 86 px each
   side, 684 px total, the same geometry the port uses), the guest pixels are the middle; resolve copies the
   middle. Each primitive is drawn once with the scissor widened by the bands; the port's per-case rules
   reduce to two general ones: (a) a primitive covering the guest frame edge to edge is extended over the
   bands with its UV gradient (full-frame copies, fades, post passes), (b) a texture read of a wide target
   at its own layout samples the wide image (so the extended primitive sees side content). This removes the
   duplicate draw (half the primitives, and the alternation that splits batches).

### Order of work and gates

1. Target manager + resolve/load + interlocked draw path on target images at S = 1 (exact semantics,
   compared to the current renderer: must stay at 129/159 within budget against paraLLEl).
2. Framebuffer-as-texture and scanout from targets; S = 2..8 (visual check from dumps, no paraLLEl
   reference at scale except paraLLEl's own upscaling).
3. Fixed-function pipelines for the states above; speed gate at 1x and 8x (hub and battle windows, GPU busy
   MHz·s), against paraLLEl at the same scale.
4. Wide targets replacing the duplicate-draw port; compared to the port's output.
The memory-buffer renderer stays selectable until the target path passes every gate (no worse than before).

### Render targets, milestone 1 (2026-11-05)

`PS2X_GSN_TARGETS=1` (default off). Frame/Z buffers CT32/CT24/Z32/Z24 drawn by primitives live in an R32 atlas
(4096x4096, S=1). The draw shader is unchanged apart from frame/Z access through `colorRead/colorWrite/zRead/zWrite`
(ropflags bits 6/7, `DrawState.origin`). Shaders: `shaders/target.hlsl` (ResolveMain / LoadMain on page rectangles).

Ownership is per page: `pageOwner1[pg]` (target + 1) and `pageFlags` (targetNewer / memoryNewer). A target covers
whole pages of a page-aligned buffer (page k = rect `k % bw * 64, k / bw * 32, 64x32`). Hooks:
- texture pages (texList), CLUT source, transfer source, scanout circuits: `targetsForRead` (owner resolves when it is
  ahead on the bits read; T8H reads of Z24 pages do not touch the Z target);
- every compute write to memory goes through `stampWrites` -> `targetsForWrite` (resolve, mark memoryNewer, owner stale);
- memory-path draws: `targetsForWrite` / `targetsForRead` on their frame/Z rect;
- syncHostVram: resolveAll; Initialize / Reset / SaveLoadState: drop all.

Finding: the game draws the same Z buffer at two widths every frame (page 208 Z24: bw 8 scene, bw 3 for a 192x128
pass; the side Z 798: bw 11 and bw 6). A "one shape per buffer" model re-created the target ~6 times per frame
(worst window 25.8 fps). Now targets of different shapes coexist and only the pages that change hands move (owner
resolves its newer pages, the new owner loads the pages it lacks). Atlas holes are reused. Steady state: 10 targets,
0 creates, ~21 resolves and ~8 page loads per frame.

Gates (stream gs_20261105_150328, 7900 latches, same session):

| mode | correctness | worst 60-latch window | GPU busy MHz*s |
|---|---|---|---|
| native, targets | 129/159, max_delta 98, worst 1.7639% (= memory path) | 86.7 fps | 26611 |
| native, memory path | 129/159, max_delta 98, worst 1.7639% | 94.7 fps | 24825 |
| paraLLEl | reference | 115.6 fps | 31157 |

Not yet "no worse than before": targets cost ~8 fps of CPU-limited headroom and +7% GPU against the memory path
(the extra resolve/load dispatches and their barriers). Next: cut resolves (scene buffer read as a texture for the
display copy -> framebuffer-as-texture sampling from the atlas), skip loads of pages the next draw fully overwrites,
then host scale S>1 and scanout from targets.

### Render targets, round 2 (2026-11-05)

- Framebuffer as texture: a texture whose level 0 lies on a current target (same bp, bw, pixel layout CT32/CT24/
  T8H/T4HL/T4HH on CT, Z32/Z24 on Z; no mip; sampled bits within the target mask) reads the atlas (texflags bit 9,
  `DrawState.texAtlas`); texels outside the target rect read memory. The primitive's own frame target may be
  sampled when it writes none of the sampled bits; its Z target only when Z is not written. A hazard barrier is
  issued only when that target was drawn since the last barrier on the sampled bits.
- ZTE with ZTST ALWAYS and ZMSK = Z unused: no Z target, no sync.
- Precise pixel reach (sprites exclude right/bottom edge, AA1 +2, scissor clip) decides whether a draw fits a target.
- Cover skip: a sprite certainly writing all owned bits skips load/resolve of fully covered pages (0 hits here).
- STQ texture rect (q>0, margin 2) only for the target write-back decision, not for the texList cache key (CPU).

Gates (same stream, 7900 latches, same session; machine noisy):

| mode | correctness | worst window | GPU busy MHz*s |
|---|---|---|---|
| native, targets | 129/159, max_delta 98, worst 1.7639% (unchanged) | 88.3 fps | 19989 |
| native, memory path | same | 89.8 fps | 27501 |
| paraLLEl | reference | 95.9 fps | 31542 |

Targets now use 27% less GPU than the memory path and 37% less than paraLLEl; CPU-bound worst window equals the
memory path within noise, still ~8% under paraLLEl. Per 255 frames: resolves 1380 (tex 931, scanout 41, hand-over
408), loads 408. Remaining: hand-over between the CT24 frame drawn at fbp 208 bw 4 and the Z target on the same
pages; scanout resolve caused by a zero-weight bilinear tap at row 416; then host scale S>1.

### Render targets, round 3: CPU per primitive and a GPU race (2026-11-05)

- Target decision memo (4 entries; the 16:9 expansion alternates main and side contexts, a single entry missed 93%):
  keyed by FRAME, ZBUF, TEST, attr bits, TEX0/TEX1, texture set, side base and `targetEpoch` (bumped on any change
  of target pages, flags, staleness or the target set). Hits 98.8%. Draw-state input and own-page caches also 4 entries.
- Target-only draws (frame on a target, Z on a target or unused) skip the per-page own list: pages come from the
  rectangle (`forTargetRect`, `markTargetRect`).
- GPU race fixed: write-after-read. A clear of a target sampled earlier in the same barrier generation had no
  barrier (`targetWriteAfterRead`); the sample generation is now recorded at batch append, after any barrier the
  primitive itself issues. This removed the 1.76-2.44% run-to-run nondeterminism at latch 6550. `PS2X_GSN_HAZCHK=1`
  checks RAW / WAR per generation independently (none over 7900 latches).
- Vertices are written straight into the mapped arena (no staging vector, no copy at flush).
- Upload arenas moved from write-combined ReBAR memory to host-cached coherent system memory
  (`HOST_ACCESS_RANDOM`, `HOST_COHERENT` required). The per-packet backend lock's `xchg` drained the WC buffers
  filled by the direct vertex writes: 10% of the GS thread sat on that one instruction. With cached memory the lock
  costs the same as no lock at all (measured with a lock bypass). GPU time went down, not up.
- State-input compare is inline 64-bit words (no CRT memcmp per primitive).

Gates (stream gs_20261105_150328, same session):

| mode | correctness (compare-every 50, full stream) | worst window, 3 rounds | GPU busy MHz*s, 7900 latches |
|---|---|---|---|
| native, targets | 129/159, max_delta 98, worst 1.7639% (identical, deterministic) | 109.6 / 116.6 / 114.9 | 24607 / 26288 |
| paraLLEl | reference | 110.4 / 111.0 / 108.9 | 31739 / 31547 |
| native, memory path | same | 111.1 / 118.6 / 87.2 | 29097 / 28245 |

Per 600-latch window targets beat paraLLEl in hub and battle (e.g. battle 4559: 232-239 vs 200-202 fps;
hub 2519: 119 vs 111-115). Speed gate met on this stream: fps not lower and GPU 17-22% lower than paraLLEl.
Profiler: `PS2X_PROF_FUNC=<name>` lists exact RVAs inside a function (disassemble with llvm-objdump).

### Host scale S>1 on targets — design (2026-11-05)

Survey of the current target path: frame/Z words live in one R32 atlas (4096x4096, shelf allocator, 64 slots);
`target.hlsl` already takes a `scale` (resolve reads sample `x*S + S/2`); `draw.hlsl` rasterizes in a fixed
2048x2048 GS-pixel viewport and uses `pix = SV_Position.xy` for everything (scissor, AA1, dither, memory
address, atlas address).

1. One raster space at S: the viewport becomes 2048*S square; the vertex stage maps GS x to
   `(x + 0.5/S) * 2/2048 - 1`, so sub-sample k of GS pixel p sits at `p + k/S` (k = 0 is the GS integer point,
   exactly the 1x sample).
2. Fragment: `pix = pos.xy / S` (GS pixel: scissor, AA1 edge functions, dither matrix, memory address),
   `sub = pos.xy % S`. Target writes go to `origin*S + pos.xy`. Memory-path draws (frame or Z not on a target)
   act only on `sub == 0` and discard the rest, so memory keeps exact 1x results; they are rare with targets
   on and cost S^2 fragments, which the speed gate will show.
3. Storage: one image per target (descriptor array `RWTexture2D<uint> targetImg[64]`) instead of one atlas;
   at S = 8 a 684x448 scene target is 5472x3584 (78 MB R32). Resolve keeps the k = 0 sample (so S = 1 and the
   correctness gate are unchanged), load replicates the GS value over the S x S block.
4. Framebuffer as texture: a texture on a target samples the scaled image at `uv * S` (the scene -> display
   copy and post passes inherit the resolution); bilinear filtering at the scaled grid when the GS filter is
   linear, nearest otherwise.
5. Lines and points widen to S samples (quad expansion in the vertex data for lines/points on targets).
6. Scanout reads display targets at scale (`scanout.hlsl` gets the target image and S); a display buffer in
   memory is shown at 1x, upscaled by the output filter.
7. Gates: S = 1 must stay bit-identical to today (129/159, worst 1.7639%); S = 2..8 visual check from dumps
   plus the speed gate at 8x against paraLLEl at 8x (hub and battle windows, GPU busy MHz*s).

### Host scale S>1 on targets — implementation (2026-11-06)

`PS2X_GSN_SCALE=1|2|4|8` (targets on only). What landed, versus the design above:

- Storage stays one R32 atlas, `min(4096, 16384/S)` GS px square (image <= 16384^2; peak shelf use 4096x672 GS px).
  Origins are scaled by `atlasOrigin()`; draws use a `2048*S` viewport and scissor; lines get width S
  (`wideLines`), points size S, both centred on their S x S block.
- Resolve reads sample 0; load replicates the GS value over the block. Memory-path draws write only sample 0.
- Scanout reads a display buffer that is a live, non-stale colour target straight from the atlas at scale
  (`scanout.hlsl` binding 9, `setImage(img, 1)`); anything else comes from memory at 1x.
- Target as texture, the convention that matters: sample k of pixel t is rendered at `t + k/S`, and texel t's
  centre (UV `t + 0.5`) is pixel t's sample point, so UV u is at sample index `(u - 0.5) * S`. The first cut
  used `u * S - 0.5` (cell-centred samples): every copy/post pass shifted the image by `(S-1)/2` samples and the
  hub at S=2 differed on 63 % of the pixels. Sample 0 does not use the scaled grid at all: it takes the GS
  filter on the texels' sample 0, so memory and sample 0 of every target stay exactly what the GS computes,
  whatever UV convention a pass uses. That also keeps the correctness gate meaningful at any S (the replay
  compares a scaled frame by its sample 0).
- Sprites with a memory texture (HUD, 2D art): at S>1 their rectangle is snapped to the GS pixels they draw
  (edges to `ceil`, S/T follow) and every sample takes the texture at its GS pixel's sample point (`stq` minus
  `ddx/ddy * sub`); otherwise bilinear between the samples of an edge pixel reached past the art and left
  dark seams around HUD pieces. Sprites reading a target keep the scaled grid. Marked by `Vertex.aa = AA_SPRITE`.

Gates (stream gs_20261105_150328, compare-every 50, targets on):

| S | compared | within budget | worst |
|---|---|---|---|
| 1 | 159 | 129 | 1.7639 % @6550 (unchanged) |
| 2 | 159 | 128 | 1.7639 % @6550 |
| 4 | 159 | 128 | 1.7639 % @6550 |
| 8 | 159 | 128 | 1.7639 % @6550 |

Speed at scale (replay `--native-only`, targets on, worst 600-latch window; hub is the bound everywhere):

| | S=1 | S=2 | S=4 | S=8 | paraLLEl 1x |
|---|---|---|---|---|---|
| with readback | 114–118 | 107 | 66 | 18–19 | 101–116 |
| `PS2X_GSN_TIMING_NO_READBACK=1` | — | 130 | 67 (after the sampling rework) | 21 | — |

- S=8 does not reach 60 and the cost is fragments: no-fragment run (EXP 4) 129 fps at S=8, interlock only ~15 %.
  The hub covers ~12 M GS pixels per frame (`fragEstimate`, ~40x overdraw of 684x448), so S=8 is ~780 M
  sample-fragments a frame; at 48 ms that is already ~16 G/s through an interlocked storage-image ubershader.
- Where the per-sample time goes (S=8, hub): removing `sampleTexture` doubles the rate (EXP 128: 36–38 fps, also
  with a varying value, EXP 8320), while removing every texel read and decode (EXP 1024|2048|4096) changes
  nothing: it is the sampling code's ALU/control, not memory. A loop over one fetch (to inline it once) was 7 %
  slower; the scaled and GS paths now share one tap computation (only the grid shift differs), S=4 62 -> 67.
- The readback of an 8x frame (5472x3328, 73 MB) costs ~15 %; a GPU-side present (the GL interop paraLLEl
  has, `GSGLInterop`) is needed before high scales go live.
- Reaching 60 at S=8 needs ~3x fewer per-sample instructions: per-draw texture constants decoded on the CPU,
  shader variants without the mip/clamp/CLUT machinery for the common case, or hardware ROP for plain blends.

### S=8 optimization round (2026-11-06)

Shader:
- Fragment variants via a specialization constant (`kVariant`): common target (no AA1, no dither, 24/32-bit
  frame), Z target, untextured, CPU-decoded level-0 sampling (`tapsFast`), texture source (memory, pending
  upload, target) and texture PSM. Pipelines are created lazily per variant x topology. Textured variants use
  72-93 registers, untextured 35-40 (the original ubershader used 96 and after the first edits ~120).
- One texel fetch site, bit-packed swizzle-family tables, source stage (texture, combine, alpha test) before the
  interlock. Diagnostics: `PS2X_GSN_PIPESTATS=1` (driver register counts), `PS2X_GSN_FRAGSTATS=1` (pipeline
  statistics: fragment-shader invocations), `PS2X_GSN_CLASSSTATS=1` (GS pixels per state class),
  `PS2X_GSN_DRAWDUMP=<present>` (primitives over 4096 GS pixels in one present).

16:9 guest elision (the main win):
- The draw dump showed every hub primitive drawn twice: the side expansion draws the guest 4:3 copy
  (FBP 0 / 104, Z 208, FBW 8) and the wide copy 86 px to the right (512 / 655, Z 798, FBW 11). That is ~45 % of
  all fragments.
- Now the guest copy of a mirrored primitive is skipped. All side rules still run, so their state stays the
  same. Its rectangle and written bits are recorded per guest buffer.
- Before anything touches those guest pages, the middle of the wide target is copied into the guest target at
  the host scale (`target.hlsl` CopyMain). "Anything" means: a texture read (texList), a draw that is not
  mirrored, a transfer, a readback, CLUT, a scanout, resolve-all or drop-all.
- About 2-3 copies per present.
- `PS2X_GSN_GUEST_ELIDE=0` draws both copies again.

Output downsample:
- `PS2X_GSN_OUTPUT_SCALE` (1/2/4/8, default 4): above it the scanout box-averages host samples on the GPU. At S=8
  the presented frame is 2736x1664 (18 MB) instead of 5472x3328 (73 MB).
- The readback cost at S=8 disappears: 42.3 fps with readback = 42.3 without.
- The gate compares sample 0, so it runs with `PS2X_GSN_OUTPUT_SCALE=8`.

Gates (stream gs_20261105_150328, compare-every 50, targets on), unchanged:

| S | within budget | worst |
|---|---|---|
| 1 | 129/159 | 1.7639 % @6550 |
| 2 | 128/159 | 1.7639 % |
| 4 | 128/159 | 1.7639 % |
| 8 | 128/159 | 1.7639 % |

Speed (replay `--native-only`, full stream to 7900, worst 600-latch window, with readback):

| | before this round | now |
|---|---|---|
| S=1 | 114-118 | 119.2-119.8 |
| S=4 | 66 | 74 (hub window run) |
| S=8 | 18-19 | 42.1-42.4 |
| paraLLEl 1x | 101-116 | 111.4-112.6 |

GPU busy over the hub at S=1 is 6980 MHz*s (was 10803; paraLLEl 12953).

What is left for 60 at S=8:
- After elision the hub draws 5.05 M GS pixels per present. Most of that is full-screen post passes:
  - 4x shadow composite (T8H from the frame target, DATE);
  - 4x glow composite (CT24 light target, bilinear);
  - 2x frame copy;
  - 64-px strip passes (Z-only clear, alpha-only DATE setup, a GEQUAL overlay).
- That is ~320 M samples a frame at S=8, so 60 fps needs ~19 G samples/s through the interlocked shader.
- Next levers:
  - drop the guest/host duplicate of the light passes (pages 208 / 956);
  - non-ROV variants for the strip passes that cannot overlap themselves;
  - cheaper target-texture sampling in the composites.

### S=8 optimization round 2 (2026-11-06)

Measured with `PS2X_GSN_GPUTIME=1` (GPU timestamps around each batch; the summary line is
`[gsn:gputime] <ms> ms per present`), hub at present 2100, S=8, targets on:

| step | GPU ms per present |
|---|---|
| start of the round | 23.2 |
| ROP key | 21.9 |
| sample-pass split | 21.0 |
| hardware sampling of target textures (pass 2) | 16.65 |

ROP key (specialization constant 1, `kRop`):
- The fixed-function part of the state (ALPHA a/b/c/d, ABE, PABE, COLCLAMP, FBA, ATE/ATST/AFAIL, DATE/DATM, Z
  flags, TCC, TFX, FGE, frame-mask class, 24-bit frame) is packed into a key; draw.hlsl `applyRop` overrides
  the state fields with constants, so the compiler folds the pixel pipeline per pipeline.
- The key is normalized: fields that cannot matter are 0 (no blend: no ALPHA fields; no alpha test: no AFAIL).
- Pipelines are keyed by variant | rop << 32; a batch flushes when the key changes.
- `PS2X_GSN_PIPESTATS=1` names pipelines `gsn.draw.<topology>.v<variant>.r<rop>`.

Sample passes (S > 1):
- Every batch is drawn twice. Pass 1 rasterizes GS pixels (the VS maps GS pixel (x, y) to framebuffer pixel
  (x, y), lines 1 wide); it is sample 0, the only one that writes memory, and runs exactly the GS arithmetic.
- Pass 2 rasterizes the host samples and skips sample 0. It is drawn only when some state of the batch has a
  render target (frame or Z), since without one there is nothing to store at the host samples.
- The passes touch disjoint samples, so no barrier is needed between them.
- Variant bits 12-13 carry the pass (`V_PASS`); GPU timestamps tag pass 2 with bit 30.

Hardware sampling of target textures (variant bit 14, `V_HWTEX`, pass 2 only, `PS2X_GSN_HWTEX=0` turns it off):
- For a CT32/CT24/T8H texture laid over a render target, on the level-0 fast path, with no pending upload
  and wrap other than REGION_REPEAT, the host samples are filtered by the texture unit.
- R32 atlas images are created MUTABLE_FORMAT with an RGBA8 sampled view and a linear clamp sampler
  (binding 10, combined image sampler).
- The coordinate uses the tapsFast sample-grid geometry and is clamped to `hwBox`, the texel box the wrap
  mode reaches inside the target.
- T8H: GatherAlpha of the index bytes, four CLUT lookups, then the filter. CT24: alpha from TEXA (TA0/AEM).
  Nearest: one atlas load and decodeTexel.
- The hub output with HWTEX=1 and HWTEX=0 is identical: max difference 0 at latches 2400/2800/3200, presented
  frame 2736x1664. Pipelines with bit 14 are created, so the path is used; the composites sample at texel
  centres.

Tried and reverted, block raster for sprites (one fragment per GS pixel, the memory stage looping over S x S
samples): GPU time went up, to 28.3 ms and then 23.0 ms, because the loop serializes the interlock per pixel.

Gates after hardware target sampling (stream gs_20261105_150328, compare-every 50): S=1/2/4/8 all 129/159
within budget, worst 1.7639 % @6550 (S>1 was 128 before the pass split). Speed (`--native-only`, to 7900,
worst 600-latch window, with readback):

| | before round 2 | after HW sampling |
|---|---|---|
| S=1 | 119.2-119.8 | 119.6-120.4 |
| S=8 | 42.1-42.4 | 54.0-54.2 (hub 57-59; worst window now 5159) |
| paraLLEl 1x | 111.4-112.6 | 111.4-112.2 |

S=8 without the scanout readback (`PS2X_GSN_TIMING_NO_READBACK=1`): worst 56.9 @5159, hub 61-63, so the
replay is GPU bound; the readback (18 MB per present copied to the CPU) costs ~3.6 ms of CPU per present.

Hub GPU breakdown at S=8 (PS2X_GSN_EXP timing experiments, ms per present):

| run | ms |
|---|---|
| full | 16.6 |
| shader without the interlock (32) | 14.3 |
| constant texture (128) | 13.1-13.3 |
| constant store instead of the memory stage, no interlock (65568) | 11.7 |
| the same with a constant texture (65696): raster floor + compute | 7.1 |

Texture sampling is ~3.3 ms, the memory stage ~2.5 ms, the interlock ~2.4 ms, raster ~5 ms, compute ~2.1 ms.

GPU timestamps now split compute by pipeline (`compute clut/upload/scanout/resolve/load/targetCopy/...`).
The guest copies (16:9 elision) were 1.15 ms: 8 per hub present, all forced by texture reads of the guest
frame or Z (`[gsn:stats] guestCopyBy`; `PS2X_GSN_GUESTDUMP=<present>` lists the reads that force one):
- the wide copy of a full-screen composite reading guest frame 0 (TBW 8), a downsample into page 504
  reading guest frame 0 — these now sample the wide target 86 pixels to the right (guest alias, when the
  read rectangle is inside the elided rectangle and the bits read were all written there;
  `PS2X_GSN_GUEST_ALIAS=0` turns it off);
- 64-wide T8H reads (TBW 1, block offsets) of single tiles in guest Z / frame 1: these still copy, but
  only the pending pages the read touches (runs of pages per page row), not the whole elided rectangle.

Hub: guest copies 1.145 -> 0.133 ms, GPU 16.6 -> 15.4 ms per present.

Gates after the guest alias: S=1 and S=8 129/159, worst 1.7639% @6550 (unchanged); host-resolution dumps
with the alias on and off identical at latches 400-5600. Speed: S=8 worst 56.4-56.9 @5159 (hub 61-64).

### Expanded CPU CLUT (texflags bit 11, `PS2X_GSN_XCLUT=0` off)

A CPU-built CLUT (CT32 palette uploaded whole) is expanded per draw setup (CSA, CPSM, T8/T4, TEXA) into 256
packed colours indexed by the texel, staged once per submit and setup (16-entry cache). clutColor then is one
load instead of two plus the CSA/clamp arithmetic. Hub GPU 15.80 -> 14.86 ms per present (52b 3.77 -> 3.54,
HW T8H gather 73b 2.32 -> 1.70). Gates unchanged (129/159, 1.7639%). Speed: S=8 worst 59.2-59.6 @5159,
S=1 112.4-120.3, paraLLEl 110.2-113.7.

### CPU-decoded T8 pending uploads (texflags bit 12, opt-in `PS2X_GSN_DECTEX=1`, off by default)

The 3D scene (52b) samples T8 textures over uploads made as CT32: per texel the shader walked the T8 swizzle,
the inverse CT32 table, the payload word and the CLUT. Now the texels the draw reaches (hostTextureFind's
rectangle, kept in HostTex r0/r1 and in the state memo key) are decoded on the CPU through the expanded CLUT
into one colour word each: a T8 block (16 x 16) is one 256-byte GS block = one CT32 block (8 x 8 payload
words), gathered once per block. The shader reads one word, clamped to the rectangle. Hub GPU 14.88 ->
14.24 ms (52b 3.57 -> 2.87); ~16 decodes / ~585K texels per present on the CPU.

Verdict: not worth it on the CPU. Gates stay 129/159, but the replay at S=1 fell 120 -> 90 fps (the decode
is ~5 ns per texel) and S=8 got no better (58.2-58.7). A content cache across submits (64-bit hash of the
upload payload + table hash + rect + placement, 64 MB, dropped whole when full) hits 70% of the decodes
(the game re-uploads the same textures every frame): S=8 59.7-59.9, but S=1 still 91 and S=8 CPU +15-20%.
So it stays opt-in. The right form is a GPU decode (compute into the arena before the draws), which needs
a render pass break per decode; to try only together with a different place for it (e.g. at upload flush).

Final state of this round (XCLUT on, DECTEX off): gates 129/159, worst 1.7639% @6550; speed S=1 111-116,
S=8 worst 58.7-59.6 @5159 (hub ~61-65), paraLLEl 110-111. Hub GPU 14.9 ms per present at S=8 (was 16.6
at the start of the round). Top items now: 52b pass 2 3.5 ms (T8 over CT32 uploads, 3D scene), variant 7
pass 2 2.5 ms (full-frame strip passes), HW T8H 1.7 ms, bb 1.46 ms.

### GPU handoff of the scanout to the frontend's OpenGL (`PS2X_GSN_GPU_PRESENT`, default on)

The CPU readback of the scanout (S=8, output 4x: 2736x1664, ~18 MB and ~3.6 ms CPU per present) is gone when
the frontend's GL can import Vulkan memory. Pieces:
- RHI (`rhi.h`, `rhi_vulkan.cpp`): `createShareableImage` (RGBA8 storage image in a dedicated, exportable
  allocation, layout GENERAL), `createShareableSemaphore`, `exportMemory`/`exportSemaphore` (OPAQUE_WIN32 NT
  handles, fd elsewhere), `submit(waits, signals)` with binary semaphores, `acquireShared`/`releaseShared`
  (queue family ownership to/from VK_QUEUE_FAMILY_EXTERNAL). `sharing=1` in the device log line when the driver
  supports it.
- `gs_native_gl.{h,cpp}`: `gsn_gl::SharedFrame` (a `GSGpuFrame`). Every GL call runs on the window thread: the
  import is lazy in the first `AcquireTexture`, so no shared producer GL context is needed (the cause of the
  earlier interop failures). GL error is checked before the handles are closed. Two binary semaphores per
  frame: ready (Vulkan -> GL) and released (GL -> Vulkan); a frame never sampled makes Vulkan wait its own ready
  signal, a frame sampled again makes GL wait its own released signal. Frames destroyed without a current GL
  context put their GL names on a graveyard emptied by the next AcquireTexture. Entry points come from GLFW.
- Backend: at construction (GL context current) a 1x1 probe frame goes through export, import and both
  semaphores; if any step fails the scanout stays on the readback (logged `[gs:native] scanout: ...`).
  `presentShared` picks a frame of a pool (up to 6) that nobody else holds (`use_count()==1`), repeats the last
  one if all are held, keeps one present in flight (waits the previous fence, as the readback did).
- Distinct-frame count (HUD fps, pacing): the scanout shader adds two wave-reduced sums of a per-pixel hash
  (stored RGBA8 + position) into an 8-byte buffer (`hashOn`), copied to a readback slot per parity and read one
  present later -> `PresentationFrame::contentHash`; the frontend counts it when a frame has no pixels.
- `PresentationFrame::outputScale` -> `GS::getLatchedGpuFrame(.., &scale)` / `latchedOutputScale()`. ps2_runtime
  divides the picture size by it for the 684x416 side check, the movie/boot crop (86/512 guest columns) and
  the window minimum. Before, both the readback and the GPU frame at S>1 failed the `684x416` test.
- `PS2X_GSN_GPU_PRESENT=0`: readback as before; `=verify`: GPU handoff plus a readback of the same image.
- Replay: readback by default; `--gpu-present [verify]` takes/gives back each texture like the window loop,
  verify compares the GL texture (rlReadTexturePixels) with the Vulkan readback; `--hash-list <file>` writes
  latch/size/hash of each frame with pixels; `present: distinct_frames=...` line.

Results (gs_20261105_150328, latches 0-7916, RTX 4070 Ti SUPER):
- GL texture == Vulkan readback of the same image on all 7917 frames at S=1 and S=8 (0 bad pixels).
- Shared-image scanout == readback scanout: identical hashes, shifted by exactly one present (7916/7916 at
  S=1 and S=8). The readback path returned the previous present's image (two slots); the GPU path shows the
  current one, one present less latency.
- distinct_frames 6884 (readback) / 6884 (GPU fingerprint) / 6885 (verify: pixels of the current frame).
- Gates unchanged: S=1 129/159, S=8 (`PS2X_GSN_OUTPUT_SCALE=8`) 129/159, worst 1.7639% @6550 (the S=8 gate
  without OUTPUT_SCALE=8 gives 3/159 on the old exe too: it compares sample 0).
- Speed, interleaved A/B against the previous exe: S=8 worst 58.4/58.5 -> 61.9/62.0 fps @5159, whole run
  83.4 -> 74.0-74.6 s; S=1 worst 117.0/119.9 -> 119.2/122.4, run 28.2-29.4 -> 25.7-25.9 s.
- Runner (ps2EntryRunner) builds; not launched live yet.

### Anisotropic filtering (`PS2X_GSN_ANISO` 1/4/8/16, host menu, live) — 2026-11-07

An enhancement, off by default (off = the GS filter exactly; S=1 gate unchanged, 129/159, 1.7639% @6550).
`sampleTexture` (draw.hlsl) keeps the GS level, LOD and filter as the GS chose them. A bilinear STQ texture from
memory whose sample footprint spans N > 1 texels of that level along its longer screen axis (UV derivative per
raster sample: `(dSTQ.xy - UV dQ) / Q` from the ddx/ddy taken at the top of PSMain) averages
min(ceil(N), max) taps spread evenly along that axis, every tap through the GS filter (tapsFast / tapsLevel ->
the single filterTaps call site; one loop over levels x taps). Left alone: UV (FST) textures, sprites (2D art),
render target textures, nearest-filtered levels. The tap count is per raster sample, so a higher S needs fewer.
The limit rides in draw push `blocks` bits 8-12 from `g_ps2xGsAniso` (gs_scanout_options.h; the env knob is read
there too, so the replay tool takes `PS2X_GSN_ANISO`); textured draws also get variant bit 15 (`V_ANISO`), so with
AF off every pipeline compiles the plain GS sampler (a first version without the bit measured 53-58 fps worst at
S=8 against 56-57 for the old shader, inside the noise but not provably free). Sample 0 also takes it, so memory changes with AF on
(the option is an enhancement; the game reads no 3D frame back).
Check (latches every 400, AF=16 against paraLLEl at S=1): differences only on 3D surfaces (floors, walls, the
perspective minimap), up to 12.5% of pixels; the HUD is unchanged; floor tiles and the teleport circle visibly
less aliased.
Speed (replay, `--native-only --gpu-present --to 7900`, worst per600 window, alternating runs, nothing else on
the GPU): S=8 AF off 58.2 / 56.2, AF 16x 51.9 / 53.0 (both at latch 5159; the next-worst windows 57-59 against
62-65). AF 16x costs ~5 fps at S=8 there; S=1 AF 16x showed no cost (102-105, as AF off). An earlier pair of
runs (22 fps) had a stray second replay on the GPU and is discarded.

### MSAA — superseded (2026-11-07, see "Hardware MSAA" 2026-11-08)

Written when the whole pixel pipeline ran in the fragment shader on the R32 atlas: hardware MSAA had nothing to
attach to, and S x S supersampling was the answer. The hardware ROP now draws into real colour/depth attachments,
so hardware MSAA exists (`PS2X_GSN_MSAA`, below). At S >= 4 supersampling is still the anti-aliasing.

### Post anti-aliasing (`PS2X_POST_AA` off/fxaa/smaa, host menu, live) — 2026-11-07

Off by default. `ps2_post_aa::apply` (src/lib/ps2_post_aa.cpp) runs on the window thread in `ps2_runtime.cpp`
right before `BeginDrawing`, on the presented frame at its own size (GPU handoff or readback texture, any GS
backend), through rlgl on the window's GL 3.3; GS output and memory stay untouched, the window then scales the
result as before. Passes are full-target quads that keep row 0 at v = 0 in every texture, so SMAA's D3D
texture-space conventions hold without flips. The source gets linear + clamp during the passes and nearest +
repeat again after; output alpha is 1 (the GS alpha is often 0 and the window draws the frame unblended).
- FXAA: one pass of our own (luma 3x3 range gate, diagonal-gradient direction, 2/4-tap blend).
- SMAA 1x: iryoku/smaa (MIT) vendored in src/lib/third_party/smaa, preset HIGH, luma edges; edges / blending
  weights / neighbourhood blending in three render targets the frame's size, Area/Search tables as RGBA8.
Shader build failure logs `[post-aa] shader build failed` and leaves the frame as is.
Offline check: tools/windows/test_post_aa.cpp (hidden raylib window, the real apply(), time per frame with
glFinish, result PNGs). Built with clang-cl against out/build-clang's raylib.lib (+ opengl32 gdi32 winmm user32
shell32). Latch 2800: 684x416 FXAA 0.025 ms, SMAA 0.048 ms; 2736x1664 FXAA 0.06 ms, SMAA 0.16 ms per frame;
orientation kept, alpha 1; FXAA softens edges and some texture detail, SMAA only the stair-step edges.

## Implementation vs the N64Recomp model (2026-11-07)

Audit of the code as it stands (PS2Recomp tree, patch chain up to sfexa-host-menu) against the RT64 model at the top
of this file and the render-target design of 2026-11-05.

| RT64 piece | Our plan | Code today | Verdict |
|---|---|---|---|
| Display-list HLE (game draws, not hardware registers) | GIF packets are the display list; the frontend turns them into batches | Done: GS frontend -> batches (topology, ROP key, variant) -> native backend | Matches |
| Workload queue, the game never waits on the GPU | GS thread records, GPU runs behind | GS thread waits in `finishWork` at SIGNAL/FINISH sync, `ensureReadback`, TRXDIR host transfers | Gap |
| Framebuffer manager: targets at host scale, lazy resolve | RGBA8/D32 targets per FRAME/ZBUF, resolve on read | Default off (`PS2X_GSN_TARGETS=0`, GS memory buffer). On: R32 words in one atlas, not typed images | Partial |
| Combiner/blender in shaders, depth/blend in fixed function | Fixed-function depth + dual-source blend for the common ROP keys (step 5) | Whole GS pixel pipeline in the fragment shader under ROV/interlock; ROP key as specialization constant | Gap (accuracy-first, LLE-like) |
| Texture cache: decode once, sample many | Decoded-texture cache keyed by TBP/PSM/CLUT | Decode per sample in the shader from GS memory (CLUT per texel, XCLUT CPU expansion); only HWTEX samples targets directly | Gap |
| Shader/pipeline management without hitches | Prewarm / async compile | Pipelines created synchronously on first use in `drawPipe` (the 12-14 fps window at latch 1799 in replays) | Gap |
| Enhancements as settings | Resolution, aspect, filtering, AA in a menu | Host menu: renderer, native resolution S (any integer 1-8x, live), AF 4/8/16, post AA FXAA/SMAA, anti-blur, aspect 4:3/16:9 | Matches |
| MSAA | Hardware MSAA on targets | None: no hardware depth/blend, so no coverage samples. SSAA via S instead | Gap, by design of the ROV pipeline |
| Widescreen via game patches + wide targets | Wide targets | 16:9 is the duplicate-draw side expansion ported from paraLLEl | Partial |
| 60 fps via game patches | Native counters in overrides | Done in overrides, native 60, no interpolation | Matches |
| Present straight from the GPU | GPU present | Default on (Vulkan -> OpenGL interop) | Matches |
| Thin RHI, several APIs | Vulkan, then D3D12, then D3D11 | RHI exists, Vulkan only | Partial |
| Renderer is the default | Native replaces paraLLEl-GS | paraLLEl-GS is the default; native is `PS2X_GS_BACKEND=native` | Not yet |

Summary: the front half (HLE of the GIF stream, batching, settings, game-side 60 fps/widescreen, GPU present) is
N64Recomp-shaped. The back half is still an emulator-style LLE rasteriser: every GS pixel op is in the shader under
interlock on GS memory, textures are decoded per sample, and the GS thread synchronises with the GPU. That is why
the speed headroom at S=8 is thin (worst600 54-58 fps in replays) and why MSAA is impossible.

Gaps, in the order to close them (each behind the replay gates: 129/159, worst 1.7639%@6550; perf gate before any launch):
1. Render targets on by default, as typed images (RGBA8 colour, D32 depth) instead of R32 words in an atlas;
   resolve to GS memory only where the guest reads it.
2. Fixed-function depth test/write and blend (dual-source) for the common ROP keys; ROV path only for the rare
   keys fixed function cannot express. Removes the interlock cost (~2.4 ms at S=8), enables early-Z and makes
   hardware MSAA possible.
3. Decoded-texture cache (TBP0/TBW/PSM/CLUT hash, invalidated by host transfers and target writes) so the shader
   samples RGBA8 with hardware filtering; AF then becomes sampler anisotropy.
4. Pipeline prewarm from the recorded workload (and a pipeline cache file), so first-use compiles never land in a frame.
5. GS thread never waits on the GPU: sync points become fences checked by the consumer; readbacks only when the
   guest really reads GS memory.
6. Wide targets replace the duplicate-draw 16:9 expansion.
7. Native becomes the default backend once 1-6 hold the gates and 60 fps; then D3D12/D3D11 RHI backends.

## Hardware ROP (2026-11-07)

The RT64 model on the R32 target atlas: the atlas's RGBA8 view is the colour attachment, a D32S8 image of the
same size (`depthAtlas`) the depth/stencil attachment. Eligible states (`hwKeyOf2`) draw with the `GSN_HW`
variant of draw.hlsl: the shader computes the source (texture, TFX, fog, alpha test by discard), depth test/write
and blending are fixed function. The shader ROP (ROV) stays for the rest.

- Depth: SV_Depth = GS integer z / 2^24 (Z24 only), so hardware and shader-ROP draws agree exactly. The Z words in
  the atlas stay the truth for everything else; a pair (frame target F, Z target Z) keeps Z's depth in D32 at F's
  atlas rectangle. Load = a draw writing SV_Depth from the Z words; store = a compute back into the Z words (top
  byte kept). Lazy: D32 stays authoritative while newer (`hwNewerZ`), stored only when the words are needed
  (shader-ROP Z access, colour into Z, a texture over it, an atlas compute that reads or writes it, resolve, drop,
  a load of the same Z for another pair). A hardware Z write invalidates the other pairs on the same Z (bug found
  at latch 4550: two frame targets sharing one Z buffer tested stale depth, 10.4% wrong).
- Blend: dual source. Output 1 = |kS| as Src1Color and the destination factor C/128 as Src1Alpha; Add / Subtract /
  ReverseSubtract chosen on the CPU. Forms where the destination is only D (additive, subtractive) get the GS's
  exact source term floor((A - B) C / 128) at factor 1; alpha blends get a -0.4/k truncation bias (the blender
  rounds to nearest). Fades without a source term (Cd (1 - C)) subtract the bias as the source.
  Limit: when Cs k < 0.4 the bias cannot go into the source (an UNORM source never goes below 0), so a low-alpha
  alpha blend can land one step high per layer (latch 1700: a fading menu, 1.21% over tolerance vs 0.24%).
- DATE: on the stencil. A setup pass (hwdepth.hlsl DateSetupPS, own scope, barriers before and after) writes the
  generation number into the stencil of the frame rectangle where alpha bit 7 == DATM; DATE draws test
  stencil == generation (dynamic reference). Valid until an alpha write into that frame (hardware draws by write
  mask, any shader-ROP draw, an atlas compute, a drop). DATE draws that write alpha stay on the shader ROP.
- Hazards: `hwWritten` (targets drawn by hardware since the last scope barrier) forces a barrier before a texture
  read, depth load or DATE setup of those targets, also across scopes.
- Still on the shader ROP: AA1 (opt-in `PS2X_GSN_HWAA=1` drops Z-writing feathered pixels: 70/159, so off), DATE
  writing alpha, C = Ad on CT32 (factor up to 2), partial-byte frame masks, dither, AFAIL other than KEEP, Z32/Z16.
- Stats (`[gsn:stats] hwRop` / `hwNo` lines): primitives by path, scopes, depth loads/stores by reason, DATE setups.
  Triage env: PS2X_GSN_HWROP=0 (shader ROP only), PS2X_GSN_HWEXCL (bitmask of state classes kept on the shader
  ROP), PS2X_GSN_HWTRAP (prints ineligible states), PS2X_GSN_EXP bit 21 (no depth transfers, timing only), bit 22
  (no truncation bias).

Results on gs_20261105_150328 (offline):

| | S=1 gate (budget 0.5%) | worst | S=8 worst600 fps |
|---|---|---|---|
| shader ROP (baseline) | 129/159 | 1.7639% @6550 | 62.1 @5159 |
| hardware ROP, eager depth sync | 105/159 | 2.49% @5250 | 25 |
| + lazy sync, targeted compute invalidation | 105/159 | 2.49% @5250 | 55.4 |
| + DATE on the stencil | 105/159 | 2.49% @5250 | 65.4 |
| + exact source term for additive forms | 127/159 | 1.7839% @6550 | 65.1 |

Hardware ROP draws ~95% of the primitives (1.29 M of 1.36 M per 600 latches). Depth loads per 600 latches went
4987 -> 600, stores 4783 -> ~2100. The first run after a shader change has one slow window (30 fps @1799,
pipeline compiles); pipeline prewarm is the fix (gap 4). Next: AA1 through hardware MSAA, C = Ad, decoded-texture
cache, prewarm.

Hardware ROP at S>1 (2026-11-07): sample 0 of every GS pixel must stay GS-exact (it is what resolves to memory and
what render target textures read back). The single hardware pass took render target textures through the texture
unit (sampleHw) at sample 0 too, and the error compounded through post passes: S=2 4/33 within budget (11.9%),
S=3 2/33 (12.9%). Fix (draw.hlsl): the HW pixel shader sets gSub0 per fragment and sampleHw serves only the other
samples (`V_HWTEX && !gSub0`), as passes 1 and 2 of the shader ROP do. Also: scaleDiv/scaleMod/floorDiv shift for
power-of-two S (uniform branch), and floorDiv divides (a + 0.5) / b so the approximate fp32 divide cannot round
k b / b below k at S = 3, 5, 6, 7. PS2X_GSN_EXP bit 23 (timing) filters sample 0 by the texture unit again.

| | S=1 full | S=2 full | S=2/S=3 to 1650 | S=8 worst600 fps |
|---|---|---|---|---|
| shader ROP (same build) | | | | 60.7 @5159 |
| hardware ROP before the fix | 127/159 | | 4/33, 2/33 | 61.2-61.3 |
| hardware ROP, fixed | 127/159, 1.7839% | 127/159, 1.7839% | 34/34 both, 0.4892% | 63.0 (two runs) |

The 65.4 measured earlier was with the broken sample 0; today's shader ROP is 60.7 vs 62.1 then (machine drift).

### Hardware ROP round 2 (2026-11-07)

- Render targets are on by default in the backend (`PS2X_GSN_TARGETS=0` turns them off; the host menu already
  forced them on with the native backend). Gap 1 of the audit is closed in practice: lazy resolve per page, colour as
  the atlas's RGBA8 view and depth in the D32S8 atlas on the hardware path. Resolve and target copy cost
  0.06 ms per present at S=8.
- GPU timing (`PS2X_GSN_GPUTIME=1`) was blind to the hardware path: hardware draws had no timestamp, so their time
  was charged to the next compute (the "4.4 ms compute resolve" at S=8 was hardware draws). Now tagged: `hwDraw
  variant=..`, `hwDepthLoad`, `depthStore`, `dateSetup`, `dateWrap`; shader-ROP draws print `why=` (hwWhy of the state,
  0 = eligible state, per-primitive reason). `[gsn:stats] shaderPrimWhy` counts shader-ROP primitives by reason.
- Bug: the texture-to-target hit test (`texHit`) shifted target rectangles by `<< scale` instead of `* scale` (x2 at
  S=1, x256 at S=8): wrong feedback decisions, missed or spurious hazard barriers and depth stores. Fixed (costs
  ~1% GPU at S=8 for the barriers it now takes). Timing bit PS2X_GSN_EXP 1<<26 restores the old test.
- Bug: the hardware pipeline cache key packed `rop << 34` into 64 bits, dropping ROP key bits 30-31 (CT24, write-all
  mask): CT24 and CT32 states could share a pipeline. Key is now (variant | hw << 16, rop).
- DATE writing alpha on the hardware (`kHwDateWrite`, `PS2X_GSN_HWDATEW=0` off): no Z write, RGB masked or not
  blended. Two passes over the batch with the stencil test == generation: pass 1 the fragments whose written alpha
  bit 7 differs from DATM (stencil op ZERO, later primitives fail there), pass 2 the others (KEEP). Per pixel this
  is the GS order result (the first breaking write wins, else the last keeping one), and the stencil remains the
  setup's "bit 7 == DATM" after the batch, so no new setup. Exact: the every-latch S=1 compare is identical with it
  on and off; gate 127/159, 1.7839% @6550 at S=1 and S=2. These were ~70% of shader-ROP primitives (95k -> 27k per
  300 latches on the hub); GPU time neutral (they were cheap shadow strips).
- Feedback where the texture reads only bits the draw does not write (T8H over the frame's alpha while RGB is drawn,
  the `73b` post pass, 1.8 ms at S=8): hardware path written (`PS2X_GSN_HWFB=1`, per-slot written-bit tracking
  `hwWrittenBits` so such batches take no barrier per primitive) but slower: 3.2 ms and 26 slow windows vs 1 on
  the S=8 replay, so off by default.
- S=8 heavy windows (latches ~1800-3000) are GPU bound at 15.7-16 ms per present. Breakdown at latch ~2400:
  hwDraw bb (texture from a CT24 target, post passes) 4.1 ms, hwDraw 52b (T8 host texture + CLUT) 2.7, hwDraw 7
  (untextured) 2.2, depthStore 2.0, shader-ROP 73b 1.8, dateSetup 0.9, hwDepthLoad 0.8. Next levers: decoded /
  hardware-sampled textures (gap 3: bb, 52b) and the depth ping-pong of two frame targets sharing one Z, from the
  16:9 duplicate-draw expansion (gap 6).

### Texture cache, phase A (audit gap 3) — 2026-11-08

- `PS2X_GSN_TEXCACHE` (default on, `=0` off): T8 pending uploads with an expanded CLUT (the `52b` states) are
  decoded once into an 8192 x 8192 RGBA8 image (`gsn.texCache`, 256 MB) and sampled from there: texflags bit 13
  = exact texel loads (sample 0 / S = 1, the same texels as the payload path), bit 14 = the host samples of a
  bilinear level 0 take one hardware bilinear tap (`sampleCache`, UV clamped to the entry's texel centres).
- Key: upload payload hash, expanded-table hash, reach rectangle (rounded to 16 x 16 blocks inside the upload),
  TBP/TBW, upload placement. Content enters on its second sight; misses are decoded on the GPU
  (`shaders/texcache.hlsl`, T8 or CT32 under the texture, the hostTexRead arithmetic) in a **prologue** command
  list: new RHI `Device::prologue()`, submitted ahead of the main list in the same vkQueueSubmit2, with a barrier
  before (WAR against earlier submits) and after. Shelf allocator; when full, the cache is dropped at the next submit
  that has not used it.
- What did not work: a 4096 x 4096 cache thrashed (92 resets / 1200 presents, 31k of 37k misses were evicted
  content); CPU decode of misses (the old DECTEX code) cost S = 1 107 -> 88-92 fps worst window even with the
  bigger cache, because almost all misses are content seen once or twice (CT32-layout uploads). GPU decode + second
  sight brought S = 1 back to 106 (baseline 106-107).
- Results (replay, gs_20261105_150328): gate 127/159, 1.7839% @6550 at S = 1, 2, 4, 8 (unchanged). S = 8 heavy
  window 16.0 -> 15.0 ms GPU per present (hwDraw 52b 2.7 -> 1.74 ms); S = 8 full stream worst window 60.0 fps,
  0 slow windows (55.5-59 and 4-5 before); heavy windows 63-64 (59-62).
- Not yet: memory textures (51b/71b, needs a VRAM write epoch per page), CT24 target textures (bb, already
  hardware-sampled; its 4.1 ms is fill), T4 and non-expanded CLUTs.

### Audit gaps 4-7 — 2026-11-08

- Gap 4, pipeline prewarm. The RHI keeps a VkPipelineCache in a file (`Device::loadPipelineCache` /
  `savePipelineCache`). The backend lists every draw pipeline it created (kind, variant, topology, ROP key, hw key)
  in `gsn_pipelines.txt`; the cache is `gsn_pipeline_cache.bin`. Both live next to the executable: the working
  directory is the disc. `PS2X_GSN_PIPELINE_CACHE=0` turns them off; another value names the directory.
  - At start, the listed pipelines plus the base set are created on up to 8 worker threads (`prewarmPipelines`).
    Descriptions are built by `drawDesc` / `hwDesc`, shared with the lazy path.
  - Saving: after the prewarm, at most every 10 s while new pipelines appear, and at shutdown.
  - Replay S=8: the second run prewarms 137 pipelines in 14 ms and creates none during the stream.
- Gap 5, the GS thread does not wait on the GPU.
  - The shared present no longer waits for the previous present's fence. Frame hashes (the distinct-frame
    statistic) go to a ring of 4 slots and are read when their fence is done (`harvestHashes`); there is a wait
    only when a slot is reused 4 presents later. `PS2X_GSN_PRESENT_WAIT=1` restores the old wait for triage.
  - FINISH (register path and `Sync(Finish)`) submits the work without waiting; guest reads of GS memory wait on
    their own paths. Reset still drains.
  - Replay: finishes 300 -> 0 per 300 presents; distinct_frames unchanged (6884).
- Gap 6, depth move instead of ping-pong (`PS2X_GSN_DEPTHMOVE=0` off).
  - Case: two frame targets share one Z (the 16:9 surfaces), and the other pair holds newer depth.
  - Before: the D32 rectangle was stored to the Z words and loaded back. Now it is copied D32 -> D32 inside
    `depthAtlas` (`hwMoveDepth`, new RHI `copyImage`, depth aspect only).
  - Only when nothing else needs the words and the source rectangle covers the destination pair's.
  - S=8 heavy window: 15.04 -> 14.50 ms GPU per present (depthStore 1.67 -> 1.12, depthLoad 0.80 -> 0.35, copy 0.50).
  - Full stream worst window: 62.4 -> 63.9 fps.
  - What remains: 3 stores per present forced by compute (the guest copies of the elided 16:9 guest Z), and the
    shader-ROP Z reloads (AD, partial masks, AA lines: gap 2 coverage).
- Gap 7, part 1: the native renderer is the runtime default.
  - `PS2X_GS_BACKEND=parallel` selects paraLLEl-GS, which is also the fallback when native finds no Vulkan device.
  - The host menu's Renderer option and the targets default follow.
  - Still open: the D3D12 / D3D11 RHI backends.
- Gates: 127/159, 1.7839% @6550 at S=1/2/4/8 after each of gaps 3, 4, and 5+6.
- S=1 speed: an interleaved A/B with the new features off and on gives the same result (worst window 77-96, wall
  34.5-36 s both ways). The machine was slower at this point than at the 106 fps baseline (wall 31.9 s), so the
  absolute number is not comparable.

### Partial depth stores and memory textures in the cache — 2026-11-08

- Partial depth stores for guest copies (`PS2X_GSN_PARTIAL_STORE=0` off).
  - The guest-copy compute of an elided 16:9 guest Z used to force a full store of every newer pair on that Z.
  - Now `materializeGuest` stores only the rectangles it copies (shifted +86 in x, the wide atlas origin) with
    `hwStoreDepthRects`. The pair stays newer, and `bindCompute` gets no read mask for that target.
  - S=8 heavy window A/B (same build): 15.98 -> 14.92 ms GPU per present. depthStore 1.28 -> 0.33 ms; full stores
    1200 -> 300 per 3000 presents (900 partial).
- Memory textures in the cache (`PS2X_GSN_MEMTEX=0` off): T8 / T8H read from GS memory through the expanded
  CLUT (variants 51b, 71b) now use texture cache entries as well.
  - Key: the texture address and layout, its reach rounded to 16 x 16 inside the texture, and the table hash.
  - Validity: no block of the rectangle written after the decode clock (`unchangedSince`). Draws are tracked by
    page; transfers by block, plus a new per-page transfer clock `pageXfer`.
  - Decode: `texcache.hlsl` memory mode (stride bit 30; GS memory at binding 2). It runs in order in the command
    list after a barrier, not in the prologue, because earlier draws and resolves of the same submit must land
    first. A stale entry is decoded again in place.
  - Admission: content enters on its second sight. An entry that goes stale three times with fewer than two uses
    in between stays on the memory path until the cache is dropped.
  - State memo: keyed on the newest write clock of the texture's pages (`memTexFind`). A lookup that sees that
    stamp at the current clock moves the clock forward, so a later write always changes the key.
  - draw.hlsl: the cache paths (texflags 8192 / 16384) accept every source except a render target.
  - Stream to latch 3100: 107k hits, 3951 decodes, 3187 re-decodes (about one per present), 162 dead entries,
    42k decoded texels per present.
  - S=8 A/B: 51b 0.567 -> 0.527 ms, 71b 0.442 -> 0.393 ms per present. Total 19.84 -> 19.12 ms; that run had
    OUTPUT_SCALE=8, so scanout was 3 ms. A small gain: these draws are fill-bound at S=8, not fetch-bound.
- Gates after each part: 127/159 @1.7839% at S=1/2/4/8. S=1 interleaved CPU A/B (MEMTEX 0/1, stop 7900): CPU
  95.6/96.0 s and 104.3/102.1 s, worst window 32.2/32.4 and 22.8/23.9 fps. That is no worse; the machine state
  is noisy.

### Shader ROP path reduced to feedback only — 2026-11-08

Goal: as few shader-ROP primitives as possible, accepting a small accuracy loss. Stream to latch 7900, shader
primitives before: AA1/dither 160655, partial mask 30540, C = Ad 19475, AA1 lines 4118, feedback 23928. After:
feedback 23928 only.
- AA1 on the hardware by default (`PS2X_GSN_HWAA=0` off). The coverage is the source alpha; a feathered pixel of a
  Z-writing state is dropped. Gate unchanged.
- AA1 lines that write Z: same key without the depth write (`PS2X_GSN_HWAALINE=0` off).
- Partial-byte frame mask (`PS2X_GSN_HWPARTMASK=0` off): a byte with at most 4 masked bits is written whole, else
  kept. Trap: the game's only case is fbmsk 0x80000000 (alpha bits 0-6 drawn, bit 7 kept), rop c5, alpha 48/80.
  Alone: gate unchanged at S=8 (127/159).
- C = Ad on a 32-bit frame (`PS2X_GSN_HWAD=0` off): the hardware shader reads the destination alpha from the atlas
  storage view and blends as with C = As. Only when the draw does not write alpha.
  - Trap (every 400th primitive, `PS2X_GSN_ADTRAP=N`): the game's case is alpha 0x54, (Cs - Cd) Ad + Cd, Ad 0..255.
    Most pixels are 0 or below 0x80; a menu window has 0x80 over 20k pixels.
  - Hazard: alpha written through the attachment since the last barrier is not visible to the storage read. The
    partial-mask draws write the alpha these draws read. Without a barrier the gate fell to 40/159 at S=8. Now a
    C = Ad state whose frame target got alpha writes in this scope ends the scope (`stateAd`, `adBreaks`, 300 per
    3000 presents).
- Gates (all on): 126/159 @1.7881% at S=1 and S=8 (was 127 @1.7839%): one frame left the budget.
- GPU A/B, S=8 (OUTPUT_SCALE 8), all four off vs on: 19.25 -> 18.57 ms per present.
- Feedback (73b: a T8H texture over the frame's own alpha, RGB drawn) stays on the shader ROP by default.
  - `PS2X_GSN_HWFB=1` puts it on the hardware: 0 shader primitives, but 18.57 -> 20.07 ms.
  - 73b costs 3.17 ms on the hardware vs 0.13 + 1.75 ms in the two shader passes.
  - Without atlas reads (EXP 4096) it still costs 2.85 ms, and 2.77 ms without the CLUT decode as well. The cost is
    the hardware draw's fill at S=8 (dual-source blend on a storage-usable RGBA8 attachment), not the read of its own
    pixel. Next: find why that fill is slower than the shader pass 2 for the same samples.

### Feedback on the hardware, C = Ad above 128, hardware MSAA — 2026-11-08

- **No depth export when unused (`PS2X_GSN_HWNZ=0` off).** The hardware PS always wrote SV_Depth, which turned the
  early depth / stencil tests off for every hardware draw. A second PS build without the export is used when the
  draw's Z comes from the rasterizer. S=8 GPU 18.64 -> 17.62 ms per present.
- **Feedback (73b) on the hardware by default (`PS2X_GSN_HWFB=0` off).** With the early tests back, the glow costs
  about what the two shader passes did. Shader-ROP primitives on the stream: 0 (shaderPrimWhy all zero).
- **C = Ad with Ad > 128 (latch 1650 fix).** The GS factor Ad/128 can exceed 1, making Cd (1 - f) negative; the
  hardware blend factor clamps at 1. For those pixels the shader reads the atlas word once (Cd and Ad), blends
  exactly (A - B) C / 128 + D with the colour clamp or wrap, and sets the destination factor to 0 (1 for
  Cs - Cd + Cd forms). A C = Ad state whose target got hardware writes in the scope under its rectangle
  (`hwWrittenRects`, 64 per target, then whole) ends the scope first. Gates back to 127/159 @1.7892% at S=1/8.
- **Hardware MSAA (`PS2X_GSN_MSAA` 1/2/4/8, host menu "MSAA (resolution x1-x2)", restart).** shaders/msaa.hlsl.
  - The R32 atlas stays the truth. Hardware scopes draw into `msColor` (RGBA8, N samples) and the multisampled
    D32S8 depth atlas.
  - Resolve (compute, average of the samples, rounded) when a hardware scope ends, only over each written target's
    drawn scissor bounds (`msRect`): 70M -> 1.9M host pixels per present at S=1.
  - Load (fullscreen triangle, scissor = target) before a hardware draw into a stale target. Stale: atlas writes by
    compute (loads, copies, shader-ROP passes), depth stores, target (re)allocation, image re-creation.
  - Depth stores read sample 0 (`msStorePipe`).
  - Sample-point shift: with MSAA the geometry moves -0.5 host pixel (push.blocks bit 20, not points/lines) so
    integer GS edges fall on pixel edges; the PS moves its interpolants back by -0.5 (ddx + ddy). Without it every
    sprite / HUD edge was half-covered (gate 14.7%); with it the HUD is exact.
  - Only at S <= 2 and while colour + depth fit 4 GiB (12 bytes per sample); above that S x S supersampling covers
    the edges. `[gs:native] MSAA Nx` reports the count in use.
  - Gates (AA differences on 3D edges are expected): S=1 4x 28/159, S=2 4x 36/159. Default (off): 127/159.
  - GPU S=1: 10.4 -> 12.0 ms per present at 4x.
- **Shader ROP status.** 0 primitives on the stream. The ROV path stays for cases the game does not hit here:
  16-bit or memory frames (reason 0), non-Z24 depth formats (5), frame == Z (13), C = Ad on a 16-bit frame (7).
- **Seams** reported by the owner at 1x and up: not reproduced on the replay yet; needs a screenshot to locate.

### Hub slowdown at S=8: glow on the hardware, sample sets, partial DATE setups — 2026-11-11

- **Owner report:** S=8 stuttered in the hub after feedback (73b, the glow) moved to the hardware. Before, on the
  shader path, it did not. Shader feedback stays off: the fix is on the hardware path.
- **Cause 1, the glow draw (3.2 ms vs 1.9 ms on the shader path).** The hardware PS picks the GS-exact path at sample 0
  of each GS pixel and the texture unit elsewhere. At S=8 every wave holds sample-0 lanes, so every wave ran both
  paths. The texture unit everywhere costs 1.8 ms but breaks the gates (S=8 2/159).
  - Fix: stencil bit 7 marks sample 0 of each GS pixel (`hwSample0Mask`, once per depth atlas). DATE keeps bits 0-6
    (generations wrap at 127).
  - Textured draws at S > 1 without MSAA run as two draws over that bit: `kHwSetRest` (texture unit) and `kHwSet0`
    (GS-exact). push.blocks bits 21-22 carry the set; the early stencil test culls the other set.
  - Applies to render-target textures only (`kVariantHwTex`): for the other textured draws the second draw costs
    more than it saves (52b +1.3 ms). `PS2X_GSN_HWSET=0` turns it off.
  - Glow 3.24 -> 2.22 ms.
- **Cause 2, DATE setups (1.07 ms per present).** Every setup follows an alpha write by an untextured draw (variant 7)
  between DATE draws. In the hub this alternates with the glow sprites, so the hardware glow added 4 full-target
  setups per frame (640x448 GS pixels x 64 host pixels each).
  - Fix: hardware alpha writes into the setup's frame record their rectangles (`dateDirty`, up to 16). The next DATE
    draw redoes the setup only there: clear to 0, then the current generation where alpha bit 7 == DATM. This applies
    while the rectangles cover under half the target; otherwise the whole setup runs.
  - `PS2X_GSN_DATEINC=0` turns it off.
  - Setups 1.07 -> 0.48 ms per present (full setups 11223 -> 3741 on the stream).
- **Result in the hub windows (S=8).** Glow + setups on the hardware: 2.25 + 0.48 = 2.73 ms. Shader feedback: 1.88 +
  0.88 = 2.76 ms. Gates 127/159 @1.7892% at S=1/8. shaderPrimWhy all zero.
- **Measuring.** Whole-frame GPU totals drift by 1-1.5 ms between two processes, even in windows the change does not
  touch. Compare per-pass timings (`[gsn:gputime]` lines) per 300-present window, never the totals of two runs.
- **Ruled out:**
  - an RGBA8 colour attachment (`PS2X_GSN_HWCOLOR=1`, opt-in, no gain);
  - `[earlydepthstencil]` alone;
  - the C = Ad atlas read in the glow (no change with it replaced);
  - splitting by discard (slower).

## Review item 1: clears as attachment clears, lean flat shader measured (2026-11-12)

Input: notes/native_hw_renderer_review.md (untextured class 7 = 1.94 ms at S=8, one full-screen colour + Z clear
per present drawn as a sprite).
- **Attachment clears (on, `PS2X_GSN_HWCLEAR=0` off).** A hardware sprite with no texture, blend, alpha / depth /
  destination alpha test, fog, AA1 or frame mask, all four channels written and edges on whole GS pixels becomes
  `rhi::CommandList::clearRect` (`vkCmdClearAttachments`, colour and, with a Z write, depth; stencil kept) on its
  rectangle inside the scissor and the target. All bookkeeping (targets, pairs, DATE, msRect) runs as for the draw;
  only the GPU command changes. GPU time tag `hwDraw variant=fff`. Stats: `clears=` on the `hwRop` line
  (293 per 600 presents on the stream).
- Gate S=8 (OUTPUT_SCALE 8): 127/159 @1.7892% @6550, unchanged.
- GPU S=8 (gs_20261105_150328, per 300-present window, mean / heavy): variant 7 1.427 -> 1.096 / 1.92 -> 1.59 ms,
  clears 0.198 ms: net -0.13 ms per present. Worst window 62.9 -> 63.3 fps @5159.
- **Lean flat shader: not worth it.** Timing ceiling (temporary PS2X_GSN_EXP bit 30: untextured hardware draws
  output the vertex colour, nothing else): variant 7 1.096 -> 1.089 ms. The class is bound by colour / depth
  writes and blending at S x S samples, not by the shader; the experiment was removed.
- So the rest of class 7 (flat fades) only shrinks with fewer samples (coarse shading or a lower-rate pass),
  not with a cheaper shader.

## Glow and post-pass shader ceilings (2026-11-12)

Temporary PS2X_GSN_EXP bits (removed again): render-target textured hardware draws output the vertex colour, no
texture or GS maths; bit 30 the T8H ones (glow, 73b), bit 31 the others (post passes, bb). S=8, stream
gs_20261105_150328, per 300-present window, same build:

| pass | base mean / heavy | ceiling mean / heavy | shader share (heavy) |
|---|---|---|---|
| glow 73b | 1.77 / 2.34 ms | 0.72 / 0.95 ms | 1.4 ms (60 %) |
| post bb | 2.81 / 4.68 ms | 1.46 / 2.36 ms | 2.3 ms (50 %) |

Worst window 65.0 -> 68.8 fps (glow ceiling) / 69.0 fps (post ceiling) @5159. Unlike class 7 (flat sprites, no gain
from a constant shader) both passes are half or more shader: a cheaper per-fragment path pays here. What is left at
the ceiling (write, blend, the two sample-set draws over the stencil) stays.
Next: glow through a CLUT pre-pass (one hardware tap instead of four CLUT reads, no feedback read of the atlas).

## Glow through a CLUT pre-pass (2026-11-12, on, `PS2X_GSN_GLOWLUT=0` off)

- **What.** A hardware draw sampling a render target as T8H with an expanded CPU CLUT, bilinear, host samples
  (texflags bits 10 + 11, new bit 15): `glowPos` converts the box the wrap mode reaches inside the target (hwBox,
  at the host scale) once with compute `gsn.glowLut` (shaders/glow.hlsl: atlas alpha byte -> expanded CLUT ->
  RGBA8) into its own image `glowImg` (made at the first conversion, the first box rounded up to 1024, max 8192;
  a stand-in 8x8 before). Draw pipelines have texture slot 1 (binding 17) for it. draw.hlsl `sampleHw` then takes
  one hardware bilinear tap at `hc - lo + 0.5` instead of GatherAlpha + four CLUT lookups. Sample 0 keeps the GS path.
- **Validity.** Memo: box position and size, CLUT content hash, `dirtyGeneration`. The conversion takes its own
  barrier and records the generation after it. Any later write of the sampled bits comes after a barrier (draw of
  them then a sampler: targetPrimitive hazard; compute / copy: bindCompute or the next scope's barrier), so a
  generation change is the only invalidation needed. drawStateIndex keys its memo with `glowGen` for T8H target
  textures, so a new generation reaches buildDrawState.
- **Stream.** One conversion per frame (5472x3328 texels at S=8); the four blur sprites share it. Fallbacks 0.
- Gate S=8: 127/159 @1.7892% @6550, unchanged.
- GPU S=8 (per 300-present window, mean / heavy): glow 73b 1.772 -> 1.390 / 2.34 -> 1.83 ms; conversion (compute
  other) +0.17 / +0.2..0.4 ms; total 9.52 -> 9.10 / 14.06 -> 13.55 ms. Worst window 65.0 -> 66.9 fps @5159.
- What is left of glow over its ceiling (0.72 / 0.95): DATE stencil, blend, the per-fragment GS maths.

## C = As above 128 from the vertex (charge bar glow) — 2026-11-14 (`PS2X_GSN_ASEXACT=0` off)

- Same overshoot as C = Ad > 128, with the vertex alpha: (Cs - Cd) As + Cd with As 0xFF is Cs * 2 - Cd on the GS;
  the hardware blend clamps the destination factor and gave Cs * 2 (the Toma / Cyrille charge bar turned white).
- States: hardware, ABE, C = As (`cm == 0`), alpha from the vertex (no texture or TCC 0), a form scaling the
  destination (`dKc != 0`, not Cd (1 + C), no reverse subtract) -> ropflags bit 8, `stateAs`. hwKeyOf2 keeps
  Cs - Cd forms off kHwSrcA for them.
- Per primitive: any vertex alpha above 0x80 (`asOver`) -> no run; `asHazard` = hardware writes since the last
  barrier under the primitive's rectangle (`hwWrittenUnder`) -> scope end + barrier (counted in adBreaks). draw.hlsl
  reads Cd from `atlas[atlasPixel]` and uses the exact branch of C = Ad (floor((A - B) C / 128) + D, factor 0 or 1).
- Debug: `PS2X_GSN_ASTRAP=1` prints `[gsn:astrap]` groups (ALPHA, PRIM, FBP, TBP0, max alpha, prims, barriers, px).
- Results (log.md 2026-11-14): closer to paraLLEl on 186 compared latches, further on none beyond +7 display pixels,
  gate unchanged, GPU +0.3..0.4 ms per present in the heaviest effect window at S=8.
- Replay tool: `--dump-records lo:hi file` writes raw records (header + payload) for offline GIF / register reads.
