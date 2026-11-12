# Native audio (replacing the emulated IOP sound path) — plan

Status (2026-11-04): the owner chose B (static recompilation of the IRX drivers). The recompiler and the
native module runtime are written; SNDF, CRI ADX and sdrdrv compile to C++ and run opt-in with
PS2X_IOP_NATIVE=1. libsd is still the interpreted disc IRX; the native libsd and host mixer come next.

## What runs today

EE game code -> SIF RPC -> R3000A interpreter running the disc IRX modules:

| Module | Size | Role | Talks to |
|---|---|---|---|
| Sound_Device_Library (libsd) | 4.8k insns | SPU2 register API | SPU2 emulation (iop_spu2.cpp) |
| sdr_driver 4.0.1 | 1.2k insns | `sceSdRemote` RPC 0x80000701 -> libsd | libsd |
| CRI_ADX_Driver 9.75 | 12.7k insns, 269 fns | PCM ring copy, mix, resample, AutoDMA | libsd, SIF DMA |
| SNDF_Driver 2.27k | 18.3k insns, ~73 fns | Sega sound engine: DTPK banks, sequencer/SFX, 48 voices, 200 Hz tick | libsd only |

Key facts from the RE:
- ADX is decoded on the EE (CRI 0x1356B0, recompiled). The IOP CRI driver only mixes PCM. A host ADX decoder is
  not needed; the IOP side to replace is a PCM mixer/streamer.
- SNDF touches the SPU2 only through libsd. Sample data (VAG ADPCM) is uploaded by the EE through sdrdrv
  (`sceSdRemote` VoiceTrans), so SPU2 sound RAM stays the sample store.
- SNDF's engine is one sound thread (200 Hz hard timer) plus two RPC servers; the per-frame request block is SFSV
  (0xA40 bytes in, status block out).

## Target layers (all native C++, no interpreter, no SPU2 MMIO)

1. Host voice mixer: 2 cores x 24 voices, VAG ADPCM decode, ADSR, pitch, volumes/sweeps, noise, reverb,
   core input streams (for CRI PCM). Driven by function calls; output straight to the host audio device at 48 kHz,
   paced by the host audio clock, not EE cycles. Start from the proven math in iop_spu2.cpp (output matched the
   disc ADX r=0.9999), drop the register/DMA plumbing.
2. Native libsd: the libsd API on top of layer 1 (SetParam/SetSwitch/SetAddr/VoiceTrans/BlockTrans/ProcBatchEx/
   SetEffectAttr/IRQ callback). Serves sdrdrv's RPC 0x80000701 directly (the existing LibSdService hook already
   routes it to `IopHost::audioCommand`).
3. Drivers on the native libsd:
   - CRI ADX IOP side: native PCM source mixer + its 0x400.. remote-call table, SIF ring as plain memory copies.
   - SNDF: see the decision below.
4. RPC: `sceSifBindRpc`/`sceSifCallRpc` for SIDs SNDF, SFSV, CRI, 0x80000701 handled by native servers in the
   runtime; replies written straight to EE memory; no IOP RAM except as a native buffer for these servers.

## Decision: how to make SNDF native

- A. Hand rewrite of SNDF in C++ from the disassembly. Cleanest result, but the engine is ~18k instructions of a
  custom Sega sequencer (the tick body alone is ~4.6k instructions); every command, envelope and sequence opcode
  has to be reproduced exactly. Weeks of work and the highest risk of audible differences.
- B. Static recompilation of the IRX code (R3000A -> C++, the IOP counterpart of what ps2_recomp does for the EE,
  like N64Recomp does for RSP microcode). The driver's own code runs natively and exactly; its imports bind to
  native implementations (libsd -> layer 2, thbase/timrman -> host fibers + a 200 Hz host timer, sifcmd -> direct
  calls). RPC handlers are called directly. The same tool can then take sdrdrv/CRI and later the pad and memory
  card modules, which removes the IOP interpreter completely (the gate for true vsync).
- Recommendation: B for SNDF (and CRI IOP), native libsd and mixer written by hand. A can still replace pieces
  later, function by function, once the recompiled version is the reference.

## Implementation of B (2026-11-04)

Recompiler: `tools/iop_recomp/iop_recomp.py <out_dir> <irx>:<name> ...` (run by
`tools/windows/build_blockers_local.cmd` into `generated/iop`, copied to `ps2xIOP/src/native/generated`).
- Loads the IRX like the IOP loader (all ALLOC sections incl. .rodata), keeps the relocation table and pairs
  each HI16 with the following LO16 exactly like `IopModuleLoader`.
- Code discovery: entry point, every relocated pointer into .text (HI16/LO16 pairs, R_MIPS_32 words in
  .data/.rodata = jump tables and callbacks), export tables, branch/jump targets, then a linear sweep over
  anything left (CRI has 197 words of otherwise unreferenced code). Import (0x41e00000) and export
  (0x41c00000) tables in .text are data.
- One C++ function per module, `run(ctx, offset, returnAddress)`: a `switch` over every label, then the code
  in address order with `goto` for branches. Relocated constants are expressions on the load base
  (`HI(B, v)`, `LO(B, imm)`), so the code is position independent like the IRX.
- `jal` = a C++ call of `run` with the return address; `jr r` returns when r is the return address of this
  activation, otherwise it dispatches (jump tables, tail jumps); a jump with no label leaves the module
  (`badJump`), which is how returns into other code work. Delay slots: the branch condition is evaluated
  first, then the slot, then the branch. MIPS I load delay: when the next instruction reads the loaded
  register it sees the old value (emitted as a pair). div by zero and overflow follow the R3000A.
