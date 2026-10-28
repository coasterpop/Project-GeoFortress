// GPT6: packet ownership and native-density coordinate/scissor invariants.
#include "sfexa_side_raster.h"
#include "gs_packet_viewport.h"
#include <cassert>
#include <cstdio>
int main() {
    GsPacketViewport world{{342,-208,2134,2048},true};
    GsPacketViewport radar{{48,-48,2480,1888},true};
    assert(!SfexaSideRaster::expandedWorld());
    {
        SfexaSideRaster::PacketScope scope(1,world);
        assert(SfexaSideRaster::expandedWorld());
        for(int original:{-10000,0,16,4096,8191,50000}) {
            const int projected=original+86*16;
            assert(SfexaSideRaster::x(projected,false)==original);
            assert(SfexaSideRaster::x(projected,true)==projected);
        }
        for(int width:{512,684}) {
            auto canonical=SfexaSideRaster::scissor({0,width-1},false);
            auto expanded=SfexaSideRaster::scissor({0,width-1},true);
            assert(canonical.left==0 && canonical.right==511);
            assert(expanded.left==0 && expanded.right==683);
        }
        auto empty=SfexaSideRaster::scissor({0,20},false);
        assert(empty.left>empty.right);
        auto clipped=SfexaSideRaster::scissor({50,200},false);
        assert(clipped.left==0 && clipped.right==114);
        {
            SfexaSideRaster::PacketScope hud(2,world);
            assert(!SfexaSideRaster::expandedWorld());
            assert(SfexaSideRaster::x(100,false)==100);
            assert(SfexaSideRaster::x(100,true)==100+86*16);
        }
        assert(SfexaSideRaster::expandedWorld());
        {
            SfexaSideRaster::PacketScope map(1,radar);
            assert(!SfexaSideRaster::expandedWorld());
            auto rect=SfexaSideRaster::scissor({440,511},true);
            assert(rect.left==526 && rect.right==597);
        }
        assert(SfexaSideRaster::expandedWorld());
    }
    assert(!SfexaSideRaster::expandedWorld());
    std::puts("GPT6: expanded world, native HUD/radar, clipping and packet scope PASS");
}
