// Retire an unused portrait on its last deferred tick before an exhausted
// resource allocator can split address zero. Keep the original pool and destructor.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <stdexcept>
#include <thread>
#include <vector>

namespace SfexaPortraitPressure {
constexpr uint32_t heapAddress = 0x493640u;
constexpr uint32_t allocAddress = 0x1A15F0u;
// Unreachable NOP after the JR at 1A95D0, before the next function at 1A95E0.
constexpr uint32_t returnPad = 0x1A95D8u;
constexpr uint32_t freeAddress = 0x1A16C0u;
PS2Runtime::RecompiledFunction allocateOriginal{}, freeOriginal{}, destroyPortrait{};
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

bool drainDma(PS2Runtime *runtime) {
    for (int attempt = 0; attempt < 100; ++attempt) {
        if (dmaIdle(runtime)) return true;
        runtime->memory().processPendingTransfers();
        std::this_thread::sleep_for(std::chrono::milliseconds(1));
    }
    return dmaIdle(runtime);
}

// Overflow pool for small resource blocks. A dialog can hold three portraits of 47 images while the map, the party and
// the menu fill the heap (map m35: 39 of 47 images of the third portrait fitted, both others in use). The pool sits in
// the EE kernel area, which the game cannot allocate from: all dumps show 0x13000..0x73000 zero and the runtime keeps
// its callback stacks at 0x90000 and up. The frame packet buffers are no place for it, they reached 0x853A5C.
// A slot is a 64 byte header as in the heap, its first word is the tag and 0 when free, so the pool state lives in
// guest memory and follows savestates. A free slot is all zero: anything else there is a foreign writer.
constexpr uint32_t spillBase = 0x20000u;
constexpr uint32_t spillEnd = 0x70000u;
constexpr uint32_t spillImage = 4096u;
constexpr uint32_t spillStride = spillImage + 64u;
constexpr uint32_t spillSlots = (spillEnd - spillBase) / spillStride;
unsigned spillReports{};

bool slotClear(uint8_t *rdram, uint32_t block) {
    for (uint32_t offset = 0; offset < spillStride; offset += 4u)
        if (FAST_READ32(block + offset)) return false;
    return true;
}

uint32_t spillAllocate(uint8_t *rdram, uint32_t bytes, uint32_t tag) {
    if (bytes == 0u || bytes > spillImage) return 0;
    uint32_t used = 0;
    uint32_t found = 0;
    for (uint32_t slot = 0; slot < spillSlots; ++slot) {
        const uint32_t block = spillBase + slot * spillStride;
        if (FAST_READ32(block)) ++used;
        else if (!found) {
            if (slotClear(rdram, block)) found = block;
            else if (spillReports++ < 32)
                std::fprintf(stderr, "[sfexa:resource-spill] foreign data in free slot %08x\n", block);
        }
    }
    if (!found) return 0;
    FAST_WRITE32(found, tag);
    FAST_WRITE32(found + 4u, (bytes + 63u) & ~63u);
    if (spillReports++ < 32)
        std::fprintf(stderr, "[sfexa:resource-spill] block=%08x request=%u used=%u of %u\n", found, bytes, used + 1u, spillSlots);
    return found + 64u;
}

uint32_t retiredPortrait(uint8_t *rdram) {
    uint32_t best = 0, bestTicks = 0;
    for (uint32_t i = 0; i < 118; ++i) {
        const uint32_t portrait = 0x42A8F0u + i * 28u;
        // 201420 schedules three ticks; 201470 normally destroys at zero, but
        // only some scene states tick it. Take the unused one nearest to its end.
        const uint32_t ticks = FAST_READ32(portrait + 24);
        if (FAST_READ32(portrait + 8) == 0 && int32_t(ticks) > 0 &&
            FAST_READ32(portrait + 12) < 256u && (!best || ticks < bestTicks)) {
            best = portrait;
            bestTicks = ticks;
        }
    }
    return best;
}

void reportExhausted(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) {
    uint32_t freeBytes = 0, largest = 0, blocks = 0;
    for (uint32_t block = FAST_READ32(heapAddress + 8); block && blocks < 0x10000u; ++blocks) {
        if (!FAST_READ32(block)) {
            const uint32_t length = FAST_READ32(block + 4);
            freeBytes += length;
            if (length > largest) largest = length;
        }
        block = FAST_READ32(block + 12);
    }
    std::fprintf(stderr, "[sfexa:resource-exhausted] request=%u ra=%08x sp=%08x s0=%08x s1=%08x dma=%d blocks=%u free=%u largest=%u\n",
                 GPR_U32(ctx, 5), GPR_U32(ctx, 31), GPR_U32(ctx, 29), GPR_U32(ctx, 16), GPR_U32(ctx, 17),
                 dmaIdle(runtime) ? 1 : 0, blocks, freeBytes, largest);
    for (uint32_t i = 0; i < 118; ++i) {
        const uint32_t portrait = 0x42A8F0u + i * 28u;
        if (FAST_READ32(portrait + 12) != 0xFFFFFFFFu || FAST_READ32(portrait + 8) || FAST_READ32(portrait + 24))
            std::fprintf(stderr, "[sfexa:resource-exhausted] portrait=%08x refs=%d list=%d ticks=%d\n", portrait,
                         int32_t(FAST_READ32(portrait + 8)), int32_t(FAST_READ32(portrait + 12)), int32_t(FAST_READ32(portrait + 24)));
    }
    const char *path = std::getenv("PS2X_BUFFER_HEAP_CAPTURE");
    if (!path || !*path) return;
    const std::string target = std::string(path) + ".exhausted.bin";
    if (FILE *out = std::fopen(target.c_str(), "wb")) {
        std::fwrite(rdram, 1, 32u * 1024u * 1024u, out);
        std::fclose(out);
    }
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
    const uint32_t portrait = drainDma(runtime) ? retiredPortrait(rdram) : 0;
    if (!portrait) {
        const uint32_t spilled = spillAllocate(rdram, GPR_U32(ctx, 5), GPR_U32(ctx, 6));
        if (spilled) {
            SET_GPR_U32(ctx, 2, spilled);
            ctx->pc = GPR_U32(ctx, 31);
            return;
        }
        reportExhausted(rdram, ctx, runtime);
        throw std::runtime_error("[sfexa:resource-pressure] exhausted; no safely retired portrait (null split prevented)");
    }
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

void freeWithSpill(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) {
    const uint32_t address = GPR_U32(ctx, 5);
    if (address < spillBase || address >= spillEnd) {
        freeOriginal(rdram, ctx, runtime);
        return;
    }
    std::memset(rdram + address - 64u, 0, spillStride);
    ctx->pc = GPR_U32(ctx, 31);
}

void applyPortraitPressure(PS2Runtime &runtime) {
    allocateOriginal = runtime.lookupFunction(allocAddress);
    freeOriginal = runtime.lookupFunction(freeAddress);
    destroyPortrait = runtime.lookupFunction(0x2011C0u);
    if (!allocateOriginal || !freeOriginal || !destroyPortrait)
        throw std::runtime_error("[sfexa:resource-pressure] missing original function");
    pending.clear(); reports = 0; spillReports = 0; pressureCaptured = false;
    runtime.registerFunction(returnPad, &finishRetirement);
    runtime.registerFunction(freeAddress, &freeWithSpill);
    runtime.registerFunction(allocAddress, &allocateWithPressure);
}
}
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA portrait resource pressure", "SLUS_215.67", 0x100008u, 0u, &SfexaPortraitPressure::applyPortraitPressure)
