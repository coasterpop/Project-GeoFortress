#pragma once

#include "sfexa_native_mesh.h"

class PS2Runtime;

namespace SfexaNative
{
// Called on the EE thread once a node's compiled part records are ready.
// The receiver owns the meshes and manages GPU resource lifetime.
using LoadedNodeReceiver = void (*)(PS2Runtime &, uint32_t compiledNode, std::vector<LoadedRigidPart> &&);

bool installMeshLoader(PS2Runtime &runtime, LoadedNodeReceiver receiver);
}
