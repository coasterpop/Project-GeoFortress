# Milestone: 60 fps in gameplay

## Input (from the disc owner)
- Menus: **60 fps**.
- Regular gameplay: **30 fps**.
- Assumption: gameplay timing and physics are tied to 30 fps. **Not confirmed** — verified
  by experiment (option A below) before choosing an approach.

## Implications
- The engine can run at both rates. Most likely there is a global "VSync interval"
  (1 in menus, 2 in gameplay) set when entering a mode.
- Key question: does gameplay logic use this interval as a delta time?
  - If yes — forcing interval = 1 in gameplay is enough (nearly free 60 fps).
  - If no (timings in "ticks of 2 frames") — the game runs twice as fast; constants need
    rescaling or the renderer needs interpolation.

## Plan
1. Get the game to the menu and gameplay at the original rate (prerequisite for everything else).
2. Instrument the runtime: log VSync waits (sceGsSyncV / SetVSyncFlag 0x102790 / VBlank handlers
   via AddIntcHandler) with the caller PC and a per-frame wait counter.
3. Find where 1↔2 switches on the menu→gameplay transition: memory write diff (runtime
   watchpoint on the counter address) at the moment of transition.
4. Check whether entity / animation / camera updates read this value.
5. Experiment A: a game override that pins the interval to 1 in gameplay. Measure speed
   (battle timer, walking a fixed distance, attack animation length).
6. If speed doubles — choose between rescaling timings and interpolation.
7. Cutscenes / ADX — check audio sync separately.

## Options — test all, in order of cost

### A. Force VSync interval = 1 in gameplay (hypothesis test, "just swap 2 for 1")
- Cheapest experiment: if logic takes its step from the interval (as in menus), 60 fps is free.
- Measure at 30 and 60: walking time over a fixed distance, attack animation length,
  projectile speed, battle / fortress-siege timers, invincibility frames.
- Result of A decides whether B/C/D are needed. A mixed outcome is possible: some systems scale,
  some do not — then fix only those.

### B. Render interpolation (logic at 30 Hz, rendering at 60 Hz)
- Find the update/render split in the main loop and where object and camera matrices live.
- Override: render is called twice per logic step, the second time with interpolated
  transforms (prev/current, t = 0.5). UI / particles — no interpolation or handled separately.

### C. Rescale logic to 60 Hz
- Halve timers / speeds / animation frame counts in code and data (DIRIMAGE.DAT).
- Expensive and risky; only for systems that do not scale in A.

### D. Runtime frame generation (motion interpolation)
- Game-agnostic and fast, but artefacts on UI and edges. Fallback / settings option.

## Success criterion
Every measurement from A at 60 fps matches 30 fps within one frame (33 ms); cutscene audio stays in sync.
