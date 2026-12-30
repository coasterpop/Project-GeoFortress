// Movies on a host MPEG decoder (native HLE: the game's video library is served by the host, the IPU is not
// emulated). CRI Sofdec decodes the video of the SFD movies through Sony's libmpeg (guest code 0x113000-0x116800),
// which drives the IPU over DMA ch.4 (toIPU) / ch.3 (fromIPU). CRI calls eight libmpeg entry points
// (notes/functions.md, "Movies"):
//   0x114970 sceMpegInit                    -> 1
//   0x113DC8 sceMpegCreate(mp, work, size)  -> 1
//   0x114BE0 sceMpegAddCallback(mp, type, func, data) -> previous func
//   0x114A68 sceMpegGetPicture(mp, out, mbcount)      RGB32 macroblocks (16x16x4 bytes each, in MB columns:
//                                                     top to bottom, then left to right)
//   0x114AB0 sceMpegGetPictureRAW8(mp, out, mbcount)  RAW8 macroblocks (Y 16x16, Cb 8x8, Cr 8x8)
//   0x114AF8 (end of data: libmpeg sets sys+0x878)
//   0x114B08 sceMpegReset(mp)               -> 1
//   0x114A20 sceMpegDelete(mp)              -> 1
// The video elementary stream still comes the game's way: CRI's vibuf ring (ctx+0x1198), refilled by CRI from the
// NoData callback. The ring's functions are native here (they queued it as a DMA ch.4 chain, see "CRI's video
// input ring" below); the queued blocks are read in ring order, cut into pictures and decoded with FFmpeg; when the
// ring is dry the guest NoData callback runs (as libmpeg does, 0x114CD8). Pictures go out in display order; colour conversion is the IPU
// CSC arithmetic (EE User's Manual 8.6), alpha 0x80 (libmpeg never sets the thresholds: sceIpuInit sends only
// BCLR, SETIQ x2, SETVQ). mp->frameCount = pictures output before this one since Create / Reset, as libmpeg.
//
// PS2X_MOVIE_HLE=0: libmpeg on the runtime IPU, as before.
// PS2X_MOVIE_DUMP=<dir>: both paths write every picture the game gets (the bytes at `out`) as
// <dir>/<hle|ipu>_<frameCount>.bin, plus <dir>/<hle|ipu>_index.txt (frameCount mbcount mode width height us).
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "ps2x/iop/state_io.h"
#include "game_overrides.h"
#include "sfexa_region.h"

#if !defined(PS2X_HAS_FFMPEG)
#define PS2X_HAS_FFMPEG 1
#endif

#if PS2X_HAS_FFMPEG
extern "C"
{
#include <libavcodec/avcodec.h>
#include <libavutil/frame.h>
#include <libavutil/pixfmt.h>
}
#endif

#include <algorithm>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <deque>
#include <initializer_list>
#include <memory>
#include <mutex>
#include <string>
#include <unordered_map>
#include <vector>

namespace SfexaMovieHle
{
    constexpr uint32_t kMpegInit = 0x114970u;
    constexpr uint32_t kMpegCreate = 0x113DC8u;
    constexpr uint32_t kMpegDelete = 0x114A20u;
    constexpr uint32_t kMpegGetPicture = 0x114A68u;
    constexpr uint32_t kMpegGetPictureRaw8 = 0x114AB0u;
    constexpr uint32_t kMpegSetEnd = 0x114AF8u;
    constexpr uint32_t kMpegReset = 0x114B08u;
    constexpr uint32_t kMpegAddCallback = 0x114BE0u;
    // A nop between sceMpegDelete and sceMpegGetPicture: the return address of guest calls made from here.
    // Never executed (the call loop stops when the guest returns to it).
    constexpr uint32_t kReturnPad = 0x114A64u;
    constexpr uint32_t kCallbackNoData = 1u;
    constexpr uint32_t kCallbackTypes = 7u;

    using Clock = std::chrono::steady_clock;

    std::string s_dumpDir;

    uint32_t read32(const uint8_t *rdram, uint32_t addr)
    {
        uint32_t v = 0;
        std::memcpy(&v, rdram + (addr & PS2_RAM_MASK), sizeof(v));
        return v;
    }

    void write32(uint8_t *rdram, uint32_t addr, uint32_t v)
    {
        std::memcpy(rdram + (addr & PS2_RAM_MASK), &v, sizeof(v));
    }

    void finish(R5900Context *ctx, uint32_t value)
    {
        SET_GPR_U32(ctx, 2, value);
        ctx->pc = GPR_U32(ctx, 31);
    }

    // Runs guest code at entry until it returns. A due scheduler checkpoint unwinds the host call with the guest
    // still inside; it is resumed here from ctx->pc (the checkpoint stays pending for the scheduler).
    void runGuest(uint32_t entry, uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        SET_GPR_U32(ctx, 31, kReturnPad);
        ctx->pc = entry;
        while (ctx->pc != kReturnPad && !runtime->isStopRequested())
        {
            auto fn = runtime->lookupFunction(ctx->pc);
            if (!fn)
            {
                std::fprintf(stderr, "[movie:hle] missing guest callback target 0x%08x\n", ctx->pc);
                break;
            }
            fn(rdram, ctx, runtime);
        }
    }

