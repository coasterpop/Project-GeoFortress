// sfexa debug: PS2X_DRAWSTATS=1 counts what the engine draws per frame, by draw interface and VU1 shader
// (notes/engine_draw_map.md). Off by default: without the variable nothing is registered.
// Hooks (SLUS_215.67):
//   0x1914B0 / 0x191150 / 0x191740  model draw (whole model / one node / layer range)
//   0x191390                        skinned part list (u16 part count at a0+2)
//   0x12FF50                        one model part: DMA ref to its prebuilt "PXVB" packet (qwc at +0x14)
//   0x12EBE0                        immediate vertex batch (a1 vertices, a2 qwords per vertex)
//   0x12EB90                        custom shader packet (shader table type 1)
//   0x12F9F0                        raw qword block copy (qwc = (word0 & 0x7FFF) + 1)
//   0x12F8A0                        GS register cache flush
//   0x1A2360                        frame end (frame count)
// The bound shader index is read from 0x493620 (set by the shader bind 0x1A78D0).
// Every 10 s of host time: "[draw:stats]" lines with per-frame averages, the busiest shaders and batch callers.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include "sfexa_region.h"
#include <algorithm>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <unordered_map>
#include <utility>
#include <vector>
namespace SfexaDrawStats
{
    using Clock = std::chrono::steady_clock;

    constexpr uint32_t kShaderCurrent = sfexa_region::addr(0x493620u);
    constexpr uint32_t kShaderSlots = 128u; // table 0x3CF7B0 has 122 entries; 127 = out of range

    struct ShaderCount
    {
        uint64_t parts, partQw, batches, batchVerts, batchQw;
    };

    struct Window
    {
        uint64_t frames, models, nodes, layerDraws, skinnedLists, skinnedParts;
        uint64_t parts, partQw, batches, batchVerts, batchQw, custom, rawCopies, rawQw, gsFlushes;
        ShaderCount shaders[kShaderSlots];
        std::unordered_map<uint32_t, std::pair<uint64_t, uint64_t>> callers; // batch ra -> batches, qwords
    };

    Window s_win{};
    Clock::time_point s_start;
    uint32_t s_report = 0u;

    enum Hook
    {
        kModel,
        kNode,
        kLayer,
        kSkinned,
        kPart,
        kBatch,
        kCustom,
        kRawCopy,
        kGsFlush,
        kFrameEnd,
        kHookCount
    };
    constexpr uint32_t kAddress[kHookCount] = {0x1914B0u, 0x191150u, 0x191740u, 0x191390u, 0x12FF50u,
                                                0x12EBE0u, 0x12EB90u, 0x12F9F0u, 0x12F8A0u, 0x1A2360u};
    PS2Runtime::RecompiledFunction s_original[kHookCount] = {};

    uint32_t read32(const uint8_t *rdram, uint32_t addr)
    {
        uint32_t v;
        std::memcpy(&v, rdram + (addr & PS2_RAM_MASK & ~3u), sizeof(v));
        return v;
    }

    uint16_t read16(const uint8_t *rdram, uint32_t addr)
    {
        uint16_t v;
        std::memcpy(&v, rdram + (addr & PS2_RAM_MASK & ~1u), sizeof(v));
        return v;
    }

    ShaderCount &currentShader(const uint8_t *rdram)
    {
        const uint32_t index = read32(rdram, kShaderCurrent);
        return s_win.shaders[index < kShaderSlots - 1u ? index : kShaderSlots - 1u];
    }

