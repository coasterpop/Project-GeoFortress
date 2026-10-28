// GPT6: canonical GS freeze for replaying native GIF bytes in another renderer.
// Version9 field order follows PCSX2 GSState::Freeze; no rendering adjustments.
#pragma once
#include "gs_interface.hpp"
#include <cstdio>
#include <cstring>
#include <vector>

inline bool sfexaExportGsReplay(const ParallelGS::GSInterface &gs,
    const uint8_t *vram, const char *filename) {
    // Do not fabricate progress for an in-flight GIF/image transfer.
    for(unsigned i=0;i<4;++i) {
        const auto &path=gs.get_gif_path(i);
        if(path.loop!=path.tag.NLOOP || path.reg) return false;
    }
    std::vector<uint8_t> state;
    auto put=[&state](const auto &v) {
        const auto *b=reinterpret_cast<const uint8_t*>(&v);
        state.insert(state.end(),b,b+sizeof(v));
    };
    const auto &r=gs.get_register_state();
    put(uint32_t(9));
    for(uint64_t v:{r.prim.bits,r.prmodecont.bits,r.texclut.bits,r.scanmsk.bits,
        r.texa.bits,r.fogcol.bits,r.dimx.bits,r.dthe.bits,r.colclamp.bits,r.pabe.bits,
        r.bitbltbuf.bits,r.trxdir.bits,r.trxpos.bits,r.trxreg.bits,uint64_t(0)}) put(v);
    for(const auto &c:r.ctx)
        for(uint64_t v:{c.xyoffset.bits,c.tex0.bits,c.tex1.bits,c.clamp.bits,
            c.miptbl_1_3.bits,c.miptbl_4_6.bits,c.scissor.bits,c.alpha.bits,
            c.test.bits,c.fba.bits,c.frame.bits,c.zbuf.bits}) put(v);
    put(r.rgbaq.bits);put(r.st.bits);put(r.uv.words[0]);put(r.fog.words[0]);
    state.resize(425,0); // obsolete vertex and idle image-transfer bookkeeping
    state.insert(state.end(),vram,vram+4194304);
    // Native paths are1/2/3; GS freeze path slots are0/1/2.
    for(unsigned i:{1u,2u,3u,0u}) {
        auto tag=gs.get_gif_path(i).tag;tag.NLOOP=0;
        put(tag);put(uint32_t(0));
    }
    put(r.internal_q);
    FILE *file=std::fopen(filename,"wb");if(!file)return false;
    const uint32_t magic[2]={0xffffffffu,46u};
    const uint32_t header[9]={9u,uint32_t(state.size()),36u,10u,0xc3f67cafu,0u,0u,0u,0u};
    static_assert(sizeof(ParallelGS::PrivRegisterState)==8192);
    const bool saved=std::fwrite(magic,1,sizeof(magic),file)==sizeof(magic) &&
        std::fwrite(header,1,sizeof(header),file)==sizeof(header) &&
        std::fwrite("SLUS-21567",1,10,file)==10 &&
        std::fwrite(state.data(),1,state.size(),file)==state.size() &&
        std::fwrite(&gs.get_priv_register_state(),1,8192,file)==8192;
    std::fclose(file);return saved;
}
