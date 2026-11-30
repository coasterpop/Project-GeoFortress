// Engine graphics library census (SLUS_215.67), PS2X_ENGINE_CENSUS=1.
//
// Every piece of graphics data the game produces goes through one staging-buffer close, 0x12F420 (g, end): the
// library's own calls (constants 0x12F540, matrix 0x12E6D0, program start 0x12EBA0, register flush 0x12F8A0, raw
// copies 0x12F9F0, texture 0x12FA70) and the ~180 game functions that write a chunk themselves through 0x12EB50 /
// 0x12EB60 (tail calls: ra is the producer). The census groups the chunks by producer and content (constant slots,
// vertex batches, GS register sets, image data, 2D primitives) so the engine-level capture can be written per
// producer kind instead of by reading VIF / GIF data. Report at frame 600 to stderr, "[engine:census]".
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include "sfexa_region.h"

#include <algorithm>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <map>
#include <string>
#include <vector>

namespace SfexaEngineCapture
{
constexpr uint32_t kProgram = 0x12F4F0u, kClose = 0x12F420u, kPartRef = 0x12F3C0u, kCallRef = 0x12F2D0u, kFrameEnd = 0x1A2360u;
constexpr uint32_t kFirstFrame = 300, kLastFrame = 600;

PS2Runtime::RecompiledFunction s_prog = nullptr, s_close = nullptr, s_part = nullptr, s_call = nullptr, s_frame = nullptr;
uint32_t s_frameNo = 0;

struct Key
{
    uint32_t ra;
    bool vif;
    std::string sig;
    bool operator<(const Key &o) const
    {
        return ra != o.ra ? ra < o.ra : vif != o.vif ? vif < o.vif : sig < o.sig;
    }
};
struct Stat
{
    uint64_t chunks = 0, qwords = 0;
};
std::map<Key, Stat> s_stats;
uint64_t s_parts = 0, s_calls = 0;
uint32_t s_program = 0;
struct ProgramUse
{
    uint64_t binds = 0, parts = 0, partQw = 0, batches = 0, batchQw = 0;
};
std::map<uint32_t, ProgramUse> s_programs;

inline uint32_t rd32(const uint8_t *ram, uint32_t a) { uint32_t v; std::memcpy(&v, ram + (a & 0x1FFFFFFu), 4); return v; }
inline uint64_t rd64(const uint8_t *ram, uint32_t a) { uint64_t v; std::memcpy(&v, ram + (a & 0x1FFFFFFu), 8); return v; }

std::string hex(uint32_t v)
{
    char b[16];
    std::snprintf(b, sizeof(b), "%x", v);
    return b;
}

// VIF chunk: the commands in order, collapsed (UNPACK with its target slot, MSCNT, MSCAL, ...).
std::string vifSignature(const uint8_t *ram, uint32_t start, uint32_t end)
{
    std::string sig;
    uint32_t p = start, cl = 4, wl = 4;
    std::vector<std::string> parts;
    for (int guard = 0; p + 4 <= end && guard < 256; ++guard)
    {
        const uint32_t w = rd32(ram, p);
        const uint32_t cmd = (w >> 24) & 0x7Fu, imm = w & 0xFFFFu, num = (w >> 16) & 0xFFu;
        p += 4;
        std::string item;
        if (cmd == 0x00)
            continue;
        if (cmd == 0x01)
        {
            cl = imm & 0xFFu;
            wl = imm >> 8;
            continue;
        }
        if (cmd >= 0x60)
        {
            const uint32_t vn = (cmd >> 2) & 3u, vl = cmd & 3u;
            const uint32_t elemBits = 32u >> vl, elems = vn + 1u;
            const uint32_t n = num ? num : 256u;
            const uint32_t rows = wl <= cl ? n : n; // data rows read (mask fills not counted separately)
            uint32_t bytes = (rows * elems * elemBits + 31u) / 32u * 4u;
            item = "U" + hex(cmd & 0x0Fu) + "@" + hex(imm & 0x3FFu) + ((imm & 0x8000u) ? "t" : "") + "x" + std::to_string(n);
            p += (bytes + 3u) & ~3u;
        }
        else if (cmd == 0x17)
            item = "MSCNT";
        else if (cmd == 0x14 || cmd == 0x15)
            item = "MSCAL" + hex(imm);
        else if (cmd == 0x20)
        {
            item = "MASK";
            p += 4;
        }
        else if (cmd == 0x30 || cmd == 0x31)
        {
            item = cmd == 0x30 ? "ROW" : "COL";
            p += 16;
        }
        else if (cmd == 0x50 || cmd == 0x51)
        {
            item = "DIRECT" + std::to_string(imm);
            p = (p + 15u) & ~15u;
            p += (imm ? imm : 65536u) * 16u;
        }
        else if (cmd == 0x10 || cmd == 0x11 || cmd == 0x13)
            item = "FLUSH";
        else if (cmd == 0x05)
            item = "STMOD" + hex(imm & 3u);
        else if (cmd == 0x02 || cmd == 0x03)
            item = "OFST";
        else if (cmd == 0x04)
            item = "ITOP";
        else if (cmd == 0x4A)
        {
            item = "MPG";
            p += (num ? num : 256u) * 8u;
        }
        else
            item = "?" + hex(cmd);
        if (parts.empty() || parts.back() != item)
            parts.push_back(item);
        else if (parts.size() < 2 || parts.back().back() != '*')
            parts.back() += "*";
    }
    for (size_t i = 0; i < parts.size() && i < 12; ++i)
        sig += (i ? " " : "") + parts[i];
    if (parts.size() > 12)
        sig += " ...";
    return sig;
}

// GIF chunk (DIRECT): per tag FLG / NREG / REGS; A+D tags list the register addresses they write.
std::string gifSignature(const uint8_t *ram, uint32_t start, uint32_t end)
{
    std::string sig;
    uint32_t p = start;
    int tags = 0;
    while (p + 16 <= end && tags < 12)
    {
        const uint64_t lo = rd64(ram, p), regs = rd64(ram, p + 8);
        const uint32_t nloop = uint32_t(lo & 0x7FFFu), flg = uint32_t(lo >> 58) & 3u, nreg = uint32_t(lo >> 60) ? uint32_t(lo >> 60) : 16u;
        const bool pre = (lo >> 46) & 1u;
        p += 16;
        ++tags;
        std::string item;
        if (flg == 0 && nreg == 1 && (regs & 0xFu) == 0xEu)
        {
            uint64_t seen[2] = {0, 0};
            for (uint32_t i = 0; i < nloop && p + 16 <= end; ++i, p += 16)
            {
                const uint32_t a = uint32_t(rd64(ram, p + 8) & 0x7Fu);
                seen[a >> 6] |= 1ull << (a & 63u);
            }
            item = "AD{";
            bool first = true;
            for (uint32_t a = 0; a < 128; ++a)
                if (seen[a >> 6] >> (a & 63u) & 1u)
                {
                    item += (first ? "" : ",") + hex(a);
                    first = false;
                }
            item += "}";
        }
        else if (flg == 0)
        {
            item = "PACKED" + std::string(pre ? "p" + hex(uint32_t(lo >> 47) & 0x7FFu) : "") + "[" + hex(uint32_t(regs & ((nreg >= 16 ? ~0ull : (1ull << (nreg * 4)) - 1)))) + "]x" + std::to_string(nloop);
            p += nloop * nreg * 16u;
        }
        else if (flg == 1)
        {
            item = "REGLIST[" + hex(uint32_t(regs)) + "]x" + std::to_string(nloop);
            p += (nloop * nreg * 8u + 15u) & ~15u;
        }
        else
        {
            item = "IMAGE";
            p += nloop * 16u;
        }
        sig += (sig.empty() ? "" : " ") + item;
    }
    if (p < end)
        sig += " ...";
    return sig;
}

void report()
{
    const double frames = double(kLastFrame - kFirstFrame);
    std::vector<std::pair<Key, Stat>> rows(s_stats.begin(), s_stats.end());
    std::sort(rows.begin(), rows.end(), [](const auto &a, const auto &b) { return a.second.chunks > b.second.chunks; });
    std::fprintf(stderr, "[engine:census] frames %u..%u: %zu producer/content kinds, PXVB parts %.1f/frame, CALL chains %.1f/frame\n",
                 kFirstFrame, kLastFrame, rows.size(), s_parts / frames, s_calls / frames);
    for (const auto &[packet, u] : s_programs)
        std::fprintf(stderr, "[engine:census] program %08x binds %.1f parts %.1f (%.0f qw) batches %.1f (%.0f qw) per frame\n",
                     packet, u.binds / frames, u.parts / frames, u.partQw / frames, u.batches / frames, u.batchQw / frames);
    for (const auto &[k, s] : rows)
        std::fprintf(stderr, "[engine:census] ra %08x %s %8.2f/frame %7.1f qw  %s\n", k.ra, k.vif ? "VIF " : "GIF ",
                     s.chunks / frames, double(s.qwords) / double(s.chunks), k.sig.c_str());
}

void closeHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (s_frameNo >= kFirstFrame && s_frameNo < kLastFrame)
    {
        const uint32_t g = GPR_U32(ctx, 4), end = GPR_U32(ctx, 5), ra = GPR_U32(ctx, 31);
        const uint32_t sub = g + rd32(rdram, g + 4) * 0x40u;
        const uint32_t start = rd32(rdram, sub + 0x30u);
        const bool vif = rd32(rdram, g + 0x18u) & 1u;
        if (end > start && end - start < 0x100000u)
        {
            Key k{ra, vif, vif ? vifSignature(rdram, start, end) : gifSignature(rdram, start, end)};
            if (vif && k.sig.find("MSCNT") != std::string::npos)
            {
                ++s_programs[s_program].batches;
                s_programs[s_program].batchQw += (end - start) / 16u;
            }
            Stat &s = s_stats[k];
            ++s.chunks;
            s.qwords += (end - start) / 16u;
        }
    }
    s_close(rdram, ctx, runtime);
}

void partHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (s_frameNo >= kFirstFrame && s_frameNo < kLastFrame)
    {
        ++s_parts;
        ++s_programs[s_program].parts;
        s_programs[s_program].partQw += GPR_U32(ctx, 6) & 0xFFFFu;
    }
    s_part(rdram, ctx, runtime);
}

void programHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    s_program = GPR_U32(ctx, 5);
    if (s_frameNo >= kFirstFrame && s_frameNo < kLastFrame)
        ++s_programs[s_program].binds;
    s_prog(rdram, ctx, runtime);
}

void callHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (s_frameNo >= kFirstFrame && s_frameNo < kLastFrame)
        ++s_calls;
    s_call(rdram, ctx, runtime);
}

void frameHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (++s_frameNo == kLastFrame)
        report();
    s_frame(rdram, ctx, runtime);
}

void apply(PS2Runtime &runtime)
{
    const char *census = std::getenv("PS2X_ENGINE_CENSUS");
    if (!census || std::strcmp(census, "1") != 0)
        return;
    s_prog = runtime.lookupFunction(kProgram);
    s_close = runtime.lookupFunction(kClose);
    s_part = runtime.lookupFunction(kPartRef);
    s_call = runtime.lookupFunction(kCallRef);
    s_frame = runtime.lookupFunction(kFrameEnd);
    if (!s_prog || !s_close || !s_part || !s_call || !s_frame)
    {
        std::fprintf(stderr, "[engine:census] library functions not found, off\n");
        return;
    }
    runtime.registerFunction(kProgram, &programHook);
    runtime.registerFunction(kClose, &closeHook);
    runtime.registerFunction(kPartRef, &partHook);
    runtime.registerFunction(kCallRef, &callHook);
    runtime.registerFunction(kFrameEnd, &frameHook);
    std::fprintf(stderr, "[engine:census] on (frames %u..%u)\n", kFirstFrame, kLastFrame);
}
} // namespace SfexaEngineCapture

PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA engine census", sfexa_region::kElfName, 0x100008u, 0u, &SfexaEngineCapture::apply)
