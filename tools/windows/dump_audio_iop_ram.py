"""GPT6: read-only IOP snapshot, signature valid for the current SNDF load address only."""
"""Read-only snapshot of a live runner's EE RAM; no guest/host memory writes."""
import ctypes as c
from ctypes import wintypes as w
import pathlib
import struct
import sys

class MBI(c.Structure):
    _fields_ = [('BaseAddress', c.c_void_p), ('AllocationBase', c.c_void_p),
                ('AllocationProtect', w.DWORD), ('PartitionId', w.WORD),
                ('RegionSize', c.c_size_t), ('State', w.DWORD),
                ('Protect', w.DWORD), ('Type', w.DWORD)]

k = c.WinDLL('kernel32', use_last_error=True)
k.OpenProcess.argtypes = [w.DWORD, w.BOOL, w.DWORD]
k.OpenProcess.restype = w.HANDLE
k.VirtualQueryEx.argtypes = [w.HANDLE, c.c_void_p, c.POINTER(MBI), c.c_size_t]
k.VirtualQueryEx.restype = c.c_size_t
k.ReadProcessMemory.argtypes = [w.HANDLE, c.c_void_p, c.c_void_p, c.c_size_t, c.POINTER(c.c_size_t)]
k.CloseHandle.argtypes = [w.HANDLE]
root = pathlib.Path(__file__).resolve().parents[2]
d = (root / 'generated/audio_modules/10_SNDF_Driver.irx').read_bytes()
base = 0xd2670
sig = d[0xa0+0xbd70:0xa0+0xbd70+16]
h = k.OpenProcess(0x410, False, int(sys.argv[1]))
if not h: raise c.WinError(c.get_last_error())
def read(addr, size):
    buf=c.create_string_buffer(size); got=c.c_size_t()
    if not k.ReadProcessMemory(h,addr,buf,size,c.byref(got)): return b''
    return buf.raw[:got.value]
try:
    addr=0; info=MBI()
    while k.VirtualQueryEx(h,addr,c.byref(info),c.sizeof(info)):
        start=info.BaseAddress or 0; end=start+info.RegionSize
        if info.State==0x1000 and not(info.Protect & 0x101) and info.RegionSize>=0x200000:
            probe=read(start+base,min(0x20000,info.RegionSize-base))
            pos=probe.find(sig)
            if pos>=0:
                ram_base=start+pos
                ram=read(ram_base,0x200000)
                if len(ram)==0x200000 and ram[base:base+len(sig)]==sig:
                    pathlib.Path(sys.argv[2]).write_bytes(ram)
                    print(f'IOP RAM {ram_base:#x} -> {sys.argv[2]}'); break
        if end<=addr: break
        addr=end
    else: raise RuntimeError('IOP RAM allocation not found')
finally: k.CloseHandle(h)
