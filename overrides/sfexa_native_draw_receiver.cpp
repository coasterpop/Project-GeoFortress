#include "sfexa_native_draw_receiver.h"
#include "sfexa_region.h"

#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"

#include <unordered_map>

namespace SfexaNative
{
namespace
{
constexpr uint32_t kMatrix = 0x12E6D0u;
constexpr uint32_t kConstants = 0x12F540u;
constexpr uint32_t kTexture = 0x12FA70u;
constexpr uint32_t kTextureTableBinderReturn = 0x1A7C04u;
constexpr uint32_t kStart = 0x12EBA0u;
constexpr uint32_t kRigidPartReturn = 0x191348u;
constexpr uint32_t kActiveShader = sfexa_region::addr(0x493620u);
constexpr uint32_t kEndFrame = 0x1A2360u;
constexpr uint32_t kEndFrameReturn = 0x1A3F74u;
constexpr uint32_t kFogColor = 0x199480u;
constexpr uint32_t kSubmitRegisters = 0x12F9F0u;
constexpr uint32_t kReferenceRegisters = 0x12F9D0u;

enum Valid : uint32_t
{
    Matrix = 1, Projection = 2, UV = 4, Material = 8, LightDirection = 16, LightColor = 32
};

using Columns = std::array<Float4, 4>;

struct DrawState
{
    RigidDrawUniforms uniforms{};
    Columns material{};
    uint32_t valid = 0;
    uint32_t textureEntry = 0;
    bool fog = false;
    bool blend = false;
};

std::unordered_map<uint32_t, DrawState> states;
RigidDrawReceiver receiveDraw = nullptr;
RigidFrameEndReceiver receiveFrameEnd = nullptr;
std::array<PS2Runtime::RecompiledFunction, 8> originals{};
uint32_t fogColor = 0;
uint32_t alphaTest = 0;
uint8_t blendEquation = 0x44;

uint32_t currentContext(std::span<const uint8_t> ram, const R5900Context *ctx)
{
    const auto pointer = Detail::guestBytes(ram, GPR_U32(ctx, 28) - 0x6EECu, sizeof(uint32_t));
    return pointer.empty() ? 0 : Detail::read<uint32_t>(pointer, 0);
}

void setMatrix(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc == kMatrix)
    {
        const std::span<const uint8_t> ram{rdram, PS2_RAM_SIZE};
        const auto context = currentContext(ram, ctx);
        const auto matrix = Detail::guestBytes(ram, GPR_U32(ctx, 4), sizeof(Columns));
        if (context && !matrix.empty())
        {
            auto &state = states[context];
            state.uniforms.localToScreen = Detail::read<Columns>(matrix, 0);
            state.valid |= Matrix;
        }
    }
    originals[0](rdram, ctx, runtime);
}

void setConstants(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc == kConstants)
    {
        const uint32_t context = GPR_U32(ctx, 4);
        const uint32_t destination = GPR_U32(ctx, 5);
        const uint32_t count = GPR_U32(ctx, 7);
        const std::span<const uint8_t> ram{rdram, PS2_RAM_SIZE};
        const auto rows = count <= 8 ? Detail::guestBytes(ram, GPR_U32(ctx, 6), sizeof(Float4) * count)
                                     : std::span<const uint8_t>{};
        if (context && !rows.empty())
        {
            // These calls supply the engine's draw constants at the point
            // they are copied. Some callers pass temporary stack arrays.
            if (destination == 0x2DA && count == 2)
            {
                auto &state = states[context];
                state.uniforms.screenScale = Detail::read<Float4>(rows, 0);
                state.uniforms.screenOffset = Detail::read<Float4>(rows, sizeof(Float4));
                state.valid |= Projection;
            }
            else if (destination == 0xDA && count == 3)
            {
                auto &state = states[context];
                state.uniforms.uvOffset = Detail::read<Float4>(rows, 0);
                state.uniforms.uvScale = Detail::read<Float4>(rows, sizeof(Float4));
                state.valid |= UV;
            }
            else if (destination == 0x1F0 && count == 4)
            {
                auto &state = states[context];
                state.material = Detail::read<Columns>(rows, 0);
                state.valid |= Material;
            }
            else if (destination == 0x3F8 && (count == 4 || count == 8))
            {
                auto &state = states[context];
                state.uniforms.lightDirection = Detail::read<Columns>(rows, 0);
                state.valid |= LightDirection;
                if (count == 8)
                {
                    state.uniforms.lightColor = Detail::read<Columns>(rows, sizeof(Columns));
                    state.valid |= LightColor;
                }
            }
            else if (destination == 0x3FC && count == 4)
            {
                auto &state = states[context];
                state.uniforms.lightColor = Detail::read<Columns>(rows, 0);
                state.valid |= LightColor;
            }
            else if (destination == 0x1F8 && count == 2)
            {
                // Both rigid programs send this A+D PRMODE packet before drawing.
                const auto header = Detail::read<uint64_t>(rows, 0);
                const auto regs = Detail::read<uint64_t>(rows, 8);
                const auto reg = Detail::read<uint64_t>(rows, 24);
                const bool prmode = header == 0x1000000000008001ull && regs == 0xE && reg == 0x1B;
                const auto mode = prmode ? Detail::read<uint32_t>(rows, 16) : 0u;
                states[context].fog = (mode & 0x20u) != 0;
                states[context].blend = (mode & 0x40u) != 0;
            }
        }
    }
    originals[1](rdram, ctx, runtime);
}

