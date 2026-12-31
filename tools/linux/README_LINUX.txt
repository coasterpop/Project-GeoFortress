================================================================
Project Geo-Fortress (v0.9.2 Beta) — Linux x64 & Steam Deck Manual
================================================================

1. SYSTEM REQUIREMENTS
----------------------
- OS:      64-bit Linux (x86-64 with SSE4.2+, glibc 2.35+)
           Compatible with SteamOS (Steam Deck), Ubuntu 22.04+, Debian 12+,
           LMDE 6+, Fedora, Arch, Bazzite, and similar distros.
- GPU:     Vulkan 1.2+ capable GPU (AMD RADV, NVIDIA, Intel ANV / Mesa;
           unified core Vulkan 1.2+ pipeline resolving AMD GPU black-screen
           and AMD RDNA2 Geo RT pipeline issues).
- Audio:   PipeWire, PulseAudio, or ALSA (detected automatically).
- Display: Native Wayland (including SteamOS Gamescope) or X11.
- Game:    Your own legal copy of Shining Force EXA:
           - NTSC-U (SLUS_215.67, including Undub)
           - NTSC-J (SLPM_666.46)


2. QUICK START (INSTALLING GAME DATA)
-------------------------------------
1. Extract this archive into a folder of your choice, e.g.:
     ~/Games/ProjectGeoFortress
2. Place your Shining Force EXA disc image or extracted disc files into the
   `data/` subfolder:
   - Option A (Automatic extraction):
     Drop your `.iso`, `.chd`, `.bin`/`.cue`, or `.img` file into `data/`.
     On first run, `GeoFortress.sh` extracts the disc into `data/game_us/` or
     `data/game_jp/` using the bundled `GeoChdTool` (supports 2048, 2336, 2352,
     and 2448-byte sectors; no external tools or root permissions required).
   - Option B (Pre-extracted files):
     Copy the extracted disc contents (`SLUS_215.67` or `SLPM_666.46`,
     `DIRIMAGE.DAT`, `DIRINFO.BIN`, `SFBGM.AFS`, `MODULES.BIN`, etc.) into
     `data/` (or `data/game_us/` and `data/game_jp/` side by side).
3. Launch the game:
     ./GeoFortress.sh

   On desktop sessions with zenity or kdialog installed, running
   `./GeoFortress.sh` with no disc data opens a graphical disc picker, and when
   both NTSC-U and NTSC-J are installed with no region flag, a graphical region
   picker lets you choose which edition to launch.

   Optional arguments and environment switches:
     ./GeoFortress.sh --help
     ./GeoFortress.sh --us              # Launch NTSC-U when both are installed
     ./GeoFortress.sh --jp              # Launch NTSC-J when both are installed
     ./GeoFortress.sh --region=jp       # Explicit region flag
     ./GeoFortress.sh --install-desktop # Add application menu shortcut
     ./GeoFortress.sh /path/to/ShiningForceEXA.chd
     ./GeoFortress.sh /path/to/extracted_disc_folder
     SFEXA_REGION=JP ./GeoFortress.sh   # Force NTSC-J when both are installed
     SFEXA_REGION=US ./GeoFortress.sh   # Force NTSC-U when both are installed


3. STEAM DECK SETUP (GAME MODE)
-------------------------------
1. Switch to Desktop Mode and extract this archive (e.g. ~/Games/ProjectGeoFortress).
2. Drop your `.iso`, `.chd`, or `.bin`/`.cue` (or extracted disc files) into `data/`.
   Tip: Run `./GeoFortress.sh` once in Desktop Mode (or Konsole) to watch
   extraction progress, or let it extract automatically on first launch. After
   extraction completes, you may remove the disc image from `data/` to save space.
3. Make sure the scripts and binaries are executable (already set inside the archive):
     chmod +x GeoFortress.sh ps2EntryRunner ps2EntryRunner_jp GeoChdTool
4. In Steam (Desktop Mode), choose:
     Games -> Add a Non-Steam Game to My Library -> Browse -> GeoFortress.sh
5. Return to Game Mode and launch Project Geo-Fortress.

Steam Deck Automatic Defaults (`SteamDeck=1`):
- Display:    Borderless Fullscreen, 16:10 (1280x800)
- Graphics:   2x internal resolution, MSAA off, Post AA off, Smooth output filter
- Telemetry:  Compact Top Bar performance overlay (`PS2X_SHOW_FPS=bar`)
- Everything else stays at built-in defaults.
- Any changes made in the in-game menu are saved to
  `config/ps2EntryRunner.settings.ini` and override the defaults on future
  launches.


4. IN-GAME MENU & CONTROLS
--------------------------
Open / Close Settings & Save States Overlay:
- Gamepad:   R1 + Select (or RB + View)
- Keyboard:  F1 or Esc

Menu Navigation:
- L1 / R1 (LB / RB):     Switch tabs (System, General, Display, Graphics,
                         Ray Tracing, Audio, Controls, States)
- D-pad or Left Stick:   Move selection & change values
- X / A:                 Apply / Confirm / Load or Save state
- O / B:                 Close menu
- Mouse:                 Full hover & click support

