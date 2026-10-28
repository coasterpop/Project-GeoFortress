// GPT6: host-only gameplay post-effect geometry and private reduced surface.
#pragma once
namespace SfexaSideLight {
enum Pass { None, Downsample, Clear, Composite, AlphaComposite };
inline Pass &pass(){static thread_local Pass p=None;return p;}
constexpr unsigned page=956,width=342,pitch=384,height=256,pages=48;
static_assert(page+pages<=1024,"post-effect exceeds private8MiB GS storage");
static_assert(page>=944+12,"post-effect overlaps reduced menu snapshot");
struct Vertex {float x,s,q;};
inline Vertex remap(Vertex v,float slope,bool left,Pass mode) {
    if(mode==Clear){v.x*=342.f/256.f;return v;}
    const float old=v.x;
    const float sourceWidth=mode==Composite ? 256.f : 512.f;
    if(mode==Downsample)v.x+=left ? 0.f : 86.f;
    else v.x+=left ? -86.f : 86.f;
    const float inset=mode==Composite ? 43.f : 86.f;
    const float destinationInset=mode==Downsample ? 43.f : 0.f;
    const float source=v.s/v.q*sourceWidth+(v.x-old-destinationInset)*slope+inset;
    v.s=source/(sourceWidth*2.f)*v.q;
    return v;
}
}
