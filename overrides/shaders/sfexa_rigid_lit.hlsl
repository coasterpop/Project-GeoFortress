struct RigidDraw
{
    float4 localToScreen[4];
    float4 lightDirection[4];
    float4 lightColor[4];
    float4 lightLimit;
    float4 screenScale;
    float4 screenOffset;
    float4 uvOffset;
    float4 uvScale;
    float4 screenToClipScale;
    float4 screenToClipOffset;
};

StructuredBuffer<RigidDraw> draws : register(t0);

struct DrawConstants
{
    uint drawIndex;
    uint fogColor;
    uint flags;
    uint alphaTest;
};
[[vk::push_constant]] DrawConstants constants;

[[vk::combinedImageSampler]] [[vk::binding(16, 0)]] Texture2D<float4> textureColor;
[[vk::combinedImageSampler]] [[vk::binding(16, 0)]] SamplerState textureSampler;

struct Vertex
{
    float3 position : POSITION;
    float3 normal : NORMAL;
    float2 uv : TEXCOORD0;
    uint rgba : COLOR0;
};

struct Varyings
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
    noperspective float4 color : COLOR0;
    noperspective float fog : TEXCOORD1;
};

float4 vertexColor(Vertex vertex, RigidDraw draw)
{
    // Program 0x35AE80 takes its color directly from the input vertex.
    [branch]
    if ((constants.flags & 4u) != 0u)
        return float4(vertex.rgba & 255u, (vertex.rgba >> 8) & 255u, (vertex.rgba >> 16) & 255u, vertex.rgba >> 24);

    precise float4 light = draw.lightDirection[0] * vertex.normal.x;
    light += draw.lightDirection[1] * vertex.normal.y;
    light += draw.lightDirection[2] * vertex.normal.z;
    light = max(light + draw.lightDirection[3], 0.0f);
    precise float4 color = draw.lightColor[0] * light.x;
    color += draw.lightColor[1] * light.y;
    color += draw.lightColor[2] * light.z;
    color += draw.lightColor[3] * light.w;
    return trunc(clamp(color, 0.0f, draw.lightLimit));
}

// Geometry of the rigid lit program at SLUS_215.67 0x358770. The draw
// supplies screen-to-clip mapping for the current target and XY offset.
Varyings VSMain(Vertex vertex)
{
    RigidDraw draw = draws[constants.drawIndex];

    precise float4 projected = draw.localToScreen[0] * vertex.position.x;
    projected += draw.localToScreen[1] * vertex.position.y;
    projected += draw.localToScreen[2] * vertex.position.z;
    projected += draw.localToScreen[3];
    precise float3 screen = projected.xyz * draw.screenScale.xyz;
    precise float3 clip = screen * draw.screenToClipScale.xyz;
    clip += (draw.screenOffset.xyz * draw.screenToClipScale.xyz +
             draw.screenToClipOffset.xyz) * projected.w;

    Varyings output;
    output.position = float4(clip, projected.w);
    output.uv = vertex.uv * draw.uvScale.xy + draw.uvOffset.xy;
    output.color = vertexColor(vertex, draw);
    output.fog = trunc(clamp(draw.uvOffset.w + draw.uvScale.w / projected.w, 0.0f, 255.0f));
    return output;
}

bool alphaPasses(float alpha, uint test)
{
    if ((test & 1u) == 0u)
        return true;
    const float reference = float((test >> 4) & 255u);
    switch ((test >> 1) & 7u)
    {
    case 0: return false;
    case 1: return true;
    case 2: return alpha < reference;
    case 3: return alpha <= reference;
    case 4: return alpha == reference;
    case 5: return alpha >= reference;
    case 6: return alpha > reference;
    default: return alpha != reference;
    }
}

// MODULATE with alpha fail KEEP. The Vulkan depth attachment handles depth.
float4 shade(Varyings input)
{
    float4 texel = textureColor.Sample(textureSampler, input.uv) * 255.0f;
    float4 color = clamp(floor(input.color * texel * (1.0f / 128.0f)), 0.0f, 255.0f);
    if ((constants.flags & 1u) == 0u)
        color.a = input.color.a;
    if (!alphaPasses(color.a, constants.alphaTest))
        discard;
    if ((constants.flags & 2u) != 0u)
    {
        uint packed = constants.fogColor;
        float3 fog = float3(packed & 255u, (packed >> 8) & 255u, (packed >> 16) & 255u);
        color.rgb = floor(fog + (color.rgb - fog) * (round(input.fog) / 256.0f) + 0.5f);
    }
    return color / 255.0f;
}

float4 PSMain(Varyings input) : SV_Target
{
    return shade(input);
}

struct BlendOutput
{
    [[vk::location(0)]] [[vk::index(0)]] float4 color : SV_Target0;
    [[vk::location(0)]] [[vk::index(1)]] float4 factor : SV_Target1;
};

BlendOutput PSBlend(Varyings input)
{
    BlendOutput output;
    output.color = shade(input);
    output.factor = saturate(output.color.a * (255.0f / 128.0f));
    return output;
}