    void dumpPicture(const char *path, uint8_t *rdram, uint32_t frameCount, uint32_t out, uint32_t mbcount, bool rgb,
                     uint32_t width, uint32_t height, long long us)
    {
        if (s_dumpDir.empty() || out == 0u)
            return;
        const uint32_t bytes = mbcount * (rgb ? 1024u : 384u);
        char name[512];
        std::snprintf(name, sizeof(name), "%s/%s_%05u.bin", s_dumpDir.c_str(), path, frameCount);
        if (FILE *f = std::fopen(name, "wb"))
        {
            const uint32_t phys = out & 0x0FFFFFFFu & PS2_RAM_MASK;
            if (phys + bytes <= PS2_RAM_SIZE)
                std::fwrite(rdram + phys, 1, bytes, f);
            std::fclose(f);
        }
        std::snprintf(name, sizeof(name), "%s/%s_index.txt", s_dumpDir.c_str(), path);
        if (FILE *f = std::fopen(name, "a"))
        {
            std::fprintf(f, "%u %u %u %u %u %lld\n", frameCount, mbcount, rgb ? 1u : 0u, width, height, us);
            std::fclose(f);
        }
    }

    // ---- CRI's video input ring (vibuf) served natively ----
    // The ring: +0 data (block i at data + i * 2 KB), +8 block count, +0xC first unread block, +0x10 blocks queued for
    // the decoder, +0x14 bytes written past the queued blocks, +0x40 semaphore, +0x44 active, +0x50 / +0x54 record
    // array (0x18 bytes each). The originals (init 0x17D660, kick 0x17D960, stop 0x17DB60, restart 0x17DC60,
    // delete 0x17DF78) queued the blocks as a DMA ch.4 tag chain and took the consumed count back from ch.4's MADR;
    // stop / restart saved and rewound ch.3 / ch.4 and the IPU FIFO. Here the host decoder reads the queued blocks
    // in ring order (feedRead) and the kick folds the fully read blocks into +0xC / +0x10 as the MADR arithmetic
    // did. The decoder holds no FIFO, so stop / restart only pause the feed. Same semaphore use as the originals.
    struct Feed
    {
        uint32_t vibuf = 0u;    // the ring being fed (0: none)
        uint32_t block = 0u;    // block being read
        uint32_t offset = 0u;   // bytes read of it
        uint32_t queued = 0u;   // queued blocks not yet fully read
        uint32_t consumed = 0u; // blocks fully read since the last kick
        bool running = false;   // queued and not stopped (the ch.4 start of the originals)
    };
    Feed s_feed;
    std::mutex s_feedMutex;

    constexpr uint32_t kBlockBytes = 2048u;
    constexpr uint32_t kWaitSema = 0x102460u, kSignalSema = 0x102440u, kDeleteSema = 0x102430u;

    uint32_t feedRead(uint8_t *rdram, uint8_t *dst, uint32_t maxBytes)
    {
        std::lock_guard<std::mutex> lock(s_feedMutex);
        if (!s_feed.running || s_feed.vibuf == 0u)
            return 0u;
        const uint32_t blocks = read32(rdram, s_feed.vibuf + 8u);
        const uint32_t data = read32(rdram, s_feed.vibuf) & 0x0FFFFFFFu;
        uint32_t got = 0u;
        while (got < maxBytes && s_feed.queued != 0u && blocks != 0u)
        {
            const uint32_t take = std::min(kBlockBytes - s_feed.offset, maxBytes - got);
            const uint32_t src = data + s_feed.block * kBlockBytes + s_feed.offset;
            if (src + take > PS2_RAM_SIZE)
                break;
            std::memcpy(dst + got, rdram + src, take);
            got += take;
            s_feed.offset += take;
            if (s_feed.offset == kBlockBytes)
            {
                s_feed.offset = 0u;
                s_feed.block = (s_feed.block + 1u) % blocks;
                --s_feed.queued;
                ++s_feed.consumed;
            }
        }
        return got;
    }

    // Frame of the natives below: [sp+0] ra, [sp+8] the ring, [sp+0xC] the result.
    void enter(uint8_t *rdram, R5900Context *ctx)
    {
        SET_GPR_U32(ctx, 29, GPR_U32(ctx, 29) - 0x10u);
        const uint32_t sp = GPR_U32(ctx, 29);
        const uint64_t ra = GPR_U64(ctx, 31);
        std::memcpy(rdram + (sp & PS2_RAM_MASK), &ra, sizeof(ra));
        write32(rdram, sp + 8u, GPR_U32(ctx, 4));
    }
    uint32_t frameRing(const uint8_t *rdram, R5900Context *ctx) { return read32(rdram, GPR_U32(ctx, 29) + 8u); }
    void leave(uint8_t *rdram, R5900Context *ctx)
    {
        const uint32_t sp = GPR_U32(ctx, 29);
        uint64_t ra = 0;
        std::memcpy(&ra, rdram + (sp & PS2_RAM_MASK), sizeof(ra));
        SET_GPR_U32(ctx, 2, read32(rdram, sp + 0xCu));
        SET_GPR_U64(ctx, 31, ra);
        SET_GPR_U32(ctx, 29, sp + 0x10u);
        ctx->pc = static_cast<uint32_t>(ra);
    }
    // Calls a semaphore function on the ring's semaphore; false when the guest unwound (resumed at `resume`).
    bool semaCall(uint32_t func, uint32_t callPc, uint32_t resume, uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        SET_GPR_U32(ctx, 4, read32(rdram, frameRing(rdram, ctx) + 0x40u));
        SET_GPR_U32(ctx, 31, resume);
        ctx->pc = func;
        return runtime->callGuest(rdram, ctx, func, callPc, resume);
    }

