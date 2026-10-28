// GPT6: preserve post-effect blur shifts and affine texture phase on wider planes.
#include "sfexa_side_light.h"
#include <cassert>
#include <cmath>
#include <cstdio>
#include <initializer_list>
int main(){using namespace SfexaSideLight;
    for(float shift:{-2.5f,-1.5f,.5f,2.5f}) {
        auto a=remap({86.f+shift,.5f/256.f,1.f},255.f/512.f,true,Composite);
        auto b=remap({598.f+shift,255.5f/256.f,1.f},255.f/512.f,false,Composite);
        assert(a.x==shift && b.x==684.f+shift);
        assert(std::fabs(a.s*512.f-.66796875f)<.0001f);
        assert(std::fabs(b.s*512.f-341.33203125f)<.0001f);
    }
    auto a=remap({-.5f,.5f/512.f,1.f},511.f/256.f,true,Downsample);
    auto b=remap({255.5f,511.5f/512.f,1.f},511.f/256.f,false,Downsample);
    assert(a.x==-.5f && b.x==341.5f);
    assert(std::fabs(a.s*1024.f-.66796875f)<.0001f);
    assert(std::fabs(b.s*1024.f-683.33203125f)<.0001f);
    assert(remap({256,0,1},0,false,Clear).x==342);
    std::puts("GPT6: reduced glow, blur shifts and sample phase pass");
}
