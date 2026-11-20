#pragma once

#include "../sfexa_native_rigid_draw.h"
#include "../sfexa_native_texture.h"
#include "rhi.h"

namespace SfexaNative
{
struct GpuTextureUpload
{
    std::unique_ptr<rhi::Image> image;
    std::unique_ptr<rhi::Buffer> staging; // retain until the upload fence
};

inline GpuTextureUpload uploadNativeTexture(rhi::Device &device, rhi::CommandList &commands,
                                            const NativeTexture &texture)
{
    if (!texture.width || !texture.height || texture.width > 1024 || texture.height > 1024 ||
        texture.rgba.size() != size_t(texture.width) * texture.height * 4)
        return {};
    auto image = device.createImage(texture.width, texture.height, "SFEXA texture");
    auto staging = device.createBuffer(texture.rgba.size(), rhi::BufferTransfer, rhi::MemoryKind::Upload,
                                       "SFEXA texture staging");
    if (!image || !staging || !staging->mapped())
        return {};
    std::memcpy(staging->mapped(), texture.rgba.data(), texture.rgba.size());
    commands.copyBufferToImage(image.get(), 0, 0, texture.width, texture.height, staging.get(), 0);
    return {std::move(image), std::move(staging)};
}

struct GpuRigidMesh
{
    std::unique_ptr<rhi::Buffer> vertices;
    uint32_t count;
};

inline GpuRigidMesh uploadRigidMesh(rhi::Device &device, const RigidMesh &mesh)
{
    const auto triangles = rigidTriangles(mesh);
    if (triangles.empty() || triangles.size() > UINT32_MAX)
        return {};
    auto buffer = device.createBuffer(triangles.size() * sizeof(RigidVertex), rhi::BufferVertex,
                                      rhi::MemoryKind::Upload, "SFEXA rigid mesh");
    if (!buffer || !buffer->mapped())
        return {};
    std::memcpy(buffer->mapped(), triangles.data(), triangles.size() * sizeof(RigidVertex));
    return {std::move(buffer), static_cast<uint32_t>(triangles.size())};
}

inline std::unique_ptr<rhi::Pipeline> createRigidPipeline(rhi::Device &device,
    std::span<const uint32_t> vs, std::span<const uint32_t> ps, bool sourceOver = false)
{
    if (vs.empty() || ps.empty() || (sourceOver && !device.caps().dualSourceBlend))
        return {};
    constexpr rhi::VertexAttribute attributes[]{
        {rhi::VertexAttribute::Float3, offsetof(RigidVertex, position)},
        {rhi::VertexAttribute::Float3, offsetof(RigidVertex, normal)},
        {rhi::VertexAttribute::Float2, offsetof(RigidVertex, texcoord)},
        {rhi::VertexAttribute::Uint1, offsetof(RigidVertex, color)},
    };
    rhi::DrawPipelineDesc desc{};
    desc.vsCode = vs.data();
    desc.vsBytes = vs.size_bytes();
    desc.psCode = ps.data();
    desc.psBytes = ps.size_bytes();
    desc.vertexStride = sizeof(RigidVertex);
    desc.attributes = attributes;
    desc.attributeCount = 4;
    desc.bufferSlots = 1;
    desc.pushBytes = sizeof(RigidDrawConstants);
    desc.colorAttachment = true;
    desc.depthAttachment = true;
    desc.depth = {true, rhi::CompareOp::GreaterEqual, true};
    if (sourceOver)
    {
        desc.blend.enable = true;
        desc.blend.srcColor = rhi::BlendFactor::Src1Alpha;
        desc.blend.dstColor = rhi::BlendFactor::OneMinusSrc1Alpha;
    }
    desc.textureSlots = 1;
    desc.name = "SFEXA rigid textured";
    return device.createDrawPipeline(desc);
}

struct RigidRenderDraw
{
    const GpuRigidMesh *mesh;
    rhi::Image *texture;
    rhi::SamplerDesc sampler;
    RigidDrawUniforms uniforms;
    uint32_t fogColor;
    uint32_t flags;
    uint32_t alphaTest;
    rhi::Pipeline *pipeline;
};

// Records the draws in engine order. Retain the returned
// upload buffer, pipeline, and referenced draw resources until the GPU fence.
inline std::unique_ptr<rhi::Buffer> recordRigidPass(rhi::Device &device, rhi::CommandList &commands,
    const rhi::RenderTargets &targets, const rhi::Rect &scissor,
    std::span<const RigidRenderDraw> draws)
{
    if (draws.empty() || draws.size() > UINT32_MAX || !targets.color || !targets.depth ||
        !scissor.w || !scissor.h)
        return {};
    for (const auto &draw : draws)
        if (!draw.mesh || !draw.mesh->vertices || !draw.mesh->count || !draw.texture || !draw.pipeline)
            return {};

    auto uniforms = device.createBuffer(draws.size() * sizeof(RigidDrawUniforms), rhi::BufferStorage,
                                        rhi::MemoryKind::Upload, "SFEXA rigid uniforms");
    if (!uniforms || !uniforms->mapped())
        return {};
    auto *mapped = static_cast<uint8_t *>(uniforms->mapped());
    for (size_t i = 0; i < draws.size(); ++i)
        std::memcpy(mapped + i * sizeof(RigidDrawUniforms), &draws[i].uniforms, sizeof(RigidDrawUniforms));

    commands.beginRendering(targets);
    rhi::Pipeline *bound = nullptr;
    commands.setScissor(scissor);
    commands.setBuffer(0, uniforms.get());
    for (uint32_t i = 0; i < draws.size(); ++i)
    {
        const auto &draw = draws[i];
        if (bound != draw.pipeline)
        {
            bound = draw.pipeline;
            commands.bindPipeline(bound);
        }
        commands.setTexture(0, draw.texture, draw.sampler);
        const RigidDrawConstants constants{i, draw.fogColor, draw.flags, draw.alphaTest};
        commands.pushConstants(&constants, sizeof(constants));
        commands.draw(draw.mesh->vertices.get(), 0, draw.mesh->count);
    }
    commands.endRendering();
    return uniforms;
}
}