- Every label charges the instructions up to the next label against the slice of the IOP scheduler.

Runtime (ps2xIOP `src/native`):
- `iop_native_rt.h`: Ctx (CPU state pointer, base, RAM), memory fast path to the 2 MB RAM (other addresses
  go through IopMemory, so SPU2/DMA registers behave as before), LWL/LWR/SWL/SWR, div.
- `iop_native_fiber.*`: one host fiber per activation (a thread body, an RPC server call, an interrupt
  handler). Registers stay in the IopCpuState of the guest thread, so suspending is free: the fiber waits for
  the guest PC to come back to an address with the same $sp.
- `iop_native_bridge.inl` (inside IopEmulator::Impl): at load time a module whose .text crc32/size matches a
  recompiled one is bound (others stay interpreted). `step()` resumes the fiber waiting for this PC or starts
  a new activation. Imports go through the normal `dispatchImport`: a blocking import parks the fiber at
  $ra; an import resolved to another IRX export (libsd today) sets the PC there and the fiber waits for the
  return; the slice end parks it at the label. The HLE kernel, RPC loop nesting, timers and interrupts are
  unchanged.
- Savestates: loading one drops every parked fiber; threads restart from their saved PC, which is always a
  label (every call return and branch fall-through is one), so a state saved with native modules resumes.
- Timing (2026-11-04 fix): every block is straight-line (labels at all branch targets and fall-throughs) and
  charged exactly when it starts; a block starts while any of the slice is left (it may overrun the slice
  by less than its length), and a preempted block is charged after it resumes. Hardware accesses bring the
  IOP clock up to the block first, and a slice ends at the next pending DMA interrupt / guest callback, as
  runCpu services them between steps. Before the fix blocks were charged to the next label in address order
  (taken branches overcharged) and a preempted block twice: the IOP ran on a different schedule than the
  interpreter.

### Verification

- `tools/iop_recomp/native_difftest.cpp` (`build_difftest.cmd`): runs every label of the four modules as one
  block from random registers on two identical memories, interpreted and native, and compares registers,
  HI/LO, the stop PC, all of IOP RAM and the instruction count charged. 129320 trials, 0 mismatches.
- Audio A/B (unattended cold boots, `check_blockers_local.ps1 -AudioTrace`, no input, same 216 s): before the
  timing fix the native run's left channel matched the interpreter bit for bit (after a 60-sample shift),
  but from 34.4 s the right channel had 96 wrong samples at the start of every 8192-sample period (a click
  ~5.9 times per second: the owner's crackle) - the CRI PCM ring was read before the EE had refilled the
  right channel. After the intro the native run did not reach the title screen's SNDF commands
  (0x300/0xa03.. at 115 s in the interpreted run). Both follow from the IOP schedule difference above.

## Work order (after the decision)

Step 1 is done (2026-11-13, see the section at the end); 2-5 are open.

1. Host voice mixer + native libsd; unit test against the current SPU2 model with the captured key-on traces.
2. sdrdrv RPC native; EE uploads land in the native sound RAM.
3. SNDF native (A or B), RPC SNDF/SFSV served natively.
4. CRI ADX IOP side native; streams into the mixer.
5. Disable the interpreter for the sound modules (IRX 6, 7, 9, 10 not loaded); cold start through chapter 1:
   music, voices, SFX; compare against an SPU2 capture of the current build at the same points.

## 2026-11-11: all ten IRX recompiled

sio2man, sio2d, Dbc_Manager, ds1o_d, mcman, mcserv go through the same tool (difftest: 152063 blocks, 0
mismatches). `iop_recomp.py`: an export table may start with a zero word that carries an R_MIPS_32 relocation
(export of text offset 0); the table ends at a zero word without one. `nativeStateLoaded` binds restored modules
by .iopmod name and size, so a state loaded at start no longer runs the IOP interpreted. `[IOP:interp]` lines
(1, 4, 16, ... instructions) show anything the interpreter still executes.

## 2026-11-13: step 1 - host mixer and native libsd

`ps2xIOP/src/audio/host_mixer.*` and `native_libsd.*`; wired in `iop_emulator.cpp` (`dispatchImport`, `advanceSpu`,
`serviceSoundInterrupts`). `PS2X_SOUND_NATIVE` = unset/1 native, 0 legacy, shadow = comparison. Shadow result:
0 differing samples over 6.72 M frames (boot, intro, title).

- Transfers are memory copies. The library's transfer interrupt is an event: the mixer reports the last block of
  an input region (`takeInputDone`), the runtime calls the library's handler logic where interrupts are enabled
  (`serviceSoundInterrupts`), which restarts a looping block transfer and calls the driver's handler / callback
  with the registering module's $gp.
- Savestate: appended to the "iop" section (`soundNative`, mixer, libsd). A state without it has the libsd IRX
  loaded and continues on the SPU2 model.
- Open: block read direction, batch commands 6 / 7 (EE writes), SetEffectMode / ModeParams are approximate, noise
  voices are silent (as in the SPU2 model).
- Clock: the mixer follows the host audio device (`followAudioDevice`): 768 +- 4 IOP cycles per sample from the
  device queue average against 1920 frames. Field shadow run: 0 differences. Details: notes/log.md, 2026-11-13.
- The disc libsd facts used are in notes/functions.md ("Sound_Device_Library 3.x").
