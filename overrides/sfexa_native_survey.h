#pragma once
// Survey for the engine renderer's design (PS2X_NATIVE_SURVEY=<file>, with PS2X_NATIVE_DRAW=1), and the hardware
// trap (PS2X_NATIVE_HWTRAP=1). Diagnostic only: it reads what the engine sends and changes nothing.
//
// Survey: the engine's draw state as typed per context (targets FRAME/ZBUF, texture TEX0/TEX2, ALPHA, TEST, PRIM),
// the uploads and transfers of its lists (BITBLTBUF/TRXPOS/TRXREG/TRXDIR), and for every textured draw what its
// texture refers to: an upload seen in this run (same base and format), a render target of this run (TBP0 = an
// FBP), or neither (uploaded before the state was saved, or a region of a larger upload). Answers how host
// textures and targets have to be keyed.
//
// Hardware trap: every guest access to IO (0x1000xxxx), VU memory (0x1100xxxx) and the GS privileged registers
// (0x1200xxxx), counted by (guest PC, address, read/write): the list of what the native path still has to serve
// without emulation.

#include <algorithm>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <map>
#include <mutex>
#include <string>
#include <tuple>
#include <vector>

extern void (*g_sfexaHwObserver)(uint32_t pc, uint32_t address, uint64_t value, uint32_t flags);

namespace sfexa_survey
{
    // ------------------------------------------------------------ hardware trap
    struct HwKey
    {
        uint32_t pc, address, flags;
        bool operator<(const HwKey &o) const { return std::tie(pc, address, flags) < std::tie(o.pc, o.address, o.flags); }
    };
    struct HwSeen
    {
        uint64_t count = 0;
        uint64_t first = 0, last = 0;
    };
    inline std::mutex g_hwMutex;
    inline std::map<HwKey, HwSeen> g_hw;

    inline void hwObserver(uint32_t pc, uint32_t address, uint64_t value, uint32_t flags)
    {
        std::lock_guard lock(g_hwMutex);
        HwSeen &s = g_hw[{pc, address, flags}];
        if (!s.count)
            s.first = value;
        s.last = value;
        ++s.count;
    }

    inline const char *hwName(uint32_t a)
    {
        if (a >= 0x12000000u && a < 0x12002000u)
        {
            switch (a & 0x1FF0u)
            {
            case 0x0000: return "GS PMODE";
            case 0x0020: return "GS SMODE2";
            case 0x0070: return "GS DISPFB1";
            case 0x0080: return "GS DISPLAY1";
            case 0x0090: return "GS DISPFB2";
            case 0x00A0: return "GS DISPLAY2";
            case 0x00E0: return "GS BGCOLOR";
            case 0x1000: return "GS CSR";
            case 0x1010: return "GS IMR";
            case 0x1040: return "GS BUSDIR";
            case 0x1080: return "GS SIGLBLID";
            default: return "GS priv";
            }
        }
        if (a >= 0x11000000u && a < 0x11004000u) return "VU0 memory";
        if (a >= 0x11004000u && a < 0x11008000u) return "VU0 data";
        if (a >= 0x11008000u && a < 0x1100C000u) return "VU1 code";
        if (a >= 0x1100C000u && a < 0x11010000u) return "VU1 data";
        if (a >= 0x10000000u && a < 0x10002000u) return "EE timer";
        if (a >= 0x10002000u && a < 0x10003000u) return "IPU";
        if (a >= 0x10003000u && a < 0x10003800u) return "GIF reg";
        if (a >= 0x10003800u && a < 0x10003C00u) return "VIF0 reg";
        if (a >= 0x10003C00u && a < 0x10004000u) return "VIF1 reg";
        if (a >= 0x10004000u && a < 0x10005000u) return "VIF0 FIFO";
        if (a >= 0x10005000u && a < 0x10006000u) return "VIF1 FIFO";
        if (a >= 0x10006000u && a < 0x10007000u) return "GIF FIFO";
        if (a >= 0x10007000u && a < 0x10008000u) return "IPU FIFO";
        if (a >= 0x10008000u && a < 0x10009000u) return "DMA0 VIF0";
        if (a >= 0x10009000u && a < 0x1000A000u) return "DMA1 VIF1";
        if (a >= 0x1000A000u && a < 0x1000B000u) return "DMA2 GIF";
        if (a >= 0x1000B000u && a < 0x1000B400u) return "DMA3 fromIPU";
        if (a >= 0x1000B400u && a < 0x1000C000u) return "DMA4 toIPU";
        if (a >= 0x1000C000u && a < 0x1000C400u) return "DMA5 SIF0";
        if (a >= 0x1000C400u && a < 0x1000C800u) return "DMA6 SIF1";
        if (a >= 0x1000C800u && a < 0x1000D000u) return "DMA7 SIF2";
        if (a >= 0x1000D000u && a < 0x1000D400u) return "DMA8 fromSPR";
        if (a >= 0x1000D400u && a < 0x1000E000u) return "DMA9 toSPR";
        if (a >= 0x1000E000u && a < 0x1000F000u) return "DMAC";
        if (a >= 0x1000F000u && a < 0x1000F200u) return "INTC/SIO";
        if (a >= 0x1000F200u && a < 0x1000F400u) return "SIF";
        if (a >= 0x1000F500u && a < 0x1000F600u) return "DMAC enable";
        return "other";
    }

