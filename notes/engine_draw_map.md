# Engine draw path — map for engine-level HLE (static RE, 2026-11-14)

Goal: find where the game says "draw this" above the VIF / GS level, so a later HLE can hand the native renderer
meshes, matrices and materials instead of VU1 programs and GS packets. Addresses: notes/functions.md, section
"Engine draw path". Source: full Ghidra decompile (`tools/ghidra/DecompileAll.java` on the existing SFEXA project,
read-only; output `C:\sfexa\decomp\<addr>.c`) plus the direct-call graph (`C:\sfexa\movie_tools\uptree.py <addr>
[depth] [-d]`). Static only: nothing here was measured in a run.

## The three ways the game draws

Everything that reaches VU1 goes through one packet library (0x12E000..0x131000, context [gp-0x6EEC]). Above it
there are three interfaces.

1. **Models (prebuilt packets).**
   - At load, 0x19DD30 compiles each model. Every mesh part becomes a ready VIF packet ("PXVB"): 24 builders,
     chosen by vertex format (flag bits 2 / 3, 0 / 1 / 2 / 4 weights per vertex) and one context bit.
   - Per frame, 0x1914B0 (whole model; 0x191150 one node; 0x191740 a layer range) walks the nodes:
     - builds the node matrix (plain, billboard or axis billboard);
     - culls by bounding box;
     - uploads local-to-screen to VU1 0x1FC and, for lit parts, the light matrix to 0x3F8;
     - per part: binds the material's VU1 program, then chains the part's packet by DMA ref (0x1912D0);
     - skinned parts first load up to 28 bone matrices to VU1 0x180 + slot * 4 (0x191390).
   - ~45 direct callers of 0x1914B0 (characters, map objects, effects models), plus calls through the scene
     vtable.
2. **Immediate vertex batches.**
   - 0x12EBE0 starts a batch: GIF tag + count into VU1 0 / 0x200; vertices as floats, e.g. particles use 3 qwords per
     vertex: UV, world position, colour. 0x12EC00 (MSCNT) ends it; 0x12EBA0 (MSCAL 0) starts the bound program.
   - Used by ~200 functions in 0x1C7000..0x354000: particles (0x274D90), effects, UI, menus, text.
   - The VU1 program still transforms these (world positions), so they are not 2D GS sprites at the EE level.
3. **Raw GS state and data.**
   - GS register cache 0x461520 (22 A+D registers per context), flushed by 0x12F8A0.
   - Raw qword copies 0x12F9F0, texture / CLUT uploads (0x198E40.., 0x1A7B70..).
   - Frame-buffer effects: 0x28A980, 0x28ACE0, 0x28BCA0 (see the distortion and illumination sections in
     functions.md).

## Shaders = VU1 programs chosen per material

- Material -> shader index: 0x1A50E0, through a material object vtable (+0x2C) or a hook (0x481A58).
- Shader index -> program: table 0x3CF7B0, 122 entries.
  - Entries 0..79 form eight groups of ten: four families (codes 0x0x, 0x3x, 0x1x, 0x2x), each with and without
    0x10000. A group holds 8 variants plus one special code (0x8000001x / 0x8000000x).
  - Entries 80..121 are mostly empty, plus specials 0x80000000..0x80000003, 0x80000020, 0x80000021.
  - What the families and 0x10000 mean (lighting, fog, skinning, vertex format) is not confirmed yet.
- Program code + vertex-format flags -> one of 12 tables at 0x3AAF40..0x3AB840 -> ~200 distinct VU1 program packets
  (MPG blocks in 0x357F00..0x3A7000).
- This explains the 780 code images vu1recomp sees: different combinations of these packets resident in VU1 code
  memory, not 780 different shaders.

VU1 data memory layout used by the engine (from the upload helpers):

| VU1 qword | Content |
|---|---|
| 0x000 / 0x200 | Double-buffered input: GIF tag header + vertices (BASE 0, OFFSET 0x200) |
| 0x180 + 4 * slot | Bone matrices, slots 0..28 |
| 0x1FC | Local-to-screen matrix (4 qw) |
| 0x3F0, 0x3F4 | Two 4-qw blocks (kinds 2 and 3 of 0x12E620; meaning not read yet) |
| 0x3F8 | Light matrix (8 qw), or light 0x3F8 + 0x3FC |

## What this means for engine-level HLE

- **The cut point exists.** For models it is per part:
  - inputs: matrix, bone palette, material / shader index, prebuilt part.
  - The part's source data (positions, normals, indices, strips) is in RAM at load (0x19DB30 input), so a host-side
    mesh cache keyed by the part can be built once.
  - Immediate batches are already "world vertices + state", a natural host draw call.
- **Blocker 1 (draw path) is resolved at the map level:** three interfaces, not 240 unrelated packet writers.
  - The 240 call sites of the begin / end helpers are mostly immediate batches inside effect and UI code, all through
    0x12EBE0.
  - They need one HLE of the batch API plus the bound program, not 240 hooks.
