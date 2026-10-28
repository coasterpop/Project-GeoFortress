// GPT6: recognize only the observed uniform, full native sprite rectangle.
#pragma once
#include <cstdint>
#include <algorithm>
inline bool sfexaSideFullClear(int x0,int y0,int x1,int y1,uint32_t c0,uint32_t c1,uint32_t z0,uint32_t z1) {
    if(c0!=c1 || z0!=z1)return false;
    const int left=std::min(x0,x1),right=std::max(x0,x1);
    const int top=std::min(y0,y1),bottom=std::max(y0,y1);
    return (left==0 || left==-8) && (right==8192 || right==8184) &&
           (top==0 || top==-8) && (bottom==6656 || bottom==6648);
}
inline int sfexaSideClearX(int nativeX) {
    return nativeX<4096 ? nativeX : nativeX+172*16;
}
// GPT6: captured PRIM44 transition is two uniform black full-screen triangles.
// Coordinates here are host coordinates after the native HUD origin shift.
inline bool sfexaSideTransitionTriangle(const int* x,const int* y,const uint32_t* rgba) {
    if(rgba[0]!=rgba[1] || rgba[0]!=rgba[2] || (rgba[0]&0xffffffu))return false;
    unsigned corners=0;
    for(unsigned i=0;i<3;++i) {
        if((x[i]!=86*16 && x[i]!=598*16) || (y[i]!=0 && y[i]!=416*16))return false;
        corners|=1u<<((x[i]==598*16 ? 1u : 0u)+(y[i]==416*16 ? 2u : 0u));
    }
    // Three distinct rectangle corners, excluding degenerate/partial HUD draws.
    return corners==7 || corners==11 || corners==13 || corners==14;
}