    // 0x17D660 (ring): reset counters and records, feed empty and stopped. -> 1
    void vibufInit(uint8_t *rdram, R5900Context *ctx, PS2Runtime *)
    {
        const uint32_t v = GPR_U32(ctx, 4) & 0x0FFFFFFFu;
        write32(rdram, v + 0x44u, 1u);
        for (uint32_t off : {0xCu, 0x10u, 0x14u, 0x58u, 0x5Cu})
            write32(rdram, v + off, 0u);
        const int32_t records = static_cast<int32_t>(read32(rdram, v + 0x54u));
        uint32_t rec = read32(rdram, v + 0x50u);
        for (int32_t i = 0; i < records; ++i, rec += 0x18u)
        {
            write32(rdram, rec + 0x10u, 0u);
            write32(rdram, rec + 0x14u, 0u);
            for (uint32_t off = 0u; off < 0x10u; off += 4u)
                write32(rdram, rec + off, 0xFFFFFFFFu);
        }
        {
            std::lock_guard<std::mutex> lock(s_feedMutex);
            s_feed = Feed{};
            s_feed.vibuf = v;
        }
        finish(ctx, 1u);
    }

    // The kick's arithmetic (under the semaphore): fully read blocks leave the queue, whole blocks written since
    // (+0x14 / 2 KB) join it; the feed runs while anything is queued.
    void kickAccount(uint8_t *rdram, uint32_t v)
    {
        std::lock_guard<std::mutex> lock(s_feedMutex);
        const uint32_t blocks = read32(rdram, v + 8u);
        if (blocks == 0u)
            return;
        uint32_t first = read32(rdram, v + 0xCu);
        int32_t queued = static_cast<int32_t>(read32(rdram, v + 0x10u));
        uint32_t consumed = 0u;
        if (s_feed.vibuf == v)
        {
            consumed = std::min<uint32_t>(s_feed.consumed, static_cast<uint32_t>(std::max(queued, 0)));
            s_feed.consumed = 0u;
        }
        queued -= static_cast<int32_t>(consumed);
        first = (first + consumed) % blocks;
        int32_t written = static_cast<int32_t>(read32(rdram, v + 0x14u));
        const int32_t whole = written / static_cast<int32_t>(kBlockBytes);
        written -= whole * static_cast<int32_t>(kBlockBytes);
        queued += whole;
        write32(rdram, v + 0xCu, first);
        write32(rdram, v + 0x10u, static_cast<uint32_t>(queued));
        write32(rdram, v + 0x14u, static_cast<uint32_t>(written));
        if (s_feed.vibuf == v)
        {
            s_feed.queued = static_cast<uint32_t>(std::max(queued, 0));
            s_feed.running = queued != 0;
        }
    }

    // 0x17D960 (ring): with the ring active, queue what was written. -> 1, or 0 when stopped.
    void vibufKick(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        switch (ctx->pc)
        {
        case 0x17D998u: goto afterWait;
        case 0x17D9ACu: goto done;
        case 0x17DB2Cu: goto done;
        default: break;
        }
        enter(rdram, ctx);
        if (!semaCall(kWaitSema, 0x17D990u, 0x17D998u, rdram, ctx, runtime))
            return;
    afterWait:
        if (read32(rdram, frameRing(rdram, ctx) + 0x44u) == 0u)
        {
            write32(rdram, GPR_U32(ctx, 29) + 0xCu, 0u);
            if (!semaCall(kSignalSema, 0x17D9A4u, 0x17D9ACu, rdram, ctx, runtime))
                return;
            goto done;
        }
        kickAccount(rdram, frameRing(rdram, ctx));
        write32(rdram, GPR_U32(ctx, 29) + 0xCu, 1u);
        if (!semaCall(kSignalSema, 0x17DB24u, 0x17DB2Cu, rdram, ctx, runtime))
            return;
    done:
        leave(rdram, ctx);
    }

    // 0x17DB60 (ring): inactive, feed paused. +0x1C keeps the read address (the original saved ch.4 MADR there);
    // the other saved DMA / IPU words are 0 (nothing in flight). -> 1
    void vibufStop(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        switch (ctx->pc)
        {
        case 0x17DB78u: goto afterWait;
        case 0x17DC4Cu: goto done;
        default: break;
        }
        enter(rdram, ctx);
        if (!semaCall(kWaitSema, 0x17DB70u, 0x17DB78u, rdram, ctx, runtime))
            return;
    afterWait:
        {
            const uint32_t v = frameRing(rdram, ctx);
            write32(rdram, v + 0x44u, 0u);
            std::lock_guard<std::mutex> lock(s_feedMutex);
            uint32_t readAddress = 0u;
            if (s_feed.vibuf == v)
            {
                s_feed.running = false;
                readAddress = (read32(rdram, v) & 0x0FFFFFFFu) + s_feed.block * kBlockBytes + s_feed.offset;
            }
            write32(rdram, v + 0x1Cu, readAddress);
            for (uint32_t off = 0x20u; off <= 0x3Cu; off += 4u)
                write32(rdram, v + off, 0u);
            write32(rdram, GPR_U32(ctx, 29) + 0xCu, 1u);
        }
        if (!semaCall(kSignalSema, 0x17DC44u, 0x17DC4Cu, rdram, ctx, runtime))
            return;
    done:
        leave(rdram, ctx);
    }

