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
    const int offset = farOffset(record, returnAddress);
    if (offset < 0)
        return false;
    constexpr uint32_t fixedS = 0x3F260000u; // 83 / 128
    std::memcpy(record + offset, &fixedS, sizeof(fixedS));
    return true;
}
}
