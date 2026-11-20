#include "sfexa_native_mesh_loader.h"

#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"

namespace SfexaNative
{
namespace
{
constexpr uint32_t kReleaseNodeAttributes = 0x19DAC0u;
constexpr uint32_t kReturnToNodeCompiler = 0x19DC20u;
PS2Runtime::RecompiledFunction originalRelease = nullptr;
LoadedNodeReceiver receiveNode = nullptr;

void releaseNodeAttributes(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc == kReleaseNodeAttributes && GPR_U32(ctx, 31) == kReturnToNodeCompiler)
    {
        // The caller 0x19DB30 has completed all part records and still
        // holds the source node in s4 and the compiled node in s1.
        const uint32_t sourceNode = GPR_U32(ctx, 20);
        const uint32_t compiledNode = GPR_U32(ctx, 17);
        auto parts = decodeLoadedRigidNode({rdram, PS2_RAM_SIZE}, sourceNode, compiledNode);
        receiveNode(*runtime, compiledNode, std::move(parts));
    }
    originalRelease(rdram, ctx, runtime);
}
}

bool installMeshLoader(PS2Runtime &runtime, LoadedNodeReceiver receiver)
{
    if (!receiver || !runtime.hasFunction(kReleaseNodeAttributes))
        return false;
    const auto original = runtime.lookupFunction(kReleaseNodeAttributes);
    if (original == &releaseNodeAttributes)
        return receiveNode == receiver;

    if (!original || !runtime.registerFunction(kReleaseNodeAttributes, &releaseNodeAttributes))
        return false;
    originalRelease = original;
    receiveNode = receiver;
    return true;
}
}
