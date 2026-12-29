// Unified lightweight engine hook layer for Project Geo-Fortress (SLUS-21567 / SLPM-66646).
// Design:
// - Global tables (mapId/areaId 0x495B80, main Camera 0x451244, VU1 lights 0x461370..0x4613B0,
//   LightManager 0x481980, 128-slot DynLights 0x4C79B0, 17 scene buckets 0x4C7690 & RoomFade tables)
//   are read directly from RDRAM once per frame (zero extra hooks).
// - Only active draw/cull/phase/material/projection nodes are hooked:
//     Frame/Phase: 0x1A23F0, 0x1ABE00, 0x1D9C40, 0x1BDA50, 0x1C5280, 0x28A690, 0x1E0B40, 0x1E0D90
//     Cull/Scene:  0x199AF0 (all 4 callers), 0x285CE0 (active bucket tag), 0x27A400 (room-fade ctx)
//     Models:      0x190FA0, 0x191020, 0x191070, 0x191150, 0x1912D0, 0x191390, 0x1914B0, 0x191740
//     Mat/Tex/3D:  0x1A50E0, 0x1AA9A0, 0x1A79B0 (VU1 0x2DC/0x2DF), 0x1ABF00 (3D->2D anchors)
//
// Diagnostics: set PS2X_ENGINE_HOOKS_LOG=1 (OFF by default) to log structured per-frame telemetry.
// Expanded culling: opt-in via PS2X_EXPANDED_CULL=1 or consumerFlags() & kConsumerExpandedCull (OFF by default).

#if defined(_MSC_VER) && !defined(_CRT_SECURE_NO_WARNINGS)
#define _CRT_SECURE_NO_WARNINGS
#endif
#include "sfexa_engine_hooks.h"
#include "sfexa_pt_scene.h"
#include "sfexa_region.h"
#include "game_overrides.h"
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "runtime/gs/engine_frame.h"
#include "runtime/ps2_host_menu.h"

#include <algorithm>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>

namespace sfexa_engine_hooks
{
    namespace
    {
        constexpr uint32_t kRamSize = 0x02000000u;

        // Verified US -> JP mapped globals (read directly from RDRAM once per frame)
        constexpr uint32_t kMainCamPtrAddr = sfexa_region::addr(0x00451244u);
        constexpr uint32_t kGameStateMgrPtrAddr = sfexa_region::addr(0x00451234u);
        constexpr uint32_t kBoneBufPtrAddr = sfexa_region::addr(0x004510A0u); // gp - 0x6ED0
        constexpr uint32_t kCurrentMapIdAddr = sfexa_region::addr(0x00495B80u);
        constexpr uint32_t kCurrentAreaIdAddr = sfexa_region::addr(0x00495B84u);
        constexpr uint32_t kMatBankPtrAddr = sfexa_region::addr(0x00481A44u); // 0x4819C0 + 132
        constexpr uint32_t kLightDirColorsAddr = sfexa_region::addr(0x00461370u);
        constexpr uint32_t kLightAmbientAddr = sfexa_region::addr(0x004613A0u);
        constexpr uint32_t kLightDirVecsAddr = sfexa_region::addr(0x004613B0u);
        constexpr uint32_t kSceneBucketsAddr = sfexa_region::addr(0x004C7690u); // 17 * 28 bytes (diag-only)
        constexpr uint32_t kStageEnvAddr = sfexa_region::addr(0x004C7890u);     // StageEnv (fog/sky/color)
        constexpr uint32_t kStageAabbAddr = sfexa_region::addr(0x004C7940u);    // 3 * 32-byte whole-stage AABBs
        constexpr uint32_t kDynLightTableAddr = sfexa_region::addr(0x004C79B0u);// 128 * 40 bytes
        constexpr uint32_t kFogEnableAddr = sfexa_region::addr(0x00493628u);    // bit 0: fog enable
        constexpr uint32_t kActorPoolPtrAddr = sfexa_region::addr(0x00451240u); // Actor[328] (stride 0xAC0, ally filter)
        constexpr uint32_t kGameSysPtrAddr = sfexa_region::addr(0x004957F4u);   // *(u32*)(*gs + 0x2A40) = active player Actor* (FUN_001b9030)
        // Stage 18R-1: Verified PS2 weather globals (FUN_002779b0/c0/d0, FUN_00291490/1510, FUN_00292d00/2e40; JP -0x100)
        constexpr uint32_t kWeatherOverrideAddr = sfexa_region::addr(engine_gfx::ps2_weather::kStageEnvWeatherOverrideUs);
        constexpr uint32_t kWeatherStageAddr = sfexa_region::addr(engine_gfx::ps2_weather::kStageEnvWeatherStageUs);
        constexpr uint32_t kWeatherRainMgrPtrAddr = sfexa_region::addr(engine_gfx::ps2_weather::kRainMgrPtrUs);
        constexpr uint32_t kWeatherLightningMgrPtrAddr = sfexa_region::addr(engine_gfx::ps2_weather::kLightningMgrPtrUs);
        static_assert(kWeatherOverrideAddr == engine_gfx::ps2_weather::mapAddr(engine_gfx::ps2_weather::kStageEnvWeatherOverrideUs, sfexa_region::kIsJP));
        static_assert(kWeatherStageAddr == engine_gfx::ps2_weather::mapAddr(engine_gfx::ps2_weather::kStageEnvWeatherStageUs, sfexa_region::kIsJP));
        static_assert(kWeatherRainMgrPtrAddr == engine_gfx::ps2_weather::mapAddr(engine_gfx::ps2_weather::kRainMgrPtrUs, sfexa_region::kIsJP));
        static_assert(kWeatherLightningMgrPtrAddr == engine_gfx::ps2_weather::mapAddr(engine_gfx::ps2_weather::kLightningMgrPtrUs, sfexa_region::kIsJP));

        // Verified 4 callers of 0x199AF0 (return addresses = jal_pc + 8; all < 0x2C1520 so US == JP)
        constexpr uint32_t kCullCallerNodeSingle = 0x0019123Cu;   // in 0x191150
        constexpr uint32_t kCullCallerModelInst = 0x0019166Cu;    // in 0x1914B0
        constexpr uint32_t kCullCallerWorldLayer = 0x00191934u;   // in 0x191740
        constexpr uint32_t kCullCallerWorldChunk = 0x0027AB80u;   // in 0x27AB50

        // Mapped hook entry points (used for savestate/fiber mid-function resume guard)
        constexpr uint32_t kAddrDisplayCopy = sfexa_region::addr(0x001A23F0u);
        constexpr uint32_t kAddrCamReset = sfexa_region::addr(0x001D9C40u);
        constexpr uint32_t kAddrCamBuildMatrices = sfexa_region::addr(0x001ABE00u);
        constexpr uint32_t kAddrCamProject3DTo2D = sfexa_region::addr(0x001ABF00u);
        constexpr uint32_t kAddrFieldWorldPass = sfexa_region::addr(0x001BDA50u);
        constexpr uint32_t kAddrCharaDrawShadows = sfexa_region::addr(0x001C5220u);
        constexpr uint32_t kAddrCharaDrawAll = sfexa_region::addr(0x001C5280u);
        constexpr uint32_t kAddrWorldExtraOpaque = sfexa_region::addr(0x002B3B60u);
        constexpr uint32_t kAddrOutlineDrawPass = sfexa_region::addr(0x0028A690u);
        constexpr uint32_t kAddrVfxQueue = sfexa_region::addr(0x001A8AF0u);
        constexpr uint32_t kAddrPostFxApply = sfexa_region::addr(0x001E0B40u);
        constexpr uint32_t kAddrHud2DStart = sfexa_region::addr(0x001E0D90u);
        // Gameplay-only HUD draw functions (US & JP delta 0; dialogs 0x220EC0, menus, R2 map 0x2BFA40, and fades stay visible).
        constexpr uint32_t kAddrFieldHudDraw = sfexa_region::addr(0x002A7630u);
        constexpr uint32_t kAddrFortressRadarDraw = sfexa_region::addr(0x00330440u);
        constexpr uint32_t kAddrEnemyGaugesDraw = sfexa_region::addr(0x001D2740u);
        constexpr uint32_t kAddrDamageNumbersDraw = sfexa_region::addr(0x001E6050u);
        constexpr uint32_t kAddrChargeGaugeDraw = sfexa_region::addr(0x001CC550u);
        constexpr uint32_t kAddrSceneDrawBucket = sfexa_region::addr(0x00285CE0u);
        constexpr uint32_t kAddrFrustumCull = sfexa_region::addr(0x00199AF0u);
        constexpr uint32_t kAddrRoomFadeDraw = sfexa_region::addr(0x0027A400u);
        constexpr uint32_t kAddrSetVu1ColorMulAdd = sfexa_region::addr(0x001A79B0u);
        constexpr uint32_t kAddrModelBillboard = sfexa_region::addr(0x00190FA0u);
        constexpr uint32_t kAddrModelUploadMat = sfexa_region::addr(0x00191020u);
        constexpr uint32_t kAddrModelSkinnedBones = sfexa_region::addr(0x00191070u);
        constexpr uint32_t kAddrModelDrawSingle = sfexa_region::addr(0x00191150u);
        constexpr uint32_t kAddrModelDrawRigid = sfexa_region::addr(0x001912D0u);
        constexpr uint32_t kAddrModelDrawSkinned = sfexa_region::addr(0x00191390u);
        constexpr uint32_t kAddrModelDrawInst = sfexa_region::addr(0x001914B0u);
        constexpr uint32_t kAddrModelDrawWorld = sfexa_region::addr(0x00191740u);
        constexpr uint32_t kAddrMatApply = sfexa_region::addr(0x001A50E0u);
        constexpr uint32_t kAddrTexBindBankIdx = sfexa_region::addr(0x001AA9A0u);

        inline bool readBytes(const uint8_t *rdram, uint32_t vaddr, void *dst, size_t n)
        {
            if (ps2IsScratchpadAddress(vaddr))
            {
                const uint32_t off = ps2ScratchpadOffset(vaddr);
                const uint8_t *spr = ps2GetScratchpadHostPtr();
                if (!spr || off + n > PS2_SCRATCHPAD_SIZE)
                    return false;
                std::memcpy(dst, spr + off, n);
                return true;
            }
            const uint32_t phys = vaddr & 0x1FFFFFFFu;
            if (!phys || phys + n > kRamSize)
                return false;
            std::memcpy(dst, rdram + phys, n);
            return true;
        }

        inline uint32_t readU32(const uint8_t *rdram, uint32_t vaddr)
        {
            uint32_t v = 0u;
            readBytes(rdram, vaddr, &v, 4u);
            return v;
        }

        inline int32_t readS32(const uint8_t *rdram, uint32_t vaddr)
        {
            int32_t v = 0;
            readBytes(rdram, vaddr, &v, 4u);
            return v;
        }

        inline uint16_t readU16(const uint8_t *rdram, uint32_t vaddr)
        {
            uint16_t v = 0u;
            readBytes(rdram, vaddr, &v, 2u);
            return v;
        }

        inline int16_t readS16(const uint8_t *rdram, uint32_t vaddr)
        {
            int16_t v = 0;
            readBytes(rdram, vaddr, &v, 2u);
            return v;
        }

        inline uint8_t readU8(const uint8_t *rdram, uint32_t vaddr)
        {
            uint8_t v = 0u;
            readBytes(rdram, vaddr, &v, 1u);
            return v;
        }

        inline float readF32(const uint8_t *rdram, uint32_t vaddr)
        {
            float v = 0.0f;
            readBytes(rdram, vaddr, &v, 4u);
            return v;
        }

        inline void readCString(const uint8_t *rdram, uint32_t vaddr, char *dst, size_t maxLen)
        {
            dst[0] = '\0';
            if (maxLen == 0u)
                return;
            const uint32_t phys = vaddr & 0x1FFFFFFFu;
            if (!phys || phys >= kRamSize)
                return;
            const size_t avail = std::min(maxLen - 1u, size_t(kRamSize - phys));
            size_t i = 0u;
            for (; i < avail; ++i)
            {
                const char c = char(rdram[phys + i]);
                if (c == '\0')
                    break;
                dst[i] = (c >= 32 && c < 127) ? c : '?';
            }
            dst[i] = '\0';
        }

