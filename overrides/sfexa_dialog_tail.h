#pragma once

#include <cstdint>
#include <cstdlib>
#include <cstring>

namespace SfexaDialogTail
{
inline bool enabled()
{
    static const bool value = [] {
        const char *setting = std::getenv("PS2X_DIALOG_TAIL_FIX");
        return !setting || setting[0] != '0';
    }();
    return value;
}

inline int farOffset(const uint8_t *record, uint32_t returnAddress)
{
    if (returnAddress < 0x1DDEA0u || returnAddress >= 0x1DE7B0u || !enabled())
        return -1;
    const auto read = [record](unsigned offset) {
        uint32_t value;
        std::memcpy(&value, record + offset, sizeof(value));
        return value;
    };
    constexpr uint32_t nearS = 0x3E900000u; // 36 / 128
    constexpr uint32_t farS = 0x3F280000u;  // 84 / 128
    const uint32_t s0 = read(0), s1 = read(0x30);
    if (read(4) != 0x3C000000u || read(0x34) != 0x3EC20000u ||
        !((s0 == farS && s1 == nearS) || (s0 == nearS && s1 == farS)))
        return -1;
    return s0 == farS ? 0 : 0x30;
}

inline bool fixRecord(uint8_t *record, uint32_t returnAddress)
{
    if (returnAddress < 0x1DDEA0u || returnAddress >= 0x1DE7B0u || !enabled())
        return false;
    const auto read = [record](unsigned offset) {
        uint32_t value;
        std::memcpy(&value, record + offset, sizeof(value));
        return value;
    };
    // Top border sprites (spr0..spr3, 11 px tall): game passes T = 1..12.5/128 (dT/dy = 11.5/11),
    // which matches 1:1 on 1x but compresses rows 1..11 by ~0.44 px at upscaled resolutions.
    // Setting T = 1.01..12.01/128 gives exact dT/dy = 1.0 (matching the speech tail row-for-row at
    // every scale) while staying safely above integer texel boundaries for 1x point sampling.
    if (read(4) == 0x3C000000u && read(0x34) == 0x3DC80000u)
    {
        const float fixedTopT0 = 1.01f / 128.0f;
        const float fixedTopT1 = 12.01f / 128.0f;
        std::memcpy(record + 4, &fixedTopT0, sizeof(fixedTopT0));
        std::memcpy(record + 0x34, &fixedTopT1, sizeof(fixedTopT1));
        return true;
    }
    const int offset = farOffset(record, returnAddress);
    if (offset < 0)
        return false;
    // Keep S at 36..84/128 (dS/dx = 1.0 exact; col 84 & row 48 padding in the 128x128 frame atlas are
    // filled cleanly in engine_renderer.cpp on upload). Shift T by -0.49 texel (1..48.5 -> 0.51..48.01/128)
    // so every border row (37..47) aligns 1:1 with spr0..spr3 (rows 1..11) at both 1x and 8x.
    const float fixedT0 = 0.51f / 128.0f;
    const float fixedT1 = 48.01f / 128.0f;
    std::memcpy(record + 4, &fixedT0, sizeof(fixedT0));
    std::memcpy(record + 0x34, &fixedT1, sizeof(fixedT1));
    return true;
}
}
