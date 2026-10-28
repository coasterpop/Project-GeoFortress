"""GPT6: replay original portrait destruction/heap allocation on a disposable RAM copy.

Integer EE subset only; unsupported instructions abort. Never attaches to the game.
"""
import argparse
import struct
from pathlib import Path

MASK64 = (1 << 64) - 1


def signed(value, bits):
    value &= (1 << bits) - 1
    return value - (1 << bits) if value >> (bits - 1) else value


class Replay:
    def __init__(self, ram, elf):
        self.ram = bytearray(ram)
        self.code = {}
        phoff = struct.unpack_from('<I', elf, 28)[0]
        width, count = struct.unpack_from('<HH', elf, 42)
        for i in range(count):
            typ, off, addr, _, size = struct.unpack_from('<5I', elf, phoff + i * width)
            if typ == 1:
                for p in range(0, size - 3, 4):
                    self.code[addr + p] = struct.unpack_from('<I', elf, off + p)[0]
        self.writes = []

    def read(self, address, size=4):
        if not 0 <= address <= len(self.ram) - size:
            raise ValueError(f'Out of RAM read: {address:08x}')
        return int.from_bytes(self.ram[address:address + size], 'little')

    def write(self, address, value, size=4):
        if not 0 <= address <= len(self.ram) - size:
            raise ValueError(f'Out of RAM write: {address:08x}')
        self.ram[address:address + size] = (value & ((1 << (size * 8)) - 1)).to_bytes(size, 'little')
        self.writes.append((address, size))

    def call(self, entry, args, sp=0x1FFFD40):
        regs = [0] * 32
        regs[4:4 + len(args)] = args
        regs[29], regs[31] = sp, 0xFFFFFFFC
        pc, pending = entry, None
        def put(reg, value):
            if reg:
                regs[reg] = value & ((1 << 128) - 1)
        for step in range(2000000):
            if pc == 0xFFFFFFFC:
                return regs[2] & 0xFFFFFFFF, step
            ins = self.code[pc]
            op, rs, rt, rd, sh, fn = ins >> 26, ins >> 21 & 31, ins >> 16 & 31, ins >> 11 & 31, ins >> 6 & 31, ins & 63
            imm = ins & 65535
            a, b = regs[rs] & MASK64, regs[rt] & MASK64
            target, annul = None, False
            if op == 0:
                if fn in (0, 2, 3, 4, 6, 7):
                    shift = (a & 31) if fn in (4, 6, 7) else sh
                    value = b << shift if fn in (0, 4) else (b & 0xFFFFFFFF) >> shift if fn in (2, 6) else signed(b, 32) >> shift
                    put(rd, signed(value, 32) & MASK64)
                elif fn in (0x21, 0x23): put(rd, signed(a + b if fn == 0x21 else a - b, 32) & MASK64)
                elif fn in (0x2D, 0x2F): put(rd, (a + b if fn == 0x2D else a - b) & MASK64)
                elif fn in (0x24, 0x25, 0x26, 0x27): put(rd, {0x24: a & b, 0x25: a | b, 0x26: a ^ b, 0x27: ~(a | b)}[fn] & MASK64)
                elif fn in (0x2A, 0x2B): put(rd, int(signed(a, 64) < signed(b, 64)) if fn == 0x2A else int(a < b))
                elif fn in (0x38, 0x3A, 0x3B, 0x3C, 0x3E, 0x3F):
                    shift = sh + (32 if fn >= 0x3C else 0)
                    value = b << shift if fn in (0x38, 0x3C) else b >> shift if fn in (0x3A, 0x3E) else signed(b, 64) >> shift
                    put(rd, value & MASK64)
                elif fn in (8, 9):
                    target = a & 0xFFFFFFFF
                    if fn == 9: put(rd, pc + 8)
                else: raise ValueError(f'Unsupported SPECIAL {ins:08x} at {pc:08x}')
            elif op == 9: put(rt, signed(a + signed(imm, 16), 32) & MASK64)
            elif op == 0x19: put(rt, (a + signed(imm, 16)) & MASK64)
            elif op == 0xF: put(rt, signed(imm << 16, 32) & MASK64)
            elif op in (0xC, 0xD, 0xE): put(rt, {0xC: a & imm, 0xD: a | imm, 0xE: a ^ imm}[op])
            elif op in (0xA, 0xB): put(rt, int(signed(a, 64) < signed(imm, 16)) if op == 0xA else int(a < (signed(imm, 16) & MASK64)))
            elif op in (0x20, 0x21, 0x23, 0x24, 0x25, 0x27, 0x37, 0x1E):
                size = {0x20: 1, 0x21: 2, 0x23: 4, 0x24: 1, 0x25: 2, 0x27: 4, 0x37: 8, 0x1E: 16}[op]
                value = self.read((a + signed(imm, 16)) & 0xFFFFFFFF, size)
                put(rt, signed(value, size * 8) & MASK64 if op in (0x20, 0x21, 0x23) else value)
            elif op in (0x28, 0x29, 0x2B, 0x3F, 0x1F):
                self.write((a + signed(imm, 16)) & 0xFFFFFFFF, regs[rt], {0x28: 1, 0x29: 2, 0x2B: 4, 0x3F: 8, 0x1F: 16}[op])
            elif op in (2, 3):
                target = ((pc + 4) & 0xF0000000) | ((ins & 0x3FFFFFF) << 2)
                if op == 3: put(31, pc + 8)
            elif op in (1, 4, 5, 6, 7, 0x14, 0x15, 0x16, 0x17):
                if op == 1:
                    if rt not in (0, 1, 2, 3): raise ValueError('Unsupported REGIMM')
                    take = signed(a, 64) >= 0 if rt & 1 else signed(a, 64) < 0
                    likely = rt >= 2
                else:
                    take = {4: a == b, 5: a != b, 6: signed(a, 64) <= 0, 7: signed(a, 64) > 0}[op & 7]
                    likely = op >= 0x14
                if take: target = (pc + 4 + signed(imm, 16) * 4) & 0xFFFFFFFF
                elif likely: annul = True
            else: raise ValueError(f'Unsupported opcode {ins:08x} at {pc:08x}')
            pc, pending = pending if pending is not None else pc + (8 if annul else 4), target
        raise ValueError('Instruction limit')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('snapshot', type=Path)
    parser.add_argument('elf', type=Path)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    replay = Replay(args.snapshot.read_bytes(), args.elf.read_bytes())
    control = Replay(args.snapshot.read_bytes(), args.elf.read_bytes())
    bad_pointer, _ = control.call(0x1A15F0, [0x493640, 4096, 0x46554249])
    assert bad_pointer == 0x40 and control.read(0x493648) == 0x1040
    print('negative control: original allocator returns 00000040, corrupts head to 00001040')
    active = {a: bytes(replay.ram[a:a + 28]) for a in range(0x42A8F0, 0x42A8F0 + 118 * 28, 28)
              if signed(replay.read(a + 8), 32) > 0}
    candidates = [0x42A8F0 + i * 28 for i in range(118)
                  if replay.read(0x42A8F0 + i * 28 + 8) == 0
                  and replay.read(0x42A8F0 + i * 28 + 24) == 1
                  and replay.read(0x42A8F0 + i * 28 + 12) < 256]
    if not candidates: raise ValueError('No last-tick unused portrait')
    for portrait in candidates:
        replay.write(portrait + 24, 0)
        _, steps = replay.call(0x2011C0, [portrait])
        print(f'original destructor portrait={portrait:08x} steps={steps}')
    # Run 56 stopped at image 21: the remaining 35 PSMT8 64x64 images each
    # require 4096 bytes plus the original allocator's 64-byte block header.
    bundle = 0x1FC4A00
    assert replay.read(bundle + 8) == 56
    table = replay.read(bundle + 12)
    for index in range(21, 56):
        image = replay.read(table + index * 16)
        assert replay.read(image + 16, 1) == 19 and replay.read(image + 18, 1) == 0x66
        before = len(replay.writes)
        pointer, steps = replay.call(0x1A15F0, [0x493640, 4096, 0x46554249])
        assert 0x89BE80 <= pointer < 0xC1BE80 and pointer % 64 == 0, hex(pointer)
        assert not any(a < 0x493640 for a, size in replay.writes[before:]), 'low RAM write'
    assert all(bytes(replay.ram[a:a + 28]) == data for a, data in active.items())
    print(f'all 35 remaining image allocations passed; last={pointer:08x}; active portraits unchanged')
    args.output.write_bytes(replay.ram)


if __name__ == '__main__':
    main()