        // Exact 64-bit FNV-1a over raw cp932 bytes (up to 24 B, trimmed of leading/trailing ASCII whitespace,
        // NEVER UTF-8 transcoded or '?' sanitized) — matches world_baker::readRawCstrTrimmed + hashCp932Name 1:1.
        inline uint64_t readAndHashRawCp932Name(const uint8_t *rdram, uint32_t vaddr) noexcept
        {
            const uint32_t phys = vaddr & 0x1FFFFFFFu;
            if (!phys || phys >= kRamSize)
                return 0ull;
            const size_t avail = std::min<size_t>(24u, size_t(kRamSize - phys));
            const uint8_t *p = rdram + phys;
            size_t end = 0u;
            while (end < avail && p[end] != 0u)
                ++end;
            size_t start = 0u;
            while (start < end && (p[start] == ' ' || p[start] == '\t' || p[start] == '\r' || p[start] == '\n'))
                ++start;
            while (end > start && (p[end - 1u] == ' ' || p[end - 1u] == '\t' || p[end - 1u] == '\r' || p[end - 1u] == '\n'))
                --end;
            if (start >= end)
                return 0ull;
            uint64_t h = 0xCBF29CE484222325ull;
            for (size_t i = start; i < end; ++i)
            {
                h ^= uint64_t(p[i]);
                h *= 0x100000001B3ull;
            }
            return h;
        }

        inline bool envFlag(const char *name)
        {
            const char *v = std::getenv(name);
            return v && v[0] != '\0' && v[0] != '0';
        }

        inline bool diagLogEnabled()
        {
            static const bool on = envFlag("PS2X_ENGINE_HOOKS_LOG");
            return on;
        }

        inline bool envExpandedCullEnabled()
        {
            static const bool on = envFlag("PS2X_EXPANDED_CULL");
            return on;
        }

        inline bool expandedCullActive()
        {
            return envExpandedCullEnabled() ||
                   ((consumerFlags().load(std::memory_order_relaxed) & kConsumerExpandedCull) != 0u);
        }

        // Automatically enable expanded frustum culling (0x199AF0) whenever Geo RT is active,
        // and guarantee clearing the bit whenever Geo RT turns OFF (0.00 ms Raster OFF overhead).
        inline void syncRtExpandedCullConsumer()
        {
            static bool s_prevRt = false;
            const bool rtOn = sfexa_pt_scene::enabled();
            if (rtOn != s_prevRt)
            {
                if (rtOn)
                    consumerFlags().fetch_or(kConsumerExpandedCull, std::memory_order_relaxed);
                else
                    consumerFlags().fetch_and(~kConsumerExpandedCull, std::memory_order_relaxed);
                s_prevRt = rtOn;
            }
        }

        inline bool captureActive()
        {
            return sfexa_pt_scene::captureNeeded() || diagLogEnabled() ||
                   ((consumerFlags().load(std::memory_order_relaxed) & kConsumerMetadata) != 0u);
        }

        struct RuntimeState
        {
            FrameMetadata live;
            FrameMetadata completed;
            uint64_t frameCounter = 0u;
            bool inFieldFrame = false;
            bool rdramSnapshotDone = false;
            // Lightweight unconditional phase tracker (updated in ~10 integer stores/frame -> 0.00 ms Classic overhead).
            RenderPhase lightPhase = RenderPhase::FrameStart;
            bool lightInFieldFrame = false;

            // Active traversal context (set during scene/model/room-fade callbacks)
            SceneObjectClass activeObjClass = SceneObjectClass::Unknown;
            uint8_t activeBucketId = 0xFFu;
            uint32_t activeSceneObj = 0u;
            uint32_t activeModelInst = 0u;
            uint32_t activeNodePtr = 0u;
            uint16_t activeNodeFlags = 0u;
            uint8_t activeBillboardMode = 0u;
            bool activeIsWorldLayered = false;
            bool activeIsRoomFade = false;
            float activeRoomFadeAlpha = 1.0f;
            float activeWorldMat[16] = {};
            bool activeWorldMatValid = false;
            uint32_t activeBoneOffset = 0u;
            uint16_t activeBoneCount = 0u;
            float activeVu1MulAlpha = 1.0f;
            uint32_t lastTexBankId = 0xFFFFFFFFu;
            uint32_t lastTexIdx = 0xFFFFFFFFu;
            uint32_t lastTexEntry = 0u;
            uint32_t activeModelIndex = kInvalidIndex;
            uint32_t activeMaterialIndex = kInvalidIndex;

            // Cached non-field / last-seen camera so cached-camera screens (e.g. Equipment 3D preview)
            // retain a valid CameraSnapshot without triggering false camera cuts.
            uint32_t lastCamAddr = 0u;
            CameraSnapshot lastCamSnapshot{};
            bool hasLastCam = false;

            // Previous-frame camera state for deterministic camera-cut detection
            bool pendingCamReset = false;
            bool hasPrevCam = false;
            int32_t prevMapId = -1;
            int32_t prevAreaId = -1;
            uint32_t prevCamMode = 0u;
            uint32_t prevCamCaller = 0u;
            float prevEye[3] = {};
            float prevTarget[3] = {};
            float prevFovDeg = 0.0f;
        };

        RuntimeState &state()
        {
            static RuntimeState s{};
            return s;
        }

        inline void setLightPhase(RenderPhase p)
        {
            state().lightPhase = p;
        }

        void setPhase(RenderPhase p)
        {
            RuntimeState &s = state();
            s.lightPhase = p;
            if (s.live.currentPhase != p)
            {
                s.live.currentPhase = p;
                ++s.live.phaseTransitionCount;
            }
            s.live.phaseSeenMask |= (1u << uint32_t(p));
        }

        // Exact ELF 0x4376C0 17-bucket table (verified US & JP):
        //   B0=LAYER, B5=OBJECT/DOOR/TBOX/SWITCH/SAVE/G-BALL, B6=STATUE, B7=SYMBOL, B9=SHRINE,
        //   B10=GUIDEPOST, B11=PARTICLE, B12=MYTHRIL, B13=ITEM, B14=GATE, B15=LIGHT, B16=SPHERE_CAMERA.
        SceneObjectClass classifyBucket(uint32_t bucketId)
        {
            switch (bucketId)
            {
            case 0u: return SceneObjectClass::WorldTerrain;
            case 5u:
            case 6u:
            case 7u:
            case 9u:
            case 10u: return SceneObjectClass::SceneProp;
            case 11u: return SceneObjectClass::Vfx;
            case 12u: return SceneObjectClass::DynMapProp;
            case 13u: return SceneObjectClass::OutlinedInteractable;
            case 14u: return SceneObjectClass::Gate;
            case 15u: return SceneObjectClass::DynLightEval;
            default: return SceneObjectClass::OtherBucket;
            }
        }

        void populateCameraFields(const uint8_t *rdram, uint32_t camAddr, uint32_t caller, bool isMainField,
                                  CameraSnapshot &c)
        {
            c.camAddr = camAddr;
            c.caller = caller;
            c.isMainFieldCam = isMainField;
            readBytes(rdram, camAddr + 0x00u, c.eye, 12u);
            readBytes(rdram, camAddr + 0x10u, c.target, 12u);
            readBytes(rdram, camAddr + 0x20u, c.view, 64u);
            readBytes(rdram, camAddr + 0x60u, c.viewProj, 64u);
            c.rollS16 = readS16(rdram, camAddr + 0xA0u);
            c.fovU16 = readU16(rdram, camAddr + 0xA2u);
            c.rollDeg = float(c.rollS16) * (360.0f / 65536.0f);
            c.fovDeg = float(c.fovU16) * (360.0f / 65536.0f);
            c.nearPlane = readF32(rdram, camAddr + 0xA4u);
            c.farPlane = readF32(rdram, camAddr + 0xA8u);
            c.aspect = readF32(rdram, camAddr + 0xACu);
            readBytes(rdram, camAddr + 0xB0u, c.viewport, 16u);
            c.projM00 = readF32(rdram, camAddr + 0xC8u);
            c.projM11 = readF32(rdram, camAddr + 0xCCu);
            c.camMode = readU32(rdram, camAddr + 0x140u);
            c.camSubMode = readU32(rdram, camAddr + 0x144u);
            c.camState = readU32(rdram, camAddr + 0x180u);
            c.overrideFlag = readU32(rdram, camAddr + 0x1E4u);

            c.mapId = readS32(rdram, kCurrentMapIdAddr);
            c.areaId = readS32(rdram, kCurrentAreaIdAddr);
            sfexa_region::resolveFallbackGeoHallMapArea(rdram, c.mapId, c.areaId);
            const uint32_t gsm = readU32(rdram, kGameStateMgrPtrAddr) & 0x1FFFFFFFu;
            c.gameMode = (gsm && gsm + 0x30u <= kRamSize) ? readS32(rdram, gsm + 0x14u) : -1;
            c.valid = true;
        }

        // Refresh cached camera for non-field frames that submit 3D models without re-calling 0x1ABE00
        // (e.g., Equipment 3D character preview), keeping viewProj/mapId current and cameraCut false.
        void restoreCachedCameraIfNeeded(const uint8_t *rdram)
        {
            RuntimeState &s = state();
            if (s.live.camera.valid || !s.hasLastCam || !s.lastCamAddr || s.lastCamAddr + 0x1ECu > kRamSize)
                return;
            // Only populate cached camera when 3D geometry is actually submitted on a non-field frame.
            if (s.live.models.empty() && ((s.live.phaseSeenMask & (1u << uint32_t(RenderPhase::NonField3D))) == 0u))
                return;

            CameraSnapshot &c = s.live.camera;
            c = s.lastCamSnapshot;
            populateCameraFields(rdram, s.lastCamAddr, s.lastCamSnapshot.caller, false, c);
            c.cutReasonMask = kCutNone;
            c.cameraCut = false;
            s.lastCamSnapshot = c;
            s.prevCamCaller = c.caller;
        }

