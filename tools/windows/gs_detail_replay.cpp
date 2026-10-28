// GPT6: offline PCSX2 GS dump comparison. No game execution or controller input.
#include "gs_interface.hpp"
#include "gs_dump_parser.hpp"
#include "device.hpp"
#include "context.hpp"
#include "runtime/gs/ps2_gs_memory.h"
#include "sfexa_pcsx2_scanout.h"
#include "sfexa_gs_replay_export.h"
#include "sfexa_side_raster.h"
#include <cstdio>
#include <cstdlib>
#include <string>
#include <vector>
#include <cstring>
#include <chrono>
int main(int argc,char **argv) {
    if(argc!=5 && argc!=6)return 2;
    if(!Vulkan::Context::init_loader(nullptr))return 3;
    Vulkan::Context ctx;ctx.set_num_thread_indices(1);
    if(!ctx.init_instance_and_device(nullptr,0,nullptr,0,
        Vulkan::CONTEXT_CREATION_ENABLE_PUSH_DESCRIPTOR_BIT |
        Vulkan::CONTEXT_CREATION_ENABLE_DESCRIPTOR_HEAP_BIT |
        Vulkan::CONTEXT_CREATION_ENABLE_DESCRIPTOR_BUFFER_BIT))return 4;
    Vulkan::Device device;device.set_context(ctx);device.init_frame_contexts(4);
    ParallelGS::GSOptions opts{};
    const bool productionPcrtc=argc==6 && std::string(argv[5])=="side-world-pcrtc";
    const bool productionWorld=productionPcrtc || (argc==6 && std::string(argv[5])=="side-world");
    const bool productionSide=productionWorld || (argc==6 && std::string(argv[5])=="side");
    if(SfexaSideRaster::enabled())opts.vram_size=8*1024*1024;
    opts.super_sampling=ParallelGS::SuperSampling(std::atoi(argv[3]));
    opts.super_sampled_textures=std::atoi(argv[4])!=0;
    ParallelGS::GSInterface gs;if(!gs.init(&device,opts))return 5;
    ParallelGS::GSDumpParser parser;if(!parser.open(argv[1],4194304,&gs))return 6;
    if(productionWorld)SfexaSideRaster::packet()={1,{342.f,-208.f,2134.f,2048.f},true};
    if(SfexaSideRaster::enabled()) {
        const auto *native=static_cast<const uint8_t*>(gs.map_vram_read(0,4194304));
        std::vector<uint8_t> seed(8*1024*1024,0);std::memcpy(seed.data(),native,4194304);
        GSMem::InitLookupTables();
        for(unsigned y=0;y<416;++y)for(unsigned x=0;x<512;++x) {
            for(unsigned target=0;target<2;++target)
                GSMem::WriteCT32(seed.data()+(512+143*target)*8192,0,11,x+86,y,
                    GSMem::ReadCT32(seed.data(),target*104*32,8,x,y));
            GSMem::WriteZ24(seed.data()+798*8192,0,11,x+86,y,GSMem::ReadZ24(seed.data(),208*32,8,x,y));
        }
        std::memcpy(gs.map_vram_write(0,seed.size()),seed.data(),seed.size());gs.end_vram_write(0,seed.size());
        if(std::getenv("SFEXA_REPLAY_DISTINCT_HOST_SOURCE")) {
            // Diagnostic only: distinguish every displayed column's provenance.
            for(unsigned y=0;y<416;++y)for(unsigned x=0;x<684;++x)
                GSMem::WriteCT24(seed.data()+512*8192,0,11,x,y,16|((32+x/4)<<8)|((64+y/4)<<16));
            for(unsigned y=0;y<416;++y)for(unsigned x=0;x<512;++x)
                GSMem::WriteCT24(seed.data(),0,8,x,y,255);
            std::memcpy(gs.map_vram_write(0,seed.size()),seed.data(),seed.size());gs.end_vram_write(0,seed.size());
        }
    }
    if(argc==6 && std::string(argv[5])=="export") {
        const auto *vram=static_cast<const uint8_t*>(gs.map_vram_read(0,4194304));
        return sfexaExportGsReplay(gs,vram,argv[2])?0:11;
    }
    const bool grid=argc==6 && std::string(argv[5])=="grid";
    const bool runtimeScanout=argc==6 && std::string(argv[5])=="runtime";
    const bool exportFinal=argc==6 && (std::string(argv[5])=="direct-export" || productionSide) &&
        !std::getenv("SFEXA_REPLAY_NO_FREEZE_EXPORT");
    const bool directScanout=argc==6 && (std::string(argv[5])=="direct" || exportFinal || productionSide);
    if(grid) {
        // GPT6: address every source pixel, with independently identifiable X/Y.
        GSMem::InitLookupTables();
        auto bytes=static_cast<uint8_t*>(gs.map_vram_write(0,4194304));
        for(unsigned y=0;y<416;++y)for(unsigned x=0;x<512;++x)
            GSMem::WriteCT24(bytes,104*32,8,x,y,
                (x&255)|((y&255)<<8)|(((x>>8)|((y>>8)<<1)|((x^y)&252))<<16));
        gs.end_vram_write(0,4194304);
        std::printf("GPT6: grid host pixel17,13=%06x\n",GSMem::ReadCT24(bytes,104*32,8,17,13));
    }
    unsigned frame=0;
    unsigned replayRepeats=1;
    if(const auto *v=std::getenv("SFEXA_REPLAY_REPEAT"))replayRepeats=std::min(8u,std::max(1u,unsigned(std::atoi(v))));
    auto timedAdvance=[&]() {
        const auto begin=std::chrono::steady_clock::now();
        bool result=parser.iterate_until_vsync(std::atoi(argv[3])>=4,false);
        if(!result && replayRepeats>1) {
            --replayRepeats;
            if(!parser.open(argv[1],4194304,&gs))return false;
            result=parser.iterate_until_vsync(std::atoi(argv[3])>=4,false);
        }
        std::printf("GPT6: replay-feed frame=%u ready=%u ms=%.3f\n",frame,unsigned(result),
            std::chrono::duration<double,std::milli>(std::chrono::steady_clock::now()-begin).count());
        return result;
    };
    while(grid ? frame<2 : timedAdvance()) {
        const auto outputBegin=std::chrono::steady_clock::now();
        ParallelGS::ScanoutResult result{};
        if(grid) {
            auto &p=gs.get_priv_register_state();
            const auto plan=sfexaPcsx2Plan(0x7f23,1,0x9068,0x9068,0x19f9ff0204327c,0x19f9ff0204227c);
            p.qwords_lo[0]=plan.pmode;p.qwords_lo[4]=1;
            p.qwords_lo[14]=p.qwords_lo[18]=0x9068;
            p.qwords_lo[16]=plan.display1;p.qwords_lo[20]=plan.display2;
            ParallelGS::VSyncInfo info{};info.phase=frame;
            info.force_progressive=true;info.anti_blur=true;
            info.crtc_offsets=false;info.adapt_to_internal_horizontal_resolution=true;
            info.raw_circuit_scanout=true;info.dst_layout=VK_IMAGE_LAYOUT_READ_ONLY_OPTIMAL;
            info.dst_stage=VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT;info.dst_access=VK_ACCESS_SHADER_READ_BIT;
            gs.flush();result=gs.vsync(info);
        } else {
            result=parser.consume_vsync_result();
            if(directScanout) {
                // GPT6: offline draw-target experiments, no timing-canvas resize.
                auto &p=gs.get_priv_register_state();
                const auto display=p.qwords_lo[20];
                const uint64_t w=productionSide ? 684 : (((display>>32)&4095)+1)/(((display>>23)&15)+1);
                const uint64_t h=(((display>>44)&2047)+1)/(((display>>27)&3)+1);
                p.qwords_lo[0]=2;
                if(productionSide) {
                    for(unsigned slot:{14u,18u})p.qwords_lo[slot]=(p.qwords_lo[slot]&~(63ull<<9))|(11ull<<9);
                    SfexaSideRaster::hostScanout()=true;
                }
                if(productionPcrtc) {
                    // Measured EXA timing: MAGH1. This exposes the original
                    // TV-mode bound which a MAGH0 synthetic scanout misses.
                    p.qwords_lo[16]=p.qwords_lo[20]=((w*2-1)<<32)|((h-1)<<44)|(1ull<<23);
                } else p.qwords_lo[16]=p.qwords_lo[20]=((w-1)<<32)|((h-1)<<44);
                ParallelGS::VSyncInfo info{};info.phase=frame&1;
                info.force_progressive=true;info.anti_blur=true;
                info.crtc_offsets=false;info.adapt_to_internal_horizontal_resolution=true;
                info.raw_circuit_scanout=true;
                info.dst_layout=VK_IMAGE_LAYOUT_READ_ONLY_OPTIMAL;
                info.dst_stage=VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT;info.dst_access=VK_ACCESS_SHADER_READ_BIT;
                gs.flush();result=gs.vsync(info);
                SfexaSideRaster::hostScanout()=false;
            } else if(runtimeScanout) {
                // GPT6: use the actual runtime's PCRTC plan on this same dump.
                // Compare raw pixels before any window resizing or filtering.
                auto &p=gs.get_priv_register_state();
                const auto plan=sfexaPcsx2Plan(p.qwords_lo[0],p.qwords_lo[4],
                    p.qwords_lo[14],p.qwords_lo[18],p.qwords_lo[16],p.qwords_lo[20]);
                if(!plan.active) {std::fprintf(stderr,"GPT6: dump mode outside runtime adapter\n");return 10;}
                p.qwords_lo[0]=plan.pmode;p.qwords_lo[16]=plan.display1;p.qwords_lo[20]=plan.display2;
                ParallelGS::VSyncInfo info{};info.phase=frame&1;
                info.force_progressive=true;info.anti_blur=true;
                info.crtc_offsets=false;info.adapt_to_internal_horizontal_resolution=true;
                info.raw_circuit_scanout=true;
                info.dst_layout=VK_IMAGE_LAYOUT_READ_ONLY_OPTIMAL;
                info.dst_stage=VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT;info.dst_access=VK_ACCESS_SHADER_READ_BIT;
                gs.flush();result=gs.vsync(info);
            }
        }
        if(!result.image)return 9;
        if(exportFinal) {
            const auto *vram=static_cast<const uint8_t*>(gs.map_vram_read(0,4194304));
            const auto stateName=std::string(argv[2])+"_state.gs";
            if(!sfexaExportGsReplay(gs,vram,stateName.c_str()))return 12;
        }
        const unsigned w=result.image->get_width(),h=result.image->get_height();
        Vulkan::BufferCreateInfo info{};info.size=size_t(w)*h*4;
        info.usage=VK_BUFFER_USAGE_TRANSFER_DST_BIT;info.domain=Vulkan::BufferDomain::CachedHost;
        auto buffer=device.create_buffer(info);auto cmd=device.request_command_buffer();
        cmd->image_barrier(*result.image,VK_IMAGE_LAYOUT_READ_ONLY_OPTIMAL,VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
            VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT,VK_ACCESS_SHADER_READ_BIT,VK_PIPELINE_STAGE_TRANSFER_BIT,VK_ACCESS_TRANSFER_READ_BIT);
        cmd->copy_image_to_buffer(*buffer,*result.image,0,{}, {w,h,1},0,0,{VK_IMAGE_ASPECT_COLOR_BIT,0,0,1});
        cmd->barrier(VK_PIPELINE_STAGE_2_COPY_BIT,VK_ACCESS_2_TRANSFER_WRITE_BIT,VK_PIPELINE_STAGE_2_HOST_BIT,VK_ACCESS_2_HOST_READ_BIT);
        Vulkan::Fence fence;device.submit(cmd,&fence);fence->wait();
        auto pixels=device.map_host_buffer(*buffer,Vulkan::MEMORY_ACCESS_READ_BIT);
        const auto name=std::string(argv[2])+"_"+std::to_string(frame++)+"_"+std::to_string(w)+"x"+std::to_string(h)+".rgba";
        FILE *out=std::fopen(name.c_str(),"wb");if(!out)return 7;
        std::fwrite(pixels,1,size_t(w)*h*4,out);std::fclose(out);
        device.unmap_host_buffer(*buffer,Vulkan::MEMORY_ACCESS_READ_BIT);
        std::printf("GPT6: replay %s\n",name.c_str());device.next_frame_context();
        std::printf("GPT6: replay-output frame=%u ms=%.3f\n",frame-1,
            std::chrono::duration<double,std::milli>(std::chrono::steady_clock::now()-outputBegin).count());
    }
    device.wait_idle();
    const auto replayStats=gs.consume_flush_stats();
    std::printf("GPT6: replay-stats primitives=%u render_passes=%u copies=%u palettes=%u\n",
        replayStats.num_primitives,replayStats.num_render_passes,replayStats.num_copies,replayStats.num_palette_updates);
    return frame?0:8;
}
