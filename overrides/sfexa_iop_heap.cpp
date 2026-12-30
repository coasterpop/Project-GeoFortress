// Pair the host-backed sceSifAllocIopHeap with its matching free.
// USA SLUS-21567: 10A9D0 is SIF heap RPC function 2; 10AA48 calls it.
// The original SDK routine silently returns 0 while its client at 3A7158 is -1:
// sceSifInitIopHeap is a host stub and does not initialize that guest RPC client.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include "sfexa_region.h"
#include <cstdio>
#include <cstdlib>

namespace SfexaIopHeap {
void release(uint8_t*, R5900Context* ctx, PS2Runtime* runtime) {
    if (ctx->pc != 0x10A9D0u)
        return;
    const bool freed = runtime->freeIopMemory(GPR_U32(ctx,4));
    SET_GPR_S32(ctx,2,freed ? 0 : -1);
    ctx->pc = GPR_U32(ctx,31);
}
void install(PS2Runtime& runtime) {
    runtime.registerFunction(0x10A9D0u,release);
}
}
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA matching IOP heap free", sfexa_region::kElfName, 0x100008u, 0u, &SfexaIopHeap::install)
