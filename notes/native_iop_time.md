# IOP on the host clock, VBlank from a VI thread (2026-11-13)

What changed in the time model, and where the code is. Read this before touching `IopSubsystem`,
`IopEmulator::Impl::runHost`, `iop_native_bridge.inl` or `EeScheduler::viLoop`.

## Model (against N64Recomp / N64ModernRuntime `ultramodern`)

| ultramodern | Here |
|---|---|
| Recompiled code is not instrumented: no cycle or instruction counting | Recompiled IRX code has no counter at labels (`tools/iop_recomp` emits plain `L_xxx:;` labels; `tick()` / `preempt()` removed from `iop_native_rt.h`) |
| Threads switch only at OS calls | An IOP thread runs until a kernel call (import). There it blocks, or gives way when an interrupt is due (`interruptDueAtKernelCall`, see below) |
| VI thread: a host thread sends the VI message every frame on the host clock | `EeScheduler::viLoop` (`PS2X_VI_THREAD`, default on): posts `VBlankStart` / `VBlankEnd` to the EE event queue on the monitor swap grid (`sfexaVBlankPeriodAfter`). No EE-cycle deadline. A VBlank that comes while the previous start is still undelivered is merged |
| Host time is the clock | IOP time = steady clock at 36.864 MHz; EE clock = host time with `PS2X_EE_CYCLE_SCALE=0` (run_current default) |
| Audio paced by the host device | The native libsd + host mixer follow the device queue (`followAudioDevice`) |
| Waits sleep on the OS | Host-thread waits use `ps2x::HostWaiter` (ps2xIOP/include/ps2x/iop/host_wait.h): a high-resolution waitable timer plus a wake event on Windows, a condition variable elsewhere. No spinning |

## IOP host thread

- The game runtime turns the host clock on (`IopSubsystem::setHostClock(true)` in the `PS2Runtime` constructor,
  before the IOP is built) and starts the host thread right after the IOP reset at game load
  (`startHostThread`). The library default is off, so the upstream tests and tools keep IOP time = EE cycles / 8.
  The env switch `PS2X_IOP_THREAD` is gone: the game always runs the host-clock IOP.
- IOP time = host time: `hostCycleNow()` = `hostBaseCycle` + steady-clock time since `hostBase` at 36.864 MHz.
  Rebased on reset, state load and `resyncClock`.
- `stepNative` resumes a thread's fiber with an unlimited budget; recompiled code charges nothing
  (`accountNative` counts instructions for statistics only; every import and hardware access syncs the clock).
- At the end of every kernel call (`callImport`): sync the clock; if the call did not block and
  `interruptDueAtKernelCall()` holds, the thread parks at the call's return (`nativeWait`) and the scheduler
  services what is due. Due = libsd interrupt pending, a DMA completion, a guest callback, a timrman event or a
  kernel wake-up at or before now. Only for thread code (callDepth 0, no handler running, interrupts enabled).
- `runHost(waitUntil, budgetNs)`: service SPU / mixer, DMA completions, sound interrupts, guest callbacks and
  IOP timers at the host time, then run the highest ready thread (FIFO within a priority); repeat until no thread
  is ready. The interpreter path (`PS2X_IOP_NATIVE=0`) still checks for due interrupts every `kHostSlice` (65536)
  interpreted instructions; recompiled code never sees that count.
- The host thread (`IopSubsystem::Impl::hostLoop`) calls `runHostPass` (one `runHost`, budget 2 ms) and waits on
  its `HostWaiter` until the next timed event (at most 2 ms). An EE entry that may ready an IOP thread wakes it.
- Every entry from the EE (RPC, SIF transfers / commands, IOP memory, module load, savestates, debug snapshot)
  takes the subsystem lock (`Impl::Entry`); EE calls stay synchronous. The host thread gives way to a waiting EE
  entry before it takes the lock again.
- `executeRpcServer` (EE in `sceSifCallRpc`): the server runs on the EE host thread through `runHost` until it
  returns; if it needs IOP time to pass it waits on a `HostWaiter` (`sleepUntilCycle`, counted in
  `[IOP:rpc-wait]`). With nothing timed left and no return, the call stops (`[IOP:rpc-stuck]`).
- IOP -> EE SIF commands from the host thread go to the EE thread through `EeScheduler::postHostTask`
  (`EeEventType::HostTask`); IOP -> EE SIF DMA writes EE RAM directly, like the hardware DMA.
- IOP VBlank waits (`vblank` imports: CRI ADX waits for `WaitVblankEnd`) keep the phase of the EE's last VBlank
  start (`noteIopVblank` from the VI thread).
- Savestates: `serviceStateRequest` holds the IOP (`pauseHost` / `resumeHost`) from the unwind to the clock
  resync, so EE RAM and IOP state are one snapshot.

## EE timers

The game starts three EE timers (seen 2026-11-13 with a temporary log): T0 mode 0x82, T1 mode 0x82, T2 mode 0x382
compare 0xffff. They are served from the EE cycle count (`accountCycles`), which follows host time with
`PS2X_EE_CYCLE_SCALE=0`: host-clocked like the rest.

## Always-on statistics (every 30 s)

- `[IOP:host] 30 s: N passes, M kernel calls gave way to a due interrupt, longest run without a kernel call X us`
  (field: 32-46k passes, 290-1170 yields, longest 127-217 us).
- `[IOP:rpc-wait]`: how often and how long the EE waited for IOP time inside RPC calls (field: 0).
- `[ee:vi] 30 s: N VBlanks posted, M merged ...; OS timer wake-up late by X us on average, Y us at most`
  (field: ~290 us / ~1 ms; no missed frames from it, see notes/log.md).

## Gone from the steady state

`runEeCycles` (IOP time = EE cycles / 8), `realtimeCatchUp` / `realtimeLimit`, `leadCycles` repayment, the
per-label instruction count and slices of recompiled code, the IOP service pass inside
`EeScheduler::accountCycles`, the VBlank deadlines in EE cycles, the yield spins before IOP and VI deadlines.
The VI thread keeps the 100 ms cap (`kMaxVBlankPacingDebt`): a grid more than 100 ms behind (a debugger stop,
a host stall) restarts at now instead of posting a burst.

## Same rule, different form

- IOP threads are fibers under the HLE IOP kernel on the one IOP host thread (ultramodern: a host thread per
  guest thread, one running at a time). The scheduling rule is the same: one thread runs, switches happen at
  kernel calls.
- The SIF RPC protocol stays: it is the game's interface between the two CPUs, as the PI/SI messages are on N64.

## Switches

- `PS2X_VI_THREAD=0`: VBlank as EE-cycle + host deadlines in the scheduler, as before.
- `PS2X_IOP_NATIVE=0`: the interpreted IRX (slice check every 65536 instructions).
- `PS2X_EE_CYCLE_SCALE` no longer affects VBlank with the VI thread (it still sets EE timers and alarms).