    // 0x17DC60 (ring): active again, the feed resumes where it stopped. -> 1
    void vibufRestart(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        switch (ctx->pc)
        {
        case 0x17DC90u: goto afterWait;
        case 0x17DF48u: goto done;
        default: break;
        }
        enter(rdram, ctx);
        if (!semaCall(kWaitSema, 0x17DC88u, 0x17DC90u, rdram, ctx, runtime))
            return;
    afterWait:
        {
            const uint32_t v = frameRing(rdram, ctx);
            std::lock_guard<std::mutex> lock(s_feedMutex);
            if (s_feed.vibuf == v)
                s_feed.running = read32(rdram, v + 0x10u) != 0u;
            write32(rdram, v + 0x44u, 1u);
            write32(rdram, GPR_U32(ctx, 29) + 0xCu, 1u);
        }
        if (!semaCall(kSignalSema, 0x17DF40u, 0x17DF48u, rdram, ctx, runtime))
            return;
    done:
        leave(rdram, ctx);
    }

    // 0x17DF78 (ring): feed off, the ring's semaphore deleted. -> 1
    void vibufDelete(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        switch (ctx->pc)
        {
        case 0x17DFBCu: goto done;
        default: break;
        }
        enter(rdram, ctx);
        {
            std::lock_guard<std::mutex> lock(s_feedMutex);
            if (s_feed.vibuf == frameRing(rdram, ctx))
                s_feed = Feed{};
        }
        write32(rdram, GPR_U32(ctx, 29) + 0xCu, 1u);
        if (!semaCall(kDeleteSema, 0x17DFB4u, 0x17DFBCu, rdram, ctx, runtime))
            return;
    done:
        leave(rdram, ctx);
    }

    bool registerVibufNatives(PS2Runtime &runtime)
    {
        runtime.registerFunction(0x17D660u, vibufInit);
        for (uint32_t a : {0x17D960u, 0x17D998u, 0x17D9ACu, 0x17DB2Cu})
            runtime.registerFunction(a, vibufKick);
        for (uint32_t a : {0x17DB60u, 0x17DB78u, 0x17DC4Cu})
            runtime.registerFunction(a, vibufStop);
        for (uint32_t a : {0x17DC60u, 0x17DC90u, 0x17DF48u})
            runtime.registerFunction(a, vibufRestart);
        for (uint32_t a : {0x17DF78u, 0x17DFBCu})
            runtime.registerFunction(a, vibufDelete);
        return true;
    }

    // ---- IPU path (PS2X_MOVIE_HLE=0): libmpeg as guest code; wrapped only with PS2X_MOVIE_DUMP (dump, timing) ----
    PS2Runtime::RecompiledFunction s_guestGetPicture = nullptr;
    PS2Runtime::RecompiledFunction s_guestGetPictureRaw8 = nullptr;

    void guestPictureCall(PS2Runtime::RecompiledFunction orig, uint32_t entry, bool rgb, uint8_t *rdram,
                          R5900Context *ctx, PS2Runtime *runtime)
    {
        if (ctx->pc != entry)
        {
            orig(rdram, ctx, runtime);
            return;
        }
        const uint32_t ra = GPR_U32(ctx, 31);
        const uint32_t mp = GPR_U32(ctx, 4), out = GPR_U32(ctx, 5), mbcount = GPR_U32(ctx, 6);
        static struct
        {
            bool valid;
            bool rgb;
            uint32_t frameCount, out, mbcount;
            long long us;
        } pending{};
        if (pending.valid)
            dumpPicture("ipu", rdram, pending.frameCount, pending.out, pending.mbcount, pending.rgb, 0u, 0u, pending.us);
        pending.valid = false;
        const auto begin = Clock::now();
        SET_GPR_U32(ctx, 31, kReturnPad);
        ctx->pc = entry;
        orig(rdram, ctx, runtime);
        while (ctx->pc != kReturnPad && !runtime->isStopRequested())
            runtime->lookupFunction(ctx->pc)(rdram, ctx, runtime);
        const long long us = std::chrono::duration_cast<std::chrono::microseconds>(Clock::now() - begin).count();
        static uint32_t calls = 0u;
        static long long sumUs = 0, maxUs = 0;
        ++calls;
        sumUs += us;
        maxUs = std::max(maxUs, us);
        if (calls <= 3u || calls % 300u == 0u)
            std::fprintf(stderr, "[movie:ipu] picture %u: mode %s, %u MB, frameCount %u, %lld us (avg %lld, max %lld)\n",
                         calls, rgb ? "RGB32" : "RAW8", mbcount, read32(rdram, mp + 8u), us, sumUs / calls, maxUs);
        // The last CSC output reaches `out` over DMA ch.3 after the call returns: dump at the next call.
        pending = {true, rgb, read32(rdram, mp + 8u), out, mbcount, us};
        SET_GPR_U32(ctx, 31, ra);
        ctx->pc = ra;
    }

