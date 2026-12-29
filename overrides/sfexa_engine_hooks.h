#pragma once
// Unified lightweight engine metadata & hook layer for Project Geo-Fortress (SLUS-21567 / SLPM-66646).
// Captures per-frame camera/map/cut state, explicit render phases, model world transforms & skinning bones,
// billboard modes, room-fade / VU1 per-draw alpha, scene object bucket tags, 128-slot dynamic lights +
// LightManager/VU1 lights, material metadata, (bankId, texIdx) bindings, and 3D->2D overlay anchors.
// Zero GPU overhead and near-zero CPU overhead when inactive (baseline Raster with diagnostics OFF).

#include <array>
#include <atomic>
#include <cstdint>
#include <vector>

namespace sfexa_engine_hooks
{
    enum class RenderPhase : uint8_t
    {
        FrameStart = 0,
        WorldStart = 1,
        WorldOpaque = 2,
        CharaShadows = 3,
        CharaOpaque = 4,
        WorldExtraOpaque = 5,
        WorldTranslucent = 6,
        ToonOutlines = 7,
        VfxAndOverlay3D = 8,
        PostFX = 9,
        Hud2D = 10,
        NonField3D = 11,
        DisplayCopy = 12,
        Count = 13
    };

    inline const char *renderPhaseName(RenderPhase p)
    {
        switch (p)
        {
        case RenderPhase::FrameStart: return "FrameStart";
        case RenderPhase::WorldStart: return "WorldStart";
        case RenderPhase::WorldOpaque: return "WorldOpaque";
        case RenderPhase::CharaShadows: return "CharaShadows";
        case RenderPhase::CharaOpaque: return "CharaOpaque";
        case RenderPhase::WorldExtraOpaque: return "WorldExtraOpaque";
        case RenderPhase::WorldTranslucent: return "WorldTranslucent";
        case RenderPhase::ToonOutlines: return "ToonOutlines";
        case RenderPhase::VfxAndOverlay3D: return "VfxAndOverlay3D";
        case RenderPhase::PostFX: return "PostFX";
        case RenderPhase::Hud2D: return "Hud2D";
        case RenderPhase::NonField3D: return "NonField3D";
        case RenderPhase::DisplayCopy: return "DisplayCopy";
        default: return "Unknown";
        }
    }

    // Verified ELF 0x4376C0 17-bucket classification:
    //   B0 LAYER -> WorldTerrain
    //   B5 OBJECT/SPRING/TBOX/DOOR/SWITCH/SAVE/G-BALL, B6 STATUE, B7 SYMBOL, B9 SHRINE, B10 GUIDEPOST -> SceneProp
    //   B11 PARTICLE -> Vfx (stage particle anchors)
    //   B12 MYTHRIL -> DynMapProp
    //   B13 ITEM -> OutlinedInteractable
    //   B14 GATE -> Gate
    //   B15 LIGHT -> DynLightEval
    //   B1..B4, B8, B16 -> OtherBucket
    enum class SceneObjectClass : uint8_t
    {
        Unknown = 0,
        WorldTerrain = 1,          // Bucket 0  (LAYER)
        SceneProp = 2,             // Buckets 5, 6, 7, 9, 10 (OBJECT/DOOR/TBOX/STATUE/SYMBOL/SHRINE/GUIDEPOST)
        DynMapProp = 3,            // Bucket 12 (MYTHRIL)
        OutlinedInteractable = 4,  // Bucket 13 (ITEM)
        Gate = 5,                  // Bucket 14 (GATE)
        DynLightEval = 6,          // Bucket 15 (LIGHT)
        Character = 7,             // 0x1C5280
        CharacterShadow = 8,       // 0x1C5220
        Vfx = 9,                   // 0x1A8AF0 / 0x28BCA0 & Bucket 11 (PARTICLE)
        OtherBucket = 10,          // Buckets 1..4, 8, 16
    };

    inline const char *sceneObjectClassName(SceneObjectClass c)
    {
        switch (c)
        {
        case SceneObjectClass::WorldTerrain: return "WorldTerrain";
        case SceneObjectClass::SceneProp: return "SceneProp";
        case SceneObjectClass::DynMapProp: return "DynMapProp";
        case SceneObjectClass::OutlinedInteractable: return "OutlinedInteractable";
        case SceneObjectClass::Gate: return "Gate";
        case SceneObjectClass::DynLightEval: return "DynLightEval";
        case SceneObjectClass::Character: return "Character";
        case SceneObjectClass::CharacterShadow: return "CharacterShadow";
        case SceneObjectClass::Vfx: return "Vfx";
        case SceneObjectClass::OtherBucket: return "OtherBucket";
        default: return "Unknown";
        }
    }

