#pragma once
// Live 3D scene capture (camera matrices & world lights) for Path-Tracing / RT / Upscaler.
// Zero work when PS2X_PT_MODE is 0 (default).

#include "runtime/gs/engine_frame.h"
#include "runtime/ps2_host_menu.h"
#include "sfexa_region.h"
#include <atomic>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>

namespace sfexa_pt_scene
{
    inline uint8_t mode()
    {
        const int v = ps2_host_menu::rayTracingMode().load(std::memory_order_relaxed);
        return (v >= 0 && v <= 4) ? uint8_t(v) : 0u;
    }
    inline bool enabled() { return mode() != 0u; }

    // Hybrid Raster Motion Vectors (Stage 4/5): active only when Geo RT is OFF and PS2X_RMV_MODE=1,
    // or when a Raster Upscaler (FSR / DLSS) or Frame Generation (DLSS FG / MFG) is enabled. Strictly OFF by default.
    inline std::atomic<bool> &rmvRequested()
    {
        static std::atomic<bool> v{[] {
            const char *e = std::getenv("PS2X_RMV_MODE");
            return e && e[0] != '\0' && e[0] != '0';
        }()};
        return v;
    }
    inline bool rasterUpscalerOrFgActive()
    {
        return ps2_host_menu::upscalerMode().load(std::memory_order_relaxed) != 0 ||
               ps2_host_menu::frameGenMode().load(std::memory_order_relaxed) != 0;
    }
    inline bool rmvActive()
    {
        return !enabled() && (rmvRequested().load(std::memory_order_relaxed) || rasterUpscalerOrFgActive());
    }
    inline bool interpActive()
    {
        return ps2_host_menu::nativeInterpActive();
    }
    inline bool captureNeeded()
    {
        return enabled() || rmvRequested().load(std::memory_order_relaxed) || rasterUpscalerOrFgActive() ||
               interpActive() || (ps2_host_menu::tessellationMode().load(std::memory_order_relaxed) > 0);
    }

    inline engine_gfx::PtScene &liveScene()
    {
        static engine_gfx::PtScene s{};
        return s;
    }

    // Double-precision 4x4 matrix inversion (column-major layout). Returns false if singular.
    inline bool invert4x4(const float m[16], float out[16])
    {
        double a[16];
        for (int i = 0; i < 16; ++i)
            a[i] = double(m[i]);

        double inv[16];
        inv[0] = a[5] * a[10] * a[15] - a[5] * a[11] * a[14] - a[9] * a[6] * a[15] +
                 a[9] * a[7] * a[14] + a[13] * a[6] * a[11] - a[13] * a[7] * a[10];
        inv[4] = -a[4] * a[10] * a[15] + a[4] * a[11] * a[14] + a[8] * a[6] * a[15] -
                 a[8] * a[7] * a[14] - a[12] * a[6] * a[11] + a[12] * a[7] * a[10];
        inv[8] = a[4] * a[9] * a[15] - a[4] * a[11] * a[13] - a[8] * a[5] * a[15] +
                 a[8] * a[7] * a[13] + a[12] * a[5] * a[11] - a[12] * a[7] * a[9];
        inv[12] = -a[4] * a[9] * a[14] + a[4] * a[10] * a[13] + a[8] * a[5] * a[14] -
                  a[8] * a[6] * a[13] - a[12] * a[5] * a[10] + a[12] * a[6] * a[9];

        inv[1] = -a[1] * a[10] * a[15] + a[1] * a[11] * a[14] + a[9] * a[2] * a[15] -
                 a[9] * a[3] * a[14] - a[13] * a[2] * a[11] + a[13] * a[3] * a[10];
        inv[5] = a[0] * a[10] * a[15] - a[0] * a[11] * a[14] - a[8] * a[2] * a[15] +
                 a[8] * a[3] * a[14] + a[12] * a[2] * a[11] - a[12] * a[3] * a[10];
        inv[9] = -a[0] * a[9] * a[15] + a[0] * a[11] * a[13] + a[8] * a[1] * a[15] -
                 a[8] * a[3] * a[13] - a[12] * a[1] * a[11] + a[12] * a[3] * a[9];
        inv[13] = a[0] * a[9] * a[14] - a[0] * a[10] * a[13] - a[8] * a[1] * a[14] +
                  a[8] * a[2] * a[13] + a[12] * a[1] * a[10] - a[12] * a[2] * a[9];

        inv[2] = a[1] * a[6] * a[15] - a[1] * a[7] * a[14] - a[5] * a[2] * a[15] +
                 a[5] * a[3] * a[14] + a[13] * a[2] * a[7] - a[13] * a[3] * a[6];
        inv[6] = -a[0] * a[6] * a[15] + a[0] * a[7] * a[14] + a[4] * a[2] * a[15] -
                 a[4] * a[3] * a[14] - a[12] * a[2] * a[7] + a[12] * a[3] * a[6];
        inv[10] = a[0] * a[5] * a[15] - a[0] * a[7] * a[13] - a[4] * a[1] * a[15] +
                  a[4] * a[3] * a[13] + a[12] * a[1] * a[7] - a[12] * a[3] * a[5];
        inv[14] = -a[0] * a[5] * a[14] + a[0] * a[6] * a[13] + a[4] * a[1] * a[14] -
                  a[4] * a[2] * a[13] - a[12] * a[1] * a[6] + a[12] * a[2] * a[5];

        inv[3] = -a[1] * a[6] * a[11] + a[1] * a[7] * a[10] + a[5] * a[2] * a[11] -
                 a[5] * a[3] * a[10] - a[9] * a[2] * a[7] + a[9] * a[3] * a[6];
        inv[7] = a[0] * a[6] * a[11] - a[0] * a[7] * a[10] - a[4] * a[2] * a[11] +
                 a[4] * a[3] * a[10] + a[8] * a[2] * a[7] - a[8] * a[3] * a[6];
        inv[11] = -a[0] * a[5] * a[11] + a[0] * a[7] * a[9] + a[4] * a[1] * a[11] -
                  a[4] * a[3] * a[9] - a[8] * a[1] * a[7] + a[8] * a[3] * a[5];
        inv[15] = a[0] * a[5] * a[10] - a[0] * a[6] * a[9] - a[4] * a[1] * a[10] +
                  a[4] * a[2] * a[9] + a[8] * a[1] * a[6] - a[8] * a[2] * a[5];

        const double det = a[0] * inv[0] + a[1] * inv[4] + a[2] * inv[8] + a[3] * inv[12];
        if (!std::isfinite(det) || std::fabs(det) < 1e-18)
            return false;
        const double r = 1.0 / det;
        for (int i = 0; i < 16; ++i)
            out[i] = float(inv[i] * r);
        return true;
    }

