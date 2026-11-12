// Coordinate policy for native-density camera expansion. No filtering.
#pragma once
#ifndef SFEXA_SIDE_RASTER_H
#define SFEXA_SIDE_RASTER_H
#include <array>
#include <algorithm>
#include <atomic>
#include <cstdint>
#include <cstdlib>

namespace SfexaSideRaster {
// 16:9 at start (environment). paraLLEl-GS sizes its VRAM from it, so there it is fixed for the run.
inline bool atStart() {
    static const bool value=[] {
        const char *side=std::getenv("PS2X_SIDE_EXPANSION"),*ready=std::getenv("PS2X_SIDE_GS_READY");
        const char *legacy=std::getenv("PS2X_WIDESCREEN");
        return side && side[0]=='1' && ready && ready[0]=='1' && !(legacy && legacy[0]=='1');
    }();
    return value;
}
// 16:9 now: the host settings menu switches it while the game runs (native renderer only). The native renderer
// takes a change at its next scanout; the game hooks, VU1 viewport tag and presenter read it on every use.
inline std::atomic<bool> &live() {static std::atomic<bool> value{atStart()};return value;}
inline bool enabled() {return live().load(std::memory_order_relaxed);}
// Scanouts left before boot art stops counting as filling the side columns.
inline std::atomic<int> &sidesFilled() {static std::atomic<int> value{0};return value;}
inline bool &hostScanout() {static thread_local bool value=false;return value;}
inline unsigned scanoutPage(unsigned page) {
    return hostScanout() ? (page==0 ? 512 : page==104 ? 655 : page) : page;
}
struct Packet { unsigned path=0; std::array<float,4> xy{}; bool valid=false; };
inline Packet &packet() { static thread_local Packet value;return value; }
struct PacketScope {
    Packet saved;
    template<class Viewport>
    PacketScope(unsigned path,const Viewport &viewport):saved(packet()) {packet()={path,viewport.xy,viewport.valid};}
    ~PacketScope() {packet()=saved;}
    PacketScope(const PacketScope &)=delete;
    PacketScope &operator=(const PacketScope &)=delete;
};
inline bool expandedWorld() {
    const auto &p=packet();
    return p.path==1 && p.valid && p.xy[0]==342.f && p.xy[1]==-208.f &&
           p.xy[2]==2134.f && p.xy[3]==2048.f;
}
inline int32_t x(int32_t value,bool host) {
    // Expanded camera already supplies the side origin. Never scale X again.
    return expandedWorld() ? value-(host ? 0 : 86*16) : value+(host ? 86*16 : 0);
}
struct Rect { int left,right; };
inline Rect scissor(Rect source,bool host) {
    if(!expandedWorld())return {source.left+(host ? 86 : 0),source.right+(host ? 86 : 0)};
    if(source.left==0 && (source.right==511 || source.right==683))return {0,host ? 683 : 511};
    if(host)return source;
    Rect result{std::max(0,source.left-86),std::min(511,source.right-86)};
    return result.right<result.left ? Rect{1,0} : result;
}
}
#endif
