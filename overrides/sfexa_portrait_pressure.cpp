// Retire an unused portrait on its last deferred tick before an exhausted
// resource allocator can split address zero. Keep the original pool and destructor.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "runtime/ee_scheduler.h"
#include "ps2x/iop/state_io.h"
#include "game_overrides.h"
#include "sfexa_region.h"
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <stdexcept>
#include <thread>
#include <vector>

namespace SfexaPortraitPressure {
constexpr uint32_t heapAddress = sfexa_region::addr(0x493640u);
constexpr uint32_t allocAddress = 0x1A15F0u;
constexpr uint32_t allocBackAddress = 0x1A1660u;
// Unreachable NOP after the JR at 1A95D0, before the next function at 1A95E0.
constexpr uint32_t returnPad = 0x1A95D8u;
constexpr uint32_t freeAddress = 0x1A16C0u;
constexpr uint32_t generalHeapPointer = sfexa_region::addr(0x4511E0u);
constexpr uint32_t generalAllocAddress = 0x1ACD80u;
constexpr uint32_t generalFreeAddress = 0x1ACE20u;
constexpr uint32_t imageTag = 0x46554249u; // IBUF
constexpr uint32_t paletteTag = 0x46554243u; // CBUF
constexpr uint32_t slotTag = 0x544F4C53u; // SLOT
constexpr uint32_t overflowTag = 0x58454641u;
constexpr uint32_t generalHeader = 32u;
constexpr uint32_t imageHeader = 64u;
PS2Runtime::RecompiledFunction allocateOriginal{}, allocateBackOriginal{}, freeOriginal{}, destroyPortrait{};
PS2Runtime::RecompiledFunction generalAllocate{}, generalFree{};
enum class Operation : uint32_t { Retire, Allocate, Free };
struct Pending { int ownerThreadId; R5900Context saved; Operation operation; uint32_t portrait; };
std::vector<Pending> pending;

void stateIoPortrait(ps2x::StateIo &s)
{
    constexpr uint64_t kMaxPending = 64u;
    uint64_t count = pending.size();
    s.io(count);
    if (s.loading())
    {
        if (s.failed() || count > kMaxPending)
        {
            pending.clear();
            s.fail();
            return;
        }
        pending.resize(static_cast<size_t>(count));
    }
    for (Pending &item : pending)
    {
        s.io(item.ownerThreadId);
        s.io(item.saved);
        s.io(item.operation);
        s.io(item.portrait);
    }
}
unsigned reports{};
bool pressureCaptured{};

void capturePressure(uint8_t *, R5900Context *) {}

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
        const uint32_t portrait = sfexa_region::addr(0x42A8F0u) + i * 28u;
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
        const uint32_t portrait = sfexa_region::addr(0x42A8F0u) + i * 28u;
        if (FAST_READ32(portrait + 12) != 0xFFFFFFFFu || FAST_READ32(portrait + 8) || FAST_READ32(portrait + 24))
            std::fprintf(stderr, "[sfexa:resource-exhausted] portrait=%08x refs=%d list=%d ticks=%d\n", portrait,
                         int32_t(FAST_READ32(portrait + 8)), int32_t(FAST_READ32(portrait + 12)), int32_t(FAST_READ32(portrait + 24)));
    }
}

void allocateWithPressure(uint8_t *, R5900Context *, PS2Runtime *);

bool canOverflow(uint32_t tag) {
    // All three resource types release their buffers through 0x1A16C0.
    return tag == imageTag || tag == paletteTag || tag == slotTag;
}

void finishOperation(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) {
    // Another EE context can run while a guest call is suspended. Match by stable thread ID + guest $sp
    // (never raw R5900Context*, which relocates across savestates).
    const int curTid = runtime->eeScheduler().currentThreadId();
    for (size_t i = pending.size(); i-- > 0;) {
        const R5900Context *saved = &pending[i].saved;
        if (pending[i].ownerThreadId != curTid ||
            GPR_U32(saved, 29) != GPR_U32(ctx, 29)) continue;
        const Pending frame = pending[i];
        pending.erase(pending.begin() + i);
        const uint32_t allocation = GPR_U32(ctx, 2);
        *ctx = frame.saved;
        if (frame.operation == Operation::Allocate) {
            if (!allocation) {
                reportExhausted(rdram, ctx, runtime);
                throw std::runtime_error("[sfexa:resource-pressure] resource and general heaps exhausted");
            }
            FAST_WRITE32(allocation, GPR_U32(ctx, 6));
            FAST_WRITE32(allocation + 4u, (GPR_U32(ctx, 5) + 63u) & ~63u);
            SET_GPR_U32(ctx, 2, allocation + imageHeader);
            ctx->pc = GPR_U32(ctx, 31);
            return;
        }
        if (frame.operation == Operation::Free) {
            ctx->pc = GPR_U32(ctx, 31);
            return;
        }
        if (reports++ < 32)
            std::fprintf(stderr, "[sfexa:resource-pressure] retired=%08x request=%u\n",
                         frame.portrait, GPR_U32(ctx, 5));
        allocateWithPressure(rdram, ctx, runtime);
        return;
    }
    throw std::runtime_error("[sfexa:resource-pressure] unmatched guest return");
}

