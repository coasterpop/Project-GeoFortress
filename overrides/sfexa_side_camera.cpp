// Main-camera side expansion; requires the matching host GS implementation.
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "ps2x/iop/state_io.h"
#include "game_overrides.h"
#include "sfexa_region.h"
#include "sfexa_side_camera_policy.h"
#include "sfexa_pt_scene.h"
#include "runtime/ps2_host_menu.h"
#include <cmath>
#include <cstdlib>
#include <cstdio>
#include <cstring>

namespace SfexaSideCameraOverride {
PS2Runtime::RecompiledFunction original{};
PS2Runtime::RecompiledFunction fogSetupOriginal{};
bool s_hasRawFog = false;
float s_rawFogNear = 0.f, s_rawFogFar = 0.f, s_rawFogMin = 0.f, s_rawFogMax = 255.f;
int32_t s_rawFogMapId = -1, s_rawFogAreaId = -1;
int s_appliedFogMode = -1;
float s_appliedFogDrawScale = -1.f;

void readCurrentMapArea(const uint8_t *rdram, int32_t &mapId, int32_t &areaId) {
    mapId = -1;
    areaId = -1;
    const uint32_t mapAddr = sfexa_region::addr(0x495B80u) & 0x1FFFFFFFu;
    const uint32_t areaAddr = sfexa_region::addr(0x495B84u) & 0x1FFFFFFFu;
    if (mapAddr + 4u <= 0x02000000u && areaAddr + 4u <= 0x02000000u) {
        std::memcpy(&mapId, rdram + mapAddr, sizeof(mapId));
        std::memcpy(&areaId, rdram + areaAddr, sizeof(areaId));
        sfexa_region::resolveFallbackGeoHallMapArea(rdram, mapId, areaId);
    }
}

void sideCameraStateIo(ps2x::StateIo &s) {
    if (s.loading()) {
        s_hasRawFog = false;
        s_rawFogMapId = -1;
        s_rawFogAreaId = -1;
        s_appliedFogMode = -1;
        s_appliedFogDrawScale = -1.f;
    }
    s.io(s_hasRawFog);
    s.io(s_rawFogNear);
    s.io(s_rawFogFar);
    s.io(s_rawFogMin);
    s.io(s_rawFogMax);
    s.io(s_rawFogMapId);
    s.io(s_rawFogAreaId);
}

void transformFogParams(float &nearDist, float &farDist, float &minFog, float &maxFog, int mode, float drawScale) {
    if (farDist >= 9500.f || farDist <= nearDist)
        return;
    if (mode == 1) { // Match draw distance
        const float s = drawScale > 1.f ? drawScale : 1.5f;
        nearDist *= s;
        farDist *= s;
    } else if (mode == 2) { // Light
        const float s = drawScale > 2.f ? drawScale : 2.f;
        nearDist *= s;
        farDist *= s;
        minFog = maxFog - (maxFog - minFog) * 0.5f;
    } else if (mode == 3) { // Off
        nearDist = 9800.f;
        farDist = 10000.f;
        minFog = maxFog;
    }
}

void reapplyFogIfChanged(uint8_t *rdram, const R5900Context *ctx, PS2Runtime *runtime) {
    if (!s_hasRawFog || !fogSetupOriginal)
        return;
    int32_t curMapId = -1, curAreaId = -1;
    readCurrentMapArea(rdram, curMapId, curAreaId);
    if (curMapId != s_rawFogMapId || curAreaId != s_rawFogAreaId) {
        s_hasRawFog = false;
        return;
    }
    const int mode = ps2_host_menu::distanceCullingMode().load(std::memory_order_relaxed);
    const float drawScale = ps2_host_menu::drawDistanceScale();
    if (mode == s_appliedFogMode && drawScale == s_appliedFogDrawScale)
        return;
    float nearDist = s_rawFogNear, farDist = s_rawFogFar, minFog = s_rawFogMin, maxFog = s_rawFogMax;
    transformFogParams(nearDist, farDist, minFog, maxFog, mode, drawScale);
    R5900Context tmp = *ctx;
    tmp.pc = 0x12E7C0u;
    tmp.f[12] = nearDist;
    tmp.f[13] = farDist;
    tmp.f[14] = minFog;
    tmp.f[15] = maxFog;
    SET_GPR_U32(&tmp, 31, 0u);
    fogSetupOriginal(rdram, &tmp, runtime);
    const uint32_t dirtyAddr = sfexa_region::addr(0x493628u) & 0x1FFFFFFFu;
    if (dirtyAddr + 4u <= 0x02000000u) {
        const uint32_t flags = FAST_READ32(dirtyAddr) | 1u;
        FAST_WRITE32(dirtyAddr, flags);
    }
    s_appliedFogMode = mode;
    s_appliedFogDrawScale = drawScale;
}

// 0x12E7C0(fogNear, fogFar, fogMin, fogMax): computes VU1 distance-fog constants from clip depth.
void fogSetup(uint8_t *rdram, R5900Context *ctx, PS2Runtime *runtime) {
    if (ctx->pc != sfexa_region::addr(0x12E7C0u)) {
        fogSetupOriginal(rdram, ctx, runtime);
        return;
    }
    s_rawFogNear = ctx->f[12];
    s_rawFogFar = ctx->f[13];
    s_rawFogMin = ctx->f[14];
    s_rawFogMax = ctx->f[15];
    readCurrentMapArea(rdram, s_rawFogMapId, s_rawFogAreaId);
    s_hasRawFog = true;
    const int mode = ps2_host_menu::distanceCullingMode().load(std::memory_order_relaxed);
    const float drawScale = ps2_host_menu::drawDistanceScale();
    float nearDist = s_rawFogNear, farDist = s_rawFogFar, minFog = s_rawFogMin, maxFog = s_rawFogMax;
    transformFogParams(nearDist, farDist, minFog, maxFog, mode, drawScale);
    ctx->f[12] = nearDist;
    ctx->f[13] = farDist;
    ctx->f[14] = minFog;
    ctx->f[15] = maxFog;
    s_appliedFogMode = mode;
    s_appliedFogDrawScale = drawScale;
    fogSetupOriginal(rdram, ctx, runtime);
}

bool enabled(const char *name) { const char *value=std::getenv(name);return value && value[0]=='1'; }
bool diagSideLog() { static const bool on = []{ const char *v=std::getenv("PS2X_DIAG_LOG"); return v && v[0] && v[0]!='0'; }(); return on; }
void camera(uint8_t *rdram,R5900Context *ctx,PS2Runtime *runtime) {
    const bool is1ABE00 = (ctx->pc == sfexa_region::addr(0x1ABE00u));
    const uint32_t camAddr = is1ABE00 ? GPR_U32(ctx, 4) : 0u;
    const uint32_t camCaller = is1ABE00 ? GPR_U32(ctx, 31) : 0u;
    if(is1ABE00) {
        reapplyFogIfChanged(rdram, ctx, runtime);
        const auto address=camAddr&0x1FFFFFFFu;
        const float targetWidth=ps2_host_menu::expandedWidth();
        if(!ps2_host_menu::sideExpansion() || targetWidth<=512.f) {
            if(SfexaSideCamera::restore(rdram,0x02000000u,address,camCaller) && diagSideLog())
                std::fprintf(stderr,"[sfexa:side-camera] main=%08x back to width=512 (4:3)\n",address);
        } else if(SfexaSideCamera::expand(rdram,0x02000000u,address,camCaller,targetWidth)) {
            static unsigned reports=0;
            if(diagSideLog() && reports++<8)std::fprintf(stderr,"[sfexa:side-camera] main=%08x width=%.0f height=416\n",address,targetWidth);
        }
    }
    original(rdram,ctx,runtime);
    if(is1ABE00 && ctx->pc == camCaller && sfexa_pt_scene::captureNeeded()) {
        sfexa_pt_scene::captureMainCamera(rdram, camAddr, camCaller);
    }
}
// Screen points of the main camera. 0x1ABF00 projects a point through a camera to screen x = +0xB0 + +0xB8 * (1 +
// ndc) / 2; with the widened camera (+0xB8 684) the game's screen elements over the world (enemy gauges 0x290520,
// damage numbers, charge gauges, windows that follow an anchor) got x over 0..684 while every screen draw keeps the
// 4:3 coordinates the game was written for (the renderer places them 86 columns in): they sat 86 columns right of
// their object. The point goes back to 4:3 coordinates (-86..598 over the widened view); the visibility test of the
// projected gauges (0x28FB20: x - r past 512 / x + r below 0 hides it) takes the widened bounds, so a gauge follows
// its enemy into the side columns.
PS2Runtime::RecompiledFunction projectOriginal{};
PS2Runtime::RecompiledFunction digitSizeOriginal{};
thread_local uint32_t s_damageOut=0u;
thread_local float s_damageRealX=0.f;
thread_local bool s_damagePatched=false;
float widenedSide(const uint8_t *rdram,uint32_t camera) {
    camera&=0x1FFFFFFFu;
    if(!camera || camera+0xC0u>0x02000000u)return 0.f;
    if(SfexaSideCamera::readFloat(rdram,camera+0xB0)!=0.f || SfexaSideCamera::readFloat(rdram,camera+0xBC)!=416.f)return 0.f;
    const float w=SfexaSideCamera::readFloat(rdram,camera+0xB8);
    return (w>512.f && w<=1600.f)?(w-512.f)*0.5f:0.f;
}
void project(uint8_t *rdram,R5900Context *ctx,PS2Runtime *runtime) {
    if (ctx->pc != sfexa_region::addr(0x1ABF00u)) {
        projectOriginal(rdram, ctx, runtime);
        return;
    }
    const uint32_t out=GPR_U32(ctx,4)&0x1FFFFFFFu, caller=GPR_U32(ctx,31);
    const float side=widenedSide(rdram,GPR_U32(ctx,6));
    s_damagePatched=false;
    projectOriginal(rdram,ctx,runtime);
    if(ctx->pc!=caller || side<=0.f || out+4u>0x02000000u)return;
    const float x=SfexaSideCamera::readFloat(rdram,out)-side;
    SfexaSideCamera::writeFloat(rdram,out,x);
    // 0x1E6050 (damage numbers) rejects x <= 0 or x >= 512 right after 0x1ABF00, then calls 0x1DD9E0 before reading
    // x again at 0x1E6290. Let points in the side columns pass the 4:3 clip and restore the real x in 0x1DD9E0.
    if(caller==0x1E61CCu && ps2_host_menu::sideExpansion() &&
       ((x>-side && x<=0.f) || (x>=512.f && x<512.f+side))) {
        s_damageOut=out;
        s_damageRealX=x;
        s_damagePatched=true;
        SfexaSideCamera::writeFloat(rdram,out,256.f);
    }
    if(!diagSideLog()) return;
    static uint32_t seen[64];static unsigned count=0;
    for(unsigned i=0;i<count;++i)if(seen[i]==caller)return;
    if(count<64){seen[count++]=caller;std::fprintf(stderr,"[sfexa:side-camera] screen point of the widened camera for %08x: x back to 4:3 (-%.0f)%c",caller,side,10);}
}
void digitSize(uint8_t *rdram,R5900Context *ctx,PS2Runtime *runtime) {
    if(ctx->pc==sfexa_region::addr(0x1DD9E0u) && s_damagePatched && GPR_U32(ctx,31)==0x1E6278u && s_damageOut+4u<=0x02000000u) {
        SfexaSideCamera::writeFloat(rdram,s_damageOut,s_damageRealX);
        s_damagePatched=false;
    }
    digitSizeOriginal(rdram,ctx,runtime);
}
PS2Runtime::RecompiledFunction mapTileOriginal{};
// 0x2BCD50 tiles the R2 large-map background with 4x4 128px quads (x = 0, 128, 256, 384) via 0x275930.
// In wide/ultrawide modes, add enough 128px columns on the left and right to cover -side..512+side seamlessly.
void mapTile(uint8_t *rdram,R5900Context *ctx,PS2Runtime *runtime) {
    if(ctx->pc!=sfexa_region::addr(0x275930u)) {
        mapTileOriginal(rdram,ctx,runtime);
        return;
    }
    const uint32_t caller=GPR_U32(ctx,31);
    const uint32_t desc=GPR_U32(ctx,4)&0x1FFFFFFFu;
    const float side=ps2_host_menu::sideColumns();
    const bool expandTile=(caller==0x2BCDF0u && ps2_host_menu::sideExpansion() && side>0.f && desc && desc+4u<=0x02000000u);
    const float origX=expandTile?SfexaSideCamera::readFloat(rdram,desc):0.f;
    const bool extraLeft=expandTile && origX==0.f;
    const bool extraRight=expandTile && origX==384.f;
    const uint32_t savedA0=GPR_U32(ctx,4);
    mapTileOriginal(rdram,ctx,runtime);
    if(ctx->pc!=caller) return;
    if(extraLeft || extraRight) {
        const int cols=int(std::ceil(side/128.f));
        for(int c=1;c<=cols;++c) {
            const float tileX=extraLeft?(-128.f*float(c)):(384.f+128.f*float(c));
            SfexaSideCamera::writeFloat(rdram,desc,tileX);
            SET_GPR_U32(ctx,4,savedA0);
            SET_GPR_U32(ctx,31,caller);
            ctx->pc=0x275930u;
            mapTileOriginal(rdram,ctx,runtime);
            if(ctx->pc!=caller) {
                SfexaSideCamera::writeFloat(rdram,desc,origX);
                return;
            }
        }
        SfexaSideCamera::writeFloat(rdram,desc,origX);
    }
}
PS2Runtime::RecompiledFunction mapRectVisibleOriginal{};
// 0x276460(x, y, w, h) (leaf, US==JP): 2D visibility test called exclusively by LargeMap icon/portrait/marker
// draws (0x2BEFF0, 0x2BF270, 0x2BF5D0, 0x2C04F0, 0x2C0790). Original checks [-w..512] x [-h..416]; widen X to
// [-w - side .. 512 + side] when side expansion is active so icons/portraits never pop at the 4:3 edge.
void mapRectVisible(uint8_t *rdram,R5900Context *ctx,PS2Runtime *runtime) {
    if(ctx->pc!=sfexa_region::addr(0x276460u))
        return mapRectVisibleOriginal(rdram,ctx,runtime);
    const float side=ps2_host_menu::sideColumns();
    if(!ps2_host_menu::sideExpansion() || side<=0.f)
        return mapRectVisibleOriginal(rdram,ctx,runtime);
    const float x=ctx->f[12], y=ctx->f[13], w=ctx->f[14], h=ctx->f[15];
    const bool in=(x>=-w-side) && (y>=-h) && (x<=512.f+side) && (y<=416.f);
    SET_GPR_U64(ctx,2,in?1u:0u);
    ctx->pc=GPR_U32(ctx,31);
}
PS2Runtime::RecompiledFunction mapPulseRingOriginal{};
// 0x2BFF90(r, g, b, a, cx, cy, radius, thickness) (US==JP): draws the LargeMap player pulsing ring as 32x3
// triangle-strip quads. Original culls each quad against [0..512] x [0..416]; widen X to [-side .. 512 + side]
// when side expansion is active, preserving exact geometry, colors, and the 0x2C0480 screen-producer RA tag.
void mapPulseRing(uint8_t *rdram,R5900Context *ctx,PS2Runtime *runtime) {
    if(ctx->pc!=sfexa_region::addr(0x2BFF90u))
        return mapPulseRingOriginal(rdram,ctx,runtime);
    const float side=ps2_host_menu::sideColumns();
    if(!ps2_host_menu::sideExpansion() || side<=0.f)
        return mapPulseRingOriginal(rdram,ctx,runtime);
    const auto fnSetState=runtime->lookupFunction(0x1A7A90u);
    const auto fnBegin=runtime->lookupFunction(0x12EB50u);
    const auto fnAdvance=runtime->lookupFunction(0x12EC00u);
    const auto fnCommit=runtime->lookupFunction(0x12EB60u);
    if(!fnSetState || !fnBegin || !fnAdvance || !fnCommit)
        return mapPulseRingOriginal(rdram,ctx,runtime);

    const uint32_t r=GPR_U32(ctx,4)&0xFFu;
    const uint32_t g=GPR_U32(ctx,5)&0xFFu;
    const uint32_t b=GPR_U32(ctx,6)&0xFFu;
    const uint32_t a=GPR_U32(ctx,7)&0xFFu;
    const float cx=ctx->f[12], cy=ctx->f[13], radius=ctx->f[14], thickness=ctx->f[15];

    R5900Context tmp=*ctx;
    R5900Context *tp=&tmp;
    SET_GPR_U64(tp,4,0x48u);
    SET_GPR_U64(tp,5,0u);
    SET_GPR_U32(tp,31,0x2C0044u);
    tp->pc=0x1A7A90u;
    fnSetState(rdram,tp,runtime);

    // 4 concentric ring radii and vertex colors, matching 0x2BFF90 disassembly (0x2C0044..0x2C0150).
    const float radii[4]={
        -radius-0.50f*thickness,
        -radius-0.35f*thickness,
        -radius-0.30f*thickness,
        -radius+0.50f*thickness
    };
    const uint32_t alphas[4]={0u,a,a,0u};
    constexpr float kTwoPiOver32=6.28318530717958647692f/32.0f;
    float px[32][4], py[32][4];
    for(int i=0;i<32;++i) {
        const float theta=float(i)*kTwoPiOver32;
        const float s=std::sin(theta);
        const float c=std::cos(theta);
        for(int k=0;k<4;++k) {
            px[i][k]=cx-radii[k]*s;
            py[i][k]=cy-radii[k]*c;
        }
    }

    const float minX=-side;
    const float maxX=512.f+side;
    constexpr float minY=0.f;
    constexpr float maxY=416.f;
    auto writeU32=[rdram](uint32_t addr,uint32_t v) {
        const uint32_t phys=addr&0x1FFFFFFFu;
        if(phys+4u<=0x02000000u) std::memcpy(rdram+phys,&v,sizeof(v));
    };
    auto writeU64=[rdram](uint32_t addr,uint64_t v) {
        const uint32_t phys=addr&0x1FFFFFFFu;
        if(phys+8u<=0x02000000u) std::memcpy(rdram+phys,&v,sizeof(v));
    };
    auto toFixedX=[](float x) -> uint32_t {
        return static_cast<uint32_t>(static_cast<int32_t>(((2048.f+x)-256.f)*16.f));
    };
    auto toFixedY=[](float y) -> uint32_t {
        return static_cast<uint32_t>(static_cast<int32_t>(((2048.f+y)-208.f)*16.f));
    };

    for(int i=0;i<32;++i) {
        const int j=(i+1)&31;
        for(int band=0;band<3;++band) {
            const float x0=px[i][band],   y0=py[i][band];
            const float x1=px[j][band],   y1=py[j][band];
            const float x2=px[i][band+1], y2=py[i][band+1];
            const float x3=px[j][band+1], y3=py[j][band+1];
            if((x0<minX && x1<minX && x2<minX && x3<minX) ||
               (x0>=maxX && x1>=maxX && x2>=maxX && x3>=maxX) ||
               (y0<minY && y1<minY && y2<minY && y3<minY) ||
               (y0>=maxY && y1>=maxY && y2>=maxY && y3>=maxY)) {
                continue;
            }
            SET_GPR_U64(tp,4,0u);
            SET_GPR_U32(tp,31,0x2C02B8u);
            tp->pc=0x12EB50u;
            fnBegin(rdram,tp,runtime);
            const uint32_t buf=GPR_U32(tp,2);
            if(!buf || ((buf&0x1FFFFFFFu)+0x90u>0x02000000u)) continue;

            writeU64(buf+0x00u,0x2002400000008004ull);
            writeU64(buf+0x08u,0x41ull);
            const uint32_t a0=alphas[band], a1=alphas[band+1];
            const float vx[4]={x0,x1,x2,x3};
            const float vy[4]={y0,y1,y2,y3};
            const uint32_t va[4]={a0,a0,a1,a1};
            for(uint32_t k=0;k<4;++k) {
                const uint32_t base=buf+0x10u+k*0x20u;
                writeU32(base+0x00u,r);
                writeU32(base+0x04u,g);
                writeU32(base+0x08u,b);
                writeU32(base+0x0Cu,va[k]);
                writeU32(base+0x10u,toFixedX(vx[k]));
                writeU32(base+0x14u,toFixedY(vy[k]));
                writeU32(base+0x18u,0x00FFFFFFu);
                writeU32(base+0x1Cu,0u);
            }
            SET_GPR_U32(tp,4,buf+0x90u);
            SET_GPR_U32(tp,31,0x2C0478u);
            tp->pc=0x12EC00u;
            fnAdvance(rdram,tp,runtime);
            const uint32_t commitArg=GPR_U32(tp,2);
            SET_GPR_U32(tp,4,commitArg);
            SET_GPR_U32(tp,31,0x2C0480u);
            tp->pc=0x12EB60u;
            fnCommit(rdram,tp,runtime);
        }
    }
    ctx->pc=GPR_U32(ctx,31);
}
PS2Runtime::RecompiledFunction visibleOriginal{};
// 0x28FB20 (leaf): a0 = projected point (x, y, z), f12 = radius. 0 visible; 1 behind, 2 above 74, 3 below 416,
// 4 left of the screen, 5 right of it.
void visible(uint8_t *rdram,R5900Context *ctx,PS2Runtime *runtime) {
    if(ctx->pc!=sfexa_region::addr(0x28FB20u) || !ps2_host_menu::sideExpansion())return visibleOriginal(rdram,ctx,runtime);
    const float side=ps2_host_menu::sideColumns();
    const uint32_t p=GPR_U32(ctx,4)&0x1FFFFFFFu;
    if(!p||p+12u>0x02000000u)return visibleOriginal(rdram,ctx,runtime);
    const float x=SfexaSideCamera::readFloat(rdram,p),y=SfexaSideCamera::readFloat(rdram,p+4),z=SfexaSideCamera::readFloat(rdram,p+8);
    const float r=ctx->f[12];
    uint32_t code=0;
    if(z<0.f)code=1;
    else if(y<74.f)code=2;
    else if(!(y<=416.f))code=3;
    else if(x+r<-side)code=4;
    else if(!(x-r<=512.f+side))code=5;
    SET_GPR_U64(ctx,2,code);
    ctx->pc=GPR_U32(ctx,31);
}
PS2Runtime::RecompiledFunction onScreenOriginal{};
// 0x286D60: is a point (a0) within radius f12 of the main camera's screen (-r..512+r, -r..416+r, z 0..16777215)?
// Callers 0x286E50 / 0x2C5AC0 / 0x2C91E0 draw an object only when it is. The projected point is left in the
// function's frame (sp - 0x40 + 0x30 at entry); with wide/ultrawide the x bounds take the widened view.
void onScreen(uint8_t *rdram,R5900Context *ctx,PS2Runtime *runtime) {
    if(ctx->pc!=sfexa_region::addr(0x286D60u)) {
        onScreenOriginal(rdram,ctx,runtime);
        return;
    }
    const uint32_t caller=GPR_U32(ctx,31);
    const uint32_t point=(GPR_U32(ctx,29)-0x40u+0x30u)&0x1FFFFFFFu;
    const float r=ctx->f[12];
    onScreenOriginal(rdram,ctx,runtime);
    const bool rtOn=sfexa_pt_scene::enabled();
    if(ctx->pc!=caller || (!ps2_host_menu::sideExpansion() && !rtOn) || point+12u>0x02000000u)return;
    const float side=ps2_host_menu::sideExpansion()?ps2_host_menu::sideColumns():0.f;
    // When Hybrid RT is active, keep off-screen shadow casters (mills, towers, crates, trees, enemies) alive in a
    // wide overscan guard band around all 4 viewport edges so directional shadows never pop on any aspect ratio.
    // Keep z >= 0.f strictly so objects behind the camera never enter VU1 and cause near-plane vertex explosions!
    const float rtPad=rtOn?560.f:0.f;
    const float x=SfexaSideCamera::readFloat(rdram,point),y=SfexaSideCamera::readFloat(rdram,point+4),z=SfexaSideCamera::readFloat(rdram,point+8);
    const bool in=x>=-r-side-rtPad && x<=512.f+side+r+rtPad && y>=-r-rtPad && y<=416.f+r+rtPad && z>=0.f && z<=16777215.f;
    SET_GPR_U64(ctx,2,in?1u:0u);
}
PS2Runtime::RecompiledFunction drawRadiusOriginal{};
// 0x1DAE30(pos, extraRadius): checks whether pos is within 2 * camera->+0x1E0 of camera->+0x1D0.
// Used by 0x1C5380 (character fade-in/out), 0x1C52E0, and 0x286E50 (world object fade-in/out).
// Scaling camera->+0x1E0 temporarily extends character and prop draw distance without affecting AI or aggro.
void withinDrawRadius(uint8_t *rdram,R5900Context *ctx,PS2Runtime *runtime) {
    if(ctx->pc!=sfexa_region::addr(0x1DAE30u)) {
        drawRadiusOriginal(rdram,ctx,runtime);
        return;
    }
    const float scale=ps2_host_menu::drawDistanceScale();
    if(scale<=1.f) {
        drawRadiusOriginal(rdram,ctx,runtime);
        return;
    }
    const uint32_t camPtrAddr=ADD32(GPR_U32(ctx,28),0xFFFF92D4u)&0x1FFFFFFFu;
    const uint32_t cam=(camPtrAddr+4u<=0x02000000u)?(FAST_READ32(camPtrAddr)&0x1FFFFFFFu):0u;
    const bool canScale=cam!=0u && cam+0x1E4u<=0x02000000u;
    const float origRadius=canScale?SfexaSideCamera::readFloat(rdram,cam+0x1E0u):0.f;
    struct CamRadiusGuard {
        uint8_t *ram;
        uint32_t addr;
        float orig;
        bool active;
        ~CamRadiusGuard() { if(active) SfexaSideCamera::writeFloat(ram,addr,orig); }
    } guard{rdram,cam+0x1E0u,origRadius,canScale};
    if(canScale)SfexaSideCamera::writeFloat(rdram,cam+0x1E0u,origRadius*scale);
    drawRadiusOriginal(rdram,ctx,runtime);
}
PS2Runtime::RecompiledFunction charaVisOriginal{};
// 0x294F70(state, playerPos, charaPos, maxDist): per-area character draw distance + LOS check called by 0x1C5380.
void charaVisibilityDist(uint8_t *rdram,R5900Context *ctx,PS2Runtime *runtime) {
    if(ctx->pc!=sfexa_region::addr(0x294F70u)) {
        charaVisOriginal(rdram,ctx,runtime);
        return;
    }
    const float scale=ps2_host_menu::drawDistanceScale();
    if(scale>1.f)ctx->f[12]*=scale;
    charaVisOriginal(rdram,ctx,runtime);
}
PS2Runtime::RecompiledFunction distSqOriginal{};
// 0x1AB9F0(a, b): returns squared Euclidean distance. Scale the distance check for the remaining render-only
// visibility cutoffs (0x1C5380/0x1C52E0 2250u chara cap, 0x27F110 2400u prop/shadow cap, 0x27EAB0 per-prop cap).
void renderDistSq(uint8_t *rdram,R5900Context *ctx,PS2Runtime *runtime) {
    if(ctx->pc!=sfexa_region::addr(0x1AB9F0u)) {
        distSqOriginal(rdram,ctx,runtime);
        return;
    }
    const uint32_t caller=GPR_U32(ctx,31);
    distSqOriginal(rdram,ctx,runtime);
    const float scale=ps2_host_menu::drawDistanceScale();
    if(ctx->pc!=caller || scale<=1.f)return;
    if(caller==0x1C54B0u || caller==0x1C5324u || caller==0x27F164u || caller==0x27EB1Cu) {
        ctx->f[0]/=(scale*scale);
    }
}
PS2Runtime::RecompiledFunction groundYOriginal{};
// 0x288B60 (via 0x1BDA70): ground height query. 0x1C7060 draws each character's ground blob shadow as a flat
// 300x300 quad shifted 50 units toward the camera; at extended draw distances or shallow uphill angles, the
// vertical component of that 50-unit pull drops to ~1-3 units and the quad sinks under the terrain mesh until
// the player walks closer. Keep a minimum vertical clearance without lifting close characters' shadows.
void blobShadowGroundY(uint8_t *rdram,R5900Context *ctx,PS2Runtime *runtime) {
    if(ctx->pc!=sfexa_region::addr(0x288B60u)) {
        groundYOriginal(rdram,ctx,runtime);
        return;
    }
    const uint32_t caller=GPR_U32(ctx,31);
    const float x=ctx->f[12], z=ctx->f[14];
    groundYOriginal(rdram,ctx,runtime);
    const float scale=ps2_host_menu::drawDistanceScale();
    if(ctx->pc!=caller || scale<=1.f || caller!=0x1C70F0u || ctx->f[0]<-29000.f)return;
    const uint32_t camPtrAddr=ADD32(GPR_U32(ctx,28),0xFFFF92D4u)&0x1FFFFFFFu;
    const uint32_t cam=(camPtrAddr+4u<=0x02000000u)?(FAST_READ32(camPtrAddr)&0x1FFFFFFFu):0u;
    if(!cam || cam+12u>0x02000000u)return;
    const float cx=SfexaSideCamera::readFloat(rdram,cam);
    const float cy=SfexaSideCamera::readFloat(rdram,cam+4u);
    const float cz=SfexaSideCamera::readFloat(rdram,cam+8u);
    const float dx=cx-x, dy=cy-ctx->f[0], dz=cz-z;
    const float dist=std::sqrt(dx*dx+dy*dy+dz*dz);
    if(dist>1.f) {
        const float liftY=50.f*(dy/dist);
        constexpr float minClearance=10.f;
        if(liftY<minClearance) {
            ctx->f[0]+=(minClearance-liftY);
        }
    }
}
void apply(PS2Runtime &runtime) {
    runtime.addStateSection("side-camera", &sideCameraStateIo);
    fogSetupOriginal=runtime.lookupFunction(sfexa_region::addr(0x12E7C0u));
    if(fogSetupOriginal)runtime.registerFunction(sfexa_region::addr(0x12E7C0u),fogSetup);
    drawRadiusOriginal=runtime.lookupFunction(sfexa_region::addr(0x1DAE30u));
    if(drawRadiusOriginal)runtime.registerFunction(sfexa_region::addr(0x1DAE30u),withinDrawRadius);
    charaVisOriginal=runtime.lookupFunction(sfexa_region::addr(0x294F70u));
    if(charaVisOriginal)runtime.registerFunction(sfexa_region::addr(0x294F70u),charaVisibilityDist);
    distSqOriginal=runtime.lookupFunction(sfexa_region::addr(0x1AB9F0u));
    if(distSqOriginal)runtime.registerFunction(sfexa_region::addr(0x1AB9F0u),renderDistSq);
    groundYOriginal=runtime.lookupFunction(sfexa_region::addr(0x288B60u));
    if(groundYOriginal)runtime.registerFunction(sfexa_region::addr(0x288B60u),blobShadowGroundY);
    // Installed on every start: the host settings menu switches 16:9 while the game runs (engine renderer only;
    // paraLLEl-GS keeps the aspect it started with), and the hook expands the camera only while it is on.
    if(enabled("PS2X_WIDESCREEN")) {
        if(enabled("PS2X_SIDE_EXPANSION"))
            std::fprintf(stderr,"[sfexa:side-camera] legacy widescreen conflicts with side expansion\n");
        return;
    }
    original=runtime.lookupFunction(sfexa_region::addr(0x1ABE00u));
    if(original)runtime.registerFunction(sfexa_region::addr(0x1ABE00u),camera);
    projectOriginal=runtime.lookupFunction(sfexa_region::addr(0x1ABF00u));
    if(projectOriginal)runtime.registerFunction(sfexa_region::addr(0x1ABF00u),project);
    digitSizeOriginal=runtime.lookupFunction(sfexa_region::addr(0x1DD9E0u));
    if(digitSizeOriginal)runtime.registerFunction(sfexa_region::addr(0x1DD9E0u),digitSize);
    mapTileOriginal=runtime.lookupFunction(sfexa_region::addr(0x275930u));
    if(mapTileOriginal)runtime.registerFunction(sfexa_region::addr(0x275930u),mapTile);
    mapRectVisibleOriginal=runtime.lookupFunction(sfexa_region::addr(0x276460u));
    if(mapRectVisibleOriginal)runtime.registerFunction(sfexa_region::addr(0x276460u),mapRectVisible);
    mapPulseRingOriginal=runtime.lookupFunction(sfexa_region::addr(0x2BFF90u));
    if(mapPulseRingOriginal)runtime.registerFunction(sfexa_region::addr(0x2BFF90u),mapPulseRing);
    visibleOriginal=runtime.lookupFunction(sfexa_region::addr(0x28FB20u));
    if(visibleOriginal)runtime.registerFunction(sfexa_region::addr(0x28FB20u),visible);
    onScreenOriginal=runtime.lookupFunction(sfexa_region::addr(0x286D60u));
    if(onScreenOriginal)runtime.registerFunction(sfexa_region::addr(0x286D60u),onScreen);
}
}
PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA main camera side expansion", sfexa_region::kElfName, 0x100008u, 0u, &SfexaSideCameraOverride::apply)
