// GPT6: capture the first invalid resource-heap split before it overwrites EE RAM.
// Opt-in diagnostics only; original guest functions still perform every operation.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include <cstdio>
#include <cstdlib>

namespace
{
    PS2Runtime::RecompiledFunction original[2]{};
    const char *capturePath = nullptr;
    bool captured = false;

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
            if (heap == 0x493640u)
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
        constexpr uint32_t entries[] = {0x1A1480u, 0x1A1530u};
        const PS2Runtime::RecompiledFunction probes[] = {&splitProbe<0>, &splitProbe<1>};
        for (unsigned i = 0; i < 2; ++i)
            if ((original[i] = runtime.lookupFunction(entries[i])))
                runtime.registerFunction(entries[i], probes[i]);
    }
}

PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA resource heap capture", "SLUS_215.67", 0x100008u, 0u, &applyBufferHeapCapture)
