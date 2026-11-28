// Unit test for SfexaEngine::Builder::hasCenteredFullScreenArt and sideExpand 4:3 centering.
#include <cassert>
#include <cmath>
#include <cstdio>
#include <memory>
#include <vector>

#include "runtime/gs/engine_frame.h"
#include "runtime/ps2_host_menu.h"

namespace ps2_host_menu
{
static bool s_side = true;
static bool s_filled = false;
bool sideExpansion() { return s_side; }
void sidesFilled(bool v) { s_filled = v; }
}

#include "sfexa_engine_builder.h"

namespace
{
using namespace engine_gfx;

Texture makePixelsTex(uint32_t w, uint32_t h, uint8_t alpha, uint32_t opaqueRows = 0u)
{
    Texture t;
    t.kind = Texture::Kind::Pixels;
    t.width = w;
    t.height = h;
    auto rgba = std::make_shared<std::vector<uint8_t>>(size_t(w) * h * 4u, 0u);
    const uint32_t rows = opaqueRows ? std::min(opaqueRows, h) : h;
    for (uint32_t y = 0; y < rows; ++y)
        for (uint32_t x = 0; x < w; ++x)
        {
            const size_t o = (size_t(y) * w + x) * 4u;
            (*rgba)[o + 0] = 200u;
            (*rgba)[o + 1] = 180u;
            (*rgba)[o + 2] = 160u;
            (*rgba)[o + 3] = alpha;
        }
    t.rgba = std::move(rgba);
    return t;
}

State makeMainState(uint32_t texIdx, bool textured, bool blend)
{
    State s;
    s.colorTarget = 0u;
    s.texture = texIdx;
    s.topology = Topology::Triangles;
    s.colorMask = 15u;
    s.textured = textured;
    s.texFunc = TexFunc::Modulate;
    s.textureAlpha = true;
    s.alphaTest = Compare::Always;
    s.markTest = MarkTest::Any;
    s.blend = blend;
    if (blend)
    {
        s.blendOp = BlendOp::Add;
        s.blendSrc = BlendFactor::Weight;
        s.blendDst = BlendFactor::OneMinusWeight;
        s.blendWeight = BlendWeight::SourceAlpha;
    }
    s.scissor[0] = 0u;
    s.scissor[1] = 0u;
    s.scissor[2] = 511u;
    s.scissor[3] = 415u;
    return s;
}

void pushQuad(Frame &f, uint32_t stateIdx, float x0, float y0, float x1, float y1,
              float s0, float t0, float s1, float t1, uint32_t rgba)
{
    const uint32_t first = uint32_t(f.vertices.size());
    Vertex v00{x0, y0, 0.0f, 1.0f, s0, t0, 1.0f, rgba};
    Vertex v10{x1, y0, 0.0f, 1.0f, s1, t0, 1.0f, rgba};
    Vertex v01{x0, y1, 0.0f, 1.0f, s0, t1, 1.0f, rgba};
    Vertex v11{x1, y1, 0.0f, 1.0f, s1, t1, 1.0f, rgba};
    f.vertices.push_back(v00);
    f.vertices.push_back(v10);
    f.vertices.push_back(v01);
    f.vertices.push_back(v10);
    f.vertices.push_back(v11);
    f.vertices.push_back(v01);
    f.draws.push_back({first, 6u, stateIdx, kNone});
}

Frame makeBaseFrame(std::vector<uint8_t> &meshWide)
{
    Frame f;
    f.targets.push_back({SfexaEngine::Builder::kMainTarget, 512u, 416u, false, 0.0f});
    f.display = {0u, 0u, 0u, 512u, 416u, 4.0f / 3.0f};
    f.states.push_back(makeMainState(kNone, false, false)); // state 0: wide mesh
    f.meshDraws.push_back({});
    meshWide = {1u};
    f.draws.push_back({0u, 3u, 0u, 0u});
    return f;
}
} // namespace