    void ipuGetPicture(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        guestPictureCall(s_guestGetPicture, kMpegGetPicture, true, rdram, ctx, runtime);
    }

    void ipuGetPictureRaw8(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        guestPictureCall(s_guestGetPictureRaw8, kMpegGetPictureRaw8, false, rdram, ctx, runtime);
    }

#if PS2X_HAS_FFMPEG
    // ---- Host path ----
    struct Callback
    {
        uint32_t func = 0u, data = 0u, gp = 0u;
    };

    struct Decoder
    {
        AVCodecContext *codec = nullptr;
        AVCodecParserContext *parser = nullptr;
        AVPacket *packet = nullptr;
        std::deque<AVFrame *> ready; // display order
        Callback callbacks[kCallbackTypes];
        bool ended = false;      // 0x114AF8 called (CRI: all data given)
        uint32_t window = 0xFFFFFFFFu; // last four bytes given to the parser
        bool seqEnd = false;     // a sequence end code is in the parser: flush it when the ring runs dry
        uint32_t outputCount = 0u;
        // statistics (always on, one line every 300 pictures and at reset / end)
        uint32_t pictures = 0u, noDataCalls = 0u, packets = 0u, flushes = 0u;
        uint64_t bytesIn = 0u;
        long long sumUs = 0, maxUs = 0;

        ~Decoder()
        {
            clearReady();
            av_packet_free(&packet);
            if (parser)
                av_parser_close(parser);
            avcodec_free_context(&codec);
        }

        void clearReady()
        {
            for (AVFrame *f : ready)
                av_frame_free(&f);
            ready.clear();
        }

        bool open()
        {
            const AVCodec *mpeg2 = avcodec_find_decoder(AV_CODEC_ID_MPEG2VIDEO);
            if (!mpeg2)
                return false;
            codec = avcodec_alloc_context3(mpeg2);
            parser = av_parser_init(AV_CODEC_ID_MPEG2VIDEO);
            packet = av_packet_alloc();
            if (!codec || !parser || !packet)
                return false;
            codec->thread_count = 1; // no frame threading: it would add output delay
            return avcodec_open2(codec, mpeg2, nullptr) == 0;
        }

        void receiveFrames()
        {
            for (;;)
            {
                AVFrame *f = av_frame_alloc();
                if (avcodec_receive_frame(codec, f) != 0)
                {
                    av_frame_free(&f);
                    return;
                }
                ready.push_back(f);
            }
        }

        void decode(const uint8_t *data, int size)
        {
            ++packets;
            av_packet_unref(packet);
            if (av_new_packet(packet, size) != 0)
                return;
            std::memcpy(packet->data, data, static_cast<size_t>(size));
            if (avcodec_send_packet(codec, packet) != 0)
            {
                receiveFrames();
                avcodec_send_packet(codec, packet);
            }
            receiveFrames();
        }

        void feed(const uint8_t *data, int size)
        {
            for (int i = 0; i < size; ++i)
            {
                window = (window << 8) | data[i];
                if (window == 0x000001B7u) // sequence_end_code
                    seqEnd = true;
            }
            bytesIn += static_cast<uint64_t>(size);
            while (size > 0)
            {
                uint8_t *out = nullptr;
                int outSize = 0;
                const int used = av_parser_parse2(parser, codec, &out, &outSize, data, size, AV_NOPTS_VALUE,
                                                  AV_NOPTS_VALUE, 0);
                if (used < 0)
                    return;
                data += used;
                size -= used;
                if (outSize > 0)
                    decode(out, outSize);
            }
        }

        // End of a sequence (or of all data): the last picture in the parser, then the reference picture the
        // decoder still holds; afterwards the decoder takes a new sequence.
        void flush()
        {
            ++flushes;
            uint8_t *out = nullptr;
            int outSize = 0;
            if (parser)
            {
                av_parser_parse2(parser, codec, &out, &outSize, nullptr, 0, AV_NOPTS_VALUE, AV_NOPTS_VALUE, 0);
                if (outSize > 0)
                    decode(out, outSize);
            }
            avcodec_send_packet(codec, nullptr);
            receiveFrames();
            avcodec_flush_buffers(codec);
            if (parser)
                av_parser_close(parser);
            parser = av_parser_init(AV_CODEC_ID_MPEG2VIDEO);
            if (!parser)
                ended = true;
            seqEnd = false;
            window = 0xFFFFFFFFu;
        }

        void restart()
        {
            clearReady();
            avcodec_flush_buffers(codec);
            if (parser)
                av_parser_close(parser);
            parser = av_parser_init(AV_CODEC_ID_MPEG2VIDEO);
            ended = (parser == nullptr);
            seqEnd = false;
            window = 0xFFFFFFFFu;
            outputCount = 0u;
        }

        void report(const char *why) const
        {
            std::fprintf(stderr,
                         "[movie:hle] %s: %u pictures, %llu KB in, %u packets, %u NoData calls, %u flushes; "
                         "%lld us per picture on average, %lld us at most\n",
                         why, pictures, static_cast<unsigned long long>(bytesIn / 1024u), packets, noDataCalls,
                         flushes, pictures ? sumUs / pictures : 0, maxUs);
        }
    };

