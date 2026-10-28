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
d = (root / 'game/SLUS_215.67').read_bytes()
ph = struct.unpack_from('<I', d, 28)[0]
_, off, base, _, _ = struct.unpack_from('<5I', d, ph)
sig = d[off + 8:off + 40]
h = k.OpenProcess(0x410, False, int(sys.argv[1]))
if not h:
    raise c.WinError(c.get_last_error())

def read(addr, size):
    buf = c.create_string_buffer(size)
    got = c.c_size_t()
    if not k.ReadProcessMemory(h, addr, buf, size, c.byref(got)):
        return b''
    return buf.raw[:got.value]

try:
    addr = 0
    info = MBI()
    while k.VirtualQueryEx(h, addr, c.byref(info), c.sizeof(info)):
        start = info.BaseAddress or 0
        end = start + info.RegionSize
        if info.State == 0x1000 and not (info.Protect & 0x101) and info.RegionSize >= 0x100000:
            probe = read(start + base, 0x10000)
            pos = probe.find(sig)
            if pos >= 0:
                ram_base = start + pos - 8
                ram = read(ram_base, 0x2000000)
                if len(ram) == 0x2000000:
                    dest = pathlib.Path(sys.argv[2])
                    dest.write_bytes(ram)
                    print(f'EE RAM {ram_base:#x} -> {dest}')
                    for a in (0x495800, 0x451234, 0x451268, 0x4c4dc4, 0x493a00):
                        print(f'{a:08x}: {struct.unpack_from("<I", ram, a)[0]:08x}')
                    if '--vif-state' in sys.argv:
                        # Offsets from inspect_memory_layout.py with this build's compiler flags.
                        needle = struct.pack('<Q', ram_base)
                        scan_addr = 0
                        mbi = MBI()
                        while k.VirtualQueryEx(h, scan_addr, c.byref(mbi), c.sizeof(mbi)):
                            block_start = mbi.BaseAddress or 0
                            block_end = block_start + mbi.RegionSize
                            if mbi.State == 0x1000 and mbi.Protect in (4, 8, 0x40, 0x80) and mbi.RegionSize <= 0x4000000:
                                blob = read(block_start, mbi.RegionSize)
                                found = blob.find(needle)
                                while found >= 0:
                                    obj = read(block_start + found, 1888)
                                    if len(obj) == 1888:
                                        lo, hi, done, remaining = struct.unpack_from('<QQII', obj, 1128)
                                        print(f'candidate {block_start+found:#x}: cut={lo:016x}/{hi:016x} done={done} remaining={remaining} stalled={obj[1385]} regs={obj[404:468].hex()}')
                                        if obj[1385] == 1:
                                            begin, finish, capacity = struct.unpack_from('<QQQ', obj, 1392)
                                            held = read(begin, min(finish - begin, 256)) if finish >= begin else b''
                                            print(f'held bytes={finish-begin} first={held.hex()}')
                                    found = blob.find(needle, found + 8)
                            if block_end <= scan_addr:
                                break
                            scan_addr = block_end
                    break
        if end <= addr:
            break
        addr = end
    else:
        raise RuntimeError('EE RAM allocation not found')
finally:
    k.CloseHandle(h)


