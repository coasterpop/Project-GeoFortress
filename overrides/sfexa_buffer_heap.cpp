// Capture the first invalid resource-heap split before it overwrites EE RAM.
// Opt-in diagnostics only; original guest functions still perform every operation.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include "sfexa_region.h"
#include <cstdio>
#include <cstdlib>

namespace
{
    PS2Runtime::RecompiledFunction original[4]{};
    const char *capturePath = nullptr;
    bool captured = false;
    // Bounded history, no per-event I/O and no guest state changes.
    struct ImageEvent { uint32_t pc, ra, object, owner, payload, refs; };
    ImageEvent history[8192]{};
    uint64_t eventCount = 0;

    template<unsigned Slot>
    void imageProbe(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        constexpr uint32_t entry = Slot == 2 ? 0x1A9880u : 0x1A98D0u;
        if (!captured && ctx->pc == entry)
        {
            const uint32_t object = GPR_U32(ctx, Slot == 2 ? 5 : 4);
            const bool valid = object && object <= 32u * 1024u * 1024u - 48u;
            auto &event = history[eventCount++ % 8192u];
            event = {entry, GPR_U32(ctx, 31), object,
                Slot == 2 ? GPR_U32(ctx, 4) : valid ? FAST_READ32(object + 28u) : 0u,
                valid ? FAST_READ32(object + 24u) : 0u,
                Slot == 3 && valid ? uint32_t(FAST_READ32(object + 32u) >> 16) : 0u};
        }
        original[Slot](rdram, ctx, runtime);
    }

    void dumpImageHistory()
    {
        const uint64_t first = eventCount > 8192u ? eventCount - 8192u : 0u;
        for (uint64_t i = first; i < eventCount; ++i)
        {
            const auto &event = history[i % 8192u];
            std::fprintf(stderr, "[sfexa:image-history] seq=%llu pc=%08x ra=%08x object=%08x "
                "owner=%08x payload=%08x refs=%u\n", (unsigned long long)i, event.pc,
                event.ra, event.object, event.owner, event.payload, event.refs);
        }
    }

    template<unsigned Slot>
    void splitProbe(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        constexpr uint32_t entry = Slot == 0 ? 0x1A1480u : 0x1A1530u;
        // A yielded callee resumes inside the same generated function. Its argument
        // registers may have changed; inspect only a fresh entry, never a resume.
        if (!captured && ctx->pc == entry)
        {
            const uint32_t heap = GPR_U32(ctx, 4);
            const uint32_t block = GPR_U32(ctx, 5);
            const uint32_t request = GPR_U32(ctx, 6);
            const uint32_t align = GPR_U32(ctx, 7);
            if (heap == sfexa_region::addr(0x493640u))
            {
                const uint32_t base = FAST_READ32(heap);
                const uint32_t size = FAST_READ32(heap + 4u);
                const uint64_t end = uint64_t(base) + size;
                const bool badAlignment = !align || (align & (align - 1u)) || (block & (align - 1u));
                if (!block || block < base || uint64_t(block) + 16u > end || badAlignment)
                {
                    captured = true;
                    std::fprintf(stderr,
                        "[sfexa:buffer-heap-invalid] entry=%08x block=%08x request=%08x align=%08x "
                        "base=%08x size=%08x head=%08x tail=%08x ra=%08x sp=%08x\n",
                        entry, block, request, align, base, size, FAST_READ32(heap + 8u),
                        FAST_READ32(heap + 12u), GPR_U32(ctx, 31), GPR_U32(ctx, 29));
                    if (FILE *out = std::fopen(capturePath, "wb"))
                    {
                        const size_t count = std::fwrite(rdram, 1, 32u * 1024u * 1024u, out);
                        const int closed = std::fclose(out);
                        std::fprintf(stderr, "[sfexa:buffer-heap-capture] bytes=%zu close=%d file=%s\n",
                                     count, closed, capturePath);
                    }
                    else
                        std::fprintf(stderr, "[sfexa:buffer-heap-capture] cannot open %s\n", capturePath);
                    dumpImageHistory();
                }
            }
        }
        original[Slot](rdram, ctx, runtime);
    }

    void applyBufferHeapCapture(PS2Runtime &runtime)
    {
        capturePath = std::getenv("PS2X_BUFFER_HEAP_CAPTURE");
        if (!capturePath || !*capturePath)
            return;
        constexpr uint32_t entries[] = {0x1A1480u, 0x1A1530u, 0x1A9880u, 0x1A98D0u};
        const PS2Runtime::RecompiledFunction probes[] = {
            &splitProbe<0>, &splitProbe<1>, &imageProbe<2>, &imageProbe<3>};
        for (unsigned i = 0; i < 4; ++i)
            if ((original[i] = runtime.lookupFunction(entries[i])))
                runtime.registerFunction(entries[i], probes[i]);
    }
}

PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA resource heap capture", sfexa_region::kElfName, 0x100008u, 0u, &applyBufferHeapCapture)
