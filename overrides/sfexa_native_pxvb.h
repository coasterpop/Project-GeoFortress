#pragma once
// Compiled mesh parts ("PXVB", built at model load by 0x19DD30) turned into vertex rows for the native
// vertex shader. A PXVB header holds a DMA reference (+0x10 address, +0x14 qwords) to the part's VIF
// stream: per batch an UNPACK of two header rows (vertex count, GIF tag), UNPACKs of the vertex rows,
// then MSCNT. The rows are exactly the ones the bound VU1 program reads, so one decode at load covers
// every program option (rigid/skinned, float or 4.12 rows, colour or normal). Nothing of this runs per
// frame and nothing goes to VIF1 or VU1.
//
// ROW/COL: the engine sets them once in 0x12EC20 (STROW AAAAAAAA BBBBBBBB 1.0 1.0, STCOL 66666666..).
// The masks in PXVB only take ROW z/w (1.0) for position w and UV q.

#include <array>
#include <cstdint>
#include <cstring>
#include <optional>
#include <span>
#include <vector>

namespace SfexaNative
{
using Row = std::array<uint32_t, 4>;

struct PxvbBatch
{
    uint32_t vertexCount = 0;
    uint64_t gifTag[2]{};       // header row 1: NLOOP/EOP/PRE/PRIM and REGS of the program's output
    uint32_t headerWord3 = 0;   // header row 0 .w (per-batch flags the programs read with ILWR.w)
    uint32_t rowsPerVertex = 0; // CL of the vertex UNPACKs
    Row header[2]{};            // the two header rows as the program reads them (count / flags, GIF tag)
    std::vector<Row> rows;      // rowsPerVertex rows per vertex, as the program sees them at batch + 2
};

struct PxvbPart
{
    std::vector<PxvbBatch> batches;
};

namespace Detail
{
inline constexpr Row kVifRow{0xAAAAAAAAu, 0xBBBBBBBBu, 0x3F800000u, 0x3F800000u};
inline constexpr Row kVifCol{0x66666666u, 0x77777777u, 0x88888888u, 0x99999999u};

inline uint32_t load32(std::span<const uint8_t> bytes, size_t offset)
{
    uint32_t v;
    std::memcpy(&v, bytes.data() + offset, 4);
    return v;
}

// One VIF stream as the engine builds it: STCYCL, STMASK, NOP, UNPACK, MSCNT. Anything else (STMOD
// modes, MPG, DIRECT, MSCAL) is not part of a PXVB and fails the decode.
inline std::optional<PxvbPart> decodeVifStream(std::span<const uint8_t> stream)
{
    PxvbPart part;
    std::vector<std::optional<Row>> memory(1024); // VU1 data, rows of the current batch only
    uint32_t cl = 4, wl = 4, mask = 0;
    uint32_t batchBase = UINT32_MAX;
    size_t p = 0;
    const auto finishBatch = [&]() -> bool
    {
        if (batchBase == UINT32_MAX || !memory[batchBase] || !memory[batchBase + 1])
            return false;
        PxvbBatch batch;
        const Row &h0 = *memory[batchBase];
        const Row &h1 = *memory[batchBase + 1];
        batch.vertexCount = h0[0] & 0xFFFFu;
        batch.headerWord3 = h0[3];
        batch.header[0] = h0;
        batch.header[1] = h1;
        batch.gifTag[0] = h1[0] | (uint64_t(h1[1]) << 32);
        batch.gifTag[1] = h1[2] | (uint64_t(h1[3]) << 32);
        // Rows per vertex from the written span (one V4-32 may carry header and vertices together).
        size_t end = batchBase + 2;
        for (size_t i = end; i < memory.size(); ++i)
            if (memory[i])
                end = i + 1;
        const size_t span = end - (batchBase + 2);
        if (!batch.vertexCount || span % batch.vertexCount)
            return false;
        batch.rowsPerVertex = uint32_t(span / batch.vertexCount);
        batch.rows.resize(span);
        for (size_t i = 0; i < span; ++i)
        {
            if (!memory[batchBase + 2 + i])
                return false; // a hole: some row the program reads was never written
            batch.rows[i] = *memory[batchBase + 2 + i];
        }
        part.batches.push_back(std::move(batch));
        std::fill(memory.begin(), memory.end(), std::nullopt);
        batchBase = UINT32_MAX;
        return true;
    };
    while (p + 4 <= stream.size())
    {
        const uint32_t code = load32(stream, p);
        p += 4;
        const uint32_t cmd = (code >> 24) & 0x7Fu;
        const uint32_t num = (code >> 16) & 0xFFu;
        const uint32_t imm = code & 0xFFFFu;
        if (cmd >= 0x60)
        {
            const uint32_t vn = (cmd >> 2) & 3u, vl = cmd & 3u;
            const bool masked = (cmd & 0x10u) != 0;
            const bool unsignedData = (imm & 0x4000u) != 0;
            if (imm & 0x8000u) // TOPS-relative: the engine never uses it in PXVB
                return std::nullopt;
            const uint32_t rows = num ? num : 256u;
            const uint32_t components = vn + 1;
            const uint32_t bits = vl == 3 ? 16u : (32u >> vl) * components;
            const size_t bytes = (size_t(rows) * bits + 31) / 32 * 4;
            if (p + bytes > stream.size())
                return std::nullopt;
            const auto data = stream.subspan(p, bytes);
            p += bytes;
            const uint32_t address = imm & 0x3FFu;
            if (batchBase == UINT32_MAX)
                batchBase = address;
            uint32_t consumed = 0;
            for (uint32_t i = 0; i < rows; ++i)
            {
                // CL >= WL: WL rows written per CL-row block. WL > CL (fill): the last WL-CL rows of a
                // block take no data (mask/ROW only).
                const uint32_t cycle = i % wl;
                const uint32_t target = address + (i / wl) * cl + cycle;
                if (target >= memory.size())
                    return std::nullopt;
                const bool fromData = wl <= cl || cycle < cl;
                std::array<uint32_t, 4> value{};
                if (fromData)
                {
                    const uint32_t index = consumed++;
                    if (vl == 3) // V4-5: RGBA5551
                    {
                        uint32_t v = 0;
                        std::memcpy(&v, data.data() + index * 2, 2);
                        value = {(v & 0x1Fu) << 3, ((v >> 5) & 0x1Fu) << 3, ((v >> 10) & 0x1Fu) << 3, (v >> 15) << 7};
                    }
                    else
                    {
                        const uint32_t size = 4u >> vl; // bytes per element
                        for (uint32_t c = 0; c < components; ++c)
                        {
                            const size_t at = (size_t(index) * components + c) * size;
                            uint32_t raw = 0;
                            std::memcpy(&raw, data.data() + at, size);
                            if (size < 4 && !unsignedData && (raw >> (size * 8 - 1)) & 1u)
                                raw |= ~0u << (size * 8);
                            value[c] = raw;
                        }
                        if (components == 1)
                            value = {value[0], value[0], value[0], value[0]};
                        // V2: z/w and V3: w are not defined by the hardware; PXVB masks them to ROW.
                    }
                }
                Row out = memory[target].value_or(Row{});
                const uint32_t maskCycle = cycle < 3 ? cycle : 3;
                for (uint32_t c = 0; c < 4; ++c)
                {
                    const uint32_t m = masked ? (mask >> (maskCycle * 8 + c * 2)) & 3u : 0u;
                    if (!fromData && m == 0)
                        return std::nullopt; // fill row without a mask source
                    switch (m)
                    {
                    case 0: out[c] = value[c]; break;
                    case 1: out[c] = kVifRow[c]; break;
                    case 2: out[c] = kVifCol[maskCycle]; break;
                    default: break; // write-protected
                    }
                }
                memory[target] = out;
            }
            continue;
        }
        switch (cmd)
        {
        case 0x00: break;                                         // NOP
        case 0x01: cl = imm & 0xFFu; wl = (imm >> 8) & 0xFFu;     // STCYCL
            if (!cl) cl = 256;
            if (!wl) wl = 256;
            break;
        case 0x20:                                                // STMASK
            if (p + 4 > stream.size())
                return std::nullopt;
            mask = load32(stream, p);
            p += 4;
            break;
        case 0x17:                                                // MSCNT: the batch is complete
            if (!finishBatch())
                return std::nullopt;
            break;
        default:
            return std::nullopt;
        }
    }
    if (batchBase != UINT32_MAX)
        return std::nullopt; // rows without MSCNT
    return part;
}
} // namespace Detail

// header: guest address of the "PXVB" record (compiled part +0x24).
inline std::optional<PxvbPart> decodePxvb(std::span<const uint8_t> ram, uint32_t header)
{
    if (header & 15u || size_t(header) + 0x20 > ram.size())
        return std::nullopt;
    if (Detail::load32(ram, header) != 0x42565850u || Detail::load32(ram, header + 4) != 0x10u)
        return std::nullopt;
    const uint32_t address = Detail::load32(ram, header + 0x10);
    const uint32_t qwords = Detail::load32(ram, header + 0x14) & 0xFFFFu;
    if (address & 15u || size_t(address) + size_t(qwords) * 16 > ram.size())
        return std::nullopt;
    return Detail::decodeVifStream(ram.subspan(address, size_t(qwords) * 16));
}
} // namespace SfexaNative