    inline void captureMainCamera(const uint8_t *rdram, uint32_t camAddr, uint32_t caller)
    {
        if (!captureNeeded())
            return;
        // Main camera check matching SfexaSideCamera: caller == 0x1D9CEC && *(MainPointer) == camAddr.
        const uint32_t mainPtrAddr = sfexa_region::addr(0x451244u) & 0x1FFFFFFFu;
        if (caller != 0x1D9CECu || mainPtrAddr + 4u > 0x02000000u)
            return;
        uint32_t active = 0;
        std::memcpy(&active, rdram + mainPtrAddr, 4);
        camAddr &= 0x1FFFFFFFu;
        if ((active & 0x1FFFFFFFu) != camAddr || camAddr + 0xC0u > 0x02000000u)
            return;

        engine_gfx::PtScene &s = liveScene();
        std::memcpy(s.eye, rdram + camAddr + 0x00u, 12);
        std::memcpy(s.target, rdram + camAddr + 0x10u, 12);
        std::memcpy(s.view, rdram + camAddr + 0x20u, 64);
        std::memcpy(s.viewProj, rdram + camAddr + 0x60u, 64);
        std::memcpy(&s.nearPlane, rdram + camAddr + 0xA4u, 4);
        std::memcpy(&s.farPlane, rdram + camAddr + 0xA8u, 4);
        std::memcpy(s.viewport, rdram + camAddr + 0xB0u, 16);
        s.valid = invert4x4(s.viewProj, s.invViewProj);
        s.mode = mode();

        static uint32_t logs = 0;
        if (logs < 3 && s.valid)
        {
            ++logs;
            std::fprintf(stderr,
                         "[pt:scene] cam eye=(%.2f,%.2f,%.2f) target=(%.2f,%.2f,%.2f) near=%.2f far=%.1f vp=(%.0f,%.0f,%.0f,%.0f)\n",
                         s.eye[0], s.eye[1], s.eye[2], s.target[0], s.target[1], s.target[2],
                         s.nearPlane, s.farPlane, s.viewport[0], s.viewport[1], s.viewport[2], s.viewport[3]);
        }
    }

    struct LatchedL2
    {
        float dir[4] = {};
        float col[4] = {};
        bool valid = false;
    };

    inline LatchedL2 &frameL2()
    {
        static LatchedL2 l2{};
        return l2;
    }

    inline bool &frameBaseLatched()
    {
        static bool latched = false;
        return latched;
    }

