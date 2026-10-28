# Project GeoFortress

Static recompilation of **Shining Force EXA** (PS2, Neverland / Sega, 2007) into native PC code,
built on [PS2Recomp](https://github.com/ran-j/PS2Recomp).

> Status: **exploring**. The game boots through kernel/IOP initialisation and module loading
> but does not render yet. See [notes/STATUS.md](notes/STATUS.md).

## Requirements

- Your own copy of the game: **Shining Force EXA, USA, SLUS-21567**. Addresses in the config are valid
  for this build only (SHA1 of `SLUS_215.67`: `88cb9d8f5fec9a565fff6d38d10defb2b73904df`).
- [PS2Recomp](https://github.com/ran-j/PS2Recomp) cloned next to this repository (`../PS2Recomp`).
- CMake 3.20+, a C++20 compiler (MSVC on Windows, or GCC/Clang with `-msse4.2`).
- Ghidra 12.x + JDK 21 + [ghidra-emotionengine-reloaded](https://github.com/chaoticgd/ghidra-emotionengine-reloaded)
  to regenerate the function map (optional — the cleaned map is committed).

**This repository does not and will not contain game files.** `game/` is in `.gitignore`.

## Preparation

1. Open the disc image in 7-Zip and copy into `game/`:
   `SLUS_215.67`, `SYSTEM.CNF`, `MODULES.BIN`, `IOPRP310.IMG`.
2. Unpack the IRX modules:
   ```
   python tools/unpack_modules.py game/modules.bin game/irx
   ```

## Quick start on Windows

1. Install Git, CMake ("Add to PATH"), Python 3 ("Add to PATH") and Visual Studio 2022 or 2026
   (2026 needs CMake 4.2+) with the "Desktop development with C++" workload.
2. Put the disc files (at least `SLUS_215.67`, `SYSTEM.CNF`, `DIRIMAGE.DAT`, `dirinfo.bin`,
   `sfbgm.afs`, `ioprp310.img`, `modules.bin`) into `Desktop\Shining Force EXA`.
3. `tools\windows\setup.bat` — creates `C:\sfexa` (PS2Recomp at the pinned commit, this repository,
   and a `disc` folder with hard links to the game files — no 3 GB copy and no non-ASCII build paths).
4. `tools\windows\build.bat` — pulls this repo, recompiles and builds (first time 30–60 min, then
   incremental) with a progress bar.
5. `tools\windows\run.bat` — runs the game; logs go to `C:\sfexa\run.log` and `C:\sfexa\disc\ps2_log.txt`.

## Build (Linux / manual)

```
# 1. Build PS2Recomp (once)
cd ../PS2Recomp
cmake -S . -B out/build -DCMAKE_BUILD_TYPE=Release   # on Linux add -DCMAKE_CXX_FLAGS=-msse4.2
cmake --build out/build --config Release

# 2. Recompile the game and build the runner
cd ../Project-GeoFortress
tools/build_runner.sh ../PS2Recomp Release
```

## Ghidra (Windows)

`tools/ghidra/run_ghidra.bat` installs ghidra-emotionengine-reloaded into Ghidra, runs a headless
analysis of `SLUS_215.67` as `r5900:LE:32:default` and exports the function map with a patched
`ExportPS2Functions.java` (output paths are passed as script arguments instead of dialogs).
Copy the resulting `sfexa_functions.csv` to `config/ghidra/`; `tools/fix_ghidra_map.py` cleans it
on every build.

## Layout

| Path | Contents |
|---|---|
| `config/sfexa.toml` | ps2_recomp config: stubs, patches, jump tables |
| `config/ghidra/` | Raw Ghidra export, cleaned map, manual function fixes |
| `overrides/` | Game overrides for ps2xRuntime |
| `tools/` | Scripts: MODULES.BIN unpacker, map cleanup, runner build, Ghidra, Windows |
| `notes/` | Work journal, disc layout, discovered functions, 60 fps plan |

## Notes

[notes/STATUS.md](notes/STATUS.md) (where we are), [notes/log.md](notes/log.md) (journal),
[notes/disc.md](notes/disc.md) (disc layout and IRX modules), [notes/60fps.md](notes/60fps.md),
[notes/widescreen-expansion.md](notes/widescreen-expansion.md), [notes/accuracy.md](notes/accuracy.md).

Project code follows the PS2Recomp license (GPL-3.0).
