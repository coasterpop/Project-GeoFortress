# Changelog

Notable changes to Project Geo-Fortress.

---

## [0.9.2 Beta] — 2026-12-31

### Added
- **Geo RT v2.2** — Major visual upgrade across all 236 stages: dynamic ReSTIR lighting & shadows from torches, braziers, crystals, and magic orbs; warm RT hero lighting in dark caves; Water V2 (5 optical water types, shore foam & wet bands, flow advection, feathered dungeon puddles, arctic swells, 3D icebergs); BRDF V2 (multi-scatter GGX, skin SSS, accurate armor/fur shading, real GGX polished floors, ray-traced sky-sheltered rain wetness & ripples, native PS2 bloom); foliage sun shadows & self-AO; and upgraded `SVGF+` default cross-vendor denoiser alongside NVIDIA DLSS Ray Reconstruction.
- **OpenSubdiv geometry tessellation (`PS2X_TESSELLATION`)** — Optional `Off`, `Characters`, and `All` modes across Classic Geo and Geo RT using an automatic one-time local L0 cache built from your disc (zero disc geometry in archives), with seamless natural terrain UVs and cross-material contact blending in `All` mode plus Cache Rebuild in the launcher and `F1` menu.
- **Experimental Menu Point-and-Click (`PS2X_MENU_POINT_CLICK`)** — Direct mouse hover and click navigation inside in-game menus.

### Changed
- **Unified `F1` & launcher settings UI (7 languages)** — Reorganized tabs (`General`, `Display`, `Graphics`, `Ray Tracing`, `Audio`, `Controls`, `States`), separated saved settings from runtime hardware fallbacks, universal resolution-independent `F1` menu & `F3` overlay scaling (Steam Deck 800p through 4K/5K & ultrawide), integrated GPU confirmation prompt before enabling Geo RT, capability-first upscaler UI, color-coded System Check & `F3` telemetry, and automatic English locale fallback.
- **Performance, RCAS & packaging** — Single-pass RCAS sharpening (with source-res pre-RCAS for Lanczos / FSR 1.0 EASU), compacted static BLAS builds, faster pipeline cache loading, eliminated Frame-120 cache hitches, full VRAM release on renderer switches, clean-room Linux NGX ABI, GPL-3.0 `source/` mirrored into Linux archives, trimmed shipped licenses, and stripped Linux binaries (`glibc 2.35`).

### Fixed
- **AMD GPU black-screen & RDNA2 Geo RT pipeline (Windows & Linux)** — Unified all graphics pipelines onto a core Vulkan 1.2/1.3 path (resolving black-screen output on affected AMD GPUs) and fixed the Geo RT pipeline on AMD RDNA2 (restoring skinned character visibility and speeding up initial shader compilation).
- **60 FPS spells, charge attacks & live 30↔60 FPS switching** — Fixed 60 FPS spell timing/VFX (ice, light-ray pillars/streaks, trails, 9 spell gates), charge attacks, grass flipbook speed, and live framerate toggling on both NTSC-U and NTSC-J.
- **MSAA outlines, live AF & `Characters` tessellation** — Uniform model outline weight across MSAA `2x/4x/8x`, live hardware anisotropic filtering (`1x..16x`) in Classic Geo and Geo RT, and strictly unmodified PS2 world geometry/textures in `Characters` tessellation mode.
- **Geo RT scene accuracy** — Fixed closed indoor/cave sun-shadow flipping, crystal pillar bleed-through, fake mirror-room bleed under polished fortress floors, Geo-Fortress Main Hall stage-loader fallback, and improved DLSS-RR water guides and outdoor sky reflections.
- **Linux / Steam Deck, US/JP parity & stability** — Fixed built-in Linux AMD FSR 3.1.4 startup crash, defaulted `paraLLEl-GS` progressive scanout to ON (restoring full 16:9), added `VK_ERROR_SURFACE_LOST_KHR` swapchain recovery, fixed NTSC-J hooks and `F1` `○`/`×` prompts, hardened savestate/audio/video loading, and skipped world L0 cache bakes under `paraLLEl-GS`.

