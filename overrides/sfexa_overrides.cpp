// Project GeoFortress - game overrides for Shining Force EXA (USA, SLUS-215.67).
//
// Applied automatically by ps2xRuntime when the loaded ELF is SLUS_215.67 with
// entry point 0x100008 (see PS2_REGISTER_GAME_OVERRIDE at the bottom).
// Every address here is valid ONLY for this exact build.

#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "ps2_syscalls.h"
#include "game_overrides.h"

#include <algorithm>
#include <cstdint>
#include <cstring>
#include <iostream>
#include <vector>

namespace
{
    // ---------------------------------------------------------------------
    // 0x0010AF70  _sceSifLoadModuleBuffer(void *iopAddr, int argLen, const char *args, int *modRes)
    //
    // The game (FUN_001a1b90) DMAs every IRX from MODULES.BIN into IOP RAM with
    // sceSifSetDma and then asks the IOP to load it from that IOP address, exactly
    // as the Sony SDK intends. ps2xRuntime's sceSifLoadModuleBuffer HLE, however,
    // reads the ELF from *EE* memory at that address (0x120000 = game code), finds
    // no ELF header and silently fails, so no IRX ever starts and the game waits
    // forever for the SNDF ("SNDF"/"SFSV") RPC servers in FUN_0018cf30.
    //
    // Fix: if the address holds an ELF in IOP RAM, stage the image in a scratch
    // EE area, call the stock runtime loader on it, then restore the scratch area.
    // ---------------------------------------------------------------------
    constexpr uint32_t kLoadModuleBufferAddr = 0x0010AF70u;
    constexpr uint32_t kIopRamSize = 0x00200000u;      // 2 MB
    constexpr uint32_t kMaxIrxImage = 0x00040000u;     // largest SFEXA IRX is ~102 KB
    constexpr uint32_t kStageEeAddr = 0x01E00000u;     // 30 MB, far from stack/heap at boot

    inline void setGpr32(R5900Context *ctx, int reg, uint32_t value)
    {
        ctx->r[reg] = _mm_set_epi64x(0, static_cast<int64_t>(static_cast<int32_t>(value)));
    }

    inline uint8_t *eePtr(uint8_t *rdram, uint32_t addr)
    {
        return rdram + (addr & PS2_RAM_MASK);
    }

    void sfexaLoadModuleBuffer(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t ra = getRegU32(ctx, 31);
        const uint32_t iopAddr = getRegU32(ctx, 4);
        const uint32_t modResPtr = getRegU32(ctx, 7);

        uint8_t magic[4] = {};
        const uint32_t iopOff = iopAddr & (kIopRamSize - 1u);
        const bool elfInIop = runtime &&
                              runtime->readIopMemory(iopOff, magic, sizeof(magic)) &&
                              std::memcmp(magic, "\x7f" "ELF", 4) == 0;

        if (!elfInIop)
        {
            // Not an IOP-resident image: keep the stock behaviour.
            ps2_syscalls::sceSifLoadModuleBuffer(rdram, ctx, runtime);
        }
        else
        {
            const uint32_t size = std::min<uint32_t>(kMaxIrxImage, kIopRamSize - iopOff);
            std::vector<uint8_t> image(size);
            runtime->readIopMemory(iopOff, image.data(), image.size());

            uint8_t *stage = eePtr(rdram, kStageEeAddr);
            std::vector<uint8_t> saved(stage, stage + size);
            std::memcpy(stage, image.data(), size);

            setGpr32(ctx, 4, kStageEeAddr);
            ps2_syscalls::sceSifLoadModuleBuffer(rdram, ctx, runtime);

            std::memcpy(stage, saved.data(), size);
        }

        const int32_t moduleId = static_cast<int32_t>(getRegU32(ctx, 2));
        if (modResPtr != 0u)
        {
            // Module start result: 0 = resident (RESIDENT_END) on success.
            const int32_t startResult = (moduleId > 0) ? 0 : -1;
            std::memcpy(eePtr(rdram, modResPtr), &startResult, sizeof(startResult));
        }

        static uint32_t logCount = 0;
        if (logCount++ < 64u)
        {
            std::cout << "[sfexa:LoadModuleBuffer] iop=0x" << std::hex << iopAddr
                      << (elfInIop ? " (IOP RAM)" : " (EE)")
                      << " id=" << std::dec << moduleId << std::endl;
        }

        ctx->pc = ra;
    }

    void applySfexaOverrides(PS2Runtime &runtime)
    {
        runtime.registerFunction(kLoadModuleBufferAddr, &sfexaLoadModuleBuffer);
        std::cout << "[sfexa] overrides applied: LoadModuleBuffer@0x10AF70 (IOP RAM images)" << std::endl;
    }
}

PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA (SLUS-21567)", "SLUS_215.67", 0x00100008u, 0u, &applySfexaOverrides)
