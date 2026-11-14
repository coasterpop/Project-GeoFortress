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
