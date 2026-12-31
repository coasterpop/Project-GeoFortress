Project Geo-Fortress (0.9.2 Beta)
Static Recompilation & Native Windows PC Port of Shining Force EXA (PS2, 2007)
Repository: https://github.com/coasterpop/Project-GeoFortress

CURRENT STATUS
Playable on Windows 10/11 (64-bit) at native 60 FPS (with optional high-FPS
3D interpolation, OpenSubdiv geometry tessellation, hardware Geo RT v2.2
Normal/High with SVGF+ or NVIDIA DLSS Ray Reconstruction, Water V2 + wet
shorelines, BRDF V2 + skin SSS + rain wetness, temporal upscaling, and
anti-ringing Lanczos / FSR 1.0 EASU + Hybrid RCAS output scaling) using the
unified core Vulkan 1.2+ Geo renderer (resolving AMD GPU black-screen and
AMD RDNA2 Geo RT pipeline issues) or paraLLEl-GS. Both USA (NTSC-U / Undub)
and Japan (NTSC-J) editions are supported side by side.

REQUIREMENTS
- Windows 10 or 11 (64-bit) on an AVX2-capable x64 CPU with a Vulkan 1.2+
  capable GPU and current drivers (32-bit Windows and Windows 7/8 are not supported)
- Microsoft Visual C++ 2015-2022 Redistributable (x64)
- Your own legally obtained copy of Shining Force EXA:
  - USA / NTSC-U (SLUS-21567, including Undub)
  - Japan / NTSC-J (SLPM-66646)
- ~4.5 GB of free disk space per installed region
- Gamepad (recommended, with SDL3 rumble support) or keyboard & mouse

QUICK START
1. Extract the entire release folder to a writable directory
   (for example C:\Games\ProjectGeoFortress -- avoid Program Files).
2. Run GeoFortress.exe and click Play
   (or Data & Saves > Install Image / Install Folder).
3. Select your local disc backup image (.iso, .chd, .bin, .cue, .img) or a
   folder containing the extracted files from your own disc.
   Your original backup files are read-only and never modified.
4. Wait for hash verification and extraction to finish, then click Play.
   You can install both NTSC-U and NTSC-J side by side and switch regions
   directly from the launcher.

Supported disc formats:
- Standard DVD .iso (2048-byte sectors)
- Raw .bin / .cue / .img backups (2048, 2336, 2352, or 2448-byte sectors)
- DVD .chd backups using the bundled GeoChdTool.exe (libchdr)
- Extracted disc folders containing SLUS_215.67 or SLPM_666.46 and game data

CONTROLS & HOTKEYS
Native keyboard, mouse, and gamepad controls include 4 keyboard/mouse presets
(Classic, PC Mouse + WASD, Keyboard Arrows, Left-Hand Mouse), Custom dual-slot
remapping, full 16-button dual-slot gamepad remapping with analog trigger
threshold, 3D mouse aiming (Off / Aim & Cast / Aim Only), contextual menu
clicks, a custom auto-hiding cursor, and Hold/Toggle walking — configurable in
both GeoFortress.exe (Settings > Controls) and the in-game F1 Controls tab.

- R1 + Select, Esc, or F1 : Open / close in-game settings menu
                            (System, General, Display with Sharp / Smooth /
                             Lanczos AR / FSR 1.0 EASU & RCAS sharpening,
                             Graphics with OpenSubdiv geometry tessellation,
                             Ray Tracing with Normal/High RT quality and SVGF+
                             or NVIDIA DLSS RR denoising, Audio, Controls for
                             KB/M & Gamepad, and States manager with 9 preview
                             slots, Overwrite? confirmation & Undo — 7
                             languages, embedded OFL fonts, and Light default /
                             Dark / Auto themes)
- Alt + Enter             : Toggle windowed / borderless fullscreen
- F2                      : Hide / show gameplay HUD (keeps dialogs & menus)
- F3                      : Cycle performance overlay
                            (Compact / Top Bar / Detailed / Off)
