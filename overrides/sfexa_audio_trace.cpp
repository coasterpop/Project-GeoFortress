// Trace the game's sound-ID translation without changing commands or results.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include "sfexa_region.h"
#include <chrono>
#include <cstdio>
#include <cstdlib>

namespace SfexaAudioTrace {
PS2Runtime::RecompiledFunction heapAllocOriginal{}, heapFreeOriginal{};
void heapEvent(bool allocate, uint8_t* rdram, R5900Context* ctx, PS2Runtime* runtime) {
    const uint32_t argument = GPR_U32(ctx,4), caller = GPR_U32(ctx,31);
    (allocate ? heapAllocOriginal : heapFreeOriginal)(rdram, ctx, runtime);
    static FILE* log = nullptr;
    static bool attempted = false;
    if (!attempted) {
        attempted = true;
        char path[2048];
        std::snprintf(path, sizeof(path), "%s_heap.tsv", std::getenv("PS2X_SPU_VOICE_TRACE"));
        log = std::fopen(path, "wb");
        if (log) std::fprintf(log, "epoch_ms\tevent\tcaller\targument\tresult\n");
    }
    if (log && std::ftell(log) < 8L*1024L*1024L) {
        const auto now = std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::system_clock::now().time_since_epoch()).count();
        std::fprintf(log, "%lld\t%s\t%08x\t%08x\t%08x\n", static_cast<long long>(now),
                     allocate ? "alloc" : "free", caller, argument, GPR_U32(ctx,2));
        std::fflush(log);
    }
}
void heapAlloc(uint8_t* r, R5900Context* c, PS2Runtime* p) { heapEvent(true,r,c,p); }
void heapFree(uint8_t* r, R5900Context* c, PS2Runtime* p) { heapEvent(false,r,c,p); }
PS2Runtime::RecompiledFunction original[5]{};
constexpr uint32_t entries[5]{0x18E4B0u, 0x18E3B8u, 0x18F748u, 0x2634C0u, 0x1B1280u};
void record(unsigned index, uint8_t* rdram, R5900Context* ctx, PS2Runtime* runtime) {
    if (ctx->pc == entries[index]) {
        static FILE* log = nullptr;
        static bool attempted = false;
        static unsigned count = 0;
        if (!attempted) {
            attempted = true;
            char path[2048];
            std::snprintf(path, sizeof(path), "%s_ee.tsv", std::getenv("PS2X_SPU_VOICE_TRACE"));
            log = std::fopen(path, "wb");
            if (log) std::fprintf(log, "epoch_ms\tentry\tcaller_ra\ta0\ta1\ta2\ta3\tt0\tt1\tsp\touter_ra\n");
        }
        if (log && count++ < 250000) {
            const auto now = std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::system_clock::now().time_since_epoch()).count();
            const uint32_t sp = GPR_U32(ctx,29) & 0x1FFFFFFFu;
            const uint32_t outer = index == 4 && sp < 32u*1024u*1024u-0x64u ? READ32(sp+0x60u) : 0u;
            std::fprintf(log, "%lld\t%08x\t%08x\t%08x\t%08x\t%08x\t%08x\t%08x\t%08x\t%08x\t%08x\n",
                static_cast<long long>(now), entries[index], GPR_U32(ctx,31), GPR_U32(ctx,4),
                GPR_U32(ctx,5), GPR_U32(ctx,6), GPR_U32(ctx,7), GPR_U32(ctx,8), GPR_U32(ctx,9), sp, outer);
            std::fflush(log);
        }
    }
    original[index](rdram, ctx, runtime);
}
void translate(uint8_t* r, R5900Context* c, PS2Runtime* p) { record(0,r,c,p); }
void queue(uint8_t* r, R5900Context* c, PS2Runtime* p) { record(1,r,c,p); }
void lookup(uint8_t* r, R5900Context* c, PS2Runtime* p) { record(2,r,c,p); }
void request(uint8_t* r, R5900Context* c, PS2Runtime* p) { record(3,r,c,p); }
void allocate(uint8_t* r, R5900Context* c, PS2Runtime* p) { record(4,r,c,p); }
void install(PS2Runtime& runtime) {
    const char* prefix = std::getenv("PS2X_SPU_VOICE_TRACE");
    if (!prefix || !*prefix) return;
    // These two SDK stubs are synchronous; record their real return values.
    heapAllocOriginal = runtime.lookupFunction(0x10A8E0u);
    heapFreeOriginal = runtime.lookupFunction(0x10A9D0u);
    if (heapAllocOriginal && heapFreeOriginal) {
        runtime.registerFunction(0x10A8E0u, heapAlloc);
        runtime.registerFunction(0x10A9D0u, heapFree);
    }
    for (unsigned i=0;i<5;++i) {
        original[i] = runtime.lookupFunction(entries[i]);
        if (!original[i]) return;
    }
    runtime.registerFunction(entries[0], translate);
    runtime.registerFunction(entries[1], queue);
    runtime.registerFunction(entries[2], lookup);
    runtime.registerFunction(entries[3], request);
    runtime.registerFunction(entries[4], allocate);
}
}
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA sound command evidence", sfexa_region::kElfName, 0x100008u, 0u, &SfexaAudioTrace::install)
