// GPT6: sampling invariants derived from executed28BCA0 coordinate builder.
#include "sfexa_side_snapshot.h"
#include <cassert>
#include <cmath>
#include <cstdio>
int main() {
    using namespace SfexaSideSnapshot;
    assert(pages==12);
    for(unsigned i=0;i<=512;++i) {
        const float x=float(i)/4.f;
        const float native=.5f+x*511.f/128.f;
        assert(std::fabs(sourceX(x+inset)-(native+86.f))<.0001f);
        const float nativeS=float(i)/512.f;
        assert(std::fabs(textureS(nativeS)*256.f-(nativeS*128.f+21.5f))<.0001f);
    }
    assert(sourceX(0)>=0 && sourceX(width)<684);
    assert(sourceY(0)==.5f && sourceY(128)==415.5f);
    assert(hostX(-86)==0 && hostX(598)==684);
    std::puts("GPT6: reduced snapshot bounds, original affine sampling and memory layout pass; GS integration not tested");
}
