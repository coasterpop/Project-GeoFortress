#pragma once

// Engine renderer, game side (SLUS_215.67): the engine's draw lists -> typed frames (runtime/gs/engine_frame.h).
//
// The engine's calls give the draw state (blend, alpha test, marks, masks, samplers) and the lists give vertex rows
// in the engine's own row layout; both become typed State fields and target-pixel vertices assembled into triangles /
// lines / points. Textures come from the engine's calls: texture records (bind 0x1A7B70, pixels taken at the record
// uploads 0x1AA5D0 / 0x1AA700), movie slots, sampled targets; each is decoded once into RGBA8 (cached by content).
// Render targets are host images keyed by engine identity: the draw environment's buffer (0x481650, set up by
// 0x101CF8) and the allocator-node buffers the effects set up (0x28A100 -> 0x1A2580). The frame start (0x1A1F10) and
// the display copy (0x1A23F0) are engine calls, not packets. Nothing goes to a GS front end; there is no GS memory.

#include "runtime/gs/engine_frame.h"
#include "sfexa_asset_image.h"
#include "sfexa_region.h"
#include "runtime/ps2_host_menu.h"
#include "runtime/gs/gs_scanout_options.h"
#include "ps2x/iop/state_io.h"

#include <algorithm>
#include <array>
#include <bit>
#include <chrono>
#include <cstdint>
#include <cstdio>
#include <cmath>
#include <cstring>
#include <functional>
#include <map>
#include <mutex>
#include <string>
#include <memory>
#include <unordered_map>
#include <unordered_set>
#include <vector>

namespace SfexaEngine
{
using engine_gfx::BlendFactor;
using engine_gfx::BlendOp;
using engine_gfx::BlendWeight;
using engine_gfx::Compare;
using engine_gfx::MarkTest;
using engine_gfx::MarkWrite;
using engine_gfx::DepthTest;
using engine_gfx::FramePhase;
using engine_gfx::PhaseRange;
using engine_gfx::PhaseRanges;
using engine_gfx::Draw;
using engine_gfx::Frame;
using engine_gfx::Target;
using engine_gfx::Vertex;
using engine_gfx::kNone;
using engine_gfx::State;
using engine_gfx::Stats;
using engine_gfx::TexFunc;
using engine_gfx::Texture;
using engine_gfx::Topology;
using engine_gfx::Wrap;

inline uint64_t hashBytes(const uint8_t *p, size_t n, uint64_t h = 0x84222325cbf29ce4ull)
{
    size_t i = 0;
    for (; i + 8 <= n; i += 8)
    {
        uint64_t w;
        std::memcpy(&w, p + i, 8);
        h = (h ^ w) * 0x100000001b3ull;
        h ^= h >> 29;
    }
    for (; i < n; ++i)
        h = (h ^ p[i]) * 0x100000001b3ull;
    return h ^ (h >> 31);
}
inline uint64_t mix(uint64_t h, uint64_t v)
{
    h = (h ^ v) * 0x9E3779B97F4A7C15ull;
    return h ^ (h >> 32);
}

using SfexaAsset::Texel;
using SfexaAsset::bitsPerPixel;
using SfexaAsset::indexed;
using SfexaAsset::texelOf;

// A texture source: rows of `width` pixels in `format` (index images: one byte per index).
struct Source
{
    Texel format = Texel::None;
    uint32_t width = 0, height = 0;
    std::shared_ptr<const std::vector<uint8_t>> owned;          // upload bytes
    const uint8_t *data = nullptr;                              // engine record bytes (guest RAM)
    size_t bytes = 0;
    uint64_t hash = 0;
    const uint8_t *ptr() const { return owned ? owned->data() : data; }
};

struct Approx
{
    uint64_t partialMask = 0, regionWrap = 0, clutMiss = 0, texMiss = 0, convertMiss = 0, prim7 = 0,
             target16 = 0, targetMiss = 0, alphaOver = 0, blendOnePlus = 0, alphaFailWrite = 0, partialAlpha = 0,
             texFuncOther = 0;
};

// How an engine texture bind samples, from its call's arguments: the texture function (0 modulate, 1 replace,
// others counted), bilinear filtering; an explicit bind (a target, a movie frame) also names the log2 size and the
// format code of what it samples.
struct BindArgs
{
    uint32_t texFunc = 0, linear = 0;
    uint32_t widthLog2 = 0, heightLog2 = 0, format = 0;
};

class Builder
{
    struct Ctx;

public:
    void init(const uint8_t *rdram) { rdram_ = rdram; }
    // Capture only (paraLLEl-GS / software GS): the uploads are kept for savestates, no list replays them.
    bool captureOnly = false;

    // The engine's draw environment setup (0x101CF8: environment, colour format, width, height, depth test, depth
    // format, clear), once at boot. The fields keep the game's own call when the setup is not seen (a loaded state).
    void environment(uint32_t env, uint32_t colorFormat, uint32_t width, uint32_t height, uint32_t depthTest,
                     uint32_t depthFormat, uint32_t clear)
    {
        Environment e;
        const Texel t = texelOf(colorFormat);
        e.alpha = t != Texel::Rgb24;
        e.color16 = t == Texel::Rgba16;
        e.width = std::clamp(width, 16u, 1024u), e.height = std::clamp(height, 16u, 1024u);
        e.depthTest = uint8_t(depthTest & 3u);
        e.depthBits = depthFormat == 0x30u ? 32u : depthFormat == 0x31u ? 24u : 16u;
        e.clear = clear != 0;
        envCfg_ = e;
        std::fprintf(stderr, "[engine] draw environment %08x: %ux%u, %s colour, depth test %u, %u-bit depth, clear %d\n",
                     env & 0x1FFFFFFFu, e.width, e.height, e.alpha ? (e.color16 ? "16-bit" : "32-bit") : "24-bit",
                     unsigned(e.depthTest), e.depthBits, int(e.clear));
    }

    // Start of a frame list. `env`: the engine's double-buffer draw environment (0x481650); `envSent`: how many times
    // 0x1A1F10 sent it since the last frame list (each send restores both contexts to the environment: the main
    // buffer, all channels written, its depth test and format, the origin at the buffer's centre, a full-buffer
    // scissor, no alpha test, attributes from the primitive) and clears the main buffer. The display is the main
    // buffer, `width` x `height` (0x1A1F10's display size; the engine copies the main buffer 1:1 into its display
    // buffer at 0x1A23F0).
    void beginFrame(uint32_t env, uint32_t envSent, uint32_t width, uint32_t height)
    {
        env_ = env && inRam(env, 0x300) ? env : 0u;
        displayW_ = width, displayH_ = height;
        if (!env_ || !envSent)
            return;
        const Environment &e = envCfg_;
        for (Ctx &c : ctx_)
        {
            c.target = kMainTarget, c.targetWidth = kMainWidth, c.targetHeight = kMainHeight;
            c.targetAlpha = e.alpha;
            if (e.color16)
                ++approx_.target16;
            c.colorMask = 15, c.alphaBits = 0xFF;
            c.depthBits = e.depthBits;
            c.depthWrite = true;
            c.ox = 2048.0f - float(e.width / 2u), c.oy = 2048.0f - float(e.height / 2u);
            c.scissor[0] = 0, c.scissor[1] = 0, c.scissor[2] = uint16_t(e.width - 1u), c.scissor[3] = uint16_t(e.height - 1u);
            c.alphaTest = Compare::Always, c.alphaRef = 0.0f, c.markTest = MarkTest::Any;
            c.depthOn = true, c.depthTest = e.depthTest;
        }
        attrFromPrim_ = true;
        dirty_ = true;
        clearMain();
    }

    // An allocator-node buffer the engine set up as a target (0x28A100 desc, node, width, format): its descriptor
    // value names it from here on.
    void nodeTarget(uint64_t value, uint32_t node, uint32_t width, uint32_t format)
    {
        const uint32_t w = std::clamp(width, 16u, 1024u);
        const Texel t = texelOf(format);
        if (t == Texel::Rgba16)
            ++approx_.target16;
        targets_[uint32_t(value)] = {kNodeTarget | uint64_t(node) << 1, w, w, t != Texel::Rgb24};
    }

    // The engine sets context `sel`'s target (0x1A2580 sel, desc): the main buffer, an allocator-node buffer, or (set
    // by the glow passes 0x28ACE0 / 0x28B760, `glow`) their buffer. Setting a target writes all its channels.
    void setTarget(uint32_t sel, uint64_t value, bool glow)
    {
        Ctx &c = ctx_[sel & 1u];
        const TargetInfo t = targetOf(value, glow);
        c.target = t.key, c.targetWidth = t.width, c.targetHeight = t.height;
        c.targetAlpha = t.alpha;
        c.colorMask = 15, c.alphaBits = 0xFF;
        ++texStats_.targetSets;
        dirty_ = true;
    }

    // ---- The engine's draw state calls (0x198D70 .. 0x1996E0). `sel`: context 0 / 1, 2 = both.
    // 0x198D70: the default state (0x198BA0's block: blend source over target by source alpha, no mark, alpha test
    // greater than 0, depth greater-equal, fog colour white, attributes from the attribute call, wrap clamp (context
    // 1)); its masks / scissors follow as their own calls.
    void restoreDefaults()
    {
        for (Ctx &c : ctx_)
        {
            setBlend(c, 0, 1, 0, 1, 0x80);
            c.markSet = false;
            c.alphaTest = Compare::Greater, c.alphaRef = 0.0f, c.markTest = MarkTest::Any;
            c.depthOn = true, c.depthTest = 2;
        }
        ctx_[0].wrapU = ctx_[0].wrapV = Wrap::Clamp;
        fogColor_ = 0xFFFFFF;
        attrFromPrim_ = false;
        dirty_ = true;
        ++stateCalls_;
    }
    // 0x198E40 (sel, test, no write) / 0x198F70 (both): depth test 0 never, 1 always, 2 greater-equal, 3 greater.
    void depth(uint32_t sel, uint32_t test, bool noWrite)
    {
        forCtx(sel, [&](Ctx &c) { c.depthOn = true, c.depthTest = uint8_t(test & 3u), c.depthWrite = !noWrite; });
    }
    // 0x1990C0 (sel, a, b, w, d, fix): the engine's blend call, colour = (a - b) * w + d with a / b / d one of 0
    // source, 1 target, 2 zero and the weight w 0 source alpha, 1 target alpha, 2 fix / 128.
    void blend(uint32_t sel, uint32_t a, uint32_t b, uint32_t w, uint32_t d, uint32_t fix)
    {
        forCtx(sel, [&](Ctx &c) { setBlend(c, a, b, w, d, fix); });
    }
    // 0x199180 (sel, preset) / 0x199200 (preset, both): one of the engine's blend presets (table 0x3CF620: a, b, w, d
    // in 2-bit fields, fix in the high word).
    void blendPreset(uint32_t sel, uint32_t preset)
    {
        if (preset >= 4u)
            return;
        const uint64_t v = load<uint64_t>(kBlendPresets + preset * 8u);
        blend(sel, uint32_t(v & 3u), uint32_t((v >> 2) & 3u), uint32_t((v >> 4) & 3u), uint32_t((v >> 6) & 3u), uint32_t((v >> 32) & 0xFFu));
    }
    // 0x1992B0 (sel, on, compare, ref, fail): draw where alpha <compare> ref / 128 (compares as engine_gfx::Compare);
    // fail: what a failing pixel still writes (the game passes 0: nothing).
    void alphaTest(uint32_t sel, bool on, uint32_t test, uint32_t ref, uint32_t fail)
    {
        if (on && (fail & 3u))
            ++approx_.alphaFailWrite;
        forCtx(sel, [&](Ctx &c) { c.alphaTest = on ? Compare(test & 7u) : Compare::Always, c.alphaRef = float(ref & 0xFFu) / 128.0f; });
    }
    // 0x199380 (sel, on, mode): draw only over marked (mode 1) / unmarked (mode 0) pixels.
    void markTest(uint32_t sel, bool on, uint32_t mode)
    {
        forCtx(sel, [&](Ctx &c) { c.markTest = !on ? MarkTest::Any : (mode & 1u) ? MarkTest::Marked : MarkTest::Unmarked; });
    }
    // 0x199420 (on): the draws mark the pixels they write (both contexts).
    void markWrites(bool on) { forCtx(2, [&](Ctx &c) { c.markSet = on; }); }
    // 0x199480 (r, g, b).
    void fogColor(uint32_t r, uint32_t g, uint32_t b)
    {
        fogColor_ = (r & 0xFFu) | (g & 0xFFu) << 8 | (b & 0xFFu) << 16;
        dirty_ = true;
        ++stateCalls_;
    }
    // 0x1994D0 (sel, x, y, width, height).
    void scissor(uint32_t sel, uint32_t x, uint32_t y, uint32_t w, uint32_t h)
    {
        forCtx(sel, [&](Ctx &c) { c.scissor[0] = uint16_t(x & 0x7FF), c.scissor[1] = uint16_t(y & 0x7FF),
                                  c.scissor[2] = uint16_t((x + w - 1u) & 0x7FF), c.scissor[3] = uint16_t((y + h - 1u) & 0x7FF); });
    }
    // 0x199560 (sel, u, v): 0 repeat, 1 clamp (2 / 3, a clamp / repeat inside a sub-rectangle: not used by the game,
    // counted, drawn clamped).
    void wrap(uint32_t sel, uint32_t u, uint32_t v)
    {
        if ((u & 3u) >= 2u || (v & 3u) >= 2u)
            ++approx_.regionWrap;
        forCtx(sel, [&](Ctx &c) { c.wrapU = (u & 3u) ? Wrap::Clamp : Wrap::Repeat, c.wrapV = (v & 3u) ? Wrap::Clamp : Wrap::Repeat; });
    }
    // 0x1995F0 (sel, r, g, b, a) / 0x1996E0 (r, g, b, a, both): the bits each channel writes (alpha 7F: the alpha
    // is written, the pixel's mark kept).
    void colorWrite(uint32_t sel, uint32_t r, uint32_t g, uint32_t b, uint32_t a)
    {
        const uint32_t bits = (r & 0xFFu) | (g & 0xFFu) << 8 | (b & 0xFFu) << 16 | (a & 0xFFu) << 24;
        forCtx(sel, [&](Ctx &c) { c.colorMask = maskOf(bits), c.alphaBits = uint8_t(bits >> 24); });
    }

    // ---- Primitives.
    // 0x1A7A90 (attributes): the attributes of the engine's direct draws (bits: 3 gouraud, 4 textured, 5 fog,
    // 6 blend, 7 antialias, 8 UV, 9 context).
    void attributes(uint32_t v)
    {
        prmode_ = v & 0x7FFu;
        dirty_ = true;
        ++stateCalls_;
    }
    // 0x1A7A60 (attributes): the attributes the engine gives its vertex programs (0x12E920 starts with 0x18); a
    // program applies them in its setup.
    void materialAttributes(uint32_t v) { material_ = v & 0x7FFu; }
    void setupAttributes()
    {
        prmode_ = material_;
        dirty_ = true;
    }
    // The primitive type (and attributes, when the draw environment takes them from it) of the next vertices.
    void primitive(uint64_t v)
    {
        prim_ = v & 0x7FFu, queued_ = 0, dirty_ = true;
    }
    // Screen vertices an engine call wrote in its own row layout: per vertex (ST: s, t, q floats), RGBA words,
    // XYZF (x, y 12.4 with the 2048 offset, z in bits 4..27 of word 2, fog in bits 4..11 of word 3, word 3 bit 15 =
    // no kick).
    enum class Rows : uint8_t { StRgbaXyz, RgbaXyz };
    void screenRows(uint32_t prim, Rows layout, const uint32_t (*rows)[4], uint32_t vertices)
    {
        const uint32_t vertStart = uint32_t(frame_.vertices.size());
        const bool trackSpan = overlay_ && curOverlayAnchor_ != kNone;
        primitive(prim);
        const uint32_t per = layout == Rows::StRgbaXyz ? 3u : 2u;
        for (uint32_t v = 0; v < vertices; ++v)
        {
            const uint32_t (*r)[4] = rows + v * per;
            if (layout == Rows::StRgbaXyz)
            {
                q_ = std::bit_cast<float>(r[0][2]);
                st_ = uint64_t(r[0][0]) | uint64_t(r[0][1]) << 32;
                ++r;
            }
            rgbaq_ = uint64_t(r[0][0] & 0xFFu) | uint64_t(r[0][1] & 0xFFu) << 8 | uint64_t(r[0][2] & 0xFFu) << 16 |
                     uint64_t(r[0][3] & 0xFFu) << 24 | uint64_t(std::bit_cast<uint32_t>(q_)) << 32;
            vertex(r[1][0] & 0xFFFFu, r[1][1] & 0xFFFFu, (r[1][2] >> 4) & 0xFFFFFFu, uint8_t(r[1][3] >> 4),
                   !((r[1][3] >> 15) & 1u));
        }
        if (trackSpan)
        {
            const uint32_t vertEnd = uint32_t(frame_.vertices.size());
            if (vertEnd > vertStart)
            {
                auto &spans = frame_.interp.overlaySpans;
                if (!spans.empty() && spans.back().anchorIdx == curOverlayAnchor_ &&
                    spans.back().firstVert + spans.back().vertCount == vertStart)
                    spans.back().vertCount += (vertEnd - vertStart);
                else
                    spans.push_back({vertStart, vertEnd - vertStart, curOverlayAnchor_});
            }
        }
        ++screenDraws_;
    }
    // Screen draws over the world (enemy gauges projected from their actor, sfexa_native_list.cpp): with 16:9 they
    // keep the 4:3 coordinates but are not cut at the 4:3 middle, so they follow their object into the side columns.
    void worldOverlay(bool on, uint32_t anchorIdx = kNone)
    {
        if (on != overlay_)
            flushDraw(), overlay_ = on;
        curOverlayAnchor_ = on ? anchorIdx : kNone;
    }
    void centeredArt() { centeredArt_ = true; }

private:
    static constexpr uint32_t kBlendPresets = sfexa_region::addr(0x3CF620u); // 4 blend presets (0x198AE0 builds their blocks)

    template <typename F>
    void forCtx(uint32_t sel, F &&f)
    {
        if (sel >= 2u)
            f(ctx_[0]), f(ctx_[1]);
        else
            f(ctx_[sel]);
        dirty_ = true;
        ++stateCalls_;
    }

