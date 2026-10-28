// GPT6: retire an unused portrait on its last deferred tick before an exhausted
// resource allocator can split address zero. Keep the original pool and destructor.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include <cstdio>
#include <cstdlib>
#include <string>
#include <stdexcept>
#include <vector>

namespace SfexaPortraitPressure {
constexpr uint32_t heapAddress = 0x493640u;
constexpr uint32_t allocAddress = 0x1A15F0u;
// Unreachable NOP after the JR at 1A95D0, before the next function at 1A95E0.
constexpr uint32_t returnPad = 0x1A95D8u;
PS2Runtime::RecompiledFunction allocateOriginal{}, destroyPortrait{};
struct Pending { R5900Context *owner; R5900Context saved; uint32_t portrait; };
std::vector<Pending> pending;
unsigned reports{};
bool pressureCaptured{};

void capturePressure(uint8_t *rdram, R5900Context *ctx) {
    const char *path = std::getenv("PS2X_BUFFER_HEAP_CAPTURE");
    if (pressureCaptured || !path || !*path) return;
    pressureCaptured = true;
    // Keep the older invalid-split capture separate. Capture before retirement,
    // so both successful recovery and fail-closed exhaustion retain evidence.
    const std::string target = std::string(path) + ".pressure.bin";
    FILE *out = std::fopen(target.c_str(), "wb");
    if (!out) {
        std::fprintf(stderr, "[sfexa:resource-pressure-capture] cannot open %s\n", target.c_str());
        return;
    }
    const size_t count = std::fwrite(rdram, 1, 32u * 1024u * 1024u, out);
    const int closed = std::fclose(out);
    std::fprintf(stderr,
        "[sfexa:resource-pressure-capture] bytes=%zu close=%d request=%u ra=%08x sp=%08x file=%s\n",
        count, closed, GPR_U32(ctx, 5), GPR_U32(ctx, 31), GPR_U32(ctx, 29), target.c_str());
}

bool fits(uint8_t *rdram, uint32_t bytes) {
    const uint32_t base = FAST_READ32(heapAddress);
    const uint32_t size = FAST_READ32(heapAddress + 4);
    if (FAST_READ32(heapAddress + 16) != 64 || size < 64 ||
        uint64_t(base) + size > 32u * 1024u * 1024u || bytes > 0xFFFFFFC0u)
        throw std::runtime_error("[sfexa:resource-pressure] invalid resource descriptor/request");
    bytes = (bytes + 63u) & ~63u;
    uint32_t previous = 0, block = FAST_READ32(heapAddress + 8);
    for (uint32_t count = 0; block; ++count) {
        if (count >= size / 64 || (block & 63) || block < base ||
            uint64_t(block) + 64 > uint64_t(base) + size ||
            FAST_READ32(block + 8) != previous)
            throw std::runtime_error("[sfexa:resource-pressure] invalid resource chain");
        const uint32_t length = FAST_READ32(block + 4);
        if ((length & 63) || uint64_t(block) + 64 + length > uint64_t(base) + size)
            throw std::runtime_error("[sfexa:resource-pressure] invalid resource block");
        if (!FAST_READ32(block) && length >= bytes) return true;
        previous = block;
        block = FAST_READ32(block + 12);
    }
    return false;
}

bool dmaIdle(PS2Runtime *runtime) {
    // VIF0, VIF1 and GIF must have consumed guest RAM before reuse.
    for (uint32_t reg : {0x10008000u, 0x10009000u, 0x1000A000u})
        if (runtime->memory().readIORegister(reg) & 0x100u) return false;
    return true;
}

uint32_t retiredPortrait(uint8_t *rdram) {
    for (uint32_t i = 0; i < 118; ++i) {
        const uint32_t portrait = 0x42A8F0u + i * 28u;
        // 201420 schedules three ticks; 201470 normally destroys at zero.
        // Only shorten the final tick, after two completed retirement ticks.
        if (FAST_READ32(portrait + 8) == 0 && FAST_READ32(portrait + 24) == 1 &&
            FAST_READ32(portrait + 12) < 256u)
            return portrait;
    }
    return 0;
}

void allocateWithPressure(uint8_t *, R5900Context *, PS2Runtime *);

void finishRetirement(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) {
    // Match the actual context and restored SP, rather than a global LIFO:
    // another EE context can run while the original destructor yields.
    for (size_t i = pending.size(); i-- > 0;) {
        const R5900Context *saved = &pending[i].saved;
        if (pending[i].owner != ctx ||
            GPR_U32(saved, 29) != GPR_U32(ctx, 29)) continue;
        const Pending frame = pending[i];
        pending.erase(pending.begin() + i);
        *ctx = frame.saved;
        if (reports++ < 32)
            std::fprintf(stderr, "[sfexa:resource-pressure] retired=%08x request=%u\n",
                         frame.portrait, GPR_U32(ctx, 5));
        allocateWithPressure(rdram, ctx, runtime);
        return;
    }
    throw std::runtime_error("[sfexa:resource-pressure] unmatched retirement return");
}

void allocateWithPressure(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) {
    if (ctx->pc != allocAddress || GPR_U32(ctx, 4) != heapAddress ||
        fits(rdram, GPR_U32(ctx, 5))) {
        allocateOriginal(rdram, ctx, runtime);
        return;
    }
    capturePressure(rdram, ctx);
    const uint32_t portrait = dmaIdle(runtime) ? retiredPortrait(rdram) : 0;
    if (!portrait)
        throw std::runtime_error("[sfexa:resource-pressure] exhausted; no safely retired portrait (null split prevented)");
    pending.push_back({ctx, *ctx, portrait});
    // Same clearing as the normal retirement pass. The original destructor
    // releases slots/images/palettes and coalesces their resource blocks.
    FAST_WRITE32(portrait + 24, 0u);
    SET_GPR_U32(ctx, 4, portrait);
    SET_GPR_U32(ctx, 31, returnPad);
    ctx->pc = 0x2011C0u;
    destroyPortrait(rdram, ctx, runtime);
    if (ctx->pc == returnPad) finishRetirement(rdram, ctx, runtime);
}

void applyPortraitPressure(PS2Runtime &runtime) {
    allocateOriginal = runtime.lookupFunction(allocAddress);
    destroyPortrait = runtime.lookupFunction(0x2011C0u);
    if (!allocateOriginal || !destroyPortrait)
        throw std::runtime_error("[sfexa:resource-pressure] missing original function");
    pending.clear(); reports = 0; pressureCaptured = false;
    runtime.registerFunction(returnPad, &finishRetirement);
    runtime.registerFunction(allocAddress, &allocateWithPressure);
}
}
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA portrait resource pressure", "SLUS_215.67", 0x100008u, 0u, &SfexaPortraitPressure::applyPortraitPressure)