    inline void captureWorldLights(const uint8_t *rdram, uint32_t a0 = 0u)
    {
        if (!enabled())
            return;
        const uint32_t colAddr = sfexa_region::addr(0x461370u) & 0x1FFFFFFFu;
        const uint32_t dirAddr = (a0 ? a0 : sfexa_region::addr(0x4613B0u)) & 0x1FFFFFFFu;
        if (dirAddr + 48u > 0x02000000u || colAddr + 64u > 0x02000000u)
            return;
        float dirs[3][4];
        std::memcpy(dirs, rdram + dirAddr, 48);
        float lenSum = 0.0f;
        for (int i = 0; i < 3; ++i)
            lenSum += dirs[i][0] * dirs[i][0] + dirs[i][1] * dirs[i][1] + dirs[i][2] * dirs[i][2];
        if (lenSum < 1e-6f)
            return;
        engine_gfx::PtScene &s = liveScene();
        // Latch the FIRST world-light setup of the frame (L0, L1, ambient) so later per-object / UI / icon
        // light setups (which set e.g. L1=(-0.551,0.462,-0.695) col=(1,1,1) amb=(1,1,1)) NEVER clobber
        // the real world sun direction and cause 30 Hz shadow flickering!
        if (!frameBaseLatched())
        {
            std::memcpy(s.lightDir, dirs, 48);
            std::memcpy(s.lightColor, rdram + colAddr, 48);
            std::memcpy(s.ambient, rdram + colAddr + 48u, 16);
            frameBaseLatched() = true;
        }
        // Latch the true world L2 light from LightManager (0x481980) per frame so per-object/UI end-of-frame
        // updates never clobber the hall's real overhead L2 light (e.g. cyan dome light (0,1,0)).
        LatchedL2 &l2 = frameL2();
        const uint32_t lmAddr = sfexa_region::addr(0x481980u) & 0x1FFFFFFFu;
        if (lmAddr + 32u <= 0x02000000u)
        {
            float lmDir[4], lmCol[4];
            std::memcpy(lmDir, rdram + lmAddr + 0x00u, 16);
            std::memcpy(lmCol, rdram + lmAddr + 0x10u, 16);
            const float lmLen = lmDir[0] * lmDir[0] + lmDir[1] * lmDir[1] + lmDir[2] * lmDir[2];
            const float lmCSum = lmCol[0] + lmCol[1] + lmCol[2];
            if (lmLen > 1e-6f && lmCSum > 0.02f)
            {
                const float prevCSum = l2.col[0] + l2.col[1] + l2.col[2];
                if (!l2.valid || lmCSum > prevCSum)
                {
                    l2.dir[0] = -lmDir[0];
                    l2.dir[1] = -lmDir[1];
                    l2.dir[2] = -lmDir[2];
                    l2.dir[3] = 0.0f;
                    std::memcpy(l2.col, lmCol, 16);
                    l2.valid = true;
                }
            }
        }
        if (l2.valid)
        {
            std::memcpy(s.lightDir[2], l2.dir, 16);
            std::memcpy(s.lightColor[2], l2.col, 16);
        }
        s.hasLights = true;

        static uint32_t lightLogs = 0;
        if (lightLogs < 8)
        {
            ++lightLogs;
            std::fprintf(stderr,
                         "[pt:scene] lights#%u(a0=%08x):\n"
                         "  L0=(%.3f,%.3f,%.3f) col=(%.2f,%.2f,%.2f)\n"
                         "  L1=(%.3f,%.3f,%.3f) col=(%.2f,%.2f,%.2f)\n"
                         "  L2=(%.3f,%.3f,%.3f) col=(%.2f,%.2f,%.2f) amb=(%.2f,%.2f,%.2f)\n",
                         lightLogs, a0,
                         s.lightDir[0][0], s.lightDir[0][1], s.lightDir[0][2],
                         s.lightColor[0][0], s.lightColor[0][1], s.lightColor[0][2],
                         s.lightDir[1][0], s.lightDir[1][1], s.lightDir[1][2],
                         s.lightColor[1][0], s.lightColor[1][1], s.lightColor[1][2],
                         s.lightDir[2][0], s.lightDir[2][1], s.lightDir[2][2],
                         s.lightColor[2][0], s.lightColor[2][1], s.lightColor[2][2],
                         s.ambient[0], s.ambient[1], s.ambient[2]);
        }
    }

    inline void resetOnStateLoad()
    {
        liveScene() = engine_gfx::PtScene{};
        frameL2() = LatchedL2{};
        frameBaseLatched() = false;
    }

    inline void fillFrame(engine_gfx::PtScene &out)
    {
        if (!enabled())
        {
            out.valid = false;
            out.mode = 0;
            if (!captureNeeded())
            {
                out.stageIdValid = false;
                out.drawMeta.clear();
            }
            out.dynLights.clear();
            frameL2() = LatchedL2{};
            frameBaseLatched() = false;
            return;
        }
        auto savedDrawMeta = std::move(out.drawMeta);
        auto savedDynLights = std::move(out.dynLights);
        out = liveScene();
        out.drawMeta = std::move(savedDrawMeta);
        out.dynLights = std::move(savedDynLights);
        out.mode = mode();
        frameL2() = LatchedL2{};
        frameBaseLatched() = false;
    }
}
