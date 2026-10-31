"""Compile the real override against a small dispatcher double.

Tests continuation/register handling and exclusion rules, not DMA emulation.
Run inside vcvars64; ELF replay separately tests the real game destructor.
"""
from pathlib import Path
import subprocess

root = Path(__file__).resolve().parents[2]
work = root / 'generated' / 'portrait_pressure_test'
work.mkdir(parents=True, exist_ok=True)
(work / 'ps2_runtime.h').write_text(r'''
#pragma once
#include <cstdint>
#include <map>
struct R5900Context { uint64_t regs[32]{}; uint32_t pc{}; };
struct Memory { uint32_t busy{}; uint32_t readIORegister(uint32_t) { return busy; } void processPendingTransfers() {} };
struct PS2Runtime {
 using RecompiledFunction = void (*)(uint8_t *, R5900Context *, PS2Runtime *);
 std::map<uint32_t, RecompiledFunction> funcs; Memory mem;
 RecompiledFunction lookupFunction(uint32_t a) { return funcs[a]; }
 bool registerFunction(uint32_t a, RecompiledFunction f) { funcs[a]=f; return true; }
 Memory &memory() { return mem; }
};
''')
(work / 'ps2_runtime_macros.h').write_text(r'''
#pragma once
#include <cstring>
inline uint32_t rd(uint8_t *r, uint32_t a) { uint32_t v; std::memcpy(&v,r+a,4); return v; }
inline void wr(uint8_t *r, uint32_t a, uint32_t v) { std::memcpy(r+a,&v,4); }
#define FAST_READ32(a) rd(rdram,a)
#define FAST_WRITE32(a,v) wr(rdram,a,v)
#define GPR_U32(c,n) (uint32_t((c)->regs[n]))
#define SET_GPR_U32(c,n,v) ((c)->regs[n]=uint32_t(v))
''')
(work / 'game_overrides.h').write_text('#define PS2_REGISTER_GAME_OVERRIDE(...)\n')
source = r'''
#include <cassert>
#include <vector>
#include "OVERRIDE_PATH"
using namespace SfexaPortraitPressure;
uint32_t base=0x800000, cache=0x42a8f0;
int allocations=0, destructions=0; bool yieldDestructor=false;
void alloc(uint8_t *, R5900Context *c, PS2Runtime *) {
 ++allocations; assert(c->regs[5]==4096); assert(c->regs[6]==0x46554249);
 assert(c->regs[12]==0x1234); c->regs[2]=base+64; c->pc=uint32_t(c->regs[31]);
}
void destroy(uint8_t *r, R5900Context *c, PS2Runtime *) {
 ++destructions; wr(r,uint32_t(c->regs[4])+12,0xffffffff);
 if (yieldDestructor) { c->pc=0x2011e0; return; }
 wr(r,base,0); c->regs[12]=999; c->pc=uint32_t(c->regs[31]);
}
R5900Context context(uint32_t sp=0x1fff000) {
 R5900Context c{}; c.pc=allocAddress; c.regs[4]=heapAddress; c.regs[5]=4096;
 c.regs[6]=0x46554249; c.regs[12]=0x1234; c.regs[29]=sp; c.regs[31]=0x12345678; return c;
}
void setup(uint8_t *r, PS2Runtime &rt) {
 std::memset(r,0,32*1024*1024); allocations=destructions=0; yieldDestructor=false;
 rt.mem.busy=0; rt.funcs[allocAddress]=alloc; rt.funcs[0x2011c0]=destroy;
 applyPortraitPressure(rt);
 wr(r,heapAddress,base); wr(r,heapAddress+4,0x2000); wr(r,heapAddress+8,base);
 wr(r,heapAddress+12,base); wr(r,heapAddress+16,64);
 wr(r,base,0x46554249); wr(r,base+4,0x1fc0);
 wr(r,cache+12,3); wr(r,cache+24,1);
}
int main() {
 std::vector<uint8_t> ram(32*1024*1024); auto *r=ram.data(); PS2Runtime rt;
 setup(r,rt); auto a=context(); allocateWithPressure(r,&a,&rt);
 assert(allocations==1 && destructions==1 && a.pc==0x12345678 && a.regs[12]==0x1234 && pending.empty());
 setup(r,rt); a=context(); yieldDestructor=true; allocateWithPressure(r,&a,&rt);
 assert(allocations==0 && pending.size()==1);
 wr(r,base,0); a.regs[12]=999; a.pc=returnPad; finishRetirement(r,&a,&rt);
 assert(allocations==1 && a.pc==0x12345678 && a.regs[12]==0x1234 && pending.empty());
 // Interleaved EE contexts return in non-LIFO order.
 setup(r,rt); a=context(); auto b=context(0x1ffe000); yieldDestructor=true;
 allocateWithPressure(r,&a,&rt); wr(r,cache+28+12,4); wr(r,cache+28+24,1);
 allocateWithPressure(r,&b,&rt); assert(pending.size()==2);
 wr(r,base,0); a.pc=returnPad; finishRetirement(r,&a,&rt);
 b.pc=returnPad; finishRetirement(r,&b,&rt);
 assert(allocations==2 && destructions==2 && pending.empty());
 for (int exclusion=0; exclusion<4; ++exclusion) {
  setup(r,rt); a=context();
  if (exclusion==0) wr(r,cache+8,1); // live portrait
  if (exclusion==1) wr(r,cache+24,0); // not scheduled for retirement
  if (exclusion==2) rt.mem.busy=0x100; // DMA still reads RAM
  if (exclusion==3) wr(r,base+12,base); // corrupt cyclic chain
  bool threw=false; try { allocateWithPressure(r,&a,&rt); } catch (const std::runtime_error &) { threw=true; }
  assert(threw && allocations==0 && destructions==0);
 }
 // Any scheduled unused portrait qualifies; the one nearest to its end goes first.
 setup(r,rt); a=context(); wr(r,cache+24,3); wr(r,cache+28+12,4); wr(r,cache+28+24,2);
 yieldDestructor=true; allocateWithPressure(r,&a,&rt);
 assert(pending.size()==1 && pending[0].portrait==cache+28 && rd(r,cache+28+24)==0 && rd(r,cache+24)==3);
 setup(r,rt); a=context(); wr(r,base,0); allocateWithPressure(r,&a,&rt);
 assert(allocations==1 && destructions==0); // normal allocation unchanged
 setup(r,rt); a=context(); a.regs[4]=0x1234; allocateWithPressure(r,&a,&rt);
 assert(allocations==1 && destructions==0); // another heap unchanged
 // Capture before a failed recovery, exactly once, without changing guest RAM.
 setup(r,rt); a=context(); wr(r,cache+8,1);
 _putenv_s("PS2X_BUFFER_HEAP_CAPTURE", "PRESSURE_CAPTURE_PATH");
 bool stopped=false; try { allocateWithPressure(r,&a,&rt); }
 catch (const std::runtime_error &) { stopped=true; }
 assert(stopped && pressureCaptured);
 FILE *shot=std::fopen("PRESSURE_CAPTURE_PATH.pressure.bin", "rb"); assert(shot);
 std::vector<uint8_t> copy(ram.size());
 assert(std::fread(copy.data(),1,copy.size(),shot)==copy.size());
 assert(std::fgetc(shot)==EOF); std::fclose(shot); assert(copy==ram);
 wr(r,cache+8,2);
 try { allocateWithPressure(r,&a,&rt); } catch (const std::runtime_error &) {}
 shot=std::fopen("PRESSURE_CAPTURE_PATH.pressure.bin", "rb"); assert(shot);
 assert(std::fread(copy.data(),1,copy.size(),shot)==copy.size()); std::fclose(shot);
 assert(rd(copy.data(),cache+8)==1 && rd(r,cache+8)==2);
 _putenv_s("PS2X_BUFFER_HEAP_CAPTURE", "");
 std::puts("portrait pressure: synchronous/yield/interleaved returns and 6 exclusions passed");
}
'''.replace('OVERRIDE_PATH', (root / 'overrides' / 'sfexa_portrait_pressure.cpp').as_posix()).replace(
    'PRESSURE_CAPTURE_PATH', (work / 'capture_test').as_posix())
(work / 'test.cpp').write_text(source)
exe = work / 'test.exe'
subprocess.run(['clang-cl', '/nologo', '/EHsc', '/std:c++17', '/I' + str(work),
                str(work / 'test.cpp'), '/Fe:' + str(exe), '/Fo:' + str(work / 'test.obj')], check=True)
subprocess.run([str(exe)], check=True)