        // Direct once-per-frame RDRAM read of global tables (strictly gated on Geo RT or diag logging;
        // 0.00 us overhead in Classic Geo, RMV/Upscaler, and Native Interp):
        // - VU1 dir/ambient lights (0x461370..0x4613B0) & 128-slot dynamic light table (0x4C79B0, stride 0x28)
        // - StageEnv (0x4C7890: fog, skybox bank, sky clear RGBA, 3 stage AABBs)
        // - ActorPool (0x451240, 328 * 0xAC0): ally-only (faction 0..1) modelInst filter for kActorAlly
        // - 17 scene buckets (0x4C7690) & RoomFade telemetry: diagLogEnabled() only
        void snapshotRdramGlobals(const uint8_t *rdram)
        {
            if (!sfexa_pt_scene::enabled() && !diagLogEnabled())
                return;
            RuntimeState &s = state();
            if (s.rdramSnapshotDone)
                return;
            s.rdramSnapshotDone = true;

            // 1. Lights
            LightSnapshot &L = s.live.lights;
            readBytes(rdram, kLightDirColorsAddr, L.dirColor, sizeof(L.dirColor));
            readBytes(rdram, kLightAmbientAddr, L.ambient, sizeof(L.ambient));
            readBytes(rdram, kLightDirVecsAddr, L.dirVecNeg, sizeof(L.dirVecNeg));

            L.dynLights.clear();
            const uint32_t dlBase = kDynLightTableAddr & 0x1FFFFFFFu;
            if (dlBase + 128u * 0x28u <= kRamSize)
            {
                for (uint16_t i = 0u; i < 128u; ++i)
                {
                    const uint8_t *slot = rdram + dlBase + size_t(i) * 0x28u;
                    int32_t type = -1;
                    std::memcpy(&type, slot + 0x20u, 4u);
                    if (type == -1)
                        continue;
                    DynLightRecord r{};
                    std::memcpy(r.pos, slot + 0x00u, 12u);
                    std::memcpy(&r.radius, slot + 0x0Cu, 4u);
                    std::memcpy(r.color, slot + 0x10u, 12u);
                    std::memcpy(&r.intensity, slot + 0x1Cu, 4u);
                    r.type = type;
                    std::memcpy(&r.invRadius, slot + 0x24u, 4u);
                    r.slotIndex = i;
                    L.dynLights.push_back(r);
                }
            }
            L.valid = true;

            // 2. Scene buckets (0x4C7690, 17 * 28 bytes) & Bucket 0 RoomFade telemetry (diag-only)
            if (diagLogEnabled())
            {
                const uint32_t bBase = kSceneBucketsAddr & 0x1FFFFFFFu;
                if (bBase + 17u * 28u <= kRamSize)
                {
                    for (uint32_t b = 0u; b < 17u; ++b)
                    {
                        uint32_t p = readU32(rdram, bBase + b * 28u + 8u) & 0x1FFFFFFFu;
                        uint32_t activeCnt = 0u;
                        for (uint32_t guard = 0u; p && p + 0x28u <= kRamSize && guard < 512u; ++guard)
                        {
                            const uint16_t f18 = readU16(rdram, p + 0x18u);
                            if ((f18 & 0x0040u) == 0u)
                                ++activeCnt;
                            if (b == 0u && p + 0xFCu <= kRamSize)
                            {
                                const int32_t rcnt = readS32(rdram, p + 0xF4u);
                                const uint32_t rarr = readU32(rdram, p + 0xF8u) & 0x1FFFFFFFu;
                                if (rcnt > 0 && rcnt < 64 && rarr && rarr + uint32_t(rcnt) * 0x60u <= kRamSize)
                                {
                                    s.live.cull.roomFadeEntries += uint32_t(rcnt);
                                    for (int32_t i = 0; i < rcnt; ++i)
                                    {
                                        const float a = readF32(rdram, rarr + uint32_t(i) * 0x60u + 0x50u);
                                        if (a < s.live.cull.minRoomFadeAlpha)
                                            s.live.cull.minRoomFadeAlpha = a;
                                        if (a <= 0.0f) ++s.live.cull.roomFadeSkipped;
                                        else if (a < 0.999f) ++s.live.cull.roomFadePartial;
                                    }
                                }
                            }
                            p = readU32(rdram, p + 0x24u) & 0x1FFFFFFFu;
                        }
                        s.live.bucketActiveCounts[b] = activeCnt;
                        s.live.sceneObjectsActive += activeCnt;
                    }
                }
            }

            // 3. StageEnv @ 0x4C7890 (JP -0x100): fog, skybox cubemap bank, sky clear RGBA, 3 AABBs
            // Note: StageEnv+0x50 (worldColorMul) and +0x60 (charaColorMul) are already baked by PS2 into
            // VU1 vertex colors (FUN_002776c0/00279ab0/0027c400); do not re-apply.
            const uint32_t envBase = kStageEnvAddr & 0x1FFFFFFFu;
            if (envBase + 0xA8u <= kRamSize)
            {
                StageEnvSnapshot &se = s.live.stageEnv;
                se.skyTexBankId = readS32(rdram, envBase + 0x74u);
                se.fogNear = readF32(rdram, envBase + 0x7Cu);
                se.fogFar = readF32(rdram, envBase + 0x80u);
                readBytes(rdram, envBase + 0x84u, se.fogRGB, 3u);
                readBytes(rdram, envBase + 0x88u, se.skyClearRGBA, 4u);
                se.fogEnableBits = readU32(rdram, kFogEnableAddr);
                const uint32_t aabbBase = kStageAabbAddr & 0x1FFFFFFFu;
                if (aabbBase + 3u * 32u <= kRamSize)
                {
                    for (uint32_t ai = 0u; ai < 3u; ++ai)
                    {
                        float raw[8] = {};
                        readBytes(rdram, aabbBase + ai * 32u, raw, sizeof(raw));
                        se.stageAabb[ai][0] = raw[0];
                        se.stageAabb[ai][1] = raw[1];
                        se.stageAabb[ai][2] = raw[2];
                        se.stageAabb[ai][3] = raw[4];
                        se.stageAabb[ai][4] = raw[5];
                        se.stageAabb[ai][5] = raw[6];
                    }
                }
                se.valid = true;
            }

            // 3b. Weather state (FUN_002779d0 @ 0x4C7930..34 + RainMgr @ *(0x4513A0) + LightningMgr @ *(0x4513AC), JP -0x100)
            {
                const int32_t wOverride = readS32(rdram, kWeatherOverrideAddr);
                const int32_t wStage = readS32(rdram, kWeatherStageAddr);
                const uint32_t rainMgrPtr = readU32(rdram, kWeatherRainMgrPtrAddr) & 0x1FFFFFFFu;
                bool hasRainMgr = false;
                int16_t rainActiveFlag = 0;
                float rainFade = 0.0f;
                if (rainMgrPtr && rainMgrPtr + engine_gfx::ps2_weather::kRainMgrMinSize <= kRamSize)
                {
                    hasRainMgr = true;
                    rainActiveFlag = readS16(rdram, rainMgrPtr + engine_gfx::ps2_weather::kRainMgrActiveOff);
                    rainFade = readF32(rdram, rainMgrPtr + engine_gfx::ps2_weather::kRainMgrFadeOff);
                }
                const uint32_t lightMgrPtr = readU32(rdram, kWeatherLightningMgrPtrAddr) & 0x1FFFFFFFu;
                bool hasLightMgr = false;
                int16_t lightActiveFlag = 0;
                float lightFlashEnv = 0.0f;
                float lightFlashScale = 1.0f;
                if (lightMgrPtr && lightMgrPtr + engine_gfx::ps2_weather::kLightMgrMinSize <= kRamSize)
                {
                    hasLightMgr = true;
                    lightActiveFlag = readS16(rdram, lightMgrPtr + engine_gfx::ps2_weather::kLightMgrActiveOff);
                    lightFlashEnv = readF32(rdram, lightMgrPtr + engine_gfx::ps2_weather::kLightMgrFlashEnvOff);
                    lightFlashScale = readF32(rdram, lightMgrPtr + engine_gfx::ps2_weather::kLightMgrFlashScaleOff);
                }
                const auto classified = engine_gfx::ps2_weather::classify(
                    wOverride, wStage, hasRainMgr, rainActiveFlag, rainFade,
                    hasLightMgr, lightActiveFlag, lightFlashEnv, lightFlashScale);
                s.live.weather.valid = true;
                s.live.weather.weatherId = classified.weatherId;
                s.live.weather.rainIntensity = classified.rainIntensity;
                s.live.weather.lightningFlash = classified.lightningFlash;
            }

            // 4. Actor Pool @ *(uint32_t*)0x451240 (JP -0x100, 328 * 0xAC0): collect ally (faction 0..1)
            // modelInst pointers for PtGbufferCS kSemActorAlly AND extract playable hero world position
            // (canonical player = *(u32*)(*(u32*)0x4957F4 + 0x2A40) at +0x520, fallback ActorPool faction 0 -> 1).
            s.live.allyModelInsts.clear();
            s.live.heroPosValid = false;
            s.live.heroPos[0] = s.live.heroPos[1] = s.live.heroPos[2] = 0.0f;

            auto tryReadActorPos = [&](uint32_t actorPhys, float outPos[3]) -> bool {
                if (actorPhys < 0x100000u || actorPhys + 0xAC0u > kRamSize)
                    return false;
                if (readU16(rdram, actorPhys + 0xAB0u) == 0u)
                    return false;
                float tmp[3] = {};
                if (!readBytes(rdram, actorPhys + 0x520u, tmp, sizeof(tmp)))
                    return false;
                if (!std::isfinite(tmp[0]) || !std::isfinite(tmp[1]) || !std::isfinite(tmp[2]) ||
                    std::fabs(tmp[0]) > 1e6f || std::fabs(tmp[1]) > 1e6f || std::fabs(tmp[2]) > 1e6f)
                    return false;
                outPos[0] = tmp[0];
                outPos[1] = tmp[1];
                outPos[2] = tmp[2];
                return true;
            };

            const uint32_t gsPhys = readU32(rdram, kGameSysPtrAddr) & 0x1FFFFFFFu;
            if (gsPhys >= 0x100000u && gsPhys + 0x2A50u <= kRamSize)
            {
                const uint32_t playerPhys = readU32(rdram, gsPhys + 0x2A40u) & 0x1FFFFFFFu;
                if (tryReadActorPos(playerPhys, s.live.heroPos))
                    s.live.heroPosValid = true;
            }

            float fallbackAllyPos[3] = {};
            bool hasFallbackAllyPos = false;
            const uint32_t actorBase = readU32(rdram, kActorPoolPtrAddr) & 0x1FFFFFFFu;
            if (actorBase && actorBase + 328u * 0xAC0u <= kRamSize)
            {
                for (uint32_t ai = 0u; ai < 328u; ++ai)
                {
                    const uint32_t a = actorBase + ai * 0xAC0u;
                    if (readU16(rdram, a + 0xAB0u) == 0u)
                        continue;
                    const int16_t faction = readS16(rdram, a + 0x08u);
                    if (faction != 0 && faction != 1)
                        continue;
                    const uint32_t mInst = readU32(rdram, a + 0x20u) & 0x1FFFFFFFu;
                    if (mInst)
                        s.live.allyModelInsts.push_back(mInst);
                    if (!s.live.heroPosValid)
                    {
                        if (faction == 0 && tryReadActorPos(a, s.live.heroPos))
                            s.live.heroPosValid = true;
                        else if (!hasFallbackAllyPos && tryReadActorPos(a, fallbackAllyPos))
                            hasFallbackAllyPos = true;
                    }
                }
            }
            if (!s.live.heroPosValid && hasFallbackAllyPos)
            {
                std::memcpy(s.live.heroPos, fallbackAllyPos, sizeof(s.live.heroPos));
                s.live.heroPosValid = true;
            }
        }

