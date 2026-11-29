# Changelog

All notable changes to **Project Geo-Fortress** are documented in this file.

---

## [0.7.2 Beta] — 2026-11-29

### Added
- **Redesigned 5-Tab In-Game Menu (`R1 + Select`, `Esc`, `F1`)**: Reorganized into **Display**, **Graphics**, **Gameplay**, **States**, and **System** tabs for faster navigation and cleaner layout.
- **Save States Manager (`States` tab)**: PCSX2-style slot manager for slots 1–9 showing slot status, timestamp, and file size, with one-click **Save**, **Load**, and two-step **Delete** directly inside the overlay.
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
