// EXA scanout of one display circuit: the game points both PCRTC circuits at the same 512x416 frame buffer,
// one line apart (an anti-flicker merge for interlaced output). The host presents whole progressive frames, so
// the merge only blurs: show circuit 2's source rectangle raw, both circuits aligned on the same line, and
// drop the alpha-blended first copy and BGCOLOR. Only the scanout registers change; guest timing stays interlaced.
#pragma once
#include <cstdint>
struct SfexaPcrtcPlan {
    bool active{};
    uint64_t pmode{}, display1{}, display2{};
    unsigned width{}, height{};
};
inline SfexaPcrtcPlan sfexaCircuitPlan(uint64_t pmode, uint64_t smode2,
    uint64_t fb1, uint64_t fb2, uint64_t d1, uint64_t d2) {
    SfexaPcrtcPlan plan{};
    constexpr uint64_t yMask = 0x7FFull << 12;
    if (((smode2 & 3u) != 1u && (smode2 & 3u) != 2u) || (pmode & 3u) != 3u || fb1 != fb2 ||
        (d1 & ~yMask) != (d2 & ~yMask)) return plan;
    if ((smode2 & 3u) == 2u && ((d1 >> 23) & 15u) != 1u) return plan;
    const unsigned width = unsigned(((d1 >> 32) & 4095u) + 1u) /
        unsigned(((d1 >> 23) & 15u) + 1u);
    const unsigned height = unsigned(((d1 >> 44) & 2047u) + 1u) /
        unsigned(((d1 >> 27) & 3u) + 1u);
    if (width != 512u || height != 416u || ((fb1 >> 9) & 63u) != 8u ||
        ((d1 >> 27) & 3u)) return plan;
    const unsigned y1 = unsigned((d1 >> 12) & 2047u), y2 = unsigned((d2 >> 12) & 2047u);
    const unsigned difference = y1 > y2 ? y1-y2 : y2-y1;
    if (difference >= 4u) return plan;
    const uint64_t y = uint64_t(y1 < y2 ? y1 : y2) << 12;
    plan.active = true;
    plan.display1 = (d1 & ~yMask) | y;
    plan.display2 = (d2 & ~yMask) | y;
    // Two identical source/destination rectangles: skip the alpha-blended first
    // copy. Circuit2 is the raw source, without BGCOLOR.
    plan.pmode = pmode & ~(1ull | (1ull << 7));
    plan.width = width; plan.height = height;
    return plan;
}
