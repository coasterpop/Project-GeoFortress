// sfexa diagnostic (PS2X_EE_SAMPLER=1): samples the EE host thread's call stack every 0.5 ms (suspend, read the
// context, unwind, resume) into a ring; sfexa_60fps.cpp's [60fps:cross] asks for the samples of a frame that crossed
// a VBlank and they are printed symbolized ([ee:sampler]): where the EE thread was while the frame ran late (guest
// code, host code, or blocked in a wait).
#if defined(_WIN32)
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <dbghelp.h>
#undef near
#undef far

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <map>
#include <mutex>
#include <string>
#include <unordered_map>
#include <vector>
#include <thread>

namespace
{
    struct Sample
    {
        int64_t ns = 0;
        uint32_t n = 0;
        uint64_t pc[8] = {};
    };
    constexpr uint32_t kRing = 2048;
    std::mutex g_mutex;
    Sample g_ring[kRing];
    uint32_t g_pos = 0;
    HANDLE g_ee = nullptr;
    std::atomic<bool> g_ready{false};
    std::atomic<int64_t> g_reqFrom{0}, g_reqTo{0};
    int g_mode = 0; // 1 = late-frame dumps, 2 = also a function profile every 20 s
    void profile(const Sample &s);
    void profileReport();
    void dump(int64_t fromNs, int64_t toNs);

    using SymInitializeFn = BOOL(WINAPI *)(HANDLE, PCSTR, BOOL);
    using SymSetOptionsFn = DWORD(WINAPI *)(DWORD);
    using SymFromAddrFn = BOOL(WINAPI *)(HANDLE, DWORD64, PDWORD64, PSYMBOL_INFO);
    SymFromAddrFn g_symFromAddr = nullptr;

    int64_t nowNs()
    {
        return std::chrono::duration_cast<std::chrono::nanoseconds>(std::chrono::steady_clock::now().time_since_epoch()).count();
    }

    void capture(Sample &s)
    {
        CONTEXT ctx{};
        ctx.ContextFlags = CONTEXT_FULL;
        s.n = 0;
        if (SuspendThread(g_ee) == DWORD(-1))
            return;
        if (GetThreadContext(g_ee, &ctx))
        {
            for (uint32_t i = 0; i < 8u && ctx.Rip; ++i)
            {
                s.pc[s.n++] = ctx.Rip;
                DWORD64 base = 0;
                PRUNTIME_FUNCTION fe = RtlLookupFunctionEntry(ctx.Rip, &base, nullptr);
                if (!fe)
                {
                    ctx.Rip = *reinterpret_cast<const DWORD64 *>(ctx.Rsp);
                    ctx.Rsp += 8;
                }
                else
                {
                    void *handlerData = nullptr;
                    DWORD64 establisher = 0;
                    RtlVirtualUnwind(UNW_FLAG_NHANDLER, base, ctx.Rip, fe, &ctx, &handlerData, &establisher, nullptr);
                }
            }
        }
        ResumeThread(g_ee);
    }

    void name(uint64_t pc, char *out, size_t size)
    {
        alignas(SYMBOL_INFO) char buffer[sizeof(SYMBOL_INFO) + 256];
        auto *sym = reinterpret_cast<PSYMBOL_INFO>(buffer);
        std::memset(buffer, 0, sizeof(buffer));
        sym->SizeOfStruct = sizeof(SYMBOL_INFO);
        sym->MaxNameLen = 255;
        DWORD64 off = 0;
        if (g_symFromAddr && g_symFromAddr(GetCurrentProcess(), pc, &off, sym))
            std::snprintf(out, size, "%s+%llx", sym->Name, (unsigned long long)off);
        else
            std::snprintf(out, size, "%llx", (unsigned long long)pc);
    }
}

// Called on the EE thread (its first frame wait).
void sfexaEeSamplerStart();
void sfexaEeSamplerStart()
{
    static bool started = false;
    if (started)
        return;
    started = true;
    const char *e = std::getenv("PS2X_EE_SAMPLER");
    if (!e || (*e != '1' && *e != '2'))
        return;
    g_mode = *e - '0';
    if (!DuplicateHandle(GetCurrentProcess(), GetCurrentThread(), GetCurrentProcess(), &g_ee,
                         THREAD_SUSPEND_RESUME | THREAD_GET_CONTEXT | THREAD_QUERY_INFORMATION, FALSE, 0))
        return;
    std::thread([] {
        if (HMODULE dbg = LoadLibraryA("dbghelp.dll"))
        {
            auto symSetOptions = reinterpret_cast<SymSetOptionsFn>(GetProcAddress(dbg, "SymSetOptions"));
            auto symInitialize = reinterpret_cast<SymInitializeFn>(GetProcAddress(dbg, "SymInitialize"));
            g_symFromAddr = reinterpret_cast<SymFromAddrFn>(GetProcAddress(dbg, "SymFromAddr"));
            if (symSetOptions)
                symSetOptions(SYMOPT_UNDNAME | SYMOPT_DEFERRED_LOADS);
            if (!symInitialize || !symInitialize(GetCurrentProcess(), nullptr, TRUE))
                g_symFromAddr = nullptr;
        }
        {
            char warm[160];
            name(reinterpret_cast<uint64_t>(&sfexaEeSamplerStart), warm, sizeof(warm));
        }
        g_ready = true;
        std::fprintf(stderr, "[ee:sampler] on (symbols %d)\n", g_symFromAddr ? 1 : 0);
        HANDLE timer = CreateWaitableTimerExW(nullptr, nullptr, 0x00000002 /* CREATE_WAITABLE_TIMER_HIGH_RESOLUTION */,
                                              TIMER_ALL_ACCESS);
        for (;;)
        {
            Sample s;
            s.ns = nowNs();
            {
                std::lock_guard<std::mutex> lock(g_mutex);
                capture(s);
                g_ring[g_pos++ % kRing] = s;
            }
            if (g_mode == 2)
            {
                profile(s);
                static int64_t lastReport = s.ns;
                if (s.ns - lastReport >= 20000000000ll)
                {
                    profileReport();
                    lastReport = s.ns;
                }
            }
            if (const int64_t to = g_reqTo.exchange(0))
                dump(g_reqFrom.load(), to);
            const int64_t next = s.ns + 500000;
            const int64_t left = next - nowNs();
            if (left > 0 && timer)
            {
                LARGE_INTEGER due;
                due.QuadPart = -(left / 100);
                SetWaitableTimer(timer, &due, 0, nullptr, nullptr, FALSE);
                WaitForSingleObject(timer, INFINITE);
            }
            else if (left > 0)
                Sleep(1);
        }
    }).detach();
}

