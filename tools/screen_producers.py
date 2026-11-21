"""Derive the row layout of every engine screen producer from the game's code (offline).

A screen producer opens an inline block (0x12EB50), writes a fixed header and its vertex rows, and closes the block
(0x12EB60). The header constants are immediates in the producer's own code, so the layout of each producer
(primitive type, rows per vertex, how many records one block holds) is read here once from the ELF and emitted as a
typed table (overrides/sfexa_screen_producers.h). The runtime keys the table by the block end's return address and
never reads headers.

Usage: python tools/screen_producers.py game/SLUS_215.67 generated overrides/sfexa_screen_producers.h
"""
import bisect
import os
import re
import struct
import sys

BLOCK_BEGIN, BLOCK_END = 0x12EB50, 0x12EB60
BATCH_BEGIN = 0x12EBE0  # a VU1 batch (0x12F6C0): mesh data, typed through the batch path
# The engine's screen record calls (sprite, quad, flat quad, flat sprite): typed by their own hooks.
TYPED_RECORDS = (0x1A8780, 0x1A86E0, 0x1A8730, 0x1A87D0)
# Register ids of the header's register list: 1 colour, 2 texture coordinate, 3 pixel coordinate, 4 / 5 position.
COLOUR, TEXCOORD, POS, POS_FOG = 1, 2, 4, 5
LAYOUTS = {(TEXCOORD, COLOUR, POS): 3, (TEXCOORD, COLOUR, POS_FOG): 3, (COLOUR, POS): 2, (COLOUR, POS_FOG): 2}
MASK64 = 0xFFFFFFFFFFFFFFFF


def load_elf(path):
    d = open(path, 'rb').read()
    phoff, = struct.unpack_from('<I', d, 0x1C)
    phentsize, phnum = struct.unpack_from('<HH', d, 0x2A)
    segs = []
    for i in range(phnum):
        p_type, off, vaddr, _, filesz, _, _, _ = struct.unpack_from('<8I', d, phoff + i * phentsize)
        if p_type == 1:
            segs.append((vaddr, off, filesz))

    def word(a):
        for vaddr, off, filesz in segs:
            if vaddr <= a < vaddr + filesz:
                return struct.unpack_from('<I', d, off + a - vaddr)[0]
        return None
    return word


def sext16(v):
    return v - 0x10000 if v & 0x8000 else v


class Unknown:
    pass


U = Unknown()


def scan(word, start, end):
    """Linear constant tracking over [start, end): 64-bit stores (address, base, offset, value), jal targets.
    A value is an int, U, or ('hi', v): a known high word ORed with an unknown count."""
    reg = {0: 0}
    stores, calls = [], []
    clobber = 0
    a = start
    while a < end:
        if clobber:
            clobber -= 1
            if not clobber:
                reg = {0: 0}  # the call clobbers everything worth tracking
        w = word(a)
        if w is None:
            break
        op, rs, rt, rd = w >> 26, (w >> 21) & 31, (w >> 16) & 31, (w >> 11) & 31
        imm, sa, fn = w & 0xFFFF, (w >> 6) & 31, w & 63

        def get(r):
            return reg.get(r, U)

        def put(r, v):
            if r:
                reg[r] = v
        if op == 0x0F:  # lui
            put(rt, (imm << 16) & 0xFFFFFFFF)
        elif op == 0x0D:  # ori
            v = get(rs)
            put(rt, v | imm if isinstance(v, int) else U)
        elif op in (0x09, 0x19):  # addiu / daddiu
            v = get(rs)
            put(rt, (v + sext16(imm)) & MASK64 if isinstance(v, int) else U)
        elif op == 0x03:  # jal: the delay slot runs first
            calls.append((a, (a & 0xF0000000) | ((w & 0x3FFFFFF) << 2)))
            clobber = 2
        elif op == 0x3F:  # sd
            stores.append((a, rs, sext16(imm), get(rt)))
        elif op == 0x1C:  # MMI
            put(rd, U)
        elif op == 0:
            v1, v2 = get(rs), get(rt)
            if fn == 0x3C:  # dsll32
                put(rd, (v2 << (sa + 32)) & MASK64 if isinstance(v2, int) else U)
            elif fn == 0x38:  # dsll
                put(rd, (v2 << sa) & MASK64 if isinstance(v2, int) else U)
            elif fn in (0x25, 0x2D, 0x21):  # or / daddu / addu
                if isinstance(v1, int) and isinstance(v2, int):
                    put(rd, v1 | v2 if fn == 0x25 else (v1 + v2) & MASK64)
                else:
                    # A variable count ORed into a known high word keeps the high word known.
                    k = v1 if isinstance(v1, int) else v2
                    put(rd, ('hi', k) if isinstance(k, int) and k > 0xFFFFFFFF else U)
            elif fn == 0x09:  # jalr
                put(rd, U)
                clobber = 2
            elif fn in (0x08, 0x0C, 0x0D, 0x0F):  # jr, syscall, break, sync
                pass
            else:
                put(rd, U)
        elif op in (0x02, 0x04, 0x05, 0x06, 0x07, 0x14, 0x15, 0x16, 0x17, 0x01, 0x12):
            pass  # jumps / branches / COP2
        elif op == 0x11:
            if rs in (0, 1):  # mfc1 / dmfc1
                put(rt, U)
        elif op in (0x28, 0x29, 0x2B, 0x39, 0x1F, 0x3D, 0x3E, 0x2C, 0x2D, 0x2A, 0x2E, 0x31, 0x35, 0x36, 0x2F):
            pass  # stores, FPU / VU loads, cache
        else:
            put(rt, U)
        a += 4
    return stores, calls


