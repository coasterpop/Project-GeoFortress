// Native draw list: the engine's own frame command list, read at the engine level (SLUS_215.67).
//
// The packet library (0x12E000..0x131000) builds one DMA list per frame and buffer from these appenders:
//   0x12F330 (sub, address, qwc)  reference to a chunk of VIF commands (built in the staging buffer or
//                                 prebuilt: PXVB parts, register blocks); tag word 2 = pending VIF command
//   0x12F370 (sub, address, qwc)  reference to GIF data sent by DIRECT
//   0x12F4F0 (context, packet)    reference to a VU1 program packet (MPG blocks; tag word 2 = FLUSH)
//   0x12F2D0 (sub, address)       CALL of a prebuilt chain (texture uploads: CNT / REF tags with DIRECT)
// and kicks it with 0x12F110 (context, flags; bit 0 set = no kick). sub = context + 0x20 + buffer * 0x40.
// The draw list is these entries in order. Each batch (MSCAL / MSCNT with the bound program) becomes a draw
// of a program from the generated table (tools/vu1recomp/vu1_to_hlsl.py -> sfexa_native_vu1_gen.h).
//
// PS2X_NATIVE_DRAW=1: the list is drawn on the host. At the kick every batch goes through the generated host
// vertex functions (kVertexFns), back faces are culled the way the programs set ADC, primitives that leave
// the GS range or cross the near plane are clipped here (the programs' clipper), and the result is a run of
// GS register writes (GSRasterBackend::WriteRegistersRaw). The engine's kick runs with flags | 1: no DMAC
// channel 1, no VIF1, no VU1. Still on the GIF front end (temporary): DIRECT data (2D, texture uploads) and
// the CALL texture chains go to ProcessGIF(PATH2).
//
// PS2X_NATIVE_VERIFY=1 (debug, legacy chain still running): every batch is also evaluated on the CPU with the
// generated group functions and compared with the packets VU1 really kicks (VU1Interpreter::s_kickObserver),
// byte for byte except the ADC bit and the unused STQ word. The host vertex functions are checked against
// the group rows, and the ADC rule against the ADC bits VU1 sets. "[native:verify]" every 10 s.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "game_overrides.h"
#include "runtime/ps2_vu1.h"
#include "runtime/gs/gs_backend.h"
#include "sfexa_native_vu1_gen.h"
#include "sfexa_native_survey.h"
#include "sfexa_engine_builder.h"
#include "sfexa_dialog_tail.h"
#include "sfexa_screen_producers.h"
#include "sfexa_region.h"
#include "sfexa_pt_scene.h"

extern bool g_sfexaEngineOutput; // ps2_runtime.cpp
#include "sfexa_engine_hooks.h"
#include "sfexa_native_pxvb.h"

namespace sfexa_engine_hooks
{
    void trampStateIo(ps2x::StateIo &s);
}
namespace SfexaBootHw
{
    void resetOnStateLoad();
}

#include <algorithm>
#include <array>
#include <atomic>
#include <bit>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <deque>
#include <initializer_list>
#include <memory>
#include <mutex>
#include <span>
#include <string>
#include <map>
#include <unordered_map>
#include <unordered_set>
#include <thread>
#include <vector>

// EE thread us in the engine frame build (0x12F110 kick) and, inside it, handing the frame to the renderer
// (waits while two frames are queued). Read by sfexa_60fps.cpp's [60fps:cross].
std::atomic<uint64_t> g_sfexaEngineBuildUs{0u}, g_sfexaEngineSubmitUs{0u};

