#pragma once

#include "sfexa_native_rigid_draw.h"

class PS2Runtime;

namespace SfexaNative
{
struct RigidPartDraw
{
    uint32_t compiledPart;
    uint32_t shaderIndex;
    uint32_t textureEntry;
    RigidDrawUniforms uniforms;
    std::optional<uint32_t> fogColor{};
    uint32_t alphaTest = 0;
    std::optional<uint8_t> blendEquation{};
};

// Called on the EE thread after material selection, with the target-dependent
// viewport fields still unset. The receiver can copy the draw for comparison.
using RigidDrawReceiver = void (*)(PS2Runtime &, std::span<const uint8_t> ram, const RigidPartDraw &);
using RigidFrameEndReceiver = void (*)(PS2Runtime &);

bool installRigidDrawReceiver(PS2Runtime &runtime, RigidDrawReceiver draws, RigidFrameEndReceiver frameEnd);
void resetRigidDrawReceiverState();
}
