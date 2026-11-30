#pragma once

#include "sfexa_native_mesh.h"
#include "sfexa_region.h"

namespace SfexaNative
{
using Float4 = std::array<float, 4>;

struct RigidDrawUniforms
{
    std::array<Float4, 4> localToScreen;
    std::array<Float4, 4> lightDirection;
    std::array<Float4, 4> lightColor;
    Float4 lightLimit;
    Float4 screenScale;
    Float4 screenOffset;
    Float4 uvOffset;
    Float4 uvScale;
    Float4 screenToClipScale;
    Float4 screenToClipOffset;
};
static_assert(sizeof(RigidDrawUniforms) == 304);

struct RigidDrawConstants
{
    uint32_t drawIndex;
    uint32_t fogColor; // packed RGB
    uint32_t flags;    // bit 0: texture alpha, bit 1: fog, bit 2: vertex color
    uint32_t alphaTest;
};
static_assert(sizeof(RigidDrawConstants) == 16);

struct RigidDrawViewport
{
    uint32_t width;
    uint32_t height;
    uint16_t gsOffsetX; // GS XYOFFSET in 12.4 units
    uint16_t gsOffsetY;
    uint32_t maxDepth;
};

// 0x1ABCE0 builds projection offsets at the camera rectangle's center in
// engine screen coordinates, whose origin is (2048 - 256, 2048 - 208).
// Restrict this pass to the full scene projection used by the main camera.
inline std::optional<RigidDrawViewport> mainRigidDrawViewport(const RigidDrawUniforms &draw)
{
    constexpr uint32_t height = 416;
    constexpr uint32_t originX = 2048 - 256;
    constexpr uint32_t originY = 2048 - 208;
    const float halfWidth = draw.screenScale[0];
    if ((halfWidth != 256.f && halfWidth != 342.f) || draw.screenScale[1] != -208.f ||
        draw.screenOffset[0] != float(originX) + halfWidth || draw.screenOffset[1] != 2048.f)
        return std::nullopt;
    return RigidDrawViewport{static_cast<uint32_t>(halfWidth * 2.f), height,
                             originX * 16, originY * 16, 0xFFFFFFu};
}

inline bool setRigidDrawViewport(RigidDrawUniforms &draw, const RigidDrawViewport &viewport)
{
    if (!viewport.width || !viewport.height || !viewport.maxDepth)
        return false;
    draw.screenToClipScale = {2.0f / float(viewport.width), 2.0f / float(viewport.height),
                              1.0f / float(viewport.maxDepth), 0.0f};
    draw.screenToClipOffset = {
        -1.0f - float(viewport.gsOffsetX) * (1.0f / 16.0f) * draw.screenToClipScale[0],
        -1.0f - float(viewport.gsOffsetY) * (1.0f / 16.0f) * draw.screenToClipScale[1], 0.0f, 0.0f};
    return true;
}

inline void applyRigidMaterial(RigidDrawUniforms &draw, const std::array<Float4, 4> &material)
{
    for (size_t column = 0; column < draw.lightColor.size(); ++column)
        for (size_t component = 0; component < 4; ++component)
            draw.lightColor[column][component] *= material[column == 3 ? 1 : 0][component];
    draw.lightLimit = {material[3][1], material[3][1], material[3][1], material[3][2]};
}

// Base lit material (shader 0, flags 0). The caller supplies the actual
// arguments observed at matrix/material/light setup and target binding.
inline std::optional<RigidDrawUniforms> readRigidLitDraw(
    std::span<const uint8_t> ram, uint32_t matrixAddress, uint32_t materialAddress,
    uint32_t lightDirectionAddress, uint32_t lightColorAddress, const RigidDrawViewport &viewport)
{
    using Columns = std::array<Float4, 4>;
    using Detail::guestBytes;
    using Detail::read;
    const auto matrix = guestBytes(ram, matrixAddress, sizeof(Columns));
    const auto material = guestBytes(ram, materialAddress, sizeof(Columns));
    const auto lightDirection = guestBytes(ram, lightDirectionAddress, sizeof(Columns));
    const auto lightColor = guestBytes(ram, lightColorAddress, sizeof(Columns));
    const auto uv = guestBytes(ram, sfexa_region::addr(0x4614D0u), sizeof(Float4) * 2);
    const auto projection = guestBytes(ram, sfexa_region::addr(0x461500u), sizeof(Float4) * 2);
    if (matrix.empty() || material.empty() || lightDirection.empty() || lightColor.empty() ||
        uv.empty() || projection.empty())
        return std::nullopt;

    RigidDrawUniforms draw{};
    draw.localToScreen = read<Columns>(matrix, 0);
    draw.lightDirection = read<Columns>(lightDirection, 0);
    draw.lightColor = read<Columns>(lightColor, 0);
    applyRigidMaterial(draw, read<Columns>(material, 0));
    draw.uvOffset = read<Float4>(uv, 0);
    draw.uvScale = read<Float4>(uv, sizeof(Float4));
    draw.screenScale = read<Float4>(projection, 0);
    draw.screenOffset = read<Float4>(projection, sizeof(Float4));
    if (!setRigidDrawViewport(draw, viewport))
        return std::nullopt;
    return draw;
}

// The native RHI currently draws triangle lists. Keep the strip winding
// and fan anchor when flattening the source into the upload buffer.
inline std::vector<RigidVertex> rigidTriangles(const RigidMesh &mesh)
{
    std::vector<RigidVertex> triangles;
    for (const auto &primitive : mesh.primitives)
    {
        const auto vertices = std::span<const RigidVertex>(mesh.vertices)
                                  .subspan(primitive.firstVertex, primitive.vertexCount);
        if (primitive.topology == Topology::TriangleList)
        {
            const auto list = vertices.first(vertices.size() - vertices.size() % 3);
            triangles.insert(triangles.end(), list.begin(), list.end());
            continue;
        }
        for (size_t i = 2; i < vertices.size(); ++i)
        {
            if (primitive.topology == Topology::TriangleFan)
            {
                triangles.push_back(vertices[0]);
                triangles.push_back(vertices[i - 1]);
            }
            else
            {
                triangles.push_back(vertices[i - 2 + (i & 1)]);
                triangles.push_back(vertices[i - 1 - (i & 1)]);
            }
            triangles.push_back(vertices[i]);
        }
    }
    return triangles;
}
}
