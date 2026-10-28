"""GPT6: verify source rows/columns survive the actual minimum-window policy."""
from pathlib import Path
import subprocess

root=Path(__file__).resolve().parents[2]
work=root/'generated/present_pixel_budget_test'
work.mkdir(parents=True,exist_ok=True)
source=r'''
#include "sfexa_present_size.h"
#include <set>
#include <cassert>
#include <cstdio>
int samples(int source,int output) {
    std::set<int> indices;
    for(int i=0;i<output;++i)indices.insert(int((i+0.5)*source/output));
    return int(indices.size());
}
int main() {
    assert(samples(416,360)==360); // captured640x448 desktop window in16:9
    struct Case {int w,h;float aspect;};
    for(auto c:{Case{512,416,16.f/9.f},Case{512,416,4.f/3.f},
                Case{640,448,16.f/9.f},Case{512,224,4.f/3.f}}) {
        auto minimum=sfexaPresentMinimum(float(c.w),float(c.h),c.aspect);
        const double displayWidth=double(c.h)*double(c.aspect);
        const double scale=std::min(minimum.width/displayWidth,double(minimum.height)/c.h);
        const int width=int(displayWidth*scale+1e-5),height=int(c.h*scale+1e-5);
        assert(samples(c.w,width)==c.w);assert(samples(c.h,height)==c.h);
    }
    assert(samples(416,540)==416); // new960x540 desktop output
    std::puts("GPT6: old window loses56rows; native minimum and960x540 retain all source rows/columns");
}
'''
(work/'test.cpp').write_text(source)
subprocess.run(['clang-cl','/nologo','/std:c++20','/EHsc',
    '/I'+str(root/'tools/windows'),str(work/'test.cpp'),'/Fe:'+str(work/'test.exe')],cwd=work,check=True)
subprocess.run([str(work/'test.exe')],cwd=work,check=True)
