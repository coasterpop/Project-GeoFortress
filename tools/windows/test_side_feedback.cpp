// GPT6: real menu snapshot address must not alias expanded framebuffer512.
#include "gs_util.hpp"
#include <cassert>
#include <cstdio>
int main() {
    using namespace ParallelGS;
    Reg64<TEX0Bits> t{};Reg64<CLAMPBits> c{};Reg64<FRAMEBits> f{};Reg64<ZBUFBits> z{};
    t.desc.TBP0=0x3f00;t.desc.TBW=3;t.desc.PSM=1;t.desc.TW=8;t.desc.TH=7;
    c.desc.WMS=2;c.desc.MINU=0;c.desc.MAXU=170;c.desc.WMT=1;
    f.desc.FBP=512;f.desc.FBW=11;z.desc.ZBP=798;
    bool oldColor=false,oldDepth=false,newColor=false,newDepth=false;
    compute_has_potential_feedback(t.desc,c.desc,f.desc,z.desc,1024,oldColor,oldDepth);
    compute_has_potential_feedback(t.desc,c.desc,f.desc,z.desc,1024,newColor,newDepth,944*32-0x3f00);
    std::printf("GPT6: logical address feedback=%u/%u physical address feedback=%u/%u\n",oldColor,oldDepth,newColor,newDepth);
    assert(oldColor && !newColor && !newDepth);
}
