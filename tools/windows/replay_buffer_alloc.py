"""GPT6: replay the original ELF's small buffer allocator, without a runner.

Only the integer instructions used by 0x1A13E0..0x1A1650 are supported.
An unsupported instruction aborts; this is not a general EE emulator.
All writes affect an in-memory copy of the snapshot only.
"""
import argparse
import json
import struct
from pathlib import Path

MASK = 0x1FFFFFF
U64 = (1 << 64) - 1


def signed32(v):
    v &= 0xFFFFFFFF
    return v - (1 << 32) if v & 0x80000000 else v


def replay(snapshot, elf, request, exhaust=False):
    ram = bytearray(snapshot.read_bytes())
    if len(ram) != MASK + 1:
        raise ValueError('Expected 32 MiB RAM')
    if exhaust:
        # Controlled fault injection into this disposable copy, never the live game.
        block = struct.unpack_from('<I', ram, 0x493648)[0]
        seen = set()
        while block:
            if block in seen or not 0x89BE80 <= block < 0xC1BE80:
                raise ValueError('Cannot exhaust an already damaged heap')
            seen.add(block)
            if struct.unpack_from('<I', ram, block)[0] == 0:
                struct.pack_into('<I', ram, block, 0x54534554)
            block = struct.unpack_from('<I', ram, block + 12)[0]
    image = elf.read_bytes()
    phoff = struct.unpack_from('<I', image, 28)[0]
    phsize, phcount = struct.unpack_from('<HH', image, 42)
    code = {}
    for i in range(phcount):
        typ, off, addr, _, size = struct.unpack_from('<5I', image, phoff + i * phsize)
        if typ == 1:
            for p in range(0x1A13E0, 0x1A1654, 4):
                if addr <= p < addr + size:
                    code[p] = struct.unpack_from('<I', image, off + p - addr)[0]
    regs = [0] * 32
    regs[4:7] = [0x493640, request, 0x46554249]
    regs[29] = 0x1FFF000
    regs[31] = 0xFFFFFFFC
    pc, pending = 0x1A15F0, None
    writes = []
    for steps in range(100000):
        if pc == 0xFFFFFFFC:
            return {'request': hex(request), 'return': hex(regs[2] & 0xFFFFFFFF),
                    'head_before': hex(struct.unpack_from('<I', snapshot.read_bytes(), 0x493648)[0]),
                    'head_after': hex(struct.unpack_from('<I', ram, 0x493648)[0]),
                    'steps': steps, 'writes_below_heap': writes[:12]}
        ins = code[pc]
        op, rs, rt, rd, fn = ins >> 26, (ins >> 21) & 31, (ins >> 16) & 31, (ins >> 11) & 31, ins & 63
        imm = ins & 65535
        simm = imm - 65536 if imm & 32768 else imm
        branch = None
        annul = False
        def put(r, v):
            if r:
                regs[r] = v & U64
        if ins == 0:
            pass
        elif op == 0 and fn in (0x21, 0x23, 0x24, 0x27, 0x2B, 0x2D, 8):
            a, b = regs[rs], regs[rt]
            if fn == 0x21: put(rd, signed32(a + b))
            elif fn == 0x23: put(rd, signed32(a - b))
            elif fn == 0x24: put(rd, a & b)
            elif fn == 0x27: put(rd, ~(a | b))
            elif fn == 0x2B: put(rd, int(a < b))
            elif fn == 0x2D: put(rd, a + b)
            else: branch = a & 0xFFFFFFFF
        elif op == 9:
            put(rt, signed32(regs[rs] + simm))
        elif op in (0x23, 0x37):
            addr = (regs[rs] + simm) & MASK
            value = struct.unpack_from('<I' if op == 0x23 else '<Q', ram, addr)[0]
            put(rt, signed32(value) if op == 0x23 else value)
        elif op in (0x2B, 0x3F):
            addr = (regs[rs] + simm) & MASK
            value = regs[rt] & (0xFFFFFFFF if op == 0x2B else U64)
            struct.pack_into('<I' if op == 0x2B else '<Q', ram, addr, value)
            if addr < 0x89BE80:
                writes.append({'pc': hex(pc), 'address': hex(addr), 'value': hex(value)})
        elif op in (4, 5, 0x14, 0x15):
            equal = regs[rs] == regs[rt]
            taken = equal if op in (4, 0x14) else not equal
            if taken: branch = (pc + 4 + simm * 4) & 0xFFFFFFFF
            elif op in (0x14, 0x15): annul = True
        elif op in (2, 3):
            if op == 3: put(31, pc + 8)
            branch = ((pc + 4) & 0xF0000000) | ((ins & 0x3FFFFFF) << 2)
        else:
            raise ValueError(f'Unsupported instruction {ins:08x} at {pc:08x}')
        pc, pending = (pending if pending is not None else pc + (8 if annul else 4)), branch
    raise RuntimeError('Instruction budget exhausted')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('snapshot', type=Path)
    parser.add_argument('--request', type=lambda s: int(s, 0), default=0x400000)
    parser.add_argument('--exhaust', action='store_true', help='Mark free blocks allocated in the disposable copy')
    args = parser.parse_args()
    elf = Path(__file__).resolve().parents[2] / 'game/SLUS_215.67'
    print(json.dumps(replay(args.snapshot, elf, args.request, args.exhaust), indent=2))