    enum CameraCutReason : uint32_t
    {
        kCutNone = 0u,
        kCutCamReset = 1u << 0,      // 0x1D9C40 called
        kCutMapChange = 1u << 1,     // (mapId, areaId) changed
        kCutCamModeChange = 1u << 2, // cam->+0x140 changed
        kCutCallerSwitch = 1u << 3,  // 0x1ABE00 caller changed
        kCutPoseJump = 1u << 4,      // large eye/target/FOV discontinuity
    };

    struct CameraSnapshot
    {
        uint32_t camAddr = 0u;
        uint32_t caller = 0u;
        float eye[3] = {};
        float target[3] = {};
        float view[16] = {};
        float viewProj[16] = {};
        float nearPlane = 0.0f;
        float farPlane = 0.0f;
        float aspect = 0.0f;
        float fovDeg = 0.0f;
        float rollDeg = 0.0f;
        int16_t rollS16 = 0;
        uint16_t fovU16 = 0u;
        float viewport[4] = {};
        float projM00 = 0.0f;
        float projM11 = 0.0f;
        uint32_t camMode = 0u;
        uint32_t camSubMode = 0u;
        uint32_t camState = 0u;
        uint32_t overrideFlag = 0u;
        int32_t mapId = -1;
        int32_t areaId = -1;
        int32_t gameMode = -1;
        uint32_t cutReasonMask = 0u;
        bool valid = false;
        bool isMainFieldCam = false;
        bool cameraCut = false;
    };

    struct ModelSubmitRecord
    {
        uint32_t modelInst = 0u;
        uint32_t nodePtr = 0u;
        uint32_t sceneObjAddr = 0u;
        uint64_t pxgbNameHash = 0ull; // 64-bit FNV-1a over raw cp932 PXGB node name (nodePtr+0x44, P8/H6)
        float worldMat[16] = {};
        uint32_t boneOffset = 0u; // index into FrameMetadata::boneMatrices (in 16-float matrices)
        uint16_t boneCount = 0u;
        uint16_t nodeFlags = 0u;
        uint8_t billboardMode = 0u; // 0 = rigid, 1 = spherical, 2 = cylindrical Y
        RenderPhase phase = RenderPhase::FrameStart;
        SceneObjectClass objectClass = SceneObjectClass::Unknown;
        uint8_t bucketId = 0xFFu;
        uint8_t isSkinned = 0u;
        uint8_t isRoomFade = 0u;
        uint8_t hasWorldMat = 0u;
        uint8_t isActorAlly = 0u; // ActorPool faction 0..1 (consumed by PtGbufferCS kSemActorAlly)
        float roomFadeAlpha = 1.0f;
        float vu1MulAlpha = 1.0f; // VU1 0x2DF.w per-draw multiplicative alpha
        char nodeName[32] = {};
    };

    struct MaterialRecord
    {
        uint32_t matPtr = 0u;
        uint32_t matBankPtr = 0u;
        int16_t matIdx = -1;
        uint32_t matFlags = 0u; // mat+0x1C: 0x0001 doubleSided, 0x0002 emissive, 0x0004 whiteBase, 0x0010/0x0020 blend, 0x0100 spec, 0x1000 shader+8
        float emissiveRgb[3] = {};
        uint32_t texBankId = 0xFFFFFFFFu;
        uint32_t texIdx = 0xFFFFFFFFu;
        uint32_t texEntryAddr = 0u;
        uint8_t hasUvScroll = 0u;
        uint8_t hasEnvMap = 0u;
        uint8_t texGenMode = 0u; // (texInfo+0x02 >> 4) & 0xF
        char name[28] = {};
    };

    struct StageEnvSnapshot
    {
        bool valid = false;
        int32_t skyTexBankId = -1;                         // 0x4C7890 + 0x74 (-1 = indoor, >=0 = cubemap)
        float fogNear = 0.0f;                              // 0x4C7890 + 0x7C
        float fogFar = 0.0f;                               // 0x4C7890 + 0x80 (<=0 = fog off)
        uint8_t fogRGB[3] = {};                            // 0x4C7890 + 0x84..86
        uint8_t skyClearRGBA[4] = {};                      // 0x4C7890 + 0x88..8B
        uint32_t fogEnableBits = 0u;                       // 0x493628
        float stageAabb[3][6] = {};                        // 0x4C7940 / 0x4C7960 / 0x4C7980 (minXYZ, maxXYZ)
    };

    struct WeatherSnapshot
    {
        bool valid = false;
        int32_t weatherId = 0;         // FUN_002779d0: 0x4C7930 override else 0x4C7934 stage (3=Rain, 4=Thunder, 5=Blizzard, 6=Snow)
        float rainIntensity = 0.0f;    // [0..1] from *(0x4513A0)+0x848; strictly 0.0 on dry/snow/blizzard
        float lightningFlash = 0.0f;   // [0..1] from *(0x4513AC)+0x08 * +0x0C; strictly 0.0 unless weatherId==4
    };

    struct DynLightRecord
    {
        float pos[3] = {};
        float radius = 0.0f;
        float color[3] = {};
        float intensity = 0.0f;
        int32_t type = -1; // 1 = directional/sun, 2 = point/local
        float invRadius = 0.0f;
        uint16_t slotIndex = 0u;
    };

