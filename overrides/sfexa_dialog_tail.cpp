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
#include "sfexa_region.h"
#include <cstdio>
#include "sfexa_dialog_tail.h"

namespace SfexaDialogTail
{
    constexpr uint32_t kSprite = 0x1A8780u;                       // a0 = sprite: S0 +0, T0 +4, S1 +0x30, T1 +0x34
    PS2Runtime::RecompiledFunction s_sprite = nullptr;
    uint32_t s_fixed = 0u;

    void sprite(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (ctx->pc != kSprite)
        {
            s_sprite(rdram, ctx, runtime);
            return;
        }
        const uint32_t record = GPR_U32(ctx, 4) & 0x1FFFFFFFu;
        if (record <= PS2_RAM_SIZE - 0x60u && fixRecord(rdram + record, GPR_U32(ctx, 31)) && s_fixed++ == 0u)
            std::fprintf(stderr, "[sfexa:dialog-tail] tail sprite S limited to 83/128, T limited to 48/128%c", 10);
        s_sprite(rdram, ctx, runtime);
    }

    void apply(PS2Runtime &runtime)
    {
        if (!enabled())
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
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA dialog tail UV", sfexa_region::kElfName, 0x100008u, 0u, &SfexaDialogTail::apply)
