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
#include <vector>

// Debug (code guard below): import slots, not declarations, so a unity batch with windows.h does not clash.
extern "C" void *__imp_VirtualProtect;
extern "C" void *__imp_AddVectoredExceptionHandler;
extern "C" void *__imp_GetCurrentThreadId;
extern "C" char __ImageBase;
extern "C" volatile int g_sfexaShotBurst = 0;

namespace
{
    bool s_enabled = false;
    uint32_t s_requested = 1; // interval the game asked for (0x1A2660)
    uint32_t s_update = 0;    // updates since the interval was set
    bool s_tick = true;       // this update closes a requested interval
    int s_gatedDepth = 0;     // > 0 inside a gated (frame-counting) function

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
                std::fprintf(stderr, "[60fps:frames] vblanks at wait 0:%u 1:%u 2:%u 3+:%u, frame %.1f ms avg %.1f max, %u late swaps; late %u of %u tick frames, %u of %u others\n",
                             late[0], late[1], late[2], late[3], sumMs / frames, maxMs, s_lateSwaps,
                             tickLate, tickFrames, restLate, frames - tickFrames);
                tickFrames = tickLate = restLate = 0;
                std::string waiters = "[60fps:vsync-waits]";
                for (const auto &w : s_vsyncWaiters)
                {
                    char item[48];
                    std::snprintf(item, sizeof(item), " %s/%x=%u", (w.first >> 28) == 1u ? "adx" : "syncv",
                                  w.first & 0x0FFFFFFFu, w.second);
                    waiters += item;
                }
                std::fprintf(stderr, "%s\n", waiters.c_str());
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
        const uint32_t handle = FAST_READ32(0x4819B0u);
        if (handle == 0xFFFFFFFFu)
            return 0u;
        return 0x493700u + ((handle >> 8) & 0xFFu) * 0x180u + 0x13Cu;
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
        std::vector<uint32_t> written; // (address, exact value, half stepped value)
    };
    std::unordered_map<uint64_t, ObjectHalf> s_objectHalf;

    uint32_t effectObjectSize(uint8_t *rdram, uint32_t object, uint32_t update)
    {
        if (object < 0x100000u || object >= 0x1FF0000u || (object & 0xFu) != 0u)
            return 0u;
        // World objects keep their class at +0 and the list link at +0x24; +0x30 is position, rotation and matrix (0x286A70).
        const uint32_t worldClass = FAST_READ32(object);
        if (worldClass == 0x437220u || worldClass == 0x4372B0u || worldClass == 0x437520u)
            return FAST_READ32(worldClass + 4u) == update ? (worldClass == 0x437220u ? 0x130u : worldClass == 0x437520u ? 0x140u : 0x160u) : 0u;
        const uint32_t descriptor = FAST_READ32(object + 0x24u);
        const bool known = descriptor == 0x4333D0u || (descriptor >= 0x3D9000u && descriptor < 0x3DB000u) ||
                           (descriptor >= 0x436000u && descriptor < 0x442000u);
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

    bool floatMotion(uint32_t from, uint32_t to, float &half)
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
            return false;
        half = b + step * 0.5f;
        return true;
    }

    // Both halves of the word moved like angles: by the same amount on the last two ticks.
    bool angleMotion(uint32_t older, uint32_t from, uint32_t to, uint32_t &half)
    {
        if ((to >= 0x100000u && to < 0x2000000u) || (to >> 24) == 0x70u)
            return false;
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

    void objectHalfStep(uint8_t *rdram, uint64_t key, uint32_t object, uint32_t update)
    {
        const auto found = s_objectHalf.find(key);
        if (found == s_objectHalf.end() || s_update - found->second.tickUpdate != 1u)
            return;
        ObjectHalf &entry = found->second;
        if (!entry.written.empty() || effectObjectSize(rdram, object, update) != entry.size)
            return;
        // A pickup (0x2811A0) changing state +0x120 jumps: 0x280E20 puts x and z back on the rest position, 0x280F10 lands it.
        // At rest 0x280DB0 puts it on the rest position, so the tick after landing jumps too. Half of that step is not a motion.
        if (FAST_READ32(object) == 0x437220u)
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
                if (!floatMotion(entry.before[i], now, value))
                    continue;
                std::memcpy(&half, &value, 4u);
            }
            entry.written.insert(entry.written.end(), {address, now, half});
            FAST_WRITE32(address, half);
        }
    }

    // Debug: the saved ra of 0x1A4090 at 0x1FFFFC0 was overwritten with 0x64 (gb28). Reports the first code that leaves a
    // new value in the two words at the top of the main stack.
    void stackTrap(uint8_t *rdram, R5900Context *ctx, const char *where, uint32_t address, uint32_t arg)
    {
        static uint32_t last[2] = {};
        static int lines = 0;
        const uint32_t now[2] = {FAST_READ32(0x1FFFFB8u), FAST_READ32(0x1FFFFC0u)};
        if (now[0] == last[0] && now[1] == last[1])
            return;
        if (++lines <= 2000)
            std::fprintf(stderr, "[stack:trap] update %u tick %d %s 0x%x arg 0x%x ra 0x%x: b8 %x -> %x, c0 %x -> %x\n", s_update,
                         s_tick ? 1 : 0, where, address, arg, GPR_U32(ctx, 31), last[0], now[0], last[1], now[1]);
        last[0] = now[0];
        last[1] = now[1];
    }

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
        s_softBodyMatrices(rdram, ctx, runtime);
        SET_GPR_U32(ctx, 4, object);
    }

    // Animated models of 0x27EBA0 objects (Metal Core, +0x88 model): 0x196EE0(model, 3) evaluates the pose at frame +0x18,
    // then adds step +0x1C, so a tick shows the frame it found. Between ticks the pose is evaluated for real at the middle of
    // the last step: 0x196EE0(model, 1), 0x190B00 local matrices, 0x190B90 world matrices at object + 0xD0.
    PS2Runtime::RecompiledFunction s_modelPose = nullptr;
    PS2Runtime::RecompiledFunction s_modelLocals = nullptr;
    PS2Runtime::RecompiledFunction s_modelWorld = nullptr;
    std::unordered_map<uint64_t, uint32_t> s_modelFrame;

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
        s_modelPose(rdram, ctx, runtime);
        FAST_WRITE32(model + 0x18u, exact);
        SET_GPR_U32(ctx, 4, model);
        s_modelLocals(rdram, ctx, runtime);
        SET_GPR_U32(ctx, 4, model);
        SET_GPR_U32(ctx, 5, object + 0xD0u);
        s_modelWorld(rdram, ctx, runtime);
        SET_GPR_U32(ctx, 4, object);
    }

    bool worldObject(uint8_t *rdram, uint32_t object)
    {
        const uint32_t worldClass = FAST_READ32(object);
        return worldClass == 0x437220u || worldClass == 0x4372B0u || worldClass == 0x437520u || worldClass == 0x4371B0u ||
               worldClass == 0x4371E0u || worldClass == 0x437630u || worldClass == 0x4375D0u;
    }

    // Debug: a pickup away from rest, on every update.
    void pickupLog(uint8_t *rdram, uint32_t object)
    {
        static int lines = 0;
        if (FAST_READ32(object) != 0x437220u)
            return;
        const float fade = readFloat(rdram, object + 0xD8u);
        if (FAST_READ16(object + 0x120u) == 0u && fade == 1.0f && FAST_READ32(object + 0xD4u) == 0u)
            return;
        if (++lines <= 6000)
            std::fprintf(stderr, "[pickup] update %u tick %d object %x state %d timer %d pos %.2f %.2f %.2f matrix %.2f %.2f %.2f fade %.3f flags %x %x hit %x\n",
                         s_update, s_tick ? 1 : 0, object, static_cast<int16_t>(FAST_READ16(object + 0x120u)),
                         static_cast<int16_t>(FAST_READ16(object + 0x122u)), readFloat(rdram, object + 0x30u),
                         readFloat(rdram, object + 0x34u), readFloat(rdram, object + 0x38u), readFloat(rdram, object + 0x90u),
                         readFloat(rdram, object + 0x94u), readFloat(rdram, object + 0x98u), fade, FAST_READ16(object + 0x18u),
                         FAST_READ32(object + 0x1Cu), FAST_READ32(object + 0xD4u));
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
            if (s_requested == 2u)
                objectHalfStep(rdram, key, GPR_U32(ctx, 4), s_gatedAddress[I]);
            if (s_requested == 2u && s_gatedAddress[I] == 0x27EBA0u)
            {
                softBodyHalfStep(rdram, ctx, runtime, key, GPR_U32(ctx, 4));
                modelHalfStep(rdram, ctx, runtime, key, GPR_U32(ctx, 4));
            }
            if (worldObject(rdram, GPR_U32(ctx, 4)) && s_worldActive[key])
                FAST_WRITE16(GPR_U32(ctx, 4) + 0x18u, static_cast<uint16_t>(FAST_READ16(GPR_U32(ctx, 4) + 0x18u) | 1u));
            pickupLog(rdram, GPR_U32(ctx, 4));
            stackTrap(rdram, ctx, "halfstep", s_gatedAddress[I], GPR_U32(ctx, 4));
            SET_GPR_U32(ctx, 2, 0u);
            ctx->pc = GPR_U32(ctx, 31);
            return;
        }
        if (s_requested == 2u)
            objectHalfTick(rdram, key, GPR_U32(ctx, 4), s_gatedAddress[I]);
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
        const uint32_t trapArg = GPR_U32(ctx, 4);
        callFramed(s_gatedOrig[I], frame, rdram, ctx, runtime);
        if (worldObject(rdram, trapArg))
            s_worldActive[key] = (FAST_READ16(trapArg + 0x18u) & 1u) != 0u;
        pickupLog(rdram, trapArg);
        stackTrap(rdram, ctx, "gated", s_gatedAddress[I], trapArg);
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
        runtime.registerFunction(address, kGatedTrampolines[used++]);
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
        if (s_tick || FAST_READ8(0x4936C0u) != 2u || GPR_U32(ctx, 4) != 0x493700u)
        {
            s_padReplay(rdram, ctx, runtime);
            return;
        }
        const uint32_t index = FAST_READ32(0x4936C4u);
        const uint32_t record = FAST_READ32(0x4936CCu) + (index ? index - 1u : 0u) * 0x20u;
        const uint32_t pad = 0x493700u + 0x13Cu;
        for (uint32_t i = 0u; i < 0x20u; i += 4u)
            FAST_WRITE32(pad + i, (i == 0u || i == 8u || !index) ? 0u : FAST_READ32(record + i));
        SET_GPR_U32(ctx, 2, 1u);
        ctx->pc = GPR_U32(ctx, 31);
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
        constexpr uint32_t kFlags = 0x4C4FC0u;
        const uint32_t flags = FAST_READ32(kFlags);
        if (s_tick)
            s_listMenuRequested = (flags & 2u) != 0u;
        else if (s_listMenuRequested)
            FAST_WRITE32(kFlags, flags | 2u);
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

    // Debug: passive zoom trap. A change of fov, height, roll or distance opens a window of 16 updates; each update in it
    // logs the camera as the view gets it, and the script functions that write the camera log their calls.
    uint32_t s_zoomLogUntil = 0u;
    uint32_t s_zoomLines = 0u;
    float s_zoomLast[4] = {};
    constexpr uint32_t kZoomCalls[] = {0x1DA2F0u, 0x1DAD50u, 0x1DA830u, 0x1DA9D0u, 0x296090u, 0x295AC0u};
    PS2Runtime::RecompiledFunction s_zoomCalls[6] = {};

    template <int I>
    void zoomCall(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_update < s_zoomLogUntil && s_zoomLines < 60000u)
        {
            ++s_zoomLines;
            std::fprintf(stderr, "[zoom:call] u %u tick %d 0x%x ra 0x%x a0 0x%x a1 0x%x f12 %g f13 %g\n", s_update, s_tick ? 1 : 0,
                         kZoomCalls[I], GPR_U32(ctx, 31), GPR_U32(ctx, 4), GPR_U32(ctx, 5), ctx->f[12], ctx->f[13]);
        }
        s_zoomCalls[I](rdram, ctx, runtime);
    }

    void zoomLog(uint8_t *rdram, uint32_t camera, const float *raw, bool half)
    {
        const float dx = raw[0] - raw[3], dy = raw[1] - raw[4], dz = raw[2] - raw[5];
        const float values[4] = {static_cast<float>(static_cast<int16_t>(FAST_READ16(camera + 0x18Eu))), readFloat(rdram, camera + 0x158u),
                                 readFloat(rdram, camera + 0x184u), dx * dx + dy * dy + dz * dz};
        for (int i = 0; i < 4; ++i)
        {
            const float change = values[i] - s_zoomLast[i];
            if ((change > 0.001f || change < -0.001f) && (i != 3 || change > 1.0f || change < -1.0f))
                s_zoomLogUntil = s_update + 16u;
            s_zoomLast[i] = values[i];
        }
        if (s_update >= s_zoomLogUntil || s_zoomLines >= 60000u)
            return;
        ++s_zoomLines;
        std::fprintf(stderr,
                     "[zoom] u %u tick %d half %d mode %u fov %g a2 %d h %g roll %g yaw %d pitch %d dist2 %g pos %g %g %g tgt %g %g %g "
                     "shown %g %g %g mat20 %g %g %g\n",
                     s_update, s_tick ? 1 : 0, half ? 1 : 0, FAST_READ32(camera + 0x140u), values[0],
                     static_cast<int16_t>(FAST_READ16(camera + 0xA2u)), values[1], values[2],
                     static_cast<int16_t>(FAST_READ16(camera + 0x188u)), static_cast<int16_t>(FAST_READ16(camera + 0x18Au)),
                     values[3], raw[0], raw[1], raw[2], raw[3], raw[4], raw[5], readFloat(rdram, camera), readFloat(rdram, camera + 4u),
                     readFloat(rdram, camera + 8u), readFloat(rdram, camera + 0x20u), readFloat(rdram, camera + 0x24u),
                     readFloat(rdram, camera + 0x28u));
    }

    void cameraView60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t camera = FAST_READ32(ADD32(GPR_U32(ctx, 28), 0xFFFF92D4u));
        if (s_requested == 2u && camera && s_cameraHalf == 0u)
        {
            float now[6];
            const int16_t fov = static_cast<int16_t>(FAST_READ16(camera + 0xA2u));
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
            if (s_tick)
            {
                float tickPosition = 0.0f, tickTarget = 0.0f;
                for (int i = 0; i < 6; ++i)
                {
                    const float step = now[i] - s_cameraTick[i];
                    (i < 3 ? tickPosition : tickTarget) += step * step;
                }
                s_cameraZoom = s_cameraValid && (fov != s_cameraTickFov || height != s_cameraTickHeight) &&
                               tickPosition < kCameraCut * kCameraCut && tickTarget < kCameraCut * kCameraCut;
            }
            if (s_cameraZoom)
            {
                for (int i = 0; i < 6; ++i)
                {
                    s_cameraShown[i] = s_tick ? (s_cameraTick[i] + now[i]) * 0.5f : s_cameraTick[i];
                    writeFloat(rdram, camera + kCameraFields[i], s_cameraShown[i]);
                }
                s_cameraFovShown = static_cast<int16_t>(s_tick ? (s_cameraTickFov + fov) / 2 : s_cameraTickFov);
                FAST_WRITE16(camera + 0xA2u, static_cast<uint16_t>(s_cameraFovShown));
                s_cameraHalf = camera;
            }
            if (s_tick)
            {
                std::memcpy(s_cameraTick, now, sizeof(now));
                s_cameraTickFov = fov;
                s_cameraTickHeight = height;
            }
            if (!s_cameraZoom && moved && s_cameraValid && !s_cameraMoved && position < kCameraCut * kCameraCut &&
                target < kCameraCut * kCameraCut)
            {
                for (int i = 0; i < 6; ++i)
                {
                    s_cameraShown[i] = (s_cameraTrue[i] + now[i]) * 0.5f;
                    writeFloat(rdram, camera + kCameraFields[i], s_cameraShown[i]);
                }
                s_cameraFovShown = static_cast<int16_t>((s_cameraFovTrue + fov) / 2);
                FAST_WRITE16(camera + 0xA2u, static_cast<uint16_t>(s_cameraFovShown));
                s_cameraHalf = camera;
            }
            s_cameraFovTrue = fov;
            std::memcpy(s_cameraTrue, now, sizeof(now));
            s_cameraMoved = moved;
            s_cameraValid = true;
            zoomLog(rdram, camera, now, s_cameraHalf != 0u);
        }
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
        const uint32_t trapArg = GPR_U32(ctx, 4);
        s_groupUpdate(rdram, ctx, runtime);
        stackTrap(rdram, ctx, "group", 0x285C60u, trapArg);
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
    CameraParams s_zonesBase = {};
    uint32_t s_zonesSetUpdate = 0xFFFFFFFFu;
    uint32_t s_zonesHeld = 0u; // camera holding the zones result until frameEnd

    CameraParams cameraParams(uint8_t *rdram, uint32_t camera)
    {
        return {readFloat(rdram, camera + 0x184u), readFloat(rdram, camera + 0x158u), static_cast<uint16_t>(FAST_READ16(camera + 0x188u)),
                static_cast<uint16_t>(FAST_READ16(camera + 0x18Au)), static_cast<uint16_t>(FAST_READ16(camera + 0x18Eu))};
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
        constexpr float kToAngle = 182.0444f; // 0x43360B61
        const uint32_t values = GPR_U32(ctx, 4);
        const auto angle = [&](uint32_t offset)
        { return static_cast<uint16_t>(static_cast<int32_t>(readFloat(rdram, values + offset) * kToAngle)); };
        s_zonesSet = {readFloat(rdram, values), readFloat(rdram, values + 0x10u), angle(4u), angle(8u), angle(0xCu)};
        s_zonesSetUpdate = s_update;
        s_cameraZonesSet(rdram, ctx, runtime);
    }

    void cameraZones60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_requested == 2u && !s_tick)
        {
            const uint32_t camera = FAST_READ32(0x451244u);
            if (camera != 0u && s_zonesSetUpdate + 1u == s_update && FAST_READ32(camera + 0x140u) != 2u)
            {
                s_zonesBase = cameraParams(rdram, camera);
                cameraParamsWrite(rdram, camera, s_zonesSet);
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

    // 0x294AA0 InteractionRingUpdate (state 0x4D2A70, drawn by 0x294D00): eases position and fade 0.32 towards the target and
    // adds 0x71C to the pulse angle +0x30 on each update. The target (0x4C79A0, 0x4C79A4) is set after this update on
    // ticks and held to the next tick. The update after a tick runs the game's code, and the pulse takes half a step on
    // each update.
    PS2Runtime::RecompiledFunction s_ringUpdate = nullptr;
    void ringUpdate60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        constexpr uint32_t kRingAngle = 0x4D2AA0u;
        constexpr uint16_t kHalfPulse = 0x38Eu;
        if (s_requested != 2u)
        {
            s_ringUpdate(rdram, ctx, runtime);
            return;
        }
        if (s_tick)
        {
            FAST_WRITE16(kRingAngle, static_cast<uint16_t>(FAST_READ16(kRingAngle) + kHalfPulse));
            ctx->pc = GPR_U32(ctx, 31);
            return;
        }
        s_ringUpdate(rdram, ctx, runtime);
        FAST_WRITE16(kRingAngle, static_cast<uint16_t>(FAST_READ16(kRingAngle) - kHalfPulse));
    }

    // Pulse angles added per update by screens that run at every update. Half of the step is taken back. HUD parts called
    // from 0x2A7590 (selection halos, states 0x4D40C0, 0x4D4160, 0x4D4270) and the map screen (state 0x4D4D00).
    struct PulseUpdate
    {
        uint32_t update;
        uint32_t angle;
        uint16_t half;
    };
    constexpr PulseUpdate kPulseUpdates[] = {
        {0x2AB7D0u, 0x4D40C2u, 0x222u},
        {0x2ADB90u, 0x4D4162u, 0x222u},
        {0x2AFB90u, 0x4D4272u, 0x222u},
        {0x2BC990u, 0x4D4E16u, 0x2D8u},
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

    uint32_t s_fdumpAt = 0u;
    bool s_fdumpBreakDone = false;

    // Debug: texture block lists. Nodes 0x47C520, 0x400 of 0x14 bytes: +0 offset | 0x8000 used, +2 size (0 free slot),
    // +4 callback, +8 owner, +C prev, +10 next. gb42 wrote a node over code with owner 0x10000 and a list pointer holding
    // the text "1_00". The check runs at each allocation and frame end; the first damage prints the last allocations and
    // starts one fdump.
    constexpr uint32_t kBlockNodes = 0x47C520u;
    constexpr uint32_t kBlockNodeCount = 0x400u;
    struct BlockCall
    {
        uint32_t update, heap, size, callback, owner, ra;
    };
    std::array<BlockCall, 32> s_blockCalls = {};
    uint32_t s_blockCallCount = 0u;
    std::unordered_map<uint64_t, bool> s_blockSeen;
    int s_blockLines = 0;

    bool blockNodeBad(uint32_t node)
    {
        return node != 0u && (node < kBlockNodes || node >= kBlockNodes + kBlockNodeCount * 0x14u || (node - kBlockNodes) % 0x14u != 0u);
    }

    void blockReport(const char *where, uint32_t node, uint32_t first, uint32_t second, uint32_t owner, uint32_t prev, uint32_t next)
    {
        const uint64_t key = (static_cast<uint64_t>(node) << 32) ^ static_cast<uint64_t>(next) ^ (static_cast<uint64_t>(prev) << 7) ^ (static_cast<uint64_t>(owner) << 13);
        if (s_blockSeen[key] || ++s_blockLines > 60)
            return;
        s_blockSeen[key] = true;
        std::fprintf(stderr, "[block:bad] update %u tick %d at %s node %x words %x %x owner %x prev %x next %x\n", s_update, s_tick ? 1 : 0, where, node, first, second, owner, prev, next);
        if (s_blockLines != 1)
            return;
        const uint32_t count = s_blockCallCount < s_blockCalls.size() ? s_blockCallCount : static_cast<uint32_t>(s_blockCalls.size());
        for (uint32_t i = 0u; i < count; ++i)
        {
            const BlockCall &call = s_blockCalls[(s_blockCallCount - count + i) % s_blockCalls.size()];
            std::fprintf(stderr, "[block:last] update %u heap %x size %x callback %x owner %x ra %x\n", call.update, call.heap, call.size, call.callback, call.owner, call.ra);
        }
        s_fdumpAt = s_update + 1u;
        s_fdumpBreakDone = true;
    }

    void blockCheck(uint8_t *rdram, const char *where)
    {
        for (uint32_t i = 0u; i < kBlockNodeCount; ++i)
        {
            const uint32_t node = kBlockNodes + i * 0x14u;
            const uint32_t first = FAST_READ32(node);
            if ((first >> 16) == 0u)
                continue;
            const uint32_t owner = FAST_READ32(node + 8u);
            const uint32_t prev = FAST_READ32(node + 0xCu);
            const uint32_t next = FAST_READ32(node + 0x10u);
            if (blockNodeBad(prev) || blockNodeBad(next) || (owner != 0u && owner < 0x100000u))
                blockReport(where, node, first, FAST_READ32(node + 4u), owner, prev, next);
        }
    }

    // Debug: 0x19C520 BlockAlloc(heap, size, callback, owner): logs any call with an owner or heap outside RAM objects or
    // a list head (+4) or rover (+8) outside the nodes, with the guest stack.
    PS2Runtime::RecompiledFunction s_blockAlloc = nullptr;
    void blockAlloc60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t heap = GPR_U32(ctx, 4);
        const uint32_t owner = GPR_U32(ctx, 7);
        s_blockCalls[s_blockCallCount++ % s_blockCalls.size()] = {s_update, heap, GPR_U32(ctx, 5), GPR_U32(ctx, 6), owner, GPR_U32(ctx, 31)};
        blockCheck(rdram, "alloc");
        const bool heapInRam = heap >= 0x100000u && heap < 0x2000000u;
        if (owner < 0x100000u || owner >= 0x2000000u || !heapInRam ||
            blockNodeBad(FAST_READ32(heap + 4u)) || blockNodeBad(FAST_READ32(heap + 8u)))
        {
            const uint32_t sp = GPR_U32(ctx, 29);
            std::fprintf(stderr, "[block:alloc] update %u tick %d heap %x head %x rover %x size %x callback %x owner %x ra %x sp %x s0 %x s1 %x s2 %x s3 %x\n", s_update, s_tick ? 1 : 0,
                         heap, FAST_READ32(heap + 4u), FAST_READ32(heap + 8u), GPR_U32(ctx, 5), GPR_U32(ctx, 6), owner, GPR_U32(ctx, 31), sp,
                         GPR_U32(ctx, 16), GPR_U32(ctx, 17), GPR_U32(ctx, 18), GPR_U32(ctx, 19));
            for (uint32_t offset = 0u; offset < 0x400u; offset += 4u)
            {
                const uint32_t word = FAST_READ32(sp + offset);
                if (word >= 0x100000u && word < 0x3A0000u && (word & 3u) == 0u)
                    std::fprintf(stderr, "[block:alloc] stack +%x %x\n", offset, word);
            }
            blockReport("alloc call", heap, FAST_READ32(heap + 4u), FAST_READ32(heap + 8u), owner, 0u, 0u);
        }
        s_blockAlloc(rdram, ctx, runtime);
    }

    // Debug: 0x283B00 BreakableHit(object): every hit is logged, the first one starts one fdump a few updates later, and
    // the next draws of the debris 0x2C3300 log the first live element.
    uint32_t s_debrisLog = 0u;
    PS2Runtime::RecompiledFunction s_breakableHit = nullptr;
    void breakableHit60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t object = GPR_U32(ctx, 4);
        const uint32_t before = FAST_READ32(object + 0x12Cu);
        s_breakableHit(rdram, ctx, runtime);
        std::fprintf(stderr, "[break] update %u object %x class %x hp %u to %u\n", s_update, object, FAST_READ32(object), before, FAST_READ32(object + 0x12Cu));
        s_debrisLog = 200u;
        if (!s_fdumpBreakDone)
        {
            s_fdumpAt = s_update + 6u;
            s_fdumpBreakDone = true;
        }
    }

    PS2Runtime::RecompiledFunction s_debrisDraw = nullptr;
    void debrisDraw60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        // Debug: every element of this pool is painted red, to tell on screen whether the flying pieces are this pool.
        {
            const uint32_t redPool = GPR_U32(ctx, 4);
            const uint32_t redStride = FAST_READ32(redPool + 0x8Cu);
            const int32_t redCount = static_cast<int32_t>(FAST_READ32(redPool + 0x90u));
            uint32_t redElement = FAST_READ32(redPool + 0x88u);
            for (int32_t i = 0; i < redCount; ++i, redElement += redStride)
            {
                if (redElement < 0x100000u || redElement >= 0x2000000u)
                    break;
                const float green = readFloat(rdram, redElement + 0x24u);
                const float blue = readFloat(rdram, redElement + 0x28u);
                const float red = readFloat(rdram, redElement + 0x20u);
                writeFloat(rdram, redElement + 0x20u, red > green ? (red > blue ? red : blue) : (green > blue ? green : blue));
                writeFloat(rdram, redElement + 0x24u, 0.0f);
                writeFloat(rdram, redElement + 0x28u, 0.0f);
            }
        }
        if (s_debrisLog != 0u)
        {
            --s_debrisLog;
            const uint32_t pool = GPR_U32(ctx, 4);
            const uint32_t stride = FAST_READ32(pool + 0x8Cu);
            const int32_t count = static_cast<int32_t>(FAST_READ32(pool + 0x90u));
            uint32_t element = FAST_READ32(pool + 0x88u);
            int32_t live = 0;
            uint32_t first = 0u;
            for (int32_t i = 0; i < count; ++i, element += stride)
                if ((FAST_READ16(element + 0xEu) & 1u) != 0u)
                {
                    ++live;
                    if (first == 0u)
                        first = element;
                }
            if (first != 0u)
                std::fprintf(stderr, "[debris] update %u tick %d pool %x live %d half %d spin %d pos %.3f %.3f %.3f vel %.3f %.3f %.3f angle %d %d rate %d %d\n",
                             s_update, s_tick ? 1 : 0, pool, live, s_particleHalf.count(pool) ? 1 : 0, s_particleSpin.count(pool) ? 1 : 0,
                             readFloat(rdram, first + 0x10u), readFloat(rdram, first + 0x14u), readFloat(rdram, first + 0x18u),
                             readFloat(rdram, first), readFloat(rdram, first + 4u), readFloat(rdram, first + 8u),
                             static_cast<int16_t>(FAST_READ16(first + 0x30u)), static_cast<int16_t>(FAST_READ16(first + 0x32u)),
                             static_cast<int16_t>(FAST_READ16(first + 0x34u)), static_cast<int16_t>(FAST_READ16(first + 0x36u)));
        }
        s_debrisDraw(rdram, ctx, runtime);
    }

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

    void materialAnim60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t animation = GPR_U32(ctx, 5);
        if (s_requested == 2u && animation)
        {
            const float time = ctx->f[12];
            MaterialTime &entry = s_materialTimes[animation];
            if (s_tick)
            {
                const float step = time - entry.time;
                entry.step = s_update - entry.update == 2u && step > 0.0f && step <= 4.0f ? step : 0.0f;
                entry.time = time;
                entry.update = s_update;
            }
            else if (time == entry.time && entry.step > 0.0f)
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
    // put back).
    PS2Runtime::RecompiledFunction s_fadeUpdate = nullptr;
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
            FAST_WRITE32(m + 0x10u, frame.extra[1]);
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
        const std::string req = std::string(ctl) + "/fdump.req";
        if (s_fdumpLeft == 0)
        {
            if (FILE *f = std::fopen(req.c_str(), "rb"))
            {
                std::fclose(f);
                s_fdumpLeft = 8;
            }
            else if (s_fdumpAt != 0u && s_update >= s_fdumpAt)
            {
                s_fdumpAt = 0u;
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
        const uint32_t scene = FAST_READ32(0x451234u);
        const uint32_t camera = FAST_READ32(0x451244u);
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
        const uint32_t list = FAST_READ32(0x4512A8u);
        const int32_t count = static_cast<int32_t>(FAST_READ32(0x4512ACu));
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
        const uint32_t scene = FAST_READ32(0x451234u);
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
        const uint32_t p = FAST_READ32(0x457F70u - 0x6D30u) + 0x520u;
        const double ms = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - start).count();
        const uint32_t attack = FAST_READ32(0x4957F4u) + 0x3F38u; // block of 0x1CCCD0
        std::fprintf(out, "%.2f %.3f %.3f %.3f %u %d %d %d %x %x %x %d%c", ms, readFloat(rdram, p), readFloat(rdram, p + 4u),
                     readFloat(rdram, p + 8u), FAST_READ32(p - 0x520u + 0x440u),
                     static_cast<int16_t>(FAST_READ16(p - 0x520u + 0x5B4u)), static_cast<int32_t>(FAST_READ32(attack + 0x2Cu)),
                     static_cast<int32_t>(FAST_READ32(attack + 0x34u)), FAST_READ32(0x49383Cu), FAST_READ32(0x493840u),
                     FAST_READ32(0x495A50u), static_cast<int32_t>(FAST_READ32(attack + 0x30u)), 10);
        static uint32_t lines = 0u;
        if ((++lines % 60u) == 0u)
            std::fflush(out);
    }

    // Debug: PS2X_SCRIPT_TRACE=path logs every script native (table 0x42D480, pairs of handlers): host ms, handler, VM
    // context, its pc, top of its stack before the call, v0 and top after, action and motion frame of the first character.
    constexpr uint32_t kNativeTable = 0x42D480u;
    constexpr int kNativeCount = 441 * 2;
    std::array<PS2Runtime::RecompiledFunction, kNativeCount> s_nativeOrig{};
    std::array<uint32_t, kNativeCount> s_nativeAddress{};
    FILE *s_nativeOut = nullptr;

    template <int I>
    void nativeTrace(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t vm = FAST_READ32(0x457F70u - 0x6CD8u);
        const uint32_t pc = FAST_READ32(vm + 4u);
        const uint32_t sp = FAST_READ32(vm + 0x14u);
        const uint32_t top[2] = {FAST_READ32(sp - 4u), FAST_READ32(sp - 8u)};
        s_nativeOrig[I](rdram, ctx, runtime);
        stackTrap(rdram, ctx, "native", s_nativeAddress[I], pc);
        static const auto start = std::chrono::steady_clock::now();
        const double ms = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - start).count();
        const uint32_t chara = FAST_READ32(0x457F70u - 0x6D30u);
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

    // Debug: gb34 lost its textures with material records ({0x60, TEX0}) written over the code image and TEX0 = 0x10 in the
    // draw lists. Nothing writes the code image: reports the first update that changes it.
    void codeTrap(uint8_t *rdram, R5900Context *ctx)
    {
        constexpr uint32_t kCodeStart = 0x100000u;
        constexpr uint32_t kCodeSize = 0x2A0000u;
        static std::vector<uint8_t> image;
        static int lines = 0;
        if (image.empty())
        {
            image.assign(rdram + kCodeStart, rdram + kCodeStart + kCodeSize);
            return;
        }
        if (std::memcmp(image.data(), rdram + kCodeStart, kCodeSize) == 0)
            return;
        for (uint32_t offset = 0u; offset < kCodeSize; offset += 4u)
        {
            uint32_t was, now;
            std::memcpy(&was, image.data() + offset, 4u);
            std::memcpy(&now, rdram + kCodeStart + offset, 4u);
            if (was != now && ++lines <= 200)
                std::fprintf(stderr, "[code:trap] update %u tick %d requested %u scene %x gate %llx ra 0x%x: %x %x -> %x\n", s_update,
                             s_tick ? 1 : 0, s_requested, FAST_READ32(0x451234u), static_cast<unsigned long long>(s_gateKey),
                             GPR_U32(ctx, 31), kCodeStart + offset, was, now);
        }
        std::memcpy(image.data(), rdram + kCodeStart, kCodeSize);
    }

    // Debug: the guest code pages are read only, so the first wild write stops on the writing instruction. The page opens
    // for that write and closes again at the end of the frame.
    constexpr uint32_t kGuardStart = 0x100000u;
    constexpr uint32_t kGuardSize = 0x2A0000u;
    // The page of the stray text 0x10014: nothing should write there.
    constexpr uint32_t kLowGuardStart = 0x10000u;
    constexpr uint32_t kLowGuardSize = 0x1000u;
    int s_lowGuardLines = 0;
    // The page of the material table (0x493654): gb43 froze with RAM 0x700000..0x940000 rewritten, table included. Each
    // host instruction is reported once, with the host registers of the copy.
    volatile uint32_t s_tablePage = 0u;
    std::array<uint64_t, 64> s_tableWriters = {};
    uint8_t *s_guardRdram = nullptr;
    R5900Context *volatile s_guardCtx = nullptr;
    volatile bool s_guardOpen = false;
    int s_guardLines = 0;
    // Debug: the page of each drawn particle pool's live count (+0x60) is read only. A write to the count is reported once
    // per host instruction and, stepped with the trap flag, reported again if the count did not move by one.
    constexpr int kPoolGuards = 16;
    std::array<volatile uint32_t, kPoolGuards> s_poolGuards = {};
    int s_poolGuardNext = 0;
    std::array<uint64_t, 64> s_poolWriters = {};
    thread_local uintptr_t s_poolStepPage = 0u;
    thread_local uint32_t s_poolStepCount = 0u;
    thread_local uint32_t s_poolStepBefore = 0u;
    thread_local uint64_t s_poolStepRip = 0u;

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

    long __stdcall codeGuardHandler(void *pointers)
    {
        using VirtualProtectFn = int(__stdcall *)(void *, size_t, unsigned long, unsigned long *);
        constexpr uint32_t kAccessViolation = 0xC0000005u;
        uint8_t *record = static_cast<uint8_t *>(static_cast<void **>(pointers)[0]);
        uint8_t *context = static_cast<uint8_t *>(static_cast<void **>(pointers)[1]);
        const uint64_t kind = *reinterpret_cast<uint64_t *>(record + 0x20u);
        uint8_t *target = *reinterpret_cast<uint8_t **>(record + 0x28u);
        uint8_t *const base = s_guardRdram;
        if (*reinterpret_cast<uint32_t *>(record) == 0x80000004u && s_poolStepPage != 0u)
        {
            unsigned long previous = 0u;
            reinterpret_cast<VirtualProtectFn>(__imp_VirtualProtect)(reinterpret_cast<void *>(s_poolStepPage), 0x1000u, 2u, &previous);
            s_poolStepPage = 0u;
            if (s_poolStepCount != 0u)
            {
                uint32_t after;
                std::memcpy(&after, base + s_poolStepCount, 4u);
                const uint32_t delta = after - s_poolStepBefore;
                // Freed pools stay guarded and their memory is reused: only a value that looks like a count is reported.
                if (delta != 0u && delta != 1u && delta != 0xFFFFFFFFu && s_poolStepBefore < 0x1000u && after < 0x10000u)
                    std::fprintf(stderr, "[pool:jump] update %u tick %d count %x %x to %x host +0x%llx pc %x ra %x\n", s_update, s_tick ? 1 : 0, s_poolStepCount, s_poolStepBefore, after,
                                 static_cast<unsigned long long>(s_poolStepRip - reinterpret_cast<uint64_t>(&__ImageBase)), s_guardCtx ? s_guardCtx->pc : 0u, s_guardCtx ? GPR_U32(s_guardCtx, 31) : 0u);
            }
            return -1;
        }
        const uint32_t code = *reinterpret_cast<uint32_t *>(record);
        if (code != kAccessViolation)
        {
            // Illegal instruction, division, stack overflow, heap corruption. C++ exceptions are 0xE0000000 and up.
            static int others = 0;
            if (code >= 0xC0000000u && code < 0xE0000000u && ++others <= 8)
            {
                std::fprintf(stderr, "[host:fault] code %x rip +0x%llx frame %u\n", code,
                             static_cast<unsigned long long>(*reinterpret_cast<uint64_t *>(context + 0xF8u) - reinterpret_cast<uint64_t>(&__ImageBase)), s_update);
                if (code != 0xC00000FDu)
                    trapReport("fault", base);
            }
            return 0;
        }
        // Pages are host pages: RDRAM need not be page aligned, so a guarded guest page can cover two of them.
        const uintptr_t targetPage = reinterpret_cast<uintptr_t>(target) & ~uintptr_t(0xFFFu);
        const auto inGuestPages = [&](uint32_t guestStart, uint32_t size)
        {
            const uintptr_t first = reinterpret_cast<uintptr_t>(base + guestStart) & ~uintptr_t(0xFFFu);
            const uintptr_t last = reinterpret_cast<uintptr_t>(base + guestStart + size - 1u) & ~uintptr_t(0xFFFu);
            return targetPage >= first && targetPage <= last;
        };
        if (base != nullptr && kind == 1u)
        {
            const uint32_t written = static_cast<uint32_t>(target - base);
            bool poolPage = false;
            uint32_t count = 0u;
            for (int i = 0; i < kPoolGuards; ++i)
            {
                const uint32_t pool = s_poolGuards[i];
                if (pool == 0u || !inGuestPages(pool + 0x60u, 4u))
                    continue;
                poolPage = true;
                if (written + 16u > pool + 0x60u && written < pool + 0x64u)
                    count = pool + 0x60u;
            }
            if (poolPage)
            {
                const uint64_t writerRip = *reinterpret_cast<uint64_t *>(context + 0xF8u);
                s_poolStepCount = count;
                s_poolStepRip = writerRip;
                if (count != 0u)
                {
                    std::memcpy(&s_poolStepBefore, base + count, 4u);
                    for (uint64_t &writer : s_poolWriters)
                    {
                        if (writer == writerRip)
                            break;
                        if (writer == 0u)
                        {
                            writer = writerRip;
                            const uint64_t *host = reinterpret_cast<const uint64_t *>(context + 0x78u);
                            std::fprintf(stderr, "[pool:writer] update %u tick %d write %x count %x value %x host +0x%llx rax %llx rcx %llx rdx %llx\n", s_update, s_tick ? 1 : 0, written, count,
                                         s_poolStepBefore, static_cast<unsigned long long>(writerRip - reinterpret_cast<uint64_t>(&__ImageBase)), static_cast<unsigned long long>(host[0]),
                                         static_cast<unsigned long long>(host[1]), static_cast<unsigned long long>(host[2]));
                            if (R5900Context *const ctx = s_guardCtx)
                            {
                                std::fprintf(stderr, "[pool:writer] pc %x ra %x sp %x\n", ctx->pc, GPR_U32(ctx, 31), GPR_U32(ctx, 29));
                                const uint32_t sp = GPR_U32(ctx, 29);
                                if (sp >= 0x100000u && sp < 0x1FFF000u)
                                    for (uint32_t offset = 0u; offset < 0x400u; offset += 4u)
                                    {
                                        uint32_t word;
                                        std::memcpy(&word, base + sp + offset, 4u);
                                        if (word >= kGuardStart && word < kGuardStart + kGuardSize && (word & 3u) == 0u)
                                            std::fprintf(stderr, "[pool:writer] stack +%x %x\n", offset, word);
                                    }
                            }
                            break;
                        }
                    }
                }
                unsigned long previous = 0u;
                reinterpret_cast<VirtualProtectFn>(__imp_VirtualProtect)(reinterpret_cast<void *>(targetPage), 0x1000u, 4u, &previous);
                s_poolStepPage = targetPage;
                *reinterpret_cast<uint32_t *>(context + 0x44u) |= 0x100u;
                return -1;
            }
        }
        const uint32_t tablePage = s_tablePage;
        const bool low = base != nullptr && kind == 1u && inGuestPages(kLowGuardStart, kLowGuardSize);
        const bool table = base != nullptr && kind == 1u && tablePage != 0u && inGuestPages(tablePage, 0x1000u);
        if (!low && !table && (kind != 1u || !base || target < base + kGuardStart || target >= base + kGuardStart + kGuardSize))
        {
            static int crashes = 0;
            if (++crashes <= 8)
                std::fprintf(stderr, "[host:fault] kind %llu target %p rip +0x%llx base %p frame %u\n", static_cast<unsigned long long>(kind), static_cast<void *>(target),
                             static_cast<unsigned long long>(*reinterpret_cast<uint64_t *>(context + 0xF8u) - reinterpret_cast<uint64_t>(&__ImageBase)), static_cast<void *>(base), s_update);
            if (crashes <= 8)
                trapReport("fault", base);
            return 0;
        }
        const uint32_t guest = static_cast<uint32_t>(target - base);
        const uint64_t rip = *reinterpret_cast<uint64_t *>(context + 0xF8u);
        const uint64_t image = reinterpret_cast<uint64_t>(&__ImageBase);
        bool report = false;
        if (table)
        {
            for (uint64_t &writer : s_tableWriters)
            {
                if (writer == rip)
                    break;
                if (writer == 0u)
                {
                    writer = rip;
                    report = true;
                    break;
                }
            }
        }
        else
            report = ++(low ? s_lowGuardLines : s_guardLines) <= 200;
        if (report)
        {
            const uint64_t *host = reinterpret_cast<const uint64_t *>(context + 0x78u);
            std::fprintf(stderr, "[code:guard] thread %lu rax %llx rcx %llx rdx %llx rbx %llx rsi %llx rdi %llx base %llx frame %u\n",
                         reinterpret_cast<unsigned long(__stdcall *)()>(__imp_GetCurrentThreadId)(), static_cast<unsigned long long>(host[0]),
                         static_cast<unsigned long long>(host[1]), static_cast<unsigned long long>(host[2]), static_cast<unsigned long long>(host[3]),
                         static_cast<unsigned long long>(host[6]), static_cast<unsigned long long>(host[7]),
                         static_cast<unsigned long long>(reinterpret_cast<uintptr_t>(base)), s_update);
            std::fprintf(stderr, "[code:guard] update %u tick %d gate %llx write %x host +0x%llx\n", s_update, s_tick ? 1 : 0,
                         static_cast<unsigned long long>(s_gateKey), guest, static_cast<unsigned long long>(rip - image));
            if (R5900Context *const ctx = s_guardCtx)
            {
                std::fprintf(stderr, "[code:guard] pc %x ra %x sp %x v0 %x v1 %x a0 %x a1 %x a2 %x a3 %x s0 %x s1 %x s2 %x s3 %x\n", ctx->pc,
                             GPR_U32(ctx, 31), GPR_U32(ctx, 29), GPR_U32(ctx, 2), GPR_U32(ctx, 3), GPR_U32(ctx, 4), GPR_U32(ctx, 5),
                             GPR_U32(ctx, 6), GPR_U32(ctx, 7), GPR_U32(ctx, 16), GPR_U32(ctx, 17), GPR_U32(ctx, 18), GPR_U32(ctx, 19));
                const uint32_t sp = GPR_U32(ctx, 29);
                if (sp >= 0x100000u && sp < 0x1FFF000u)
                    for (uint32_t offset = 0u; offset < 0x400u; offset += 4u)
                    {
                        uint32_t word;
                        std::memcpy(&word, base + sp + offset, 4u);
                        if (word >= kGuardStart && word < kGuardStart + kGuardSize && (word & 3u) == 0u)
                            std::fprintf(stderr, "[code:guard] stack +%x %x\n", offset, word);
                    }
            }
        }
        unsigned long old = 0u;
        reinterpret_cast<VirtualProtectFn>(__imp_VirtualProtect)(reinterpret_cast<void *>(reinterpret_cast<uintptr_t>(target) & ~uintptr_t(0xFFFu)), 0x1000u, 4u, &old);
        s_guardOpen = true;
        return -1;
    }

    void poolGuardArm(uint8_t *rdram, uint32_t pool)
    {
        using VirtualProtectFn = int(__stdcall *)(void *, size_t, unsigned long, unsigned long *);
        if (s_guardRdram == nullptr)
            return;
        for (int i = 0; i < kPoolGuards; ++i)
            if (s_poolGuards[i] == pool)
                return;
        unsigned long previous = 0u;
        const uint32_t old = s_poolGuards[s_poolGuardNext];
        if (old != 0u)
            reinterpret_cast<VirtualProtectFn>(__imp_VirtualProtect)(rdram + old + 0x60u, 4u, 4u, &previous);
        s_poolGuards[s_poolGuardNext] = pool;
        s_poolGuardNext = (s_poolGuardNext + 1) % kPoolGuards;
        // The page given back may be shared with another pool.
        for (int i = 0; i < kPoolGuards; ++i)
            if (s_poolGuards[i] != 0u)
                reinterpret_cast<VirtualProtectFn>(__imp_VirtualProtect)(rdram + s_poolGuards[i] + 0x60u, 4u, 2u, &previous);
    }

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
            // Debug: a new debris pool starts a burst of 24 presented frames, and for 30 updates each pool's first live
            // element is logged as drawn, to compare what is on screen with what is in memory.
            static uint32_t shardUntil = 0u;
            static uint32_t shardNext = 0u;
            static int shardLines = 0;
            const uint32_t spawn = FAST_READ32(pool + 0x9Cu);
            static const bool shardCapture = std::getenv("PS2X_SHARD_CAPTURE") != nullptr;
            if (shardCapture && (spawn == 0x2D6F50u || spawn == 0x2D1890u || spawn == 0x2C4270u) && FAST_READ32(pool + 0x64u) <= 1u && s_update >= shardNext)
            {
                shardNext = s_update + 300u;
                shardUntil = s_update + 30u;
                g_sfexaShotBurst = 24;
                std::fprintf(stderr, "[shard:burst] update %u pool %x\n", s_update, pool);
            }
            if (s_update < shardUntil && ++shardLines <= 4000)
            {
                uint32_t first = base;
                for (int32_t i = 0; i < count && (FAST_READ16(first + 0xEu) & 1u) == 0u; ++i)
                    first += stride;
                std::fprintf(stderr, "[shard] update %u tick %d spawn %x pool %x mode %d live %d age %d pos %.2f %.2f %.2f colour %.1f\n", s_update, s_tick ? 1 : 0, spawn, pool,
                             static_cast<int8_t>(FAST_READ8(pool + 0x82u)), static_cast<int32_t>(FAST_READ32(pool + 0x60u)), static_cast<int32_t>(FAST_READ32(pool + 0x64u)),
                             readFloat(rdram, first + 0x10u), readFloat(rdram, first + 0x14u), readFloat(rdram, first + 0x18u), readFloat(rdram, first + 0x20u));
            }
            // Every element write on the guarded page faults twice: late frames at each hit. On demand only.
            static const bool guard = std::getenv("PS2X_POOL_GUARD") != nullptr;
            if (guard)
                poolGuardArm(rdram, pool);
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

    void codeGuard(uint8_t *rdram, R5900Context *ctx)
    {
        using VirtualProtectFn = int(__stdcall *)(void *, size_t, unsigned long, unsigned long *);
        using AddHandlerFn = void *(__stdcall *)(unsigned long, long(__stdcall *)(void *));
        s_guardCtx = ctx;
        const uint32_t table = FAST_READ32(0x493654u) & ~0xFFFu;
        if (s_guardRdram && s_requested == 2u && table >= 0x100000u && table < 0x2000000u && table != s_tablePage)
        {
            unsigned long previous = 0u;
            if (s_tablePage != 0u)
                reinterpret_cast<VirtualProtectFn>(__imp_VirtualProtect)(rdram + s_tablePage, 0x1000u, 4u, &previous);
            s_tablePage = table;
            s_guardOpen = true;
        }
        if (s_guardRdram && !s_guardOpen)
            return;
        const uintptr_t start = (reinterpret_cast<uintptr_t>(rdram) + kGuardStart + 0xFFFu) & ~uintptr_t(0xFFFu);
        const uintptr_t end = (reinterpret_cast<uintptr_t>(rdram) + kGuardStart + kGuardSize) & ~uintptr_t(0xFFFu);
        if (!s_guardRdram)
        {
            reinterpret_cast<AddHandlerFn>(__imp_AddVectoredExceptionHandler)(1u, &codeGuardHandler);
            s_guardRdram = rdram;
            std::thread(hangWatch, rdram).detach();
        }
        s_guardOpen = false;
        unsigned long old = 0u;
        reinterpret_cast<VirtualProtectFn>(__imp_VirtualProtect)(reinterpret_cast<void *>(start), end - start, 2u, &old);
        reinterpret_cast<VirtualProtectFn>(__imp_VirtualProtect)(rdram + kLowGuardStart, kLowGuardSize, 2u, &old);
        if (s_tablePage != 0u)
            reinterpret_cast<VirtualProtectFn>(__imp_VirtualProtect)(rdram + s_tablePage, 0x1000u, 2u, &old);
    }

    // Debug: script variables (+0x300..+0x43C) and action of the ogres (character data +0x50C word 0x3EA5E354), on change.
    // +0x354 is a counter and is skipped.
    void ogreLog(uint8_t *rdram)
    {
        static std::unordered_map<uint32_t, std::array<uint32_t, 0x51u>> seen;
        const uint32_t table = FAST_READ32(0x451240u);
        if (table == 0u)
            return;
        for (uint32_t i = 0u; i < 0x148u; ++i)
        {
            const uint32_t chara = table + i * 0xAC0u;
            const uint32_t data = FAST_READ32(chara + 0x50Cu);
            if (FAST_READ32(chara + 0xAB0u) == 0u || data < 0x100000u || data >= 0x1FF0000u || FAST_READ32(data) != 0x3EA5E354u)
                continue;
            std::array<uint32_t, 0x51u> &last = seen[chara];
            for (uint32_t word = 0u; word < 0x51u; ++word)
            {
                const uint32_t offset = 0x300u + word * 4u;
                const uint32_t now = FAST_READ32(chara + offset);
                if (now != last[word] && offset != 0x354u)
                    std::fprintf(stderr, "[ogre] update %u slot %u +%x %x -> %x\n", s_frameCount, i, offset, last[word], now);
                last[word] = now;
            }
        }
    }

    void frameEnd(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        codeTrap(rdram, ctx);
        codeGuard(rdram, ctx);
        blockCheck(rdram, "frame");
        ++s_frameCount;
        ogreLog(rdram);
        uiLog(rdram);
        speedLog(rdram);
        nativeTraceInstall(rdram, runtime);
        if (s_nativeOut)
            std::fflush(s_nativeOut);
        windowHalfRestore(rdram);
        cameraRestore(rdram);
        cameraZonesRestore(rdram);
        counterSample(rdram);
        // Advances before the original: a thread switch in the frame wait unwinds through this function, and code
        // after the call is then skipped (ticks stuck for dozens of frames, dialogs drawn in bursts).
        const bool tick = s_tick;
        if (s_enabled)
        {
            if (tick)
            {
                s_padEdges = s_padRepeats = 0u;
                s_particleHalf.clear(); // a pool still here was not updated on this tick: its owner is gone
            }
            else if (const uint32_t pad = padPressedAddress(rdram))
            {
                s_padEdges |= FAST_READ32(pad);
                s_padRepeats |= FAST_READ32(pad + 8u);
            }
            ++s_update;
            s_tick = s_requested <= 1u || (s_update % s_requested) == 0u;
            if (s_tick)
                s_gatePools.clear();
        }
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

    void apply(PS2Runtime &runtime)
    {
        if (const char *trace = std::getenv("PS2X_DIALOG_TRACE"); trace && trace[0] == '1')
        {
            constexpr uint32_t addresses[] = {0x220290u, 0x1B6D20u, 0x21F370u};
            const PS2Runtime::RecompiledFunction probes[] = {&dialogProbe<0>, &dialogProbe<1>, &dialogProbe<2>};
            for (unsigned i = 0; i < 3; ++i)
                if ((s_dialogOriginal[i] = runtime.lookupFunction(addresses[i])))
                    runtime.registerFunction(addresses[i], probes[i]);
        }
        const char *v = std::getenv("PS2X_60FPS");
        s_enabled = v && v[0] == '1';
        if (s_enabled || std::getenv("PS2X_CONTROL") || std::getenv("PS2X_60FPS_TRACE"))
        {
            s_frameEnd = runtime.lookupFunction(0x1A2360u);
            if (s_frameEnd)
                runtime.registerFunction(0x1A2360u, &frameEnd);
        }
        if (!s_enabled)
            return;
        runtime.registerFunction(kReturnPad, &returnPad);
        runtime.registerFunction(0x1A2660u, &setFrameInterval60);
        runtime.registerFunction(0x1A2650u, &getFrameStep60);
        if (const char *late = std::getenv("PS2X_60FPS_LATE_SWAP"))
            s_lateSwap = late[0] != '0';
        if ((s_adxWaitVsync = runtime.lookupFunction(0x13B7C8u)))
            runtime.registerFunction(0x13B7C8u, &adxWaitVsync60);
        if ((s_gsSyncV = runtime.lookupFunction(0x101548u)))
            runtime.registerFunction(0x101548u, &gsSyncV60);
        s_waitVBlank = runtime.lookupFunction(0x1A23A0u);
        if (s_waitVBlank)
            runtime.registerFunction(0x1A23A0u, &waitVBlank60);
        s_motionAdvance = runtime.lookupFunction(0x196E40u);
        runtime.registerFunction(0x196E40u, &motionAdvance60);
        s_charaMotion = runtime.lookupFunction(0x1C0E80u);
        runtime.registerFunction(0x1C0E80u, &charaMotion60);
        s_blendAdvance = runtime.lookupFunction(0x1963F0u);
        runtime.registerFunction(0x1963F0u, &blendAdvance60);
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
            gateFunction(runtime, address);
        s_charaPhysics = runtime.lookupFunction(0x1C6040u);
        runtime.registerFunction(0x1C6040u, &charaPhysics60);
        s_wrapTime = runtime.lookupFunction(0x286A80u);
        runtime.registerFunction(0x286A80u, &wrapTime60);
        s_curveSegment = runtime.lookupFunction(0x192FA0u);
        runtime.registerFunction(0x192FA0u, &curveSegment60);
        s_ringUpdate = runtime.lookupFunction(0x294AA0u);
        runtime.registerFunction(0x294AA0u, &ringUpdate60);
        for (int i = 0; i < kPulseCount; ++i)
        {
            s_pulseUpdate[i] = runtime.lookupFunction(kPulseUpdates[i].update);
            runtime.registerFunction(kPulseUpdates[i].update, kPulseTrampolines[i]);
        }
        s_blockAlloc = runtime.lookupFunction(0x19C520u);
        runtime.registerFunction(0x19C520u, &blockAlloc60);
        s_breakableHit = runtime.lookupFunction(0x283B00u);
        runtime.registerFunction(0x283B00u, &breakableHit60);
        s_debrisDraw = runtime.lookupFunction(0x2C3300u);
        runtime.registerFunction(0x2C3300u, &debrisDraw60);
        s_materialAnim = runtime.lookupFunction(0x1A5560u);
        runtime.registerFunction(0x1A5560u, &materialAnim60);
        s_cameraZones = runtime.lookupFunction(0x295CF0u);
        runtime.registerFunction(0x295CF0u, &cameraZones60);
        s_cameraZonesSet = runtime.lookupFunction(0x295AC0u);
        runtime.registerFunction(0x295AC0u, &cameraZonesSet60);
        s_zoomCalls[0] = runtime.lookupFunction(kZoomCalls[0]);
        runtime.registerFunction(kZoomCalls[0], &zoomCall<0>);
        s_zoomCalls[1] = runtime.lookupFunction(kZoomCalls[1]);
        runtime.registerFunction(kZoomCalls[1], &zoomCall<1>);
        s_zoomCalls[2] = runtime.lookupFunction(kZoomCalls[2]);
        runtime.registerFunction(kZoomCalls[2], &zoomCall<2>);
        s_zoomCalls[3] = runtime.lookupFunction(kZoomCalls[3]);
        runtime.registerFunction(kZoomCalls[3], &zoomCall<3>);
        s_zoomCalls[4] = runtime.lookupFunction(kZoomCalls[4]);
        runtime.registerFunction(kZoomCalls[4], &zoomCall<4>);
        s_zoomCalls[5] = runtime.lookupFunction(kZoomCalls[5]);
        runtime.registerFunction(kZoomCalls[5], &zoomCall<5>);
        s_tickOnly[0] = runtime.lookupFunction(kTickOnly[0]);
        runtime.registerFunction(kTickOnly[0], &tickOnly<0>);
        s_tickOnly[1] = runtime.lookupFunction(kTickOnly[1]);
        runtime.registerFunction(kTickOnly[1], &tickOnly<1>);
        s_tickOnly[2] = runtime.lookupFunction(kTickOnly[2]);
        runtime.registerFunction(kTickOnly[2], &tickOnly<2>);
        s_fadeUpdate = runtime.lookupFunction(0x1DFB90u);
        runtime.registerFunction(0x1DFB90u, &fadeUpdate60);
        s_attackMove = runtime.lookupFunction(0x1F7060u);
        runtime.registerFunction(0x1F7060u, &attackMove60);
        s_particlePool = runtime.lookupFunction(0x274AF0u);
        runtime.registerFunction(0x274AF0u, &particlePool60);
        s_softBodyMatrices = runtime.lookupFunction(0x289E20u);
        s_modelPose = runtime.lookupFunction(0x196EE0u);
        s_modelLocals = runtime.lookupFunction(0x190B00u);
        s_modelWorld = runtime.lookupFunction(0x190B90u);
        s_particleDraw = runtime.lookupFunction(0x274D90u);
        runtime.registerFunction(0x274D90u, &particleDraw60);
        s_particleSpawn = runtime.lookupFunction(0x274A90u);
        runtime.registerFunction(0x274A90u, &particleSpawn60);
        s_particleList = runtime.lookupFunction(0x2C4150u);
        runtime.registerFunction(0x2C4150u, &particleList60);
        s_listMenuDraw = runtime.lookupFunction(0x222590u);
        runtime.registerFunction(0x222590u, &listMenuDraw60);
        s_windowsUpdate = runtime.lookupFunction(0x220EC0u);
        runtime.registerFunction(0x220EC0u, &windowsUpdate60);
        s_cameraView = runtime.lookupFunction(0x1DB1B0u);
        runtime.registerFunction(0x1DB1B0u, &cameraView60);
        if (std::getenv("PS2X_60FPS_MOVIE"))
        {
            s_movieUpload = runtime.lookupFunction(0x1B1C70u);
            runtime.registerFunction(0x1B1C70u, &movieUploadProbe);
        }
        s_yesNoDraw = runtime.lookupFunction(0x273B30u);
        runtime.registerFunction(0x273B30u, &yesNoDraw60);
        s_padReplay = runtime.lookupFunction(0x1AD070u);
        runtime.registerFunction(0x1AD070u, &padReplay60);
        s_chargeTime = runtime.lookupFunction(0x1D9B00u);
        runtime.registerFunction(0x1D9B00u, &chargeTime60);
        s_charaWalk = runtime.lookupFunction(0x1F8280u);
        runtime.registerFunction(0x1F8280u, &charaWalk60);
        s_vectorAdd = runtime.lookupFunction(0x1AB810u);
        runtime.registerFunction(0x1AB810u, &vectorAdd60);
        int heldUsed = 0;
        for (const Held &spec : kHeld)
        {
            s_heldOrig[heldUsed] = runtime.lookupFunction(spec.address);
            s_heldSpec[heldUsed] = spec;
            runtime.registerFunction(spec.address, kHeldTrampolines[heldUsed++]);
        }
        int stepUsed = 0;
        for (const StepCounted &spec : kStepCounted)
        {
            s_stepOrig[stepUsed] = runtime.lookupFunction(spec.address);
            s_stepSpec[stepUsed] = spec;
            runtime.registerFunction(spec.address, kStepTrampolines[stepUsed++]);
        }
        if (std::getenv("PS2X_60FPS_OBJECTS"))
        {
            s_groupUpdate = runtime.lookupFunction(0x285C60u);
            runtime.registerFunction(0x285C60u, &groupUpdateProbe);
        }
        if (const char *probe = std::getenv("PS2X_60FPS_CALLERS"))
        {
            s_callersAddr = static_cast<uint32_t>(std::strtoul(probe, nullptr, 16));
            s_callersOrig = runtime.lookupFunction(s_callersAddr);
            runtime.registerFunction(s_callersAddr, &callersProbe);
        }
        if (const char *extra = std::getenv("PS2X_60FPS_GATE"))
            for (char *end = nullptr; *extra; extra = *end ? end + 1 : end)
            {
                const uint32_t address = static_cast<uint32_t>(std::strtoul(extra, &end, 16));
                if (end == extra)
                    break;
                gateFunction(runtime, address);
            }
        std::fprintf(stderr, "[sfexa] 60 fps: interval 1, frame-counting code ticks at the game's rate (PS2X_60FPS)\n");
    }
}

PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA 60 fps", "SLUS_215.67", 0x100008u, 0u, &apply)
