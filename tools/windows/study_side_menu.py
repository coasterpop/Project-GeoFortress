"""GPT6: execute translated menu snapshot math with bounded external consumers."""
from pathlib import Path
import subprocess
import sys

root=Path(__file__).resolve().parents[2]
camera=root/'generated/production_camera_fixture/support'
if not (camera/'ps2_runtime_macros.h').exists():
    raise RuntimeError('Local camera test headers missing from production_camera_fixture/support')
work=root/'generated/side_menu_study';work.mkdir(exist_ok=True)
header=(camera/'ps2_runtime.h').read_text().split('struct PS2Runtime {')[0]
header+='''struct PS2Runtime {
 enum class GuestBranchKind { DirectCall, Return };
 bool dispatchGuestBranch(uint8_t*,R5900Context*,uint32_t,uint32_t,uint32_t,GuestBranchKind,const char*);
};
'''
(work/'ps2_runtime.h').write_text(header)
macros=(camera/'ps2_runtime_macros.h').read_text()+'''
#define READ8(a) (rdram[(a)])
#define WRITE8(a,v) (rdram[(a)]=uint8_t(v))
#define SET_GPR_ZE32(c,n,v) ((c)->regs[n]=uint32_t(v))
#define SLL32(a,b) (uint32_t(a)<<(b))
#define GPR_S64(c,n) int64_t((c)->regs[n])
#define SET_GPR_S64(c,n,v) ((c)->regs[n]=uint64_t(v))
#define READ16(a) uint16_t(rdram[(a)] | (uint16_t(rdram[(a)+1])<<8))
#define WRITE16(a,v) do { uint16_t w=(v); std::memcpy(rdram+(a),&w,2); } while(0)
#define GPR_S32(c,n) int32_t((c)->regs[n])
#define SRL32(a,b) (uint32_t(a)>>(b))
#define SRA32(a,b) (int32_t(a)>>(b))
inline WideRegister PS2_PCPYLD(WideRegister a,WideRegister b) {return {b.lo,a.lo};}
'''
(work/'ps2_runtime_macros.h').write_text(macros)
for name in ('ps2_recompiled_functions.h','ps2_recompiled_stubs.h','ps2_syscalls.h','ps2_stubs.h'):
    (work/name).write_text('// GPT6: bounded offline consumer\n')
source=r'''
#include <cstdio>
#include <vector>
#include <cassert>
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "FUNCTION"
#include "TEXTURE_FUNCTION"
#include "FRAME_FUNCTION"
static unsigned quads=0;
bool PS2Runtime::dispatchGuestBranch(uint8_t*r,R5900Context*c,uint32_t target,uint32_t,uint32_t ret,GuestBranchKind,const char*) {
 switch(target) {
 case 0x1A24E0:wr64(r,uint32_t(c->regs[4]),0x1080068);break;
 case 0x28A100:FUN_0028a100_0x28a100(r,c,this);break;
 case 0x19C8B0:c->regs[2]=0x3F00;break;
 case 0x1A2580:{
  const auto frame=rd64(r,uint32_t(c->regs[5]));
  std::printf("actual target descriptor FRAME=%llx PSM=%u BW=%u\n",(unsigned long long)frame,unsigned((frame>>24)&63),unsigned((frame>>16)&63));
  assert(frame==0x201f8 || frame==0x1080068);break;
 }
 case 0x1A7E00:FUN_001a7e00_0x1a7e00(r,c,this);break;
 case 0x1A7F70:c->regs[2]=0x1E00000;break;
 case 0x12FA70:{
  const auto tex=rd64(r,uint32_t(c->regs[4])+8);
  std::printf("actual1A7E00 TEX0=%llx TBP=%u BW=%u PSM=%u TW=%u TH=%u\n",(unsigned long long)tex,unsigned(tex&16383),unsigned((tex>>14)&63),unsigned((tex>>20)&63),unsigned((tex>>26)&15),unsigned((tex>>30)&15));
  assert((tex&16383)==104*32 && ((tex>>14)&63)==8 && ((tex>>26)&15)==9 && ((tex>>30)&15)==9);
  break;
 }
 case 0x1A7DE0:case 0x198E40:case 0x1A8540:case 0x1A8580:case 0x1995F0:break;
 case 0x1A8780:
  ++quads;std::puts("sprite consumer1A8780, two48-byte vertices:");
  for(unsigned i=0;i<2;++i) {
   const unsigned address=uint32_t(c->regs[4])+i*48;
   float s,t;std::memcpy(&s,r+address,4);std::memcpy(&t,r+address+4,4);
   const auto x=int32_t(rd32(r,address+32)),y=int32_t(rd32(r,address+36));
   std::printf("vertex%u sourceUV=%.3f,%.3f destination=%.3f,%.3f\n",i,s*512,t*512,float(x-28672)/16,float(y-29440)/16);
   assert(x==28672+int(i)*2048 && y==29440+int(i)*2048);
  }
  break;
 default:std::printf("unexpected consumer %x\n",target);throw target;
 }
 c->pc=ret;return true;
}
int main() {
 std::setvbuf(stdout,nullptr,_IONBF,0);
 std::vector<uint8_t> memory(32*1024*1024);R5900Context c{};PS2Runtime runtime;
 c.regs[28]=0x457F70;c.regs[29]=0x1F00000;c.regs[31]=0xDEAD;
 for(unsigned i=0;i<4;++i)memory[0x450B80+i]=128;
 FUN_0028bca0_0x28bca0(memory.data(),&c,&runtime);
 assert(quads==1);std::puts("GPT6: actual28BCA0 coordinate builder executed; external consumers are bounded stubs");
}
'''.replace('FRAME_FUNCTION',(root/'generated/FUN_0028a100_0x28a100.cpp').as_posix()).replace('TEXTURE_FUNCTION',(root/'generated/FUN_001a7e00_0x1a7e00.cpp').as_posix()).replace('FUNCTION',(root/'generated/FUN_0028bca0_0x28bca0.cpp').as_posix())
(work/'study.cpp').write_text(source)
subprocess.run(['clang-cl','/nologo','/std:c++20','/EHsc','/I'+str(work),str(work/'study.cpp'),
                '/Fo'+str(work/'study.obj'),'/Fe'+str(work/'study.exe')],check=True)
result=subprocess.run([str(work/'study.exe')],capture_output=True,text=True)
(work/'result.txt').write_text(result.stdout);print(result.stdout)
if result.stderr:print(result.stderr)
result.check_returncode()