    // ------------------------------------------------------------ survey
    struct Context
    {
        uint64_t frame = 0, zbuf = 0, tex0 = 0, tex1 = 0, clamp = 0, alpha = 0, test = 0, scissor = 0, xyoffset = 0;
    };
    struct UseKey // one textured draw state, as the host renderer would key it
    {
        uint32_t fbp, fbw, fpsm, zbp, zpsm, zmsk, tbp, tbw, tpsm, tw, th, cbp, cpsm, csa, kind;
        bool operator<(const UseKey &o) const
        {
            return std::tie(fbp, fbw, fpsm, zbp, zpsm, zmsk, tbp, tbw, tpsm, tw, th, cbp, cpsm, csa, kind) <
                   std::tie(o.fbp, o.fbw, o.fpsm, o.zbp, o.zpsm, o.zmsk, o.tbp, o.tbw, o.tpsm, o.tw, o.th, o.cbp,
                            o.cpsm, o.csa, o.kind);
        }
    };
    enum Kind : uint32_t { Untextured = 0, FromUpload = 1, FromTarget = 2, FromUnknown = 3, FromUploadPartial = 4 };
    inline const char *kindName(uint32_t k)
    {
        static const char *n[] = {"untextured", "upload", "target", "unknown", "upload-partial"};
        return k < 5 ? n[k] : "?";
    }
    struct UploadKey
    {
        uint32_t dbp, dbw, dpsm, x, y, w, h, dir, sbp, sbw, spsm;
        bool operator<(const UploadKey &o) const
        {
            return std::tie(dbp, dbw, dpsm, x, y, w, h, dir, sbp, sbw, spsm) <
                   std::tie(o.dbp, o.dbw, o.dpsm, o.x, o.y, o.w, o.h, o.dir, o.sbp, o.sbw, o.spsm);
        }
    };
    struct Count
    {
        uint64_t events = 0, vertices = 0, frames = 0;
        uint64_t lastFrame = ~0ull;
    };

    struct Survey
    {
        std::string path;
        Context ctx[2];
        uint64_t prim = 0, prmode = 0, prmodecont = 1, bitbltbuf = 0, trxpos = 0, trxreg = 0;
        uint64_t frameIndex = 0;
        std::map<UseKey, Count> uses;
        std::map<UploadKey, Count> uploads;
        // base (block) -> (psm, w, h) of the newest host->local upload there; FBPs used as targets
        std::map<uint32_t, std::tuple<uint32_t, uint32_t, uint32_t>> uploadAt;
        std::map<uint32_t, uint64_t> targetFbp, targetZbp;
        uint64_t imageBytes = 0, regWrites = 0, gifDirectBytes = 0;
        std::map<uint8_t, uint64_t> regCount;
        UseKey last{};
        bool haveLast = false;
        Count *lastCount = nullptr;
    };
    inline Survey *g_survey = nullptr;

    inline uint32_t bits(uint64_t v, unsigned at, unsigned n) { return uint32_t((v >> at) & ((1ull << n) - 1)); }

