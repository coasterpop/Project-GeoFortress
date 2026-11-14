// Game bug fix: dark vertical line on the dialog box top border next to the speech tail.
// 0x1DDEA0 draws the dialog frame (corners, edges, body) and, for a tail on the left (a5 = 1, mirrored) or on the
// right (a5 = 2), one 48 x 47.5 sprite through 0x1A8780 with S from 36/128 to 84/128 of the frame atlas.
// The tail art in that atlas is 47 texels wide (columns 36..82); column 83 is the opaque black of the
// unused atlas area. The sprite's last column in its own orientation (the left one when mirrored) samples
// column 83 and draws a black line over the border rows. Also on other emulators: it is the game's UV.
// Fix: the tail sprite samples S 36/128 .. 83/128, the whole art over the same 48 pixels (one art column
// drawn twice, at point sampling), the geometry and the neighbouring border sprites unchanged.
// PS2X_DIALOG_TAIL_FIX=0 turns it off.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include <cstdio>
#include <cstdlib>

namespace SfexaDialogTail
{
    constexpr uint32_t kSprite = 0x1A8780u;                       // a0 = sprite: S0 +0, T0 +4, S1 +0x30, T1 +0x34
    constexpr uint32_t kFrameDraw = 0x1DDEA0u, kFrameDrawEnd = 0x1DE7B0u; // next function at 0x1DE7B0
    constexpr uint32_t kTailNear = 0x3E900000u;  // 0.28125 = 36 / 128
    constexpr uint32_t kTailFar = 0x3F280000u;   // 0.65625 = 84 / 128, one column past the art
    constexpr uint32_t kTailFixed = 0x3F260000u; // 0.6484375 = 83 / 128
    constexpr uint32_t kTailTop = 0x3C000000u;   // 0.0078125 = 1 / 128
    constexpr uint32_t kTailBottom = 0x3EC20000u; // 0.37890625 = 48.5 / 128

    PS2Runtime::RecompiledFunction s_sprite = nullptr;
    uint32_t s_fixed = 0u;

    void sprite(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t ra = GPR_U32(ctx, 31);
        if (ra >= kFrameDraw && ra < kFrameDrawEnd)
        {
            const uint32_t a0 = GPR_U32(ctx, 4);
            const uint32_t s0 = FAST_READ32(a0), s1 = FAST_READ32(a0 + 0x30u);
            if (FAST_READ32(a0 + 4u) == kTailTop && FAST_READ32(a0 + 0x34u) == kTailBottom &&
                ((s0 == kTailFar && s1 == kTailNear) || (s0 == kTailNear && s1 == kTailFar)))
            {
                FAST_WRITE32(s0 == kTailFar ? a0 : a0 + 0x30u, kTailFixed);
                if (s_fixed++ == 0u)
                    std::fprintf(stderr, "[sfexa:dialog-tail] tail sprite S %s, last art column 83%c",
                                 s0 == kTailFar ? "83..36 (mirrored)" : "36..83", 10);
            }
        }
        s_sprite(rdram, ctx, runtime);
    }

    void apply(PS2Runtime &runtime)
    {
        if (const char *v = std::getenv("PS2X_DIALOG_TAIL_FIX"); v && v[0] == '0')
            return;
        s_sprite = runtime.lookupFunction(kSprite);
        if (!s_sprite)
        {
            std::fprintf(stderr, "[sfexa:dialog-tail] no function at %08x, not hooked%c", kSprite, 10);
            return;
        }
        runtime.registerFunction(kSprite, &sprite);
    }
}
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA dialog tail UV", "SLUS_215.67", 0x100008u, 0u, &SfexaDialogTail::apply)