- **Blocker 2 (VU1 program meaning) is narrowed:** ~200 programs.
  - The shader index table gives the families; what each family computes is still unread:
    - lighting model;
    - fog;
    - environment / UV generation;
    - clip and output format.
  - That is the next piece of work: read one program per family, starting with the family the heaviest scene uses.
- **Camera:** the view matrix is held in VU0 vf15..vf18 (0x1AC520) and near / far at 0x4936B0 / 0x4936B4. An HLE
  reads the camera from there, not from GS output.
- **Still unmapped:**
  - the frame-buffer post-effect producers in full;
  - the per-scene draw order inside 0x1B6DF0;
  - the 0x3F0 / 0x3F4 blocks.

## Measured: per-frame counter (PS2X_DRAWSTATS=1, 2026-11-14)

`overrides/sfexa_draw_stats.cpp`, off by default. Every 10 s of host time it prints `[draw:stats]` per-frame averages:
- calls of the model entries, parts (0x12FF50, qwords = PXVB packet size), batches (0x12EBE0, qw = verts * qw/vert + 2),
  custom packets, raw copies, GS flushes;
- the 16 busiest shader indices (value of 0x493620 when the part / batch starts);
- the 12 busiest batch callers (ra).

Shader table entries are 8 bytes {type, code}: type 0 -> 0x12DE60(code | flags), type 1 -> custom packet 0x12EB90.
The flags word (0x493624) is not counted yet.

Cold runs (ee_test, native, 60 fps):
- A: New Game route, 300 s;
- B: memory-card route to the Fortress field, 90 s;
- C: the same as B without the variable.

| Window | Models | Parts (qw) | Skinned parts | Batches (qw) | Raw (qw) | GS flush |
|---|---|---|---|---|---|---|
| A #5 (story / field) | 48.7 | 287 (127.8k) | 48.4 | 630 (10.2k) | 367 (770) | 147 |
| A #20 (story peak) | 52.5 | 319 (125.8k) | 43.0 | 724 (11.3k) | 466 (968) | 105 |
| A #26 (layer draws 36/frame) | 39.3 | 201 (167.0k) | 39.0 | 342 (5.0k) | 359 (861) | 154 |
| B #3 (field) | 24.0 | 375 (141.3k) | 19.3 | 487 (7.6k) | 203 (438) | 57 |
| B #9 (layer draws 105/frame) | 15.0 | 758 (265.7k) | 13.3 | 211 (3.6k) | 512 (1383) | 57 |

The scene of A #24..30 and B #8..9 is not identified: the run has no scene marker beyond `[sfexa:aspect]` states.
B #9 differs from C at the same time, so the two pad routes diverged near the end.

Findings:
- **Models carry the traffic.** Part packets are 10..70 times the qwords of immediate batches in every window.
  Batches are many (200..750 per frame) but small (~14 qw each).