    // Channel write mask from the bits each channel writes (R in bits 0..7 ... A in 24..31).
    uint8_t maskOf(uint32_t bits)
    {
        uint8_t mask = 0;
        for (uint32_t ch = 0; ch < 4; ++ch)
        {
            const uint32_t b = (bits >> (ch * 8)) & 0xFFu;
            if (b)
                mask |= uint8_t(1u << ch);
            if (ch < 3u && b && b != 0xFFu) // alpha: buildState (the mark kept)
                ++approx_.partialMask;
        }
        // The partial masks seen (bits written, with the target format): which ones the game uses.
        if (mask && bits != 0xFFFFFFFFu && ((bits & 0xFFu) % 0xFFu || ((bits >> 8) & 0xFFu) % 0xFFu ||
                                            ((bits >> 16) & 0xFFu) % 0xFFu || (bits >> 24) % 0xFFu))
            ++partialSeen_[bits];
        return mask;
    }

    // The engine's blend (a - b) * w + d as a standard blend equation: per side (source, target) its factor is
    // [d is it] + ([a is it] - [b is it]) * w; a negative factor becomes the operation's sign.
    void setBlend(Ctx &c, uint32_t a, uint32_t b, uint32_t w, uint32_t d, uint32_t fix)
    {
        a &= 3u, b &= 3u, w &= 3u, d &= 3u;
        struct Side
        {
            BlendFactor factor;
            bool negative;
        };
        auto side = [&](uint32_t who) -> Side {
            const int one = d == who ? 1 : 0, weight = (a == who ? 1 : 0) - (b == who ? 1 : 0);
            if (weight == 0)
                return {one ? BlendFactor::One : BlendFactor::Zero, false};
            if (one == 0)
                return {BlendFactor::Weight, weight < 0};
            if (weight < 0)
                return {BlendFactor::OneMinusWeight, false};
            ++approx_.blendOnePlus; // 1 + w: not one of the factors (the game does not use it)
            return {BlendFactor::One, false};
        };
        const Side src = side(0u), dst = side(1u);
        c.blendSrc = src.factor, c.blendDst = dst.factor;
        c.blendOp = src.negative == dst.negative ? BlendOp::Add : src.negative ? BlendOp::ReverseSubtract : BlendOp::Subtract;
        if (src.negative && dst.negative)
            c.blendSrc = c.blendDst = BlendFactor::Zero;
        c.blendWeight = w == 0u ? BlendWeight::SourceAlpha : w == 1u ? BlendWeight::TargetAlpha : BlendWeight::Constant;
        c.blendConstant = w == 2u ? float(fix & 0xFFu) / 128.0f : 1.0f;
    }

    static constexpr uint64_t kMainTarget = 0x4D41494E00000000ull; // the draw environment's buffer
    static constexpr uint64_t kNodeTarget = 0x4E4F444500000000ull; // | allocator node << 1
    static constexpr uint64_t kDisplayTarget = 0x4449535000000000ull; // the environment's display buffer (+0x1D0)
    static constexpr uint64_t kGlowTarget = 0x474C4F5700000000ull; // | descriptor << 1: the glow passes' buffer
    static constexpr uint64_t kNoTarget = 0;
    static constexpr uint32_t kMainWidth = 512, kMainHeight = 512; // 0x1A2050: 512 x 416 buffer, sampled 512 x 512

    // A target of the engine: its identity, size, whether it keeps alpha.
    struct TargetInfo
    {
        uint64_t key = kNoTarget;
        uint32_t width = kMainWidth, height = kMainHeight;
        bool alpha = true;
    };
    // The engine's target descriptors (the engine passes them by value, as copies), by their producer: the
    // environment's draw buffer (0x1A24E0: +0x60 / +0xE0) and display buffer (0x1A2490: +0x1D0 / +0x250) in the
    // environment's colour format, an allocator-node buffer (0x28A100), the glow passes' buffer (0x28ACE0 / 0x28B760
    // put a 256 x 256 RGB buffer over the environment's depth buffer; `glow`: set by them).
    TargetInfo targetOf(uint64_t value, bool glow = false)
    {
        const uint32_t v = uint32_t(value);
        if (env_ && (v == uint32_t(load<uint64_t>(env_ + 0x60)) || v == uint32_t(load<uint64_t>(env_ + 0xE0))))
            return {kMainTarget, kMainWidth, kMainHeight, envCfg_.alpha};
        if (env_ && (v == uint32_t(load<uint64_t>(env_ + 0x1D0)) || v == uint32_t(load<uint64_t>(env_ + 0x250))))
            return {kDisplayTarget, kMainWidth, kMainHeight, envCfg_.alpha};
        if (auto it = targets_.find(v); it != targets_.end())
            return it->second;
        if (glow)
            return targets_[v] = {kGlowTarget | uint64_t(v) << 1, 256u, 256u, false};
        ++unknownTargets_[v];
        return {};
    }

    // The swap copy (0x1A1880): the draw buffer's colour (no alpha), filtered, 1:1 over its 512 x 416 area (texture
    // coordinates (1/1024, 1/1024)-(0.99902, 0.81152) of 512 x 512) into the display buffer, vertex colour neutral.
    void displayCopy()
    {
        const uint64_t lookup = mix(kMainTarget ^ 0xD15Bu, 0x5A4Bu);
        uint32_t texIndex;
        if (auto it = textureIdx_.find(lookup); it != textureIdx_.end())
            texIndex = it->second.index;
        else
        {
            Texture tex;
            tex.width = kMainWidth, tex.height = kMainHeight;
            tex.kind = Texture::Kind::Target;
            tex.target = targetIndex(kMainTarget, kMainWidth, kMainHeight, false);
            tex.constantAlpha = true;
            tex.alpha = 1.0f;
            texIndex = uint32_t(frame_.textures.size());
            frame_.textures.push_back(std::move(tex));
            textureIdx_[lookup] = {texIndex};
        }
        State st;
        st.topology = Topology::Triangles;
        st.colorTarget = targetIndex(kDisplayTarget, kMainWidth, kMainHeight, false);
        st.colorMask = 7;
        st.textured = true;
        st.texture = texIndex;
        st.texFunc = TexFunc::Modulate;
        st.textureAlpha = false;
        st.linearMag = st.linearMin = true;
        st.wrapU = st.wrapV = Wrap::Clamp;
        st.scissor[0] = 0, st.scissor[1] = 0, st.scissor[2] = 511, st.scissor[3] = 415;
        const float s0 = 1.0f / 1024.0f, t0 = 1.0f / 1024.0f, s1 = 0.99902344f, t1 = 0.81152344f;
        const uint32_t rgba = 0x80808080u, first = uint32_t(frame_.vertices.size());
        auto put = [&](float x, float y, float s, float t) { frame_.vertices.push_back({x, y, 0.0f, 1.0f, s, t, 1.0f, rgba}); };
        put(-0.5f, -0.5f, s0, t0), put(511.5f, -0.5f, s1, t0), put(-0.5f, 415.5f, s0, t1);
        put(511.5f, -0.5f, s1, t0), put(511.5f, 415.5f, s1, t1), put(-0.5f, 415.5f, s0, t1);
        frame_.draws.push_back({first, 6u, stateIndex(st)});
        if (trackPhases_)
            drawPhases_.push_back(uint8_t(FramePhase::DisplayCopy));
        curState_ = kNone;
        dirty_ = true;
        ++texStats_.displayCopies;
    }

    // The draw environment's clear (0x1A1F10 with the setup's clear on): the main buffer black, alpha 0, depth 0.
    void clearMain()
    {
        flushDraw();
        if (!envCfg_.clear)
            return;
        const Ctx &c = ctx_[0];
        State st;
        st.topology = Topology::Triangles;
        st.colorTarget = targetIndex(kMainTarget, kMainWidth, kMainHeight, false);
        st.colorMask = c.targetAlpha ? c.colorMask : uint8_t(c.colorMask & 7u);
        st.depthWrite = c.depthWrite;
        if (st.depthWrite)
            st.depthTarget = targetIndex(kMainTarget | 1u, kMainWidth, kMainHeight, true);
        std::copy(std::begin(c.scissor), std::end(c.scissor), st.scissor);
        const float x1 = float(envCfg_.width), y1 = float(envCfg_.height);
        const uint32_t first = uint32_t(frame_.vertices.size());
        auto put = [&](float x, float y) { frame_.vertices.push_back({x, y, 0.0f, 1.0f, 0.0f, 0.0f, 1.0f, 0u}); };
        put(0.0f, 0.0f), put(x1, 0.0f), put(0.0f, y1), put(x1, 0.0f), put(x1, y1), put(0.0f, y1);
        frame_.draws.push_back({first, 6u, stateIndex(st)});
        if (trackPhases_)
            drawPhases_.push_back(uint8_t(FramePhase::FrameStart));
        curState_ = kNone;
        dirty_ = true;
        ++texStats_.clears;
    }

public:

    void setTrackPhases(bool on)
    {
        trackPhases_ = on;
        if (!on)
        {
            curDrawPhase_ = 0u;
            drawPhases_.clear();
        }
        else if (drawPhases_.size() < frame_.draws.size())
        {
            drawPhases_.resize(frame_.draws.size(), 0u);
        }
    }

    void setDrawPhase(uint8_t phase)
    {
        if (!trackPhases_)
            return;
        if (phase != curDrawPhase_)
        {
            flushDraw();
            curDrawPhase_ = phase;
        }
    }

    // End of the engine's frame list: the frame goes to the renderer. `copied`: the engine swapped since the last
    // list (0x1A23F0 sends 0x1A1880's packet: the draw buffer as one 512 x 416 sprite into the display buffer).
    void endFrame(bool copied)
    {
        flushDraw();
        if (copied && displayW_ && displayH_)
            displayCopy();
        Frame &f = frame_;
        // Display: the display buffer.
        if (displayW_ && displayH_)
            f.display = {targetIndex(kDisplayTarget, kMainWidth, kMainHeight, false), 0u, 0u, std::min(displayW_, kMainWidth),
                         std::min(displayH_, kMainHeight), 4.0f / 3.0f};
        if (ps2_host_menu::sideExpansion())
            sideExpand(f);
        finalizePhaseRanges(f);
        if (f.rmv.active || f.interp.valid)
            finalizeRmvBoundaries(f);
        if (f.interp.valid)
        {
            f.interp.last3dDrawIdx = f.rmv.last3dDrawIdx;
            f.interp.firstHudDrawIdx = f.rmv.firstHudDrawIdx;
            f.interp.hasExplicitPhase = f.rmv.hasExplicitPhase;
            bool hasTerrain = false;
            for (const Draw &d : f.draws)
            {
                if (d.mesh != kNone && d.mesh < f.meshDraws.size() && f.meshDraws[d.mesh].fns[0][0] == 214u)
                {
                    hasTerrain = true;
                    break;
                }
            }
            f.interp.hasWorldTerrain = hasTerrain;
            if (!f.rmv.active)
            {
                f.rmv.last3dDrawIdx = kNone;
                f.rmv.firstHudDrawIdx = kNone;
                f.rmv.hasExplicitPhase = false;
            }
        }
        drawPhases_.clear();
        curDrawPhase_ = 0u;
        trackPhases_ = false;
        f.serial = ++serial_;
        stats_.vertices += f.vertices.size();
        stats_.draws += f.draws.size();
        stats_.states += f.states.size();
        stats_.textures += f.textures.size();
        ++stats_.frames;
        auto out = std::make_shared<Frame>(std::move(frame_));
        frame_ = {};
        overlayDraws_.clear();
        meshWide_.clear();
        centeredArt_ = false;
        // Stage 19S-1 (T2-4): Pre-reserve from clamped smoothed high-water marks so transient dips never
        // trigger repeated geometric reallocations on the next dense frame, while relaxing gently every 300 frames.
        const bool relaxHw = (serial_ % 300u) == 0u;
        const auto roomHw = [relaxHw](auto &v, size_t n, size_t &hw, size_t cap) {
            const size_t want = std::min(cap, n + n / 8u);
            if (want > hw)
                hw = want;
            else if (relaxHw)
                hw = std::max(want, (hw * 7u) / 8u);
            if (hw > 0u)
                v.reserve(hw);
        };
        roomHw(frame_.vertices, out->vertices.size(), frameCapHw_.vertices, 262144u);
        roomHw(frame_.draws, out->draws.size(), frameCapHw_.draws, 262144u);
        roomHw(frame_.states, out->states.size(), frameCapHw_.states, 65536u);
        roomHw(frame_.targets, out->targets.size(), frameCapHw_.targets, 256u);
        roomHw(frame_.textures, out->textures.size(), frameCapHw_.textures, 16384u);
        roomHw(frame_.corners, out->corners.size(), frameCapHw_.corners, 2097152u);
        roomHw(frame_.meshes, out->meshes.size(), frameCapHw_.meshes, 16384u);
        roomHw(frame_.consts, out->consts.size(), frameCapHw_.consts, 2097152u);
        roomHw(frame_.meshDraws, out->meshDraws.size(), frameCapHw_.meshDraws, 262144u);
        if (frameCapHw_.draws > drawPhases_.capacity())
            drawPhases_.reserve(frameCapHw_.draws);
        if (frameCapHw_.meshDraws > meshWide_.capacity())
            meshWide_.reserve(frameCapHw_.meshDraws);
        if (!out->pt.drawMeta.empty() || frameCapHw_.ptDrawMeta > 0u)
            roomHw(frame_.pt.drawMeta, out->pt.drawMeta.size(), frameCapHw_.ptDrawMeta, 262144u);
        if (!out->pt.dynLights.empty() || frameCapHw_.ptDynLights > 0u)
            roomHw(frame_.pt.dynLights, out->pt.dynLights.size(), frameCapHw_.ptDynLights, 4096u);
        if (!out->rmv.boneMatrices.empty() || frameCapHw_.rmvBones > 0u)
            roomHw(frame_.rmv.boneMatrices, out->rmv.boneMatrices.size(), frameCapHw_.rmvBones, 65536u);
        if (!out->interp.overlays3D.empty() || frameCapHw_.overlays3D > 0u)
            roomHw(frame_.interp.overlays3D, out->interp.overlays3D.size(), frameCapHw_.overlays3D, 4096u);
        if (!out->interp.overlaySpans.empty() || frameCapHw_.overlaySpans > 0u)
            roomHw(frame_.interp.overlaySpans, out->interp.overlaySpans.size(), frameCapHw_.overlaySpans, 4096u);
        curOverlayAnchor_ = kNone;
        targetIdx_.clear();
        textureIdx_.clear();
        stateIdx_.clear();
        dirty_ = true;
        sink(std::move(out));
        // Captures of lists that were never replayed (dropped frames).
        for (auto it = history_.begin(); it != history_.end();)
            if (serial_ - it->second.serial > 120u)
                it = history_.erase(it);
            else
                ++it;
        if (serial_ % 600u == 0u)
            evictDecoded();
    }

    static bool diagLog()
    {
        static const bool on = [] {
            const char *v = std::getenv("PS2X_DIAG_LOG");
            return v && v[0] && v[0] != '0';
        }();
        return on;
    }

