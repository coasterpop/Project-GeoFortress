// SLUS_215.67: 60 fps gameplay (PS2X_60FPS=1, off by default).
// The main loop (0x1A23F0) waits until the VBlank counter (gp-0x6DF8, VSync callback 0x1A1DE0) reaches the
// frame interval at gp-0x7FEC. The game sets the interval through 0x1A2660 (1 in menus, 2 in the field and
// battles) and its timers / movement read it back through 0x1A2650 as the frame's time step, so an
// interval of 1 runs the same game at 60 updates per second.
// Most field / battle logic counts updates instead (timers, AI, animation frames), so in 60 fps mode:
//  - the interval the game asked for is kept (s_requested); an update that closes one requested interval is a
//    "tick" (every 2nd update in the field), the game's original update rate;
//  - frame-counting functions are gated: they run on ticks only, and read the requested interval as their
//    time step, so they behave exactly as at 30 fps;
//  - animation playback (frame += speed) and motion blending advance by speed * step / requested, so motions
//    keep their speed and end on the same time while drawn at 60 fps.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include "runtime/sfexa_hitch.h"
#include "runtime/ps2_game_mode.h"
#include "runtime/ps2_host_menu.h"
#include "sfexa_rate_trap.h"
#include "sfexa_sub_tick_draws.h"
#include "sfexa_region.h"
#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <array>
#include <cstdlib>
#include <cstring>
#include <map>
#include <string>
#include <thread>
#include <tuple>
#include <unordered_map>
#include <utility>

extern std::atomic<uint32_t> g_sfexaViSeq;      // ps2_runtime.cpp: VBlankStart posts so far
extern std::atomic<int64_t> g_sfexaViPostNs;    // ps2_runtime.cpp: time of the last post
extern std::atomic<int64_t> g_sfexaLatchDoneNs; // ps2_runtime.cpp: time the last presentation latch finished
extern std::atomic<uint64_t> g_sfexaEeWaitGsFullUs, g_sfexaEeWaitGsIdleUs, g_sfexaEeWaitIdleUs; // ps2_runtime.cpp
extern std::atomic<uint64_t> g_sfexaEngineBuildUs, g_sfexaEngineSubmitUs; // sfexa_native_list.cpp
void sfexaEeSamplerStart();                                  // sfexa_ee_sampler.cpp
void sfexaEeSamplerDump(int64_t fromNs, int64_t toNs);
extern std::atomic<uint64_t> g_sfexaEePacingUs; // EeScheduler.cpp
#if defined(_WIN32)
extern "C" __declspec(dllimport) void *__stdcall GetCurrentThread(void);
extern "C" __declspec(dllimport) int __stdcall QueryThreadCycleTime(void *thread, unsigned long long *cycles);
#endif
#include <unordered_set>
#include <vector>

#if defined(_WIN32)
// Debug (fault report below): an import slot, not a declaration, so a unity batch with windows.h does not clash.
extern "C" void *__imp_AddVectoredExceptionHandler;
extern "C" char __ImageBase;
#endif
extern "C" volatile int g_sfexaShotBurst = 0;

void sfexaFrameEndNative(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime); // sfexa_host_timers.cpp

namespace
{
    bool s_enabled = false;
    uint32_t s_requested = 1; // interval the game asked for (0x1A2660)
    uint32_t s_update = 0;    // updates since the interval was set
    bool s_tick = true;       // this update closes a requested interval
    int s_gatedDepth = 0;     // > 0 inside a gated (frame-counting) function

    // The host settings menu switches 60 fps while the game runs (ps2_host_menu::want60fps). Every hook is installed
    // at start and recorded here; switch60 (end of a game frame) puts either the hooks or the functions they
    // replaced into the function table, so with 60 fps off the game runs its own code as without this file.
    struct Hook
    {
        uint32_t address;
        PS2Runtime::RecompiledFunction original, hook;
    };
    std::vector<Hook> s_hooks;
    void install(PS2Runtime &runtime, uint32_t address, PS2Runtime::RecompiledFunction hook)
    {
        const PS2Runtime::RecompiledFunction original = runtime.hasFunction(address) ? runtime.lookupFunction(address) : nullptr;
        if (!runtime.registerFunction(address, hook))
            return;
        if (original)
            s_hooks.push_back({address, original, hook});
        else
            std::fprintf(stderr, "[sfexa] 60 fps: 0x%x has no function of its own, its hook stays installed%c", address, 10);
    }
    // Installs the hooks (on) or the functions they replaced (off). A slot that holds neither (an override
    // registered over it later) is left alone and counted.
    void setHooks(PS2Runtime &runtime, bool on)
    {
        uint32_t skipped = 0;
        auto put = [&](const Hook &h, PS2Runtime::RecompiledFunction from, PS2Runtime::RecompiledFunction to) {
            if (runtime.hasFunction(h.address) && runtime.lookupFunction(h.address) == from)
                runtime.registerFunction(h.address, to);
            else
                ++skipped;
        };
        if (on)
            for (const Hook &h : s_hooks)
                put(h, h.original, h.hook);
        else
            for (auto it = s_hooks.rbegin(); it != s_hooks.rend(); ++it)
                put(*it, it->hook, it->original);
        if (skipped)
            std::fprintf(stderr, "[sfexa] 60 fps: %u hooked functions were replaced by another override, left as they are%c", skipped, 10);
    }

    uint32_t actualInterval(uint8_t *rdram, R5900Context *ctx)
    {
        return FAST_READ32(ADD32(GPR_U32(ctx, 28), 0xFFFF8014u));
    }

    // Time step the running code should see: the requested interval inside gated code, else the real one.
    uint32_t effectiveStep(uint8_t *rdram, R5900Context *ctx)
    {
        return s_gatedDepth > 0 ? s_requested : actualInterval(rdram, ctx);
    }

    float readFloat(uint8_t *rdram, uint32_t address)
    {
        const uint32_t bits = FAST_READ32(address);
        float value;
        std::memcpy(&value, &bits, sizeof(value));
        return value;
    }

    void writeFloat(uint8_t *rdram, uint32_t address, float value)
    {
        uint32_t bits;
        std::memcpy(&bits, &value, sizeof(bits));
        FAST_WRITE32(address, bits);
    }

