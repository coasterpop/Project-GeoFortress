// GPT6: immutable per-packet viewport provenance; no guest GIF bits are changed.
#pragma once
#include <array>
#include <cstddef>
#include <cstdint>
#include <cstring>

struct GsPacketViewport
{
    std::array<float,4> xy{}; // halfX, halfY, centerX, centerY
    bool valid=false;
    static GsPacketViewport snapshot(const uint8_t *vu,size_t size,int qword)
    {
        GsPacketViewport result;
        if(!vu || qword<0 || size<32 || size_t(qword)>(size-32)/16)return result;
        const auto *source=vu+size_t(qword)*16;
        std::memcpy(result.xy.data(),source,8);
        std::memcpy(result.xy.data()+2,source+16,8);
        result.valid=true;
        return result;
    }
};
