# Changelog

All notable changes to **Project Geo-Fortress** are documented in this file.

---

## [0.7.5 Beta] — 2026-11-30

### Highlights — Full Japanese Release (`SLPM-66646`) Support
- **Complete NTSC-J (`SLPM-66646`) Parity**: Full static recompilation (`11,698` functions, `645` VU1 microprogram images, `619` sub-tick 60 FPS functions) running at full parity with the USA release — native 60 FPS, 16:9 / ultrawide, Vulkan Geo renderer, FFmpeg FMVs, seamless renderer switching, and smooth output filter by default.
- **Unified Dual-Region Launcher (`GeoFortress.exe`)**: Automatically detects USA (`SLUS-21567`) or Japan (`SLPM-66646`) disc images (`.iso`, `.chd`, `.bin/.cue`, or extracted folders), launches the matching runner (`ps2EntryRunner.exe` / `ps2EntryRunner_jp.exe`), and imports both `BASLUS-21567` and `BISLPM-66646` PS2 saves.

### Added
- **Model Outlines (`Graphics` tab & Launcher, `PS2X_OUTLINES`)**: Live 3-mode cel-shading contour control across both `Geo renderer` and `paraLLEl-GS` — **Original (PS2)** (default), **Thin (HD)** (crisp thin contour without high-res double-vision), and **Off** (completely removes the outline pass).
- **Pre-Launch System Compatibility Check**: New **System Compatibility Check** button in `GeoFortress.exe` verifying 64-bit Windows, CPU AVX2, RAM, `vulkan-1.dll`, and live GPU/Vulkan capabilities (`--check-gpu`), reporting `COMPATIBLE (OK)`, `CONDITIONAL (OK)` with specific limitations, or `NOT COMPATIBLE` with blocking issues and a **Copy Report** button.
- **Intel Arc, Intel UHD 770 & Vulkan 1.2+ Compatibility Layer**:
  - Added single graphics queue (`queueCount == 1`) shared presentation support (fixes startup crashes on Intel Arc and Intel integrated GPUs).
  - Lowered minimum Vulkan requirement from **1.3 to 1.2** via `VK_KHR_dynamic_rendering` + `VK_KHR_synchronization2` with zero performance or quality impact on Vulkan 1.3+ GPUs.
  - Added `lineWidth` hardware clamping (`lineWidthRange`), `D32_SFLOAT_S8_UINT → D24_UNORM_S8_UINT` depth-stencil fallback, Intel `present_wait` quirk handling, automatic fallback to `paraLLEl-GS` when `dynamicRop` is unavailable, and a clear Windows error dialog if a compatible Vulkan driver is missing.
- **Persistent Cutscene & Menu Backgrounds (`engine-targets`)**: Savestates and live Aspect / Resolution Scale / MSAA changes now preserve active color render targets in `Geo renderer` (and across `Geo → paraLLEl → Geo`), preventing black/gray backgrounds in dialogue cutscenes and equipment menus.

### Changed & Improved
- **Smaller Runner Binaries**: Compiled recompiled game functions with size optimization (`/O1` / `-Os`) and enabled `/OPT:ICF` on `lld-link` while keeping `ps2_runtime`, overrides, and VU1 programs on full `/O2`, trimming ~14–20 MB per runner (`~16.4 MB` each in release `.zip`).
- **UI Polish**: Enlarged default launcher window (`1200×752 → 1440×902`, +20% scale with automatic work-area clamping for smaller/high-DPI screens), increased F1 settings card height (`516 → 552`) so 8 rows fit cleanly above the description bar, and refreshed the GitHub README banner.

### Fixed
- **FMV & CD Playback After Renderer Switch**: Persisted pseudo-LBN file tables (`sfexaCdStateIo`) and movie HLE decoder state (`sfexa-movie-hle`) so FMVs start reliably after switching renderers or loading savestates on both US and JP.

---

## [0.7.2 Beta] — 2026-11-29