namespace SfexaNativeList
{
namespace Gen = SfexaNative::Vu1Gen;
using Clock = std::chrono::steady_clock;
using Row = std::array<uint32_t, 4>;

constexpr uint32_t kVifRef = 0x12F330u, kDirectRef = 0x12F370u, kProgramRef = 0x12F4F0u, kKick = 0x12F110u,
                   kCallRef = 0x12F2D0u;
constexpr int kHooks = 5;
constexpr uint32_t kHookAddress[kHooks] = {kVifRef, kDirectRef, kProgramRef, kKick, kCallRef};

enum class Mode : uint8_t { Off, Verify, Draw };
Mode s_mode = Mode::Off;

enum class Kind : uint8_t { Vif, Direct, Program, Call, Consts, Setup, Part, Batch, Texture, Target, State, Sprite, Rows, Upload };
struct Entry
{
    Kind kind;
    uint32_t address, qwc, pending;
    std::vector<uint8_t> bytes; // VIF chunk as it was when appended (diagnostic: data changed before the kick)
    uint8_t phase = 0u;         // sfexa_engine_hooks::RenderPhase when capture active (0 when OFF)
};
// PS2X_NATIVE_VERIFY=snap: VIF chunks are read as they were when appended, else at the kick.
bool s_useSnapshot = false;
// PS2X_NATIVE_VERIFY_DUMP=<file>: frame 600 of the run -> <file>: its list (entries with the bytes they point
// at) followed by the next 4096 VU1 kicks. Record layout: u32 tag ('LIST' / 'KICK'), u32 address, u32 qwc | kind << 24,
// u32 pending VIF word, u32 size, bytes. Read by tools/vu1recomp/native_list_dump.py.
std::FILE *s_dumpFile = nullptr;
std::string s_dumpPath;
int s_dumpKicksLeft = 0;
void dumpRecord(uint32_t tag, uint32_t a, uint32_t b, uint32_t c, const uint8_t *data, uint32_t size)
{
    const uint32_t head[5] = {tag, a, b, c, size};
    std::fwrite(head, sizeof(head), 1, s_dumpFile);
    if (size)
        std::fwrite(data, size, 1, s_dumpFile);
}

// ---------------------------------------------------------------- record (EE thread)
inline uint32_t load32(const uint8_t *rdram, uint32_t address);
std::unordered_map<uint32_t, std::vector<Entry>> s_lists; // sub -> entries since its last kick
// sub -> address of the DMA tag of its first entry. Every list opens with a CALL of its own body (the tags after
// that CALL): the body is the recorded entries, so that CALL is not walked (it would run the body twice, and
// past the body into tags of older frames, since the body ends only at the kick).
std::unordered_map<uint32_t, uint32_t> s_listStart;
std::unordered_map<uint32_t, uint32_t> s_bodyHighEnd; // high-water tagCur before any engine-mode wrap
void noteTag(uint8_t *rdram, uint32_t sub)
{
    if (s_lists[sub].empty())
        s_listStart[sub] = load32(rdram, sub + 4u);
}
uint32_t s_bodyBegin = 0, s_bodyEnd = 0; // tag range of the list being translated
PS2Runtime::RecompiledFunction s_original[kHooks] = {};

// ---------------------------------------------------------------- statistics
struct Stats
{
    uint64_t frames = 0, unkicked = 0, entries = 0, programs = 0, unknownPrograms = 0, batches = 0, setups = 0;
    uint64_t vifErrors = 0, outsideRam = 0, noVariant = 0, expectedPackets = 0, changedBeforeKick = 0;
    // VU1 thread
    uint64_t kicked = 0, matched = 0, mismatched = 0, clipped = 0, unexpected = 0;
    // culled: VU1 sent a subset of the expected vertices; skipped: expected packets dropped by a setup resync
    uint64_t culled = 0, skipped = 0, resyncs = 0, near = 0;
    // host vertex functions against the group rows (verify)
    uint64_t vuOutChecked = 0, vuOutNear = 0, vuOutDiff = 0;
    // draw
    uint64_t calls = 0, bodyCalls = 0, chainTags = 0, gifBytes = 0, regWrites = 0, items = 0, vertices = 0, culledTris = 0;
    uint64_t slowBatches = 0, clippedTris = 0, clipOutTris = 0, droppedPrims = 0, nonPacked = 0, badTag = 0;
};
Stats s_stats;
Clock::time_point s_reportAt;
// EE-thread cost of the native frame (translate + submit), per report window; max of one frame.
double s_frameUs = 0.0, s_frameMaxUs = 0.0;
uint64_t s_frameCount = 0;
uint32_t s_unknownProgram = 0, s_badVif = 0;
// Distinct unknown program packets with use counts (EE thread writes, report reads; diagnostic only).
std::array<std::pair<uint32_t, uint64_t>, 64> s_unknownSeen{};

// ---------------------------------------------------------------- expected packets (EE -> VU1 thread)
struct Expected
{
    uint32_t address;            // VU1 data byte address of the kick
    uint32_t program;            // for the report
    std::vector<uint32_t> words; // packet as 32-bit words
    std::vector<uint32_t> mask;  // per word: bits compared
    uint32_t batch;              // batch number (packets of one batch share it)
    bool setup = false;          // the program's setup kick (resync anchor)
    // ADC check: per kick vertex the word holding its ADC bit and the back-face verdict of each rule
    // hypothesis (bit h set: hypothesis h says back face)
    std::vector<std::pair<uint32_t, uint8_t>> adc;
};
std::mutex s_queueMutex;
std::deque<Expected> s_queue;
uint32_t s_batchSerial = 0;
// Per program (under s_queueMutex): matched, mismatched, mismatched with a different packet length.
// [3]: mismatch dumps printed for the program (at most 3 each). [4]: near (within kNearSteps, exact or culled).
std::unordered_map<uint32_t, std::array<uint64_t, 5>> s_perProgram;
// Per ADC program (under s_queueMutex): kick vertices compared, then agreements of hypotheses 0..3, then
// VU1 back faces.
std::unordered_map<uint32_t, std::array<uint64_t, 6>> s_adcStats;

// ---------------------------------------------------------------- VU1 data as the list leaves it
struct VuShadow
{
    uint32_t vu[1024][4]{};
    uint32_t cl = 4, wl = 4, mask = 0, mode = 0;
    Row row{}, col{};
    uint32_t base = 0, offset = 0, tops = 0, top = 0, dbf = 0, itop = 0;
    uint32_t program = 0;
    const Gen::Program *bound = nullptr;
};
VuShadow s_vu;
Row s_liveRow{}; // last VIF1 ROW seen at a list kick (verify)

const Gen::Program *findProgram(uint32_t packet)
{
    static std::unordered_map<uint32_t, const Gen::Program *> map = []
    {
        std::unordered_map<uint32_t, const Gen::Program *> m;
        for (const auto &p : Gen::kPrograms)
            m[sfexa_region::addr(p.packet)] = &p;
        return m;
    }();
    const auto it = map.find(packet);
    return it == map.end() ? nullptr : it->second;
}

inline uint32_t load32(const uint8_t *rdram, uint32_t address)
{
    uint32_t v;
    std::memcpy(&v, rdram + (address & PS2_RAM_MASK & ~3u), 4);
    return v;
}
inline uint64_t load64(const uint8_t *rdram, uint32_t address)
{
    uint64_t v;
    std::memcpy(&v, rdram + (address & PS2_RAM_MASK & ~7u), 8);
    return v;
}

inline float asFloat(uint32_t v) { return std::bit_cast<float>(v); }
inline uint32_t asBits(float v) { return std::bit_cast<uint32_t>(v); }
// VU FTOI4 (as the generated group functions do it)
inline uint32_t ftoi4(float x)
{
    if (!(x == x))
        return 0;
    return uint32_t(int32_t(std::clamp(x * 16.0f, -2147483648.0f, 2147483520.0f)));
}

// One A+D or other GIF packet in VU memory from row `row` up to EOP: words of all its qwords (PACKED only).
bool vuPacket(uint32_t row, std::vector<uint32_t> &words)
{
    for (int guard = 0; guard < 64; ++guard)
    {
        const uint32_t *tag = s_vu.vu[row & 0x3FFu];
        const uint32_t nloop = tag[0] & 0x7FFFu, flg = (tag[1] >> 26) & 3u;
        uint32_t nreg = tag[1] >> 28;
        if (!nreg)
            nreg = 16;
        if (flg != 0)
            return false;
        const uint32_t qwords = 1 + nloop * nreg;
        for (uint32_t i = 0; i < qwords; ++i)
            words.insert(words.end(), s_vu.vu[(row + i) & 0x3FFu], s_vu.vu[(row + i) & 0x3FFu] + 4);
        row += qwords;
        if (tag[0] & 0x8000u)
            return true;
    }
    return false;
}

// ---------------------------------------------------------------- GS vertices of a batch, culling rule
struct Vtx
{
    Gen::VuOut o;
    uint8_t stDesc = 0, rgbaDesc = 0, xyzDesc = 0;
    bool hasStq = false; // a group of three rows (STQ, RGBAQ, XYZ)
};
std::vector<Vtx> s_verts;
std::vector<uint8_t> s_back;

// Back faces as the ADC programs mark them (0x3A4CA0: ADC when cross.z of the last three screen positions
// times the cull row 0x1FA.z, negated once per vertex, is positive). back[i]: kick vertex i is culled.
// Hypothesis bits: 1 = sign +c instead of -c on vertex 2; 2 = no strip parity. The draw path uses 0.
void cullFlags(const Vtx *v, uint32_t n, uint32_t type, float c, int hypothesis, uint8_t *back)
{
    std::fill(back, back + n, uint8_t(0));
    if (c == 0.0f || !(c == c) || (type != 3 && type != 4 && type != 5))
        return;
    for (uint32_t i = 2; i < n; ++i)
    {
        if (type == 3 && i % 3 != 2)
            continue;
        const uint32_t a = type == 5 ? 0 : i - 2;
        const float *p0 = v[a].o.screen, *p1 = v[i - 1].o.screen, *p2 = v[i].o.screen;
        const float cross = (p1[0] - p0[0]) * (p2[1] - p0[1]) - (p2[0] - p0[0]) * (p1[1] - p0[1]);
        float sign = (hypothesis & 1) ? c : -c;
        if (type == 4 && !(hypothesis & 2) && (i & 1))
            sign = -sign;
        back[i] = cross * sign > 0.0f;
    }
}

// Rows of the group functions as the host vertex functions give them (verify): 0 equal, 1 near (the two
// functions order the float operations differently: a few ulp, a few FTOI4 steps), 2 different.
int vuOutRowsCompare(const Vtx &v, const uint32_t (*rows)[4], uint32_t xyzRow)
{
    int worst = 0;
    auto word = [&](uint32_t a, uint32_t b)
    {
        if (a == b)
            return;
        const int64_t d = int64_t(a) - int64_t(b);
        worst = std::max(worst, ((a ^ b) & 0x80000000u) == 0 && d <= 32 && d >= -32 ? 1 : 2);
    };
    if (v.hasStq)
    {
        for (int c = 0; c < 3; ++c)
            word(rows[0][c], asBits(v.o.stq[c]));
        if (v.o.hasColor)
            for (int c = 0; c < 4; ++c)
                word(rows[1][c] & 0xFFu, v.o.rgba[c]);
    }
    const uint32_t *x = rows[xyzRow];
    for (int c = 0; c < 3; ++c)
        word(x[c], ftoi4(v.o.screen[c]));
    word(x[3] & ~0x8000u, ftoi4(v.o.screen[3]));
    return worst;
}

// The GS vertices of one prim segment of a batch, in the order the program kicks them, with the registers
// the tag gives their rows. Returns the group count.
uint32_t segmentVertices(const Gen::Segment &sg, const uint32_t (*vu)[4], const uint32_t (*hdr)[4], uint32_t base,
                         uint32_t count, const uint32_t *tag, bool check)
{
    s_verts.clear();
    const uint32_t groups = sg.order == Gen::Order::Each ? count * sg.outputs : (count ? 2 * (count - 1) : 0);
    uint32_t tagNreg = tag[1] >> 28;
    if (!tagNreg)
        tagNreg = 16;
    const uint64_t regs = tag[2] | uint64_t(tag[3]) << 32;
    for (uint32_t g = 0; g < groups; ++g)
    {
        uint32_t v, kk;
        if (sg.order == Gen::Order::Each)
            v = g / sg.outputs, kk = g % sg.outputs;
        else
            v = (g & 1) ? g / 2 : g / 2 + 1, kk = 0;
        const uint32_t (*row)[4] = &vu[(base + 2 + v * sg.stride) & 0x3FFu];
        uint32_t rows[8][4];
        if (check)
            sg.group[kk][v ? 1 : 0](row, hdr, vu, rows);
        auto desc = [&](uint32_t r) { return uint8_t((regs >> (4 * ((g * sg.nreg + r) % tagNreg))) & 0xFu); };
        for (uint32_t j = 0; j < sg.gsVertices; ++j)
        {
            Vtx &x = s_verts.emplace_back();
            const Gen::Fn &fn = sg.fn[kk][j];
            Gen::kVertexFns[v ? fn.other : fn.first](row, hdr, vu, x.o);
            uint32_t xyzRow;
            if (sg.nreg == 3)
            {
                x.hasStq = true;
                x.stDesc = desc(0);
                x.rgbaDesc = desc(1);
                xyzRow = 2;
            }
            else
                xyzRow = j;
            x.xyzDesc = desc(xyzRow);
            if (check)
            {
                ++s_stats.vuOutChecked;
                const int cmp = vuOutRowsCompare(x, rows, xyzRow);
                s_stats.vuOutNear += cmp == 1;
                if (cmp == 2 && ++s_stats.vuOutDiff <= 3)
                    std::fprintf(stderr,
                                 "[native:verify] host vertex function differs: program %08x group %u vertex %u: "
                                 "stq %08x %08x %08x vs %08x %08x %08x rgba %02x %02x %02x %02x vs %02x %02x %02x %02x "
                                 "xyz %08x %08x %08x %08x vs %08x %08x %08x %08x\n",
                                 s_vu.program, g, j, rows[0][0], rows[0][1], rows[0][2], asBits(x.o.stq[0]),
                                 asBits(x.o.stq[1]), asBits(x.o.stq[2]), rows[1][0] & 0xFFu, rows[1][1] & 0xFFu,
                                 rows[1][2] & 0xFFu, rows[1][3] & 0xFFu, x.o.rgba[0], x.o.rgba[1], x.o.rgba[2],
                                 x.o.rgba[3], rows[xyzRow][0], rows[xyzRow][1], rows[xyzRow][2], rows[xyzRow][3],
                                 ftoi4(x.o.screen[0]), ftoi4(x.o.screen[1]), ftoi4(x.o.screen[2]),
                                 ftoi4(x.o.screen[3]));
            }
        }
    }
    return groups;
}

inline float cullRow() { return asFloat(s_vu.vu[0x1FA][2]); }

// ---------------------------------------------------------------- verify: expected packets
void expect(uint32_t address, std::vector<uint32_t> &&words, std::vector<uint32_t> &&mask, uint32_t batch,
            bool setup = false, std::vector<std::pair<uint32_t, uint8_t>> &&adc = {})
{
    ++s_stats.expectedPackets;
    std::lock_guard lock(s_queueMutex);
    s_queue.push_back({address, s_vu.program, std::move(words), std::move(mask), batch, setup, std::move(adc)});
}

void setupKickVerify()
{
    if (!s_vu.bound || !s_vu.bound->setupKick)
        return;
    std::vector<uint32_t> words;
    if (!vuPacket(s_vu.bound->setupKick, words))
        return;
    std::vector<uint32_t> mask(words.size(), ~0u);
    expect(s_vu.bound->setupKick * 16u, std::move(words), std::move(mask), s_batchSerial++, true);
}

// A batch of the bound program at VU row `base`: the packets it kicks, from the generated description.
void batchVerify(uint32_t base, const Gen::Program *p, const Gen::Variant *variant)
{
    const auto vu = s_vu.vu;
    const uint32_t serial = s_batchSerial++;
    const uint32_t (*hdr)[4] = &vu[base & 0x3FFu];
    const uint32_t count = hdr[0][0] & 0xFFFFu;
    for (uint32_t k = 0; k < variant->packetCount; ++k)
    {
        const Gen::Packet &pk = variant->packets[k];
        std::vector<uint32_t> words, mask;
        if (pk.stateRow)
        {
            if (!vuPacket(pk.stateRow, words))
                continue;
            mask.assign(words.size(), ~0u);
            expect(pk.stateRow * 16u, std::move(words), std::move(mask), serial);
            continue;
        }
        std::vector<std::pair<uint32_t, uint8_t>> adc;
        uint32_t out[16][4];
        for (uint32_t s = 0; s < pk.segmentCount; ++s)
        {
            const Gen::Segment &sg = pk.segments[s];
            sg.rows(vu, hdr, out);
            if (!sg.prim)
            {
                for (uint32_t r = 0; r < sg.rowCount; ++r)
                {
                    words.insert(words.end(), out[r], out[r] + 4);
                    mask.insert(mask.end(), 4, ~0u);
                }
                continue;
            }
            const uint32_t groups = sg.order == Gen::Order::Each ? count * sg.outputs : (count ? 2 * (count - 1) : 0);
            uint32_t tag[4] = {out[0][0], out[0][1], out[0][2], out[0][3]};
            if (sg.nloopPerGroup)
                tag[0] |= (groups * sg.nloopPerGroup) & 0x7FFFu;
            words.insert(words.end(), tag, tag + 4);
            mask.insert(mask.end(), 4, ~0u);
            const size_t firstWord = words.size();
            for (uint32_t g = 0; g < groups; ++g)
            {
                uint32_t v, kk;
                if (sg.order == Gen::Order::Each)
                    v = g / sg.outputs, kk = g % sg.outputs;
                else
                    v = (g & 1) ? g / 2 : g / 2 + 1, kk = 0;
                const uint32_t (*row)[4] = &vu[(base + 2 + v * sg.stride) & 0x3FFu];
                uint32_t rows[8][4];
                sg.group[kk][v ? 1 : 0](row, hdr, vu, rows);
                for (uint32_t r = 0; r < sg.nreg; ++r)
                {
                    words.insert(words.end(), rows[r], rows[r] + 4);
                    // STQ (REGS 0x412 row 0): the fourth word is unused; XYZF rows: ADC (bit 15 of word 3)
                    const bool stq = sg.nreg == 3 && r == 0;
                    const bool xyzf = sg.nreg != 3 || r == 2;
                    mask.insert(mask.end(), {~0u, ~0u, ~0u, stq ? 0u : xyzf ? ~0x8000u : ~0u});
                }
            }
            // host vertex functions and the ADC rule
            segmentVertices(sg, vu, hdr, base, count, tag, true);
            const bool pre = (tag[1] >> 14) & 1u;
            if (p->adc && pre && !s_verts.empty())
            {
                const uint32_t type = (tag[1] >> 15) & 7u, n = uint32_t(s_verts.size());
                uint8_t verdict[4096];
                const uint32_t m = std::min<uint32_t>(n, 4096);
                std::vector<uint8_t> bits(m, 0);
                for (int h = 0; h < 4; ++h)
                {
                    cullFlags(s_verts.data(), m, type, cullRow(), h, verdict);
                    for (uint32_t i = 0; i < m; ++i)
                        bits[i] |= uint8_t(verdict[i] << h);
                }
                // word of each vertex's XYZ row, word 3
                const uint32_t perGroup = sg.gsVertices;
                for (uint32_t i = 2; i < m; ++i)
                {
                    if (type == 3 && i % 3 != 2)
                        continue;
                    const uint32_t g = i / perGroup, j = i % perGroup;
                    const uint32_t xyzRow = sg.nreg == 3 ? 2 : j;
                    adc.push_back({uint32_t(firstWord + (size_t(g) * sg.nreg + xyzRow) * 4 + 3), bits[i]});
                }
            }
        }
        expect(((base + pk.offset) & 0x3FFu) * 16u, std::move(words), std::move(mask), serial, false, std::move(adc));
    }
}

// ---------------------------------------------------------------- draw: host register runs
struct DrawItem
{
    bool gif;             // PATH2 GIF bytes, else register writes
    uint32_t offset, count;
    GsPacketViewport viewport;
};
struct DrawFrame
{
    std::vector<GsRegisterWrite> regs;
    std::vector<uint8_t> gif;
    std::vector<DrawItem> items;
};
DrawFrame s_frame;
GsPacketViewport s_viewport;   // VU viewport rows of the current batch (side expansion provenance)
int s_viewportQword = -1;      // PS2X_GIF_VIEWPORT_QWORD, as VU1 snapshots it at XGKICK
uint64_t s_prim = 0;           // last PRIM this path wrote
float s_internalQ = 1.0f;      // Q of the last packed ST

inline bool sameViewport(const GsPacketViewport &a, const GsPacketViewport &b)
{
    return a.valid == b.valid && (!a.valid || a.xy == b.xy);
}

void snapshotViewport()
{
    s_viewport = {};
    if (s_viewportQword < 0 || s_viewportQword > 0x3FE)
        return;
    std::memcpy(s_viewport.xy.data(), s_vu.vu[s_viewportQword], 8);
    std::memcpy(s_viewport.xy.data() + 2, s_vu.vu[s_viewportQword + 1], 8);
    s_viewport.valid = true;
}

// PS2X_GS_BACKEND=engine: the lists become typed frames for the engine renderer (sfexa_engine_builder.h).
bool s_engine = false;
uint64_t s_engineChainPrograms = 0; // MSCAL / MSCNT inside CALL chains (engine mode: not drawn, counted)
std::atomic<uint64_t> s_path3Packets{0}, s_otherPathGif{0};
} // namespace SfexaNativeList
extern bool (*g_sfexaGifObserver)(int path, const uint8_t *data, uint32_t sizeBytes, uint32_t ramOffset);
namespace SfexaNativeList
{
SfexaEngine::Builder s_builder;

void reg(uint8_t addr, uint64_t value)
{
    DrawFrame &f = s_frame;
    if (f.items.empty() || f.items.back().gif || !sameViewport(f.items.back().viewport, s_viewport))
        f.items.push_back({false, uint32_t(f.regs.size()), 0, s_viewport});
    f.regs.push_back({addr, value});
    ++f.items.back().count;
    if (sfexa_survey::g_survey)
        sfexa_survey::reg(addr, value);
    if (addr == 0x00)
        s_prim = value;
}

// PATH2 stream check (diagnostic): the GIF tags of the stream this path sends, parsed as the GIF unit parses
// them across frames. A tag with reserved bits set means the stream lost its place (data read as a tag).
// s_gifSource: where the next chunk comes from (entry kind << 28 | address, or 0xC << 28 | chain tag address).
bool s_checkGif = false; // PS2X_NATIVE_DRAW_CHECK=1
uint32_t s_gifSource = 0;
// While a chain stream runs: its base and (stream offset, tag address) per tag.
const uint8_t *s_chainBase = nullptr;
std::vector<std::pair<uint32_t, uint32_t>> s_chainSpans;
struct GifChunk
{
    uint32_t offset, size, source;
};
std::vector<GifChunk> s_gifChunks;
struct GifCheck
{
    uint32_t loop = 0, nloop = 0, flg = 0, nreg = 1, reg = 0;
    uint64_t regs = 0;
    uint64_t anomalies = 0;
} s_gifCheck;
const uint8_t *s_rdram = nullptr;

void reportGifAnomaly(const char *what, uint32_t at, const uint32_t *q)
{
    if (++s_gifCheck.anomalies > 4)
        return;
    std::fprintf(stderr, "[native:draw] PATH2 %s at frame %llu offset %u: %08x %08x %08x %08x\n", what,
                 (unsigned long long)s_stats.frames, at, q[0], q[1], q[2], q[3]);
    const GifChunk *hit = nullptr;
    size_t index = 0;
    for (size_t i = 0; i < s_gifChunks.size(); ++i)
        if (at >= s_gifChunks[i].offset && at < s_gifChunks[i].offset + s_gifChunks[i].size)
            hit = &s_gifChunks[i], index = i;
    for (size_t i = index >= 6 ? index - 6 : 0; hit && i <= index; ++i)
    {
        const GifChunk &k = s_gifChunks[i];
        std::fprintf(stderr, "    chunk offset %u size %u source %08x\n", k.offset, k.size, k.source);
        if ((k.source >> 28) == 0xC && s_rdram)
        {
            const uint32_t a = k.source & 0x01FFFFF0u;
            for (int r = 0; r < 4; ++r)
            {
                uint32_t w[4];
                std::memcpy(w, s_rdram + ((a + r * 16) & PS2_RAM_MASK), 16);
                std::fprintf(stderr, "      %08x: %08x %08x %08x %08x\n", a + r * 16, w[0], w[1], w[2], w[3]);
            }
        }
    }
}

void checkGif(const uint8_t *data, uint32_t size, uint32_t frameOffset)
{
    GifCheck &c = s_gifCheck;
    for (uint32_t o = 0; o + 16 <= size;)
    {
        if (c.loop >= c.nloop)
        {
            uint32_t t[4];
            std::memcpy(t, data + o, 16);
            const bool bad = (t[0] & 0x7FFFu) && (((t[0] >> 16) != 0) || (t[1] & 0x3FFFu) != 0);
            c.nloop = t[0] & 0x7FFFu;
            c.flg = (t[1] >> 26) & 3u;
            c.nreg = t[1] >> 28 ? t[1] >> 28 : 16u;
            c.loop = c.reg = 0;
            c.regs = t[2] | uint64_t(t[3]) << 32;
            o += 16;
            if (bad)
                reportGifAnomaly("tag with reserved bits", frameOffset + o - 16, t);
            continue;
        }
        if (c.flg >= 2)
            ++c.loop;
        else if (c.flg == 0)
        {
            uint32_t q[4];
            std::memcpy(q, data + o, 16);
            if (((c.regs >> (4 * c.reg)) & 0xFu) == 0xE && (q[2] & 0x7Fu) == 0x53 && (q[0] & 3u) != 0)
                reportGifAnomaly("A+D TRXDIR != 0", frameOffset + o, q);
            if (++c.reg == c.nreg)
                c.reg = 0, ++c.loop;
        }
        else
        {
            for (int half = 0; half < 2 && c.loop < c.nloop; ++half)
                if (++c.reg == c.nreg)
                    c.reg = 0, ++c.loop;
        }
        o += 16;
    }
}

void gifPath2(const uint8_t *data, uint32_t size)
{
    if (!data || !size || size % 16)
        return;
    DrawFrame &f = s_frame;
    if (f.items.empty() || !f.items.back().gif)
        f.items.push_back({true, uint32_t(f.gif.size()), 0, {}});
    uint32_t source = s_gifSource;
    if (s_checkGif && s_chainBase && data >= s_chainBase)
        for (const auto &[offset, tagAddress] : s_chainSpans)
            if (offset <= uint32_t(data - s_chainBase))
                source = 0xC0000000u | tagAddress;
    if (s_checkGif && s_gifChunks.size() < 4096)
        s_gifChunks.push_back({uint32_t(f.gif.size()), size, source});
    if (s_checkGif)
        checkGif(data, size, uint32_t(f.gif.size()));
    if (sfexa_survey::g_survey)
        sfexa_survey::gif(data, size);
    f.gif.insert(f.gif.end(), data, data + size);
    f.items.back().count += size;
    s_stats.gifBytes += size;
}

// One PACKED GIF qword as the GIF unit turns it into a register write (same mapping as the GS backends).
void packed(uint32_t desc, uint64_t lo, uint64_t hi)
{
    switch (desc)
    {
    case 0x0: reg(0x00, lo & 0x7FFu); return;
    case 0x1:
    {
        const uint64_t rgba = (lo & 0xff) | (((lo >> 32) & 0xff) << 8) | ((hi & 0xff) << 16) | (((hi >> 32) & 0xff) << 24);
        reg(0x01, rgba | uint64_t(asBits(s_internalQ)) << 32);
        return;
    }
    case 0x2:
        s_internalQ = asFloat(uint32_t(hi));
        reg(0x02, lo);
        return;
    case 0x3: reg(0x03, (lo & 0x3fff) | (((lo >> 32) & 0x3fff) << 16)); return;
    case 0x4:
    case 0xC:
    {
        const uint64_t v = (lo & 0xffff) | (((lo >> 32) & 0xffff) << 16) | (((hi >> 4) & 0xffffff) << 32) |
                           (((hi >> 36) & 0xff) << 56);
        reg(desc == 0xC || ((hi >> 47) & 1) ? 0x0C : 0x04, v);
        return;
    }
    case 0x5:
    case 0xD:
    {
        const uint64_t v = (lo & 0xffff) | (((lo >> 32) & 0xffff) << 16) | ((hi & 0xffffffff) << 32);
        reg(desc == 0xD || ((hi >> 47) & 1) ? 0x0D : 0x05, v);
        return;
    }
    case 0x6: case 0x7: case 0x8: case 0x9: reg(uint8_t(desc), lo); return;
    case 0xA: reg(0x0A, ((hi >> 36) & 0xff) << 56); return;
    case 0xE: reg(uint8_t(hi & 0x7f), lo); return;
    default: return; // 0xB reserved, 0xF NOP
    }
}

// A PACKED GIF packet given as rows (tag, data, tag, ...) -> register writes.
void packetRows(const uint32_t (*rows)[4], uint32_t rowCount)
{
    uint32_t r = 0;
    while (r < rowCount)
    {
        const uint32_t *t = rows[r++];
        const uint32_t nloop = t[0] & 0x7FFFu, flg = (t[1] >> 26) & 3u;
        uint32_t nreg = t[1] >> 28;
        if (!nreg)
            nreg = 16;
        if (flg != 0)
        {
            ++s_stats.nonPacked;
            return;
        }
        s_internalQ = 1.0f; // the GIF unit resets Q at every tag
        if ((t[1] >> 14) & 1u)
            reg(0x00, (t[1] >> 15) & 0x7FFu);
        const uint64_t regs = t[2] | uint64_t(t[3]) << 32;
        for (uint32_t i = 0; i < nloop; ++i)
            for (uint32_t k = 0; k < nreg; ++k)
            {
                if (r >= rowCount)
                {
                    ++s_stats.badTag;
                    return;
                }
                const uint32_t *q = rows[r++];
                packed(uint32_t(regs >> (4 * k)) & 0xFu, q[0] | uint64_t(q[1]) << 32, q[2] | uint64_t(q[3]) << 32);
            }
        if (t[0] & 0x8000u)
            return;
    }
}

void vuPacketDraw(uint32_t row)
{
    std::vector<uint32_t> words;
    if (!vuPacket(row, words))
    {
        ++s_stats.nonPacked;
        return;
    }
    snapshotViewport();
    packetRows(reinterpret_cast<const uint32_t (*)[4]>(words.data()), uint32_t(words.size() / 4));
}

void emitVertex(const Vtx &v, bool adc)
{
    if (v.hasStq)
    {
        packed(v.stDesc, asBits(v.o.stq[0]) | uint64_t(asBits(v.o.stq[1])) << 32, asBits(v.o.stq[2]));
        packed(v.rgbaDesc, v.o.rgba[0] | uint64_t(v.o.rgba[1]) << 32, v.o.rgba[2] | uint64_t(v.o.rgba[3]) << 32);
    }
    const uint32_t w3 = ftoi4(v.o.screen[3]) | (adc ? 0x8000u : 0u);
    packed(v.xyzDesc, ftoi4(v.o.screen[0]) | uint64_t(ftoi4(v.o.screen[1])) << 32,
           ftoi4(v.o.screen[2]) | uint64_t(w3) << 32);
}

// ---------------------------------------------------------------- draw: clipping (the programs' clipper)
// Clip space: h = (x * w, y * w, z * w, w) with x, y, z in GS units; stq * w, colour and fog are linear in it.
struct CVtx
{
    float h[4], a[3], c[4], fog;
};
constexpr float kMaxXY = 4095.9375f;

struct ClipPlanes
{
    float wScale = 1.0f, nearW = 1e-4f, farW = INFINITY;
};
ClipPlanes s_planes;
void updatePlanes();
// Distinct plane sets seen (diagnostic for the report): near / far / wScale.
struct PlaneSeen
{
    float nearW, farW, wScale;
    uint64_t batches;
};
std::vector<PlaneSeen> s_planeSeen;
uint64_t s_planeDefault = 0;

inline bool zIs24(uint8_t desc) { return desc == 0x4 || desc == 0xC; }

float planeDistance(const CVtx &v, int plane, float zMax)
{
    switch (plane)
    {
    case 0: return v.h[3] * s_planes.wScale - s_planes.nearW;
    case 1: return s_planes.farW - v.h[3] * s_planes.wScale;
    case 2: return v.h[0];
    case 3: return kMaxXY * v.h[3] - v.h[0];
    case 4: return v.h[1];
    case 5: return kMaxXY * v.h[3] - v.h[1];
    case 6: return v.h[2];
    default: return zMax * v.h[3] - v.h[2];
    }
}
constexpr int kPlanes = 8;

inline CVtx toClip(const Vtx &v)
{
    CVtx c;
    const float w = v.o.w;
    for (int i = 0; i < 3; ++i)
        c.h[i] = v.o.screen[i] * w, c.a[i] = v.o.stq[i] * w;
    c.h[3] = w;
    for (int i = 0; i < 4; ++i)
        c.c[i] = float(v.o.rgba[i]);
    c.fog = v.o.screen[3];
    return c;
}

inline Vtx fromClip(const CVtx &c, const Vtx &model)
{
    Vtx v = model;
    const float inv = 1.0f / c.h[3];
    for (int i = 0; i < 3; ++i)
        v.o.screen[i] = c.h[i] * inv, v.o.stq[i] = c.a[i] * inv;
    v.o.screen[3] = c.fog;
    v.o.w = c.h[3];
    for (int i = 0; i < 4; ++i)
        v.o.rgba[i] = uint32_t(std::clamp(std::lround(c.c[i]), 0l, 255l));
    return v;
}

inline CVtx lerp(const CVtx &a, const CVtx &b, float t)
{
    CVtx r;
    for (int i = 0; i < 4; ++i)
        r.h[i] = a.h[i] + (b.h[i] - a.h[i]) * t, r.c[i] = a.c[i] + (b.c[i] - a.c[i]) * t;
    for (int i = 0; i < 3; ++i)
        r.a[i] = a.a[i] + (b.a[i] - a.a[i]) * t;
    r.fog = a.fog + (b.fog - a.fog) * t;
    return r;
}

inline float zMaxOf(const Vtx &v) { return zIs24(v.xyzDesc) ? 16777215.0f : 134217727.0f; }

bool inside(const Vtx &v)
{
    const CVtx c = toClip(v);
    const float zMax = zMaxOf(v);
    for (int p = 0; p < kPlanes; ++p)
    {
        const float d = planeDistance(c, p, zMax);
        if (!(d >= 0.0f))
            return false;
    }
    return true;
}

// Sutherland-Hodgman against all planes; emits the result as a fan of independent triangles.
void clipTriangle(const Vtx &a, const Vtx &b, const Vtx &c)
{
    CVtx poly[2][24];
    int n = 3, cur = 0;
    poly[0][0] = toClip(a), poly[0][1] = toClip(b), poly[0][2] = toClip(c);
    const float zMax = zMaxOf(a);
    for (int p = 0; p < kPlanes && n >= 3; ++p)
    {
        const CVtx *in = poly[cur];
        CVtx *out = poly[cur ^ 1];
        int m = 0;
        for (int i = 0; i < n && m < 22; ++i)
        {
            const CVtx &s = in[i], &e = in[(i + 1) % n];
            const float ds = planeDistance(s, p, zMax), de = planeDistance(e, p, zMax);
            const bool si = ds >= 0.0f, ei = de >= 0.0f;
            if (si)
                out[m++] = s;
            if (si != ei && (ds == ds) && (de == de))
                out[m++] = lerp(s, e, ds / (ds - de));
        }
        n = m;
        cur ^= 1;
    }
    if (n < 3)
        return;
    ++s_stats.clippedTris;
    const CVtx *r = poly[cur];
    const Vtx v0 = fromClip(r[0], a);
    for (int i = 1; i + 1 < n; ++i)
    {
        emitVertex(v0, false);
        emitVertex(fromClip(r[i], a), false);
        emitVertex(fromClip(r[i + 1], a), false);
        ++s_stats.clipOutTris;
    }
}

// One prim segment of a batch -> register writes.
void drawPrimSegment(const Gen::Segment &sg, const Gen::Program *p, const uint32_t (*vu)[4], const uint32_t (*hdr)[4],
                     uint32_t base, uint32_t count, const uint32_t *tagRow)
{
    uint32_t tag[4] = {tagRow[0], tagRow[1], tagRow[2], tagRow[3]};
    if ((tag[1] >> 26) & 3u)
    {
        ++s_stats.nonPacked;
        return;
    }
    segmentVertices(sg, vu, hdr, base, count, tag, false);
    const uint32_t n = uint32_t(s_verts.size());
    const bool pre = (tag[1] >> 14) & 1u;
    const uint64_t primValue = pre ? (tag[1] >> 15) & 0x7FFu : s_prim;
    if (pre)
        reg(0x00, primValue);
    if (!n)
        return;
    s_stats.vertices += n;
    const uint32_t type = uint32_t(primValue & 7u);
    s_back.assign(n, 0);
    if (p->adc)
        cullFlags(s_verts.data(), n, type, cullRow(), 0, s_back.data());
    bool allInside = true;
    for (uint32_t i = 0; i < n && allInside; ++i)
        allInside = inside(s_verts[i]);
    if (allInside)
    {
        for (uint32_t i = 0; i < n; ++i)
        {
            emitVertex(s_verts[i], s_back[i] != 0);
            s_stats.culledTris += s_back[i];
        }
        return;
    }
    ++s_stats.slowBatches;
    if (type == 3 || type == 4 || type == 5)
    {
        // independent triangles with the batch's attributes; the GS queue starts over at the restoring PRIM
        reg(0x00, (primValue & ~uint64_t(7)) | 3u);
        const uint32_t tris = type == 3 ? n / 3 : (n >= 2 ? n - 2 : 0);
        for (uint32_t k = 0; k < tris; ++k)
        {
            uint32_t i0, i1, i2;
            if (type == 3)
                i0 = 3 * k, i1 = 3 * k + 1, i2 = 3 * k + 2;
            else if (type == 4)
                i0 = k, i1 = k + 1, i2 = k + 2;
            else
                i0 = 0, i1 = k + 1, i2 = k + 2;
            if (s_back[i2])
            {
                ++s_stats.culledTris;
                continue;
            }
            const Vtx &a = s_verts[i0], &b = s_verts[i1], &c = s_verts[i2];
            if (inside(a) && inside(b) && inside(c))
            {
                emitVertex(a, false);
                emitVertex(b, false);
                emitVertex(c, false);
            }
            else
                clipTriangle(a, b, c);
        }
        reg(0x00, primValue);
        return;
    }
    // points, lines, sprites: a primitive with a vertex outside is not drawn (ADC on its kick vertex)
    const uint32_t per = type == 0 ? 1 : type == 2 ? 0 : 2;
    for (uint32_t i = 0; i < n; ++i)
    {
        Vtx v = s_verts[i];
        bool drop = false;
        if (per == 0) // line strip: segment (i-1, i)
            drop = i > 0 && (!inside(s_verts[i - 1]) || !inside(v));
        else if (i % per == per - 1)
            for (uint32_t k = i + 1 - per; k <= i; ++k)
                drop = drop || !inside(s_verts[k]);
        if (!inside(v))
            for (int c = 0; c < 2; ++c)
                v.o.screen[c] = std::clamp(v.o.screen[c] == v.o.screen[c] ? v.o.screen[c] : 0.0f, 0.0f, kMaxXY);
        s_stats.droppedPrims += drop;
        emitVertex(v, drop);
    }
}

void batchDraw(uint32_t base, const Gen::Program *p, const Gen::Variant *variant)
{
    // The programs test the guard rows as they stand at this batch (the list uploads them).
    updatePlanes();
    const auto vu = s_vu.vu;
    const uint32_t (*hdr)[4] = &vu[base & 0x3FFu];
    const uint32_t count = hdr[0][0] & 0xFFFFu;
    for (uint32_t k = 0; k < variant->packetCount; ++k)
    {
        const Gen::Packet &pk = variant->packets[k];
        if (pk.stateRow)
        {
            vuPacketDraw(pk.stateRow);
            continue;
        }
        snapshotViewport();
        uint32_t out[16][4];
        for (uint32_t s = 0; s < pk.segmentCount; ++s)
        {
            const Gen::Segment &sg = pk.segments[s];
            sg.rows(vu, hdr, out);
            if (!sg.prim)
                packetRows(out, sg.rowCount);
            else
                drawPrimSegment(sg, p, vu, hdr, base, count, out[0]);
        }
    }
}

// ---------------------------------------------------------------- batches
void setupKick()
{
    ++s_stats.setups;
    if (s_mode == Mode::Verify)
        setupKickVerify();
    else if (s_vu.bound && s_vu.bound->setupKick)
        vuPacketDraw(s_vu.bound->setupKick);
}

void batch(uint32_t base)
{
    ++s_stats.batches;
    const Gen::Program *p = s_vu.bound;
    if (!p)
        return;
    const Gen::Variant *variant = nullptr;
    for (uint32_t i = 0; i < p->variantCount && !variant; ++i)
        if (p->variants[i].cond(s_vu.vu))
            variant = &p->variants[i];
    if (!variant)
    {
        ++s_stats.noVariant;
        return;
    }
    if (s_mode == Mode::Verify)
        batchVerify(base, p, variant);
    else
        batchDraw(base, p, variant);
}

// ---------------------------------------------------------------- VIF commands of one chunk
void unpack(const uint8_t *data, uint32_t cmd, uint32_t num, uint32_t imm, uint32_t &consumedBytes)
{
    const uint32_t vn = (cmd >> 2) & 3u, vl = cmd & 3u;
    const bool masked = (cmd & 0x10u) != 0, usn = (imm & 0x4000u) != 0;
    uint32_t address = imm & 0x3FFu;
    if (imm & 0x8000u)
        address += s_vu.tops;
    const uint32_t rows = num ? num : 256u;
    const uint32_t components = vn + 1;
    const uint32_t elemBytes = vl == 3 ? 2u : 4u >> vl;
    uint32_t consumed = 0;
    for (uint32_t i = 0; i < rows; ++i)
    {
        const uint32_t cycle = i % s_vu.wl;
        const uint32_t target = (address + (i / s_vu.wl) * s_vu.cl + cycle) & 0x3FFu;
        const bool fromData = s_vu.wl <= s_vu.cl || cycle < s_vu.cl;
        Row value{};
        if (fromData)
        {
            const uint32_t index = consumed++;
            if (vl == 3)
            {
                uint32_t v = 0;
                std::memcpy(&v, data + index * 2, 2);
                value = {(v & 0x1Fu) << 3, ((v >> 5) & 0x1Fu) << 3, ((v >> 10) & 0x1Fu) << 3, (v >> 15) << 7};
            }
            else
            {
                for (uint32_t c = 0; c < components; ++c)
                {
                    uint32_t raw = 0;
                    std::memcpy(&raw, data + (size_t(index) * components + c) * elemBytes, elemBytes);
                    if (elemBytes < 4 && !usn && (raw >> (elemBytes * 8 - 1)) & 1u)
                        raw |= ~0u << (elemBytes * 8);
                    value[c] = raw;
                }
                if (components == 1)
                    value = {value[0], value[0], value[0], value[0]};
                else if (components == 2)
                    value[2] = value[0], value[3] = value[1]; // V2: z/w repeat x/y (hardware-defined)
                else if (components == 3)
                    value[3] = 0;
            }
        }
        uint32_t *out = s_vu.vu[target];
        const uint32_t maskCycle = cycle < 3 ? cycle : 3;
        for (uint32_t c = 0; c < 4; ++c)
        {
            const uint32_t m = masked ? (s_vu.mask >> (maskCycle * 8 + c * 2)) & 3u : (fromData ? 0u : 1u);
            uint32_t v = value[c];
            if (m == 0 && fromData && s_vu.mode == 1)
                v += s_vu.row[c];
            else if (m == 0 && fromData && s_vu.mode == 2)
                v = s_vu.row[c] = s_vu.row[c] + v;
            switch (m)
            {
            case 0: out[c] = v; break;
            case 1: out[c] = s_vu.row[c]; break;
            case 2: out[c] = s_vu.col[maskCycle]; break;
            default: break;
            }
        }
    }
    const uint32_t bits = consumed * components * elemBytes * 8u;
    consumedBytes = (bits + 31u) / 32u * 4u;
}

void startProgram(bool setup)
{
    if (s_engine)
    {
        ++s_engineChainPrograms;
        return;
    }
    s_vu.top = s_vu.tops;
    s_vu.dbf ^= 1u;
    s_vu.tops = s_vu.base + (s_vu.dbf ? s_vu.offset : 0u);
    if (setup)
        setupKick();
    else
        batch(s_vu.top);
}

// Runs one VIF command; returns the bytes it takes from `p` (after the command word), or ~0u if unknown.
uint32_t vifCommand(uint32_t code, const uint8_t *p, size_t left)
{
    const uint32_t cmd = (code >> 24) & 0x7Fu, num = (code >> 16) & 0xFFu, imm = code & 0xFFFFu;
    if (cmd >= 0x60)
    {
        const uint32_t vn = (cmd >> 2) & 3u, vl = cmd & 3u;
        const uint32_t rows = num ? num : 256u;
        uint32_t dataRows = rows;
        if (s_vu.wl > s_vu.cl)
            dataRows = (rows / s_vu.wl) * s_vu.cl + std::min(rows % s_vu.wl, s_vu.cl);
        const uint32_t bits = vl == 3 ? 16u : (32u >> vl) * (vn + 1);
        const uint32_t bytes = (dataRows * bits + 31u) / 32u * 4u;
        if (bytes > left)
            return ~0u;
        uint32_t used = 0;
        unpack(p, cmd, num, imm, used);
        return bytes;
    }
    switch (cmd)
    {
    case 0x00: case 0x06: case 0x07: case 0x10: case 0x11: case 0x13: return 0; // NOP MSKPATH3 MARK FLUSH*
    case 0x01:
        s_vu.cl = imm & 0xFFu ? imm & 0xFFu : 256u;
        s_vu.wl = (imm >> 8) & 0xFFu ? (imm >> 8) & 0xFFu : 256u;
        return 0;
    case 0x02: s_vu.offset = imm & 0x3FFu; s_vu.dbf = 0; s_vu.tops = s_vu.base; return 0;
    case 0x03: s_vu.base = imm & 0x3FFu; return 0;
    case 0x04: s_vu.itop = imm & 0x3FFu; return 0;
    case 0x05: s_vu.mode = imm & 3u; return 0;
    case 0x14: case 0x15: startProgram(imm == 0); return 0; // MSCAL / MSCALF
    case 0x17: startProgram(false); return 0;                 // MSCNT
    case 0x20:
        if (left < 4) return ~0u;
        std::memcpy(&s_vu.mask, p, 4);
        return 4;
    case 0x30: case 0x31:
        if (left < 16) return ~0u;
        std::memcpy(cmd == 0x30 ? s_vu.row.data() : s_vu.col.data(), p, 16);
        return 16;
    case 0x4A: return (num ? num : 256u) * 8u <= left ? (num ? num : 256u) * 8u : ~0u; // MPG
    case 0x50: case 0x51: return (imm ? imm : 65536u) * 16u <= left ? (imm ? imm : 65536u) * 16u : ~0u;
    default: return ~0u;
    }
}

void runVif(const uint8_t *data, size_t size)
{
    size_t p = 0;
    while (p + 4 <= size)
    {
        uint32_t code;
        std::memcpy(&code, data + p, 4);
        p += 4;
        // DIRECT / DIRECTHL data starts on a qword
        const bool direct = ((code >> 24) & 0x7Eu) == 0x50;
        if (direct)
            p = (p + 15) & ~size_t(15);
        const uint32_t used = p <= size ? vifCommand(code, data + p, size - p) : ~0u;
        if (used == ~0u)
        {
            ++s_stats.vifErrors;
            s_badVif = code;
            return;
        }
        if (direct && s_mode == Mode::Draw)
            gifPath2(data + p, used);
        p += used;
    }
}

// A CALL of a prebuilt DMA chain (VIF1 chain mode with TTE: tag words 2/3 are VIF commands, then the data).
void runChain(const uint8_t *rdram, uint32_t address)
{

    std::vector<uint8_t> stream;
    s_chainSpans.clear();
    uint32_t stack[2];
    int sp = 0;
    for (int guard = 0; guard < 65536; ++guard)
    {
        ++s_stats.chainTags;
        if (address >= PS2_RAM_SIZE || address + 16 > PS2_RAM_SIZE)
        {
            ++s_stats.outsideRam;
            break;
        }
        uint32_t tag[4];
        std::memcpy(tag, rdram + address, 16);
        s_chainSpans.push_back({uint32_t(stream.size()), address});
        const uint32_t qwc = tag[0] & 0xFFFFu, id = (tag[0] >> 28) & 7u, addr = tag[1] & 0x7FFFFFF0u;
        const uint8_t head[16] = {0, 0, 0, 0, 0, 0, 0, 0, uint8_t(tag[2]), uint8_t(tag[2] >> 8), uint8_t(tag[2] >> 16),
                                  uint8_t(tag[2] >> 24), uint8_t(tag[3]), uint8_t(tag[3] >> 8), uint8_t(tag[3] >> 16),
                                  uint8_t(tag[3] >> 24)};
        stream.insert(stream.end(), head, head + 16);
        const bool inline_ = id == 1 || id == 2 || id == 5 || id == 6 || id == 7;
        const uint32_t data = inline_ ? address + 16 : addr;
        if (data + qwc * 16u > PS2_RAM_SIZE)
        {
            ++s_stats.outsideRam;
            break;
        }
        stream.insert(stream.end(), rdram + data, rdram + data + qwc * 16u);
        bool end = false;
        switch (id)
        {
        case 0: end = true; break;                          // REFE
        case 1: address = address + 16 + qwc * 16u; break;  // CNT
        case 2: address = addr; break;                      // NEXT
        case 3: case 4: address += 16; break;               // REF / REFS
        case 5:                                             // CALL
            if (sp == 2) { end = true; break; }
            stack[sp++] = address + 16 + qwc * 16u;
            address = addr;
            break;
        case 6:                                             // RET
            if (!sp) end = true;
            else address = stack[--sp];
            break;
        default: end = true; break;                         // END
        }
        if (end)
            break;
    }
    s_chainBase = stream.data();
    runVif(stream.data(), stream.size());
    s_chainBase = nullptr;
}

void translate(const uint8_t *rdram, const std::vector<Entry> &entries)
{
    for (const Entry &e : entries)
    {
        ++s_stats.entries;
        if (e.kind == Kind::Program)
        {
            ++s_stats.programs;
            s_vu.bound = findProgram(e.address);
            s_vu.program = s_vu.bound ? s_vu.bound->packet : e.address;
            if (!s_vu.bound && e.address != sfexa_region::addr(0x357F00u))
            {
                ++s_stats.unknownPrograms;
                s_unknownProgram = e.address;
                for (auto &u : s_unknownSeen)
                    if (u.first == e.address || u.first == 0)
                    {
                        u.first = e.address;
                        ++u.second;
                        break;
                    }
            }
            continue;
        }
        if (e.kind != Kind::Call && (e.address >= PS2_RAM_SIZE || e.address + e.qwc * 16u > PS2_RAM_SIZE))
        {
            ++s_stats.outsideRam;
            continue;
        }
        s_gifSource = uint32_t(e.kind) << 28 | (e.address & 0x0FFFFFFFu);
        // tag words 2/3: the pending command (FLUSH etc.), then DIRECT for GIF data
        if (e.pending)
        {
            uint8_t none[4]{};
            vifCommand(e.pending, none, 0);
        }
        if (e.kind == Kind::Vif)
        {
            const size_t size = size_t(e.qwc) * 16u;
            const bool changed = e.bytes.size() == size && std::memcmp(e.bytes.data(), rdram + e.address, size) != 0;
            if (changed)
                ++s_stats.changedBeforeKick;
            runVif(s_useSnapshot && e.bytes.size() == size ? e.bytes.data() : rdram + e.address, size);
        }
        else if (e.kind == Kind::Direct && s_mode == Mode::Draw)
            gifPath2(rdram + e.address, e.qwc * 16u);
        else if (e.kind == Kind::Call && s_mode == Mode::Draw)
        {
            if (e.address >= s_bodyBegin && e.address < s_bodyEnd)
                ++s_stats.bodyCalls;
            else
            {
                ++s_stats.calls;
                runChain(rdram, e.address);
            }
        }
    }
}

// ---------------------------------------------------------------- VU1 thread: compare
void report()
{
    if (s_mode == Mode::Draw)
    {
        std::fprintf(stderr,
                     "[native:draw] frames %llu entries %llu programs %llu (unknown %llu, last %08x) batches %llu setups %llu "
                     "noVariant %llu vifErrors %llu (last %08x) outsideRam %llu | calls %llu (body %llu) chainTags %llu items %llu regs %llu "
                     "gifBytes %llu vertices %llu culledTris %llu slowBatches %llu clippedTris %llu clipOutTris %llu "
                     "droppedPrims %llu nonPacked %llu badTag %llu\n",
                     (unsigned long long)s_stats.frames, (unsigned long long)s_stats.entries,
                     (unsigned long long)s_stats.programs, (unsigned long long)s_stats.unknownPrograms, s_unknownProgram,
                     (unsigned long long)s_stats.batches, (unsigned long long)s_stats.setups,
                     (unsigned long long)s_stats.noVariant, (unsigned long long)s_stats.vifErrors, s_badVif,
                     (unsigned long long)s_stats.outsideRam, (unsigned long long)s_stats.calls,
                     (unsigned long long)s_stats.bodyCalls, (unsigned long long)s_stats.chainTags, (unsigned long long)s_stats.items,
                     (unsigned long long)s_stats.regWrites, (unsigned long long)s_stats.gifBytes,
                     (unsigned long long)s_stats.vertices, (unsigned long long)s_stats.culledTris,
                     (unsigned long long)s_stats.slowBatches, (unsigned long long)s_stats.clippedTris,
                     (unsigned long long)s_stats.clipOutTris, (unsigned long long)s_stats.droppedPrims,
                     (unsigned long long)s_stats.nonPacked, (unsigned long long)s_stats.badTag);
        std::fprintf(stderr, "[native:draw] ee frame cost: avg %.3f ms max %.3f ms over %llu frames\n",
                     s_frameCount ? s_frameUs / 1000.0 / double(s_frameCount) : 0.0, s_frameMaxUs / 1000.0,
                     (unsigned long long)s_frameCount);
        s_frameUs = s_frameMaxUs = 0.0;
        s_frameCount = 0;
        std::fprintf(stderr, "[native:draw] planes: default %llu;", (unsigned long long)s_planeDefault);
        for (const PlaneSeen &seen : s_planeSeen)
            std::fprintf(stderr, " near %g far %g wScale %g x%llu;", seen.nearW, seen.farW, seen.wScale,
                         (unsigned long long)seen.batches);
        std::fprintf(stderr, "\n");
    }
    else
        std::fprintf(stderr,
                     "[native:verify] frames %llu entries %llu programs %llu (unknown %llu, last %08x) batches %llu "
                     "setups %llu noVariant %llu vifErrors %llu (last %08x) outsideRam %llu unkicked %llu changed %llu%s | expected %llu "
                     "kicked %llu matched %llu culled %llu near %llu mismatched %llu clipped %llu unexpected %llu skipped %llu resyncs %llu"
                     " | hostVertex %llu near %llu differ %llu\n",
                     (unsigned long long)s_stats.frames, (unsigned long long)s_stats.entries,
                     (unsigned long long)s_stats.programs, (unsigned long long)s_stats.unknownPrograms, s_unknownProgram,
                     (unsigned long long)s_stats.batches, (unsigned long long)s_stats.setups,
                     (unsigned long long)s_stats.noVariant, (unsigned long long)s_stats.vifErrors, s_badVif,
                     (unsigned long long)s_stats.outsideRam, (unsigned long long)s_stats.unkicked,
                     (unsigned long long)s_stats.changedBeforeKick, s_useSnapshot ? " (snapshot)" : "",
                     (unsigned long long)s_stats.expectedPackets, (unsigned long long)s_stats.kicked,
                     (unsigned long long)s_stats.matched, (unsigned long long)s_stats.culled,
                     (unsigned long long)s_stats.near,
                     (unsigned long long)s_stats.mismatched, (unsigned long long)s_stats.clipped,
                     (unsigned long long)s_stats.unexpected, (unsigned long long)s_stats.skipped,
                     (unsigned long long)s_stats.resyncs, (unsigned long long)s_stats.vuOutChecked,
                     (unsigned long long)s_stats.vuOutNear, (unsigned long long)s_stats.vuOutDiff);
    std::string line;
    char buf[160];
    for (const auto &u : s_unknownSeen)
        if (u.first)
        {
            std::snprintf(buf, sizeof(buf), " %08x:%llu", u.first, (unsigned long long)u.second);
            line += buf;
        }
    if (!line.empty())
        std::fprintf(stderr, "[native:%s] unknown programs%s\n", s_mode == Mode::Draw ? "draw" : "verify", line.c_str());
    if (s_mode == Mode::Draw)
        return;
    std::vector<std::pair<uint32_t, std::array<uint64_t, 5>>> per(s_perProgram.begin(), s_perProgram.end());
    std::sort(per.begin(), per.end(), [](const auto &a, const auto &b) { return a.second[1] > b.second[1]; });
    line.clear();
    for (size_t i = 0; i < per.size() && i < 24; ++i)
    {
        std::snprintf(buf, sizeof(buf), " %06x:%llu/%llu/%llu/%llu", per[i].first, (unsigned long long)per[i].second[0],
                      (unsigned long long)per[i].second[4], (unsigned long long)per[i].second[1],
                      (unsigned long long)per[i].second[2]);
        line += buf;
    }
    std::fprintf(stderr, "[native:verify] programs matched/near/mismatched/length (%zu)%s\n", per.size(), line.c_str());
    line.clear();
    for (const auto &[program, a] : s_adcStats)
    {
        std::snprintf(buf, sizeof(buf), " %06x:%llu back %llu agree h0 %llu h1 %llu h2 %llu h3 %llu", program,
                      (unsigned long long)a[0], (unsigned long long)a[5], (unsigned long long)a[1],
                      (unsigned long long)a[2], (unsigned long long)a[3], (unsigned long long)a[4]);
        line += buf;
    }
    if (!line.empty())
        std::fprintf(stderr, "[native:verify] ADC rule (kick vertices, VU1 back faces, agreement per hypothesis)%s\n",
                     line.c_str());
}

void dumpMismatch(const Expected &e, const uint8_t *packet, uint32_t bytes, uint64_t &dumped)
{
    if (dumped >= 3)
        return;
    ++dumped;
    std::fprintf(stderr, "[native:verify] mismatch program %08x kick %#x: expected %zu bytes, VU1 %u\n", e.program,
                 e.address, e.words.size() * 4, bytes);
    const size_t words = std::max<size_t>(e.words.size(), bytes / 4);
    int shown = 0;
    for (size_t i = 0; i < words && shown < 12; ++i)
    {
        uint32_t actual = 0;
        if (i * 4 + 4 <= bytes)
            std::memcpy(&actual, packet + i * 4, 4);
        const uint32_t want = i < e.words.size() ? e.words[i] : 0u, m = i < e.mask.size() ? e.mask[i] : ~0u;
        if (i >= e.words.size() || i * 4 + 4 > bytes || ((want ^ actual) & m))
        {
            std::fprintf(stderr, "    qw %zu word %zu: expected %08x VU1 %08x\n", i / 4, i % 4, want, actual);
            ++shown;
        }
    }
}

// near: VU1 rounds FMAC results its own way (no IEEE round to nearest), so floats differ in the last bits and
// fixed-point XYZ by a step. A word is near when both values have the same top bit and differ by at most
// kNearSteps as integers: a few ulp for floats, a few 1/16 pixel or Z steps for fixed point.
constexpr int64_t kNearSteps = 32;
inline bool wordEqual(uint32_t actual, uint32_t want, uint32_t mask, bool near)
{
    if (((actual ^ want) & mask) == 0)
        return true;
    if (!near || ((actual ^ want) & mask & 0x80000000u))
        return false;
    const int64_t d = int64_t(actual & mask) - int64_t(want & mask);
    return d <= kNearSteps && d >= -kNearSteps;
}

bool same(const Expected &e, const uint8_t *packet, uint32_t bytes, bool near = false)
{
    if (e.words.size() * 4 != bytes)
        return false;
    for (size_t i = 0; i < e.words.size(); ++i)
    {
        uint32_t actual;
        std::memcpy(&actual, packet + i * 4, 4);
        if (!wordEqual(actual, e.words[i], e.mask[i], near))
            return false;
    }
    return true;
}

// The ADC bits VU1 set against the rule hypotheses (packet of the same length as expected).
void checkAdc(const Expected &e, const uint8_t *packet)
{
    if (e.adc.empty())
        return;
    auto &a = s_adcStats[e.program];
    for (const auto &[word, bits] : e.adc)
    {
        uint32_t w;
        std::memcpy(&w, packet + size_t(word) * 4, 4);
        const bool back = (w >> 15) & 1u;
        ++a[0];
        a[5] += back;
        for (int h = 0; h < 4; ++h)
            a[1 + h] += (((bits >> h) & 1u) != 0) == back;
    }
}

// Culling programs drop whole vertices: one PACKED GIF tag whose NLOOP is below the expected one, every
// vertex (NREG qwords) of the VU1 packet equal to an expected vertex, in order.
bool sameCulled(const Expected &e, const uint8_t *packet, uint32_t bytes, bool near)
{
    if (bytes < 16 || bytes % 16 || e.words.size() < 4 || bytes >= e.words.size() * 4)
        return false;
    uint32_t tag[4];
    std::memcpy(tag, packet, 16);
    const uint32_t nreg = (tag[1] >> 28) ? (tag[1] >> 28) : 16u, nloop = tag[0] & 0x7FFFu;
    const uint32_t wantLoop = e.words[0] & 0x7FFFu;
    if (((tag[1] >> 26) & 3u) != 0 || nloop >= wantLoop || bytes != 16u * (1u + nloop * nreg) ||
        e.words.size() != 4u * (1u + wantLoop * nreg))
        return false;
    if (((tag[0] ^ e.words[0]) & ~0x7FFFu) || tag[1] != e.words[1] || tag[2] != e.words[2] || tag[3] != e.words[3])
        return false;
    const size_t vertexWords = size_t(nreg) * 4u;
    size_t next = 0; // expected vertex to try
    for (uint32_t v = 0; v < nloop; ++v)
    {
        const uint8_t *got = packet + 16 + size_t(v) * vertexWords * 4;
        bool found = false;
        for (; next < wantLoop && !found; ++next)
        {
            const size_t base = 4 + next * vertexWords;
            found = true;
            for (size_t i = 0; i < vertexWords && found; ++i)
            {
                uint32_t actual;
                std::memcpy(&actual, got + i * 4, 4);
                found = wordEqual(actual, e.words[base + i], e.mask[base + i], near);
            }
        }
        if (!found)
            return false;
    }
    return true;
}

// Drops expected packets up to the first expected setup kick equal to this one (a setup is the anchor of a
// program bind): the queue and VU1 come back in step after a savestate load or an unpredicted batch.
bool resyncToSetup(const uint8_t *packet, uint32_t bytes)
{
    for (size_t i = 0; i < s_queue.size() && i < 65536; ++i)
    {
        const Expected &e = s_queue[i];
        if (!e.setup || !same(e, packet, bytes))
            continue;
        s_stats.skipped += i;
        s_queue.erase(s_queue.begin(), s_queue.begin() + i);
        return true;
    }
    return false;
}

void observeKick(uint32_t sourceAddress, const uint8_t *packet, uint32_t bytes)
{
    std::lock_guard lock(s_queueMutex);
    if (s_dumpFile && s_dumpKicksLeft > 0)
    {
        dumpRecord(0x4B43494Bu, sourceAddress, 0, 0, packet, bytes);
        if (--s_dumpKicksLeft == 0)
        {
            std::fclose(s_dumpFile);
            s_dumpFile = nullptr;
            std::fprintf(stderr, "[native:verify] dump written: %s\n", s_dumpPath.c_str());
        }
    }
    ++s_stats.kicked;
    // A setup kick that is not the next expected packet: find it further on and drop what lies before it.
    if (!s_queue.empty() && !(s_queue.front().setup && same(s_queue.front(), packet, bytes)))
    {
        static const std::unordered_set<uint32_t> setupAddresses = []
        {
            std::unordered_set<uint32_t> a;
            for (const auto &p : Gen::kPrograms)
                if (p.setupKick)
                    a.insert(p.setupKick * 16u);
            return a;
        }();
        if (setupAddresses.count(sourceAddress) && resyncToSetup(packet, bytes))
            ++s_stats.resyncs;
    }
    // A batch sent whole to the clipper kicks nothing of its own: when the front does not fit this packet but
    // one of the next expected packets of the same program bind does (exactly, near or culled), the ones
    // before it were clipped.
    if (!s_queue.empty() && !(same(s_queue.front(), packet, bytes, true) ||
                              sameCulled(s_queue.front(), packet, bytes, true)))
        for (size_t i = 1; i < s_queue.size() && i < 16 && !s_queue[i].setup; ++i)
            if (s_queue[i].address == sourceAddress &&
                (same(s_queue[i], packet, bytes, true) || sameCulled(s_queue[i], packet, bytes, true)))
            {
                s_stats.clipped += i;
                s_queue.erase(s_queue.begin(), s_queue.begin() + i);
                break;
            }
    // The packets of a clipped batch are replaced by the clipper's: skip expected batches whose kick
    // address does not come, as long as a later expected packet has this address.
    for (size_t i = 0; i < s_queue.size() && i < 8; ++i)
    {
        if (s_queue[i].address != sourceAddress)
            continue;
        const uint32_t batchOfMatch = s_queue[i].batch;
        for (size_t j = 0; j < i; ++j)
            if (s_queue.front().batch != batchOfMatch)
            {
                ++s_stats.clipped;
                s_queue.pop_front();
            }
            else
                break;
        if (s_queue.front().address != sourceAddress)
            break;
        auto &per = s_perProgram[s_queue.front().program];
        if (same(s_queue.front(), packet, bytes))
        {
            ++s_stats.matched;
            ++per[0];
            checkAdc(s_queue.front(), packet);
        }
        else if (sameCulled(s_queue.front(), packet, bytes, false))
        {
            ++s_stats.culled;
            ++per[0];
        }
        else if (same(s_queue.front(), packet, bytes, true))
        {
            ++s_stats.near;
            ++per[4];
            checkAdc(s_queue.front(), packet);
        }
        else if (sameCulled(s_queue.front(), packet, bytes, true))
        {
            ++s_stats.near;
            ++per[4];
        }
        else
        {
            ++s_stats.mismatched;
            ++per[1];
            if (s_queue.front().words.size() * 4u != bytes)
                ++per[2];
            if (s_stats.frames >= 120)
                dumpMismatch(s_queue.front(), packet, bytes, per[3]);
        }
        s_queue.pop_front();
        return;
    }
    ++s_stats.unexpected; // clipper output, or a kick the list did not predict
    if (s_queue.size() > 200000)
        s_queue.clear();
}

// ---------------------------------------------------------------- draw: the frame
// Clip planes from the guard rows the programs test (0x1FA / 0x1FB .w against w x row 0x2DA.w) when they
// hold a sane near / far pair; otherwise near = a small positive w and no far plane.
void updatePlanes()
{
    const float scale = asFloat(s_vu.vu[0x2DA][3]), nearW = asFloat(s_vu.vu[0x1FA][3]), farW = asFloat(s_vu.vu[0x1FB][3]);
    ClipPlanes p;
    if (std::isfinite(scale) && scale > 0.0f)
        p.wScale = scale;
    if (std::isfinite(nearW) && std::isfinite(farW) && nearW > 0.0f && farW > nearW)
        p.nearW = nearW, p.farW = farW;
    else
    {
        p.nearW = 1e-4f * p.wScale;
        ++s_planeDefault;
    }
    s_planes = p;
    for (PlaneSeen &seen : s_planeSeen)
        if (seen.nearW == p.nearW && seen.farW == p.farW && seen.wScale == p.wScale)
        {
            ++seen.batches;
            return;
        }
    if (s_planeSeen.size() < 16)
        s_planeSeen.push_back({p.nearW, p.farW, p.wScale, 1});
}

// Swaps (0x1A23F0): all of them, and the count at the last frame list.
uint64_t s_displayCopies = 0, s_displayCopiesSeen = 0;

static bool s_hasPrevRmvVP = false;
static float s_prevRmvVP[16] = {};

static void resetRmvHistory()
{
    s_hasPrevRmvVP = false;
    std::memset(s_prevRmvVP, 0, sizeof(s_prevRmvVP));
}

void submitFrame(PS2Runtime *runtime)
{
    if (s_engine)
    {
        if (sfexa_pt_scene::enabled())
        {
            auto &pt = s_builder.frame().pt;
            sfexa_pt_scene::fillFrame(pt);
            const auto &hm = sfexa_engine_hooks::activeMetadataFrame();
            if (hm.camera.valid)
            {
                pt.mapId = hm.camera.mapId;
                pt.areaId = hm.camera.areaId;
                pt.stageIdValid = true;
                pt.gameMode = hm.camera.gameMode;
                pt.cameraCut = hm.camera.cameraCut;
                pt.fovDeg = hm.camera.fovDeg;
            }
            const auto &prevHm = sfexa_engine_hooks::lastCompletedFrame();
            const auto &envSnap = hm.stageEnv.valid ? hm.stageEnv : prevHm.stageEnv;
            if (envSnap.valid)
            {
                pt.stageEnvValid = true;
                pt.skyTexBankId = envSnap.skyTexBankId;
                pt.fogNear = envSnap.fogNear;
                pt.fogFar = envSnap.fogFar;
                std::memcpy(pt.fogRGB, envSnap.fogRGB, sizeof(pt.fogRGB));
                std::memcpy(pt.skyClearRGBA, envSnap.skyClearRGBA, sizeof(pt.skyClearRGBA));
                pt.fogEnableBits = envSnap.fogEnableBits;
                std::memcpy(pt.stageAabb, envSnap.stageAabb, sizeof(pt.stageAabb));
            }
            const auto &weatherSnap = hm.weather.valid ? hm.weather : prevHm.weather;
            if (weatherSnap.valid)
            {
                pt.weatherValid = true;
                pt.weatherId = weatherSnap.weatherId;
                pt.rainIntensity = weatherSnap.rainIntensity;
                pt.lightningFlash = weatherSnap.lightningFlash;
            }
            const auto &heroSnap = hm.heroPosValid ? hm : prevHm;
            if (heroSnap.heroPosValid)
            {
                pt.heroPosValid = true;
                std::memcpy(pt.heroPos, heroSnap.heroPos, sizeof(pt.heroPos));
            }
            pt.dynLights.clear();
            const auto &lightsSnap = hm.lights.valid ? hm.lights : prevHm.lights;
            if (lightsSnap.valid && !lightsSnap.dynLights.empty())
            {
                pt.dynLights.reserve(lightsSnap.dynLights.size());
                for (const auto &dl : lightsSnap.dynLights)
                {
                    if ((dl.type != 1 && dl.type != 2) || dl.radius <= 1.0f || dl.invRadius <= 0.0f)
                        continue;
                    if ((dl.color[0] + dl.color[1] + dl.color[2]) <= 0.01f)
                        continue;
                    engine_gfx::PtDynLight outL{};
                    outL.pos[0] = dl.pos[0];
                    outL.pos[1] = dl.pos[1];
                    outL.pos[2] = dl.pos[2];
                    outL.radius = dl.radius;
                    outL.color[0] = dl.color[0];
                    outL.color[1] = dl.color[1];
                    outL.color[2] = dl.color[2];
                    outL.intensity = dl.intensity;
                    outL.invRadius = dl.invRadius;
                    outL.type = dl.type;
                    outL.slotIndex = dl.slotIndex;
                    pt.dynLights.push_back(outL);
                }
            }
        }
        else if (sfexa_pt_scene::rmvActive())
        {
            auto &rmv = s_builder.frame().rmv;
            rmv.active = true;
            const auto &hm = sfexa_engine_hooks::activeMetadataFrame();
            const auto &livePt = sfexa_pt_scene::liveScene();
            if (hm.camera.valid)
            {
                rmv.mapId = hm.camera.mapId;
                rmv.areaId = hm.camera.areaId;
                rmv.cameraCut = hm.camera.cameraCut;
                rmv.cutReasonMask = hm.camera.cutReasonMask;
                rmv.fovDeg = hm.camera.fovDeg;
            }
            if (livePt.valid)
            {
                std::memcpy(rmv.eye, livePt.eye, sizeof(rmv.eye));
                std::memcpy(rmv.currVP, livePt.viewProj, sizeof(rmv.currVP));
                std::memcpy(rmv.invCurrVP, livePt.invViewProj, sizeof(rmv.invCurrVP));
                rmv.nearPlane = livePt.nearPlane;
                rmv.farPlane = livePt.farPlane;
                std::memcpy(rmv.viewport, livePt.viewport, sizeof(rmv.viewport));
                rmv.valid = true;
            }
            else if (hm.camera.valid && sfexa_pt_scene::invert4x4(hm.camera.viewProj, rmv.invCurrVP))
            {
                std::memcpy(rmv.eye, hm.camera.eye, sizeof(rmv.eye));
                std::memcpy(rmv.currVP, hm.camera.viewProj, sizeof(rmv.currVP));
                rmv.nearPlane = hm.camera.nearPlane;
                rmv.farPlane = hm.camera.farPlane;
                std::memcpy(rmv.viewport, hm.camera.viewport, sizeof(rmv.viewport));
                rmv.valid = true;
            }
            if (rmv.valid)
            {
                if (!s_hasPrevRmvVP || rmv.cameraCut)
                    std::memcpy(rmv.prevVP, rmv.currVP, sizeof(rmv.prevVP));
                else
                    std::memcpy(rmv.prevVP, s_prevRmvVP, sizeof(rmv.prevVP));
                std::memcpy(s_prevRmvVP, rmv.currVP, sizeof(s_prevRmvVP));
                s_hasPrevRmvVP = true;
            }
            else
            {
                s_hasPrevRmvVP = false;
            }
            if (!hm.boneMatrices.empty())
                rmv.boneMatrices = hm.boneMatrices;
        }
        else
        {
            resetRmvHistory();
        }
        // Foundation Stage 1: Populate lightweight stage identity for Classic Geo when captureNeeded()
        // (e.g. PS2X_TESSELLATION > 0 or RMV/Interp) while keeping pt.valid == false and pt.mode == 0.
        // Zero work when !captureNeeded() (pure Classic PT=0, tess=0).
        if (!sfexa_pt_scene::enabled() && sfexa_pt_scene::captureNeeded())
        {
            const auto &hm = sfexa_engine_hooks::activeMetadataFrame();
            if (hm.camera.valid)
            {
                auto &pt = s_builder.frame().pt;
                pt.mapId = hm.camera.mapId;
                pt.areaId = hm.camera.areaId;
                pt.stageIdValid = true;
            }
        }
        if (sfexa_pt_scene::interpActive())
        {
            auto &itp = s_builder.frame().interp;
            const auto &hm = sfexa_engine_hooks::activeMetadataFrame();
            const auto &livePt = sfexa_pt_scene::liveScene();
            if (hm.camera.valid)
            {
                itp.camAddr = hm.camera.camAddr;
                itp.isMainFieldCam = hm.camera.isMainFieldCam;
                itp.cameraCut = hm.camera.cameraCut;
                itp.cutReasonMask = hm.camera.cutReasonMask;
                itp.mapId = hm.camera.mapId;
                itp.areaId = hm.camera.areaId;
                itp.gameMode = hm.camera.gameMode;
                std::memcpy(itp.eye, hm.camera.eye, sizeof(itp.eye));
                std::memcpy(itp.target, hm.camera.target, sizeof(itp.target));
                std::memcpy(itp.view, hm.camera.view, sizeof(itp.view));
                std::memcpy(itp.viewProj, hm.camera.viewProj, sizeof(itp.viewProj));
                itp.rollDeg = hm.camera.rollDeg;
                itp.fovDeg = hm.camera.fovDeg;
                itp.rollS16 = hm.camera.rollS16;
                itp.fovU16 = hm.camera.fovU16;
                itp.nearPlane = hm.camera.nearPlane;
                itp.farPlane = hm.camera.farPlane;
                itp.aspect = hm.camera.aspect;
                std::memcpy(itp.viewport, hm.camera.viewport, sizeof(itp.viewport));
                itp.projM00 = hm.camera.projM00;
                itp.projM11 = hm.camera.projM11;
                itp.sideOffset = ps2_host_menu::sideExpansion() ? ps2_host_menu::sideColumns() : 0.0f;
                if (livePt.valid && std::memcmp(livePt.viewProj, hm.camera.viewProj, sizeof(itp.viewProj)) == 0)
                {
                    std::memcpy(itp.invViewProj, livePt.invViewProj, sizeof(itp.invViewProj));
                    itp.valid = true;
                }
                else
                {
                    itp.valid = sfexa_pt_scene::invert4x4(itp.viewProj, itp.invViewProj);
                }
            }
            if (itp.valid && !hm.overlays3D.empty())
            {
                itp.overlays3D.clear();
                itp.overlays3D.reserve(hm.overlays3D.size());
                for (const auto &ov : hm.overlays3D)
                {
                    engine_gfx::InterpOverlayAnchor a{};
                    std::memcpy(a.worldPos, ov.worldPos, sizeof(a.worldPos));
                    std::memcpy(a.screenPos, ov.screenPos, sizeof(a.screenPos));
                    a.caller = ov.caller;
                    a.camAddr = ov.camAddr;
                    itp.overlays3D.push_back(a);
                }
            }
        }
        s_builder.endFrame(s_displayCopies != s_displayCopiesSeen);
        s_displayCopiesSeen = s_displayCopies;
        return;
    }
    if (s_frame.items.empty())
        return;
    s_gifChunks.clear();
    auto frame = std::make_shared<DrawFrame>(std::move(s_frame));
    s_frame = {};
    s_frame.regs.reserve(frame->regs.size());
    s_frame.gif.reserve(frame->gif.size());
    s_frame.items.reserve(frame->items.size());
    s_stats.regWrites += frame->regs.size();
    s_stats.items += frame->items.size();
    const size_t bytes = frame->regs.size() * sizeof(GsRegisterWrite) + frame->gif.size();
    runtime->gs().enqueueHostDraw(
        [frame](GSRasterBackend &backend)
        {
            for (const DrawItem &item : frame->items)
                if (item.gif)
                    backend.ProcessGIFWithViewport(2, frame->gif.data() + item.offset, item.count, item.viewport);
                else
                    backend.WriteRegistersRaw(frame->regs.data() + item.offset, item.count, item.viewport);
        },
        bytes);
}

void logFirstFrame(uint8_t *rdram, R5900Context *ctx)
{
    if (!SfexaEngine::Builder::diagLog())
        return;
    static bool logged = false;
    if (logged)
        return;
    logged = true;
    const uint32_t gp = GPR_U32(ctx, 28);
    std::fprintf(stderr,
                 "[native:draw] first list: callback [gp-0x6EE4] %08x; rows 1FA %08x %08x %08x %08x 1FB %08x %08x %08x %08x "
                 "2DA %08x %08x %08x %08x 2DB %08x %08x %08x %08x; planes wScale %g near %g far %g\n",
                 load32(rdram, gp - 0x6EE4u), s_vu.vu[0x1FA][0], s_vu.vu[0x1FA][1], s_vu.vu[0x1FA][2],
                 s_vu.vu[0x1FA][3], s_vu.vu[0x1FB][0], s_vu.vu[0x1FB][1], s_vu.vu[0x1FB][2], s_vu.vu[0x1FB][3],
                 s_vu.vu[0x2DA][0], s_vu.vu[0x2DA][1], s_vu.vu[0x2DA][2], s_vu.vu[0x2DA][3], s_vu.vu[0x2DB][0],
                 s_vu.vu[0x2DB][1], s_vu.vu[0x2DB][2], s_vu.vu[0x2DB][3], s_planes.wScale, s_planes.nearW,
                 s_planes.farW);
}

// ---------------------------------------------------------------- engine mode: engine calls -> typed mesh draws
// PS2X_GS_BACKEND=engine. The packet library's own calls are the input, recorded per buffer in call order and
// replayed at the kick:
//   0x12F540 (ctx, slot, data, n)   constant rows for the bound vertex program (copied at the call)
//   0x12E6D0 (m)                    local-to-screen matrix (constant rows 0x1FC..0x1FF)
//   0x12F660 (ctx) / 0x12EBA0 ()    start of a draw with the bound program (its setup state block)
//   0x12F3C0 (g, addr, qwc, 1)      a compiled model part ("PXVB"): decoded once into vertex rows, cached
//   0x12F6C0 / 0x12F790             an immediate vertex batch: header and rows as the producer wrote them
//   0x12FA70 (rec, sel)             texture bind: the texture entry of a table bind (0x1A7B70), else explicit
//   0x1AA5D0 / 0x1AA700 (record)    image / palette record upload: its pixels are kept by record
//   0x1B1C70 (slot)                 movie frame upload of a movie slot: its RGBA32 pixels are kept by slot
//   0x26BB90 (n, ...)               draws movie n: its explicit bind (0x1A7C90 -> 0x12FA70) samples the slot
//   0x1A1F10 (env)                  frame start: the draw environment (buffer 0 + its clear) of 0x481650
//   0x1A23F0 ()                     display copy of the main buffer (vsync wait + swap packet 0x481540)
//   0x1A2580 (sel, desc)            target of a context: the main buffer or an allocator-node buffer
//   0x28A100 (desc, node, width)    an allocator-node buffer set up as a target descriptor
//   0x1A7E00 (sel, desc, tw, th, psm, ...) a target sampled as a texture (its bind follows)
//   0x28A690 ()                     shadow pass: the main buffer's alpha through palette record [0x4D17C0]
// The bound program (0x12F4F0) runs on the GPU as its translated vertex functions over those rows; the engine's
// GS state (register cache flushes, A+D blocks, 2D primitives, texture uploads) goes to the builder as before.
// Nothing reaches VIF1 / VU1 / GS: the kick runs with flags | 1.
constexpr uint32_t kConstsCall = 0x12F540u, kMatrixCall = 0x12E6D0u, kSetupCall = 0x12F660u, kSetupGpCall = 0x12EBA0u,
                   kPartCall = 0x12F3C0u, kBatchBegin = 0x12F6C0u, kBatchEnd = 0x12F790u, kTexBindCall = 0x12FA70u,
                   kImageUploadCall = 0x1AA5D0u, kPaletteUploadCall = 0x1AA700u;
// The same uploads as transfers added to the draw list (0x1AA4E0, the bind path without immediate upload): image
// 0x1AA290 (record), palette 0x1AA3B0 (record); 0x1AB580 (group, index, source) uploads a table entry's image from
// the given pixels (the font's glyph cache, refilled between text draws).
constexpr uint32_t kImageListUploadCall = 0x1AA290u, kPaletteListUploadCall = 0x1AA3B0u, kEntrySourceUploadCall = 0x1AB580u;
constexpr uint32_t kTextureGroups = sfexa_region::addr(0x493654u); // 0x1AA9A0: [group * 8 + 4] -> 0x28-byte texture entries
constexpr uint32_t kTableBindReturn = 0x1A7C04u; // 0x1A7B70 -> 0x12FA70(entry, sel)
constexpr uint32_t kMovieUploadCall = 0x1B1C70u, kMovieDrawCall = 0x26BB90u;
constexpr uint32_t kMovieBindReturn = 0x1A7DD0u; // 0x26BB90 -> 0x1A7C90 -> 0x12FA70
constexpr uint32_t kMovieDrawTable = sfexa_region::addr(0x4C7350u);  // 16-byte entries, +4 movie slot number
constexpr uint32_t kMovieSlots = sfexa_region::addr(0x494F50u);      // 0xF0-byte slots; the slot object is slot + 0x10
constexpr uint32_t kEnvCall = 0x1A1F10u, kDisplayCopyCall = 0x1A23F0u, kTargetSetCall = 0x1A2580u, kTargetDescCall = 0x28A100u,
                   kSampleTargetCall = 0x1A7E00u, kShadowPassCall = 0x28A690u;
constexpr uint32_t kShadowPaletteTable = sfexa_region::addr(0x49368Cu), kShadowPaletteHandle = sfexa_region::addr(0x4D17C0u); // 0x1AAF20: table + handle * 0x30
constexpr uint32_t kOutlineWidthAddr = sfexa_region::addr(0x4D17C8u); // float outline quad offset read by 0x28A690
constexpr int kEngineHooks = 48;
// Survey of the packet producers: 0x12F9F0 (A+D block copy), 0x12F9D0 (A+D block reference), 0x12F8A0 (register cache
// flush) are called by the state setters; 0x12EB60 (inline block end), 0x12EBC0 (reference), 0x12ECD0 (call) by
// any other producer. Their return address marks the Direct / Call entries they make.
constexpr uint32_t kBlockCopyCall = 0x12F9F0u, kBlockRefCall = 0x12F9D0u, kCacheFlushCall = 0x12F8A0u,
                   kInlineEndCall = 0x12EB60u, kRefCall = 0x12EBC0u, kChainCallCall = 0x12ECD0u;
uint32_t s_producer = 0, s_producer2 = 0;
// The engine's draw state calls: recorded with their arguments; the A+D blocks they write are not read.
constexpr uint32_t kStateDefaults = 0x198D70u, kStateDepth = 0x198E40u, kStateDepthBoth = 0x198F70u, kStateBlend = 0x1990C0u,
                   kStateBlendPreset = 0x199180u, kStateBlendPresetBoth = 0x199200u, kStateAlphaTest = 0x1992B0u,
                   kStateDestAlpha = 0x199380u, kStateAlphaForce = 0x199420u, kStateFogColor = 0x199480u,
                   kStateScissor = 0x1994D0u, kStateWrap = 0x199560u, kStateColorWrite = 0x1995F0u, kStateColorWriteBoth = 0x1996E0u;
// Primitive calls: direct-draw attributes, vertex-program attributes, one screen sprite (a 2-vertex record), the
// sprite block end.
constexpr uint32_t kStateAttr = 0x1A7A90u, kStateMaterialAttr = 0x1A7A60u, kSpriteCall = 0x1A8780u, kSpriteEndCall = 0x1A8580u;
// The other writers of the screen block 0x1A8540 opens: a textured quad (strip, 4 x ST RGBA XYZ), an untextured quad
// (strip, 4 x RGBA XYZ), an untextured sprite (2 x RGBA XYZ).
constexpr uint32_t kQuadCall = 0x1A86E0u, kFlatQuadCall = 0x1A8730u, kFlatSpriteCall = 0x1A87D0u;
struct ScreenRecord
{
    uint32_t call, prim, perVertex, vertices;
};
constexpr ScreenRecord kScreenRecords[] = {{kSpriteCall, 6u, 3u, 2u}, {kQuadCall, 4u, 3u, 4u}, {kFlatQuadCall, 4u, 2u, 4u},
                                           {kFlatSpriteCall, 6u, 2u, 2u}};
constexpr const ScreenRecord *screenRecord(uint32_t call)
{
    for (const ScreenRecord &r : kScreenRecords)
        if (r.call == call)
            return &r;
    return nullptr;
}
// Engine calls that write screen vertices into their own block in a fixed row layout: every one is in the table
// tools/screen_producers.py derives from the game's code (sfexa_screen_producers.h), keyed by the return address of
// their block end (0x12EB60). Sampling is the builder's (texel-for-pixel primitives: SfexaEngine::Builder::emit).
// Screen draws over the world: 0x1D2740 walks the actor records and draws each enemy's gauge where its actor
// projects (0x290520). Records written inside it carry kWorldOverlay; with 16:9 the builder lets them follow their
// enemy into the side columns instead of cutting them at the 4:3 middle (sfexa_side_camera.cpp moves the projected
// point back to 4:3 coordinates).
bool s_worldOverlay = false;
bool s_overlay3dHook = false;
uint32_t s_overlay3dBaseCount = 0u;
constexpr uint32_t kWorldOverlay = 1u << 16; // Sprite/Rows entries use bits 0..15 for the row layout, 17..31 for 3D anchor idx+1.

inline uint32_t packOverlayBits()
{
    if (!s_worldOverlay)
        return 0u;
    uint32_t bits = kWorldOverlay;
    if (s_overlay3dHook && sfexa_pt_scene::interpActive())
    {
        const uint32_t cnt = sfexa_engine_hooks::currentOverlay3DCount();
        if (cnt > s_overlay3dBaseCount)
        {
            const uint32_t idxPlus1 = cnt; // (cnt - 1) + 1
            if (idxPlus1 <= 0x7FFFu)
                bits |= (idxPlus1 << 17u);
        }
    }
    return bits;
}

inline uint32_t unpackOverlayAnchor(uint32_t pending)
{
    const uint32_t raw = pending >> 17u;
    return raw > 0u ? (raw - 1u) : engine_gfx::kNone;
}

const GeneratedScreenProducer *screenProducer(uint32_t ra)
{
    const auto *it = std::lower_bound(std::begin(kGeneratedScreenProducers), std::end(kGeneratedScreenProducers), ra,
                                      [](const GeneratedScreenProducer &p, uint32_t key) { return sfexa_region::addr(p.ra) < key; });
    return it != std::end(kGeneratedScreenProducers) && sfexa_region::addr(it->ra) == ra ? it : nullptr;
}

// A producer's block as typed row entries. One record: the rows after its header row. Several (a number and its
// symbol, two counts): each record's leading word carries its vertex count, so each header row stays out of the rows.
bool appendScreenRecords(const uint8_t *rdram, uint32_t list, const GeneratedScreenProducer &p, uint32_t address,
                         uint32_t rows)
{
    const uint32_t layout = p.prim | (uint32_t(p.rows) << 8) | packOverlayBits();
    const uint8_t ph = uint8_t(sfexa_engine_hooks::currentLightPhase());
    if (p.records <= 1)
    {
        const uint32_t qwc = rows ? rows - 1u : 0u;
        const uint32_t src = (address + 16u) & 0x1FFFFFFFu;
        Entry e{Kind::Rows, address + 16u, qwc, layout, {}, ph};
        if (qwc && src <= PS2_RAM_SIZE && uint64_t(qwc) * 16u <= PS2_RAM_SIZE - src)
            e.bytes.assign(rdram + src, rdram + src + size_t(qwc) * 16u);
        s_lists[list].push_back(std::move(e));
        return true;
    }
    if (address > PS2_RAM_SIZE || rows > (PS2_RAM_SIZE - address) / 16u)
        return false;
    std::vector<Entry> records;
    for (uint32_t r = 0; r < p.records; ++r)
    {
        if (!rows)
            return false;
        const uint32_t vertices = load32(rdram, address) & 0x7FFFu;
        if (vertices * p.rows >= rows)
            return false;
        const uint32_t qwc = vertices * p.rows;
        const uint32_t src = (address + 16u) & 0x1FFFFFFFu;
        Entry e{Kind::Rows, address + 16u, qwc, layout, {}, ph};
        if (qwc && src <= PS2_RAM_SIZE && uint64_t(qwc) * 16u <= PS2_RAM_SIZE - src)
            e.bytes.assign(rdram + src, rdram + src + size_t(qwc) * 16u);
        records.push_back(std::move(e));
        address += (qwc + 1u) * 16u;
        rows -= qwc + 1u;
    }
    if (rows)
        return false;
    for (Entry &entry : records)
        if (entry.qwc)
            s_lists[list].push_back(std::move(entry));
    return true;
}
// Calls whose A+D block is only TEXFLUSH (nothing to draw); the return address of their block copy names them.
constexpr uint32_t kFlushOnly[] = {0x1AA59Cu, 0x1A7F4Cu, 0x28A8A0u, 0x1AB688u, 0x1AA840u};
int s_typedDepth = 0;        // > 0 while a typed engine call runs: its Direct blocks are dropped
uint64_t s_flushBlocks = 0, s_untypedBlocks = 0, s_uploadChains = 0;
uint64_t s_typedBlocks = 0;  // Direct blocks dropped that way
constexpr uint32_t kEngineHookAddress[kEngineHooks] = {kConstsCall, kMatrixCall, kSetupCall, kSetupGpCall, kPartCall,
                                                       kBatchBegin, kBatchEnd, kTexBindCall, kImageUploadCall, kPaletteUploadCall,
                                                       kMovieUploadCall, kMovieDrawCall, kEnvCall, kDisplayCopyCall,
                                                       kTargetSetCall, kTargetDescCall, kSampleTargetCall, kShadowPassCall,
                                                       kBlockCopyCall, kBlockRefCall, kCacheFlushCall, kInlineEndCall, kRefCall,
                                                       kChainCallCall, kStateDefaults, kStateDepth, kStateDepthBoth, kStateBlend,
                                                       kStateBlendPreset, kStateBlendPresetBoth, kStateAlphaTest, kStateDestAlpha,
                                                       kStateAlphaForce, kStateFogColor, kStateScissor, kStateWrap, kStateColorWrite,
                                                       kStateColorWriteBoth, kStateAttr, kStateMaterialAttr, kSpriteCall, kSpriteEndCall,
                                                       kQuadCall, kFlatQuadCall, kFlatSpriteCall, kImageListUploadCall,
                                                       kPaletteListUploadCall, kEntrySourceUploadCall};
uint32_t s_movieBind = 0; // slot object of the movie being drawn (0x26BB90 until its bind)
// While 0x1A7E00 / 0x28A690 run: the target descriptor value and the call's sampling arguments (desc a1, log2 width a2,
// log2 height a3, format t0, texture function t1, filter t3) / the shadow palette record of their bind.
struct SampleTarget
{
    uint64_t value = 0;
    SfexaEngine::BindArgs args;
    bool set = false;
};
SampleTarget s_sampleTarget;
// While 0x1A7C90 runs (an explicit bind: base a1, row units a2, log2 width a3, log2 height t0, format t1, texture
// function t2, filter t3, magnification filter on the stack): its sampling arguments.
struct ExplicitBind
{
    SfexaEngine::BindArgs args;
    bool set = false;
};
ExplicitBind s_explicitBind;
int s_glowPass = 0; // > 0 while a glow pass (0x28ACE0 / 0x28B760) runs
uint32_t s_shadowPalette = 0;
// Frame start (0x1A1F10): the draw environment, how often it was sent since the last list, the display size.
uint32_t s_env = 0, s_envSent = 0, s_displayW = 0, s_displayH = 0;
PS2Runtime::RecompiledFunction s_engineOriginal[kEngineHooks] = {};

struct EngineStats
{
    uint64_t consts = 0, setups = 0, parts = 0, partDecodes = 0, partFails = 0, batches = 0, batchMismatch = 0,
             strayEnds = 0, skippedVif = 0, noProgram = 0, noVariant = 0, badSegment = 0, nonPacked = 0, meshDraws = 0,
             corners = 0, constBlocks = 0, boneBlocks = 0, scratchSource = 0, badSource = 0, stateRows = 0;
};
EngineStats s_eng;

struct PendingBatch
{
    uint32_t ctx = 0, buf = 0;
    bool open = false;
};
PendingBatch s_pendingBatch;

// A decoded model part: per batch its header + rows, one block of rows for the GPU.
struct PartCache
{
    uint64_t hash = 0, key = 0, lastFrame = 0;
    uint32_t qwc = 0;
    bool ok = false;
    struct Batch
    {
        uint32_t offset, count; // rows index of the header, vertex count
    };
    std::vector<Batch> batches;
    std::shared_ptr<std::vector<uint32_t>> rows;
};
std::unordered_map<uint32_t, PartCache> s_partCache;
uint64_t s_engineFrame = 0;

// Per frame: mesh indices, the immediate rows, the current constant / bone blocks.
std::unordered_map<uint64_t, uint32_t> s_frameMesh;
std::shared_ptr<std::vector<uint32_t>> s_frameRows;
size_t s_frameRowsHw = 0u;
uint32_t s_frameRowsMesh = engine_gfx::kNone;
uint32_t s_constBlock = engine_gfx::kNone, s_boneBlock = engine_gfx::kNone;

inline uint32_t subOf(const uint8_t *rdram, uint32_t context) { return context + 0x20u + load32(rdram, context + 4u) * 0x40u; }
inline uint32_t gpContext(const uint8_t *rdram, R5900Context *ctx) { return load32(rdram, GPR_U32(ctx, 28) - 0x6EECu); }

inline uint64_t hashWords(const uint8_t *p, size_t bytes)
{
    uint64_t h = 0x9E3779B97F4A7C15ull ^ bytes;
    for (size_t i = 0; i + 8 <= bytes; i += 8)
    {
        uint64_t w;
        std::memcpy(&w, p + i, 8);
        h = (h ^ w) * 0x100000001B3ull;
        h ^= h >> 29;
    }
    return h;
}

const PartCache *partFor(const uint8_t *rdram, uint32_t address, uint32_t qwc)
{
    if (address & 15u || address >= PS2_RAM_SIZE || address + size_t(qwc) * 16u > PS2_RAM_SIZE || !qwc)
        return nullptr;
    const uint64_t hash = hashWords(rdram + address, size_t(qwc) * 16u);
    PartCache &pc = s_partCache[address];
    pc.lastFrame = s_engineFrame;
    if (pc.rows && pc.hash == hash && pc.qwc == qwc)
        return pc.ok ? &pc : nullptr;
    ++s_eng.partDecodes;
    pc = {};
    pc.hash = hash, pc.qwc = qwc, pc.lastFrame = s_engineFrame;
    pc.key = (hash ^ (uint64_t(address) << 32)) | 1u;
    pc.rows = std::make_shared<std::vector<uint32_t>>();
    const auto part = SfexaNative::Detail::decodeVifStream(std::span<const uint8_t>(rdram + address, size_t(qwc) * 16u));
    if (!part)
        return nullptr;
    size_t totalWords = 0u;
    for (const SfexaNative::PxvbBatch &b : part->batches)
    {
        for (const auto &h : b.header)
            totalWords += h.size();
        for (const auto &r : b.rows)
            totalWords += r.size();
    }
    pc.batches.reserve(part->batches.size());
    pc.rows->reserve(totalWords);
    for (const SfexaNative::PxvbBatch &b : part->batches)
    {
        pc.batches.push_back({uint32_t(pc.rows->size() / 4), b.vertexCount});
        for (const auto &h : b.header)
            pc.rows->insert(pc.rows->end(), h.begin(), h.end());
        for (const auto &r : b.rows)
            pc.rows->insert(pc.rows->end(), r.begin(), r.end());
    }
    pc.ok = !pc.batches.empty();
    return pc.ok ? &pc : nullptr;
}

uint32_t frameMesh(uint64_t key, std::shared_ptr<const std::vector<uint32_t>> rows)
{
    const auto it = s_frameMesh.find(key);
    if (it != s_frameMesh.end())
        return it->second;
    engine_gfx::Frame &f = s_builder.frame();
    f.meshes.push_back({key, std::move(rows)});
    return s_frameMesh[key] = uint32_t(f.meshes.size() - 1);
}

// The program's constant rows (kConstRows) / bone rows (0x180..0x1FF) as GPU blocks; a new block only after they
// changed.
uint32_t constBlock()
{
    if (s_constBlock == engine_gfx::kNone)
    {
        std::vector<uint32_t> &c = s_builder.frame().consts;
        s_constBlock = uint32_t(c.size() / 4);
        for (uint16_t r : Gen::kConstRows)
            c.insert(c.end(), s_vu.vu[r], s_vu.vu[r] + 4);
        ++s_eng.constBlocks;
    }
    return s_constBlock;
}

uint32_t boneBlock()
{
    if (s_boneBlock == engine_gfx::kNone)
    {
        std::vector<uint32_t> &c = s_builder.frame().consts;
        s_boneBlock = uint32_t(c.size() / 4);
        c.insert(c.end(), &s_vu.vu[0x180][0], &s_vu.vu[0x200][0]);
        ++s_eng.boneBlocks;
    }
    return s_boneBlock;
}

void constRows(uint32_t slot, const uint8_t *data, uint32_t count)
{
    for (uint32_t i = 0; i < count; ++i)
        std::memcpy(s_vu.vu[(slot + i) & 0x3FFu], data + size_t(i) * 16u, 16);
    const uint32_t end = slot + count;
    // Bone rows 0x180..0x1FF (0x1F0.. are constants too); the constant rows are in 0xDA..0xDB, 0x1F0.., 0x2DA.., 0x3F0..
    if (slot < 0x200u && end > 0x180u)
        s_boneBlock = engine_gfx::kNone;
    for (uint16_t r : Gen::kConstRows)
        if (r >= slot && r < end)
        {
            s_constBlock = engine_gfx::kNone;
            break;
        }
}

struct GsVertex
{
    uint32_t row;  // rows index of the input vertex
    uint8_t group; // output group (0 / 1)
    bool first;    // input vertex 0
};
std::vector<GsVertex> s_gsVerts;

inline uint32_t cornerCode(const GsVertex &a) { return uint32_t(a.group & 1u) | (a.first ? 4u : 0u); }

uint32_t s_curEngineMeta = engine_gfx::kNone;
uint32_t s_lastEngineMetaPack = 0u;
uint32_t s_lastEngineMetaIdx = engine_gfx::kNone;

// One prim segment of a batch: the GS vertices it kicks, as GPU corners in list order, and one mesh draw.
void meshSegment(const Gen::Segment &sg, const Gen::Program *p, uint32_t mesh, uint32_t hdrIndex, uint32_t count,
                 const uint32_t *tag)
{
    if ((tag[1] >> 26) & 3u)
    {
        ++s_eng.nonPacked;
        return;
    }
    const bool pre = (tag[1] >> 14) & 1u;
    const uint64_t primValue = pre ? (tag[1] >> 15) & 0x7FFu : s_prim;
    if (pre)
        s_prim = primValue, s_builder.primitive(primValue);
    const uint32_t type = uint32_t(primValue & 7u);
    if (type == 7u || !count)
        return;
    if (uint32_t(sg.outputs) * sg.gsVertices > 2u || !sg.outputs || !sg.gsVertices)
    {
        ++s_eng.badSegment;
        return;
    }
    engine_gfx::MeshDraw md;
    md.mesh = mesh;
    for (uint32_t kk = 0; kk < sg.outputs; ++kk)
        for (uint32_t j = 0; j < sg.gsVertices; ++j)
            md.fns[kk + j][0] = sg.fn[kk][j].first, md.fns[kk + j][1] = sg.fn[kk][j].other;
    if (sg.outputs * sg.gsVertices == 1)
        md.fns[1][0] = md.fns[0][0], md.fns[1][1] = md.fns[0][1];
    // The GS vertex sequence the program kicks.
    s_gsVerts.clear();
    const uint32_t groups = sg.order == Gen::Order::Each ? count * sg.outputs : (count ? 2 * (count - 1) : 0);
    const size_t wantGsVerts = std::max<size_t>(256u, size_t(groups) * sg.gsVertices);
    if (s_gsVerts.capacity() < wantGsVerts)
        s_gsVerts.reserve(wantGsVerts);
    for (uint32_t g = 0; g < groups; ++g)
    {
        uint32_t v, kk;
        if (sg.order == Gen::Order::Each)
            v = g / sg.outputs, kk = g % sg.outputs;
        else
            v = (g & 1) ? g / 2 : g / 2 + 1, kk = 0;
        for (uint32_t j = 0; j < sg.gsVertices; ++j)
            s_gsVerts.push_back({hdrIndex + 2 + v * sg.stride, uint8_t(kk + j), v == 0});
    }
    const uint32_t n = uint32_t(s_gsVerts.size());
    std::vector<engine_gfx::Corner> &corners = s_builder.frame().corners;
    const uint32_t first = uint32_t(corners.size());
    uint32_t expectedCorners = 0u;
    switch (type)
    {
    case 0: expectedCorners = n; break;
    case 1:
    case 2: expectedCorners = n & ~1u; break;
    case 3: expectedCorners = (n / 3u) * 3u; break;
    case 4:
    case 5: expectedCorners = n >= 3u ? (n - 2u) * 3u : 0u; break;
    case 6: expectedCorners = (n / 2u) * 6u; break;
    default: return;
    }
    if (expectedCorners > 0u)
    {
        const size_t need = size_t(first) + expectedCorners;
        if (need > corners.capacity())
            corners.reserve(std::max(need, corners.capacity() + corners.capacity() / 2u));
    }
    auto put = [&](const GsVertex &a) { corners.push_back({a.row, a.row, hdrIndex, cornerCode(a)}); };
    engine_gfx::Topology topo = engine_gfx::Topology::Triangles;
    switch (type)
    {
    case 0:
        topo = engine_gfx::Topology::Points;
        for (uint32_t i = 0; i < n; ++i)
            put(s_gsVerts[i]);
        break;
    case 1:
        topo = engine_gfx::Topology::Lines;
        for (uint32_t i = 0; i + 1 < n; i += 2)
            put(s_gsVerts[i]), put(s_gsVerts[i + 1]);
        break;
    case 2:
        topo = engine_gfx::Topology::Lines;
        for (uint32_t i = 0; i + 1 < n; ++i)
            put(s_gsVerts[i]), put(s_gsVerts[i + 1]);
        break;
    case 3:
        for (uint32_t i = 0; i + 2 < n; i += 3)
            put(s_gsVerts[i]), put(s_gsVerts[i + 1]), put(s_gsVerts[i + 2]);
        break;
    case 4:
        // Strip: odd triangles with their first two vertices swapped, so every triangle has the same facing rule.
        for (uint32_t k = 0; k + 2 < n; ++k)
            if (k & 1u)
                put(s_gsVerts[k + 1]), put(s_gsVerts[k]), put(s_gsVerts[k + 2]);
            else
                put(s_gsVerts[k]), put(s_gsVerts[k + 1]), put(s_gsVerts[k + 2]);
        break;
    case 5:
        for (uint32_t k = 0; k + 2 < n; ++k)
            put(s_gsVerts[0]), put(s_gsVerts[k + 1]), put(s_gsVerts[k + 2]);
        break;
    case 6:
        // Sprite (a, b): two triangles; x / y (and u / v) of each corner from a or b, the rest from b.
        for (uint32_t i = 0; i + 1 < n; i += 2)
        {
            const GsVertex &a = s_gsVerts[i], &b = s_gsVerts[i + 1];
            const uint32_t base = 16u | (a.group & 1u) | ((b.group & 1u) << 1) | (a.first ? 4u : 0u) | (b.first ? 8u : 0u);
            const engine_gfx::Corner ca{a.row, b.row, hdrIndex, base}, cc{a.row, b.row, hdrIndex, base | 32u},
                cd{a.row, b.row, hdrIndex, base | 64u}, cb{a.row, b.row, hdrIndex, base | 96u};
            corners.push_back(ca), corners.push_back(cc), corners.push_back(cd);
            corners.push_back(cc), corners.push_back(cb), corners.push_back(cd);
        }
        break;
    default:
        return;
    }
    const uint32_t made = uint32_t(corners.size()) - first;
    if (!made)
        return;
    // The program's back-face rule (ADC when cross.z of the kicked triangle times -c is positive, c = row 0x1FA.z).
    if (p->adc && type >= 3u && type <= 5u)
    {
        const float c = cullRow();
        md.cull = c > 0.0f ? 2u : c < 0.0f ? 1u : 0u;
    }
    md.consts = constBlock();
    md.bones = p->bones ? boneBlock() : md.consts;
    md.engineMeta = s_curEngineMeta;
    // The widened main camera's viewport (sfexa_side_camera.cpp; scale in row 0x2DA x / y, offset in row
    // 0x2DB x / y): its x covers the full expanded width (e.g. 614, 684, 910, 1366).
    const float targetW = ps2_host_menu::expandedWidth();
    const float targetSide = (targetW - 512.0f) * 0.5f;
    const bool wide = targetSide > 0.0f &&
                      std::fabs(asFloat(s_vu.vu[0x2DA][0]) - targetW * 0.5f) < 0.5f &&
                      std::fabs(asFloat(s_vu.vu[0x2DA][1]) + 208.0f) < 0.5f;
    s_builder.meshDraw(topo, md, first, made, wide);
    ++s_eng.meshDraws;
    s_eng.corners += made;
}

void applyEngineGifReg(uint8_t reg, uint64_t val)
{
    static uint32_t s_unhandledPrints = 0;
    constexpr bool s_logAll = false;
    if (s_logAll)
    {
        static uint32_t s_logPrints = 0;
        if (s_logPrints < 64u)
        {
            ++s_logPrints;
            std::fprintf(stderr, "[engine:vustate] reg 0x%02x val 0x%016llx\n", unsigned(reg), (unsigned long long)val);
        }
    }
    switch (reg)
    {
    case 0x00u: // PRIM
        s_builder.primitive(val);
        break;
    case 0x08u: // CLAMP_1
    case 0x09u: // CLAMP_2
        s_builder.wrap(reg - 0x08u, uint32_t(val & 3u), uint32_t((val >> 2) & 3u));
        break;
    case 0x1Bu: // PRMODE
        s_builder.attributes(uint32_t(val));
        break;
    case 0x3Du: // FOGCOL
        s_builder.fogColor(uint32_t(val & 0xFFu), uint32_t((val >> 8) & 0xFFu), uint32_t((val >> 16) & 0xFFu));
        break;
    case 0x3Fu: // TEXFLUSH
        break;
    case 0x42u: // ALPHA_1
    case 0x43u: // ALPHA_2
        s_builder.blend(reg - 0x42u, uint32_t(val & 3u), uint32_t((val >> 2) & 3u),
                        uint32_t((val >> 4) & 3u), uint32_t((val >> 6) & 3u), uint32_t((val >> 32) & 0xFFu));
        break;
    case 0x4Au: // FBA_1
    case 0x4Bu: // FBA_2
        s_builder.markWrites((val & 1u) != 0);
        break;
    default:
        ++s_eng.stateRows;
        if (s_unhandledPrints < 32u)
        {
            ++s_unhandledPrints;
            std::fprintf(stderr, "[engine:vustate] unhandled reg 0x%02x val 0x%016llx\n", unsigned(reg), (unsigned long long)val);
        }
        break;
    }
}

void applyEngineGifRows(const uint32_t (*rows)[4], uint32_t qwords)
{
    uint32_t pos = 0;
    while (pos < qwords)
    {
        const uint32_t *tag = rows[pos++];
        const uint32_t nloop = tag[0] & 0x7FFFu;
        const uint32_t flg = (tag[1] >> 26) & 3u;
        uint32_t nreg = tag[1] >> 28;
        if (!nreg)
            nreg = 16u;
        if (flg != 0u)
        {
            ++s_eng.stateRows;
            return;
        }
        const uint64_t regs = uint64_t(tag[2]) | (uint64_t(tag[3]) << 32);
        for (uint32_t l = 0; l < nloop; ++l)
        {
            for (uint32_t r = 0; r < nreg; ++r)
            {
                if (pos >= qwords)
                    return;
                const uint32_t *q = rows[pos++];
                const uint32_t desc = uint32_t((regs >> (r * 4u)) & 0xFu);
                if (desc == 0xEu) // A+D
                {
                    const uint64_t val = uint64_t(q[0]) | (uint64_t(q[1]) << 32);
                    applyEngineGifReg(uint8_t(q[2] & 0xFFu), val);
                }
                else if (desc == 0x0u) // PRIM
                {
                    applyEngineGifReg(0x00u, uint64_t(q[0]) | (uint64_t(q[1]) << 32));
                }
            }
        }
    }
}

void applyEngineVuState(uint32_t row)
{
    std::vector<uint32_t> words;
    if (row == 0xdeu && s_vu.vu[0xdeu][0] == 0u && (s_vu.vu[0x1f9u][2] & 0xFFu) == 0x1Bu)
    {
        // Two-pass VU1 programs synthesize the pass-2 state packet at VU row 0xde from 0x1f8/0x1f9.y
        // (Context 1 PRMODE, e.g. 0x278) during their VU1 setup; apply it directly when 0xde was not uploaded.
        applyEngineGifReg(0x1Bu, uint64_t(s_vu.vu[0x1f9u][1]));
        return;
    }
    if (!vuPacket(row, words) || words.size() < 4u)
    {
        ++s_eng.stateRows;
        return;
    }
    applyEngineGifRows(reinterpret_cast<const uint32_t (*)[4]>(words.data()), uint32_t(words.size() / 4u));
}

// One batch of the bound program: header + rows at `hdrIndex` of mesh `mesh` (host copy at `hdr`).
void meshBatch(uint32_t mesh, uint32_t hdrIndex, const uint32_t (*hdr)[4])
{
    ++s_eng.batches;
    const Gen::Program *p = s_vu.bound;
    if (!p)
    {
        ++s_eng.noProgram;
        return;
    }
    const Gen::Variant *variant = nullptr;
    for (uint32_t i = 0; i < p->variantCount && !variant; ++i)
        if (p->variants[i].cond(s_vu.vu))
            variant = &p->variants[i];
    if (!variant)
    {
        ++s_eng.noVariant;
        return;
    }
    const uint32_t count = hdr[0][0] & 0xFFFFu;
    for (uint32_t k = 0; k < variant->packetCount; ++k)
    {
        const Gen::Packet &pk = variant->packets[k];
        if (pk.stateRow)
        {
            applyEngineVuState(pk.stateRow);
            continue;
        }
        uint32_t out[16][4];
        for (uint32_t s = 0; s < pk.segmentCount; ++s)
        {
            const Gen::Segment &sg = pk.segments[s];
            sg.rows(s_vu.vu, hdr, out);
            if (!sg.prim)
            {
                applyEngineGifRows(out, sg.rowCount);
                continue;
            }
            meshSegment(sg, p, mesh, hdrIndex, count, out[0]);
        }
    }
}

inline uint32_t packEngineDrawMeta()
{
    if (!sfexa_engine_hooks::isCaptureActive())
        return 0u;
    const uint32_t mi = sfexa_engine_hooks::currentModelIndex();
    const uint32_t mt = sfexa_engine_hooks::currentMaterialIndex();
    const uint32_t m14 = (mi < 16383u) ? (mi + 1u) : 0u;
    const uint32_t t14 = (mt < 16383u) ? (mt + 1u) : 0u;
    const uint32_t cls = uint32_t(sfexa_engine_hooks::currentObjectClass()) & 0xFu;
    return (m14 & 0x3FFFu) | ((t14 & 0x3FFFu) << 14u) | (cls << 28u);
}

inline uint8_t currentEntryPhase()
{
    return uint8_t(sfexa_engine_hooks::currentLightPhase());
}

std::unordered_map<uint64_t, uint16_t> s_rmvSubmeshCounters;

uint32_t resolveEngineDrawMeta(uint32_t pack, uint8_t entryPhase)
{
    if (!pack || !sfexa_pt_scene::captureNeeded())
        return engine_gfx::kNone;
    const bool trackSubmesh = sfexa_pt_scene::enabled() || sfexa_pt_scene::rmvActive() || sfexa_pt_scene::interpActive() ||
                              (ps2_host_menu::tessellationMode().load(std::memory_order_relaxed) > 0);
    if (!trackSubmesh && pack == s_lastEngineMetaPack && s_lastEngineMetaIdx != engine_gfx::kNone)
        return s_lastEngineMetaIdx;

    const auto &hm = sfexa_engine_hooks::activeMetadataFrame();
    const uint32_t m14 = pack & 0x3FFFu;
    const uint32_t t14 = (pack >> 14u) & 0x3FFFu;
    const uint8_t fallbackCls = uint8_t((pack >> 28u) & 0xFu);

    engine_gfx::PtEngineDrawMeta out{};
    out.objectClass = fallbackCls;
    out.renderPhase = entryPhase;
    uint32_t sem = 0u;
    if (m14 > 0u && (m14 - 1u) < hm.models.size())
    {
        const auto &md = hm.models[m14 - 1u];
        out.hasModel = 1u;
        out.modelInst = md.modelInst;
        out.nodePtr = md.nodePtr;
        out.pxgbNameHash = md.pxgbNameHash;
        out.nodeFlags = md.nodeFlags;
        out.bucketId = md.bucketId;
        out.isRoomFade = md.isRoomFade;
        out.roomFadeAlpha = md.roomFadeAlpha;
        out.vu1MulAlpha = md.vu1MulAlpha;
        out.objectClass = uint8_t(md.objectClass);
        out.billboardMode = md.billboardMode;
        if (out.renderPhase == 0u)
            out.renderPhase = uint8_t(md.phase);
        out.isSkinned = md.isSkinned;
        out.hasWorldMat = md.hasWorldMat;
        auto hasAsciiCi = [](const char *hay, const char *needle) -> bool {
            if (!hay || !needle || !*needle)
                return false;
            const size_t nlen = std::strlen(needle);
            for (const char *p = hay; *p; ++p)
            {
                size_t k = 0u;
                while (k < nlen && p[k])
                {
                    char a = p[k], b = needle[k];
                    if (a >= 'A' && a <= 'Z') a = char(a - 'A' + 'a');
                    if (b >= 'A' && b <= 'Z') b = char(b - 'A' + 'a');
                    if (a != b) break;
                    ++k;
                }
                if (k == nlen)
                    return true;
            }
            return false;
        };
        if (hasAsciiCi(md.nodeName, "enkei"))
            out.isDistantScenery = 1u;
        if (hasAsciiCi(md.nodeName, "roof"))
            sem |= engine_gfx::pt_sem::kRoof;
        if (hasAsciiCi(md.nodeName, "kabe"))
            sem |= engine_gfx::pt_sem::kWall;
        if (hasAsciiCi(md.nodeName, "yuka"))
            sem |= engine_gfx::pt_sem::kFloor;
        if (md.isRoomFade != 0u || (md.nodeFlags & 0x1000u) != 0u)
            sem |= engine_gfx::pt_sem::kRoomFade;
        if ((md.nodeFlags & 0x4000u) != 0u)
            sem |= engine_gfx::pt_sem::kNodeHidden;
        if (md.isActorAlly != 0u)
            sem |= engine_gfx::pt_sem::kActorAlly;
        if (md.hasWorldMat)
            std::memcpy(out.worldMat, md.worldMat, sizeof(out.worldMat));
        out.boneOffset = md.boneOffset;
        out.boneCount = md.boneCount;
        if (trackSubmesh)
        {
            const uint64_t instNodeKey = (uint64_t(out.modelInst) << 32u) | uint64_t(out.nodePtr);
            out.submeshIdx = s_rmvSubmeshCounters[instNodeKey]++;
        }
    }
    if (t14 > 0u && (t14 - 1u) < hm.materials.size())
    {
        const auto &mr = hm.materials[t14 - 1u];
        out.hasMaterial = 1u;
        std::memcpy(out.matName, mr.name, sizeof(out.matName));
        out.matName[sizeof(out.matName) - 1u] = '\0';
        out.matFlags = mr.matFlags;
        out.emissiveRgb[0] = mr.emissiveRgb[0];
        out.emissiveRgb[1] = mr.emissiveRgb[1];
        out.emissiveRgb[2] = mr.emissiveRgb[2];
        out.hasUvScroll = mr.hasUvScroll;
        out.hasEnvMap = mr.hasEnvMap;
        out.texGenMode = mr.texGenMode;
        out.texBankId = mr.texBankId;
        out.texIdx = mr.texIdx;
        if (mr.hasUvScroll != 0u)
            sem |= engine_gfx::pt_sem::kUvScroll;
    }
    out.semanticBits = sem & ~engine_gfx::pt_sem::kSamplerMask;
    auto &vec = s_builder.frame().pt.drawMeta;
    const uint32_t idx = uint32_t(vec.size());
    vec.push_back(out);
    s_lastEngineMetaPack = pack;
    s_lastEngineMetaIdx = idx;
    return idx;
}

void engineFrameStart()
{
    ++s_engineFrame;
    s_frameMesh.clear();
    if (s_frameRows)
    {
        constexpr size_t kMaxFrameRowsHw = 4u * 1024u * 1024u; // 16 MB ceiling
        const size_t prevNeed = std::min(kMaxFrameRowsHw, s_frameRows->size() + s_frameRows->size() / 8u);
        if (prevNeed > s_frameRowsHw)
            s_frameRowsHw = prevNeed;
        else if ((s_engineFrame % 300u) == 0u)
            s_frameRowsHw = std::max(prevNeed, (s_frameRowsHw * 7u) / 8u);
    }
    s_frameRows = std::make_shared<std::vector<uint32_t>>();
    if (s_frameRowsHw > 0u)
        s_frameRows->reserve(s_frameRowsHw);
    s_frameRowsMesh = engine_gfx::kNone;
    s_constBlock = s_boneBlock = engine_gfx::kNone;
    s_curEngineMeta = engine_gfx::kNone;
    s_lastEngineMetaPack = 0u;
    s_lastEngineMetaIdx = engine_gfx::kNone;
    if (!s_rmvSubmeshCounters.empty())
        s_rmvSubmeshCounters.clear();
    if (s_engineFrame % 600u == 0u)
        for (auto it = s_partCache.begin(); it != s_partCache.end();)
            if (s_engineFrame - it->second.lastFrame > 600u)
                it = s_partCache.erase(it);
            else
                ++it;
}

void engineTranslate(const uint8_t *rdram, const std::vector<Entry> &entries)
{
    // Always track lightweight draw phases for BOTH Classic Geo and Geo RT (Frame::phaseRanges, 0.00 ms overhead).
    const bool trackPhases = true;
    s_builder.setTrackPhases(trackPhases);
    engineFrameStart();
    for (const Entry &e : entries)
    {
        ++s_stats.entries;
        if (e.kind != Kind::Sprite && e.kind != Kind::Rows)
            s_builder.worldOverlay(false);
        switch (e.kind)
        {
        case Kind::Program:
            ++s_stats.programs;
            s_vu.bound = findProgram(e.address);
            s_vu.program = s_vu.bound ? s_vu.bound->packet : e.address;
            if (!s_vu.bound && e.address != sfexa_region::addr(0x357F00u))
                ++s_stats.unknownPrograms, s_unknownProgram = e.address;
            break;
        case Kind::Consts:
            ++s_eng.consts;
            constRows(e.address, e.bytes.data(), e.qwc);
            break;
        case Kind::Setup:
            ++s_eng.setups;
            if (s_vu.bound && s_vu.bound->setupKick)
                s_builder.setupAttributes(); // the program's setup kicks the attributes block of 0x1A7A60
            break;
        case Kind::Part:
        {
            ++s_eng.parts;
            const PartCache *pc = partFor(rdram, e.address, e.qwc);
            if (!pc)
            {
                ++s_eng.partFails;
                break;
            }
            if (trackPhases)
                s_builder.setDrawPhase(e.phase);
            s_curEngineMeta = resolveEngineDrawMeta(e.pending, e.phase);
            const uint32_t mesh = frameMesh(pc->key, pc->rows);
            for (const PartCache::Batch &b : pc->batches)
                meshBatch(mesh, b.offset, reinterpret_cast<const uint32_t (*)[4]>(pc->rows->data() + size_t(b.offset) * 4));
            s_curEngineMeta = engine_gfx::kNone;
            break;
        }
        case Kind::Batch:
        {
            if (s_frameRowsMesh == engine_gfx::kNone)
                s_frameRowsMesh = frameMesh(0, s_frameRows);
            const uint32_t at = uint32_t(s_frameRows->size() / 4);
            const uint32_t *w = reinterpret_cast<const uint32_t *>(e.bytes.data());
            s_frameRows->insert(s_frameRows->end(), w, w + e.bytes.size() / 4);
            if (trackPhases)
                s_builder.setDrawPhase(e.phase);
            s_curEngineMeta = resolveEngineDrawMeta(e.pending, e.phase);
            meshBatch(s_frameRowsMesh, at, reinterpret_cast<const uint32_t (*)[4]>(e.bytes.data()));
            s_curEngineMeta = engine_gfx::kNone;
            break;
        }
        case Kind::Direct:
            // A block of no typed engine call: the boot's register setup (COLCLAMP, PABE, PRMODECONT, all at their
            // defaults). Counted, not read.
            ++s_untypedBlocks;
            break;
        case Kind::Sprite:
            if (trackPhases)
                s_builder.setDrawPhase(e.phase);
            s_builder.worldOverlay((e.pending & kWorldOverlay) != 0, unpackOverlayAnchor(e.pending));
            if (const ScreenRecord *r = screenRecord(e.address); r && e.bytes.size() >= r->perVertex * r->vertices * 16u)
                s_builder.screenRows(r->prim, r->perVertex == 3u ? SfexaEngine::Builder::Rows::StRgbaXyz : SfexaEngine::Builder::Rows::RgbaXyz,
                                     reinterpret_cast<const uint32_t (*)[4]>(e.bytes.data()), r->vertices);
            break;
        case Kind::Rows:
        {
            if (trackPhases)
                s_builder.setDrawPhase(e.phase);
            const uint32_t per = (e.pending >> 8) & 0xFFu;
            s_builder.worldOverlay((e.pending & kWorldOverlay) != 0, unpackOverlayAnchor(e.pending));
            if (per && e.qwc)
            {
                if (e.bytes.size() >= size_t(e.qwc) * 16u)
                    s_builder.screenRows(e.pending & 0xFFu, per == 3u ? SfexaEngine::Builder::Rows::StRgbaXyz : SfexaEngine::Builder::Rows::RgbaXyz,
                                         reinterpret_cast<const uint32_t (*)[4]>(e.bytes.data()), e.qwc / per);
                else if (e.address < PS2_RAM_SIZE && e.address + e.qwc * 16u <= PS2_RAM_SIZE)
                    s_builder.screenRows(e.pending & 0xFFu, per == 3u ? SfexaEngine::Builder::Rows::StRgbaXyz : SfexaEngine::Builder::Rows::RgbaXyz,
                                         reinterpret_cast<const uint32_t (*)[4]>(rdram + e.address), e.qwc / per);
            }
            break;
        }
        case Kind::Call:
            if (e.address >= s_bodyBegin && e.address < s_bodyEnd)
                ++s_stats.bodyCalls;
            else
                ++s_uploadChains; // image transfers only (textures come from the engine's records)
            break;
        case Kind::Vif:
            ++s_eng.skippedVif; // its content came through the typed calls above
            break;
        case Kind::Texture:
        {
            SfexaEngine::BindArgs args;
            uint64_t value = 0;
            if (e.bytes.size() >= sizeof(args) + 8)
            {
                std::memcpy(&args, e.bytes.data(), sizeof(args));
                std::memcpy(&value, e.bytes.data() + sizeof(args), 8);
            }
            s_builder.bindTexture(e.qwc, e.pending, e.address, value, args);
            break;
        }
        case Kind::Upload:
        {
            uint64_t g = 0;
            if (e.bytes.empty()) // a list transfer: its pixels as they are at the kick
                g = s_builder.recordUpload(e.address, e.pending != 0, e.qwc);
            else
                std::memcpy(&g, e.bytes.data(), std::min<size_t>(e.bytes.size(), 8));
            s_builder.replayUpload(e.address, g);
            break;
        }
        case Kind::Target:
        {
            uint64_t value = 0;
            std::memcpy(&value, e.bytes.data(), std::min<size_t>(e.bytes.size(), 8));
            s_builder.setTarget(e.qwc, value, e.pending != 0);
            break;
        }
        case Kind::State:
        {
            uint32_t a[6] = {};
            std::memcpy(a, e.bytes.data(), std::min<size_t>(e.bytes.size(), sizeof(a)));
            switch (e.address)
            {
            case kStateDefaults: s_builder.restoreDefaults(); break;
            case kStateDepth: s_builder.depth(a[0] & 1u, a[1] & 0xFFu, a[2] & 1u); break;
            case kStateDepthBoth: s_builder.depth(2u, a[0] & 0xFFu, a[1] & 1u); break;
            case kStateBlend: s_builder.blend(a[0] & 1u, a[1], a[2], a[3], a[4], a[5]); break;
            case kStateBlendPreset: s_builder.blendPreset(a[0] & 1u, a[1]); break;
            case kStateBlendPresetBoth: s_builder.blendPreset(2u, a[0]); break;
            case kStateAlphaTest: s_builder.alphaTest(a[0] & 1u, a[1] != 0, a[2] & 0xFFu, a[3] & 0xFFFFu, a[4] & 0xFFu); break;
            case kStateDestAlpha: s_builder.markTest(a[0] & 1u, a[1] != 0, a[2]); break;
            case kStateAlphaForce: s_builder.markWrites(a[0] & 1u); break;
            case kStateFogColor: s_builder.fogColor(a[0], a[1], a[2]); break;
            case kStateScissor: s_builder.scissor(a[0] & 1u, a[1] & 0xFFFFu, a[2] & 0xFFFFu, a[3] & 0xFFFFu, a[4] & 0xFFFFu); break;
            case kStateWrap: s_builder.wrap(a[0] & 1u, a[1], a[2]); break;
            case kStateColorWrite: s_builder.colorWrite(a[0] & 1u, a[1], a[2], a[3], a[4]); break;
            case kStateColorWriteBoth: s_builder.colorWrite(2u, a[0], a[1], a[2], a[3]); break;
            case kStateAttr: s_builder.attributes(a[0]); break;
            case kStateMaterialAttr: s_builder.materialAttributes(a[0]); break;
            default: break;
            }
            break;
        }
        }
    }
}

void engineReport()
{
    const engine_gfx::Stats r = engine_gfx::stats();
    std::fprintf(stderr,
                 "[engine:mesh] calls: consts %llu setups %llu parts %llu (decoded %llu, failed %llu, cached %zu) batches %llu "
                 "(header mismatch %llu, stray ends %llu); typed-away VIF refs %llu; no program %llu no variant %llu bad segment %llu "
                 "non-packed %llu; mesh draws %llu corners %llu const blocks %llu bone blocks %llu chain programs %llu; renderer: "
                 "mesh draws %llu, mesh uploads %llu (%.1f MB), no pipeline %llu\n",
                 (unsigned long long)s_eng.consts, (unsigned long long)s_eng.setups, (unsigned long long)s_eng.parts,
                 (unsigned long long)s_eng.partDecodes, (unsigned long long)s_eng.partFails, s_partCache.size(),
                 (unsigned long long)s_eng.batches, (unsigned long long)s_eng.batchMismatch, (unsigned long long)s_eng.strayEnds,
                 (unsigned long long)s_eng.skippedVif, (unsigned long long)s_eng.noProgram, (unsigned long long)s_eng.noVariant,
                 (unsigned long long)s_eng.badSegment, (unsigned long long)s_eng.nonPacked, (unsigned long long)s_eng.meshDraws,
                 (unsigned long long)s_eng.corners, (unsigned long long)s_eng.constBlocks, (unsigned long long)s_eng.boneBlocks,
                 (unsigned long long)s_engineChainPrograms, (unsigned long long)r.meshDraws, (unsigned long long)r.meshUploads,
                 double(r.meshBytes) / 1048576.0, (unsigned long long)r.noMeshPipeline);
    std::fprintf(stderr, "[engine:mesh] sources: scratchpad %llu, unreadable %llu; program state packets not read %llu\n",
                 (unsigned long long)s_eng.scratchSource, (unsigned long long)s_eng.badSource, (unsigned long long)s_eng.stateRows);
    std::fprintf(stderr, "[engine:state] TEXFLUSH-only blocks %llu, upload chains %llu, untyped blocks %llu\n",
                 (unsigned long long)s_flushBlocks, (unsigned long long)s_uploadChains, (unsigned long long)s_untypedBlocks);
    std::fprintf(stderr, "[engine:state] A+D blocks of typed engine calls not read: %llu\n", (unsigned long long)s_typedBlocks);
}

// Unwind-safe trampoline return pad for hooks with post-call epilogues (A1-P1-07).
// Works identically under fiber scheduling and non-fiber unwind/resume (PS2X_EE_FIBERS=0 / Linux).
enum class NativeEpKind : uint8_t
{
    NodeTarget = 0,
    SampleTarget = 1,
    ShadowPalette = 2,
    GlowPass = 3,
    ExplicitBind = 4,
    WorldOverlay3D = 5,
    WorldOverlay = 6,
    Producer = 7,
};

struct NativeFrame
{
    uint32_t ra = 0u;
    uint32_t a0 = 0u;
    uint32_t a1 = 0u;
    uint32_t a2 = 0u;
    uint32_t a3 = 0u;
    uint32_t savedOutlineBits = 0u;
    uint32_t prevBaseCount = 0u;
    uint8_t kind = 0u;
    uint8_t flags = 0u;
};

constexpr uint32_t kNativeReturnPad = sfexa_region::addr(0x1B6D34u);
std::vector<NativeFrame> s_nativeFrames;

void finishNativeFrame(uint8_t *rdram, R5900Context *ctx)
{
    const NativeFrame f = s_nativeFrames.back();
    s_nativeFrames.pop_back();
    switch (static_cast<NativeEpKind>(f.kind))
    {
    case NativeEpKind::NodeTarget:
    {
        const uint32_t desc = f.a0 & 0x1FFFFFFFu;
        if (desc + 8u <= PS2_RAM_SIZE)
            s_builder.nodeTarget(load64(rdram, desc), f.a1 & 0x1FFFFFFFu, f.a2, f.a3 & 63u);
        break;
    }
    case NativeEpKind::SampleTarget:
        s_sampleTarget = {};
        break;
    case NativeEpKind::ShadowPalette:
        if ((f.flags & 1u) != 0u && rdram)
            std::memcpy(rdram + (kOutlineWidthAddr & PS2_RAM_MASK & ~3u), &f.savedOutlineBits, 4);
        s_shadowPalette = 0u;
        break;
    case NativeEpKind::GlowPass:
        if (s_glowPass > 0)
            --s_glowPass;
        break;
    case NativeEpKind::ExplicitBind:
        s_explicitBind = {};
        break;
    case NativeEpKind::WorldOverlay3D:
        s_worldOverlay = (f.flags & 1u) != 0u;
        s_overlay3dHook = (f.flags & 2u) != 0u;
        s_overlay3dBaseCount = f.prevBaseCount;
        break;
    case NativeEpKind::WorldOverlay:
        s_worldOverlay = (f.flags & 1u) != 0u;
        break;
    case NativeEpKind::Producer:
        if ((f.flags & 1u) != 0u)
            s_producer = 0u;
        if ((f.flags & 2u) != 0u)
            s_producer2 = 0u;
        break;
    }
    ctx->pc = f.ra;
}

void nativeReturnPad(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (s_nativeFrames.empty())
    {
        std::fprintf(stderr, "[engine:native] return pad without active frame\n");
        runtime->requestStop();
        return;
    }
    finishNativeFrame(rdram, ctx);
}

void callNativeFramed(PS2Runtime::RecompiledFunction orig, NativeFrame frame, uint8_t *rdram, R5900Context *ctx,
                      PS2Runtime *runtime)
{
    frame.ra = GPR_U32(ctx, 31);
    s_nativeFrames.push_back(frame);
    const size_t depth = s_nativeFrames.size();
    SET_GPR_U32(ctx, 31, kNativeReturnPad);
    orig(rdram, ctx, runtime);
    if (ctx->pc == kNativeReturnPad && s_nativeFrames.size() == depth)
        finishNativeFrame(rdram, ctx);
}

void nativeTrampStateIo(ps2x::StateIo &s)
{
    uint32_t version = 2u;
    s.io(version);
    if (s.failed())
        return;
    if (version != 1u && version != 2u)
    {
        s.fail();
        return;
    }
    uint32_t count = static_cast<uint32_t>(s_nativeFrames.size());
    s.io(count);
    if (s.failed())
        return;
    if (count > 128u)
    {
        s.fail();
        return;
    }
    if (s.loading())
        s_nativeFrames.resize(count);
    for (uint32_t i = 0u; i < count && !s.failed(); ++i)
    {
        auto &f = s_nativeFrames[i];
        s.io(f.ra), s.io(f.a0), s.io(f.a1), s.io(f.a2), s.io(f.a3);
        s.io(f.savedOutlineBits), s.io(f.prevBaseCount), s.io(f.kind), s.io(f.flags);
    }
    uint8_t overlay = s_worldOverlay ? 1u : 0u;
    uint8_t overlay3d = s_overlay3dHook ? 1u : 0u;
    s.io(s_glowPass), s.io(s_shadowPalette), s.io(overlay), s.io(overlay3d), s.io(s_overlay3dBaseCount);
    if (s.loading() && !s.failed())
    {
        s_worldOverlay = overlay != 0u;
        s_overlay3dHook = overlay3d != 0u;
    }
    if (version >= 2u && !s.failed())
    {
        uint8_t sampleSet = s_sampleTarget.set ? 1u : 0u;
        uint8_t explicitSet = s_explicitBind.set ? 1u : 0u;
        s.io(s_sampleTarget.value);
        s.io(s_sampleTarget.args.texFunc), s.io(s_sampleTarget.args.linear);
        s.io(s_sampleTarget.args.widthLog2), s.io(s_sampleTarget.args.heightLog2), s.io(s_sampleTarget.args.format);
        s.io(sampleSet);
        s.io(s_explicitBind.args.texFunc), s.io(s_explicitBind.args.linear);
        s.io(s_explicitBind.args.widthLog2), s.io(s_explicitBind.args.heightLog2), s.io(s_explicitBind.args.format);
        s.io(explicitSet);
        s.io(s_producer), s.io(s_producer2);
        if (s.loading() && !s.failed())
        {
            s_sampleTarget.set = sampleSet != 0u;
            s_explicitBind.set = explicitSet != 0u;
        }
    }
}

// The engine calls, recorded into the list of the buffer they write.
template <int Index>
void engineHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc == kEngineHookAddress[Index])
    {
        const uint32_t a0 = GPR_U32(ctx, 4), a1 = GPR_U32(ctx, 5), a2 = GPR_U32(ctx, 6), a3 = GPR_U32(ctx, 7);
        // Source rows in main RAM (any segment mirror) or the scratchpad (bone palettes are built there).
        auto rowsAt = [&](uint32_t address, uint32_t rows, std::vector<uint8_t> &out)
        {
            const size_t bytes = size_t(rows) * 16u;
            if (ps2IsScratchpadAddress(address))
            {
                const uint32_t off = ps2ScratchpadOffset(address);
                const uint8_t *spr = ps2GetScratchpadHostPtr();
                if (!spr || off + bytes > PS2_SCRATCHPAD_SIZE)
                {
                    ++s_eng.badSource;
                    return false;
                }
                out.assign(spr + off, spr + off + bytes);
                ++s_eng.scratchSource;
                return true;
            }
            const uint32_t phys = address & 0x1FFFFFFFu;
            if (phys >= PS2_RAM_SIZE || phys + bytes > PS2_RAM_SIZE)
            {
                ++s_eng.badSource;
                return false;
            }
            out.assign(rdram + phys, rdram + phys + bytes);
            return true;
        };
        if constexpr (Index == 0) // constants
        {
            Entry e{Kind::Consts, a1 & 0x3FFu, a3 & 0x3FFu, 0, {}};
            if (e.qwc && rowsAt(a2, e.qwc, e.bytes))
                s_lists[subOf(rdram, a0)].push_back(std::move(e));
        }
        else if constexpr (Index == 1) // matrix
        {
            Entry e{Kind::Consts, 0x1FCu, 4u, 0, {}};
            if (rowsAt(a0, 4, e.bytes))
                s_lists[subOf(rdram, gpContext(rdram, ctx))].push_back(std::move(e));
        }
        else if constexpr (Index == 2 || Index == 3) // draw start
            s_lists[subOf(rdram, Index == 2 ? a0 : gpContext(rdram, ctx))].push_back({Kind::Setup, 0, 0, 0, {}});
        else if constexpr (Index == 4) // part
        {
            if (a3 & 1u)
                s_lists[subOf(rdram, a0)].push_back({Kind::Part, a1, a2 & 0xFFFFu, packEngineDrawMeta(), {}, currentEntryPhase()});
        }
        else if constexpr (Index == 5) // batch begin
            s_pendingBatch = {a0, a1, true};
        else if constexpr (Index == 7) // texture bind, context select a1: its source and how it samples
        {
            // Source of the texture: a table bind's texture entry (0x1A7B70 holds its texture function, filter in
            // s3, s2 across the call), the movie slot being drawn and the target 0x1A7E00 samples (their call's
            // arguments), the shadow pass palette; else none.
            using B = SfexaEngine::Builder;
            const uint32_t ra = GPR_U32(ctx, 31);
            uint32_t kind = 0, source = 0;
            uint64_t value = 0;
            SfexaEngine::BindArgs args;
            if (ra == kTableBindReturn)
            {
                kind = B::kBindTable, source = a0 & 0x1FFFFFFFu;
                args.texFunc = GPR_U32(ctx, 19) & 3u, args.linear = GPR_U32(ctx, 18) & 1u;
            }
            else if (ra == kMovieBindReturn && s_movieBind && s_explicitBind.set)
                kind = B::kBindMovie, source = s_movieBind, args = s_explicitBind.args;
            else if (s_shadowPalette)
                kind = B::kBindShadow, source = s_shadowPalette;
            else if (s_sampleTarget.set)
                kind = B::kBindTarget, source = s_sampleTarget.args.format, value = s_sampleTarget.value, args = s_sampleTarget.args;
            Entry e{Kind::Texture, source, a1 & 0xFFu, kind, {}};
            s_movieBind = 0;
            const uint8_t *ap = reinterpret_cast<const uint8_t *>(&args), *v = reinterpret_cast<const uint8_t *>(&value);
            e.bytes.assign(ap, ap + sizeof(args));
            e.bytes.insert(e.bytes.end(), v, v + 8);
            s_lists[subOf(rdram, gpContext(rdram, ctx))].push_back(std::move(e));
        }
        else if constexpr (Index == 12) // frame start: draw environment a0; display size from 0x1A1F10's DISPLAY values
        {
            const uint32_t gp = GPR_U32(ctx, 28);
            const uint32_t width4 = load32(rdram, (gp - 0x7FE4u) & 0x1FFFFFFFu), magh = load32(rdram, (gp - 0x7FE8u) & 0x1FFFFFFFu);
            s_env = a0 & 0x1FFFFFFFu, ++s_envSent;
            s_displayW = width4 * 4u / (magh + 1u), s_displayH = 416u; // DH 0x19F
        }
        else if constexpr (Index == 13) // display copy
            ++s_displayCopies;
        else if constexpr (Index == 14) // target of context a0: descriptor a1 (set by a glow pass or not)
        {
            Entry e{Kind::Target, 0, a0 & 1u, s_glowPass > 0 ? 1u : 0u, {}};
            if (rowsAt(a1, 1, e.bytes))
            {
                e.bytes.resize(8);
                s_lists[subOf(rdram, gpContext(rdram, ctx))].push_back(std::move(e));
            }
        }
        else if constexpr (Index == 10) // movie frame upload: slot object a0
        {
            if (a0)
                s_builder.movieUpload(a0 & 0x1FFFFFFFu);
        }
        else if constexpr (Index == 11) // movie draw n: its slot through the draw table
            s_movieBind = kMovieSlots + load32(rdram, kMovieDrawTable + a0 * 16u + 4u) * 0xF0u + 0x10u;
        else if constexpr (Index == 8 || Index == 9) // image / palette record upload (transferred at the call)
        {
            if (a0)
                if (const uint64_t g = s_builder.recordUpload(a0 & 0x1FFFFFFFu, Index == 9))
                {
                    Entry e{Kind::Upload, a0 & 0x1FFFFFFFu, 0, 0, {}};
                    e.bytes.resize(8);
                    std::memcpy(e.bytes.data(), &g, 8);
                    s_lists[subOf(rdram, gpContext(rdram, ctx))].push_back(std::move(e));
                }
        }
        else if constexpr (Index == 45 || Index == 46 || Index == 47) // upload added to the list: its pixels are taken at the kick
        {
            uint32_t record = a0 & 0x1FFFFFFFu, source = 0;
            if constexpr (Index == 47)
            {
                const uint32_t entries = load32(rdram, (load32(rdram, kTextureGroups) & 0x1FFFFFFFu) + a0 * 8u + 4u) & 0x1FFFFFFFu;
                record = entries ? load32(rdram, entries + a1 * 0x28u + 0x20u) & 0x1FFFFFFFu : 0u;
                source = a2 & 0x1FFFFFFFu;
            }
            else if (record && record + 0x30u <= PS2_RAM_SIZE)
            {
                // Only a dirty (+0x20 bit 0) or not yet resident (+0x14 handle 0) record is uploaded;
                // never read record+0x18 for already-resident non-dirty records (the game frees/reuses that RDRAM buffer).
                const bool dirty = (load32(rdram, record + 0x20u) & 1u) != 0, resident = load32(rdram, record + 0x14u) != 0;
                source = (dirty || !resident) ? (load32(rdram, record + 0x18u) & 0x1FFFFFFFu) : 0u;
            }
            if (record && source)
            {
                // qwc: the pixels' address; pending: 1 for a palette record. Leave bytes empty so pixels are read at kick
                // after the game finishes writing glyphs/icons into source (0x1AB580/0x1AA290/0x1AA3B0).
                Entry e{Kind::Upload, record, source, Index == 46 ? 1u : 0u, {}};
                s_lists[subOf(rdram, gpContext(rdram, ctx))].push_back(std::move(e));
            }
        }
        else if constexpr (Index == 6) // batch end
        {
            if (s_pendingBatch.open && s_pendingBatch.ctx == a0)
            {
                s_pendingBatch.open = false;
                const uint32_t start = s_pendingBatch.buf + 0x10u;
                const uint32_t rows = a1 > start ? (a1 - start) / 16u : 0u;
                const uint32_t num = (load32(rdram, s_pendingBatch.buf + 0xCu) >> 16) & 0xFFu;
                Entry e{Kind::Batch, 0, rows, packEngineDrawMeta(), {}, currentEntryPhase()};
                if (rows < 2 || rows > 1024 || (rows & 0xFFu) != num || !rowsAt(start, rows, e.bytes))
                    ++s_eng.batchMismatch;
                else
                    s_lists[subOf(rdram, a0)].push_back(std::move(e));
            }
            else
                ++s_eng.strayEnds;
        }
    }
    if constexpr (Index == 40 || (Index >= 42 && Index <= 44)) // one screen primitive of the 0x1A8540 block: its record (rows per vertex)
    {
        if (ctx->pc == kEngineHookAddress[Index])
        {
            constexpr const ScreenRecord *r = screenRecord(kEngineHookAddress[Index]);
            static_assert(r != nullptr);
            constexpr uint32_t size = r->perVertex * r->vertices * 16u;
            Entry e{Kind::Sprite, kEngineHookAddress[Index], 0, packOverlayBits(), {}, currentEntryPhase()};
            const uint32_t rec = GPR_U32(ctx, 4) & 0x1FFFFFFFu;
            if (rec + size <= PS2_RAM_SIZE)
            {
                e.bytes.assign(rdram + rec, rdram + rec + size);
                if constexpr (kEngineHookAddress[Index] == kSpriteCall)
                    SfexaDialogTail::fixRecord(e.bytes.data(), GPR_U32(ctx, 31));
                s_lists[subOf(rdram, gpContext(rdram, ctx))].push_back(std::move(e));
            }
        }
        s_engineOriginal[Index](rdram, ctx, runtime);
        return;
    }
    else if constexpr (Index == 41) // sprite block end: its block is the sprites above
    {
        ++s_typedDepth;
        s_engineOriginal[Index](rdram, ctx, runtime);
        --s_typedDepth;
        return;
    }
    else if constexpr (Index >= 24 && Index <= 39)
    {
        if (ctx->pc == kEngineHookAddress[Index])
        {
            Entry e{Kind::State, kEngineHookAddress[Index], 0, 0, {}};
            const uint32_t args[6] = {GPR_U32(ctx, 4), GPR_U32(ctx, 5), GPR_U32(ctx, 6), GPR_U32(ctx, 7), GPR_U32(ctx, 8), GPR_U32(ctx, 9)};
            e.bytes.assign(reinterpret_cast<const uint8_t *>(args), reinterpret_cast<const uint8_t *>(args) + sizeof(args));
            s_lists[subOf(rdram, gpContext(rdram, ctx))].push_back(std::move(e));
        }
        ++s_typedDepth;
        s_engineOriginal[Index](rdram, ctx, runtime);
        --s_typedDepth;
        return;
    }
    else if constexpr (Index >= 18)
    {
        if (ctx->pc != kEngineHookAddress[Index])
        {
            s_engineOriginal[Index](rdram, ctx, runtime);
            return;
        }
        const bool outer = Index <= 20 && s_producer == 0, outer2 = Index >= 21 && s_producer2 == 0;
        if (!outer && !outer2)
        {
            s_engineOriginal[Index](rdram, ctx, runtime);
            return;
        }
        const uint32_t ra = GPR_U32(ctx, 31);
        if (outer)
            s_producer = ra;
        if (outer2)
            s_producer2 = ra;
        NativeFrame f{};
        f.kind = static_cast<uint8_t>(NativeEpKind::Producer);
        f.flags = (outer ? 1u : 0u) | (outer2 ? 2u : 0u);
        callNativeFramed(s_engineOriginal[Index], f, rdram, ctx, runtime);
        return;
    }
    else if constexpr (Index >= 15)
    {
        // Calls whose effect is read after they return (0x28A100) or that bracket a bind (0x1A7E00, 0x28A690).
        if (ctx->pc != sfexa_region::addr(kEngineHookAddress[Index]))
        {
            s_engineOriginal[Index](rdram, ctx, runtime);
            return;
        }
        const uint32_t a0 = GPR_U32(ctx, 4), a1 = GPR_U32(ctx, 5), a2 = GPR_U32(ctx, 6), a3 = GPR_U32(ctx, 7), ra = GPR_U32(ctx, 31);
        NativeFrame f{};
        f.a0 = a0;
        f.a1 = a1;
        f.a2 = a2;
        f.a3 = a3;
        if constexpr (Index == 15)
        {
            f.kind = static_cast<uint8_t>(NativeEpKind::NodeTarget);
        }
        else if constexpr (Index == 16)
        {
            const uint32_t desc = a1 & 0x1FFFFFFFu;
            SfexaEngine::BindArgs args;
            args.widthLog2 = a2 & 15u, args.heightLog2 = GPR_U32(ctx, 7) & 15u, args.format = GPR_U32(ctx, 8) & 63u;
            args.texFunc = GPR_U32(ctx, 9) & 3u, args.linear = GPR_U32(ctx, 11) & 1u;
            s_sampleTarget = {desc + 8u <= PS2_RAM_SIZE ? load64(rdram, desc) : 0ull, args, true};
            f.kind = static_cast<uint8_t>(NativeEpKind::SampleTarget);
        }
        else
        {
            const int mode = ps2_host_menu::outlineMode().load(std::memory_order_relaxed);
            if (mode == 0)
            {
                ctx->pc = ra;
                return;
            }
            if (mode == 1)
            {
                f.savedOutlineBits = load32(rdram, kOutlineWidthAddr);
                const float thin = asFloat(f.savedOutlineBits) * 0.35f;
                f.flags = 1u;
                std::memcpy(rdram + (kOutlineWidthAddr & PS2_RAM_MASK & ~3u), &thin, 4);
            }
            s_shadowPalette = (load32(rdram, kShadowPaletteTable) + load32(rdram, kShadowPaletteHandle) * 0x30u) & 0x1FFFFFFFu;
            f.kind = static_cast<uint8_t>(NativeEpKind::ShadowPalette);
        }
        callNativeFramed(s_engineOriginal[Index], f, rdram, ctx, runtime);
        return;
    }
    constexpr bool typed = Index == 7 || Index == 14;
    if (typed)
        ++s_typedDepth;
    s_engineOriginal[Index](rdram, ctx, runtime);
    if (typed)
        --s_typedDepth;
}

    // The engine's draw environment setup (0x101CF8: env, colour format, width, height, depth test, depth format,
    // clear in a0..a3, t0..t2), at boot: its values as typed fields.
    PS2Runtime::RecompiledFunction s_envSetupOriginal = nullptr;
    void envSetupHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (ctx->pc == sfexa_region::addr(0x101CF8u))
            s_builder.environment(GPR_U32(ctx, 4), GPR_U32(ctx, 5), GPR_U32(ctx, 6), GPR_U32(ctx, 7), GPR_U32(ctx, 8),
                                  GPR_U32(ctx, 9), GPR_U32(ctx, 10));
        s_envSetupOriginal(rdram, ctx, runtime);
    }

    // The glow passes 0x28ACE0 / 0x28B760: the targets they set are their buffer (or ones known already).
    constexpr uint32_t kGlowPassCalls[2] = {sfexa_region::addr(0x28ACE0u), sfexa_region::addr(0x28B760u)};
    PS2Runtime::RecompiledFunction s_glowOriginal[2] = {};
    template <int I>
    void glowPassHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (ctx->pc != kGlowPassCalls[I])
        {
            s_glowOriginal[I](rdram, ctx, runtime);
            return;
        }
        ++s_glowPass;
        NativeFrame f{};
        f.kind = static_cast<uint8_t>(NativeEpKind::GlowPass);
        callNativeFramed(s_glowOriginal[I], f, rdram, ctx, runtime);
    }

    // 0x1A7C90: an explicit texture bind (the movie draw's): its sampling arguments while it runs.
    PS2Runtime::RecompiledFunction s_explicitBindOriginal = nullptr;
    void explicitBindHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (ctx->pc != sfexa_region::addr(0x1A7C90u))
        {
            s_explicitBindOriginal(rdram, ctx, runtime);
            return;
        }
        const uint32_t sp = GPR_U32(ctx, 29) & 0x1FFFFFFFu;
        ExplicitBind b;
        b.args.widthLog2 = GPR_U32(ctx, 7) & 15u, b.args.heightLog2 = GPR_U32(ctx, 8) & 15u, b.args.format = GPR_U32(ctx, 9) & 63u;
        b.args.texFunc = GPR_U32(ctx, 10) & 3u, b.args.linear = sp + 4u <= PS2_RAM_SIZE ? load32(rdram, sp) & 1u : 0u;
        b.set = true;
        s_explicitBind = b;
        NativeFrame f{};
        f.kind = static_cast<uint8_t>(NativeEpKind::ExplicitBind);
        callNativeFramed(s_explicitBindOriginal, f, rdram, ctx, runtime);
    }

    PS2Runtime::RecompiledFunction s_enemyGaugesOriginal{};
    void enemyGaugesHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (ctx->pc != sfexa_region::addr(0x1D2740u))
        {
            s_enemyGaugesOriginal(rdram, ctx, runtime);
            return;
        }
        NativeFrame f{};
        f.kind = static_cast<uint8_t>(NativeEpKind::WorldOverlay3D);
        f.flags = (s_worldOverlay ? 1u : 0u) | (s_overlay3dHook ? 2u : 0u);
        f.prevBaseCount = s_overlay3dBaseCount;
        s_worldOverlay = true;
        s_overlay3dHook = true;
        s_overlay3dBaseCount = sfexa_engine_hooks::currentOverlay3DCount();
        callNativeFramed(s_enemyGaugesOriginal, f, rdram, ctx, runtime);
    }

    PS2Runtime::RecompiledFunction s_damageNumbersOriginal{};
    void damageNumbersHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (ctx->pc != sfexa_region::addr(0x1E6050u))
        {
            s_damageNumbersOriginal(rdram, ctx, runtime);
            return;
        }
        NativeFrame f{};
        f.kind = static_cast<uint8_t>(NativeEpKind::WorldOverlay3D);
        f.flags = (s_worldOverlay ? 1u : 0u) | (s_overlay3dHook ? 2u : 0u);
        f.prevBaseCount = s_overlay3dBaseCount;
        s_worldOverlay = true;
        s_overlay3dHook = true;
        s_overlay3dBaseCount = sfexa_engine_hooks::currentOverlay3DCount();
        callNativeFramed(s_damageNumbersOriginal, f, rdram, ctx, runtime);
    }

    PS2Runtime::RecompiledFunction s_r2MapOriginal{};
    void r2MapHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (ctx->pc != sfexa_region::addr(0x2BFA40u))
        {
            s_r2MapOriginal(rdram, ctx, runtime);
            return;
        }
        NativeFrame f{};
        f.kind = static_cast<uint8_t>(NativeEpKind::WorldOverlay);
        f.flags = s_worldOverlay ? 1u : 0u;
        s_worldOverlay = true;
        callNativeFramed(s_r2MapOriginal, f, rdram, ctx, runtime);
    }

    // Full-screen 4:3 event stills / chapter cards (0x2015A0, 512x416 IDs 92..118) and closed two-half shutters
    // (0x202CF0, 0x42B6A0): tell the Engine builder to present centered 4:3 with black side bars.
    PS2Runtime::RecompiledFunction s_eventStillOriginal{};
    void eventStillHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (ctx->pc == sfexa_region::addr(0x2015A0u))
        {
            const float x = ctx->f[12], y = ctx->f[13], w = ctx->f[14], h = ctx->f[15];
            const uint32_t id = GPR_U32(ctx, 4), rgba = GPR_U32(ctx, 5);
            if (x <= 1.0f && y <= 1.0f && w >= 511.0f && h >= 415.0f && (rgba >> 24) >= 0x7Fu)
            {
                static uint32_t logs = 0;
                if (SfexaEngine::Builder::diagLog() && logs++ < 8u)
                    std::fprintf(stderr, "[engine:side] eventStill id=%u rect=%.0f,%.0f %.0fx%.0f rgba=%08x -> 4:3 middle\n", id, x, y, w, h, rgba);
                s_builder.centeredArt();
            }
        }
        s_eventStillOriginal(rdram, ctx, runtime);
    }

    PS2Runtime::RecompiledFunction s_eventShutterOriginal{};
    void eventShutterHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
    {
        if (ctx->pc == sfexa_region::addr(0x202CF0u))
    {
        const uint32_t state = load32(rdram, sfexa_region::addr(0x4C4CC8u));
        const int32_t group = int32_t(load32(rdram, sfexa_region::addr(0x4C4CCCu)));
        const uint32_t table = load32(rdram, sfexa_region::addr(0x4C4CD0u));
        float progress = -1.0f;
        std::memcpy(&progress, rdram + sfexa_region::addr(0x4C4CD8u), 4);
        if (state == 0x10003u && group != -1 && table != 0u && progress >= 0.999f)
        {
            static uint32_t logs = 0;
            if (SfexaEngine::Builder::diagLog() && logs++ < 8u)
                std::fprintf(stderr, "[engine:side] eventShutter progress=%.3f -> 4:3 middle\n", progress);
            s_builder.centeredArt();
        }
    }
    s_eventShutterOriginal(rdram, ctx, runtime);
}

