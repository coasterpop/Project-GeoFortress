"""Keep 1x on the original shader path and avoid scaling the canonical guest mirror."""
def apply(vendor,edit,backend):
    edit(vendor/'gs_renderer.hpp',[
        ('void set_enable_timestamps(bool enable);', 'uint64_t get_sampling_storage_size() const { return buffers.gpu->get_create_info().size; }\n\tvoid set_enable_timestamps(bool enable);'),
        ('void invalidate_super_sampling_state(uint32_t sampling_rate_x_log2, uint32_t sampling_rate_y_log2);',
         'void resize_vram_for_sampling(unsigned samples);\n\tvoid invalidate_super_sampling_state(uint32_t sampling_rate_x_log2, uint32_t sampling_rate_y_log2);'),
    ])
    edit(vendor/'gs_interface.hpp',[
        ('void set_debug_mode(const DebugMode &mode);', 'uint64_t get_sampling_storage_size() const { return renderer.get_sampling_storage_size(); }\n\tvoid set_debug_mode(const DebugMode &mode);'),
    ])
    edit(vendor/'gs_renderer.cpp',[
        ('void GSRenderer::invalidate_super_sampling_state(', '''void GSRenderer::resize_vram_for_sampling(unsigned samples)
{
    if(!device || !buffers.gpu)return;
    const VkDeviceSize size=VkDeviceSize(vram_size)*2u*(samples>1 ? samples+2u : 1u);
    if(buffers.gpu->get_create_info().size==size)return;
    // All guest/host transfers have been submitted by GSInterface::flush().
    flush_submit(0);
    device->wait_idle();
    auto info=buffers.gpu->get_create_info();info.size=size;
    info.misc|=Vulkan::BUFFER_MISC_ZERO_INITIALIZE_BIT;
    auto replacement=device->create_buffer(info);
    auto cmd=device->request_command_buffer();
    cmd->copy_buffer(*replacement,0,*buffers.gpu,0,vram_size);
    cmd->barrier(VK_PIPELINE_STAGE_2_COPY_BIT,VK_ACCESS_2_TRANSFER_WRITE_BIT,
                 VK_PIPELINE_STAGE_ALL_COMMANDS_BIT,VK_ACCESS_MEMORY_READ_BIT|VK_ACCESS_MEMORY_WRITE_BIT);
    Vulkan::Fence fence;device->submit(cmd,&fence);fence->wait();
    const bool unified=buffers.cpu==buffers.gpu;
    buffers.gpu=std::move(replacement);
    if(unified)buffers.cpu=buffers.gpu;
    flush_slab_cache();
}

void GSRenderer::invalidate_super_sampling_state('''),
    ])
    edit(vendor/'gs_interface.cpp',[
        ('\trenderer.invalidate_super_sampling_state(sampling_rate_x_log2, sampling_rate_y_log2);', '''    flush();
    renderer.resize_vram_for_sampling(unsigned(super_sampling));
    tracker.invalidate_texture_cache(render_pass.clut_instance);
    clobber_register_state();
\trenderer.invalidate_super_sampling_state(sampling_rate_x_log2, sampling_rate_y_log2);'''),
        ('\t\t\tpass.z_sensitive = inst.z_sensitive;', '''            // The canonical 4 MiB mirror is consumed by guest transfers at native density.
            // Only the independent expanded host surfaces need high-resolution samples.
            if(SfexaSideRaster::enabled() && inst.frame.desc.FBP<512) {
                pass.sampling_rate_x_log2=0;pass.sampling_rate_y_log2=0;
            }
\t\t\tpass.z_sensitive = inst.z_sensitive;'''),
    ])
    edit(backend,[
        ('detailOptions.dynamic_super_sampling=true;', 'detailOptions.dynamic_super_sampling=false; // Allocate samples on demand; 1x has no SS reference path.'),
    ])