    // 0x1A2660 SetFrameInterval(a0): sw a0, -0x7FEC(gp); clamped to 1, the request is kept.
    void setFrameInterval60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t interval = GPR_U32(ctx, 4) ? GPR_U32(ctx, 4) : 1u;
        if (interval != s_requested)
        {
            // sfexa debug: every interval change and its caller ("[60fps:interval").
            std::fprintf(stderr, "[60fps:interval] %u -> %u from 0x%x\n", s_requested, interval, GPR_U32(ctx, 31));
            s_update = 0;
        }
        s_requested = interval;
        // A new interval starts on a tick. frameEnd (0x1A2360) recomputes s_tick, but some menus (opened inside
        // the teleport orb) run without it; a stale non-tick from interval 2 then froze all gated logic.
        s_tick = s_requested <= 1u || (s_update % s_requested) == 0u;
        WRITE32(ADD32(GPR_U32(ctx, 28), 0xFFFF8014u), 1u);
        ctx->pc = GPR_U32(ctx, 31);
    }

    // 0x1A2650 GetFrameStep(): lw v0, -0x7FEC(gp).
    void getFrameStep60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        SET_GPR_U32(ctx, 2, effectiveStep(rdram, ctx));
        ctx->pc = GPR_U32(ctx, 31);
    }

    // 0x1A23A0 WaitVBlank(): the ADX hook (gp-0x6DEC, ADXM_WaitVsync) or sceGsSyncV. The frame wait 0x1A23F0
    // calls it once unconditionally (return address 0x1A2408), then while the VBlank counter gp-0x6DF8 is below
    // the interval, then swaps buffers. At interval 1 a frame that ran past a VBlank therefore waited for one
    // more and took two (60 fps fell to 30-48 where the EE needs ~17 ms per frame). A late frame swaps at
    // once instead: the counter already reached the interval, as after the wait. Off by default
    // (PS2X_60FPS_LATE_SWAP=1): a swap between VBlanks shows as an occasional flicker.
    PS2Runtime::RecompiledFunction s_waitVBlank = nullptr;
    bool s_lateSwap = false;
    uint32_t s_lateSwaps = 0;
    // Debug for "[60fps:frames]": VBlank waits (ADXM_WaitVsync 0x13B7C8, sceGsSyncV 0x101548) per return address.
    PS2Runtime::RecompiledFunction s_adxWaitVsync = nullptr, s_gsSyncV = nullptr;
    std::vector<std::pair<uint32_t, uint32_t>> s_vsyncWaiters;
    void countVsyncWaiter(uint32_t tag, uint32_t ra)
    {
        const uint32_t key = tag | (ra & 0x0FFFFFFFu);
        for (auto &w : s_vsyncWaiters)
            if (w.first == key)
            {
                ++w.second;
                return;
            }
        if (s_vsyncWaiters.size() < 32u)
            s_vsyncWaiters.emplace_back(key, 1u);
    }
    void adxWaitVsync60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        countVsyncWaiter(0x10000000u, GPR_U32(ctx, 31));
        s_adxWaitVsync(rdram, ctx, runtime);
    }
    void gsSyncV60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        countVsyncWaiter(0x20000000u, GPR_U32(ctx, 31));
        s_gsSyncV(rdram, ctx, runtime);
    }

    void waitVBlank60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t gp = GPR_U32(ctx, 28);
        const bool frameWait = GPR_U32(ctx, 31) == 0x1A2408u;
        const int32_t vblanks = static_cast<int32_t>(FAST_READ32(ADD32(gp, 0xFFFF9208u)));
        if (frameWait)
        {
            sfexaEeSamplerStart();
            sfexa_hitch::g_frames.fetch_add(1u, std::memory_order_relaxed);
            sfexa_hitch::g_tickState.store((s_update << 1) | (s_tick ? 1u : 0u), std::memory_order_relaxed);
            // "[60fps:cross]": a frame that reaches its wait after the next VBlank was posted (or two frames in one
            // VBlank) puts up the old picture at that VBlank's latch and the new one a VBlank later: a repeat and a
            // skip in the picture although every host present is on time. Logged with the frame's wall time, the
            // EE thread's own CPU cycles over it (work vs. waiting/preempted) and its logic tick.
            {
                static uint32_t prevSeq = 0u;
                static int64_t prevEndNs = 0;
                static unsigned long long prevCyc = 0ull;
                static uint64_t prevWait[6] = {};
                const uint64_t wait[6] = {g_sfexaEePacingUs.load(std::memory_order_relaxed),g_sfexaEeWaitGsFullUs.load(std::memory_order_relaxed),
                                          g_sfexaEeWaitGsIdleUs.load(std::memory_order_relaxed),
                                          g_sfexaEeWaitIdleUs.load(std::memory_order_relaxed),
                                          g_sfexaEngineBuildUs.load(std::memory_order_relaxed),
                                          g_sfexaEngineSubmitUs.load(std::memory_order_relaxed)};
                static double cycPerMsAvg = 0.0;
                static uint32_t crossLogged = 0u, cross0 = 0u, cross2 = 0u, crossFrames = 0u;
                static uint32_t normFrames = 0u;
                static double normWall = 0.0, normCyc = 0.0, normIdle = 0.0, normBuild = 0.0;
                static auto crossReport = std::chrono::steady_clock::now();
                const auto nowTp = std::chrono::steady_clock::now();
                const int64_t endNs = std::chrono::duration_cast<std::chrono::nanoseconds>(nowTp.time_since_epoch()).count();
                unsigned long long cyc = 0ull;
#if defined(_WIN32)
                QueryThreadCycleTime(GetCurrentThread(), &cyc);
#endif
                const uint32_t seq = g_sfexaViSeq.load(std::memory_order_acquire);
                const int64_t viNs = g_sfexaViPostNs.load(std::memory_order_acquire);
                const int64_t latchNs = g_sfexaLatchDoneNs.load(std::memory_order_acquire);
                if (prevEndNs != 0)
                {
                    const uint32_t dSeq = seq - prevSeq;
                    const double wallMs = double(endNs - prevEndNs) / 1e6;
                    const double cycM = double(cyc - prevCyc) / 1e6;
                    ++crossFrames;
                    if (dSeq == 1u)
                    {
                        cycPerMsAvg = cycPerMsAvg == 0.0 ? cycM : cycPerMsAvg * 0.99 + 0.01 * cycM;
                        ++normFrames;
                        normWall += wallMs, normCyc += cycM, normIdle += double(wait[3] - prevWait[3]) / 1000.0,
                            normBuild += double(wait[4] - prevWait[4]) / 1000.0;
                    }
                    static const bool kDiag60 = [] {
                        const char *v = std::getenv("PS2X_DIAG_LOG");
                        return v && v[0] && v[0] != '0';
                    }();
                    if (dSeq != 1u)
                    {
                        ++(dSeq == 0u ? cross0 : cross2);
                        if (kDiag60)
                        {
                            if (dSeq >= 2u)
                                sfexaEeSamplerDump(prevEndNs, endNs);
                            if (crossLogged++ < 400u)
                                std::fprintf(stderr, "[60fps:cross] frame %u vblanks %u wall %.2f ms, EE thread %.1f Mcyc (%.1f on a normal frame), end %.2f ms after the last VBlank post, latch %.2f ms after it, tick %d update %u counter %d; waits: pacing %.2f ms, GS queue full %.2f ms, GS idle %.2f ms, no guest event %.2f ms; engine build %.2f ms (renderer queue %.2f ms)%c",
                                             sfexa_hitch::g_frames.load(std::memory_order_relaxed), dSeq, wallMs,
                                             cycM, cycPerMsAvg, double(endNs - viNs) / 1e6,
                                             double(latchNs - viNs) / 1e6, s_tick ? 1 : 0, s_update, vblanks, double(wait[0] - prevWait[0]) / 1000.0,
                                             double(wait[1] - prevWait[1]) / 1000.0, double(wait[2] - prevWait[2]) / 1000.0,
                                             double(wait[3] - prevWait[3]) / 1000.0, double(wait[4] - prevWait[4]) / 1000.0,
                                             double(wait[5] - prevWait[5]) / 1000.0, 10);
                        }
                    }
                }
                prevSeq = seq;
                prevEndNs = endNs;
                prevCyc = cyc;
                std::memcpy(prevWait, wait, sizeof(wait));
                if (nowTp - crossReport >= std::chrono::seconds(5))
                {
                    static const bool kDiag60 = [] {
                        const char *v = std::getenv("PS2X_DIAG_LOG");
                        return v && v[0] && v[0] != '0';
                    }();
                    if (kDiag60)
                    {
                        const double nf = std::max(1.0, double(normFrames));
                        std::fprintf(stderr, "[60fps:cross] 5 s: %u frames, %u ended in the same VBlank as the previous, %u crossed one; "
                                             "normal frames: wall %.2f ms, EE thread %.1f Mcyc, no guest event %.2f ms, engine build %.2f ms%c",
                                     crossFrames, cross0, cross2, normWall / nf, normCyc / nf, normIdle / nf, normBuild / nf, 10);
                    }
                    normFrames = 0u, normWall = normCyc = normIdle = normBuild = 0.0;
                    crossReport = nowTp;
                    crossFrames = cross0 = cross2 = 0u;
                }
            }
            // "[60fps:frames]" every 600 frames: VBlanks already counted when the frame reached its wait
            // (0 = on time) and the time between frame ends.
            static auto last = std::chrono::steady_clock::now();
            static uint32_t frames = 0, late[4] = {}, tickFrames = 0, tickLate = 0, restLate = 0;
            static double sumMs = 0.0, maxMs = 0.0;
            const auto now = std::chrono::steady_clock::now();
            const double ms = std::chrono::duration<double, std::milli>(now - last).count();
            last = now;
            sumMs += ms;
            maxMs = ms > maxMs ? ms : maxMs;
            ++late[vblanks < 0 ? 0 : vblanks > 3 ? 3 : vblanks];
            // Late frames split by whether this update ran the game-rate logic tick (s_tick).
            tickFrames += s_tick ? 1u : 0u;
            if (vblanks > 0)
                ++(s_tick ? tickLate : restLate);
            if (++frames == 600u)
            {
                static const bool kDiag60 = [] {
                    const char *v = std::getenv("PS2X_DIAG_LOG");
                    return v && v[0] && v[0] != '0';
                }();
                if (kDiag60)
                {
                    std::fprintf(stderr, "[60fps:frames] vblanks at wait 0:%u 1:%u 2:%u 3+:%u, frame %.1f ms avg %.1f max, %u late swaps; late %u of %u tick frames, %u of %u others\n",
                                 late[0], late[1], late[2], late[3], sumMs / frames, maxMs, s_lateSwaps,
                                 tickLate, tickFrames, restLate, frames - tickFrames);
                    std::string waiters = "[60fps:vsync-waits]";
                    for (const auto &w : s_vsyncWaiters)
                    {
                        char item[48];
                        std::snprintf(item, sizeof(item), " %s/%x=%u", (w.first >> 28) == 1u ? "adx" : "syncv",
                                      w.first & 0x0FFFFFFFu, w.second);
                        waiters += item;
                    }
                    std::fprintf(stderr, "%s\n", waiters.c_str());
                }
                tickFrames = tickLate = restLate = 0;
                s_vsyncWaiters.clear();
                frames = 0;
                late[0] = late[1] = late[2] = late[3] = 0;
                sumMs = maxMs = 0.0;
            }
        }
        if (s_lateSwap && frameWait && vblanks >= static_cast<int32_t>(FAST_READ32(ADD32(gp, 0xFFFF8014u))))
        {
            ++s_lateSwaps;
            ctx->pc = GPR_U32(ctx, 31);
            return;
        }
        s_waitVBlank(rdram, ctx, runtime);
    }

    // Wrapped guest calls. A recompiled function does not always return to its host caller: a due EE scheduler
    // checkpoint or a jump into another function unwinds the host stack and the guest resumes later from
    // ctx->pc. So a wrapper never undoes its changes after the host call; it points the guest return
    // address at a pad (kReturnPad, a nop between two functions) and the pad undoes them when the guest
    // really returns, then continues at the saved return address.
    constexpr uint32_t kReturnPad = 0x1B6D38u;

    enum class Fix : uint8_t
    {
        Gate,      // gated function: leaves the gated depth
        Restore,   // puts a word back (scaled speed / rate)
        Physics,   // character physics at half step
        StepCount, // step counter / limit pair between ticks
        Fade,      // fade / caption manager 0x1DFB90
        Skipped,   // draw replayed in place of a skipped gated function: its result stays 0
        Held,      // down counters of a function, kept between ticks
        DoubleResult, // limit in game ticks for a counter that advances per update
        HalfMove,  // position change of a mover that walks a tick's distance on every update
        OrbAngles, // four procedural glow angles, restored after drawing
    };

    struct Frame
    {
        uint32_t ra;
        Fix fix;
        bool tick;
        uint32_t addr[2];
        uint32_t bits[2];
        float value[6];
        uint32_t extra[4];
    };

    std::vector<Frame> s_frames;

    // Pad state: handle at 0x4819B0, block 0x493700 + slot * 0x180, +0x13C pressed this update (edges), +0x140 held,
    // +0x144 pressed or auto-repeating (edges, list cursors read this one). An edge lives one update, so gated code
    // would miss every press landing between ticks: it collects here and gated code sees it, on the next tick only.
    uint32_t s_padEdges = 0u;
    uint32_t s_padRepeats = 0u;

    uint32_t padPressedAddress(uint8_t *rdram)
    {
        const uint32_t handle = FAST_READ32(sfexa_region::addr(0x4819B0u));
        if (handle == 0xFFFFFFFFu)
            return 0u;
        return sfexa_region::addr(0x493700u) + ((handle >> 8) & 0xFFu) * 0x180u + 0x13Cu;
    }

    void undoFrame(uint8_t *rdram, const Frame &f)
    {
        switch (f.fix)
        {
        case Fix::Gate:
            --s_gatedDepth;
            // addr[0] = pad edges word (0 = untouched); bits: its value, value with the collected edges.
            if (f.addr[0] && FAST_READ32(f.addr[0]) == f.bits[1])
                FAST_WRITE32(f.addr[0], f.bits[0]);
            // addr[1] = pad repeat word; extra: the same pair.
            if (f.addr[1] && FAST_READ32(f.addr[1]) == f.extra[1])
                FAST_WRITE32(f.addr[1], f.extra[0]);
            break;
        case Fix::Restore:
            FAST_WRITE32(f.addr[0], f.bits[0]);
            break;
        case Fix::OrbAngles:
            FAST_WRITE32(f.addr[0], f.bits[0]);
            FAST_WRITE32(f.addr[0] + 4u, f.bits[1]);
            break;
        case Fix::Physics:
        {
            // value: gravity, damping, vy, speed, vyIn, speedIn; addr[0] = block P; bits = gravity, damping.
            const uint32_t p = f.addr[0];
            if (FAST_READ32(p + 0x18u) == 0u)
                FAST_WRITE32(p + 0x18u, f.bits[0]);
            if (readFloat(rdram, p + 0x1Cu) == 1.0f)
                FAST_WRITE32(p + 0x1Cu, f.bits[1]);
            // Untouched by collision: back to the per-tick velocity, advanced on the tick update.
            if (readFloat(rdram, p + 0x34u) == f.value[4])
                writeFloat(rdram, p + 0x34u, f.tick ? (f.value[2] - f.value[0]) * f.value[1] : f.value[2]);
            const float speedOut = readFloat(rdram, p + 0x14u);
            if (speedOut == f.value[5])
                writeFloat(rdram, p + 0x14u, f.value[3]);
            else if (f.value[5] != 0.0f && speedOut == f.value[5] * 0.93f)
                writeFloat(rdram, p + 0x14u, f.tick ? f.value[3] * 0.93f : f.value[3]);
            // Timers count ticks: +0xC, +0x10 down, +0x20 (time in the air) up.
            if (!f.tick)
            {
                if (FAST_READ32(p + 0xCu) == f.extra[0] - 1u)
                    FAST_WRITE32(p + 0xCu, f.extra[0]);
                if (FAST_READ32(p + 0x10u) == f.extra[1] - 1u)
                    FAST_WRITE32(p + 0x10u, f.extra[1]);
                if (FAST_READ32(p + 0x20u) == f.extra[2] + 1u)
                    FAST_WRITE32(p + 0x20u, f.extra[2]);
            }
            break;
        }
        case Fix::Held:
            // addr: down counters (0 = none); extra: size in bytes; bits: their values before the call.
            for (int i = 0; i < 2; ++i)
            {
                if (!f.addr[i])
                    continue;
                if (f.extra[i] == 2u)
                {
                    if (FAST_READ16(f.addr[i]) == static_cast<uint16_t>(f.bits[i] - 1u))
                        FAST_WRITE16(f.addr[i], static_cast<uint16_t>(f.bits[i]));
                }
                else if (FAST_READ32(f.addr[i]) == f.bits[i] - 1u)
                    FAST_WRITE32(f.addr[i], f.bits[i]);
            }
            break;
        case Fix::DoubleResult:
            break;
        case Fix::HalfMove:
        {
            // addr[0] = position; value: x, y, z before the call. A jump is left alone.
            constexpr float kMoveJump = 200.0f;
            const float dx = readFloat(rdram, f.addr[0]) - f.value[0];
            const float dz = readFloat(rdram, f.addr[0] + 8u) - f.value[2];
            if (dx * dx + dz * dz < kMoveJump * kMoveJump)
                for (uint32_t i = 0u; i < 3u; ++i)
                {
                    const uint32_t address = f.addr[0] + i * 4u;
                    writeFloat(rdram, address, (readFloat(rdram, address) + f.value[i]) * 0.5f);
                }
            break;
        }
        case Fix::Fade:
        {
            // addr[0] = manager; bits[0] = rate; extra: step counter, its limit, level counter (between ticks).
            const uint32_t m = f.addr[0];
            FAST_WRITE32(m + 0x20u, f.bits[0]);
            if (!f.tick)
            {
                if (FAST_READ32(m + 0x10u) == f.extra[1])
                    FAST_WRITE32(m + 0x10u, f.extra[0]);
                FAST_WRITE32(m + 0x28u, f.extra[2]);
            }
            break;
        }
        case Fix::Skipped:
            break;
        case Fix::StepCount:
            // addr: counter, limit; bits: their values before the call.
            if (FAST_READ16(f.addr[1]) == static_cast<uint16_t>(f.bits[1] + 1u))
                FAST_WRITE16(f.addr[1], static_cast<uint16_t>(f.bits[1]));
            if (FAST_READ16(f.addr[0]) == static_cast<uint16_t>(f.bits[0] + 1u))
                FAST_WRITE16(f.addr[0], static_cast<uint16_t>(f.bits[0]));
            break;
        }
    }

    void finishFrame(uint8_t *rdram, R5900Context *ctx)
    {
        const Frame f = s_frames.back();
        s_frames.pop_back();
        undoFrame(rdram, f);
        if (f.fix == Fix::Skipped)
            SET_GPR_U32(ctx, 2, 0u);
        else if (f.fix == Fix::DoubleResult)
            SET_GPR_U32(ctx, 2, GPR_U32(ctx, 2) * 2u);
        ctx->pc = f.ra;
    }

    // Guest code returned to kReturnPad after the host stack was unwound.
    void returnPad(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_frames.empty())
        {
            std::fprintf(stderr, "[sfexa] 60 fps: return pad without a frame\n");
            runtime->requestStop();
            return;
        }
        finishFrame(rdram, ctx);
    }

    void callFramed(PS2Runtime::RecompiledFunction orig, Frame frame, uint8_t *rdram, R5900Context *ctx,
                    PS2Runtime *runtime)
    {
        frame.ra = GPR_U32(ctx, 31);
        frame.tick = s_tick;
        s_frames.push_back(frame);
        const size_t depth = s_frames.size();
        SET_GPR_U32(ctx, 31, kReturnPad);
        orig(rdram, ctx, runtime);
        // Returned in place (no unwind): finish here, the caller continues at the real return address.
        if (ctx->pc == kReturnPad && s_frames.size() == depth)
            finishFrame(rdram, ctx);
    }

    // Runs a guest function from a wrapper that goes on after it. A due checkpoint unwinds orig with the guest still
    // inside it, and the wrapper's next step would then run on the interrupted registers and stack (0x190B90 over the
    // frame of 0x197720: a jump to a data address). The function is resumed here to its real return, the checkpoint
    // stays pending for the scheduler. Only for leaf work that never blocks.
    void callToReturn(PS2Runtime::RecompiledFunction orig, uint32_t entry, uint8_t *rdram, R5900Context *ctx,
                      PS2Runtime *runtime)
    {
        const uint32_t ra = GPR_U32(ctx, 31);
        const uint32_t pc = ctx->pc;
        const size_t depth = s_frames.size();
        SET_GPR_U32(ctx, 31, kReturnPad);
        ctx->pc = entry;
        orig(rdram, ctx, runtime);
        while (ctx->pc != kReturnPad || s_frames.size() != depth)
            runtime->lookupFunction(ctx->pc)(rdram, ctx, runtime);
        SET_GPR_U32(ctx, 31, ra);
        ctx->pc = pc;
    }

    // Calls orig with the float at field scaled by step / requested until it returns.
    void callScaled(PS2Runtime::RecompiledFunction orig, uint32_t field, uint8_t *rdram, R5900Context *ctx,
                    PS2Runtime *runtime)
    {
        const uint32_t step = effectiveStep(rdram, ctx);
        if (step >= s_requested || field == 0u)
        {
            orig(rdram, ctx, runtime);
            return;
        }
        Frame frame{};
        frame.fix = Fix::Restore;
        frame.addr[0] = field;
        frame.bits[0] = FAST_READ32(field);
        writeFloat(rdram, field, readFloat(rdram, field) * static_cast<float>(step) / static_cast<float>(s_requested));
        callFramed(orig, frame, rdram, ctx, runtime);
    }

    // Shared glow renderer for all three 0x282990 orb variants, not one map instance. 0x281C30 advances
    // the pulse angle by 0xDA and the three orbit angles by cvt.w.s((3 + 2 * state+0x24) * 182.04445).
    // The parent updates on ticks, while drawing runs every frame. Evaluate the native half-angle step
    // for the intervening draw; the return frame also restores it after a scheduler unwind.
    PS2Runtime::RecompiledFunction s_orbDraw = nullptr;
    void orbDraw60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_requested != 2u || s_tick || s_gatedDepth > 0)
        {
            s_orbDraw(rdram, ctx, runtime);
            return;
        }
        const uint32_t orb = GPR_U32(ctx, 4);
        Frame frame{};
        frame.fix = Fix::OrbAngles;
        frame.addr[0] = orb + 0x18u;
        frame.bits[0] = FAST_READ32(orb + 0x18u);
        frame.bits[1] = FAST_READ32(orb + 0x1Cu);
        const int32_t step = FPU_CVT_W_S(FPU_MUL_S(182.0444488525390625f,
            FPU_ADD_S(3.0f, FPU_MUL_S(2.0f, readFloat(rdram, orb + 0x24u)))));
        FAST_WRITE16(orb + 0x18u, static_cast<uint16_t>(FAST_READ16(orb + 0x18u) + 0x6Du));
        for (uint32_t offset = 0x1Au; offset <= 0x1Eu; offset += 2u)
            FAST_WRITE16(orb + offset, static_cast<uint16_t>(FAST_READ16(orb + offset) + static_cast<int16_t>(step) / 2));
        callFramed(s_orbDraw, frame, rdram, ctx, runtime);
    }

    // 0x196E40 MotionAdvance(motion): frame (+0x18) += speed (+0x1C), loops or ends at the clip length.
    PS2Runtime::RecompiledFunction s_motionAdvance = nullptr;
    void motionAdvance60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        callScaled(s_motionAdvance, ADD32(GPR_U32(ctx, 4), 0x1Cu), rdram, ctx, runtime);
    }

    // 0x1C0E80 CharaMotionUpdate(chara): +0x7A8 = the clip ended on this update. Character scripts run on ticks, right after
    // this update (0x1C4FE0, then 0x1B9B30), and wait for the flag: an end on an update between ticks was gone by the tick,
    // and the character fell back to action 0 with its script still waiting (ogres stuck in state 0xB). An end between
    // ticks is reported on the next tick, while the action is unchanged.
    PS2Runtime::RecompiledFunction s_charaMotion = nullptr;
    std::unordered_map<uint32_t, uint32_t> s_motionEnds; // character -> action whose clip ended between ticks
    void charaMotion60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t chara = GPR_U32(ctx, 4);
        const uint32_t action = FAST_READ32(chara + 0x440u);
        s_charaMotion(rdram, ctx, runtime);
        if (s_requested != 2u)
            return;
        if (!s_tick)
        {
            if (static_cast<int16_t>(FAST_READ16(chara + 0x7A8u)) != 0)
            {
                s_motionEnds[chara] = action;
                FAST_WRITE16(chara + 0x7A8u, 0u);
                SET_GPR_U32(ctx, 2, 0u);
            }
            return;
        }
        const auto end = s_motionEnds.find(chara);
        if (end == s_motionEnds.end())
            return;
        if (end->second == FAST_READ32(chara + 0x440u))
        {
            FAST_WRITE16(chara + 0x7A8u, 1u);
            SET_GPR_U32(ctx, 2, 1u);
        }
        s_motionEnds.erase(end);
    }

    // 0x1963F0 MotionBlendAdvance(motion): blend (+0x20) += rate (+0x24), finishes the blend at 1.
    PS2Runtime::RecompiledFunction s_blendAdvance = nullptr;
    void blendAdvance60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        callScaled(s_blendAdvance, ADD32(GPR_U32(ctx, 4), 0x24u), rdram, ctx, runtime);
    }

    // Gated functions run on ticks only (v0 = 0 otherwise) and see the requested interval as their step.
    // Built in: kGated; more for experiments with PS2X_60FPS_GATE=addr,addr (hex).
    constexpr uint32_t kGated[] = {
        0x1B5250u, // pad history: shift registers per button, 0x1B5350 asks for a press in the last 8 updates (combo window)
        0x1B6D50u, // scene state timer (+1 per update, compared with frame counts by the state machine 0x1B6DF0)
        0x1B9B30u, // event / enemy script tick (script VM 0x205350: waits and counters are script variables)
        0x1BC3A0u, // event object (class 0x190, descriptor 0x3CFCE0) update: ticks its script (0x204C60)
        0x1C8D10u, // per-character status update: HP regen (+1 per 47 updates in the tutorial), status effects
        0x2270D0u, // status effect durations (6 halfword timers, -1 per update)
        0x1D7FF0u, // facial expression timers (30 / 10 / 20 updates, 180-update idle cycle)
        0x292010u, // effect managers at gp-0x6BCC / 0x6BD0 / 0x6BC4 / 0x6BC8: timers and phases per update
        0x291580u,
        0x293000u,
        0x292AA0u,
        0x1FAC20u, // character timers +0x834 / +0x83C / +0x840 / +0x844, -1 or +1 per update
        0x1FAC80u,
        0x1FACE0u,
        0x1FB1E0u,
        0x1FEB60u, // history ring of chara+0x520 values, one entry per update
        0x2B3940u, // character effect manager 0x4D4280: state update, phase +4, step +2; drawn elsewhere
        0x2A7590u, // field HUD update (draw 0x2A7630 runs every update); its state half steps between ticks (hudHalfStep)
        0x2788F0u, // interaction target 0x4C79A0: scans the object grid 0x4D17D0, which gated objects fill on ticks only
    };
    // Update functions of the effect object classes (descriptors 0x43AA40..0x43B890: {size, init, update, message,
    // draw}, updated by 0x285C60 through class +4, result ignored). None reads the frame step 0x1A2650: their
    // lifetimes, fades and sizes count updates. Drawing is a separate function, so it still runs at every update.
    constexpr uint32_t kGatedEffects[] = {
        0x2C4A70u, 0x2C4E40u, 0x2C5930u, 0x2C5B70u, 0x2C5D00u, 0x2C5FB0u, 0x2C67D0u, 0x2C6F90u,
        0x2C7450u, 0x2C76B0u, 0x2C7B10u, 0x2C7D90u, 0x2C7FC0u, 0x2C8300u, 0x2C8690u, 0x2C89B0u,
        0x2C8B90u, 0x2C8D90u, 0x2C9050u, 0x2C92F0u, 0x2C9A10u, 0x2CA960u, 0x2CAF70u, 0x2CB120u,
        0x2CB910u, 0x2CBAA0u, 0x2D1C70u, 0x2D1EA0u, 0x2D2340u, 0x2D2A50u, 0x2D2F70u, 0x2D3290u,
        0x2D39E0u, 0x2D4940u, 0x2D5590u, 0x2D5BD0u, 0x2D6390u, 0x2D6E00u, 0x2D74A0u, 0x2D7A00u,
        0x2D9310u, 0x2D9D60u, 0x2DB170u, 0x2DBAF0u, 0x2DBF80u, 0x2DCD50u, 0x2DE8A0u, 0x2DF720u,
        // Found by the counter run of chapter 1: descriptors 0x3D9630..0x3D9CD0, 0x43E7E0..0x441D80, life and phase
        // counters step per update.
        0x1E4D80u, 0x1E5930u, 0x1E5FF0u, 0x1E6860u, 0x1EF840u, 0x2EB690u, 0x2EBA20u, 0x2F3300u,
        0x2FC430u, 0x3079D0u, 0x30C140u, 0x3356D0u, 0x335AB0u, 0x336130u, 0x3379A0u, 0x3380C0u,
        0x339A10u, 0x34FDC0u, 0x284470u, 0x1CC720u, 0x336CD0u, 0x338FE0u, 0x26C820u,
        // World objects of the 0x285C60 lists (classes 0x437220, 0x4372B0, 0x437520): stage timers, and the fade 0x286EA0
        // moves 0.1 per update.
        0x2811A0u, 0x282990u, 0x283F30u, 0x27EBA0u,
        // The rest of the effect descriptors 0x3D96E0..0x441E70: spells, level up and the like. Same layout, none of these
        // calls the frame step directly; the ones that do (0x321BF0, 0x3274C0, 0x32C8B0, ...) stay out.
        0x1E7710u, 0x1E8150u, 0x1EA9B0u, 0x1EB3F0u, 0x1ECC30u, 0x1EE500u, 0x1EF360u, 0x2B53F0u,
        0x2E0000u, 0x2E0CA0u, 0x2EAA70u, 0x2EBDC0u, 0x2ECC90u, 0x2EDAF0u, 0x2EE1E0u, 0x2EE750u,
        0x2EEED0u, 0x2F1360u, 0x2F1780u, 0x2F20F0u, 0x2F2820u, 0x2F4FC0u, 0x2F52D0u, 0x2F5800u,
        0x2F60D0u, 0x2F67A0u, 0x2F72F0u, 0x2F7E50u, 0x2F8380u, 0x2F9940u, 0x2F9C30u, 0x2FAA60u,
        0x2FAE60u, 0x2FCAC0u, 0x2FD200u, 0x2FD860u, 0x300600u, 0x300AB0u, 0x301200u, 0x301950u,
        0x303A30u, 0x303ED0u, 0x3042E0u, 0x3056A0u, 0x305D60u, 0x306C20u, 0x307D60u, 0x308220u,
        0x308AB0u, 0x30B840u, 0x30BA10u, 0x30CAE0u, 0x30CBF0u, 0x30D5A0u, 0x30DA80u, 0x30E2C0u,
        0x30E6D0u, 0x30FA20u, 0x310330u, 0x3105F0u, 0x310990u, 0x3113E0u, 0x311960u, 0x3121D0u,
        0x312810u, 0x313290u, 0x3138E0u, 0x314230u, 0x314E30u, 0x3158C0u, 0x315EE0u, 0x316490u,
        0x3171C0u, 0x317760u, 0x318020u, 0x318980u, 0x319000u, 0x3366B0u, 0x337330u, 0x338CD0u,
        0x339220u, 0x349DF0u, 0x34AF30u, 0x34BF30u, 0x34C570u, 0x34C970u, 0x34CE40u, 0x34D4B0u,
        0x34DA20u, 0x34EB70u, 0x355F70u,
    };
    constexpr int kMaxGated = 200;
    PS2Runtime::RecompiledFunction s_gatedOrig[kMaxGated] = {};
    uint32_t s_gatedAddress[kMaxGated] = {};
    int s_outerGate = -1;  // gated function now running at depth 1
    int s_replayGate = -1; // gated function whose next skipped update replays the yes / no window

    // Debug: PS2X_60FPS_MOVIE=path writes every movie frame taken by 0x1B1C70 (slot: +0x10 height, +0x14 width, +0xE4
    // RGBA pixels), every 4th pixel of every 4th row, after a header {update, width, height, pixels}.
    PS2Runtime::RecompiledFunction s_movieUpload = nullptr;
    void movieUploadProbe(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        static FILE *out = std::fopen(std::getenv("PS2X_60FPS_MOVIE"), "wb");
        const uint32_t slot = GPR_U32(ctx, 4);
        const uint32_t height = FAST_READ32(slot + 0x10u);
        const uint32_t width = FAST_READ32(slot + 0x14u);
        const uint32_t pixels = FAST_READ32(slot + 0xE4u) & 0x1FFFFFFu;
        if (out && pixels && width <= 1024u && height <= 1024u)
        {
            const uint32_t header[4] = {s_update, width, height, pixels};
            std::fwrite(header, sizeof(header), 1, out);
            std::vector<uint32_t> row(width / 4u);
            for (uint32_t y = 0; y < height; y += 4u)
            {
                for (uint32_t x = 0; x < width / 4u; ++x)
                    row[x] = FAST_READ32(pixels + (y * width + x * 4u) * 4u);
                std::fwrite(row.data(), sizeof(uint32_t), row.size(), out);
            }
            std::fflush(out);
        }
        s_movieUpload(rdram, ctx, runtime);
    }

    // 0x273B30 draws the yes / no window (save prompt). It only reads its state, but the script command 0x273A10 calls
    // it from gated code, so the window was missing between ticks. Replayed where the skipped script would have drawn it.
    PS2Runtime::RecompiledFunction s_yesNoDraw = nullptr;
    void yesNoDraw60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_requested == 2u && s_gatedDepth > 0)
            s_replayGate = s_outerGate;
        s_yesNoDraw(rdram, ctx, runtime);
    }

    // Particle pools a gated function updated on the last tick, by (gated function, a0): an effect object's update is
    // skipped between ticks, so its pools get their half step when that skipped call arrives. The key holds the
    // function, so an object allocated at the same address has the same class and the same pools.
    std::unordered_map<uint64_t, std::vector<uint32_t>> s_gatePools;
    uint64_t s_gateKey = 0u;
    void particleHalfStepGated(uint8_t *rdram, uint64_t key);

    // Object collision grid (0x4D17D0): 0x28C7A0 clears all 32 spatial buckets every field update, while gated world
    // objects (doors, fences, destructible barriers: 0x2811A0, 0x283F30, 0x27EBA0) only insert their entries via
    // 0x28C3A0 on tick frames. Without re-inserting them on non-tick frames, player movement (0x1C1D60 -> 0x1D0DB0 ->
    // 0x28E360) sees no world-object colliders on every odd 60 fps update and can slip through locked doors and fences.
    struct GateGridEntries
    {
        uint32_t tickUpdate = 0xFFFFFFFFu;
        std::vector<uint32_t> entries;
    };
    std::unordered_map<uint64_t, GateGridEntries> s_gateGridEntries;
    PS2Runtime::RecompiledFunction s_gridAdd = nullptr;

    void gridBucketAppend60(uint8_t *rdram, uint32_t bucket, uint32_t entryPtr)
    {
        const int16_t count = static_cast<int16_t>(FAST_READ16(bucket + 0x12u));
        if (count < 0 || count >= 32)
            return;
        const float cx = readFloat(rdram, entryPtr + 0x10u);
        const float cz = readFloat(rdram, entryPtr + 0x18u);
        const float r = readFloat(rdram, entryPtr + 0x1Cu);
        const float eMinX = cx - r;
        const float eMaxX = cx + r;
        const float eMinZ = cz - r;
        const float eMaxZ = cz + r;
        FAST_WRITE32(bucket + 0x14u + static_cast<uint32_t>(count) * 4u, entryPtr);
        FAST_WRITE16(bucket + 0x12u, static_cast<uint16_t>(count + 1));
        if (count == 0)
        {
            writeFloat(rdram, bucket + 0x00u, eMinX);
            writeFloat(rdram, bucket + 0x04u, eMaxX);
            writeFloat(rdram, bucket + 0x08u, eMinZ);
            writeFloat(rdram, bucket + 0x0Cu, eMaxZ);
            return;
        }
        if (eMinX < readFloat(rdram, bucket + 0x00u))
            writeFloat(rdram, bucket + 0x00u, eMinX);
        if (eMaxX > readFloat(rdram, bucket + 0x04u))
            writeFloat(rdram, bucket + 0x04u, eMaxX);
        if (eMinZ < readFloat(rdram, bucket + 0x08u))
            writeFloat(rdram, bucket + 0x08u, eMinZ);
        if (eMaxZ > readFloat(rdram, bucket + 0x0Cu))
            writeFloat(rdram, bucket + 0x0Cu, eMaxZ);
    }

    void gridInsert60(uint8_t *rdram, uint32_t entryPtr)
    {
        if (entryPtr < 0x100000u || entryPtr >= 0x1FFFFC0u)
            return;
        const uint32_t gridBase = sfexa_region::addr(0x4D17D0u);
        const int32_t numBuckets = static_cast<int32_t>(FAST_READ32(gridBase + 0x04u));
        const float cx = readFloat(rdram, entryPtr + 0x10u);
        const float cz = readFloat(rdram, entryPtr + 0x18u);
        const float r = readFloat(rdram, entryPtr + 0x1Cu);
        const float minX = cx - r;
        const float maxX = cx + r;
        const float minZ = cz - r;
        const float maxZ = cz + r;

        float bestDistNear = 1440000.0f; // 0x49AFC800
        float bestDistFar = 5760000.0f;  // 0x4AAFC800
        uint32_t bestNear = 0u;
        uint32_t bestFar = 0u;
        uint32_t leastFull = 0u;

        for (int32_t i = 0; i < numBuckets && i < 32; ++i)
        {
            const uint32_t bucket = gridBase + 0x08u + static_cast<uint32_t>(i) * 0x94u;
            const int16_t count = static_cast<int16_t>(FAST_READ16(bucket + 0x12u));
            if (count <= 0 || count >= 32)
                continue;
            const float bMinX = readFloat(rdram, bucket + 0x00u);
            const float bMaxX = readFloat(rdram, bucket + 0x04u);
            const float bMinZ = readFloat(rdram, bucket + 0x08u);
            const float bMaxZ = readFloat(rdram, bucket + 0x0Cu);
            if (minX > bMinX && maxX < bMaxX && minZ > bMinZ && maxZ < bMaxZ)
            {
                gridBucketAppend60(rdram, bucket, entryPtr);
                return;
            }
            if (!leastFull || count < static_cast<int16_t>(FAST_READ16(leastFull + 0x12u)))
                leastFull = bucket;
            const float midX = bMinX + 0.5f * (bMaxX - bMinX);
            const float midZ = bMinZ + 0.5f * (bMaxZ - bMinZ);
            const float dx = cx - midX;
            const float dz = cz - midZ;
            const float distSq = dx * dx + dz * dz;
            if (distSq < bestDistNear)
            {
                bestDistNear = distSq;
                bestNear = bucket;
            }
            else if (distSq < bestDistFar)
            {
                bestDistFar = distSq;
                bestFar = bucket;
            }
        }
        if (bestNear)
        {
            gridBucketAppend60(rdram, bestNear, entryPtr);
            return;
        }
        if (numBuckets >= 0 && numBuckets < 32)
        {
            const uint32_t bucket = gridBase + 0x08u + static_cast<uint32_t>(numBuckets) * 0x94u;
            FAST_WRITE32(gridBase + 0x04u, static_cast<uint32_t>(numBuckets + 1));
            gridBucketAppend60(rdram, bucket, entryPtr);
            return;
        }
        if (bestFar)
            gridBucketAppend60(rdram, bestFar, entryPtr);
        else if (leastFull)
            gridBucketAppend60(rdram, leastFull, entryPtr);
    }

    void gridAdd60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_requested == 2u && s_tick && s_gatedDepth > 0)
        {
            const uint32_t entryPtr = GPR_U32(ctx, 4);
            if (entryPtr >= 0x100000u && entryPtr < 0x1FFFFC0u)
            {
                GateGridEntries &g = s_gateGridEntries[s_gateKey];
                g.tickUpdate = s_update;
                g.entries.push_back(entryPtr);
            }
        }
        s_gridAdd(rdram, ctx, runtime);
    }

    // Effect objects keep their own state in the object (beams of the arena arrival and enemy appearance: positions, fade,
    // angles at a0 + 0x30 .. a0 + size; descriptor {size, init, update, ...} at a0 + 0x24). Between ticks every float and
    // 16-bit angle takes half of its change on the last tick; the tick puts the exact values back before the original runs.
    // Counters step too little to halve, pointers are left out, and a value that jumps is not a motion.
    constexpr uint32_t kObjectState = 0x30u;
    constexpr uint32_t kObjectSizeMax = 0x3000u;

    struct ObjectHalf
    {
        uint32_t tickUpdate = 0xFFFFFFFFu;
        uint32_t size = 0u;
        bool hasPrevious = false;
        std::vector<uint32_t> before, previous;
        void stateIo(ps2x::StateIo &s)
        {
            s.io(tickUpdate);
            s.io(size);
            s.io(hasPrevious);
            s.io(before);
            s.io(previous);
            s.io(written);
        }
        std::vector<uint32_t> written; // (address, exact value, half stepped value)
    };
    std::unordered_map<uint64_t, ObjectHalf> s_objectHalf;

    uint32_t effectObjectSize(uint8_t *rdram, uint32_t object, uint32_t update)
    {
        if (object < 0x100000u || object >= 0x1FF0000u || (object & 0xFu) != 0u)
            return 0u;
        // World objects keep their class at +0 and the list link at +0x24; +0x30 is position, rotation and matrix (0x286A70).
        const uint32_t worldClass = FAST_READ32(object);
        if (worldClass == sfexa_region::addr(0x437220u) || worldClass == sfexa_region::addr(0x4372B0u) || worldClass == sfexa_region::addr(0x437520u))
            return FAST_READ32(worldClass + 4u) == update ? (worldClass == sfexa_region::addr(0x437220u) ? 0x130u : worldClass == sfexa_region::addr(0x437520u) ? 0x140u : 0x160u) : 0u;
        const uint32_t descriptor = FAST_READ32(object + 0x24u);
        const bool known = descriptor == sfexa_region::addr(0x4333D0u) ||
                           (descriptor >= sfexa_region::addr(0x3D9000u) && descriptor < sfexa_region::addr(0x3DB000u)) ||
                           (descriptor >= sfexa_region::addr(0x436000u) && descriptor < sfexa_region::addr(0x442000u));
        if (!known || FAST_READ32(descriptor + 8u) != update)
            return 0u;
        const uint32_t size = FAST_READ32(descriptor);
        return size > kObjectState && size <= kObjectSizeMax ? size : 0u;
    }

    void objectHalfTick(uint8_t *rdram, uint64_t key, uint32_t object, uint32_t update)
    {
        const uint32_t size = effectObjectSize(rdram, object, update);
        if (size == 0u)
            return;
        ObjectHalf &entry = s_objectHalf[key];
        for (size_t i = 0u; i + 2u < entry.written.size(); i += 3u)
            if (FAST_READ32(entry.written[i]) == entry.written[i + 2u])
                FAST_WRITE32(entry.written[i], entry.written[i + 1u]);
        entry.written.clear();
        entry.hasPrevious = entry.size == size && s_update - entry.tickUpdate == 2u;
        entry.previous.swap(entry.before);
        entry.before.resize((size - kObjectState) / 4u);
        for (size_t i = 0u; i < entry.before.size(); ++i)
            entry.before[i] = FAST_READ32(object + kObjectState + static_cast<uint32_t>(i) * 4u);
        entry.size = size;
        entry.tickUpdate = s_update;
    }

    bool floatMotion(uint32_t from, uint32_t to, float &half, bool hasPrevious = false, uint32_t older = 0u)
    {
        float a, b;
        std::memcpy(&a, &from, 4u);
        std::memcpy(&b, &to, 4u);
        const float fa = std::fabs(a), fb = std::fabs(b);
        if ((fa != 0.0f && (fa < 1e-5f || fa >= 1e7f)) || (fb != 0.0f && (fb < 1e-5f || fb >= 1e7f)) || a != a || b != b)
            return false;
        const float step = b - a;
        const float size = std::fabs(step);
        if (size > 0.05f && size > 0.5f * (fa > fb ? fa : fb))
        {
            // Allow smooth zero-crossings (e.g. rotating local coordinates around (0, y, 0))
            // when the previous tick moved in the same direction by a compatible step.
            if (!hasPrevious)
                return false;
            float p;
            std::memcpy(&p, &older, 4u);
            const float fp = std::fabs(p);
            if ((fp != 0.0f && (fp < 1e-5f || fp >= 1e7f)) || p != p)
                return false;
            const float prevStep = a - p;
            const float prevSize = std::fabs(prevStep);
            if (prevStep * step <= 0.0f || size > 500.0f ||
                std::fabs(step - prevStep) > 0.5f * (size > prevSize ? size : prevSize))
                return false;
        }
        half = b + step * 0.5f;
        return true;
    }

    // Both halves of the word moved like angles: by the same amount on the last two ticks.
    bool angleMotion(uint32_t older, uint32_t from, uint32_t to, uint32_t &half)
    {
        if ((to >= 0x100000u && to < 0x2000000u) || (to >> 24) == 0x70u)
            return false;
        // Packed RGBA color word whose alpha byte (bits 24..31) changes smoothly while R/G/B stay fixed:
        // halving the upper 16-bit halfword as an angle would add/subtract 0x80 to the blue byte (bits 16..23),
        // causing 30 Hz color/brightness strobing. Interpolate only the alpha byte instead.
        if ((to & 0x00FFFFFFu) == (from & 0x00FFFFFFu) && (from & 0x00FFFFFFu) == (older & 0x00FFFFFFu) &&
            (to & 0x00FFFFFFu) != 0u)
        {
            const int dA = static_cast<int>(to >> 24) - static_cast<int>(from >> 24);
            const int prevDA = static_cast<int>(from >> 24) - static_cast<int>(older >> 24);
            if (dA != 0 && dA * prevDA > 0 && dA >= -32 && dA <= 32 && std::abs(dA - prevDA) <= 8)
            {
                const int halfA = std::clamp(static_cast<int>(to >> 24) + dA / 2, 0, 255);
                if (halfA == static_cast<int>(to >> 24))
                    return false;
                half = (to & 0x00FFFFFFu) | (static_cast<uint32_t>(halfA) << 24);
                return true;
            }
            return false;
        }
        uint32_t result = 0u;
        bool moved = false;
        for (uint32_t shift = 0u; shift < 32u; shift += 16u)
        {
            const int16_t step = static_cast<int16_t>((to >> shift) - (from >> shift));
            if (step != static_cast<int16_t>((from >> shift) - (older >> shift)))
                return false;
            moved = moved || step >= 0x10 || step <= -0x10;
            result |= static_cast<uint32_t>(static_cast<uint16_t>((to >> shift) + step / 2)) << shift;
        }
        half = result;
        return moved;
    }

    bool worldObject(uint8_t *rdram, uint32_t object);

    // Sub-tick time. Between ticks a gated object's update is skipped and its draw reads the integer counters the last
    // tick left (spell time, particle ages: Avalon Nova 0x1ECFE0 eases its rings over time +0xBC0 and fades 60 sparks
    // by age +0x24), so the look changed on ticks only. The recompiler gives the draws of gated classes and every
    // function they call (config/sub_tick_functions.txt from tools/sub_tick_functions.py) a coefficient per register:
    // inside a draw window (subTickDraw) a load from the drawn object of a field that moved by d on the last tick (d
    // the same as the tick before, or +-1) has coefficient d; add, subtract, move and small left shifts carry it,
    // anything else clears it, and int-to-float conversion adds half of it. The draw itself then computes its look
    // half a tick later, as objectHalfStep does for the object's floats. Integer compares stay on the tick.
    struct SubTickObject
    {
        uint64_t key = 0u;
        uint32_t update = 0xFFFFFFFFu;
    };
    std::unordered_map<uint32_t, SubTickObject> s_subTickObjects; // object -> its half step this update
    bool s_subTickOn = true;                                      // PS2X_60FPS_SUBTICK=0: off
    const ObjectHalf *s_subTickEntry = nullptr;            // the drawn object's tick snapshot (window open)
    uint32_t s_subTickObject = 0u;
    uint8_t *s_subTickRdram = nullptr;
    struct SubTickStats
    {
        uint64_t windows = 0u, loads = 0u, counters = 0u, conversions = 0u;
    } s_subTickStats;
    // Debug (PS2X_60FPS_FX30): per load site and per conversion site of the sub-tick draws, and a deny list
    // (hex addresses of load sites, conversion sites or draws; PS2X_60FPS_SUBTICK_DENY, <PS2X_CONTROL>/subtick_deny.txt
    // reread every second).
    uint32_t s_subTickDrawAddress[256] = {};
    uint32_t s_subTickDraw = 0u; // the open window's draw
    struct SubTickSite
    {
        uint64_t n = 0u, moved = 0u;
        int32_t kMin = 0, kMax = 0;
        float vMin = 0.0f, vMax = 0.0f;
        uint32_t draw = 0u, offset = 0u, width = 0u;
    };
    std::unordered_map<uint32_t, SubTickSite> s_subTickLoadSites, s_subTickConvertSites;
    std::unordered_set<uint32_t> s_subTickDeny;
    bool s_subTickSiteStats = false;

    void subTickReadDeny()
    {
        std::string text;
        if (const char *e = std::getenv("PS2X_60FPS_SUBTICK_DENY"))
            text = e;
        if (const char *ctl = std::getenv("PS2X_CONTROL"))
            if (FILE *f = std::fopen((std::string(ctl) + "/subtick_deny.txt").c_str(), "rb"))
            {
                char buf[4096];
                size_t n;
                text += ' ';
                while ((n = std::fread(buf, 1, sizeof(buf), f)) > 0)
                    text.append(buf, n);
                std::fclose(f);
            }
        std::unordered_set<uint32_t> deny;
        for (size_t i = 0; i < text.size();)
        {
            char *end = nullptr;
            const unsigned long v = std::strtoul(text.c_str() + i, &end, 16);
            const size_t used = size_t(end - (text.c_str() + i));
            if (used == 0u)
            {
                ++i;
                continue;
            }
            if (v)
                deny.insert(uint32_t(v));
            i += used;
        }
        if (deny != s_subTickDeny)
        {
            std::fprintf(stderr, "[fxsub] deny list: %zu entries%c", deny.size(), 10);
            s_subTickDeny.swap(deny);
        }
    }

    // Debug (PS2X_60FPS_FX30): per gated update function, why objectHalfStep did or did not half step between ticks.
    struct HalfStepWhy
    {
        uint32_t calls = 0u, noEntry = 0u, notNext = 0u, written = 0u, size = 0u, stepped = 0u, words = 0u;
    };
    std::map<uint32_t, HalfStepWhy> s_halfWhy;

    void objectHalfStep(uint8_t *rdram, uint64_t key, uint32_t object, uint32_t update)
    {
        HalfStepWhy &why = s_halfWhy[update];
        ++why.calls;
        const auto found = s_objectHalf.find(key);
        if (found == s_objectHalf.end() || s_update - found->second.tickUpdate != 1u)
        {
            ++(found == s_objectHalf.end() ? why.noEntry : why.notNext);
            return;
        }
        ObjectHalf &entry = found->second;
        if (!entry.written.empty() || effectObjectSize(rdram, object, update) != entry.size)
        {
            ++(!entry.written.empty() ? why.written : why.size);
            return;
        }
        ++why.stepped;
        s_subTickObjects[object] = {key, s_update};
        const size_t writtenBefore = entry.written.size();
        struct CountWords
        {
            HalfStepWhy &why;
            ObjectHalf &entry;
            size_t before;
            ~CountWords() { why.words += static_cast<uint32_t>((entry.written.size() - before) / 3u); }
        } countWords{why, entry, writtenBefore};
        // A pickup (0x2811A0) changing state +0x120 jumps: 0x280E20 puts x and z back on the rest position, 0x280F10 lands it.
        // At rest 0x280DB0 puts it on the rest position, so the tick after landing jumps too. Half of that step is not a motion.
        if (FAST_READ32(object) == sfexa_region::addr(0x437220u))
        {
            const uint16_t pickupState = FAST_READ16(object + 0x120u);
            if ((entry.before[(0x120u - kObjectState) / 4u] & 0xFFFFu) != pickupState ||
                (pickupState == 0u && entry.before[(0x34u - kObjectState) / 4u] != FAST_READ32(object + 0x34u)))
                return;
        }
        // Pools embedded in the object (BOMB: a0 + 0x30) step on their own. Their live count +0x60 falling by 16 on two ticks
        // looks like an angle here: 4 + (-16 / 2) wrote 0xFFFC, and 0x274D90 then walked all of RAM into the packet buffer.
        // The pool position +0x00 is object motion: glow quads of emitters are drawn at it (0x2CD790), so it still half steps.
        const auto pools = s_gatePools.find(key);
        const auto inPool = [&](uint32_t address)
        {
            if (pools == s_gatePools.end())
                return false;
            for (const uint32_t pool : pools->second)
            {
                if (address >= pool + 0xCu && address < pool + 0xB0u)
                    return true;
                const uint32_t elements = FAST_READ32(pool + 0x88u);
                if (address >= elements && address < elements + FAST_READ32(pool + 0x8Cu) * FAST_READ32(pool + 0x90u))
                    return true;
            }
            return false;
        };
        for (size_t i = 0u; i < entry.before.size(); ++i)
        {
            const uint32_t address = object + kObjectState + static_cast<uint32_t>(i) * 4u;
            const uint32_t now = FAST_READ32(address);
            if (now == entry.before[i] || inPool(address))
                continue;
            uint32_t half = 0u;
            float value;
            // The matrix of a world object (+0x60, built by 0x286A70) is what is drawn: every word moves with it, also those
            // near zero that floatMotion refuses, or the object shears.
            const uint32_t offset = address - object;
            if (offset >= 0x60u && offset < 0xA0u && worldObject(rdram, object))
            {
                // Objects of 0x27EBA0 keep the model pointer at +0x88, inside this range.
                if ((now >= 0x100000u && now < 0x2000000u) || (entry.before[i] >= 0x100000u && entry.before[i] < 0x2000000u))
                    continue;
                float from, to;
                std::memcpy(&from, &entry.before[i], 4u);
                std::memcpy(&to, &now, 4u);
                value = to + (to - from) * 0.5f;
                if (std::fabs(to - from) > 200.0f)
                    continue;
                std::memcpy(&half, &value, 4u);
            }
            else if (!entry.hasPrevious || !angleMotion(entry.previous[i], entry.before[i], now, half))
            {
                // Never treat a packed RGBA word (RGB unchanged, only high alpha byte changed) as a float.
                if ((now & 0x00FFFFFFu) == (entry.before[i] & 0x00FFFFFFu) && (now & 0x00FFFFFFu) != 0u)
                    continue;
                if (!floatMotion(entry.before[i], now, value, entry.hasPrevious, entry.hasPrevious ? entry.previous[i] : 0u))
                    continue;
                std::memcpy(&half, &value, 4u);
            }
            entry.written.insert(entry.written.end(), {address, now, half});
            FAST_WRITE32(address, half);
        }
    }

    // A field of the drawn object read in a sub-tick window: its change on the last tick when that is a steady count.
    int32_t subTickDelta(uint32_t now, uint32_t before, uint32_t shift, uint32_t width)
    {
        const uint32_t d = (now >> shift) - (before >> shift);
        return width == 4u ? static_cast<int32_t>(d) : width == 2u ? static_cast<int16_t>(d) : static_cast<int8_t>(d);
    }

    int16_t subTickCoefficient(uint32_t pc, uint32_t address, uint32_t width)
    {
        const ObjectHalf *e = s_subTickEntry;
        uint8_t *rdram = s_subTickRdram;
        const uint32_t base = s_subTickObject + kObjectState;
        if (!e || address < base || address + width > s_subTickObject + e->size)
            return 0;
        ++s_subTickStats.loads;
        const uint32_t i = (address - base) / 4u;
        if (i >= e->before.size())
            return 0;
        const uint32_t wordAddress = base + i * 4u;
        // Floats and angles the half step moved are not counts.
        for (size_t k = 0u; k + 2u < e->written.size(); k += 3u)
            if (e->written[k] == wordAddress)
                return 0;
        const uint32_t shift = (address & 3u) * 8u;
        const int32_t d = subTickDelta(FAST_READ32(wordAddress), e->before[i], shift, width);
        if (d == 0 || d > 64 || d < -64)
            return 0;
        if (d != 1 && d != -1 && (!e->hasPrevious || i >= e->previous.size() || subTickDelta(e->before[i], e->previous[i], shift, width) != d))
            return 0;
        if (s_subTickSiteStats)
        {
            SubTickSite &site = s_subTickLoadSites[pc];
            if (!site.n)
                site.kMin = site.kMax = d, site.draw = s_subTickDraw, site.offset = address - s_subTickObject, site.width = width;
            ++site.n;
            site.kMin = std::min(site.kMin, d);
            site.kMax = std::max(site.kMax, d);
        }
        if (!s_subTickDeny.empty() && s_subTickDeny.count(pc))
            return 0;
        ++s_subTickStats.counters;
        return static_cast<int16_t>(d);
    }

    // The draw of a gated class: a sub-tick window when its object took its half step in this update.
    constexpr int kMaxSubTickDraws = 256;
    PS2Runtime::RecompiledFunction s_subTickDrawOrig[kMaxSubTickDraws] = {};

    template <int I>
    void subTickDraw(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const ObjectHalf *entry = nullptr;
        if (s_subTickOn && !s_tick && s_requested == 2u && !s_subTickEntry)
        {
            const auto found = s_subTickObjects.find(GPR_U32(ctx, 4));
            if (found != s_subTickObjects.end() && found->second.update == s_update)
            {
                const auto half = s_objectHalf.find(found->second.key);
                if (half != s_objectHalf.end() && half->second.tickUpdate == s_update - 1u)
                    entry = &half->second;
            }
        }
        if (entry && !s_subTickDeny.empty() && s_subTickDeny.count(s_subTickDrawAddress[I]))
            entry = nullptr;
        if (!entry)
        {
            s_subTickDrawOrig[I](rdram, ctx, runtime);
            return;
        }
        std::memset(g_subTickGpr, 0, sizeof(g_subTickGpr));
        std::memset(g_subTickFpr, 0, sizeof(g_subTickFpr));
        s_subTickEntry = entry;
        s_subTickObject = GPR_U32(ctx, 4);
        s_subTickRdram = rdram;
        g_subTickOn = true;
        ++s_subTickStats.windows;
        s_subTickDraw = s_subTickDrawAddress[I];
        s_subTickDrawOrig[I](rdram, ctx, runtime);
        g_subTickOn = false;
        s_subTickEntry = nullptr;
        std::memset(g_subTickGpr, 0, sizeof(g_subTickGpr));
        std::memset(g_subTickFpr, 0, sizeof(g_subTickFpr));
    }

    template <int... I>
    constexpr std::array<PS2Runtime::RecompiledFunction, sizeof...(I)> subTickDrawTable(std::integer_sequence<int, I...>)
    {
        return {&subTickDraw<I>...};
    }
    constexpr auto kSubTickDrawTrampolines = subTickDrawTable(std::make_integer_sequence<int, kMaxSubTickDraws>{});

    // 0x285C60 clears bit 0 of +0x18 before each update and the update of a world object sets it again (read by 0x27D460):
    // a skipped update keeps what the last tick left.
    std::unordered_map<uint64_t, bool> s_worldActive;
    // Broken crates and pots: objects of 0x27EBA0 keep a soft body at +0x170. Solver 0x289D30 runs on ticks, 0x289E20(body,
    // object + 0xC0) builds a matrix per piece from the nodes. Body: +0x14 timer, +0x18 pieces, +0x1C first piece (stride
    // 0x260). Piece: 8 nodes of stride 0x30 (position +0, velocity +0x10). Between ticks the nodes take half their velocity
    // and the matrices are rebuilt; the tick puts the exact positions back before the solver runs.
    PS2Runtime::RecompiledFunction s_softBodyMatrices = nullptr;
    std::unordered_map<uint64_t, std::vector<uint32_t>> s_softBodyHalf; // (address, exact value, half stepped value)

    void softBodyTick(uint8_t *rdram, uint64_t key)
    {
        const auto found = s_softBodyHalf.find(key);
        if (found == s_softBodyHalf.end())
            return;
        const std::vector<uint32_t> &written = found->second;
        for (size_t i = 0u; i + 2u < written.size(); i += 3u)
            if (FAST_READ32(written[i]) == written[i + 2u])
                FAST_WRITE32(written[i], written[i + 1u]);
        s_softBodyHalf.erase(found);
    }

    void softBodyHalfStep(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime, uint64_t key, uint32_t object)
    {
        const uint32_t body = FAST_READ32(object + 0x170u);
        if (body < 0x100000u || body >= 0x2000000u || s_softBodyHalf.count(key) != 0u)
            return;
        const uint32_t pieces = FAST_READ32(body + 0x1Cu);
        const int32_t count = static_cast<int32_t>(FAST_READ32(body + 0x18u));
        if (pieces < 0x100000u || pieces >= 0x2000000u || count <= 0 || count > 64 || static_cast<int16_t>(FAST_READ16(body + 0x14u)) < 0)
            return;
        std::vector<uint32_t> &written = s_softBodyHalf[key];
        for (int32_t piece = 0; piece < count; ++piece)
            for (uint32_t node = 0u; node < 0x180u; node += 0x30u)
                for (uint32_t c = 0u; c < 12u; c += 4u)
                {
                    const uint32_t address = pieces + static_cast<uint32_t>(piece) * 0x260u + node + c;
                    const uint32_t exact = FAST_READ32(address);
                    writeFloat(rdram, address, readFloat(rdram, address) + 0.5f * readFloat(rdram, address + 0x10u));
                    written.insert(written.end(), {address, exact, FAST_READ32(address)});
                }
        SET_GPR_U32(ctx, 4, body);
        SET_GPR_U32(ctx, 5, object + 0xC0u);
        callToReturn(s_softBodyMatrices, 0x289E20u, rdram, ctx, runtime);
        SET_GPR_U32(ctx, 4, object);
    }

    // Animated models of 0x27EBA0 objects (Metal Core, +0x88 model): 0x196EE0(model, 3) evaluates the pose at frame +0x18,
    // then adds step +0x1C, so a tick shows the frame it found. Between ticks the pose is evaluated for real at the middle of
    // the last step: 0x196EE0(model, 1), 0x190B00 local matrices, 0x190B90 world matrices at object + 0xD0.
    PS2Runtime::RecompiledFunction s_modelPose = nullptr;
    PS2Runtime::RecompiledFunction s_modelLocals = nullptr;
    PS2Runtime::RecompiledFunction s_modelWorld = nullptr;
    std::unordered_map<uint64_t, uint32_t> s_modelFrame;

    struct EffectModelPose
    {
        uint32_t update = 0xFFFFFFFFu, matrixUpdate = 0xFFFFFFFFu;
        float time = 0.0f, step = 0.0f;
        std::array<uint32_t, 16> matrix{};
    };
    std::unordered_map<uint32_t, EffectModelPose> s_effectModelPoses;
    PS2Runtime::RecompiledFunction s_effectModelUpdate = nullptr;
    PS2Runtime::RecompiledFunction s_effectModelDraw = nullptr;
    PS2Runtime::RecompiledFunction s_effectModelMatrix = nullptr;

    // Common model-effect helpers (SPN0 and every other caller of 0x2C3610/0x2C3660).
    // Flags 3 sample the native pose then advance its clock. Remember the sampled time, not the
    // advanced clock, and capture the root matrix subsequently supplied by the effect's updater.
    void effectModelUpdate60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_requested != 2u || s_gatedDepth == 0)
        {
            s_effectModelUpdate(rdram, ctx, runtime);
            return;
        }
        const uint32_t model = FAST_READ32(GPR_U32(ctx, 4) + 4u);
        // Debug: the same call entered again in one update means the caller unwound past a finished call.
        static uint32_t lastUpdate = 0xFFFFFFFFu, lastModel = 0u, lastRa = 0u, repeats = 0u;
        if (lastUpdate == s_update && lastModel == model && lastRa == GPR_U32(ctx, 31))
        {
            static int reports = 0;
            if (++repeats == 2u && ++reports <= 16)
                std::fprintf(stderr, "[trap:rerun] update %u model %x ra %x time %f\n", s_update, model, GPR_U32(ctx, 31),
                             readFloat(rdram, model + 0x18u));
        }
        else
            repeats = 0u;
        lastUpdate = s_update;
        lastModel = model;
        lastRa = GPR_U32(ctx, 31);
        const float before = readFloat(rdram, model + 0x18u);
        callToReturn(s_effectModelUpdate, sfexa_region::addr(0x2C3610u), rdram, ctx, runtime);
        EffectModelPose &pose = s_effectModelPoses[model];
        pose.update = s_update;
        pose.time = before;
        const float step = readFloat(rdram, model + 0x18u) - before;
        pose.step = step > 0.0f && step <= 4.0f ? step : 0.0f;
        // The call is finished: return to the caller. callToReturn puts back the entry pc, which the caller's
        // dispatch reads as a yield whenever a checkpoint fell inside the call (the unwind count moved). The
        // scheduler then re-entered 0x2C3610 from its start, and an update heavier than the checkpoint budget
        // (SPN0 model 0x191CE00) unwound and re-ran forever: field hang at frame 50091.
        ctx->pc = GPR_U32(ctx, 31);
    }

    // Model roots placed by gated updates: 0x190C70(model, root) sets every node's world matrix to its local matrix times
    // the root (PBOW rock projectiles: 0x1E4CA0 from update 0x1E4D80). The model lives outside the object, so
    // objectHalfStep moves the object but not what is drawn. The roots of the last two ticks are kept; between ticks the
    // model draw (0x1914B0) first places the nodes at the root extrapolated by half of the last tick's change.
    struct RootPose
    {
        uint32_t update = 0xFFFFFFFFu, prevUpdate = 0xFFFFFFFFu, halfUpdate = 0xFFFFFFFFu;
        std::array<float, 16> cur{}, prev{};
    };
    std::unordered_map<uint32_t, RootPose> s_rootPoses;
    bool s_rootHalfOn = true;
    bool s_rootReplay = false;
    uint32_t s_rootHalfDraws = 0u, s_poseHalfDraws = 0u;
    PS2Runtime::RecompiledFunction s_rootModelDraw = nullptr;
    // The skeletal pose of such a model advances in the same gated update: 0x196EE0(model, 3) evaluates the pose at
    // frame +0x18, then advances the frame (MGNM dark rays running along the ground: 0x2FAA60). Between ticks the
    // pose is evaluated at the frame half a tick on (0x196EE0(model, 1), locals 0x190B00) before the root is placed.
    struct PoseFrame
    {
        uint32_t update = 0xFFFFFFFFu;
        float before = 0.0f, step = 0.0f;
    };
    std::unordered_map<uint32_t, PoseFrame> s_poseFrames;

    bool rootGateAllowed(uint8_t *rdram)
    {
        if (s_outerGate < 0)
            return false;
        const uint32_t address = s_gatedAddress[s_outerGate];
        // World objects and warps have their own model half steps (modelHalfStep, warpHalfStep).
        if (address == 0x27EBA0u || address == 0x282990u)
            return false;
        return !worldObject(rdram, static_cast<uint32_t>(s_gateKey));
    }

    void effectModelMatrix60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t model = GPR_U32(ctx, 4);
        const auto found = s_effectModelPoses.find(model);
        const bool effectPose = found != s_effectModelPoses.end() && found->second.update == s_update;
        if (s_requested == 2u && s_tick && effectPose)
        {
            EffectModelPose &pose = found->second;
            std::memcpy(pose.matrix.data(), rdram + (GPR_U32(ctx, 5) & 0x1FFFFFFu), 0x40u);
            pose.matrixUpdate = s_update;
        }
        if (s_rootHalfOn && !s_rootReplay && s_requested == 2u)
        {
            const uint32_t root = GPR_U32(ctx, 5);
            if (s_tick && s_gatedDepth > 0 && !effectPose && (root >> 28) != 7u && (root & 0x1FFFFFFu) <= 0x1FFFFC0u &&
                rootGateAllowed(rdram))
            {
                RootPose &pose = s_rootPoses[model];
                if (pose.update != s_update)
                {
                    if (pose.update == s_update - 2u)
                    {
                        pose.prev = pose.cur;
                        pose.prevUpdate = pose.update;
                    }
                    else
                        pose.prevUpdate = 0xFFFFFFFFu;
                }
                std::memcpy(pose.cur.data(), rdram + (root & 0x1FFFFFFu), 0x40u);
                pose.update = s_update;
            }
            else
                s_rootPoses.erase(model); // placed by other code: not a gated motion
        }
        s_effectModelMatrix(rdram, ctx, runtime);
    }

    bool rootHalfMatrix(const RootPose &pose, std::array<float, 16> &half)
    {
        half = pose.cur;
        // Translation (row 3); a jump is not a motion.
        float jump = 0.0f;
        for (int c = 0; c < 3; ++c)
        {
            const float step = pose.cur[12 + c] - pose.prev[12 + c];
            jump += step * step;
            half[12 + c] = pose.cur[12 + c] + step * 0.5f;
        }
        if (!(jump <= 400.0f * 400.0f))
            return false;
        // Axes (rows 0..2): extrapolated, then given the extrapolated length so the half step does not shrink them.
        for (int r = 0; r < 3; ++r)
        {
            float lc = 0.0f, lp = 0.0f, dot = 0.0f, lh = 0.0f;
            for (int c = 0; c < 3; ++c)
            {
                const float a = pose.prev[r * 4 + c], b = pose.cur[r * 4 + c];
                lc += b * b;
                lp += a * a;
                dot += a * b;
                half[r * 4 + c] = b + (b - a) * 0.5f;
                lh += half[r * 4 + c] * half[r * 4 + c];
            }
            lc = std::sqrt(lc);
            lp = std::sqrt(lp);
            lh = std::sqrt(lh);
            if (!(lc > 1e-6f && lp > 1e-6f && lh > 1e-6f) || dot < 0.5f * lc * lp)
                return false; // turned by more than 60 degrees in a tick: not a smooth motion
            const float scale = (lc + (lc - lp) * 0.5f) / lh;
            for (int c = 0; c < 3; ++c)
                half[r * 4 + c] *= scale;
        }
        return true;
    }

    void modelPose60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t model = GPR_U32(ctx, 4);
        const bool record = s_rootHalfOn && !s_rootReplay && s_requested == 2u && s_tick && s_gatedDepth > 0 &&
                            (GPR_U32(ctx, 5) & 3u) == 3u && model >= 0x100000u && model < 0x2000000u && rootGateAllowed(rdram);
        const float before = record ? readFloat(rdram, model + 0x18u) : 0.0f;
        s_modelPose(rdram, ctx, runtime);
        if (record)
        {
            const float step = readFloat(rdram, model + 0x18u) - before;
            PoseFrame &frame = s_poseFrames[model];
            frame.update = s_update;
            frame.before = before;
            frame.step = step > 0.0f && step <= 4.0f ? step : 0.0f; // a wrap of the clip is not motion
        }
    }

    void rootHalfPlace(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_requested == 2u && !s_tick && !s_rootPoses.empty())
        {
            const uint32_t model = GPR_U32(ctx, 4);
            const auto found = s_rootPoses.find(model);
            if (found != s_rootPoses.end() && found->second.halfUpdate != s_update && s_update - found->second.update == 1u)
            {
                RootPose &pose = found->second;
                pose.halfUpdate = s_update;
                bool posed = false;
                const auto frame = s_poseFrames.find(model);
                if (frame != s_poseFrames.end() && frame->second.update == pose.update && frame->second.step > 0.0f)
                {
                    const R5900Context saved = *ctx;
                    const uint32_t exact = FAST_READ32(model + 0x18u);
                    writeFloat(rdram, model + 0x18u, frame->second.before + frame->second.step * 0.5f);
                    SET_GPR_U32(ctx, 4, model);
                    SET_GPR_U32(ctx, 5, 1u);
                    callToReturn(s_modelPose, 0x196EE0u, rdram, ctx, runtime);
                    FAST_WRITE32(model + 0x18u, exact);
                    SET_GPR_U32(ctx, 4, model);
                    callToReturn(s_modelLocals, 0x190B00u, rdram, ctx, runtime);
                    *ctx = saved;
                    posed = true;
                    ++s_poseHalfDraws;
                }
                std::array<float, 16> half;
                const bool moved = pose.update - pose.prevUpdate == 2u && rootHalfMatrix(pose, half);
                if (!moved)
                    half = pose.cur;
                if (moved || posed)
                {
                    const R5900Context saved = *ctx;
                    const uint32_t scratch = (GPR_U32(ctx, 29) - 0x40u) & ~0xFu;
                    const uint32_t scratchPhysical = scratch & 0x1FFFFFFu;
                    std::array<uint32_t, 16> previous{};
                    std::memcpy(previous.data(), rdram + scratchPhysical, 0x40u);
                    std::memcpy(rdram + scratchPhysical, half.data(), 0x40u);
                    SET_GPR_U32(ctx, 29, scratch - 0x10u);
                    SET_GPR_U32(ctx, 4, model);
                    SET_GPR_U32(ctx, 5, scratch);
                    s_rootReplay = true;
                    callToReturn(s_effectModelMatrix, 0x190C70u, rdram, ctx, runtime);
                    s_rootReplay = false;
                    std::memcpy(rdram + scratchPhysical, previous.data(), 0x40u);
                    *ctx = saved;
                    if (moved)
                        ++s_rootHalfDraws;
                }
            }
        }
    }

    void rootModelDraw60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        rootHalfPlace(rdram, ctx, runtime);
        s_rootModelDraw(rdram, ctx, runtime);
    }

    void rootPosesTick()
    {
        for (auto it = s_rootPoses.begin(); it != s_rootPoses.end();)
            it = s_update - it->second.update > 4u ? s_rootPoses.erase(it) : std::next(it);
        for (auto it = s_poseFrames.begin(); it != s_poseFrames.end();)
            it = s_update - it->second.update > 4u ? s_poseFrames.erase(it) : std::next(it);
    }

    // Ice ring of Cyrille (class 0x3D96E0, size 0x16F0, made by 0x1E73C0; update 0x1E7710, draw 0x1E7BC0). Its look is
    // a function of the integer tick time +0x16E4 (30 ticks): the sparkles and the centre glow take their alpha from
    // 0x1E7AB0(table, time), and the arc of 10 segments (0x1E77E0, called at 0x1E8048) shows segment i while 0 <= time - i < 5
    // with a fade of (time - i) / 5. Between ticks the draw runs at time + 0.5: the alphas are the mean of time and time + 1
    // and the segments (the same set) fade at (time - i + 0.5) / 5.
    constexpr uint32_t kIceUpdate = 0x1E7710u, kIceDraw = 0x1E7BC0u, kIceDrawEnd = 0x1E80C0u;
    constexpr uint32_t kIceAlpha = 0x1E7AB0u, kIceSegment = 0x1E77E0u, kIceSegmentRa = 0x1E8048u;
    bool s_iceHalfOn = true;
    std::unordered_map<uint32_t, uint32_t> s_iceTicked; // object -> update of its last gated tick
    uint32_t s_iceObject = 0u, s_iceUpdate = 0xFFFFFFFFu, s_iceSegments = 0u, s_iceHalfDraws = 0u;
    PS2Runtime::RecompiledFunction s_iceUpdateOrig = nullptr, s_iceDrawOrig = nullptr, s_iceAlphaOrig = nullptr,
                                   s_iceSegmentOrig = nullptr;

    void iceUpdate60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_tick)
            s_iceTicked[GPR_U32(ctx, 4)] = s_update;
        s_iceUpdateOrig(rdram, ctx, runtime);
    }

    void iceDraw60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        s_iceObject = 0u;
        const uint32_t object = GPR_U32(ctx, 4);
        if (s_iceHalfOn && s_requested == 2u && !s_tick && GPR_U32(ctx, 5) == 0x3EAu && object >= 0x100000u &&
            object < 0x2000000u && FAST_READ32(FAST_READ32(object + 0x24u)) == 0x16F0u)
        {
            const auto ticked = s_iceTicked.find(object);
            if (ticked != s_iceTicked.end() && s_update - ticked->second == 1u)
            {
                s_iceObject = object;
                s_iceUpdate = s_update;
                s_iceSegments = 0u;
                ++s_iceHalfDraws;
            }
        }
        s_iceDrawOrig(rdram, ctx, runtime);
    }

    bool iceActive(R5900Context *ctx)
    {
        const uint32_t ra = GPR_U32(ctx, 31);
        return s_iceObject != 0u && s_iceUpdate == s_update && ra >= kIceDraw && ra < kIceDrawEnd;
    }

    void iceAlpha60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (!iceActive(ctx))
        {
            s_iceAlphaOrig(rdram, ctx, runtime);
            return;
        }
        const R5900Context saved = *ctx;
        const uint32_t time = GPR_U32(ctx, 5);
        callToReturn(s_iceAlphaOrig, kIceAlpha, rdram, ctx, runtime);
        const uint32_t now = GPR_U32(ctx, 2);
        *ctx = saved;
        SET_GPR_U32(ctx, 5, time + 1u);
        callToReturn(s_iceAlphaOrig, kIceAlpha, rdram, ctx, runtime);
        const uint32_t next = GPR_U32(ctx, 2);
        *ctx = saved;
        SET_GPR_U32(ctx, 2, (now + next + 1u) / 2u);
        ctx->pc = GPR_U32(ctx, 31);
    }

    void iceSegment60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (iceActive(ctx) && GPR_U32(ctx, 31) == kIceSegmentRa)
        {
            const int32_t time = static_cast<int32_t>(FAST_READ32(s_iceObject + 0x16E4u));
            const int32_t segment = std::max(0, time - 4) + static_cast<int32_t>(s_iceSegments++);
            const float x = (static_cast<float>(time - segment) + 0.5f) / 5.0f;
            if (segment <= 9 && x > 0.0f && x < 1.0f)
            {
                const float y = 1.0f - x;
                const float fade = x * y * y * 3.0f + x * y * x * 3.0f * 0.75f;
                const float k = FAST_READ32(s_iceObject + 0x16E0u) == 1u ? 0.2f : 0.5f;
                const int alpha = std::min(255, std::max(0, static_cast<int>(fade * k * 255.0f)));
                SET_GPR_U32(ctx, 6, (GPR_U32(ctx, 6) & 0xFFFFFFu) | (static_cast<uint32_t>(alpha) << 24));
            }
        }
        s_iceSegmentOrig(rdram, ctx, runtime);
    }

    // Ribbon trails WHST (class 0x3D9CD0, size 0xB0, made by 0x1EF4B0; update 0x1EF840, draw 0x1EFD10 -> strip 0x1EFEB0),
    // e.g. the dark spell's trail. +0x88 is a model node (node 0x15 of the caster); +0x8C a history of +0x90 (10) samples
    // of 0xE0, newest first. A sample is the node's origin (+0xC0 = world row 3) and its normalized y axis (+0xD0 = row 1,
    // +0xDC = 1). Every tick the update shifts the history by one and samples the head; +0x98 samples are drawn (it grows
    // by one up to +0x90 - 1, shrinks by one while +0x9C fades). The strip is rebuilt from the samples at every draw.
    // Between ticks the strip is drawn at tick time + 0.5: head = the node now, then the samples of the last ticks, and the
    // tail halfway between this tick's tail and the next tick's. The history is put back after the strip is built.
    constexpr uint32_t kTrailUpdate = 0x1EF840u, kTrailStrip = 0x1EFEB0u;
    bool s_trailHalfOn = true;
    std::unordered_map<uint32_t, uint32_t> s_trailTicked;
    uint32_t s_trailHalfDraws = 0u;
    PS2Runtime::RecompiledFunction s_trailUpdateOrig = nullptr, s_trailStripOrig = nullptr;

    void trailUpdate60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_tick)
            s_trailTicked[GPR_U32(ctx, 4)] = s_update;
        s_trailUpdateOrig(rdram, ctx, runtime);
    }

    void trailStrip60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t object = GPR_U32(ctx, 4);
        const auto ticked = s_trailTicked.find(object);
        if (!s_trailHalfOn || s_requested != 2u || s_tick || ticked == s_trailTicked.end() || s_update - ticked->second != 1u ||
            object < 0x100000u || object >= 0x2000000u || FAST_READ32(FAST_READ32(object + 0x24u)) != 0xB0u)
        {
            s_trailStripOrig(rdram, ctx, runtime);
            return;
        }
        const uint32_t history = FAST_READ32(object + 0x8Cu);
        const uint32_t node = FAST_READ32(object + 0x88u);
        const int32_t capacity = static_cast<int32_t>(FAST_READ32(object + 0x90u));
        const int32_t drawn = static_cast<int32_t>(FAST_READ32(object + 0x98u));
        if (history < 0x100000u || history >= 0x2000000u || node < 0x100000u || node >= 0x2000000u || capacity < 3 ||
            capacity > 64 || drawn < 2 || drawn >= capacity)
        {
            s_trailStripOrig(rdram, ctx, runtime);
            return;
        }
        // The next tick's drawn count, as the update moves it (a fade starting on that tick is not known yet).
        const int32_t next = FAST_READ32(object + 0x9Cu) == 0u ? std::min(drawn + 1, capacity - 1) : drawn - 1;
        // Tail time in samples back from the newest one: now drawn - 1, next tick (next - 2) in today's indices.
        const int32_t twice = (drawn - 1) + (next - 2); // twice the tail index at half time
        const int32_t whole = twice >> 1;
        const bool mid = (twice & 1) != 0;
        const int32_t count = 1 + whole + 1 + (mid ? 1 : 0); // head now + samples 0..whole (+ midpoint)
        if (whole < 0 || count < 2 || count > capacity)
        {
            s_trailStripOrig(rdram, ctx, runtime);
            return;
        }
        constexpr uint32_t kSample = 0xE0u;
        std::vector<uint8_t> saved(static_cast<size_t>(capacity) * kSample);
        const uint32_t physical = history & 0x1FFFFFFu;
        std::memcpy(saved.data(), rdram + physical, saved.size());
        const uint32_t savedDrawn = FAST_READ32(object + 0x98u);
        std::vector<uint8_t> work(saved);
        // Samples 0..whole move one slot back.
        std::memmove(work.data() + kSample, saved.data(), static_cast<size_t>(whole + 1) * kSample);
        if (mid)
        {
            float a[8], b[8], m[8];
            std::memcpy(a, saved.data() + static_cast<size_t>(whole) * kSample + 0xC0u, sizeof(a));
            std::memcpy(b, saved.data() + static_cast<size_t>(whole + 1) * kSample + 0xC0u, sizeof(b));
            for (int i = 0; i < 8; ++i)
                m[i] = (a[i] + b[i]) * 0.5f;
            float len = std::sqrt(m[4] * m[4] + m[5] * m[5] + m[6] * m[6]);
            if (len > 1e-6f)
                for (int i = 4; i < 7; ++i)
                    m[i] /= len;
            m[3] = a[3];
            m[7] = 1.0f;
            std::memcpy(work.data() + static_cast<size_t>(whole + 2) * kSample + 0xC0u, m, sizeof(m));
        }
        // Head: the node now (world matrix at node + 0), as the update samples it.
        float world[16];
        std::memcpy(world, rdram + (node & 0x1FFFFFFu), sizeof(world));
        float head[8] = {world[12], world[13], world[14], world[15], world[4], world[5], world[6], 1.0f};
        const float axis = std::sqrt(head[4] * head[4] + head[5] * head[5] + head[6] * head[6]);
        if (!(axis > 1e-6f))
        {
            s_trailStripOrig(rdram, ctx, runtime);
            return;
        }
        for (int i = 4; i < 7; ++i)
            head[i] /= axis;
        std::memcpy(work.data() + 0xC0u, head, sizeof(head));
        std::memcpy(rdram + physical, work.data(), work.size());
        FAST_WRITE32(object + 0x98u, static_cast<uint32_t>(count));
        callToReturn(s_trailStripOrig, kTrailStrip, rdram, ctx, runtime);
        std::memcpy(rdram + physical, saved.data(), saved.size());
        FAST_WRITE32(object + 0x98u, savedDrawn);
        ++s_trailHalfDraws;
        ctx->pc = GPR_U32(ctx, 31);
    }

    // Dark ground rays (MDA1 / MDA3, class 0x43EAF0, update 0x2F9940; the ray engine 0x2FBDD0(ray = object + 0x70)).
    // On each tick the head moves along the ground and leaves one pillar sprite (ring of 16 at ray + 0x70, stride 0x30,
    // made by 0x2FB240: base +0x10, life +0x2C of 15, drawn by 0x319DC0) and one streak (ring of 16 at ray + 0x670,
    // stride 0x50, made by 0x2FB4D0: position +0x30, life +0x4C, drawn by 0x2FB710). One element per tick: the trail
    // front jumped 30 times a second. At native 60 the trail is emitted as at 60 Hz: every element is drawn together
    // with one half a tick older, halfway to the element of the tick before, and between ticks the newest one also
    // with one half a tick younger, half a step ahead. Each copy takes half the alpha, so the trail keeps its brightness.
    // Between ticks the newest elements are drawn as the tick left them (objectHalfStep takes a respawn for motion).
    constexpr uint32_t kRayEngine = sfexa_region::addr(0x2FBDD0u), kRayPillarDraw = sfexa_region::addr(0x319DC0u), kRayStreakDraw = sfexa_region::addr(0x2FB710u);
    constexpr uint32_t kRayPillars = 0x70u, kRayPillarSize = 0x30u, kRayStreaks = 0x670u, kRayStreakSize = 0x50u;
    constexpr int kRaySlots = 16;
    struct RayState
    {
        uint32_t update = 0xFFFFFFFFu, seq = 0u;
        uint32_t pillarSeq[kRaySlots] = {}, streakSeq[kRaySlots] = {};
        std::array<uint8_t, kRaySlots * kRayPillarSize> pillars{};
        std::array<uint8_t, kRaySlots * kRayStreakSize> streaks{};
    };
    std::unordered_map<uint32_t, RayState> s_rays;
    bool s_rayHalfOn = true;
    uint32_t s_rayCopies = 0u;
    PS2Runtime::RecompiledFunction s_rayEngineOrig = nullptr, s_rayPillarOrig = nullptr, s_rayStreakOrig = nullptr;

    void rayEngine60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t ray = GPR_U32(ctx, 4);
        if (!s_rayHalfOn || s_requested != 2u || s_gatedDepth == 0 || !s_tick || ray < 0x100000u || ray >= 0x1FFF000u)
        {
            s_rayEngineOrig(rdram, ctx, runtime);
            return;
        }
        int16_t pillarLife[kRaySlots];
        int32_t streakLife[kRaySlots];
        for (int i = 0; i < kRaySlots; ++i)
        {
            pillarLife[i] = static_cast<int16_t>(FAST_READ16(ray + kRayPillars + i * kRayPillarSize + 0x2Cu));
            streakLife[i] = static_cast<int32_t>(FAST_READ32(ray + kRayStreaks + i * kRayStreakSize + 0x4Cu));
        }
        s_rayEngineOrig(rdram, ctx, runtime);
        RayState &state = s_rays[ray];
        if (s_update - state.update != 2u)
        {
            state = RayState{};
            state.seq = 1u;
        }
        else
            ++state.seq;
        state.update = s_update;
        for (int i = 0; i < kRaySlots; ++i)
        {
            if (static_cast<int16_t>(FAST_READ16(ray + kRayPillars + i * kRayPillarSize + 0x2Cu)) == 15 && pillarLife[i] != 15)
                state.pillarSeq[i] = state.seq;
            if (static_cast<int32_t>(FAST_READ32(ray + kRayStreaks + i * kRayStreakSize + 0x4Cu)) == 15 && streakLife[i] != 15)
                state.streakSeq[i] = state.seq;
        }
        std::memcpy(state.pillars.data(), rdram + ((ray + kRayPillars) & 0x1FFFFFFu), state.pillars.size());
        std::memcpy(state.streaks.data(), rdram + ((ray + kRayStreaks) & 0x1FFFFFFu), state.streaks.size());
    }

    template <bool Pillar>
    void rayElement60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        PS2Runtime::RecompiledFunction orig = Pillar ? s_rayPillarOrig : s_rayStreakOrig;
        const uint32_t entry = Pillar ? kRayPillarDraw : kRayStreakDraw;
        const uint32_t element = GPR_U32(ctx, 4);
        constexpr uint32_t ring = Pillar ? kRayPillars : kRayStreaks;
        constexpr uint32_t size = Pillar ? kRayPillarSize : kRayStreakSize;
        constexpr uint32_t alpha = Pillar ? 0x23u : 0x43u; // colour alpha byte
        constexpr uint32_t base = Pillar ? 0x10u : 0x30u;  // where the element was left
        RayState *state = nullptr;
        int index = -1;
        if (s_rayHalfOn && s_requested == 2u && !s_rays.empty())
            for (auto &[ray, st] : s_rays)
            {
                const uint32_t offset = element - (ray + ring);
                if (offset < kRaySlots * size && offset % size == 0u && s_update - st.update <= 1u)
                {
                    state = &st;
                    index = static_cast<int>(offset / size);
                    break;
                }
            }
        if (!state)
        {
            orig(rdram, ctx, runtime);
            return;
        }
        const uint32_t *seqs = Pillar ? state->pillarSeq : state->streakSeq;
        const uint8_t *snap = Pillar ? state->pillars.data() : state->streaks.data();
        const uint32_t seq = seqs[index];
        const bool between = s_update - state->update == 1u;
        const bool newest = seq != 0u && seq == state->seq;
        int prev = -1;
        if (seq > 1u)
            for (int j = 0; j < kRaySlots; ++j)
                if (seqs[j] == seq - 1u)
                {
                    const uint8_t *e = snap + j * size;
                    int32_t life = 0;
                    if (Pillar)
                    {
                        int16_t l16;
                        std::memcpy(&l16, e + 0x2C, 2u);
                        life = l16;
                    }
                    else
                        std::memcpy(&life, e + 0x4C, 4u);
                    if (life >= 0)
                        prev = j;
                    break;
                }
        std::array<uint8_t, size> main{};
        if (between && newest)
            std::memcpy(main.data(), snap + index * size, size);
        else
            std::memcpy(main.data(), rdram + (element & 0x1FFFFFFu), size);
        float delta[3] = {};
        if (prev >= 0)
        {
            float a[3], b[3];
            std::memcpy(a, snap + index * size + base, sizeof(a));
            std::memcpy(b, snap + prev * size + base, sizeof(b));
            for (int c = 0; c < 3; ++c)
                delta[c] = (b[c] - a[c]) * 0.5f;
            if (!(delta[0] * delta[0] + delta[1] * delta[1] + delta[2] * delta[2] <= 200.0f * 200.0f))
                prev = -1; // not a step of the head
        }
        // Copy moved by k half steps toward the element of the tick before (pillar: position +0 and base +0x10).
        const auto shifted = [&](float k)
        {
            std::array<uint8_t, size> copy = main;
            const uint32_t fields[2] = {Pillar ? 0u : 0x30u, Pillar ? 0x10u : 0x30u};
            for (int f = 0; f < (Pillar ? 2 : 1); ++f)
            {
                float v[3];
                std::memcpy(v, copy.data() + fields[f], sizeof(v));
                for (int c = 0; c < 3; ++c)
                    v[c] += delta[c] * k;
                std::memcpy(copy.data() + fields[f], v, sizeof(v));
            }
            return copy;
        };
        if (prev >= 0)
            main[alpha] = static_cast<uint8_t>((main[alpha] + 1u) >> 1);
        std::vector<std::array<uint8_t, size>> copies{main};
        if (prev >= 0)
        {
            copies.push_back(shifted(1.0f)); // half a tick older, halfway back
            if (between && newest)
                copies.push_back(shifted(-1.0f)); // half a tick younger, half a step ahead
        }
        const R5900Context saved = *ctx;
        const uint32_t ra = GPR_U32(ctx, 31);
        const uint32_t scratch = (GPR_U32(ctx, 29) - 0x100u) & ~0xFu;
        std::array<uint8_t, size> previous{};
        std::memcpy(previous.data(), rdram + (scratch & 0x1FFFFFFu), size);
        for (const auto &copy : copies)
        {
            std::memcpy(rdram + (scratch & 0x1FFFFFFu), copy.data(), size);
            *ctx = saved;
            SET_GPR_U32(ctx, 29, scratch - 0x10u);
            SET_GPR_U32(ctx, 4, scratch);
            callToReturn(orig, entry, rdram, ctx, runtime);
        }
        std::memcpy(rdram + (scratch & 0x1FFFFFFu), previous.data(), size);
        s_rayCopies += static_cast<uint32_t>(copies.size() - 1u);
        *ctx = saved;
        ctx->pc = ra;
    }

    void iceTick()
    {
        for (auto it = s_rays.begin(); it != s_rays.end();)
            it = s_update - it->second.update > 4u ? s_rays.erase(it) : std::next(it);
        for (auto it = s_iceTicked.begin(); it != s_iceTicked.end();)
            it = s_update - it->second > 4u ? s_iceTicked.erase(it) : std::next(it);
        for (auto it = s_trailTicked.begin(); it != s_trailTicked.end();)
            it = s_update - it->second > 4u ? s_trailTicked.erase(it) : std::next(it);
    }

    void effectModelDraw60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t block = GPR_U32(ctx, 4);
        const uint32_t model = FAST_READ32(block + 4u);
        const auto found = s_effectModelPoses.find(model);
        if (s_requested == 2u && !s_tick && found != s_effectModelPoses.end() &&
            s_update - found->second.update == 1u && found->second.matrixUpdate == found->second.update &&
            found->second.step > 0.0f)
        {
            const EffectModelPose pose = found->second;
            const R5900Context saved = *ctx;
            const uint32_t exact = FAST_READ32(model + 0x18u);
            const uint32_t scratch = GPR_U32(ctx, 29) - 0x40u;
            const uint32_t scratchPhysical = scratch & 0x1FFFFFFu;
            std::array<uint32_t, 16> previous{};
            std::memcpy(previous.data(), rdram + scratchPhysical, 0x40u);
            std::memcpy(rdram + scratchPhysical, pose.matrix.data(), 0x40u);
            SET_GPR_U32(ctx, 29, scratch);
            writeFloat(rdram, model + 0x18u, pose.time + pose.step * 0.5f);
            SET_GPR_U32(ctx, 4, model);
            SET_GPR_U32(ctx, 5, 1u);
            callToReturn(s_modelPose, 0x196EE0u, rdram, ctx, runtime);
            FAST_WRITE32(model + 0x18u, exact);
            SET_GPR_U32(ctx, 4, model);
            callToReturn(s_modelLocals, 0x190B00u, rdram, ctx, runtime);
            SET_GPR_U32(ctx, 4, model);
            SET_GPR_U32(ctx, 5, scratch);
            callToReturn(s_modelWorld, 0x190B90u, rdram, ctx, runtime);
            std::memcpy(rdram + scratchPhysical, previous.data(), 0x40u);
            *ctx = saved;
        }
        s_effectModelDraw(rdram, ctx, runtime);
    }

    void modelHalfStep(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime, uint64_t key, uint32_t object)
    {
        const uint32_t model = FAST_READ32(object + 0x88u);
        if (model < 0x100000u || model >= 0x2000000u)
            return;
        const uint32_t control = FAST_READ32(model + 0xCu);
        if ((control & 0xFFu) != 2u || (control & 0x200u) != 0u || FAST_READ32(model + 4u) == 0u)
            return;
        const uint32_t exact = FAST_READ32(model + 0x18u);
        const auto last = s_modelFrame.find(key);
        if (last == s_modelFrame.end())
        {
            s_modelFrame[key] = exact;
            return;
        }
        float before, frame;
        std::memcpy(&before, &last->second, 4u);
        std::memcpy(&frame, &exact, 4u);
        last->second = exact;
        const float step = frame - before;
        // A wrap of the clip is not motion.
        if (step == 0.0f || step != step || std::fabs(step) > 4.0f)
            return;
        writeFloat(rdram, model + 0x18u, before + step * 0.5f);
        SET_GPR_U32(ctx, 4, model);
        SET_GPR_U32(ctx, 5, 1u);
        callToReturn(s_modelPose, 0x196EE0u, rdram, ctx, runtime);
        FAST_WRITE32(model + 0x18u, exact);
        SET_GPR_U32(ctx, 4, model);
        callToReturn(s_modelLocals, 0x190B00u, rdram, ctx, runtime);
        SET_GPR_U32(ctx, 4, model);
        SET_GPR_U32(ctx, 5, object + 0xD0u);
        callToReturn(s_modelWorld, 0x190B90u, rdram, ctx, runtime);
        SET_GPR_U32(ctx, 4, object);
    }

    bool worldObject(uint8_t *rdram, uint32_t object)
    {
        const uint32_t worldClass = FAST_READ32(object);
        return worldClass == sfexa_region::addr(0x437220u) || worldClass == sfexa_region::addr(0x4372B0u) || worldClass == sfexa_region::addr(0x437520u) || worldClass == sfexa_region::addr(0x4371B0u) ||
               worldClass == sfexa_region::addr(0x4371E0u) || worldClass == sfexa_region::addr(0x437630u) || worldClass == sfexa_region::addr(0x4375D0u);
    }

    // The four model-based warp variants share the appearance ramp 0x282680: approach the active
    // flag by 1/12 per tick. Their model matrices live outside the object, so objectHalfStep cannot
    // update the visible appearance. Re-evaluate the game's own rotation/scale builder at a native
    // half ramp step, including the squared ramp used by variants 0x55/0x56. Never advance the clip.
    PS2Runtime::RecompiledFunction s_warpActive = nullptr;
    PS2Runtime::RecompiledFunction s_warpMatrices = nullptr;
    void warpHalfStep(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime, uint64_t key, uint32_t object)
    {
        if (FAST_READ32(object) != sfexa_region::addr(0x4372B0u))
            return;
        const uint16_t kind = FAST_READ16(object + 0x130u);
        if (kind < 0x53u || kind > 0x56u || FAST_READ32(object + 0x128u) == 0u || FAST_READ32(object + 0x10Cu) == 0u)
            return;
        const auto found = s_objectHalf.find(key);
        if (found == s_objectHalf.end() || s_update - found->second.tickUpdate != 1u)
            return;
        ObjectHalf &entry = found->second;
        const uint32_t fadeAddress = object + 0x150u;
        uint32_t exact = FAST_READ32(fadeAddress);
        size_t saved = entry.written.size();
        for (size_t i = 0u; i + 2u < entry.written.size(); i += 3u)
            if (entry.written[i] == fadeAddress)
            {
                exact = entry.written[i + 1u];
                saved = i;
                break;
            }
        float fade;
        std::memcpy(&fade, &exact, 4u);
        SET_GPR_U32(ctx, 4, object);
        callToReturn(s_warpActive, 0x2832F0u, rdram, ctx, runtime);
        const float target = GPR_U32(ctx, 2) != 0u ? 1.0f : 0.0f;
        const float delta = FPU_SUB_S(target, fade);
        const float halfRate = FPU_MUL_S(0.0833333358168602f, 0.5f);
        const float half = std::fabs(delta) < halfRate ? target : FPU_ADD_S(fade, delta < 0.0f ? -halfRate : halfRate);
        uint32_t halfBits;
        std::memcpy(&halfBits, &half, 4u);
        if (saved < entry.written.size())
            entry.written[saved + 2u] = halfBits;
        else if (halfBits != exact)
            entry.written.insert(entry.written.end(), {fadeAddress, exact, halfBits});
        FAST_WRITE32(fadeAddress, halfBits);
        if (halfBits != exact)
        {
            const uint32_t time = FAST_READ32(object + 0x154u);
            if (kind >= 0x55u)
                writeFloat(rdram, fadeAddress, FPU_MUL_S(half, half));
            SET_GPR_U32(ctx, 4, object);
            SET_GPR_U32(ctx, 5, 2u);
            callToReturn(s_warpMatrices, 0x2827C0u, rdram, ctx, runtime);
            FAST_WRITE32(object + 0x154u, time);
            FAST_WRITE32(fadeAddress, halfBits);
        }
        SET_GPR_U32(ctx, 4, object);
    }

    // Field HUD update 0x2A7590 (its draw is 0x2A7630, called separately) counts updates in all its parts: eases toward a
    // target by a fixed rate (0x2743D0), fades, message timers, blinks, halo pulses. Run every update at 60 fps, all of
    // them ran at double speed. It is gated like the effect updates (the game's own tick, so every timer and blink has
    // its 30 fps length); between ticks its state takes half of the last tick's change, as objectHalfStep does for effect
    // objects, so eases, fades and pulses still move at every update. Counters and jumps stay at the tick's values.
    struct HudRange
    {
        uint32_t start, end;
    };
    constexpr HudRange kHudRanges[] = {
        {sfexa_region::addr(0x4D3E90u), sfexa_region::addr(0x4D4280u)}, // part states 0x4D3E90 (8 fades), 0x4D3ED0 (11 slots), 0x4D4090.., 0x4D40C0, 0x4D4160, 0x4D4250, 0x4D4270
        {sfexa_region::addr(0x4D9240u), sfexa_region::addr(0x4D9250u)}, // 0x2E3360
        {sfexa_region::addr(0x4D9988u), sfexa_region::addr(0x4D9994u)}, // fortress gauge 0x33F6E0: slide, flash colour
    };
    struct HudHalf
    {
        uint32_t tickUpdate = 0xFFFFFFFFu;
        bool hasPrevious = false;
        std::vector<uint32_t> before, previous;
        std::vector<uint32_t> written; // (address, exact value, half stepped value)
    };
    HudHalf s_hudHalf;

    uint32_t hudWords()
    {
        uint32_t words = 0u;
        for (const HudRange &r : kHudRanges)
            words += (r.end - r.start) / 4u;
        return words;
    }

    template <typename F>
    void hudForEach(F &&f)
    {
        uint32_t i = 0u;
        for (const HudRange &r : kHudRanges)
            for (uint32_t a = r.start; a < r.end; a += 4u)
                f(i++, a);
    }

    void hudHalfTick(uint8_t *rdram)
    {
        HudHalf &h = s_hudHalf;
        for (size_t i = 0u; i + 2u < h.written.size(); i += 3u)
            if (FAST_READ32(h.written[i]) == h.written[i + 2u])
                FAST_WRITE32(h.written[i], h.written[i + 1u]);
        h.written.clear();
        h.hasPrevious = s_update - h.tickUpdate == 2u;
        h.previous.swap(h.before);
        h.before.resize(hudWords());
        hudForEach([&](uint32_t i, uint32_t a) { h.before[i] = FAST_READ32(a); });
        h.tickUpdate = s_update;
    }

    void hudHalfStep(uint8_t *rdram)
    {
        HudHalf &h = s_hudHalf;
        if (s_update - h.tickUpdate != 1u || !h.written.empty() || h.before.size() != hudWords())
            return;
        hudForEach([&](uint32_t i, uint32_t a) {
            const uint32_t now = FAST_READ32(a);
            if (now == h.before[i])
                return;
            uint32_t half = 0u;
            float value;
            if (!h.hasPrevious || !angleMotion(h.previous[i], h.before[i], now, half))
            {
                if (!floatMotion(h.before[i], now, value))
                    return;
                // Fades and scales ease into 0..1 and stop there: the half step past the last one must not overshoot.
                float from, to;
                std::memcpy(&from, &h.before[i], 4u);
                std::memcpy(&to, &now, 4u);
                if (from >= 0.0f && from <= 1.0f && to >= 0.0f && to <= 1.0f)
                    value = std::min(1.0f, std::max(0.0f, value));
                std::memcpy(&half, &value, 4u);
            }
            h.written.insert(h.written.end(), {a, now, half});
            FAST_WRITE32(a, half);
        });
    }

    template <int I>
    void gated(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_gatedDepth > 0)
        {
            s_gatedOrig[I](rdram, ctx, runtime);
            return;
        }
        const uint64_t key = (static_cast<uint64_t>(I) << 32) | GPR_U32(ctx, 4);
        if (!s_tick)
        {
            if (s_replayGate == I)
            {
                s_replayGate = -1;
                Frame frame{};
                frame.fix = Fix::Skipped;
                callFramed(s_yesNoDraw, frame, rdram, ctx, runtime);
                return;
            }
            particleHalfStepGated(rdram, key);
            if (s_requested == 2u && s_gatedAddress[I] == 0x2A7590u)
                hudHalfStep(rdram);
            if (s_requested == 2u)
                objectHalfStep(rdram, key, GPR_U32(ctx, 4), s_gatedAddress[I]);
            if (s_requested == 2u && s_gatedAddress[I] == 0x282990u)
                warpHalfStep(rdram, ctx, runtime, key, GPR_U32(ctx, 4));
            if (s_requested == 2u && s_gatedAddress[I] == 0x27EBA0u)
            {
                softBodyHalfStep(rdram, ctx, runtime, key, GPR_U32(ctx, 4));
                modelHalfStep(rdram, ctx, runtime, key, GPR_U32(ctx, 4));
            }
            if (worldObject(rdram, GPR_U32(ctx, 4)) && s_worldActive[key])
                FAST_WRITE16(GPR_U32(ctx, 4) + 0x18u, static_cast<uint16_t>(FAST_READ16(GPR_U32(ctx, 4) + 0x18u) | 1u));
            if (s_requested == 2u)
            {
                if (const auto it = s_gateGridEntries.find(key); it != s_gateGridEntries.end() && it->second.tickUpdate + 1u == s_update)
                    for (uint32_t entryPtr : it->second.entries)
                        gridInsert60(rdram, entryPtr);
            }
            SET_GPR_U32(ctx, 2, 0u);
            ctx->pc = GPR_U32(ctx, 31);
            return;
        }
        if (const auto it = s_gateGridEntries.find(key); it != s_gateGridEntries.end())
        {
            it->second.entries.clear();
            it->second.tickUpdate = 0xFFFFFFFFu;
        }
        if (s_requested == 2u)
            objectHalfTick(rdram, key, GPR_U32(ctx, 4), s_gatedAddress[I]);
        if (s_requested == 2u && s_gatedAddress[I] == 0x2A7590u)
            hudHalfTick(rdram);
        softBodyTick(rdram, key);
        s_gateKey = key;
        s_outerGate = I;
        ++s_gatedDepth;
        Frame frame{};
        frame.fix = Fix::Gate;
        if (s_padEdges || s_padRepeats)
        {
            if (const uint32_t pad = padPressedAddress(rdram))
            {
                frame.addr[0] = pad;
                frame.bits[0] = FAST_READ32(pad);
                frame.bits[1] = frame.bits[0] | s_padEdges;
                FAST_WRITE32(pad, frame.bits[1]);
                frame.addr[1] = pad + 8u;
                frame.extra[0] = FAST_READ32(pad + 8u);
                frame.extra[1] = frame.extra[0] | s_padRepeats;
                FAST_WRITE32(pad + 8u, frame.extra[1]);
            }
        }
        const uint32_t object = GPR_U32(ctx, 4);
        callFramed(s_gatedOrig[I], frame, rdram, ctx, runtime);
        if (worldObject(rdram, object))
            s_worldActive[key] = (FAST_READ16(object + 0x18u) & 1u) != 0u;
    }

    template <int... I>
    constexpr std::array<PS2Runtime::RecompiledFunction, sizeof...(I)> gatedTable(std::integer_sequence<int, I...>)
    {
        return {&gated<I>...};
    }
    constexpr auto kGatedTrampolines = gatedTable(std::make_integer_sequence<int, kMaxGated>{});

    void gateFunction(PS2Runtime &runtime, uint32_t address)
    {
        static int used = 0;
        const PS2Runtime::RecompiledFunction orig = runtime.lookupFunction(address);
        if (!orig || used >= kMaxGated)
        {
            std::fprintf(stderr, "[sfexa] 60 fps: cannot gate 0x%x\n", address);
            return;
        }
        s_gatedOrig[used] = orig;
        s_gatedAddress[used] = address;
        install(runtime, address, kGatedTrampolines[used++]);
    }

    // 0x1F7060 CharaAttackMove(chara, attack): moves attack data +0x84 * motion speed (chara+0x20 -> +0x1C) *
    // chara+0x554 per update with sub-stepped collision. The motion speed is scaled for the call like in
    // the motion advance, so the move per second and per motion frame stays the game's.
    PS2Runtime::RecompiledFunction s_attackMove = nullptr;
    void attackMove60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t motion = FAST_READ32(ADD32(GPR_U32(ctx, 4), 0x20u));
        callScaled(s_attackMove, motion ? motion + 0x1Cu : 0u, rdram, ctx, runtime);
    }

    // 0x1D2800 gives every character its distance per update, and the movers below walk it on each update. They also compare
    // that distance with the motion's thresholds to pick walk or run and derive the motion speed from it, so the speed
    // stays and only the position change is halved.
    // 0x1F8280 CharaWalk(chara, target, a2, a3, f12 = arrival distance): enemies and NPCs, sub-stepped collision.
    PS2Runtime::RecompiledFunction s_charaWalk = nullptr;
    void charaWalk60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (effectiveStep(rdram, ctx) >= s_requested)
        {
            s_charaWalk(rdram, ctx, runtime);
            return;
        }
        Frame frame{};
        frame.fix = Fix::HalfMove;
        frame.addr[0] = ADD32(GPR_U32(ctx, 4), 0x520u);
        for (uint32_t i = 0u; i < 3u; ++i)
            frame.value[i] = readFloat(rdram, frame.addr[0] + i * 4u);
        callFramed(s_charaWalk, frame, rdram, ctx, runtime);
    }

    // 0x1AB810 VectorAdd(out, a, b), a leaf. The player's movers (0x1C1D60 stick run, 0x1CC870) add their move to the position
    // with it; only these two calls take half of b. 0x1BFE30 too, but its last step lands on the target (b shorter than the
    // step +0x600) and stays whole.
    PS2Runtime::RecompiledFunction s_vectorAdd = nullptr;
    void vectorAdd60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t ra = GPR_U32(ctx, 31);
        if ((ra != 0x1C24D8u && ra != 0x1CCA2Cu && ra != 0x1BFED8u) || effectiveStep(rdram, ctx) >= s_requested)
        {
            s_vectorAdd(rdram, ctx, runtime);
            return;
        }
        const uint32_t b = GPR_U32(ctx, 6);
        if (ra == 0x1BFED8u)
        {
            const float step = readFloat(rdram, GPR_U32(ctx, 4) - 0x520u + 0x600u);
            const float x = readFloat(rdram, b);
            const float z = readFloat(rdram, b + 8u);
            if (x * x + z * z < step * step * 0.99f)
            {
                s_vectorAdd(rdram, ctx, runtime);
                return;
            }
        }
        const uint32_t saved[3] = {FAST_READ32(b), FAST_READ32(b + 4u), FAST_READ32(b + 8u)};
        for (uint32_t i = 0u; i < 3u; ++i)
            writeFloat(rdram, b + i * 4u, readFloat(rdram, b + i * 4u) * 0.5f);
        s_vectorAdd(rdram, ctx, runtime);
        for (uint32_t i = 0u; i < 3u; ++i)
            FAST_WRITE32(b + i * 4u, saved[i]);
    }

    // 0x1AD070 PadReplay(pad): in replay mode (0x4936C0 == 2) every call copies the next 0x20-byte record of the buffer
    // 0x4936CC (index 0x4936C4, count 0x4936C8) over the pad state +0x13C of slot 0; tutorial demonstrations play the
    // player's input this way. Records advance on ticks only; between them the held buttons and stick stay, edges do not.
    PS2Runtime::RecompiledFunction s_padReplay = nullptr;
    void padReplay60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_tick || FAST_READ8(sfexa_region::addr(0x4936C0u)) != 2u || GPR_U32(ctx, 4) != sfexa_region::addr(0x493700u))
        {
            s_padReplay(rdram, ctx, runtime);
            return;
        }
        const uint32_t index = FAST_READ32(sfexa_region::addr(0x4936C4u));
        const uint32_t record = FAST_READ32(sfexa_region::addr(0x4936CCu)) + (index ? index - 1u : 0u) * 0x20u;
        const uint32_t pad = sfexa_region::addr(0x493700u) + 0x13Cu;
        for (uint32_t i = 0u; i < 0x20u; i += 4u)
            FAST_WRITE32(pad + i, (i == 0u || i == 8u || !index) ? 0u : FAST_READ32(record + i));
        SET_GPR_U32(ctx, 2, 1u);
        ctx->pc = GPR_U32(ctx, 31);
    }

    // Spawners of gated object classes called by per-update code (void, nothing but the new object): the game re-creates
    // the object every frame with a life of a few frames, counted by its gated update in ticks. Spawned at every
    // update, twice as many copies live and their number changes between updates (3 / 2 / 3 / 2), so stacked glow
    // flickers at 60 Hz. Spawning stays at the game's tick, as for particles (0x274A90). Find more with
    // PS2X_60FPS_FX30=1: "[fxspawn]" lists gated classes created between ticks and by whom.
    constexpr uint32_t kTickSpawners[] = {
        0x1CC800u, // charge gauge of 0x1CCCD0 (class 0x3D7E40: draw 0x1CC550, life 2 in 0x1CC720)
    };
    constexpr int kMaxTickSpawners = 4;
    PS2Runtime::RecompiledFunction s_tickSpawnerOrig[kMaxTickSpawners] = {};

    template <int I>
    void tickSpawner(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_requested != 2u || s_tick || s_gatedDepth > 0)
        {
            s_tickSpawnerOrig[I](rdram, ctx, runtime);
            return;
        }
        ctx->pc = GPR_U32(ctx, 31);
    }
    constexpr PS2Runtime::RecompiledFunction kTickSpawnerTrampolines[kMaxTickSpawners] = {
        &tickSpawner<0>, &tickSpawner<1>, &tickSpawner<2>, &tickSpawner<3>};
    static_assert(sizeof(kTickSpawners) / sizeof(kTickSpawners[0]) <= kMaxTickSpawners, "raise kMaxTickSpawners");

    // Debug (PS2X_60FPS_FX30): 0x1A8860 ObjectCreate(list, tag, descriptor {size, init, update, message, draw}, ...).
    PS2Runtime::RecompiledFunction s_fxObjectCreate = nullptr;
    std::unordered_map<uint64_t, uint32_t> s_fxSpawns;
    // Every creation per report window: descriptor -> {tag, count, created between ticks}.
    struct FxObj
    {
        uint32_t tag = 0u, count = 0u, between = 0u;
    };
    std::map<uint32_t, FxObj> s_fxObjs;
    void fxObjectCreate60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        {
            FxObj &o = s_fxObjs[GPR_U32(ctx, 6)];
            o.tag = GPR_U32(ctx, 5);
            ++o.count;
            o.between += (s_requested == 2u && !s_tick) ? 1u : 0u;
        }
        if (s_requested == 2u && !s_tick && s_gatedDepth == 0)
        {
            const uint32_t desc = GPR_U32(ctx, 6), update = FAST_READ32(desc + 8u), ra = GPR_U32(ctx, 31);
            bool gatedClass = false;
            for (int i = 0; i < kMaxGated && s_gatedAddress[i]; ++i)
                gatedClass |= s_gatedAddress[i] == update;
            if (gatedClass)
            {
                uint32_t &n = s_fxSpawns[(static_cast<uint64_t>(desc) << 32) | ra];
                if (n++ == 0u)
                    std::fprintf(stderr, "[fxspawn] gated class 0x%x (update 0x%x) created between ticks, ra 0x%x, update %u\n",
                                 desc, update, ra, s_update);
            }
        }
        s_fxObjectCreate(rdram, ctx, runtime);
    }

    // 0x1D9B00 charge time for a skill: 0x1CCCD0 counts block +0x34 up to it per update and the fire / HUD code compare
    // with it, so the limit doubles at 60 updates per second; the equality check that starts the charged effect
    // still fires once.
    PS2Runtime::RecompiledFunction s_chargeTime = nullptr;
    void chargeTime60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_requested != 2u)
        {
            s_chargeTime(rdram, ctx, runtime);
            return;
        }
        Frame frame{};
        frame.fix = Fix::DoubleResult;
        callFramed(s_chargeTime, frame, rdram, ctx, runtime);
    }

    // Functions with down counters checked against zero: between ticks their value stays. The check may pass up to
    // half a tick early, but it never runs twice for one value of the counter.
    struct Held
    {
        uint32_t address;
        int reg; // argument register with the character
        uint32_t offset[2];
        uint32_t bytes[2];
    };
    constexpr Held kHeld[] = {
        {0x1C6EA0u, 5, {0x788u, 0x4A4u}, {4u, 2u}}, // down state timers of the block chara+0x780
        {0x1F7640u, 4, {0x6B0u, 0u}, {4u, 0u}},     // attack homing frames
    };
    constexpr int kMaxHeld = 8;
    PS2Runtime::RecompiledFunction s_heldOrig[kMaxHeld] = {};
    Held s_heldSpec[kMaxHeld] = {};

    template <int I>
    void held(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_requested != 2u || s_tick || s_gatedDepth > 0)
        {
            s_heldOrig[I](rdram, ctx, runtime);
            return;
        }
        const uint32_t base = GPR_U32(ctx, s_heldSpec[I].reg);
        Frame frame{};
        frame.fix = Fix::Held;
        for (int i = 0; i < 2; ++i)
        {
            if (!s_heldSpec[I].offset[i])
                continue;
            frame.addr[i] = ADD32(base, s_heldSpec[I].offset[i]);
            frame.extra[i] = s_heldSpec[I].bytes[i];
            frame.bits[i] = s_heldSpec[I].bytes[i] == 2u ? FAST_READ16(frame.addr[i]) : FAST_READ32(frame.addr[i]);
        }
        callFramed(s_heldOrig[I], frame, rdram, ctx, runtime);
    }

    template <int... I>
    constexpr std::array<PS2Runtime::RecompiledFunction, sizeof...(I)> heldTable(std::integer_sequence<int, I...>)
    {
        return {&held<I>...};
    }
    constexpr auto kHeldTrampolines = heldTable(std::make_integer_sequence<int, kMaxHeld>{});

    // 0x1C6040 CharaPhysics(a0, chara): when chara+0x5B6 == 2, block P = chara+0x720 integrates per update:
    //   vy (+0x34) -= gravity (+0x18); y += vy (ground / wall collision, sub-stepped); vy *= damping (+0x1C);
    //   x/z += direction (+0x30 / +0x38) * speed (+0x14), speed *= 0.93 when on the ground.
    // At 60 updates per second the velocities keep the game's per-tick values and change once per tick (on
    // the tick update, with the game's own gravity / damping / friction); each update moves by half of the
    // tick's displacement through the same collision code. Positions and velocities at every tick equal the
    // 30 fps ones.
    PS2Runtime::RecompiledFunction s_charaPhysics = nullptr;
    void charaPhysics60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t chara = GPR_U32(ctx, 5);
        const uint32_t step = effectiveStep(rdram, ctx);
        if (step >= s_requested || s_requested != 2u || FAST_READ16(chara + 0x5B6u) != 2u)
        {
            s_charaPhysics(rdram, ctx, runtime);
            return;
        }
        const uint32_t p = chara + 0x720u;
        Frame frame{};
        frame.fix = Fix::Physics;
        frame.addr[0] = p;
        frame.bits[0] = FAST_READ32(p + 0x18u);
        frame.bits[1] = FAST_READ32(p + 0x1Cu);
        frame.value[0] = readFloat(rdram, p + 0x18u);
        frame.value[1] = readFloat(rdram, p + 0x1Cu);
        frame.value[2] = readFloat(rdram, p + 0x34u);
        frame.value[3] = readFloat(rdram, p + 0x14u);
        // Half of this tick's vertical move (vy - gravity) with no gravity / damping inside the call.
        frame.value[4] = (frame.value[2] - frame.value[0]) * 0.5f;
        frame.value[5] = frame.value[3] * 0.5f;
        frame.extra[0] = FAST_READ32(p + 0xCu);
        frame.extra[1] = FAST_READ32(p + 0x10u);
        frame.extra[2] = FAST_READ32(p + 0x20u);
        writeFloat(rdram, p + 0x18u, 0.0f);
        writeFloat(rdram, p + 0x1Cu, 1.0f);
        writeFloat(rdram, p + 0x34u, frame.value[4]);
        writeFloat(rdram, p + 0x14u, frame.value[5]);
        callFramed(s_charaPhysics, frame, rdram, ctx, runtime);
    }

    // Dying characters. The death timer +0x4A4 (halfword, 0 down to -0x74; 0x1D05D0 returns -timer) counts down in
    // 0x1C6EA0, held between ticks (kHeld), so it steps once per tick. The character draw 0x1C48E0 fades with
    // 1 - (t - 0x5A) / 15 for t in 0x5A..0x68 (times alpha +0x814) and stops drawing above 0x68: the fade stepped
    // at 30. Between ticks the draw now uses t + 0.5. (0x1D1430 also decrements it for a dead character with +0x811
    // set; never between ticks in trap run 041058.)
    PS2Runtime::RecompiledFunction s_charaDraw = nullptr;
    bool s_deathHalfOn = true;
    uint32_t s_deathHalfDraws = 0u;
    bool charaDead(uint8_t *rdram, uint32_t chara)
    {
        return static_cast<int32_t>(FAST_READ32(chara + 0x494u)) < 1;
    }
    float deathFade(float t)
    {
        return t > 89.0f ? 1.0f - (t - 90.0f) / 15.0f : 1.0f;
    }
    void charaDraw60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t chara = GPR_U32(ctx, 4);
        if (s_requested != 2u || s_tick || !s_deathHalfOn || !FAST_READ32(chara + 0x20u) || !charaDead(rdram, chara))
        {
            s_charaDraw(rdram, ctx, runtime);
            return;
        }
        const int t = -static_cast<int>(static_cast<int16_t>(FAST_READ16(chara + 0x4A4u)));
        if (t < 0x5A || t > 0x68)
        {
            s_charaDraw(rdram, ctx, runtime);
            return;
        }
        const float alpha = readFloat(rdram, chara + 0x814u);
        const float scale = deathFade(static_cast<float>(t) + 0.5f) / deathFade(static_cast<float>(t));
        writeFloat(rdram, chara + 0x814u, alpha * scale);
        ++s_deathHalfDraws;
        s_charaDraw(rdram, ctx, runtime);
        writeFloat(rdram, chara + 0x814u, alpha);
    }

    // 0x274AF0 ParticlePoolUpdate(pool): for each live element (+0xE & 1; stride pool+0x8C, count +0x90, base +0x88):
    // life +0xC -= 1 (dies below 0), position +0x10 += velocity +0x00, velocity = velocity * pool+0x70 + pool+0x10,
    // colour +0x20 = max(colour - pool+0x20, 0); pool+0x60 live count, pool+0x64 age. With a callback (pool+0xA0)
    // the elements are the callback's; those stay at the game's tick.
    // Between ticks each element moves by half its velocity and fades by half the rate; the tick takes that back and
    // runs the original, so every element at every tick equals 30 fps.
    PS2Runtime::RecompiledFunction s_particlePool = nullptr;
    std::unordered_map<uint32_t, bool> s_particleHalf; // pools moved by half a step since their last tick
    std::unordered_map<uint32_t, bool> s_particleSpin; // pools of 0x2C4150: elements also spin

    void particleHalfStep(uint8_t *rdram, uint32_t pool, float sign)
    {
        const uint32_t stride = FAST_READ32(pool + 0x8Cu);
        const int32_t count = static_cast<int32_t>(FAST_READ32(pool + 0x90u));
        uint32_t element = FAST_READ32(pool + 0x88u);
        const bool spin = s_particleSpin.count(pool) != 0u;
        for (int32_t i = 0; i < count; ++i, element += stride)
        {
            if ((FAST_READ16(element + 0xEu) & 1u) == 0u || static_cast<int16_t>(FAST_READ16(element + 0xCu)) < 0)
                continue;
            for (uint32_t c = 0u; c < 12u; c += 4u)
                writeFloat(rdram, element + 0x10u + c,
                           readFloat(rdram, element + 0x10u + c) + sign * 0.5f * readFloat(rdram, element + c));
            // Clamped at 0 like the original (vmaxx): a negative colour reaches the GS as a wrapped, bright value. Taking
            // the half back from 0 is exact: the colour was below half the rate, so the tick clamps it to 0 either way.
            for (uint32_t c = 0u; c < 16u; c += 4u)
            {
                const float colour = readFloat(rdram, element + 0x20u + c) - sign * 0.5f * readFloat(rdram, pool + 0x20u + c);
                writeFloat(rdram, element + 0x20u + c, colour > 0.0f ? colour : 0.0f);
            }
            if (spin)
                for (uint32_t c = 0u; c < 4u; c += 2u)
                {
                    const int32_t half = static_cast<int16_t>(FAST_READ16(element + 0x34u + c)) / 2;
                    FAST_WRITE16(element + 0x30u + c, static_cast<uint16_t>(FAST_READ16(element + 0x30u + c) + (sign > 0.0f ? half : -half)));
                }
        }
    }

    void particleHalfStepGated(uint8_t *rdram, uint64_t key)
    {
        const auto pools = s_gatePools.find(key);
        if (pools == s_gatePools.end())
            return;
        for (const uint32_t pool : pools->second)
            if (FAST_READ32(pool + 0xA0u) == 0u && s_particleHalf.emplace(pool, true).second)
                particleHalfStep(rdram, pool, 1.0f);
    }

    void particleTakeHalfBack(uint8_t *rdram, uint32_t pool)
    {
        const auto half = s_particleHalf.find(pool);
        if (half == s_particleHalf.end())
            return;
        if (FAST_READ32(pool + 0xA0u) == 0u)
            particleHalfStep(rdram, pool, -1.0f);
        s_particleHalf.erase(half);
    }

    void particlePool60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t pool = GPR_U32(ctx, 4);
        if (s_requested != 2u)
        {
            s_particleSpin.erase(pool);
            s_particlePool(rdram, ctx, runtime);
            return;
        }
        if (s_tick || s_gatedDepth > 0)
        {
            particleTakeHalfBack(rdram, pool);
            s_particleSpin.erase(pool);
            if (s_gatedDepth > 0)
                s_gatePools[s_gateKey].push_back(pool);
            s_particlePool(rdram, ctx, runtime);
            return;
        }
        if (FAST_READ32(pool + 0xA0u) == 0u)
        {
            particleHalfStep(rdram, pool, 1.0f);
            s_particleHalf[pool] = true;
        }
        ctx->pc = GPR_U32(ctx, 31);
    }

    // 0x2C4150 ParticleListUpdate(a0): the pool at a0 + 0x50, stride 0x40, element by element through 0x274910 (same
    // life, position and fade as 0x274AF0), plus spin +0x30/+0x32 by +0x34/+0x36. Called by the gated 0x284470 only
    // (debris of broken barrels, crates, fences and pots): the half step between ticks is the pool's, with half the spin.
    PS2Runtime::RecompiledFunction s_particleList = nullptr;
    void particleList60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_requested == 2u && s_gatedDepth > 0)
        {
            const uint32_t pool = GPR_U32(ctx, 4) + 0x50u;
            particleTakeHalfBack(rdram, pool);
            s_particleSpin[pool] = true;
            s_gatePools[s_gateKey].push_back(pool);
        }
        s_particleList(rdram, ctx, runtime);
    }

    // 0x274A90 ParticleSpawn(pool): emits rate (+0x74) elements per update with a fractional remainder (+0x78);
    // returns the live count. Spawning stays at the game's tick.
    PS2Runtime::RecompiledFunction s_particleSpawn = nullptr;
    void particleSpawn60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_requested != 2u || s_gatedDepth > 0 || s_tick)
        {
            // Before the new elements exist: they never took the half step, so taking it back would start them half a
            // step behind and half a fade brighter (0x274C50 spawns, then updates the pool).
            particleTakeHalfBack(rdram, GPR_U32(ctx, 4));
            s_particleSpawn(rdram, ctx, runtime);
            return;
        }
        SET_GPR_U32(ctx, 2, FAST_READ32(GPR_U32(ctx, 4) + 0x60u));
        ctx->pc = GPR_U32(ctx, 31);
    }

    // 0x222590 ListMenuDraw(): draws while flag 0x2 of block 0x4C4FC0 is set and clears it. Only the script command
    // 0x20F1B0 (through 0x222980) sets it, once per game tick, so the request lasts one tick: it stays valid for
    // the updates between ticks.
    PS2Runtime::RecompiledFunction s_listMenuDraw = nullptr;
    bool s_listMenuRequested = false;

    void listMenuDraw60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        constexpr uint32_t kFlags = sfexa_region::addr(0x4C4FC0u);
        const uint32_t flags = FAST_READ32(kFlags);
        if (s_enabled)
        {
            if (s_tick)
                s_listMenuRequested = (flags & 2u) != 0u;
            else if (s_listMenuRequested)
                FAST_WRITE32(kFlags, flags | 2u);
            if (s_listMenuRequested)
                ps2_game_mode::notifyListMenuFrame();
        }
        else if ((flags & 2u) != 0u)
        {
            ps2_game_mode::notifyListMenuFrame();
        }
        s_listMenuDraw(rdram, ctx, runtime);
    }

    // 0x220EC0 WindowsUpdate(): list gp-0x6CC8, count gp-0x6CC4. Windows with flag 0x20 / 0x40 stay open while bit 31 /
    // bit 30 is set; the function clears both bits every update and the logic sets them again once per game
    // tick. Like the list menu request, they stay valid for the updates between ticks.
    PS2Runtime::RecompiledFunction s_windowsUpdate = nullptr;
    std::unordered_map<uint32_t, uint32_t> s_windowKeep;
    std::vector<uint32_t> s_windowHalf;

    // Context windows follow an anchor: gated code moves target +0x98 / +0x9C on ticks and this function places the window
    // from it. An update that moved the target after one that did not shows the midpoint, as the camera does. Jumps stay.
    constexpr float kWindowCut = 64.0f;
    struct WindowTarget
    {
        float x = 0.0f, y = 0.0f;
        float shownX = 0.0f, shownY = 0.0f;
        bool moved = false;
        bool half = false;
    };
    std::unordered_map<uint32_t, WindowTarget> s_windowTarget;

    void windowTargetHalf(uint8_t *rdram, uint32_t window)
    {
        const float x = readFloat(rdram, window + 0x98u), y = readFloat(rdram, window + 0x9Cu);
        const auto found = s_windowTarget.find(window);
        if (found == s_windowTarget.end())
        {
            WindowTarget &added = s_windowTarget[window];
            added.x = x;
            added.y = y;
            return;
        }
        WindowTarget &target = found->second;
        const bool moved = x != target.x || y != target.y;
        if (moved && !target.moved && std::fabs(x - target.x) < kWindowCut && std::fabs(y - target.y) < kWindowCut)
        {
            target.shownX = (target.x + x) * 0.5f;
            target.shownY = (target.y + y) * 0.5f;
            writeFloat(rdram, window + 0x98u, target.shownX);
            writeFloat(rdram, window + 0x9Cu, target.shownY);
            target.half = true;
        }
        target.x = x;
        target.y = y;
        target.moved = moved;
    }

    void windowsUpdate60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t gp = GPR_U32(ctx, 28);
        const int32_t count = static_cast<int32_t>(FAST_READ32(ADD32(gp, 0xFFFF933Cu)));
        const uint32_t list = FAST_READ32(ADD32(gp, 0xFFFF9338u));
        if (s_tick)
            s_windowKeep.clear();
        for (int32_t i = 0; i < count; ++i)
        {
            const uint32_t window = FAST_READ32(list + static_cast<uint32_t>(i) * 4u);
            const uint32_t flags = FAST_READ32(window);
            if (s_requested == 2u)
                windowTargetHalf(rdram, window);
            if (s_tick)
                s_windowKeep[window] = flags & 0xC0000000u;
            else if (const auto keep = s_windowKeep.find(window); keep != s_windowKeep.end())
            {
                FAST_WRITE32(window, flags | keep->second);
                // A kept window does not animate here: its open / close counter +8 (0x221DA0, 0x221E90) steps by 2 in gated
                // script code, and this function places the window from the counter. Between ticks it sees the midpoint.
                const uint32_t step = FAST_READ32(window + 8u);
                const bool animated = ((flags & 0x20u) && (keep->second & 0x80000000u)) ||
                                      ((flags & 0x40u) && (keep->second & 0x40000000u));
                if (s_requested == 2u && animated && static_cast<int32_t>(step) >= 2)
                {
                    FAST_WRITE32(window + 8u, step - 1u);
                    s_windowHalf.push_back(window);
                }
            }
        }
        s_windowsUpdate(rdram, ctx, runtime);
    }

    // Puts the window counters back before the next tick's script steps them.
    void windowHalfRestore(uint8_t *rdram)
    {
        for (const uint32_t window : s_windowHalf)
            FAST_WRITE32(window + 8u, FAST_READ32(window + 8u) + 1u);
        s_windowHalf.clear();
        for (auto &[window, target] : s_windowTarget)
        {
            if (!target.half)
                continue;
            target.half = false;
            if (readFloat(rdram, window + 0x98u) == target.shownX)
                writeFloat(rdram, window + 0x98u, target.x);
            if (readFloat(rdram, window + 0x9Cu) == target.shownY)
                writeFloat(rdram, window + 0x9Cu, target.y);
        }
    }

    // 0x1DB1B0 runs at the end of the camera update, in every mode, and builds the view from position +0 and target +0x10.
    // Scripts and camera paths move them on ticks only. An update that moved the camera after one that did not shows the
    // midpoint, so each update advances by the same amount; frameEnd restores the real values. Jumps are cuts and stay.
    constexpr uint32_t kCameraFields[6] = {0x0u, 0x4u, 0x8u, 0x10u, 0x14u, 0x18u};
    constexpr float kCameraCut = 200.0f;
    PS2Runtime::RecompiledFunction s_cameraView = nullptr;
    float s_cameraTrue[6] = {};
    float s_cameraShown[6] = {};
    bool s_cameraValid = false;
    bool s_cameraMoved = false;
    int16_t s_cameraFovTrue = 0; // +0xA2, the field of view the view reads
    int16_t s_cameraFovShown = 0;
    uint32_t s_cameraHalf = 0u; // camera holding the midpoint until frameEnd
    float s_cameraTick[6] = {}; // values of the last tick
    int16_t s_cameraTickFov = 0;
    float s_cameraTickHeight = 0.0f;
    bool s_cameraZoom = false;
    float s_cameraNonTickStep2 = 0.0f; // squared position + target step of the last update between ticks

    void recordZonesView(uint8_t *rdram, uint32_t camera);
    bool zonesTickMidpointActive(uint32_t camera);
    float zonesSetHeight();

    void cameraView60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t camera = FAST_READ32(ADD32(GPR_U32(ctx, 28), 0xFFFF92D4u));
        float camTrue[6] = {};
        const bool camMovedBefore = s_cameraMoved;
        const uint32_t camRa = GPR_U32(ctx, 31);
        const uint32_t mode = camera ? FAST_READ32(camera + 0x140u) : 0u;
        const int16_t fov = camera ? static_cast<int16_t>(FAST_READ16(camera + 0xA2u)) : 0;
        if (camera)
            for (int i = 0; i < 6; ++i)
                camTrue[i] = readFloat(rdram, camera + kCameraFields[i]);
        if (s_requested == 2u && camera && s_cameraHalf == 0u)
        {
            float now[6];
            bool moved = fov != s_cameraFovTrue;
            float position = 0.0f, target = 0.0f;
            for (int i = 0; i < 6; ++i)
            {
                now[i] = readFloat(rdram, camera + kCameraFields[i]);
                const float step = now[i] - s_cameraTrue[i];
                moved = moved || step != 0.0f;
                (i < 3 ? position : target) += step * step;
            }
            // A zoom changes fov and height on ticks while the update after a tick still moves position and target with the
            // new pitch, so both kinds of update move and the test below never passes. Between two ticks that changed fov or
            // height the view walks tick to tick: the midpoint on the tick, the values of that tick on the update after it.
            const float height = readFloat(rdram, camera + 0x158u);
            // The follow camera can move every update while the dialogue zoom still advances on ticks.
            // Smooth its FOV independently, once a tick-only step is established. Larger changes are cuts.
            const int fovDelta = fov - s_cameraTickFov;
            // 0x295CF0 clamps the normal zoom to one degree per tick. A dialogue close-up
            // scales that clamp by its configured gain (e.g. 1.25 degrees on zoom-in).
            const float maxFovStep = std::max(1.0f, readFloat(rdram, sfexa_region::addr(0x4D2AE8u))) * 182.04445f + 1.0f;
            const bool halfFollowFov = mode == 0u && s_tick && s_cameraValid &&
                                       s_cameraFovTrue == s_cameraTickFov && fovDelta != 0 &&
                                       static_cast<float>(std::abs(fovDelta)) <= maxFovStep &&
                                       position < kCameraCut * kCameraCut && target < kCameraCut * kCameraCut;
            const int16_t followFov = halfFollowFov ? static_cast<int16_t>((s_cameraTickFov + fov) / 2) : fov;
            if (s_tick)
            {
                float tickPosition = 0.0f, tickTarget = 0.0f;
                for (int i = 0; i < 6; ++i)
                {
                    const float step = now[i] - s_cameraTick[i];
                    (i < 3 ? tickPosition : tickTarget) += step * step;
                }
                // A camera that already moves on the update between ticks (it follows the half-stepped player) walks
                // evenly by itself; the zoom walk would hold it half a tick behind and every switch in or out of it
                // showed as a 0 or double step (height +0x158 changes on ticks while running or fighting).
                // Keep halfFollowFov out of s_cameraZoom: when the follow camera is already moving, lines below
                // smooth followFov independently without pulling position/target back to s_cameraTick.
                const float tickStep2 = position + target;
                const bool evenAlready = tickStep2 > 1e-4f && s_cameraNonTickStep2 >= 0.25f * tickStep2; // within 0.5 of the tick step
                const bool heightChanged = height != s_cameraTickHeight && !zonesTickMidpointActive(camera);
                s_cameraZoom = s_cameraValid &&
                               !evenAlready && (fov != s_cameraTickFov || heightChanged) &&
                               tickPosition < kCameraCut * kCameraCut && tickTarget < kCameraCut * kCameraCut;
            }
            if (!s_tick)
                s_cameraNonTickStep2 = position + target;
            if (s_cameraZoom)
            {
                for (int i = 0; i < 6; ++i)
                {
                    s_cameraShown[i] = s_tick ? (s_cameraTick[i] + now[i]) * 0.5f : s_cameraTick[i];
                    writeFloat(rdram, camera + kCameraFields[i], s_cameraShown[i]);
                }
                s_cameraFovShown = mode == 0u ? followFov :
                    static_cast<int16_t>(s_tick ? (s_cameraTickFov + fov) / 2 : s_cameraTickFov);
                FAST_WRITE16(camera + 0xA2u, static_cast<uint16_t>(s_cameraFovShown));
                s_cameraHalf = camera;
            }
            if (s_tick)
            {
                std::memcpy(s_cameraTick, now, sizeof(now));
                s_cameraTickFov = fov;
                s_cameraTickHeight = zonesTickMidpointActive(camera) ? zonesSetHeight() : height;
            }
            if (!s_cameraZoom && moved && s_cameraValid && !s_cameraMoved && position < kCameraCut * kCameraCut &&
                target < kCameraCut * kCameraCut)
            {
                for (int i = 0; i < 6; ++i)
                {
                    s_cameraShown[i] = (s_cameraTrue[i] + now[i]) * 0.5f;
                    writeFloat(rdram, camera + kCameraFields[i], s_cameraShown[i]);
                }
                s_cameraFovShown = mode == 0u ? followFov : static_cast<int16_t>((s_cameraFovTrue + fov) / 2);
                FAST_WRITE16(camera + 0xA2u, static_cast<uint16_t>(s_cameraFovShown));
                s_cameraHalf = camera;
            }
            if (halfFollowFov && s_cameraHalf == 0u)
            {
                std::memcpy(s_cameraShown, now, sizeof(now));
                s_cameraFovShown = followFov;
                FAST_WRITE16(camera + 0xA2u, static_cast<uint16_t>(followFov));
                s_cameraHalf = camera;
            }
            s_cameraFovTrue = fov;
            std::memcpy(s_cameraTrue, now, sizeof(now));
            s_cameraMoved = moved;
            s_cameraValid = true;
        }
        // Debug: PS2X_60FPS_CAMLOG=<file> writes the values every view is built from, one line per call: guest frame,
        // tick, update, position, target, fov, whether the midpoint is shown. Uneven steps here move the whole picture.
        static FILE *camLog = [] {
            const char *v = std::getenv("PS2X_60FPS_CAMLOG");
            FILE *f = v && v[0] && v[0] != '0' ? std::fopen(v, "w") : nullptr;
            if (f)
                std::fprintf(f, "frame tick update x y z tx ty tz fov half requested truex truey truez truetx truety truetz movedbefore mode ra truefov%c", 10);
            return f;
        }();
        if (camLog && camera)
        {
            std::fprintf(camLog, "%u %d %u %.4f %.4f %.4f %.4f %.4f %.4f %d %d %u%c", sfexa_hitch::g_frames.load(std::memory_order_relaxed),
                         s_tick ? 1 : 0, s_update, readFloat(rdram, camera + 0x0u), readFloat(rdram, camera + 0x4u),
                         readFloat(rdram, camera + 0x8u), readFloat(rdram, camera + 0x10u), readFloat(rdram, camera + 0x14u),
                         readFloat(rdram, camera + 0x18u), int(static_cast<int16_t>(FAST_READ16(camera + 0xA2u))),
                         s_cameraHalf != 0u ? 1 : 0, s_requested, 32);
            std::fprintf(camLog, "%.4f %.4f %.4f %.4f %.4f %.4f %d %x %x %d%c", camTrue[0], camTrue[1], camTrue[2], camTrue[3],
                         camTrue[4], camTrue[5], camMovedBefore ? 1 : 0, mode, camRa, int(fov), 10);
            static uint32_t camLines = 0;
            if (++camLines % 120u == 0u)
                std::fflush(camLog);
        }
        if (s_requested == 2u && s_tick && camera)
            recordZonesView(rdram, camera);
        s_cameraView(rdram, ctx, runtime);
    }

    void cameraRestore(uint8_t *rdram)
    {
        if (s_cameraHalf == 0u)
            return;
        for (int i = 0; i < 6; ++i)
            if (readFloat(rdram, s_cameraHalf + kCameraFields[i]) == s_cameraShown[i])
                writeFloat(rdram, s_cameraHalf + kCameraFields[i], s_cameraTrue[i]);
        if (static_cast<int16_t>(FAST_READ16(s_cameraHalf + 0xA2u)) == s_cameraFovShown)
            FAST_WRITE16(s_cameraHalf + 0xA2u, static_cast<uint16_t>(s_cameraFovTrue));
        s_cameraHalf = 0u;
    }

    // Debug: PS2X_60FPS_CALLERS=addr reports each new (return address, state, tick) of calls to addr, with the
    // return addresses found on the guest stack (words just past a jal / jalr).
    uint32_t s_callersAddr = 0;
    PS2Runtime::RecompiledFunction s_callersOrig = nullptr;
    void callersProbe(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        static std::unordered_map<uint64_t, bool> seen;
        const uint32_t scene = FAST_READ32(ADD32(GPR_U32(ctx, 28), 0xFFFF92C4u));
        const uint32_t state = FAST_READ32(scene + 0x14u);
        const uint64_t key = (static_cast<uint64_t>(GPR_U32(ctx, 31)) << 32) | (state << 1) | (s_tick ? 1u : 0u);
        if (seen.size() < 400u && seen.emplace(key, true).second)
        {
            std::fprintf(stderr, "[60fps:callers] 0x%x from ra 0x%x a0 0x%x state %u tick %d gated %d stack:", s_callersAddr,
                         GPR_U32(ctx, 31), GPR_U32(ctx, 4), state, s_tick ? 1 : 0, s_gatedDepth);
            const uint32_t sp = GPR_U32(ctx, 29);
            for (uint32_t off = 0u, shown = 0u; off < 0x800u && shown < 14u; off += 4u)
            {
                const uint32_t word = FAST_READ32(sp + off);
                if (word < 0x100008u || word >= 0x3D9000u || (word & 3u) != 0u)
                    continue;
                const uint32_t call = FAST_READ32(word - 8u);
                if ((call >> 26) == 3u || (call & 0xFC00003Fu) == 9u)
                {
                    std::fprintf(stderr, " %x", word);
                    ++shown;
                }
            }
            std::fprintf(stderr, "\n");
        }
        s_callersOrig(rdram, ctx, runtime);
    }

    // Debug: PS2X_60FPS_OBJECTS=1 reports each object class when it appears in a group list of 0x285C60 (a0 + 4 = first
    // object, next +0x24) after 60 updates or more without one, to find the classes of an effect seen in game.
    PS2Runtime::RecompiledFunction s_groupUpdate = nullptr;
    void groupUpdateProbe(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        static std::unordered_map<uint32_t, uint32_t> lastSeen;
        const uint32_t scene = FAST_READ32(ADD32(GPR_U32(ctx, 28), 0xFFFF92C4u));
        for (uint32_t object = FAST_READ32(GPR_U32(ctx, 4) + 4u); object; object = FAST_READ32(object + 0x24u))
        {
            const uint32_t classPtr = FAST_READ32(object);
            const auto seen = lastSeen.find(classPtr);
            if (seen == lastSeen.end() || s_update - seen->second >= 60u)
                std::fprintf(stderr, "[60fps:class] update %u state %u class 0x%x fn 0x%x draw 0x%x object 0x%x group 0x%x\n",
                             s_update, FAST_READ32(scene + 0x14u), classPtr, FAST_READ32(classPtr + 4u),
                             FAST_READ32(classPtr + 0xCu), object, GPR_U32(ctx, 4));
            lastSeen[classPtr] = s_update;
        }
        s_groupUpdate(rdram, ctx, runtime);
    }

    // 0x295CF0 CameraZonesApply(): moves the camera toward the average of the zones, block 0x4D2AC0. Byte +0x18 asks for the
    // close-up target (+0x1C..+0x28). Everything else that writes these camera values runs on ticks: scripts (0x20B2F0, 0x20B330,
    // 0x20B680 set the height +0x158 through 0x1DA2F0 and 0x1DAD50) and the close-up request 0x20BA90 -> 0x296090. Running every
    // update it fought them and the image pulsed between two zooms at 30 Hz, and its gain 0.2 ran at double speed. So it runs on
    // ticks too, in its original order with them; the view takes the half steps (cameraView60).
    // The order of a tick is zones, view, then a script back to the base preset (0x20B2C0 -> 0x1DA830), so at the end of each
    // update the camera holds the base. Between ticks the view gets what 0x295AC0 last set, and frameEnd puts the base back.
    PS2Runtime::RecompiledFunction s_cameraZones = nullptr;
    PS2Runtime::RecompiledFunction s_cameraZonesSet = nullptr;
    struct CameraParams
    {
        float roll, height;
        uint16_t yaw, pitch, fov;
    };
    CameraParams s_zonesSet = {};
    CameraParams s_zonesPrevSet = {};
    CameraParams s_zonesBase = {};
    CameraParams s_zonesViewParams = {};
    CameraParams s_zonesTickShown = {};
    uint32_t s_zonesSetUpdate = 0xFFFFFFFFu;
    uint32_t s_zonesPrevSetUpdate = 0xFFFFFFFFu;
    uint32_t s_zonesViewUpdate = 0xFFFFFFFFu;
    uint32_t s_zonesTickShownUpdate = 0xFFFFFFFFu;
    uint32_t s_zonesHeld = 0u; // camera holding the zones result until frameEnd
    uint32_t s_zonesTickHalf = 0u; // camera holding the midpoint on a tick until frameEnd

    bool zonesTickMidpointActive(uint32_t camera)
    {
        return s_zonesTickHalf != 0u && s_zonesTickHalf == camera;
    }

    float zonesSetHeight()
    {
        return s_zonesSet.height;
    }

    bool cameraParamsEqual(const CameraParams &a, const CameraParams &b)
    {
        return a.roll == b.roll && a.height == b.height && a.yaw == b.yaw && a.pitch == b.pitch && a.fov == b.fov;
    }

    CameraParams cameraParams(uint8_t *rdram, uint32_t camera)
    {
        return {readFloat(rdram, camera + 0x184u), readFloat(rdram, camera + 0x158u), static_cast<uint16_t>(FAST_READ16(camera + 0x188u)),
                static_cast<uint16_t>(FAST_READ16(camera + 0x18Au)), static_cast<uint16_t>(FAST_READ16(camera + 0x18Eu))};
    }

    void recordZonesView(uint8_t *rdram, uint32_t camera)
    {
        s_zonesViewParams = cameraParams(rdram, camera);
        s_zonesViewUpdate = s_update;
    }

    void cameraParamsWrite(uint8_t *rdram, uint32_t camera, const CameraParams &params)
    {
        writeFloat(rdram, camera + 0x184u, params.roll);
        writeFloat(rdram, camera + 0x158u, params.height);
        FAST_WRITE16(camera + 0x188u, params.yaw);
        FAST_WRITE16(camera + 0x18Au, params.pitch);
        FAST_WRITE16(camera + 0x18Eu, params.fov);
    }

    void cameraZonesSet60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        constexpr float kToAngle = 182.0444488525390625f; // native 0x43360B61
        constexpr float kToDegrees = 0.0054931640625f;    // native getter: 0x3BB40000
        const uint32_t values = GPR_U32(ctx, 4);
        const auto angle = [&](uint32_t offset)
        { return static_cast<uint16_t>(static_cast<int32_t>(readFloat(rdram, values + offset) * kToAngle)); };
        s_zonesPrevSet = s_zonesSet;
        s_zonesPrevSetUpdate = s_zonesSetUpdate;
        s_zonesSet = {readFloat(rdram, values), readFloat(rdram, values + 0x10u), angle(4u), angle(8u), angle(0xCu)};
        s_zonesSetUpdate = s_update;

        // Exact midpoint interpolation on tick frames (t=1): show (prev + cur)/2 for roll/height/yaw/pitch on t=1,
        // and show exact cur on t=0. Eliminates 30 Hz sawtooth on slopes and zone transitions with zero extrapolation.
        const uint32_t camera = FAST_READ32(sfexa_region::addr(0x451244u));
        const bool consecutive = s_requested == 2u && s_tick && camera != 0u &&
                                 FAST_READ32(camera + 0x140u) != 2u &&
                                 s_zonesPrevSetUpdate + 2u == s_update;
        const int16_t dYaw = static_cast<int16_t>(s_zonesSet.yaw - s_zonesPrevSet.yaw);
        const int16_t dPitch = static_cast<int16_t>(s_zonesSet.pitch - s_zonesPrevSet.pitch);
        const float dRoll = s_zonesSet.roll - s_zonesPrevSet.roll;
        const float dHeight = s_zonesSet.height - s_zonesPrevSet.height;
        const bool changed = dYaw != 0 || dPitch != 0 || dRoll != 0.0f || dHeight != 0.0f;
        const bool smooth = std::fabs(dRoll) < 200.0f && std::fabs(dHeight) < 200.0f &&
                            std::abs(int(dYaw)) < 4096 && std::abs(int(dPitch)) < 4096;
        if (consecutive && changed && smooth)
        {
            std::array<uint32_t, 5> exact{};
            std::memcpy(exact.data(), rdram + (values & 0x1FFFFFFu), 0x14u);
            const float midRoll = (s_zonesPrevSet.roll + s_zonesSet.roll) * 0.5f;
            const float midHeight = (s_zonesPrevSet.height + s_zonesSet.height) * 0.5f;
            const uint16_t midYawU = static_cast<uint16_t>(s_zonesPrevSet.yaw + (dYaw / 2));
            const uint16_t midPitchU = static_cast<uint16_t>(s_zonesPrevSet.pitch + (dPitch / 2));
            writeFloat(rdram, values, midRoll);
            writeFloat(rdram, values + 4u, static_cast<float>(static_cast<int16_t>(midYawU)) * kToDegrees);
            writeFloat(rdram, values + 8u, static_cast<float>(static_cast<int16_t>(midPitchU)) * kToDegrees);
            writeFloat(rdram, values + 0x10u, midHeight);
            callToReturn(s_cameraZonesSet, 0x295AC0u, rdram, ctx, runtime);
            std::memcpy(rdram + (values & 0x1FFFFFFu), exact.data(), 0x14u);
            s_zonesTickShown = cameraParams(rdram, camera);
            s_zonesTickShownUpdate = s_update;
            s_zonesTickHalf = camera;
            ctx->pc = GPR_U32(ctx, 31);
            return;
        }
        s_cameraZonesSet(rdram, ctx, runtime);
    }

    void cameraZones60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_requested == 2u && !s_tick)
        {
            const uint32_t camera = FAST_READ32(sfexa_region::addr(0x451244u));
            if (camera != 0u && s_zonesSetUpdate + 1u == s_update && FAST_READ32(camera + 0x140u) != 2u)
            {
                s_zonesBase = cameraParams(rdram, camera);
                const bool overriddenAfterZones = s_zonesViewUpdate + 1u == s_update &&
                                                  !cameraParamsEqual(s_zonesViewParams, s_zonesSet) &&
                                                  !(s_zonesTickShownUpdate + 1u == s_update && cameraParamsEqual(s_zonesViewParams, s_zonesTickShown));
                cameraParamsWrite(rdram, camera, overriddenAfterZones ? s_zonesViewParams : s_zonesSet);
                s_zonesHeld = camera;
            }
            ctx->pc = GPR_U32(ctx, 31);
            return;
        }
        s_cameraZones(rdram, ctx, runtime);
    }

    // Plain +1 per update, nothing drawn, results read later: low health pulse 0x1E3470 (fade 30, blink 60 / 20),
    // battle music hold 0x203590 (150 updates), sound fades 0x1E1E00.
    constexpr uint32_t kTickOnly[] = {0x1E3470u, 0x203590u, 0x1E1E00u};
    PS2Runtime::RecompiledFunction s_tickOnly[3] = {};

    template <int I>
    void tickOnly(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_requested == 2u && !s_tick)
        {
            ctx->pc = GPR_U32(ctx, 31);
            return;
        }
        s_tickOnly[I](rdram, ctx, runtime);
    }

    void cameraZonesRestore(uint8_t *rdram)
    {
        if (s_zonesTickHalf != 0u)
        {
            if (cameraParamsEqual(cameraParams(rdram, s_zonesTickHalf), s_zonesTickShown))
                cameraParamsWrite(rdram, s_zonesTickHalf, s_zonesSet);
            s_zonesTickHalf = 0u;
        }
        if (s_zonesHeld == 0u)
            return;
        cameraParamsWrite(rdram, s_zonesHeld, s_zonesBase);
        s_zonesHeld = 0u;
    }

    // 0x286A80 WrapTime(f12 = time, f13 = step, f14 = length): callers count 1 per update (class 0x436FD0 and the
    // interaction objects through 0x286D00, 0x2827C0, 0x282890): map animations, water, pulsing rings.
    PS2Runtime::RecompiledFunction s_wrapTime = nullptr;
    void wrapTime60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t step = effectiveStep(rdram, ctx);
        if (step < s_requested)
            ctx->f[13] *= static_cast<float>(step) / static_cast<float>(s_requested);
        s_wrapTime(rdram, ctx, runtime);
    }

    // 0x192FA0 CurveSegment(a0 = curve, f12 = time; a1, a2 receive the key indices, returns the fraction): curves mark a
    // jump with a key one frame long (0, 75, 76, 150: UV scroll of water). Whole times never land inside it, half
    // steps do and draw the value halfway through the jump for one frame. The time holds the value before the jump.
    // On a linear curve a jump by a whole number is a wrapped scroll, and its one frame pause shows at 60 fps: the
    // jump is taken at once and the next segment starts one frame early, so the scroll keeps its speed.
    bool curveWraps(uint8_t *rdram, uint32_t curve, int32_t first)
    {
        if ((FAST_READ8(ADD32(curve, 2u)) & 0xFu) != 0u)
            return false;
        const uint32_t values = FAST_READ32(ADD32(curve, 0x10u));
        const uint32_t scaleBits = FAST_READ32(ADD32(curve, 4u));
        float scale;
        std::memcpy(&scale, &scaleBits, sizeof(scale));
        const int32_t a = FAST_READ16(values + static_cast<uint32_t>(first) * 2u);
        const int32_t b = FAST_READ16(values + static_cast<uint32_t>(first + 1) * 2u);
        const float jump = std::fabs(static_cast<float>(a - b) * scale);
        return jump > 0.5f && std::fabs(jump - std::round(jump)) < 0.001f;
    }

    PS2Runtime::RecompiledFunction s_curveSegment = nullptr;
    void curveSegment60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        s_curveSegment(rdram, ctx, runtime);
        const uint32_t firstOut = GPR_U32(ctx, 5);
        const uint32_t nextOut = GPR_U32(ctx, 6);
        const int32_t previous = static_cast<int32_t>(FAST_READ32(firstOut));
        const int32_t next = static_cast<int32_t>(FAST_READ32(nextOut));
        if (previous < 0 || next < 0)
            return;
        const uint32_t curve = GPR_U32(ctx, 4);
        const int32_t count = FAST_READ16(curve);
        const uint32_t keys = FAST_READ32(ADD32(curve, 0xCu));
        const auto key = [&](int32_t index)
        { return static_cast<int32_t>(FAST_READ16(keys + static_cast<uint32_t>(index) * 2u) & 0x3FFFu); };
        if ((FAST_READ16(keys + static_cast<uint32_t>(next) * 2u) & 0x8000u) != 0u)
            return;
        const int32_t from = key(previous);
        const int32_t to = key(next);
        if (to == from + 1)
        {
            if (next + 1 < count && curveWraps(rdram, curve, previous))
            {
                FAST_WRITE32(firstOut, static_cast<uint32_t>(next));
                FAST_WRITE32(nextOut, static_cast<uint32_t>(next + 1));
                ctx->f[0] = (ctx->f[12] - static_cast<float>(from)) / static_cast<float>(key(next + 1) - from);
            }
            else if (ctx->f[0] > 0.0f)
                ctx->f[0] = 0.0f;
            return;
        }
        if (previous > 0 && key(previous - 1) + 1 == from && curveWraps(rdram, curve, previous - 1))
            ctx->f[0] = (ctx->f[12] - static_cast<float>(from - 1)) / static_cast<float>(to - from + 1);
    }

    // 0x294AA0 InteractionRingUpdate (state 0x4D2A70, drawn by 0x294D00): eases eight values (+0 position, +C fade, +10..+1C
    // second set) 0.32 towards the target and adds 0x71C to the pulse angle +0x30 on each update; +4C copies the fade. The
    // target (0x4C79A0, 0x4C79A4) is written by 0x294410 on ticks only and holds between them, so the game's code runs on
    // each update: the ease is cut to the rate that gives 0.32 over two updates (1 - sqrt(0.68)) and the pulse to half.
    PS2Runtime::RecompiledFunction s_ringUpdate = nullptr;
    void ringUpdate60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        constexpr uint32_t kRing = sfexa_region::addr(0x4D2A70u);
        constexpr uint32_t kRingFade = kRing + 0xCu;
        constexpr uint32_t kRingFadeCopy = kRing + 0x4Cu;
        constexpr uint32_t kRingAngle = kRing + 0x30u;
        constexpr int kRingValues = 8;
        constexpr float kHalfEase = 0.548059f;
        constexpr uint16_t kHalfPulse = 0x38Eu;
        if (s_requested != 2u)
        {
            s_ringUpdate(rdram, ctx, runtime);
            return;
        }
        uint32_t before[kRingValues];
        for (int i = 0; i < kRingValues; ++i)
            before[i] = FAST_READ32(kRing + static_cast<uint32_t>(i) * 4u);
        s_ringUpdate(rdram, ctx, runtime);
        for (int i = 0; i < kRingValues; ++i)
        {
            const uint32_t address = kRing + static_cast<uint32_t>(i) * 4u;
            const uint32_t afterBits = FAST_READ32(address);
            float from;
            float to;
            std::memcpy(&from, &before[i], sizeof(from));
            std::memcpy(&to, &afterBits, sizeof(to));
            const float eased = from + (to - from) * kHalfEase;
            uint32_t bits;
            std::memcpy(&bits, &eased, sizeof(bits));
            FAST_WRITE32(address, bits);
        }
        FAST_WRITE32(kRingFadeCopy, FAST_READ32(kRingFade));
        FAST_WRITE16(kRingAngle, static_cast<uint16_t>(FAST_READ16(kRingAngle) - kHalfPulse));
    }

    // Pulse angles added per update by screens that run at every update. Half of the step is taken back: the map screen
    // (state 0x4D4D00). The HUD halos of 0x2A7590 (0x2AB7D0, 0x2ADB90, 0x2AFB90) were here too; the whole HUD update is
    // gated now and its pulses half step with the rest of its state (hudHalfStep).
    struct PulseUpdate
    {
        uint32_t update;
        uint32_t angle;
        uint16_t half;
    };
    constexpr PulseUpdate kPulseUpdates[] = {
        {0x2BC990u, sfexa_region::addr(0x4D4E16u), 0x2D8u},
    };
    constexpr int kPulseCount = static_cast<int>(sizeof(kPulseUpdates) / sizeof(kPulseUpdates[0]));
    PS2Runtime::RecompiledFunction s_pulseUpdate[kPulseCount] = {};

    template <int I>
    void pulseUpdate60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        s_pulseUpdate[I](rdram, ctx, runtime);
        if (s_requested == 2u)
            FAST_WRITE16(kPulseUpdates[I].angle, static_cast<uint16_t>(FAST_READ16(kPulseUpdates[I].angle) - kPulseUpdates[I].half));
    }

    template <int... I>
    constexpr std::array<PS2Runtime::RecompiledFunction, sizeof...(I)> pulseTable(std::integer_sequence<int, I...>)
    {
        return {&pulseUpdate60<I>...};
    }
    constexpr auto kPulseTrampolines = pulseTable(std::make_integer_sequence<int, kPulseCount>{});

    // 0x1A5560 MaterialAnimationSet(a0, a1 = animation, f12 = time): samples the curves of a PXMB block at a float time
    // (+0x10 length, +0x18 last time). Callers pass a time counted on ticks, so the sampled colours, fades and UV
    // moves changed at 30 Hz. Between ticks a time that advanced on the last tick is sampled half a step ahead; the
    // tick samples the game's own time, and a time that did not move (still pose, pause) is left alone.
    PS2Runtime::RecompiledFunction s_materialAnim = nullptr;
    struct MaterialTime
    {
        float time = 0.0f;
        float step = 0.0f;
        uint32_t update = 0u;
    };
    std::unordered_map<uint32_t, MaterialTime> s_materialTimes;
    std::unordered_map<uint64_t, MaterialTime> s_worldMaterialTimes;

    void materialAnim60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t animation = GPR_U32(ctx, 5);
        if (s_requested == 2u && animation)
        {
            const float time = ctx->f[12];
            const uint32_t caller = GPR_U32(ctx, 31);
            // World objects can share the PXMB and play it at different phases.
            const uint32_t object = caller == 0x27EE30u ? GPR_U32(ctx, 17) :
                                    caller == 0x27EF3Cu ? GPR_U32(ctx, 16) : 0u;
            MaterialTime &entry = object ?
                s_worldMaterialTimes[(static_cast<uint64_t>(object) << 32) | animation] :
                s_materialTimes[animation];
            if (s_tick)
            {
                if (!object || entry.update != s_update || entry.time != time)
                {
                    const float step = time - entry.time;
                    entry.step = s_update - entry.update == 2u && step > 0.0f && step <= 4.0f ? step : 0.0f;
                    entry.time = time;
                    entry.update = s_update;
                }
            }
            else if ((!object || s_update - entry.update == 1u) && time == entry.time && entry.step > 0.0f)
            {
                const float ahead = time + entry.step * 0.5f;
                if (ahead < readFloat(rdram, animation + 0x10u))
                    ctx->f[12] = ahead;
            }
        }
        s_materialAnim(rdram, ctx, runtime);
    }

    // 0x1DFB90 FadeUpdate(): manager gp-0x6D08. Per update: step counter +0x10 += 1 up to +0x14 (each step
    // calls 0x1E01F0), level +0x1C += / -= rate +0x20 within [0, 1], counter +0x28 toward +0x2C / 0. Scripts wait
    // on it. At 60 updates the level moves by half the rate (smooth fade, same duration); the two counters
    // advance on ticks only (between ticks the step counter is held at its limit and the level counter is
    // put back). The step lerps the colour +8 -> +0xC into +0..3 (0x1E01F0, drawn full-screen by 0x1E03E0 while
    // +0x18 is set): the location fade-in and fade-out. Between ticks the colour is evaluated at step + 0.5
    // (counter 2c + 1 of limit 2l for one call of 0x1E01F0), so the fade moves 60 times a second
    // (PS2X_60FPS_FADEHALF=0 = off).
    PS2Runtime::RecompiledFunction s_fadeUpdate = nullptr, s_fadeColour = nullptr;
    bool s_fadeHalfOn = true;
    uint32_t s_fadeHalfSteps = 0u;
    void fadeUpdate60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t m = FAST_READ32(ADD32(GPR_U32(ctx, 28), 0xFFFF92F8u));
        const uint32_t step = effectiveStep(rdram, ctx);
        if (m == 0u || step >= s_requested)
        {
            s_fadeUpdate(rdram, ctx, runtime);
            return;
        }
        Frame frame{};
        frame.fix = Fix::Fade;
        frame.addr[0] = m;
        frame.bits[0] = FAST_READ32(m + 0x20u);
        writeFloat(rdram, m + 0x20u, readFloat(rdram, m + 0x20u) * static_cast<float>(step) / static_cast<float>(s_requested));
        frame.extra[0] = FAST_READ32(m + 0x10u);
        frame.extra[1] = FAST_READ32(m + 0x14u);
        frame.extra[2] = FAST_READ32(m + 0x28u);
        if (!s_tick)
        {
            const int32_t count = static_cast<int32_t>(frame.extra[0]), limit = static_cast<int32_t>(frame.extra[1]);
            if (s_fadeHalfOn && s_fadeColour && FAST_READ32(m + 0x18u) != 0u && count >= 0 && count < limit &&
                limit < 0x10000000)
            {
                FAST_WRITE32(m + 0x10u, static_cast<uint32_t>(2 * count + 1));
                FAST_WRITE32(m + 0x14u, static_cast<uint32_t>(2 * limit));
                const R5900Context saved = *ctx;
                callToReturn(s_fadeColour, 0x1E01F0u, rdram, ctx, runtime);
                *ctx = saved;
                FAST_WRITE32(m + 0x14u, frame.extra[1]);
                ++s_fadeHalfSteps;
            }
            FAST_WRITE32(m + 0x10u, frame.extra[1]);
        }
        callFramed(s_fadeUpdate, frame, rdram, ctx, runtime);
    }

    // Step-counted functions: a halfword counter (a0 + counter) += 1 per update and the function ends its
    // work when it reaches a halfword limit (a0 + limit). Between ticks the counter is put back and the
    // limit is raised by one for the call, so the count advances per game tick and ends on the same tick.
    struct StepCounted
    {
        uint32_t address;
        uint32_t counter;
        uint32_t limit;
    };
    constexpr StepCounted kStepCounted[] = {
        {0x1F9750u, 0x6F6u, 0x6F8u}, // enemy move actions (block +0x6F0: +6 steps, +8 duration)
    };
    constexpr int kMaxStepCounted = 32;
    PS2Runtime::RecompiledFunction s_stepOrig[kMaxStepCounted] = {};
    StepCounted s_stepSpec[kMaxStepCounted] = {};

    template <int I>
    void stepCounted(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_tick || s_gatedDepth > 0)
        {
            s_stepOrig[I](rdram, ctx, runtime);
            return;
        }
        const uint32_t base = GPR_U32(ctx, 4);
        Frame frame{};
        frame.fix = Fix::StepCount;
        frame.addr[0] = ADD32(base, s_stepSpec[I].counter);
        frame.addr[1] = ADD32(base, s_stepSpec[I].limit);
        frame.bits[0] = FAST_READ16(frame.addr[0]);
        frame.bits[1] = FAST_READ16(frame.addr[1]);
        FAST_WRITE16(frame.addr[1], static_cast<uint16_t>(frame.bits[1] + 1u));
        callFramed(s_stepOrig[I], frame, rdram, ctx, runtime);
    }

    template <int... I>
    constexpr std::array<PS2Runtime::RecompiledFunction, sizeof...(I)> stepTable(std::integer_sequence<int, I...>)
    {
        return {&stepCounted<I>...};
    }
    constexpr auto kStepTrampolines = stepTable(std::make_integer_sequence<int, kMaxStepCounted>{});

    // Debug: with PS2X_CONTROL set, <ctl>/fdump.req saves EE RAM on entry to the frame end of 8 consecutive game updates
    // (<ctl>/fdump_0..7.bin), to tell frame-locked counters from time-stepped ones (30 vs 60 fps deltas).
    PS2Runtime::RecompiledFunction s_frameEnd = nullptr;
    int s_fdumpLeft = 0;

    void fdumpStep(uint8_t *rdram)
    {
        static const char *ctl = std::getenv("PS2X_CONTROL");
        if (!ctl)
            return;
        static const std::string req = std::string(ctl) + "/fdump.req";
        // The request file is looked for every 30th frame: an open per frame on the EE thread cost ~0.3% of it and
        // waits on the disk.
        static uint32_t poll = 0u;
        if (s_fdumpLeft == 0)
        {
            if (++poll % 30u != 0u)
                return;
            if (FILE *f = std::fopen(req.c_str(), "rb"))
            {
                std::fclose(f);
                s_fdumpLeft = 8;
            }
            else
                return;
        }
        const std::string path = std::string(ctl) + "/fdump_" + std::to_string(8 - s_fdumpLeft) + ".bin";
        if (FILE *out = std::fopen(path.c_str(), "wb"))
        {
            std::fwrite(rdram, 1, 32u * 1024u * 1024u, out);
            std::fclose(out);
        }
        if (--s_fdumpLeft == 0)
            std::remove(req.c_str());
    }

    // Debug: PS2X_60FPS_UILOG=path writes a line per update in which the main camera (gp-0x6D2C) or a window (list
    // gp-0x6CC8) changed: tick, scene state, camera mode, position, target, lerp time; window flags, counter +8, x, y.
    void uiLog(uint8_t *rdram)
    {
        static const char *path = std::getenv("PS2X_60FPS_UILOG");
        if (!path)
            return;
        static std::FILE *out = std::fopen(path, "w");
        if (!out)
            return;
        static uint32_t lastCamera[7] = {};
        static std::unordered_map<uint32_t, uint32_t> lastWindow;
        static uint32_t lines = 0u;
        const uint32_t scene = FAST_READ32(sfexa_region::addr(0x451234u));
        const uint32_t camera = FAST_READ32(sfexa_region::addr(0x451244u));
        const uint32_t state = scene ? FAST_READ32(scene + 0x14u) : 0u;
        char text[2048];
        int used = 0;
        bool changed = false;
        if (camera)
        {
            constexpr uint32_t fields[7] = {0x0u, 0x4u, 0x8u, 0x10u, 0x14u, 0x18u, 0x130u};
            for (int i = 0; i < 7; ++i)
            {
                const uint32_t value = FAST_READ32(camera + fields[i]);
                changed = changed || value != lastCamera[i];
                lastCamera[i] = value;
            }
            used += std::snprintf(text + used, sizeof(text) - used, "u %u t %d s %u m %u cam %.2f %.2f %.2f tgt %.2f %.2f %.2f l %.3f",
                                  s_update, s_tick ? 1 : 0, state, FAST_READ32(camera + 0x140u), readFloat(rdram, camera),
                                  readFloat(rdram, camera + 4u), readFloat(rdram, camera + 8u), readFloat(rdram, camera + 0x10u),
                                  readFloat(rdram, camera + 0x14u), readFloat(rdram, camera + 0x18u),
                                  readFloat(rdram, camera + 0x130u));
        }
        const uint32_t list = FAST_READ32(sfexa_region::addr(0x4512A8u));
        const int32_t count = static_cast<int32_t>(FAST_READ32(sfexa_region::addr(0x4512ACu)));
        for (int32_t i = 0; list && i < count && i < 64 && used < 1900; ++i)
        {
            const uint32_t window = FAST_READ32(list + static_cast<uint32_t>(i) * 4u);
            if (!window)
                continue;
            const uint32_t x = FAST_READ32(window + 0xA0u), y = FAST_READ32(window + 0xA4u);
            const uint32_t step = FAST_READ32(window + 8u);
            const uint32_t mixed = x ^ (y * 31u) ^ (step * 131u);
            uint32_t &last = lastWindow[window];
            if (mixed == last)
                continue;
            last = mixed;
            changed = true;
            used += std::snprintf(text + used, sizeof(text) - used, " w %x f %x c %u %.1f %.1f", window, FAST_READ32(window), step,
                                  readFloat(rdram, window + 0xA0u), readFloat(rdram, window + 0xA4u));
        }
        if (!changed)
            return;
        std::fprintf(out, "%s\n", text);
        if (++lines % 30u == 0u)
            std::fflush(out);
    }

    // Debug: PS2X_60FPS_COUNTERS=path finds frame counters while the game plays. Every 120 updates at interval 2 it copies
    // the heap on 6 updates in a row; a worker classifies each word. "tick": a number that changed on every tick and never
    // between, so it moves at 30 Hz. "update": an integer stepping by 1 on every update, so it may run at double speed.
    // Hits are grouped by the class pointer found at +0 or +0x24 of the enclosing 16-byte aligned block, else by page, with
    // the scene state and a sample; the file is rewritten as hits arrive.
    constexpr uint32_t kCounterStart = 0x400000u;
    constexpr uint32_t kCounterEnd = 0x2000000u;
    constexpr uint32_t kCounterWords = (kCounterEnd - kCounterStart) / 4u;
    constexpr int kCounterBurst = 6;

    struct CounterHit
    {
        uint32_t hits = 0u;
        uint32_t address = 0u;
        uint32_t state = 0u;
        uint32_t first = 0u, last = 0u;
    };
    std::vector<uint32_t> s_counterDump[kCounterBurst];
    bool s_counterTick[kCounterBurst] = {};
    std::atomic<bool> s_counterBusy{false};
    std::map<std::tuple<int, uint32_t, uint32_t>, CounterHit> s_counterHits; // kind, class or 0, offset or page

    bool counterNumber(uint32_t word)
    {
        if (word >= 0x100000u && word < 0x2000000u)
            return false;
        float value;
        std::memcpy(&value, &word, 4u);
        const float size = std::fabs(value);
        return word < 0x100000u || (size >= 1e-4f && size < 1e6f);
    }

    void counterClassify(const char *path, uint32_t state, uint32_t burst)
    {
        const uint32_t *d[kCounterBurst];
        for (int i = 0; i < kCounterBurst; ++i)
            d[i] = s_counterDump[i].data();
        const uint32_t *last = d[kCounterBurst - 1];
        const auto owner = [&](uint32_t index, uint32_t &offset) {
            const uint32_t address = kCounterStart + index * 4u;
            for (uint32_t back = 0u; back < 0x2000u; back += 0x10u)
            {
                const uint32_t block = (address & ~0xFu) - back;
                if (block < kCounterStart)
                    break;
                const uint32_t i = (block - kCounterStart) / 4u;
                for (const uint32_t at : {0u, 9u})
                {
                    const uint32_t word = last[i + at];
                    if (word >= 0x3C0000u && word < 0x450000u && (word & 3u) == 0u)
                    {
                        offset = address - block;
                        return word;
                    }
                }
            }
            offset = address < 0x4E0000u ? address : address & ~0xFFFu;
            return 0u;
        };
        for (uint32_t w = 0u; w < kCounterWords; ++w)
        {
            const uint32_t first = d[0][w];
            if (first == last[w] && d[1][w] == first && d[2][w] == first)
                continue;
            bool onTicks = true, everyTick = true, everyUpdate = true, unit = true;
            for (int i = 1; i < kCounterBurst; ++i)
            {
                const bool changed = d[i][w] != d[i - 1][w];
                const int32_t step = static_cast<int32_t>(d[i][w] - d[i - 1][w]);
                onTicks = onTicks && (s_counterTick[i] || !changed);
                everyTick = everyTick && (!s_counterTick[i] || changed);
                everyUpdate = everyUpdate && changed;
                unit = unit && (step == 1 || step == -1);
            }
            const bool number = counterNumber(first) && counterNumber(last[w]);
            const int kind = number && onTicks && everyTick ? 0 : everyUpdate && unit && first < 0x100000u ? 1 : -1;
            if (kind < 0)
                continue;
            uint32_t offset = 0u;
            const uint32_t classPtr = owner(w, offset);
            CounterHit &hit = s_counterHits[{kind, classPtr, offset}];
            ++hit.hits;
            hit.address = kCounterStart + w * 4u;
            hit.state = state;
            hit.first = first;
            hit.last = last[w];
        }
        std::FILE *out = std::fopen(path, "w");
        if (out)
        {
            std::fprintf(out, "bursts %u\n", burst);
            for (const auto &[key, hit] : s_counterHits)
                std::fprintf(out, "%s class 0x%x off 0x%x hits %u state %u at 0x%x %08x -> %08x\n",
                             std::get<0>(key) == 0 ? "tick" : "update", std::get<1>(key), std::get<2>(key), hit.hits, hit.state,
                             hit.address, hit.first, hit.last);
            std::fclose(out);
        }
    }

    void counterSample(uint8_t *rdram)
    {
        static const char *path = std::getenv("PS2X_60FPS_COUNTERS");
        static int taken = 0;
        static uint32_t next = 0u, bursts = 0u;
        if (!path)
            return;
        if (s_requested != 2u)
        {
            taken = 0;
            return;
        }
        static uint32_t updates = 0u;
        ++updates;
        if (taken == 0 && (updates < next || s_counterBusy.load()))
            return;
        std::vector<uint32_t> &dump = s_counterDump[taken];
        dump.resize(kCounterWords);
        std::memcpy(dump.data(), rdram + kCounterStart, kCounterEnd - kCounterStart);
        s_counterTick[taken] = s_tick;
        if (++taken < kCounterBurst)
            return;
        taken = 0;
        next = updates + 120u;
        s_counterBusy = true;
        const uint32_t scene = FAST_READ32(sfexa_region::addr(0x451234u));
        const uint32_t state = scene ? FAST_READ32(scene + 0x14u) : 0u;
        std::thread([state, burst = ++bursts] {
            counterClassify(path, state, burst);
            s_counterBusy = false;
        }).detach();
    }

    // Debug: PS2X_CHARA_SPEED=path logs host ms, x, y, z of the first character at every frame end, at 30 and at 60 fps.
    void speedLog(uint8_t *rdram)
    {
        static const char *path = std::getenv("PS2X_CHARA_SPEED");
        if (!path)
            return;
        static FILE *out = std::fopen(path, "w");
        if (!out)
            return;
        static const auto start = std::chrono::steady_clock::now();
        const uint32_t p = FAST_READ32(sfexa_region::addr(0x457F70u) - 0x6D30u) + 0x520u;
        const double ms = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - start).count();
        const uint32_t attack = FAST_READ32(sfexa_region::addr(0x4957F4u)) + 0x3F38u; // block of 0x1CCCD0
        std::fprintf(out, "%.2f %.3f %.3f %.3f %u %d %d %d %x %x %x %d%c", ms, readFloat(rdram, p), readFloat(rdram, p + 4u),
                     readFloat(rdram, p + 8u), FAST_READ32(p - 0x520u + 0x440u),
                     static_cast<int16_t>(FAST_READ16(p - 0x520u + 0x5B4u)), static_cast<int32_t>(FAST_READ32(attack + 0x2Cu)),
                     static_cast<int32_t>(FAST_READ32(attack + 0x34u)), FAST_READ32(sfexa_region::addr(0x49383Cu)), FAST_READ32(sfexa_region::addr(0x493840u)),
                     FAST_READ32(sfexa_region::addr(0x495A50u)), static_cast<int32_t>(FAST_READ32(attack + 0x30u)), 10);
        static uint32_t lines = 0u;
        if ((++lines % 60u) == 0u)
            std::fflush(out);
    }

    // Debug: PS2X_SCRIPT_TRACE=path logs every script native (table 0x42D480, pairs of handlers): host ms, handler, VM
    // context, its pc, top of its stack before the call, v0 and top after, action and motion frame of the first character.
    constexpr uint32_t kNativeTable = sfexa_region::addr(0x42D480u);
    constexpr int kNativeCount = 441 * 2;
    std::array<PS2Runtime::RecompiledFunction, kNativeCount> s_nativeOrig{};
    std::array<uint32_t, kNativeCount> s_nativeAddress{};
    FILE *s_nativeOut = nullptr;

    template <int I>
    void nativeTrace(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t vm = FAST_READ32(sfexa_region::addr(0x457F70u) - 0x6CD8u);
        const uint32_t pc = FAST_READ32(vm + 4u);
        const uint32_t sp = FAST_READ32(vm + 0x14u);
        const uint32_t top[2] = {FAST_READ32(sp - 4u), FAST_READ32(sp - 8u)};
        s_nativeOrig[I](rdram, ctx, runtime);
        static const auto start = std::chrono::steady_clock::now();
        const double ms = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - start).count();
        const uint32_t chara = FAST_READ32(sfexa_region::addr(0x457F70u) - 0x6D30u);
        const uint32_t motion = FAST_READ32(chara + 0x20u);
        std::fprintf(s_nativeOut, "%.2f %x vm=%x pc=%x in=%x,%x v0=%x out=%x a=%u f=%.2f%c", ms, s_nativeAddress[I], vm, pc,
                     top[0], top[1], GPR_U32(ctx, 2), FAST_READ32(FAST_READ32(vm + 0x14u) - 4u), FAST_READ32(chara + 0x440u),
                     motion ? readFloat(rdram, motion + 0x18u) : 0.0f, 10);
    }

    template <int... I>
    constexpr std::array<PS2Runtime::RecompiledFunction, sizeof...(I)> nativeTable(std::integer_sequence<int, I...>)
    {
        return {&nativeTrace<I>...};
    }
    constexpr auto kNativeTrampolines = nativeTable(std::make_integer_sequence<int, kNativeCount>{});

    void nativeTraceInstall(uint8_t *rdram, PS2Runtime *runtime)
    {
        static bool done = false;
        if (done)
            return;
        done = true;
        const char *path = std::getenv("PS2X_SCRIPT_TRACE");
        if (!path || !(s_nativeOut = std::fopen(path, "w")))
            return;
        std::setvbuf(s_nativeOut, nullptr, _IOFBF, 1u << 16);
        int used = 0;
        for (int i = 0; i < kNativeCount; ++i)
        {
            const uint32_t address = FAST_READ32(kNativeTable + static_cast<uint32_t>(i) * 4u);
            bool seen = false;
            for (int j = 0; j < used; ++j)
                seen = seen || s_nativeAddress[j] == address;
            if (seen)
                continue;
            s_nativeAddress[used] = address;
            s_nativeOrig[used] = runtime->lookupFunction(address);
            runtime->registerFunction(address, kNativeTrampolines[used++]);
        }
    }

    constexpr uint32_t kGuardStart = 0x100000u;
    constexpr uint32_t kGuardSize = 0x2A0000u;
    uint8_t *s_guardRdram = nullptr;
    R5900Context *volatile s_guardCtx = nullptr;

    // Debug: what a fatal fault or a hang leaves behind: game state in the log and all of RAM in the control directory.
    void trapReport(const char *kind, uint8_t *rdram)
    {
        static std::atomic<int> dumps{0};
        std::fprintf(stderr, "[trap:%s] update %u tick %d requested %u gate %llx\n", kind, s_update, s_tick ? 1 : 0, s_requested, static_cast<unsigned long long>(s_gateKey));
        if (R5900Context *const ctx = s_guardCtx)
        {
            std::fprintf(stderr, "[trap:%s] pc %x ra %x sp %x v0 %x v1 %x a0 %x a1 %x a2 %x a3 %x s0 %x s1 %x s2 %x s3 %x\n", kind, ctx->pc,
                         GPR_U32(ctx, 31), GPR_U32(ctx, 29), GPR_U32(ctx, 2), GPR_U32(ctx, 3), GPR_U32(ctx, 4), GPR_U32(ctx, 5),
                         GPR_U32(ctx, 6), GPR_U32(ctx, 7), GPR_U32(ctx, 16), GPR_U32(ctx, 17), GPR_U32(ctx, 18), GPR_U32(ctx, 19));
            const uint32_t sp = GPR_U32(ctx, 29);
            if (rdram != nullptr && sp >= 0x100000u && sp < 0x1FFF000u)
                for (uint32_t offset = 0u; offset < 0x400u; offset += 4u)
                {
                    uint32_t word;
                    std::memcpy(&word, rdram + sp + offset, 4u);
                    if (word >= kGuardStart && word < kGuardStart + kGuardSize && (word & 3u) == 0u)
                        std::fprintf(stderr, "[trap:%s] stack +%x %x\n", kind, offset, word);
                }
        }
        const char *ctl = std::getenv("PS2X_CONTROL");
        if (ctl == nullptr || rdram == nullptr || dumps.fetch_add(1) >= 8)
            return;
        char path[640];
        std::snprintf(path, sizeof(path), "%s/%s_%u.bin", ctl, kind, s_update);
        if (FILE *out = std::fopen(path, "wb"))
        {
            std::fwrite(rdram, 1u, 0x2000000u, out);
            std::fclose(out);
            std::fprintf(stderr, "[trap:%s] ram %s\n", kind, path);
        }
    }

