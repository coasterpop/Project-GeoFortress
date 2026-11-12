# Project Geo-Fortress

Shining Force EXA Recompiled — an independent, non-commercial fan project.

## Using your game disc

You need your own original USA / NTSC-U Shining Force EXA game disc
(SLUS-21567). Supply a local backup file made from your game disc, where
permitted by applicable law and your licence. The installer reads that file;
it does not read an optical drive directly. The source file is never modified.

Run `GeoFortress.exe`, then select Play or Settings > Install game disc.
DVD `.chd` backups are supported by the bundled `GeoChdTool.exe` decoder
(libchdr). Compressed files are decoded temporarily, then validated and installed
through the same NTSC-U checks. Reserve free space for the uncompressed disc
and extracted game data. Temporary files are removed after success or failure.
Standard DVD streams (including generic 512-byte unit headers) and single
data-track wrappers with 2352/2448-byte sectors are supported; the decoder
removes raw-sector headers, subcode and track padding before installation.
Parent-dependent CHDs, audio/multitrack layouts and nonzero gaps are unsupported.
The installer validates the region, serial and executable hash. Other games,
regional editions and modified executables are rejected. Existing installations
are not overwritten; failed installations remove only their new staging folder.

No original disc files or personal saves are included. The project does not
download game files or grant a licence to use them. Use only data you are
entitled to use. The fan-project disclaimer does not constitute permission
from SEGA or other rights holders.

## Portable release and settings

`tools/windows/package-release.ps1` creates a folder under `releases/` using
explicit copies of the launcher, runtime, dependencies, artwork and notices.
The root EXE uses scripts under `launcher/`; `release.json` selects portable
paths. No fallback to the developer's disc or memory cards is used.

- Installed disc files: `data/game`, created only by installation.
- Memory cards: `saves/mc0` and `saves/mc1`.
- Settings: `runtime/ps2EntryRunner.settings.ini` and `generated/launcher/settings.json`.
- Logs: `generated/launcher`. In-game menu: R1+SELECT.
- Integrity inventory: `SHA256SUMS.txt`.

`DiscInstaller.dll` runs under Windows PowerShell 5.1 without mounting software,
Python, external extraction tools or downloading game data. The existing native
runner is supplied; installation does not recompile the game. A writable folder,
sufficient free space, Windows x64, .NET Framework / Windows PowerShell and
suitable graphics drivers are required. A real retail-disc installation still
needs manual validation. Rebuild the launcher with `launcher/build.ps1`.
The decoder builds offline using `launcher/chd/build.ps1`; its pinned upstream
source and licence notices are under `third_party/libchdr` (release:
`source/third_party/libchdr`). A retail CHD installation needs manual validation.

Settings includes aspect, renderer, display mode, VSync, internal resolution,
AF, MSAA, post AA, anti-blur, frame rate and audio. The status is red when
required data is missing, incomplete or installation fails; green after readiness
validation. Installation has a percentage and progress bar. Play boots from
the beginning without savestate/pad playback; the owner closes the game window.

## Attribution

Project Geo-Fortress is a non-commercial fan project. The original
game Shining Force EXA (© 2007 SEGA) was developed by Neverland Co., Ltd. and
published by SEGA. Shining Force, all related characters, logos, and original
assets are trademarks or registered trademarks of SEGA Corporation. This project
is not affiliated with, endorsed, sponsored, or specifically approved by SEGA.
