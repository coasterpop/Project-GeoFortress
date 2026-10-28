# Native-density16:9 rendering (2026-10-28, GPT6)

GPT6: the current implementation widens the main camera viewport from512x416
into684x416 while retaining original horizontal pixel density. CPU HUD geometry
stays native and is centered by86pixels; no per-label or per-bar corrections.
The accepted default is progressive DTV480p (SMODE2=2). Original game texture and presentation samplers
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

GPT6 (2026-10-28): captured transition fade is PRIM44/ALPHA8000000044/
TEST3800D, two uniform black full-screen triangles. Expand their native
left/right edges and scissor on private color targets only; retain alpha,
timing and guest geometry. check_side_transition_gs.py checks alpha0/64/128
over an expanded-world fixture. Owner confirms character-switch transitions.

GPT6: additional captures identify PRIM5C/TEX0264120D00 full-frame triangle
restore from104 to0, distinct from the reduced menu snapshot mesh. Host restore
reads private655 and writes512 with affineST extrapolation across684columns.
PRIM4C/ALPHA8000000044/TEST5000D color transitions extend screen edges while
retaining per-vertex RGBA/Y. GS tests cover deliberate clear+restore and opaque
color coverage. Owner subsequently confirms all transition corrections and
explicitly confirms side/center appearance desynchronization disappeared,
including menu and save-obelisk transitions (2026-10-28).

GPT6: install_current_gs.py installs the single consolidated sfexa-side-gs.patch
and refreshes the actual transfer-tail compilation unit via CMake. The separate
sfexa-runtime.patch retains runtime/VU/stall/crash fixes, viewport transport,
scanout and diagnostics. run_side_expansion.ps1 uses existing cards, no scripted
game buttons, no timed close, no intrusive profiling by default. Automatic VU
retention/generation/rebuild/restart remains enabled.

GPT6 (2026-10-28): owner requested a progressive trial of the CURRENT renderer.
Added opt-in sfexa_progressive.cpp / PS2X_PROGRESSIVE_TEST and launcher
-Progressive; default remains original interlace. ResetGraph requests mode50,
SMODE2=2; matching double-buffer environment keeps color0/104 and depth208.
Per-flip DISPLAY converts horizontal clocks to the DTV two-clock layout.
No extra filtering, render-resolution multiplier or guest HUD correction.
PCRTC duplicate-source plan also accepts this exact progressive clock layout,
so current private684-column surfaces remain available. Existing interlaced,
half-field, wrong-clock and distinct-source tests pass; build/link succeeded.
Cold-start PID28476 reports SMODE2=2 / DTV480p. The inherited PCRTC report text
still hardcodes INT1/FFMD0 and is not proof of actual mode; the explicit mode
setup record is authoritative for startup. Gameplay appearance/FPS/side effects
in progressive output remain unverified. Existing cards retained, no input sent.

GPT6 (2026-10-28): owner accepted the progressive trial. It is now the default
in run.bat, run_side_expansion.ps1 and the shared diagnostic launcher. Explicit
-Progressive:$false remains available; original4:3 baseline sets it explicitly.
The progressive override is synced in incremental and full/automatic builds.