---

## [0.9.1.1 Beta] — 2026-12-14 (Hotfix for 0.9.1 Beta)

### Fixed
- **Menu & dialog mouse input** — Kept `MMB` / `Mouse4` / `Mouse5` active in game menus and character dialogs when mapped to PS2 buttons.
- **In-game `F1` overlay & controls** — Fixed `L1` / `R1` / `Circle` binding capture jumping tabs or closing the menu, added controller-only capture cancel (`Back+Start` or 8 s timeout) and `Square` quick-clear, decoupled `F1` keyboard navigation from gameplay presets, and fixed Save States `Sure?` confirmation resetting on mouse movement.
- **Settings persistence across updates** — Moved standalone settings and bindings into `config/` on Windows and Linux (preserving settings, F1 edits, and `controls.ini` across archive updates and RecompLauncher refreshes) and stopped shipping writable `runtime/*.settings.ini` defaults in Windows archives.
- **Save states, `F3` overlay & windowing** — Validated savestate headers before updating `undo.state`, removed `F3` frametime spikes after pausing in `F1`, added a 24 px mouse jitter threshold for `Auto` prompts, fixed direct-runner second-launch borderless fallback and `Reset to defaults` window bounds, and added background mute (`PS2X_MUTE_BG=1`) with focus-gain click protection.
- **Launcher & Linux reliability** — Fixed `HD Classic` SMAA reset, `Geo RT` non-RTX/non-RT handling, `PS2 Authentic` preserving `paraLLEl-GS`, upscaler download integrity checks (`Content-Length` / PE / ELF), CHD cancel cleanup, Light-theme preset hover contrast, drag-and-drop (`mc0`/`mc1`), standalone `GeoFortress.sh --prepare` isolation, `.bin`/`.cue` double extraction, `recomplauncher.json` config path priority, and complete third-party license texts.

### Added
- **HD button prompt overrides** — Live PlayStation, Xbox / Deck, Keyboard & Mouse, and `Auto` button icon replacement in the Geo renderer (`PS2X_PAD_PROMPTS=kbm`).
- **Extended widescreen map** — Full 16:9, 21:9, and 32:9 `LargeMap` viewport without 4:3 edge clipping.
- **Gamepad Remapping UI** — 16-button dual-slot gamepad remapping and trigger threshold (`L2` / `R2`) in both the Windows launcher and `F1` `Controls` tab.
- **Overlay & launcher QoL** — `System`-first `F1` menu layout, `Pause in menu` (`PS2X_PAUSE_MENU`), selectable `F3` corner (`PS2X_FPS_POS`), Save States `Overwrite?` confirmation + 1-step Undo (`Ctrl+Z`), Home quick-preset pills, save backup `.zip`, drag-and-drop disc/save import, crash log dialog, upscaler download progress/cancel/remove, and Linux CLI flags (`--us`, `--jp`, `--install-desktop`, `--help`).

---

## [0.9.1 Beta] — 2026-12-13

### Added
- **Native keyboard & mouse support with full remapping** — Added a dedicated input bindings system (`ps2EntryRunner.controls.ini`) across the runtime, in-game `F1` overlay (7th `Controls` tab), Windows launcher (`Settings → Controls`), `recomplauncher.json`, and Linux `GeoFortress.sh`:
  - Four built-in presets (`Classic`, `PC Mouse + WASD`, `Keyboard Arrows`, `Left-Hand Mouse`) plus `Custom`, with dual-slot keyboard, mouse button, and scroll-wheel remapping, full gamepad button remapping, rebindable host hotkeys (`Ctrl`/`Alt`/`Shift` + key), and live conflict highlighting.
  - Analog 8-way WASD / Arrow left-stick movement with a `Hold` or `Toggle` walk modifier, 3D camera-ray mouse aiming (`Off`, `Aim & Cast`, `Aim Only`), contextual left/right-click menu confirmation and cancellation, and an embedded DPI-scaled custom cursor with idle auto-hide (`PS2X_CURSOR_AUTOHIDE`).
  - Live 7-language `Controls` tabs and dynamic hotkey labels across the launcher footer and in-game overlay while preserving existing `.settings.ini` files.