    inline void kick(Survey &s)
    {
        const bool ctxt2 = (s.prmodecont & 1) ? bits(s.prim, 9, 1) : bits(s.prmode, 9, 1);
        const uint64_t attrs = (s.prmodecont & 1) ? s.prim : s.prmode;
        const Context &c = s.ctx[ctxt2 ? 1 : 0];
        UseKey k{};
        k.fbp = bits(c.frame, 0, 9) * 32u; // in blocks (FBP is in 2048-word pages = 32 blocks)
        k.fbw = bits(c.frame, 16, 6);
        k.fpsm = bits(c.frame, 24, 6);
        k.zbp = bits(c.zbuf, 0, 9) * 32u;
        k.zpsm = bits(c.zbuf, 24, 4);
        k.zmsk = bits(c.zbuf, 32, 1);
        if (bits(attrs, 4, 1))
        {
            k.tbp = bits(c.tex0, 0, 14);
            k.tbw = bits(c.tex0, 14, 6);
            k.tpsm = bits(c.tex0, 20, 6);
            k.tw = bits(c.tex0, 26, 4);
            k.th = bits(c.tex0, 30, 4);
            k.cbp = bits(c.tex0, 37, 14);
            k.cpsm = bits(c.tex0, 51, 4);
            k.csa = bits(c.tex0, 56, 5);
            const auto up = s.uploadAt.find(k.tbp);
            if (up != s.uploadAt.end() && std::get<0>(up->second) == k.tpsm)
                k.kind = (std::get<1>(up->second) >= (1u << k.tw) && std::get<2>(up->second) >= (1u << k.th))
                             ? FromUpload
                             : FromUploadPartial;
            else if (s.targetFbp.count(k.tbp))
                k.kind = FromTarget;
            else
                k.kind = FromUnknown;
        }
        else
            k.kind = Untextured;
        s.targetFbp[k.fbp]++;
        if (!k.zmsk)
            s.targetZbp[k.zbp]++;
        if (!s.haveLast || std::memcmp(&k, &s.last, sizeof(k)) != 0)
        {
            s.last = k;
            s.haveLast = true;
            s.lastCount = &s.uses[k];
            ++s.lastCount->events;
            if (s.lastCount->lastFrame != s.frameIndex)
                s.lastCount->lastFrame = s.frameIndex, ++s.lastCount->frames;
        }
        ++s.lastCount->vertices;
    }

    inline void transfer(Survey &s, uint32_t dir)
    {
        UploadKey u{};
        u.sbp = bits(s.bitbltbuf, 0, 14);
        u.sbw = bits(s.bitbltbuf, 16, 6);
        u.spsm = bits(s.bitbltbuf, 24, 6);
        u.dbp = bits(s.bitbltbuf, 32, 14);
        u.dbw = bits(s.bitbltbuf, 48, 6);
        u.dpsm = bits(s.bitbltbuf, 56, 6);
        u.x = bits(s.trxpos, 32, 11);
        u.y = bits(s.trxpos, 48, 11);
        u.w = bits(s.trxreg, 0, 12);
        u.h = bits(s.trxreg, 32, 12);
        u.dir = dir;
        if (dir != 0 && dir != 2)
            u.dbp = u.dbw = u.dpsm = 0;
        if (dir == 0 || dir == 1)
            u.sbp = u.sbw = u.spsm = 0;
        Count &c = s.uploads[u];
        ++c.events;
        if (c.lastFrame != s.frameIndex)
            c.lastFrame = s.frameIndex, ++c.frames;
        if (dir == 0 && u.x == 0 && u.y == 0)
            s.uploadAt[u.dbp] = {u.dpsm, u.w, u.h};
        s.haveLast = false;
    }

