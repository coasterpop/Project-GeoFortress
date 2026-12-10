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
        constexpr uint32_t kLightMgrAddr = sfexa_region::addr(0x00481980u);
        constexpr uint32_t kSceneBucketsAddr = sfexa_region::addr(0x004C7690u); // 17 * 28 bytes
        constexpr uint32_t kDynLightTableAddr = sfexa_region::addr(0x004C79B0u); // 128 * 40 bytes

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
        constexpr uint32_t kAddrOutlineDrawPass = sfexa_region::addr(0x0028A690u);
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

            // Active traversal context (set during scene/model/room-fade callbacks)
            SceneObjectClass activeObjClass = SceneObjectClass::Unknown;
            uint8_t activeBucketId = 0xFFu;
            uint32_t activeSceneObj = 0u;
            uint32_t activeModelInst = 0u;
            uint32_t activeNodePtr = 0u;
            uint16_t activeNodeFlags = 0u;
            uint8_t activeNodeLayer = 0u;
            uint8_t activeBillboardMode = 0u;
            bool activeIsWorldLayered = false;
            bool activeIsRoomFade = false;
            float activeRoomFadeAlpha = 1.0f;
            float activeWorldMat[16] = {};
            bool activeWorldMatValid = false;
            uint32_t activeBoneOffset = 0u;
            uint16_t activeBoneCount = 0u;
            float activeVu1Add[4] = {0.0f, 0.0f, 0.0f, 0.0f};
            float activeVu1Mul[4] = {1.0f, 1.0f, 1.0f, 1.0f};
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

        void setPhase(RenderPhase p)
        {
            RuntimeState &s = state();
            if (s.live.currentPhase != p)
            {
                s.live.currentPhase = p;
                ++s.live.phaseTransitionCount;
            }
            s.live.phaseSeenMask |= (1u << uint32_t(p));
        }

        SceneObjectClass classifyBucket(uint32_t bucketId)
        {
            switch (bucketId)
            {
            case 0u: return SceneObjectClass::WorldTerrain;
            case 10u: return SceneObjectClass::SceneProp;
            case 12u: return SceneObjectClass::DynMapProp;
            case 13u: return SceneObjectClass::OutlinedInteractable;
            case 14u: return SceneObjectClass::SkyWaterEnv;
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

        // Direct once-per-frame RDRAM read of global tables (zero extra function hooks):
        // - VU1 dir/ambient lights (0x461370..0x4613B0) & LightManager (0x481980)
        // - 128-slot dynamic light table (0x4C79B0, stride 0x28)
        // - 17 scene buckets (0x4C7690, stride 28) & Bucket-0 RoomFade tables (+0xF4/+0xF8, stride 0x60)
        void snapshotRdramGlobals(const uint8_t *rdram)
        {
            RuntimeState &s = state();
            if (s.rdramSnapshotDone)
                return;
            s.rdramSnapshotDone = true;

            // 1. Lights
            LightSnapshot &L = s.live.lights;
            readBytes(rdram, kLightDirColorsAddr, L.dirColor, sizeof(L.dirColor));
            readBytes(rdram, kLightAmbientAddr, L.ambient, sizeof(L.ambient));
            readBytes(rdram, kLightDirVecsAddr, L.dirVecNeg, sizeof(L.dirVecNeg));
            readBytes(rdram, kLightMgrAddr + 0x00u, L.lmSlot2Dir, sizeof(L.lmSlot2Dir));
            readBytes(rdram, kLightMgrAddr + 0x10u, L.lmSlot2Color, sizeof(L.lmSlot2Color));
            L.lmSlot2Mode = readS32(rdram, kLightMgrAddr + 0x20u);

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

            // 2. Scene buckets (0x4C7690, 17 * 28 bytes) & Bucket 0 RoomFade entries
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
                "  lights: dynTotal=%zu(sun=%u pt=%u) amb=(%.2f,%.2f,%.2f) L0col=(%.2f,%.2f,%.2f) lmMode=%d\n"
                "  cull[191150/1914B0/191740/27AB50]: tested=%u/%u/%u/%u culled=%u/%u/%u/%u rescued=%u/%u/%u/%u "
                "roomFade(ent=%u skip=%u part=%u minA=%.3f min2DFw=%.3f)\n"
                "  buckets(active=%u): B0=%u B10=%u B12=%u B13=%u B14=%u B15=%u\n",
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
                f.lights.lmSlot2Mode,
                f.cull.tested[0], f.cull.tested[1], f.cull.tested[2], f.cull.tested[3],
                f.cull.culled[0], f.cull.culled[1], f.cull.culled[2], f.cull.culled[3],
                f.cull.rescued[0], f.cull.rescued[1], f.cull.rescued[2], f.cull.rescued[3],
                f.cull.roomFadeEntries, f.cull.roomFadeSkipped, f.cull.roomFadePartial,
                f.cull.minRoomFadeAlpha, f.cull.minVu1MulAlpha,
                f.sceneObjectsActive,
                f.bucketActiveCounts[0], f.bucketActiveCounts[10], f.bucketActiveCounts[12],
                f.bucketActiveCounts[13], f.bucketActiveCounts[14], f.bucketActiveCounts[15]);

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
                                 md.isSkinned, md.boneCount, md.billboardMode, md.roomFadeAlpha, md.vu1ColorMul[3],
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
        PS2Runtime::RecompiledFunction s_origOutlineDrawPass{};   // 0x28A690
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
            s.activeObjClass = SceneObjectClass::Unknown;
            s.activeBucketId = 0xFFu;
            s.activeSceneObj = 0u;
            s.activeModelInst = 0u;
            s.activeNodePtr = 0u;
            s.activeNodeFlags = 0u;
            s.activeNodeLayer = 0u;
            s.activeBillboardMode = 0u;
            s.activeIsWorldLayered = false;
            s.activeIsRoomFade = false;
            s.activeRoomFadeAlpha = 1.0f;
            s.activeWorldMatValid = false;
            s.activeBoneOffset = 0u;
            s.activeBoneCount = 0u;
            s.activeVu1Add[0] = s.activeVu1Add[1] = s.activeVu1Add[2] = s.activeVu1Add[3] = 0.0f;
            s.activeVu1Mul[0] = s.activeVu1Mul[1] = s.activeVu1Mul[2] = s.activeVu1Mul[3] = 1.0f;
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

            if (!captureActive() || !camAddr || camAddr + 0x1ECu > kRamSize)
                return;

            RuntimeState &s = state();
            const uint32_t mainCamPtr = readU32(rdram, kMainCamPtrAddr) & 0x1FFFFFFFu;
            const bool isMainField = (caller == 0x001D9CECu) && (camAddr == mainCamPtr);

            if (isMainField)
            {
                s.inFieldFrame = true;
                setPhase(RenderPhase::WorldStart);
            }
            else
            {
                ++s.live.nonFieldCamCallCount;
                s.live.lastNonFieldCamCaller = caller;
                if (!s.inFieldFrame)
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
            if (captureActive())
            {
                const uint32_t pass = GPR_U32(ctx, 4);
                if (pass == 0u) setPhase(RenderPhase::WorldOpaque);
                else if (pass == 1u) setPhase(RenderPhase::WorldTranslucent);
                else if (pass == 3u) setPhase(RenderPhase::VfxAndOverlay3D);
            }
            s_origFieldWorldPass(rdram, ctx, runtime);
        }

        void hookCharaDrawShadows(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrCharaDrawShadows || !captureActive())
            {
                s_origCharaDrawShadows(rdram, ctx, runtime);
                return;
            }
            RuntimeState &s = state();
            const SceneObjectClass prevCls = s.activeObjClass;
            s.activeObjClass = SceneObjectClass::CharacterShadow;
            s_origCharaDrawShadows(rdram, ctx, runtime);
            s.activeObjClass = prevCls;
        }

        void hookCharaDrawAll(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrCharaDrawAll || !captureActive())
            {
                s_origCharaDrawAll(rdram, ctx, runtime);
                return;
            }
            RuntimeState &s = state();
            const uint32_t flags = GPR_U32(ctx, 4);
            setPhase((flags & 0x200u) != 0u ? RenderPhase::VfxAndOverlay3D : RenderPhase::CharaOpaque);
            const SceneObjectClass prevCls = s.activeObjClass;
            s.activeObjClass = SceneObjectClass::Character;
            s_origCharaDrawAll(rdram, ctx, runtime);
            s.activeObjClass = prevCls;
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
            s_origOutlineDrawPass(rdram, ctx, runtime);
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
            s_origPostFxApply(rdram, ctx, runtime);
        }

        void hookHud2DStart(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrHud2DStart)
            {
                s_origHud2DStart(rdram, ctx, runtime);
                return;
            }
            if (captureActive())
            {
                setPhase(RenderPhase::Hud2D);
                state().activeModelIndex = kInvalidIndex;
                state().activeMaterialIndex = kInvalidIndex;
            }
            s_origHud2DStart(rdram, ctx, runtime);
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

            const SceneObjectClass prevCls = s.activeObjClass;
            const uint8_t prevBid = s.activeBucketId;
            const uint32_t prevObj = s.activeSceneObj;
            if (bucketId < 17u)
            {
                s.activeBucketId = uint8_t(bucketId);
                s.activeObjClass = classifyBucket(bucketId);
                s.activeSceneObj = firstObj;
            }
            s_origSceneDrawBucket(rdram, ctx, runtime);
            s.activeObjClass = prevCls;
            s.activeBucketId = prevBid;
            s.activeSceneObj = prevObj;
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

            const uint32_t aabbAddr = GPR_U32(ctx, 4);
            const uint32_t mvpAddr = GPR_U32(ctx, 5);
            const uint32_t caller = GPR_U32(ctx, 31);
            const float nearPlane = ctx->f[12];
            const float farPlane = ctx->f[13];

            s_origFrustumCull(rdram, ctx, runtime);

            uint32_t bucket = 4u;
            if (caller == kCullCallerNodeSingle) bucket = 0u;
            else if (caller == kCullCallerModelInst) bucket = 1u;
            else if (caller == kCullCallerWorldLayer) bucket = 2u;
            else if (caller == kCullCallerWorldChunk) bucket = 3u;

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
                // Bucket 0 (kCullCallerNodeSingle) holds large landmark roofs/buildings (often room-fade, excluded from
                // static shadowCache so they fade cleanly indoors): keep them within the full 25 m RT shadow radius so
                // their shadows never pop when walking laterally or south across the village.
                const bool isLargeNode = rtOn && (bucket == 0u);
                const float padX = isLargeNode ? std::max(1.80f, 1.40f + sidePad)
                                               : (rtOn ? std::max(0.85f, 0.55f + sidePad) : (0.50f + sidePad));
                const float padY = isLargeNode ? 1.35f : (rtOn ? 0.65f : 0.35f);
                // Asymmetric upper frustum expansion for buckets 1..3 under Geo RT so upper walls/arches/balconies
                // above the screen top stay live in polished-floor reflections.
                const float padYTop = (rtOn && bucket >= 1u) ? 1.50f : padY;
                const float behindPad = isLargeNode ? 2800.0f : (rtOn ? 1800.0f : 0.0f);
                const float refWx = isLargeNode ? 2400.0f : 1500.0f;
                const float refWy = isLargeNode ? 2400.0f : 1600.0f;
                if (passesExpandedFrustum(rdram, aabbAddr, mvpAddr, nearPlane, farPlane, padX, padY, padYTop, behindPad, refWx, refWy))
                {
                    SET_GPR_U64(ctx, 2, 0u); // 0 = VISIBLE
                    if (doCap)
                        ++state().live.cull.rescued[bucket];
                }
            }
        }

        // 0x27A400(WorldChunkObj *a0, int pass a1): marks room-fade draw context & preserves VU1 color state
        void hookRoomFadeDraw(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrRoomFadeDraw || !captureActive())
            {
                s_origRoomFadeDraw(rdram, ctx, runtime);
                return;
            }
            RuntimeState &s = state();
            const bool prevRf = s.activeIsRoomFade;
            const float prevAlpha = s.activeRoomFadeAlpha;
            float prevAdd[4], prevMul[4];
            std::memcpy(prevAdd, s.activeVu1Add, sizeof(prevAdd));
            std::memcpy(prevMul, s.activeVu1Mul, sizeof(prevMul));
            s.activeIsRoomFade = true;
            s_origRoomFadeDraw(rdram, ctx, runtime);
            s.activeIsRoomFade = prevRf;
            s.activeRoomFadeAlpha = prevAlpha;
            std::memcpy(s.activeVu1Add, prevAdd, sizeof(prevAdd));
            std::memcpy(s.activeVu1Mul, prevMul, sizeof(prevMul));
        }

        // 0x1A79B0(float *addColor a0, float *mulColor a1) -> VU1 0x2DC / 0x2DF (.w = per-draw / room-fade alpha)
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
                readBytes(rdram, GPR_U32(ctx, 4), s.activeVu1Add, 16u);
                if (readBytes(rdram, GPR_U32(ctx, 5), s.activeVu1Mul, 16u))
                {
                    if (s.activeIsRoomFade)
                        s.activeRoomFadeAlpha = s.activeVu1Mul[3];
                    if (s.activeVu1Mul[3] >= 0.0f && s.activeVu1Mul[3] < s.live.cull.minVu1MulAlpha)
                        s.live.cull.minVu1MulAlpha = s.activeVu1Mul[3];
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
            s.activeNodePtr = nodePtr;
            s.activeBillboardMode = 0u;
            s.activeNodeFlags = 0u;
            s.activeNodeLayer = 0u;
            s.activeWorldMatValid = false;
            if (nodePtr && nodePtr + 0x4Cu <= kRamSize)
            {
                s.activeNodeFlags = readU16(rdram, nodePtr + 0x48u);
                s.activeNodeLayer = readU8(rdram, nodePtr + 0x4Bu);
                const uint32_t n40 = readU32(rdram, nodePtr + 0x40u) & 0x1FFFFFFFu;
                const uint32_t desc = n40 ? (readU32(rdram, n40 + 0x1Cu) & 0x1FFFFFFFu) : 0u;
                if (desc && desc < kRamSize)
                    s.activeBillboardMode = readU8(rdram, desc);
            }
            s_origModelBillboard(rdram, ctx, runtime);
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
            s_origModelSkinnedBones(rdram, ctx, runtime);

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
            r.nodeLayer = isSkinned ? 0u : s.activeNodeLayer;
            r.billboardMode = isSkinned ? 0u : s.activeBillboardMode;
            r.phase = s.live.currentPhase;
            r.objectClass = s.activeObjClass;
            r.bucketId = s.activeBucketId;
            r.isSkinned = isSkinned ? 1u : 0u;
            r.isRoomFade = s.activeIsRoomFade ? 1u : 0u;
            r.roomFadeAlpha = s.activeIsRoomFade ? s.activeRoomFadeAlpha : 1.0f;
            std::memcpy(r.vu1ColorAdd, s.activeVu1Add, 16u);
            std::memcpy(r.vu1ColorMul, s.activeVu1Mul, 16u);
            if (r.nodePtr)
            {
                const uint32_t nodeDesc = readU32(rdram, r.nodePtr + 0x40u);
                if (nodeDesc)
                    readCString(rdram, nodeDesc, r.nodeName, sizeof(r.nodeName));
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

        struct SavedModelScope
        {
            uint32_t modelInst;
            uint32_t nodePtr;
            uint16_t nodeFlags;
            uint8_t nodeLayer;
            uint8_t billboardMode;
            bool isWorldLayered;
            bool worldMatValid;
            float worldMat[16];
            uint32_t boneOffset;
            uint16_t boneCount;

            static SavedModelScope pushAndReset(RuntimeState &s, uint32_t nextInst, uint32_t nextNode, bool nextWorldLayered)
            {
                SavedModelScope prev{};
                prev.modelInst = s.activeModelInst;
                prev.nodePtr = s.activeNodePtr;
                prev.nodeFlags = s.activeNodeFlags;
                prev.nodeLayer = s.activeNodeLayer;
                prev.billboardMode = s.activeBillboardMode;
                prev.isWorldLayered = s.activeIsWorldLayered;
                prev.worldMatValid = s.activeWorldMatValid;
                std::memcpy(prev.worldMat, s.activeWorldMat, sizeof(prev.worldMat));
                prev.boneOffset = s.activeBoneOffset;
                prev.boneCount = s.activeBoneCount;

                s.activeModelInst = nextInst;
                s.activeNodePtr = nextNode;
                s.activeNodeFlags = 0u;
                s.activeNodeLayer = 0u;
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
                s.activeNodeLayer = nodeLayer;
                s.activeBillboardMode = billboardMode;
                s.activeIsWorldLayered = isWorldLayered;
                s.activeWorldMatValid = worldMatValid;
                std::memcpy(s.activeWorldMat, worldMat, sizeof(s.activeWorldMat));
                s.activeBoneOffset = boneOffset;
                s.activeBoneCount = boneCount;
            }
        };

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
            const SavedModelScope prev = SavedModelScope::pushAndReset(s, inst, node, s.activeIsWorldLayered);
            if (node && node + 0x4Cu <= kRamSize)
            {
                s.activeNodeFlags = readU16(rdram, node + 0x48u);
                s.activeNodeLayer = readU8(rdram, node + 0x4Bu);
            }
            s_origModelDrawSingle(rdram, ctx, runtime);
            prev.restore(s);
        }

        void hookModelDrawRigid(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrModelDrawRigid)
            {
                s_origModelDrawRigid(rdram, ctx, runtime);
                return;
            }
            if (!captureActive())
            {
                s_origModelDrawRigid(rdram, ctx, runtime);
                return;
            }
            RuntimeState &s = state();
            const uint32_t prevModelIdx = s.activeModelIndex;
            s.activeModelIndex = recordModelSubmit(rdram, false);
            s.activeWorldMatValid = false;
            s.activeBillboardMode = 0u;
            s.activeNodeFlags = 0u;
            s.activeNodeLayer = 0u;
            s_origModelDrawRigid(rdram, ctx, runtime);
            s.activeModelIndex = prevModelIdx;
        }

        void hookModelDrawSkinned(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrModelDrawSkinned)
            {
                s_origModelDrawSkinned(rdram, ctx, runtime);
                return;
            }
            if (!captureActive())
            {
                s_origModelDrawSkinned(rdram, ctx, runtime);
                return;
            }
            RuntimeState &s = state();
            const uint32_t prevModelIdx = s.activeModelIndex;
            s.activeModelIndex = recordModelSubmit(rdram, true);
            s_origModelDrawSkinned(rdram, ctx, runtime);
            s.activeModelIndex = prevModelIdx;
        }

        void hookModelDrawInst(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrModelDrawInst || !captureActive())
            {
                s_origModelDrawInst(rdram, ctx, runtime);
                return;
            }
            RuntimeState &s = state();
            const SavedModelScope prev =
                SavedModelScope::pushAndReset(s, GPR_U32(ctx, 4) & 0x1FFFFFFFu, 0u, false);
            s_origModelDrawInst(rdram, ctx, runtime);
            prev.restore(s);
        }

        void hookModelDrawWorld(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime)
        {
            if (ctx->pc != kAddrModelDrawWorld || !captureActive())
            {
                s_origModelDrawWorld(rdram, ctx, runtime);
                return;
            }
            RuntimeState &s = state();
            const SavedModelScope prev =
                SavedModelScope::pushAndReset(s, GPR_U32(ctx, 4) & 0x1FFFFFFFu, 0u, true);
            s_origModelDrawWorld(rdram, ctx, runtime);
            prev.restore(s);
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
            const uint16_t subFlags = uint16_t(GPR_U32(ctx, 5) & 0xFFFFu);
            const uint32_t matBank = readU32(rdram, kMatBankPtrAddr) & 0x1FFFFFFFu;

            RuntimeState &s = state();
            s.lastTexBankId = 0xFFFFFFFFu;
            s.lastTexIdx = 0xFFFFFFFFu;
            s.lastTexEntry = 0u;
            s.activeMaterialIndex = kInvalidIndex;

            s_origMatApply(rdram, ctx, runtime);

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
            r.subFlags = subFlags;
            readCString(rdram, matPtr, r.name, sizeof(r.name));
            r.matFlags = readU32(rdram, matPtr + 0x1Cu);
            const uint32_t layerPtr = readU32(rdram, matPtr + 0x20u) & 0x1FFFFFFFu;
            const uint32_t envMapPtr = readU32(rdram, matPtr + 0x24u) & 0x1FFFFFFFu;
            r.hasEnvMap = (envMapPtr != 0u) ? 1u : 0u;
            if (layerPtr && layerPtr + 0x60u <= kRamSize)
            {
                readBytes(rdram, layerPtr + 0x20u, r.emissiveRgb, 12u);
                r.specPower = readF32(rdram, layerPtr + 0x5Cu);
                const uint32_t texInfo = readU32(rdram, layerPtr + 0x40u) & 0x1FFFFFFFu;
                if (texInfo && texInfo + 0x0Cu <= kRamSize)
                    r.hasUvScroll = (readU32(rdram, texInfo + 0x08u) != 0u) ? 1u : 0u;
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
            s_origTexBindBankIdx(rdram, ctx, runtime);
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
            s.live.lights.dynLights.reserve(128u);

            // Frame boundary, camera/cut, explicit render phases (globals read directly from RDRAM)
            installHook(runtime, kAddrDisplayCopy, s_origDisplayCopy, &hookDisplayCopy);
            installHook(runtime, kAddrCamReset, s_origCamReset, &hookCamReset);
            installHook(runtime, kAddrCamBuildMatrices, s_origCamBuildMatrices, &hookCamBuildMatrices);
            installHook(runtime, kAddrCamProject3DTo2D, s_origCamProject3DTo2D, &hookCamProject3DTo2D);
            installHook(runtime, kAddrFieldWorldPass, s_origFieldWorldPass, &hookFieldWorldPass);
            installHook(runtime, kAddrCharaDrawShadows, s_origCharaDrawShadows, &hookCharaDrawShadows);
            installHook(runtime, kAddrCharaDrawAll, s_origCharaDrawAll, &hookCharaDrawAll);
            installHook(runtime, kAddrOutlineDrawPass, s_origOutlineDrawPass, &hookOutlineDrawPass);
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
    RenderPhase currentRenderPhase() { return state().live.currentPhase; }
    SceneObjectClass currentObjectClass() { return state().activeObjClass; }
    uint8_t currentBucketId() { return state().activeBucketId; }
    float currentRoomFadeAlpha() { return state().activeIsRoomFade ? state().activeRoomFadeAlpha : 1.0f; }
    uint32_t currentModelIndex() { return state().activeModelIndex; }
    uint32_t currentMaterialIndex() { return state().activeMaterialIndex; }
    uint32_t currentOverlay3DCount() { return uint32_t(state().live.overlays3D.size()); }
}

PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA unified engine hooks", sfexa_region::kElfName, 0x100008u, 0u, &sfexa_engine_hooks::apply)
