# Runtime performance (2026-10-28, GPT6)

## Measured behavior
- GPT6: run_video480p_centered_gpt6 has sustained field intervals around 22-24 game5,
  44-48 vsync5 and 240 host presents/s. Representative interval: game5=22.3956,
  vsync5=44.7912, host=239.952, vif1ms=4473, vu1ms=3;
  host rest/upload/draw/swap=19/625/49/4302 ms over roughly five seconds.
  The threads overlap: these durations must NOT be summed as frame time. Swap time
  includes monitor waiting, not 4.3 seconds of GPU rendering. Missed presents are not
  equivalent to missed game updates. The observed guest VBlank rate is itself below 60.
- GPT6: VIF opcode 0x17 is MSCNT, not FLUSHA. Its measured ~1714 ms / 1193517 calls
  includes continuation execution. Existing vu1ms/vu1calls only instrument MSCAL;
  they omit MSCNT and truncate each MSCAL duration to integer microseconds.
  Therefore the 3-ms number does NOT prove VU execution is cheap or fully optimized.
- GPT6: one late VIF sampling block (5824 samples) reports CPU86.6%, kernel14.4%,
  free_base9.8%, performance-counter7.4%, string-map insertion7.0%, plus generated
  VU functions. Sampling percentages are inclusive of profiling disturbance and
  symbol-resolution limitations; do not treat these as an exact additive budget.
- GPT6: PS2X_GS_STATS invokes snprintf/string creation, mutex/map update and clock reads
  per VIF opcode and twice per GIF packet. Counts reach millions per interval.
  It also maps/scans all GS VRAM every120 presents. At240Hz this is roughly twice/s.
  PS2X_VIF_PROF adds per-op timing; host sampling suspends the sampled thread.
  This run is a heavily instrumented measurement, not a production performance baseline.

## Applied low-risk launch optimization
- GPT6: check_blockers_local.ps1 now defaults host pacing to existing timer60 mode if no
  explicit pacing environment is set. Guest VBlank/game speed remain unchanged.
  -MonitorPacing restores monitor-vsync behavior; explicit inherited pacing is respected.
- GPT6: detailed GS stats now require -DetailedStats, including with -Profile. This removes
  the hot string-map/VRAM-scan diagnostics from normal runs. -Profile retains existing
  sampling/per-op instrumentation for targeted investigation; omit it for clean FPS tests.
  Exact VU image capture/automatic coverage, heap failure capture and saves are retained.
- GPT6: analyze_fps.py provides reproducible interval summaries and explicitly warns about
  the incomplete vu1ms metric. Validated against both existing logs. PowerShell parser
  validation passed. No native code changed, so no runner rebuild is needed.
- GPT6: PID24492 was still active during audit; a fresh control shot was saved, no game
  buttons sent. New launch settings apply on next launch. No matched field replay or
  measured FPS gain has been established; do not call the below30 blocker fixed.