### Added
- **Redesigned 5-Tab In-Game Menu (`R1 + Select`, `Esc`, `F1`)**: Reorganized into **Display**, **Graphics**, **Gameplay**, **States**, and **System** tabs for faster navigation and cleaner layout.
- **Save States Manager (`States` tab)**: Built-in slot manager for slots 1–9 showing slot status, timestamp, and file size, with one-click **Save**, **Load**, and two-step **Delete** directly inside the overlay.
- **Draw Distance (`Graphics`)**: Live draw distance scaling (`1× (PS2)`, `1.5×`, `2×`, `3×`), defaulting to **`1× (PS2)`** for original hardware parity (`PS2X_DRAW_DISTANCE`).
- **Sprite Filtering (`Graphics`)**: Live toggle between **Off** (crisp unfiltered pixels, now default) and **On** (bilinear filtered sprites) in the Vulkan Geo renderer (`PS2X_SPRITE_FILTER`).
- **Redesigned Launcher Settings (`GeoFortress.exe`)**:
  - 5 rounded-pill tabs (**Display**, **Graphics**, **Gameplay**, **Game Data**, **Debug**).
  - New **Debug** tab exposing hidden `PS2X_*` diagnostic switches (hardware/HLE backend toggles, renderer debug flags, and a custom environment variable field) plus **Reset Defaults**.
  - Updated 60 FPS description to *"Native 60 FPS rendering, camera & animations while preserving original game logic"*.

### Fixed
- **60 FPS Slope Camera Smoothness**: Fixed camera follow elevation jitter when running up and down slopes at 60 FPS (`overrides/sfexa_60fps.cpp`).
- **In-Game Menu Header Layout**: Fixed the `Settings` title overlapping the `GEO-FORTRESS` badge at the top of the overlay.
- **Launcher & Overlay Settings Sync**: Synchronized `PS2X_DRAW_DISTANCE`, `PS2X_SPRITE_FILTER`, and default values across `GeoFortress.exe`, the F1 overlay, and `ps2EntryRunner.settings.ini`.

---

## [0.7.11 Beta] — 2026-11-29

### Changed
- **Native C# WPF Launcher (`GeoFortress.exe`)**: Rewrote the launcher from a PowerShell wrapper into a self-contained C# WPF executable for faster startup, cleaner UI, and zero PowerShell window flicker.
- **Undub Compatibility**: Documented and verified out-of-the-box support for community Undub patches applied to a clean USA (`SLUS-21567`) Redump ISO.

---

## [0.7.1 Beta] — 2026-11-29

### Added
- **Ultrawide Aspect Ratios**: Added live `16:10`, `21:9`, and `32:9` horizontal viewport expansion alongside `4:3` and `16:9`, keeping HUD/portraits on their native grid and FMVs/event cards framed cleanly.
- **PS2 / PCSX2 Save Import**: Added save import directly in the launcher for `.ps2`, `.mcd`, `.psu`, and PCSX2 Folder Memory Cards with automatic backups.
- **Cross-Vendor GPU Telemetry**: Improved `F3` performance overlay with compact default mode and NVIDIA / AMD / Intel GPU metrics via PDH.
- **Log Rotation & Pipeline Cache**: Added automatic log rotation (keeping the last 5 runs) and `PS2X_GSN_PIPELINE_CACHE` support in the Geo renderer.

### Fixed
- Fixed 60 FPS camera micro-jitter in static camera zones and combat follow zoom.
- Fixed live render target shrinking when switching aspect ratios or internal resolution scales.

---

## [0.7.0 Beta] — 2026-11-29

### Highlights
- Initial public beta of **Project Geo-Fortress** for Windows x64.
- Custom **Vulkan 1.3 Geo Renderer** with live 1×–8× internal resolution scaling, MSAA, Anisotropic Filtering, Post AA (FXAA / SMAA), Anti-Blur, persistent shader cache, and seamless live switching to `paraLLEl-GS`.
- Native 60 FPS gameplay, recompiled IOP audio on a 48 kHz host mixer, FFmpeg-decoded FMVs (`libmpeg` HLE), SDL3 gamepad + rumble support, file-backed memory cards, and cross-renderer savestates.
