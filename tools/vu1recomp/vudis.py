"""VU1 disassembler with operands for MPG blocks inside the SLUS ELF.
usage: python vudis.py <elf> <ee_packet_address> [all]  (all: follow consecutive MPG blocks)"""
import os, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import vu1isa as I

def elf_bytes(path, addr, n):
    d = open(path, "rb").read()
    phoff, = struct.unpack_from("<I", d, 0x1C); phnum, = struct.unpack_from("<H", d, 0x2C)
    for i in range(phnum):
        t, off, va, pa, fs, ms = struct.unpack_from("<6I", d, phoff + i * 32)
        if t == 1 and va <= addr < va + fs:
            return d[off + addr - va: off + addr - va + n]
    raise SystemExit("address not in ELF")

def dest(w):
    return "".join(c for c, b in zip("xyzw", (24, 23, 22, 21)) if w >> b & 1)

def up(w):
    n = I.upper_name(w); ft, fs, fd = w >> 16 & 31, w >> 11 & 31, w >> 6 & 31
    if n == "NOP": return "nop"
    d = dest(w); bc = "xyzw"[w & 3]
    special = (w & 0x3F) >= 0x3C
    if n.endswith("bc"):
        n = n[:-2] + bc
        return f"{n}.{d} {'ACC' if special else f'vf{fd}'}, vf{fs}, vf{ft}{bc}"
    if n in ("ITOF0","ITOF4","ITOF12","ITOF15","FTOI0","FTOI4","FTOI12","FTOI15","ABS"):
        return f"{n}.{d} vf{ft}, vf{fs}"
    if n == "CLIP": return f"CLIPw.xyz vf{fs}, vf{ft}w"
    if n[-1] in "qi" and n[:-1].upper() == n[:-1]:
        return f"{n}.{d} {'ACC' if special else f'vf{fd}'}, vf{fs}, {n[-1].upper()}"
    if special: return f"{n}.{d} ACC, vf{fs}, vf{ft}"
    return f"{n}.{d} vf{fd}, vf{fs}, vf{ft}"

def lo(w, pc):
    n = I.lower_name(w)
    if n == "NOP": return "nop"
    it, is_, id_ = w >> 16 & 31, w >> 11 & 31, w >> 6 & 31; d = dest(w)
    i11 = I.imm11(w); i15 = (w & 0x7FF) | ((w >> 10) & 0x7800)
    i5 = (w >> 6) & 31; i5 = i5 - 32 if i5 & 16 else i5
    fsf, ftf = (w >> 21) & 3, (w >> 23) & 3
    if n in ("LQ",): return f"LQ.{d} vf{it}, {i11}(vi{is_})"
    if n in ("SQ",): return f"SQ.{d} vf{is_}, {i11}(vi{it})"
    if n in ("ILW",): return f"ILW.{d} vi{it}, {i11}(vi{is_})"
    if n in ("ISW",): return f"ISW.{d} vi{it}, {i11}(vi{is_})"
    if n in ("IADDIU","ISUBIU"): return f"{n} vi{it}, vi{is_}, {i15:#x}"
    if n in ("IADD","ISUB","IAND","IOR"): return f"{n} vi{id_}, vi{is_}, vi{it}"
    if n == "IADDI": return f"IADDI vi{it}, vi{is_}, {i5}"
    if n in I.BRANCHES:
        t = I.branch_target(pc, w)
        if n in ("JR","JALR"): return f"{n} vi{is_}" + (f" -> vi{it}" if n == "JALR" else "")
        if n in ("B",): return f"B {t:#06x}"
        if n == "BAL": return f"BAL vi{it}, {t:#06x}"
        if n in ("IBEQ","IBNE"): return f"{n} vi{it}, vi{is_}, {t:#06x}"
        return f"{n} vi{is_}, {t:#06x}"
    if n in ("FCSET","FCEQ","FCAND","FCOR"): return f"{n} {w & 0xFFFFFF:#08x}" + ("" if n == "FCSET" else "")
    if n == "FCGET": return f"FCGET vi{it}"
    if n in ("FSAND","FSOR","FSEQ","FMAND","FMEQ","FMOR"): return f"{n} vi{it}, {'vi%d' % is_ if n[1]=='M' else hex(w & 0xFFF)}"
    if n == "FSSET": return f"FSSET {w & 0xFFF:#x}"
    if n in ("MOVE","MR32"): return f"{n}.{d} vf{it}, vf{is_}"
    if n in ("LQI","LQD"): return f"{n}.{d} vf{it}, (vi{is_}{'++' if n=='LQI' else '--'})"
    if n in ("SQI","SQD"): return f"{n}.{d} vf{is_}, (vi{it}{'++' if n=='SQI' else '--'})"
    if n in ("DIV","RSQRT"): return f"{n} Q, vf{is_}{'xyzw'[fsf]}, vf{it}{'xyzw'[ftf]}"
    if n == "SQRT": return f"SQRT Q, vf{it}{'xyzw'[ftf]}"
    if n == "MTIR": return f"MTIR vi{it}, vf{is_}{'xyzw'[fsf]}"
    if n == "MFIR": return f"MFIR.{d} vf{it}, vi{is_}"
    if n in ("ILWR","ISWR"): return f"{n}.{d} vi{it}, (vi{is_})"
    if n in ("XTOP","XITOP"): return f"{n} vi{it}"
    if n == "XGKICK": return f"XGKICK vi{is_}"
    if n == "MFP": return f"MFP.{d} vf{it}, P"
    if n in ("ERSQRT","ESQRT","ERCPR","ESIN","EATAN","EEXP"): return f"{n} P, vf{is_}{'xyzw'[fsf]}"
    if n in ("ESUM","ELENG","ERLENG","ESADD","ERSADD"): return f"{n} P, vf{is_}"
    return f"{n} {w:#010x}"

def main():
    elf, addr = sys.argv[1], int(sys.argv[2], 0)
    hdr = elf_bytes(elf, addr, 64)
    off = 0
    while off < 64:
        cmd, = struct.unpack_from("<I", hdr, off)
        if (cmd >> 24) & 0x7F == 0x4A: break
        off += 4
    p = addr + off
    while True:
        cmd, = struct.unpack_from("<I", elf_bytes(elf, p, 4), 0)
        if (cmd >> 24) & 0x7F != 0x4A: break
        num = (cmd >> 16) & 0xFF or 256; load = (cmd & 0xFFFF) * 8
        code = elf_bytes(elf, p + 4, num * 8)
        print(f"; MPG at EE {p:#x}, VU address {load:#06x}, {num} pairs")
        for i in range(num):
            pc = load + i * 8
            l, u = struct.unpack_from("<II", code, i * 8)
            flags = "".join(k for k, b in I.UPPER_FLAGS.items() if u >> b & 1)
            lower = f"LOI {l:#010x} ({struct.unpack('<f', struct.pack('<I', l))[0]:g})" if "I" in flags else lo(l, pc)
            print(f"{pc:04x} [{pc//8:4d}] {flags:3s} {up(u):34s} | {lower}")
        p += 4 + num * 8
        while struct.unpack_from("<I", elf_bytes(elf, p, 4), 0)[0] == 0: p += 4
        if len(sys.argv) <= 3: break

main()
