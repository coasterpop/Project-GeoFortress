"""Static inventory of the VU1 programs the engine can bind (SLUS_215.67 only).

Shader index -> {type, code} at 0x3CF7B0 (122 entries); 0x12DE60(code | flags) picks one of the
pointer tables below by the code/flag bits; each pointer is a DMA packet holding MPG blocks.
usage: python vu1_programs.py <elf>
"""
import hashlib, struct, sys

TABLES = [  # (address, entries, selector in 0x12DE60)
    (0x3AAF40, 64, "family 0x0x/0x3x/0x2x"), (0x3AB040, 64, "family 0x0x, flags 0x1000"),
    (0x3AB140, 64, "code 0x10000"), (0x3AB240, 88, "special 0x8000xxxx"),
    (0x3AB3A0, 88, "special 0x8000xxxx, flags 0x100000"), (0x3AB500, 64, "family 0x0x, flags 0x100000"),
    (0x3AB600, 64, "code 0x10000, flags 0x100000"), (0x3AB700, 16, "code 0x40000"),
    (0x3AB740, 16, "code 0x40000, flags 0x100000"), (0x3AB780, 16, "code 0x40000, flags 0x1000"),
    (0x3AB7C0, 16, "code 0x50000"), (0x3AB800, 16, "code 0x50000, flags 0x100000"),
]

def load(path):
    d = open(path, "rb").read()
    phoff, = struct.unpack_from("<I", d, 0x1C); phnum, = struct.unpack_from("<H", d, 0x2C)
    segs = []
    for i in range(phnum):
        t, off, va, pa, fs, ms = struct.unpack_from("<6I", d, phoff + i * 32)
        if t == 1:
            segs.append((va, off, fs))
    def at(a, n):
        for va, off, fs in segs:
            if va <= a and a + n <= va + fs:
                return d[off + a - va: off + a - va + n]
        return None
    return at

REGISTER_FN, SET_SHADER_FN = 0x1A8040, 0x1A8020

def registered_packets(at):
    """Type 1 shader entries: 0x1A8040 calls 0x1A8020(index, 1, packet) for each; decoded from its code
    (lui/addiu/ori into a0..a2, the call's delay slot runs before the call)."""
    regs, out, pc, pending = {0: 0}, [], REGISTER_FN, None
    for _ in range(256):
        w, = struct.unpack("<I", at(pc, 4))
        op, rs, rt, imm = w >> 26, (w >> 21) & 31, (w >> 16) & 31, w & 0xFFFF
        simm = imm - 0x10000 if imm & 0x8000 else imm
        if op == 15: regs[rt] = imm << 16
        elif op == 9: regs[rt] = (regs.get(rs, 0) + simm) & 0xFFFFFFFF
        elif op == 13: regs[rt] = regs.get(rs, 0) | imm
        elif op == 0 and (w & 0x3F) == 0x2D and (w >> 6) & 0x1F == 0:   # daddu rd, rs, rt
            regs[(w >> 11) & 31] = (regs.get(rs, 0) + regs.get(rt, 0)) & 0xFFFFFFFF
        regs[0] = 0
        if pending is not None:
            if pending == SET_SHADER_FN and regs.get(5) == 1:
                out.append((regs.get(4, 0), regs.get(6, 0)))
            pending = None
            if w == 0x03E00008: break
        elif op == 3:
            pending = (w & 0x3FFFFFF) << 2
        elif w == 0x03E00008:
            pending = -1
        pc += 4
    return out

def program_packets(at):
    """Every program packet the engine can bind: the 0x12DE60 pointer tables and the registered type 1 ones."""
    ptrs = []
    for base, count, what in TABLES:
        for i in range(count):
            ptr, = struct.unpack("<I", at(base + i * 4, 4))
            if ptr and ptr not in ptrs:
                ptrs.append(ptr)
    for index, ptr in registered_packets(at):
        if ptr and ptr not in ptrs:
            ptrs.append(ptr)
    return ptrs

def mpg_blocks(at, packet):
    """MPG blocks inside one packet: the DMA tag at its start gives the length."""
    tag = at(packet, 8)
    if tag is None:
        return []
    qwc = struct.unpack("<Q", tag)[0] & 0xFFFF
    body = at(packet + 8, 8 + qwc * 16)
    if body is None:
        return []
    blocks, p = [], 0
    while p + 4 <= len(body):
        cmd, = struct.unpack_from("<I", body, p)
        if (cmd >> 24) & 0x7F == 0x4A:
            num = (cmd >> 16) & 0xFF or 256
            blocks.append(((cmd & 0xFFFF) * 8, body[p + 4: p + 4 + num * 8]))
            p += 4 + num * 8
        else:
            p += 4
    return blocks

def main():
    at = load(sys.argv[1])
    shaders = [struct.unpack("<II", at(0x3CF7B0 + i * 8, 8)) for i in range(122)]
    used_codes = sorted({code for typ, code in shaders if typ == 0 and code})
    print("shader table: %d entries, %d of type 0 with code, %d type 1" % (
        len(shaders), sum(1 for t, c in shaders if t == 0), sum(1 for t, c in shaders if t == 1)))
    programs = {}
    for base, count, what in TABLES:
        for i in range(count):
            ptr, = struct.unpack("<I", at(base + i * 4, 4))
            if not ptr:
                continue
            blocks = mpg_blocks(at, ptr)
            key = hashlib.sha1(b"".join(struct.pack("<I", a) + c for a, c in blocks)).hexdigest()[:12]
            e = programs.setdefault(key, {"packet": ptr, "blocks": [(a, len(c) // 8) for a, c in blocks], "uses": []})
            e["uses"].append("%s[%d]" % (hex(base), i))
    for index, ptr in registered_packets(at):
        blocks = mpg_blocks(at, ptr)
        key = hashlib.sha1(b"".join(struct.pack("<I", a) + c for a, c in blocks)).hexdigest()[:12]
        e = programs.setdefault(key, {"packet": ptr, "blocks": [(a, len(c) // 8) for a, c in blocks], "uses": []})
        e["uses"].append("shader[%#x]" % index)
    print("distinct programs: %d" % len(programs))
    for key, e in sorted(programs.items(), key=lambda kv: kv[1]["packet"]):
        blocks = " ".join("%#06x:%d" % b for b in e["blocks"]) or "(no MPG)"
        print("%s packet=%#08x %-28s uses=%s" % (key, e["packet"], blocks, ",".join(e["uses"][:6]) +
              (" +%d" % (len(e["uses"]) - 6) if len(e["uses"]) > 6 else "")))

if __name__ == "__main__":
    main()
