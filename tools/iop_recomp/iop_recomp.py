"""Static recompiler for IOP IRX modules (R3000A, MIPS I) -> C++.

Usage: iop_recomp.py <out_dir> <module.irx>:<name> ...

The generated modules run on the native module runtime of ps2xIOP (src/native/iop_native_rt.h).
Registers live in the IopCpuState of the running IOP thread, memory is IOP RAM, imports go
through the normal import dispatch of the IOP. Relocated constants are computed from the load
base at run time, so the code works wherever sysmem places the module.
"""
import io
import os
import struct
import sys
import zlib

R_MIPS_32, R_MIPS_26, R_MIPS_HI16, R_MIPS_LO16 = 2, 4, 5, 6
NL = '\n'


class Irx:
    def __init__(self, path):
        d = open(path, 'rb').read()
        self.raw = d
        shoff = struct.unpack_from('<I', d, 0x20)[0]
        shnum = struct.unpack_from('<H', d, 0x30)[0]
        shs = struct.unpack_from('<H', d, 0x32)[0]
        secs = [struct.unpack_from('<10I', d, shoff + i * 40) for i in range(shnum)]
        so = secs[shs][4]
        self.sec = {}
        for i, s in enumerate(secs):
            name = d[so + s[0]:d.index(b'\0', so + s[0])].decode()
            self.sec[name] = (i, s)
        size = 0
        for name, (i, s) in self.sec.items():
            if s[1] in (1, 8) and s[2] & 2:  # PROGBITS/NOBITS, ALLOC
                size = max(size, s[3] + s[5])
        self.size = (size + 15) & ~15
        self.img = bytearray(self.size)
        for name, (i, s) in self.sec.items():
            if s[1] == 1 and s[2] & 2:
                self.img[s[3]:s[3] + s[5]] = d[s[4]:s[4] + s[5]]
        t = self.sec['.text'][1]
        self.text_size = t[3] + t[5]
        io = self.sec['.iopmod'][1]
        self.entry, self.gp = struct.unpack_from('<II', d, io[4] + 4)
        # Relocations: offsets are image offsets (IOP relocatable ELF).
        self.rel = {}
        self.hi_value = {}
        for name, (i, s) in self.sec.items():
            if s[1] != 9:
                continue
            pending = []
            for k in range(s[5] // 8):
                off, info = struct.unpack_from('<II', d, s[4] + k * 8)
                typ = info & 0xff
                self.rel.setdefault(off, []).append(typ)
                # Each HI16 pairs with the LO16 that follows it (same rule as the loader).
                if typ == R_MIPS_HI16:
                    pending.append(off)
                elif typ == R_MIPS_LO16:
                    lo = struct.unpack_from('<h', self.img, off)[0]
                    for h in pending:
                        hi = struct.unpack_from('<H', self.img, h)[0]
                        self.hi_value[h] = ((hi << 16) + lo) & 0xffffffff
                    pending = []
        self.crc = zlib.crc32(bytes(self.img[:self.text_size]))

    def word(self, a):
        return struct.unpack_from('<I', self.img, a)[0]

    def imports(self):
        """Import stub address -> (library, ordinal)."""
        out = {}
        a = 0
        while a < self.text_size - 4:
            if self.word(a) == 0x41e00000:
                lib = bytes(self.img[a + 12:a + 20]).split(b'\0')[0].decode()
                j = a + 20
                while j + 8 <= self.text_size and self.word(j) == 0x03e00008:
                    out[j] = (lib, self.word(j + 4) & 0xffff)
                    j += 8
                a = j
            else:
                a += 4
        return out


def sx16(v):
    return v - 0x10000 if v & 0x8000 else v


class Insn:
    __slots__ = ('a', 'w', 'op', 'rs', 'rt', 'rd', 'sa', 'fn', 'imm', 'simm', 'target')

    def __init__(self, a, w):
        self.a, self.w = a, w
        self.op = w >> 26
        self.rs = (w >> 21) & 31
        self.rt = (w >> 16) & 31
        self.rd = (w >> 11) & 31
        self.sa = (w >> 6) & 31
        self.fn = w & 63
        self.imm = w & 0xffff
        self.simm = sx16(self.imm)
        self.target = (w & 0x3ffffff) << 2

    def kind(self):
        op, fn = self.op, self.fn
        if op == 0:
            if fn == 8:
                return 'jr'
            if fn == 9:
                return 'jalr'
            return 'alu'
        if op == 1:
            return 'regimm'
        if op == 2:
            return 'j'
        if op == 3:
            return 'jal'
        if op in (4, 5, 6, 7):
            return 'branch'
        return 'other'

    def is_cti(self):
        return self.kind() in ('jr', 'jalr', 'regimm', 'j', 'jal', 'branch')

    def reads(self):
        """Registers read by this instruction (used for load-delay hazards)."""
        k, op, fn = self.kind(), self.op, self.fn
        if k == 'alu':
            if fn in (0, 2, 3):
                return {self.rt}
            if fn in (16, 18):
                return set()
            if fn in (17, 19):
                return {self.rs}
            return {self.rs, self.rt}
        if k in ('jr', 'jalr', 'regimm'):
            return {self.rs}
        if k == 'branch':
            return {self.rs, self.rt}
        if op == 15:
            return set()
        if op >= 0x28:  # stores
            return {self.rs, self.rt}
        if op in (0x22, 0x26):  # lwl/lwr merge
            return {self.rs, self.rt}
        if op == 16:  # cop0
            return {self.rt} if self.rs == 4 else set()
        return {self.rs}

    def dest(self):
        """Register written by a non-control-transfer instruction (None when there is none)."""
        op, fn = self.op, self.fn
        if op == 0:
            if fn in (8, 9, 12, 13, 17, 19, 24, 25, 26, 27):
                return None
            return self.rd
        if 8 <= op <= 15 or 0x20 <= op <= 0x26:
            return self.rt
        if op == 16 and self.rs == 0:
            return self.rt
        return None

    def load_dest(self):
        if self.op in (0x20, 0x21, 0x23, 0x24, 0x25):
            return self.rt
        return None


class Recompiler:
    def __init__(self, irx, name):
        self.x = irx
        self.name = name
        # Debug probes: IOP_RECOMP_PROBES="cri:a8bc,a9ac;sndf:..." calls NativeHost::probe at those
        # labels (offsets into .text). Generation-time only; normal builds emit none.
        self.probes = set()
        for spec in os.environ.get('IOP_RECOMP_PROBES', '').split(';'):
            mod, _, offs = spec.partition(':')
            if mod == name:
                self.probes |= {int(o, 16) for o in offs.split(',') if o}
        self.stubs = irx.imports()
        self.stub_set = set(self.stubs)
        self.labels = set()
        self.reach = set()
        self.warnings = []
        self.unknown = set()
        self.swept = 0
        self.data_ranges, self.exports = self.find_data_ranges()

    def find_data_ranges(self):
        """Import/export tables inside .text: not code."""
        out, exports = [], set()
        a = 0
        while a < self.x.text_size - 4:
            w = self.x.word(a)
            if w == 0x41e00000:
                j = a + 20
                while j + 8 <= self.x.text_size and self.x.word(j) == 0x03e00008:
                    j += 8
                out.append((a, j + 8))
                a = j
                continue
            if w == 0x41c00000 and self.x.word(a + 4) == 0:
                j = a + 20
                # An export of text offset 0 is a zero word with a relocation, not the terminator.
                while j < self.x.text_size and (self.x.word(j) != 0 or self.has(j, R_MIPS_32)):
                    exports.add(self.x.word(j))
                    j += 4
                out.append((a, j + 4))
                a = j + 4
                continue
            a += 4
        return out, exports

    def is_data(self, a):
        return any(lo <= a < hi for lo, hi in self.data_ranges)

    def ins(self, a):
        return Insn(a, self.x.word(a))

    def has(self, a, typ):
        return typ in self.x.rel.get(a, ())

    def code_pointers(self):
        out = set()
        for a, v in self.x.hi_value.items():
            if v < self.x.text_size and v % 4 == 0:
                out.add(v)
        for a, types in self.x.rel.items():
            if R_MIPS_32 in types and a + 4 <= len(self.x.img):
                v = self.x.word(a)
                if v < self.x.text_size and v % 4 == 0:
                    out.add(v)
        out |= {e for e in self.exports if e < self.x.text_size}
        return {v for v in out if v not in self.stub_set and not self.is_data(v)}

    def analyse(self):
        self.walk({self.x.entry} | self.code_pointers())
        # Linear sweep: code not reached from any known root (dead functions, or pointers we
        # cannot see) is still compiled, so a jump there at run time never lands in a hole.
        while True:
            extra = [a for a in range(0, self.x.text_size, 4)
                     if a not in self.reach and a not in self.stub_set and not self.is_data(a)
                     and self.x.word(a) != 0 and (a == 0 or a - 4 in self.reach or self.x.word(a - 4) == 0)]
            if not extra:
                break
            self.swept += len(extra)
            self.walk(set(extra))

    def walk(self, roots):
        self.labels |= roots
        work = list(roots)
        while work:
            a = work.pop()
            while True:
                if a in self.reach or not (0 <= a < self.x.text_size) or a in self.stub_set or self.is_data(a):
                    break
                self.reach.add(a)
                i = self.ins(a)
                k = i.kind()
                if i.is_cti():
                    self.reach.add(a + 4)
                    tgt = None
                    if k in ('branch', 'regimm'):
                        tgt = a + 4 + (i.simm << 2)
                    elif k in ('j', 'jal'):
                        tgt = i.target
                    if tgt is not None and tgt not in self.stub_set:
                        self.labels.add(tgt)
                        work.append(tgt)
                    if k in ('jr', 'j'):
                        break
                    # Fall-through point of a call or conditional branch. A label here makes every
                    # block straight-line, so the instruction count charged at its label is
                    # exactly what runs (IOP timing as in the interpreter), and a thread parked at
                    # a call's return (import that blocks, call into interpreted code) can be
                    # restarted from its PC after a savestate load.
                    self.labels.add(a + 8)
                    a += 8
                    if k == 'branch' and i.op == 4 and i.rs == 0 and i.rt == 0:  # b
                        break
                    if k == 'regimm' and i.rt == 1 and i.rs == 0:  # bgez zero = b
                        break
                    continue
                a += 4

    # ---- expression helpers -------------------------------------------------
    def r(self, n):
        return '0u' if n == 0 else 'R[%d]' % n

    def set(self, n, expr):
        if n == 0:
            return '(void)(%s);' % expr
        return 'R[%d] = %s;' % (n, expr)

    def imm_lo(self, i):
        if self.has(i.a, R_MIPS_LO16):
            return 'LO(B, 0x%x)' % i.imm
        return '0x%xu' % (i.simm & 0xffffffff)

    def emit_simple(self, i, dest_override=None):
        """C++ for an instruction that is not a control transfer."""
        op, rs, rt, rd, sa, fn = i.op, i.rs, i.rt, i.rd, i.sa, i.fn
        r, s = self.r, self.set
        if i.w == 0:
            return '/* nop */'
        if op == 0:
            if fn == 0:
                return s(rd, '%s << %d' % (r(rt), sa))
            if fn == 2:
                return s(rd, '%s >> %d' % (r(rt), sa))
            if fn == 3:
                return s(rd, '(uint32_t)((int32_t)%s >> %d)' % (r(rt), sa))
            if fn == 4:
                return s(rd, '%s << (%s & 31)' % (r(rt), r(rs)))
            if fn == 6:
                return s(rd, '%s >> (%s & 31)' % (r(rt), r(rs)))
            if fn == 7:
                return s(rd, '(uint32_t)((int32_t)%s >> (%s & 31))' % (r(rt), r(rs)))
            if fn == 12:
                return 'C->rt->syscallInsn(C, B + 0x%xu);' % i.a
            if fn == 13:
                return 'C->rt->breakpoint(C, B + 0x%xu);' % i.a
            if fn == 16:
                return s(rd, 'C->cpu->hi')
            if fn == 17:
                return 'C->cpu->hi = %s;' % r(rs)
            if fn == 18:
                return s(rd, 'C->cpu->lo')
            if fn == 19:
                return 'C->cpu->lo = %s;' % r(rs)
            if fn == 24:
                return ('{ const int64_t p_ = (int64_t)(int32_t)%s * (int32_t)%s; C->cpu->lo = (uint32_t)p_; '
                        'C->cpu->hi = (uint32_t)((uint64_t)p_ >> 32); }' % (r(rs), r(rt)))
            if fn == 25:
                return ('{ const uint64_t p_ = (uint64_t)%s * %s; C->cpu->lo = (uint32_t)p_; '
                        'C->cpu->hi = (uint32_t)(p_ >> 32); }' % (r(rs), r(rt)))
            if fn == 26:
                return 'divS(C, %s, %s);' % (r(rs), r(rt))
            if fn == 27:
                return 'divU(C, %s, %s);' % (r(rs), r(rt))
            if fn in (32, 33):
                return s(rd, '%s + %s' % (r(rs), r(rt)))
            if fn in (34, 35):
                return s(rd, '%s - %s' % (r(rs), r(rt)))
            if fn == 36:
                return s(rd, '%s & %s' % (r(rs), r(rt)))
            if fn == 37:
                return s(rd, '%s | %s' % (r(rs), r(rt)))
            if fn == 38:
                return s(rd, '%s ^ %s' % (r(rs), r(rt)))
            if fn == 39:
                return s(rd, '~(%s | %s)' % (r(rs), r(rt)))
            if fn == 42:
                return s(rd, '((int32_t)%s < (int32_t)%s) ? 1u : 0u' % (r(rs), r(rt)))
            if fn == 43:
                return s(rd, '(%s < %s) ? 1u : 0u' % (r(rs), r(rt)))
        if op in (8, 9):
            return s(rt, '%s + %s' % (r(rs), self.imm_lo(i)))
        if op == 10:
            return s(rt, '((int32_t)%s < (int32_t)0x%xu) ? 1u : 0u' % (r(rs), i.simm & 0xffffffff))
        if op == 11:
            return s(rt, '(%s < 0x%xu) ? 1u : 0u' % (r(rs), i.simm & 0xffffffff))
        if op == 12:
            return s(rt, '%s & 0x%xu' % (r(rs), i.imm))
        if op == 13:
            if self.has(i.a, R_MIPS_LO16):
                return s(rt, '%s | (LO(B, 0x%x) & 0xffffu)' % (r(rs), i.imm))
            return s(rt, '%s | 0x%xu' % (r(rs), i.imm))
        if op == 14:
            return s(rt, '%s ^ 0x%xu' % (r(rs), i.imm))
        if op == 15:
            if self.has(i.a, R_MIPS_HI16):
                v = self.x.hi_value.get(i.a)
                if v is None:
                    self.warnings.append('unpaired HI16 at 0x%x' % i.a)
                    return s(rt, '0x%xu' % (i.imm << 16))
                return s(rt, 'HI(B, 0x%xu)' % v)
            return s(rt, '0x%xu' % (i.imm << 16))
        if op == 16:  # cop0
            if rs == 0:
                return s(rt, 'C->cpu->cop0[%d]' % rd)
            if rs == 4:
                return 'C->cpu->cop0[%d] = %s;' % (rd, r(rt))
            if rs == 16 and fn == 16:
                return 'C->rt->rfe(C);'
        addr = '%s + %s' % (r(rs), self.imm_lo(i))

        def ld(expr):
            if dest_override is not None:
                return '%s = %s;' % (dest_override, expr)
            return s(rt, expr)
        if op == 0x20:
            return ld('(uint32_t)(int32_t)(int8_t)LB(C, %s)' % addr)
        if op == 0x24:
            return ld('LB(C, %s)' % addr)
        if op == 0x21:
            return ld('(uint32_t)(int32_t)(int16_t)LH(C, %s)' % addr)
        if op == 0x25:
            return ld('LH(C, %s)' % addr)
        if op == 0x23:
            return ld('LW(C, %s)' % addr)
        if op == 0x22:
            return s(rt, 'LWL(C, %s, %s)' % (addr, r(rt)))
        if op == 0x26:
            return s(rt, 'LWR(C, %s, %s)' % (addr, r(rt)))
        if op == 0x28:
            return 'SB(C, %s, (uint8_t)%s);' % (addr, r(rt))
        if op == 0x29:
            return 'SH(C, %s, (uint16_t)%s);' % (addr, r(rt))
        if op == 0x2b:
            return 'SW(C, %s, %s);' % (addr, r(rt))
        if op == 0x2a:
            return 'SWL(C, %s, %s);' % (addr, r(rt))
        if op == 0x2e:
            return 'SWR(C, %s, %s);' % (addr, r(rt))
        self.unknown.add(i.a)
        return 'C->rt->illegal(C, B + 0x%xu, 0x%08xu);' % (i.a, i.w)

    def emit_slot(self, a):
        i = self.ins(a)
        if i.is_cti():
            self.warnings.append('control transfer in delay slot at 0x%x' % a)
            return 'C->rt->illegal(C, B + 0x%xu, 0x%08xu);' % (a, i.w)
        return self.emit_simple(i)

    def call_target(self, tgt, ret):
        if tgt in self.stubs:
            lib, n = self.stubs[tgt]
            return ('if (C->rt->callImport(C, B + 0x%xu)) return; R = C->regs(); /* %s:%d */'
                    % (tgt, lib, n))
        return 'run(C, 0x%xu, B + 0x%xu); if (C->unwinding) return; R = C->regs();' % (tgt, ret)

    def body(self):
        x = self.x
        lines = []
        addrs = sorted(self.reach)
        skip = set()
        pre = '    '
        for a in addrs:
            if a in skip:
                continue
            if a in self.labels:
                n = 1
                while a + 4 * n in self.reach and a + 4 * n not in self.labels:
                    n += 1
                lines.append('L_%x: if (tick(C, %d)) { C->rt->preempt(C, B + 0x%xu); if (C->unwinding) return; '
                             'R = C->regs(); C->left -= %d; }' % (a, n, a, n))
                if a in self.probes:
                    lines.append(pre + 'C->rt->probe(C, B + 0x%xu);' % a)
            i = self.ins(a)
            k = i.kind()
            if not i.is_cti():
                ld = i.load_dest()
                nxt = a + 4
                if ld and nxt in self.reach and nxt not in self.labels:
                    ni = self.ins(nxt)
                    if ld in ni.reads() and not ni.is_cti():
                        # Load delay: the next instruction still sees the old value.
                        # If that instruction writes the same register, the load is lost (as in
                        # the interpreter).
                        commit = '' if ni.dest() == ld else ' R[%d] = ld_;' % ld
                        lines.append(pre + '{ uint32_t ld_; ' + self.emit_simple(i, 'ld_') + ' '
                                     + self.emit_simple(ni) + commit + ' }')
                        skip.add(nxt)
                        continue
                    if ld in ni.reads() and ni.is_cti():
                        self.warnings.append('load-delay hazard into branch at 0x%x' % a)
                lines.append(pre + self.emit_simple(i))
                continue
            slot = a + 4
            skip.add(slot)
            if slot in self.labels:
                self.warnings.append('label on delay slot 0x%x' % slot)
            ds = self.emit_slot(slot)
            ret = a + 8
            if k in ('branch', 'regimm'):
                tgt = a + 4 + (i.simm << 2)
                rs, rt = self.r(i.rs), self.r(i.rt)
                link = False
                if k == 'branch':
                    cond = {4: '%s == %s' % (rs, rt), 5: '%s != %s' % (rs, rt),
                            6: '(int32_t)%s <= 0' % rs, 7: '(int32_t)%s > 0' % rs}[i.op]
                else:
                    if i.rt in (0, 16):
                        cond = '(int32_t)%s < 0' % rs
                    elif i.rt in (1, 17):
                        cond = '(int32_t)%s >= 0' % rs
                    else:
                        self.unknown.add(a)
                        lines.append(pre + 'C->rt->illegal(C, B + 0x%xu, 0x%08xu);' % (a, i.w))
                        continue
                    link = i.rt in (16, 17)
                if link:
                    lines.append(pre + '{ const bool c_ = %s; R[31] = B + 0x%xu; %s if (c_) { %s } }'
                                 % (cond, ret, ds, self.call_target(tgt, ret)))
                    continue
                if tgt in self.stub_set:
                    self.warnings.append('branch into import stub at 0x%x' % a)
                    lines.append(pre + 'C->rt->illegal(C, B + 0x%xu, 0x%08xu);' % (a, i.w))
                    continue
                lines.append(pre + '{ const bool c_ = %s; %s if (c_) goto L_%x; }' % (cond, ds, tgt))
                continue
            if k == 'j':
                if i.target in self.stub_set:
                    # Tail call into an import: it returns straight to our caller.
                    lib, n = self.stubs[i.target]
                    lines.append(pre + '%s if (C->rt->callImport(C, B + 0x%xu)) return; R = C->regs(); /* %s:%d */ '
                                 '{ const uint32_t t_ = R[31]; if (t_ == ret) return; pc = t_ - B; goto dispatch; }'
                                 % (ds, i.target, lib, n))
                    continue
                lines.append(pre + '%s goto L_%x;' % (ds, i.target))
                continue
            if k == 'jal':
                lines.append(pre + 'R[31] = B + 0x%xu; %s %s' % (ret, ds, self.call_target(i.target, ret)))
                continue
            if k == 'jr':
                lines.append(pre + '{ const uint32_t t_ = %s; %s if (t_ == ret) return; pc = t_ - B; goto dispatch; }'
                             % (self.r(i.rs), ds))
                continue
            if k == 'jalr':
                lines.append(pre + '{ const uint32_t t_ = %s; %s %s if (t_ - B < 0x%xu) run(C, t_ - B, B + 0x%xu); '
                             'else C->rt->callAddress(C, t_, B + 0x%xu); if (C->unwinding) return; R = C->regs(); }'
                             % (self.r(i.rs), self.set(i.rd, 'B + 0x%xu' % ret), ds, x.text_size, ret, ret))
                continue
        return lines, addrs

    def emit(self, out):
        x = self.x
        lines, addrs = self.body()
        reach_labels = sorted(l for l in self.labels if l in self.reach)
        cases = ' '.join('case 0x%x: goto L_%x;' % (l, l) for l in reach_labels)
        cases += ' ' + ' '.join('case 0x%x: goto S_%x;' % (st, st) for st in sorted(self.stubs))
        ns = 'm_' + self.name
        w = []
        w.append('// Generated by tools/iop_recomp/iop_recomp.py from the disc IRX. Do not edit; do not commit.')
        w.append('#include "native/iop_native_rt.h"')
        w.append('')
        w.append('namespace ps2x::iop::native::%s' % ns)
        w.append('{')
        w.append('using namespace ps2x::iop::native;')
        w.append('')
        w.append('static void run(Ctx *C, uint32_t pc, uint32_t ret)')
        w.append('{')
        w.append('    const uint32_t B = C->base;')
        w.append('    uint32_t *R = C->regs();')
        w.append('dispatch:')
        w.append('    switch (pc)')
        w.append('    {')
        w.append('    ' + cases)
        w.append('    default: C->rt->badJump(C, B + pc); return;')
        w.append('    }')
        w.extend(lines)
        w.append('    C->rt->fellOff(C, B + 0x%xu);' % (addrs[-1] + 4 if addrs else 0))
        w.append('    return;')
        # Import stubs reached through a register (function pointers to imports).
        for st in sorted(self.stubs):
            lib, n = self.stubs[st]
            w.append('S_%x: if (C->rt->callImport(C, B + 0x%xu)) return; R = C->regs(); /* %s:%d */ '
                     '{ const uint32_t t_ = R[31]; if (t_ == ret) return; pc = t_ - B; goto dispatch; }'
                     % (st, st, lib, n))
        w.append('}')
        w.append('')
        w.append('static const uint32_t kLabels[] = {%s};' % ', '.join('0x%xu' % l for l in reach_labels))
        w.append('}')
        w.append('')
        w.append('namespace ps2x::iop::native')
        w.append('{')
        w.append('extern const NativeModuleInfo kModule_%s;' % self.name)
        w.append('const NativeModuleInfo kModule_%s{"%s", 0x%08xu, 0x%xu, 0x%xu, &%s::run, %s::kLabels, '
                 'static_cast<uint32_t>(sizeof(%s::kLabels) / sizeof(%s::kLabels[0]))};'
                 % (self.name, self.irx_name(), x.crc, x.text_size, x.size, ns, ns, ns, ns))
        w.append('}')
        out.write(NL.join(w) + NL)

    def irx_name(self):
        io = self.x.sec['.iopmod'][1]
        return bytes(self.x.raw[io[4] + 26:io[4] + io[5]]).split(b'\0')[0].decode()


def write_if_changed(path, text):
    """Keep the file (and its timestamp) when nothing changed, so incremental builds skip it."""
    if os.path.exists(path):
        with open(path, encoding='utf-8', newline=NL) as f:
            if f.read() == text:
                return
    with open(path, 'w', encoding='utf-8', newline=NL) as f:
        f.write(text)


def write_index(out_dir, names):
    w = ['// Generated by tools/iop_recomp/iop_recomp.py. Do not edit; do not commit.',
         '#include "native/iop_native_rt.h"', '', 'namespace ps2x::iop::native', '{']
    for n in names:
        w.append('extern const NativeModuleInfo kModule_%s;' % n)
    w.append('')
    w.append('const NativeModuleInfo *const *nativeModules(uint32_t &count)')
    w.append('{')
    w.append('    static const NativeModuleInfo *const kAll[] = {%s};' % ', '.join('&kModule_%s' % n for n in names))
    w.append('    count = %du;' % len(names))
    w.append('    return kAll;')
    w.append('}')
    w.append('}')
    write_if_changed('%s/native_modules.cpp' % out_dir, NL.join(w) + NL)


def main():
    if len(sys.argv) < 3:
        sys.exit(__doc__)
    out_dir = sys.argv[1]
    os.makedirs(out_dir, exist_ok=True)
    names = []
    for spec in sys.argv[2:]:
        path, name = spec.rsplit(':', 1)
        x = Irx(path)
        rc = Recompiler(x, name)
        rc.analyse()
        buf = io.StringIO()
        rc.emit(buf)
        write_if_changed('%s/%s.cpp' % (out_dir, name), buf.getvalue())
        names.append(name)
        print('%s: %s text=0x%x reach=%d labels=%d swept=%d crc=%08x unknown=%d warnings=%d'
              % (name, rc.irx_name(), x.text_size, len(rc.reach), len(rc.labels), rc.swept, x.crc,
                 len(rc.unknown), len(rc.warnings)))
        for wn in rc.warnings[:40]:
            print('  warning:', wn)
        for a in sorted(rc.unknown)[:20]:
            print('  unknown insn at 0x%x: %08x' % (a, x.word(a)))
    write_index(out_dir, names)


if __name__ == '__main__':
    main()
