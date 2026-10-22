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
  4. SNDF RPC wait — IRX images loaded from IOP RAM (override, now also upstream PR #355).
  5./6. Indirect calls into unmapped code — tail entries + 478 pointer functions.
- Blocker 7 (fix pending verification): CRI ADXF read of dirinfo.bin never completes because
  sceCdCallback is a no-op in the runtime — fixed by upstream PR #354 in patches/.
- The game reaches: IOP bring-up → all 10 IRX running → CRI file system init (0FLIST.DIR,
  SFBGM.AFS, DIRIMAGE.DAT, DIRINFO.BIN found) → ADXF read of dirinfo.bin.
- PS2Recomp now = pin eb8688b + patches/ps2recomp-upstream-prs.patch (66 open upstream PRs + #359 vfprintf
  commit; 570/570 PS2Recomp tests pass). The LoadModuleBuffer override was removed (PR #355 does it).

## Next steps
1. Run build.bat (applies the PR patch set, rebuilds tools + runtime) → run.bat; check that the
   dirinfo.bin read completes.
2. Throttle the call-trace logging (ps2_log.txt grew to 918 MB).
3. Expected next: DIRIMAGE.DAT reads, ADX streaming from SFBGM.AFS, first rendered frame.
3a. Revisit conflicting upstream PRs (#359 vfprintf first). Check upstream PRs before writing new fixes.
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
