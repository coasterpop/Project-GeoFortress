"""GPT6: execute actual Warning geometry producers with bounded external state."""
from pathlib import Path
import subprocess,sys
root=Path(__file__).resolve().parents[2];work=root/'generated/side_warning_study';work.mkdir(exist_ok=True)
support=root/'generated/side_menu_study'
if not (support/'ps2_runtime.h').exists():
    raise RuntimeError('Run study_side_menu.py first under the VS environment')
(work/'ps2_runtime.h').write_text((support/'ps2_runtime.h').read_text().replace('float f[32]{};','float f[32]{},f_acc{};').replace('struct PS2Runtime {','''struct PS2Runtime {
 using RecompiledFunction=void(*)(uint8_t*,R5900Context*,PS2Runtime*);
 RecompiledFunction lookupFunction(uint32_t){return nullptr;}
 void registerFunction(uint32_t,RecompiledFunction){}
 bool eeCheckpointDue(){return false;}
'''))
(work/'game_overrides.h').write_text('#define PS2_REGISTER_GAME_OVERRIDE(...)\n')
(work/'ps2_runtime_macros.h').write_text((support/'ps2_runtime_macros.h').read_text()+'''
#define FAST_READ32(a) READ32(a)
#define FPU_CVT_W_S(a) int32_t(std::nearbyint(a))
#define FPU_SET_ACC(c,v) ((c)->f_acc=(v))
#define FPU_C_OLT_S(a,b) ((a)<(b))
''')
for name in ('ps2_recompiled_functions.h','ps2_recompiled_stubs.h','ps2_syscalls.h','ps2_stubs.h'):(work/name).write_text('// GPT6 bounded consumer\n')
source=r'''
#include <cstdio>
#include <vector>
#include <cassert>
#include "ps2_runtime.h"
#include "ps2_runtime_macros.h"
#include "POLICY"
#include "OVERRIDE"
FUNCTIONS
static unsigned captured=0,selected=0,unsupported=0;
static uint8_t beforeVertices[192];
static void consume(uint8_t*r,R5900Context*c,PS2Runtime*) {
 const unsigned p=uint32_t(c->regs[4]);
 for(unsigned i=0;i<4;++i) {
  const auto prior=int32_t(rd32(beforeVertices,i*48+32));
  const auto actual=int32_t(rd32(r,p+i*48+32));
  assert(actual==(SfexaSideWarning::caller(uint32_t(c->regs[31])) ? SfexaSideWarning::x(prior) : prior));
  for(unsigned byte=0;byte<48;++byte)if(byte<32 || byte>=36)assert(r[p+i*48+byte]==beforeVertices[i*48+byte]);
 }
}
bool PS2Runtime::dispatchGuestBranch(uint8_t*r,R5900Context*c,uint32_t target,uint32_t,uint32_t ret,GuestBranchKind,const char*) {
 switch(target) {
 case 0x1E3610:FUN_001e3610_0x1e3610(r,c,this);break;
 case 0x1E37A0:FUN_001e37a0_0x1e37a0(r,c,this);break;
 case 0x123BE0:std::memcpy(r+uint32_t(c->regs[4]),r+uint32_t(c->regs[5]),uint32_t(c->regs[6]));break;
 case 0x1E3460:c->f[0]=1.f;break;
 case 0x1B3B70:case 0x1D9D60:case 0x1B9030:c->regs[2]=0x500000;break;
 case 0x1A86E0:{
  const unsigned input=uint32_t(c->regs[4]);
  std::memcpy(beforeVertices,r+input,192);
  SfexaSideWarningOverride::draw(r,c,this);
  assert(std::memcmp(beforeVertices,r+input,192)==0);
  ++captured;
  if(SfexaSideWarning::caller(ret)) {
   ++selected;const unsigned p=uint32_t(c->regs[4]);
   for(unsigned i=0;i<4;++i) {
    const auto a=p+i*48;
    const auto rgb=(rd32(r,a+16)&255)|((rd32(r,a+20)&255)<<8)|((rd32(r,a+24)&255)<<16);
    if(!SfexaSideWarning::color(rgb)) {++unsupported;std::printf("unsupported caller=%x rgb=%06x\n",ret,rgb);}
   }
  }
  break;
 }
 case 0x198E40:case 0x199180:case 0x199560:case 0x1A5720:case 0x1A6470:case 0x1A7AC0:
 case 0x1A7B70:case 0x1A7F80:case 0x1A8540:case 0x1A8580:case 0x1ABF00:break;
 default:std::printf("unexpected consumer %x\n",target);throw target;
 }
 c->pc=ret;return true;
}
int main() {
 std::setvbuf(stdout,nullptr,_IONBF,0);
 SfexaSideWarningOverride::original=consume;
 for(unsigned phase:{0u,1u,15u,30u,60u}) {
  std::vector<uint8_t> r(32*1024*1024);R5900Context c{};PS2Runtime rt;
  c.pc=0x1E3930;c.regs[28]=0x457F70;c.regs[29]=0x1F00000;c.regs[31]=0xDEAD;
  wr32(r.data(),0x495C44,1);wr32(r.data(),0x495C40,1);
  wr32(r.data(),0x495C48,phase);wr32(r.data(),0x495C50,phase);
  FUN_001e3930_0x1e3930(r.data(),&c,&rt);
  std::printf("phase%u captured=%u selected=%u unsupported=%u\n",phase,captured,selected,unsupported);
 }
 assert(selected>0 && unsupported==0);
 std::puts("GPT6: actual Warning producer + production override: X changes only for selected callers; Y/ST/RGBA and input restoration pass; external camera/texture/state consumers mocked");
}
'''
includes='\n'.join('#include "'+(root/f'generated/FUN_{a:08x}_0x{a:x}.cpp').as_posix()+'"' for a in (0x1e3610,0x1e37a0,0x1e3930))
source=source.replace('FUNCTIONS',includes).replace('POLICY',(root/'overrides/sfexa_side_warning_policy.h').as_posix()).replace('OVERRIDE',(root/'overrides/sfexa_side_warning.cpp').as_posix())
(work/'study.cpp').write_text(source)
subprocess.run(['clang-cl','/nologo','/std:c++20','/EHsc','/I'+str(work),str(work/'study.cpp'),'/Fo'+str(work/'study.obj'),'/Fe'+str(work/'study.exe')],check=True)
result=subprocess.run([str(work/'study.exe')],capture_output=True,text=True)
(work/'result.txt').write_text(result.stdout+result.stderr);print(result.stdout+result.stderr);result.check_returncode()
