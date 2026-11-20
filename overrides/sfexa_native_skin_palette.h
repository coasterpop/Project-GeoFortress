#pragma once

#include "sfexa_native_rigid_draw.h"

namespace SfexaNative
{
using SkinMatrix = std::array<Float4, 4>;
constexpr size_t kSkinPaletteSlots = 28;

struct SkinPalette
{
    std::array<SkinMatrix, kSkinPaletteSlots> matrices{};
    uint32_t presentSlots = 0;
};

// At 0x191458, s0 holds the compiled part and s4 the live bone table.
// 0x191390 sends each non-FF part slot to the same slot in the draw palette.
inline std::optional<SkinPalette> readSkinPalette(std::span<const uint8_t> ram,
                                                  uint32_t partAddress, uint32_t boneTableAddress)
{
    const auto slots = Detail::guestBytes(ram, partAddress, kSkinPaletteSlots);
    if (slots.empty() || !boneTableAddress || boneTableAddress >= ram.size())
        return std::nullopt;
    const auto bones = ram.subspan(boneTableAddress);
    SkinPalette palette;
    for (size_t slot = 0; slot < slots.size(); ++slot)
    {
        const uint8_t bone = slots[slot];
        if (bone == 0xFF)
            continue;
        const size_t offset = size_t(bone) * sizeof(SkinMatrix);
        if (offset + sizeof(SkinMatrix) > bones.size())
            return std::nullopt;
        palette.matrices[slot] = Detail::read<SkinMatrix>(bones, offset);
        palette.presentSlots |= 1u << slot;
    }
    if (!palette.presentSlots)
        return std::nullopt;
    return palette;
}
}
