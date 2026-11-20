#pragma once

#include "sfexa_native_mesh.h"
#include "runtime/gs/ps2_gs_psmct32.h"
#include "runtime/gs/ps2_gs_psmt4.h"
#include "runtime/gs/ps2_gs_psmt8.h"

namespace SfexaNative
{
struct NativeTexture
{
    uint32_t width;
    uint32_t height;
    std::vector<uint8_t> rgba;
};

// Resolved texture entry returned by 0x1AA9A0. Decode source pixels before
// the engine writes them to GS local memory.
inline std::optional<NativeTexture> decodeNativeTexture(std::span<const uint8_t> ram, uint32_t entryAddress)
{
    using Detail::guestBytes;
    using Detail::read;
    const auto entry = guestBytes(ram, entryAddress, 0x28);
    if (entry.empty())
        return std::nullopt;
    const auto tex0 = read<uint64_t>(entry, 8);
    const auto image = guestBytes(ram, read<uint32_t>(entry, 0x20), 0x20);
    if (image.empty())
        return std::nullopt;
    const auto psm = image[0x10];
    const unsigned widthShift = image[0x12] >> 4;
    const unsigned heightShift = image[0x12] & 15u;
    const auto uploadPsm = image[0x13];
    const bool convertedUpload = uploadPsm == 0 && (psm == 0x13 || psm == 0x14);
    if ((psm != uploadPsm && !convertedUpload) || psm != ((tex0 >> 20) & 63u) ||
        widthShift != ((tex0 >> 26) & 15u) || heightShift != ((tex0 >> 30) & 15u) ||
        widthShift > 10 || heightShift > 10)
        return std::nullopt;

    NativeTexture output{1u << widthShift, 1u << heightShift, {}};
    const size_t pixels = size_t(output.width) * output.height;
    const auto address = read<uint32_t>(image, 0x18);
    if (psm == 0) // PSMCT32
    {
        auto source = guestBytes(ram, address, pixels * 4);
        if (source.empty())
            return std::nullopt;
        output.rgba.assign(source.begin(), source.end());
        return output;
    }

    const bool index4 = psm == 0x14 || psm == 0x24 || psm == 0x2C;
    if (!index4 && psm != 0x13 && psm != 0x1B)
        return std::nullopt;
    // CSM1 with CT32 palette data and CSA zero.
    if (((tex0 >> 51) & 0x3FFu) != 0)
        return std::nullopt;
    const auto palette = guestBytes(ram, read<uint32_t>(entry, 0x24), 0x20);
    if (palette.empty() || palette[0x10] != 0 ||
        (read<uint16_t>(palette, 0x12) < 0x11) != index4)
        return std::nullopt;
    const auto colors = guestBytes(ram, read<uint32_t>(palette, 0x18), (index4 ? 16 : 256) * 4);
    const auto indices = guestBytes(ram, address, index4 ? (pixels + 1) / 2 : pixels);
    if (colors.empty() || indices.empty())
        return std::nullopt;

    std::vector<uint8_t> unpacked;
    if (convertedUpload)
    {
        const uint32_t uploadWidth = output.width / 2;
        const uint32_t uploadHeight = output.height / (index4 ? 4 : 2);
        if (!uploadWidth || !uploadHeight || size_t(uploadWidth) * uploadHeight * 4 != indices.size())
            return std::nullopt;
        const uint32_t uploadBufferWidth = (uploadWidth + 63) / 64;
        const auto textureBufferWidth = static_cast<uint32_t>((tex0 >> 14) & 63u);
        // Resolve the two layouts in a local scratch image, with block zero
        // as the common origin for the asset. No renderer VRAM is accessed.
        std::vector<uint8_t> tiled(size_t(uploadBufferWidth) * ((uploadHeight + 31) / 32) * 8192);
        for (uint32_t y = 0; y < uploadHeight; ++y)
            for (uint32_t x = 0; x < uploadWidth; ++x)
            {
                const auto dst = GSPSMCT32::addrPSMCT32(0, uploadBufferWidth, x, y);
                std::memcpy(tiled.data() + dst, indices.data() + (size_t(y) * uploadWidth + x) * 4, 4);
            }
        unpacked.resize(pixels);
        for (uint32_t y = 0; y < output.height; ++y)
            for (uint32_t x = 0; x < output.width; ++x)
            {
                const auto lane = index4 ? GSPSMT4::addrPSMT4(0, textureBufferWidth, x, y)
                                         : GSPSMT8::addrPSMT8(0, textureBufferWidth, x, y);
                const auto byte = index4 ? lane / 2 : lane;
                if (byte >= tiled.size())
                    return std::nullopt;
                unpacked[size_t(y) * output.width + x] =
                    index4 ? (tiled[byte] >> ((lane & 1) * 4)) & 15u : tiled[byte];
            }
    }

    output.rgba.resize(pixels * 4);
    for (size_t i = 0; i < pixels; ++i)
    {
        const unsigned index = convertedUpload ? unpacked[i]
            : index4 ? (indices[i / 2] >> ((i & 1) * 4)) & 15u : indices[i];
        // The 16-entry palette is uploaded as 8x2, already in index order.
        const unsigned entryIndex = index4 ? index : (index & 0xE7u) | ((index & 8u) << 1) | ((index & 16u) >> 1);
        std::memcpy(output.rgba.data() + i * 4, colors.data() + entryIndex * 4, 4);
    }
    return output;
}
}