PS2Runtime::RecompiledFunction s_ptLightsOriginal{};
void ptLightsHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc == sfexa_region::addr(0x12E450u) && sfexa_pt_scene::enabled())
        sfexa_pt_scene::captureWorldLights(rdram, GPR_U32(ctx, 4));
    s_ptLightsOriginal(rdram, ctx, runtime);
}

constexpr uint32_t kStagingCloseCall = 0x12F420u;
constexpr uint32_t kPacketRoomHardCall = 0x28A1D0u;
constexpr uint32_t kPacketRoomSoftCall = 0x28A220u;
PS2Runtime::RecompiledFunction s_stagingCloseOrig{};

// In engine mode DMAC ch1 never executes the guest RDRAM DMA tag ring (kKick passes flags | 1);
// wrap tagCur cleanly before it can spill into the adjacent staging buffer on dense scenes.
inline void guardEngineTagBuffer(uint8_t *rdram, uint32_t sub)
{
    if (!s_engine)
        return;
    const uint32_t physSub = sub & 0x1FFFFFFFu;
    if (physSub + 0x24u > PS2_RAM_SIZE)
        return;
    const uint32_t tagBase = load32(rdram, physSub + 0x00u);
    const uint32_t tagCur = load32(rdram, physSub + 0x04u);
    const uint32_t tagCap = load32(rdram, physSub + 0x18u);
    if (tagCap <= 128u || tagCur < tagBase)
        return;
    uint32_t &hw = s_bodyHighEnd[sub];
    if (tagCur > hw)
        hw = tagCur;
    const uint32_t wrapAt = tagBase + (tagCap - 64u) * 16u;
    if (tagCur >= wrapAt)
    {
        // Keep the opening CALL / END header tags intact and recycle the rest of the tag ring.
        const uint32_t resetTo = tagBase + 0x40u;
        std::memcpy(rdram + physSub + 0x04u, &resetTo, 4u);
    }
}

