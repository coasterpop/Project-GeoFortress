// Expand only the six verified Warning wave/surround primitive producers.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include "sfexa_region.h"
#include "sfexa_side_warning_policy.h"
#include "runtime/ps2_host_menu.h"
#include <cstdlib>
#include <cstdio>
#include <cstring>
namespace SfexaSideWarningOverride {
PS2Runtime::RecompiledFunction original{};
bool enabled(const char *key) {const auto *v=std::getenv(key);return v && v[0]=='1';}
void draw(uint8_t *rdram,R5900Context *ctx,PS2Runtime *runtime) {
    const auto pointer=GPR_U32(ctx,4)&0x1FFFFFFFu;
    const bool adjust=ctx->pc==0x1A86E0 && ps2_host_menu::sideExpansion() && SfexaSideWarning::caller(GPR_U32(ctx,31)) &&
                      pointer && pointer<=0x02000000u-192;
    struct Restore {
        uint8_t *memory;uint32_t pointer;uint32_t values[4]{};bool active;
        ~Restore(){if(active)for(unsigned i=0;i<4;++i)std::memcpy(memory+pointer+i*48+32,&values[i],4);}
    } restore{rdram,pointer,{},adjust};
    if(adjust) {
        const int64_t expW=int64_t(ps2_host_menu::expandedWidth());
        const int64_t side=int64_t(ps2_host_menu::sideColumns());
        for(unsigned i=0;i<4;++i) {
            restore.values[i]=READ32(pointer+i*48+32);
            WRITE32(pointer+i*48+32,uint32_t(SfexaSideWarning::x(int32_t(restore.values[i]),expW,side)));
        }
        static unsigned reports=0;
        if(reports++<6)std::fprintf(stderr,"[sfexa:side-warning] caller=%08x expanded surround\n",GPR_U32(ctx,31));
    }
    original(rdram,ctx,runtime);
}
void apply(PS2Runtime &runtime) {
    // Installed on every start; adjusts only while 16:9 is on (the host settings menu switches it while the game runs).
    if(enabled("PS2X_WIDESCREEN"))return;
    original=runtime.lookupFunction(0x1A86E0);
    if(original)runtime.registerFunction(0x1A86E0,draw);
}
}
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA expanded Warning surround", sfexa_region::kElfName,0x100008u,0u,&SfexaSideWarningOverride::apply)