        void logFrameDiagnostics(const FrameMetadata &f)
        {
            if (!diagLogEnabled())
                return;
            // Log frames 1..5, every camera cut, every room-fade partial/skip transition, and every 60th frame.
            static uint32_t prevRfSkipped = 0u, prevRfPartial = 0u;
            static float prevMinA = 1.0f;
            static uint32_t prevNonFieldCaller = 0u;
            const bool rfChanged = (f.cull.roomFadeSkipped != prevRfSkipped) ||
                                   (f.cull.roomFadePartial != prevRfPartial) ||
                                   (std::fabs(f.cull.minRoomFadeAlpha - prevMinA) > 0.01f);
            const bool nfChanged = (f.lastNonFieldCamCaller != 0u && f.lastNonFieldCamCaller != prevNonFieldCaller);
            prevRfSkipped = f.cull.roomFadeSkipped;
            prevRfPartial = f.cull.roomFadePartial;
            prevMinA = f.cull.minRoomFadeAlpha;
            if (f.lastNonFieldCamCaller != 0u)
                prevNonFieldCaller = f.lastNonFieldCamCaller;

            const bool shouldLog = (f.frameIndex <= 5u) || f.camera.cameraCut || rfChanged || nfChanged || ((f.frameIndex % 60u) == 0u);
            if (!shouldLog)
                return;

            uint32_t skinnedModels = 0u, billboardModels = 0u, roomFadeModels = 0u;
            uint32_t emissiveMats = 0u, uvScrollMats = 0u, envMapMats = 0u;
            for (const ModelSubmitRecord &m : f.models)
            {
                if (m.isSkinned) ++skinnedModels;
                if (m.billboardMode != 0u) ++billboardModels;
                if (m.isRoomFade) ++roomFadeModels;
            }
            for (const MaterialRecord &mat : f.materials)
            {
                if ((mat.matFlags & 0x0002u) != 0u ||
                    (mat.emissiveRgb[0] + mat.emissiveRgb[1] + mat.emissiveRgb[2]) > 0.5f)
                    ++emissiveMats;
                if (mat.hasUvScroll) ++uvScrollMats;
                if (mat.hasEnvMap) ++envMapMats;
            }

            uint32_t dirDyn = 0u, ptDyn = 0u;
            for (const DynLightRecord &dl : f.lights.dynLights)
            {
                if (dl.type == 1) ++dirDyn;
                else if (dl.type == 2) ++ptDyn;
            }

            std::fprintf(
                stderr,
                "[sfexa:hooks] frame=%llu reg=%s map=(%d,%d) gmode=0x%X cam=0x%06X(caller=0x%06X valid=%u field=%u mode=%u) "
                "eye=(%.1f,%.1f,%.1f) fov=%.2f asp=%.3f cut=%u(0x%X) nfCams=%u(last=0x%06X)\n"
                "  phasesMask=0x%04X transitions=%u models=%zu(skinned=%u bb=%u roomFade=%u) bones=%zu "
                "mats=%zu(em=%u uv=%u env=%u) texBinds=%u overlays3D=%zu\n"
                "  lights: dynTotal=%zu(sun=%u pt=%u) amb=(%.2f,%.2f,%.2f) L0col=(%.2f,%.2f,%.2f)\n"
                "  cull[191150/1914B0/191740/27AB50]: tested=%u/%u/%u/%u culled=%u/%u/%u/%u rescued=%u/%u/%u/%u "
                "roomFade(ent=%u skip=%u part=%u minA=%.3f min2DFw=%.3f)\n"
                "  buckets(active=%u): B0=%u B5=%u B6=%u B10=%u B11=%u B12=%u B13=%u B14=%u B15=%u allies=%zu\n"
                "  stageEnv(valid=%u): skyBank=%d fog=(%.0f..%.0f rgb=%u,%u,%u en=0x%X) skyClear=(%u,%u,%u,%u) weather(id=%d rain=%.2f flash=%.2f)\n",
                (unsigned long long)f.frameIndex, sfexa_region::kSerial,
                f.camera.mapId, f.camera.areaId, f.camera.gameMode,
                f.camera.camAddr, f.camera.caller, f.camera.valid ? 1u : 0u,
                f.camera.isMainFieldCam ? 1u : 0u, f.camera.camMode,
                f.camera.eye[0], f.camera.eye[1], f.camera.eye[2],
                f.camera.fovDeg, f.camera.aspect,
                f.camera.cameraCut ? 1u : 0u, f.camera.cutReasonMask,
                f.nonFieldCamCallCount, f.lastNonFieldCamCaller,
                f.phaseSeenMask, f.phaseTransitionCount,
                f.models.size(), skinnedModels, billboardModels, roomFadeModels, f.boneMatrices.size(),
                f.materials.size(), emissiveMats, uvScrollMats, envMapMats, f.texBindCount, f.overlays3D.size(),
                f.lights.dynLights.size(), dirDyn, ptDyn,
                f.lights.ambient[0], f.lights.ambient[1], f.lights.ambient[2],
                f.lights.dirColor[0][0], f.lights.dirColor[0][1], f.lights.dirColor[0][2],
                f.cull.tested[0], f.cull.tested[1], f.cull.tested[2], f.cull.tested[3],
                f.cull.culled[0], f.cull.culled[1], f.cull.culled[2], f.cull.culled[3],
                f.cull.rescued[0], f.cull.rescued[1], f.cull.rescued[2], f.cull.rescued[3],
                f.cull.roomFadeEntries, f.cull.roomFadeSkipped, f.cull.roomFadePartial,
                f.cull.minRoomFadeAlpha, f.cull.minVu1MulAlpha,
                f.sceneObjectsActive,
                f.bucketActiveCounts[0], f.bucketActiveCounts[5], f.bucketActiveCounts[6],
                f.bucketActiveCounts[10], f.bucketActiveCounts[11], f.bucketActiveCounts[12],
                f.bucketActiveCounts[13], f.bucketActiveCounts[14], f.bucketActiveCounts[15],
                f.allyModelInsts.size(),
                f.stageEnv.valid ? 1u : 0u, f.stageEnv.skyTexBankId,
                f.stageEnv.fogNear, f.stageEnv.fogFar,
                f.stageEnv.fogRGB[0], f.stageEnv.fogRGB[1], f.stageEnv.fogRGB[2], f.stageEnv.fogEnableBits,
                f.stageEnv.skyClearRGBA[0], f.stageEnv.skyClearRGBA[1], f.stageEnv.skyClearRGBA[2], f.stageEnv.skyClearRGBA[3],
                f.weather.weatherId, f.weather.rainIntensity, f.weather.lightningFlash);

            if (f.frameIndex == 2u)
            {
                const size_t nMat = std::min<size_t>(f.materials.size(), 4u);
                for (size_t i = 0u; i < nMat; ++i)
                {
                    const MaterialRecord &mr = f.materials[i];
                    std::fprintf(stderr,
                                 "  [mat#%zu] name='%s' idx=%d flags=0x%04X em=(%.1f,%.1f,%.1f) uv=%u env=%u tex=(%u,%u)\n",
                                 i, mr.name, int(mr.matIdx), mr.matFlags,
                                 mr.emissiveRgb[0], mr.emissiveRgb[1], mr.emissiveRgb[2],
                                 mr.hasUvScroll, mr.hasEnvMap, mr.texBankId, mr.texIdx);
                }
                const size_t nMod = std::min<size_t>(f.models.size(), 4u);
                for (size_t i = 0u; i < nMod; ++i)
                {
                    const ModelSubmitRecord &md = f.models[i];
                    std::fprintf(stderr,
                                 "  [mod#%zu] inst=0x%06X class=%s phase=%s skin=%u bones=%u bb=%u fade=%.2f mulA=%.3f pos=(%.1f,%.1f,%.1f) node='%s'\n",
                                 i, md.modelInst, sceneObjectClassName(md.objectClass), renderPhaseName(md.phase),
                                 md.isSkinned, md.boneCount, md.billboardMode, md.roomFadeAlpha, md.vu1MulAlpha,
                                 md.worldMat[12], md.worldMat[13], md.worldMat[14], md.nodeName);
                }
                const size_t nOv = std::min<size_t>(f.overlays3D.size(), 3u);
                for (size_t i = 0u; i < nOv; ++i)
                {
                    const Overlay3DAnchor &ov = f.overlays3D[i];
                    std::fprintf(stderr,
                                 "  [ov3d#%zu] caller=0x%06X world=(%.1f,%.1f,%.1f) -> scr=(%.1f,%.1f,%.1f)\n",
                                 i, ov.caller, ov.worldPos[0], ov.worldPos[1], ov.worldPos[2],
                                 ov.screenPos[0], ov.screenPos[1], ov.screenPos[2]);
                }
            }
        }

        // Homogeneous clip-space 6-plane frustum test for 0x199AF0(AABB *a0, float mvp[16] *a1, float near, float far).
        // Avoids division by cw and correctly retains large chunks straddling the near plane (1 <= outNear <= 7)
        // while still rejecting boxes wholly outside any single expanded frustum plane (out* == 8).
        bool passesExpandedFrustum(const uint8_t *rdram, uint32_t aabbAddr, uint32_t mvpAddr,
                                   float nearPlane, float farPlane, float padX, float padY, float padYTop,
                                   float behindPad, float refWx, float refWy)
        {
            float box[8];
            float m[16];
            if (!readBytes(rdram, aabbAddr, box, sizeof(box)) || !readBytes(rdram, mvpAddr, m, sizeof(m)))
                return false;

            const float minX = box[0], minY = box[1], minZ = box[2];
            const float maxX = box[4], maxY = box[5], maxZ = box[6];
            const float drawScale = std::max(1.0f, ps2_host_menu::drawDistanceScale());
            const float maxFar = farPlane * drawScale;
            const float minNear = (behindPad > 0.0f) ? -behindPad : std::max(1.0f, nearPlane * 0.5f);
            const float limX = 1.0f + padX;
            const float limYBottom = 1.0f + padY;
            const float limYTop = 1.0f + padYTop;

            int outNear = 0, outFar = 0, outLeft = 0, outRight = 0, outBottom = 0, outTop = 0;
            for (int c = 0; c < 8; ++c)
            {
                const float x = (c & 1) ? maxX : minX;
                const float y = (c & 2) ? maxY : minY;
                const float z = (c & 4) ? maxZ : minZ;

                const float cx = m[0] * x + m[4] * y + m[8] * z + m[12];
                const float cy = m[1] * x + m[5] * y + m[9] * z + m[13];
                const float cw = m[3] * x + m[7] * y + m[11] * z + m[15];

                // When behindPad > 0 (Geo RT only), retain off-camera shadow/reflection casters behind and beside
                // the near plane using a positive reference depth floor so lateral/vertical bounds stay valid for cw <= 0.
                const float effWx = (behindPad > 0.0f) ? std::max(cw, refWx) : cw;
                const float effWy = (behindPad > 0.0f) ? std::max(cw, refWy) : cw;

                if (cw < minNear) ++outNear;
                if (cw > maxFar) ++outFar;
                if (cx < -limX * effWx) ++outLeft;
                if (cx > limX * effWx) ++outRight;
                if (cy < -limYBottom * effWy) ++outBottom;
                if (cy > limYTop * effWy) ++outTop;
            }
            return !(outNear == 8 || outFar == 8 || outLeft == 8 || outRight == 8 || outBottom == 8 || outTop == 8);
        }

        // ---- Original function pointers (minimal 23-hook set) ----
        PS2Runtime::RecompiledFunction s_origDisplayCopy{};       // 0x1A23F0
        PS2Runtime::RecompiledFunction s_origCamReset{};          // 0x1D9C40
        PS2Runtime::RecompiledFunction s_origCamBuildMatrices{};  // 0x1ABE00
        PS2Runtime::RecompiledFunction s_origCamProject3DTo2D{};  // 0x1ABF00
        PS2Runtime::RecompiledFunction s_origFieldWorldPass{};    // 0x1BDA50
        PS2Runtime::RecompiledFunction s_origCharaDrawShadows{};  // 0x1C5220
        PS2Runtime::RecompiledFunction s_origCharaDrawAll{};      // 0x1C5280
        PS2Runtime::RecompiledFunction s_origWorldExtraOpaque{};  // 0x2B3B60
        PS2Runtime::RecompiledFunction s_origOutlineDrawPass{};   // 0x28A690
        PS2Runtime::RecompiledFunction s_origVfxQueue{};          // 0x1A8AF0
        PS2Runtime::RecompiledFunction s_origPostFxApply{};       // 0x1E0B40
        PS2Runtime::RecompiledFunction s_origHud2DStart{};        // 0x1E0D90
        PS2Runtime::RecompiledFunction s_origFieldHudDraw{};      // 0x2A7630
        PS2Runtime::RecompiledFunction s_origFortressRadarDraw{}; // 0x330440 (JP 0x330290)
        PS2Runtime::RecompiledFunction s_origEnemyGaugesDraw{};   // 0x1D2740
        PS2Runtime::RecompiledFunction s_origDamageNumbersDraw{}; // 0x1E6050
        PS2Runtime::RecompiledFunction s_origChargeGaugeDraw{};   // 0x1CC550
        PS2Runtime::RecompiledFunction s_origSceneDrawBucket{};   // 0x285CE0
        PS2Runtime::RecompiledFunction s_origFrustumCull{};       // 0x199AF0
        PS2Runtime::RecompiledFunction s_origRoomFadeDraw{};      // 0x27A400
        PS2Runtime::RecompiledFunction s_origSetVu1ColorMulAdd{}; // 0x1A79B0
        PS2Runtime::RecompiledFunction s_origModelBillboard{};    // 0x190FA0
        PS2Runtime::RecompiledFunction s_origModelUploadMat{};    // 0x191020
        PS2Runtime::RecompiledFunction s_origModelSkinnedBones{}; // 0x191070
        PS2Runtime::RecompiledFunction s_origModelDrawSingle{};   // 0x191150
        PS2Runtime::RecompiledFunction s_origModelDrawRigid{};    // 0x1912D0
        PS2Runtime::RecompiledFunction s_origModelDrawSkinned{};  // 0x191390
        PS2Runtime::RecompiledFunction s_origModelDrawInst{};     // 0x1914B0
        PS2Runtime::RecompiledFunction s_origModelDrawWorld{};    // 0x191740
        PS2Runtime::RecompiledFunction s_origMatApply{};          // 0x1A50E0
        PS2Runtime::RecompiledFunction s_origTexBindBankIdx{};    // 0x1AA9A0

        // ---- Hook Implementations (every hook checks ctx->pc == entryAddr to guard fiber/savestate resume) ----

        void resetFrameState(RuntimeState &s, uint64_t nextFrameIndex)
        {
            s.inFieldFrame = false;
            s.rdramSnapshotDone = false;
            s.lightPhase = RenderPhase::FrameStart;
            s.lightInFieldFrame = false;
            s.activeObjClass = SceneObjectClass::Unknown;
            s.activeBucketId = 0xFFu;
            s.activeSceneObj = 0u;
            s.activeModelInst = 0u;
            s.activeNodePtr = 0u;
            s.activeNodeFlags = 0u;
            s.activeBillboardMode = 0u;
            s.activeIsWorldLayered = false;
            s.activeIsRoomFade = false;
            s.activeRoomFadeAlpha = 1.0f;
            s.activeWorldMatValid = false;
            s.activeBoneOffset = 0u;
            s.activeBoneCount = 0u;
            s.activeVu1MulAlpha = 1.0f;
            s.activeModelIndex = kInvalidIndex;
            s.activeMaterialIndex = kInvalidIndex;
            s.live.resetForNewFrame(nextFrameIndex);
        }