    void report()
    {
        const Stats r = engine_gfx::stats();
        if (r.gpuFrames)
        {
            // Since the last report too (the scene of the moment), and over the run.
            static uint64_t lastFrames = 0;
            static double lastMs = 0.0;
            const uint64_t n = r.gpuFrames - lastFrames;
            std::fprintf(stderr, "[engine:gputime] %.3f ms per frame since the last report (%llu frames); run %.3f avg, %.3f max\n",
                         n ? (r.gpuMs - lastMs) / double(n) : 0.0, (unsigned long long)n, r.gpuMs / double(r.gpuFrames), r.maxGpuMs);
            lastFrames = r.gpuFrames, lastMs = r.gpuMs;
        }
        if (!diagLog())
        {
            static uint64_t lastErrSum = 0;
            const uint64_t errSum = approx_.texMiss + approx_.clutMiss + approx_.convertMiss + approx_.targetMiss + r.dropped;
            if (errSum > lastErrSum)
            {
                lastErrSum = errSum;
                std::fprintf(stderr, "[engine:warn] misses: tex=%llu clut=%llu conv=%llu target=%llu dropped=%llu\n",
                             (unsigned long long)approx_.texMiss, (unsigned long long)approx_.clutMiss,
                             (unsigned long long)approx_.convertMiss, (unsigned long long)approx_.targetMiss,
                             (unsigned long long)r.dropped);
            }
            return;
        }
        const double frames = std::max<double>(1.0, double(stats_.frames));
        std::fprintf(stderr,
                     "[engine] frames %llu: per frame %.0f vertices, %.1f draws, %.1f states, %.1f textures (decoded %llu); build %.2f ms avg %.2f max; renderer %.2f ms avg %.2f max, "
                     "%llu uploads %.1f MB, target copies %llu, fills %llu, table images %llu, in-place target reads %llu, two-pass mark draws %llu, one-pass rectangle sets %llu, weight-above-1 draws %llu (%llu groups), mark plane switches %llu, %llu cached, "
                     "%llu dropped\n",
                     (unsigned long long)stats_.frames, stats_.vertices / frames, stats_.draws / frames, stats_.states / frames,
                     stats_.textures / frames, (unsigned long long)stats_.decoded,
                     stats_.buildMs / frames, stats_.buildMaxMs, r.frames ? r.recordMs / double(r.frames) : 0.0, r.maxRecordMs,
                     (unsigned long long)r.uploads, double(r.uploadBytes) / 1048576.0, (unsigned long long)r.targetCopies, (unsigned long long)r.fills, (unsigned long long)r.tableImages,
                     (unsigned long long)r.targetReads, (unsigned long long)r.splitDraws, (unsigned long long)r.sumDraws, (unsigned long long)r.overshootDraws,
                     (unsigned long long)r.overshootGroups, (unsigned long long)r.markPlaneSwitches,
                     (unsigned long long)r.cachedTextures, (unsigned long long)r.dropped);
        std::fprintf(stderr,
                     "[engine] approximations: partial colour mask %llu, partial alpha mask %llu, region wrap %llu, 16-bit target %llu, "
                     "prim 7 %llu, texture alpha above 1 %llu, blend 1 + w %llu, alpha test fail writes %llu, other texture function %llu; "
                     "misses: texture %llu, palette %llu, conversion %llu, target %llu\n",
                     (unsigned long long)approx_.partialMask, (unsigned long long)approx_.partialAlpha, (unsigned long long)approx_.regionWrap,
                     (unsigned long long)approx_.target16, (unsigned long long)approx_.prim7, (unsigned long long)approx_.alphaOver,
                     (unsigned long long)approx_.blendOnePlus, (unsigned long long)approx_.alphaFailWrite, (unsigned long long)approx_.texFuncOther,
                     (unsigned long long)approx_.texMiss, (unsigned long long)approx_.clutMiss, (unsigned long long)approx_.convertMiss,
                     (unsigned long long)approx_.targetMiss);

        for (const auto &[k, n] : survey_)
            std::fprintf(stderr, "[engine:survey] %s: %llu\n", k.c_str(), (unsigned long long)n);
        for (const auto &[bits, n] : partialSeen_)
            std::fprintf(stderr, "[engine] partial mask: writes %08X, %llu sets\n", bits, (unsigned long long)n);
        std::fprintf(stderr, "[engine] screen draws %llu\n", (unsigned long long)screenDraws_);
        std::fprintf(stderr, "[engine] state: engine state calls %llu\n", (unsigned long long)stateCalls_);
        std::fprintf(stderr,
                     "[engine:tex] binds %llu (explicit %llu), upload calls %llu, record captures %llu (kept %zu, replayed %llu); per-frame states: record %llu, "
                     "explicit %llu, untyped %llu; live RAM sources %llu, record misses %llu\n",
                     (unsigned long long)texStats_.binds, (unsigned long long)texStats_.explicitBinds,
                     (unsigned long long)texStats_.uploadCalls, (unsigned long long)texStats_.captures, captured_.size(), (unsigned long long)texStats_.replayedUploads, (unsigned long long)texStats_.recordStates,
                     (unsigned long long)texStats_.explicitStates, (unsigned long long)texStats_.untypedStates,
                     (unsigned long long)texStats_.liveSources, (unsigned long long)texStats_.recordMiss);
        if (!untyped_.empty())
        {
            std::vector<std::pair<uint64_t, uint64_t>> v(untyped_.begin(), untyped_.end());
            std::sort(v.begin(), v.end(), [](const auto &a, const auto &b) { return a.second > b.second; });
            std::string list;
            for (size_t i = 0; i < v.size() && i < 24; ++i)
            {
                char b[64];
                std::snprintf(b, sizeof(b), " kind %u format %u:%llu", uint32_t(v[i].first >> 8), uint32_t(v[i].first & 63u),
                              (unsigned long long)v[i].second);
                list += b;
            }
            std::fprintf(stderr, "[engine:tex] textures without an engine source (%zu):%s\n", v.size(), list.c_str());
        }
        std::fprintf(stderr, "[engine:tex] targets: sets %llu, clears %llu, display copies %llu, sampled %llu, shadow %llu, misses %llu; movies: uploads %llu (slots %zu), "
                     "states %llu, misses %llu\n",
                     (unsigned long long)texStats_.targetSets, (unsigned long long)texStats_.clears, (unsigned long long)texStats_.displayCopies, (unsigned long long)texStats_.targetStates,
                     (unsigned long long)texStats_.shadowStates, (unsigned long long)texStats_.targetMiss, (unsigned long long)texStats_.movieUploads,
                     movies_.size(), (unsigned long long)texStats_.movieStates, (unsigned long long)texStats_.movieMiss);
        {
            const PointStats &p = pointStats_;
            std::string offsets;
            for (uint32_t i = 0; i < 16; ++i)
                if (p.offsets[i])
                {
                    char b[32];
                    std::snprintf(b, sizeof(b), " %u/16:%llu", i, (unsigned long long)p.offsets[i]);
                    offsets += b;
                }
            std::fprintf(stderr,
                         "[engine:texel] screen primitives over art %llu: texel for pixel %llu (bilinear on centres -> point %llu, "
                         "bilinear off centres kept %llu, point requested %llu); bilinear u offsets:%s\n",
                         (unsigned long long)p.prims, (unsigned long long)p.texelPerPixel, (unsigned long long)p.pointed,
                         (unsigned long long)p.blended, (unsigned long long)p.nearest, offsets.c_str());
        }
        if (sideStats_.wide || sideStats_.middle)
            std::fprintf(stderr, "[engine:side] 16:9 frames %llu, 4:3 middle frames %llu; screen primitives past the 4:3 middle %llu "
                         "(cut there, in %llu 16:9 frames); world overlay primitives into the sides %llu\n",
                         (unsigned long long)sideStats_.wide, (unsigned long long)sideStats_.middle,
                         (unsigned long long)sideStats_.outsidePrims, (unsigned long long)sideStats_.outsideFrames,
                         (unsigned long long)sideStats_.overlayOutside);
        if (sideStats_.edgeLayers)
            std::fprintf(stderr, "[engine:side] screen layers kept in the 4:3 middle across its width: %llu (%llu 16:9 frames)%c",
                         (unsigned long long)sideStats_.edgeLayers, (unsigned long long)sideStats_.edgeFrames, 10);
        if (sideStats_.layers || sideStats_.layersPixels)
            std::fprintf(stderr, "[engine:side] screen layers stretched to 16:9: %llu (pictures over a 16:9 frame %llu)%c",
                         (unsigned long long)sideStats_.layers, (unsigned long long)sideStats_.layersPixels, 10);
        if (!unknownTargets_.empty())
        {
            std::string list;
            size_t n = 0;
            for (const auto &[v, count] : unknownTargets_)
            {
                if (++n > 16)
                    break;
                char b[40];
                std::snprintf(b, sizeof(b), " %08x:%llu", v, (unsigned long long)count);
                list += b;
            }
            std::fprintf(stderr, "[engine:tex] target descriptors the engine did not set up (%zu):%s\n", unknownTargets_.size(), list.c_str());
        }
        if (!liveRecords_.empty())
        {
            std::string list;
            size_t n = 0;
            for (const auto &[r, count] : liveRecords_)
            {
                if (++n > 16)
                    break;
                char b[48];
                std::snprintf(b, sizeof(b), " %08x(h%x f%u):%llu", r, load<uint32_t>(r + 0x14), unsigned(texelOf(load<uint8_t>(r + 0x10))),
                              (unsigned long long)count);
                list += b;
            }
            std::fprintf(stderr, "[engine:tex] live records (%zu):%s\n", liveRecords_.size(), list.c_str());
        }
        if (!recordMissed_.empty())
        {
            std::string list;
            int n = 0;
            for (const auto &[entry, count] : recordMissed_)
            {
                if (n++ == 16)
                    break;
                char b[48];
                std::snprintf(b, sizeof(b), " %08x:%llu", entry, (unsigned long long)count);
                list += b;
            }
            std::fprintf(stderr, "[engine:tex] record misses by entry:%s\n", list.c_str());
        }
    }

    // A texture bind of the engine (0x12FA70 through its callers), by its engine source:
    //   kBindTable  `source` = the 0x28-byte texture entry (0x1A7B70)
    //   kBindMovie  `source` = the movie slot object (0x26BB90 -> 0x1A7C90)
    //   kBindTarget `source` = the format the engine asked for, `value` = the target descriptor (0x1A7E00)
    //   kBindShadow `source` = the palette record of the shadow pass (0x28A690: the main buffer's alpha as indices)
    //   0           a bind with no known source (counted)
    // `args`: how the bind's engine call samples (BindArgs).
    static constexpr uint32_t kBindTable = 1, kBindMovie = 2, kBindTarget = 3, kBindShadow = 4;
    void bindTexture(uint32_t sel, uint32_t kind, uint32_t source, uint64_t value, const BindArgs &args)
    {
        Ctx &c = ctx_[sel & 1u];
        c.typedTex = true, c.texKind = kind, c.texSource = source, c.texValue = value;
        c.bind = bindOf(kind, source, args);
        ++texStats_.binds;
        if (kind != kBindTable)
            ++texStats_.explicitBinds;
        dirty_ = true;
    }

    static constexpr bool texDebugEnabled() noexcept
    {
        return false;
    }

    bool hasCapturedRecord(uint32_t record) const
    {
        const auto it = captured_.find(record & 0x1FFFFFFFu);
        return it != captured_.end() && it->second.bytes && !it->second.bytes->empty();
    }

    // The engine uploads an image (0x1AA5D0) or palette (0x1AA700) record: keep its pixels by record. Returns the
    // upload's generation (0: nothing taken), which the list replays in order (replayUpload): a record can be
    // uploaded several times in a frame with draws in between (text drawn in strips through one glyph record).
    // source: the pixels' address when the call names it (0x1AB580), else the record's (+0x18).
    uint64_t recordUpload(uint32_t record, bool palette, uint32_t source = 0)
    {
        record &= 0x1FFFFFFFu;
        Source src, plain;
        if (!(palette ? paletteLayout(record, src) : imageLayout(record, src, plain)))
            return 0;
        if (palette)
            plain = src;
        // The record calls upload only a dirty (+0x20 bit 0) or not yet resident (+0x14 handle 0) record.
        // Never re-read record+0x18 for already-resident non-dirty records: the game frees and reuses that RDRAM buffer.
        if (!source && !(load<uint16_t>(record + 0x20) & 1u) && load<uint32_t>(record + 0x14) != 0)
            return 0;
        const uint32_t rawFrom = source ? source : load<uint32_t>(record + 0x18);
        const uint32_t from = ((rawFrom & 0xDFFFFFFFu) < 0x02000000u) ? (rawFrom & 0x1FFFFFFFu) : 0u;
        if (!inRam(from, src.bytes))
            return 0;
        Captured &c = captured_[record];
        ++texStats_.uploadCalls;
        const uint8_t upFmt = palette ? load<uint8_t>(record + 0x10) : load<uint8_t>(record + 0x13);
        const uint8_t ownFmtByte = load<uint8_t>(record + 0x10);
        const uint16_t dimWord = palette ? load<uint16_t>(record + 0x12) : uint16_t(load<uint8_t>(record + 0x12));
        const uint64_t storedHash = hashBytes(rdram_ + from, src.bytes);
        if (c.bytes && c.raw && c.from == from && c.storedHash == storedHash &&
            c.bytes->size() == plain.bytes && c.raw->size() == src.bytes &&
            c.upFormat == upFmt && c.upWidth == src.width && c.upHeight == src.height)
        {
            c.ownFormat = ownFmtByte;
            c.dimWord = dimWord;
            c.recordKind = palette ? 2u : 1u;
            c.bootResident = c.bootResident || (serial_ <= 600u);
            c.generation = ++captureGeneration_;
            c.serial = serial_;
            if (!captureOnly)
                history_[c.generation] = c;
            return c.generation;
        }
        auto bytes = palette ? std::make_shared<std::vector<uint8_t>>(rdram_ + from, rdram_ + from + src.bytes)
                             : plainPixels(record, src, plain, rdram_ + from);
        if (!bytes)
            return 0;
        c.from = from, c.storedHash = storedHash;
        // The upload as the engine sends it (format, size, pixel bytes), for a GS-memory renderer loading a state
        // (uploadsIo): the same bytes as the plain rows unless the record's rows are repacked.
        const Texel own = texelOf(ownFmtByte);
        c.upFormat = upFmt;
        c.upWidth = src.width, c.upHeight = src.height;
        c.ownFormat = ownFmtByte;
        c.dimWord = dimWord;
        c.recordKind = palette ? 2u : 1u;
        c.bootResident = c.bootResident || (serial_ <= 600u);
        c.raw = palette || (src.format == own && own != Texel::Index4 && bytes->size() == src.bytes)
                    ? bytes
                    : std::make_shared<std::vector<uint8_t>>(rdram_ + from, rdram_ + from + src.bytes);
        c.bytes = std::move(bytes);
        c.hash = mix(hashBytes(c.bytes->data(), c.bytes->size()), uint64_t(plain.format) << 40 | uint64_t(plain.width) << 20 | plain.height);
        c.generation = ++captureGeneration_;
        c.serial = serial_;
        if (!captureOnly)
            history_[c.generation] = c;
        ++texStats_.captures;
        return c.generation;
    }

    // The list reaches an upload: the record's pixels are that upload's from here on.
    void replayUpload(uint32_t record, uint64_t generation)
    {
        if (!generation)
            return;
        Captured &r = replayed_[record];
        if (r.generation == generation)
            return;
        if (auto h = history_.find(generation); h != history_.end())
            r = std::move(h->second), history_.erase(h);
        else if (auto c = captured_.find(record); c != captured_.end() && c->second.generation == generation)
            r = c->second;
        else
            return;
        ++texStats_.replayedUploads;
    }

    // The engine uploads the current frame of a movie slot (0x1B1C70): slot object +0x10 width, +0x14 height,
    // +0xE4 RGBA32 pixels (the decoder's output). Kept by slot: the decoder reuses the buffer.
    void movieUpload(uint32_t slot)
    {
        if (!inRam(slot, 0xF0))
            return;
        const uint32_t w = load<uint32_t>(slot + 0x10), h = load<uint32_t>(slot + 0x14), from = load<uint32_t>(slot + 0xE4) & 0x1FFFFFFFu;
        const size_t bytes = size_t(w) * h * 4u;
        if (!w || !h || w > 1024 || h > 1024 || !inRam(from, bytes))
            return;
        Movie &m = movies_[slot];
        m.width = w, m.height = h;
        // The buffer holds 16-pixel-wide columns of full height, one after another (0x1B1C70 sends one transfer per
        // column); stored here as rows.
        auto rows = std::make_shared<std::vector<uint8_t>>(bytes);
        const uint8_t *src = rdram_ + from;
        for (uint32_t col = 0; col < w / 16u; ++col)
            for (uint32_t y = 0; y < h; ++y)
                std::memcpy(rows->data() + (size_t(y) * w + col * 16u) * 4u, src + (size_t(col) * h * 16u + size_t(y) * 16u) * 4u, 64u);
        m.bytes = std::move(rows);
        m.hash = mix(hashBytes(m.bytes->data(), bytes), uint64_t(w) << 20 | h | uint64_t(0x30F1E) << 40);
        ++texStats_.movieUploads;
    }

    // The frame being built (mesh draws add their corners, rows and constant rows here).
    Frame &frame() { return frame_; }

    // Savestate section: image / palette record pixels taken at the engine's uploads, by record address (many
    // sources are freed after the upload, so a loaded state draws with these).
    void stateIo(ps2x::StateIo &s)
    {
        // Image / palette record pixels taken at the engine's uploads, by record address.
        uint32_t caps = uint32_t(captured_.size());
        s.io(caps);
        if (s.saving())
        {
            for (auto &[record, c] : captured_)
            {
                uint32_t r = record;
                std::vector<uint8_t> bytes = c.bytes ? *c.bytes : std::vector<uint8_t>{};
                s.io(r), s.io(c.hash), s.io(c.generation), s.io(bytes);
            }
        }
        else
        {
            if (s.failed() || caps > 65536u)
            {
                s.fail();
                return;
            }
            if (caps > 0u)
            {
                captured_.clear();
                for (uint32_t i = 0; i < caps && !s.failed(); ++i)
                {
                    uint32_t r = 0;
                    Captured c;
                    std::vector<uint8_t> bytes;
                    s.io(r), s.io(c.hash), s.io(c.generation), s.io(bytes);
                    if (s.failed())
                        break;
                    c.bytes = std::make_shared<std::vector<uint8_t>>(std::move(bytes));
                    // Hydrate in-memory header fingerprint from loaded RDRAM when resident so future caps==0 loads can validate it.
                    if (inRam(r, 0x30))
                    {
                        Source imgS, imgP, palS;
                        if (imageLayout(r, imgS, imgP) && imgP.bytes == c.bytes->size())
                        {
                            c.recordKind = 1u;
                            c.ownFormat = load<uint8_t>(r + 0x10);
                            c.dimWord = uint16_t(load<uint8_t>(r + 0x12));
                        }
                        else if (paletteLayout(r, palS) && palS.bytes == c.bytes->size())
                        {
                            c.recordKind = 2u;
                            c.ownFormat = load<uint8_t>(r + 0x10);
                            c.dimWord = load<uint16_t>(r + 0x12);
                        }
                    }
                    captureGeneration_ = std::max(captureGeneration_, c.generation);
                    captured_[r] = std::move(c);
                }
                if (texDebugEnabled())
                    std::fprintf(stderr, "[engine:tex] state load: loaded %zu saved records (caps=%u)\n", captured_.size(), caps);
            }
            else
            {
                // Legacy / GS-memory savestate with caps == 0: do NOT blindly wipe resident boot textures (GH-5).
                // Cross-check each existing captured_ record against the newly loaded RDRAM header (valid GS handle,
                // exact format/width/height/size, and no live-RDRAM pixel mismatch) and enforce a bounded cap.
                constexpr size_t kMaxRetainedResident = 512u;
                const size_t beforeCount = captured_.size();
                size_t droppedInvalid = 0u, droppedLiveMismatch = 0u, droppedCap = 0u;
                std::vector<std::pair<uint32_t, Captured>> retained;
                retained.reserve(std::min(captured_.size(), kMaxRetainedResident));

                for (auto &[record, c] : captured_)
                {
                    if (!c.bytes || c.bytes->empty() || !inRam(record, 0x30))
                    {
                        ++droppedInvalid;
                        continue;
                    }
                    const uint32_t rawHandle = load<uint32_t>(record + 0x14);
                    const uint32_t handle = rawHandle & 0x1FFFFFFFu;
                    if (!handle || (handle & 3u) != 0u || !inRam(handle, 4) || (load<uint16_t>(handle) & 0x7FFFu) >= 16384u)
                    {
                        ++droppedInvalid;
                        continue;
                    }

                    Source imgS, imgP, palS;
                    bool matchedImg = false, matchedPal = false;
                    if (c.recordKind != 2u && imageLayout(record, imgS, imgP) && imgP.bytes == c.bytes->size())
                    {
                        const bool upOk = (c.upWidth == 0u && c.upHeight == 0u) ||
                                          (load<uint8_t>(record + 0x13) == c.upFormat &&
                                           imgS.width == c.upWidth && imgS.height == c.upHeight);
                        const bool hdrOk = (c.recordKind == 0u) ||
                                           (load<uint8_t>(record + 0x10) == c.ownFormat &&
                                            uint16_t(load<uint8_t>(record + 0x12)) == c.dimWord);
                        matchedImg = upOk && hdrOk;
                    }
                    if (!matchedImg && c.recordKind != 1u && paletteLayout(record, palS) && palS.bytes == c.bytes->size())
                    {
                        const bool upOk = (c.upWidth == 0u && c.upHeight == 0u) ||
                                          (load<uint8_t>(record + 0x10) == c.upFormat &&
                                           palS.width == c.upWidth && palS.height == c.upHeight);
                        const bool hdrOk = (c.recordKind == 0u) ||
                                           (load<uint8_t>(record + 0x10) == c.ownFormat &&
                                            load<uint16_t>(record + 0x12) == c.dimWord);
                        matchedPal = upOk && hdrOk;
                    }
                    if (!matchedImg && !matchedPal)
                    {
                        ++droppedInvalid;
                        continue;
                    }

                    // If the loaded RDRAM still holds a live source buffer (+0x18), verify it matches; if the loaded
                    // map/area put different pixels at this record address, drop the stale cache so live RDRAM wins.
                    const uint32_t rawSrc = load<uint32_t>(record + 0x18);
                    const uint32_t liveSrc = ((rawSrc & 0xDFFFFFFFu) < 0x02000000u) ? (rawSrc & 0x1FFFFFFFu) : 0u;
                    const size_t liveBytes = matchedImg ? imgS.bytes : palS.bytes;
                    if (liveSrc != 0u && inRam(liveSrc, liveBytes))
                    {
                        bool liveDiffers = false;
                        if (matchedPal)
                        {
                            liveDiffers = (std::memcmp(rdram_ + liveSrc, c.bytes->data(), palS.bytes) != 0);
                        }
                        else if (c.storedHash != 0u)
                        {
                            liveDiffers = (hashBytes(rdram_ + liveSrc, imgS.bytes) != c.storedHash);
                        }
                        else
                        {
                            auto livePlain = plainPixels(record, imgS, imgP, rdram_ + liveSrc);
                            liveDiffers = (!livePlain || livePlain->size() != c.bytes->size() ||
                                           std::memcmp(livePlain->data(), c.bytes->data(), c.bytes->size()) != 0);
                        }
                        if (liveDiffers)
                        {
                            ++droppedLiveMismatch;
                            continue;
                        }
                    }
                    retained.emplace_back(record, std::move(c));
                }

                if (retained.size() > kMaxRetainedResident)
                {
                    std::sort(retained.begin(), retained.end(), [](const auto &a, const auto &b) {
                        if (a.second.bootResident != b.second.bootResident)
                            return a.second.bootResident > b.second.bootResident;
                        return a.second.generation > b.second.generation;
                    });
                    droppedCap = retained.size() - kMaxRetainedResident;
                    retained.resize(kMaxRetainedResident);
                }
                captured_.clear();
                for (auto &[record, c] : retained)
                    captured_.emplace(record, std::move(c));

                if (texDebugEnabled())
                    std::fprintf(stderr,
                                 "[engine:tex] state load (caps=0): retained %zu/%zu verified resident records "
                                 "(dropped invalid=%zu liveMismatch=%zu cap=%zu)\n",
                                 captured_.size(), beforeCount, droppedInvalid, droppedLiveMismatch, droppedCap);
            }
        }
        if (s.loading())
        {
            replayed_.clear();
            history_.clear();
            textureIdx_.clear();
            decoded_.clear();
            movies_.clear();
            targets_.clear();
            unknownTargets_.clear();
            liveRecords_.clear();
            recordMissed_.clear();
            ctx_[0] = Ctx{};
            ctx_[1] = Ctx{};
            curState_ = kNone;
            dirty_ = true;
            std::fprintf(stderr, "[engine] state: %zu engine records\n", captured_.size());
        }
    }

