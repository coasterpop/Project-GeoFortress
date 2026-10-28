// GPT6: coordinate contract for the reduced framebuffer used by distortion.
// Original 512x416 ->128x128 copy: UV .5..511.5 / .5..415.5.
// Host-only surface: visible171x128, storage192x128; original copy starts21.5px.
#pragma once
namespace SfexaSideSnapshot {
constexpr unsigned width=171, height=128, pitch=192, page=944;
constexpr unsigned pages=(pitch/64)*(height/32);
constexpr float inset=21.5f;
constexpr float sourceInset=86.f;
constexpr float sourceSlope=511.f/128.f;
inline bool &copyPass() {static thread_local bool value=false;return value;}
// Preserve the original affine sampling, including its half-texel endpoints.
inline float sourceX(float hostX) {
    return .5f+(hostX-inset)*sourceSlope+sourceInset;
}
inline float sourceY(float destinationY) {
    return .5f+destinationY*(415.f/128.f);
}
// Convert original normalized128-wide texture coordinates to the new256-wide
// allocation. Existing center UVs remain centered without rescaling the scene.
inline float textureS(float originalS) {return (originalS*128.f+inset)/256.f;}
inline float hostX(float nativeX) {return nativeX+86.f;}
static_assert(page+pages<=1024,"private snapshot exceeds8MiB GS storage");
static_assert(page>=798+143,"private snapshot overlaps host depth");
}
