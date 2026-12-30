// Boot-time hardware init served without the emulated registers. Function-level replacements that keep everything
// else the originals did:
//   0x1003B0 sceDmaReset: the runtime stub wrote D_CTRL / D_PCR / D_SQWC / D_RBOR / D_RBSR / D_STADR. No DMA channel
//       is emulated on this path (the draw lists, textures and movies are served by functions), so the reset has
//       nothing to set. -> 0
//   0x1A1E30 VU0 / VIF0 reset: VIF0 FBRST / ERR / MARK, the VU0 reset bit of FBRST (vi28; the reset bit itself is
//       not kept) and two VIFcodes into the VIF0 FIFO. VU0 runs as COP2 macro instructions only; VIF0 is never fed.
//       Kept: vi28 as the original leaves it.
//   0x12E920 graphics context init (draw environment, VU1 programs, clipper image, primitive state): the same
//       calls in the same order with the same arguments; only its last store, GIF MODE = 4 (intermittent PATH3),
//       is left out (no GIF is emulated here).
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "runtime/ps2_host_menu.h"
#include "game_overrides.h"
#include "sfexa_region.h"

#include <cstdio>
#include <cstring>
#include <initializer_list>

namespace SfexaBootHw
{
inline uint32_t ld32(const uint8_t *rdram, uint32_t address)
{
    uint32_t v;
    std::memcpy(&v, rdram + (address & 0x1FFFFFFu), 4);
    return v;
}
inline void st32(uint8_t *rdram, uint32_t address, uint32_t v) { std::memcpy(rdram + (address & 0x1FFFFFFu), &v, 4); }
inline void st64(uint8_t *rdram, uint32_t address, uint64_t v) { std::memcpy(rdram + (address & 0x1FFFFFFu), &v, 8); }
inline uint64_t ld64(const uint8_t *rdram, uint32_t address)
{
    uint64_t v;
    std::memcpy(&v, rdram + (address & 0x1FFFFFFu), 8);
    return v;
}
inline void setF(R5900Context *ctx, int reg, uint32_t bits) { std::memcpy(&ctx->f[reg], &bits, sizeof(bits)); }

void dmaReset(uint8_t *, R5900Context *ctx, PS2Runtime *)
{
    SET_GPR_U64(ctx, 2, 0u);
    ctx->pc = GPR_U32(ctx, 31);
}

void vu0Reset(uint8_t *, R5900Context *ctx, PS2Runtime *)
{
    ctx->vu0_fbrst &= 0x00000C0Cu;
    ctx->pc = GPR_U32(ctx, 31);
}

// ---- 0x12E920 (desc a0 -> 8 words): one step per call of the original ----
struct Step
{
    uint32_t target, callPc; // the call; its return address is callPc + 8
    void (*setup)(uint8_t *rdram, R5900Context *ctx);
};

inline uint32_t sp(R5900Context *ctx) { return GPR_U32(ctx, 29); }
inline uint32_t gp(R5900Context *ctx) { return GPR_U32(ctx, 28); }

void setupContext(uint8_t *rdram, R5900Context *ctx)
{
    const uint32_t desc = GPR_U32(ctx, 4);
    st32(rdram, gp(ctx) - 0x6EE0u, sfexa_region::addr(0x444AF0u));
    st32(rdram, gp(ctx) - 0x6EDCu, ld32(rdram, sfexa_region::addr(0x444B60u)));
    for (uint32_t i = 0; i < 8u; ++i)
        st32(rdram, sfexa_region::addr(0x461310u) + i * 4u, ld32(rdram, desc + i * 4u));
    SET_GPR_S32(ctx, 5, int32_t(ld32(rdram, desc)));
    SET_GPR_S32(ctx, 6, int32_t(ld32(rdram, desc + 4u)));
    SET_GPR_S32(ctx, 7, int32_t(ld32(rdram, desc + 8u)));
    SET_GPR_S32(ctx, 8, int32_t(ld32(rdram, desc + 0xCu)));
    SET_GPR_U64(ctx, 9, 2u);
    SET_GPR_U32(ctx, 4, sfexa_region::addr(0x461430u));
}
void setupClear(uint8_t *, R5900Context *ctx)
{
    SET_GPR_U32(ctx, 4, sfexa_region::addr(0x461330u));
    SET_GPR_U64(ctx, 5, 0u);
    SET_GPR_U64(ctx, 6, 0x80u);
}
void setupZero(uint8_t *, R5900Context *ctx) { SET_GPR_U64(ctx, 4, 0u); }
void setupOne(uint8_t *, R5900Context *ctx) { SET_GPR_U64(ctx, 4, 1u); }
void setupLocal(uint8_t *, R5900Context *ctx)
{
    SET_GPR_U32(ctx, 4, sp(ctx) + 0x10u);
    SET_GPR_U64(ctx, 5, 0x18u);
    SET_GPR_U64(ctx, 6, 0x18u);
}
void setupLocalOnly(uint8_t *, R5900Context *ctx) { SET_GPR_U32(ctx, 4, sp(ctx) + 0x10u); }
void setupTable(uint8_t *, R5900Context *ctx) { SET_GPR_U32(ctx, 4, sfexa_region::addr(0x3AADF0u)); }
void setupColour(uint8_t *rdram, R5900Context *ctx) { st32(rdram, gp(ctx) - 0x6EE8u, 0x44FF0000u); }
void setupNone(uint8_t *, R5900Context *) {}
void setupScale(uint8_t *, R5900Context *ctx)
{
    for (int r = 12; r <= 15; ++r)
        setF(ctx, r, 0x3F800000u); // 1.0
}
void setupClipper(uint8_t *, R5900Context *ctx) { SET_GPR_U32(ctx, 4, sfexa_region::addr(0x35B1D0u)); }
void setupViewport(uint8_t *, R5900Context *ctx)
{
    setF(ctx, 12, 0x43A00000u);
    setF(ctx, 13, 0xC2E00000u);
    setF(ctx, 14, 0x45000000u);
    setF(ctx, 15, 0x45000000u);
    setF(ctx, 16, 0x4B7FFFFFu);
    setF(ctx, 17, 0u);
    SET_GPR_U32(ctx, 4, sfexa_region::addr(0x461500u));
}
void setupViewportApply(uint8_t *, R5900Context *ctx) { SET_GPR_U32(ctx, 4, sfexa_region::addr(0x461500u)); }
void setupPrim46(uint8_t *, R5900Context *ctx)
{
    SET_GPR_U64(ctx, 4, 0x46u);
    SET_GPR_U64(ctx, 5, 1u);
}
void setupPrim49(uint8_t *, R5900Context *ctx)
{
    SET_GPR_U64(ctx, 4, 0x49u);
    SET_GPR_U64(ctx, 5, 0u);
}
void setupPrim1A(uint8_t *, R5900Context *ctx)
{
    SET_GPR_U64(ctx, 4, 0x1Au);
    SET_GPR_U64(ctx, 5, 0u);
}

// Step 0 is the context create (0x12ECD0); its result decides between the failure call and the rest.
constexpr Step kSteps[] = {
    {0x12ECD0u, 0x12E9BCu, setupContext},       // 0
    {0x123D98u, 0x12E9F8u, setupClear},         // 1
    {0x12E180u, 0x12EA00u, setupZero},          // 2
    {0x12E140u, 0x12EA10u, setupLocal},         // 3
    {0x12E170u, 0x12EA18u, setupLocalOnly},     // 4
    {0x12E110u, 0x12EA24u, setupTable},         // 5
    {0x12E120u, 0x12EA30u, setupTable},         // 6
    {0x12F800u, 0x12EA38u, setupZero},          // 7
    {0x12F800u, 0x12EA40u, setupOne},           // 8
    {0x12E750u, 0x12EA4Cu, setupColour},        // 9
    {0x12E8B0u, 0x12EA54u, setupNone},          // 10
    {0x12E0F0u, 0x12EA70u, setupScale},         // 11
    {0x12EB90u, 0x12EA7Cu, setupClipper},       // 12
    {0x12E5C0u, 0x12EAB4u, setupViewport},      // 13
    {0x12E5F0u, 0x12EAC0u, setupViewportApply}, // 14
    {0x12EC20u, 0x12EAC8u, setupNone},          // 15
    {0x12EB70u, 0x12EAD4u, setupPrim46},        // 16
    {0x12EB70u, 0x12EAE0u, setupPrim49},        // 17
    {0x12EB70u, 0x12EAECu, setupPrim1A},        // 18
};
constexpr size_t kStepCount = sizeof(kSteps) / sizeof(kSteps[0]);
constexpr uint32_t kFailCall = 0x12E9D4u, kFailResume = 0x12E9DCu;

void leave(uint8_t *rdram, R5900Context *ctx, int32_t result)
{
    SET_GPR_S32(ctx, 2, result);
    SET_GPR_U64(ctx, 31, ld64(rdram, sp(ctx)));
    SET_GPR_U32(ctx, 29, sp(ctx) + 0x30u);
    ctx->pc = GPR_U32(ctx, 31);
}

void graphicsInit(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc == kFailResume)
    {
        leave(rdram, ctx, -1);
        return;
    }
    // Step to run next: 0 on entry, else the one after the call that unwound (ctx->pc = its return address).
    size_t step = 0;
    bool resumed = false;
    if (ctx->pc == 0x12E920u)
    {
        SET_GPR_U32(ctx, 29, sp(ctx) - 0x30u);
        st64(rdram, sp(ctx), GPR_U64(ctx, 31));
    }
    else
    {
        for (size_t i = 0; i < kStepCount; ++i)
            if (kSteps[i].callPc + 8u == ctx->pc)
                step = i;
        resumed = true;
    }
    for (; step < kStepCount; ++step)
    {
        if (!resumed)
        {
            kSteps[step].setup(rdram, ctx);
            SET_GPR_U32(ctx, 31, kSteps[step].callPc + 8u);
            ctx->pc = kSteps[step].target;
            if (!runtime->callGuest(rdram, ctx, kSteps[step].target, kSteps[step].callPc, kSteps[step].callPc + 8u))
                return;
        }
        resumed = false;
        if (step == 0)
        {
            const uint32_t created = GPR_U32(ctx, 2);
            st32(rdram, gp(ctx) - 0x6EF0u, created);
            if (created == 0u)
            {
                SET_GPR_U32(ctx, 4, sfexa_region::addr(0x444B70u));
                SET_GPR_U32(ctx, 31, kFailResume);
                ctx->pc = 0x12DDE0u;
                if (!runtime->callGuest(rdram, ctx, 0x12DDE0u, kFailCall, kFailResume))
                    return;
                leave(rdram, ctx, -1);
                return;
            }
            st32(rdram, gp(ctx) - 0x6EECu, created);
        }
    }
    st32(rdram, gp(ctx) - 0x6EE4u, 0u);
    leave(rdram, ctx, 0);
}