int main()
{
    using B = SfexaEngine::Builder;

    // 1. 56 tiles of 64x64 (0x202250 -> 0x2015A0 -> 0x275930), blend=true, vtxA=0x80, bottom row has 32 opaque rows.
    {
        std::vector<uint8_t> meshWide;
        Frame f = makeBaseFrame(meshWide);
        f.textures.push_back(makePixelsTex(64u, 64u, 255u, 64u)); // tex 0: full 64x64
        f.textures.push_back(makePixelsTex(64u, 64u, 255u, 32u)); // tex 1: bottom row 64x32
        const uint32_t stFull = uint32_t(f.states.size());
        f.states.push_back(makeMainState(0u, true, true));
        const uint32_t stBot = uint32_t(f.states.size());
        f.states.push_back(makeMainState(1u, true, true));
        for (int ty = 0; ty < 7; ++ty)
            for (int tx = 0; tx < 8; ++tx)
            {
                const float x0 = float(tx * 64), y0 = float(ty * 64);
                const float h = ty == 6 ? 32.0f : 64.0f;
                const float v1 = ty == 6 ? 0.5f : 1.0f;
                pushQuad(f, ty == 6 ? stBot : stFull, x0, y0, x0 + 64.0f, y0 + h, 0.0f, 0.0f, 1.0f, v1, 0x80808080u);
            }
        B b;
        b.meshWide_ = meshWide;
        b.sideExpand(f);
        assert(f.display.x == 86u && f.display.width == 512u && std::fabs(f.display.aspect - 4.0f / 3.0f) < 1e-4f);
        assert(!ps2_host_menu::s_filled);
    }

    // 2. 4 full-width 512x128 bands (blend=false) over widened world -> centered 4:3, NOT stretched.
    {
        std::vector<uint8_t> meshWide;
        Frame f = makeBaseFrame(meshWide);
        f.textures.push_back(makePixelsTex(512u, 128u, 255u));
        const uint32_t st = uint32_t(f.states.size());
        f.states.push_back(makeMainState(0u, true, false));
        for (int i = 0; i < 4; ++i)
            pushQuad(f, st, 0.0f, float(i * 128), 512.0f, float((i + 1) * 128), 0.0f, 0.0f, 1.0f, 1.0f, 0x80808080u);
        B b;
        b.meshWide_ = meshWide;
        b.sideExpand(f);
        assert(f.display.x == 86u && f.display.width == 512u && std::fabs(f.display.aspect - 4.0f / 3.0f) < 1e-4f);
        // Verify band vertices were shifted to middle (86..598), not stretched (0..684).
        assert(std::fabs(f.vertices[0].x - 86.0f) < 1e-3f && std::fabs(f.vertices[1].x - 598.0f) < 1e-3f);
    }

    // 3. Two-half 256x416 shutter (0x202CF0) closed over widened world -> centered 4:3.
    {
        std::vector<uint8_t> meshWide;
        Frame f = makeBaseFrame(meshWide);
        f.textures.push_back(makePixelsTex(256u, 512u, 255u));
        const uint32_t st = uint32_t(f.states.size());
        f.states.push_back(makeMainState(0u, true, true));
        pushQuad(f, st, 0.0f, 0.0f, 256.0f, 416.0f, 0.0f, 0.0f, 1.0f, 416.0f / 512.0f, 0x80808080u);
        pushQuad(f, st, 256.0f, 0.0f, 512.0f, 416.0f, 0.0f, 0.0f, 1.0f, 416.0f / 512.0f, 0x80808080u);
        B b;
        b.meshWide_ = meshWide;
        b.sideExpand(f);
        assert(f.display.x == 86u && f.display.width == 512u);
    }

    // 4. Ordinary gameplay: full-screen Target post-effect copy after wide mesh -> MUST stay 16:9!
    {
        std::vector<uint8_t> meshWide;
        Frame f = makeBaseFrame(meshWide);
        Texture tgt;
        tgt.kind = Texture::Kind::Target;
        tgt.width = 512u;
        tgt.height = 512u;
        tgt.target = 0u;
        f.textures.push_back(tgt);
        const uint32_t st = uint32_t(f.states.size());
        f.states.push_back(makeMainState(0u, true, false));
        pushQuad(f, st, 0.0f, 0.0f, 512.0f, 416.0f, 0.0f, 0.0f, 1.0f, 416.0f / 512.0f, 0x80808080u);
        B b;
        b.meshWide_ = meshWide;
        b.sideExpand(f);
        assert(f.display.x == 0u && f.display.width == 684u && std::fabs(f.display.aspect - 16.0f / 9.0f) < 1e-4f);
        assert(ps2_host_menu::s_filled);
    }

    // 5. Ordinary gameplay: translucent full-screen Pixels overlay (low tex alpha OR low vtx alpha) -> MUST stay 16:9!
    for (int mode = 0; mode < 2; ++mode)
    {
        std::vector<uint8_t> meshWide;
        Frame f = makeBaseFrame(meshWide);
        f.textures.push_back(makePixelsTex(256u, 256u, mode == 0 ? 128u : 255u));
        const uint32_t st = uint32_t(f.states.size());
        f.states.push_back(makeMainState(0u, true, true));
        pushQuad(f, st, 0.0f, 0.0f, 512.0f, 416.0f, 0.0f, 0.0f, 1.0f, 1.0f, mode == 0 ? 0x80808080u : 0x40808080u);
        B b;
        b.meshWide_ = meshWide;
        b.sideExpand(f);
        assert(f.display.x == 0u && f.display.width == 684u);
    }

    // 6. Character portrait (456x416, leaves x=456..512 uncovered) -> MUST stay 16:9!
    {
        std::vector<uint8_t> meshWide;
        Frame f = makeBaseFrame(meshWide);
        f.textures.push_back(makePixelsTex(64u, 64u, 255u));
        const uint32_t st = uint32_t(f.states.size());
        f.states.push_back(makeMainState(0u, true, true));
        pushQuad(f, st, 0.0f, 0.0f, 456.0f, 416.0f, 0.0f, 0.0f, 1.0f, 1.0f, 0x80808080u);
        B b;
        b.meshWide_ = meshWide;
        b.sideExpand(f);
        assert(f.display.x == 0u && f.display.width == 684u);
    }

    // 7. Full-screen Pixels backdrop FOLLOWED by a widened world mesh -> MUST stay 16:9!
    {
        Frame f;
        f.targets.push_back({SfexaEngine::Builder::kMainTarget, 512u, 416u, false, 0.0f});
        f.display = {0u, 0u, 0u, 512u, 416u, 4.0f / 3.0f};
        f.textures.push_back(makePixelsTex(512u, 512u, 255u));
        f.states.push_back(makeMainState(0u, true, false));
        f.states.push_back(makeMainState(kNone, false, false));
        pushQuad(f, 0u, 0.0f, 0.0f, 512.0f, 416.0f, 0.0f, 0.0f, 1.0f, 1.0f, 0x80808080u);
        f.meshDraws.push_back({});
        f.draws.push_back({0u, 3u, 1u, 0u});
        B b;
        b.meshWide_ = {1u};
        b.sideExpand(f);
        assert(f.display.x == 0u && f.display.width == 684u);
    }

    // 8. Partial vertical reveal (y=64..352) -> MUST stay 16:9!
    {
        std::vector<uint8_t> meshWide;
        Frame f = makeBaseFrame(meshWide);
        f.textures.push_back(makePixelsTex(512u, 512u, 255u));
        const uint32_t st = uint32_t(f.states.size());
        f.states.push_back(makeMainState(0u, true, true));
        pushQuad(f, st, 0.0f, 64.0f, 512.0f, 352.0f, 0.0f, 0.0f, 1.0f, 1.0f, 0x80808080u);
        B b;
        b.meshWide_ = meshWide;
        b.sideExpand(f);
        assert(f.display.x == 0u && f.display.width == 684u);
    }

    std::printf("test_centered_art: all 8 cases passed\n");
    return 0;
}
