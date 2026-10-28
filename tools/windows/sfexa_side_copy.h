// GPT6: private host-texture provenance for expanded framebuffer side strips.
#pragma once
namespace SfexaSideCopy {
inline unsigned &baseOffset() { static thread_local unsigned value=0;return value; }
struct TransitionVertex { float x,s,q; };
inline TransitionVertex transitionVertex(TransitionVertex v,float slope) {
    const float target=v.x<342.f ? 0.f : 684.f;
    v.s=(v.s/v.q*512.f+(target-v.x)*slope+86.f)/1024.f*v.q;
    v.x=target;
    return v;
}
}
