// The game's pad library answered on the EE side (native HLE: the controller API is served by the host).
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
#include "sfexa_region.h"
#include "runtime/ps2_pad_sdl.h"
#include <cstdio>
#include <cstdlib>
#include <cstring>
namespace SfexaPadHle
{
    constexpr uint32_t kStateCallsBeforeStable = 8u; // as measured on the IRX path
    uint32_t stateCallsLeft = 0u;
    bool rumbleSmall = false;
    uint8_t rumbleLarge = 0u;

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

    // 0x11C630 sceVibGetProfile(socket, buf): DualShock 2 exposes both small (bit 0) and large (bit 1) motors.
    void vibGetProfile(uint8_t *rdram, R5900Context *ctx, PS2Runtime *)
    {
        const uint32_t buf = GPR_U32(ctx, 5);
        if (GPR_U32(ctx, 4) != 0u || buf == 0u)
        {
            finish(ctx, 0u);
            return;
        }
        rdram[buf & PS2_RAM_MASK] = 0x03u;
        finish(ctx, 1u);
    }

    // 0x11C6B0 sceVibSetActParam(socket, mode, maskPtr, count, dataPtr): decode packed DualShock 2 actuator bits
    // written by 0x1AD590 and forward to SDL3 gamepad rumble.
    void vibSetActParam(uint8_t *rdram, R5900Context *ctx, PS2Runtime *)
    {
        const uint32_t maskAddr = GPR_U32(ctx, 6);
        const uint32_t dataAddr = GPR_U32(ctx, 8);
        if (GPR_U32(ctx, 4) != 0u || maskAddr == 0u || dataAddr == 0u)
        {
            finish(ctx, 0u);
            return;
        }
        const uint8_t mask = rdram[maskAddr & PS2_RAM_MASK];
        const uint8_t d0 = rdram[dataAddr & PS2_RAM_MASK];
        const uint8_t d1 = rdram[(dataAddr + 1u) & PS2_RAM_MASK];
        const bool hasSmall = (mask & 0x01u) != 0u;
        const bool hasLarge = (mask & 0x02u) != 0u;
        if (hasSmall && hasLarge)
        {
            rumbleSmall = (d0 & 0x01u) != 0u;
            rumbleLarge = static_cast<uint8_t>((d0 >> 1) | ((d1 & 0x01u) << 7));
        }
        else if (hasLarge)
        {
            rumbleLarge = d0;
        }
        else if (hasSmall)
        {
            rumbleSmall = (d0 & 0x01u) != 0u;
        }
        if (hasSmall || hasLarge)
        {
            static unsigned logged = 0;
            if (logged < 8u && (rumbleSmall || rumbleLarge != 0u))
            {
                ++logged;
                std::fprintf(stderr, "[sfexa:vib] mask=%02x d0=%02x d1=%02x -> small=%d large=%u\n",
                             mask, d0, d1, rumbleSmall ? 1 : 0, unsigned(rumbleLarge));
            }
        }
        ps2_sdl_pad::setRumble(0, rumbleSmall, rumbleLarge);
        finish(ctx, 1u);
    }

    void apply(PS2Runtime &runtime)
    {
        const char *value = std::getenv("PS2X_PAD_HLE");
        if (value && value[0] == '0')
        {
            std::fprintf(stderr, "[sfexa] pad: IRX path (PS2X_PAD_HLE=0)\n");
            return;
        }
        runtime.registerFunction(sfexa_region::addr(0x11AB80u), dbcInit);
        runtime.registerFunction(sfexa_region::addr(0x11BD78u), pad2Init);
        runtime.registerFunction(sfexa_region::addr(0x11BE20u), pad2CreateSocket);
        runtime.registerFunction(sfexa_region::addr(0x11C128u), pad2GetState);
        runtime.registerFunction(sfexa_region::addr(0x11BF80u), pad2Read);
        runtime.registerFunction(sfexa_region::addr(0x11C630u), vibGetProfile);
        runtime.registerFunction(sfexa_region::addr(0x11C6B0u), vibSetActParam);
        runtime.setHostServedIopModules({"sio2man", "sio2d", "Dbc_Manager", "ds1o_d", "mcman", "mcserv"});
        std::fprintf(stderr, "[sfexa] pad: host pad library + rumble, pad and memory card IRX not loaded\n");
    }
}
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA host pad library", sfexa_region::kElfName, 0x100008u, 0u, &SfexaPadHle::apply)
