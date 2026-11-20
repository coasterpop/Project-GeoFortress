#pragma once

#include <array>
#include <bit>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <optional>
#include <span>
#include <utility>
#include <vector>

namespace SfexaNative
{
namespace Detail
{
template <class T>
T read(std::span<const uint8_t> bytes, size_t offset)
{
    static_assert(std::endian::native == std::endian::little);
    T value;
    std::memcpy(&value, bytes.data() + offset, sizeof(value));
    return value;
}

inline std::span<const uint8_t> guestBytes(std::span<const uint8_t> ram, uint32_t address, size_t length)
{
    if (address == 0 || address > ram.size() || length > ram.size() - address)
        return {};
    return ram.subspan(address, length);
}

// PXGB numeric stream, as expanded by 0x19BE80. The affine formats round the
// multiplication before adding the bias, even in the /fp:fast runtime build.
template <size_t Components>
std::optional<std::vector<std::array<float, Components>>> decodeAttribute(
    std::span<const uint8_t> ram, uint32_t descriptorAddress)
{
    const auto descriptor = guestBytes(ram, descriptorAddress, 8);
    if (descriptor.empty())
        return std::nullopt;
    const auto address = read<uint32_t>(descriptor, 0);
    const auto count = read<uint16_t>(descriptor, 4);
    const auto format = read<uint16_t>(descriptor, 6);
    const unsigned kind = format & 0xF;
    constexpr std::array<size_t, 7> elementSizes{1, 1, 2, 2, 4, 1, 2};
    if (((format >> 4) & 0x3F) != Components || kind >= elementSizes.size())
        return std::nullopt;

    const bool affine = kind >= 5;
    const size_t headerSize = affine ? 8 : 0;
    const size_t elementSize = elementSizes[kind];
    const size_t length = headerSize + size_t(count) * Components * elementSize;
    const auto data = guestBytes(ram, address, length);
    if (data.size() != length)
        return std::nullopt;
    const float scale = affine ? read<float>(data, 0) : std::ldexp(1.0f, -int((format >> 10) & 0x1F));
    const float bias = affine ? read<float>(data, 4) : 0.0f;
    std::vector<std::array<float, Components>> result(count);
    size_t offset = headerSize;
    for (auto &row : result)
        for (auto &component : row)
        {
            float scalar;
            switch (kind)
            {
            case 0:
            case 5: scalar = data[offset]; break;
            case 1: scalar = read<int8_t>(data, offset); break;
            case 2:
            case 6: scalar = read<uint16_t>(data, offset); break;
            case 3: scalar = read<int16_t>(data, offset); break;
            default: scalar = read<float>(data, offset); break;
            }
            if (affine)
            {
                const volatile float product = scalar * scale;
                component = (product + bias) + 0.0f;
            }
            else
                component = scalar * scale;
            offset += elementSize;
        }
    return result;
}
}

// Source arrays from model setup (0x19DA40), before 0x1A0FE0 builds PXVB.
struct RigidMeshSource
{
    std::span<const uint8_t> primitives;
    std::span<const std::array<float, 3>> positions;
    std::span<const std::array<float, 3>> normals;
    std::span<const std::array<uint8_t, 3>> colors;
    std::span<const std::array<float, 2>> texcoords;
    std::span<const uint8_t> positionAlpha;
    uint16_t flags;
    uint16_t primitiveCount;
};

struct RigidVertex
{
    std::array<float, 3> position;
    std::array<float, 3> normal;
    std::array<float, 2> texcoord;
    std::array<uint8_t, 4> color;
};

enum class Topology : uint16_t
{
    TriangleList = 3,
    TriangleStrip = 4,
    TriangleFan = 5,
};

struct PrimitiveRange
{
    Topology topology;
    uint32_t firstVertex;
    uint16_t vertexCount;
};

struct RigidMesh
{
    std::vector<RigidVertex> vertices;
    std::vector<PrimitiveRange> primitives;
    bool vertexColors;
};

struct SkinVertex
{
    std::array<uint16_t, 4> slots{};
    std::array<float, 3> explicitWeights{};
};

struct SkinnedMesh
{
    RigidMesh geometry;
    std::vector<SkinVertex> skin;
    uint16_t influenceCount;
};

namespace Detail
{
inline std::optional<RigidMesh> decodeMeshGeometry(const RigidMeshSource &source, uint16_t influences,
                                                   std::vector<SkinVertex> *skin)
{
    constexpr uint16_t positionIndex = 1;
    constexpr uint16_t normalIndex = 2;
    constexpr uint16_t colorIndex = 4;
    constexpr uint16_t texcoordIndex = 8;
    const bool hasColor = (source.flags & colorIndex) != 0;
    const bool hasTexcoord = (source.flags & texcoordIndex) != 0;
    const uint16_t expectedFlags = positionIndex | (hasColor ? colorIndex : normalIndex) |
                                   (source.flags & texcoordIndex);
    if ((source.flags & 0xFu) != expectedFlags || source.flags >> 4 != influences)
        return std::nullopt;

    const size_t attributeBytes = hasTexcoord ? 6 : 4;
    const size_t indexStride = attributeBytes + size_t(influences) * 4;
    auto input = source.primitives;
    RigidMesh mesh{{}, {}, hasColor};
    mesh.primitives.reserve(source.primitiveCount);
    for (uint16_t primitive = 0; primitive < source.primitiveCount; ++primitive)
    {
        if (input.size() < 4)
            return std::nullopt;
        const auto count = Detail::read<uint16_t>(input, 0);
        const auto topology = static_cast<Topology>(Detail::read<uint16_t>(input, 2));
        if (topology != Topology::TriangleList && topology != Topology::TriangleStrip &&
            topology != Topology::TriangleFan)
            return std::nullopt;
        const size_t bytes = size_t(count) * indexStride;
        input = input.subspan(4);
        if (input.size() < bytes)
            return std::nullopt;

        mesh.primitives.push_back({topology, static_cast<uint32_t>(mesh.vertices.size()), count});
        for (size_t offset = 0; offset < bytes; offset += indexStride)
        {
            const auto position = Detail::read<uint16_t>(input, offset);
            const auto attribute = Detail::read<uint16_t>(input, offset + 2);
            if (position >= source.positions.size())
                return std::nullopt;
            RigidVertex vertex{};
            vertex.position = source.positions[position];
            if (hasColor)
            {
                if (attribute >= source.colors.size() ||
                    (!source.positionAlpha.empty() && position >= source.positionAlpha.size()))
                    return std::nullopt;
                const auto &rgb = source.colors[attribute];
                const uint8_t alpha = source.positionAlpha.empty() ? 0x80 : source.positionAlpha[position];
                vertex.color = {rgb[0], rgb[1], rgb[2], alpha};
            }
            else
            {
                if (attribute >= source.normals.size())
                    return std::nullopt;
                vertex.normal = source.normals[attribute];
            }
            if (hasTexcoord)
            {
                const auto uv = Detail::read<uint16_t>(input, offset + 4);
                if (uv >= source.texcoords.size())
                    return std::nullopt;
                vertex.texcoord = source.texcoords[uv];
            }
            mesh.vertices.push_back(vertex);
            if (skin)
            {
                SkinVertex weights;
                for (uint16_t i = 0; i < influences; ++i)
                {
                    const size_t influence = offset + attributeBytes + size_t(i) * 4;
                    const auto slot = read<uint16_t>(input, influence);
                    if (slot >= 28)
                        return std::nullopt;
                    weights.slots[i] = slot;
                    // The engine emits the first N-1 weights and rounds the
                    // conversion with the builders' single-precision scale.
                    if (i + 1 < influences)
                        weights.explicitWeights[i] = float(read<uint16_t>(input, influence + 2)) *
                                                     std::bit_cast<float>(0x37800080u);
                }
                skin->push_back(weights);
            }
        }
        input = input.subspan(bytes);
    }
    return mesh;
}
}

inline std::optional<RigidMesh> decodeRigidMesh(const RigidMeshSource &source)
{
    return Detail::decodeMeshGeometry(source, 0, nullptr);
}

namespace Detail
{
struct PxgbRigidAttributes
{
    std::vector<std::array<float, 3>> positions;
    std::vector<std::array<float, 3>> normals;
    std::vector<std::array<uint8_t, 3>> colors;
    std::vector<std::array<float, 2>> texcoords;
    std::span<const uint8_t> alpha;
    bool hasAlphaDescriptor = false;
};

inline std::span<const uint8_t> rawAttribute(std::span<const uint8_t> ram, uint32_t address, uint16_t components)
{
    const auto descriptor = guestBytes(ram, address, 8);
    if (descriptor.empty() || read<uint16_t>(descriptor, 6) != components << 4)
        return {};
    return guestBytes(ram, read<uint32_t>(descriptor, 0), size_t(components) * read<uint16_t>(descriptor, 4));
}

inline PxgbRigidAttributes decodeRigidAttributes(std::span<const uint8_t> ram, std::span<const uint8_t> node)
{
    PxgbRigidAttributes attributes{};
    if (auto positions = decodeAttribute<3>(ram, read<uint32_t>(node, 0)))
        attributes.positions = std::move(*positions);
    if (auto normals = decodeAttribute<3>(ram, read<uint32_t>(node, 4)))
        attributes.normals = std::move(*normals);
    if (auto texcoords = decodeAttribute<2>(ram, read<uint32_t>(node, 0xC)))
        attributes.texcoords = std::move(*texcoords);
    const auto rgb = rawAttribute(ram, read<uint32_t>(node, 8), 3);
    attributes.colors.resize(rgb.size() / 3);
    for (size_t i = 0; i < attributes.colors.size(); ++i)
        attributes.colors[i] = read<std::array<uint8_t, 3>>(rgb, i * 3);
    const auto alphaAddress = read<uint32_t>(node, 0x38);
    attributes.hasAlphaDescriptor = alphaAddress != 0;
    attributes.alpha = rawAttribute(ram, alphaAddress, 1);
    return attributes;
}

inline std::optional<RigidMesh> decodePxgbPart(std::span<const uint8_t> ram, std::span<const uint8_t> part,
    const PxgbRigidAttributes &attributes)
{
    const auto flags = read<uint16_t>(part, 0x22);
    if ((flags & 4) && attributes.hasAlphaDescriptor && attributes.alpha.empty())
        return std::nullopt;
    const auto packedIndices = guestBytes(ram, read<uint32_t>(part, 0x2C), read<uint32_t>(part, 0x28));
    if (packedIndices.empty())
        return std::nullopt;
    const auto count = read<uint16_t>(part, 0x24);
    return decodeRigidMesh({packedIndices, attributes.positions, attributes.normals, attributes.colors,
                            attributes.texcoords, attributes.alpha, flags, count});
}
}

struct LoadedRigidPart
{
    uint32_t compiledPart;
    uint16_t materialSlot;
    RigidMesh mesh;
};

// 0x19DB30 receives the relocated node and returns the compiled node. Source
// and compiled parts correspond by ordinal, including parts handled by other shaders.
inline std::vector<LoadedRigidPart> decodeLoadedRigidNode(
    std::span<const uint8_t> ram, uint32_t sourceAddress, uint32_t compiledAddress)
{
    using namespace Detail;
    constexpr size_t partSize = 0x30;
    const auto source = guestBytes(ram, sourceAddress, 0x3C);
    const auto compiled = guestBytes(ram, compiledAddress, 8);
    if (source.empty() || compiled.empty() || (read<uint16_t>(compiled, 0) & 1))
        return {};
    const auto count = read<uint16_t>(source, 0x1A);
    if (count == 0 || count != read<uint16_t>(compiled, 2))
        return {};
    const size_t bytes = size_t(count) * partSize;
    const auto compiledPartsAddress = read<uint32_t>(compiled, 4);
    const auto sourceParts = guestBytes(ram, read<uint32_t>(source, 0x1C), bytes);
    const auto compiledParts = guestBytes(ram, compiledPartsAddress, bytes);
    if (sourceParts.empty() || compiledParts.empty())
        return {};

    const auto attributes = decodeRigidAttributes(ram, source);
    if (attributes.positions.empty())
        return {};

    std::vector<LoadedRigidPart> result;
    for (size_t offset = 0; offset < bytes; offset += partSize)
    {
        const auto part = sourceParts.subspan(offset, partSize);
        const auto compiledPart = compiledParts.subspan(offset, partSize);
        const auto material = read<uint16_t>(part, 0x20);
        if (read<uint16_t>(compiledPart, 0x20) != material ||
            read<uint16_t>(compiledPart, 0x22) != read<uint16_t>(part, 0x22))
            continue;
        auto mesh = decodePxgbPart(ram, part, attributes);
        if (mesh)
            result.push_back({compiledPartsAddress + static_cast<uint32_t>(offset), material, std::move(*mesh)});
    }
    return result;
}

// Decode a single source part when no compiled-node association is needed.
inline std::optional<RigidMesh> decodePxgbRigidPart(
    std::span<const uint8_t> ram, uint32_t nodeAddress, uint32_t partAddress)
{
    using namespace Detail;
    const auto node = guestBytes(ram, nodeAddress, 0x3C);
    const auto part = guestBytes(ram, partAddress, 0x30);
    if (node.empty() || part.empty())
        return std::nullopt;
    return decodePxgbPart(ram, part, decodeRigidAttributes(ram, node));
}

inline std::optional<SkinnedMesh> decodePxgbSkinnedPart(
    std::span<const uint8_t> ram, uint32_t nodeAddress, uint32_t partAddress)
{
    using namespace Detail;
    const auto node = guestBytes(ram, nodeAddress, 0x3C);
    const auto part = guestBytes(ram, partAddress, 0x30);
    if (node.empty() || part.empty())
        return std::nullopt;
    const auto flags = read<uint16_t>(part, 0x22);
    const auto influences = static_cast<uint16_t>(flags >> 4);
    if ((flags & 0xFu) != 0xBu || (influences != 1 && influences != 2 && influences != 4))
        return std::nullopt;
    const auto attributes = decodeRigidAttributes(ram, node);
    const auto indices = guestBytes(ram, read<uint32_t>(part, 0x2C), read<uint32_t>(part, 0x28));
    if (indices.empty())
        return std::nullopt;
    std::vector<SkinVertex> skin;
    auto geometry = decodeMeshGeometry({indices, attributes.positions, attributes.normals, {}, attributes.texcoords,
                                        {}, flags, read<uint16_t>(part, 0x24)}, influences, &skin);
    if (!geometry)
        return std::nullopt;
    return SkinnedMesh{std::move(*geometry), std::move(skin), influences};
}
}
