# Native hardware GS renderer: outside review (2026-11-12)

Written by the native-EE session at the owner's request. Read-only: no renderer source was changed.
Read: `ps2xRuntime/src/lib/gs/native/gs_native_backend.cpp` (7542 lines; frame flow, targets, hardware ROP,
depth pairs, DATE, uploads, texture cache, present), `rhi_vulkan.cpp` (passes, barriers, layouts),
`shaders/draw.hlsl` (hardware pixel shader, samplers), `shaders/hwdepth.hlsl`, notes/native_hw_renderer.md.
Measured on the current runner (02:11), field after slot 1, scale 8, RTX 4070 Ti SUPER, two 30-40 s runs with
`PS2X_GSN_GPUTIME=1` and `PS2X_GSN_CLASSSTATS=1` (logs C:\sfexa\run_eetest_gsreview.err, _gsreview2.err).
Not measured: other scenes, other GPUs, a comparison with any other renderer.

## Where the frame time goes (measured)

GPU 15.57 ms per present of a 16.67 ms budget; `hostms draw` 4607 of 5000 ms: the scene is GPU bound.

| Tag | ms | What it is |
|---|---|---|
| hwDraw bb | 4.98 | sprites sampling a render target (CT24), the game's post passes |
| hwDraw 73b | 3.00 | glow: T8H over the frame's own alpha through the CLUT (feedback, DATE) |
| hwDraw 52b | 2.70 | world geometry, T8 upload texture + CLUT, Z test + write, blend, alpha test, fog |
| hwDraw 7 | 1.94 | untextured: full-screen fades, clears, flat geometry |
| hwDraw 71b / 51b / 55b | 1.41 | memory T8 / T8H textures |
| dateSetup | 0.46 | stencil setups |
| everything else | 1.08 | scanout 0.17, target copy 0.11, depth store 0.09, load, resolve, clut, dateWrap 0.03 |

Draw fill is 14 of 15.6 ms. Uploads, barriers, depth transfers and the stencil wrap are not the problem.

Pixels (class stats): 7.31 M GS pixels per present (bounding-box estimate) = about 26 screens of 684 x 416,
times 64 host samples at scale 8 = ~470 M fragments per present.

| Class | Share | GS px | ns per host fragment |
|---|---|---|---|
| Render-target sprites (bb) | 25.6 % | 1.87 M (6.6 screens) | 0.041 |
| Glow (73b) | 15.7 % | 1.15 M (4 screens) | 0.041 |
| World geometry on upload textures (52b) | 22.3 % | 1.63 M | 0.026 |
| Untextured (7) | 29.3 % | 2.14 M (7.5 screens) | 0.014 |

So the renderer runs at 24-70 G fragments/s. Two facts follow:
1. The number of fragments is the cost: 18 of the 26 screens are full-screen sprites (post passes, glow,
   fades, clears), each shaded 64 times per GS pixel although their content is low frequency or constant.
2. The per-fragment price is 3-10 times above what this GPU does for a plain textured or flat fill, because every
   fragment runs the general GS shader (draw state from a buffer, scissor in the shader, dual-source outputs,
   sample-set split), not a shader made for the class.

## Bottlenecks, by expected gain

1. **Full-screen post sprites are supersampled 64x** (bb + 73b = 8.0 ms, 51 %). Options, cheapest first:
   - Coarse shading for sprites whose source is a blurred / low-resolution target and for the glow
     (`VK_KHR_fragment_shading_rate`, 2x2 or 4x4 per draw): the target stays at full resolution, the shader runs
     4-16 times less often. The glow (four full-screen blended sprites) is the safest candidate.
   - A 1:1 unblended copy of a target into another is an image copy, not 64 shaded samples per pixel
     (the guest-copy elision already does this for some primitives; the remaining copies are in class bb).
   - A lean pixel shader for "FST sprite, one bilinear tap of the atlas, fixed blend" instead of `stageSource`.
2. **Untextured full-screen draws** (1.94 ms). The class `abe=0 atst=0 fbmsk=0 zw=1 ztst=ALWAYS` is 3.9 % =
   exactly one 684 x 416 screen per present: a colour + Z clear drawn as 18 M shaded fragments.
   `targetPrimitive` already computes the certain cover (`fbCover` / `zCover`): such a sprite can be
   `vkCmdClearAttachments` on its rectangle. Flat blended fades (13.7 %, ~4 screens) need only a constant-colour
   shader.
3. **No early depth test for world geometry** (52b / 71b / 51b, 4.1 ms). Every depth-tested state takes the
   build that exports `SV_Depth` (the exact GS integer Z), which turns the early test off: hidden fragments
   pay the texture, CLUT, fog and blend maths before they are rejected. Depth from the rasterizer (vertex Z,
   D32F represents every Z24 value) would restore early rejection; the cost is last-bit differences in
   interpolated Z. Worth an A/B with a `PS2X_GSN_EXP` bit before deciding. How much of the 4.1 ms is hidden
   surface is not measured.
4. **Glow samples through four CLUT lookups per fragment** (`GatherAlpha` + 4 x `clutColor` buffer reads + lerp,
   73 M fragments). With the palette in a 256 x 1 texture, or coarse shading (item 1), this class shrinks most.
