# Project GeoFortress (sfexa-recomp) — static recompilation of Shining Force EXA (PS2) with PS2Recomp

## Goal
A native PC port of Shining Force EXA (USA, SLUS-21567, Neverland/Sega 2007) built on
PS2Recomp (https://github.com/ran-j/PS2Recomp). Current stage: exploring.

## Layout
- `game/` — files from the owner's disc (SLUS_215.67, SYSTEM.CNF, IRX). NEVER commit.
- `config/sfexa.toml` — ps2_recomp config (stubs, skip, patches, ghidra_output).
- `config/ghidra/` — raw Ghidra export, cleaned map, manual function fixes.
- `overrides/` — game overrides for ps2xRuntime (PS2_REGISTER_GAME_OVERRIDE), address bindings.
- `notes/` — journal: discovered functions, addresses, what broke / what was fixed.
- `generated/` — ps2_recomp output (not committed, regenerated).

## Rules
- Fixes must work across all supported modes. Verify applicable renderer, resolution scale, aspect ratio,
  and frame-rate modes before calling a fix complete. Include native 1× in renderer checks.
- Architecture follows the N64Recomp model: move every subsystem that can be implemented natively to the host.
  Use host GPU hardware rasterization and real color/depth targets for higher internal resolution.
  Do not implement higher resolution by adding compute-GS supersampling/emulation work.
- Preserve the in-game graphics menu (R1+SELECT). Keep UI, portraits and text on their native pixel grid.
- Launch through `tools/windows/run_current.bat` from the beginning. Never auto-load or manipulate a savestate
  unless the owner explicitly requests it separately. The owner closes the game window.
- Addresses are valid only for SLUS_215.67 (USA). Other regions have different addresses.
- Loop: minimal config → fix blockers (function not found, syscall TODO, IO stubs)
  → temporary ret0/ret1 only for triage → real implementations → per-game hacks in overrides.
- After each batch of changes: test from a cold start and record the result in notes/log.md.
- Record every finding (address, purpose of a function) in notes/functions.md.
- Update notes/STATUS.md at the end of each working session.

## Working on the owner's Windows PC (Codex local)
- Workspace: `C:\sfexa` — `PS2Recomp\` (pinned eb8688b + `patches\ps2recomp-upstream-prs.patch`),
  `Project-GeoFortress\` (this repo), `disc\` (hard links to the game files; CD root for the runner).
- Build: `tools\windows\build.bat` (pull, apply patch set, build tools, recompile, build runner with a
  progress bar). Default: clang-cl + Ninja + lld-link, no LTO → `out\build-clang` (log
  `C:\sfexa\build_clang.log`); `build.bat msbuild` = old MSVC/MSBuild path (`out\build`, `build.log`).
  Debug trace build: `build.bat trace`.
- Run: `tools\windows\run.bat` (clang build; `run.bat msbuild` for the other) → `C:\sfexa\run.log`.
  Stop the game by closing its window. M toggles audio mute (PS2X_AUDIO_MUTE=1 starts muted).
- The full runner build takes ~45 min (unity build); incremental clang builds take minutes.
  Run long builds in the background and poll the log instead of blocking.
- Triage a run: `python tools\coverage.py game\SLUS_215.67 config\ghidra\sfexa_functions.fixed.csv C:\sfexa\run.log`
  lists runtime missing targets; the `[run:tick]` lines show where the guest PC is stuck.
- Before writing a runtime fix, search open PS2Recomp PRs for an existing one (see patches/README.md).
- Never commit game files; never edit files under `C:\sfexa\disc\`.