    // The records' uploads as the engine sent them (savestate section "engine-uploads"): header (version, maker:
    // 1 the engine renderer, 2 a GS-memory renderer), then per record its address, generation, upload format, size and
    // bytes. Loading attaches them to the records' captures of the same generation (engine-records loads first).
    void uploadsIo(ps2x::StateIo &s, uint32_t &maker)
    {
        uint32_t version = 1u, count = 0u;
        if (s.saving())
            for (const auto &[record, c] : captured_)
                count += c.raw != nullptr;
        s.io(version), s.io(maker), s.io(count);
        if (s.failed() || version != 1u || (s.loading() && count > 65536u))
        {
            s.fail();
            return;
        }
        if (s.saving())
        {
            for (const auto &[record, c] : captured_)
                if (c.raw)
                {
                    uint32_t r = record, f = c.upFormat, w = c.upWidth, h = c.upHeight;
                    uint64_t g = c.generation;
                    s.io(r), s.io(g), s.io(f), s.io(w), s.io(h), s.io(*c.raw);
                }
            return;
        }
        for (uint32_t i = 0; i < count && !s.failed(); ++i)
        {
            uint32_t r = 0, f = 0, w = 0, h = 0;
            uint64_t g = 0;
            std::vector<uint8_t> bytes;
            s.io(r), s.io(g), s.io(f), s.io(w), s.io(h), s.io(bytes);
            if (auto it = captured_.find(r); !s.failed() && it != captured_.end() && it->second.generation == g)
            {
                Captured &c = it->second;
                c.upFormat = uint8_t(f), c.upWidth = w, c.upHeight = h;
                c.raw = c.bytes && *c.bytes == bytes ? c.bytes : std::make_shared<std::vector<uint8_t>>(std::move(bytes));
            }
        }
    }
    // The uploads of the records resident in GS memory now (handle +0x14: its first halfword & 0x7FFF = the block
    // the engine allocated), oldest first: what a GS-memory renderer needs to hold the engine's textures.
    template <typename Upload>
    uint32_t residentUploads(Upload &&upload) const
    {
        std::vector<std::pair<uint64_t, uint32_t>> order;
        for (const auto &[record, c] : captured_)
            if (c.raw && inRam(record, 0x30))
                order.emplace_back(c.generation, record);
        std::sort(order.begin(), order.end());
        uint32_t sent = 0;
        for (const auto &[g, record] : order)
        {
            const Captured &c = captured_.at(record);
            if (!c.raw || c.raw->empty() || c.upWidth == 0u || c.upHeight == 0u)
                continue;
            const uint32_t rawHandle = load<uint32_t>(record + 0x14);
            const uint32_t handle = rawHandle & 0x1FFFFFFFu;
            if (!handle || (handle & 3u) != 0u || !inRam(handle, 4))
                continue;
            const uint32_t block = uint32_t(load<uint16_t>(handle) & 0x7FFFu);
            if (block >= 16384u)
                continue;
            // Verify that `record` in live RDRAM still holds the same image or palette layout as this capture;
            // freed/reused record addresses from earlier maps must never overwrite live GS VRAM blocks.
            Source imgStored, imgPlain, palSrc;
            const bool matchImg = imageLayout(record, imgStored, imgPlain) &&
                                  load<uint8_t>(record + 0x13) == c.upFormat &&
                                  imgStored.width == c.upWidth && imgStored.height == c.upHeight &&
                                  imgStored.bytes == c.raw->size();
            const bool matchPal = !matchImg && paletteLayout(record, palSrc) &&
                                  load<uint8_t>(record + 0x10) == c.upFormat &&
                                  palSrc.width == c.upWidth && palSrc.height == c.upHeight &&
                                  palSrc.bytes == c.raw->size();
            if (!matchImg && !matchPal)
                continue;
            upload(block, c.upFormat, c.upWidth, c.upHeight, *c.raw);
            ++sent;
        }
        return sent;
    }

    // A mesh draw (corners first..first+count of frame().corners) with the state of the current registers, in order
    // with the 2D draws around it.
    // wide: the program's viewport is the widened main camera's (16:9: its x already covers the full width).
    void meshDraw(Topology topology, engine_gfx::MeshDraw md, uint32_t first, uint32_t count, bool wide = false)
    {
        if (!count)
            return;
        flushDraw();
        if (dirty_ || topology != curTopology_)
            refreshState(topology);
        if (frame_.states[curState_].colorTarget == kNone)
        {
            ++approx_.targetMiss;
            return;
        }
        md.origin[0] = ofx_, md.origin[1] = ofy_;
        md.zScale = zScale_;
        md.stateColor = uint32_t(rgbaq_);
        if (!frame_.draws.empty())
        {
            Draw &prev = frame_.draws.back();
            if (prev.mesh != kNone && prev.state == curState_ && prev.first + prev.count == first &&
                sameMeshDraw(frame_.meshDraws[prev.mesh], md))
            {
                prev.count += count;
                return;
            }
        }
        frame_.meshDraws.push_back(md);
        if (meshWide_.size() + 1u == frame_.meshDraws.size())
            meshWide_.push_back(wide);
        else
        {
            meshWide_.resize(frame_.meshDraws.size());
            meshWide_.back() = wide;
        }
        frame_.draws.push_back({first, count, curState_, uint32_t(frame_.meshDraws.size() - 1)});
        if (trackPhases_)
            drawPhases_.push_back(curDrawPhase_);
    }

    void addBuildTime(double ms)
    {
        stats_.buildMs += ms;
        stats_.buildMaxMs = std::max(stats_.buildMaxMs, ms);
    }

    std::function<void(std::shared_ptr<const Frame>)> sink;

private:
    // How a bound texture is sampled: its size and format (an image record's, or what an explicit bind names), how it
    // combines with the vertex colour, its filter.
    struct TextureBind
    {
        uint32_t width = 1, height = 1;               // texels
        Texel format = Texel::None, paletteFormat = Texel::None;
        TexFunc texFunc = TexFunc::Modulate;
        bool textureAlpha = true, linear = false;
        uint64_t key = 0;                             // identity of the values above
    };
    TextureBind bindOf(uint32_t kind, uint32_t source, const BindArgs &a)
    {
        TextureBind b;
        b.texFunc = a.texFunc == 1u ? TexFunc::Replace
                  : a.texFunc == 2u ? TexFunc::Highlight
                  : a.texFunc == 3u ? TexFunc::Highlight2
                                    : TexFunc::Modulate;
        if (a.texFunc >= 4u)
            ++approx_.texFuncOther;
        b.linear = a.linear != 0u;
        uint32_t wl = a.widthLog2, hl = a.heightLog2;
        if (kind == kBindTable)
        {
            // The texture entry's image record (+0x20: format +0x10, log2 width / height nibbles +0x12) and palette
            // record (+0x24: format +0x10). As the engine fills the entry (0x1A9C10): the texture's alpha is used
            // unless its colours (the palette's of an index image) have none.
            const uint32_t image = load<uint32_t>(source + 0x20) & 0x1FFFFFFFu, pal = load<uint32_t>(source + 0x24) & 0x1FFFFFFFu;
            if (inRam(image, 0x20))
            {
                b.format = texelOf(load<uint8_t>(image + 0x10));
                wl = load<uint8_t>(image + 0x12) >> 4, hl = load<uint8_t>(image + 0x12) & 15u;
            }
            if (inRam(pal, 0x20))
                b.paletteFormat = texelOf(load<uint8_t>(pal + 0x10));
            b.textureAlpha = (indexed(b.format) ? b.paletteFormat : b.format) != Texel::Rgb24;
        }
        else if (kind == kBindShadow)
        {
            // The shadow pass (0x28A690) reads the main buffer's alpha bytes as indices into its palette record,
            // filtered.
            b.format = Texel::Index8High;
            wl = hl = 9;
            b.linear = true;
            if (inRam(source, 0x20))
                b.paletteFormat = texelOf(load<uint8_t>(source + 0x10));
            b.textureAlpha = b.paletteFormat != Texel::Rgb24;
        }
        else
        {
            // An explicit bind (0x1A7C90 / 0x1A7E00) uses the texture's alpha only for 32-bit colour.
            b.format = texelOf(a.format);
            b.textureAlpha = b.format == Texel::Rgba32;
        }
        b.width = 1u << std::min(10u, wl), b.height = 1u << std::min(10u, hl);
        b.key = mix(mix(uint64_t(b.width) << 32 | b.height, uint64_t(b.format) << 8 | uint64_t(b.paletteFormat)),
                    uint64_t(b.texFunc) << 4 | uint64_t(b.textureAlpha) << 3 | uint64_t(b.linear) << 2);
        return b;
    }
    // The engine's draw environment setup (0x101CF8), as the game calls it.
    struct Environment
    {
        uint32_t width = 512, height = 416;
        bool alpha = true, color16 = false;
        uint8_t depthTest = 2;  // greater-equal
        uint32_t depthBits = 24;
        bool clear = true;
    };
    struct Ctx
    {
        TextureBind bind;
        // Blend: colour = source * blendSrc <blendOp> target * blendDst, the factors' weight blendWeight.
        BlendOp blendOp = BlendOp::Add;
        BlendFactor blendSrc = BlendFactor::Weight, blendDst = BlendFactor::OneMinusWeight;
        BlendWeight blendWeight = BlendWeight::SourceAlpha;
        float blendConstant = 1.0f;
        Compare alphaTest = Compare::Always;
        float alphaRef = 0.0f;
        MarkTest markTest = MarkTest::Any;
        bool markSet = false, depthOn = false, depthWrite = true;
        uint8_t depthTest = 1, colorMask = 15;
        uint8_t alphaBits = 0xFF; // the alpha bits written (7F: the mark stays the target's)
        Wrap wrapU = Wrap::Repeat, wrapV = Wrap::Repeat;
        bool targetAlpha = true;  // the target has an alpha channel
        uint32_t depthBits = 24;
        uint16_t scissor[4] = {0, 0, 511, 511};
        float ox = 0.0f, oy = 0.0f;
        // Texture bound by the engine's texture call (0x12FA70): its source (bindTexture).
        uint32_t texKind = 0, texSource = 0;
        uint64_t texValue = 0;
        bool typedTex = false;
        // Target the engine set for this context (draw environment / 0x1A2580).
        uint64_t target = kMainTarget;
        uint32_t targetWidth = kMainWidth, targetHeight = kMainHeight;
    };
    // Pixels of an image / palette record, copied when the engine uploads it (the record's RAM source is often
    // freed afterwards).
    struct Captured
    {
        std::shared_ptr<std::vector<uint8_t>> bytes; // plain rows
        std::shared_ptr<std::vector<uint8_t>> raw;   // the upload's bytes (format upFormat, upWidth x upHeight)
        uint64_t hash = 0, generation = 0, serial = 0, storedHash = 0;
        uint32_t from = 0, upWidth = 0, upHeight = 0;
        uint16_t dimWord = 0;   // record +0x12 (wl/hl byte for images, entry count for palettes)
        uint8_t upFormat = 0;
        uint8_t ownFormat = 0;  // record +0x10
        uint8_t recordKind = 0; // 0 = legacy/unknown, 1 = image, 2 = palette
        bool bootResident = false;
    };
    // The pixels of a record at this point of the list: replayed_ (uploads in list order), else the last capture.
    const Captured *recordCapture(uint32_t record) const
    {
        if (auto it = replayed_.find(record); it != replayed_.end() && it->second.bytes)
            return &it->second;
        if (auto it = captured_.find(record); it != captured_.end() && it->second.bytes)
            return &it->second;
        return nullptr;
    }
    // The last frame a movie slot uploaded (0x1B1C70).
    struct Movie
    {
        std::shared_ptr<std::vector<uint8_t>> bytes;
        uint32_t width = 0, height = 0;
        uint64_t hash = 0;
    };
    struct TexStats
    {
        uint64_t binds = 0, explicitBinds = 0, captures = 0, recordStates = 0, explicitStates = 0, untypedStates = 0,
                 liveSources = 0, recordMiss = 0, uploadCalls = 0, movieUploads = 0, movieStates = 0, movieMiss = 0,
                 targetSets = 0, clears = 0, targetStates = 0, shadowStates = 0, targetMiss = 0, displayCopies = 0, replayedUploads = 0;
    };
    struct QV
    {
        float x, y, z, fog, s, t, q;
        uint32_t rgba;
    };
    // Screen primitives over art from memory (emit / texelPerPixel), since the start.
    struct PointStats
    {
        uint64_t prims = 0, texelPerPixel = 0, pointed = 0, blended = 0, nearest = 0;
        uint64_t offsets[16] = {}; // bilinear requests drawn texel for pixel: u's fraction at the sample points, 1/16 steps
    };
    struct Decoded
    {
        std::shared_ptr<const std::vector<uint8_t>> rgba;
        uint64_t lastFrame = 0;
    };
    struct BuildStats
    {
        uint64_t frames = 0, vertices = 0, draws = 0, states = 0, textures = 0, decoded = 0;
        double buildMs = 0.0, buildMaxMs = 0.0;
    };

    // ------------------------------------------------------------------ engine texture records
    template <typename T>
    T load(uint32_t a) const
    {
        T v{};
        if (a < 0x2000000u - sizeof(T))
            std::memcpy(&v, rdram_ + a, sizeof(T));
        return v;
    }
    bool inRam(uint32_t a, size_t n) const { return a && a < 0x2000000u && a + n <= 0x2000000u; }

