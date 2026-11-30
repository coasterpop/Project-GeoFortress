// EXA USA main-camera policy. No GS, HUD or presentation changes here.
#pragma once
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <cmath>
#include "sfexa_region.h"

namespace SfexaSideCamera {
constexpr uint32_t MainPointer=sfexa_region::addr(0x451244u);
constexpr uint32_t MainCaller=0x1D9CECu;
constexpr uint32_t MapCamera=sfexa_region::addr(0x004D4D00u);
constexpr uint32_t MapCaller=0x2BFA64u;
inline float readFloat(const uint8_t *memory,uint32_t address) {
    float value;std::memcpy(&value,memory+address,4);return value;
}
inline void writeFloat(uint8_t *memory,uint32_t address,float value) {
    std::memcpy(memory+address,&value,4);
}
inline bool isTargetCamera(const uint8_t *memory,size_t size,uint32_t camera,uint32_t caller) {
    if(!camera || camera>size || size-camera<0xC8)return false;
    if(caller==MapCaller && camera==MapCamera)return true;
    if(caller!=MainCaller || size<MainPointer+4)return false;
    uint32_t active=0;std::memcpy(&active,memory+MainPointer,4);
    return (active&0x1FFFFFFFu)==camera;
}
inline bool expand(uint8_t *memory,size_t size,uint32_t camera,uint32_t caller,float targetWidth=684.f) {
    if(!isTargetCamera(memory,size,camera,caller))return false;
    // Full-screen main and R2 large-map cameras only. Partial/minimap/GUI cameras stay native.
    if(readFloat(memory,camera+0xB0)!=0 || readFloat(memory,camera+0xB4)!=0 ||
       readFloat(memory,camera+0xBC)!=416)return false;
    const float currentWidth=readFloat(memory,camera+0xB8);
    if(currentWidth<512.f || currentWidth>1600.f || std::fabs(currentWidth-targetWidth)<0.5f)return false;
    const float aspect=readFloat(memory,camera+0xAC);
    if(!std::isfinite(aspect) || aspect<0.5f || aspect>8.f)return false;
    writeFloat(memory,camera+0xAC,aspect*(targetWidth/currentWidth));
    writeFloat(memory,camera+0xB8,targetWidth);
    return true;
}
// Aspect switched back to 4:3 while the game runs (host settings menu): restore the full-screen camera to 512.
inline bool restore(uint8_t *memory,size_t size,uint32_t camera,uint32_t caller) {
    if(!isTargetCamera(memory,size,camera,caller))return false;
    if(readFloat(memory,camera+0xB0)!=0 || readFloat(memory,camera+0xB4)!=0 ||
       readFloat(memory,camera+0xBC)!=416)return false;
    const float currentWidth=readFloat(memory,camera+0xB8);
    if(currentWidth<=512.f || currentWidth>1600.f)return false;
    writeFloat(memory,camera+0xAC,readFloat(memory,camera+0xAC)*(512.f/currentWidth));
    writeFloat(memory,camera+0xB8,512.f);
    return true;
}
// Viewport layout emitted by12E5C0/12E5F0 to VIF UNPACK address0x2DA.
// Snapshot at XGKICK issue, not later on the asynchronous GS consumer thread.
inline bool expandedViewport(const uint8_t *vu,size_t size) {
    constexpr size_t address=0x2DA*16;
    if(size<address+32)return false;
    return readFloat(vu,address)==342.f && readFloat(vu,address+4)==-208.f &&
           readFloat(vu,address+16)==2134.f && readFloat(vu,address+20)==2048.f;
}
}