- **Only four shader indices draw models:**
  - 0 (code 0x0);
  - 10 (code 0x30);
  - 20 (code 0x10);
  - 40 (code 0x10000).
  Indices 120 / 121 (codes 0x80000020 / 0x80000021) appear only with a few small batches. Nothing else from the
  122-entry table showed up in these routes.
  - Field (A #5): 0 has the most parts (197 / frame, 42.6k qw), 20 and 10 have fewer but larger parts (35.7k / 31.4k qw).
  - Layer-draw scenes (A #26, B #9): 40 dominates (B #9: 740 parts, 243k qw).
  - So the families of codes 0x0, 0x10, 0x30, 0x10000 are the first VU1 programs to read. The real program also
    depends on the flags word and the vertex-format table chosen in 0x12DE60, which the counter does not split yet.
- **Batch producers** (ra -> function):

  | Function | Batches / frame | Where | What |
  |---|---|---|---|
  | 0x2B9DF0 (called from 0x2BB820) | 190..240 | every scene | Binds shader 40 itself; draws 4-vertex quads, 3 qw per vertex, on a grid of cells around an object, filtered by a bitmask. Meaning not read. |
  | 0x274D90 (particles) | 284 | field windows | |
  | 0x2DC3F0 | 57 | A #26 only | |
  | 0x1EFEB0, 0x277C70, 0x2CEEC0, 0x2E8960, 0x1C7060, 0x3506C0, 0x351730, 0x2B97B0 | 1..22 each | | |

- **Cost of the counter:** B and C both hold 60 fps with no late swaps. Max frame times: B 64 / 28 ms, C 87 / 28 ms
  (load spikes in both). C prints no `[draw:stats]` lines.

## Next steps (in order)

1. Done: opt-in counter, results above.
2. Read the VU1 programs of the four measured families (codes 0x0, 0x10, 0x30, 0x10000; split them by the flags
   word 0x493624 first); write down their input layout and maths.
3. Prototype: one model family drawn by the native renderer from the HLE inputs, compared with the GS path at 1x.

## Native rigid geometry, 2026-11-18

- `overrides/sfexa_native_mesh.h` assembles vertices and primitive ranges from the source indices
  and CPU attribute arrays used by the game's model loader. The decoder accepts the rigid position +
  normal and position + RGB layouts, each with optional UV. A separate alpha array, when present,
  is indexed by position. Primitive ranges retain triangle-list, strip, and fan boundaries.
- For the existing `heap_first_vu_auto_20261115_185318.bin.pressure.bin` EE RAM dump, the probe
  recovered 54 rigid textured normal parts (`flags=0xB`) from relocated PXGB nodes. The source rows
  reconstructed all 54 corresponding PXVB payloads byte for byte, and the C++ decoder matched
  the position, normal and UV bytes and topology of all 7,134 vertices. The other rigid layouts
  were checked with synthetic inputs. This is a geometry-input comparison before transformation,
  clipping and rasterization.
- The C++ decoder also accepts a relocated PXGB node and its source part directly from EE RAM.
  It reads the packed index block and expands position, normal, and UV from numeric encodings 0–6.
  All 54 parts matched again with `/O2 /fp:fast /arch:AVX2`. Affine encodings round the product to
  float before adding the bias. Rigid vertex-color input also reads raw RGB and optional
  per-position alpha from PXGB. The expanded load comparison matched 323 parts and 56,768
  vertices: 54 textured normal, 264 textured color and five untextured color. Two more textured
  color source records were decoded but did not yield an independently matched compiled node
  in the capture.
- The load boundary is 0x19DB30, which has the source node pointer and returns the compiled node.
  The source parts start at node +0x1C, the compiled parts at compiled node +0x04. Both arrays
  use 0x30-byte records in the same order. The decoder now expands the node's shared attribute
  arrays once and returns each supported mesh with its compiled part address and material slot.
  In the same dump, the compiled part addresses were recovered independently from the PXVB
  references, and the loader matched all 54 with byte-exact geometry.
  The runtime bridge installs at the entry of 0x19DAC0 with return PC 0x19DC20, after all
  part records exist and before temporary attributes are freed. The original source and compiled
  node addresses are still in s4 and s1 at that call. This works when the caller previously
  yielded inside the part loop because it uses restored guest registers. The bridge is compiled
  against runtime headers and is installed by a mesh receiver when one is available.
  0x1A0FE0 sees one source part and builder context, without the source node pointer. At draw,
  0x191020 has the current local-to-screen matrix, including matrices updated by the 60 FPS hooks.
  0x1912D0 resolves material and can leave the previously bound program active. It emits MSCAL
  before submitting the PXVB at 0x12FF50, so that last call alone is too late to bypass both.
  Native submission needs both the live transform and material and the correct ordering relative
  to queued DMA/GS work. Compare GPU output at 1× before switching a family to native submission.

## First host vertex shader

- Shader index 0 with unmodified program flags resolves through 0x3AAF40 to 0x358770. Its MPG body
  starts at packet +0x20. Instruction pairs 42–45 transform the position with the four columns at
  VU1 0x1FC. Pairs 49, 53, 57 and 61 divide by W and apply the projection scale and offset from
  0x2DA. EE 0x12E5F0 keeps the latter two vectors at 0x461500 before upload.
- The rigid lit Vulkan vertex shader implements the transform in homogeneous clip space as well
  as the normal-light and UV math. It uses the regular Vulkan perspective interpolation for UV
  and screen-linear interpolation for color and fog. It compiles to Vulkan SPIR-V with the pinned
  DXC. The program's GS backface/outcode decisions and subpixel quantization still need comparison
  at the actual draw boundary, especially for near-plane and screen-edge geometry.
- Added an opaque MODULATE fragment shader and a triangle-list adapter for the native RHI.
  An offscreen draw on the RTX 4070 Ti SUPER used a 24-vertex textured-normal mesh from the
  capture, expanded to 12 triangles. Vulkan readback gave the predicted RGBA at all 1,305
  covered pixels. A second draw of the same geometry behind the first used a different color
  and was rejected by the depth attachment. The test supplied its own texture, projection and
  light data. The Vulkan validation layer was unavailable on this PC.
- The draw uniform builder reads game matrix, material, lighting, UV/fog, and projection data
  from EE memory and maps GS XYOFFSET to the target's clip coordinates. It was exercised with
  values from the dump. Shader index 40 with flags 0 resolves to the prelit path at 0x35AE80,
  which copies input RGBA instead of calculating light. The same Vulkan pipeline validated
  this mode using controlled packed vertex colors. The live texture/state and draw receiver
  are still awaiting integration.
- The EE draw receiver snapshots those arguments as the game copies them, by packet context.
  At the specific rigid draw call into 0x12EBA0, the compiled part is in s0 and the resolved
  shader and flags are at 0x493620/0x493624. The receiver forwards complete state for base
  flags-zero shader 0 or 40 with the corresponding textured rigid vertex format. The original
  calls continue while the Vulkan receiver is being prepared. The receiver's state is transient
  and must be cleared when the renderer invalidates its model cache or the game loads a state.
- The Vulkan pass now has a reusable entry point in `overrides/shaders/sfexa_rigid_pass.h`.
  It uploads mesh geometry once, records ordered draws with explicit textures and color/depth
  attachments, and returns the uniform buffer for retention until the submission fence.
  Both previous GPU readback checks now exercise this pass. The pass uses the RHI directly
  and has no GS queue dependency.
- Native texture binding can start from the 0x1AA9A0 material lookup: each 0x28-byte result
  has source image and palette record pointers at +0x20/+0x24. 0x1AA5D0 and 0x1AA700 upload
  the two records independently. The uploaded format can differ from the sampled format,
  so a native decoder must account for that case before accepting such draws.
- The native decoder reconstructs RGBA from the source image and palette, including indexed
  textures uploaded as CT32. The resolved record reaches 0x12FA70 in a0 from 0x1A7B70.
  The rigid receiver tracks this binding by packet context for TEX0_1. Other callers of
  0x12FA70 replacing TEX0_1 invalidate the tracked binding. This covers the observed binder,
  and additional register write paths need auditing before enabling live draw replacement.
- Engine frame submission can use `0x1A2360` entered from the main loop (return `0x1A3F74`).
  The rigid receiver signals frame end here before DMA synchronization and the VBlank wait.
  It also provides the EE memory span at each draw for copying the resolved texture data.
- `overrides/shaders/sfexa_rigid_frame.h` joins the loader's compiled part handles to
  draw records and records one Vulkan color/depth pass per submission. The frame keeps
  queued meshes and copied texture data alive across guest memory changes. The caller
  supplies render targets, viewport, scissor, sampler and fog state. Texture snapshots
  and uploads are per draw in this version, and frames retire serially.
- The full-scene viewport can be read from the projection snapshot made by `0x1ABCE0`.
  Its screen origin is (1792, 1840) in engine coordinates. The helper accepts the full
  512x416 or expanded 684x416 projection and declines other rectangles. The depth range
  is currently Z24, as measured for the captured world target.
- The Vulkan pass can render into the existing `gsn::OutputFrame` scanout image and
  signal the window consumer's ready semaphore. Reuse waits for the previous ready or
  release signal. The image remains in GENERAL layout. The runner still needs to
  publish this frame and coordinate command-list ownership on the shared device.
- `patches/sfexa-native-presentation.patch` adds a window-frame source backed by a single
  published GPU frame. The window wakes on publication or clearing and keeps its frame
  reference until replacement. A staged copy of the runtime compiles with this patch.
  The Vulkan producer still needs to call the publication API from a valid device owner.
- `overrides/shaders/sfexa_native_scene_preview.cpp` is the opt-in producer for that handoff.
  It uses stable scanout slots, renders accepted MODULATE draws at frame end and publishes
  the ready image. It refuses activation when Native GS owns the producer command list.
  The preview uses the full main-camera viewport, basic TEX1 filtering and clamp-to-edge.
  Fog, custom clamp, mip levels and other material paths need parity work before use in gameplay.

## Removing the GS / VU1 / VIF1 / GIF path: gap map (2026-11-18)

Target: every frame is produced by the native engine-level renderer; VU1 programs are not run, VIF1/GIF DMA is not
consumed, no GS emulation (Native GS or paraLLEl) in the runner. Nothing below is removed until each row is native
and passes its image check against the current Native GS output ("no worse than before"). Status from this file and
notes/log.md; nothing new was measured for this table.

| # | Producer | Native status | Missing before GS removal |
|---|---|---|---|
| 1 | Rigid model parts, shader 0 / 40, flags 0 | Opt-in preview: geometry, transform, light, texture, fog, TEST 0x5000D, ALPHA 0x44 | Shader 10 (0x30), 20 (0x10), non-zero flags words; untextured colour layout; mip, custom clamp; other TEST / ALPHA writers; GS integer rounding parity; 1x image check |
| 2 | Skinned parts (1 / 2 / 4 weights) | Geometry + weights decoded (119 parts byte-exact); palette reader `sfexa_native_skin_palette.h` | Draw receiver at 0x191458, skinning vertex shader, 60 fps pose hooks, image check |
| 3 | Immediate batches 0x12EBE0 / 0x12EC00 / 0x12EBA0 (~200 producers) | Not started | HLE of the batch API + maths of each bound program; top producers 0x2B9DF0 (shader 40 quads), 0x274D90 (particles), 0x2DC3F0 |
| 4 | Custom packets (shader table type 1, 0x12EB90; codes 0x80000020 / 21) | Not started | Read the packets and their programs |
| 5 | Raw GS state: register cache 0x461520 / flush 0x12F8A0, raw copies 0x12F9F0, reference blocks 0x12F9D0 | Partly tracked (TEX0_1, TEST_1, ALPHA_1, PRMODE fog) | Full state model for native passes: frame / Z targets, scissor, clears, every register the game writes |
| 6 | Texture / CLUT uploads 0x198E40.., 0x1A7B70.. | Source-record decode for engine textures | Non-table uploads (UI, font, movie, render-to-texture) |
| 7 | Frame-buffer effects 0x28A980, 0x28ACE0, 0x28BCA0 (distortion, illumination, 512x416 -> 128x128 snapshot) | Not started | Native render targets and passes |
| 8 | 2D: UI, menus, text, fades (0x1E01F0 / 0x1E03E0, 0x334E80), dialog box | Not started (they use batches, row 3) | Covered by row 3 + row 5 |
| 9 | Movies (`sfexa_movie_hle.cpp`, FFmpeg) | Decoded on host, frames still go to GS memory | Present decoded frames directly |
| 10 | Draw order / scene passes inside 0x1B6DF0 | Unmapped | Pass list per scene state, order vs. batches |
| 11 | Presentation | Preview publishes one frame; refuses when Native GS owns the command list | Native renderer owns the device; display rect / aspect / 16:9 rules from the game, not PCRTC; overlay, F3, settings menu on it |
| 12 | Removal itself | — | Stop MSCAL / VIF1 / GIF DMA (channels 1 and 2 drained to a sink), drop vu1recomp AOT corpus + watcher from build.bat, drop GS backends from the runner, savestates without GS state |

Order of work: 2 -> 1 (other shaders) -> 3 (by producer weight from `[draw:stats]`) -> 5 / 6 -> 7 -> 10 -> 9 -> 11 -> 12.

## Rigid lit program 0x358770 read in full (2026-11-18)

`python tools/vu1recomp/vudis.py game/SLUS_215.67 0x358770` (operand disassembler; `... 0x35b1d0 all` for the
clipper). Setup at pc 0 loads the material (0x1F0), local-to-screen (0x1FC), light (0x3F8), guard bounds (0x1FA),
projection (0x2DA), UV/fog (0xDA), kicks the A+D block at 0x1F8 (PRMODE) and ends. Each MSCNT batch (pc 0x110):

- Input at TOP: qw0 count (x) and expected inside-sum (w), qw1 the GIF tag of the output packet, then 3 qw per
  vertex (position, normal, UV). Output packet at TOP+0x70 (tag + 3 qw per vertex: STQ, RGBA, XYZF2); the
  pre-divide position of every vertex is also kept at TOP+0xC0 for the clipper.
- Position: M(0x1FC) * p, times projection scale, Q = 1/w, plus projection offset; FTOI4 -> XYZ, fog
  F = clamp(fogOffset + fogScale * Q, 0, 255) in the 12.4 w lane. UV: uv * scale + offset, times Q (STQ).
- Colour: n' = max(L(0x3F8..) * n + l3, 0); c = Lc(0x3FC.., times material) * n'; min with the material limit
  (0x1F3 y for RGB, z for A), max 0, FTOI0.
- Backface: cross product of the last three screen positions, z times 0x1FA.z whose sign flips every vertex
  (strip winding); a positive result sets ADC (bit 15 of the XYZF2 w word). 0x1FA.z = 0 disables culling.
- Guard band: per vertex, x/y/w inside [0x1FA, 0x1FB] adds 0xD0 to a sum; the batch is kicked as-is only when the
  sum equals input qw0.w. Otherwise `JALR` to 0x2000: the clipper (787 pairs, MPG at EE 0x35B1EC..0x35CA04)
  clips each triangle against w with CLIP flags and kicks the clipped triangles itself.

The separate Vulkan preview (`overrides/shaders/`) is not the base for the native path: other device, 1x only,
no texture cache, paraLLEl only, no clipping or backface rules.

## Static VU1 program inventory (2026-11-18)

`python tools/vu1recomp/vu1_programs.py game/SLUS_215.67` walks the twelve pointer tables that 0x12DE60 selects from
(index = (code | flags) & 0xFFF; table by code bits 0xF0000 / 0xF000 and flag 0x100000; 0x8000xxxx codes use
0x3AB240 / 0x3AB3A0) and reads the MPG blocks of each packet within its DMA tag length.

- 207 distinct packets: one 5-pair stub at 0x357F00 fills 341 unused slots; 206 real programs.
- 180 programs are a single MPG block at VU 0x0000 (94..256 pairs); 26 are 256 pairs at 0x0000 plus a second block
  at 0x0800 (4..128 pairs).
- The clipper at VU 0x2000 (MPG at EE 0x35B1EC, 787 pairs) is in no table: it is uploaded on its own and stays
  resident; programs reach it with JALR 0x400.
- So the whole set is known statically: the thousands of observed VU1 images are combinations of these resident
  programs, not new programs.
- Measured model shaders (flags 0): index 0 -> 0x358770 (lit), 10 (code 0x30) -> 0x35D4B0, 20 (code 0x10) ->
  0x35EE50, 40 (code 0x10000) -> 0x35AE80 (prelit); batch specials 120 / 121 -> 0x3903B0 / 0x390730.
  Non-zero flags select other entries of the same table (vertex format variants).

### Scope of the removal (2026-11-18)
The native path uses none of: DMAC graphics channels (VIF0, VIF1, GIF, IPU, SPR) and their interrupts, VU0 micro
mode and VIF0, VU1, VIF1, GIF, GS (including CSR/IMR, vsync interrupts and PCRTC output), IPU (movies). Native GS
is two parts: its GS front end (GIF packets -> GS registers -> draws) is only the picture reference until the native
path covers everything, then it is removed; its Vulkan base (device, swapchain, texture cache, MSAA, upscaling,
settings) is kept and becomes the base of the native renderer. The paraLLEl-GS path
stays as a selectable backup mode with its own legacy chain. Which of these the game actually uses is checked in
the code and added to the gap map.

## Graphics hardware the game touches (static scan, 2026-11-18)

Scan of every `lui 0x1000/0x1100/0x1200` + load/store in the ELF and of all COP2 ops:
- VU0 micro mode: never (no VCALLMS/VCALLMSR; COP2 macro ops are already native code). VIF0: only the reset in
  0x1A1E30 (FBRST/ERR/MARK + two qwords STCYCL/STMASK/STMOD/ITOP into the VIF0 FIFO); no D0 DMA anywhere.
  Dropping both needs nothing but that one init made a no-op.
- IPU, D3/D4 and SPR DMA: libmpeg (0x10E000..0x116800) is already replaced by the host decoder
  (sfexa_movie_hle.cpp); CRI's own IPU DMA stop/restart (0x17D660, 0x17DB60, 0x17DC60) still touch IPU/D4
  registers and must be served too. Movie pictures still reach the screen through GIF uploads (gap row 9).
- VIF1 + D1 (0x12F110 kick), GIF + D2 (libgraph 0x101xxx, 0x12E920), GS privileged regs (libgraph init
  0x100Axx/0x1015xx, BGCOLOR at 0x13A510): the main graphics path, rows 1..11 of the gap map.

## What the 205 VU1 programs compute (2026-11-18)

`python tools/vu1recomp/vu1_families.py game/SLUS_215.67 -v` groups them by constant rows and math; 63 groups,
but all are one scheme with independent options. Every program: XTOP batch, per vertex position/normal/UV
rows, local->screen matrix (VU 0x1FC), perspective divide, screen scale/offset (0x2DA), UV scale/offset (0xDA),
fog from w, guard band (0x1FA/0x1FB), GIF tag at batch+0x70, XGKICK. The options:

| Option | Variants | Constants | Example |
|---|---|---|---|
| Vertex transform | rigid; skin 1 bone (index in row 2 .w); skin 2 bones (indices row 2 .z/.w, weight in row 0 .w and 1-w); skin 4 bones (rows 2-3 .z/.w) | bone palette at 0x180 | 0x358770 / 0x35D4B0 / 0x35EE50 / 0x358B30 |
| Vertex format | float rows; integer rows (ITOF) | - | 0x391C50 |
| Colour | lit: 4 directional lights (0x3F8 directions, +4 colours) times material (0x1F0), clamp 0..255; prelit vertex colour | 0x3F8, 0x1F0 | 0x358770 / 0x35AE80 |
| UV | from the vertex; from position through matrix 0x3F0 (projected); from normal through matrix 0x3F4 (environment) | 0x3F0, 0x3F4 | 0x3659E0 / 0x362110 |
| Passes | one; two (second block at VU 0x800, second GIF tag 0xDE, second material 0x1F4) | 0x1F4, 0xDE | 0x362110 |
| Clipping | clipper call + backface (ADC flip per strip) ; none (no clip test, no backface) | 0x1FA | 0x358770 / 0x37FC30 |
| Shared normal | normal from 0x2DF when the vertex flag (row 1 .y) is 0 | 0x2DF | 0x37E5C0 |
| Shell | position += normal x k (0x2DD .w) | 0x2DD | 0x3676B0 |
| Offset | position += 0x2DC .xyz x .w when VU flag 0x88 is set | 0x2DC | 0x3664C0 |
| Normal lines | projects position and position + normal x 0x2DE+1 (two screen points per vertex) | 0x2DE | 0x364F80 |
| Specials 120/121 | unlit (no light rows), material 0x1F4 | 0x1F4, 0x2DA | 0x3903B0 / 0x390730 |

So the native side is one vertex shader with these switches (plus the fixed backface and clip rules), not one
shader per program; the program pointer the engine binds maps to a switch set.

## Survey for the native renderer: targets, textures, hardware (2026-11-18, slot 1, 1200 frames)

Measured with PS2X_NATIVE_SURVEY=<file> + PS2X_NATIVE_HWTRAP=1 (overrides/sfexa_native_survey.h) on the native
draw path. Correction of direction (owner): the native renderer takes typed draws on the RHI; no GIF packets, no GS
register emulation, no GS memory model. This survey says what the host objects have to be keyed by.

- Targets: one colour target, FRAME FBP 0, FBW 8 (512 wide), PSMCT32; Z at block 0x1A00 (page 0xD0), PSMZ24,
  directly after two 512x416 buffers. The display (DISPFB1/2 = 0x9068: FBP 0x68, FBW 8) reads page 0x68 = row 416
  of the same 512-wide area, so the second buffer is the lower half of target FBP 0 (the game never sets FRAME to
  0x68 in this scene): the host target is keyed by (FBP, FBW, PSM) and spans what is drawn and displayed.
  One small target: FBP block 0x3F00, FBW 2 (128 wide), sampled from FBP 0 as PSMCT24 512x512 (2 draws/frame: the
  frame snapshot).
- Frame read back as a texture: one draw/frame samples FBP 0 as PSMT8H (the colour buffer's alpha as an 8-bit
  index) with a CLUT at block 0x3DFC: host side = sample the target's alpha, look up a 256-entry palette.
- Textures: resident PSMT8 pages with the CLUT right behind (TBP 0x2704..0x2BE4, CBP = TBP + 0x40 / + 0x10),
  uploaded before the state was saved (no upload seen in the run): host textures must come from the engine's
  texture records, not from observed uploads. Streamed pool at blocks 0x3CF8..0x3DFF re-uploaded every frame
  (8x 128x128 + 3x 32x32 + 64x64 + 10x 16x16 CLUTs + 256x256 PSMT4 per frame, ~600 KB): uploaded as PSMCT32
  (dbw 2, 128x128) and sampled as PSMT8 256x256 tbw 4 (data pre-arranged for the 32-bit upload): host decode = a
  fixed rearrangement per (upload format, sample format), computed once per source, no VRAM.
- Registers the lists write: PRIM, RGBAQ, ST, XYZF2/XYZF3 (kicks), TEX0_1, CLAMP_1, TEX1_1, PRMODECONT, PRMODE,
  TEXA, FOGCOL, TEXFLUSH, SCISSOR_1/2, ALPHA_1/2, COLCLAMP, TEST_1/2, PABE, FBA_1/2, FRAME_1/2, ZBUF_1/2,
  BITBLTBUF/TRXPOS/TRXREG/TRXDIR (host->local only; no local->local or readback in this scene).
- Hardware the guest still touches in this scene (native draw path, guest Load/Store slow path): only the display
  registers every frame (0x1A1FCC..0x1A2034: DISPFB1/2, DISPLAY1/2, PMODE, EXTWRITE), the EE timers and SADR of
  the SPR DMA channels (0x169B90, 0x169C68). No VIF/GIF DMA, VU memory, CSR/IMR or IPU access from the guest here.
  Not seen by this trap: what the runtime itself does (kernel HLE: vsync interrupt, sceGsSyncV/syscalls).

Comparison with the reference design checked today (engine-level native submission from game records, converted
assets, post-effects re-implemented one by one, no runtime VIF/GS parsing): ours reads the engine's lists, which is
still one level below its draw calls; the host-object keys above are the step toward submission from engine data.

## GS-model leftovers in the engine builder (to remove, 2026-11-19)

sfexa_engine_builder.h still rebuilds GS state from GIF bytes; only meshes arrive as typed engine draws.
Each leftover and the engine-level source that replaces it:

| Leftover in the builder | Replace with |
|---|---|
| GIF tag parser `gif()` over DIRECT (0x12F370) and CPU-sent packets | hooks on the engine producers of those packets |
| register state machine `reg()`: PRIM, RGBAQ/ST/UV/XYZ vertex kick, XYOFFSET, PRMODE | typed sprite/2D draws from the engine's 2D calls |
| TEX0/TEX2/TEXA/CLAMP/TEX1 per context | material texture entry from 0x1AA9A0 (+0x20 image record, +0x24 palette record), sampler from material flags |
| IMAGE uploads keyed by dbp (`uploads_`), `imageSource(tbp)`, `clutSource(cbp)`, `palette256` with CSA/CPSM | image/palette records decoded once at load (0x1A9740 / 0x1AA4E0..0x1AA700), keyed by record identity |
| ALPHA/TEST/FBA/PABE/COLCLAMP/FOGCOL | material / shader flags (0x1A50E0, 0x1A78D0 table 0x3CF7B0) and the engine's blend setup calls |
| FRAME/ZBUF/SCISSOR targets keyed by fbp (`knownTargets_`, colorKey/depthKey) | engine render-target / pass setup (0x4816A0 frame start, clears, copies) |
| DISPFB display registers | engine display call |
| savestate section "engine-textures" (uploads by dbp) | goes away with the uploads; records live in guest RAM already |

Done 2026-11-19: records by tbp/cbp, image-from-uploads by tbp and the RAM scan are gone; movie frames come from the
movie slot (0x1B1C70 upload, 0x26BB90 draw). Next: render targets by engine identity — the draw environment target
(0x1A24E0 / 0x1A2480), allocator-node targets (0x28A100 -> 0x1A2580), the display copy (PATH3 packet at the frame
boundary) — so the FRAME-base map, the T8H CLUT from uploads, uploads_ and TEXA can go.

Done 2026-11-19 (stages A, B, E): the engine path no longer reads GIF data or keeps GS registers.
- Targets by engine identity: the environment's draw buffer, display buffer (swap copy 0x1A1880 drawn as a typed
  sprite), the glow buffer on the depth buffer, allocator nodes.
- State from the engine's state calls (0x198D70 .. 0x1996E0, 0x1A7A90, 0x1A7A60); the A+D blocks they write are not read.
- Screen draws from the screen block writers (0x1A8780 / 0x1A86E0 / 0x1A8730 / 0x1A87D0) and the nine producers
  with their own row layout (functions.md); TEXFLUSH-only blocks and upload chains are counted, not read.
- Removed from the engine path: gif(), reg(), packed(), the GIF position state, the source survey, the program-state
  packets (0 seen), the CPU vertex samples, PS2X_ENGINE_NOCULL, per-program stats. Left untyped: 3 blocks at boot
  (COLCLAMP, PABE, PRMODECONT at their defaults; PRMODECONT comes from the draw environment +0xA0).

## Engine renderer: host features and remaining GS-shaped work (2026-11-19)
- 16:9 (host menu Aspect): every target is widened by 684/512 about its centre (side = W * 43/256). Mesh draws of the
  widened main camera (VU rows 0x2DA/0x2DB, functions.md) stay at their x; other draws shift by side; full-width
  triangles (fills, fades, target copies) and tiled full-width column fills stretch to the full width (texture slope
  follows). Target textures map u -> u * W/hostW + side/hostW (kTexMap). The picture is 16:9 when something filled
  the main buffer's sides, else its 4:3 middle; the builder tells the presenter through ps2_host_menu::sidesFilled.
- Anisotropic filtering (menu / PS2X_GSN_ANISO): mesh draws' bilinear memory textures, as the GS renderer. TEX1 MXL 0
  filters with MMAG at every LOD; the game uses no mip levels (0 mipmapped states).
- Resolution from the host menu applies live: the renderer waits for the GPU, makes targets and line pipelines again.
  MSAA (PS2X_GSN_MSAA, next launch): multisampled colour/depth up to scale 2, resolved at the end of every scope.
- Alpha write mask 7F (State::colorBitMask): the shader writes (src & bits) | (dst & ~bits) with the destination alpha
  from the pre-draw copy (exact: the draw never writes the kept bit).
- Target textures: another target read whole is sampled in place (its scope ended, barrier behind). Copies remain
  only for a draw reading its own colour target or part of a target (1.5k per 60 s run, was 27.9k), and for
  destination alpha reads (DATE / dest-alpha blend / alpha mask, 17.7k) — feedback reads need a copy on any
  hardware renderer without ROV.
- Left that is GS-shaped but not per-frame emulation: indexed textures the engine uploads as CT32 are re-tiled once on
  the CPU (decode, cached by hash).
- PS2X_GSN_GPUTIME=1 prints [engine:gputime] (GPU time of each frame's command list) for comparing with Native GS.

## Engine renderer: heavy-scene GPU work (2026-11-19, later)
- Target read through an alpha table (Texture::Kind::TargetAlphaTable: a draw that maps a target's alpha through a
  256-entry colour table, the glow / post passes): the renderer builds a table image first (EngineTablePS: one
  texel per target pixel, tex0 alpha -> index -> table colour), cached per (target generation, table), and the draw
  samples it with the hardware sampler. Per-tap table lookups in the draw's shader cost 1.88 ms at 8x (draw 199 of
  the boss frame), the pre-pass + plain sample 1.17 ms.
- Draws that write no colour channel (colour mask 0, alpha-only bits) bind no blend state.
- Fills: untextured, unfogged, constant-colour axis-aligned quads that cover the scissor with depth test off become
  clearRect (colour and/or depth); a fill that writes nothing is dropped. PS2X_ENGINE_FILLS=0 draws them.

## Engine renderer: emulation leftovers removed (2026-11-20)
- Texture sampling from the engine calls' arguments (texture function, filters, size, format); no sampler words read.
- Image records converted at upload by overrides/sfexa_asset_image.h into plain rows (RGBA8 / palette entries / one
  byte per index). The once-per-upload re-tiling noted above is this asset conversion now, not GS tiling.
- Targets by producer and identity (environment buffers, 0x28A100 node buffers with their format, glow buffer); no
  frame buffer word decoding.
- The Native GS front end is gone from the runtime; the engine renderer is the default, paraLLEl-GS the backup.