    // An image record's pixels as stored (record +0x10 own format, +0x12 log2 width / height nibbles, +0x13 stored
    // format) and as plain rows (`plain`: index images one byte per index).
    bool imageLayout(uint32_t image, Source &stored, Source &plain) const
    {
        if (!inRam(image, 0x20))
            return false;
        const Texel format = texelOf(load<uint8_t>(image + 0x10)), upload = texelOf(load<uint8_t>(image + 0x13));
        const uint32_t wl = load<uint8_t>(image + 0x12) >> 4, hl = load<uint8_t>(image + 0x12) & 15u;
        if (wl > 10 || hl > 10 || format == Texel::None)
            return false;
        const uint32_t tw = 1u << wl, th = 1u << hl;
        plain.format = indexed(format) ? Texel::Index8 : format, plain.width = tw, plain.height = th;
        plain.bytes = size_t(tw) * th * (bitsPerPixel(plain.format) / 8u);
        stored.width = tw, stored.height = th;
        if (upload == Texel::Rgba32 && indexed(format) && format != Texel::Index8High)
        {
            stored.format = Texel::Rgba32; // index image stored as 32-bit pixels (SfexaAsset::unpackIndices)
            SfexaAsset::packedSize(format, tw, th, stored.width, stored.height);
        }
        else
            stored.format = format;
        stored.bytes = (size_t(stored.width) * stored.height * bitsPerPixel(stored.format) + 7) / 8;
        return stored.bytes != 0 && plain.bytes != 0;
    }
    // Stored pixels of an image record as plain rows.
    std::shared_ptr<std::vector<uint8_t>> plainPixels(uint32_t image, const Source &stored, const Source &plain, const uint8_t *bytes) const
    {
        auto out = std::make_shared<std::vector<uint8_t>>();
        const Texel own = texelOf(load<uint8_t>(image + 0x10));
        if (stored.format != own)
        {
            if (!SfexaAsset::unpackIndices(bytes, stored.bytes, own, plain.width, plain.height, *out))
                return nullptr;
        }
        else if (own == Texel::Index4)
        {
            out->resize(plain.bytes);
            for (size_t i = 0; i < plain.bytes; ++i)
                (*out)[i] = uint8_t((bytes[i / 2] >> ((i & 1) * 4)) & 15u);
        }
        else
            out->assign(bytes, bytes + std::min(stored.bytes, plain.bytes));
        return out;
    }
    // A palette record: +0x10 format, +0x12 entries (16: an 8 x 2 block, else 16 x 16).
    bool paletteLayout(uint32_t pal, Source &out) const
    {
        if (!inRam(pal, 0x20))
            return false;
        const bool small = load<uint16_t>(pal + 0x12) < 0x11;
        out.format = texelOf(load<uint8_t>(pal + 0x10));
        out.width = small ? 8 : 16;
        out.height = small ? 2 : 16;
        out.bytes = size_t(out.width) * out.height * (bitsPerPixel(out.format) / 8);
        return out.bytes != 0;
    }
    // Pixels of a record: the copy taken at its upload, else its RAM source (still allocated).
    bool recordPixels(uint32_t record, Source &out, uint64_t &generation, const Source *stored = nullptr)
    {
        record &= 0x1FFFFFFFu; // the upload hooks key records by physical address
        if (const Captured *cap = recordCapture(record); cap && cap->bytes->size() == out.bytes)
        {
            out.owned = cap->bytes, out.data = nullptr, out.hash = cap->hash;
            generation = cap->generation;
            return true;
        }
        const uint32_t src = load<uint32_t>(record + 0x18) & 0x1FFFFFFFu;
        if (!inRam(src, stored ? stored->bytes : out.bytes))
            return false;
        if (stored)
        {
            out.owned = plainPixels(record, *stored, out, rdram_ + src), out.data = nullptr;
            if (!out.owned)
                return false;
        }
        else
            out.owned.reset(), out.data = rdram_ + src;
        out.hash = mix(hashBytes(out.ptr(), out.bytes), uint64_t(out.format) << 40 | uint64_t(out.width) << 20 | out.height);
        generation = 0;
        ++texStats_.liveSources;
        ++liveRecords_[record];
        return true;
    }
    // A texture the engine bound by its texture entry: image and palette records decoded once by their identity.
    uint32_t resolveRecord(const Ctx &c)
    {
        const TextureBind &b = c.bind;
        const uint32_t image = load<uint32_t>(c.texSource + 0x20), pal = load<uint32_t>(c.texSource + 0x24);
        const Captured *capImage = recordCapture(image & 0x1FFFFFFFu), *capPal = recordCapture(pal & 0x1FFFFFFFu);
        const uint64_t lookup = mix(mix(mix(uint64_t(c.texSource) << 32 | image, b.key), uint64_t(pal) << 32 | 0x7EC0u),
                                    (capImage ? capImage->generation : 0u) << 24 ^ (capPal ? capPal->generation : 0u));
        if (auto it = textureIdx_.find(lookup); it != textureIdx_.end())
            return it->second.index;
        ++texStats_.recordStates;
        Source stored, src, clut;
        uint64_t gImage = 0, gPal = 0;
        std::array<uint32_t, 256> palette{};
        bool ok = imageLayout(image & 0x1FFFFFFFu, stored, src) && recordPixels(image, src, gImage, &stored);
        uint64_t key = mix(src.hash, b.key);
        uint64_t clutHash = 0ull;
        if (ok && indexed(b.format))
        {
            ok = paletteLayout(pal & 0x1FFFFFFFu, clut) && recordPixels(pal, clut, gPal) && palette256(clut, b.paletteFormat, b.format == Texel::Index4, palette);
            clutHash = clut.hash;
            key = mix(key, clut.hash);
        }
        uint32_t index = kNone;
        if (ok)
        {
            auto &d = decoded_[key];
            if (!d.rgba)
            {
                auto rgba = std::make_shared<std::vector<uint8_t>>();
                if (decode(src, b.width, b.height, &palette, *rgba))
                    d.rgba = std::move(rgba), ++stats_.decoded;
            }
            if (d.rgba)
            {
                d.lastFrame = serial_;
                Texture tex;
                tex.width = b.width, tex.height = b.height;
                tex.kind = Texture::Kind::Pixels;
                tex.key = key;
                tex.srcHash = src.hash;
                tex.clutHash = clutHash;
                tex.rgba = d.rgba;
                index = uint32_t(frame_.textures.size());
                frame_.textures.push_back(std::move(tex));
            }
            else
                decoded_.erase(key);
        }
        if (index == kNone)
        {
            ++texStats_.recordMiss;
            const uint64_t nMiss = ++recordMissed_[c.texSource];
            if (texDebugEnabled() && nMiss == 1u && recordMissed_.size() <= 16u)
            {
                const uint32_t imgP = image & 0x1FFFFFFFu, palP = pal & 0x1FFFFFFFu;
                std::fprintf(stderr,
                             "[engine:tex] miss entry=0x%08x img=0x%08x(h=0x%x src=0x%x cap=%d) pal=0x%08x(h=0x%x src=0x%x cap=%d) %ux%u fmt=%u\n",
                             c.texSource, imgP,
                             inRam(imgP, 0x20) ? load<uint32_t>(imgP + 0x14) : 0u,
                             inRam(imgP, 0x20) ? load<uint32_t>(imgP + 0x18) : 0u,
                             capImage ? 1 : 0,
                             palP,
                             inRam(palP, 0x20) ? load<uint32_t>(palP + 0x14) : 0u,
                             inRam(palP, 0x20) ? load<uint32_t>(palP + 0x18) : 0u,
                             capPal ? 1 : 0, b.width, b.height, unsigned(b.format));
            }
        }
        if (serial_ + 1u == logFrameAt())
            std::fprintf(stderr,
                         "[engine]   tex %u: entry %08x image %08x (format %u size %02x upload %u src %08x) pal %08x: %ux%u format %u "
                         "rows %u palette %u; source %ux%u format %u gen %llu/%llu %s\n",
                         index, c.texSource, image, inRam(image, 0x20) ? unsigned(texelOf(load<uint8_t>(image + 0x10))) : 0u,
                         inRam(image, 0x20) ? load<uint8_t>(image + 0x12) : 0u, inRam(image, 0x20) ? unsigned(texelOf(load<uint8_t>(image + 0x13))) : 0u,
                         inRam(image, 0x20) ? load<uint32_t>(image + 0x18) : 0u, pal, b.width, b.height, unsigned(b.format), 0u,
                         unsigned(b.paletteFormat), src.width, src.height, unsigned(src.format), (unsigned long long)gImage,
                         (unsigned long long)gPal, src.owned ? "captured" : "live");
        textureIdx_[lookup] = {index};
        return index;
    }

    // A movie draw: the slot's last uploaded frame, sampled with the bind's size.
    uint32_t resolveMovie(const Ctx &c)
    {
        const uint32_t tw = c.bind.width, th = c.bind.height;
        auto it = movies_.find(c.texSource);
        const uint64_t lookup = mix(uint64_t(c.texSource) << 32 | 0x30F1Eu, it != movies_.end() ? it->second.hash ^ (uint64_t(tw) << 32 | th) : c.bind.key);
        if (auto t = textureIdx_.find(lookup); t != textureIdx_.end())
            return t->second.index;
        ++texStats_.movieStates;
        uint32_t index = kNone;
        if (it != movies_.end() && it->second.bytes)
        {
            const Movie &m = it->second;
            const uint64_t key = mix(m.hash, uint64_t(tw) << 32 | th);
            auto &d = decoded_[key];
            if (!d.rgba)
            {
                Source src;
                src.format = Texel::Rgba32, src.width = m.width, src.height = m.height;
                src.owned = m.bytes, src.bytes = m.bytes->size(), src.hash = m.hash;
                auto rgba = std::make_shared<std::vector<uint8_t>>();
                if (decode(src, tw, th, nullptr, *rgba))
                    d.rgba = std::move(rgba), ++stats_.decoded;
            }
            if (d.rgba)
            {
                d.lastFrame = serial_;
                Texture tex;
                tex.width = tw, tex.height = th;
                tex.kind = Texture::Kind::Pixels;
                tex.key = key;
                tex.rgba = d.rgba;
                index = uint32_t(frame_.textures.size());
                frame_.textures.push_back(std::move(tex));
            }
            else
                decoded_.erase(key);
        }
        if (index == kNone)
            ++texStats_.movieMiss;
        textureIdx_[lookup] = {index};
        return index;
    }

    // ------------------------------------------------------------------ decoding
    // One pixel of a record as RGBA8 (alpha 255 = opaque): 32-bit as stored (the engine's alpha 0x80 = opaque), 24-bit
    // with alpha 0, 16-bit opaque where bit 15 is set.
    uint32_t pixelOf(Texel format, const uint8_t *p)
    {
        bool over;
        const uint32_t c = SfexaAsset::colorOf(format, p, over);
        approx_.alphaOver += over;
        return c;
    }
    bool palette256(const Source &c, Texel format, bool index4, std::array<uint32_t, 256> &pal)
    {
        const uint32_t bpp = bitsPerPixel(c.format);
        if (bpp < 16 || (format != Texel::Rgba32 && c.format != format) || (format == Texel::Rgba32 && c.format != Texel::Rgba32 && c.format != Texel::Rgb24))
            return false;
        const uint32_t step = bpp / 8, pixels = c.width * c.height;
        const uint8_t *p = c.ptr();
        const uint32_t entries = index4 ? 16u : 256u;
        for (uint32_t i = 0; i < entries; ++i)
        {
            const uint32_t pos = SfexaAsset::paletteEntryAt(i, c.width, index4);
            pal[i] = pos < pixels ? pixelOf(c.format, p + size_t(pos) * step) : 0u;
        }
        return true;
    }

    // RGBA8 texels of a `tw` x `th` texture from plain rows (repeated past their size; index rows through `pal`).
    bool decode(const Source &src, uint32_t tw, uint32_t th, const std::array<uint32_t, 256> *pal, std::vector<uint8_t> &rgba)
    {
        const bool index = indexed(src.format);
        if ((index && !pal) || !src.width || !src.height || src.format == Texel::None)
        {
            ++approx_.convertMiss;
            return false;
        }
        rgba.resize(size_t(tw) * th * 4);
        const uint8_t *p = src.ptr();
        const uint32_t step = bitsPerPixel(src.format) / 8u;
        for (uint32_t y = 0; y < th; ++y)
            for (uint32_t x = 0; x < tw; ++x)
            {
                const size_t n = size_t(y % src.height) * src.width + x % src.width;
                const uint32_t c = index ? (*pal)[p[n]] : pixelOf(src.format, p + n * step);
                std::memcpy(rgba.data() + (size_t(y) * tw + x) * 4, &c, 4);
            }
        return true;
    }

    // ------------------------------------------------------------------ targets and textures
    uint32_t targetIndex(uint64_t key, uint32_t width, uint32_t height, bool depth)
    {
        if (auto it = targetIdx_.find(key); it != targetIdx_.end())
            return it->second;
        const uint32_t i = uint32_t(frame_.targets.size());
        frame_.targets.push_back({key, width, height, depth});
        targetIdx_.emplace(key, i);
        return i;
    }

    struct TexEntry
    {
        uint32_t index;
    };

    uint32_t resolveTexture(const Ctx &c)
    {
        if (c.typedTex)
            switch (c.texKind)
            {
            case kBindTable: return resolveRecord(c);
            case kBindMovie: return resolveMovie(c);
            case kBindTarget: return resolveTarget(c, false);
            case kBindShadow: return resolveTarget(c, true);
            default: break;
            }
        // A texture with no engine source: counted (by bind kind and format), not drawn.
        const uint64_t lookup = mix(c.bind.key, 0x5E11u);
        if (auto it = textureIdx_.find(lookup); it != textureIdx_.end())
            return it->second.index;
        if (c.typedTex)
            ++texStats_.explicitStates;
        else
            ++texStats_.untypedStates;
        ++approx_.texMiss;
        ++untyped_[uint64_t(c.typedTex ? 1u : 0u) << 8 | uint64_t(c.bind.format)];
        textureIdx_[lookup] = {kNone};
        return kNone;
    }

    // A target the engine samples: the main buffer or a node buffer as colour (0x1A7E00; read as 24-bit: alpha 0), or
    // the main buffer's alpha through the shadow pass palette (0x28A690).
    uint32_t resolveTarget(const Ctx &c, bool shadow)
    {
        const uint32_t tw = c.bind.width, th = c.bind.height;
        const TargetInfo info = shadow ? TargetInfo{kMainTarget} : targetOf(c.texValue);
        const uint64_t target = info.key;
        const uint32_t w = info.width, h = info.height;
        const bool noAlpha = !shadow && !c.bind.textureAlpha;
        const uint64_t lookup = mix(mix(target ^ 0x7A26E7u, c.bind.key), uint64_t(c.texSource) << 1 | (shadow ? 1u : 0u));
        if (auto it = textureIdx_.find(lookup); it != textureIdx_.end())
            return it->second.index;
        if (target == kNoTarget)
        {
            ++texStats_.targetMiss;
            textureIdx_[lookup] = {kNone};
            return kNone;
        }
        Texture tex;
        tex.width = tw, tex.height = th;
        tex.target = targetIndex(target, w, h, false);
        tex.targetY = 0;
        if (shadow)
        {
            Source clut;
            uint64_t generation = 0;
            auto table = std::make_shared<std::array<uint32_t, 256>>();
            if (!paletteLayout(c.texSource, clut) || !recordPixels(c.texSource, clut, generation) ||
                !palette256(clut, c.bind.paletteFormat, false, *table))
            {
                ++approx_.clutMiss;
                table->fill(0xFFFFFFFFu);
            }
            tex.kind = Texture::Kind::TargetAlphaTable;
            tex.table = std::move(table);
            ++texStats_.shadowStates;
        }
        else
        {
            tex.kind = Texture::Kind::Target;
            tex.constantAlpha = noAlpha;
            tex.alpha = 0.0f;
            ++texStats_.targetStates;
        }
        const uint32_t index = uint32_t(frame_.textures.size());
        frame_.textures.push_back(std::move(tex));
        textureIdx_[lookup] = {index};
        return index;
    }

    // The typed state of the current context.
    State buildState(Topology topology)
    {
        const uint64_t attr = attrFromPrim_ ? prim_ : prmode_;
        const uint32_t ci = uint32_t((attr >> 9) & 1u);
        const Ctx &c = ctx_[ci];
        State s;
        s.topology = topology;
        s.colorTarget = c.target == kNoTarget ? kNone : targetIndex(c.target, c.targetWidth, c.targetHeight, false);
        s.colorMask = c.targetAlpha ? c.colorMask : uint8_t(c.colorMask & 7u);
        // Depth.
        s.depthTest = !c.depthOn || c.depthTest == 1u ? DepthTest::Off : c.depthTest == 0u ? DepthTest::Never
                    : c.depthTest == 2u ? DepthTest::GEqual : DepthTest::Greater;
        s.depthWrite = c.depthWrite;
        if ((s.depthTest != DepthTest::Off || s.depthWrite) && c.target != kNoTarget)
            s.depthTarget = targetIndex(c.target | 1u, c.targetWidth, c.targetHeight, true);
        depthBits_ = c.depthBits;
        // Alpha test, marks (a target without alpha has no marks).
        s.alphaTest = c.alphaTest;
        s.alphaRef = c.alphaRef;
        if (c.targetAlpha)
        {
            s.markTest = c.markTest;
            if (s.colorMask & 8u)
            {
                if (c.markSet)
                    s.markWrite = MarkWrite::Set;
                else if (c.alphaBits == 0x7Fu)
                    s.markWrite = MarkWrite::Keep;
                else if (c.alphaBits != 0xFFu)
                    ++approx_.partialAlpha;
            }
        }
        // Texture.
        s.textured = (attr >> 4) & 1u;
        if (s.textured)
        {
            s.texture = resolveTexture(c);
            if (s.texture == kNone)
                s.textured = false;
            s.texFunc = c.bind.texFunc;
            s.textureAlpha = c.bind.textureAlpha;
            s.linearMag = s.linearMin = c.bind.linear;
            s.wrapU = c.wrapU, s.wrapV = c.wrapV;
        }
        // Art from memory (not a target, not a movie frame): emit() may draw it texel for pixel.
        pixelArt_ = s.textured && frame_.textures[s.texture].kind == Texture::Kind::Pixels &&
                    !(c.typedTex && c.texKind == kBindMovie);
        // Fog.
        s.fog = (attr >> 5) & 1u;
        s.fogColor = fogColor_;
        // Blend.
        s.blend = (attr >> 6) & 1u;
        if (s.blend)
        {
            s.blendOp = c.blendOp, s.blendSrc = c.blendSrc, s.blendDst = c.blendDst;
            s.blendWeight = c.blendWeight, s.blendConstant = c.blendConstant;
            // A target without alpha weighs as opaque.
            if (s.blendWeight == BlendWeight::TargetAlpha && !c.targetAlpha)
                s.blendWeight = BlendWeight::Constant, s.blendConstant = 1.0f;
        }
        // Scissor, in target pixels.
        std::copy(std::begin(c.scissor), std::end(c.scissor), s.scissor);
        ofx_ = c.ox, ofy_ = c.oy;
        texW_ = float(c.bind.width), texH_ = float(c.bind.height);
        return s;
    }

    uint32_t stateIndex(const State &s)
    {
        if (!frame_.states.empty() && frame_.states.back() == s)
            return uint32_t(frame_.states.size() - 1);
        frame_.states.push_back(s);
        return uint32_t(frame_.states.size() - 1);
    }

    static bool sameMeshDraw(const engine_gfx::MeshDraw &a, const engine_gfx::MeshDraw &b)
    {
        return a.mesh == b.mesh && a.consts == b.consts && a.bones == b.bones && a.fns[0][0] == b.fns[0][0] &&
               a.fns[0][1] == b.fns[0][1] && a.fns[1][0] == b.fns[1][0] && a.fns[1][1] == b.fns[1][1] && a.cull == b.cull &&
               a.origin[0] == b.origin[0] && a.origin[1] == b.origin[1] && a.zScale == b.zScale && a.stateColor == b.stateColor &&
               a.engineMeta == b.engineMeta;
    }

