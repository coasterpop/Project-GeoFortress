// GPT6: full clear recognition and conservative HUD/gradient exclusions.
#include "sfexa_side_clear.h"
#include <cassert>
#include <cstdio>
int main() {
    assert(sfexaSideFullClear(0,0,8192,6656,0,0,0,0));
    assert(sfexaSideFullClear(8184,6648,-8,-8,128,128,123,123));
    assert(!sfexaSideFullClear(0,0,8192,320,0,0,0,0));
    assert(!sfexaSideFullClear(0,0,1600,6656,0,0,0,0));
    assert(!sfexaSideFullClear(0,0,8192,6656,0,1,0,0));
    assert(!sfexaSideFullClear(0,0,8192,6656,0,0,1,0));
    assert(sfexaSideClearX(0)==0 && sfexaSideClearX(8192)==684*16);
    assert(sfexaSideClearX(-8)==-8 && sfexaSideClearX(8184)==684*16-8);
    int x[3]{86*16,86*16,598*16},y[3]{0,416*16,0};
    uint32_t rgba[3]{0x63000000u,0x63000000u,0x63000000u};
    assert(sfexaSideTransitionTriangle(x,y,rgba));
    rgba[2]=0x62000000u;assert(!sfexaSideTransitionTriangle(x,y,rgba));
    rgba[2]=rgba[0];rgba[0]|=1;assert(!sfexaSideTransitionTriangle(x,y,rgba));
    rgba[0]=rgba[2];y[1]=200*16;assert(!sfexaSideTransitionTriangle(x,y,rgba));
    y[1]=416*16;x[2]=x[0];assert(!sfexaSideTransitionTriangle(x,y,rgba));
    std::puts("GPT6: exact full sprite clear and HUD/gradient exclusions PASS");
}
