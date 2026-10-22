# Milestone: measuring recompilation accuracy

Byte-matching is a decompilation metric (C source that rebuilds into an identical binary).
A static recompilation translates every MIPS instruction into equivalent C++, so it has no
source to match. Accuracy is measured by coverage and by comparison against a reference
(PCSX2) instead.

## Where accuracy can be lost
- **PS2 FPU is not IEEE-754**: no Inf/NaN, overflow clamps to ±max, denormals flush to zero,
  different rounding in some ops. Host floats differ → physics, camera, animation drift.
  Check how ps2xRuntime implements FPU ops and add clamping where needed.
- **Emulated hardware**: rendering and audio depend on how faithful these implementations are.
  - **GS and SPU2** are fixed-function hardware with no program to recompile. They can only be
    implemented: the GS in software (as now) or on the host GPU, the SPU2 as a software mixer.
  - **VU0 macro mode** (COP2) is part of the EE code and is already recompiled.
  - **VU1 (and VU0 micro mode) microprograms** are interpreted for now (`src/lib/vu/ps2_vu1_core.cpp`).
    They can be recompiled ahead of time: collect the blocks the game uploads with VIF `MPG` (the
    microcode lives in the ELF at 0x3A5010–0x3A7FA0) and translate each one, modelling dual issue,
    Q/P latencies and the MAC/status/clip flags. Upstream PR #254 does this for VU1. Planned for when
    3D starts after the menus.
- **Timing**: interrupt order, DMA speed, IOP scheduling; games may rely on them implicitly.
- **Our HLE stubs and overrides** (CD, module loading, …): each replaces original behaviour.

## Metrics

### 1. Code coverage (automated now)
`tools/coverage.py game/SLUS_215.67 config/ghidra/sfexa_functions.fixed.csv [run.log ...]`
- Static: share of non-zero words in the code range covered by mapped functions.
- Runtime: unique `missing-target` addresses seen in run logs. Goal: 0 over a full playthrough.

| Date | Map entries | Coverage (non-zero words) | Runtime misses |
|---|---|---|---|
| 2026-10-22 | 11,921 (incl. 478 pointer functions) | 86.93% (558,368 / 642,341) | 1 in run 6: 0x14A2C0 (now mapped) |

The uncovered remainder includes data inside the code range (jump tables, VU microcode at
0x3A5010–0x3A7FA0, constants), so 100% is not the target; runtime misses are.

### 2. EE RAM comparison with PCSX2 (main fidelity metric)
- Record an input replay; play it in PCSX2 and in the recompilation.
- At checkpoints (title screen, first field, first battle, first save) dump 32 MB EE RAM from both:
  PCSX2 savestate (importer exists in ghidra-emotionengine-reloaded) vs a runtime RAM dump.
- Report: % identical bytes overall and per region (.data, BSS game state 0x481650…, heap),
  plus a list of differing ranges mapped to functions/variables.

### 3. Frame comparison with PCSX2
- Same checkpoints, native resolution, software renderer in PCSX2.
- Report: % identical pixels and PSNR; diff images for review.

### 4. Determinism
- The same input replay run N times must give identical RAM dumps and frames at every checkpoint.

### 5. Per-function differential tests
- Run selected functions (math, physics, RNG, damage formulas) with identical inputs in a MIPS
  R5900 interpreter and in the recompiled code; compare registers and memory bit for bit.
- Prioritise FPU-heavy functions (see "PS2 FPU" above).

## Order
1. Metric 1 now, recorded after each map change.
2. Metrics 2–4 once the game reaches the title screen; need a RAM-dump hook in the runtime and an
   input recorder/replayer (both runtime-side features).
3. Metric 5 for FPU-heavy code before the 60 fps work (timing-sensitive code must be exact first).
