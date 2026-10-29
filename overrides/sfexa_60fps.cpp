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
#include <chrono>
#include <cstdio>
#include <array>
#include <cstdlib>
#include <cstring>
#include <string>
#include <utility>
#include <vector>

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
            s_update = 0;
        s_requested = interval;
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

    void undoFrame(uint8_t *rdram, const Frame &f)
    {
        switch (f.fix)
        {
        case Fix::Gate:
            --s_gatedDepth;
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

    // 0x1963F0 MotionBlendAdvance(motion): blend (+0x20) += rate (+0x24), finishes the blend at 1.
    PS2Runtime::RecompiledFunction s_blendAdvance = nullptr;
    void blendAdvance60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        callScaled(s_blendAdvance, ADD32(GPR_U32(ctx, 4), 0x24u), rdram, ctx, runtime);
    }

    // Gated functions run on ticks only (v0 = 0 otherwise) and see the requested interval as their step.
    // Built in: kGated; more for experiments with PS2X_60FPS_GATE=addr,addr (hex).
    constexpr uint32_t kGated[] = {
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
    };
    constexpr int kMaxGated = 32;
    PS2Runtime::RecompiledFunction s_gatedOrig[kMaxGated] = {};

    template <int I>
    void gated(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (s_gatedDepth > 0)
        {
            s_gatedOrig[I](rdram, ctx, runtime);
            return;
        }
        if (!s_tick)
        {
            SET_GPR_U32(ctx, 2, 0u);
            ctx->pc = GPR_U32(ctx, 31);
            return;
        }
        ++s_gatedDepth;
        Frame frame{};
        frame.fix = Fix::Gate;
        callFramed(s_gatedOrig[I], frame, rdram, ctx, runtime);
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

    // 0x1F8280 EnemyMove(chara, target, a2, a3, f12 = distance per update, <= 0: speed from 0x1D2800).
    PS2Runtime::RecompiledFunction s_enemyMove = nullptr;
    void enemyMove60(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t step = effectiveStep(rdram, ctx);
        if (step < s_requested && ctx->f[12] > 0.0f)
            ctx->f[12] = ctx->f[12] * static_cast<float>(step) / static_cast<float>(s_requested);
        s_enemyMove(rdram, ctx, runtime);
    }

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
        writeFloat(rdram, p + 0x18u, 0.0f);
        writeFloat(rdram, p + 0x1Cu, 1.0f);
        writeFloat(rdram, p + 0x34u, frame.value[4]);
        writeFloat(rdram, p + 0x14u, frame.value[5]);
        callFramed(s_charaPhysics, frame, rdram, ctx, runtime);
    }

    // Debug: PS2X_60FPS_CALLERS=addr reports the first 200 calls of addr (return address, a0, scene state / timer).
    uint32_t s_callersAddr = 0;
    PS2Runtime::RecompiledFunction s_callersOrig = nullptr;
    void callersProbe(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        static int count = 0;
        if (count < 200)
        {
            ++count;
            const uint32_t scene = FAST_READ32(ADD32(GPR_U32(ctx, 28), 0xFFFF92C4u));
            std::fprintf(stderr, "[60fps:callers] 0x%x from ra 0x%x a0 0x%x state %u t %u tick %d gated %d\n", s_callersAddr,
                         GPR_U32(ctx, 31), GPR_U32(ctx, 4), FAST_READ32(scene + 0x14u), FAST_READ32(scene + 0x1Cu),
                         s_tick ? 1 : 0, s_gatedDepth);
        }
        s_callersOrig(rdram, ctx, runtime);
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

    // Debug: with PS2X_CONTROL set, <ctl>/fdump.req saves EE RAM at the end of 8 consecutive game updates
    // (<ctl>/fdump_0..7.bin), to tell frame-locked counters from time-stepped ones (30 vs 60 fps deltas).
    PS2Runtime::RecompiledFunction s_frameEnd = nullptr;
    int s_fdumpLeft = 0;

    void frameEnd(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        s_frameEnd(rdram, ctx, runtime);
        // Debug: PS2X_60FPS_TRACE=addr[r],addr[r],... (hex, r = float) prints those words once per game tick,
        // keyed by the scene state timer (0x1B6D50), to compare 30 and 60 fps runs tick by tick.
        static const char *trace = std::getenv("PS2X_60FPS_TRACE");
        if (trace && s_tick)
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
        if (s_enabled)
        {
            ++s_update;
            s_tick = s_requested <= 1u || (s_update % s_requested) == 0u;
        }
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
        s_blendAdvance = runtime.lookupFunction(0x1963F0u);
        runtime.registerFunction(0x1963F0u, &blendAdvance60);
        for (const uint32_t address : kGated)
            gateFunction(runtime, address);
        s_charaPhysics = runtime.lookupFunction(0x1C6040u);
        runtime.registerFunction(0x1C6040u, &charaPhysics60);
        s_fadeUpdate = runtime.lookupFunction(0x1DFB90u);
        runtime.registerFunction(0x1DFB90u, &fadeUpdate60);
        s_attackMove = runtime.lookupFunction(0x1F7060u);
        runtime.registerFunction(0x1F7060u, &attackMove60);
        s_enemyMove = runtime.lookupFunction(0x1F8280u);
        runtime.registerFunction(0x1F8280u, &enemyMove60);
        int stepUsed = 0;
        for (const StepCounted &spec : kStepCounted)
        {
            s_stepOrig[stepUsed] = runtime.lookupFunction(spec.address);
            s_stepSpec[stepUsed] = spec;
            runtime.registerFunction(spec.address, kStepTrampolines[stepUsed++]);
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
