// sfexa debug: catch the ADX VSync freeze. All EE threads end up asleep (the main thread in ADXM_WaitVsync)
// because the ADXM VSync callback body 0x13B540 returns at once: its reentrancy flag 0x3B06DC stayed 1.
// Every entry (0x13B668 stub 'a', body 'A') and every real return ('r') goes into the runtime's transfer
// ring with the flag value; after 10 entries in a row that find the flag set the ring is printed once
// ("[adx:stuck]"), so the invocation that set the flag and never cleared it shows up in the history.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include <cstdio>

namespace SfexaAdxTrap
{
constexpr uint32_t kFlag = 0x3B06DCu;
PS2Runtime::RecompiledFunction s_body = nullptr, s_stub = nullptr;
uint32_t s_stuck = 0;
bool s_dumped = false;

void traced(uint32_t tag, PS2Runtime::RecompiledFunction original, uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    const uint32_t ra = GPR_U32(ctx, 31);
    const uint32_t flag = FAST_READ32(kFlag);
    runtime->recordDebugTransfer(tag, flag, ctx->pc, ra, GPR_U32(ctx, 29), -1);
    if (tag == 'A')
    {
        s_stuck = flag != 0u ? s_stuck + 1u : 0u;
        if (s_stuck == 10u && !s_dumped)
        {
            s_dumped = true;
            std::fprintf(stderr, "[adx:stuck] flag 0x%x set on 10 entries in a row; transfer history:\n", kFlag);
            runtime->dumpDebugTransfers("adx:stuck");
            std::fflush(stderr);
        }
    }
    original(rdram, ctx, runtime);
    // A scheduler unwind leaves pc elsewhere; only a real guest return lands on ra.
    if (ctx->pc == ra)
        runtime->recordDebugTransfer('r', FAST_READ32(kFlag), tag, ra, GPR_U32(ctx, 29), -1);
}

void body(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) { traced('A', s_body, rdram, ctx, runtime); }
void stub(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) { traced('a', s_stub, rdram, ctx, runtime); }

void install(PS2Runtime &runtime)
{
    if ((s_body = runtime.lookupFunction(0x13B540u)))
        runtime.registerFunction(0x13B540u, &body);
    if ((s_stub = runtime.lookupFunction(0x13B668u)))
        runtime.registerFunction(0x13B668u, &stub);
}
}
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA ADX VSync freeze trap", "SLUS_215.67", 0x100008u, 0u, &SfexaAdxTrap::install)