    struct LightSnapshot
    {
        float dirColor[3][4] = {};   // 0x461370 (JP 0x461270)
        float ambient[4] = {};       // 0x4613A0 (JP 0x4612A0)
        float dirVecNeg[3][4] = {};  // 0x4613B0 (JP 0x4612B0)
        bool valid = false;
        std::vector<DynLightRecord> dynLights; // active slots from 0x4C79B0 (stride 0x28, 128 slots)
    };

    struct Overlay3DAnchor
    {
        float worldPos[3] = {};
        float screenPos[4] = {};
        uint32_t caller = 0u;
        uint32_t camAddr = 0u;
        RenderPhase phase = RenderPhase::Hud2D;
    };

    struct CullStats
    {
        // Indexed by caller: 0 = 0x191150, 1 = 0x1914B0, 2 = 0x191740, 3 = 0x27AB50, 4 = other
        uint32_t tested[5] = {};
        uint32_t culled[5] = {};
        uint32_t rescued[5] = {};
        uint32_t roomFadeEntries = 0u;
        uint32_t roomFadeSkipped = 0u;
        uint32_t roomFadePartial = 0u;
        float minRoomFadeAlpha = 1.0f;
        float minVu1MulAlpha = 1.0f;
    };

    struct FrameMetadata
    {
        uint64_t frameIndex = 0u;
        CameraSnapshot camera;
        LightSnapshot lights;
        StageEnvSnapshot stageEnv;
        WeatherSnapshot weather;
        CullStats cull;
        RenderPhase currentPhase = RenderPhase::FrameStart;
        uint32_t phaseSeenMask = 0u;
        uint32_t phaseTransitionCount = 0u;
        uint32_t texBindCount = 0u;
        uint32_t nonFieldCamCallCount = 0u;
        uint32_t lastNonFieldCamCaller = 0u;
        uint32_t sceneObjectsActive = 0u;
        uint32_t bucketActiveCounts[17] = {};
        std::vector<ModelSubmitRecord> models;
        std::vector<std::array<float, 16>> boneMatrices;
        std::vector<MaterialRecord> materials;
        std::vector<Overlay3DAnchor> overlays3D;
        std::vector<uint32_t> allyModelInsts; // active ActorPool faction 0..1 modelInst pointers (PT kActorAlly)
        float heroPos[3] = {};                // active playable hero feet/root world position (US/JP Actor+0x520)
        bool heroPosValid = false;

        void resetForNewFrame(uint64_t nextIndex)
        {
            frameIndex = nextIndex;
            camera = CameraSnapshot{};
            lights.valid = false;
            lights.dynLights.clear();
            stageEnv = StageEnvSnapshot{};
            weather = WeatherSnapshot{};
            cull = CullStats{};
            currentPhase = RenderPhase::FrameStart;
            phaseSeenMask = 1u << uint32_t(RenderPhase::FrameStart);
            phaseTransitionCount = 0u;
            texBindCount = 0u;
            nonFieldCamCallCount = 0u;
            lastNonFieldCamCaller = 0u;
            sceneObjectsActive = 0u;
            for (uint32_t &c : bucketActiveCounts)
                c = 0u;
            models.clear();
            boneMatrices.clear();
            materials.clear();
            overlays3D.clear();
            allyModelInsts.clear();
            heroPos[0] = heroPos[1] = heroPos[2] = 0.0f;
            heroPosValid = false;
        }
    };

    // External consumers (RT/PT, RMV, Native Interp) can request metadata capture or expanded culling via atomics.
    inline std::atomic<uint32_t> &consumerFlags()
    {
        static std::atomic<uint32_t> f{0u};
        return f;
    }

    constexpr uint32_t kConsumerMetadata = 1u << 0;
    constexpr uint32_t kConsumerExpandedCull = 1u << 1;
    constexpr uint32_t kInvalidIndex = ~0u;

    // Access the live in-progress frame metadata, last completed frame, or the active frame matching draw replay.
    FrameMetadata &liveFrame();
    const FrameMetadata &lastCompletedFrame();
    const FrameMetadata &activeMetadataFrame();
    bool isCaptureActive();

    // Resets cached camera, map/area cut history, and live/completed frame metadata on savestate load.
    void resetOnStateLoad();

    // Active render phase, scene object class, and O(1) current model/material indices for draw-time queries.
    // currentLightPhase() is ALWAYS updated unconditionally (~10 integer writes/frame, 0.00 ms Classic overhead).
    RenderPhase currentLightPhase();
    RenderPhase currentRenderPhase();
    SceneObjectClass currentObjectClass();
    uint8_t currentBucketId();
    float currentRoomFadeAlpha();
    uint32_t currentModelIndex();
    uint32_t currentMaterialIndex();
    uint32_t currentOverlay3DCount();
}