void bindTexture(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc == kTexture && (GPR_U32(ctx, 5) & 0xFFu) == 0)
    {
        const std::span<const uint8_t> ram{rdram, PS2_RAM_SIZE};
        const auto context = currentContext(ram, ctx);
        if (context)
        {
            // Other callers supply register data without an image/palette descriptor.
            // Invalidate the previous binding when they replace TEX0_1.
            auto &state = states[context];
            state.textureEntry = GPR_U32(ctx, 31) == kTextureTableBinderReturn ? GPR_U32(ctx, 4) : 0;
        }
    }
    originals[2](rdram, ctx, runtime);
}

void startPart(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc == kStart && GPR_U32(ctx, 31) == kRigidPartReturn)
    {
        const std::span<const uint8_t> ram{rdram, PS2_RAM_SIZE};
        const auto shader = Detail::read<uint32_t>(ram, kActiveShader);
        const auto flags = Detail::read<uint32_t>(ram, kActiveShader + 4);
        const auto partAddress = GPR_U32(ctx, 16);
        const auto part = Detail::guestBytes(ram, partAddress, 0x30);
        const auto current = states.find(currentContext(ram, ctx));
        if (flags == 0 && (shader == 0 || shader == 40) && current != states.end() && !part.empty())
        {
            constexpr uint32_t geometry = Matrix | Projection | UV;
            const uint32_t required = shader == 0 ? geometry | Material | LightDirection | LightColor : geometry;
            const auto format = Detail::read<uint16_t>(part, 0x22);
            const auto &state = current->second;
            if ((state.valid & required) == required && state.textureEntry &&
                format == (shader == 0 ? 0xB : 0xD))
            {
                RigidPartDraw draw{partAddress, shader, state.textureEntry, state.uniforms, std::nullopt};
                if (state.fog)
                    draw.fogColor = fogColor;
                draw.alphaTest = alphaTest;
                if (state.blend)
                    draw.blendEquation = blendEquation;
                if (shader == 0)
                    applyRigidMaterial(draw.uniforms, state.material);
                receiveDraw(*runtime, ram, draw);
            }
        }
    }
    originals[3](rdram, ctx, runtime);
}

void endFrame(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    // The main loop has submitted the scene, before the legacy DMA/wait path.
    // A resume within the function is excluded.
    if (ctx->pc == kEndFrame && GPR_U32(ctx, 31) == kEndFrameReturn)
        receiveFrameEnd(*runtime);
    originals[4](rdram, ctx, runtime);
}

void setFogColor(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc == kFogColor)
        fogColor = (GPR_U32(ctx, 4) & 0xFFu) | ((GPR_U32(ctx, 5) & 0xFFu) << 8) |
                   ((GPR_U32(ctx, 6) & 0xFFu) << 16);
    originals[5](rdram, ctx, runtime);
}

void trackRegisterPacket(std::span<const uint8_t> ram, uint32_t address)
{
    const auto header = Detail::guestBytes(ram, address, 16);
    if (header.empty())
        return;
    const auto tag = Detail::read<uint64_t>(header, 0);
    if ((tag >> 58) != 4 || Detail::read<uint64_t>(header, 8) != 0xEu)
        return;
    const auto count = tag & 0x7FFFu;
    const auto packet = Detail::guestBytes(ram, address, (count + 1) * 16);
    for (size_t offset = 16; offset < packet.size(); offset += 16)
    {
        const auto reg = Detail::read<uint64_t>(packet, offset + 8);
        if (reg == 0x47u)
            alphaTest = Detail::read<uint32_t>(packet, offset) & 0x3FFFu;
        else if (reg == 0x42u)
            blendEquation = packet[offset];
    }
}

void submitRegisters(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc == kSubmitRegisters)
        trackRegisterPacket({rdram, PS2_RAM_SIZE}, GPR_U32(ctx, 4));
    originals[6](rdram, ctx, runtime);
}

void referenceRegisters(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc == kReferenceRegisters)
        trackRegisterPacket({rdram, PS2_RAM_SIZE}, GPR_U32(ctx, 4));
    originals[7](rdram, ctx, runtime);
}
}

bool installRigidDrawReceiver(PS2Runtime &runtime, RigidDrawReceiver draws, RigidFrameEndReceiver frameEnd)
{
    if (!draws || !frameEnd || receiveDraw)
        return false;
    constexpr std::array addresses{kMatrix, kConstants, kTexture, kStart, kEndFrame, kFogColor, kSubmitRegisters,
                                   kReferenceRegisters};
    constexpr std::array hooks{&setMatrix, &setConstants, &bindTexture, &startPart, &endFrame, &setFogColor,
                               &submitRegisters, &referenceRegisters};
    for (size_t i = 0; i < addresses.size(); ++i)
    {
        if (!runtime.hasFunction(addresses[i]))
            return false;
        originals[i] = runtime.lookupFunction(addresses[i]);
        if (!originals[i])
            return false;
    }
    for (size_t i = 0; i < addresses.size(); ++i)
    {
        if (runtime.registerFunction(addresses[i], hooks[i]))
            continue;
        while (i)
        {
            --i;
            runtime.registerFunction(addresses[i], originals[i]);
        }
        return false;
    }
    receiveDraw = draws;
    receiveFrameEnd = frameEnd;
    return true;
}

void resetRigidDrawReceiverState()
{
    states.clear();
    fogColor = 0;
    alphaTest = 0;
    blendEquation = 0x44;
}
}
