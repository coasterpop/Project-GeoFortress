// The game's pad library answered on the EE side (N64Recomp style: the controller API is served by the host).
// The game code calls five entry points of libdbc / libpad2 and nothing else (notes/functions.md):
//   0x11AB80 sceDbcInit           -> 1
//   0x11BD78 scePad2Init          -> 1
//   0x11BE20 scePad2CreateSocket  -> socket 0
//   0x11C128 scePad2GetState      -> 0 for the first calls after the socket is made, then 1 (stable)
//   0x11BF80 scePad2Read(0, buf)  -> 6; buf = buttons (2 bytes, active low), right X, right Y, left X, left Y
// With them served here the pad and memory card IRX (sio2man, sio2d, Dbc_Manager, ds1o_d, mcman, mcserv) are not
// loaded at all, so the SIO2 bus emulation is never touched. The memory card API is already served on the EE side
// (runtime stubs). PS2X_PAD_HLE=0 restores the IRX path; a savestate made with the host library has no pad
// modules in it, so it only works with the host library on.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include <cstdio>
#include <cstdlib>
#include <cstring>
namespace SfexaPadHle
{
    constexpr uint32_t kStateCallsBeforeStable = 8u; // as measured on the IRX path
    uint32_t stateCallsLeft = 0u;

    void finish(R5900Context *ctx, uint32_t value)
    {
        SET_GPR_U32(ctx, 2, value);
        ctx->pc = GPR_U32(ctx, 31);
    }

    void dbcInit(uint8_t *, R5900Context *ctx, PS2Runtime *) { finish(ctx, 1u); }
    void pad2Init(uint8_t *, R5900Context *ctx, PS2Runtime *) { finish(ctx, 1u); }

    void pad2CreateSocket(uint8_t *, R5900Context *ctx, PS2Runtime *)
    {
        stateCallsLeft = kStateCallsBeforeStable;
        finish(ctx, 0u);
    }

    void pad2GetState(uint8_t *, R5900Context *ctx, PS2Runtime *)
    {
        if (stateCallsLeft != 0u)
        {
            --stateCallsLeft;
            finish(ctx, 0u);
            return;
        }
        finish(ctx, 1u);
    }

    void pad2Read(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t buffer = GPR_U32(ctx, 5);
        uint8_t status[32];
        if (GPR_U32(ctx, 4) != 0u || buffer == 0u || !runtime->padBackend().readState(0, 0, status, sizeof(status)))
        {
            finish(ctx, 0xFFFFFFFFu);
            return;
        }
        // libpad status block: bytes 2-3 buttons, 4-7 right X/Y, left X/Y - the six bytes libpad2 returns.
        std::memcpy(rdram + (buffer & PS2_RAM_MASK), status + 2, 6u);
        finish(ctx, 6u);
    }

    void apply(PS2Runtime &runtime)
    {
        const char *value = std::getenv("PS2X_PAD_HLE");
        if (value && value[0] == '0')
        {
            std::fprintf(stderr, "[sfexa] pad: IRX path (PS2X_PAD_HLE=0)\n");
            return;
        }
        runtime.registerFunction(0x11AB80u, dbcInit);
        runtime.registerFunction(0x11BD78u, pad2Init);
        runtime.registerFunction(0x11BE20u, pad2CreateSocket);
        runtime.registerFunction(0x11C128u, pad2GetState);
        runtime.registerFunction(0x11BF80u, pad2Read);
        runtime.setHostServedIopModules({"sio2man", "sio2d", "Dbc_Manager", "ds1o_d", "mcman", "mcserv"});
        std::fprintf(stderr, "[sfexa] pad: host pad library, pad and memory card IRX not loaded\n");
    }
}
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA host pad library", "SLUS_215.67", 0x100008u, 0u, &SfexaPadHle::apply)
