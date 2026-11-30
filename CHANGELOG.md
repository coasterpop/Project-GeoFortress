# Changelog

Notable changes to Project Geo-Fortress.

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
- **Sprite filtering (`PS2X_SPRITE_FILTER`)** — Live toggle between crisp nearest-neighbor (default) and bilinear filtering in the Geo renderer.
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
