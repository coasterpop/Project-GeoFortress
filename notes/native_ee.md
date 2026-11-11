# Native EE threads

How guest EE threads run on the host, what is still the old machinery, and where the code is. Read this
before touching `EeScheduler.cpp` or `PS2Runtime::dispatchGuestBranch`; it replaces re-reading them.

## Model (checked against N64Recomp / N64ModernRuntime `ultramodern`)

| N64Recomp (`ultramodern/src/threads.cpp`, `scheduling.cpp`) | Here (`EeScheduler.cpp`) |
|---|---|
| One host thread per guest thread, exactly one runs; hand-off through a per-thread semaphore (`resume_thread_and_wait`, `wait_for_resumed`) | One host fiber per unit, exactly one runs; hand-off is `SwitchToFiber`. Same structure without kernel transitions. Single OS thread ("GameThread"), so runtime code needs no new locks |
| A blocking kernel call (`osRecvMesg`) parks the host thread in place and returns to its caller | `blockCurrent` -> `suspendCurrentUnit`: SleepThread, WaitSema, WaitEventFlag, WaitVSyncTick park the stack and return to the syscall's caller |
| A switch to a higher-priority thread happens inside kernel calls (`check_running_queue` -> `swap_to_thread`) | `transferIfRequested` parks in place (SignalSema, WakeupThread, StartThread, ChangeThreadPriority, ...); `invokeCurrent` (RPC server and end callbacks, syscall overrides) parks until the invocation and its onComplete are done |
| A thread is ended by resuming it so that it throws `thread_terminated` on its own stack | `unwindFiber`: the unit is resumed once with `unwindRequested`; a parked kernel call throws `EeDispatcherTransfer`, a parked checkpoint reports "due" and generated code returns. No stack is dropped with live frames |
| Generated code calls functions directly; no checkpoints, no resume points | A JAL is `runtime->callGuest(rdram, ctx, target, source, fallthrough)`, inline at the site (2026-11-12, see "Direct calls"). J, JALR and JR still use `dispatchGuestBranch`; generated functions keep their `switch (ctx->pc)` resume entries and loop checkpoints |
| No guest interrupt handlers (libultra turns interrupts into messages) | PS2 games have real handlers (INTC/DMAC, alarms, GS callback). Each handler invocation is its own unit `(thread id, invocation depth)` on its own fiber; the interrupted unit stays parked at its checkpoint |
| No savestates | Savestates stay. See below |

A unit is `(thread id, invocation depth)`: depth 0 is the thread itself, depth n the n-th nested handler /
callback invocation on it. `EeFiber::context` points at the unit's `R5900Context` while its frames are on the
stack; `returnTo` is the fiber that resumed it (the scheduler, or a caller that unwinds it).

## What still unwinds (by design)

- Waits with a host completion closure (`waitVSync` with a completion, `waitExternal`: CD stream read, MPEG
  picture wait) and `invokeCurrentSequence` / `exitCurrent` (thread exit): their callers rely on the call
  not returning. They throw `EeDispatcherTransfer`; the unit continues from `ctx->pc` on a fresh stack.
- `suspendCurrentUnit` returning false: the scheduler moved the unit's context while it was parked
  (`ctx->pc` differs, or the unit is not current). The caller unwinds as before.
- `dispatchGuestBranch`: a tail-jump chain deeper than 64, a jump to an unknown pc, a longjmp (guest `$sp`
  above the one at the call).
- After any unwind the unit re-enters through the `switch (ctx->pc)` resume points and each frame above the
  resume pc returns to the scheduler once; when the outermost loop function has been re-entered the thread is
  on direct host calls again. `[run:fps] unwinds / dispatches / transfers` count this.

## Savestates

Host stacks do not go to a file. `PS2Runtime::serviceStateRequest` (scheduler stack, top of the dispatch
loop) calls `EeScheduler::unwindHostStacksForState()` before a save and before a load: every parked unit is
resumed with `unwindRequested` and leaves its stack. After that the scheduler state is the one the unwinding
dispatcher always had, so state files are the same format in both modes and old states load.
`stateBlocker` is unchanged (no running or pending invocation, no wait with a host completion).

## Non-local returns in `dispatchGuestBranch`

