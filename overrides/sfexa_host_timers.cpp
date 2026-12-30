// The game's timer users served on the EE clock, without the EE timer hardware (T0 / T1 / T2 registers, the TIMER2
// interrupt). Function-level replacements; every one keeps the guest-visible results of the original.
//
//   T0, the frame meter (0x1A2320 frame begin, 0x1A2360 frame end, 0x1A1DC0 VBlank handler): the begin restarted T0
//       (mode 0x82, count 0), the end and the VBlank handler stored its count at gp-0x6E04 / gp-0x6E00, which nothing
//       reads. The replacements make the same calls without the timer. The frame end is sfexaFrameEndNative: the
//       60 fps override owns the 0x1A2360 slot and calls it.
//   T2, the libkernel timer library (0x10CE00 - 0x10E700). Entered from outside only through InitTimer 0x10CF70 and
//       StartTimerSystemTime 0x10D1B0 (from _InitSys 0x10C918), GetTimerSystemTime 0x10D818 (game 0x1B67C0),
//       iGetTimerSystemTime 0x10D7C8 and SetTimerAlarm 0x10E350 (DelayThread 0x103498). System time = BUSCLK cycles
//       = EE cycles / 2. An alarm is a scheduler deadline on the EE clock; at it the handler runs as an alarm
//       invocation with (id, scheduled time, actual time, argument), as the library's trampoline 0x10E2F0 called it;
//       a nonzero result re-arms it that many BUSCLK cycles (at least 0x3999) after the scheduled time.
//       TimerUSec2BusClock 0x10E1A0 is plain arithmetic and stays guest code.
//   T1, the CRI middleware clock (0x18CA48 start, 0x18CBA0 stop, 0x18CC10 time): BUSCLK / 256 ticks (576000 per
//       second, the rate the start stores at 0x3CF590) since the first start. The reference count 0x3CF598 and the
//       timer index 0x3CF59C stay where the CRI code keeps them.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include "sfexa_region.h"
#include "runtime/ee_scheduler.h"

#include <algorithm>
#include <cstdio>
#include <cstring>
#include <map>

namespace SfexaHostTimers
{
inline uint32_t ld32(const uint8_t *rdram, uint32_t address)
{
    uint32_t v;
    std::memcpy(&v, rdram + (address & 0x1FFFFFFu), 4);
    return v;
}
inline uint64_t ld64(const uint8_t *rdram, uint32_t address)
{
    uint64_t v;
    std::memcpy(&v, rdram + (address & 0x1FFFFFFu), 8);
    return v;
}
inline void st32(uint8_t *rdram, uint32_t address, uint32_t v) { std::memcpy(rdram + (address & 0x1FFFFFFu), &v, 4); }
inline void st64(uint8_t *rdram, uint32_t address, uint64_t v) { std::memcpy(rdram + (address & 0x1FFFFFFu), &v, 8); }

inline uint32_t sp(R5900Context *ctx) { return GPR_U32(ctx, 29); }
inline void addSp(R5900Context *ctx, int32_t delta) { SET_GPR_S32(ctx, 29, int32_t(GPR_U32(ctx, 29) + uint32_t(delta))); }
inline void returnToRa(R5900Context *ctx) { ctx->pc = GPR_U32(ctx, 31); }
inline uint64_t busTime(PS2Runtime *runtime) { return runtime->eeScheduler().eeCycle() / 2u; }

// ---------------------------------------------------------------- T0 frame meter
// 0x1A2320: 0x1A2480() -> a0; 0x1A1F10(a0, [gp-0x6DF4]); 0x1A1EE0().
void frameBegin(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    switch (ctx->pc)
    {
    case 0x1A2330u: goto after2480;
    case 0x1A233Cu: goto after1F10;
    case 0x1A2344u: goto after1EE0;
    default: break;
    }
    addSp(ctx, -0x10);
    st64(rdram, sp(ctx), GPR_U64(ctx, 31));
    SET_GPR_U32(ctx, 31, 0x1A2330u);
    ctx->pc = 0x1A2480u;
    if (!runtime->callGuest(rdram, ctx, 0x1A2480u, 0x1A2328u, 0x1A2330u))
        return;
after2480:
    SET_GPR_S32(ctx, 5, int32_t(ld32(rdram, GPR_U32(ctx, 28) - 0x6DF4u)));
    SET_GPR_U32(ctx, 31, 0x1A233Cu);
    SET_GPR_U64(ctx, 4, GPR_U64(ctx, 2));
    ctx->pc = 0x1A1F10u;
    if (!runtime->callGuest(rdram, ctx, 0x1A1F10u, 0x1A2334u, 0x1A233Cu))
        return;
after1F10:
    SET_GPR_U32(ctx, 31, 0x1A2344u);
    ctx->pc = 0x1A1EE0u;
    if (!runtime->callGuest(rdram, ctx, 0x1A1EE0u, 0x1A233Cu, 0x1A2344u))
        return;
after1EE0:
    SET_GPR_U64(ctx, 31, ld64(rdram, sp(ctx)));
    addSp(ctx, 0x10);
    returnToRa(ctx);
}

} // namespace SfexaHostTimers