### Fixed
- **AMD Vulkan present & RHI spec hardening** — Replaced push descriptors, `GENERAL` present sampling, coarse barriers, and `vkCmdClearColorImage` on swapchain images with pooled pre-allocated descriptor sets and exact Sync2 image layout transitions in the Vulkan present path, defaulted AMD GPUs to shared-queue presentation, routed Vulkan 1.2 `*KHR` entry points cleanly, and gated bindless textures on `VkPhysicalDeviceVulkan12Properties` `UpdateAfterBind` limits, resolving black-screen output on affected AMD RDNA drivers.
- **Geo RT modular terrain-chunk shadow & RTAO seams** — Eliminated diagonal dark seams across modular terrain boundaries on grass, desert, and glacier stages without affecting real contact shadows or runtime performance.
- **Upscaler, hardware gating & `--check-gpu` fixes** — Fixed clean `--check-gpu` exit on Windows when NVIDIA Streamline DLSS-G DLLs are installed, aligned the Classic Geo + Windows DLSS reactive mask format (`R32Float`), added Linux NGX DLSS handle guards, and added live hardware capability gating for Geo RT and DLSS in the in-game `F1` menu.
- **Launcher, Linux script & runtime stability** — Preserved hand-edited `controls.ini` values when saving `.settings.ini`, fixed standalone Japan (`SLPM-66646`) `Reset to defaults` clearing stale `controls.ini`, updated Linux `./GeoFortress.sh` to launch the newly extracted region directly and add write permissions after copying read-only ISO9660/DVD directories during `--prepare`, hardened audio/savestate thread-safety, and reduced periodic audio log output.

---

## [0.9.0 Beta] — 2026-12-10

### Added
- **Geo RT Quality Overhaul (`Normal` & `High` tiers)** — Major upgrade to the optional Vulkan Ray Query renderer (`PS2X_RT_QUALITY=normal|high`, default `high` when Geo RT is enabled; zero overhead when off):
  - 236-stage lighting database (matching USA and Japan stage metadata) and 2,820-material PBR database.
  - ReSTIR direct illumination with emissive CDF importance sampling and balance MIS, Dupuy-Benyoub GGX VNDF reflections, crystal and water Snell refraction with freshwater Beer-Lambert depth absorption and caustics, and backlit subsurface scattering.
  - High-tier 2-ray architectural contact RTAO, RT-lit reflections, and a lazy 4-pass ray-traced volumetric lighting pipeline (`0 B` VRAM and `0.00 ms` on `Normal` or `Off`).
  - Full NVIDIA DLSS Ray Reconstruction guide-buffer contract (planar depth, specular hit distance, linear normal/roughness and specular albedo guides, and per-frame camera matrices) alongside native model outlines in Geo RT.
  - Dynamic character BLAS capacity scaling (`charBlas_` starts at 262,144 vertices and grows automatically in dense arena encounters without dropping meshes).
