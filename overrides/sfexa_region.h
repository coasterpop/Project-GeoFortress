#pragma once
#include <cstdint>

namespace sfexa_region
{
#ifdef SFEXA_REGION_JP
    inline constexpr bool kIsJP = true;
    inline constexpr const char *kSerial = "SLPM-66646";
    inline constexpr const char *kElfName = "SLPM_666.46";
    inline constexpr const char *kSavePrefix = "BISLPM-66646";

    // Maps a US (SLUS_215.67) EE virtual address to the verified JP (SLPM_666.46) equivalent.
    // Verified across all matched functions, all 205 VU1 microprograms, and all data globals.
    inline constexpr uint32_t addr(uint32_t usAddr)
    {
        if (usAddr < 0x002C1520u) return usAddr;               // SDK, CRI, core engine (delta = 0)
        if (usAddr < 0x002C23B0u) return usAddr - 0x00000140u; // transition 1 (delta = -0x140)
        if (usAddr < 0x002C2A20u) return usAddr - 0x00000190u; // transition 2 (delta = -0x190)
        if (usAddr < 0x00340460u) return usAddr - 0x000001B0u; // main game logic (delta = -0x1B0)
        if (usAddr < 0x00357F00u) return usAddr - 0x000003B0u; // upper game logic (delta = -0x3B0)
        if (usAddr < 0x0043C000u) return usAddr - 0x00000380u; // VU1 microprograms & .rodata (delta = -0x380)
        if (usAddr < 0x004E0000u) return usAddr - 0x00000100u; // .data, .sdata, $gp, .sbss, .bss (delta = -0x100)
        return usAddr;
    }
#else
    inline constexpr bool kIsJP = false;
    inline constexpr const char *kSerial = "SLUS-21567";
    inline constexpr const char *kElfName = "SLUS_215.67";
    inline constexpr const char *kSavePrefix = "BASLUS-21567";

    inline constexpr uint32_t addr(uint32_t usAddr) { return usAddr; }
#endif
}