#if defined(_WIN32)
    // Debug: reports a fatal host fault, then lets it end the process.
    long __stdcall faultHandler(void *pointers)
    {
        uint8_t *record = static_cast<uint8_t *>(static_cast<void **>(pointers)[0]);
        uint8_t *context = static_cast<uint8_t *>(static_cast<void **>(pointers)[1]);
        const uint32_t code = *reinterpret_cast<uint32_t *>(record);
        // Illegal instruction, division, access, stack overflow, heap corruption. C++ exceptions are 0xE0000000 and up.
        static int faults = 0;
        if (code >= 0xC0000000u && code < 0xE0000000u && ++faults <= 8)
        {
            std::fprintf(stderr, "[host:fault] code %x target %p rip +0x%llx frame %u\n", code, *reinterpret_cast<void **>(record + 0x28u),
                         static_cast<unsigned long long>(*reinterpret_cast<uint64_t *>(context + 0xF8u) - reinterpret_cast<uint64_t>(&__ImageBase)), s_update);
            if (code != 0xC00000FDu)
                trapReport("fault", s_guardRdram);
        }
        return 0;
    }
#endif

    // 0x274D90 ParticlePoolDraw(pool): walks the elements until it has found live count (+0x60) live ones, with no limit.
    // A live count above the real one walks all of RAM, wraps to the code and fills the packet buffer past its end, over
    // the material table 0x89BEC0 (hang in text 0x2AAA84 in gb43). A count that disagrees with the elements is corrected here.
    PS2Runtime::RecompiledFunction s_particleDraw = nullptr;
    void particleDraw60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t pool = GPR_U32(ctx, 4);
        const uint32_t base = FAST_READ32(pool + 0x88u);
        const uint32_t stride = FAST_READ32(pool + 0x8Cu);
        const int32_t count = static_cast<int32_t>(FAST_READ32(pool + 0x90u));
        if (base >= 0x100000u && base < 0x2000000u && stride != 0u && count > 0 && count <= 0x4000)
        {
            int32_t actual = 0;
            uint32_t element = base;
            for (int32_t i = 0; i < count; ++i, element += stride)
                if ((FAST_READ16(element + 0xEu) & 1u) != 0u)
                    ++actual;
            const int32_t live = static_cast<int32_t>(FAST_READ32(pool + 0x60u));
            if (live != actual)
            {
                static int reports = 0;
                if (++reports <= 64)
                    std::fprintf(stderr, "[pool:live] update %u tick %d pool %x live %d actual %d count %d stride %x age %d half %d spin %d ra %x\n", s_update, s_tick ? 1 : 0, pool, live, actual, count,
                                 stride, static_cast<int32_t>(FAST_READ32(pool + 0x64u)), s_particleHalf.count(pool) ? 1 : 0, s_particleSpin.count(pool) ? 1 : 0, GPR_U32(ctx, 31));
                FAST_WRITE32(pool + 0x60u, static_cast<uint32_t>(actual));
            }
        }
        s_particleDraw(rdram, ctx, runtime);
    }

    volatile uint32_t s_frameCount = 0u;

    // Debug: field frames stopped for 10 s. Reports once per stop.
    void hangWatch(uint8_t *rdram)
    {
        uint32_t last = 0u;
        int still = 0;
        for (;;)
        {
            std::this_thread::sleep_for(std::chrono::seconds(1));
            const uint32_t now = s_frameCount;
            still = now == last ? still + 1 : 0;
            last = now;
            if (still == 10 && s_requested == 2u)
            {
                std::fprintf(stderr, "[trap:hang] frame %u\n", now);
                trapReport("hang", rdram);
            }
        }
    }

    void faultWatch(uint8_t *rdram, R5900Context *ctx)
    {
        s_guardCtx = ctx;
        if (s_guardRdram)
            return;
        s_guardRdram = rdram;
#if defined(_WIN32)
        using AddHandlerFn = void *(__stdcall *)(unsigned long, long(__stdcall *)(void *));
        reinterpret_cast<AddHandlerFn>(__imp_AddVectoredExceptionHandler)(1u, &faultHandler);
#endif
        std::thread(hangWatch, rdram).detach();
    }
    // Savestate section and its values at start (switch60 resets the half-step state with them).
    void stateIo60(ps2x::StateIo &s);
    std::vector<uint8_t> s_defaults60;
    bool s_frameEndFull = false; // PS2X_CONTROL / PS2X_60FPS_TRACE: the frame end's debug work also with 60 fps off

    // A menu change of 60 fps, at the end of a game frame (frameEnd): on at once; off on a frame that closes a
    // requested interval (the gated code has run as many ticks as at 30 fps) and outside any hooked call. The
    // half-step state starts from its values at start, the game's frame interval gets the value it asked for (off)
    // or 1 (on), and the function table gets the hooks or the game's functions.
    void switch60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const bool want = ps2_host_menu::want60fps().load(std::memory_order_relaxed);
        if (want == s_enabled || s_hooks.empty() || !s_frames.empty() || s_gatedDepth != 0 || (s_enabled && !s_tick))
            return;
        const uint32_t interval = ADD32(GPR_U32(ctx, 28), 0xFFFF8014u);
        const uint32_t requested = want ? std::max(1u, FAST_READ32(interval)) : s_requested;
        {
            ps2x::StateIo s(s_defaults60.data(), s_defaults60.size());
            stateIo60(s);
        }
        s_requested = requested;
        s_update = 0;
        s_tick = true;
        FAST_WRITE32(interval, want ? 1u : requested);
        setHooks(*runtime, want);
        s_enabled = want;
        std::fprintf(stderr, "[sfexa] 60 fps %s while running (host settings menu), game interval %u, frame %u%c",
                     want ? "on" : "off", requested, unsigned(s_frameCount), 10);
    }

    // Debug: PS2X_60FPS_FX30=1 finds what is drawn at 60 but changes at 30, and what blinks, at the draw level (every
    // effect, model and UI element alike). Keys: the return address of an immediate batch (0x12EBE0 .. 0x12EC00, the
    // vertex data the caller wrote) or of a model draw (0x1914B0, the world matrices of its nodes), plus the first
    // return address further up the guest stack. Per field update the drawn data of a key is hashed; every 300 updates:
    //  [fx30] a key whose data changed on ticks only (changes between ticks: 0) while drawn on both;
    //  [fxblink] a key that appeared and vanished, with its shortest and longest on / off runs in updates.
    struct FxStat
    {
        uint64_t lastHash = 0u;
        uint32_t lastSeen = 0xFFFFFFFFu, onTick = 0u, offTick = 0u, drawn = 0u, toggles = 0u;
        uint32_t runStart = 0u, onMin = 0xFFFFFFFFu, onMax = 0u, offMin = 0xFFFFFFFFu, offMax = 0u;
        bool visible = false;
    };
    bool s_fxOn = false;
    uint32_t s_fxUpdate = 0u;
    std::unordered_map<uint64_t, FxStat> s_fxStats;
    std::unordered_map<uint64_t, uint64_t> s_fxCurrent;
    std::unordered_map<uint64_t, bool> s_fxModelKeys;
    uint64_t s_fxBatchKey = 0u;
    uint32_t s_fxBatchStart = 0u;
    PS2Runtime::RecompiledFunction s_fxBatchBegin = nullptr, s_fxBatchEnd = nullptr, s_fxModelDraw = nullptr;

    uint64_t fxKey(uint8_t *rdram, R5900Context *ctx)
    {
        const uint32_t ra = GPR_U32(ctx, 31);
        uint32_t caller = 0u;
        const uint32_t sp = GPR_U32(ctx, 29);
        for (uint32_t off = 0u; off < 0x100u; off += 4u)
        {
            const uint32_t word = FAST_READ32(sp + off);
            if (word == ra || word < 0x100010u || word >= 0x3D9000u || (word & 3u) != 0u)
                continue;
            const uint32_t call = FAST_READ32(word - 8u);
            if ((call >> 26) == 3u || (call & 0xFC00003Fu) == 9u)
            {
                caller = word;
                break;
            }
        }
        return (static_cast<uint64_t>(ra) << 32) | caller;
    }

    uint64_t fxMix(uint64_t h, uint32_t word)
    {
        h ^= word;
        h *= 0x100000001B3ull;
        return h ^ (h >> 29);
    }

    void fxAdd(uint64_t key, uint64_t hash)
    {
        uint64_t &slot = s_fxCurrent[key];
        slot = slot * 31u + hash + 1u; // the order of calls under one key is stable between updates
    }

    // The draw matrix (0x1A7F80(matrix, slot)) last set before a batch: local-space batches (a unit quad placed by its
    // matrix) change only through it.
    uint64_t s_fxMatrixHash = 0u;
    PS2Runtime::RecompiledFunction s_fxSetMatrix = nullptr;
    void fxSetMatrix60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t matrix = GPR_U32(ctx, 4);
        uint64_t h = 0xCBF29CE484222325ull;
        if (matrix >= 0x100000u && (matrix & 0x1FFFFFFu) <= 0x1FFFFC0u && (matrix >> 28) != 7u)
            for (uint32_t w = 0u; w < 0x40u; w += 4u)
                h = fxMix(h, FAST_READ32(matrix + w));
        s_fxMatrixHash = h;
        s_fxSetMatrix(rdram, ctx, runtime);
    }

    void fxBatchBegin60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint64_t key = s_fxOn && s_requested == 2u ? fxKey(rdram, ctx) : 0u;
        s_fxBatchBegin(rdram, ctx, runtime);
        s_fxBatchKey = key;
        s_fxBatchStart = GPR_U32(ctx, 2);
    }

    void fxBatchEnd60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t end = GPR_U32(ctx, 4);
        if (s_fxBatchKey && end > s_fxBatchStart && end - s_fxBatchStart <= 0x10000u)
        {
            uint64_t h = 0xCBF29CE484222325ull;
            for (uint32_t a = s_fxBatchStart; a < end; a += 4u)
                h = fxMix(h, FAST_READ32(a));
            fxAdd(s_fxBatchKey, h ^ s_fxMatrixHash); // vertices in local space move with the draw matrix
        }
        s_fxBatchKey = 0u;
        s_fxBatchEnd(rdram, ctx, runtime);
    }

    void fxModelDraw60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_fxOn && s_requested == 2u)
        {
            rootHalfPlace(rdram, ctx, runtime); // the drawn nodes, as the model draw hook below places them
            const uint32_t model = GPR_U32(ctx, 4);
            const uint32_t count = std::min<uint32_t>(FAST_READ16(model + 0xEu), 256u);
            const uint32_t nodes = FAST_READ32(model + 0x14u);
            uint64_t h = 0xCBF29CE484222325ull;
            if (nodes && (nodes & 0x1FFFFFFu) < 0x1FFF000u)
                for (uint32_t i = 0u; i < count; ++i)
                {
                    const uint32_t node = FAST_READ32(nodes + i * 4u);
                    if (!node || (node & 0x1FFFFFFu) >= 0x1FFFF00u)
                        continue;
                    for (uint32_t w = 0u; w < 0x40u; w += 4u)
                        h = fxMix(h, FAST_READ32(node + w));
                }
            const uint64_t key = fxKey(rdram, ctx);
            fxAdd(key, h ^ model);
            s_fxModelKeys[key] = true;
        }
        s_fxModelDraw(rdram, ctx, runtime);
    }

    void fxEvaluate(uint8_t *rdram, bool tick)
    {
        if (!s_fxOn)
            return;
        if (s_requested != 2u)
        {
            s_fxCurrent.clear();
            return;
        }
        const uint32_t u = ++s_fxUpdate;
        for (const auto &[key, hash] : s_fxCurrent)
        {
            FxStat &st = s_fxStats[key];
            if (st.lastSeen == u - 1u && st.visible)
            {
                ++st.drawn;
                if (hash != st.lastHash)
                    ++(tick ? st.onTick : st.offTick);
            }
            if (!st.visible)
            {
                if (st.lastSeen != 0xFFFFFFFFu)
                {
                    const uint32_t run = u - st.runStart;
                    st.offMin = std::min(st.offMin, run);
                    st.offMax = std::max(st.offMax, run);
                    ++st.toggles;
                }
                st.visible = true;
                st.runStart = u;
            }
            st.lastHash = hash;
            st.lastSeen = u;
        }
        for (auto &[key, st] : s_fxStats)
            if (st.visible && st.lastSeen != u)
            {
                const uint32_t run = u - st.runStart;
                st.onMin = std::min(st.onMin, run);
                st.onMax = std::max(st.onMax, run);
                st.visible = false;
                st.runStart = u;
                ++st.toggles;
            }
        s_fxCurrent.clear();
        s_subTickSiteStats = true;
        if (u % 60u == 0u)
            subTickReadDeny();
        if (u % 300u != 0u)
            return;
        const uint32_t scene = FAST_READ32(sfexa_region::addr(0x451234u));
        const uint32_t state = scene ? FAST_READ32(scene + 0x14u) : 0u;
        if (s_rootHalfDraws || s_poseHalfDraws || s_iceHalfDraws || s_trailHalfDraws || s_rayCopies)
            std::fprintf(stderr, "[fxroot] u %u model roots half stepped %u, poses half stepped %u, arc 0x3D96E0 half time draws %u, trail half draws %u, ray copies %u, roots kept %zu%c",
                         u, s_rootHalfDraws, s_poseHalfDraws, s_iceHalfDraws, s_trailHalfDraws, s_rayCopies, s_rootPoses.size(), 10);
        s_rootHalfDraws = s_poseHalfDraws = s_iceHalfDraws = s_trailHalfDraws = s_rayCopies = 0u;
        if (s_subTickStats.windows)
            std::fprintf(stderr, "[fxsub] u %u sub-tick draw windows %llu, object loads %llu, counts %llu, conversions moved %llu%c", u,
                         (unsigned long long)s_subTickStats.windows, (unsigned long long)s_subTickStats.loads,
                         (unsigned long long)s_subTickStats.counters, (unsigned long long)g_subTickConversions, 10);
        auto dumpSites = [&](const char *kind, std::unordered_map<uint32_t, SubTickSite> &sites, bool conversions) {
            std::vector<std::pair<uint32_t, SubTickSite>> list(sites.begin(), sites.end());
            std::sort(list.begin(), list.end(), [](const auto &a, const auto &b) { return a.second.n > b.second.n; });
            for (size_t i = 0; i < list.size() && i < 80u; ++i)
            {
                const SubTickSite &t = list[i].second;
                if (conversions)
                    std::fprintf(stderr, "[fxsub:%s] u %u pc %06x draw %06x n %llu moved %llu k %d..%d value %.3f..%.3f%c", kind, u,
                                 list[i].first, t.draw, (unsigned long long)t.n, (unsigned long long)t.moved, t.kMin, t.kMax,
                                 t.vMin, t.vMax, 10);
                else
                    std::fprintf(stderr, "[fxsub:%s] u %u pc %06x draw %06x n %llu field +0x%x/%u d %d..%d%c", kind, u, list[i].first,
                                 t.draw, (unsigned long long)t.n, t.offset, t.width, t.kMin, t.kMax, 10);
            }
            sites.clear();
        };
        dumpSites("load", s_subTickLoadSites, false);
        dumpSites("cvt", s_subTickConvertSites, true);
        s_subTickStats = {};
        g_subTickConversions = 0u;
        if (s_deathHalfDraws)
            std::fprintf(stderr, "[fxdeath] u %u half step fade draws %u%c", u, s_deathHalfDraws, 10);
        s_deathHalfDraws = 0u;
        for (const auto &[update, why] : s_halfWhy)
            if (why.calls)
                std::fprintf(stderr, "[fxhalf] u %u update 0x%x calls %u no-tick-entry %u not-next %u written %u size %u stepped %u words %u\n",
                             u, update, why.calls, why.noEntry, why.notNext, why.written, why.size, why.stepped, why.words);
        s_halfWhy.clear();
        for (const auto &[desc, o] : s_fxObjs)
        {
            const uint32_t update = FAST_READ32(desc + 8u), draw = FAST_READ32(desc + 16u);
            bool gatedClass = false;
            for (int i = 0; i < kMaxGated && s_gatedAddress[i]; ++i)
                gatedClass |= s_gatedAddress[i] == update;
            char tag[5] = {char(o.tag), char(o.tag >> 8), char(o.tag >> 16), char(o.tag >> 24), 0};
            for (char &c : tag)
                if (c && (c < 0x20 || c > 0x7E))
                    c = '?';
            std::fprintf(stderr, "[fxobj] u %u class 0x%x tag %s update 0x%x%s draw 0x%x created %u (between ticks %u)%c", u, desc,
                         tag, update, gatedClass ? " gated" : "", draw, o.count, o.between, 10);
        }
        s_fxObjs.clear();
        for (auto it = s_fxStats.begin(); it != s_fxStats.end();)
        {
            FxStat &st = it->second;
            const uint32_t ra = static_cast<uint32_t>(it->first >> 32), caller = static_cast<uint32_t>(it->first);
            const char *kind = s_fxModelKeys.count(it->first) ? "model" : "batch";
            if (st.onTick >= 6u && st.offTick == 0u && st.drawn >= 20u)
                std::fprintf(stderr, "[fx30] u %u state %u %s ra 0x%x caller 0x%x changes on ticks %u between 0 drawn %u\n", u,
                             state, kind, ra, caller, st.onTick, st.drawn);
            else if (st.onTick >= 6u && st.offTick > 0u && st.offTick * 3u < st.onTick && st.drawn >= 20u)
                std::fprintf(stderr, "[fx30mix] u %u state %u %s ra 0x%x caller 0x%x changes on ticks %u between %u drawn %u%c", u,
                             state, kind, ra, caller, st.onTick, st.offTick, st.drawn, 10);
            if (st.toggles >= 4u && st.onMax && st.offMax)
                std::fprintf(stderr, "[fxblink] u %u state %u %s ra 0x%x caller 0x%x toggles %u on %u..%u off %u..%u\n", u,
                             state, kind, ra, caller, st.toggles, st.onMin, st.onMax, st.offMin, st.offMax);
            if (st.lastSeen + 600u < u)
            {
                it = s_fxStats.erase(it);
                continue;
            }
            st.onTick = st.offTick = st.drawn = st.toggles = 0u;
            st.onMin = st.offMin = 0xFFFFFFFFu;
            st.onMax = st.offMax = 0u;
            ++it;
        }
    }

    // 0x334E80 ScreenTintDraw(): full-screen quad in the colour at gp-0x6AE4 (RGBA bytes; set by 0x334FE0, which
    // script command 0x21AE20 calls; cleared by 0x334E60 on a location load). A script that fades it sets it on
    // every script step, and scripts run on ticks: such a fade would move 30 times a second. (The location fade-in is
    // the colour fade of 0x1DFB90, see fadeUpdate60; this tint stayed 0 through transitions.) At native 60
    // a tick draws the tint halfway between the previous tick's and its own, the update after it the tick's own
    // (half a tick later, never past the script's value). Jumps (more than 0x20 in a channel) are drawn as they are.
    // PS2X_60FPS_TINTHALF=0 = off.
    PS2Runtime::RecompiledFunction s_screenTint = nullptr;
    bool s_tintHalfOn = true;
    uint32_t s_tintUpdate = 0xFFFFFFFFu, s_tintCur = 0u, s_tintPrev = 0u, s_tintHalfDraws = 0u;

    void screenTint60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t address = ADD32(GPR_U32(ctx, 28), 0xFFFF951Cu);
        const uint32_t now = FAST_READ32(address);
        if (!s_tintHalfOn || s_requested != 2u || !s_tick)
        {
            s_screenTint(rdram, ctx, runtime);
            return;
        }
        if (s_tintUpdate != s_update)
        {
            s_tintPrev = s_update - s_tintUpdate == 2u ? s_tintCur : now;
            s_tintCur = now;
            s_tintUpdate = s_update;
        }
        uint32_t mid = 0u;
        for (int c = 0; c < 4; ++c)
        {
            const int a = static_cast<int>((s_tintPrev >> (c * 8)) & 0xFFu), b = static_cast<int>((now >> (c * 8)) & 0xFFu);
            if (a - b > 0x20 || b - a > 0x20)
            {
                s_screenTint(rdram, ctx, runtime);
                return;
            }
            mid |= static_cast<uint32_t>((a + b + 1) / 2) << (c * 8);
        }
        if (mid == now)
        {
            s_screenTint(rdram, ctx, runtime);
            return;
        }
        ++s_tintHalfDraws;
        Frame frame{};
        frame.fix = Fix::Restore;
        frame.addr[0] = address;
        frame.bits[0] = now;
        FAST_WRITE32(address, mid);
        callFramed(s_screenTint, frame, rdram, ctx, runtime);
    }

    // Scene loads. The scene state machine 0x1B6DF0 loads a location in state 0x17 (0x1B from the menu) and runs it
    // in state 0x1C from the next update on. The location script (0x1B9B30, gated) sets the screen fade on its first
    // run; when the first 0x1C update fell between ticks the new location was drawn once unfaded (one lit frame with
    // "Now Loading" between black frames). The first update after a load is made a tick (PS2X_60FPS_LOADTICK=0 off).
    // Trap (always on, transitions only): "[load]" lines for state changes and the updates after a load (tick, scene
    // timer, script tint gp-0x6AE4, screen fade 0x495DF0, colour fade of the manager gp-0x6D08: colour, on, step);
    // PS2X_60FPS_LOADDUMP=<dir> also saves EE RAM at the end of the first 16 updates after the first load.
    bool s_loadTickOn = true;
    uint32_t s_loadLastState = 0xFFFFFFFFu, s_loadRephases = 0u;
    int s_loadWatch = 0, s_loadDumped = 0, s_loadDumpLeft = 0;

    bool loadTrap(uint8_t *rdram, R5900Context *ctx, bool tick)
    {
        const uint32_t scene = FAST_READ32(sfexa_region::addr(0x451234u));
        if (scene == 0u || scene >= 0x1FFFF00u)
            return false;
        const uint32_t state = FAST_READ32(scene + 0x14u);
        const uint32_t last = s_loadLastState;
        s_loadLastState = state;
        const bool loaded = (last == 0x17u || last == 0x1Bu) && state == 0x1Cu;
        static const char *dumpDir = std::getenv("PS2X_60FPS_LOADDUMP");
        if (state != last && last != 0xFFFFFFFFu)
        {
            std::fprintf(stderr, "[load] state %u -> %u update %u tick %d interval %u%s%c", last, state, s_update,
                         tick ? 1 : 0, s_requested, loaded ? " (load done)" : "", 10);
            if (loaded)
            {
                s_loadWatch = 40;
                if (dumpDir && s_loadDumped == 0)
                {
                    s_loadDumped = 1;
                    s_loadDumpLeft = 16;
                }
            }
            else if (s_loadWatch < 4)
                s_loadWatch = 4;
        }
        if (s_loadWatch > 0)
        {
            --s_loadWatch;
            const uint32_t fade = sfexa_region::addr(0x495DF0u);
            const uint32_t manager = FAST_READ32(ADD32(GPR_U32(ctx, 28), 0xFFFF92F8u));
            std::fprintf(stderr, "[load] u %u tick %d state %u t %u tint %08x half draws %u fade a %u lvl %.3f rate %.3f dir %u colour %08x on %u step %d/%d half %u%c",
                         s_update, tick ? 1 : 0, state, FAST_READ32(scene + 0x1Cu),
                         FAST_READ32(ADD32(GPR_U32(ctx, 28), 0xFFFF951Cu)), s_tintHalfDraws, FAST_READ8(fade + 3u),
                         readFloat(rdram, fade + 0x44u), readFloat(rdram, fade + 0x48u), FAST_READ32(fade + 0x4Cu),
                         manager ? FAST_READ32(manager) : 0u, manager ? FAST_READ32(manager + 0x18u) : 0u,
                         manager ? static_cast<int32_t>(FAST_READ32(manager + 0x10u)) : -1,
                         manager ? static_cast<int32_t>(FAST_READ32(manager + 0x14u)) : -1, s_fadeHalfSteps, 10);
        }
        if (s_loadDumpLeft > 0)
        {
            const std::string path = std::string(dumpDir) + "/load_" + std::to_string(16 - s_loadDumpLeft) + "_u" +
                                     std::to_string(s_update) + (tick ? "_tick" : "_half") + ".bin";
            if (FILE *out = std::fopen(path.c_str(), "wb"))
            {
                std::fwrite(rdram, 1, 32u * 1024u * 1024u, out);
                std::fclose(out);
            }
            --s_loadDumpLeft;
        }
        return loaded;
    }

    void frameEnd(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (!s_enabled && !s_frameEndFull)
        {
            switch60(rdram, ctx, runtime);
            s_frameEnd(rdram, ctx, runtime);
            return;
        }
        faultWatch(rdram, ctx);
        ++s_frameCount;
        uiLog(rdram);
        speedLog(rdram);
        nativeTraceInstall(rdram, runtime);
        if (s_nativeOut)
            std::fflush(s_nativeOut);
        windowHalfRestore(rdram);
        cameraRestore(rdram);
        cameraZonesRestore(rdram);
        counterSample(rdram);
        fxEvaluate(rdram, s_tick);
        {
            const uint32_t scene = FAST_READ32(sfexa_region::addr(0x451234u));
            sfexa_rate::sample(rdram, scene != 0u && FAST_READ32(scene + 0x14u) == 28u);
        }
        // Advances before the original: a thread switch in the frame wait unwinds through this function, and code
        // after the call is then skipped (ticks stuck for dozens of frames, dialogs drawn in bursts).
        const bool tick = s_tick;
        const bool loaded = loadTrap(rdram, ctx, tick);
        if (s_enabled)
        {
            if (tick)
            {
                s_padEdges = s_padRepeats = 0u;
                s_particleHalf.clear(); // a pool still here was not updated on this tick: its owner is gone
                rootPosesTick();
                iceTick();
            }
            else if (const uint32_t pad = padPressedAddress(rdram))
            {
                s_padEdges |= FAST_READ32(pad);
                s_padRepeats |= FAST_READ32(pad + 8u);
            }
            ++s_update;
            s_tick = s_requested <= 1u || (s_update % s_requested) == 0u;
            if (loaded && s_loadTickOn && !s_tick)
            {
                s_update += s_requested - s_update % s_requested;
                s_tick = true;
                ++s_loadRephases;
                std::fprintf(stderr, "[load] first update after the load made a tick (%u)%c", s_loadRephases, 10);
            }
            if (s_tick)
                s_gatePools.clear();
        }
        switch60(rdram, ctx, runtime);
        fdumpStep(rdram);
        s_frameEnd(rdram, ctx, runtime);
        // Debug: PS2X_60FPS_TRACE=addr[r],addr[r],... (hex, r = float) prints those words once per game tick,
        // keyed by the scene state timer (0x1B6D50), to compare 30 and 60 fps runs tick by tick.
        static const char *trace = std::getenv("PS2X_60FPS_TRACE");
        if (trace && tick)
        {
            const uint32_t scene = FAST_READ32(ADD32(GPR_U32(ctx, 28), 0xFFFF92C4u));
            std::string line = "[60fps:trace] state=" + std::to_string(FAST_READ32(scene + 0x14u)) +
                               " t=" + std::to_string(FAST_READ32(scene + 0x1Cu));
            for (const char *p = trace; *p;)
            {
                char *end = nullptr;
                const uint32_t address = static_cast<uint32_t>(std::strtoul(p, &end, 16));
                if (end == p)
                    break;
                char value[32];
                if (*end == 'r')
                {
                    std::snprintf(value, sizeof(value), " %.3f", readFloat(rdram, address));
                    ++end;
                }
                else
                    std::snprintf(value, sizeof(value), " %d", static_cast<int32_t>(FAST_READ32(address)));
                line += value;
                p = *end ? end + 1 : end;
            }
            std::fprintf(stderr, "%s\n", line.c_str());
            // PS2X_60FPS_TRACE_RANGE=addr,bytes: also the words of that range that changed since the last tick.
            static const char *range = std::getenv("PS2X_60FPS_TRACE_RANGE");
            if (range)
            {
                static std::vector<uint32_t> last;
                char *end = nullptr;
                const uint32_t base = static_cast<uint32_t>(std::strtoul(range, &end, 16));
                const uint32_t bytes = *end ? static_cast<uint32_t>(std::strtoul(end + 1, nullptr, 16)) : 0u;
                last.resize(bytes / 4u);
                std::string changed = "[60fps:range] t=" + std::to_string(FAST_READ32(scene + 0x1Cu));
                for (uint32_t i = 0; i < bytes / 4u; ++i)
                {
                    const uint32_t value = FAST_READ32(base + i * 4u);
                    if (value != last[i])
                    {
                        char item[32];
                        std::snprintf(item, sizeof(item), " %x=%x", i * 4u, value);
                        changed += item;
                        last[i] = value;
                    }
                }
                std::fprintf(stderr, "%s\n", changed.c_str());
            }
        }
    }

    // Diagnostic only: entry probes survive scheduler unwinds because nothing is restored after a call.
    PS2Runtime::RecompiledFunction s_dialogOriginal[3]{};
    template <int Slot>
    void dialogProbe(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t a0 = GPR_U32(ctx, 4);
        const uint32_t gp = GPR_U32(ctx, 28);
        const uint32_t scene = FAST_READ32(gp - 0x6D3Cu);
        const uint32_t state = scene < 0x1FFFF00u ? FAST_READ32(scene + 0x14u) : 0u;
        const uint32_t timer = scene < 0x1FFFF00u ? FAST_READ32(scene + 0x1Cu) : 0u;
        static uint32_t lines = 0;
        if constexpr (Slot == 0)
        {
            struct Seen { uint32_t address = 0, flags = 0, text = 0, timer = 0; };
            static std::array<Seen, 64> seen{};
            if (a0 && a0 < 0x1FFFF00u)
            {
                const uint32_t flags = FAST_READ32(a0), text = FAST_READ32(a0 + 0x70u);
                Seen &last = seen[(a0 >> 4u) % seen.size()];
                if (lines < 2000 && (last.address != a0 || last.flags != flags || last.text != text || timer - last.timer >= 300u))
                {
                    std::fprintf(stderr, "[dialog:probe] obj=%08x flags=%08x text=%08x count=%u ra=%08x state=%x t=%u\n",
                                 a0, flags, text, FAST_READ32(a0 + 8u), GPR_U32(ctx, 31), state, timer);
                    last = {a0, flags, text, timer};
                    ++lines;
                }
            }
        }
        else if (lines++ < 1000)
            std::fprintf(stderr, "[dialog:probe] %s a0=%08x ra=%08x state=%x t=%u\n",
                         Slot == 1 ? "set-state" : "close-text", a0, GPR_U32(ctx, 31), state, timer);
        s_dialogOriginal[Slot](rdram, ctx, runtime);
    }

    // Savestate: the tick and half-step state between frames. Function pointers, settings and debug
    // counters stay out.
    void stateIo60(ps2x::StateIo &s)
    {
        // Transient render cache: rebuild after load, keeping the existing save-section layout intact.
        if (s.loading())
        {
            s_effectModelPoses.clear();
            s_gateGridEntries.clear();
            s_hudHalf = {};
            s_zonesPrevSetUpdate = 0xFFFFFFFFu;
            s_zonesTickShownUpdate = 0xFFFFFFFFu;
            s_zonesTickHalf = 0u;
        }
        s.io(s_requested);
        s.io(s_update);
        s.io(s_tick);
        s.io(s_gatedDepth);
        s.io(s_vsyncWaiters);
        s.io(s_frames);
        s.io(s_padEdges);
        s.io(s_padRepeats);
        s.io(s_motionEnds);
        s.io(s_outerGate);
        s.io(s_replayGate);
        s.io(s_gatePools);
        s.io(s_gateKey);
        s.io(s_objectHalf);
        s.io(s_worldActive);
        s.io(s_softBodyHalf);
        s.io(s_modelFrame);
        s.io(s_particleHalf);
        s.io(s_particleSpin);
        s.io(s_listMenuRequested);
        s.io(s_windowKeep);
        s.io(s_windowHalf);
        s.io(s_windowTarget);
        s.io(s_cameraTrue);
        s.io(s_cameraShown);
        s.io(s_cameraValid);
        s.io(s_cameraMoved);
        s.io(s_cameraFovTrue);
        s.io(s_cameraFovShown);
        s.io(s_cameraHalf);
        s.io(s_cameraTick);
        s.io(s_cameraTickFov);
        s.io(s_cameraTickHeight);
        s.io(s_cameraZoom);
        s.io(s_zonesSet);
        s.io(s_zonesBase);
        s.io(s_zonesSetUpdate);
        s.io(s_zonesHeld);
        s.io(s_materialTimes);
        if (s.loading())
            s_worldMaterialTimes.clear();
    }

    void apply(PS2Runtime &runtime)
    {
        runtime.addStateSection("60fps", &stateIo60);
        if (const char *trace = std::getenv("PS2X_DIALOG_TRACE"); trace && trace[0] == '1')
        {
            constexpr uint32_t addresses[] = {0x220290u, 0x1B6D20u, 0x21F370u};
            const PS2Runtime::RecompiledFunction probes[] = {&dialogProbe<0>, &dialogProbe<1>, &dialogProbe<2>};
            for (unsigned i = 0; i < 3; ++i)
                if ((s_dialogOriginal[i] = runtime.lookupFunction(addresses[i])))
                    runtime.registerFunction(addresses[i], probes[i]);
        }
        // PS2X_60FPS at start (with the settings file), later the host settings menu: every hook is installed now,
        // and with 60 fps off the game's own functions go back into the table at once (switch60 swaps them later).
        const bool want = ps2_host_menu::want60fps().load(std::memory_order_relaxed);
        s_frameEndFull = std::getenv("PS2X_CONTROL") || std::getenv("PS2X_60FPS_TRACE");
        // The game's frame end without its timer meter (sfexa_host_timers.cpp, which also owns its resume points).
        s_frameEnd = &sfexaFrameEndNative;
        runtime.registerFunction(0x1A2360u, &frameEnd);
        runtime.registerFunction(kReturnPad, &returnPad);
        install(runtime, 0x1A2660u, &setFrameInterval60);
        if (const char *load = std::getenv("PS2X_60FPS_LOADTICK"); load && load[0] == '0')
            s_loadTickOn = false;
        if (const char *tint = std::getenv("PS2X_60FPS_TINTHALF"); tint && tint[0] == '0')
            s_tintHalfOn = false;
        if ((s_screenTint = runtime.lookupFunction(sfexa_region::addr(0x334E80u))))
            install(runtime, sfexa_region::addr(0x334E80u), &screenTint60);
        install(runtime, 0x1A2650u, &getFrameStep60);
        if (const char *late = std::getenv("PS2X_60FPS_LATE_SWAP"))
            s_lateSwap = late[0] != '0';
        if ((s_adxWaitVsync = runtime.lookupFunction(0x13B7C8u)))
            install(runtime, 0x13B7C8u, &adxWaitVsync60);
        if ((s_gsSyncV = runtime.lookupFunction(0x101548u)))
            install(runtime, 0x101548u, &gsSyncV60);
        s_waitVBlank = runtime.lookupFunction(0x1A23A0u);
        if (s_waitVBlank)
            install(runtime, 0x1A23A0u, &waitVBlank60);
        s_motionAdvance = runtime.lookupFunction(0x196E40u);
        install(runtime, 0x196E40u, &motionAdvance60);
        s_charaMotion = runtime.lookupFunction(0x1C0E80u);
        install(runtime, 0x1C0E80u, &charaMotion60);
        s_blendAdvance = runtime.lookupFunction(0x1963F0u);
        install(runtime, 0x1963F0u, &blendAdvance60);
        // sfexa debug: PS2X_60FPS_NOGATE=addr,addr (hex) leaves built-in gated functions running every update.
        const char *noGate = std::getenv("PS2X_60FPS_NOGATE");
        for (const uint32_t address : kGated)
        {
            char hex[16];
            std::snprintf(hex, sizeof(hex), "%x", address);
            if (!noGate || !std::strstr(noGate, hex))
                gateFunction(runtime, address);
        }
        for (const uint32_t address : kGatedEffects)
            gateFunction(runtime, sfexa_region::addr(address));
        // Sub-tick windows on the draws of gated classes (overrides/sfexa_sub_tick_draws.h, tools/sub_tick_functions.py).
        if (const char *e = std::getenv("PS2X_60FPS_SUBTICK"))
            s_subTickOn = std::atoi(e) != 0;
        subTickReadDeny();
        {
            int used = 0;
            for (const uint32_t usAddress : sfexa_sub_tick::kDraws)
            {
                const uint32_t address = sfexa_region::addr(usAddress);
                const PS2Runtime::RecompiledFunction orig = runtime.lookupFunction(address);
                if (!orig || used >= kMaxSubTickDraws)
                {
                    std::fprintf(stderr, "[sfexa] 60 fps: no sub-tick window for draw 0x%x%c", address, 10);
                    continue;
                }
                s_subTickDrawOrig[used] = orig;
                s_subTickDrawAddress[used] = address;
                install(runtime, address, kSubTickDrawTrampolines[used++]);
            }
        }
        s_charaPhysics = runtime.lookupFunction(0x1C6040u);
        install(runtime, 0x1C6040u, &charaPhysics60);
        s_wrapTime = runtime.lookupFunction(0x286A80u);
        install(runtime, 0x286A80u, &wrapTime60);
        s_curveSegment = runtime.lookupFunction(0x192FA0u);
        install(runtime, 0x192FA0u, &curveSegment60);
        s_ringUpdate = runtime.lookupFunction(0x294AA0u);
        install(runtime, 0x294AA0u, &ringUpdate60);
        for (int i = 0; i < kPulseCount; ++i)
        {
            s_pulseUpdate[i] = runtime.lookupFunction(kPulseUpdates[i].update);
            install(runtime, kPulseUpdates[i].update, kPulseTrampolines[i]);
        }
        s_materialAnim = runtime.lookupFunction(0x1A5560u);
        install(runtime, 0x1A5560u, &materialAnim60);
        s_cameraZones = runtime.lookupFunction(0x295CF0u);
        install(runtime, 0x295CF0u, &cameraZones60);
        s_cameraZonesSet = runtime.lookupFunction(0x295AC0u);
        install(runtime, 0x295AC0u, &cameraZonesSet60);
        s_tickOnly[0] = runtime.lookupFunction(kTickOnly[0]);
        install(runtime, kTickOnly[0], &tickOnly<0>);
        s_tickOnly[1] = runtime.lookupFunction(kTickOnly[1]);
        install(runtime, kTickOnly[1], &tickOnly<1>);
        s_tickOnly[2] = runtime.lookupFunction(kTickOnly[2]);
        install(runtime, kTickOnly[2], &tickOnly<2>);
        s_fadeUpdate = runtime.lookupFunction(0x1DFB90u);
        s_fadeColour = runtime.lookupFunction(0x1E01F0u);
        if (const char *fade = std::getenv("PS2X_60FPS_FADEHALF"); fade && fade[0] == '0')
            s_fadeHalfOn = false;
        install(runtime, 0x1DFB90u, &fadeUpdate60);
        s_attackMove = runtime.lookupFunction(0x1F7060u);
        install(runtime, 0x1F7060u, &attackMove60);
        s_particlePool = runtime.lookupFunction(0x274AF0u);
        install(runtime, 0x274AF0u, &particlePool60);
        s_softBodyMatrices = runtime.lookupFunction(0x289E20u);
        s_modelPose = runtime.lookupFunction(0x196EE0u);
        install(runtime, 0x196EE0u, &modelPose60);
        s_orbDraw = runtime.lookupFunction(0x281DE0u);
        install(runtime, 0x281DE0u, &orbDraw60);
        s_warpActive = runtime.lookupFunction(0x2832F0u);
        s_warpMatrices = runtime.lookupFunction(0x2827C0u);
        s_modelLocals = runtime.lookupFunction(0x190B00u);
        s_modelWorld = runtime.lookupFunction(0x190B90u);
        s_effectModelUpdate = runtime.lookupFunction(sfexa_region::addr(0x2C3610u));
        install(runtime, sfexa_region::addr(0x2C3610u), &effectModelUpdate60);
        s_effectModelDraw = runtime.lookupFunction(sfexa_region::addr(0x2C3660u));
        install(runtime, sfexa_region::addr(0x2C3660u), &effectModelDraw60);
        s_effectModelMatrix = runtime.lookupFunction(0x190C70u);
        install(runtime, 0x190C70u, &effectModelMatrix60);
        if (const char *root = std::getenv("PS2X_60FPS_ROOTHALF"); root && root[0] == '0')
            s_rootHalfOn = false;
        s_rootModelDraw = runtime.lookupFunction(0x1914B0u);
        install(runtime, 0x1914B0u, &rootModelDraw60);
        if (const char *death = std::getenv("PS2X_60FPS_DEATHHALF"); death && death[0] == '0')
            s_deathHalfOn = false;
        s_charaDraw = runtime.lookupFunction(0x1C48E0u);
        install(runtime, 0x1C48E0u, &charaDraw60);
        if (const char *ice = std::getenv("PS2X_60FPS_ICEHALF"); ice && ice[0] == '0')
            s_iceHalfOn = false;
        s_iceUpdateOrig = runtime.lookupFunction(kIceUpdate);
        install(runtime, kIceUpdate, &iceUpdate60);
        s_iceDrawOrig = runtime.lookupFunction(kIceDraw);
        install(runtime, kIceDraw, &iceDraw60);
        s_iceAlphaOrig = runtime.lookupFunction(kIceAlpha);
        install(runtime, kIceAlpha, &iceAlpha60);
        s_iceSegmentOrig = runtime.lookupFunction(kIceSegment);
        install(runtime, kIceSegment, &iceSegment60);
        if (const char *trail = std::getenv("PS2X_60FPS_TRAILHALF"); trail && trail[0] == '0')
            s_trailHalfOn = false;
        s_trailUpdateOrig = runtime.lookupFunction(kTrailUpdate);
        install(runtime, kTrailUpdate, &trailUpdate60);
        s_trailStripOrig = runtime.lookupFunction(kTrailStrip);
        install(runtime, kTrailStrip, &trailStrip60);
        if (const char *ray = std::getenv("PS2X_60FPS_RAYHALF"); ray && ray[0] == '0')
            s_rayHalfOn = false;
        s_rayEngineOrig = runtime.lookupFunction(kRayEngine);
        install(runtime, kRayEngine, &rayEngine60);
        s_rayPillarOrig = runtime.lookupFunction(kRayPillarDraw);
        install(runtime, kRayPillarDraw, &rayElement60<true>);
        s_rayStreakOrig = runtime.lookupFunction(kRayStreakDraw);
        install(runtime, kRayStreakDraw, &rayElement60<false>);
        s_particleDraw = runtime.lookupFunction(0x274D90u);
        install(runtime, 0x274D90u, &particleDraw60);
        s_particleSpawn = runtime.lookupFunction(0x274A90u);
        install(runtime, 0x274A90u, &particleSpawn60);
        s_particleList = runtime.lookupFunction(sfexa_region::addr(0x2C4150u));
        install(runtime, sfexa_region::addr(0x2C4150u), &particleList60);
        s_listMenuDraw = runtime.lookupFunction(0x222590u);
        if (s_listMenuDraw)
            runtime.registerFunction(0x222590u, &listMenuDraw60);
        s_windowsUpdate = runtime.lookupFunction(0x220EC0u);
        install(runtime, 0x220EC0u, &windowsUpdate60);
        s_cameraView = runtime.lookupFunction(0x1DB1B0u);
        install(runtime, 0x1DB1B0u, &cameraView60);
        if (std::getenv("PS2X_60FPS_MOVIE"))
        {
            s_movieUpload = runtime.lookupFunction(0x1B1C70u);
            install(runtime, 0x1B1C70u, &movieUploadProbe);
        }
        s_yesNoDraw = runtime.lookupFunction(0x273B30u);
        install(runtime, 0x273B30u, &yesNoDraw60);
        s_gridAdd = runtime.lookupFunction(0x28C3A0u);
        install(runtime, 0x28C3A0u, &gridAdd60);
        s_padReplay = runtime.lookupFunction(0x1AD070u);
        install(runtime, 0x1AD070u, &padReplay60);
        s_chargeTime = runtime.lookupFunction(0x1D9B00u);
        install(runtime, 0x1D9B00u, &chargeTime60);
        s_charaWalk = runtime.lookupFunction(0x1F8280u);
        install(runtime, 0x1F8280u, &charaWalk60);
        s_vectorAdd = runtime.lookupFunction(0x1AB810u);
        install(runtime, 0x1AB810u, &vectorAdd60);
        int heldUsed = 0;
        for (const Held &spec : kHeld)
        {
            s_heldOrig[heldUsed] = runtime.lookupFunction(spec.address);
            s_heldSpec[heldUsed] = spec;
            install(runtime, spec.address, kHeldTrampolines[heldUsed++]);
        }
        int spawnerUsed = 0;
        for (const uint32_t address : kTickSpawners)
        {
            s_tickSpawnerOrig[spawnerUsed] = runtime.lookupFunction(address);
            install(runtime, address, kTickSpawnerTrampolines[spawnerUsed++]);
        }
        int stepUsed = 0;
        for (const StepCounted &spec : kStepCounted)
        {
            s_stepOrig[stepUsed] = runtime.lookupFunction(spec.address);
            s_stepSpec[stepUsed] = spec;
            install(runtime, spec.address, kStepTrampolines[stepUsed++]);
        }
        if (const char *fx = std::getenv("PS2X_60FPS_FX30"); fx && fx[0] == '1')
        {
            s_fxOn = true;
            s_fxBatchBegin = runtime.lookupFunction(0x12EBE0u);
            s_fxBatchEnd = runtime.lookupFunction(0x12EC00u);
            s_fxModelDraw = runtime.lookupFunction(0x1914B0u);
            install(runtime, 0x12EBE0u, &fxBatchBegin60);
            install(runtime, 0x12EC00u, &fxBatchEnd60);
            install(runtime, 0x1914B0u, &fxModelDraw60);
            s_fxSetMatrix = runtime.lookupFunction(0x1A7F80u);
            install(runtime, 0x1A7F80u, &fxSetMatrix60);
            s_fxObjectCreate = runtime.lookupFunction(0x1A8860u);
            install(runtime, 0x1A8860u, &fxObjectCreate60);
            std::fprintf(stderr, "[fx30] on: batches 0x12EBE0, models 0x1914B0, report every 300 field updates\n");
        }
        if (std::getenv("PS2X_60FPS_OBJECTS"))
        {
            s_groupUpdate = runtime.lookupFunction(0x285C60u);
            install(runtime, 0x285C60u, &groupUpdateProbe);
        }
        if (const char *probe = std::getenv("PS2X_60FPS_CALLERS"))
        {
            s_callersAddr = static_cast<uint32_t>(std::strtoul(probe, nullptr, 16));
            s_callersOrig = runtime.lookupFunction(s_callersAddr);
            install(runtime, s_callersAddr, &callersProbe);
        }
        if (const char *extra = std::getenv("PS2X_60FPS_GATE"))
            for (char *end = nullptr; *extra; extra = *end ? end + 1 : end)
            {
                const uint32_t address = static_cast<uint32_t>(std::strtoul(extra, &end, 16));
                if (end == extra)
                    break;
                gateFunction(runtime, address);
            }
        {
            ps2x::StateIo s(s_defaults60);
            stateIo60(s);
        }
        s_enabled = true;
        if (!want)
        {
            setHooks(runtime, false);
            s_enabled = false;
            return;
        }
        std::fprintf(stderr, "[sfexa] 60 fps: interval 1, frame-counting code ticks at the game's rate (PS2X_60FPS)\n");
    }
}

