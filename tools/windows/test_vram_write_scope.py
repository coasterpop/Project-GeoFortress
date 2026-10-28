"""GPT6: verify actual host-page marking covers swizzle spill and VRAM wrap."""
from pathlib import Path
import subprocess

root=Path(__file__).resolve().parents[2]
source=(root.parent/'PS2Recomp/ps2xRuntime/src/lib/gs/gs_parallel_backend.cpp').read_text()
start=source.index('        using HostPages =')
end=source.index('        void commitHostPages',start)
names=['CT32','CT24','CT16','CT16S','T8','T4','T8H','T4HL','T4HH','Z32','Z24','Z16','Z16S']
values=[0,1,2,10,19,20,27,36,44,48,49,50,58]
preamble='#include <array>\n#include <cstddef>\n#include <cassert>\n#include <cstdio>\nconstexpr size_t VramSize=4194304;\n'
preamble+=''.join(f'constexpr unsigned GS_PSM_{n}={v};\n' for n,v in zip(names,values))
tests=r'''
int main() {
    const unsigned formats[][3]={{0,64,32},{1,64,32},{2,64,64},{10,64,64},
        {19,128,64},{20,128,128},{27,64,32},{36,64,32},{44,64,32},
        {48,64,32},{49,64,32},{50,64,64},{58,64,64}};
    for (const auto &f:formats) for (unsigned base: {0u,1u,31u,32u,3328u,16383u})
    for (unsigned bw: {1u,8u,63u}) for (unsigned x: {0u,63u,64u,127u,128u,511u,2047u})
    for (unsigned y: {0u,31u,32u,63u,64u,127u,128u,415u,2047u}) {
        HostPages pages{}; markHostPages(pages,f[0],base,bw,x,y);
        // Every possible swizzled block/column address is bounded here,
        // including nonzero base-block spill and 4 MiB address wrapping.
        const unsigned page=base/32+(y/f[2])*((bw*64)/f[1])+x/f[1];
        for(unsigned block=0;block<32;++block) for(unsigned column: {0u,255u}) {
            const unsigned byte=(page*8192+(base%32+block)*256+column)%VramSize;
            assert(pages[byte/8192]);
        }
        unsigned marked=0;for(bool p:pages)marked+=p;
        assert(marked==(base%32 ? 2u:1u));
    }
    HostPages clear{};
    for(unsigned y=0;y<416;++y)for(unsigned x=0;x<512;++x)
        markHostPages(clear,1,104*32,8,x,y);
    for(unsigned p=0;p<512;++p) assert(clear[p]==(p>=104 && p<208));
    puts("GPT6: host write page coverage: all13 formats, unaligned/wrapped addresses, separate512x416 framebuffer passed");
}
'''
work=root/'generated/vram_scope_test';work.mkdir(parents=True,exist_ok=True)
(work/'test.cpp').write_text(preamble+source[start:end]+tests)
subprocess.run(['clang-cl','/nologo','/std:c++20','/EHsc',str(work/'test.cpp'),'/Fe:'+str(work/'test.exe')],cwd=work,check=True)
subprocess.run([str(work/'test.exe')],check=True)
