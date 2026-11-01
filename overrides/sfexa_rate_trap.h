// Debug: values that move in one direction for a long time in the field, with their rate per second. Looks for slow
// timers that the burst counters miss (a step every few seconds). A copy of the global data and of the object heap is
// taken once per second on the game thread; a separate thread does the work and prints `[rate]` lines to stderr.
#pragma once

#include <atomic>
#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <thread>
#include <vector>

namespace sfexa_rate
{
    struct Range
    {
        uint32_t begin, end;
    };
    constexpr Range kRanges[] = {{0x3B0000u, 0x4F0000u}, {0xC1BE80u, 0xD41000u}};
    constexpr uint32_t kBytes = (0x4F0000u - 0x3B0000u) + (0xD41000u - 0xC1BE80u);
    constexpr uint32_t kReportSeconds = 60u;
    constexpr uint32_t kMinSeconds = 30u;
    constexpr uint32_t kMinChanges = 3u;
    constexpr size_t kMaxLines = 48u;

    struct Track
    {
        float start = 0.0f;
        float last = 0.0f;
        uint16_t seconds = 0u;
        uint16_t changes = 0u;
        int8_t direction = 0;
    };
    enum Kind
    {
        kInt32,
        kInt16,
        kFloat,
        kKinds
    };
    constexpr const char *kKindNames[kKinds] = {"int", "half", "float"};

    struct Line
    {
        float rate, value;
        uint32_t address, seconds, changes;
        int kind;
    };

    struct State
    {
        std::vector<uint8_t> copy = std::vector<uint8_t>(kBytes);
        std::vector<Track> tracks[kKinds];
        std::atomic<int> full{0}; // 1: copy ready, 2: left the field, tracks restart
        bool started = false;
        std::chrono::steady_clock::time_point next{};
        uint32_t seconds = 0u;
    };

    inline uint32_t addressAt(uint32_t offset)
    {
        for (const Range &range : kRanges)
        {
            const uint32_t size = range.end - range.begin;
            if (offset < size)
                return range.begin + offset;
            offset -= size;
        }
        return 0u;
    }

    inline void step(Track &track, float value)
    {
        if (track.seconds == 0u)
        {
            track.start = track.last = value;
            track.seconds = 1u;
            track.changes = 0u;
            track.direction = 0;
            return;
        }
        if (value != track.last)
        {
            const int8_t direction = value < track.last ? -1 : 1;
            if (track.direction != 0 && track.direction != direction)
            {
                track.start = value;
                track.seconds = 0u;
                track.changes = 0u;
            }
            else
                ++track.changes;
            track.direction = direction;
            track.last = value;
        }
        if (track.seconds < 0xFFFFu)
            ++track.seconds;
    }

    inline void report(State &state, uint32_t seconds)
    {
        std::vector<Line> lines;
        for (int kind = 0; kind < kKinds; ++kind)
            for (size_t i = 0; i < state.tracks[kind].size(); ++i)
            {
                const Track &track = state.tracks[kind][i];
                if (track.seconds < kMinSeconds || track.changes < kMinChanges)
                    continue;
                const uint32_t offset = static_cast<uint32_t>(i) * (kind == kInt16 ? 2u : 4u);
                lines.push_back({(track.last - track.start) / static_cast<float>(track.seconds), track.last,
                                 addressAt(offset), track.seconds, track.changes, kind});
            }
        // Countdowns first, the longest runs of each direction next.
        std::sort(lines.begin(), lines.end(), [](const Line &a, const Line &b)
                  { return (a.rate < 0.0f) != (b.rate < 0.0f) ? a.rate < 0.0f : a.seconds > b.seconds; });
        std::fprintf(stderr, "[rate] field second %u, %zu values\n", seconds, lines.size());
        for (size_t i = 0; i < lines.size() && i < kMaxLines; ++i)
            std::fprintf(stderr, "[rate] %06x %s rate %.3f/s value %.3f for %u s, %u changes\n", lines[i].address,
                         kKindNames[lines[i].kind], lines[i].rate, lines[i].value, lines[i].seconds, lines[i].changes);
    }

    inline void work(State *state)
    {
        for (int kind = 0; kind < kKinds; ++kind)
            state->tracks[kind].resize(kind == kInt16 ? kBytes / 2u : kBytes / 4u);
        for (;;)
        {
            const int full = state->full.load(std::memory_order_acquire);
            if (full == 0)
            {
                std::this_thread::sleep_for(std::chrono::milliseconds(50));
                continue;
            }
            if (full == 2)
            {
                for (int kind = 0; kind < kKinds; ++kind)
                    std::fill(state->tracks[kind].begin(), state->tracks[kind].end(), Track{});
                state->seconds = 0u;
                state->full.store(0, std::memory_order_release);
                continue;
            }
            const uint8_t *data = state->copy.data();
            for (uint32_t offset = 0; offset + 4u <= kBytes; offset += 4u)
            {
                int32_t word;
                std::memcpy(&word, data + offset, 4u);
                if (word > -0x1000000 && word < 0x1000000)
                    step(state->tracks[kInt32][offset / 4u], static_cast<float>(word));
                float real;
                std::memcpy(&real, &word, 4u);
                if (std::isfinite(real) && std::fabs(real) > 1e-3f && std::fabs(real) < 1e7f)
                    step(state->tracks[kFloat][offset / 4u], real);
                for (uint32_t half = 0; half < 2u; ++half)
                {
                    int16_t value;
                    std::memcpy(&value, data + offset + half * 2u, 2u);
                    step(state->tracks[kInt16][offset / 2u + half], static_cast<float>(value));
                }
            }
            if ((++state->seconds % kReportSeconds) == 0u)
                report(*state, state->seconds);
            state->full.store(0, std::memory_order_release);
        }
    }

    // Called once per update, off unless PS2X_RATE_TRAP=1. The thread and its state stay until the process ends.
    inline void sample(const uint8_t *rdram, bool field)
    {
        static const char *const enabled = std::getenv("PS2X_RATE_TRAP");
        if (!enabled || enabled[0] != '1')
            return;
        static State *state = new State();
        const auto now = std::chrono::steady_clock::now();
        if (now < state->next)
            return;
        state->next = now + std::chrono::seconds(1);
        if (!state->started)
        {
            state->started = true;
            std::thread(work, state).detach();
        }
        if (state->full.load(std::memory_order_acquire) != 0)
            return;
        if (!field)
        {
            state->full.store(2, std::memory_order_release);
            return;
        }
        uint8_t *to = state->copy.data();
        for (const Range &range : kRanges)
        {
            std::memcpy(to, rdram + range.begin, range.end - range.begin);
            to += range.end - range.begin;
        }
        state->full.store(1, std::memory_order_release);
    }
}