5. Smaller, CPU side (GS thread 2.8 ms per frame, not a limit today):
   - Every upload is hashed twice with two functions (`hashBytes` in `flushUpload`, `hashWords` in
     `texCachePos`); the 16-entry `uploadHashes` ring is smaller than the ~43 uploads of a frame, so 70 hashes
     per frame run instead of 43. Together 3.4 MB hashed per frame. Reuse the first hash.
   - `flushUpload` flushes the whole queue when a new upload overlaps a queued one (`if (overlap)
     flushPendingUploads()`): ~20 render scopes and ~40 barriers per frame come from uploads. The queue keeps
     order and `hostTextureFind` already demands one owner per block, so the overlap could just re-own the
     blocks; an older upload wholly covered by a newer one never needs to reach GS memory at all. No GPU time
     shows for it on this card (scope begin / end is cheap in GENERAL layout); it matters for CPU and for
     tile-based or other-vendor GPUs.

## Weak points (design)

- **Memory at scale 8**: the colour atlas is 16384 x 16384 RGBA8 (1.07 GiB) and the depth atlas the same size
  in D32S8 (2.1 GiB) regardless of use; the game's peak is 1920 x 1088 GS pixels of the 2048 x 2048. With the
  256 MiB texture cache and arenas that is ~3.7 GiB of VRAM before anything is drawn, and 16384 is the largest
  image most GPUs allow. Scale 8 cannot run on 4-6 GiB cards; MSAA is limited to scale <= 2 for the same reason.
- **Undefined behaviour the driver tolerates**: every image stays in `VK_IMAGE_LAYOUT_GENERAL`, and hardware
  draws read the atlas they render into (storage read `atlas[...]` for C = Ad and the partial alpha mask,
  `atlasTex` for the glow reading the frame's own alpha) without `VK_EXT_attachment_feedback_loop_layout`.
  It works on the one tested GPU (NVIDIA). AMD and Intel drivers are untested; the shader-ROP fallback also
  needs fragment shader interlock, which AMD's Windows driver does not have.
- **Hardware approximations are on by default** (`hwApprox`, `PS2X_GSN_HWAPPROX=0` off): dither dropped, AA1
  without ABE unblended, AFAIL FB_ONLY / RGB_ONLY drawn as KEEP (Z and alpha written where the GS would not),
  ZB_ONLY discarded (Z write lost), COLCLAMP wrap clamped, Cd (1 + C) drawn as Cd, a partially masked byte
  written whole or kept. Each was accepted against the replay gates (126 of 159 frames in budget, worst 1.79 %);
  the gates cover only the recorded scenes, so effects not in a recording (battle effects, other chapters) can
  be wrong without any gate noticing.
- **Target textures only by exact address**: a texture is taken from the atlas only when TBP0 and TBW equal a
  live target's (`targetPrimitive`). A read at an offset into a frame, or with another width, resolves the
  target to GS memory and samples it at 1x. In the field one whole target is resolved per frame for a texture
  read (`resolveBy tex=600` per 600 frames): that effect runs at native resolution and pays the resolve.
- **Texture cache**: T8 / T8H only (CT32, CT24, T4, CT16 textures are decoded per sample in the shader); the key
  includes the draw's reach rectangle, so one texture drawn with different UV ranges holds several entries; no
  eviction, a full 8192 x 8192 image drops everything; memory entries are redecoded 2.4 times per frame in the
  field (1448 redecodes of 1467 decodes), each behind its own barrier.
- **One 7500-line file with hand-kept invalidation state**: `hwWritten*`, `hwPair` / `hwNewerZ` / `hwPairZ`,
  `msStale` / `msWritten`, `dateFb` / `dateDirty` / `dateGen`, `pendingUploads` / `blockRun`, `pageDirty`,
  target `newer` / `stale`, memo tables. Every feature has to update most of them; the hub stutter of
  2026-11-11 came from exactly that kind of interaction. About 60 `PS2X_GSN_*` switches multiply the untested
  combinations; only the default set is gated.
- **Debug code in the hot path**: `emitPrimitive` carries the AD / PIX / HW traps and their static guards for
  every primitive; `hwKeyOf2` calls `std::getenv("PS2X_GSN_HWTRAP")` on every rejected state. Harmless today
  (no rejected states in the field), but it is release code.
- **64 target slots** are bit masks throughout (`uint64_t`); atlas exhaustion drops and resolves every target.

## Checked and found fine

- Stencil generation wrap (a full-atlas stencil draw every 127 DATE setups, ~every 20 frames in the field):
  0.027 ms per present on average, not a spike source.
- `hashWords` skipping a tail under 8 bytes: the hashed range is the staged, zero-padded 256-byte multiple.
- `BackendLock` (recursive spin lock, owner tag, yields after 256 spins): correct for one GS thread plus
  Present / VRAM readers.
- Z24 <-> D32F round trip (`LoadPS`, `StoreMain`, `SV_Depth`): exact.
- Depth pairs: no depth loads or whole stores in the field (one move and 2.5 partial stores per frame).
- GS thread never waits for the GPU in steady state (`arenaWait` 8 ms per 600 frames, no finishes).

## Suggested order

1. Clears as attachment clears; constant-colour shader for flat sprites (small, exact, ~1 ms).
2. Coarse shading for the glow, then for blurred post sprites (largest gain, picture check needed).
3. A/B of rasterizer depth against `SV_Depth` for world geometry.
4. Lean sprite shader for render-target copies; image copy for 1:1 unblended ones.
5. Portability pass before a public release: feedback-loop layout, a run on AMD and Intel, VRAM-sized atlas.
