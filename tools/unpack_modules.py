#!/usr/bin/env python3
"""Распаковывает MODULES.BIN Shining Force EXA в отдельные IRX.
Формат: u32 count, u32 total, 8 байт паддинга, затем count записей по 16 байт: (u32 0, u32 type, u32 offset, u32 size).
type 1 = IRX, type 3 = служебная запись."""
import struct, sys, os
src, out = sys.argv[1], sys.argv[2]
d = open(src, 'rb').read()
cnt, total = struct.unpack_from('<II', d, 0)
os.makedirs(out, exist_ok=True)
for i in range(cnt):
    z, typ, off, size = struct.unpack_from('<IIII', d, 16 + i*16)
    if typ != 1 or d[off:off+4] != b'\x7fELF':
        print(f'#{i}: type={typ} off={off:#x} size={size:#x} (skip)'); continue
    blob = d[off:off+size]
    # имя модуля из .iopmod: e_shoff -> секции; проще взять первую ASCII-строку после структуры iopmod
    name = None
    shoff, = struct.unpack_from('<I', blob, 0x20)
    shnum, shstrndx = struct.unpack_from('<HH', blob, 0x30)
    for s in range(shnum):
        sh = struct.unpack_from('<10I', blob, shoff + s*40)
        if sh[1] == 0x70000080:  # SHT_IOPMOD
            o = sh[4] + 0x1a
            name = blob[o:blob.index(b'\0', o)].decode('ascii', 'replace')
    fn = f'{i:02d}_{(name or "unknown").replace(" ", "_")}.irx'
    open(os.path.join(out, fn), 'wb').write(blob)
    print(f'#{i}: {fn} off={off:#x} size={size}')