Keyboard, Mouse & Gamepad Controls (Controls tab):
- KB/M Presets: Classic (default), PC Mouse + WASD, Keyboard Arrows,
                Left-Hand Mouse, and Custom dual-slot remapping (keys, mouse
                buttons, scroll wheel, and hotkeys) with conflict detection.
- Gamepad:      Full 16-button dual-slot PS2 gamepad remapping and analog
                trigger threshold (L2 / R2) with Reset gamepad.
- Mouse Aiming: Optional 3D cursor aiming (Off / Aim & Cast / Aim Only),
                contextual menu confirm/cancel clicks, custom DPI-aware cursor
                with idle auto-hide, and Hold/Toggle walk modifier.

Keyboard Shortcuts (customizable in Controls tab):
- F1 / Esc:     In-game settings & save states menu
- F2:           Hide / show gameplay HUD (keeps dialogs & menus visible)
- F3:           Cycle performance overlay (Compact / Top Bar / Detailed / Off)
- F5 / F9:      Quick save / load savestate
- F6 / F7:      Previous / next savestate slot (1-9)
- F12:          Save clean PNG screenshot to `screenshots/`
- Alt + Enter:  Toggle fullscreen / windowed
- M (or F10):   Mute / unmute audio (`F10` in mouse presets)

In-Game Features:
- Seamless renderer switching between Geo renderer and paraLLEl-GS
  (Display -> Renderer).
- Built-in save states manager with 9 slots, live thumbnail previews,
  Overwrite? confirmation, and one-step Undo (States tab).
- 7 interface languages, embedded OFL fonts, Light (default) / Dark / Auto
  themes, Pause in menu (Auto / On / Off), Mute in background, selectable F3
  overlay corner, and HD button prompt overrides including Keyboard & Mouse
  (General & Audio tabs).
- Native 60 FPS mode, high-FPS 3D interpolation, OpenSubdiv geometry
  tessellation (Off, Characters, or All with one-time local L0 world cache
  auto-bake from your disc), aspect ratios (4:3, 16:10, 16:9, 21:9, 32:9)
  with extended full-width LargeMap view, output scaling filters (Sharp,
  Smooth, Lanczos AR, FSR 1.0 EASU) + Hybrid RCAS sharpening (0–100%),
  resolution scaling (1x to 10x), anisotropic filtering, draw distance, model
  outlines, Geo RT (Normal / High quality with SVGF+ denoising, Water V2 + wet
  shorelines, BRDF V2 + skin SSS + rain wetness, foliage shadows/AO, and
  dark-dungeon hero light), and temporal upscaling (built-in AMD FSR 3.1.4 and
  optional NVIDIA DLSS SR).


5. SAVES, SETTINGS, UPGRADING & LOGS
------------------------------------
- Memory cards:  `mc0/` and `mc1/` (created next to the runner)
- Save states:   `states/slot1.state` .. `slot9.state` (+ `slotN.png`; `states/jp/` for NTSC-J)
- Screenshots:   `screenshots/`
- Settings:      `config/ps2EntryRunner.settings.ini`
                 (and `config/ps2EntryRunner.controls.ini` when customized;
                  legacy root `.settings.ini` / `.controls.ini` files are migrated automatically)
- Upgrading:     Extract the new archive over your existing folder or keep your
                 `data/`, `mc0/`, `mc1/`, `states/`, `config/`, and `upscalers/`
                 folders — existing settings and controls are preserved. When
                 upgrading from v0.8.x, first launch performs a one-time
                 settings and shader cache refresh (previous `.settings.ini` is
                 backed up to `.v08.bak`; language, saves, save states, game
                 data, and upscalers are preserved).
- Run logs:      `logs/run_YYYYMMDD_HHMMSS.log` (last 5 runs kept automatically, capped at 16 MB)


6. TROUBLESHOOTING & DIAGNOSTICS
--------------------------------
- Check Vulkan 1.2+ GPU detection:
    ./GeoFortress.sh --check-gpu
- Upscalers on Linux:
    - AMD FSR 3.1.4 Vulkan is built into the Linux binaries out of the box.
    - For NVIDIA DLSS 3/4/4.5, run `./GeoFortress.sh --download-upscalers`
      (requires the proprietary NVIDIA Linux driver with `libnvidia-ngx.so.1`).
- If you report an issue, please attach the latest log file from `logs/`
  and the output of `./GeoFortress.sh --check-gpu`.


7. LEGAL & LICENSES
-------------------
- Project Geo-Fortress is an independent, non-commercial fan project and is not
  affiliated with SEGA Corporation or Neverland Co., Ltd. No copyrighted game
  assets or BIOS files are included in this release.
- Source code is licensed under GNU GPL-3.0 (`LICENSE`), matching PS2Recomp;
  corresponding patches and runtime overrides are included in `source/`.
- Third-party license texts are included in `licenses/`, covering PS2Recomp
  (GPL-3.0), libchdr (BSD-3-Clause + LZMA + miniz MIT), OpenSubdiv
  (Apache-2.0), AMD FidelityFX SDK (MIT), SMAA (MIT), embedded SIL OFL 1.1
  fonts (Cinzel, Plus Jakarta Sans, JetBrains Mono), SDL3 (zlib), FFmpeg
  (LGPL-2.1), Dear ImGui (MIT), paraLLEl-GS (LGPL-3.0) with Granite (MIT),
  raylib (zlib), zstd, VMA, and Volk.