// Wrap the guest RDRAM staging cursor back to stgBase between closed chunks once < 256 KB remains.
// Safe in engine mode because every recorded entry snapshots its staging bytes at append time.
void stagingCloseHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    const bool entering = (ctx->pc == kStagingCloseCall);
    const uint32_t ra = entering ? GPR_U32(ctx, 31) : 0u;
    const uint32_t g = entering ? GPR_U32(ctx, 4) : 0u;
    s_stagingCloseOrig(rdram, ctx, runtime);
    if (!entering || !s_engine || ctx->pc != ra || !g)
        return;
    const uint32_t physSub = subOf(rdram, g) & 0x1FFFFFFFu;
    if (physSub + 0x24u > PS2_RAM_SIZE)
        return;
    const uint32_t stgBase = load32(rdram, physSub + 0x08u);
    const uint32_t stgCur = load32(rdram, physSub + 0x0Cu);
    const uint32_t stgCapBytes = load32(rdram, physSub + 0x14u) << 4u;
    if (stgCapBytes > 0x80000u && stgCur >= stgBase && stgCur >= stgBase + (stgCapBytes - 0x40000u))
        std::memcpy(rdram + physSub + 0x0Cu, &stgBase, 4u);
}

// 0x28A1D0 (hard: >= 0x800 tags, >= 0x20000 staging) and 0x28A220 (soft: >= 0x1800 tags, >= 0x40000 staging)
// drop late-frame VFX and the circular minimap (0x2B99D0) when the PS2's fixed 16384-tag / 1.61 MB packet ring
// (0x461430) nears full. In engine mode the native draw list is unbounded and RDRAM cursors wrap safely above.
void packetHeadroomNative(uint8_t *, R5900Context *ctx, PS2Runtime *)
{
    SET_GPR_U64(ctx, 2, 1u);
    ctx->pc = GPR_U32(ctx, 31);
}