- **High-FPS 3D interpolation & Dynamic FPS** — Added `120 FPS`, `144 FPS`, `240 FPS`, and `Match Hz` native 3D scene interpolation (`PS2X_TARGET_FPS`) while preserving 60 Hz game simulation, plus `Dynamic FPS` (`PS2X_DYNAMIC_FPS`) to decouple 60 Hz logic from frame rate drops below 60 FPS (gated to 60 FPS mode and active automatically above 60 FPS or with DLSS Frame Generation).
- **Temporal upscaling & Frame Generation on Classic Geo** — Added hybrid raster motion vectors (`RasterMvHost`) and a shared upscaler host so AMD FSR 3.1/4, NVIDIA DLSS 3/4/4.5, and NVIDIA DLSS Frame Generation / Multi-Frame Generation work directly on the Classic Geo renderer without enabling Geo RT.
- **Output scaling filters & Hybrid RCAS sharpening** — Added `Sharp`, `Smooth`, `Lanczos (AR)`, and `FSR 1.0 (EASU)` present scaling filters (`PS2X_PRESENT_FILTER`) and adaptive `Hybrid RCAS` contrast sharpening (`PS2X_SHARPEN=0..100`) without outline halos or noise amplification.
- **7-language interface, embedded OFL typography & themes** — Localized the Windows launcher and in-game overlay across 7 languages (Chinese, English, French, Japanese, Portuguese, Russian, Spanish; `PS2X_LANG`), embedded SIL OFL 1.1 fonts (`Cinzel`, `Plus Jakarta Sans`, `JetBrains Mono`) with automatic Cyrillic and CJK fallbacks, and added `Light` (new default), `Dark`, and `Auto` themes (`PS2X_THEME`).
- **Save states thumbnails, Hide HUD (`F2`), fast Restart Now & handheld Top Bar** — Added live PNG thumbnail previews and isolated per-region (`states/` vs `states/jp/`) storage to the built-in 9-slot `States` manager, `F2` gameplay HUD toggle (`PS2X_HIDE_HUD`, keeping dialogs and menus visible), one-click `Restart Now` auto-resume (with gamepad `[Y / Triangle]` shortcut) for restart-required settings, `Top Bar` handheld telemetry mode (`PS2X_SHOW_FPS=bar`), and selectable gamepad button prompts (`PS2X_PAD_PROMPTS`).
- **Live hardware-gated DLSS Frame Generation (`MAX_FG_MULT`)** — `--check-gpu`, the F1 menu, and `GeoFortress.exe` detect hardware Frame Generation limits (`2x` on RTX 40, `3x/4x` on RTX 50 on Windows; disabled on unsupported GPUs or when `shaderStorageImageExtendedFormats` is absent), support live toggling without restart, link `Frame rate` as the display output target (with automatic decoupled pacing), and allow `VSync = On (FIFO)` alongside DLSS Frame Generation.
- **Full Windows Unicode path support** — Switched ELF, CD/ISO, VFS, IOP, memory card, savestate, settings, shader cache, upscaler DLL, and `GeoChdTool` paths to wide UTF-16 Windows APIs so non-ASCII and non-ACP install folders (Cyrillic, CJK, accented characters) work end to end.

### Changed
- **One-time v0.9.0 settings & shader cache refresh** — First launch on `0.9.0 Beta` performs a one-time settings schema v2 migration (per region for USA and Japan) and clears pre-0.9.0 Vulkan pipeline caches (backing up the previous `.settings.ini` to `.v08.bak` while preserving saves, savestates, installed game data, upscaler libraries, and selected language).
- **Cross-vendor Vulkan 1.2+ / SPIR-V 1.5 target** — Compiled all 279 shaders to SPIR-V 1.5 (`vulkan1.2`) with decorated bindless `NonUniformResourceIndex` accesses, zero subgroup/wave dependencies, zero inverted `smoothstep` calls, and spec-safe MSAA format limits and resolve transitions.
- **Portable packaging, RecompLauncher sync & licenses** — Trimmed unused Windows runtime DLLs (~10 MB smaller archive), stripped dynamic `libatomic.so`/`libGL.so` dependencies from Linux builds (`libc.so.6` and `libm.so.6` only on `glibc 2.35`), added Japan (`SLPM-66646`) Redump verification, atomic `game_us`/`game_jp` extraction in `GeoFortress.sh`, `PS2X_UPSCALER_DIR` support for RecompLauncher, `SMAA-MIT.txt` / `FidelityFX-SDK-MIT.txt` / `fonts-OFL-1.1.txt` licenses, refreshed `patches/sfexa-engine.patch`, and 16 MB capped session logs.

