// sfexa debug: with PS2X_CRI_TRACE set, logs every CRI ADX decode step (0x145438), every SJ chunk call (get,
// unget, put on the three SJ classes) and every SIF sender step (0x148ea0) into the same ordered trace as the
// SIF transfers (ps2x/iop/iop_trace.h). Evidence only; the originals run unchanged.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include "sfexa_region.h"
#include "ps2x/iop/iop_trace.h"
#include <cstdio>
#include <cstring>

namespace SfexaCriTrace
{
PS2Runtime::RecompiledFunction decodeStepOriginal{};

// Decoder handle (array at 0x3B9B00, 16 x 0x3C): +0x0 used, +0xc state (1 start, 2 run, 3 done),
// +0x14 channels, +0x18 source, +0x1c blocks, +0x20 left output, +0x24 right output, +0x10 decoded.
void decodeStep(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc != sfexa_region::addr(0x145438u))
    {
        decodeStepOriginal(rdram, ctx, runtime);
        return;
    }
    const uint32_t h = GPR_U32(ctx, 4) & 0x1FFFFFFu;
    const uint32_t stateBefore = READ32(h + 0xcu);
    const uint32_t src = READ32(h + 0x18u), blocks = READ32(h + 0x1cu);
    const uint32_t left = READ32(h + 0x20u), right = READ32(h + 0x24u);
    const uint32_t ra = GPR_U32(ctx, 31);
    decodeStepOriginal(rdram, ctx, runtime);
    if (ctx->pc != ra)
        return;
    const uint32_t stateAfter = READ32(h + 0xcu);
    if (stateBefore != stateAfter)
        ps2x::iop::trace::line("eedec h=%x st=%x>%x ch=%x src=%x blocks=%x L=%x R=%x done=%x ra=%x", h, stateBefore,
                               stateAfter, READ32(h + 0x14u), src, blocks, left, right, READ32(h + 0x10u), ra);
}

static uint32_t rd32(uint8_t *rdram, uint32_t addr)
{
    uint32_t v;
    std::memcpy(&v, rdram + (addr & 0x1FFFFFCu), 4);
    return v;
}

// SJ objects (three classes, vtable at +0): get (sj, id, nbyte, ck*), unget/put (sj, id, ck*); chunk {ptr, len};
// id 0 = free side, id 1 = data side. Every call is logged with the object words +0x4..+0x3c after the call.
// SJRBF (vtable 0x3c62c8): +0xc data, +0x10 free, +0x14 free offset, +0x18 data offset, +0x1c base, +0x20 size,
// +0x24 extra area size.
enum SjCall { Get, Unget, Put };
struct SjEntry
{
    uint32_t addr;
    char cls;
    SjCall call;
    PS2Runtime::RecompiledFunction original;
};
SjEntry sjEntries[] = {
    {0x1524a0u, 'M', Get, {}}, {0x1526d0u, 'M', Unget, {}}, {0x1525e0u, 'M', Put, {}},
    {0x152f70u, 'R', Get, {}}, {0x153340u, 'R', Unget, {}}, {0x153170u, 'R', Put, {}},
    {0x153dc0u, 'U', Get, {}}, {0x1540e8u, 'U', Unget, {}}, {0x153f70u, 'U', Put, {}},
};

uint32_t fnv(uint8_t *rdram, uint32_t addr, uint32_t n)
{
    uint32_t h = 2166136261u;
    for (uint32_t i = 0; i < n && i < 0x1000u; ++i)
        h = (h ^ rdram[(addr + i) & 0x1FFFFFFu]) * 16777619u;
    return h;
}

