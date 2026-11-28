# PS2Recomp patch set

`PS2Recomp` is pinned to commit `eb8688b2fd191129f103a39543002c005b33409c`.
Both `tools/windows/build.bat` and `tools/build_runner.sh` apply two patches on top of it (only when either file changes, keeping normal builds incremental):

1. **`ps2recomp-upstream-prs.patch`** — 66 open upstream PS2Recomp pull requests merged on top of `eb8688b`.
2. **`sfexa-engine.patch`** — Consolidated Project GeoFortress runtime and recompiler changes (squashed from the historical 23-patch chain with 0-byte round-trip diff):
   - **Engine Vulkan 1.3 + SDL3 renderer** (`engine_renderer.cpp`, `rhi_vulkan.cpp`, `engine.hlsl`, `engine_mesh.hlsl`): direct swapchain presentation, live 1×–8× scale, MSAA, AF, FXAA/SMAA, one-source blending, one-pass post-effect rectangle sets, overshoot blend passes, and refresh-grid frame pacing.
   - **No hardware emulation on the Engine path**: EE timers on host clock, no GS thread / presentation latch / CSR toggle, native CRI movie ring, zero IO/HW register accesses from boot (`PS2X_EMU_CENSUS=1`), plus `paraLLEl-GS` kept as an optional reference backend with cross-renderer savestate support.
   - **Native EE & IOP execution**: direct inline calls (`callGuest`/`jumpGuest`/indirect), Win32 fiber host stacks per guest thread and handler, host-clocked IOP thread + VI VBlank thread on OS timers, native `libsd` + 48 kHz host voice mixer, and recompiled IOP sound driver runtime.
   - **Recompiler & 60 FPS support**: 64-bit sign-tested branches, sub-tick counter tracking (`config/sub_tick_functions.txt`), host pad/movie HLE hooks, async piped logging and clean process exit.
   - **In-game UI**: settings menu (`R1+Select` / `F1`) and Clear performance overlay (`F3`).