// Sub-tick register coefficients of the recompiled draws (ps2_runtime_macros.h, PATCH24).
int16_t g_subTickGpr[32] = {};
int16_t g_subTickFpr[32] = {};
bool g_subTickOn = false;
uint64_t g_subTickConversions = 0u;
int16_t sfexaSubTickLoad(uint32_t pc, uint32_t address, uint32_t width)
{
    return subTickCoefficient(pc, address, width);
}
// The amount a cvt.s.w at pc adds to its result: half of the integer's change per tick.
float sfexaSubTickConvert(uint32_t pc, int16_t k, float value)
{
    ++g_subTickConversions;
    if (s_subTickSiteStats)
    {
        SubTickSite &site = s_subTickConvertSites[pc];
        if (!site.n)
            site.kMin = site.kMax = k, site.vMin = site.vMax = value, site.draw = s_subTickDraw;
        ++site.n;
        site.kMin = std::min<int32_t>(site.kMin, k);
        site.kMax = std::max<int32_t>(site.kMax, k);
        site.vMin = std::min(site.vMin, value);
        site.vMax = std::max(site.vMax, value);
        if (s_subTickDeny.empty() || !s_subTickDeny.count(pc))
            ++site.moved;
    }
    if (!s_subTickDeny.empty() && s_subTickDeny.count(pc))
        return 0.0f;
    const float delta = 0.5f * float(k);
    if (value >= 0.0f && value + delta < 0.0f)
        return -value;
    return delta;
}

PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA 60 fps", sfexa_region::kElfName, 0x100008u, 0u, &apply)
