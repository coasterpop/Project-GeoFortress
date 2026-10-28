// GPT6: main-camera side expansion; requires the matching host GS implementation.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include "sfexa_side_camera_policy.h"
#include <cstdlib>
#include <cstdio>

namespace SfexaSideCameraOverride {
PS2Runtime::RecompiledFunction original{};
bool enabled(const char *name) { const char *value=std::getenv(name);return value && value[0]=='1'; }
void camera(uint8_t *rdram,R5900Context *ctx,PS2Runtime *runtime) {
    if(ctx->pc==0x1ABE00u) {
        const auto address=GPR_U32(ctx,4)&0x1FFFFFFFu;
        if(SfexaSideCamera::expand(rdram,0x02000000u,address,GPR_U32(ctx,31))) {
            static unsigned reports=0;
            if(reports++<4)std::fprintf(stderr,"[sfexa:side-camera] main=%08x width=684 height=416\n",address);
        }
    }
    original(rdram,ctx,runtime);
}
void apply(PS2Runtime &runtime) {
    // Never enable a wider guest viewport with the ordinary512px GS backend.
    // The future installer sets the GS-ready switch only with that matching build.
    if(!enabled("PS2X_SIDE_EXPANSION") || !enabled("PS2X_SIDE_GS_READY"))return;
    if(enabled("PS2X_WIDESCREEN")) {
        std::fprintf(stderr,"[sfexa:side-camera] legacy widescreen conflicts with side expansion\n");return;
    }
    original=runtime.lookupFunction(0x1ABE00u);
    if(original)runtime.registerFunction(0x1ABE00u,camera);
}
}
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA main camera side expansion", "SLUS_215.67", 0x100008u, 0u, &SfexaSideCameraOverride::apply)