    // 16:9 (the host settings menu's aspect): every target is wider by 684 / 512 about its centre (the main buffer
    // 512 -> 684 with 86 side columns; a 128 node -> 171, 21.5; the 256 glow buffer -> 342, 43). The main camera is
    // widened (sfexa_side_camera.cpp; its programs' viewport row 0x2DA reads 342, -208, 2134, 2048), so its world
    // draws cover the full width as they are; every other draw keeps its 4:3 place in the middle. A screen layer
    // across the 4:3 width (fills, fades, copies between targets, full-screen effects; pictures only over a 16:9
    // frame) stretches to the full width. Target samples move with the screen while keeping the effect's original
    // UV displacement: a target's side columns lie beyond its 4:3 texture coordinates.
    // The picture is 16:9 when something filled the main buffer's sides (the widened world, a stretched copy or a
    // coloured fill), else its 4:3 middle (boot art, movies, menus on black).
    // Does opaque 4:3 pixel artwork (not render targets, not untextured fades/clears) cover the entire 4:3 main
    // viewport after the last widened world mesh? Covers tiled event stills / chapter cards (0x202250 -> 0x2015A0 ->
    // 0x275930, 56 tiles of 64x64), two-half cards (0x202CF0), full-width bands (512x128), and single quads, while
    // rejecting post-effect target copies, translucent overlays, portraits (456x416), and 2D backdrops behind 3D.
    static uint8_t classifyCenteredFullScreenArt(const Frame &f, const std::vector<uint32_t> &narrow,
                                                 const std::vector<uint32_t> &overlayDraws, const std::vector<uint8_t> &meshWide)
    {
        const size_t nt = f.targets.size();
        uint32_t mainTi = kNone;
        for (uint32_t i = 0; i < nt; ++i)
            if (f.targets[i].key == kMainTarget && !f.targets[i].depth)
            {
                mainTi = i;
                break;
            }
        if (mainTi == kNone || !narrow[mainTi] || !f.targets[mainTi].height)
            return 0u;
        size_t startDraw = 0;
        for (size_t di = 0; di < f.draws.size(); ++di)
        {
            const Draw &d = f.draws[di];
            if (d.mesh != kNone && d.mesh < meshWide.size() && meshWide[d.mesh] &&
                f.states[d.state].colorTarget == mainTi)
                startDraw = di + 1u;
        }
        const uint32_t visH = (f.display.height > 0u && f.display.height <= f.targets[mainTi].height) ? f.display.height : f.targets[mainTi].height;
        const float mainW = float(narrow[mainTi]), mainH = float(visH);
        constexpr int kGridX = 16, kGridY = 13;
        constexpr int kCells = kGridX * kGridY;
        uint8_t covered[kCells] = {};
        int coveredCount = 0;
        int edgeWhiteCount = 0, edgeArtCount = 0;
        const float cellW = mainW / float(kGridX), cellH = mainH / float(kGridY);

        auto wrapCoord = [](float u, uint32_t dim, Wrap mode) -> uint32_t {
            if (!dim)
                return 0u;
            if (mode == Wrap::Repeat)
            {
                u = u - std::floor(u);
                const int i = int(std::floor(u * float(dim)));
                return uint32_t(std::clamp(i, 0, int(dim) - 1));
            }
            const int i = int(std::floor(u * float(dim)));
            return uint32_t(std::clamp(i, 0, int(dim) - 1));
        };

        size_t overlayAt = 0;
        for (size_t di = startDraw; di < f.draws.size() && coveredCount < kCells; ++di)
        {
            while (overlayAt < overlayDraws.size() && overlayDraws[overlayAt] < di)
                ++overlayAt;
            if (overlayAt < overlayDraws.size() && overlayDraws[overlayAt] == di)
                continue;
            const Draw &d = f.draws[di];
            if (d.mesh != kNone || d.count < 3u)
                continue;
            const State &st = f.states[d.state];
            if (st.colorTarget != mainTi || st.topology != Topology::Triangles)
                continue;
            if ((st.colorMask & 7u) != 7u || st.markTest != MarkTest::Any)
                continue;
            if (st.alphaTest == Compare::Never)
                continue;
            if (st.scissor[0] != 0 || uint32_t(st.scissor[2]) + 1u < narrow[mainTi] ||
                st.scissor[1] != 0 || uint32_t(st.scissor[3]) + 1u < visH)
                continue;
            if (!st.textured || st.texture >= f.textures.size())
                continue;
            const Texture &tex = f.textures[st.texture];
            if (tex.kind != Texture::Kind::Pixels)
                continue;
            const bool blendOpaque =
                !st.blend ||
                (st.blendOp == BlendOp::Add && st.blendSrc == BlendFactor::One && st.blendDst == BlendFactor::Zero);
            const bool blendSrcAlpha =
                st.blend && st.blendOp == BlendOp::Add && st.blendSrc == BlendFactor::Weight &&
                st.blendDst == BlendFactor::OneMinusWeight && st.blendWeight == BlendWeight::SourceAlpha;
            if (!blendOpaque && !blendSrcAlpha)
                continue;
            const bool needVtxAlpha = blendSrcAlpha && (!st.textureAlpha || st.texFunc == TexFunc::Modulate);
            const bool needTexAlpha = (blendSrcAlpha || st.alphaTest != Compare::Always) && st.textureAlpha;
            if (needTexAlpha && (!tex.rgba || !tex.width || !tex.height || tex.rgba->size() < size_t(tex.width) * tex.height * 4u))
                continue;

            for (uint32_t p = 0; p + 3u <= d.count && coveredCount < kCells; p += 3u)
            {
                const Vertex *v = &f.vertices[d.first + p];
                if (needVtxAlpha && (((v[0].rgba >> 24) < 0x7Fu) || ((v[1].rgba >> 24) < 0x7Fu) || ((v[2].rgba >> 24) < 0x7Fu)))
                    continue;
                const float x0 = v[0].x, y0 = v[0].y, x1 = v[1].x, y1 = v[1].y, x2 = v[2].x, y2 = v[2].y;
                const float area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
                if (std::fabs(area) < 1e-4f)
                    continue;
                const float invArea = 1.0f / area;
                const float minX = std::max(0.0f, std::min({x0, x1, x2}));
                const float maxX = std::min(mainW, std::max({x0, x1, x2}));
                const float minY = std::max(0.0f, std::min({y0, y1, y2}));
                const float maxY = std::min(mainH, std::max({y0, y1, y2}));
                if (minX >= maxX || minY >= maxY)
                    continue;
                const int gx0 = std::clamp(int(std::floor(minX / cellW)), 0, kGridX - 1);
                const int gx1 = std::clamp(int(std::floor(maxX / cellW)), 0, kGridX - 1);
                const int gy0 = std::clamp(int(std::floor(minY / cellH)), 0, kGridY - 1);
                const int gy1 = std::clamp(int(std::floor(maxY / cellH)), 0, kGridY - 1);
                const float u0 = v[0].q != 0.0f ? v[0].s / v[0].q : v[0].s;
                const float t0 = v[0].q != 0.0f ? v[0].t / v[0].q : v[0].t;
                const float u1 = v[1].q != 0.0f ? v[1].s / v[1].q : v[1].s;
                const float t1 = v[1].q != 0.0f ? v[1].t / v[1].q : v[1].t;
                const float u2 = v[2].q != 0.0f ? v[2].s / v[2].q : v[2].s;
                const float t2 = v[2].q != 0.0f ? v[2].t / v[2].q : v[2].t;

                for (int gy = gy0; gy <= gy1; ++gy)
                {
                    const float cy = (float(gy) + 0.5f) * cellH;
                    for (int gx = gx0; gx <= gx1; ++gx)
                    {
                        const int idx = gy * kGridX + gx;
                        if (covered[idx])
                            continue;
                        const float cx = (float(gx) + 0.5f) * cellW;
                        const float w0 = ((x1 - cx) * (y2 - cy) - (x2 - cx) * (y1 - cy)) * invArea;
                        const float w1 = ((x2 - cx) * (y0 - cy) - (x0 - cx) * (y2 - cy)) * invArea;
                        const float w2 = 1.0f - w0 - w1;
                        if (w0 < -1e-4f || w1 < -1e-4f || w2 < -1e-4f)
                            continue;
                        if (needTexAlpha)
                        {
                            const float u = w0 * u0 + w1 * u1 + w2 * u2;
                            const float tv = w0 * t0 + w1 * t1 + w2 * t2;
                            const uint32_t tx = wrapCoord(u, tex.width, st.wrapU);
                            const uint32_t ty = wrapCoord(tv, tex.height, st.wrapV);
                            const uint8_t a = (*tex.rgba)[(size_t(ty) * tex.width + tx) * 4u + 3u];
                            if (a < 200u)
                                continue;
                        }
                        if ((gx == 0 || gx == kGridX - 1) && tex.rgba && tex.width && tex.height &&
                            tex.rgba->size() >= size_t(tex.width) * tex.height * 4u)
                        {
                            const float u = w0 * u0 + w1 * u1 + w2 * u2;
                            const float tv = w0 * t0 + w1 * t1 + w2 * t2;
                            const uint32_t tx = wrapCoord(u, tex.width, st.wrapU);
                            const uint32_t ty = wrapCoord(tv, tex.height, st.wrapV);
                            const size_t pIdx = (size_t(ty) * tex.width + tx) * 4u;
                            uint32_t pr = (*tex.rgba)[pIdx + 0u];
                            uint32_t pg = (*tex.rgba)[pIdx + 1u];
                            uint32_t pb = (*tex.rgba)[pIdx + 2u];
                            if (st.texFunc == TexFunc::Modulate)
                            {
                                const uint32_t vr = (v[0].rgba) & 255u;
                                const uint32_t vg = (v[0].rgba >> 8) & 255u;
                                const uint32_t vb = (v[0].rgba >> 16) & 255u;
                                pr = std::min(255u, (pr * vr) / 128u);
                                pg = std::min(255u, (pg * vg) / 128u);
                                pb = std::min(255u, (pb * vb) / 128u);
                            }
                            if (pr >= 240u && pg >= 240u && pb >= 240u)
                                ++edgeWhiteCount;
                            else
                                ++edgeArtCount;
                        }
                        else if (gx == 0 || gx == kGridX - 1)
                        {
                            ++edgeArtCount;
                        }
                        covered[idx] = 1u;
                        ++coveredCount;
                    }
                }
            }
        }
        if (coveredCount == kCells && edgeArtCount > 0)
            return 1u; // painted 4:3 art (chapter card / event still) -> keep 4:3
        if (edgeWhiteCount >= 20 && edgeArtCount == 0 && coveredCount >= (kCells * 3) / 4)
            return 2u; // solid white-bordered art (title screen) -> seamless wide white backdrop
        return 0u;
    }

    void sideExpand(Frame &f)
    {
        const float sideRatio = ps2_host_menu::sideColumns() / 512.0f;
        const size_t nt = f.targets.size();
        std::vector<uint32_t> narrow(nt);
        for (size_t i = 0; i < nt; ++i)
        {
            Target &t = f.targets[i];
            narrow[i] = t.width;
            t.side = float(t.width) * sideRatio;
            t.width += uint32_t(2.0f * t.side + 0.5f);
        }
        const uint8_t fullArtKind = centeredArt_ ? 1u : classifyCenteredFullScreenArt(f, narrow, overlayDraws_, meshWide_);
        const bool centeredFullArt = (fullArtKind == 1u);
        const bool whiteBorderTitle = (fullArtKind == 2u);
        enum Mode : uint32_t { Middle, Stretch, Wide, Overlay };
        std::vector<State> states;
        states.reserve(f.states.size() + 8);
        std::unordered_map<uint64_t, uint32_t> remap;
        // The state's scissor in target pixels: a full-width scissor spans the target for stretched / widened
        // draws and for screen draws over the world (Overlay: placed as 4:3 draws, a projected enemy gauge follows
        // its enemy into the side columns); otherwise it moves to the middle (widened world draws: they are in target
        // pixels already). Fixed screen art stays cut at the 4:3 edge as on the 4:3 screen.
        auto hostState = [&](uint32_t si, Mode mode) {
            const uint64_t key = uint64_t(si) << 2 | mode;
            if (auto it = remap.find(key); it != remap.end())
                return it->second;
            State s = f.states[si];
            if (s.colorTarget < nt)
            {
                const Target &t = f.targets[s.colorTarget];
                const bool full = s.scissor[0] == 0 && uint32_t(s.scissor[2]) + 1u >= narrow[s.colorTarget];
                if (full && mode != Middle)
                    s.scissor[2] = uint16_t(t.width - 1u);
                else if (mode != Wide)
                {
                    s.scissor[0] = uint16_t(std::floor(float(s.scissor[0]) + t.side));
                    s.scissor[2] = uint16_t(std::ceil(float(s.scissor[2]) + 1.0f + t.side) - 1.0f);
                }
            }
            states.push_back(s);
            return remap[key] = uint32_t(states.size() - 1);
        };
        bool filled = false, outsideFrame = false, edgeFrame = false;
        std::vector<Draw> draws;
        draws.reserve(f.draws.size() + 16);
        const bool keepPhases = !drawPhases_.empty() && drawPhases_.size() == f.draws.size();
        std::vector<uint8_t> newPhases;
        if (keepPhases)
            newPhases.reserve(f.draws.size() + 16);
        constexpr float kEdge = 8.0f; // a vertex this close to a side counts as on it (blur taps sit a few pixels off)
        size_t overlayAt = 0;
        for (size_t di = 0; di < f.draws.size(); ++di)
        {
            const Draw &d = f.draws[di];
            const uint8_t dPhase = keepPhases ? drawPhases_[di] : 0u;
            while (overlayAt < overlayDraws_.size() && overlayDraws_[overlayAt] < di)
                ++overlayAt;
            const bool overlay = overlayAt < overlayDraws_.size() && overlayDraws_[overlayAt] == di;
            const State &st = f.states[d.state];
            const uint32_t ti = st.colorTarget;
            const float o = ti < nt ? f.targets[ti].side : 0.0f;
            const bool onMain = ti < nt && f.targets[ti].key == kMainTarget;
            if (d.mesh != kNone)
            {
                const bool wide = d.mesh < meshWide_.size() && meshWide_[d.mesh];
                if (!wide && d.mesh < f.meshDraws.size())
                    f.meshDraws[d.mesh].origin[0] -= o;
                filled |= wide && onMain;
                draws.push_back({d.first, d.count, hostState(d.state, wide ? Wide : Middle), d.mesh});
                if (keepPhases)
                    newPhases.push_back(dPhase);
                continue;
            }
            const uint32_t per = st.topology == Topology::Triangles ? 3u : st.topology == Topology::Lines ? 2u : 1u;
            const Texture *tex = st.textured && st.texture < f.textures.size() ? &f.textures[st.texture] : nullptr;
            const bool stretchable = ti < nt && per == 3u && (!tex || tex->kind != Texture::Kind::Pixels);
            const float w = ti < nt ? float(narrow[ti]) : 0.0f;
            // The texture's slope along x over a triangle (s / q = a x + b y + c).
            auto slopeOf = [](const Vertex *v) {
                const float s0 = v[0].s / v[0].q, s1 = v[1].s / v[1].q, s2 = v[2].s / v[2].q;
                const float x1 = v[1].x - v[0].x, y1 = v[1].y - v[0].y, x2 = v[2].x - v[0].x, y2 = v[2].y - v[0].y;
                const float det = x1 * y2 - x2 * y1;
                return det != 0.0f ? ((s1 - s0) * y2 - (s2 - s0) * y1) / det : 0.0f;
            };
            // A screen layer: the draw's triangles together reach both 4:3 edges (a full-screen fade or picture, an
            // effect grid over a target, a band running across the screen). On the 4:3 screen it covers the width, so
            // with 16:9 the whole draw stretches to the target's width. Pictures keep their original UVs so they
            // still sample the same region of the atlas. They stretch only over a 16:9 frame: art on black keeps
            // its scale. A draw cut by a narrower scissor (a sweep inside a menu panel) is not a screen layer.
            const bool wholeWidth = st.scissor[0] == 0 && ti < nt && uint32_t(st.scissor[2]) + 1u >= narrow[ti];
            // Full-width untextured depth-clear passes (e.g. LargeMap 0x1E0820 Z-clear strips before 2D map icons)
            // must span the full widened target even inside a worldOverlay() hook, otherwise uncleared 3D terrain
            // depth outside the 4:3 middle clips world-projected icons and effects along the 4:3 edges.
            const bool depthClearLayer = !tex && st.depthWrite && st.depthTest == DepthTest::Off;
            if (ti < nt && per == 3u && (!overlay || depthClearLayer) && wholeWidth && d.count >= 3 &&
                (!tex || tex->kind != Texture::Kind::Pixels || (filled && !centeredFullArt)))
            {
                float x0 = 1e9f, x1 = -1e9f;
                for (uint32_t k = 0; k < d.count - d.count % 3u; ++k)
                    x0 = std::min(x0, f.vertices[d.first + k].x), x1 = std::max(x1, f.vertices[d.first + k].x);
                if (x0 <= kEdge && x1 >= w - kEdge)
                {
                    const float stretch = (w + 2.0f * o) / w;
                    const bool samplesTarget = tex && tex->target < nt && tex->width != 0;
                    // Add the same screen-space correction at shared vertices. A slope taken from a
                    // distorted triangle includes the effect itself and gives neighbours different UVs.
                    const float targetSlope = samplesTarget ? float(narrow[tex->target]) / (w * float(tex->width)) : 0.0f;
                    for (uint32_t r = 0; r + 3u <= d.count; r += 3)
                    {
                        Vertex *v = &f.vertices[d.first + r];
                        for (uint32_t k = 0; k < 3; ++k)
                        {
                            const float x = v[k].x * stretch, dx = x - (v[k].x + o);
                            v[k].x = x;
                            if (samplesTarget)
                                v[k].s += targetSlope * dx * v[k].q;
                            if (onMain && (tex || (v[k].rgba & 0xFFFFFFu)))
                                filled = true;
                        }
                    }
                    if (onMain)
                    {
                        ++(tex && tex->kind == Texture::Kind::Pixels ? sideStats_.layersPixels : sideStats_.layers);
                        float y0 = 1e9f, y1 = -1e9f;
                        for (uint32_t k = 0; k < d.count; ++k)
                            y0 = std::min(y0, f.vertices[d.first + k].y), y1 = std::max(y1, f.vertices[d.first + k].y);
                        char sig[160];
                        std::snprintf(sig, sizeof sig, "%s %ux%u prims %u y %.0f..%.0f blend %d",
                                      !tex ? "untextured" : tex->kind == Texture::Kind::Pixels ? "picture" : "target",
                                      tex ? tex->width : 0u, tex ? tex->height : 0u, d.count / 3u, y0, y1,
                                      int(st.blend));
                        if (diagLog() && sideStats_.layerShown < 60 && sideStats_.edgeSeen.insert(sig).second)
                        {
                            ++sideStats_.layerShown;
                            std::fprintf(stderr, "[engine:side] frame %llu: screen layer stretched to 16:9: %s%c",
                                         (unsigned long long)(serial_ + 1u), sig, 10);
                        }
                    }
                    draws.push_back({d.first, d.count - d.count % 3u, hostState(d.state, Stretch), kNone});
                    if (keepPhases)
                        newPhases.push_back(dPhase);
                    continue;
                }
            }
            float lx0 = 1e9f, lx1 = -1e9f, ly0 = 1e9f, ly1 = -1e9f; // census: kept-in-middle primitives of the draw
            uint32_t lprims = 0;
            uint32_t runFirst = d.first, runCount = 0;
            Mode runMode = Middle;
            auto flush = [&] {
                if (runCount)
                {
                    draws.push_back({runFirst, runCount, hostState(d.state, runMode), kNone});
                    if (keepPhases)
                        newPhases.push_back(dPhase);
                }
                runCount = 0;
            };
            uint32_t p = 0;
            for (; p + per <= d.count; p += per)
            {
                Vertex *v = &f.vertices[d.first + p];
                bool full = stretchable && !overlay, left = false, right = false;
                for (uint32_t k = 0; k < per && full; ++k)
                {
                    if (v[k].x <= kEdge)
                        left = true;
                    else if (v[k].x >= w - kEdge)
                        right = true;
                    else
                        full = false;
                }
                full = full && left && right;
                const Mode m = full ? Stretch : overlay ? Overlay : Middle;
                if (m != runMode)
                    flush();
                if (!runCount)
                    runFirst = d.first + p, runMode = m;
                runCount += per;
                if (!full)
                {
                    bool outside = false;
                    if (onMain && !overlay)
                    {
                        ++lprims;
                        for (uint32_t k = 0; k < per; ++k)
                            lx0 = std::min(lx0, v[k].x), lx1 = std::max(lx1, v[k].x), ly0 = std::min(ly0, v[k].y), ly1 = std::max(ly1, v[k].y);
                    }
                    for (uint32_t k = 0; k < per; ++k)
                        outside |= v[k].x < 0.0f || v[k].x > w, v[k].x += o;
                    if (outside && onMain && overlay)
                        ++sideStats_.overlayOutside;
                    else if (outside && onMain)
                    {
                        ++sideStats_.outsidePrims, outsideFrame = true;
                        if (diagLog() && sideStats_.outsideShown < 12)
                        {
                            ++sideStats_.outsideShown;
                            float x0 = v[0].x, x1 = v[0].x, y0 = v[0].y, y1 = v[0].y;
                            for (uint32_t k = 1; k < per; ++k)
                                x0 = std::min(x0, v[k].x), x1 = std::max(x1, v[k].x), y0 = std::min(y0, v[k].y), y1 = std::max(y1, v[k].y);
                            std::fprintf(stderr, "[engine:side] frame %llu: screen primitive past the 4:3 middle x %.1f..%.1f y %.1f..%.1f "
                                         "(4:3 x %.1f..%.1f) %s rgba %08x\n", (unsigned long long)(serial_ + 1u), x0, x1, y0, y1, x0 - o,
                                         x1 - o, tex ? "textured" : "untextured", v[0].rgba);
                        }
                    }
                    continue;
                }
                const float a = tex ? slopeOf(v) : 0.0f;
                for (uint32_t k = 0; k < per; ++k)
                {
                    const float dx = v[k].x < w * 0.5f ? -o : o;
                    v[k].x += o + dx;
                    if (tex)
                        v[k].s += a * dx * v[k].q;
                    if (onMain && (tex || (v[k].rgba & 0xFFFFFFu)))
                        filled = true;
                }
            }
            // Census: a screen layer kept in the 4:3 middle whose primitives together reach both 4:3 edges.
            if (lprims && lx0 <= kEdge && lx1 >= w - kEdge)
            {
                ++sideStats_.edgeLayers;
                edgeFrame = true;
                char sig[160];
                std::snprintf(sig, sizeof sig, "%s %ux%u prims %u x %.0f..%.0f y %.0f..%.0f blend %d scissor %u..%u%s",
                              !tex ? "untextured" : tex->kind == Texture::Kind::Pixels ? "pixels" : "target", tex ? tex->width : 0u,
                              tex ? tex->height : 0u, lprims, lx0, lx1, ly0, ly1, int(st.blend), unsigned(st.scissor[0]), unsigned(st.scissor[2]),
                              filled ? " over16:9" : "");
                if (sideStats_.edgeShown < 60 && sideStats_.edgeSeen.insert(sig).second)
                {
                    ++sideStats_.edgeShown;
                    std::fprintf(stderr, "[engine:side-edge] frame %llu draw %zu: %s%c", (unsigned long long)(serial_ + 1u), di, sig, 10);
                }
            }
            for (; p < d.count; ++p)
                f.vertices[d.first + p].x += o;
            if (d.count % per)
            {
                if (runMode != Middle)
                    flush();
                if (!runCount)
                    runFirst = d.first + d.count - d.count % per, runMode = Middle;
                runCount += d.count % per;
            }
            flush();
        }
        if (whiteBorderTitle && !filled)
        {
            uint32_t mainTi = kNone;
            for (uint32_t i = 0; i < nt; ++i)
                if (f.targets[i].key == kMainTarget && !f.targets[i].depth)
                {
                    mainTi = i;
                    break;
                }
            if (mainTi != kNone)
            {
                const Target &mt = f.targets[mainTi];
                const float tw = float(mt.width), th = float(mt.height);
                const float sL = std::ceil(mt.side);
                const float sR = std::floor(tw - mt.side);
                State ws{};
                ws.colorTarget = mainTi;
                ws.topology = Topology::Triangles;
                ws.depthTest = DepthTest::Off;
                ws.depthWrite = false;
                ws.colorMask = 15u;
                ws.textured = false;
                ws.blend = false;
                ws.scissor[0] = 0u;
                ws.scissor[1] = 0u;
                ws.scissor[2] = uint16_t(mt.width - 1u);
                ws.scissor[3] = uint16_t(mt.height - 1u);
                const uint32_t wsi = uint32_t(states.size());
                states.push_back(ws);
                const uint32_t vbase = uint32_t(f.vertices.size());
                auto mkV = [](float x, float y) {
                    Vertex v{};
                    v.x = x; v.y = y; v.z = 0.0f; v.q = 1.0f; v.rgba = 0x80FFFFFFu;
                    return v;
                };
                auto pushRect = [&](float x0, float y0, float x1, float y1) {
                    f.vertices.push_back(mkV(x0, y0));
                    f.vertices.push_back(mkV(x1, y0));
                    f.vertices.push_back(mkV(x1, y1));
                    f.vertices.push_back(mkV(x0, y0));
                    f.vertices.push_back(mkV(x1, y1));
                    f.vertices.push_back(mkV(x0, y1));
                };
                pushRect(0.0f, 0.0f, sL + 2.0f, th);
                pushRect(sR - 2.0f, 0.0f, tw, th);
                // Insert the white Title Screen side columns AFTER the Title Screen quads/menu (covering any 1px
                // 4:3 edge border lines on New Game/Load/Options) and BEFORE any full-width blended dimmer (Load Game),
                // so the Title Screen is seamlessly wide white and Load Game is uniformly darkened across the full aspect!
                size_t insertPos = draws.size();
                bool seenTextured = false;
                for (size_t di = 0; di < draws.size(); ++di)
                {
                    const Draw &dr = draws[di];
                    const State &ds = states[dr.state];
                    if (ds.colorTarget != mainTi)
                        continue;
                    if (ds.textured)
                        seenTextured = true;
                    else if (seenTextured && ds.blend && dr.count >= 6u && dr.first + dr.count <= f.vertices.size())
                    {
                        float x0 = f.vertices[dr.first].x, x1 = x0;
                        for (uint32_t k = 1u; k < dr.count; ++k)
                            x0 = std::min(x0, f.vertices[dr.first + k].x), x1 = std::max(x1, f.vertices[dr.first + k].x);
                        if (x1 - x0 >= 0.75f * tw)
                        {
                            insertPos = di;
                            break;
                        }
                    }
                }
                draws.insert(draws.begin() + insertPos, Draw{vbase, 12u, wsi, kNone});
                if (keepPhases)
                    newPhases.insert(newPhases.begin() + insertPos, uint8_t(FramePhase::Hud2D));
                filled = true;
            }
        }
        f.states = std::move(states);
        f.draws = std::move(draws);
        if (keepPhases)
            drawPhases_ = std::move(newPhases);
        if (centeredFullArt)
            filled = false;
        if (f.display.target < nt && f.display.width)
        {
            const Target &t = f.targets[f.display.target];
            if (filled)
                f.display.width = std::min(t.width, f.display.width + uint32_t(2.0f * t.side + 0.5f)), f.display.aspect = ps2_host_menu::targetAspect();
            else
                f.display.x = uint32_t(t.side + 0.5f);
        }
        ++(filled ? sideStats_.wide : sideStats_.middle);
        sideStats_.outsideFrames += outsideFrame && filled;
        sideStats_.edgeFrames += edgeFrame && filled;
        ps2_host_menu::sidesFilled(filled);
        if (diagLog() && filled != sideStats_.last && sideStats_.switches++ < 64)
            std::fprintf(stderr, "[engine:side] frame %llu: %s (%zu draws)\n", (unsigned long long)(serial_ + 1u),
                         filled ? "16:9" : "4:3 middle", f.draws.size());
        sideStats_.last = filled;
    }

