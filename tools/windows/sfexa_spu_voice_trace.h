// GPT6: opt-in evidence only. No voice registers, sound RAM or mixer state modified.
#pragma once
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstdint>
#include <set>
#include <utility>
#include <vector>

// GPT6: capture the actual SNDF reply, rather than inferring allocation failure
// from an EE wrapper. Called after the reply has been copied to EE memory.
template<class Host, class Request>
inline void sfexaTraceSoundRpcReply(Host& host, const Request& request)
{
    const char* prefix = std::getenv("PS2X_SPU_VOICE_TRACE");
    if (!prefix || !*prefix || request.sid != 0x534e4446u ||
        !request.receive.address || request.receive.size < 4u) return;
    static FILE* log = nullptr;
    static bool attempted = false;
    if (!attempted) {
        attempted = true;
        char path[2048]; std::snprintf(path, sizeof(path), "%s_rpc_reply.tsv", prefix);
        log = std::fopen(path, "wb");
        if (log) std::fprintf(log, "epoch_ms\tfunction\tresult_hex\n");
    }
    uint32_t value = 0;
    if (!log || std::ftell(log) >= 8L*1024L*1024L ||
        !host.readGuest(request.receive.address, &value, sizeof(value))) return;
    const auto now = std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::system_clock::now().time_since_epoch()).count();
    std::fprintf(log, "%lld\t%08x\t%08x\n", static_cast<long long>(now), request.function, value);
    std::fflush(log);
}

template<class Host, class Request>
inline void sfexaTraceSoundRpc(Host& host, const Request& request)
{
    static const char* prefix = std::getenv("PS2X_SPU_VOICE_TRACE");
    if (!prefix || !*prefix || (request.sid != 0x534e4446u && request.sid != 0x53465356u)) return;
    static FILE* log = nullptr;
    static bool attempted = false;
    static uint64_t events = 0;
    if (!attempted) {
        attempted = true;
        char path[2048]; std::snprintf(path, sizeof(path), "%s_rpc.tsv", prefix);
        log = std::fopen(path, "wb");
        if (log) std::fprintf(log, "epoch_ms\tsid\tfunction\tbytes\tpayload_hex\n");
    }
    if (!log || events++ >= 250000 || std::ftell(log) >= 64L*1024L*1024L) return;
    std::vector<uint8_t> payload(request.send.size < 4096u ? request.send.size : 4096u);
    if (!payload.empty() && !host.readGuest(request.send.address, payload.data(), payload.size())) payload.clear();
    const auto now = std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::system_clock::now().time_since_epoch()).count();
    std::fprintf(log, "%lld\t%08x\t%08x\t%u\t", static_cast<long long>(now), request.sid, request.function, request.send.size);
    for (uint8_t b : payload) std::fprintf(log, "%02x", static_cast<unsigned>(b));
    std::fprintf(log, "\n"); std::fflush(log);
}

template<class Voice>
inline void sfexaTraceSpuVoice(const char* event, int core, int index,
                              const Voice& voice, const uint16_t* ram, uint32_t words)
{
    static const char* prefix = std::getenv("PS2X_SPU_VOICE_TRACE");
    if (!prefix || !*prefix) return;
    static FILE* log = nullptr;
    static bool attempted = false;
    static uint64_t events = 0;
    static std::set<std::pair<uint32_t, uint64_t>> saved;
    if (!attempted) {
        attempted = true;
        char path[2048];
        std::snprintf(path, sizeof(path), "%s.tsv", prefix);
        log = std::fopen(path, "wb");
        if (log) std::fprintf(log, "epoch_ms\tevent\tcore\tvoice\tssa_word\tpitch\tphase_before\tenv_before\tvol_l\tvol_r\tlsa_word\tadpcm_bytes\thash\n");
    }
    if (!log || events >= 250000) return;
    ++events;
    // Copy a bounded contiguous ADPCM sample, ending at the first end flag.
    // Hash content as well as address: banks can reuse a sound RAM slot.
    uint64_t hash = 14695981039346656037ull;
    std::vector<uint8_t> bytes;
    if (event[2] == 'n') { // "kon"; key-off has no new sample.
        for (uint32_t n = 0; n < 4096; ++n) {
            const uint32_t base = ((voice.ssa & ~7u) + n * 8u) % words;
            for (uint32_t w = 0; w < 8; ++w) {
                const uint16_t value = ram[(base + w) % words];
                for (unsigned shift : {0u, 8u}) {
                    const uint8_t b = static_cast<uint8_t>(value >> shift);
                    bytes.push_back(b); hash = (hash ^ b) * 1099511628211ull;
                }
            }
            if ((ram[base] >> 8u) & 1u) break;
        }
        if (saved.size() < 512 && saved.emplace(voice.ssa, hash).second) {
            char path[2048];
            std::snprintf(path, sizeof(path), "%s_%05x_%016llx.adpcm", prefix,
                          voice.ssa, static_cast<unsigned long long>(hash));
            if (FILE* sample = std::fopen(path, "wb")) {
                std::fwrite(bytes.data(), 1, bytes.size(), sample); std::fclose(sample);
            }
        }
    }
    const auto now = std::chrono::duration_cast<std::chrono::milliseconds>(
        std::chrono::system_clock::now().time_since_epoch()).count();
    std::fprintf(log, "%lld\t%s\t%d\t%d\t%05x\t%04x\t%d\t%d\t%d\t%d\t%05x\t%zu\t%016llx\n",
                 static_cast<long long>(now), event, core, index, voice.ssa, voice.pitch,
                 static_cast<int>(voice.phase), voice.envLevel, voice.volL.current,
                 voice.volR.current, voice.lsax, bytes.size(), static_cast<unsigned long long>(hash));
    std::fflush(log);
}