bool registerEngineHooks(PS2Runtime &runtime)
{
    runtime.registerFunction(kNativeReturnPad, nativeReturnPad);
    if ((s_stagingCloseOrig = runtime.lookupFunction(sfexa_region::addr(kStagingCloseCall))))
        runtime.registerFunction(sfexa_region::addr(kStagingCloseCall), stagingCloseHook);
    if (runtime.lookupFunction(sfexa_region::addr(kPacketRoomHardCall)))
        runtime.registerFunction(sfexa_region::addr(kPacketRoomHardCall), packetHeadroomNative);
    if (runtime.lookupFunction(sfexa_region::addr(kPacketRoomSoftCall)))
        runtime.registerFunction(sfexa_region::addr(kPacketRoomSoftCall), packetHeadroomNative);
    if ((s_ptLightsOriginal = runtime.lookupFunction(sfexa_region::addr(0x12E450u))))
        runtime.registerFunction(sfexa_region::addr(0x12E450u), ptLightsHook);
    if ((s_enemyGaugesOriginal = runtime.lookupFunction(sfexa_region::addr(0x1D2740u))))
        runtime.registerFunction(sfexa_region::addr(0x1D2740u), enemyGaugesHook);
    if ((s_damageNumbersOriginal = runtime.lookupFunction(sfexa_region::addr(0x1E6050u))))
        runtime.registerFunction(sfexa_region::addr(0x1E6050u), damageNumbersHook);
    if ((s_r2MapOriginal = runtime.lookupFunction(sfexa_region::addr(0x2BFA40u))))
        runtime.registerFunction(sfexa_region::addr(0x2BFA40u), r2MapHook);
    if ((s_eventStillOriginal = runtime.lookupFunction(sfexa_region::addr(0x2015A0u))))
        runtime.registerFunction(sfexa_region::addr(0x2015A0u), eventStillHook);
    if ((s_eventShutterOriginal = runtime.lookupFunction(sfexa_region::addr(0x202CF0u))))
        runtime.registerFunction(sfexa_region::addr(0x202CF0u), eventShutterHook);
    if ((s_envSetupOriginal = runtime.lookupFunction(sfexa_region::addr(0x101CF8u))))
        runtime.registerFunction(sfexa_region::addr(0x101CF8u), envSetupHook);
    if ((s_explicitBindOriginal = runtime.lookupFunction(sfexa_region::addr(0x1A7C90u))))
        runtime.registerFunction(sfexa_region::addr(0x1A7C90u), explicitBindHook);
    if ((s_glowOriginal[0] = runtime.lookupFunction(kGlowPassCalls[0])))
        runtime.registerFunction(kGlowPassCalls[0], glowPassHook<0>);
    if ((s_glowOriginal[1] = runtime.lookupFunction(kGlowPassCalls[1])))
        runtime.registerFunction(kGlowPassCalls[1], glowPassHook<1>);
    static const PS2Runtime::RecompiledFunction hooks[kEngineHooks] = {engineHook<0>, engineHook<1>, engineHook<2>, engineHook<3>,
                                                                       engineHook<4>, engineHook<5>, engineHook<6>, engineHook<7>,
                                                                       engineHook<8>, engineHook<9>, engineHook<10>, engineHook<11>,
                                                                       engineHook<12>, engineHook<13>, engineHook<14>, engineHook<15>,
                                                                       engineHook<16>, engineHook<17>, engineHook<18>, engineHook<19>,
                                                                       engineHook<20>, engineHook<21>, engineHook<22>, engineHook<23>,
                                                                       engineHook<24>, engineHook<25>, engineHook<26>, engineHook<27>,
                                                                       engineHook<28>, engineHook<29>, engineHook<30>, engineHook<31>,
                                                                       engineHook<32>, engineHook<33>, engineHook<34>, engineHook<35>,
                                                                       engineHook<36>, engineHook<37>, engineHook<38>, engineHook<39>,
                                                                       engineHook<40>, engineHook<41>, engineHook<42>, engineHook<43>,
                                                                       engineHook<44>, engineHook<45>, engineHook<46>, engineHook<47>};
    for (int i = 0; i < kEngineHooks; ++i)
    {
        s_engineOriginal[i] = runtime.lookupFunction(kEngineHookAddress[i]);
        if (!s_engineOriginal[i])
        {
            std::fprintf(stderr, "[engine:mesh] no function at %08x\n", kEngineHookAddress[i]);
            return false;
        }
    }
    for (int i = 0; i < kEngineHooks; ++i)
        runtime.registerFunction(kEngineHookAddress[i], hooks[i]);
    return true;
}