### Fixed
- **Live aspect, resolution, and quality resize stability with DLSS FG/RR** — Added deferred 8-frame `PtRenderer`/`RasterMvHost` resource retirement, fresh-frame FG token gating, render-thread Reflex pacing markers, explicit Streamline resource release and reset on resize or denoiser change, swapchain `TRANSFER_DST_BIT` usage, and single-init Streamline isolation from `paraLLEl-GS`.
- **Geo RT terrain, water, ice & architectural contact shading** — Eliminated hard polygonal seams on blended terrain transitions, opaque river self-shadowing (shadow-exempt water BLAS), ice boulder/floor translucency holes, Central Hall polished-floor bleed-through, and coplanar decal RTAO darkening while preserving 3D step/stair/wall contact shadows.
- **Missing minimap and combat VFX in dense ultrawide/Geo RT scenes** — Removed the fixed PS2 packet-ring headroom cap in native engine mode by snapshotting recorded screen rows and wrapping guest RDRAM tag/staging cursors safely before overflow (`paraLLEl-GS` unaffected).
- **Graceful fallback without `shaderStorageImageExtendedFormats`** — Prevented black frames when Geo RT is requested on GPUs lacking extended storage image formats by falling back cleanly to Classic Geo and reporting capability status in System Check.
- **Static-ROP stencil, SMAA, CHD & Wayland/CJK fixes** — Fixed `VK_DYNAMIC_STATE_STENCIL_REFERENCE` on Vulkan 1.2 static-ROP pipelines, SMAA push-descriptor bindings on Classic Geo, raw-sector `.chd` extraction in `GeoChdTool`, Wayland swapchain extent clamping and ImGui loader issues, CJK monospace glyph merging and Windows font fallbacks, and side-camera savestate persistence.

---

## [0.8.1.1 Beta] — 2026-12-04

### Added
- **Built-in AMD FSR 3.1 on Linux** — Statically linked AMD FidelityFX SDK v1.1.4 (FSR 3.1.4 Vulkan) with precompiled SPIR-V shaders into both Linux US and JP runners, enabling out-of-the-box FSR 3.1 upscaling in Geo RT on Linux and Steam Deck with zero extra runtime dependencies.
- **DLSS 3 CNN & DLSS RR model presets** — Added `Preset E (DLSS 3 CNN)` and `Preset F (DLSS 3 CNN)` alongside DLSS 4 / 4.5 Transformer presets (`K`, `L`, `M`, `J`) for DLSS Super Resolution on Windows and Linux, plus selectable `DLSS RR preset` (`D`, `E`, `F`) for DLSS 4.0 / 4.5 Ray Reconstruction (`PS2X_DLSS_RR_PRESET`).
- **Graphics adapter (GPU) selector** — Added a Vulkan GPU dropdown (`Auto` or specific detected GPU) on the Display tab of the Windows launcher (`PS2X_VK_GPU`), supported across both Geo renderer and `paraLLEl-GS` with automatic fallback when an adapter is unavailable.

### Changed
- **Safe renderer switching with setting restore** — Switching from Geo renderer / Geo RT to `paraLLEl-GS` now saves current Geo settings and applies safe `paraLLEl-GS` defaults (16:9 max aspect, Geo RT / upscaler / MSAA / Frame Generation off), then restores the previous user settings automatically when switching back to Geo renderer.
- **Denoiser & upscaler UI guards** — Switching the upscaler away from NVIDIA DLSS (to AMD FSR or Off) now switches the denoiser from DLSS Ray Reconstruction back to ReBLUR and grays out DLSS RR until NVIDIA DLSS is selected again. Renamed `Upscaler HUD` to `Show on-screen upscaler indicator` across the F1 menu, launcher, and `recomplauncher.json`.

### Fixed
- **Missing world textures after switching from Geo / Geo RT to `paraLLEl-GS`** — Prevented inherited `PS2X_NATIVE_DRAW=1` from overriding `paraLLEl-GS` capture-only mode during seamless renderer switches and cross-renderer savestate loads, ensuring resident GS texture uploads and VU1 programs always restore cleanly.
- **60 FPS collision clipping through locked doors and fences** — Re-inserted gated world-object collision descriptors into the spatial collision grid on non-tick 60 Hz frames, preventing players from pushing through locked doors and wooden fences at 60 FPS.
- **Missing spellbook and Highlight-textured meshes** — Added support for PS2 GS `Highlight` and `Highlight2` texture functions (`TEX0.TFX = 2 / 3`) in both Geo renderer and Geo RT, fixing Cyrille's missing spellbook and other models using highlight modulation.
- **Live DLSS reconfiguration and on-screen upscaler indicator** — Fixed live DLSS / DLSS RR switching (proper GPU idle sync and feature resource release), removed the forced `Native AA` override on DLSS RR, and kept the on-screen upscaler indicator populated across active, native Geo RT, and fallback states.

