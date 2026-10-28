# Native-density16:9 rendering (2026-10-28, GPT6)

GPT6: the current implementation widens the main camera viewport from512x416
into684x416 while retaining original horizontal pixel density. CPU HUD geometry
stays native and is centered by86pixels; no per-label or per-bar corrections.
The guest remains interlaced. Original game texture and presentation samplers
are retained; no supersampling, point override or sharpening is used.

GPT6: XGKICK snapshots VU viewport qword2DA and propagates immutable metadata
through the GIF arbiter and asynchronous GS queue. Expanded world vertices
use hostX unchanged and canonicalX-86. CPU vertices use canonicalX unchanged
and hostX+86. Canonical guest4MiB GS memory is preserved; private8MiB storage
holds main color512, display655, depth798, menu snapshot944 and glow956 pages.

GPT6: framebuffer0->104 display copies read one coherent684-column host image.
Menu snapshot171x128/pitch192 and its wave grid cover the expanded image.
Physical texture offsets participate in feedback tracking: the actual menu
regression has13326primitives and12renderpasses, avoiding the former repeated
flush slowdown. Original-art movie/logo presentation uses centered512columns
at4:3. The main game uses all684columns at16:9.

GPT6: gameplay glow uses342x256/pitch384 at private page956; downsample,
color tint, four shifted glow returns and four PSMT8H alpha passes all cover
host sides. The separate vertical illumination gradient retains vertexRGBA/Y
and extends the original screen edges to0/684. Same-capture replay changes
23478pixels per side and zero central pixels; live acceptance remains pending.

GPT6: Warning surround only expands six identified1A86E0 callers, restores
input vertices, and preserves lettering. Owner confirms the red fill works
in the latest live iteration (2026-10-28). Menu appearance, menu performance
and original4:3 movie output were also owner-confirmed. Do not infer broader
route coverage from synthetic tests; rare transitions need normal gameplay.

GPT6: install_current_gs.py installs the single consolidated sfexa-side-gs.patch
and refreshes the actual transfer-tail compilation unit via CMake. The separate
sfexa-runtime.patch retains runtime/VU/stall/crash fixes, viewport transport,
scanout and diagnostics. run_side_expansion.ps1 uses existing cards, no scripted
game buttons, no timed close, no intrusive profiling by default. Automatic VU
retention/generation/rebuild/restart remains enabled.
