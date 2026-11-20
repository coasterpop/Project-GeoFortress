// Native model draw (no VU1, no GIF, no GS): the math of the engine's VU1 model programs, run by the GPU on
// the part's vertex rows (decoded once from PXVB, overrides/sfexa_native_pxvb.h) and on the constant rows the
// engine uploaded for the draw (0x12F540). One shader with switches; which switches a program needs comes
// from overrides/sfexa_native_programs.h. Reference: notes/engine_draw_map.md, "What the 205 VU1 programs
// compute" and the read of 0x358770 / 0x35AE80.
//
// Output is clip space for the GPU rasterizer: the VU program's screen position
//   screen = (M * p) * projScale / w + projOffset          (GS 12.4 units, Z in depth units)
// is rewritten as clip = (M * p) * projScale + projOffset * w - origin * w, so the GPU divides and
// interpolates UV with perspective exactly where the GS used STQ, and clips instead of the VU clipper.
// Colour and fog are screen-linear on the GS (Gouraud), so they are noperspective here.

// Compact constant rows of one draw (VU1 data address -> row):
#define C_UV       0   // 0xDA offset (xy UV, w fog), 0xDB scale (xy UV, w fog)
#define C_MAT      6   // 0x1F0..0x1FF: material 0x1F0-0x1F3, second material 0x1F4-0x1F7, guard 0x1FA-0x1FB, M 0x1FC-0x1FF
#define C_PROJ     22  // 0x2DA scale, 0x2DB offset, 0x2DC..0x2DF option rows
#define C_LIGHT    28  // 0x3F0..0x3FF: UV matrix 0x3F0 / 0x3F4, light directions 0x3F8-0x3FB, light colours 0x3FC-0x3FF
#define C_BONES    44  // 0x180..0x1EF bone palette (rows; the vertex indices are row offsets from 0x180)
#define C_ROWS     156

// Option bits (ProgramOptions in sfexa_native_programs.h).
#define O_LIT        (1u << 0)
#define O_INT_NORMAL (1u << 1)
#define O_INT_UV     (1u << 2)
#define O_UV_POS     (1u << 3)   // UV = 0x3F0 matrix * position
#define O_UV_NRM     (1u << 4)   // UV = 0x3F4 matrix * normal
#define O_BONES1     (1u << 5)
#define O_BONES2     (1u << 6)
#define O_BONES4     (1u << 7)
#define O_FOG        (1u << 8)   // PRMODE FGE of the material
#define O_TEXTURE    (1u << 9)   // PRMODE TME
#define O_SECOND     (1u << 10)  // second pass of a two-pass program (material 0x1F4)

struct Draw
{
    uint rowBase;     // first vertex row of the part in Rows
    uint indexBase;   // first index in Indices
    uint constBase;   // first constant row in Consts
    uint options;
    float2 origin;    // GS XYOFFSET in pixels (12.4 / 16) of the frame
    float2 invHalf;   // 2 / target size in GS pixels
    float depthScale; // 1 / 2^24 (PSMZ24) or 1 / 2^32 (PSMZ32)
    uint rowsPerVertex;
    uint texflags;    // bit 0 TME, bit 1 TCC, bits 2-3 TFX (TEX0 of the material)
    uint test;        // GS TEST as the engine wrote it (ATE bit 0, ATST 1-3, AREF 4-11, AFAIL 12-13)
    uint alpha;       // GS ALPHA bits 0-7 (A, B, C, D), FIX in bits 8-15
    uint fogcol;      // FOGCOL 0x00BBGGRR
    uint alphaPass;   // 0 keep fragments passing the alpha test, 1 keep the failing ones (AFAIL second pass)
    uint pad;
};

// RHI bindings: storage buffer slots from 0, texture slots from 16 (rhi_vulkan.cpp kTextureBinding).
[[vk::binding(0, 0)]] StructuredBuffer<uint4> Rows;
[[vk::binding(1, 0)]] StructuredBuffer<uint> Indices;
[[vk::binding(2, 0)]] StructuredBuffer<float4> Consts;
[[vk::binding(3, 0)]] StructuredBuffer<Draw> Draws;
[[vk::combinedImageSampler]] [[vk::binding(16, 0)]] Texture2D<float4> MaterialTex;
[[vk::combinedImageSampler]] [[vk::binding(16, 0)]] SamplerState MaterialSampler;

[[vk::push_constant]] struct { uint draw; } Push;

struct VsOut
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;                 // perspective (GS STQ)
    noperspective float4 color : COLOR0;   // 0..255, GS Gouraud
    noperspective float fog : FOG;         // 0..255
};

float4 C(Draw d, uint row) { return Consts[d.constBase + row]; }

float3 mulRows(float4 r0, float4 r1, float4 r2, float4 r3, float4 v)
{
    // VU MULAx/MADDAy/MADDAz/MADDw: rows are the columns of the matrix.
    return (r0 * v.x + r1 * v.y + r2 * v.z + r3 * v.w).xyz;
}