---

## [0.8.1 Beta] — 2026-12-03

### Fixed
- **Geo renderer texture corruption on AMD GPUs** — Fixed Vulkan texture upload layout-transition ordering and transfer barriers in the Geo renderer, and switched static textures to sampled-only image usage.
- **Vulkan GPU selection & static-ROP fallback on older GPUs** — Added a static-pipeline fallback when `VK_EXT_extended_dynamic_state3` is unavailable (enabling hardware Geo renderer support on older Vulkan 1.2 GPUs such as Intel Ivy Bridge / Haswell `hasvk`), and updated device priority so hardware GPUs are always preferred over CPU software Vulkan (`llvmpipe`).

### Improved
- **System Compatibility Check** — Expanded `--check-gpu` and the launcher compatibility report with GPU type, driver name/version, a full list of detected Vulkan devices, software-renderer warnings, and `./GeoFortress.sh --check-gpu` support on Linux.

---

## [0.8.0 Beta] — 2026-12-03

> **Geo RT prototype note** — Geo RT is an early experimental prototype intended as a preview of upcoming ray-tracing capabilities. Visual glitches, lighting edge cases, and scene-specific artifacts are expected; enabling Geo RT for the first time in a session may also pause briefly for 1–2 seconds during shader/acceleration-structure warmup. It is disabled by default and incurs zero overhead when off.

### Added
- **Geo RT Preview build** — Optional Vulkan Ray Query hardware ray tracing with soft shadows, reflections, ambient occlusion, colored emissive GI, water reflections, and on-the-fly GPU PBR material generation (`PS2X_PT_MODE`, off by default).
- **RT Denoisers** — Selectable cross-vendor ReBLUR (default), NVIDIA DLSS Ray Reconstruction (4/4.5), and fast SVGF (`PS2X_PT_DENOISER`).
- **Temporal Upscaling & Frame Generation** — On-demand support for AMD FSR 3.1.6 / FSR 4.1.2, NVIDIA DLSS 4 / 4.5 (Transformer presets K/L/M/J), and NVIDIA DLSS Frame Generation / Multi-Frame Generation (2x/3x/4x), all off by default with one-click SDK download in the launcher and `GeoFortress.sh --download-upscalers`.
- **Native Blur & Upgraded Audio Engine** — Added `Native blur` (`PS2X_NATIVE_BLUR`) for scale-matched dialogue and depth-of-field softness, 8-tap Blackman-Harris Sinc SPU2 interpolation (`sinc` default), 32-bit float mixing with DC blocker and soft limiter, smooth Dynamic Rate Control, and live `Master volume`.
- **RT & Upscaling Tab & System Compatibility Check** — Reorganized the F1 overlay and Windows launcher with live dependent option grey-out and GPU/driver readiness checks for Geo RT, FSR, DLSS, and Frame Generation.

### Changed
- **Renderer & MSAA Guards** — Locked `Renderer` switching when aspect ratio is wider than 16:9 (`21:9`/`32:9`), and limited `MSAA` to `<= 4x` internal resolution (intended for native/low resolutions for softer edges).
- **Savestate & Pipeline Cache Robustness** — Added Vulkan pipeline cache header validation and full renderer/cache reset on savestate load while preserving backwards compatibility with existing `.state` files.

### Fixed
- **Widescreen Title Screen & Rendering Fixes** — Fixed seamless full-aspect title screen and Load menu dimming across 16:9/21:9/32:9, savestate palette syncing, and Draw Distance 3x stability.

---

## [0.7.8 Beta] — 2026-12-01