        void hookDisplayCopy(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrDisplayCopy)
            {
                s_origDisplayCopy(rdram, ctx, runtime);
                return;
            }
            syncRtExpandedCullConsumer();
            if (captureActive())
            {
                RuntimeState &s = state();
                ++s.frameCounter;
                s.live.frameIndex = s.frameCounter;
                setPhase(RenderPhase::DisplayCopy);
                restoreCachedCameraIfNeeded(rdram);
                snapshotRdramGlobals(rdram);
                s.completed = s.live;
                logFrameDiagnostics(s.completed);
                resetFrameState(s, s.frameCounter + 1u);
            }
            else
            {
                RuntimeState &s = state();
                s.lightPhase = RenderPhase::FrameStart;
                s.lightInFieldFrame = false;
            }
            s_origDisplayCopy(rdram, ctx, runtime);
        }

        void hookCamReset(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrCamReset)
            {
                s_origCamReset(rdram, ctx, runtime);
                return;
            }
            state().pendingCamReset = true;
            s_origCamReset(rdram, ctx, runtime);
        }

        void hookCamBuildMatrices(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrCamBuildMatrices)
            {
                s_origCamBuildMatrices(rdram, ctx, runtime);
                return;
            }
            syncRtExpandedCullConsumer();
            const uint32_t camAddr = GPR_U32(ctx, 4) & 0x1FFFFFFFu;
            const uint32_t caller = GPR_U32(ctx, 31);
            s_origCamBuildMatrices(rdram, ctx, runtime);
            if (ctx->pc != caller)
                return;

            if (!captureActive())
            {
                RuntimeState &s = state();
                if (caller == 0x001D9CECu)
                {
                    s.lightInFieldFrame = true;
                    s.lightPhase = RenderPhase::WorldStart;
                }
                else if (!s.lightInFieldFrame || s.lightPhase == RenderPhase::Hud2D)
                {
                    // Non-field 3D camera (including Equipment/Shop 3D preview drawn after 0x1E0D90 on the transition frame).
                    s.lightPhase = RenderPhase::NonField3D;
                }
                return;
            }
            if (!camAddr || camAddr + 0x1ECu > kRamSize)
                return;

            RuntimeState &s = state();
            const uint32_t mainCamPtr = readU32(rdram, kMainCamPtrAddr) & 0x1FFFFFFFu;
            const bool isMainField = (caller == 0x001D9CECu) && (camAddr == mainCamPtr);

            if (isMainField)
            {
                s.inFieldFrame = true;
                s.lightInFieldFrame = true;
                setPhase(RenderPhase::WorldStart);
            }
            else
            {
                ++s.live.nonFieldCamCallCount;
                s.live.lastNonFieldCamCaller = caller;
                if (!s.inFieldFrame || s.live.currentPhase == RenderPhase::Hud2D)
                    setPhase(RenderPhase::NonField3D);
            }

            // Always cache the latest non-field camera setup (e.g., Equipment 3D preview opens via 0x23DEFC
            // on the transition frame while field is still drawing, then reuses that camera on subsequent frames).
            if (!isMainField)
            {
                CameraSnapshot cached{};
                populateCameraFields(rdram, camAddr, caller, false, cached);
                s.lastCamAddr = camAddr;
                s.lastCamSnapshot = cached;
                s.hasLastCam = true;
            }

            // Capture main field camera (or first 3D camera on non-field screens like Title/Cutscene/Shop).
            if (!isMainField && s.live.camera.valid)
                return;

            CameraSnapshot &c = s.live.camera;
            populateCameraFields(rdram, camAddr, caller, isMainField, c);

            // Deterministic 4-signal camera-cut detector
            uint32_t cutMask = kCutNone;
            if (s.pendingCamReset)
            {
                cutMask |= kCutCamReset;
                s.pendingCamReset = false;
            }
            if (s.hasPrevCam)
            {
                if (c.mapId != s.prevMapId || c.areaId != s.prevAreaId)
                    cutMask |= kCutMapChange;
                if (c.camMode != s.prevCamMode)
                    cutMask |= kCutCamModeChange;
                if (c.caller != s.prevCamCaller)
                    cutMask |= kCutCallerSwitch;
                const float dex = c.eye[0] - s.prevEye[0];
                const float dey = c.eye[1] - s.prevEye[1];
                const float dez = c.eye[2] - s.prevEye[2];
                const float dtx = c.target[0] - s.prevTarget[0];
                const float dty = c.target[1] - s.prevTarget[1];
                const float dtz = c.target[2] - s.prevTarget[2];
                const float eyeDistSq = dex * dex + dey * dey + dez * dez;
                const float tgtDistSq = dtx * dtx + dty * dty + dtz * dtz;
                if (eyeDistSq > 160000.0f || tgtDistSq > 160000.0f || std::fabs(c.fovDeg - s.prevFovDeg) > 10.0f)
                    cutMask |= kCutPoseJump;
            }
            c.cutReasonMask = cutMask;
            c.cameraCut = (cutMask != kCutNone);

            s.lastCamAddr = camAddr;
            s.lastCamSnapshot = c;
            s.hasLastCam = true;

            s.hasPrevCam = true;
            s.prevMapId = c.mapId;
            s.prevAreaId = c.areaId;
            s.prevCamMode = c.camMode;
            s.prevCamCaller = c.caller;
            std::memcpy(s.prevEye, c.eye, 12u);
            std::memcpy(s.prevTarget, c.target, 12u);
            s.prevFovDeg = c.fovDeg;

            // Once-per-frame RDRAM snapshot of lights, buckets & room-fade state when world camera is ready
            if (isMainField)
                snapshotRdramGlobals(rdram);
        }

        void hookCamProject3DTo2D(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrCamProject3DTo2D || !captureActive())
            {
                s_origCamProject3DTo2D(rdram, ctx, runtime);
                return;
            }
            const uint32_t outAddr = GPR_U32(ctx, 4);
            const uint32_t inWorldAddr = GPR_U32(ctx, 5);
            const uint32_t camAddr = GPR_U32(ctx, 6);
            const uint32_t caller = GPR_U32(ctx, 31);
            Overlay3DAnchor anchor{};
            anchor.caller = caller;
            anchor.camAddr = camAddr & 0x1FFFFFFFu;
            anchor.phase = state().live.currentPhase;
            const bool hasIn = readBytes(rdram, inWorldAddr, anchor.worldPos, 12u);

            s_origCamProject3DTo2D(rdram, ctx, runtime);
            if (ctx->pc != caller)
                return;

            if (hasIn && readBytes(rdram, outAddr, anchor.screenPos, 16u))
            {
                auto &vec = state().live.overlays3D;
                if (vec.size() < 2048u)
                    vec.push_back(anchor);
            }
        }

        void hookFieldWorldPass(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrFieldWorldPass)
            {
                s_origFieldWorldPass(rdram, ctx, runtime);
                return;
            }
            const uint32_t pass = GPR_U32(ctx, 4);
            const RenderPhase ph = (pass == 0u) ? RenderPhase::WorldOpaque
                                 : (pass == 1u) ? RenderPhase::WorldTranslucent
                                 : (pass == 3u) ? RenderPhase::VfxAndOverlay3D
                                                : state().lightPhase;
            if (captureActive())
                setPhase(ph);
            else
                setLightPhase(ph);
            s_origFieldWorldPass(rdram, ctx, runtime);
        }

        // Unwind-safe return-pad trampoline & scope stack for hooks with post-call epilogues (A1-P1-07, A2-P1-02, A2-P2-01).
        struct SavedModelScope
        {
            uint32_t modelInst = 0u;
            uint32_t nodePtr = 0u;
            uint16_t nodeFlags = 0u;
            uint8_t billboardMode = 0u;
            bool isWorldLayered = false;
            bool worldMatValid = false;
            float worldMat[16] = {};
            uint32_t boneOffset = 0u;
            uint16_t boneCount = 0u;

            static SavedModelScope pushAndReset(RuntimeState &s, uint32_t nextInst, uint32_t nextNode, bool nextWorldLayered)
            {
                SavedModelScope prev{};
                prev.modelInst = s.activeModelInst;
                prev.nodePtr = s.activeNodePtr;
                prev.nodeFlags = s.activeNodeFlags;
                prev.billboardMode = s.activeBillboardMode;
                prev.isWorldLayered = s.activeIsWorldLayered;
                prev.worldMatValid = s.activeWorldMatValid;
                std::memcpy(prev.worldMat, s.activeWorldMat, sizeof(prev.worldMat));
                prev.boneOffset = s.activeBoneOffset;
                prev.boneCount = s.activeBoneCount;

                s.activeModelInst = nextInst;
                s.activeNodePtr = nextNode;
                s.activeNodeFlags = 0u;
                s.activeBillboardMode = 0u;
                s.activeIsWorldLayered = nextWorldLayered;
                s.activeWorldMatValid = false;
                s.activeBoneOffset = 0u;
                s.activeBoneCount = 0u;
                return prev;
            }

            void restore(RuntimeState &s) const
            {
                s.activeModelInst = modelInst;
                s.activeNodePtr = nodePtr;
                s.activeNodeFlags = nodeFlags;
                s.activeBillboardMode = billboardMode;
                s.activeIsWorldLayered = isWorldLayered;
                s.activeWorldMatValid = worldMatValid;
                std::memcpy(s.activeWorldMat, worldMat, sizeof(s.activeWorldMat));
                s.activeBoneOffset = boneOffset;
                s.activeBoneCount = boneCount;
            }
        };

        enum class HooksEpKind : uint8_t
        {
            Hud2D = 0,
            FrustumCull = 1,
            ObjClassScope = 2,
            BucketScope = 3,
            RoomFadeScope = 4,
            ModelScope = 5,
            ModelIdxScope = 6,
        };

        struct HooksFrame
        {
            uint32_t ra = 0u;
            uint32_t aabbAddr = 0u;
            uint32_t mvpAddr = 0u;
            uint32_t caller = 0u;
            float nearPlane = 0.0f;
            float farPlane = 0.0f;
            uint8_t kind = 0u;
            uint8_t flags = 0u; // FrustumCull: bit0 doExpand, bit1 doCap; ObjClass/Bucket: prevObjClass; RoomFade: bit0 prevRf
        };

        constexpr uint32_t kHooksReturnPad = sfexa_region::addr(0x1B6D3Cu);
        std::vector<HooksFrame> s_hooksFrames;
        std::vector<SavedModelScope> s_savedModelScopes;

        void callHooksFramed(PS2Runtime::RecompiledFunction orig, HooksFrame frame, uint8_t *rdram,
                             R5900Context *ctx, PS2Runtime *runtime);

        void hookCharaDrawShadows(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrCharaDrawShadows)
            {
                s_origCharaDrawShadows(rdram, ctx, runtime);
                return;
            }
            if (!captureActive())
            {
                setLightPhase(RenderPhase::CharaShadows);
                s_origCharaDrawShadows(rdram, ctx, runtime);
                return;
            }
            RuntimeState &s = state();
            setPhase(RenderPhase::CharaShadows);
            HooksFrame f{};
            f.kind = static_cast<uint8_t>(HooksEpKind::ObjClassScope);
            f.flags = static_cast<uint8_t>(s.activeObjClass);
            s.activeObjClass = SceneObjectClass::CharacterShadow;
            callHooksFramed(s_origCharaDrawShadows, f, rdram, ctx, runtime);
        }

        void hookCharaDrawAll(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrCharaDrawAll)
            {
                s_origCharaDrawAll(rdram, ctx, runtime);
                return;
            }
            const uint32_t flags = GPR_U32(ctx, 4);
            const RenderPhase ph = (flags & 0x200u) != 0u ? RenderPhase::VfxAndOverlay3D : RenderPhase::CharaOpaque;
            if (!captureActive())
            {
                setLightPhase(ph);
                s_origCharaDrawAll(rdram, ctx, runtime);
                return;
            }
            RuntimeState &s = state();
            setPhase(ph);
            HooksFrame f{};
            f.kind = static_cast<uint8_t>(HooksEpKind::ObjClassScope);
            f.flags = static_cast<uint8_t>(s.activeObjClass);
            s.activeObjClass = SceneObjectClass::Character;
            callHooksFramed(s_origCharaDrawAll, f, rdram, ctx, runtime);
        }

        void hookWorldExtraOpaque(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrWorldExtraOpaque)
            {
                s_origWorldExtraOpaque(rdram, ctx, runtime);
                return;
            }
            if (captureActive())
                setPhase(RenderPhase::WorldExtraOpaque);
            else
                setLightPhase(RenderPhase::WorldExtraOpaque);
            s_origWorldExtraOpaque(rdram, ctx, runtime);
        }

        void hookOutlineDrawPass(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrOutlineDrawPass)
            {
                s_origOutlineDrawPass(rdram, ctx, runtime);
                return;
            }
            if (captureActive())
                setPhase(RenderPhase::ToonOutlines);
            else
                setLightPhase(RenderPhase::ToonOutlines);
            s_origOutlineDrawPass(rdram, ctx, runtime);
        }

        void hookVfxQueue(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrVfxQueue)
            {
                s_origVfxQueue(rdram, ctx, runtime);
                return;
            }
            if (captureActive())
                setPhase(RenderPhase::VfxAndOverlay3D);
            else
                setLightPhase(RenderPhase::VfxAndOverlay3D);
            s_origVfxQueue(rdram, ctx, runtime);
        }

        void hookPostFxApply(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrPostFxApply)
            {
                s_origPostFxApply(rdram, ctx, runtime);
                return;
            }
            if (captureActive())
            {
                setPhase(RenderPhase::PostFX);
                state().activeModelIndex = kInvalidIndex;
                state().activeMaterialIndex = kInvalidIndex;
            }
            else
            {
                setLightPhase(RenderPhase::PostFX);
            }
            s_origPostFxApply(rdram, ctx, runtime);
        }

        void finishHooksFrame(uint8_t *rdram, R5900Context *ctx)
        {
            const HooksFrame f = s_hooksFrames.back();
            s_hooksFrames.pop_back();
            const auto kind = static_cast<HooksEpKind>(f.kind);
            if (kind == HooksEpKind::Hud2D)
            {
                if (captureActive())
                {
                    setPhase(RenderPhase::Hud2D);
                    state().activeModelIndex = kInvalidIndex;
                    state().activeMaterialIndex = kInvalidIndex;
                }
                else
                {
                    setLightPhase(RenderPhase::Hud2D);
                }
            }
            else if (kind == HooksEpKind::FrustumCull)
            {
                const bool doExpand = (f.flags & 1u) != 0u;
                const bool doCap = (f.flags & 2u) != 0u;
                uint32_t bucket = 4u;
                if (f.caller == kCullCallerNodeSingle) bucket = 0u;
                else if (f.caller == kCullCallerModelInst) bucket = 1u;
                else if (f.caller == kCullCallerWorldLayer) bucket = 2u;
                else if (f.caller == kCullCallerWorldChunk) bucket = 3u;

                const uint32_t culled = GPR_U32(ctx, 2);
                if (doCap)
                {
                    ++state().live.cull.tested[bucket];
                    if (culled != 0u)
                        ++state().live.cull.culled[bucket];
                }

                if (doExpand && culled != 0u && bucket < 4u)
                {
                    const float sidePad = ps2_host_menu::sideExpansion()
                                              ? std::max(0.35f, ps2_host_menu::sideColumns() / 256.0f)
                                              : 0.0f;
                    const bool rtOn = sfexa_pt_scene::enabled();
                    const bool isLargeNode = rtOn && (bucket == 0u);
                    const float padX = isLargeNode ? std::max(1.80f, 1.40f + sidePad)
                                                   : (rtOn ? std::max(0.85f, 0.55f + sidePad) : (0.50f + sidePad));
                    const float padY = isLargeNode ? 1.35f : (rtOn ? 0.65f : 0.35f);
                    const float padYTop = (rtOn && bucket >= 1u) ? 1.50f : padY;
                    const float behindPad = isLargeNode ? 2800.0f : (rtOn ? 1800.0f : 0.0f);
                    const float refWx = isLargeNode ? 2400.0f : 1500.0f;
                    const float refWy = isLargeNode ? 2400.0f : 1600.0f;
                    if (passesExpandedFrustum(rdram, f.aabbAddr, f.mvpAddr, f.nearPlane, f.farPlane,
                                              padX, padY, padYTop, behindPad, refWx, refWy))
                    {
                        SET_GPR_U64(ctx, 2, 0u); // 0 = VISIBLE
                        if (doCap)
                            ++state().live.cull.rescued[bucket];
                    }
                }
            }
            else if (kind == HooksEpKind::ObjClassScope)
            {
                state().activeObjClass = static_cast<SceneObjectClass>(f.flags);
            }
            else if (kind == HooksEpKind::BucketScope)
            {
                RuntimeState &s = state();
                s.activeObjClass = static_cast<SceneObjectClass>(f.flags);
                s.activeBucketId = static_cast<uint8_t>(f.aabbAddr);
                s.activeSceneObj = f.mvpAddr;
            }
            else if (kind == HooksEpKind::RoomFadeScope)
            {
                RuntimeState &s = state();
                s.activeIsRoomFade = (f.flags & 1u) != 0u;
                s.activeRoomFadeAlpha = f.nearPlane;
                s.activeVu1MulAlpha = f.farPlane;
            }
            else if (kind == HooksEpKind::ModelScope)
            {
                if (!s_savedModelScopes.empty())
                {
                    s_savedModelScopes.back().restore(state());
                    s_savedModelScopes.pop_back();
                }
            }
            else if (kind == HooksEpKind::ModelIdxScope)
            {
                state().activeModelIndex = f.aabbAddr;
            }
            ctx->pc = f.ra;
        }

        void hooksReturnPad(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (s_hooksFrames.empty())
            {
                std::fprintf(stderr, "[sfexa:hooks] return pad without active frame\n");
                runtime->requestStop();
                return;
            }
            finishHooksFrame(rdram, ctx);
        }

        void callHooksFramed(PS2Runtime::RecompiledFunction orig, HooksFrame frame, uint8_t *rdram,
                             R5900Context *ctx, PS2Runtime *runtime)
        {
            frame.ra = GPR_U32(ctx, 31);
            s_hooksFrames.push_back(frame);
            const size_t depth = s_hooksFrames.size();
            SET_GPR_U32(ctx, 31, kHooksReturnPad);
            orig(rdram, ctx, runtime);
            if (ctx->pc == kHooksReturnPad && s_hooksFrames.size() == depth)
                finishHooksFrame(rdram, ctx);
        }

        void hookHud2DStart(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrHud2DStart)
            {
                s_origHud2DStart(rdram, ctx, runtime);
                return;
            }
            // Disassembly-verified (FUN_001e0d90 -> jal FUN_0028b760): 0x1E0D90 runs Stage Hardware Bloom,
            // so keep PostFX active during 0x1E0D90 and enter Hud2D ONLY once 0x1E0D90 returns (via kHooksReturnPad).
            if (captureActive())
            {
                setPhase(RenderPhase::PostFX);
                state().activeModelIndex = kInvalidIndex;
                state().activeMaterialIndex = kInvalidIndex;
            }
            else
            {
                setLightPhase(RenderPhase::PostFX);
            }
            HooksFrame f{};
            f.kind = static_cast<uint8_t>(HooksEpKind::Hud2D);
            callHooksFramed(s_origHud2DStart, f, rdram, ctx, runtime);
        }

        // Gameplay HUD toggle (PS2X_HIDE_HUD / F2): skips fixed field HUD, enemy HP gauges,
        // damage numbers, and charge gauge draws while leaving HUD state updates (0x2A7590),
        // dialogs/menus (0x220EC0), R2 large map (0x2BFA40), and screen fades intact.
        template <uint32_t EntryAddr, PS2Runtime::RecompiledFunction *OrigFn>
        void hookHideableHudDraw(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc == EntryAddr && ps2_host_menu::hideHud().load(std::memory_order_relaxed))
            {
                ctx->pc = GPR_U32(ctx, 31);
                return;
            }
            (*OrigFn)(rdram, ctx, runtime);
        }

        // 0x285CE0(bucketListHeader a0, uint32_t pass a1): tags active bucket class during scene draw
        void hookSceneDrawBucket(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrSceneDrawBucket || !captureActive())
            {
                s_origSceneDrawBucket(rdram, ctx, runtime);
                return;
            }
            RuntimeState &s = state();
            const uint32_t listHdr = GPR_U32(ctx, 4) & 0x1FFFFFFFu;
            const uint32_t firstObj = listHdr ? (readU32(rdram, listHdr + 4u) & 0x1FFFFFFFu) : 0u;
            uint32_t bucketId = 0xFFu;
            if (firstObj && firstObj + 4u <= kRamSize)
            {
                const uint32_t vt = readU32(rdram, firstObj) & 0x1FFFFFFFu;
                if (vt && vt + 0x18u <= kRamSize)
                    bucketId = readU32(rdram, vt + 0x14u);
            }

            HooksFrame f{};
            f.kind = static_cast<uint8_t>(HooksEpKind::BucketScope);
            f.flags = static_cast<uint8_t>(s.activeObjClass);
            f.aabbAddr = s.activeBucketId;
            f.mvpAddr = s.activeSceneObj;
            if (bucketId < 17u)
            {
                s.activeBucketId = uint8_t(bucketId);
                s.activeObjClass = classifyBucket(bucketId);
                s.activeSceneObj = firstObj;
            }
            callHooksFramed(s_origSceneDrawBucket, f, rdram, ctx, runtime);
        }

        // 0x199AF0(const AABB *a0, const float *mvp a1, float near f12, float far f13) -> v0 (0 = visible, 1 = culled)
        void hookFrustumCull(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrFrustumCull)
            {
                s_origFrustumCull(rdram, ctx, runtime);
                return;
            }
            const bool doExpand = expandedCullActive();
            const bool doCap = captureActive();
            if (!doExpand && !doCap)
            {
                s_origFrustumCull(rdram, ctx, runtime);
                return;
            }

            HooksFrame f{};
            f.aabbAddr = GPR_U32(ctx, 4);
            f.mvpAddr = GPR_U32(ctx, 5);
            f.caller = GPR_U32(ctx, 31);
            f.nearPlane = ctx->f[12];
            f.farPlane = ctx->f[13];
            f.kind = static_cast<uint8_t>(HooksEpKind::FrustumCull);
            f.flags = (doExpand ? 1u : 0u) | (doCap ? 2u : 0u);
            callHooksFramed(s_origFrustumCull, f, rdram, ctx, runtime);
        }

        // 0x27A400(WorldChunkObj *a0, int pass a1): marks room-fade draw context & preserves VU1 alpha state
        void hookRoomFadeDraw(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrRoomFadeDraw || !captureActive())
            {
                s_origRoomFadeDraw(rdram, ctx, runtime);
                return;
            }
            RuntimeState &s = state();
            HooksFrame f{};
            f.kind = static_cast<uint8_t>(HooksEpKind::RoomFadeScope);
            f.flags = s.activeIsRoomFade ? 1u : 0u;
            f.nearPlane = s.activeRoomFadeAlpha;
            f.farPlane = s.activeVu1MulAlpha;
            s.activeIsRoomFade = true;
            callHooksFramed(s_origRoomFadeDraw, f, rdram, ctx, runtime);
        }

        // 0x1A79B0(float *addColor a0, float *mulColor a1) -> VU1 0x2DF.w per-draw / room-fade alpha
        void hookSetVu1ColorMulAdd(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrSetVu1ColorMulAdd)
            {
                s_origSetVu1ColorMulAdd(rdram, ctx, runtime);
                return;
            }
            if (captureActive())
            {
                RuntimeState &s = state();
                float mulA = 1.0f;
                if (readBytes(rdram, GPR_U32(ctx, 5) + 12u, &mulA, 4u))
                {
                    s.activeVu1MulAlpha = mulA;
                    if (s.activeIsRoomFade)
                        s.activeRoomFadeAlpha = mulA;
                    if (mulA >= 0.0f && mulA < s.live.cull.minVu1MulAlpha)
                        s.live.cull.minVu1MulAlpha = mulA;
                }
            }
            s_origSetVu1ColorMulAdd(rdram, ctx, runtime);
        }

        // 0x190FA0(Node *a0, float *outWorldMat a1): builds pre-ViewProj world matrix & billboard mode 0/1/2
        void hookModelBillboard(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrModelBillboard || !captureActive())
            {
                s_origModelBillboard(rdram, ctx, runtime);
                return;
            }
            RuntimeState &s = state();
            const uint32_t nodePtr = GPR_U32(ctx, 4) & 0x1FFFFFFFu;
            const uint32_t outMatAddr = GPR_U32(ctx, 5);
            const uint32_t ra = GPR_U32(ctx, 31);
            s.activeNodePtr = nodePtr;
            s.activeBillboardMode = 0u;
            s.activeNodeFlags = 0u;
            s.activeWorldMatValid = false;
            if (nodePtr && nodePtr + 0x4Cu <= kRamSize)
            {
                s.activeNodeFlags = readU16(rdram, nodePtr + 0x48u);
                const uint32_t n40 = readU32(rdram, nodePtr + 0x40u) & 0x1FFFFFFFu;
                const uint32_t desc = (n40 && n40 + 0x20u <= kRamSize) ? (readU32(rdram, n40 + 0x1Cu) & 0x1FFFFFFFu) : 0u;
                if (desc && desc + 0x10u <= kRamSize)
                    s.activeBillboardMode = readU8(rdram, desc);
            }
            s_origModelBillboard(rdram, ctx, runtime);
            if (ctx->pc != ra)
                return;
            if (readBytes(rdram, outMatAddr, s.activeWorldMat, 64u))
                s.activeWorldMatValid = true;
        }

        // 0x191020(SubmeshDesc *a0, float *mvpMat a1, float *worldMat a2)
        void hookModelUploadMat(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrModelUploadMat)
            {
                s_origModelUploadMat(rdram, ctx, runtime);
                return;
            }
            if (captureActive())
            {
                RuntimeState &s = state();
                if (readBytes(rdram, GPR_U32(ctx, 6), s.activeWorldMat, 64u))
                    s.activeWorldMatValid = true;
            }
            s_origModelUploadMat(rdram, ctx, runtime);
        }

        // 0x191070(ModelInstance *a0): computes world-space skinning matrices into *(gp - 0x6ED0)
        void hookModelSkinnedBones(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrModelSkinnedBones || !captureActive())
            {
                s_origModelSkinnedBones(rdram, ctx, runtime);
                return;
            }
            const uint32_t modelInst = GPR_U32(ctx, 4) & 0x1FFFFFFFu;
            const uint32_t ra = GPR_U32(ctx, 31);
            s_origModelSkinnedBones(rdram, ctx, runtime);
            if (ctx->pc != ra)
                return;

            RuntimeState &s = state();
            s.activeBoneCount = 0u;
            s.activeBoneOffset = 0u;
            if (!modelInst || modelInst + 0x18u > kRamSize)
                return;
            const uint32_t modelRes = readU32(rdram, modelInst + 0x08u) & 0x1FFFFFFFu;
            if (!modelRes || modelRes + 0x10u > kRamSize)
                return;
            const uint32_t boneIdxTbl = readU32(rdram, modelRes + 0x0Cu);
            const int16_t boneCount = readS16(rdram, modelRes + 0x06u);
            if (!boneIdxTbl || boneCount <= 0 || boneCount > 256)
                return;
            const uint32_t boneBuf = readU32(rdram, kBoneBufPtrAddr);
            if (!boneBuf)
                return;

            auto &pool = s.live.boneMatrices;
            if (pool.size() + size_t(boneCount) <= 16384u)
            {
                const size_t oldSize = pool.size();
                pool.resize(oldSize + size_t(boneCount));
                if (readBytes(rdram, boneBuf, pool.data() + oldSize, size_t(boneCount) * 64u))
                {
                    s.activeBoneOffset = uint32_t(oldSize);
                    s.activeBoneCount = uint16_t(boneCount);
                }
                else
                {
                    pool.resize(oldSize);
                }
            }
        }

        uint32_t recordModelSubmit(const uint8_t *rdram, bool isSkinned)
        {
            RuntimeState &s = state();
            // Non-field screens (e.g. Equipment 3D preview) may cache their 0x1ABE00 camera across frames
            // and submit 3D models without re-invoking 0x1ABE00 every frame; tag them cleanly as NonField3D.
            if (!s.inFieldFrame && s.live.currentPhase == RenderPhase::FrameStart)
                setPhase(RenderPhase::NonField3D);
            if (s.live.models.size() >= 4096u)
                return kInvalidIndex;
            ModelSubmitRecord r{};
            r.modelInst = s.activeModelInst;
            r.nodePtr = isSkinned ? 0u : s.activeNodePtr;
            r.sceneObjAddr = s.activeSceneObj;
            if (!isSkinned && s.activeWorldMatValid)
            {
                std::memcpy(r.worldMat, s.activeWorldMat, 64u);
                r.hasWorldMat = 1u;
            }
            r.boneOffset = isSkinned ? s.activeBoneOffset : 0u;
            r.boneCount = isSkinned ? s.activeBoneCount : 0u;
            r.nodeFlags = isSkinned ? 0u : s.activeNodeFlags;
            r.billboardMode = isSkinned ? 0u : s.activeBillboardMode;
            r.phase = s.live.currentPhase;
            r.objectClass = s.activeObjClass;
            r.bucketId = s.activeBucketId;
            r.isSkinned = isSkinned ? 1u : 0u;
            r.isRoomFade = s.activeIsRoomFade ? 1u : 0u;
            r.roomFadeAlpha = s.activeIsRoomFade ? s.activeRoomFadeAlpha : 1.0f;
            r.vu1MulAlpha = s.activeVu1MulAlpha;
            if (r.modelInst && !s.live.allyModelInsts.empty())
            {
                for (uint32_t allyInst : s.live.allyModelInsts)
                {
                    if (allyInst == r.modelInst)
                    {
                        r.isActorAlly = 1u;
                        break;
                    }
                }
            }
            if (r.nodePtr)
            {
                const uint32_t nodeDesc = readU32(rdram, r.nodePtr + 0x40u);
                if (nodeDesc)
                    readCString(rdram, nodeDesc, r.nodeName, sizeof(r.nodeName));
                // Verified via FUN_00191cc0/0019de80/00191150/001914b0/00191740:
                // *(nodePtr + 0x44) points to the PXGB0001 node table entry whose +0x00..+0x17
                // stores the exact raw cp932 mesh name (fallback to nodePtr+0x40 if +0x44 is null).
                const uint32_t pxgbEntry = readU32(rdram, r.nodePtr + 0x44u);
                if (pxgbEntry)
                    r.pxgbNameHash = readAndHashRawCp932Name(rdram, pxgbEntry);
                if (r.pxgbNameHash == 0ull && nodeDesc)
                    r.pxgbNameHash = readAndHashRawCp932Name(rdram, nodeDesc);
            }
            if (r.nodeName[0] == '\0' && r.modelInst)
            {
                const uint32_t modelRes = readU32(rdram, r.modelInst + 0x08u);
                if (modelRes)
                    readCString(rdram, modelRes + 0x20u, r.nodeName, sizeof(r.nodeName));
            }
            s.live.models.push_back(r);
            return uint32_t(s.live.models.size() - 1u);
        }

        void hookModelDrawSingle(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrModelDrawSingle || !captureActive())
            {
                s_origModelDrawSingle(rdram, ctx, runtime);
                return;
            }
            RuntimeState &s = state();
            const uint32_t inst = GPR_U32(ctx, 4) & 0x1FFFFFFFu;
            const uint32_t node = GPR_U32(ctx, 5) & 0x1FFFFFFFu;
            s_savedModelScopes.push_back(SavedModelScope::pushAndReset(s, inst, node, s.activeIsWorldLayered));
            if (node && node + 0x4Cu <= kRamSize)
                s.activeNodeFlags = readU16(rdram, node + 0x48u);
            HooksFrame f{};
            f.kind = static_cast<uint8_t>(HooksEpKind::ModelScope);
            callHooksFramed(s_origModelDrawSingle, f, rdram, ctx, runtime);
        }

        void hookModelDrawRigid(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrModelDrawRigid || !captureActive())
            {
                s_origModelDrawRigid(rdram, ctx, runtime);
                return;
            }
            RuntimeState &s = state();
            HooksFrame f{};
            f.kind = static_cast<uint8_t>(HooksEpKind::ModelIdxScope);
            f.aabbAddr = s.activeModelIndex;
            s.activeModelIndex = recordModelSubmit(rdram, false);
            s.activeWorldMatValid = false;
            s.activeBillboardMode = 0u;
            s.activeNodeFlags = 0u;
            callHooksFramed(s_origModelDrawRigid, f, rdram, ctx, runtime);
        }

        void hookModelDrawSkinned(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrModelDrawSkinned || !captureActive())
            {
                s_origModelDrawSkinned(rdram, ctx, runtime);
                return;
            }
            RuntimeState &s = state();
            HooksFrame f{};
            f.kind = static_cast<uint8_t>(HooksEpKind::ModelIdxScope);
            f.aabbAddr = s.activeModelIndex;
            s.activeModelIndex = recordModelSubmit(rdram, true);
            callHooksFramed(s_origModelDrawSkinned, f, rdram, ctx, runtime);
        }

        void hookModelDrawInst(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrModelDrawInst || !captureActive())
            {
                s_origModelDrawInst(rdram, ctx, runtime);
                return;
            }
            RuntimeState &s = state();
            s_savedModelScopes.push_back(SavedModelScope::pushAndReset(s, GPR_U32(ctx, 4) & 0x1FFFFFFFu, 0u, false));
            HooksFrame f{};
            f.kind = static_cast<uint8_t>(HooksEpKind::ModelScope);
            callHooksFramed(s_origModelDrawInst, f, rdram, ctx, runtime);
        }

        void hookModelDrawWorld(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrModelDrawWorld || !captureActive())
            {
                s_origModelDrawWorld(rdram, ctx, runtime);
                return;
            }
            RuntimeState &s = state();
            s_savedModelScopes.push_back(SavedModelScope::pushAndReset(s, GPR_U32(ctx, 4) & 0x1FFFFFFFu, 0u, true));
            HooksFrame f{};
            f.kind = static_cast<uint8_t>(HooksEpKind::ModelScope);
            callHooksFramed(s_origModelDrawWorld, f, rdram, ctx, runtime);
        }

        // 0x1A50E0(int16_t matIdx a0, uint16_t subFlags a1, uint32_t shaderHint a2, uint32_t flags a3)
        void hookMatApply(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrMatApply || !captureActive())
            {
                s_origMatApply(rdram, ctx, runtime);
                return;
            }
            const int16_t matIdx = int16_t(GPR_U32(ctx, 4) & 0xFFFFu);
            const uint32_t matBank = readU32(rdram, kMatBankPtrAddr) & 0x1FFFFFFFu;
            const uint32_t ra = GPR_U32(ctx, 31);

            RuntimeState &s = state();
            s.lastTexBankId = 0xFFFFFFFFu;
            s.lastTexIdx = 0xFFFFFFFFu;
            s.lastTexEntry = 0u;
            s.activeMaterialIndex = kInvalidIndex;

            s_origMatApply(rdram, ctx, runtime);
            if (ctx->pc != ra)
                return;

            if (!matBank || matBank + 16u > kRamSize || matIdx < 0 || s.live.materials.size() >= 4096u)
                return;
            const int16_t count = readS16(rdram, matBank + 8u);
            const uint16_t stride = readU16(rdram, matBank + 10u);
            const uint32_t base = readU32(rdram, matBank + 12u) & 0x1FFFFFFFu;
            if (matIdx >= count || stride < 0x28u || !base)
                return;
            const uint32_t matPtr = base + uint32_t(matIdx) * uint32_t(stride);
            if (matPtr + 0x2Cu > kRamSize)
                return;

            MaterialRecord r{};
            r.matPtr = matPtr;
            r.matBankPtr = matBank;
            r.matIdx = matIdx;
            readCString(rdram, matPtr, r.name, sizeof(r.name));
            r.matFlags = readU32(rdram, matPtr + 0x1Cu);
            const uint32_t layerPtr = readU32(rdram, matPtr + 0x20u) & 0x1FFFFFFFu;
            const uint32_t envMapPtr = readU32(rdram, matPtr + 0x24u) & 0x1FFFFFFFu;
            r.hasEnvMap = (envMapPtr != 0u) ? 1u : 0u;
            if (layerPtr && layerPtr + 0x60u <= kRamSize)
            {
                readBytes(rdram, layerPtr + 0x20u, r.emissiveRgb, 12u);
                const uint32_t texInfo = readU32(rdram, layerPtr + 0x40u) & 0x1FFFFFFFu;
                if (texInfo && texInfo + 0x0Cu <= kRamSize)
                {
                    const uint16_t tiFlags = readU16(rdram, texInfo + 0x02u);
                    r.texGenMode = uint8_t((tiFlags >> 4u) & 0xFu);
                    const uint32_t uvAnimPtr = readU32(rdram, texInfo + 0x08u) & 0x1FFFFFFFu;
                    r.hasUvScroll = (uvAnimPtr != 0u) ? 1u : 0u;
                }
            }
            r.texBankId = s.lastTexBankId;
            r.texIdx = s.lastTexIdx;
            r.texEntryAddr = s.lastTexEntry;
            s.live.materials.push_back(r);
            s.activeMaterialIndex = uint32_t(s.live.materials.size() - 1u);
        }

        // 0x1AA9A0(uint32_t bankId a0, uint32_t texIdx a1) -> v0 texEntry
        void hookTexBindBankIdx(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrTexBindBankIdx || !captureActive())
            {
                s_origTexBindBankIdx(rdram, ctx, runtime);
                return;
            }
            const uint32_t bankId = GPR_U32(ctx, 4);
            const uint32_t texIdx = GPR_U32(ctx, 5);
            const uint32_t ra = GPR_U32(ctx, 31);
            s_origTexBindBankIdx(rdram, ctx, runtime);
            if (ctx->pc != ra)
                return;
            RuntimeState &s = state();
            s.lastTexBankId = bankId;
            s.lastTexIdx = texIdx;
            s.lastTexEntry = GPR_U32(ctx, 2) & 0x1FFFFFFFu;
            ++s.live.texBindCount;
        }

        template <typename Fn>
        void installHook(PS2Runtime &runtime, uint32_t mappedAddr, PS2Runtime::RecompiledFunction &origSlot, Fn hookFn)
        {
            origSlot = runtime.lookupFunction(mappedAddr);
            if (origSlot)
                runtime.registerFunction(mappedAddr, hookFn);
        }

        void apply(PS2Runtime &runtime)
        {
            RuntimeState &s = state();
            s.live.models.reserve(512u);
            s.live.boneMatrices.reserve(2048u);
            s.live.materials.reserve(512u);
            s.live.overlays3D.reserve(128u);
            s.live.allyModelInsts.reserve(16u);
            s.live.lights.dynLights.reserve(128u);

            // Frame boundary, camera/cut, explicit render phases (globals read directly from RDRAM)
            runtime.registerFunction(kHooksReturnPad, &hooksReturnPad);
            installHook(runtime, kAddrDisplayCopy, s_origDisplayCopy, &hookDisplayCopy);
            installHook(runtime, kAddrCamReset, s_origCamReset, &hookCamReset);
            installHook(runtime, kAddrCamBuildMatrices, s_origCamBuildMatrices, &hookCamBuildMatrices);
            installHook(runtime, kAddrCamProject3DTo2D, s_origCamProject3DTo2D, &hookCamProject3DTo2D);
            installHook(runtime, kAddrFieldWorldPass, s_origFieldWorldPass, &hookFieldWorldPass);
            installHook(runtime, kAddrCharaDrawShadows, s_origCharaDrawShadows, &hookCharaDrawShadows);
            installHook(runtime, kAddrCharaDrawAll, s_origCharaDrawAll, &hookCharaDrawAll);
            installHook(runtime, kAddrWorldExtraOpaque, s_origWorldExtraOpaque, &hookWorldExtraOpaque);
            installHook(runtime, kAddrOutlineDrawPass, s_origOutlineDrawPass, &hookOutlineDrawPass);
            installHook(runtime, kAddrVfxQueue, s_origVfxQueue, &hookVfxQueue);
            installHook(runtime, kAddrPostFxApply, s_origPostFxApply, &hookPostFxApply);
            installHook(runtime, kAddrHud2DStart, s_origHud2DStart, &hookHud2DStart);

            // Scene bucket draw tag, frustum culling (all 4 callers), room-fade context & VU1 0x2DC/0x2DF alpha
            installHook(runtime, kAddrSceneDrawBucket, s_origSceneDrawBucket, &hookSceneDrawBucket);
            installHook(runtime, kAddrFrustumCull, s_origFrustumCull, &hookFrustumCull);
            installHook(runtime, kAddrRoomFadeDraw, s_origRoomFadeDraw, &hookRoomFadeDraw);
            installHook(runtime, kAddrSetVu1ColorMulAdd, s_origSetVu1ColorMulAdd, &hookSetVu1ColorMulAdd);

            // Models, pre-ViewProj world matrices, skinning bones & billboards
            installHook(runtime, kAddrModelBillboard, s_origModelBillboard, &hookModelBillboard);
            installHook(runtime, kAddrModelUploadMat, s_origModelUploadMat, &hookModelUploadMat);
            installHook(runtime, kAddrModelSkinnedBones, s_origModelSkinnedBones, &hookModelSkinnedBones);
            installHook(runtime, kAddrModelDrawSingle, s_origModelDrawSingle, &hookModelDrawSingle);
            installHook(runtime, kAddrModelDrawRigid, s_origModelDrawRigid, &hookModelDrawRigid);
            installHook(runtime, kAddrModelDrawSkinned, s_origModelDrawSkinned, &hookModelDrawSkinned);
            installHook(runtime, kAddrModelDrawInst, s_origModelDrawInst, &hookModelDrawInst);
            installHook(runtime, kAddrModelDrawWorld, s_origModelDrawWorld, &hookModelDrawWorld);

            // Materials & texture bank binds
            installHook(runtime, kAddrMatApply, s_origMatApply, &hookMatApply);
            installHook(runtime, kAddrTexBindBankIdx, s_origTexBindBankIdx, &hookTexBindBankIdx);

            // Live gameplay HUD toggle (works across Geo renderer, Geo RT, and paraLLEl-GS)
            installHook(runtime, kAddrFieldHudDraw, s_origFieldHudDraw,
                        &hookHideableHudDraw<kAddrFieldHudDraw, &s_origFieldHudDraw>);
            installHook(runtime, kAddrFortressRadarDraw, s_origFortressRadarDraw,
                        &hookHideableHudDraw<kAddrFortressRadarDraw, &s_origFortressRadarDraw>);
            installHook(runtime, kAddrEnemyGaugesDraw, s_origEnemyGaugesDraw,
                        &hookHideableHudDraw<kAddrEnemyGaugesDraw, &s_origEnemyGaugesDraw>);
            installHook(runtime, kAddrDamageNumbersDraw, s_origDamageNumbersDraw,
                        &hookHideableHudDraw<kAddrDamageNumbersDraw, &s_origDamageNumbersDraw>);
            installHook(runtime, kAddrChargeGaugeDraw, s_origChargeGaugeDraw,
                        &hookHideableHudDraw<kAddrChargeGaugeDraw, &s_origChargeGaugeDraw>);

            syncRtExpandedCullConsumer();

            if (diagLogEnabled())
            {
                std::fprintf(stderr, "[sfexa:hooks] installed minimal engine hook layer (%s, 23 hooks, expandedCull=%u)\n",
                             sfexa_region::kSerial, envExpandedCullEnabled() ? 1u : 0u);
            }
        }
    } // namespace

    FrameMetadata &liveFrame() { return state().live; }
    const FrameMetadata &lastCompletedFrame() { return state().completed; }
    const FrameMetadata &activeMetadataFrame()
    {
        const RuntimeState &s = state();
        if (!s.live.models.empty() || !s.live.materials.empty() || s.live.camera.valid)
            return s.live;
        return s.completed;
    }
    bool isCaptureActive() { return captureActive(); }

    void resetOnStateLoad()
    {
        RuntimeState &s = state();
        ++s.frameCounter;
        s.live.resetForNewFrame(s.frameCounter);
        s.completed.resetForNewFrame(s.frameCounter);
        s.inFieldFrame = false;
        s.rdramSnapshotDone = false;
        s.lightPhase = RenderPhase::FrameStart;
        s.lightInFieldFrame = false;

        s.activeObjClass = SceneObjectClass::Unknown;
        s.activeBucketId = 0xFFu;
        s.activeSceneObj = 0u;
        s.activeModelInst = 0u;
        s.activeNodePtr = 0u;
        s.activeNodeFlags = 0u;
        s.activeBillboardMode = 0u;
        s.activeIsWorldLayered = false;
        s.activeIsRoomFade = false;
        s.activeRoomFadeAlpha = 1.0f;
        std::memset(s.activeWorldMat, 0, sizeof(s.activeWorldMat));
        s.activeWorldMatValid = false;
        s.activeBoneOffset = 0u;
        s.activeBoneCount = 0u;
        s.activeVu1MulAlpha = 1.0f;
        s.lastTexBankId = 0xFFFFFFFFu;
        s.lastTexIdx = 0xFFFFFFFFu;
        s.lastTexEntry = 0u;
        s.activeModelIndex = kInvalidIndex;
        s.activeMaterialIndex = kInvalidIndex;

        s.lastCamAddr = 0u;
        s.lastCamSnapshot = CameraSnapshot{};
        s.hasLastCam = false;

        s.pendingCamReset = true;
        s.hasPrevCam = false;
        s.prevMapId = -1;
        s.prevAreaId = -1;
        s.prevCamMode = 0u;
        s.prevCamCaller = 0u;
        s.prevEye[0] = s.prevEye[1] = s.prevEye[2] = 0.0f;
        s.prevTarget[0] = s.prevTarget[1] = s.prevTarget[2] = 0.0f;
        s.prevFovDeg = 0.0f;
        s_hooksFrames.clear();
        s_savedModelScopes.clear();
        sfexa_pt_scene::resetOnStateLoad();
    }

    void trampStateIo(ps2x::StateIo &s)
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
        uint32_t count = static_cast<uint32_t>(s_hooksFrames.size());
        s.io(count);
        if (s.failed())
            return;
        if (count > 128u)
        {
            s.fail();
            return;
        }
        if (s.loading())
            s_hooksFrames.resize(count);
        for (uint32_t i = 0u; i < count && !s.failed(); ++i)
        {
            auto &f = s_hooksFrames[i];
            s.io(f.ra), s.io(f.aabbAddr), s.io(f.mvpAddr), s.io(f.caller);
            s.io(f.nearPlane), s.io(f.farPlane), s.io(f.kind), s.io(f.flags);
        }
        if (version >= 2u && !s.failed())
        {
            uint32_t scCount = static_cast<uint32_t>(s_savedModelScopes.size());
            s.io(scCount);
            if (s.failed())
                return;
            if (scCount > 64u)
            {
                s.fail();
                return;
            }
            if (s.loading())
                s_savedModelScopes.resize(scCount);
            for (uint32_t i = 0u; i < scCount && !s.failed(); ++i)
            {
                auto &sc = s_savedModelScopes[i];
                uint8_t wl = sc.isWorldLayered ? 1u : 0u;
                uint8_t wm = sc.worldMatValid ? 1u : 0u;
                s.io(sc.modelInst), s.io(sc.nodePtr), s.io(sc.nodeFlags), s.io(sc.billboardMode);
                s.io(wl), s.io(wm);
                for (float &v : sc.worldMat)
                    s.io(v);
                s.io(sc.boneOffset), s.io(sc.boneCount);
                if (s.loading() && !s.failed())
                {
                    sc.isWorldLayered = wl != 0u;
                    sc.worldMatValid = wm != 0u;
                }
            }
        }
    }

    RenderPhase currentLightPhase() { return state().lightPhase; }
    RenderPhase currentRenderPhase() { return state().live.currentPhase; }
    SceneObjectClass currentObjectClass() { return state().activeObjClass; }
    uint8_t currentBucketId() { return state().activeBucketId; }
    float currentRoomFadeAlpha() { return state().activeIsRoomFade ? state().activeRoomFadeAlpha : 1.0f; }
    uint32_t currentModelIndex() { return state().activeModelIndex; }
    uint32_t currentMaterialIndex() { return state().activeMaterialIndex; }
    uint32_t currentOverlay3DCount() { return uint32_t(state().live.overlays3D.size()); }
}

PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA unified engine hooks", sfexa_region::kElfName, 0x100008u, 0u, &sfexa_engine_hooks::apply)
