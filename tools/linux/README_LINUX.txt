================================================================
Project Geo-Fortress — Linux x64 & Steam Deck Manual
(Experimental Build)
================================================================

1. SYSTEM REQUIREMENTS
----------------------
- OS:      64-bit Linux (x86-64 with SSE4.2+, glibc 2.35+)
           Tested / compatible with SteamOS (Steam Deck), Ubuntu 22.04+,
           Debian 12+, LMDE 6+, Fedora, Arch, Bazzite, and similar distros.
- GPU:     Vulkan 1.2+ capable GPU (AMD RADV, NVIDIA, Intel ANV / Mesa).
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
     Drop your `.iso` or `.chd` file directly into `data/`.
     On the first run, `GeoFortress.sh` will automatically extract the disc
     into `data/` using the bundled `GeoChdTool` (no external tools or root
     permissions required).
   - Option B (Pre-extracted files):
     Copy the extracted disc contents (`SLUS_215.67` or `SLPM_666.46`,
     `DIRIMAGE.DAT`, `DIRINFO.BIN`, `SFBGM.AFS`, `MODULES.BIN`, etc.) into
     `data/`.
3. Launch the game:
     ./GeoFortress.sh

   You can also pass a disc image or folder directly:
     ./GeoFortress.sh /path/to/ShiningForceEXA.chd
     ./GeoFortress.sh /path/to/extracted_disc_folder


3. STEAM DECK SETUP (GAME MODE)
-------------------------------
1. Switch to Desktop Mode and extract this archive (e.g. ~/Games/ProjectGeoFortress).
2. Drop your `.iso` or `.chd` (or extracted disc files) into `data/`.
   Tip: If using `.iso` or `.chd`, run `./GeoFortress.sh` once in Desktop Mode
   (or Konsole) to watch extraction progress, or let it extract automatically
   on first launch. After extraction completes, you may delete the `.iso`/`.chd`
   from `data/` to save SSD space.
3. Make sure the scripts/binaries are executable (already set inside the archive):
     chmod +x GeoFortress.sh ps2EntryRunner ps2EntryRunner_jp GeoChdTool
4. In Steam (Desktop Mode), choose:
     Games -> Add a Non-Steam Game to My Library -> Browse -> GeoFortress.sh
5. Return to Game Mode and launch Project Geo-Fortress!

Steam Deck Automatic Defaults (`SteamDeck=1`):
- Display:    Borderless Fullscreen, 16:10 (1280x800)
- Graphics:   2x internal resolution, MSAA off, Post AA off, Smooth output filter
- Everything else stays at built-in defaults.
- Any changes made in the in-game menu are saved to
  `ps2EntryRunner.settings.ini` (or `ps2EntryRunner_jp.settings.ini`) and
  override the defaults on future launches.


4. IN-GAME MENU & CONTROLS
--------------------------
Open / Close Settings & Save States Overlay:
- Gamepad:   R1 + Select
- Keyboard:  F1 or Esc

Menu Navigation (PlayStation button prompts):
- L1 / R1:               Switch tabs (Display, Graphics, Gameplay, States, System)
- D-pad or Left Stick:   Move selection & change values
- X (Cross):             Apply / Confirm / Load or Save state
- O (Circle):            Close menu
- Mouse:                 Full hover & click support

Useful Keyboard Shortcuts:
- F1 / Esc:     In-game settings & save states menu
- F3:           Performance & hardware telemetry overlay (FPS, CPU, GPU, VRAM)
- Alt + Enter:  Toggle fullscreen / windowed
- M:            Mute / unmute audio

In-Game Features:
- Seamless renderer switching between Geo renderer and paraLLEl-GS
  (Display -> Renderer).
- Built-in save states manager with 9 slots (States tab).
- Native 60 FPS mode, aspect ratios (4:3, 16:10, 16:9, 21:9, 32:9),
  resolution scaling (1x to 10x), anisotropic filtering, draw distance,
  model outlines, and post-processing options.


5. SAVES, SETTINGS & LOGS
-------------------------
- Memory cards:  `mc0/` and `mc1/` (created next to the runner)
- Save states:   `states/slot1.state` .. `slot9.state`
- Settings:      `ps2EntryRunner.settings.ini` / `ps2EntryRunner_jp.settings.ini`
- Run logs:      `logs/run_YYYYMMDD_HHMMSS.log` (last 5 runs kept automatically)


6. TROUBLESHOOTING & DIAGNOSTICS
--------------------------------
- Check Vulkan 1.2+ GPU detection:
    ./GeoFortress.sh --check-gpu
- Geo RT upscalers on Linux:
    - AMD FSR 3.1.4 Vulkan is built into the Linux binaries out of the box.
    - For NVIDIA DLSS 3/4/4.5, run `./GeoFortress.sh --download-upscalers`
      (requires the proprietary NVIDIA Linux driver with `libnvidia-ngx.so.1`).
- If you report an issue, please attach the latest log file from `logs/`
  and the output of `./GeoFortress.sh --check-gpu`.