// ---- Savestates on any renderer. Every state holds the engine's record captures ("engine-records": plain rows,
// what the engine renderer draws from) and the same uploads as sent ("engine-uploads": format, size, bytes). A
// GS-memory renderer loading a state the engine renderer made (no GS memory in it) sends the uploads of the records
// resident now to the blocks the engine allocated them, oldest first.
PS2Runtime *s_stateRuntime = nullptr;

// VU1 as the engine left it ("engine-vu1"). The engine renderer runs no VU1: it keeps the constant rows the engine
// uploaded (s_vu.vu) and which program packets it bound (0x12F4F0), last bound last. A GS-memory renderer loading
// its state gets VU1 back from them: the packets' MPG blocks in that order (the clipper image 0x35B1D0, bound once at
// init, and the draw programs), the constant rows, and the VIF1 ROW / COL the engine sets once (0x12EC20).
std::unordered_map<uint32_t, uint64_t> s_vuPrograms; // packet -> serial of its last bind
uint64_t s_vuProgramSerial = 0;

inline void noteProgram(uint32_t packet)
{
    s_vuPrograms[packet & 0x1FFFFFFFu] = ++s_vuProgramSerial;
}

void vu1StateIo(ps2x::StateIo &s)
{
    uint32_t version = 1u, maker = s_engine ? 1u : 2u;
    std::vector<uint32_t> programs;
    std::vector<uint8_t> rows;
    const uint32_t clipperPacket = sfexa_region::addr(0x35B1D0u);
    if (s.saving())
    {
        std::vector<std::pair<uint64_t, uint32_t>> order;
        for (const auto &[packet, serial] : s_vuPrograms)
            order.emplace_back(serial, packet);
        std::sort(order.begin(), order.end());
        for (const auto &[serial, packet] : order)
            programs.push_back(packet);
        if (s_engine)
        {
            const uint8_t *v = reinterpret_cast<const uint8_t *>(s_vu.vu);
            rows.assign(v, v + sizeof(s_vu.vu));
        }
        else if (s_stateRuntime)
        {
            const uint8_t *v = s_stateRuntime->memory().getVU1Data();
            rows.assign(v, v + PS2_VU1_DATA_SIZE);
        }
    }
    s.io(version), s.io(maker), s.io(programs), s.io(rows);
    if (!s.loading() || s.failed() || version != 1u || !s_stateRuntime)
        return;
    PS2Memory &mem = s_stateRuntime->memory();
    // Always preserve tracked VU1 program packets across both Geo and paraLLEl-GS loads so PGS -> Geo -> PGS
    // never loses static boot microcode (e.g. 0x35B1D0 clipper).
    if (!programs.empty())
    {
        s_vuPrograms.clear();
        s_vuProgramSerial = 0;
        for (uint32_t packet : programs)
            s_vuPrograms[packet] = ++s_vuProgramSerial;
    }
    else if (s_vuPrograms.find(clipperPacket) == s_vuPrograms.end())
    {
        s_vuPrograms[clipperPacket] = ++s_vuProgramSerial;
    }
    if (s_engine)
    {
        // The engine renderer's own model: from its state, else from the VU1 data a GS-memory renderer saved.
        if (maker == 1u && rows.size() == sizeof(s_vu.vu))
            std::memcpy(s_vu.vu, rows.data(), rows.size());
        else if (maker == 2u)
            std::memcpy(s_vu.vu, mem.getVU1Data(), sizeof(s_vu.vu));
        return;
    }
    if (maker != 1u || rows.size() != PS2_VU1_DATA_SIZE)
        return;
    const uint8_t *rdram = mem.getRDRAM();
    // Ensure the static boot clipper packet (0x35B1D0) is always uploaded first even when loading older states
    // that passed through paraLLEl-GS before program tracking was enabled there.
    if (std::find(programs.begin(), programs.end(), clipperPacket) == programs.end())
        programs.insert(programs.begin(), clipperPacket);
    std::vector<uint8_t> stream;
    uint32_t sent = 0;
    for (uint32_t packet : programs)
    {
        // A program packet: DMA tag (qwc in its low 16 bits), then VIF codes (MPG blocks) from its upper half.
        packet &= 0x1FFFFFFFu;
        if (uint64_t(packet) + 16ull > uint64_t(PS2_RAM_SIZE))
            continue;
        const uint32_t qwc = load32(rdram, packet) & 0xFFFFu, size = 8u + qwc * 16u;
        if (uint64_t(packet) + 8ull + uint64_t(size) > uint64_t(PS2_RAM_SIZE))
            continue;
        stream.insert(stream.end(), rdram + packet + 8u, rdram + packet + 8u + size);
        ++sent;
    }
    if (!stream.empty())
    {
        mem.processVIF1Data(stream.data(), uint32_t(stream.size()));
        mem.waitVif1Idle();
    }
    std::memcpy(mem.getVU1Data(), rows.data(), rows.size());
    static constexpr uint32_t kRow[4] = {0xAAAAAAAAu, 0xBBBBBBBBu, 0x3F800000u, 0x3F800000u};
    std::memcpy(mem.vif1_regs.row, kRow, sizeof(kRow));
    for (uint32_t &c : mem.vif1_regs.col)
        c = 0x66666666u;
    std::fprintf(stderr, "[state] engine renderer state on a GS-memory renderer: VU1 from %u program packets (%zu bytes) and the "
                         "constant rows\n", sent, stream.size());
}