    // The current registers as the draw state (and the vertex conversion values that follow from them).
    void refreshState(Topology topo)
    {
        const State s = buildState(topo);
        curState_ = baseState_ = stateIndex(s);
        pointState_ = kNone;
        curTopology_ = topo;
        dirty_ = false;
        zScale_ = depthBits_ == 32u ? 1.0f / 4294967296.0f : depthBits_ == 24u ? 1.0f / 16777216.0f : 1.0f / 65536.0f;
        zMax_ = depthBits_ == 32u ? 0xFFFFFFFFu : depthBits_ == 24u ? 0xFFFFFFu : 0xFFFFu;
        const uint64_t attr = attrFromPrim_ ? prim_ : prmode_;
        fst_ = (attr >> 8) & 1u;
        gouraud_ = (attr >> 3) & 1u;
    }

    // ------------------------------------------------------------------ primitives
    void vertex(uint32_t X, uint32_t Y, uint32_t Z, uint8_t F, bool kick)
    {
        const uint32_t type = uint32_t(prim_ & 7u);
        if (type == 7u)
        {
            ++approx_.prim7;
            return;
        }
        const Topology topo = type == 0u ? Topology::Points : type <= 2u ? Topology::Lines : Topology::Triangles;
        if (dirty_ || topo != curTopology_)
        {
            const State s = buildState(topo);
            const uint32_t si = stateIndex(s);
            if (si != curState_ || topo != curTopology_)
                flushDraw(), curState_ = si;
            baseState_ = si, pointState_ = kNone;
            curTopology_ = topo;
            dirty_ = false;
            zScale_ = depthBits_ == 32u ? 1.0f / 4294967296.0f : depthBits_ == 24u ? 1.0f / 16777216.0f : 1.0f / 65536.0f;
            zMax_ = depthBits_ == 32u ? 0xFFFFFFFFu : depthBits_ == 24u ? 0xFFFFFFu : 0xFFFFu;
            const uint64_t attr = attrFromPrim_ ? prim_ : prmode_;
            fst_ = (attr >> 8) & 1u;
            gouraud_ = (attr >> 3) & 1u;
        }
        QV v;
        v.x = float(X) / 16.0f - ofx_;
        v.y = float(Y) / 16.0f - ofy_;
        v.z = float(std::min(Z, zMax_)) * zScale_;
        v.fog = float(F) / 255.0f; // 255 = no fog
        v.rgba = uint32_t(rgbaq_);
        if (fst_)
        {
            v.s = float(uv_ & 0x3FFF) / 16.0f / texW_;
            v.t = float((uv_ >> 16) & 0x3FFF) / 16.0f / texH_;
            v.q = 1.0f;
        }
        else
        {
            v.s = std::bit_cast<float>(uint32_t(st_));
            v.t = std::bit_cast<float>(uint32_t(st_ >> 32));
            v.q = std::bit_cast<float>(uint32_t(rgbaq_ >> 32));
            if (!(v.q != 0.0f) || !std::isfinite(v.q))
                v.q = 1.0f;
        }
        const uint32_t need = type == 0u ? 1u : type <= 2u || type == 6u ? 2u : 3u;
        q3_[queued_++] = v;
        if (queued_ < need)
            return;
        if (kick)
            emit(type);
        switch (type)
        {
        case 2u: q3_[0] = q3_[1], queued_ = 1; break;
        case 4u: q3_[0] = q3_[1], q3_[1] = q3_[2], queued_ = 2; break;
        case 5u: q3_[1] = q3_[2], queued_ = 2; break;
        default: queued_ = 0; break;
        }
    }

    void out(const QV &v, uint32_t rgba)
    {
        frame_.vertices.push_back({v.x, v.y, v.z, v.fog, v.s, v.t, v.q, rgba});
        ++drawCount_;
    }

    // A screen primitive drawn texel for pixel. The engine samples at the integer points of the pixels it covers. Where
    // the texture coordinates move one texel per pixel along x and along y (no rotation, one q), it shows texel
    // floor(u) at each pixel. With a bilinear request and u = k + 1/2 at those points, the filter lands on texel
    // centres and shows the same texels. Such a primitive is point sampled, and du / dv (texels) move its coordinates so
    // that every host sample inside an engine pixel (the sub-points p + j / scale) stays in that pixel's texel; unmoved,
    // each texel would start half a pixel late. A bilinear request off the centres (the engine blends neighbours)
    // keeps its filter.
    bool texelPerPixel(const QV *v, uint32_t n, bool linear, float &du, float &dv)
    {
        ++pointStats_.prims;
        constexpr float kSlope = 1.0f / 256.0f;
        float u[3], t[3];
        for (uint32_t i = 0; i < n; ++i)
        {
            if (!(v[i].q != 0.0f) || (n == 3u && v[i].q != v[0].q)) // a sprite's corners each carry their own q
                return false;
            u[i] = v[i].s / v[i].q * texW_, t[i] = v[i].t / v[i].q * texH_;
        }
        float dudx, dudy, dvdx, dvdy;
        if (n == 2u)
        {
            const float dx = v[1].x - v[0].x, dy = v[1].y - v[0].y;
            if (dx == 0.0f || dy == 0.0f)
                return false;
            dudx = (u[1] - u[0]) / dx, dvdy = (t[1] - t[0]) / dy, dudy = 0.0f, dvdx = 0.0f;
        }
        else
        {
            const float x1 = v[1].x - v[0].x, y1 = v[1].y - v[0].y, x2 = v[2].x - v[0].x, y2 = v[2].y - v[0].y;
            const float det = x1 * y2 - x2 * y1;
            if (!(std::fabs(det) > 1.0f / 64.0f))
                return false;
            dudx = ((u[1] - u[0]) * y2 - (u[2] - u[0]) * y1) / det, dudy = ((u[2] - u[0]) * x1 - (u[1] - u[0]) * x2) / det;
            dvdx = ((t[1] - t[0]) * y2 - (t[2] - t[0]) * y1) / det, dvdy = ((t[2] - t[0]) * x1 - (t[1] - t[0]) * x2) / det;
        }
        if (std::fabs(std::fabs(dudx) - 1.0f) > kSlope || std::fabs(std::fabs(dvdy) - 1.0f) > kSlope ||
            std::fabs(dudy) > kSlope || std::fabs(dvdx) > kSlope)
            return false;
        ++pointStats_.texelPerPixel;
        // The coordinates at an integer point (any one: the slopes are one texel per pixel).
        const float px = std::floor(v[0].x), py = std::floor(v[0].y);
        const float up = u[0] + dudx * (px - v[0].x) + dudy * (py - v[0].y);
        const float tp = t[0] + dvdx * (px - v[0].x) + dvdy * (py - v[0].y);
        const float fu = up - std::floor(up), fv = tp - std::floor(tp);
        if (linear)
        {
            ++pointStats_.offsets[std::min(15u, uint32_t(fu * 16.0f + 0.5f) & 15u)];
            constexpr float kCentre = 1.0f / 16.0f + 1.0f / 4096.0f;
            if (std::fabs(fu - 0.5f) > kCentre || std::fabs(fv - 0.5f) > kCentre)
            {
                ++pointStats_.blended;
                return false;
            }
            ++pointStats_.pointed;
        }
        else
            ++pointStats_.nearest;
        // floor(u) at p over p .. p + 1: u at p + 15/32 to the texel's centre (margins for scales up to 32).
        du = 0.5f - fu - dudx * (15.0f / 32.0f) - dudy * (15.0f / 32.0f);
        dv = 0.5f - fv - dvdx * (15.0f / 32.0f) - dvdy * (15.0f / 32.0f);
        return true;
    }

    void emit(uint32_t type)
    {
        if (curState_ != kNone && frame_.states[curState_].colorTarget == kNone)
        {
            ++approx_.targetMiss;
            return;
        }
        QV moved[3];
        const QV *q = q3_;
        if (type >= 3u && pixelArt_ && baseState_ != kNone)
        {
            uint32_t want = baseState_;
            uint8_t wantSnapped = 0u;
            float wantUnshiftU = 0.0f, wantUnshiftV = 0.0f;
            const uint32_t n = type == 6u ? 2u : 3u;
            float du = 0, dv = 0;
            const State &base = frame_.states[baseState_];
            const bool linear = base.linearMag || base.linearMin;
            if (texelPerPixel(q3_, n, linear, du, dv))
            {
                wantSnapped = 1u;
                wantUnshiftU = (texW_ > 0.0f) ? (-du / texW_) : 0.0f;
                wantUnshiftV = (texH_ > 0.0f) ? (-dv / texH_) : 0.0f;
                for (uint32_t i = 0; i < n; ++i)
                {
                    moved[i] = q3_[i];
                    moved[i].s += du / texW_ * moved[i].q;
                    moved[i].t += dv / texH_ * moved[i].q;
                }
                // Point-sampled 1:1 sprites at fractional screen positions (e.g. rotating minimap N/S/E/W compass
                // letters): anchoring to floor(v[0].x) shifts the sprite's UV span into the adjacent atlas texel at
                // the left or right edge. Keep the sprite strictly within its own integer texel span.
                if (!linear && n == 2u)
                {
                    auto snapAxis = [](float c0, float c1, float dim, float &out0, float &out1) {
                        const float span = std::fabs(c1 - c0);
                        const float rounded = std::round(span);
                        if (rounded >= 1.0f && std::fabs(span - rounded) <= 1.0f / 64.0f)
                        {
                            const float lo = std::floor(std::min(c0, c1) + 1e-4f);
                            const float hi = lo + rounded;
                            constexpr float kEps = 1e-3f;
                            if (c0 <= c1)
                                out0 = (lo + kEps) / dim, out1 = (hi - kEps) / dim;
                            else
                                out0 = (hi - kEps) / dim, out1 = (lo + kEps) / dim;
                            return true;
                        }
                        return false;
                    };
                    float s0, s1, t0, t1;
                    if (snapAxis(q3_[0].s / q3_[0].q * texW_, q3_[1].s / q3_[1].q * texW_, texW_, s0, s1))
                    {
                        moved[0].s = s0 * moved[0].q, moved[1].s = s1 * moved[1].q;
                        wantUnshiftU = 0.0f;
                    }
                    if (snapAxis(q3_[0].t / q3_[0].q * texH_, q3_[1].t / q3_[1].q * texH_, texH_, t0, t1))
                    {
                        moved[0].t = t0 * moved[0].q, moved[1].t = t1 * moved[1].q;
                        wantUnshiftV = 0.0f;
                    }
                }
                q = moved;
                if (linear)
                {
                    if (pointState_ == kNone)
                    {
                        State s = base;
                        s.linearMag = s.linearMin = false;
                        pointState_ = stateIndex(s);
                    }
                    want = pointState_;
                }
            }
            if (want != curState_ || wantSnapped != curTexelSnapped_ ||
                std::fabs(wantUnshiftU - curHdUvUnshift_[0]) > 1e-6f ||
                std::fabs(wantUnshiftV - curHdUvUnshift_[1]) > 1e-6f)
            {
                flushDraw();
                curState_ = want;
                curTexelSnapped_ = wantSnapped;
                curHdUvUnshift_[0] = wantUnshiftU;
                curHdUvUnshift_[1] = wantUnshiftV;
            }
        }
        else if (curTexelSnapped_ != 0u)
        {
            flushDraw();
            curTexelSnapped_ = 0u;
            curHdUvUnshift_[0] = 0.0f;
            curHdUvUnshift_[1] = 0.0f;
        }
        if (drawCount_ == 0)
            drawFirst_ = uint32_t(frame_.vertices.size());
        if (type == 0u)
            out(q[0], q[0].rgba);
        else if (type == 1u || type == 2u)
        {
            const uint32_t c1 = q[1].rgba;
            out(q[0], gouraud_ ? q[0].rgba : c1), out(q[1], c1);
        }
        else if (type == 6u)
        {
            // Sprite: two corners -> two triangles, flat colour, depth and fog of the second corner.
            QV a = q[0], b = q[1];
            a.z = b.z, a.fog = b.fog;
            QV c = a, d = a;
            c.x = b.x, c.s = b.s / b.q * a.q; // b's s / q at a's q
            c.q = a.q;
            d.y = b.y, d.t = b.t / b.q * a.q;
            d.q = a.q;
            QV bb = b;
            bb.s = b.s / b.q * a.q, bb.t = b.t / b.q * a.q, bb.q = a.q;
            const uint32_t col = b.rgba;
            out(a, col), out(c, col), out(d, col);
            out(c, col), out(bb, col), out(d, col);
        }
        else
        {
            const uint32_t c2 = q[2].rgba;
            out(q[0], gouraud_ ? q[0].rgba : c2), out(q[1], gouraud_ ? q[1].rgba : c2), out(q[2], c2);
        }
    }

