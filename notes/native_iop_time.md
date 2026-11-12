# IOP on the host clock, VBlank from a VI thread (2026-11-13)

What changed in the time model, and where the code is. Read this before touching `IopSubsystem`,
`IopEmulator::Impl::runHost` or `EeScheduler::viLoop`.

## Model (against N64Recomp / N64ModernRuntime `ultramodern`)

| ultramodern | Here |
|---|---|
| VI thread: a host thread sends the VI message every frame on the host clock | `EeScheduler::viLoop` (`PS2X_VI_THREAD`, default on): posts `VBlankStart` / `VBlankEnd` to the EE event queue on the monitor swap grid (`sfexaVBlankPeriodAfter`, the same slew to the grid as before). No EE-cycle deadline. A VBlank that comes while the previous start is still undelivered is merged (`[ee:vi]` every 30 s: posted / merged) |
| Audio: the game hands buffers to the host device, the device clock paces | Unchanged: the native libsd + host mixer follow the device queue (`followAudioDevice`) |
| No second CPU | The IOP is a second CPU: `IopSubsystem` runs it on a host thread of its own (`PS2X_IOP_THREAD`, default on) |

## IOP host thread

- IOP time = host time: `hostCycleNow()` = `hostBaseCycle` + steady-clock time since `hostBase` at 36.864 MHz.
  Rebased on reset, state load and `resyncClock`.
- Recompiled IRX code charges no cycles (`accountNative`: instructions are only counted for statistics; every
  import, hardware access and slice end syncs the clock to the host).
- `runHost(waitUntil, budgetNs)`: service SPU / mixer, DMA completions, sound interrupts, guest callbacks and
  IOP timers at the host time, then run the highest ready thread (FIFO within a priority, unchanged) for up to
  `kHostSlice` (65536) instructions; repeat until no thread is ready. A slice end is only a point where due
  interrupts are taken; the same thread continues unless an interrupt readied a higher one (the IOP kernel has
  no time slicing between equal priorities).
- The host thread (`IopSubsystem::Impl::hostLoop`) calls `runHostPass` (one `runHost`, budget 2 ms) and sleeps
  until the next timed event, at most 2 ms (waits under 1 ms are spun with yield). It starts at the first EE
  grant (`PS2Runtime::advanceIopEeCycles`), i.e. where the old path started to advance the IOP.
- Every entry from the EE (RPC, SIF transfers / commands, IOP memory, module load, savestates, debug
  snapshot) takes the subsystem lock (`Impl::Entry`); EE calls stay synchronous. An entry that may ready an IOP
  thread wakes the host thread. The host thread yields to a waiting EE entry before it takes the lock again.
- `executeRpcServer` (EE in `sceSifCallRpc`): the server runs on the EE host thread through `runHost` until it
  returns; when nothing timed is left and it has not returned, it waits for the EE and the call stops
  (`[IOP:rpc-stuck]`) instead of spinning 2 s of IOP time.
- IOP -> EE SIF commands from the host thread go to the EE thread through `EeScheduler::postHostTask`
  (`EeEventType::HostTask`); the EE scheduler is not thread-safe. IOP -> EE SIF DMA writes EE RAM directly,
  like the hardware DMA.
- IOP VBlank waits (`vblank` imports: CRI ADX waits for `WaitVblankEnd`) keep the phase of the EE's last
  VBlank start (`noteIopVblank` from the VI thread), not a phase of their own.
- Savestates: `serviceStateRequest` holds the IOP (`pauseHost` / `resumeHost`) from the unwind to the clock
  resync, so EE RAM (IOP -> EE rings) and IOP state are one snapshot.

## Gone from the steady state

`runEeCycles` (IOP time = EE cycles / 8), `realtimeCatchUp` / `realtimeLimit`, `leadCycles` repayment, the
256-instruction slices with a cycle charge, the IOP service pass inside `EeScheduler::accountCycles`, the
VBlank deadlines in EE cycles. All of it stays in the exe for the switches. The VI thread keeps the 100 ms
cap (`kMaxVBlankPacingDebt`): a VI grid more than 100 ms behind (a debugger stop, a host stall) restarts at now
instead of posting a burst.

## Still different from ultramodern (checked against the code 2026-11-13)

- IOP threads are fibers under the HLE IOP kernel on the one IOP host thread, not a host thread per guest thread
  (ultramodern gives every OS thread a host thread and runs one at a time). Same "one runs at a time" rule.
- A native slice still ends early when a DMA completion or guest callback is due (`stepNative`: remaining
  IOP cycles to the event, at least 256 instructions); the cycles are host cycles, the instructions are free.
- Short IOP waits under 1 ms (host thread) and the last 1.5 ms before a VBlank (VI thread) are spun with
  `yield`, not slept; the CPU cost of that is not measured yet.
- EE timers and alarms still run from the EE cycle count (`accountCycles`); with `PS2X_EE_CYCLE_SCALE=0` that
  count follows host time.
- The SIF RPC protocol is kept: EE calls run the IOP server synchronously under the subsystem lock.

## Switches

- `PS2X_IOP_THREAD=0`: the old path (IOP advanced from `accountCycles` by EE cycles, slices, catch-up).
- `PS2X_VI_THREAD=0`: VBlank as EE-cycle + host deadlines in the scheduler, as before.
- `PS2X_EE_CYCLE_SCALE` no longer affects VBlank with the VI thread (it still sets EE timers and alarms).
