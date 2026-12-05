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
        WorldStart,
        WorldOpaque,
        CharaOpaque,
        WorldTranslucent,
        ToonOutlines,
        VfxAndOverlay3D,
        PostFX,
        Hud2D,
        NonField3D,
        DisplayCopy,
        Count
    };

    inline const char *renderPhaseName(RenderPhase p)
    {
        switch (p)
        {
        case RenderPhase::FrameStart: return "FrameStart";
        case RenderPhase::WorldStart: return "WorldStart";
        case RenderPhase::WorldOpaque: return "WorldOpaque";
        case RenderPhase::CharaOpaque: return "CharaOpaque";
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

    enum class SceneObjectClass : uint8_t
    {
        Unknown = 0,
        WorldTerrain = 1,          // Bucket 0  (vt 0x436FD0 / JP 0x436C50)
        SceneProp = 2,             // Bucket 10 (vt 0x437300 / JP 0x436F80)
        DynMapProp = 3,            // Bucket 12 (vt 0x437520 / JP 0x4371A0)
        OutlinedInteractable = 4,  // Bucket 13 (vt 0x437220 / JP 0x436EA0)
        SkyWaterEnv = 5,           // Bucket 14 (vt 0x4372B0 / JP 0x436F30)
        DynLightEval = 6,          // Bucket 15 (vt 0x436FA0 / JP 0x436C20)
        Character = 7,             // 0x1C5280
        CharacterShadow = 8,       // 0x1C5220
        Vfx = 9,                   // 0x1A8AF0 / 0x28BCA0
        OtherBucket = 10,
    };

    inline const char *sceneObjectClassName(SceneObjectClass c)
    {
        switch (c)
        {
        case SceneObjectClass::WorldTerrain: return "WorldTerrain";
        case SceneObjectClass::SceneProp: return "SceneProp";
        case SceneObjectClass::DynMapProp: return "DynMapProp";
        case SceneObjectClass::OutlinedInteractable: return "OutlinedInteractable";
        case SceneObjectClass::SkyWaterEnv: return "SkyWaterEnv";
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
        float worldMat[16] = {};
        uint32_t boneOffset = 0u; // index into FrameMetadata::boneMatrices (in 16-float matrices)
        uint16_t boneCount = 0u;
        uint16_t nodeFlags = 0u;
        uint8_t nodeLayer = 0u;
        uint8_t billboardMode = 0u; // 0 = rigid, 1 = spherical, 2 = cylindrical Y
        RenderPhase phase = RenderPhase::FrameStart;
        SceneObjectClass objectClass = SceneObjectClass::Unknown;
        uint8_t bucketId = 0xFFu;
        uint8_t isSkinned = 0u;
        uint8_t isRoomFade = 0u;
        uint8_t hasWorldMat = 0u;
        float roomFadeAlpha = 1.0f;
        float vu1ColorAdd[4] = {0.0f, 0.0f, 0.0f, 0.0f};
        float vu1ColorMul[4] = {1.0f, 1.0f, 1.0f, 1.0f};
        char nodeName[32] = {};
    };

    struct MaterialRecord
    {
        uint32_t matPtr = 0u;
        uint32_t matBankPtr = 0u;
        int16_t matIdx = -1;
        uint16_t subFlags = 0u;
        uint32_t matFlags = 0u; // mat+0x1C: 0x0001 doubleSided, 0x0002 emissive, 0x0010/0x0020 blend, 0x0100 spec, 0x1000 shader+8
        float emissiveRgb[3] = {};
        float specPower = 0.0f;
        uint32_t texBankId = 0xFFFFFFFFu;
        uint32_t texIdx = 0xFFFFFFFFu;
        uint32_t texEntryAddr = 0u;
        uint8_t hasUvScroll = 0u;
        uint8_t hasEnvMap = 0u;
        char name[28] = {};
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
        float lmSlot2Dir[4] = {};    // 0x481980 + 0x00
        float lmSlot2Color[4] = {};  // 0x481980 + 0x10
        int32_t lmSlot2Mode = 0;     // 0x481980 + 0x20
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

        void resetForNewFrame(uint64_t nextIndex)
        {
            frameIndex = nextIndex;
            camera = CameraSnapshot{};
            lights.valid = false;
            lights.dynLights.clear();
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

    // Active render phase, scene object class, and O(1) current model/material indices for draw-time queries.
    RenderPhase currentRenderPhase();
    SceneObjectClass currentObjectClass();
    uint8_t currentBucketId();
    float currentRoomFadeAlpha();
    uint32_t currentModelIndex();
    uint32_t currentMaterialIndex();
    uint32_t currentOverlay3DCount();
}
