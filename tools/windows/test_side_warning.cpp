// GPT6: exact producer gate and shared segment boundaries.
#include "../../overrides/sfexa_side_warning_policy.h"
#include <cassert>
#include <cstdio>
#include <initializer_list>
int main() {
    using namespace SfexaSideWarning;
    assert(x(28672)==28672-86*16);
    assert(x(28672+512*16)==28672+598*16);
    for(int edge=0;edge<=512;edge+=8) {
        const int a=x(28672+edge*16),b=x(28672+(edge+8)*16);
        assert(b>a);
    }
    for(unsigned pc:{0x1E375Cu,0x1E38ECu,0x1E3E24u,0x1E3E58u,0x1E3E8Cu,0x1E3EC0u})assert(caller(pc));
    assert(!caller(0x26D4E0) && !caller(0x1E4170) && !caller(0x1E4230));
    assert(color(0x80101040) && color(0x80000080));
    assert(!color(0x80808080) && !color(0x800000FF));
    std::puts("GPT6: Warning endpoints, seams, glyph exclusions and color gate pass");
}