void addRecordSections(PS2Runtime &runtime)
{
    s_stateRuntime = &runtime;
    runtime.addStateSection("engine-records", [](ps2x::StateIo &s) {
        s_builder.stateIo(s);
        if (s.loading())
        {
            // Drop any half-built draw lists and transient per-frame/per-pass hook state from before the load
            // so stale RDRAM pointers from the previous scene are never translated on the first post-load kick.
            ps2_host_menu::latchFrameAspect();
            s_lists.clear();
            s_listStart.clear();
            s_bodyHighEnd.clear();
            s_pendingBatch = {};
            s_sampleTarget = {};
            s_explicitBind = {};
            s_shadowPalette = 0u;
            s_movieBind = 0u;
            s_glowPass = 0;
            s_typedDepth = 0;
            s_envSent = 0u;
            s_producer = 0u;
            s_producer2 = 0u;
            s_worldOverlay = false;
            s_overlay3dHook = false;
            s_overlay3dBaseCount = 0u;
            s_nativeFrames.clear();
            s_partCache.clear();
            resetRmvHistory();
            sfexa_engine_hooks::resetOnStateLoad();
            SfexaBootHw::resetOnStateLoad();
            // Always flush GPU targets, texture/mesh caches, PBR maps, RT shadow caches, and denoiser history
            // on savestate load so old states never retain stale renderer state or pixels from previous builds.
            if (s_engine && engine_gfx::running())
                engine_gfx::restoreColorTargets({});
        }
    });
    runtime.addStateSection("engine-native-tramp", [](ps2x::StateIo &s) { nativeTrampStateIo(s); });
    runtime.addStateSection("engine-hooks-tramp", [](ps2x::StateIo &s) { sfexa_engine_hooks::trampStateIo(s); });
    runtime.addStateSection("engine-uploads", [](ps2x::StateIo &s) {
        uint32_t maker = s_engine ? 1u : 2u;
        s_builder.uploadsIo(s, maker);
        if (!s.loading() || s.failed() || s_engine || !s_stateRuntime)
            return;
        GS &gs = s_stateRuntime->gs();
        if (maker != 1u && !gs.needsResidentUploadRestore())
            return;
        const uint32_t sent = s_builder.residentUploads([&gs](uint32_t block, uint8_t format, uint32_t width, uint32_t height,
                                                              const std::vector<uint8_t> &bytes) {
            const uint64_t bitbltbuf = uint64_t(block) << 32 | uint64_t((width + 63u) >> 6) << 48 | uint64_t(format) << 56;
            gs.uploadImageNative(bitbltbuf, 0u, uint64_t(width) | uint64_t(height) << 32, 0u, bytes.data(), uint32_t(bytes.size()));
        });
        std::fprintf(stderr, "[state] engine renderer state on a GS-memory renderer: %u resident texture uploads sent\n", sent);
    });
    runtime.addStateSection("engine-vu1", [](ps2x::StateIo &s) { vu1StateIo(s); });
    runtime.addStateSection("engine-targets", [](ps2x::StateIo &s) {
        uint32_t version = 1u;
        s.io(version);
        if (s.failed())
            return;
        if (version != 1u)
        {
            s.fail();
            return;
        }
        if (s.saving())
        {
            // Load unconditionally discards saved GPU targets so the active renderer rebuilds fresh;
            // write v1 wire-compatible empty payload (count = 0) with zero GPU waitIdle/readback stall.
            uint32_t count = 0u;
            s.io(count);
        }
        else
        {
            uint32_t count = 0u;
            s.io(count);
            if (s.failed())
                return;
            if (count > 64u)
            {
                s.fail();
                return;
            }
            for (uint32_t i = 0; i < count && !s.failed(); ++i)
            {
                engine_gfx::SavedTarget t;
                s.io(t.key), s.io(t.width), s.io(t.height), s.io(t.rgba);
            }
        }
    });
}

// Capture-only hooks (GS-memory renderers): the image / palette uploads at the call (8, 9) and the uploads added to
// a draw list (45 image, 46 palette, 47 a texture entry's image from given pixels), then the engine's own call.
template <int Index>
void captureHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if constexpr (Index == 17)
    {
        uint32_t savedOutlineBits = 0;
        bool scaledOutline = false;
        struct OutlineWidthGuard
        {
            uint8_t *ram = nullptr;
            uint32_t savedBits = 0u;
            bool active = false;
            ~OutlineWidthGuard()
            {
                if (active && ram)
                    std::memcpy(ram + (kOutlineWidthAddr & PS2_RAM_MASK & ~3u), &savedBits, 4);
            }
        } outlineGuard{};
        if (ctx->pc == kEngineHookAddress[17])
        {
            const int mode = ps2_host_menu::outlineMode().load(std::memory_order_relaxed);
            if (mode == 0)
            {
                ctx->pc = GPR_U32(ctx, 31);
                return;
            }
            if (mode == 1)
            {
                savedOutlineBits = load32(rdram, kOutlineWidthAddr);
                const float thin = asFloat(savedOutlineBits) * 0.35f;
                outlineGuard = {rdram, savedOutlineBits, true};
                std::memcpy(rdram + (kOutlineWidthAddr & PS2_RAM_MASK & ~3u), &thin, 4);
                scaledOutline = true;
            }
        }
        s_engineOriginal[Index](rdram, ctx, runtime);
        (void)scaledOutline;
        return;
    }
    if (ctx->pc == kEngineHookAddress[Index])
    {
        const uint32_t a0 = GPR_U32(ctx, 4), a1 = GPR_U32(ctx, 5), a2 = GPR_U32(ctx, 6);
        if constexpr (Index == 8 || Index == 9)
        {
            if (a0)
                s_builder.recordUpload(a0 & 0x1FFFFFFFu, Index == 9);
        }
        else
        {
            uint32_t record = a0 & 0x1FFFFFFFu, source = 0;
            if constexpr (Index == 47)
            {
                const uint32_t entries = load32(rdram, (load32(rdram, kTextureGroups) & 0x1FFFFFFFu) + a0 * 8u + 4u) & 0x1FFFFFFFu;
                record = entries ? load32(rdram, entries + a1 * 0x28u + 0x20u) & 0x1FFFFFFFu : 0u;
                source = a2 & 0x1FFFFFFFu;
            }
            else if (record && record + 0x30u <= PS2_RAM_SIZE)
            {
                const bool dirty = (load32(rdram, record + 0x20u) & 1u) != 0, resident = load32(rdram, record + 0x14u) != 0;
                source = (dirty || !resident) ? (load32(rdram, record + 0x18u) & 0x1FFFFFFFu) : 0u;
            }
            if (record && source)
                s_builder.recordUpload(record, Index == 46, source);
        }
    }
    s_engineOriginal[Index](rdram, ctx, runtime);
}