### Added
- **Instant intro skip** — Added `Skip intro` (`Off`, `Logos`, `Intro movie`, `Logos & intro`) to the Gameplay tab, launcher, and `recomplauncher.json` (`PS2X_SKIP_INTRO`), jumping directly to the opening movie or title screen on both USA and Japan releases.
- **In-game screenshots (`F12`)** — Pressing `F12` saves a lossless PNG to `screenshots/` on a background thread, automatically cropping black bars when the overlay is closed.

### Changed
- **Mailbox VSync by default** — Switched default `PS2X_PRESENT_PACING` to `mailbox` across the runtime, in-game menu, launcher, and `recomplauncher.json`, with a dedicated low-latency frame pacer (`waitGpu` + 4 ms hold cap) and automatic fallback to FIFO when Mailbox is unavailable.

### Fixed
- **Dialogue speech-tail seam** — Padded the unused atlas border on upload and aligned tail sprite coordinates in the Geo renderer, removing dark border seams and pixel steps across `1×–10×` scaling.

---

## [0.7.7 Beta] — 2026-11-30

> **Experimental Linux / Steam Deck note** — Built and smoke-tested in a virtualized environment without real Linux or Steam Deck hardware on hand; hardware-specific issues are possible and bug reports are welcome.

### Added
- **Experimental Linux x64 / Steam Deck build** — Portable `.tar.gz` built against `glibc 2.35` (Ubuntu 22.04+ / SteamOS 3+) with statically linked LGPL FFmpeg, `libstdc++`, and `libgcc`. Includes US and JP runners, native Linux `GeoChdTool` for `.iso`/`.chd` extraction, `GeoFortress.sh`, POSIX `ucontext` fibers, Wayland/X11 Vulkan presentation, Linux `/proc` + `/sys/class/drm` telemetry, and automatic `SteamDeck=1` defaults.
- **10× (~8K) internal resolution** — Raised the resolution cap from `8×` to `10×` and added approximate resolution labels (`~480p` to `~8K`) across the overlay, launcher, and `recomplauncher.json`.
- **Distance culling** — Added live 4-mode haze/culling control (`Original (PS2)`, `Match draw distance`, `Light`, `Off`, `PS2X_DISTANCE_CULLING`) across Geo renderer and `paraLLEl-GS` for US and JP.
- **Left-stick menu navigation** — Added left analog stick support alongside D-pad and mouse in the in-game overlay.

### Changed
- **Model outlines GPU optimization** — Tracked alpha-only target writes (`alphaGeneration`) to skip redundant full-screen table passes and pooled scratch images (`scratchPool_`), improving performance with default `Original (PS2)` outlines at high resolutions.
- **RecompLauncher sync** — Updated `recomplauncher.json`, `GeoFortress.exe`, and `GeoFortress.sh` for Windows + Linux, USA + Japan verification, JP settings sync, and new graphics options.
- **Menu description wrapping** — Added word wrapping and vertical centering in the F1 overlay description box.

### Fixed
- **Live aspect/resolution `VK_ERROR_DEVICE_LOST`** — Deferred release of resized `OutputFrame` swapchain handoff images and semaphores until the present queue and next frame fence complete.
- **Pre-0.7.5 savestate compatibility** — Moved CD pseudo-LBN mappings into an optional `cd-files` savestate section and silenced empty `gs` section warnings on `Geo → paraLLEl-GS` loads.

---

## [0.7.5 Beta] — 2026-11-30

### Added
- **Japanese release (`SLPM-66646`) support** — Full NTSC-J recompilation at feature parity with USA, with automatic region detection, dual runner launch, and `BISLPM-66646` save import in `GeoFortress.exe`.
- **Model outlines (`PS2X_OUTLINES`)** — Live 3-mode cel-shading contour control (`Original (PS2)`, `Thin (HD)`, `Off`) across Geo renderer and `paraLLEl-GS`.
- **System compatibility check** — Pre-launch diagnostics in `GeoFortress.exe` checking 64-bit Windows, AVX2, RAM, and live Vulkan GPU features (`--check-gpu`) with a one-click report copy.
- **Vulkan 1.2+ & Intel GPU compatibility** — Added single-queue shared presentation (Intel Arc / iGPU), lowered the minimum requirement to Vulkan 1.2 via `VK_KHR_dynamic_rendering` and `VK_KHR_synchronization2`, clamped `lineWidth`, added `D24_UNORM_S8_UINT` depth fallback, and added automatic fallback to `paraLLEl-GS` when `dynamicRop` is unavailable.
- **Persistent cutscene & menu backgrounds** — Preserved active color render targets across savestates and live aspect, scale, and MSAA changes in the Geo renderer.