float4 mulRows4(float4 r0, float4 r1, float4 r2, float4 r3, float4 v)
{
    return r0 * v.x + r1 * v.y + r2 * v.z + r3 * v.w;
}

VsOut VSMain(uint vertexId : SV_VertexID)
{
    const Draw d = Draws[Push.draw];
    const uint vertex = Indices[d.indexBase + vertexId];
    const uint row = d.rowBase + vertex * d.rowsPerVertex;
    const uint4 r0 = Rows[row], r1 = Rows[row + 1], r2 = Rows[row + 2];

    float4 p = float4(asfloat(r0.xyz), 1.0);
    float4 n = (d.options & O_INT_NORMAL) ? float4(float3(int3(r1.xyz)) / 4096.0, 1.0) : float4(asfloat(r1.xyz), 1.0);
    float2 uv = (d.options & O_INT_UV) ? float2(int2(r2.xy)) / 4096.0 : asfloat(r2.xy);

    if (d.options & (O_BONES1 | O_BONES2 | O_BONES4))
    {
        // Bone matrices at 0x180 + the integer in the vertex row; position w is 1, the normal keeps row 1 .w
        // (the skinned programs take the ambient factor from it, the rigid ones use 1).
        //   1 bone  (0x35D4B0): row 2 .w.
        //   2 bones (0x35EE50): row 2 .z times w = row 0 .w, row 2 .w times 1 - w.
        //   4 bones (0x358B30): row 2 .z x row 0 .w, row 2 .w x row 3 .x, row 3 .z x row 3 .y,
        //                       row 3 .w x (1 - the three).
        uint bone[4];
        float weight[4];
        uint count = 1;
        if (d.options & O_BONES1)
        {
            bone[0] = r2.w; weight[0] = 1.0;
        }
        else if (d.options & O_BONES2)
        {
            const float w0 = asfloat(r0.w);
            bone[0] = r2.z; weight[0] = w0;
            bone[1] = r2.w; weight[1] = 1.0 - w0;
            count = 2;
        }
        else
        {
            const uint4 r3 = Rows[row + 3];
            const float w0 = asfloat(r0.w), w1 = asfloat(r3.x), w2 = asfloat(r3.y);
            bone[0] = r2.z; weight[0] = w0;
            bone[1] = r2.w; weight[1] = w1;
            bone[2] = r3.z; weight[2] = w2;
            bone[3] = r3.w; weight[3] = ((1.0 - w0) - w1) - w2;
            count = 4;
        }
        float4 sp = 0;
        float3 sn = 0;
        for (uint i = 0; i < count; ++i)
        {
            const uint b = C_BONES + (bone[i] & 0xFFFFu);
            const float4 c0 = C(d, b), c1 = C(d, b + 1), c2 = C(d, b + 2), c3 = C(d, b + 3);
            sp += mulRows4(c0, c1, c2, c3, p) * weight[i];
            sn += mulRows(c0, c1, c2, 0, float4(n.xyz, 0)) * weight[i];
        }
        p = sp;
        n = float4(sn, asfloat(r1.w));
    }

    // Local to clip (0x1FC..0x1FF), perspective as the VU: Q = 1 / w.
    const float4 clip = mulRows4(C(d, C_MAT + 12), C(d, C_MAT + 13), C(d, C_MAT + 14), C(d, C_MAT + 15), p);
    const float4 scale = C(d, C_PROJ + 0), offset = C(d, C_PROJ + 1);
    const float w = clip.w;
    const float3 screenTimesW = clip.xyz * scale.xyz + offset.xyz * w; // screen * w, GS units (12.4 as float)

    VsOut o;
    o.position.x = (screenTimesW.x - d.origin.x * w) * d.invHalf.x - w;
    o.position.y = (screenTimesW.y - d.origin.y * w) * d.invHalf.y - w;
    o.position.z = screenTimesW.z * d.depthScale;
    o.position.w = w;

    // Fog: F = clamp(fogOffset + fogScale * Q, 0, 255).
    const float4 uvOff = C(d, C_UV + 0), uvScale = C(d, C_UV + 1);
    o.fog = clamp(uvOff.w + uvScale.w / w, 0.0, 255.0);

    // Texture coordinates.
    if (d.options & O_UV_POS)
        uv = mulRows(C(d, C_LIGHT + 0), C(d, C_LIGHT + 1), C(d, C_LIGHT + 2), C(d, C_LIGHT + 3), p).xy;
    else if (d.options & O_UV_NRM)
        uv = mulRows(C(d, C_LIGHT + 4), C(d, C_LIGHT + 5), C(d, C_LIGHT + 6), C(d, C_LIGHT + 7), float4(n.xyz, 1.0)).xy;
    o.uv = uv * uvScale.xy + uvOff.xy;

    // Colour.
    const uint mat = (d.options & O_SECOND) ? C_MAT + 4 : C_MAT;
    if (d.options & O_LIT)
    {
        // n' = max(L * (n, 1), 0); c = sum_k colour_k * material * n'_k; min with material row 3 (.y RGB, .z A).
        const float4 nl = max(mulRows4(C(d, C_LIGHT + 8), C(d, C_LIGHT + 9), C(d, C_LIGHT + 10), C(d, C_LIGHT + 11), n), 0.0);
        const float4 m0 = C(d, mat), m1 = C(d, mat + 1), m3 = C(d, mat + 3);
        float4 c = C(d, C_LIGHT + 12) * m0 * nl.x + C(d, C_LIGHT + 13) * m0 * nl.y + C(d, C_LIGHT + 14) * m0 * nl.z +
                   C(d, C_LIGHT + 15) * m1 * nl.w;
        c = float4(min(c.xyz, m3.y), min(c.w, m3.z));
        o.color = trunc(max(c, 0.0)); // FTOI0
    }
    else
    {
        o.color = float4(r1); // prelit: the V4-8 colour row goes out as RGBAQ unchanged
    }
    return o;
}