void captureProgramHook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc == kProgramRef)
        noteProgram(GPR_U32(ctx, 5));
    s_original[2](rdram, ctx, runtime);
}

bool registerCaptureHooks(PS2Runtime &runtime)
{
    static constexpr int kIdx[] = {8, 9, 17, 45, 46, 47};
    static const PS2Runtime::RecompiledFunction hooks[] = {captureHook<8>, captureHook<9>, captureHook<17>, captureHook<45>,
                                                           captureHook<46>, captureHook<47>};
    for (int i : kIdx)
        if (!(s_engineOriginal[i] = runtime.lookupFunction(kEngineHookAddress[i])))
        {
            std::fprintf(stderr, "[engine] no function at %08x: savestates without texture captures\n", kEngineHookAddress[i]);
            return false;
        }
    for (size_t i = 0; i < std::size(kIdx); ++i)
        runtime.registerFunction(kEngineHookAddress[kIdx[i]], hooks[i]);
    if ((s_original[2] = runtime.lookupFunction(kProgramRef)))
        runtime.registerFunction(kProgramRef, captureProgramHook);
    return true;
}

// ---- Engine mode: the graphics library calls without the emulated hardware behind them.
// The engine renderer takes the draw environment (0x1A1F10), the display copy (0x1A23F0) and every texture / movie
// upload from the engine's own calls, so the library calls that would pass them to the GS do nothing here:
//   0x101460 sceGsPutDrawEnv (draw environment through GIF DMA), 0x1006B8 sceDmaSend on the GIF channel (the swap
//   packet), 0x1018F8 sceGsExecLoadImage (texture / movie columns into GS memory), 0x1015E0 sceGsSyncPath (nothing
//   is in flight).
// The game's scratchpad transfers (0x169B60 scratchpad -> RAM, 0x169C38 RAM -> scratchpad, 0x169CC0 / 0x169D08
// wait) are plain copies here, without the DMA controller.
struct GsLibraryStats
{
    std::atomic<uint64_t> drawEnv{0}, gifSends{0}, loadImages{0}, syncPaths{0}, sprCopies{0}, sprBytes{0}, otherSends{0};
};
GsLibraryStats s_gsLib;
PS2Runtime::RecompiledFunction s_dmaSendOriginal = nullptr, s_sprWaitOriginal = nullptr, s_sprWaitStoreOriginal = nullptr;

inline void returnFromCall(R5900Context *ctx, int32_t v0)
{
    ctx->pc = GPR_U32(ctx, 31);
    setReturnS32(ctx, v0);
}
inline bool isGifChannel(uint32_t chan) { return (chan & 0x1FFFFFFFu) == 0x1000A000u; }

void putDrawEnvNative(uint8_t *, R5900Context *ctx, PS2Runtime *)
{
    s_gsLib.drawEnv.fetch_add(1, std::memory_order_relaxed);
    returnFromCall(ctx, 0);
}
void dmaSendNative(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc != sfexa_region::addr(0x1006B8u))
    {
        s_dmaSendOriginal(rdram, ctx, runtime);
        return;
    }
    if (isGifChannel(GPR_U32(ctx, 4)))
    {
        s_gsLib.gifSends.fetch_add(1, std::memory_order_relaxed);
        returnFromCall(ctx, 0);
        return;
    }
    s_gsLib.otherSends.fetch_add(1, std::memory_order_relaxed);
    s_dmaSendOriginal(rdram, ctx, runtime);
}
void loadImageNative(uint8_t *, R5900Context *ctx, PS2Runtime *)
{
    s_gsLib.loadImages.fetch_add(1, std::memory_order_relaxed);
    returnFromCall(ctx, 0);
}
void syncPathNative(uint8_t *, R5900Context *ctx, PS2Runtime *)
{
    s_gsLib.syncPaths.fetch_add(1, std::memory_order_relaxed);
    returnFromCall(ctx, 0);
}
// Scratchpad <-> RAM in quadwords, the scratchpad address wrapping in its 16 KB as the transfer does.
bool sprCopy(uint8_t *rdram, uint32_t spr, uint32_t mem, int32_t bytes, bool toScratchpad)
{
    uint8_t *scratch = ps2GetScratchpadHostPtr();
    const uint32_t qwc = uint32_t((bytes < 0 ? bytes + 15 : bytes) >> 4);
    const uint32_t phys = mem & 0x1FFFFFFFu;
    if (!scratch || bytes < 0 || phys >= PS2_RAM_SIZE || phys + qwc * 16u > PS2_RAM_SIZE)
        return false;
    for (uint32_t q = 0; q < qwc; ++q)
    {
        uint8_t *s = scratch + ((spr + q * 16u) & 0x3FF0u), *m = rdram + phys + q * 16u;
        if (toScratchpad)
            std::memcpy(s, m, 16);
        else
            std::memcpy(m, s, 16);
    }
    s_gsLib.sprCopies.fetch_add(1, std::memory_order_relaxed);
    s_gsLib.sprBytes.fetch_add(qwc * 16u, std::memory_order_relaxed);
    return true;
}
// 0x169B60 (spr, bytes, mem): scratchpad -> RAM; 0x169C38 (mem, bytes, spr): RAM -> scratchpad. Both return 0.
void sprToRamNative(uint8_t *rdram, R5900Context *ctx, PS2Runtime *)
{
    sprCopy(rdram, GPR_U32(ctx, 4), GPR_U32(ctx, 6), int32_t(GPR_U32(ctx, 5)), false);
    returnFromCall(ctx, 0);
}
void ramToSprNative(uint8_t *rdram, R5900Context *ctx, PS2Runtime *)
{
    sprCopy(rdram, GPR_U32(ctx, 6), GPR_U32(ctx, 4), int32_t(GPR_U32(ctx, 5)), true);
    returnFromCall(ctx, 0);
}
// 0x169CC0 (channel): waits for the channel; 0x169D08 (channel, out): stores whether it is still busy. The
// scratchpad channels (8, 9) are done when the copy returns; other channels keep the library path.
void sprWaitNative(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc != sfexa_region::addr(0x169CC0u))
        return s_sprWaitOriginal(rdram, ctx, runtime);
    const uint32_t ch = GPR_U32(ctx, 4);
    if (ch != 8u && ch != 9u)
        return s_sprWaitOriginal(rdram, ctx, runtime);
    returnFromCall(ctx, 0);
}
void sprWaitStoreNative(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc != sfexa_region::addr(0x169D08u))
        return s_sprWaitStoreOriginal(rdram, ctx, runtime);
    const uint32_t ch = GPR_U32(ctx, 4), out = GPR_U32(ctx, 5) & 0x1FFFFFFFu;
    if ((ch != 8u && ch != 9u) || out + 4u > PS2_RAM_SIZE)
        return s_sprWaitStoreOriginal(rdram, ctx, runtime);
    const uint32_t zero = 0;
    std::memcpy(rdram + out, &zero, 4);
    returnFromCall(ctx, 0);
}

// 0x1A1F10, the frame start (environment a0), without the display registers: the original also composed and wrote
// PMODE, DISPFB1 / 2, DISPLAY1 / 2 and EXTWRITE from the display buffer 0x1A2490 reports and the gp display globals
// (the engine renderer reads its display size from those globals). Calls kept: 0x1A2490(sp + 0x40, 0), 0x1026A0(0),
// the draw environment 0x101460(env + 0x50). Resume points after each call: 0x1A1F60, 0x1A1F70, 0x1A1F78.
void frameStartNative(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    const auto spAt = [&](uint32_t offset) { return rdram + ((GPR_U32(ctx, 29) + offset) & 0x1FFFFFFu); };
    switch (ctx->pc)
    {
    case 0x1A1F60u: goto afterBuffer;
    case 0x1A1F70u: goto afterHalfOffset;
    case 0x1A1F78u: goto afterEnv;
    default: break;
    }
    SET_GPR_S32(ctx, 29, int32_t(GPR_U32(ctx, 29) - 0x50u));
    {
        const uint64_t ra = GPR_U64(ctx, 31);
        std::memcpy(spAt(0x30u), &ra, 8);
        _mm_storeu_si128(reinterpret_cast<__m128i *>(spAt(0x20u)), ctx->r[18]);
        _mm_storeu_si128(reinterpret_cast<__m128i *>(spAt(0x10u)), ctx->r[17]);
        _mm_storeu_si128(reinterpret_cast<__m128i *>(spAt(0x00u)), ctx->r[16]);
    }
    SET_GPR_U64(ctx, 17, GPR_U64(ctx, 4));
    SET_GPR_U64(ctx, 5, 0u);
    SET_GPR_U32(ctx, 4, GPR_U32(ctx, 29) + 0x40u);
    SET_GPR_U32(ctx, 31, 0x1A1F60u);
    ctx->pc = 0x1A2490u;
    if (!runtime->callGuest(rdram, ctx, 0x1A2490u, 0x1A1F58u, 0x1A1F60u))
        return;
afterBuffer:
    {
        uint64_t buffer;
        std::memcpy(&buffer, spAt(0x40u), 8);
        std::memcpy(spAt(0x48u), &buffer, 8);
        SET_GPR_U64(ctx, 2, buffer);
    }
    SET_GPR_U64(ctx, 4, 0u);
    SET_GPR_U32(ctx, 31, 0x1A1F70u);
    ctx->pc = 0x1026A0u;
    if (!runtime->callGuest(rdram, ctx, 0x1026A0u, 0x1A1F68u, 0x1A1F70u))
        return;
afterHalfOffset:
    SET_GPR_U32(ctx, 31, 0x1A1F78u);
    SET_GPR_U32(ctx, 4, GPR_U32(ctx, 17) + 0x50u);
    ctx->pc = 0x101460u;
    if (!runtime->callGuest(rdram, ctx, 0x101460u, 0x1A1F70u, 0x1A1F78u))
        return;
afterEnv:
    {
        uint64_t ra;
        std::memcpy(&ra, spAt(0x30u), 8);
        SET_GPR_U64(ctx, 31, ra);
        ctx->r[18] = _mm_loadu_si128(reinterpret_cast<const __m128i *>(spAt(0x20u)));
        ctx->r[17] = _mm_loadu_si128(reinterpret_cast<const __m128i *>(spAt(0x10u)));
        ctx->r[16] = _mm_loadu_si128(reinterpret_cast<const __m128i *>(spAt(0x00u)));
    }
    SET_GPR_S32(ctx, 29, int32_t(GPR_U32(ctx, 29) + 0x50u));
    ctx->pc = GPR_U32(ctx, 31);
}

bool registerFrameStartNative(PS2Runtime &runtime)
{
    for (const uint32_t address : {0x1A1F10u, 0x1A1F60u, 0x1A1F70u, 0x1A1F78u})
        if (!runtime.lookupFunction(address))
        {
            std::fprintf(stderr, "[engine] frame start not found at %08x\n", address);
            return false;
        }
    for (const uint32_t address : {0x1A1F10u, 0x1A1F60u, 0x1A1F70u, 0x1A1F78u})
        runtime.registerFunction(address, frameStartNative);
    return true;
}

bool registerGsLibraryNatives(PS2Runtime &runtime)
{
    s_dmaSendOriginal = runtime.lookupFunction(sfexa_region::addr(0x1006B8u));
    s_sprWaitOriginal = runtime.lookupFunction(sfexa_region::addr(0x169CC0u));
    s_sprWaitStoreOriginal = runtime.lookupFunction(sfexa_region::addr(0x169D08u));
    if (!s_dmaSendOriginal || !s_sprWaitOriginal || !s_sprWaitStoreOriginal)
    {
        std::fprintf(stderr, "[engine] graphics library calls not found\n");
        return false;
    }
    runtime.registerFunction(sfexa_region::addr(0x101460u), putDrawEnvNative);
    runtime.registerFunction(sfexa_region::addr(0x1006B8u), dmaSendNative);
    runtime.registerFunction(sfexa_region::addr(0x1018F8u), loadImageNative);
    runtime.registerFunction(sfexa_region::addr(0x1015E0u), syncPathNative);
    runtime.registerFunction(sfexa_region::addr(0x169B60u), sprToRamNative);
    runtime.registerFunction(sfexa_region::addr(0x169C38u), ramToSprNative);
    runtime.registerFunction(sfexa_region::addr(0x169CC0u), sprWaitNative);
    runtime.registerFunction(sfexa_region::addr(0x169D08u), sprWaitStoreNative);
    return true;
}

// ---------------------------------------------------------------- hooks
template <int Index>
void hook(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
{
    if (ctx->pc == kHookAddress[Index])
    {
        const uint32_t a0 = GPR_U32(ctx, 4), a1 = GPR_U32(ctx, 5), a2 = GPR_U32(ctx, 6);
        if constexpr (Index == 0 || Index == 1)
        {
            guardEngineTagBuffer(rdram, a0);
            Entry e{Index == 0 ? Kind::Vif : Kind::Direct, a1, a2 & 0xFFFFu, load32(rdram, a0 + 0x28u), {}};
            if (Index == 1 && s_engine)
            {
                if (s_typedDepth > 0)
                {
                    ++s_typedBlocks;
                    return s_original[Index](rdram, ctx, runtime);
                }
                if (s_producer && std::find(std::begin(kFlushOnly), std::end(kFlushOnly), s_producer) != std::end(kFlushOnly))
                {
                    ++s_flushBlocks;
                    return s_original[Index](rdram, ctx, runtime);
                }
                if (!s_producer)
                    if (const GeneratedScreenProducer *p = screenProducer(s_producer2);
                        p && appendScreenRecords(rdram, a0, *p, a1, a2 & 0xFFFFu))
                    {
                        noteTag(rdram, a0);
                        return s_original[Index](rdram, ctx, runtime);
                    }
                e.pending = s_producer ? s_producer : s_producer2 ? 0x40000000u | s_producer2 : 0u;
                // Always on: each block producer the engine renderer does not read, once,
                // so a missing screen element names its producer from the log of the run where it was seen.
                static std::vector<uint32_t> seen;
                const uint32_t key = e.pending;
                if (seen.size() < 512 && std::find(seen.begin(), seen.end(), key) == seen.end())
                {
                    seen.push_back(key);
                    const uint32_t at = a1 & 0x1FFFFFFFu;
                    uint32_t w[8] = {};
                    if (at + 32u <= PS2_RAM_SIZE)
                        std::memcpy(w, rdram + at, sizeof(w));
                    std::fprintf(stderr,
                                 "[engine:untyped] %s %08x qwc %u at %08x: %08x %08x %08x %08x | %08x %08x %08x %08x\n",
                                 s_producer ? "setter" : "block-end", s_producer ? s_producer : s_producer2,
                                 a2 & 0xFFFFu, at, w[0], w[1], w[2], w[3], w[4], w[5], w[6], w[7]);
                }
            }
            const uint32_t size = (a2 & 0xFFFFu) * 16u;
            if (Index == 0 && s_useSnapshot && a1 < PS2_RAM_SIZE && a1 + size <= PS2_RAM_SIZE)
                e.bytes.assign(rdram + a1, rdram + a1 + size);
            noteTag(rdram, a0);
            s_lists[a0].push_back(std::move(e));
        }
        else if constexpr (Index == 2)
        {
            const uint32_t sub = a0 + 0x20u + load32(rdram, a0 + 4u) * 0x40u;
            guardEngineTagBuffer(rdram, sub);
            noteTag(rdram, sub);
            s_lists[sub].push_back({Kind::Program, a1, 0, 0, {}});
            if (s_engine)
                noteProgram(a1);
        }
        else if constexpr (Index == 4)
        {
            guardEngineTagBuffer(rdram, a0);
            noteTag(rdram, a0);
            s_lists[a0].push_back({Kind::Call, a1, 0, s_engine ? 0x80000000u | s_producer2 : load32(rdram, a0 + 0x28u), {}});
        }
        else
        {
            const uint32_t sub = a0 + 0x20u + load32(rdram, a0 + 4u) * 0x40u;
            auto &list = s_lists[sub];
            s_bodyBegin = s_listStart[sub];
            s_bodyEnd = std::max(load32(rdram, sub + 4u), s_bodyHighEnd[sub]);
            if (a1 & 1u)
                ++s_stats.unkicked;
            else
            {
                ++s_stats.frames;
                if (s_mode == Mode::Verify && !s_dumpPath.empty() && s_stats.frames == 600)
                {
                    std::lock_guard lock(s_queueMutex);
                    s_dumpFile = std::fopen(s_dumpPath.c_str(), "wb");
                    if (s_dumpFile)
                    {
                        for (const Entry &e : list)
                        {
                            const uint32_t size = e.kind == Kind::Program || e.kind == Kind::Call || e.kind == Kind::Upload ? 0u : e.qwc * 16u;
                            const bool inRam = e.address < PS2_RAM_SIZE && e.address + size <= PS2_RAM_SIZE;
                            dumpRecord(0x5453494Cu, e.address, e.qwc | uint32_t(e.kind) << 24, e.pending,
                                       inRam ? rdram + e.address : nullptr, inRam ? size : 0u);
                        }
                        s_dumpKicksLeft = 4096;
                    }
                }
                if (s_mode == Mode::Verify)
                {
                    // No list sets ROW (no STROW in a frame): it is VIF1 state set once. Take the live register
                    // and log each new value.
                    Row live;
                    std::memcpy(live.data(), runtime->memory().vif1_regs.row, sizeof(live));
                    if (live != s_liveRow)
                    {
                        s_liveRow = live;
                        std::fprintf(stderr, "[native:verify] VIF1 ROW %08x %08x %08x %08x\n", live[0], live[1],
                                     live[2], live[3]);
                    }
                    s_vu.row = live;
                    translate(rdram, list);
                }
                else
                {
                    const auto t0 = Clock::now();
                    updatePlanes();
                    s_rdram = rdram;
                    if (s_engine)
                    {
                        s_builder.beginFrame(s_env, s_envSent, s_displayW, s_displayH);
                        s_envSent = 0;
                    }
                    if (s_engine)
                        engineTranslate(rdram, list);
                    else
                        translate(rdram, list);
                    logFirstFrame(rdram, ctx);
                    submitFrame(runtime);
                    // Latch any live UI aspect change strictly between guest frames so the entire next frame
                    // (0x1ABE00 camera, frustum/screen culling, VU1 viewport wide check, and sideExpand) stays atomic.
                    ps2_host_menu::latchFrameAspect();
                    sfexa_survey::frameEnd();
                    if (sfexa_survey::g_survey && s_stats.frames % 600 == 0)
                        sfexa_survey::write("every 600 frames");
                    const double us = std::chrono::duration<double, std::micro>(Clock::now() - t0).count();
                    s_frameUs += us;
                    s_frameMaxUs = std::max(s_frameMaxUs, us);
                    ++s_frameCount;
                    if (s_engine)
                    {
                        s_builder.addBuildTime(us / 1000.0);
                        g_sfexaEngineBuildUs.fetch_add(uint64_t(us), std::memory_order_relaxed);
                    }
                    // The engine's kick without the DMA: bookkeeping and buffer swap only.
                    SET_GPR_U32(ctx, 5, a1 | 1u);
                }
            }
            list.clear();
            s_bodyHighEnd.erase(sub);
            if (Clock::now() >= s_reportAt)
            {
                s_reportAt = Clock::now() + std::chrono::seconds(10);
                std::lock_guard lock(s_queueMutex);
                const bool diag = SfexaEngine::Builder::diagLog();
                if (diag)
                    report();
                if (s_engine)
                {
                    s_builder.report();
                    if (diag)
                    {
                        engineReport();
                        std::fprintf(stderr, "[engine] CPU-sent GIF packets %llu, not read (dropped VU1/VIF1 packets: %llu); frame starts "
                                     "from the engine: display copies %llu\n",
                                     (unsigned long long)s_path3Packets.load(), (unsigned long long)s_otherPathGif.load(),
                                     (unsigned long long)s_displayCopies);
                        std::fprintf(stderr, "[engine] graphics library without hardware: draw environments %llu, GIF sends %llu, "
                                     "image loads %llu, path syncs %llu, scratchpad copies %llu (%llu bytes), other DMA sends %llu\n",
                                     (unsigned long long)s_gsLib.drawEnv.load(), (unsigned long long)s_gsLib.gifSends.load(),
                                     (unsigned long long)s_gsLib.loadImages.load(), (unsigned long long)s_gsLib.syncPaths.load(),
                                     (unsigned long long)s_gsLib.sprCopies.load(), (unsigned long long)s_gsLib.sprBytes.load(),
                                     (unsigned long long)s_gsLib.otherSends.load());
                    }
                }
            }
        }
    }
    s_original[Index](rdram, ctx, runtime);
}

void apply(PS2Runtime &runtime)
{
    // The engine renderer is the runtime's default (ps2_runtime.cpp: any PS2X_GS_BACKEND but "parallel" / "cpu"): its
    // draws come from here, always. With paraLLEl-GS / the software GS, stay in capture-only mode so savestates and
    // seamless renderer switches always restore engine-uploads and engine-vu1 cleanly (even if a caller inherited a
    // legacy PS2X_NATIVE_DRAW=1). Use PS2X_NATIVE_DRAW_SURVEY=1 to explicitly run the diagnostic draw survey.
    // Use the actual runtime decision (g_sfexaEngineOutput set in PS2Runtime::initialize) rather than raw
    // PS2X_GS_BACKEND, so a dualSourceBlend fallback to paraLLEl-GS never enters Mode::Draw and starves paraLLEl-GS.
    const bool engine = ::g_sfexaEngineOutput;
    if (engine)
    {
        s_mode = Mode::Draw;
        s_checkGif = false;
    }
    else
    {
        // A GS-memory renderer (paraLLEl-GS, the software GS): the texture uploads are still captured, so its
        // savestates load on the engine renderer and the engine's load here (captureHooks).
        s_builder.init(runtime.memory().getRDRAM());
        s_builder.captureOnly = true;
        if (registerCaptureHooks(runtime))
            addRecordSections(runtime);
        return;
    }
    if (s_mode == Mode::Draw)
    {
        if (engine)
        {
            PS2Runtime *rt = &runtime;
            s_builder.sink = [](std::shared_ptr<const engine_gfx::Frame> frame) {
                const auto t0 = std::chrono::steady_clock::now();
                engine_gfx::submit(std::move(frame));
                g_sfexaEngineSubmitUs.fetch_add(uint64_t(std::chrono::duration_cast<std::chrono::microseconds>(std::chrono::steady_clock::now() - t0).count()),
                                                std::memory_order_relaxed);
            };
            if (!engine_gfx::start([rt](std::shared_ptr<const PresentationFrame> frame) { rt->publishHostDrawFrame(std::move(frame)); }))
            {
                std::fprintf(stderr, "[engine] renderer did not start, native draw off\n");
                s_mode = Mode::Off;
                return;
            }
            s_engine = true;
            s_builder.init(runtime.memory().getRDRAM());
            addRecordSections(runtime);
            // The frame start native goes in first: the engine hook on 0x1A1F10 wraps it.
            if (!registerFrameStartNative(runtime) || !registerEngineHooks(runtime) || !registerGsLibraryNatives(runtime))
            {
                s_mode = Mode::Off;
                return;
            }
            // The engine's CPU-sent GIF packets (draw environment, display copy) are not read: their content comes
            // from the engine calls that send them (0x1A1F10, 0x1A23F0). Counted, never passed on.
            g_sfexaGifObserver = [](int path, const uint8_t *, uint32_t, uint32_t) -> bool
            {
                if (path != 3)
                    ++s_otherPathGif; // VU1 / VIF1 output outside the lists: not expected on this path
                else
                    ++s_path3Packets;
                return true;
            };
            // Who still kicks GIF / VIF1 DMA outside the lists (diagnostic): PC, channel register, value.
            g_sfexaHwObserver = [](uint32_t pc, uint32_t address, uint64_t value, uint32_t flags)
            {
                static uint32_t logged = 0;
                if ((flags & 1u) && (address == 0x1000A000u || address == 0x10009000u || address == 0x1000A010u ||
                                     address == 0x1000A030u || address == 0x10009010u || address == 0x10009030u) &&
                    logged < 60)
                {
                    ++logged;
                    std::fprintf(stderr, "[engine:dma] pc %08x writes %08x = %llx\n", pc, address, (unsigned long long)value);
                }
            };
        }
        else
            sfexa_survey::init();
    }
    static const PS2Runtime::RecompiledFunction hooks[kHooks] = {hook<0>, hook<1>, hook<2>, hook<3>, hook<4>};
    for (int i = 0; i < kHooks; ++i)
    {
        s_original[i] = runtime.lookupFunction(kHookAddress[i]);
        if (!s_original[i])
        {
            std::fprintf(stderr, "[native:list] no function at %08x, off\n", kHookAddress[i]);
            s_mode = Mode::Off;
            return;
        }
    }
    for (int i = 0; i < kHooks; ++i)
        runtime.registerFunction(kHookAddress[i], hooks[i]);
    if (s_mode == Mode::Verify)
        VU1Interpreter::s_kickObserver = &observeKick;
    else
    {
        // VIF1 ROW / COL as the engine sets them once (0x12EC20: STROW AAAAAAAA BBBBBBBB 1.0 1.0, STCOL 66666666).
        s_vu.row = {0xAAAAAAAAu, 0xBBBBBBBBu, 0x3F800000u, 0x3F800000u};
        s_vu.col = {0x66666666u, 0x66666666u, 0x66666666u, 0x66666666u};
        if (const char *q = std::getenv("PS2X_GIF_VIEWPORT_QWORD"); q && *q)
            s_viewportQword = int(std::strtol(q, nullptr, 0));
    }
    s_reportAt = Clock::now() + std::chrono::seconds(10);
    std::fprintf(stderr, "[native:%s] on: %zu generated programs\n", s_mode == Mode::Draw ? "draw" : "verify",
                 std::size(Gen::kPrograms));
}
} // namespace SfexaNativeList

PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA native draw list", sfexa_region::kElfName, 0x100008u, 0u, &SfexaNativeList::apply)