def header_of(v):
    """A known 64-bit header: (prim type, register count) or None."""
    hi = (v[1] if isinstance(v, tuple) else v) >> 32
    if not hi or not (hi >> 14) & 1 or (hi >> 26) & 3:
        return None
    return (hi >> 15) & 7, hi >> 28 or 16


def main():
    elf, gen, out = sys.argv[1:4]
    word = load_elf(elf)
    starts = sorted(int(m.group(1), 16) for f in os.listdir(gen) for m in [re.search(r'_0x([0-9a-f]+)\.cpp$', f)] if m)
    fn_end = dict(zip(starts, starts[1:]))

    def function_of(a):
        return starts[bisect.bisect_right(starts, a) - 1]
    # Every guest call site: callee -> return addresses.
    calls_to = {}
    for f in os.listdir(gen):
        if not f.endswith('.cpp'):
            continue
        t = open(os.path.join(gen, f), encoding='utf-8', errors='replace').read()
        for m in re.finditer(r'callGuest\(rdram, ctx, 0x([0-9A-F]+)u, 0x[0-9A-F]+u, 0x([0-9A-F]+)u', t):
            calls_to.setdefault(int(m.group(1), 16), set()).add(int(m.group(2), 16))

    summaries = {}

    def summary(target, depth=0):
        """What a called function does, through its own calls (3 levels): header stores, typed records, block
        open / close, VU1 batch."""
        if target in summaries:
            return summaries[target]
        st, cl = scan(word, target, fn_end[target])
        sm = {'stores': [st], 'typed': False, 'opens': False, 'closes': False, 'batch': False}
        summaries[target] = sm
        for _, t in cl:
            if t in TYPED_RECORDS:
                sm['typed'] = True
            elif t == BLOCK_BEGIN:
                sm['opens'] = True
            elif t == BLOCK_END:
                sm['closes'] = True
            elif t == BATCH_BEGIN:
                sm['batch'] = True
            elif t in fn_end and depth < 3:
                sub = summary(t, depth + 1)
                if sub['opens'] and sub['closes']:
                    continue  # a producer of its own block
                sm['stores'] += sub['stores']
                for k in ('typed', 'opens', 'closes', 'batch'):
                    sm[k] = sm[k] or sub[k]
        return sm

    def derive(ra, fn, closers):
        """(prim, rows, records), a reason string, or None when no block opens here or in a helper."""
        stores, calls = scan(word, fn, ra)
        sub = {t: summary(t) for _, t in calls if t in fn_end and t not in closers and t not in TYPED_RECORDS
               and t not in (BLOCK_BEGIN, BLOCK_END, BATCH_BEGIN)}
        # The block opens here (0x12EB50) or in a helper that opens without closing (0x1A8540); a block closed
        # earlier in the function ends before it. Headers come from this function's span and the helpers it calls
        # there (a helper that opens and closes its own block is a producer of its own).
        begins = [a for a, t in calls if t == BLOCK_BEGIN or (t in sub and sub[t]['opens'] and not sub[t]['closes'])]
        closed = [a for a, t in calls if (t in closers or t == BLOCK_END) and a < ra - 8]
        begin = max(([begins[-1]] if begins else [fn]) + ([closed[-1] + 8] if closed else []))
        if any(t == BATCH_BEGIN or (t in sub and sub[t]['batch']) for _, t in calls):
            return 'VU1 batch (mesh path)'
        if not begins:
            return None
        inside = [t for a, t in calls if a >= begin]
        typed = any(t in TYPED_RECORDS or (t in sub and sub[t]['typed'] and not (sub[t]['opens'] and sub[t]['closes']))
                    for t in inside)
        span = [stores]
        for t in inside:
            if t in sub and not (sub[t]['opens'] and sub[t]['closes']):
                span += sub[t]['stores']
        records, other = [], set()
        for group in span:
            for a, base, off, v in group:
                if (group is stores and a < begin) or v is U:
                    continue
                regs = next((rv for a2, b2, o2, rv in group
                             if a2 > a and b2 == base and o2 == off + 8 and isinstance(rv, int)), None)
                h = header_of(v)
                if not h:
                    if regs == 0xE:
                        other.add('register block')
                    continue
                if regs is None:
                    continue
                prim, nreg = h
                records.append((prim, tuple((regs >> (4 * k)) & 15 for k in range(nreg))))
        if not records:
            return 'typed screen records' if typed else ', '.join(sorted(other)) or 'no header found'
        if typed:
            return 'typed screen records and own rows'
        kinds = set(records)
        if len(kinds) != 1 or records[0][1] not in LAYOUTS:
            return 'headers ' + ', '.join(f'prim {p} regs {r}' for p, r in sorted(kinds))
        return records[0][0], LAYOUTS[records[0][1]], len(records)

    rows, unresolved, wrappers = [], [], []
    for ra in sorted(calls_to.get(BLOCK_END, ())):
        fn = function_of(ra)
        r = derive(ra, fn, (BLOCK_END,))
        if r is None and fn_end.get(fn, fn) - fn <= 0x40 and fn in calls_to:
            # A wrapper that only closes the block its callers opened: the callers are the producers, keyed by the
            # return address of their wrapper call (the runtime hooks the wrapper to see it).
            wrappers.append((fn, ra))
            for cra in sorted(calls_to[fn]):
                cfn = function_of(cra)
                cr = derive(cra, cfn, (BLOCK_END, fn))
                if isinstance(cr, tuple):
                    rows.append((cra, cfn) + cr + (fn,))
                else:
                    unresolved.append((cra, cfn, f'via 0x{fn:06X}: ' + (cr or 'no block begin')))
            continue
        if isinstance(r, tuple):
            rows.append((ra, fn) + r + (0,))
        else:
            unresolved.append((ra, fn, r or 'no block begin here or in a helper'))
    rows.sort()
    with open(out, 'w', newline='\n') as o:
        o.write('// Generated by tools/screen_producers.py from SLUS_215.67. Do not edit.\n'
                '// Every engine screen producer: a function that writes vertex rows into its own inline block (opened by\n'
                '// 0x12EB50, closed by 0x12EB60), keyed by the return address of its block end (or, for a producer that\n'
                '// closes through a wrapper, of its wrapper call). prim: primitive type (1 line, 2 line strip, 3 triangle,\n'
                '// 4 triangle strip, 5 fan, 6 sprite); rows: 3 = texture coordinate / colour / position, 2 = colour /\n'
                '// position; records: records in one block, each one header row then its vertices.\n')
        o.write('#pragma once\n#include <cstdint>\n\nstruct GeneratedScreenProducer\n{\n    uint32_t ra, function;\n'
                '    uint8_t prim, rows, records;\n    uint32_t wrapper; // 0, or the block-end wrapper this producer calls\n};\n\n')
        o.write('constexpr GeneratedScreenProducer kGeneratedScreenProducers[] = {\n')
        for ra, fn, prim, per, n, w in rows:
            o.write(f'    {{0x{ra:06X}u, 0x{fn:06X}u, {prim}, {per}, {n}, 0x{w:06X}u}},\n')
        o.write('};\n\n// Functions that only close their caller\'s block, with the return address of their own block end.\n')
        o.write('struct BlockEndWrapper\n{\n    uint32_t function, ra;\n};\nconstexpr BlockEndWrapper kBlockEndWrappers[] = {\n')
        for fn, ra in wrappers:
            o.write(f'    {{0x{fn:06X}u, 0x{ra:06X}u}},\n')
        o.write('};\n')
        o.write(f'\n// Not screen producers ({len(unresolved)}): no vertex rows of a known layout in their block.\n')
        for ra, fn, why in sorted(unresolved):
            o.write(f'//   0x{ra:06X} (0x{fn:06X}): {why}\n')
    print(f'{len(rows)} producers, {len(wrappers)} wrappers, {len(unresolved)} others')


main()
