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
    std::puts("GPT6: exact full sprite clear and HUD/gradient exclusions PASS");
}
