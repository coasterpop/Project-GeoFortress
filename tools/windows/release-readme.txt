Project Geo-Fortress
Shining Force EXA Recompiled

USING YOUR GAME DISC

You need your own original USA / NTSC-U Shining Force EXA game disc
(SLUS-21567). Use only game data you are entitled to use.

1. Extract the entire release folder to a writable location.
2. Run GeoFortress.exe. Select Play or Settings > Install Disc Image / Install Extracted Folder.
3. Select a local disc backup image (.iso, .chd, .bin, .cue, .img) or a folder containing
   the extracted files from your own game disc, where permitted by applicable law and your
   licence. This installer reads your backup files; it does not access an optical drive directly.
4. Wait for verification and installation, then select Play.

Supported disc formats:
- Standard DVD .iso (2048-byte sectors)
- Raw .bin / .cue / .img backups (2048, 2336, 2352, or 2448-byte sectors)
- DVD .chd backups using the bundled GeoChdTool.exe (libchdr)
- Extracted disc folders containing SLUS_215.67, SYSTEM.CNF, and game data files
Allow free space for a temporary uncompressed disc plus installed game data.
Temporary data is removed on success or failure; your backup is never modified.
Standard DVD streams (including generic 512-byte unit headers) and single
data-track wrappers with 2352/2448-byte sectors are supported. Sector headers,
subcode and track padding are removed before game-data validation.
Parent-dependent CHDs, audio/multitrack layouts and nonzero gaps are unsupported.
Decoder source and dependency notices: source/third_party/libchdr.
Retail CHD installation still requires manual validation.

No original disc files or personal saves are supplied. The project does not
download game files or grant a licence to use them. The source backup file is
read-only and is never modified. Existing installations are never overwritten.
The installer validates the USA serial and executable hash; other games,
regional editions and modified executables are rejected. A failed installation
removes only its temporary staging directory.

Installed disc files: data/game.
Your new memory cards: saves/mc0 and saves/mc1.
Settings: runtime/ps2EntryRunner.settings.ini and generated/launcher/settings.json.
Logs: generated/launcher. In-game menu: R1+SELECT.
Integrity inventory: SHA256SUMS.txt. Licences and source references: licenses/, source/.

Windows x64, .NET Framework / Windows PowerShell 5.1, suitable graphics drivers
and enough free space for the extracted disc files are required. The existing
native runner is supplied; installation does not compile the game.

ATTRIBUTION

Project Geo-Fortress is a non-commercial fan project. The original
game Shining Force EXA (c) 2007 SEGA was developed by Neverland Co., Ltd. and
published by SEGA. Shining Force, all related characters, logos, and original
assets are trademarks or registered trademarks of SEGA Corporation. This project
is not affiliated with, endorsed, sponsored, or specifically approved by SEGA.
This notice does not constitute permission or a licence from the rights holders.