    std::unordered_map<uint32_t, std::unique_ptr<Decoder>> s_decoders;

    Decoder *decoderOf(uint32_t mp)
    {
        const auto it = s_decoders.find(mp & 0x0FFFFFFFu);
        return it == s_decoders.end() ? nullptr : it->second.get();
    }

    // The guest callback as libmpeg calls it (0x114C60 / 0x114CD8): func(mp, &cbdata, data) with the gp saved at
    // sceMpegAddCallback; cbdata.type on the guest stack.
    void callCallback(Decoder &d, uint32_t mp, uint32_t type, uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const Callback &cb = d.callbacks[type];
        if (cb.func == 0u)
            return;
        const uint32_t ra = GPR_U32(ctx, 31), pc = ctx->pc, sp = GPR_U32(ctx, 29), gp = GPR_U32(ctx, 28);
        const uint32_t cbdata = sp - 0x40u;
        write32(rdram, cbdata, type);
        SET_GPR_U32(ctx, 29, cbdata);
        SET_GPR_U32(ctx, 4, mp);
        SET_GPR_U32(ctx, 5, cbdata);
        SET_GPR_U32(ctx, 6, cb.data);
        SET_GPR_U32(ctx, 28, cb.gp);
        runGuest(cb.func, rdram, ctx, runtime);
        SET_GPR_U32(ctx, 28, gp);
        SET_GPR_U32(ctx, 29, sp);
        SET_GPR_U32(ctx, 31, ra);
        ctx->pc = pc;
    }

    // One chunk of the vibuf ring into the decoder; false when nothing is queued.
    bool pullChunk(Decoder &d, uint8_t *rdram)
    {
        uint8_t chunk[kBlockBytes];
        const uint32_t n = feedRead(rdram, chunk, kBlockBytes);
        if (n == 0u)
            return false;
        d.feed(chunk, static_cast<int>(n));
        return true;
    }

    // Y, Cb, Cr of one macroblock as the IPU's RAW8 output: Y[16][16], Cb[8][8], Cr[8][8]. Rows and columns past
    // the picture come from the decoder's macroblock-aligned buffer (it decodes whole macroblocks, as the IPU).
    void rawMacroblock(const AVFrame *f, uint32_t mbx, uint32_t mby, uint8_t raw8[384])
    {
        const int alignedW = (f->width + 15) & ~15, alignedH = (f->height + 15) & ~15;
        for (int y = 0; y < 16; ++y)
        {
            const int row = std::min(static_cast<int>(mby) * 16 + y, alignedH - 1);
            const uint8_t *src = f->data[0] + static_cast<ptrdiff_t>(row) * f->linesize[0];
            for (int x = 0; x < 16; ++x)
                raw8[y * 16 + x] = src[std::min(static_cast<int>(mbx) * 16 + x, alignedW - 1)];
        }
        for (int p = 1; p <= 2; ++p)
            for (int y = 0; y < 8; ++y)
            {
                const int row = std::min(static_cast<int>(mby) * 8 + y, alignedH / 2 - 1);
                const uint8_t *src = f->data[p] + static_cast<ptrdiff_t>(row) * f->linesize[p];
                for (int x = 0; x < 8; ++x)
                    raw8[256 + (p - 1) * 64 + y * 8 + x] = src[std::min(static_cast<int>(mbx) * 8 + x, alignedW / 2 - 1)];
            }
    }

    int clampInt(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }

    // IPU CSC, RGB32, thresholds 0 (EE User's Manual 8.6.1; same arithmetic as Ps2Ipu::cscMacroblock).
    void cscMacroblock(const uint8_t raw8[384], uint8_t *out)
    {
        for (int y = 0; y < 16; ++y)
            for (int x = 0; x < 16; ++x)
            {
                const int yy = raw8[y * 16 + x];
                const int cb1 = raw8[256 + (y >> 1) * 8 + (x >> 1)] - 128;
                const int cr1 = raw8[320 + (y >> 1) * 8 + (x >> 1)] - 128;
                const int cr4 = (0x0CC * cr1) & ~0x3F;
                const int cr5 = (0x068 * cr1) & ~0x3F;
                const int cb4 = (0x032 * cb1) & ~0x3F;
                const int cb5 = (0x102 * cb1) & ~0x3F;
                const int y3 = (0x095 * (yy - 16)) & ~0x3F;
                uint8_t *px = out + (y * 16 + x) * 4;
                px[0] = static_cast<uint8_t>(clampInt((y3 + cr4 + 64) >> 7, 0, 255));
                px[1] = static_cast<uint8_t>(clampInt((y3 - cb4 - cr5 + 64) >> 7, 0, 255));
                px[2] = static_cast<uint8_t>(clampInt((y3 + cb5 + 64) >> 7, 0, 255));
                px[3] = 0x80;
            }
    }

