"""GPT6: read-only GS snapshot provenance probe; no debugger injection/writes."""
from pathlib import Path
import json,re,subprocess,sys,ctypes as c
from ctypes import wintypes as w
import numpy as np
root=Path(__file__).resolve().parents[2];build=root.parent/'PS2Recomp/out/build-clang'
work=root/'generated/side_live_gs_layout';work.mkdir(exist_ok=True)
gs=build/'_deps/parallel_gs-src/gs'
if sys.argv[1]=='layout':
    # Diagnostic-only copy changes C++ access control, not object layout.
    (work/'gs_interface.hpp').write_text((gs/'gs_interface.hpp').read_text().replace('private:','public:'))
    source=r'''
#include "gs_interface.hpp"
#include <cstdio>
int main(){using namespace ParallelGS;
 std::printf("{\"tracker\":%zu,\"registers\":%zu,\"ctx\":%zu,\"frame\":%zu,\"context_size\":%zu}\n",
 offsetof(GSInterface,tracker),offsetof(GSInterface,registers),offsetof(RegisterState,ctx),offsetof(ContextState,frame),sizeof(ContextState));}
'''
    (work/'layout.cpp').write_text(source)
    command=next(x['command'] for x in json.loads((build/'compile_commands.json').read_text()) if x['file'].endswith('gs_parallel_backend.cpp'))
    includes=[s.replace('\\\\','\\') for s in re.findall(r'-I(\S+)',command)]
    subprocess.run(['clang-cl','/nologo','/std:c++20','/EHsc','/DGRANITE_SHIPPING','/I'+str(work),*['/I'+x for x in includes],str(work/'layout.cpp'),'/Fo'+str(work/'layout.obj'),'/Fe'+str(work/'layout.exe')],check=True)
    result=subprocess.check_output([str(work/'layout.exe')],text=True)
    (work/'layout.json').write_text(result);print(result);raise SystemExit
layout=json.loads((work/'layout.json').read_text())
class MBI(c.Structure):
    _fields_=[('BaseAddress',c.c_void_p),('AllocationBase',c.c_void_p),('AllocationProtect',w.DWORD),('PartitionId',w.WORD),('RegionSize',c.c_size_t),('State',w.DWORD),('Protect',w.DWORD),('Type',w.DWORD)]
k=c.WinDLL('kernel32',use_last_error=True)
k.OpenProcess.argtypes=[w.DWORD,w.BOOL,w.DWORD];k.OpenProcess.restype=w.HANDLE
k.VirtualQueryEx.argtypes=[w.HANDLE,c.c_void_p,c.POINTER(MBI),c.c_size_t];k.VirtualQueryEx.restype=c.c_size_t
k.ReadProcessMemory.argtypes=[w.HANDLE,c.c_void_p,c.c_void_p,c.c_size_t,c.POINTER(c.c_size_t)]
k.CloseHandle.argtypes=[w.HANDLE]
handle=k.OpenProcess(0x410,False,int(sys.argv[1]))
if not handle:raise c.WinError(c.get_last_error())
def read(address,size):
    buffer=c.create_string_buffer(size);got=c.c_size_t()
    return buffer.raw[:got.value] if k.ReadProcessMemory(handle,address,buffer,size,c.byref(got)) else b''
found=[]
try:
    target=int(sys.argv[2],0) if len(sys.argv)>2 else None
    address=target or 0;info=MBI()
    while k.VirtualQueryEx(handle,address,c.byref(info),c.sizeof(info)):
        start=info.BaseAddress or 0;end=start+info.RegionSize
        if target:start=target;end=min(end,target+layout['registers']+192)
        if info.State==0x1000 and info.Type==0x20000 and info.Protect&0xFF in (4,0x40) and info.RegionSize<=256*1024*1024:
            for chunk in range(start,end,4*1024*1024):
                data=read(chunk,min(end-chunk,4*1024*1024));length=len(data)//8
                if not length:continue
                words=np.frombuffer(data[:length*8],dtype=np.uint64)
                expected=np.arange(length,dtype=np.uint64)*8+chunk-layout['tracker']
                for index in np.flatnonzero(words==expected):
                    obj=int(chunk+int(index)*8-layout['tracker'])
                    raw=read(obj,4)
                    if len(raw)!=4:continue
                    tbp=int.from_bytes(raw,'little')
                    if tbp not in (0xFFFFFFFF,0x3F00):continue
                    offset=layout['registers']+layout['ctx']+layout['frame']
                    frame=read(obj+offset,8)
                    if len(frame)!=8:continue
                    frame=int.from_bytes(frame,'little')
                    if (frame>>16)&63 not in (8,11):continue
                    import struct
                    ctx=read(obj+layout['registers']+layout['ctx'],96)
                    fields=('tex0','tex1','clamp','xyoffset','mip1','mip2','scissor','alpha','test','fba','frame','zbuf')
                    found.append({'object':hex(obj),'snapshot_tbp':hex(tbp),'frame':hex(frame),
                                  'context0':dict(zip(fields,map(hex,struct.unpack('<12Q',ctx)))) if len(ctx)==96 else {}})
        if target or end<=address:break
        address=end
finally:k.CloseHandle(handle)
result={'pid':int(sys.argv[1]),'candidates':found,'scope':'Read-only candidate validated by tracker self-reference, snapshot TBP and current main FRAME; no memory writes.'}
(work/'live.json').write_text(json.dumps(result,indent=2));print(json.dumps(result,indent=2))
