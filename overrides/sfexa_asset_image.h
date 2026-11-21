#pragma once

// The game's stored image assets (SLUS_215.67): how its image / palette records hold their pixels, converted once
// into plain rows when the engine loads (uploads) a record. The renderer and the draw builder only see the plain
// rows: RGBA8 texels, palette entries in index order, one byte per palette index.
//
// Stored forms:
//  - format codes of the records (+0x10 own format, +0x13 stored format): 32-bit RGBA (alpha 0x80 = opaque),
//    24-bit RGB, 16-bit 5:5:5:1, 8-bit and 4-bit palette indices;
//  - index images the game's tools stored as 32-bit pixels: their indices are interleaved in a fixed block order
//    (unpackIndices restores the rows);
//  - 256-entry palettes stored as 16 x 16 pixels with index bits 3 and 4 swapped; 16-entry palettes as 8 x 2.

#include <algorithm>
#include <cstdint>
#include <cstring>
#include <vector>

namespace SfexaAsset
{
enum class Texel : uint8_t
{
    None,
    Rgba32,     // R, G, B, A bytes (alpha 0x80 = opaque)
    Rgb24,      // R, G, B bytes (no alpha)
    Rgba16,     // 5:5:5 colour, bit 15 = opaque
    Index8,     // palette indices, one byte each
    Index8High, // palette indices: the top byte of 32-bit pixels
    Index4,     // palette indices, one nibble each
};
// A record's format code.
inline Texel texelOf(uint32_t code)
{
    switch (code)
    {
    case 0x00: return Texel::Rgba32;
    case 0x01: return Texel::Rgb24;
    case 0x02: case 0x0A: return Texel::Rgba16;
    case 0x13: return Texel::Index8;
    case 0x1B: return Texel::Index8High;
    // T4HL/T4HH select a nibble in GS VRAM. Their native uploads carry the same
    // packed 4-bit index stream as T4, and the Engine decodes the upload directly.
    case 0x14: case 0x24: case 0x2C: return Texel::Index4;
    default: return Texel::None;
    }
}
inline uint32_t bitsPerPixel(Texel t)
{
    switch (t)
    {
    case Texel::Rgba32: return 32;
    case Texel::Rgb24: return 24;
    case Texel::Rgba16: return 16;
    case Texel::Index8: case Texel::Index8High: return 8;
    case Texel::Index4: return 4;
    default: return 0;
    }
}
inline bool indexed(Texel t) { return t == Texel::Index8 || t == Texel::Index8High || t == Texel::Index4; }
// A stored alpha (0x80 = opaque, up to 0xFF) as an RGBA8 alpha (255 = opaque).
inline uint32_t unormAlpha(uint32_t a) { return a >= 0x80u ? 255u : (a * 255u + 64u) / 128u; }

// A stored colour as RGBA8; `over`: the stored alpha is above opaque.
inline uint32_t colorOf(Texel format, const uint8_t *p, bool &over)
{
    over = false;
    if (format == Texel::Rgba32)
    {
        uint32_t v;
        std::memcpy(&v, p, 4);
        over = (v >> 24) > 0x80u;
        return (v & 0xFFFFFFu) | unormAlpha(v >> 24) << 24;
    }
    if (format == Texel::Rgb24)
        return uint32_t(p[0]) | uint32_t(p[1]) << 8 | uint32_t(p[2]) << 16;
    uint16_t h;
    std::memcpy(&h, p, 2);
    const uint32_t r = (h & 31u) << 3, g = ((h >> 5) & 31u) << 3, b = ((h >> 10) & 31u) << 3;
    return r | g << 8 | b << 16 | ((h & 0x8000u) ? 0xFF000000u : 0u);
}

// Where palette entry `i` is stored in a palette `width` pixels wide.
inline uint32_t paletteEntryAt(uint32_t i, uint32_t width, bool index4)
{
    if (index4)
        return (i / 8u) * width + (i % 8u);
    if (width == 8)
        return i;
    return (i & 0xE7u) | ((i & 8u) << 1) | ((i & 16u) >> 1);
}

// Index images stored as 32-bit pixels: the stored pixels' block order.
namespace Packed
{
    inline uint32_t block(uint32_t bx, uint32_t by)
    {
        return (bx & 1u) | (by & 1u) << 1 | ((bx >> 1) & 1u) << 2 | ((by >> 1) & 1u) << 3 | (bx >> 2) << 4;
    }
    inline uint32_t block4(uint32_t bx, uint32_t by)
    {
        return (by & 1u) | (bx & 1u) << 1 | ((by >> 1) & 1u) << 2 | ((bx >> 1) & 1u) << 3 | (by >> 2) << 4;
    }
    // Byte of 8-bit index (x, y) / nibble of 4-bit index (x, y) in the stored stream of an image `units` x 64
    // indices wide.
    inline uint32_t offset8(uint32_t units, uint32_t x, uint32_t y)
    {
        const uint32_t ppr = std::max(units >> 1, 1u), page = (y >> 6) * ppr + (x >> 7);
        const uint32_t lx = x & 15u, ly = y & 15u, c = ly >> 2, r = ly & 3u;
        const uint32_t byte = c * 64u + 4u * (lx & 1u) + 16u * ((lx >> 1) & 1u) + 32u * (((lx >> 2) & 1u) ^ ((r >> 1) & 1u) ^ (c & 1u)) +
                              2u * ((lx >> 3) & 1u) + 8u * (r & 1u) + ((r >> 1) & 1u);
        return (page << 13) + block((x >> 4) & 7u, (y >> 4) & 3u) * 256u + byte;
    }
    inline uint32_t offset4(uint32_t units, uint32_t x, uint32_t y)
    {
        const uint32_t ppr = std::max(units >> 1, 1u), page = (y >> 7) * ppr + (x >> 7);
        const uint32_t lx = x & 31u, ly = y & 15u, c = ly >> 2, r = ly & 3u;
        const uint32_t nib = c * 128u + 8u * (lx & 1u) + 32u * ((lx >> 1) & 1u) + 64u * (((lx >> 2) & 1u) ^ ((r >> 1) & 1u) ^ (c & 1u)) +
                             2u * ((lx >> 3) & 3u) + 16u * (r & 1u) + ((r >> 1) & 1u);
        return (page << 14) + block4((x >> 5) & 3u, (y >> 4) & 7u) * 512u + nib;
    }
    inline uint32_t offset32(uint32_t units, uint32_t x, uint32_t y)
    {
        const uint32_t word = (x & 1u) | (y & 1u) << 1 | ((x >> 1) & 3u) << 2 | ((y >> 1) & 3u) << 4;
        return (((y >> 5) * units + (x >> 6)) << 13) + block((x >> 3) & 7u, (y >> 3) & 3u) * 256u + word * 4u;
    }
    // The stored 32-bit pixel (and its byte) holding stream byte `a` of an image `units` x 64 pixels wide.
    struct At
    {
        uint32_t x, y, byte;
    };
    inline At pixelAt(uint32_t units, uint32_t a)
    {
        struct Inverse
        {
            uint8_t bx[32], by[32], wx[64], wy[64];
        };
        static const Inverse inv = [] {
            Inverse v{};
            for (uint32_t by = 0; by < 4; ++by)
                for (uint32_t bx = 0; bx < 8; ++bx)
                    v.bx[block(bx, by)] = uint8_t(bx), v.by[block(bx, by)] = uint8_t(by);
            for (uint32_t y = 0; y < 8; ++y)
                for (uint32_t x = 0; x < 8; ++x)
                {
                    const uint32_t w = (x & 1u) | (y & 1u) << 1 | ((x >> 1) & 3u) << 2 | ((y >> 1) & 3u) << 4;
                    v.wx[w] = uint8_t(x), v.wy[w] = uint8_t(y);
                }
            return v;
        }();
        const uint32_t page = a >> 13, blk = (a >> 8) & 31u, word = (a >> 2) & 63u;
        units = std::max(units, 1u);
        return {(page % units) * 64u + inv.bx[blk] * 8u + inv.wx[word], (page / units) * 32u + inv.by[blk] * 8u + inv.wy[word], a & 3u};
    }
}

// The stored size of an index image of `format`, `width` x `height`, kept as 32-bit pixels.
inline void packedSize(Texel format, uint32_t width, uint32_t height, uint32_t &pw, uint32_t &ph)
{
    pw = std::max(1u, width / 2u), ph = std::max(1u, height / (format == Texel::Index4 ? 4u : 2u));
}
// The rows of an index image (`format`, `width` x `height`) stored as 32-bit pixels: one byte per index.
inline bool unpackIndices(const uint8_t *stored, size_t storedBytes, Texel format, uint32_t width, uint32_t height,
                          std::vector<uint8_t> &out)
{
    if (!indexed(format))
        return false;
    uint32_t pw, ph;
    packedSize(format, width, height, pw, ph);
    if (storedBytes < size_t(pw) * ph * 4u)
        return false;
    // The image's row units (64 indices; 8 / 4-bit images take an even number) and the stored pixels'.
    uint32_t units = std::max(1u, (width + 63u) / 64u);
    if (format != Texel::Index8High)
        units += units & 1u;
    const uint32_t storedUnits = std::max(1u, (pw + 63u) / 64u);
    auto byteAt = [&](uint32_t a) -> uint32_t {
        const Packed::At at = Packed::pixelAt(storedUnits, a);
        return at.x < pw && at.y < ph ? stored[(size_t(at.y) * pw + at.x) * 4u + at.byte] : 0u;
    };
    out.resize(size_t(width) * height);
    for (uint32_t y = 0; y < height; ++y)
        for (uint32_t x = 0; x < width; ++x)
        {
            uint32_t index;
            if (format == Texel::Index4)
            {
                const uint32_t nib = Packed::offset4(units, x, y);
                index = (byteAt(nib >> 1) >> ((nib & 1u) * 4u)) & 15u;
            }
            else if (format == Texel::Index8High)
                index = byteAt(Packed::offset32(units, x, y) + 3u);
            else
                index = byteAt(Packed::offset8(units, x, y));
            out[size_t(y) * width + x] = uint8_t(index);
        }
    return true;
}
}
