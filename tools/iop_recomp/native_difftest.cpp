// Differential test of the recompiled IOP modules (tools/iop_recomp) against the ps2xIOP
// interpreter. Every label of every module is run as one block from a random register state on
// two identical memories, once interpreted and once native, and the results are compared:
// registers, HI/LO, the PC the block stopped at, and all of IOP RAM.
//
// A block ends at the next label, an import stub, a jump out of the module or the return
// sentinel; both sides stop at the same instruction boundary. Trials that raise an exception in
// the interpreter (unaligned access, overflow, syscall) or touch hardware are skipped.
//
// Usage: native_difftest <irx>... [--trials N] [--seed S] [--max-report N]
// Build: tools/iop_recomp/build_difftest.cmd (links ps2_iop.lib with the generated modules).

#include "emulator/core/iop_cpu.h"
#include "emulator/core/iop_memory.h"
#include "emulator/services/iop_module_loader.h"
#include "native/iop_native_rt.h"

#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <fstream>
#include <iterator>
#include <random>
#include <string>
#include <unordered_set>
#include <vector>

using namespace ps2x::iop;
using detail::IopCpuCore;
using detail::IopCpuState;
using detail::IopMemory;

namespace
{
    constexpr uint32_t kSentinel = 0x1FFFF0u; // never code: top of the host call stack area

    uint32_t crc32(const uint8_t *data, size_t size)
    {
        uint32_t crc = 0xFFFFFFFFu;
        for (size_t i = 0; i < size; ++i)
        {
            crc ^= data[i];
            for (int k = 0; k < 8; ++k)
                crc = (crc >> 1u) ^ (0xEDB88320u & (0u - (crc & 1u)));
        }
        return ~crc;
    }

    bool textCrc(const std::vector<uint8_t> &image, uint32_t &crc, uint32_t &size)
    {
        auto rd16 = [&](size_t o) { return static_cast<uint32_t>(image[o] | (image[o + 1] << 8u)); };
        auto rd32 = [&](size_t o)
        { return static_cast<uint32_t>(image[o] | (image[o + 1] << 8u) | (image[o + 2] << 16u) | (image[o + 3] << 24u)); };
        const uint32_t shoff = rd32(0x20), shnum = rd16(0x30), shstrndx = rd16(0x32);
        const uint32_t strOffset = rd32(shoff + shstrndx * 40u + 16u);
        for (uint32_t i = 0; i < shnum; ++i)
        {
            const size_t sh = shoff + i * 40u;
            if (std::memcmp(image.data() + strOffset + rd32(sh), ".text", 6u) == 0)
            {
                const uint32_t off = rd32(sh + 16u);
                size = rd32(sh + 20u);
                crc = crc32(image.data() + off, size);
                return true;
            }
        }
        return false;
    }

    struct Loaded
    {
        const native::NativeModuleInfo *info = nullptr;
        uint32_t base = 0;
        std::string path;
    };

    enum class Stop
    {
        None,
        Preempt,
        Import,
        CallOut,
        BadJump,
        BadJumpInside,
        Illegal,
        Io,
    };

    class Host final : public native::NativeHost
    {
    public:
        explicit Host(IopMemory &memory) : m(memory) {}
        IopMemory &m;
        Stop stop = Stop::None;
        bool io = false;
        int32_t probeLeft = 0;

        uint32_t nativeRead8(uint32_t a) override { io = true; return m.read8(a); }
        uint32_t nativeRead16(uint32_t a) override { io = true; return m.read16(a); }
        uint32_t nativeRead32(uint32_t a) override { io = true; return m.read32(a); }
        void nativeWrite8(uint32_t a, uint8_t v) override { io = true; m.write8(a, v); }
        void nativeWrite16(uint32_t a, uint16_t v) override { io = true; m.write16(a, v); }
        void nativeWrite32(uint32_t a, uint32_t v) override { io = true; m.write32(a, v); }
        bool callImport(native::Ctx *c, uint32_t stub) override
        {
            c->cpu->pc = stub;
            c->unwinding = true;
            stop = Stop::Import;
            return true;
        }
        void callAddress(native::Ctx *c, uint32_t target, uint32_t) override
        {
            c->cpu->pc = target;
            c->unwinding = true;
            stop = Stop::CallOut;
        }
        void preempt(native::Ctx *c, uint32_t resume) override
        {
            probeLeft = c->left;
            c->cpu->pc = resume;
            c->unwinding = true;
            stop = Stop::Preempt;
        }
        void badJump(native::Ctx *c, uint32_t target) override
        {
            c->cpu->pc = target;
            c->unwinding = true;
            stop = (target - c->base < c->textSize) ? Stop::BadJumpInside : Stop::BadJump;
        }
        void fellOff(native::Ctx *c, uint32_t a) override
        {
            c->cpu->pc = a;
            c->unwinding = true;
            stop = Stop::Illegal;
        }
        void illegal(native::Ctx *c, uint32_t a, uint32_t) override
        {
            c->cpu->pc = a;
            c->unwinding = true;
            stop = Stop::Illegal;
        }
        void breakpoint(native::Ctx *, uint32_t) override { io = true; }
        void syscallInsn(native::Ctx *, uint32_t) override { io = true; }
        void rfe(native::Ctx *c) override
        {
            uint32_t &status = c->cpu->cop0[12];
            status = (status & ~0xFu) | ((status >> 2u) & 0xFu);
        }
    };