template <int N> void sjWrap(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    SjEntry &e = sjEntries[N];
    if (ctx->pc != sfexa_region::addr(e.addr))
    {
        e.original(rdram, ctx, runtime);
        return;
    }
    const uint32_t sj = GPR_U32(ctx, 4) & 0x1FFFFFFu, id = GPR_U32(ctx, 5), ra = GPR_U32(ctx, 31);
    const uint32_t req = e.call == Get ? GPR_U32(ctx, 6) : 0u;
    const uint32_t ck = (e.call == Get ? GPR_U32(ctx, 7) : GPR_U32(ctx, 6)) & 0x1FFFFFFu;
    const uint32_t inPtr = rd32(rdram, ck), inLen = rd32(rdram, ck + 4u);
    uint32_t before[16];
    for (int i = 0; i < 16; ++i)
        before[i] = rd32(rdram, sj + 4u * i);
    e.original(rdram, ctx, runtime);
    if (ctx->pc != ra)
        return;
    const uint32_t ckPtr = e.call == Get ? rd32(rdram, ck) : inPtr, ckLen = e.call == Get ? rd32(rdram, ck + 4u) : inLen;
    char words[16 * 20] = {};
    size_t at = 0;
    for (int i = 1; i < 16; ++i)
    {
        const uint32_t now = rd32(rdram, sj + 4u * i);
        at += static_cast<size_t>(now == before[i] ? std::snprintf(words + at, sizeof(words) - at, "%x,", now)
                                                   : std::snprintf(words + at, sizeof(words) - at, "%x>%x,", before[i], now));
    }
    static const char *names[] = {"get", "unget", "put"};
    if (e.cls == 'R')
    {
        const uint32_t base = rd32(rdram, sj + 0x1cu), size = rd32(rdram, sj + 0x20u), xs = rd32(rdram, sj + 0x24u);
        ps2x::iop::trace::line("sj%s c=R sj=%x id=%x req=%x ck=%x+%x ra=%x w=%s head=%08x xtra=%08x", names[e.call], sj, id,
                               req, ckPtr, ckLen, ra, words, xs ? fnv(rdram, base, xs) : 0u,
                               xs ? fnv(rdram, base + size, xs) : 0u);
    }
    else
        ps2x::iop::trace::line("sj%s c=%c sj=%x id=%x req=%x ck=%x+%x ra=%x w=%s", names[e.call], e.cls, sj, id, req, ckPtr,
                               ckLen, ra, words);
}

// 0x148ea0: SIF sender step for one handle (array at 0x3b9f98, 32 x 0x40): +0 used, +1 state, +2 DMA in flight,
// +4 source SJ (EE ring), +8 destination SJ (IOP ring space), +0xc/+0x14 chunks in flight, +0x2c DMA id,
// +0x38 transfer unit.
PS2Runtime::RecompiledFunction senderOriginal{};
void sender(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc != sfexa_region::addr(0x148ea0u))
    {
        senderOriginal(rdram, ctx, runtime);
        return;
    }
    const uint32_t h = GPR_U32(ctx, 4) & 0x1FFFFFFu;
    const uint32_t ra = GPR_U32(ctx, 31);
    const uint32_t s0 = rd32(rdram, h);
    senderOriginal(rdram, ctx, runtime);
    if (ctx->pc != ra)
        return;
    const uint32_t s1 = rd32(rdram, h);
    ps2x::iop::trace::line("sndr h=%x st=%x>%x src=%x dst=%x dvt=%x unit=%x ck=%x+%x,%x+%x dma=%x 3c=%x", h, s0, s1,
                           rd32(rdram, h + 4u), rd32(rdram, h + 8u), rd32(rdram, rd32(rdram, h + 8u)), rd32(rdram, h + 0x38u),
                           rd32(rdram, h + 0xcu), rd32(rdram, h + 0x10u), rd32(rdram, h + 0x14u), rd32(rdram, h + 0x18u),
                           rd32(rdram, h + 0x2cu), rd32(rdram, h + 0x3cu));
}

void wrap(PS2Runtime &runtime, uint32_t addr, PS2Runtime::RecompiledFunction &original,
          PS2Runtime::RecompiledFunction replacement)
{
    original = runtime.lookupFunction(addr);
    if (original)
        runtime.registerFunction(addr, replacement);
}

void install(PS2Runtime &runtime)
{
    if (!ps2x::iop::trace::on())
        return;
    wrap(runtime, 0x145438u, decodeStepOriginal, decodeStep);
    wrap(runtime, 0x148ea0u, senderOriginal, sender);
    static const PS2Runtime::RecompiledFunction wrappers[] = {sjWrap<0>, sjWrap<1>, sjWrap<2>, sjWrap<3>, sjWrap<4>,
                                                              sjWrap<5>, sjWrap<6>, sjWrap<7>, sjWrap<8>};
    for (int i = 0; i < 9; ++i)
        wrap(runtime, sjEntries[i].addr, sjEntries[i].original, wrappers[i]);
}
}
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA CRI decode trace", sfexa_region::kElfName, 0x100008u, 0u, &SfexaCriTrace::install)
