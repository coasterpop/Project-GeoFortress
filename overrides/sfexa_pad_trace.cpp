// sfexa debug: PS2X_PAD2_TRACE=1 logs what the game's pad library calls take and return
// (sceDbcInit 0x11AB80, scePad2Init 0x11BD78, scePad2CreateSocket 0x11BE20, scePad2Read 0x11BF80,
// scePad2GetState 0x11C128; the only pad entry points the game code calls). Changes only, so a run stays readable.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include "sfexa_region.h"
#include <cstdio>
#include <cstdlib>
#include <cstring>
namespace SfexaPadTrace
{
    struct Hook
    {
        uint32_t address;
        const char *name;
        PS2Runtime::RecompiledFunction original;
        uint32_t lastReturn;
        uint32_t calls;
    };
    Hook hooks[] = {
        {0x11AB80u, "sceDbcInit", nullptr, 0xDEADBEEFu, 0u},
        {0x11BD78u, "scePad2Init", nullptr, 0xDEADBEEFu, 0u},
        {0x11BE20u, "scePad2CreateSocket", nullptr, 0xDEADBEEFu, 0u},
        {0x11BF80u, "scePad2Read", nullptr, 0xDEADBEEFu, 0u},
        {0x11C128u, "scePad2GetState", nullptr, 0xDEADBEEFu, 0u},
    };
    uint8_t lastData[64];

    void dump(const char *label, const uint8_t *rdram, uint32_t address, uint32_t size)
    {
        std::fprintf(stderr, "[pad2]   %s @%x:", label, address);
        for (uint32_t i = 0; i < size; ++i)
            std::fprintf(stderr, " %02x", rdram[(address + i) & PS2_RAM_MASK]);
        std::fprintf(stderr, "\n");
    }

    template <int Index>
    void wrap(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        Hook &hook = hooks[Index];
        const uint32_t a0 = GPR_U32(ctx, 4), a1 = GPR_U32(ctx, 5), a2 = GPR_U32(ctx, 6), ra = GPR_U32(ctx, 31);
        const bool entry = ctx->pc == hook.address;
        if (entry && Index == 2)
        {
            std::fprintf(stderr, "[pad2] %s(a0=%x a1=%x a2=%x) ra=%x\n", hook.name, a0, a1, a2, ra);
            if (a0)
                dump("param", rdram, a0, 32u);
        }
        hook.original(rdram, ctx, runtime);
        if (!entry || ctx->pc != ra)
            return;
        const uint32_t v0 = GPR_U32(ctx, 2);
        ++hook.calls;
        bool changed = v0 != hook.lastReturn;
        if (Index == 3 && a1 && v0 > 0u && v0 <= sizeof(lastData) &&
            std::memcmp(lastData, rdram + (a1 & PS2_RAM_MASK), v0) != 0)
        {
            changed = true;
        }
        if (!changed)
            return;
        hook.lastReturn = v0;
        std::fprintf(stderr, "[pad2] %s(a0=%x a1=%x a2=%x) -> %d (call %u) ra=%x\n", hook.name, a0, a1, a2,
                     static_cast<int32_t>(v0), hook.calls, ra);
        if (Index == 3 && a1 && v0 > 0u && v0 <= sizeof(lastData))
        {
            std::memcpy(lastData, rdram + (a1 & PS2_RAM_MASK), v0);
            dump("data", rdram, a1, v0);
        }
    }

    void apply(PS2Runtime &runtime)
    {
        const char *value = std::getenv("PS2X_PAD2_TRACE");
        if (!value || value[0] != '1')
            return;
        static const PS2Runtime::RecompiledFunction wrappers[] = {wrap<0>, wrap<1>, wrap<2>, wrap<3>, wrap<4>};
        for (int i = 0; i < 5; ++i)
        {
            hooks[i].original = runtime.lookupFunction(hooks[i].address);
            if (hooks[i].original)
                runtime.registerFunction(hooks[i].address, wrappers[i]);
        }
        std::fprintf(stderr, "[pad2] trace on\n");
    }
}
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA pad library trace", sfexa_region::kElfName, 0x100008u, 0u, &SfexaPadTrace::apply)
