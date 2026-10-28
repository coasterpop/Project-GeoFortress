// GPT6: exercise the actual arbiter queue and immutable XGKICK snapshot payload.
#include "runtime/gs/ps2_gif_arbiter.h"
#include <cassert>
#include <array>
#include <cstring>
#include <cstdio>

int main() {
    std::array<uint8_t,16384> vu{};
    const float expanded[8]={342,-208,1,1,2134,2048,0,32768};
    std::memcpy(vu.data()+0x2DA*16,expanded,sizeof(expanded));
    auto snapshot=GsPacketViewport::snapshot(vu.data(),vu.size(),0x2DA);
    assert(snapshot.valid && snapshot.xy[0]==342 && snapshot.xy[2]==2134);
    assert(!GsPacketViewport::snapshot(vu.data(),vu.size(),-1).valid);
    assert(!GsPacketViewport::snapshot(vu.data(),vu.size(),1023).valid);
    assert(!GsPacketViewport::snapshot(nullptr,vu.size(),0).valid);
    std::array<uint8_t,16> bytes{};
    bytes[0]=17;
    unsigned received=0;
    GifArbiter arbiter;
    arbiter.setProcessPacketFn(GifArbiter::ViewportPacketFn(
        [&](GifPathId path,const uint8_t *data,uint32_t length,const GsPacketViewport &viewport) {
            assert(length==16);
            if(received==0) {
                assert(path==GifPathId::Path1 && viewport.valid);
                assert(viewport.xy[0]==342 && viewport.xy[2]==2134 && data[0]==17);
            } else {
                assert(path==GifPathId::Path2 && !viewport.valid && data[0]==99);
            }
            ++received;
        }));
    arbiter.submit(GifPathId::Path1,bytes.data(),16,false,snapshot);
    // Camera and source packet change while the first packet waits in a queue.
    vu.fill(0);snapshot={};bytes[0]=99;
    arbiter.submit(GifPathId::Path2,bytes.data(),16);
    arbiter.drain();assert(received==2 && arbiter.empty());
    // Immediate delivery and legacy callbacks remain usable.
    bool immediate=false;
    arbiter.setProcessPacketFn(GifArbiter::ViewportPacketFn(
        [&](GifPathId,const uint8_t*,uint32_t,const GsPacketViewport &value) {immediate=value.valid;}));
    auto current=GsPacketViewport::snapshot(vu.data(),vu.size(),0);
    arbiter.processNow(GifPathId::Path1,bytes.data(),16,current);assert(immediate);
    unsigned legacy=0;
    GifArbiter old(GifArbiter::ProcessPacketFn([&](GifPathId,const uint8_t*,uint32_t){++legacy;}));
    old.submit(GifPathId::Path3,bytes.data(),16);old.drain();assert(legacy==1);
    std::puts("GPT6: immutable queued viewport, default reset, immediate and legacy callbacks PASS");
}