    inline void reg(uint8_t addr, uint64_t v)
    {
        Survey &s = *g_survey;
        ++s.regWrites;
        ++s.regCount[addr];
        switch (addr)
        {
        case 0x00: s.prim = v; break;
        case 0x04: case 0x05: case 0x0C: case 0x0D: // XYZF2, XYZ2 (drawing kicks), XYZF3, XYZ3 (no kick)
            if (addr == 0x04 || addr == 0x05)
                kick(s);
            break;
        case 0x06: case 0x07: s.ctx[addr - 0x06].tex0 = v; s.haveLast = false; break;
        case 0x08: case 0x09: s.ctx[addr - 0x08].clamp = v; break;
        case 0x14: case 0x15: s.ctx[addr - 0x14].tex1 = v; break;
        case 0x16: case 0x17: // TEX2: CLUT fields of TEX0
        {
            uint64_t &t = s.ctx[addr - 0x16].tex0;
            const uint64_t mask = (0x3Full << 20) | (~0ull << 37);
            t = (t & ~mask) | (v & mask);
            s.haveLast = false;
            break;
        }
        case 0x18: case 0x19: s.ctx[addr - 0x18].xyoffset = v; break;
        case 0x1A: s.prmodecont = v; break;
        case 0x1B: s.prmode = v; break;
        case 0x40: case 0x41: s.ctx[addr - 0x40].scissor = v; break;
        case 0x42: case 0x43: s.ctx[addr - 0x42].alpha = v; break;
        case 0x47: case 0x48: s.ctx[addr - 0x47].test = v; break;
        case 0x4C: case 0x4D: s.ctx[addr - 0x4C].frame = v; s.haveLast = false; break;
        case 0x4E: case 0x4F: s.ctx[addr - 0x4E].zbuf = v; s.haveLast = false; break;
        case 0x50: s.bitbltbuf = v; break;
        case 0x51: s.trxpos = v; break;
        case 0x52: s.trxreg = v; break;
        case 0x53: transfer(s, uint32_t(v & 3)); break;
        default: break;
        }
    }

    // PATH2 bytes as the engine sends them (DIRECT): tags, A+D / PACKED, REGLIST, IMAGE. The stream continues across
    // calls (an IMAGE tag in one chunk, its data in the next), so the position is kept.
    struct GifPos
    {
        uint32_t nloop = 0, loop = 0, flg = 0, nreg = 1, reg = 0;
        uint64_t regs = 0;
    };
    inline GifPos g_gif;

    inline void gif(const uint8_t *data, uint32_t size)
    {
        Survey &s = *g_survey;
        GifPos &g = g_gif;
        s.gifDirectBytes += size;
        for (uint32_t o = 0; o + 16 <= size; o += 16)
        {
            if (g.loop >= g.nloop)
            {
                uint32_t t[4];
                std::memcpy(t, data + o, 16);
                g.nloop = t[0] & 0x7FFFu;
                g.flg = (t[1] >> 26) & 3u;
                g.nreg = t[1] >> 28 ? t[1] >> 28 : 16u;
                g.regs = t[2] | uint64_t(t[3]) << 32;
                g.loop = g.reg = 0;
                if (g.flg != 2 && ((t[1] >> 14) & 1u))
                    reg(0x00, (t[1] >> 15) & 0x7FFu);
                continue;
            }
            uint64_t lo, hi;
            std::memcpy(&lo, data + o, 8);
            std::memcpy(&hi, data + o + 8, 8);
            if (g.flg == 0)
            {
                const uint32_t d = uint32_t(g.regs >> (4 * g.reg)) & 0xFu;
                if (d == 0xE)
                    reg(uint8_t(hi & 0x7F), lo);
                else if (d == 0x0)
                    reg(0x00, lo & 0x7FF);
                else if (d == 0x4 || d == 0x5)
                    reg(uint8_t(((hi >> 47) & 1) ? d + 8 : d), 0);
                else if (d == 0xC || d == 0xD)
                    reg(uint8_t(d), 0);
                if (++g.reg == g.nreg)
                    g.reg = 0, ++g.loop;
            }
            else if (g.flg == 1)
            {
                for (int half = 0; half < 2 && g.loop < g.nloop; ++half)
                {
                    const uint32_t d = uint32_t(g.regs >> (4 * g.reg)) & 0xFu;
                    if (d != 0xE && d != 0xF)
                        reg(uint8_t(d), half ? hi : lo);
                    if (++g.reg == g.nreg)
                        g.reg = 0, ++g.loop;
                }
            }
            else
            {
                s.imageBytes += 16;
                ++g.loop;
            }
        }
    }

    inline void frameEnd()
    {
        if (g_survey)
        {
            ++g_survey->frameIndex;
            g_survey->haveLast = false;
        }
    }