void allocateWithPressureImpl(uint32_t expectedEntry, PS2Runtime::RecompiledFunction original,
                              uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) {
    if (ctx->pc != expectedEntry ||
        GPR_U32(ctx, 4) != heapAddress ||
        fits(rdram, GPR_U32(ctx, 5))) {
        original(rdram, ctx, runtime);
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
        const uint32_t bytes = GPR_U32(ctx, 5);
        const uint32_t generalHeap = FAST_READ32(generalHeapPointer);
        if (canOverflow(GPR_U32(ctx, 6)) && bytes != 0u &&
            bytes <= 32u * 1024u * 1024u - imageHeader - 95u && generalHeap) {
            // Allocate through the game's general heap. Its header owns the
            // fallback allocation and survives a savestate with the resource.
            pending.push_back({runtime->eeScheduler().currentThreadId(), *ctx, Operation::Allocate, 0});
            SET_GPR_U32(ctx, 4, generalHeap);
            SET_GPR_U32(ctx, 5, bytes + imageHeader);
            SET_GPR_U32(ctx, 6, overflowTag);
            SET_GPR_U32(ctx, 31, returnPad);
            ctx->pc = generalAllocAddress;
            generalAllocate(rdram, ctx, runtime);
            if (ctx->pc == returnPad) finishOperation(rdram, ctx, runtime);
            return;
        }
        reportExhausted(rdram, ctx, runtime);
        throw std::runtime_error("[sfexa:resource-pressure] exhausted; no safely retired portrait (null split prevented)");
    }
    pending.push_back({runtime->eeScheduler().currentThreadId(), *ctx, Operation::Retire, portrait});
    // Same clearing as the normal retirement pass. The original destructor
    // releases slots/images/palettes and coalesces their resource blocks.
    FAST_WRITE32(portrait + 24, 0u);
    SET_GPR_U32(ctx, 4, portrait);
    SET_GPR_U32(ctx, 31, returnPad);
    ctx->pc = sfexa_region::addr(0x2011C0u);
    destroyPortrait(rdram, ctx, runtime);
    if (ctx->pc == returnPad) finishOperation(rdram, ctx, runtime);
}

void allocateFrontWithPressure(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) {
    allocateWithPressureImpl(allocAddress, allocateOriginal, rdram, ctx, runtime);
}

void allocateBackWithPressure(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) {
    allocateWithPressureImpl(allocBackAddress, allocateBackOriginal, rdram, ctx, runtime);
}

void allocateWithPressure(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) {
    if (ctx->pc == allocBackAddress)
        allocateBackWithPressure(rdram, ctx, runtime);
    else
        allocateFrontWithPressure(rdram, ctx, runtime);
}

void freeWithSpill(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) {
    if (ctx->pc != freeAddress) {
        freeOriginal(rdram, ctx, runtime);
        return;
    }
    const uint32_t address = GPR_U32(ctx, 5);
    if (GPR_U32(ctx, 4) == heapAddress && address >= spillBase + imageHeader &&
        address < spillBase + spillSlots * spillStride &&
        (address - spillBase - imageHeader) % spillStride == 0u) {
        std::memset(rdram + address - imageHeader, 0, spillStride);
        ctx->pc = GPR_U32(ctx, 31);
        return;
    }
    const uint32_t tag = GPR_U32(ctx, 6);
    if (GPR_U32(ctx, 4) == heapAddress && canOverflow(tag) &&
        address >= imageHeader + generalHeader && address < 32u * 1024u * 1024u &&
        (address & 63u) == 0u) {
        const uint32_t allocation = address - imageHeader;
        const uint32_t header = allocation - generalHeader;
        if (FAST_READ32(allocation) == tag &&
            FAST_READ32(header) == 0x6E6D0080u && FAST_READ32(header + 4u) == overflowTag) {
            pending.push_back({runtime->eeScheduler().currentThreadId(), *ctx, Operation::Free, 0});
            SET_GPR_U32(ctx, 4, allocation);
            SET_GPR_U32(ctx, 31, returnPad);
            ctx->pc = generalFreeAddress;
            generalFree(rdram, ctx, runtime);
            if (ctx->pc == returnPad) finishOperation(rdram, ctx, runtime);
            return;
        }
    }
    freeOriginal(rdram, ctx, runtime);
}

void applyPortraitPressure(PS2Runtime &runtime) {
    allocateOriginal = runtime.lookupFunction(allocAddress);
    allocateBackOriginal = runtime.lookupFunction(allocBackAddress);
    freeOriginal = runtime.lookupFunction(freeAddress);
    destroyPortrait = runtime.lookupFunction(0x2011C0u);
    generalAllocate = runtime.lookupFunction(generalAllocAddress);
    generalFree = runtime.lookupFunction(generalFreeAddress);
    if (!allocateOriginal || !allocateBackOriginal || !freeOriginal ||
        !destroyPortrait || !generalAllocate || !generalFree)
        throw std::runtime_error("[sfexa:resource-pressure] missing original function");
    pending.clear(); reports = 0; spillReports = 0; pressureCaptured = false;
    runtime.addStateSection("portrait-pressure", &stateIoPortrait);
    runtime.registerFunction(returnPad, &finishOperation);
    runtime.registerFunction(freeAddress, &freeWithSpill);
    runtime.registerFunction(allocAddress, &allocateFrontWithPressure);
    runtime.registerFunction(allocBackAddress, &allocateBackWithPressure);
}
}
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA portrait resource pressure", sfexa_region::kElfName, 0x100008u, 0u, &SfexaPortraitPressure::applyPortraitPressure)
