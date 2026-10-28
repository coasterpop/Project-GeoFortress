// GPT6: no columns discarded from gameplay; exactly the original artwork for movies.
#include "sfexa_side_presentation.h"
#include <cassert>
#include <cstdio>
#include <initializer_list>
int main() {
    for(bool movie:{false,true})for(bool boot:{false,true}) {
        auto p=sfexaSidePresentation(684,416,movie,boot);
        assert(p.x==(movie||boot ? 86.f : 0.f));
        assert(p.width==(movie||boot ? 512.f : 684.f));
        assert(p.aspect==(movie||boot ? 4.f/3.f : 16.f/9.f));
        auto original=sfexaSidePresentation(512,448,movie,boot);
        assert(original.x==0 && original.width==512 && original.aspect==4.f/3.f);
    }
    std::puts("GPT6: gameplay/full-width, original movie/logo crop and fallback aspect PASS");
}
