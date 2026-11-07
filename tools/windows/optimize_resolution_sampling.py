"""Only shade the subpixels actually used by an integer resolution multiplier."""
def apply(vendor,edit):
    edit(vendor/'gs_renderer.hpp',[
        ('void set_enable_timestamps(bool enable);','void set_enable_timestamps(bool enable);\n    void set_native_resolution_scale(unsigned value) { native_resolution_scale=value; }'),
        ('bool enable_timestamps', 'unsigned native_resolution_scale=0;\n\tbool enable_timestamps'),
    ])
    edit(vendor/'gs_interface.hpp',[
        ('void set_debug_mode(const DebugMode &mode);', 'void set_native_resolution_scale(unsigned value) { renderer.set_native_resolution_scale(value); }\n\tvoid set_debug_mode(const DebugMode &mode);'),
    ])
    edit(vendor/'shaders/data_structures.h',[
        ('uint fb_index_depth_offset;','uint fb_index_depth_offset;\n    uint native_resolution_scale;\n    uint subpixel_mask;'),
    ])
    edit(vendor/'gs_renderer.cpp',[
        ('uint32_t sampling_rate_y_log2, bool nearest)', 'uint32_t sampling_rate_y_log2, bool nearest, unsigned native_scale)'),
        ('// Rescale sampling points to grid.','''// Exclude unused storage-grid positions from texture sampling too. Layer IDs stay stable.
    unsigned mask=0,dimension=1u<<sampling_rate_y_log2;
    const unsigned scale=native_scale && sampling_rate_x_log2==sampling_rate_y_log2 ? std::min(native_scale,dimension) : dimension;
    for(unsigned i=0;i<scale;++i)mask|=1u<<((2*i+1)*dimension/(2*scale));
    for(int i=0;i<num_sample_points;++i)
        if(!(mask&(1u<<sample_points[i].x)) || !(mask&(1u<<sample_points[i].y)))sample_points[i]=ivec2(100000);
\t// Rescale sampling points to grid.'''),
        ('sampling_rate_x_log2, sampling_rate_y_log2, false);', 'sampling_rate_x_log2, sampling_rate_y_log2, false, native_resolution_scale);'),
        ('sampling_rate_x_log2, sampling_rate_y_log2, true);', 'sampling_rate_x_log2, sampling_rate_y_log2, true, native_resolution_scale);'),
        ('ShadingDescriptor push = {','''const unsigned dimension=1u<<inst.sampling_rate_y_log2;
    const unsigned native_scale=std::min(dimension,native_resolution_scale ? native_resolution_scale : dimension);
    unsigned subpixel_mask=0;
    for(unsigned i=0;i<native_scale;++i)subpixel_mask|=1u<<((2*i+1)*dimension/(2*native_scale));
    ShadingDescriptor push = {'''),
        ('0, // Offset filled in later.', '0, // Offset filled in later.\n        native_scale, subpixel_mask,'),
    ])
    path=vendor/'shaders/ubershader.comp'
    text=path.read_text()
    if 'bool native_sample_active()' not in text:
        text=text.replace('bool ballot_reduce_broadcast(bool value)', '''bool native_sample_active() {
    if(!SUPER_SAMPLE)return true;
    uvec2 sub=uvec2(tile.fb_pixel)&uint(NUM_SAMPLES_Y-1);
    return ((registers.subpixel_mask>>sub.x)&(registers.subpixel_mask>>sub.y)&1u)!=0u;
}

bool ballot_reduce_broadcast(bool value)''')
        # shade_early runs for all lanes; inactive lanes never issue texture/blend/depth work.
        text=text.replace('res.request.coverage = evaluate_coverage(prim, raster_fb_pixel, i, j,',
            'res.request.coverage = evaluate_coverage(prim, raster_fb_pixel, i, j,')
        anchor='res.request.multisample, state_is_line(prim_state), SAMPLING_RATE_DIM_LOG2);'
        assert text.count(anchor)==1
        text=text.replace(anchor,anchor+'\n    if(!native_sample_active())res.request.coverage=0;')
        text=text.replace('super_sample_required_color = first_fb_color != fb_color;',
            'super_sample_required_color = native_sample_active() && first_fb_color != fb_color;')
        text=text.replace('super_sample_required_depth = subgroupShuffle(fb_depth, gl_SubgroupInvocationID & ~(NUM_SAMPLES - 1)) != fb_depth;',
            'super_sample_required_depth = native_sample_active() && subgroupShuffle(fb_depth, gl_SubgroupInvocationID & ~(NUM_SAMPLES - 1)) != fb_depth;')
        text=text.replace('vec4 fb_color_float = unpackUnorm4x8(fb_color);\n\t\t\t\tif (NUM_SAMPLES >= 16)',
            'vec4 fb_color_float = native_sample_active() ? unpackUnorm4x8(fb_color) : vec4(0.0);\n\t\t\t\tif (NUM_SAMPLES >= 16)')
        text=text.replace('fb_color_float /= float(NUM_SAMPLES);',
            'fb_color_float /= float(registers.native_resolution_scale*registers.native_resolution_scale);')
        text=text.replace('// Minimum resolve for Z.',
            'if(!native_sample_active())fb_depth=0xffffffffu;\n\t\t\t// Minimum resolve for Z.')
    if 'shared vec4 dense_sum[16];' not in text:
        text=text.replace('shared uint dense_color[64],dense_depth[64],dense_dirty[64];',
            'shared uint dense_color[64],dense_depth[64],dense_dirty[64];\nshared vec4 dense_sum[16];\nshared uint dense_min[16],dense_flags[16];')
    start=text.index('\n    if(NUM_SAMPLES==64) {',text.index('void end_tile()'))
    end=text.index('\n\tif (SUPER_SAMPLE && NUM_SAMPLES!=64)',start)
    text=text[:start]+'''
    if(NUM_SAMPLES==64) {
        uint id=gl_LocalInvocationIndex;
        bool sample_active=native_sample_active();
        dense_color[id]=fb_color; dense_depth[id]=fb_depth;
        barrier();
        vec4 partial_sum=subgroupAdd(sample_active ? unpackUnorm4x8(fb_color) : vec4(0.0));
        uint partial_min=subgroupMin(sample_active ? fb_depth : 0xffffffffu);
        uint partial_flags=subgroupOr(sample_active ? uint(fb_color_dirty)|(uint(fb_depth_dirty)<<1u) : 0u);
        partial_flags|=uint(subgroupAny(sample_active && fb_color!=dense_color[0]))<<2u;
        partial_flags|=uint(subgroupAny(sample_active && fb_depth!=dense_depth[0]))<<3u;
        if(subgroupElect()) {
            dense_sum[gl_SubgroupID]=partial_sum;
            dense_min[gl_SubgroupID]=partial_min;
            dense_flags[gl_SubgroupID]=partial_flags;
        }
        barrier();
        vec4 sum=vec4(0.0);uint min_z=0xffffffffu,flags=0u;
        for(uint i=0u;i<gl_NumSubgroups;++i) {
            sum+=dense_sum[i];min_z=min(min_z,dense_min[i]);flags|=dense_flags[i];
        }
        super_sample_required_color=(flags&4u)!=0u || registers.color_preserve_samples!=0u;
        super_sample_required_depth=(flags&8u)!=0u;
        fb_color_dirty=(flags&1u)!=0u;fb_depth_dirty=(flags&2u)!=0u;
        if(sample_active && fb_color_dirty && super_sample_required_color) {
            if(is_fb_16bit)vram16.data[tile.fb_index+(id+2u)*VRAM_SIZE_16]=uint16_t(rgba32_to_rgba16(fb_color));
            else vram32.data[tile.fb_index+(id+2u)*VRAM_SIZE_32]=fb_color;
        }
        if(sample_active && Z_SENSITIVE && fb_depth_dirty && super_sample_required_depth) {
            if(is_zb_16bit)vram16.data[tile.fb_index_depth+(id+2u)*VRAM_SIZE_16]=uint16_t(fb_depth);
            else vram32.data[tile.fb_index_depth+(id+2u)*VRAM_SIZE_32]=fb_depth;
        }
        fb_color=registers.color_preserve_samples!=0u ? dense_color[0] : packUnorm4x8(sum/float(registers.native_resolution_scale*registers.native_resolution_scale));
        fb_depth=min_z;
    }
''' +text[end:]
    path.write_text(text,encoding='utf-8',newline='\n')

