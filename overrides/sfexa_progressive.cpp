// Opt-in progressive timing for the current native-density side renderer.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include "sfexa_region.h"
#include <cstdlib>
#include <cstdio>
#include <initializer_list>

namespace SfexaProgressiveTest {
PS2Runtime::RecompiledFunction resetOriginal{}, buffersOriginal{}, displayOriginal{};

void display480p(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) {
    const uint32_t entry = sfexa_region::addr(0x1A1F10u);
    if (ctx->pc != entry) {
        displayOriginal(rdram, ctx, runtime);
        return;
    }
    const uint32_t ra = GPR_U32(ctx, 31);
    displayOriginal(rdram, ctx, runtime);
    // The title rebuilds DISPLAY directly on every flip, bypassing libgraph.
    // Wait for the real guest return (not a scheduler unwind), then convert
    // NTSC display clocks to DTV's two; preserve 512 source pixels and centering.
    if (ctx->pc != ra) return;
    auto &gs = runtime->memory().gs();
    for (uint64_t *value : {&gs.display1, &gs.display2}) {
        const uint64_t factor = ((*value >> 23) & 15u) + 1u;
        const uint64_t width = (((*value >> 32) & 4095u) + 1u) / factor;
        if ((factor != 4u && factor != 5u) || width != 512u) continue;
        const int64_t oldCenter = 636 + (2560 - int64_t(width * factor)) / 2;
        const int64_t newCenter = 318 + (1280 - int64_t(width * 2u)) / 2;
        const uint64_t dx = uint64_t(newCenter + (int64_t(*value & 4095u) - oldCenter) / 2);
        const uint64_t dw = width * 2u - 1u;
        *value = (*value & ~(4095ull | (15ull << 23) | (4095ull << 32))) |
            dx | (1ull << 23) | (dw << 32);
    }

}

void reset480p(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) {
    if (ctx->pc == sfexa_region::addr(0x100A78u) && GPR_U32(ctx, 4) == 0u) {
        SET_GPR_U32(ctx, 5, 0u);
        SET_GPR_U32(ctx, 6, 0x50u);
        SET_GPR_U32(ctx, 7, 1u);
        std::fprintf(stderr, "[sfexa:480p] ResetGraph non-interlaced DTV480p FRAME\n");
    }
    resetOriginal(rdram, ctx, runtime);
}

void buffers480p(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) {
    const uint32_t env = GPR_U32(ctx, 4);
    const bool titleLayout = ctx->pc == sfexa_region::addr(0x101CF8u) && GPR_U32(ctx, 5) == 0u &&
        GPR_U32(ctx, 6) == 512u && GPR_U32(ctx, 7) == 416u &&
        env && env <= 32u * 1024u * 1024u - 0x330u;
    buffersOriginal(rdram, ctx, runtime);
    // This runtime stub is synchronous. The title subsequently sets draw bases
    // 0 / 104 and Z base 208 itself; match scanout to that existing layout.
    if (titleLayout && GPR_U32(ctx, 2) == 0u) {
        constexpr uint64_t display = 440ull | (67ull << 12) | (1ull << 23) |
            (1023ull << 32) | (415ull << 44);
        for (uint32_t index = 0; index < 2; ++index) {
            const uint32_t disp = env + index * 40u;
            WRITE64(disp + 8u, 2u);
            const uint64_t fb = READ64(disp + 16u);
            WRITE64(disp + 16u, (fb & ~0x1FFull) | (index ? 0ull : 104ull));
            WRITE64(disp + 24u, display);
        }
        std::fprintf(stderr, "[sfexa:480p] env=%08x draw=512x416 display=512x416 "
            "SMODE2=2 FB=104/0 Z=208 DISPLAY=%llx\n", env,
            static_cast<unsigned long long>(display));
    }
}

void apply480p(PS2Runtime &runtime) {
    const char *enabled = std::getenv("PS2X_PROGRESSIVE_TEST");
    if (enabled && enabled[0] == '0') return;
    const uint32_t resetAddr = sfexa_region::addr(0x100A78u);
    const uint32_t buffersAddr = sfexa_region::addr(0x101CF8u);
    const uint32_t displayAddr = sfexa_region::addr(0x1A1F10u);
    resetOriginal = runtime.lookupFunction(resetAddr);
    buffersOriginal = runtime.lookupFunction(buffersAddr);
    displayOriginal = runtime.lookupFunction(displayAddr);
    if (!resetOriginal || !buffersOriginal || !displayOriginal) return;
    runtime.registerFunction(resetAddr, reset480p);
    runtime.registerFunction(buffersAddr, buffers480p);
    runtime.registerFunction(displayAddr, display480p);
}
}
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA current-renderer progressive test", sfexa_region::kElfName, 0x100008u, 0u, &SfexaProgressiveTest::apply480p)