- F5 / F9                 : Quick save / load savestate
- F6 / F7                 : Previous / next savestate slot (1-9)
- F12                     : Save clean PNG screenshot to screenshots/
- M (F10 in mouse presets): Toggle audio mute

LAUNCHER FEATURES
- Home quick-preset pills (PS2 Authentic, HD Classic, Handheld, Geo RT) with
  one-click Undo.
- Drag-and-drop disc images/folders to install or .ps2/.psu/.mcd saves to
  import, plus one-click Save Backup (.zip) in Data & Saves.
- Extended full-width LargeMap rendering across 16:9, 21:9, and 32:9.

OPTIONAL RT, TESSELLATION & UPSCALER LIBRARIES
- Geometry tessellation (Settings > Graphics > Geometry tessellation):
  Off (default), Characters, or All. Selecting All builds a one-time local L0
  world cache from your installed disc automatically (~30 s; subsequent
  launches start instantly).
- Open Settings > Graphics / Ray Tracing in GeoFortress.exe to download
  official AMD FidelityFX FSR 3.1/4 and NVIDIA DLSS 4/4.5 + Ray Reconstruction
  + Frame Generation libraries into runtime/upscalers/.
- DLSS Frame Generation requires NVIDIA RTX 40+ on Windows (2x on RTX 40,
  MFG 3x/4x on RTX 50+) with Hardware-Accelerated GPU Scheduling enabled.

FILES & UPGRADING TO A NEWER VERSION
This release package is portable:
- Installed game data : data/game/ (and data/game_jp/ or data/game_us/)
- Memory card saves   : saves/mc0 and saves/mc1
- Save states & thumbs: saves/states/slot1.state .. slot9.state (+ slotN.png; saves/states/jp/ for NTSC-J)
- Screenshots         : screenshots/
- Settings            : config/ps2EntryRunner.settings.ini,
                        config/ps2EntryRunner.controls.ini (created on edit),
                        and config/settings.json
- Logs                : generated/launcher/
- File hashes         : SHA256SUMS.txt
- Licenses & source   : LICENSE.txt, licenses/, source/

When upgrading from v0.9.0 or v0.9.1, keep your data/, saves/, config/, and
runtime/upscalers/ folders — your existing settings and controls are preserved
(legacy generated/launcher/settings.json and both US and JP
runtime/ps2EntryRunner*.settings.ini / runtime/ps2EntryRunner*.controls.ini
files are migrated into config/ automatically). When upgrading from v0.8.x,
first launch performs a one-time settings and shader cache refresh (backing up
your previous .settings.ini to .v08.bak while preserving your selected language,
saves, save states, and upscaler DLLs).
The launcher also checks GitHub for new releases automatically.

LEGAL & LICENSE
Project Geo-Fortress is an independent, non-commercial fan project and is not
affiliated with, endorsed by, sponsored by, or approved by SEGA Corporation or
Neverland Co., Ltd. Shining Force EXA (c) 2007 SEGA was developed by Neverland
Co., Ltd. and published by SEGA. All trademarks, characters, logos, and
original assets belong to their respective owners.

This release contains no copyrighted game binaries, disc data, or BIOS files.
You must supply your own legally obtained copy of Shining Force EXA. Requests
for copyrighted game files or disc images are not supported.

Project Geo-Fortress source code is licensed under GNU GPL-3.0 (LICENSE.txt),
matching PS2Recomp (https://github.com/ran-j/PS2Recomp). Full third-party
license texts (libchdr BSD-3-Clause + LZMA + miniz MIT, OpenSubdiv Apache-2.0,
AMD FidelityFX SDK MIT, NVIDIA Streamline SDK headers MIT, OFL-1.1 fonts,
SDL3, FFmpeg LGPL-2.1, zlib, brotli, libjxl, libwebp, Dear ImGui, paraLLEl-GS
LGPL-3.0, Granite, raylib, zstd, SMAA, VMA, Volk) are included in the
licenses/ folder.
