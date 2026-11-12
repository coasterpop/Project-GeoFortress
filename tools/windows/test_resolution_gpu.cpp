// End-to-end Vulkan raster/scanout test: real subpixel coverage, native UI, live switching.
#include "gs_interface.hpp"
#include "context.hpp"
#include "device.hpp"
#include "sfexa_side_raster.h"
#include "sfexa_circuit_scanout.h"
#include "runtime/gs/ps2_gs_memory.h"
#include <cassert>
#include <cstdio>
#include <cstring>
#include <vector>
int main(int argc,char **) {
    using namespace ParallelGS;
    const bool side=argc>1;
    if(side){_putenv_s("PS2X_SIDE_EXPANSION","1");_putenv_s("PS2X_SIDE_GS_READY","1");}
    const unsigned baseWidth=side ? 684 : 512,uiBoundary=side ? 376 : 290;
    _putenv_s("PS2X_RESOLUTION_TRACE","1");
    assert(Vulkan::Context::init_loader(nullptr));
    Vulkan::Context context;context.set_num_thread_indices(1);
    assert(context.init_instance_and_device(nullptr,0,nullptr,0,
        Vulkan::CONTEXT_CREATION_ENABLE_PUSH_DESCRIPTOR_BIT |
        Vulkan::CONTEXT_CREATION_ENABLE_DESCRIPTOR_HEAP_BIT |
        Vulkan::CONTEXT_CREATION_ENABLE_DESCRIPTOR_BUFFER_BIT));
    Vulkan::Device device;device.set_context(context);device.init_frame_contexts(4);
    GSOptions options{};options.dynamic_super_sampling=false;
    if(side)options.vram_size=8*1024*1024;
    GSInterface gs;assert(gs.init(&device,options));
    DebugMode debug{};debug.timestamps=true;gs.set_debug_mode(debug);
    double previousShading=0,previousVsync=0;
    GSMem::InitLookupTables();
    auto reg=[&](unsigned id,uint64_t value){gs.write_register(RegisterAddr(id),value);};
    auto vertex=[&](unsigned x,unsigned y,unsigned z){reg(5,uint64_t(x*16)|(uint64_t(y*16)<<16)|(uint64_t(z)<<32));};
    auto draw=[&](unsigned path,unsigned x,uint32_t color){
        SfexaSideRaster::packet().path=path;
        if(side){SfexaSideRaster::packet().valid=path==1;SfexaSideRaster::packet().xy={342.f,-208.f,2134.f,2048.f};}
        reg(0,path==1 ? 3 : 3|16|256);
        reg(1,(path==1 ? color : 0x80808080u)|(uint64_t(0x3f800000)<<32));
        reg(3,0);vertex(x,40,1);
        reg(3,4*16);vertex(x+161,40,path==1 ? 2 : 1);
        reg(3,64ull<<16);vertex(x,200,path==1 ? 3 : 1);
    };
    std::vector<uint32_t> native;
    std::vector<uint8_t> canonicalNative;
    for(unsigned scale:{1u,2u,3u,4u,5u,6u,7u,8u,1u,8u,2u,1u}) {
        gs.flush();device.wait_idle();
        gs.set_native_resolution_scale(scale);
        gs.set_super_sampling_rate(scale==1?SuperSampling::X1:scale==2?SuperSampling::X4:scale<=4?SuperSampling::X16:SuperSampling::X64,true,true);
        const unsigned storedSamples=scale==1 ? 1 : scale==2 ? 4 : scale<=4 ? 16 : 64;
        const uint64_t expectedStorage=uint64_t(options.vram_size)*2*(storedSamples==1 ? 1 : storedSamples+2);
        assert(gs.get_sampling_storage_size()==expectedStorage);
        if(!native.empty()) {
            const auto *preserved=static_cast<const uint8_t*>(gs.map_vram_read(0,4194304));
            assert((GSMem::ReadCT32(const_cast<uint8_t*>(preserved),0,8,50,50)&0xffffff)==0xff);
        }
        auto *seed=static_cast<uint8_t*>(gs.map_vram_write(0,options.vram_size));std::memset(seed,0,options.vram_size);
        for(unsigned y=0;y<4;++y)for(unsigned x=0;x<4;++x)
            GSMem::WriteCT32(seed,0x3000,1,x,y,((x^y)&1) ? 0x80ffffffu : 0x8000ff00u);
        gs.end_vram_write(0,options.vram_size);
        reg(6,0x3000ull|(1ull<<14)|(2ull<<26)|(2ull<<30)|(1ull<<34));reg(8,5);
        reg(0x1a,1);reg(0x4c,8ull<<16);reg(0x4e,208|(1ull<<32));
        reg(0x18,0);reg(0x40,(511ull<<16)|(415ull<<48));reg(0x47,0x30000);reg(0x46,1);
        draw(1,40,0x800000ff);gs.flush();draw(2,300,0x8000ff00);gs.flush();
        auto &p=gs.get_priv_register_state();
        const auto plan=sfexaCircuitPlan(0x7f23,1,0x1000,0x1000,0x19f9ff0204327c,0x19f9ff0204227c);
        assert(plan.active);
        p.qwords_lo[0]=plan.pmode;
        p.smode1.CMOD=SMODE1Bits::CMOD_NTSC;p.smode1.LC=SMODE1Bits::LC_ANALOG;
        p.qwords_lo[4]=1;
        p.qwords_lo[14]=p.qwords_lo[18]=0x1000;
        p.qwords_lo[16]=plan.display1;p.qwords_lo[20]=plan.display2;
        if(side){
            p.qwords_lo[14]=p.qwords_lo[18]=11ull<<9;
            for(unsigned slot:{16u,20u}) {
                const unsigned magnification=unsigned((p.qwords_lo[slot]>>23)&15u)+1;
                p.qwords_lo[slot]=(p.qwords_lo[slot]&~(4095ull<<32))|((684ull*magnification-1)<<32);
            }
        }
        VSyncInfo info{};info.force_progressive=true;info.anti_blur=true;
        info.adapt_to_internal_horizontal_resolution=true;info.raw_circuit_scanout=true;
        info.high_resolution_scanout=scale>1;info.sfexa_resolution_scale=scale;
        info.dst_layout=VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL;info.dst_stage=VK_PIPELINE_STAGE_2_COPY_BIT;info.dst_access=VK_ACCESS_2_TRANSFER_READ_BIT;
        SfexaSideRaster::hostScanout()=side;
        auto result=gs.vsync(info);assert(result.image);
        SfexaSideRaster::hostScanout()=false;
        const unsigned w=result.image->get_width(),h=result.image->get_height();
        std::printf("scale=%u output=%ux%u\n",scale,w,h);std::fflush(stdout);
        assert(w==baseWidth*scale && h==416*scale);
        Vulkan::BufferCreateInfo b{};b.size=size_t(w)*h*4;b.usage=VK_BUFFER_USAGE_TRANSFER_DST_BIT;b.domain=Vulkan::BufferDomain::CachedHost;
        auto buffer=device.create_buffer(b);auto cmd=device.request_command_buffer();
        cmd->copy_image_to_buffer(*buffer,*result.image,0,{}, {w,h,1},0,0,{VK_IMAGE_ASPECT_COLOR_BIT,0,0,1});
        cmd->barrier(VK_PIPELINE_STAGE_2_COPY_BIT,VK_ACCESS_2_TRANSFER_WRITE_BIT,VK_PIPELINE_STAGE_2_HOST_BIT,VK_ACCESS_2_HOST_READ_BIT);
        Vulkan::Fence fence;device.submit(cmd,&fence);fence->wait();
        const auto *pixels=static_cast<const uint32_t*>(device.map_host_buffer(*buffer,Vulkan::MEMORY_ACCESS_READ_BIT));
        if(native.empty())native.assign(pixels,pixels+w*h);
        unsigned mixedWorld=0,uiErrors=0,worldPixels=0,uiPixels=0;
        for(unsigned y=35;y<205;++y)for(unsigned x=35;x<baseWidth-5;++x) {
            bool mixed=false;
            uint32_t first=pixels[size_t(y*scale)*w+x*scale]&0xffffff;
            for(unsigned sy=0;sy<scale;++sy)for(unsigned sx=0;sx<scale;++sx) {
                const auto color=pixels[size_t(y*scale+sy)*w+x*scale+sx]&0xffffff;
                mixed|=color!=first;
                if(x>=uiBoundary && color!=(native[y*baseWidth+x]&0xffffff))++uiErrors;
                worldPixels+=x<220 && color==0xff;uiPixels+=x>uiBoundary && color==0xff00;
            }
            if(x<220 && mixed)++mixedWorld;
        }
        std::printf("mixedWorld=%u uiErrors=%u worldPixels=%u uiPixels=%u\n",mixedWorld,uiErrors,worldPixels,uiPixels);std::fflush(stdout);
        assert(worldPixels && uiPixels && !uiErrors);
        assert(scale==1 || mixedWorld>100);
        device.unmap_host_buffer(*buffer,Vulkan::MEMORY_ACCESS_READ_BIT);device.next_frame_context();
        if(side) {
            const auto *canonical=static_cast<const uint8_t*>(gs.map_vram_read(0,4194304));
            if(canonicalNative.empty())canonicalNative.assign(canonical,canonical+4194304);
            else assert(std::memcmp(canonicalNative.data(),canonical,4194304)==0);
        }
        gs.flush();
        double shading=gs.get_accumulated_timestamps(TimestampType::Shading);
        double vsync=gs.get_accumulated_timestamps(TimestampType::VSync);
        std::printf("GPU scale=%u shading_ms=%.4f scanout_ms=%.4f\n",scale,(shading-previousShading)*1000,(vsync-previousVsync)*1000);
        previousShading=shading;previousVsync=vsync;
    }
    device.wait_idle();std::puts("PASS: all 8 scales, native UI, 8->1->8 live transitions");
}



