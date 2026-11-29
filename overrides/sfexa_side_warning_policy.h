// USA Warning surround geometry; excludes the Warning lettering itself.
#pragma once
#include <cstdint>
namespace SfexaSideWarning {
inline bool caller(uint32_t pc) {
    switch(pc) {
    case 0x1E375C:case 0x1E38EC:
    case 0x1E3E24:case 0x1E3E58:case 0x1E3E8C:case 0x1E3EC0:return true;
    default:return false;
    }
}
inline int32_t x(int32_t packed,int64_t expandedWidth=684,int64_t side=86) {
    // Native XYOFFSET 28672. Host renderer adds side px after this transform.
    return int32_t((int64_t(packed)-28672)*expandedWidth/512+28672-side*16);
}
inline bool color(uint32_t rgba) {
    const auto rgb=rgba&0xFFFFFFu;
    return rgb==0x101040u || rgb==0x80u;
}
}