// ---- Instant startup intro skip (PS2X_SKIP_INTRO): 0 = off, 1 = logos, 2 = movie, 3 = all ----
// TitleManager::init (0x2C2CD0 US / 0x2C2B40 JP) takes a0 = 1 on cold boot (logos -> opening movie -> title)
// and a0 = 2 when returning directly to the title screen (substate 5 US / 4 JP).
// TitleManager::setSubstate (0x2C12B0 in both US and JP) transitions to substate a1 and resets all sub-counters.
PS2Runtime::RecompiledFunction s_titleInit = nullptr;
PS2Runtime::RecompiledFunction s_titleSetSubstate = nullptr;
bool s_skipMovieOnce = false;

constexpr uint32_t kBootReturnPad = sfexa_region::addr(0x1A95DCu);
struct PendingTitleInit
{
    uint32_t ra = 0u;
    int mode = 0;
    bool active = false;
};
PendingTitleInit s_pendingTitleInit{};

void resetOnStateLoad()
{
    s_pendingTitleInit = {};
    s_skipMovieOnce = false;
}

inline void st16(uint8_t *rdram, uint32_t address, uint16_t v) { std::memcpy(rdram + (address & 0x1FFFFFFu), &v, 2); }

void finishTitleInit(uint8_t *rdram, R5900Context *ctx, PS2Runtime *)
{
    if (!s_pendingTitleInit.active)
        return;
    const PendingTitleInit p = s_pendingTitleInit;
    s_pendingTitleInit = {};
    if (p.mode == 1)
    {
        // Skip boot logos (substates 0..2 US / 0..1 JP), jump directly to opening movie (3 US / 2 JP).
        const uint32_t obj = ld32(rdram, gp(ctx) - 0x6B40u);
        if (obj >= 0x100000u && obj < 0x1FF0000u)
        {
            const uint32_t offCur = sfexa_region::kIsJP ? 0x00u : 0x04u;
            const uint32_t offNext = sfexa_region::kIsJP ? 0x02u : 0x06u;
            const uint32_t offLogo = sfexa_region::kIsJP ? 0x0Au : 0x0Eu;
            const uint16_t subMovie = sfexa_region::kIsJP ? 2u : 3u;
            st16(rdram, obj + offCur, subMovie);
            st16(rdram, obj + offNext, subMovie);
            st16(rdram, obj + offLogo, 0u);
            std::fprintf(stderr, "[boot] skip-intro=logos: jumping straight to opening movie\n");
        }
    }
    else if (p.mode == 2)
    {
        s_skipMovieOnce = true;
    }
    SET_GPR_U32(ctx, 31, p.ra);
    ctx->pc = p.ra;
}

void titleInitHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    constexpr uint32_t titleInitAddr = sfexa_region::addr(0x2C2CD0u);
    if (ctx->pc != titleInitAddr)
    {
        s_titleInit(rdram, ctx, runtime);
        return;
    }
    const int mode = ps2_host_menu::skipIntroMode().load(std::memory_order_relaxed);
    const uint32_t arg0 = GPR_U32(ctx, 4);
    const bool coldBoot = (arg0 == 1u);
    s_skipMovieOnce = false;
    if (coldBoot && mode == 3)
    {
        // Native "jump straight to title screen" flag built into TitleManager::init.
        SET_GPR_U32(ctx, 4, 2u);
        std::fprintf(stderr, "[boot] skip-intro=all: jumping straight to title screen\n");
        s_titleInit(rdram, ctx, runtime);
        return;
    }
    if (!coldBoot || (mode != 1 && mode != 2))
    {
        s_titleInit(rdram, ctx, runtime);
        return;
    }
    // Route epilogue through kBootReturnPad so skip-intro modes 1/2 survive PS2X_EE_FIBERS=0 yields.
    s_pendingTitleInit = {GPR_U32(ctx, 31), mode, true};
    SET_GPR_U32(ctx, 31, kBootReturnPad);
    s_titleInit(rdram, ctx, runtime);
    if (ctx->pc == kBootReturnPad && s_pendingTitleInit.active)
        finishTitleInit(rdram, ctx, runtime);
}

void titleSetSubstateHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    constexpr uint32_t titleSetSubstateAddr = sfexa_region::addr(0x2C12B0u);
    if (ctx->pc != titleSetSubstateAddr)
    {
        s_titleSetSubstate(rdram, ctx, runtime);
        return;
    }
    if (s_skipMovieOnce)
    {
        const uint32_t next = GPR_U32(ctx, 5);
        const uint32_t subMovie = sfexa_region::kIsJP ? 2u : 3u;
        // Transition to the post-movie fade-in substate (4 US / 3 JP), which fades in cleanly and enters
        // the title screen (5 US / 4 JP); jumping directly to 5/4 leaves the logo fade-out black.
        const uint32_t subFadeToTitle = sfexa_region::kIsJP ? 3u : 4u;
        const uint32_t subTitle = sfexa_region::kIsJP ? 4u : 5u;
        if (next == subMovie)
        {
            SET_GPR_U32(ctx, 5, subFadeToTitle);
            s_skipMovieOnce = false;
            std::fprintf(stderr, "[boot] skip-intro=movie: skipping opening movie to title screen\n");
        }
        else if (next >= subTitle)
        {
            s_skipMovieOnce = false;
        }
    }
    s_titleSetSubstate(rdram, ctx, runtime);
}

void apply(PS2Runtime &runtime)
{
    runtime.registerFunction(sfexa_region::addr(0x1003B0u), dmaReset);
    runtime.registerFunction(sfexa_region::addr(0x1A1E30u), vu0Reset);
    runtime.registerFunction(sfexa_region::addr(0x12E920u), graphicsInit);
    runtime.registerFunction(kFailResume, graphicsInit);
    for (const Step &s : kSteps)
        runtime.registerFunction(s.callPc + 8u, graphicsInit);
    constexpr uint32_t titleInitAddr = sfexa_region::addr(0x2C2CD0u);
    constexpr uint32_t titleSetSubstateAddr = sfexa_region::addr(0x2C12B0u);
    s_titleInit = runtime.lookupFunction(titleInitAddr);
    s_titleSetSubstate = runtime.lookupFunction(titleSetSubstateAddr);
    if (s_titleInit && s_titleSetSubstate)
    {
        runtime.registerFunction(kBootReturnPad, finishTitleInit);
        runtime.registerFunction(titleInitAddr, titleInitHook);
        runtime.registerFunction(titleSetSubstateAddr, titleSetSubstateHook);
    }
    std::fprintf(stderr, "[boot] DMA reset, VU0 / VIF0 reset, graphics init without hardware registers\n");
}
} // namespace SfexaBootHw

PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA boot init without hardware registers", sfexa_region::kElfName, 0x100008u, 0u,
                           &SfexaBootHw::apply)