// 0x1A2360: sceGsSyncPath 0x1015E0(0, 0); 0x1A23F0() (the display copy and the frame wait).
void sfexaFrameEndNative(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    using namespace SfexaHostTimers;
    switch (ctx->pc)
    {
    case 0x1A2374u: goto afterSync;
    case 0x1A2388u: goto afterCopy;
    default: break;
    }
    addSp(ctx, -0x10);
    SET_GPR_U64(ctx, 4, 0u);
    st64(rdram, sp(ctx), GPR_U64(ctx, 31));
    SET_GPR_U32(ctx, 31, 0x1A2374u);
    SET_GPR_U64(ctx, 5, 0u);
    ctx->pc = 0x1015E0u;
    if (!runtime->callGuest(rdram, ctx, 0x1015E0u, 0x1A236Cu, 0x1A2374u))
        return;
afterSync:
    SET_GPR_U32(ctx, 31, 0x1A2388u);
    ctx->pc = 0x1A23F0u;
    if (!runtime->callGuest(rdram, ctx, 0x1A23F0u, 0x1A2380u, 0x1A2388u))
        return;
afterCopy:
    SET_GPR_U64(ctx, 31, ld64(rdram, sp(ctx)));
    addSp(ctx, 0x10);
    returnToRa(ctx);
}