A callee that leaves through another function (a branch into a neighbour piece of a function Ghidra split, e.g.
`caseD_*`, or a tail jump written as a branch) used to unwind every caller (`[ee:unwind] nonlocal`, ~2.5k/s at
0x20542C). The continuation now runs in a loop inside the call until `ctx->pc` is the call's fallthrough.
Stops: `$sp` above the value at the call, pc 0, unknown pc, an unwind inside, 4096 hops.

## Direct calls (2026-11-12)

`ControlFlowEmitter::emitExternalJumpDispatch` emits `if (!runtime->callGuest(...)) { return; }` for a JAL that
leaves the function (39868 sites in 7754 files; nothing else in the generated code changed).
`PS2Runtime::callGuest` (inline, end of ps2_runtime.h):
- compares the word now in guest RAM with the JAL of the ELF; a rewritten JAL, `PS2X_BRANCH_HIST=1` or a
  target without a table entry takes `dispatchGuestBranch` as before;
- records the debug transfer, sets `ctx->pc`, runs the call safe point (`guestCallCheckpoint`, out of line:
  same `kGuestDispatchCycles` charge as before);
- calls through `g_ps2RecompiledFunctionTable[slot]`, not the C++ symbol, so `PS2_REGISTER_GAME_OVERRIDE`
  replacements are honoured;
- returns true when the callee came back to the fallthrough with no unit unwind; everything else (callee
  unwound, implicit return at its entry pc, left through another function, stop) is `finishGuestCall`, the
  former tail of `dispatchGuestBranch`.
The recompiler tool needs `ps2xIOP/include` on its include path (runtime/ps2_memory.h includes the IOP state
header); without it `ps2_recomp` no longer built. Regenerating takes 11 s, the full runner build ~8 min.
Measured (field after slot 1, scale 8, two runs each, `[ee:idle]` sleep per 5 s): 3110-3170 ms before,
3270-3275 ms after, i.e. about 6 % less EE thread time; fps, unwinds, dispatches and transfers unchanged.

Since the 01:54 runner the other transfers are inline too: `jumpGuest` (J leaving the function, 1920 sites),
`callGuestIndirect` (JALR, 719), `jumpGuestIndirect` (JR through a register other than $ra, 180). Jumps
compare the J word, call the table slot and return; after 64 nested tail jumps on one fiber
(`g_sfexaTailDepth`) the jump goes through `dispatchGuestBranch` so the host stack cannot grow without bound.
EE sleep per 5 s in the field: 3385-3440 ms against 3340-3380 ms with JAL only.

## Switches

- `PS2X_EE_FIBERS=0` in the environment: the unwinding dispatcher in the same exe (A/B, rollback).
- CMake `PS2X_EE_UNWIND_RUNTIME=ON`: build without native threads. Non-Windows builds have none yet
  (Win32 fibers only; a Linux port needs ucontext or a small context switch).
- Rollback exe from before this work: `out\build-clang\ps2xRuntime\ps2EntryRunner.pre-native-ee.exe`.

## Rules for runtime code

- Code that can park (`blockCurrent`, `transferIfRequested`, any checkpoint) must not hold a host lock or
  a non-reentrant static across the call: another guest unit runs on the same OS thread meanwhile.
- A syscall handler must end right after `transferIfRequested` / a blocking scheduler call: the same code
  runs after the wait in place (native) and never (unwinding dispatcher). `$v0` of a wait comes from
  `makeReady`, do not set it after the call (SleepThread did; removed).
- An override that calls guest code keeps using `callToReturn` / return pads: units still unwind for
  savestates and thread ends.

## Measured (2026-11-11, field after the owner's slot 1, per 5 s)

| Mode | unwinds | dispatches | transfers |
|---|---|---|---|
| Native threads | 0 | 943-947 | 0 |
| `PS2X_EE_FIBERS=0` | 577-588 | 8287-8347 | 1500 |

The dispatches left are handler invocations. `[ee:state]` ends with `transfers exit / switch / invoke /
wait-moved / wait-completion` and `park refused no-stack / leaving / moved`: a non-zero switch, invoke or
wait-moved count means a caller lost its host stack and is worth a look. `no-stack` is the scheduler's own
checkpoint before a dispatch and is normal.

## Left

- `ctx->pc` stores, `in_delay_slot` / `branch_pc` flags and resume entries stay by decision (2026-11-12):
  savestates, thread ends and `PS2X_EE_FIBERS=0` resume from them, and the stores cost nothing measurable.
- Completion waits (CD stream, MPEG picture) in place.
- Linux / Android: a fiber backend.
