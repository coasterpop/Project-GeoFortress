"""GPT6: exercise the PCRTC adapter using captured EXA registers and exclusions."""
from pathlib import Path
import subprocess

root = Path(__file__).resolve().parents[2]
work = root / 'generated/pcsx2_scanout_test'
work.mkdir(parents=True,exist_ok=True)
source = r'''
#include <cassert>
#include <cstdio>
#include "HELPER"
int main(){
 const uint64_t a=0x19f9ff0204327cull,b=0x19f9ff0204227cull;
 auto run=[&](uint64_t mode,uint64_t fb2,uint64_t display2){return sfexaPcsx2Plan(0x7f23,mode,0x9068,fb2,a,display2);};
 auto p=run(1,0x9068,b);assert(p.active && p.width==512 && p.height==416);
 assert((p.pmode&3)==2 && (p.pmode&128)==0);
 assert(p.display1==p.display2 && ((p.display1>>12)&2047)==66);
 assert(!run(2,0x9068,b).active && !run(3,0x9068,b).active);
 const uint64_t progressive=440ull|(67ull<<12)|(1ull<<23)|(1023ull<<32)|(415ull<<44);
 auto q=sfexaPcsx2Plan(0x7f23,2,0x9068,0x9068,progressive,progressive+(1ull<<12));
 assert(q.active && q.width==512 && q.height==416 && q.display1==q.display2);
 assert(!run(1,0x9000,b).active);
 assert(!run(1,0x9068,a+(4ull<<12)).active);
 assert(!run(1,0x9068,b^1).active);
 assert(!sfexaPcsx2Plan(0x7f22,1,0x9068,0x9068,a,b).active);
 puts("GPT6: captured INT1/FFMD0 retains512x416; progressive DTV plus half-field/wrong-clock/different-source exclusions passed");
}
'''.replace('HELPER',(root / 'tools/windows/sfexa_pcsx2_scanout.h').as_posix())
(work / 'test.cpp').write_text(source)
subprocess.run(['clang-cl','/nologo','/std:c++20','/EHsc',str(work / 'test.cpp'),
                '/Fe:'+str(work / 'test.exe')],cwd=work,check=True)
subprocess.run([str(work / 'test.exe')],cwd=work,check=True)