    void report()
    {
        const double seconds = std::chrono::duration<double>(Clock::now() - s_start).count();
        const Window &w = s_win;
        const double f = w.frames ? static_cast<double>(w.frames) : 1.0;
        ++s_report;
        std::fprintf(stderr,
                     "[draw:stats] #%u %.1f s, %llu frames; per frame: models %.1f nodes %.1f layer %.1f | parts %.1f "
                     "(%.0f qw, skinned %.1f in %.1f lists) | batches %.1f (%.0f verts, %.0f qw) | custom %.1f | raw "
                     "%.1f (%.0f qw) | gs flush %.1f\n",
                     s_report, seconds, static_cast<unsigned long long>(w.frames), w.models / f, w.nodes / f,
                     w.layerDraws / f, w.parts / f, w.partQw / f, w.skinnedParts / f, w.skinnedLists / f, w.batches / f,
                     w.batchVerts / f, w.batchQw / f, w.custom / f, w.rawCopies / f, w.rawQw / f, w.gsFlushes / f);
        std::vector<uint32_t> order;
        for (uint32_t i = 0; i < kShaderSlots; ++i)
            if (w.shaders[i].parts || w.shaders[i].batches)
                order.push_back(i);
        std::sort(order.begin(), order.end(), [&](uint32_t a, uint32_t b) {
            return w.shaders[a].partQw + w.shaders[a].batchQw > w.shaders[b].partQw + w.shaders[b].batchQw;
        });
        for (size_t k = 0; k < order.size() && k < 16u; ++k)
        {
            const ShaderCount &s = w.shaders[order[k]];
            std::fprintf(stderr,
                         "[draw:stats]   shader %3u: parts %.1f (%.0f qw)  batches %.1f (%.0f verts, %.0f qw) per frame\n",
                         order[k], s.parts / f, s.partQw / f, s.batches / f, s.batchVerts / f, s.batchQw / f);
        }
        std::vector<std::pair<uint32_t, std::pair<uint64_t, uint64_t>>> callers(w.callers.begin(), w.callers.end());
        std::sort(callers.begin(), callers.end(),
                  [](const auto &a, const auto &b) { return a.second.second > b.second.second; });
        for (size_t k = 0; k < callers.size() && k < 12u; ++k)
            std::fprintf(stderr, "[draw:stats]   batch caller ra %08x: %.1f batches, %.0f qw per frame\n",
                         callers[k].first, callers[k].second.first / f, callers[k].second.second / f);
        s_win = Window{};
        s_start = Clock::now();
    }

    template <int Index>
    void wrap(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        // Count on a real entry only (not on a resume inside the function after an unwind).
        if (ctx->pc == kAddress[Index])
        {
            const uint32_t a0 = GPR_U32(ctx, 4), a1 = GPR_U32(ctx, 5), a2 = GPR_U32(ctx, 6);
            switch (Index)
            {
            case kModel:
                ++s_win.models;
                break;
            case kNode:
                ++s_win.nodes;
                break;
            case kLayer:
                ++s_win.layerDraws;
                break;
            case kSkinned:
                ++s_win.skinnedLists;
                s_win.skinnedParts += read16(rdram, a0 + 2u);
                break;
            case kPart:
            {
                const uint32_t qw = read32(rdram, a0) == 0x42565850u ? read32(rdram, a0 + 0x14u) & 0xFFFFu : 0u; // "PXVB"
                ShaderCount &s = currentShader(rdram);
                ++s_win.parts;
                s_win.partQw += qw;
                ++s.parts;
                s.partQw += qw;
                break;
            }
            case kBatch:
            {
                const uint64_t qw = static_cast<uint64_t>(a1) * a2 + 2u;
                ShaderCount &s = currentShader(rdram);
                ++s_win.batches;
                s_win.batchVerts += a1;
                s_win.batchQw += qw;
                ++s.batches;
                s.batchVerts += a1;
                s.batchQw += qw;
                auto &c = s_win.callers[GPR_U32(ctx, 31)];
                ++c.first;
                c.second += qw;
                break;
            }
            case kCustom:
                ++s_win.custom;
                break;
            case kRawCopy:
                ++s_win.rawCopies;
                s_win.rawQw += (read32(rdram, a0) & 0x7FFFu) + 1u;
                break;
            case kGsFlush:
                ++s_win.gsFlushes;
                break;
            case kFrameEnd:
                ++s_win.frames;
                if (Clock::now() - s_start >= std::chrono::seconds(10))
                    report();
                break;
            default:
                break;
            }
        }
        s_original[Index](rdram, ctx, runtime);
    }

    void apply(PS2Runtime &runtime)
    {
        const char *value = std::getenv("PS2X_DRAWSTATS");
        if (!value || value[0] != '1')
            return;
        static const PS2Runtime::RecompiledFunction wrappers[kHookCount] = {
            wrap<0>, wrap<1>, wrap<2>, wrap<3>, wrap<4>, wrap<5>, wrap<6>, wrap<7>, wrap<8>, wrap<9>};
        int hooked = 0;
        for (int i = 0; i < kHookCount; ++i)
        {
            s_original[i] = runtime.lookupFunction(kAddress[i]);
            if (!s_original[i])
            {
                std::fprintf(stderr, "[draw:stats] no function at %08x, not hooked\n", kAddress[i]);
                continue;
            }
            runtime.registerFunction(kAddress[i], wrappers[i]);
            ++hooked;
        }
        s_start = Clock::now();
        std::fprintf(stderr, "[draw:stats] on, %d hooks, report every 10 s\n", hooked);
    }
}
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA draw statistics", sfexa_region::kElfName, 0x100008u, 0u, &SfexaDrawStats::apply)