    void writePicture(const AVFrame *f, uint8_t *rdram, uint32_t out, uint32_t mbcount, bool rgb)
    {
        if (!f || !rdram || f->width <= 0 || f->height <= 0 || mbcount == 0u)
            return;
        // libmpeg's order: macroblock columns, top to bottom, left to right.
        const uint32_t mbh = static_cast<uint32_t>((f->height + 15) / 16);
        if (mbh == 0u)
            return;
        const uint32_t mbSize = rgb ? 1024u : 384u;
        uint32_t phys = out & 0x0FFFFFFFu & PS2_RAM_MASK;
        if (static_cast<uint64_t>(phys) + static_cast<uint64_t>(mbcount) * static_cast<uint64_t>(mbSize) >
            static_cast<uint64_t>(PS2_RAM_SIZE))
            return;
        uint8_t raw8[384];
        for (uint32_t i = 0; i < mbcount; ++i, phys += mbSize)
        {
            rawMacroblock(f, i / mbh, i % mbh, raw8);
            if (rgb)
                cscMacroblock(raw8, rdram + phys);
            else
                std::memcpy(rdram + phys, raw8, sizeof(raw8));
        }
    }

    void hleInit(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        (void)rdram;
        (void)runtime;
        std::fprintf(stderr, "[movie:hle] sceMpegInit\n");
        finish(ctx, 1u);
    }

    void hleCreate(uint8_t *rdram, R5900Context *ctx, PS2Runtime *)
    {
        const uint32_t mp = GPR_U32(ctx, 4) & 0x0FFFFFFFu;
        auto d = std::make_unique<Decoder>();
        if (!d->open())
        {
            std::fprintf(stderr, "[movie:hle] sceMpegCreate: no host MPEG-2 decoder\n");
            finish(ctx, 0u);
            return;
        }
        for (uint32_t off = 0u; off < 0x40u; off += 4u)
            write32(rdram, mp + off, 0u);
        write32(rdram, mp + 0x40u, GPR_U32(ctx, 5)); // mp->sys: the work area, unused here
        s_decoders[mp] = std::move(d);
        std::fprintf(stderr, "[movie:hle] sceMpegCreate mp 0x%x work 0x%x size 0x%x\n", mp, GPR_U32(ctx, 5),
                     GPR_U32(ctx, 6));
        finish(ctx, 1u);
    }

    void hleAddCallback(uint8_t *, R5900Context *ctx, PS2Runtime *)
    {
        Decoder *d = decoderOf(GPR_U32(ctx, 4));
        const uint32_t type = GPR_U32(ctx, 5);
        if (!d || type >= kCallbackTypes)
        {
            finish(ctx, 0u);
            return;
        }
        const uint32_t previous = d->callbacks[type].func;
        d->callbacks[type] = {GPR_U32(ctx, 6), GPR_U32(ctx, 7), GPR_U32(ctx, 28)};
        finish(ctx, previous);
    }

    void hleSetEnd(uint8_t *, R5900Context *ctx, PS2Runtime *)
    {
        if (Decoder *d = decoderOf(GPR_U32(ctx, 4)))
            d->ended = true;
        ctx->pc = GPR_U32(ctx, 31);
    }

    void hleReset(uint8_t *rdram, R5900Context *ctx, PS2Runtime *)
    {
        const uint32_t mp = GPR_U32(ctx, 4) & 0x0FFFFFFFu;
        if (Decoder *d = decoderOf(mp))
        {
            d->report("reset");
            d->restart();
        }
        write32(rdram, mp + 8u, 0u);
        finish(ctx, 1u);
    }

    void hleDelete(uint8_t *, R5900Context *ctx, PS2Runtime *)
    {
        const uint32_t mp = GPR_U32(ctx, 4) & 0x0FFFFFFFu;
        if (Decoder *d = decoderOf(mp))
        {
            d->report("delete");
            s_decoders.erase(mp);
        }
        finish(ctx, 1u);
    }

    void hlePicture(bool rgb, uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        const uint32_t mp = GPR_U32(ctx, 4) & 0x0FFFFFFFu, out = GPR_U32(ctx, 5), mbcount = GPR_U32(ctx, 6);
        const uint32_t ra = GPR_U32(ctx, 31);
        Decoder *d = decoderOf(mp);
        if (!d)
        {
            finish(ctx, 0xFFFFFFFFu);
            return;
        }
        const auto begin = Clock::now();
        uint32_t idleNoData = 0u;
        // libmpeg: decode until a picture is out; with the ring empty call NoData (0x110188 loop) until data
        // comes or the end flag is set.
        while (d->ready.empty() && !runtime->isStopRequested())
        {
            if (pullChunk(*d, rdram))
            {
                idleNoData = 0u;
                continue;
            }
            if (d->seqEnd)
            {
                d->flush();
                continue;
            }
            if (d->ended)
                break;
            ++d->noDataCalls;
            callCallback(*d, mp, kCallbackNoData, rdram, ctx, runtime);
            if (++idleNoData == 100000u)
                std::fprintf(stderr, "[movie:hle] picture %u: 100000 NoData calls without data\n", d->pictures + 1u);
        }
        if (d->ready.empty() && d->ended)
        {
            // All data given and decoded: what the decoder still holds, else the end (libmpeg returns -1).
            d->flush();
        }
        if (d->ready.empty())
        {
            if (d->pictures != 0u)
                d->report("end");
            SET_GPR_U32(ctx, 2, 0xFFFFFFFFu);
            ctx->pc = ra;
            return;
        }
        AVFrame *f = d->ready.front();
        d->ready.pop_front();
        const uint32_t mbw = static_cast<uint32_t>((f->width + 15) / 16), mbh = static_cast<uint32_t>((f->height + 15) / 16);
        if (f->format != AV_PIX_FMT_YUV420P || mbcount > mbw * mbh)
        {
            static uint32_t warned = 0u;
            if (warned++ < 4u)
                std::fprintf(stderr, "[movie:hle] picture %ux%u format %d, game asks %u MB: not written\n", f->width,
                             f->height, f->format, mbcount);
        }
        else
            writePicture(f, rdram, out, mbcount, rgb);
        write32(rdram, mp + 0u, static_cast<uint32_t>(f->width));
        write32(rdram, mp + 4u, static_cast<uint32_t>(f->height));
        write32(rdram, mp + 8u, d->outputCount++);
        const long long us = std::chrono::duration_cast<std::chrono::microseconds>(Clock::now() - begin).count();
        ++d->pictures;
        d->sumUs += us;
        d->maxUs = std::max(d->maxUs, us);
        if (d->pictures <= 3u)
            std::fprintf(stderr, "[movie:hle] picture %u: %dx%d %s, %u MB, frameCount %u, %lld us\n", d->pictures,
                         f->width, f->height, rgb ? "RGB32" : "RAW8", mbcount, d->outputCount - 1u, us);
        else if (d->pictures % 300u == 0u)
            d->report("300 more");
        dumpPicture("hle", rdram, d->outputCount - 1u, out, mbcount, rgb, static_cast<uint32_t>(f->width), static_cast<uint32_t>(f->height), us);
        av_frame_free(&f);
        SET_GPR_U32(ctx, 2, 1u);
        ctx->pc = ra;
    }