namespace SfexaHostTimers
{
// 0x1A1DC0, the VBlank handler: interrupts back on, result 0.
void vblankMeter(uint8_t *, R5900Context *ctx, PS2Runtime *)
{
    ctx->cop0_status |= 0x10000u;
    SET_GPR_U64(ctx, 2, 0u);
    returnToRa(ctx);
}

// ---------------------------------------------------------------- T2 libkernel timer
constexpr uint64_t kMinRearm = 0x3999u; // the library's shortest re-arm interval (BUSCLK cycles)

struct Alarm
{
    uint64_t target = 0; // BUSCLK time of the next call
    uint32_t handler = 0, argument = 0, gp = 0;
    void stateIo(ps2x::StateIo &s)
    {
        s.io(target);
        s.io(handler);
        s.io(argument);
        s.io(gp);
    }
};
std::map<uint32_t, Alarm> s_alarms;
uint32_t s_nextAlarm = 1u;
bool s_systemTimeStarted = false;
PS2Runtime *s_runtime = nullptr;
uint64_t s_alarmCalls = 0, s_alarmRearms = 0;

void armDeadline(EeScheduler &scheduler, uint32_t id, uint64_t target)
{
    scheduler.scheduleGameDeadline(target * 2u, id);
}

void alarmDue(EeScheduler &scheduler, uint32_t id)
{
    const auto it = s_alarms.find(id);
    if (it == s_alarms.end())
        return;
    const Alarm alarm = it->second;
    ++s_alarmCalls;
    GuestInvocation invocation{};
    invocation.kind = GuestInvocationKind::Alarm;
    invocation.context.pc = alarm.handler;
    SET_GPR_U32(&invocation.context, 4, id);
    SET_GPR_U64(&invocation.context, 5, alarm.target);
    SET_GPR_U64(&invocation.context, 6, scheduler.eeCycle() / 2u);
    SET_GPR_U32(&invocation.context, 7, alarm.argument);
    SET_GPR_U32(&invocation.context, 8, 0u);
    SET_GPR_U32(&invocation.context, 28, alarm.gp);
    SET_GPR_U32(&invocation.context, 29, 0u);
    SET_GPR_U32(&invocation.context, 31, 0u);
    invocation.onComplete = [id](const R5900Context &done, R5900Context &)
    {
        const auto at = s_alarms.find(id);
        if (at == s_alarms.end())
            return;
        const uint64_t next = static_cast<uint64_t>(PS2_EXTRACT_EPI64_0(done.r[2]));
        if (next == 0u)
        {
            s_alarms.erase(at);
            return;
        }
        ++s_alarmRearms;
        at->second.target += std::max(next, kMinRearm);
        armDeadline(s_runtime->eeScheduler(), id, at->second.target);
    };
    scheduler.queueInvocation(std::move(invocation));
}

// 0x10CF70 InitTimer(mode), 0x10D1B0 StartTimerSystemTime(): the system time is the EE clock, always running.
void initTimer(uint8_t *, R5900Context *ctx, PS2Runtime *)
{
    setReturnS32(ctx, 0);
    returnToRa(ctx);
}
void startSystemTime(uint8_t *, R5900Context *ctx, PS2Runtime *)
{
    setReturnS32(ctx, s_systemTimeStarted ? 1 : 0); // 1: already running
    s_systemTimeStarted = true;
    returnToRa(ctx);
}
// 0x10D7C8 iGetTimerSystemTime / 0x10D818 GetTimerSystemTime: BUSCLK cycles.
void systemTime(uint8_t *, R5900Context *ctx, PS2Runtime *runtime)
{
    SET_GPR_U64(ctx, 2, busTime(runtime));
    returnToRa(ctx);
}
// 0x10E350 SetTimerAlarm(clock a0, handler a1, argument a2): the alarm id, or 0x80000016 without a handler.
void setTimerAlarm(uint8_t *, R5900Context *ctx, PS2Runtime *runtime)
{
    const uint64_t clock = GPR_U64(ctx, 4);
    const uint32_t handler = GPR_U32(ctx, 5), argument = GPR_U32(ctx, 6);
    if (handler == 0u)
    {
        setReturnS32(ctx, int32_t(0x80000016u));
        returnToRa(ctx);
        return;
    }
    uint32_t id = s_nextAlarm;
    while (s_alarms.count(id))
        id = (id + 2u) & 0x7FFFFFFFu;
    s_nextAlarm = (id + 2u) & 0x7FFFFFFFu;
    Alarm &alarm = s_alarms[id];
    alarm.target = busTime(runtime) + clock;
    alarm.handler = handler;
    alarm.argument = argument;
    alarm.gp = GPR_U32(ctx, 28);
    armDeadline(runtime->eeScheduler(), id, alarm.target);
    setReturnS32(ctx, int32_t(id));
    returnToRa(ctx);
}

// ---------------------------------------------------------------- T1 CRI clock
constexpr uint32_t kCriRefs = sfexa_region::addr(0x3CF598u), kCriIndex = sfexa_region::addr(0x3CF59Cu), kCriRate = sfexa_region::addr(0x3CF590u);
constexpr uint64_t kCriTickCycles = 512u; // EE cycles per BUSCLK / 256 tick
struct CriClock
{
    uint64_t startCycle = 0;
    bool running = false;
    void stateIo(ps2x::StateIo &s)
    {
        s.io(startCycle);
        s.io(running);
    }
} s_cri;

// 0x18CA48 start(index): index from the config table 0x44D890 when present, rate (0x44D898, else 576000) at
// 0x3CF590, reference count +1. Index -1 = no timer (rate 1).
void criStart(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    switch (ctx->pc)
    {
    case 0x18CA68u: goto afterIndex;
    case 0x18CABCu: goto epilogue;
    case 0x18CAD8u: goto afterRate;
    case 0x18CAF0u: goto start;
    default: break;
    }
    addSp(ctx, -0x20);
    st64(rdram, sp(ctx) + 0x10u, GPR_U64(ctx, 16));
    SET_GPR_U64(ctx, 16, GPR_U64(ctx, 4));
    SET_GPR_U32(ctx, 5, sp(ctx));
    st64(rdram, sp(ctx) + 0x18u, GPR_U64(ctx, 31));
    SET_GPR_U32(ctx, 4, sfexa_region::addr(0x44D890u));
    SET_GPR_U32(ctx, 31, 0x18CA68u);
    ctx->pc = 0x145788u;
    if (!runtime->callGuest(rdram, ctx, 0x145788u, 0x18CA60u, 0x18CA68u))
        return;
afterIndex:
    {
        if (GPR_U64(ctx, 2) == 0u)
            SET_GPR_S32(ctx, 16, int32_t(ld32(rdram, sp(ctx))));
        const int32_t index = GPR_S32(ctx, 16);
        const int32_t refs = int32_t(ld32(rdram, kCriRefs)) + 1;
        st32(rdram, kCriRefs, uint32_t(refs));
        SET_GPR_S32(ctx, 2, -1);
        if (refs >= 2 && int32_t(ld32(rdram, kCriIndex)) == index)
            goto epilogue;
        st32(rdram, kCriIndex, uint32_t(index));
        if (index == -1)
        {
            st64(rdram, kCriRate, 1u);
            goto epilogue;
        }
        SET_GPR_U32(ctx, 4, sfexa_region::addr(0x44D898u));
        SET_GPR_U32(ctx, 5, sp(ctx));
        SET_GPR_U32(ctx, 31, 0x18CAD8u);
        ctx->pc = 0x145788u;
        if (!runtime->callGuest(rdram, ctx, 0x145788u, 0x18CAD0u, 0x18CAD8u))
            return;
    }
afterRate:
    st64(rdram, kCriRate, GPR_U64(ctx, 2) == 0u ? uint64_t(ld32(rdram, sp(ctx))) : 0x8CA00u);
start:
    if (!s_cri.running)
    {
        s_cri.running = true;
        s_cri.startCycle = runtime->eeScheduler().eeCycle();
    }
epilogue:
    SET_GPR_U64(ctx, 16, ld64(rdram, sp(ctx) + 0x10u));
    SET_GPR_U64(ctx, 31, ld64(rdram, sp(ctx) + 0x18u));
    addSp(ctx, 0x20);
    returnToRa(ctx);
}

// 0x18CBA0 stop: reference count -1 (not below 0); the clock stops with the last user.
void criStop(uint8_t *rdram, R5900Context *ctx, PS2Runtime *)
{
    const int32_t refs = int32_t(ld32(rdram, kCriRefs)) - 1;
    st32(rdram, kCriRefs, uint32_t(refs));
    if (refs == 0 && int32_t(ld32(rdram, kCriIndex)) != -1)
        s_cri.running = false;
    SET_GPR_S32(ctx, 2, refs);
    if (refs < 0)
        st32(rdram, kCriRefs, 0u);
    returnToRa(ctx);
}

// 0x18CC10 time: 64-bit ticks since the start; 0 without users or with index -1.
void criTime(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    uint64_t ticks = 0;
    if (int32_t(ld32(rdram, kCriRefs)) > 0 && int32_t(ld32(rdram, kCriIndex)) != -1 && s_cri.running)
        ticks = (runtime->eeScheduler().eeCycle() - s_cri.startCycle) / kCriTickCycles;
    SET_GPR_U64(ctx, 2, ticks);
    returnToRa(ctx);
}

void stateIo(ps2x::StateIo &s)
{
    uint64_t count = s_alarms.size();
    s.io(count);
    if (s.loading())
    {
        s_alarms.clear();
        if (s.failed() || count > 1024u)
        {
            s.fail();
            return;
        }
        for (uint64_t i = 0; i < count && !s.failed(); ++i)
        {
            uint32_t id = 0;
            Alarm alarm;
            s.io(id);
            alarm.stateIo(s);
            if (!s.failed())
                s_alarms[id] = alarm;
        }
    }
    else
        for (auto &[id, alarm] : s_alarms)
        {
            uint32_t key = id;
            s.io(key);
            alarm.stateIo(s);
        }
    s.io(s_nextAlarm);
    s.io(s_systemTimeStarted);
    s_cri.stateIo(s);
}

void apply(PS2Runtime &runtime)
{
    s_runtime = &runtime;
    runtime.eeScheduler().setGameDeadlineHandler(&alarmDue);
    runtime.addStateSection("host-timers", &stateIo);
    struct Slot
    {
        uint32_t address;
        PS2Runtime::RecompiledFunction fn;
    };
    // Function starts and, for the replacements that call guest code, the resume points after each call (a call
    // that unwinds comes back there).
    const Slot slots[] = {
        {0x1A2320u, &frameBegin}, {0x1A2330u, &frameBegin}, {0x1A233Cu, &frameBegin}, {0x1A2344u, &frameBegin},
        {0x1A2374u, &sfexaFrameEndNative}, {0x1A2388u, &sfexaFrameEndNative},
        {0x1A1DC0u, &vblankMeter},
        {0x10CF70u, &initTimer}, {0x10D1B0u, &startSystemTime}, {0x10D7C8u, &systemTime}, {0x10D818u, &systemTime},
        {0x10E350u, &setTimerAlarm},
        {0x18CA48u, &criStart}, {0x18CA68u, &criStart}, {0x18CABCu, &criStart}, {0x18CAD8u, &criStart},
        {0x18CAF0u, &criStart}, {0x18CBA0u, &criStop}, {0x18CC10u, &criTime},
    };
    int missing = 0;
    for (const Slot &slot : slots)
    {
        if (!runtime.lookupFunction(slot.address))
        {
            ++missing;
            std::fprintf(stderr, "[timers] no function at %08x\n", slot.address);
            continue;
        }
        runtime.registerFunction(slot.address, slot.fn);
    }
    std::fprintf(stderr, "[timers] EE clock timers: frame meter, libkernel system time / alarms, CRI clock (%d missing)\n",
                 missing);
}
} // namespace SfexaHostTimers

PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA host timers", sfexa_region::kElfName, 0x100008u, 0u, &SfexaHostTimers::apply)
