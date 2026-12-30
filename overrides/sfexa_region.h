#pragma once
#include <cstdint>
#include <cstring>

namespace sfexa_region
{
    // Maps a US (SLUS_215.67) EE virtual address to the verified JP (SLPM_666.46) equivalent
    // when isJp is true, or returns usAddr unchanged when isJp is false.
    // Verified directly against generated/register_functions.cpp vs generated_jp/register_functions.cpp
    // across all 11,337 functions, all 205 VU1 microprograms, and all data/BSS globals.
    inline constexpr uint32_t addrFor(uint32_t usAddr, bool isJp)
    {
        if (!isJp) return usAddr;
        if (usAddr < 0x002C1890u) return usAddr;               // SDK, CRI, core engine + 0x2C1520/0x2C1530 (delta = 0)
        if (usAddr < 0x002C23F0u) return usAddr - 0x00000140u; // transition 1: 0x2C1890..0x2C23A0 (delta = -0x140)
        if (usAddr < 0x002C2FF0u) return usAddr - 0x00000190u; // transition 2: 0x2C23F0..0x2C2EC0 incl. TitleManager::init 0x2C2CD0->0x2C2B40 (delta = -0x190)
        if (usAddr < 0x002C3220u) return usAddr - 0x000001A0u; // transition 3: 0x2C2FF0..0x2C3100 (delta = -0x1A0)
        if (usAddr < 0x00340460u) return usAddr - 0x000001B0u; // main game logic: 0x2C3220..0x34045F (delta = -0x1B0)
        if (usAddr < 0x00357F00u) return usAddr - 0x000003B0u; // upper game logic (delta = -0x3B0)
        if (usAddr < 0x0043C000u) return usAddr - 0x00000380u; // VU1 microprograms & .rodata (delta = -0x380)
        if (usAddr < 0x004E0000u) return usAddr - 0x00000100u; // .data, .sdata, $gp, .sbss, .bss (delta = -0x100)
        return usAddr;
    }

#ifdef SFEXA_REGION_JP
    inline constexpr bool kIsJP = true;
    inline constexpr const char *kSerial = "SLPM-66646";
    inline constexpr const char *kElfName = "SLPM_666.46";
    inline constexpr const char *kSavePrefix = "BISLPM-66646";
#else
    inline constexpr bool kIsJP = false;
    inline constexpr const char *kSerial = "SLUS-21567";
    inline constexpr const char *kElfName = "SLUS_215.67";
    inline constexpr const char *kSavePrefix = "BASLUS-21567";
#endif

    inline constexpr uint32_t addr(uint32_t usAddr) { return addrFor(usAddr, kIsJP); }

    // In FUN_001bd590 (0x1BD590 US/JP), when 0x495B80/0x495B84 (US) or 0x495A80/0x495A84 (JP)
    // hold an inactive stage slot such as 0/0 (e.g., returning to Geo-Fortress HQ from a dungeon
    // or hub event), label_1bd604 loads the 35/0 (Geo-Fortress Main Hall) archive pair
    // (US: 1543, 1544 at 0x3D0620; JP: 1542, 1543 at 0x3D02A0) into *0x495B88 / *0x495A88
    // while leaving raw mapId/areaId == 0/0. Resolve strictly by verifying the live archive IDs
    // in RDRAM so Title Screen / Movie / Menus stay 0/0.
    inline void resolveFallbackGeoHallMapArea(const uint8_t *rdram, int32_t &mapId, int32_t &areaId) noexcept
    {
        if (!rdram || (mapId != 0 || areaId != 0))
            return;
        constexpr uint32_t kRamSize = 0x02000000u;
        constexpr uint32_t kStageArchMgrPtrAddr = addr(0x00495B88u) & 0x1FFFFFFFu;
        if (kStageArchMgrPtrAddr + 4u > kRamSize)
            return;
        uint32_t mgrRaw = 0u;
        std::memcpy(&mgrRaw, rdram + kStageArchMgrPtrAddr, 4u);
        const uint32_t mgr = mgrRaw & 0x1FFFFFFFu;
        if (mgr < 0x00100000u || mgr + 8u > kRamSize)
            return;
        int32_t cnt = 0;
        uint32_t arrRaw = 0u;
        std::memcpy(&cnt, rdram + mgr, 4u);
        std::memcpy(&arrRaw, rdram + mgr + 4u, 4u);
        const uint32_t arr = arrRaw & 0x1FFFFFFFu;
        if (cnt < 2 || arr < 0x00100000u || arr + 0x28u > kRamSize)
            return;
        int32_t arch0 = -1;
        int32_t arch1 = -1;
        std::memcpy(&arch0, rdram + arr + 0x04u, 4u);
        std::memcpy(&arch1, rdram + arr + 0x24u, 4u);
        constexpr int32_t kGeoHallArch0 = kIsJP ? 1542 : 1543;
        constexpr int32_t kGeoHallArch1 = kIsJP ? 1543 : 1544;
        if (arch0 == kGeoHallArch0 && arch1 == kGeoHallArch1)
        {
            mapId = 35;
            areaId = 0;
        }
    }
}