### Changed
- **Smaller runner binaries** — Compiled recompiled game functions with size optimization (`/O1` / `-Os`) and `/OPT:ICF`, reducing each runner by ~14–20 MB while keeping runtime and VU1 code at `/O2`.
- **Launcher & overlay layout** — Enlarged default launcher window (`1440×902` with work-area clamping), expanded F1 card height for 8 rows, and refreshed the README banner.

### Fixed
- **FMV & CD playback after renderer switch** — Persisted pseudo-LBN tables and movie HLE decoder state across renderer switches and savestates on both US and JP.

---

## [0.7.2 Beta] — 2026-11-29

### Added
- **5-tab in-game menu** — Reorganized the `R1 + Select` / `Esc` / `F1` overlay into `Display`, `Graphics`, `Gameplay`, `States`, and `System`.
- **Save states manager** — Built-in `States` tab for slots 1–9 with timestamps, file sizes, save/load, and two-step delete.
- **Draw distance (`PS2X_DRAW_DISTANCE`)** — Live scaling (`1× (PS2)` default, `1.5×`, `2×`, `3×`).
- **Sprite filtering (`PS2X_GSN_SPRITE_FILTER`)** — Live toggle between crisp nearest-neighbor (default) and bilinear filtering in the Geo renderer.
- **Redesigned launcher settings** — 5-tab settings view in `GeoFortress.exe` including a `Debug` tab for `PS2X_*` diagnostic switches and `Reset Defaults`.

### Fixed
- **60 FPS slope camera** — Removed elevation jitter when moving up and down slopes at 60 FPS.
- **Overlay header & settings sync** — Fixed title overlap in the F1 menu header and synchronized new options between launcher, overlay, and `ps2EntryRunner.settings.ini`.

---

## [0.7.11 Beta] — 2026-11-29

### Changed
- **Native C# WPF launcher** — Rewrote `GeoFortress.exe` as a standalone C# WPF executable for faster startup and no console flicker.
- **Undub compatibility** — Verified out-of-the-box support for community Undub patches applied to a clean USA (`SLUS-21567`) Redump ISO.

---

## [0.7.1 Beta] — 2026-11-29

### Added
- **Ultrawide aspect ratios** — Live `16:10`, `21:9`, and `32:9` viewport expansion alongside `4:3` and `16:9`, keeping HUD and FMVs properly framed.
- **PS2 / PCSX2 save import** — Direct launcher import for `.ps2`, `.mcd`, `.psu`, and PCSX2 folder memory cards with automatic backups.
- **Cross-vendor GPU telemetry** — Compact default `F3` overlay with NVIDIA, AMD, and Intel GPU metrics.
- **Log rotation & pipeline cache** — Automatic 5-run log rotation and `PS2X_GSN_PIPELINE_CACHE` support.

### Fixed
- **60 FPS camera jitter** — Fixed micro-jitter in static camera zones and combat zoom.
- **Live render target resize** — Fixed target shrinking when switching aspect ratios or resolution scale live.

---

## [0.7.0 Beta] — 2026-11-29

### Highlights
- **Initial public beta** — Native Windows x64 static recompilation of _Shining Force EXA_ (USA `SLUS-21567`).
- **Vulkan Geo renderer** — Live `1×–8×` scaling, MSAA, anisotropic filtering, FXAA/SMAA, anti-blur, persistent shader cache, and live switching to `paraLLEl-GS`.
- **Native runtime subsystems** — 60 FPS gameplay, recompiled IOP audio on a 48 kHz host mixer, FFmpeg FMVs (`libmpeg` HLE), SDL3 gamepad + rumble, file-backed memory cards, and cross-renderer savestates.