    bool isStub(const IopMemory &m, uint32_t pc)
    {
        return m.read32(pc) == 0x03E00008u && (m.read32(pc + 4u) >> 16u) == 0x2400u;
    }
}

int main(int argc, char **argv)
{
    int trials = 32;
    uint32_t seed = 1;
    int maxReport = 60;
    std::vector<std::string> paths;
    for (int i = 1; i < argc; ++i)
    {
        const std::string a = argv[i];
        if (a == "--trials" && i + 1 < argc)
            trials = std::atoi(argv[++i]);
        else if (a == "--seed" && i + 1 < argc)
            seed = static_cast<uint32_t>(std::strtoul(argv[++i], nullptr, 0));
        else if (a == "--max-report" && i + 1 < argc)
            maxReport = std::atoi(argv[++i]);
        else
            paths.push_back(a);
    }

    auto memA = std::make_unique<IopMemory>();
    auto memB = std::make_unique<IopMemory>();
    uint32_t count = 0;
    const native::NativeModuleInfo *const *list = native::nativeModules(count);
    std::vector<Loaded> loaded;
    for (const std::string &path : paths)
    {
        std::ifstream f(path, std::ios::binary);
        std::vector<uint8_t> image((std::istreambuf_iterator<char>(f)), std::istreambuf_iterator<char>());
        uint32_t crc = 0, size = 0;
        if (image.size() < 0x34u || !textCrc(image, crc, size))
        {
            std::fprintf(stderr, "%s: not an IRX\n", path.c_str());
            return 2;
        }
        const auto ra = detail::IopModuleLoader::load(image, *memA);
        const auto rb = detail::IopModuleLoader::load(image, *memB);
        if (!ra || !rb || ra.base != rb.base)
        {
            std::fprintf(stderr, "%s: load failed\n", path.c_str());
            return 2;
        }
        const native::NativeModuleInfo *info = nullptr;
        for (uint32_t i = 0; i < count; ++i)
            if (list[i]->textCrc == crc && list[i]->textSize == size)
                info = list[i];
        if (!info)
        {
            std::fprintf(stderr, "%s: no recompiled module with crc 0x%08x\n", path.c_str(), crc);
            continue;
        }
        loaded.push_back({info, ra.base, path});
        std::printf("%s: %s base=0x%x labels=%u\n", path.c_str(), info->name, ra.base, info->labelCount);
    }

    // Random data everywhere outside the images, the same on both sides.
    std::mt19937 fill(seed ^ 0x9E3779B9u);
    {
        uint8_t *a = memA->ramData();
        uint8_t *b = memB->ramData();
        std::vector<bool> image(IopMemory::RamSize, false);
        for (const Loaded &l : loaded)
            for (uint32_t o = 0; o < l.info->imageSize + 0x4000u && l.base + o < IopMemory::RamSize; ++o)
                image[l.base + o] = true;
        for (uint32_t p = 0x1000u; p < IopMemory::RamSize; ++p)
            if (!image[p])
                a[p] = b[p] = static_cast<uint8_t>(fill());
    }
    const std::vector<uint8_t> pristine(memA->ramData(), memA->ramData() + IopMemory::RamSize);

    std::unordered_set<uint32_t> labels;
    for (const Loaded &l : loaded)
        for (uint32_t i = 0; i < l.info->labelCount; ++i)
            labels.insert(l.base + l.info->labels[i]);

    IopCpuCore core(*memA);
    Host host(*memB);
    std::mt19937 rng(seed);
    auto randomReg = [&]() -> uint32_t
    {
        switch (rng() % 8u)
        {
        case 0:
        case 1:
        case 2:
            return (0x1000u + rng() % (0x1E0000u - 0x1000u)) & ~3u; // RAM pointer
        case 3:
            return 0x80000000u | ((0x1000u + rng() % 0x1E0000u) & ~3u); // kseg0 pointer
        case 4:
        case 5:
            return static_cast<uint32_t>(static_cast<int32_t>(rng() % 64u) - 16);
        case 6:
            return static_cast<uint32_t>(static_cast<int32_t>(static_cast<int16_t>(rng())));
        default:
            return rng();
        }
    };

    int reported = 0;
    uint64_t totalRun = 0, totalSkip = 0, totalBad = 0;
    for (const Loaded &l : loaded)
    {
        uint64_t run = 0, skip = 0, bad = 0;
        std::vector<uint32_t> badLabels;
        for (uint32_t li = 0; li < l.info->labelCount; ++li)
        {
            const uint32_t offset = l.info->labels[li];
            bool labelBad = false;
            for (int t = 0; t < trials; ++t)
            {
                std::memcpy(memA->ramData(), pristine.data(), pristine.size());
                std::memcpy(memB->ramData(), pristine.data(), pristine.size());
                IopCpuState start{};
                for (int r = 1; r < 32; ++r)
                    start.gpr[r] = randomReg();
                start.gpr[29] = (0x1C0000u + rng() % 0x10000u) & ~7u;
                start.gpr[31] = kSentinel;
                start.hi = rng();
                start.lo = rng();
                start.pc = l.base + offset;

                // Interpreted.
                IopCpuState a = start;
                bool exception = false;
                int steps = 0;
                while (steps < 100000)
                {
                    ++steps;
                    (void)core.executeInstruction(a);
                    if (a.exception)
                    {
                        exception = true;
                        break;
                    }
                    if (a.branchPending)
                        continue;
                    const uint32_t pc = a.pc;
                    if (pc == kSentinel || labels.count(pc) || pc - l.base >= l.info->textSize || isStub(*memA, pc))
                        break;
                }
                if (a.pendingLoad && a.pendingLoadReg)
                    a.gpr[a.pendingLoadReg] = a.pendingLoadValue;
                a.pendingLoad = false;

                // Native: with one instruction of slice left, the first block runs and the next
                // label preempts.
                IopCpuState b = start;
                native::Ctx c;
                c.cpu = &b;
                c.base = l.base;
                c.textSize = l.info->textSize;
                c.ram = memB->ramData();
                c.rt = &host;
                c.left = 1;
                host.stop = Stop::None;
                host.io = false;
                l.info->entry(&c, offset, kSentinel);
                if (!c.unwinding)
                    b.pc = kSentinel;

                if (exception || host.io || host.stop == Stop::BadJumpInside)
                {
                    ++skip;
                    continue;
                }
                ++run;
                std::string diff;
                char buf[160];
                if (a.pc != b.pc)
                {
                    std::snprintf(buf, sizeof buf, " pc %08x/%08x", a.pc, b.pc);
                    diff += buf;
                }
                for (int r = 1; r < 32; ++r)
                    if (a.gpr[r] != b.gpr[r])
                    {
                        std::snprintf(buf, sizeof buf, " r%d %08x/%08x", r, a.gpr[r], b.gpr[r]);
                        diff += buf;
                    }
                if (a.hi != b.hi || a.lo != b.lo)
                {
                    std::snprintf(buf, sizeof buf, " hi/lo %08x:%08x/%08x:%08x", a.hi, a.lo, b.hi, b.lo);
                    diff += buf;
                }
                if (host.stop == Stop::Illegal)
                    diff += " native-illegal";
                // Instructions charged by the native block (its label took 1 - left) against the
                // interpreter's steps: IOP timing must match.
                if (1 - c.left != steps)
                {
                    std::snprintf(buf, sizeof buf, " cycles %d/%d", steps, 1 - c.left);
                    diff += buf;
                }
                const uint8_t *ra = memA->ramData();
                const uint8_t *rb = memB->ramData();
                if (std::memcmp(ra, rb, IopMemory::RamSize) != 0)
                {
                    uint32_t first = 0;
                    while (ra[first] == rb[first])
                        ++first;
                    uint32_t n = 0;
                    for (uint32_t p = first; p < IopMemory::RamSize; ++p)
                        n += ra[p] != rb[p];
                    std::snprintf(buf, sizeof buf, " ram@%x(%u bytes) %02x/%02x", first, n, ra[first], rb[first]);
                    diff += buf;
                }
                if (diff.empty())
                    continue;
                ++bad;
                labelBad = true;
                if (reported < maxReport)
                {
                    ++reported;
                    std::printf("MISMATCH %s off=0x%x trial=%d stop=%d interp/native:%s\n", l.info->name, offset, t,
                                static_cast<int>(host.stop), diff.c_str());
                    std::printf("   start:");
                    for (int r = 1; r < 32; ++r)
                        std::printf(" r%d=%08x", r, start.gpr[r]);
                    std::printf(" hi=%08x lo=%08x\n", start.hi, start.lo);
                }
            }
            if (labelBad)
                badLabels.push_back(offset);
        }
        std::printf("%s: %llu trials compared, %llu skipped, %llu mismatched in %zu labels\n", l.info->name,
                    static_cast<unsigned long long>(run), static_cast<unsigned long long>(skip),
                    static_cast<unsigned long long>(bad), badLabels.size());
        if (!badLabels.empty())
        {
            std::printf("   labels:");
            for (size_t i = 0; i < badLabels.size() && i < 200; ++i)
                std::printf(" %x", badLabels[i]);
            std::printf("\n");
        }
        totalRun += run;
        totalSkip += skip;
        totalBad += bad;
    }
    std::printf("total: %llu compared, %llu skipped, %llu mismatched\n", static_cast<unsigned long long>(totalRun),
                static_cast<unsigned long long>(totalSkip), static_cast<unsigned long long>(totalBad));
    return totalBad ? 1 : 0;
}