// Pixel part: the GS texture function, alpha test and fog of draw.hlsl on the native draw's material, with
// blending left to the fixed-function unit (dual source: output 1 carries the blend coefficients).
struct PsOut
{
    [[vk::location(0)]] [[vk::index(0)]] float4 c0 : SV_Target0;
    [[vk::location(0)]] [[vk::index(1)]] float4 c1 : SV_Target1;
};

bool alphaTest(uint test, float a)
{
    if ((test & 1u) == 0u)
        return true;
    const float r = float((test >> 4) & 0xffu);
    switch ((test >> 1) & 7u)
    {
    case 0u: return false;
    case 1u: return true;
    case 2u: return a < r;
    case 3u: return a <= r;
    case 4u: return a == r;
    case 5u: return a >= r;
    case 6u: return a > r;
    default: return a != r;
    }
}

PsOut PSMain(VsOut i)
{
    const Draw d = Draws[Push.draw];
    float4 color = clamp(floor(i.color + 1.0 / 256.0), 0.0, 255.0);
    if (d.texflags & 1u)
    {
        const bool tcc = (d.texflags & 2u) != 0u;
        const uint tfx = (d.texflags >> 2) & 3u;
        const float4 t = round(MaterialTex.Sample(MaterialSampler, i.uv) * 255.0);
        float4 c;
        if (tfx == 1u) // DECAL
        {
            c = t;
            if (!tcc)
                c.a = color.a;
        }
        else
        {
            c = clamp(floor(color * t * (1.0 / 128.0)), 0.0, 255.0);
            if (tfx == 0u) // MODULATE
            {
                if (!tcc)
                    c.a = color.a;
            }
            else // HIGHLIGHT / HIGHLIGHT2
            {
                c.rgb += color.a;
                c.a = tcc ? (tfx == 2u ? t.a + color.a : t.a) : color.a;
                c = clamp(c, 0.0, 255.0);
            }
        }
        color = c;
    }
    if (d.options & O_FOG)
    {
        const float fog = round(i.fog);
        const float3 fc = float3(d.fogcol & 0xffu, (d.fogcol >> 8) & 0xffu, (d.fogcol >> 16) & 0xffu);
        color.rgb = floor(fc + ((color.rgb - fc) * fog) * (1.0 / 256.0) + 0.5);
    }
    // AFAIL other than KEEP draws in two passes with different write masks (the renderer picks them).
    if (alphaTest(d.test, color.a) == (d.alphaPass != 0u))
        discard;

    // Blend (A - B) * C + D with A, B, D in {Cs, Cd, 0} as Cs * ks + Cd * kd: the source term is folded into
    // output 0 (a sum above 255 clamps the same as the GS COLCLAMP), kd goes out as the destination factor.
    // A negative kd (Cs - Cd) uses reverse subtract and C = Ad uses the destination alpha factor: both are
    // pipeline state the renderer picks from the same ALPHA value.
    const uint a = d.alpha & 3u, b = (d.alpha >> 2) & 3u, cm = (d.alpha >> 4) & 3u, dm = (d.alpha >> 6) & 3u;
    const float k = cm == 0u ? color.a / 128.0 : (cm == 2u ? float((d.alpha >> 8) & 0xffu) / 128.0 : 1.0);
    const float ks = float(a == 0u) * k - float(b == 0u) * k + float(dm == 0u);
    const float kd = float(a == 1u) * k - float(b == 1u) * k + float(dm == 1u);
    PsOut o;
    o.c0 = float4(min(color.rgb * abs(ks), 255.0), color.a) * (1.0 / 255.0);
    o.c1 = float4(0.0, 0.0, 0.0, min(abs(kd), 1.0));
    return o;
}