    void hleGetPicture(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) { hlePicture(true, rdram, ctx, runtime); }
    void hleGetPictureRaw8(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) { hlePicture(false, rdram, ctx, runtime); }

    void movieStateIo(ps2x::StateIo &s)
    {
        uint32_t version = 1u;
        s.io(version);
        if (s.failed() || version != 1u)
        {
            s.fail();
            return;
        }
        {
            std::lock_guard<std::mutex> lock(s_feedMutex);
            s.io(s_feed.vibuf);
            s.io(s_feed.block);
            s.io(s_feed.offset);
            s.io(s_feed.queued);
            s.io(s_feed.consumed);
            s.io(s_feed.running);
        }
        uint32_t count = s.saving() ? static_cast<uint32_t>(s_decoders.size()) : 0u;
        s.io(count);
        if (s.failed())
            return;
        if (s.saving())
        {
            for (auto &[mp, d] : s_decoders)
            {
                uint32_t key = mp;
                s.io(key);
                for (uint32_t i = 0u; i < kCallbackTypes; ++i)
                {
                    s.io(d->callbacks[i].func);
                    s.io(d->callbacks[i].data);
                    s.io(d->callbacks[i].gp);
                }
                s.io(d->ended);
                s.io(d->window);
                s.io(d->seqEnd);
                s.io(d->outputCount);
            }
        }
        else if (s.loading())
        {
            constexpr uint32_t kMaxMovieDecoders = 16u;
            if (count > kMaxMovieDecoders)
            {
                s.fail();
                return;
            }
            s_decoders.clear();
            for (uint32_t idx = 0u; idx < count && !s.failed(); ++idx)
            {
                uint32_t mp = 0u;
                s.io(mp);
                auto d = std::make_unique<Decoder>();
                for (uint32_t i = 0u; i < kCallbackTypes; ++i)
                {
                    s.io(d->callbacks[i].func);
                    s.io(d->callbacks[i].data);
                    s.io(d->callbacks[i].gp);
                }
                s.io(d->ended);
                s.io(d->window);
                s.io(d->seqEnd);
                s.io(d->outputCount);
                if (s.failed())
                    break;
                if (d->open())
                    s_decoders[mp] = std::move(d);
            }
        }
    }
#endif

    void apply(PS2Runtime &runtime)
    {
        const char *value = std::getenv("PS2X_MOVIE_HLE");
        const bool hle = PS2X_HAS_FFMPEG && !(value && value[0] == '0');
        if (!hle)
        {
            std::fprintf(stderr, "[sfexa] movies: libmpeg on the IPU (PS2X_MOVIE_HLE=0)\n");
            return;
        }
#if PS2X_HAS_FFMPEG
        runtime.memory().setIpuHostDecoder(true);
        registerVibufNatives(runtime);
        runtime.registerFunction(kMpegInit, hleInit);
        runtime.registerFunction(kMpegCreate, hleCreate);
        runtime.registerFunction(kMpegAddCallback, hleAddCallback);
        runtime.registerFunction(kMpegGetPicture, hleGetPicture);
        runtime.registerFunction(kMpegGetPictureRaw8, hleGetPictureRaw8);
        runtime.registerFunction(kMpegSetEnd, hleSetEnd);
        runtime.registerFunction(kMpegReset, hleReset);
        runtime.registerFunction(kMpegDelete, hleDelete);
        runtime.addStateSection("sfexa-movie-hle", &movieStateIo);
        std::fprintf(stderr, "[sfexa] movies: host MPEG decoder (FFmpeg) fed from CRI's ring, no IPU / DMA%s\n",
                     s_dumpDir.empty() ? "" : ", pictures dumped");
#endif
    }
}
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA host movie decoder", sfexa_region::kElfName, 0x100008u, 0u, &SfexaMovieHle::apply)