    void flushDraw()
    {
        if (drawCount_)
        {
            Draw &prev = frame_.draws.empty() ? dummyDraw_ : frame_.draws.back();
            const bool prevOverlay = !overlayDraws_.empty() && overlayDraws_.back() + 1u == frame_.draws.size();
            const bool samePhase = !trackPhases_ || drawPhases_.empty() || drawPhases_.back() == curDrawPhase_;
            const bool sameSnap = (prev.texelSnapped == curTexelSnapped_) &&
                                  (prev.hdUvUnshift[0] == curHdUvUnshift_[0]) &&
                                  (prev.hdUvUnshift[1] == curHdUvUnshift_[1]);
            if (!frame_.draws.empty() && prev.mesh == kNone && prev.state == curState_ && prev.first + prev.count == drawFirst_ &&
                prevOverlay == overlay_ && samePhase && sameSnap)
                prev.count += drawCount_;
            else
            {
                Draw nd{drawFirst_, drawCount_, curState_};
                nd.hdUvUnshift[0] = curHdUvUnshift_[0];
                nd.hdUvUnshift[1] = curHdUvUnshift_[1];
                nd.texelSnapped = curTexelSnapped_;
                frame_.draws.push_back(nd);
                if (trackPhases_)
                    drawPhases_.push_back(curDrawPhase_);
                if (overlay_)
                    overlayDraws_.push_back(uint32_t(frame_.draws.size() - 1u));
            }
        }
        drawCount_ = 0;
        curTexelSnapped_ = 0u;
        curHdUvUnshift_[0] = 0.0f;
        curHdUvUnshift_[1] = 0.0f;
    }

    // Computes lightweight post-sideExpand Frame::phaseRanges for BOTH Classic Geo and Geo RT (0.00 ms overhead).
    void finalizePhaseRanges(Frame &f) const
    {
        f.phaseRanges = PhaseRanges{};
        const size_t nDraws = f.draws.size();
        const size_t nTargets = f.targets.size();
        if (!nDraws || !nTargets)
            return;

        const bool havePhases = (drawPhases_.size() == nDraws);
        uint32_t target3dCount[32] = {};
        uint32_t bestCount = 0u;
        uint32_t mainTarget = kNone;

        for (size_t i = 0; i < nDraws; ++i)
        {
            const uint32_t idx = uint32_t(i);
            const Draw &d = f.draws[i];
            if (havePhases)
            {
                const uint8_t ph = drawPhases_[i];
                if (ph < uint8_t(FramePhase::Count))
                {
                    PhaseRange &r = f.phaseRanges.ranges[ph];
                    if (r.begin == kNone)
                        r.begin = idx;
                    r.end = idx + 1u;
                    f.phaseRanges.phaseSeenMask |= (1u << uint32_t(ph));
                    if ((ph == uint8_t(FramePhase::PostFX) || ph == uint8_t(FramePhase::Hud2D)) &&
                        f.phaseRanges.firstPostFxOrHud == kNone)
                        f.phaseRanges.firstPostFxOrHud = idx;
                    if (ph == uint8_t(FramePhase::Hud2D) && f.phaseRanges.firstHud == kNone)
                        f.phaseRanges.firstHud = idx;
                    if ((ph == uint8_t(FramePhase::WorldStart) || ph == uint8_t(FramePhase::WorldOpaque)) &&
                        f.phaseRanges.worldStart == kNone)
                        f.phaseRanges.worldStart = idx;
                }
            }
            if (d.mesh != kNone && d.state < f.states.size())
            {
                const State &st = f.states[d.state];
                if (st.depthWrite && st.colorTarget < nTargets && !f.targets[st.colorTarget].depth)
                {
                    const uint32_t ct = st.colorTarget;
                    if (ct < 32u)
                    {
                        if (++target3dCount[ct] > bestCount)
                        {
                            bestCount = target3dCount[ct];
                            mainTarget = ct;
                        }
                    }
                    else if (mainTarget == kNone)
                    {
                        mainTarget = ct;
                    }
                }
            }
        }

        f.phaseRanges.mainTarget = mainTarget;
        const bool hasExplicitBoundary = (f.phaseRanges.firstPostFxOrHud != kNone);
        const size_t scanEnd = hasExplicitBoundary ? size_t(f.phaseRanges.firstPostFxOrHud) : nDraws;
        if (mainTarget != kNone)
        {
            uint32_t last3d = kNone;
            for (size_t i = 0; i < scanEnd; ++i)
            {
                const Draw &d = f.draws[i];
                if (d.state >= f.states.size())
                    continue;
                const State &st = f.states[d.state];
                if (!hasExplicitBoundary && st.colorTarget == f.display.target && st.colorTarget != mainTarget &&
                    st.textured && st.texture < f.textures.size() &&
                    f.textures[st.texture].kind != Texture::Kind::Pixels &&
                    f.textures[st.texture].target == mainTarget && last3d != kNone)
                    break;
                if (st.colorTarget == mainTarget && d.mesh != kNone &&
                    (st.depthWrite || st.depthTest != DepthTest::Off))
                {
                    last3d = uint32_t(i);
                }
            }
            f.phaseRanges.last3dDraw = last3d;
        }
        // Valid whenever any non-FrameStart/DisplayCopy engine phase was observed in this frame.
        constexpr uint32_t kNonTrivialMask = ~((1u << uint32_t(FramePhase::FrameStart)) | (1u << uint32_t(FramePhase::DisplayCopy)));
        f.phaseRanges.valid = havePhases && ((f.phaseRanges.phaseSeenMask & kNonTrivialMask) != 0u);
    }

    // Computes exact post-sideExpand 3D->PostFX/Hud2D boundary for Hybrid Raster Motion Vectors (Stage 4).
    // Reuses Frame::phaseRanges directly (zero duplicate scan).
    void finalizeRmvBoundaries(Frame &f) const
    {
        f.rmv.last3dDrawIdx = f.phaseRanges.last3dDraw;
        f.rmv.hasExplicitPhase = (f.phaseRanges.firstPostFxOrHud != kNone);
        f.rmv.firstHudDrawIdx = (f.phaseRanges.firstHud != kNone)
                                    ? f.phaseRanges.firstHud
                                    : (f.rmv.hasExplicitPhase ? f.phaseRanges.firstPostFxOrHud : kNone);
    }

    // One frame in words: targets, display, per target the vertex bounds, the first draws' states.
    // Opt-in via PS2X_ENGINE_LOG_FRAME=<frame> (default 0 = off in release builds).
    static constexpr uint64_t logFrameAt() noexcept { return 0ull; }
    void logFrame(const Frame &f) const
    {
        std::fprintf(stderr, "[engine] frame %llu: %zu targets, display target %u at %u,%u %ux%u\n", (unsigned long long)f.serial,
                     f.targets.size(), f.display.target, f.display.x, f.display.y, f.display.width, f.display.height);
        for (size_t i = 0; i < f.textures.size(); ++i)
        {
            const Texture &t = f.textures[i];
            std::fprintf(stderr, "[engine]   texture %zu: kind %u %ux%u target %d y %u constant alpha %d %.3f table %d\n", i, unsigned(t.kind),
                         t.width, t.height, t.target == kNone ? -1 : int(t.target), t.targetY, int(t.constantAlpha), t.alpha, t.table ? 1 : 0);
        }
        for (size_t i = 0; i < f.targets.size(); ++i)
        {
            float x0 = 1e9f, y0 = 1e9f, x1 = -1e9f, y1 = -1e9f, z0 = 1e9f, z1 = -1e9f;
            uint32_t draws = 0, verts = 0;
            for (const Draw &d : f.draws)
                if (f.states[d.state].colorTarget == i && d.mesh == kNone)
                {
                    ++draws, verts += d.count;
                    for (uint32_t v = d.first; v < d.first + d.count; ++v)
                    {
                        const auto &p = f.vertices[v];
                        x0 = std::min(x0, p.x), x1 = std::max(x1, p.x), y0 = std::min(y0, p.y), y1 = std::max(y1, p.y);
                        z0 = std::min(z0, p.z), z1 = std::max(z1, p.z);
                    }
                }
            std::fprintf(stderr, "[engine]   target %zu key %llx %ux%u%s: %u draws %u vertices, x %.1f..%.1f y %.1f..%.1f z %g..%g\n", i,
                         (unsigned long long)f.targets[i].key, f.targets[i].width, f.targets[i].height, f.targets[i].depth ? " depth" : "",
                         draws, verts, x0, x1, y0, y1, z0, z1);
        }
        for (size_t i = 0; i < f.draws.size(); ++i)
        {
            const Draw &d = f.draws[i];
            const State &s = f.states[d.state];
            if (d.mesh != kNone)
            {
                const engine_gfx::MeshDraw &m = f.meshDraws[d.mesh];
                std::fprintf(stderr, "[engine]   draw %zu: mesh %u corners %u topo %u ct %u dt %u tex %u fns %u/%u %u/%u cull %u consts %u bones %u "
                                     "texfunc %u ta %u ztest %u zw %u mask %x atest %u ref %.3f blend %u (op %u %u %u w %u %.3f) fog %u color %08x mark %u/%u\n", i,
                             m.mesh, d.count, unsigned(s.topology), s.colorTarget, s.depthTarget, s.texture, m.fns[0][0], m.fns[0][1],
                             m.fns[1][0], m.fns[1][1], m.cull, m.consts, m.bones, unsigned(s.texFunc), s.textureAlpha, unsigned(s.depthTest),
                             s.depthWrite, s.colorMask, unsigned(s.alphaTest), s.alphaRef, s.blend, unsigned(s.blendOp), unsigned(s.blendSrc),
                             unsigned(s.blendDst), unsigned(s.blendWeight), s.blendConstant, s.fog, m.stateColor, unsigned(s.markTest),
                             unsigned(s.markWrite));
                continue;
            }
            const auto &v = f.vertices[d.first];
            std::fprintf(stderr,
                         "[engine]   draw %zu: %u verts topo %u ct %u dt %u tex %u texfunc %u ta %u ztest %u zw %u mask %x atest %u ref %.3f "
                         "blend %u (op %u %u %u w %u %.3f) fog %u scissor %u,%u..%u,%u v0 %.1f,%.1f z %g stq %g,%g,%g rgba %08x mark %u/%u\n",
                         i, d.count, unsigned(s.topology), s.colorTarget, s.depthTarget, s.texture, unsigned(s.texFunc), s.textureAlpha,
                         unsigned(s.depthTest), s.depthWrite, s.colorMask, unsigned(s.alphaTest), s.alphaRef, s.blend, unsigned(s.blendOp),
                         unsigned(s.blendSrc), unsigned(s.blendDst), unsigned(s.blendWeight), s.blendConstant, s.fog, s.scissor[0],
                         s.scissor[1], s.scissor[2], s.scissor[3], v.x, v.y, v.z, v.s, v.t, v.q, v.rgba, unsigned(s.markTest),
                         unsigned(s.markWrite));
            if (d.count <= 48)
                for (uint32_t k = 1; k < d.count; ++k)
                {
                    const auto &w = f.vertices[d.first + k];
                    std::fprintf(stderr, "[engine]     v%u %.2f,%.2f stq %g,%g,%g\n", k, w.x, w.y, w.s, w.t, w.q);
                }
            if (d.count <= 12)
                std::fprintf(stderr, "[engine]     sampler mag %u min %u wrap %u/%u\n", s.linearMag, s.linearMin, unsigned(s.wrapU),
                             unsigned(s.wrapV));
        }
    }

    void evictDecoded()
    {
        for (auto it = decoded_.begin(); it != decoded_.end();)
            if (serial_ - it->second.lastFrame > 600u)
                it = decoded_.erase(it);
            else
                ++it;
        for (auto it = history_.begin(); it != history_.end();)
            if (serial_ > it->second.serial + 8u)
                it = history_.erase(it);
            else
                ++it;
    }

    const uint8_t *rdram_ = nullptr;
    Ctx ctx_[2];
    uint64_t prim_ = 0, prmode_ = 0, rgbaq_ = 0x3F80000080808080ull, st_ = 0, uv_ = 0;
    // Engine state outside the contexts: attributes from the primitive (draw environment) or the attribute call
    // (after 0x198D70), fog colour.
    bool attrFromPrim_ = true;
    bool pixelArt_ = false;                              // the current state's texture: art from memory (buildState)
    uint32_t baseState_ = kNone, pointState_ = kNone; // the current state as built; its point-sampled copy (emit)
    uint32_t fogColor_ = 0xFFFFFF;
    uint64_t stateCalls_ = 0, screenDraws_ = 0;
    uint32_t material_ = 0x18;
    uint8_t fog_ = 0;
    float q_ = 1.0f;
    std::unordered_map<uint64_t, Decoded> decoded_;
    // Engine targets: the draw environment (0x481650); the node and glow buffers by their descriptor value.
    uint32_t env_ = 0, displayW_ = 0, displayH_ = 0;
    Environment envCfg_;
    std::unordered_map<uint32_t, TargetInfo> targets_;
    std::map<uint32_t, uint64_t> unknownTargets_;

    Frame frame_;
    struct FrameCapHw
    {
        size_t vertices = 0, draws = 0, states = 0, targets = 0, textures = 0;
        size_t corners = 0, meshes = 0, consts = 0, meshDraws = 0;
        size_t ptDrawMeta = 0, ptDynLights = 0, rmvBones = 0, overlays3D = 0, overlaySpans = 0;
    } frameCapHw_;
    bool overlay_ = false;
    uint32_t curOverlayAnchor_ = kNone;
    bool centeredArt_ = false;
    bool trackPhases_ = false;
    uint8_t curDrawPhase_ = 0u;
    std::vector<uint8_t> drawPhases_;      // parallel to frame_.draws ONLY when RMV is active (empty when OFF)
    std::vector<uint32_t> overlayDraws_; // indices into frame_.draws of worldOverlay() draws, ascending
    std::unordered_map<uint64_t, uint32_t> targetIdx_;
    std::unordered_map<uint64_t, TexEntry> textureIdx_;
    std::unordered_map<uint64_t, uint32_t> stateIdx_;
    bool dirty_ = true;
    uint32_t curState_ = kNone;
    Topology curTopology_ = Topology::Triangles;
    uint32_t drawFirst_ = 0, drawCount_ = 0;
    uint8_t curTexelSnapped_ = 0u;
    float curHdUvUnshift_[2] = {0.0f, 0.0f};
    Draw dummyDraw_{};
    QV q3_[3]{};
    uint32_t queued_ = 0;
    float ofx_ = 0, ofy_ = 0, texW_ = 1, texH_ = 1, zScale_ = 1.0f / 16777216.0f;
    uint32_t depthBits_ = 24, zMax_ = 0xFFFFFF;
    bool fst_ = false, gouraud_ = true;
    uint64_t serial_ = 0;
    BuildStats stats_;
    Approx approx_;
    std::unordered_map<uint32_t, Captured> captured_;
    std::unordered_map<uint32_t, Captured> replayed_;  // by record, as the replayed list has uploaded it so far
    std::unordered_map<uint64_t, Captured> history_;   // by generation: captures the list has not replayed yet
    std::map<uint32_t, uint64_t> partialSeen_;
    std::map<std::string, uint64_t> survey_;
    std::vector<uint8_t> meshWide_;                    // per frame mesh draw: drawn by the widened main camera
    struct
    {
        uint64_t wide = 0, middle = 0, switches = 0;
        uint64_t outsidePrims = 0, outsideFrames = 0; // 4:3 screen primitives reaching past the middle (main buffer)
        uint32_t outsideShown = 0;
        uint64_t overlayOutside = 0; // world overlay primitives reaching into the side columns
        uint64_t layers = 0, layersPixels = 0; // screen layers stretched to 16:9 (Pixels art ones apart)
        uint64_t edgeLayers = 0, edgeFrames = 0; // census: middle layers spanning the 4:3 width (frames: 16:9 ones)
        uint32_t edgeShown = 0, layerShown = 0;
        std::unordered_set<std::string> edgeSeen;
        bool last = false;
    } sideStats_;
    std::unordered_map<uint32_t, Movie> movies_;
    uint64_t captureGeneration_ = 0;
    TexStats texStats_;
    PointStats pointStats_;
    std::map<uint64_t, uint64_t> untyped_;
    std::map<uint32_t, uint64_t> recordMissed_;
    std::map<uint32_t, uint64_t> liveRecords_; // records read from RAM: no upload call was seen for them
};
} // namespace SfexaEngine
