Project Geo-Fortress (0.7.2 Beta)
Static Recompilation & Native Windows PC Port of Shining Force EXA (PS2, 2007)
Repository: https://github.com/coasterpop/Project-GeoFortress

CURRENT STATUS
Playable on Windows 10/11 (64-bit) at native 60 FPS with the Vulkan 1.3
Geo renderer. The game has not been fully tested from start to finish yet.

REQUIREMENTS
- Windows 10 or 11 (64-bit) with a Vulkan 1.3-capable GPU and current drivers
  (32-bit Windows and Windows 7/8 are not supported)
- Your own original USA / NTSC-U Shining Force EXA disc (SLUS-21567)
  Expected SLUS_215.67 SHA-1: 88cb9d8f5fec9a565fff6d38d10defb2b73904df
- ~4.5 GB of free disk space for the installed game files
- Gamepad (recommended, with SDL3 rumble support) or keyboard

QUICK START
1. Extract the entire release folder to a writable directory
   (for example C:\Games\ProjectGeoFortress -- avoid Program Files).
2. Run GeoFortress.exe and click Play
   (or Settings > Install Image (.iso/.chd/.bin/.cue) / Install Folder).
3. Select your local disc backup image (.iso, .chd, .bin, .cue, .img) or a
   folder containing the extracted files from your own SLUS-21567 disc.
   Your original backup files are read-only and never modified.
4. Wait for hash verification and extraction to finish, then click Play.

Supported disc formats:
- Standard DVD .iso (2048-byte sectors)
- Raw .bin / .cue / .img backups (2048, 2336, 2352, or 2448-byte sectors)
- DVD .chd backups using the bundled GeoChdTool.exe (libchdr)
- Extracted disc folders containing SLUS_215.67, SYSTEM.CNF, and game data

CONTROLS & HOTKEYS
- R1 + Select, Esc, or F1 : Open / close in-game settings menu
                            (Display, Graphics, Gameplay, Save States manager,
                             and System tabs — renderer, display mode, VSync,
                             resolution, MSAA, Post AA, AF, anti-blur, output &
                             sprite filtering, draw distance, aspect, 60 FPS,
                             audio, and slot 1-9 savestates)
- Alt + Enter             : Toggle windowed / borderless fullscreen
- F3                      : Cycle performance overlay (detailed / compact / off)
- M                       : Toggle audio mute
- F5 / F9                 : Save / load savestate
- F6 / F7                 : Previous / next savestate slot

FILES & UPGRADING TO A NEWER VERSION
This release package is portable:
- Installed game data : data/game/
- Memory card saves   : saves/mc0 and saves/mc1
- Settings            : runtime/ps2EntryRunner.settings.ini
                        and generated/launcher/settings.json
- Logs                : generated/launcher/
- File hashes         : SHA256SUMS.txt
- Licenses & source   : LICENSE.txt, licenses/, source/

When upgrading to a newer release, keep your data/, saves/, and
runtime/ps2EntryRunner.settings.ini when replacing the folder. The launcher
also checks GitHub for new releases automatically.

LEGAL & LICENSE
Project Geo-Fortress is an independent, non-commercial fan project and is not
affiliated with, endorsed by, sponsored by, or approved by SEGA Corporation or
Neverland Co., Ltd. Shining Force EXA (c) 2007 SEGA was developed by Neverland
Co., Ltd. and published by SEGA. All trademarks, characters, logos, and
original assets belong to their respective owners.

This release contains no copyrighted game binaries, disc data, or BIOS files.
You must supply your own legally obtained USA (SLUS-21567) copy of Shining
Force EXA. Requests for copyrighted game files or disc images are not supported.

Project Geo-Fortress source code is licensed under GNU GPL-3.0 (LICENSE.txt),
matching PS2Recomp (https://github.com/ran-j/PS2Recomp). Third-party licenses
(libchdr BSD-3-Clause, SDL3, FFmpeg, Dear ImGui, paraLLEl-GS, SMAA) are
included in the licenses/ folder.