    inline void write(const char *why)
    {
        FILE *f = g_survey ? std::fopen(g_survey->path.c_str(), "w") : nullptr;
        if (f)
        {
            Survey &s = *g_survey;
            std::fprintf(f, "# native survey (%s): frames %llu regWrites %llu directBytes %llu imageBytes %llu\n", why,
                         (unsigned long long)s.frameIndex, (unsigned long long)s.regWrites,
                         (unsigned long long)s.gifDirectBytes, (unsigned long long)s.imageBytes);
            uint64_t byKind[5] = {}, byKindVerts[5] = {};
            for (const auto &[k, c] : s.uses)
                byKind[k.kind] += c.events, byKindVerts[k.kind] += c.vertices;
            std::fprintf(f, "# draw states by texture source (state changes / vertices):");
            for (int i = 0; i < 5; ++i)
                std::fprintf(f, " %s %llu/%llu", kindName(i), (unsigned long long)byKind[i],
                             (unsigned long long)byKindVerts[i]);
            std::fprintf(f, "\n## targets FBP(block) -> kicks\n");
            for (const auto &[b, n] : s.targetFbp)
                std::fprintf(f, "fbp %05x kicks %llu\n", b, (unsigned long long)n);
            std::fprintf(f, "## depth ZBP(block) -> kicks\n");
            for (const auto &[b, n] : s.targetZbp)
                std::fprintf(f, "zbp %05x kicks %llu\n", b, (unsigned long long)n);
            std::fprintf(f, "## transfers: dir dbp dbw dpsm x y w h sbp sbw spsm | events frames\n");
            for (const auto &[u, c] : s.uploads)
                std::fprintf(f, "xfer dir %u dbp %05x dbw %u dpsm %02x at %u,%u size %ux%u sbp %05x sbw %u spsm %02x | %llu %llu\n",
                             u.dir, u.dbp, u.dbw, u.dpsm, u.x, u.y, u.w, u.h, u.sbp, u.sbw, u.spsm,
                             (unsigned long long)c.events, (unsigned long long)c.frames);
            std::fprintf(f, "## draw states: fbp fbw fpsm zbp zpsm zmsk | tbp tbw tpsm tw th cbp cpsm csa source | changes vertices frames\n");
            std::vector<std::pair<UseKey, Count>> v(s.uses.begin(), s.uses.end());
            std::sort(v.begin(), v.end(), [](const auto &a, const auto &b) { return a.second.vertices > b.second.vertices; });
            for (const auto &[k, c] : v)
                std::fprintf(f, "use fbp %05x fbw %u fpsm %02x zbp %05x zpsm %x zmsk %u | tbp %05x tbw %u tpsm %02x %ux%u cbp %05x cpsm %x csa %u %s | %llu %llu %llu\n",
                             k.fbp, k.fbw, k.fpsm, k.zbp, k.zpsm, k.zmsk, k.tbp, k.tbw, k.tpsm, 1u << k.tw, 1u << k.th,
                             k.cbp, k.cpsm, k.csa, kindName(k.kind), (unsigned long long)c.events,
                             (unsigned long long)c.vertices, (unsigned long long)c.frames);
            std::fprintf(f, "## GS registers written (addr count)\n");
            for (const auto &[a, n] : s.regCount)
                std::fprintf(f, "reg %02x %llu\n", a, (unsigned long long)n);
        }
        {
            std::lock_guard lock(g_hwMutex);
            if (f && !g_hw.empty())
            {
                std::fprintf(f, "## hardware accesses: pc address name rw size | count first last\n");
                std::vector<std::pair<HwKey, HwSeen>> v(g_hw.begin(), g_hw.end());
                std::sort(v.begin(), v.end(), [](const auto &a, const auto &b) { return a.second.count > b.second.count; });
                for (const auto &[k, c] : v)
                    std::fprintf(f, "hw pc %08x addr %08x %-13s %s%u | %llu %llx %llx\n", k.pc, k.address,
                                 hwName(k.address), (k.flags & 1) ? "W" : "R", k.flags >> 4,
                                 (unsigned long long)c.count, (unsigned long long)c.first,
                                 (unsigned long long)c.last);
            }
        }
        if (f)
        {
            std::fclose(f);
            std::fprintf(stderr, "[native:survey] written %s (%s)\n", g_survey->path.c_str(), why);
        }
    }

    inline void init()
    {
        if (const char *path = std::getenv("PS2X_NATIVE_SURVEY"); path && *path)
        {
            g_survey = new Survey;
            g_survey->path = path;
            std::fprintf(stderr, "[native:survey] on, file %s\n", path);
        }
        if (const char *trap = std::getenv("PS2X_NATIVE_HWTRAP"); trap && trap[0] == '1')
        {
            g_sfexaHwObserver = &hwObserver;
            std::fprintf(stderr, "[native:hwtrap] on\n");
        }
    }
}
