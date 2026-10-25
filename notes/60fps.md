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

## Status (runs 31-32, 2026-10-24)
- A done: the interval is gp-0x7FEC (0x1A2660 sets, 0x1A2650 reads); forcing 1 runs the field at 60 but
  the battle, scripts and most timers twice as fast (log.md runs 31, 31b, 32).
- Hybrid in overrides/sfexa_60fps.cpp (PS2X_60FPS=1, off by default): frame-counting functions are
  gated to the game's 30 Hz tick, motion playback and blending are scaled by step / requested.
  Matches 30 fps: scene state timing, scripts, regen, status timers, animation speed.
  Does not: character actions (movement per update with sub-stepped collision, action timers inside
  dozens of action functions) - e.g. the tutorial boar charges at 2x.
- Decision for exact behaviour: B (all logic at 30 Hz, interpolated drawing at 60). Next:
  1. split the gameplay state 0x1B85A0 into logic and drawing calls; gate the logic calls;
  2. find what drawing reads per object: camera (view matrix), character position +0x520 and rotation,
     model node matrices (instance +0x10, drawn by 0x1914B0), object system objects, effects;
  3. on the in-between update keep the previous tick's values and draw lerp(prev, current, 0.5),
     then restore; UI / 2D stays as is.

## Direction (owner, 2026-10-24): native 60, no interpolation
- The same game at 60 updates per second: no render interpolation, no sped-up animations.
- Principle used in overrides/sfexa_60fps.cpp: decisions, timers, scripts and RNG-driven logic keep the
  game's 30 Hz tick (gated or step-counted); everything continuous runs every update at half step
  (motion frames, blending, physics, moves, fades), arranged so the state at every tick equals 30 fps.
- Acceptance test: PS2X_60FPS_TRACE (+ _RANGE) tick-by-tick comparison against a 30 fps run of the same
  -Fast route; every traced value equal at every tick.
- Status after run 33: see log.md (boar matches except a half-step early charge start).

## Checkpoint (2026-10-25, GPT6)
- Direction above remains current: native 60, no interpolation; the earlier B recommendation is history.
- Preserve the run 33 experiment as-is. Next: action decisions at 0x1D1430 / 0x1F7640 on ticks only,
  while movement stays per update; compare the same -Fast route against 30 fps before broadening fixes.
- No new gameplay measurements in this session; 60 fps is still experimental and off by default.
