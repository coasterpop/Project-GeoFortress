# Current state (resume point)

Update this file at the end of each working session. To start a new session: read this file
plus the tail of notes/log.md.

## Where we are (2026-10-22)
- Function map: Ghidra 12.1.4 + ghidra-emotionengine-reloaded (r5900), cleaned by
  tools/fix_ghidra_map.py → 10,814 functions, 38 recompiler errors (all in data at 0x43ED80).
- Blockers passed:
  1. 0x10008C — map (plain-MIPS Ghidra cut `entry` short).
  2. sceCdLayerSearchFile 0x116C58 — bound to sceCdSearchFile.
  3. Jump to 0x481650 — map cleanup bugs: caseD_ labels treated as functions, and the delay slot
     after `jr $ra` dropped from 741 functions (fixed in 196e384).
- Blocker 4 (fix pending verification): the game spins binding the SNDF RPC servers
  ("SNDF"/"SFSV") because no IRX loaded — the runtime's sceSifLoadModuleBuffer reads the image
  from EE RAM instead of IOP RAM. Override in overrides/sfexa_overrides.cpp (6c41ee9).
- The game reaches: SifInitRpc → \MODULES.BIN → IRX DMA to IOP → first GIF/GS packets →
  VSync callback 0x1a1de0 running → wait for SNDF.

## Next steps
1. Run build.bat → run.bat on Windows; look for `[sfexa:LoadModuleBuffer] ... id=N` (N > 0).
2. Check whether the IRX modules actually start on the emulated IOP (imports, libsd, SNDF, CRI ADX)
   and whether the SNDF/SFSV servers register. If SNDF cannot run, write an HLE for its RPC.
3. Expected next: RPC 0x80004000 (probably SNDF), reading DIRIMAGE.DAT, first rendered frame.
4. 60 fps — plan in notes/60fps.md (start after reaching gameplay).
4b. Accuracy metrics — plan in notes/accuracy.md; track tools/coverage.py after each map change.
5. Consider upstreaming the sceSifLoadModuleBuffer IOP-RAM fix to PS2Recomp.

## Environment
- Owner's Windows PC: C:\sfexa (PS2Recomp @ eb8688b, this repo, disc\ — hard links to the disc files).
  Scripts: tools/windows/setup.bat, build.bat (git pull + incremental build with progress bar,
  VS 2026), run.bat. Logs: C:\sfexa\build*.log, C:\sfexa\run.log, C:\sfexa\disc\ps2_log.txt.
- Ghidra: Desktop\ghidra\ghidra_12.1.4_PUBLIC (+ extension in Ghidra\Extensions); run
  Desktop\Shining Force EXA\ghidra_export\run_ghidra_r5900.bat → out_r5900\sfexa_functions.csv
  → copy to config/ghidra/sfexa_functions.csv.
- Cloud (while the session is alive): /root/PS2Recomp (Linux build, -msse4.2), /root/run (ELF + sparse
  placeholders for DIRIMAGE.DAT / sfbgm.afs), run via xvfb-run.