// Asks the sampler thread to print the samples between two frame ends (steady_clock ns); printing and symbol
// lookups stay off the EE thread.
void sfexaEeSamplerDump(int64_t fromNs, int64_t toNs)
{
    static uint32_t dumps = 0;
    if (!g_ready || dumps >= 30u || g_reqTo.load() != 0)
        return;
    ++dumps;
    g_reqFrom = fromNs;
    g_reqTo = toNs;
}

namespace
{
// The requested samples grouped by their three innermost frames.
void dump(int64_t fromNs, int64_t toNs)
{
    static Sample copy[kRing];
    uint32_t count = 0;
    {
        std::lock_guard<std::mutex> lock(g_mutex);
        const uint32_t n = std::min(g_pos, kRing);
        for (uint32_t k = n; k > 0u; --k)
        {
            const Sample &s = g_ring[(g_pos - k) % kRing];
            if (s.ns > fromNs && s.ns <= toNs)
                copy[count++] = s;
        }
    }
    std::fprintf(stderr, "[ee:sampler] frame %.2f ms, %u samples\n", double(toNs - fromNs) / 1e6, count);
    uint32_t lines = 0;
    for (uint32_t i = 0; i < count && lines < 40u;)
    {
        uint32_t j = i + 1;
        while (j < count && copy[j].n >= 3u && copy[i].n >= 3u && std::memcmp(copy[j].pc, copy[i].pc, 3 * sizeof(uint64_t)) == 0)
            ++j;
        char line[1024];
        int at = std::snprintf(line, sizeof(line), "[ee:sampler]   +%.1f ms x%u:", double(copy[i].ns - fromNs) / 1e6, j - i);
        for (uint32_t f = 0; f < copy[i].n && f < 6u && at > 0 && size_t(at) < sizeof(line) - 160; ++f)
        {
            char sym[160];
            name(copy[i].pc[f], sym, sizeof(sym));
            at += std::snprintf(line + at, sizeof(line) - size_t(at), " %s%s", f ? "<- " : "", sym);
        }
        std::fprintf(stderr, "%s\n", line);
        ++lines;
        i = j;
    }
}
}

namespace
{
    // Function names without offsets, cached per pc.
    std::unordered_map<uint64_t, std::string> g_names;
    std::unordered_map<std::string, uint32_t> g_self, g_incl, g_chain;
    uint32_t g_profiled = 0;

    const std::string &funcName(uint64_t pc)
    {
        auto it = g_names.find(pc);
        if (it != g_names.end())
            return it->second;
        char sym[160];
        name(pc, sym, sizeof(sym));
        std::string n(sym);
        const size_t plus = n.rfind('+');
        if (plus != std::string::npos && plus > 0)
            n.resize(plus);
        return g_names.emplace(pc, std::move(n)).first->second;
    }

    void profile(const Sample &s)
    {
        if (s.n == 0)
            return;
        ++g_profiled;
        ++g_self[funcName(s.pc[0])];
        if (s.n >= 3u && funcName(s.pc[0]) != "ZwWaitForAlertByThreadId")
            ++g_chain[funcName(s.pc[0]) + " <- " + funcName(s.pc[1]) + " <- " + funcName(s.pc[2])];
        const std::string *seen[8] = {};
        for (uint32_t i = 0; i < s.n; ++i)
        {
            const std::string &n = funcName(s.pc[i]);
            bool dup = false;
            for (uint32_t k = 0; k < i; ++k)
                dup = dup || *seen[k] == n;
            seen[i] = &n;
            if (!dup)
                ++g_incl[n];
        }
    }

    void top(const char *what, std::unordered_map<std::string, uint32_t> &m)
    {
        std::vector<std::pair<uint32_t, const std::string *>> v;
        for (auto &kv : m)
            v.emplace_back(kv.second, &kv.first);
        std::sort(v.begin(), v.end(), [](const auto &a, const auto &b) { return a.first > b.first; });
        for (size_t i = 0; i < v.size() && (i < 35u || (i < 250u && v[i].first * 1000u >= std::max(1u, g_profiled))); ++i)
            std::fprintf(stderr, "[ee:profile] %s %5.1f%% %s\n", what, 100.0 * v[i].first / std::max(1u, g_profiled), v[i].second->c_str());
        m.clear();
    }

    void profileReport()
    {
        std::fprintf(stderr, "[ee:profile] 20 s: %u samples of the EE thread (self = innermost frame, incl = anywhere in the 8 innermost)\n", g_profiled);
        top("self", g_self);
        top("incl", g_incl);
        top("chain", g_chain);
        g_profiled = 0;
    }
}
#else
#include <cstdint>
void sfexaEeSamplerStart() {}
void sfexaEeSamplerDump(int64_t, int64_t) {}
#endif
