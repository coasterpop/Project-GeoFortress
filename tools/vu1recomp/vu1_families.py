"""Group the VU1 programs of SLUS_215.67 by what they compute (first cut by static features).

Features per program: VU data addresses it loads constants from (IADDIU vi, vi0, imm), and which kinds of
math it does (matrix chains, perspective divide, normalise, lighting clamps, cross products, clip test,
clipper call, int<->float conversions, EFU functions).
usage: python vu1_families.py <elf> [-v]
"""
import collections, os, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import vu1isa as I
from vu1_programs import TABLES, load, mpg_blocks, program_packets

def features(blocks):
    ops = collections.Counter(); consts = set(); kicks = 0
    for base, code in blocks:
        for i in range(len(code) // 8):
            l, u = struct.unpack_from("<II", code, i * 8)
            un = I.upper_name(u)
            if un != "NOP": ops[un.rstrip("xyzwqi") if un.endswith("bc") else un] += 1
            if u >> 31 & 1: continue  # LOI
            ln = I.lower_name(l)
            if ln == "NOP": continue
            ops[ln] += 1
            if ln == "IADDIU" and (l >> 11 & 31) == 0:
                imm = (l & 0x7FF) | ((l >> 10) & 0x7800)
                if 0x40 <= imm < 0x400: consts.add(imm)
            if ln == "XGKICK": kicks += 1
    has = lambda *n: any(ops[x] for x in n)
    tags = []
    if has("DIV"): tags.append("persp")
    if has("RSQRT", "ERSQRT", "ERLENG", "SQRT", "ESQRT"): tags.append("norm")
    if has("OPMULA"): tags.append("cross")
    if has("CLIP"): tags.append("clip")
    if has("JALR"): tags.append("clipper")
    if has("ITOF0", "ITOF4", "ITOF12", "ITOF15"): tags.append("itof")
    if has("FTOI0", "FTOI12", "FTOI15"): tags.append("ftoi")
    if has("ESIN", "EATAN", "EEXP", "ESUM", "ELENG"): tags.append("efu")
    if has("MFIR", "MTIR"): tags.append("intmix")
    if has("ILWR", "ILW") and ops["ILWR"] + ops["ILW"] > 4: tags.append("idx")
    mats = ops["MULA"] + ops["MULAbc"]
    return tuple(sorted(consts)), tuple(tags), kicks, mats, sum(len(c) // 8 for _, c in blocks)

def main():
    at = load(sys.argv[1]); verbose = "-v" in sys.argv
    progs = {}
    for ptr in program_packets(at):
        progs[ptr] = mpg_blocks(at, ptr)
    fam = collections.defaultdict(list)
    for ptr, blocks in progs.items():
        if sum(len(c) for _, c in blocks) // 8 <= 5: continue
        c, t, k, m, n = features(blocks)
        fam[(c, t)].append((ptr, n, k))
    print("programs: %d, families: %d" % (sum(map(len, fam.values())), len(fam)))
    for (c, t), lst in sorted(fam.items(), key=lambda kv: -len(kv[1])):
        print("%3d  consts=%s  %s" % (len(lst), ",".join("%#x" % x for x in c) or "-", " ".join(t)))
        if verbose:
            print("       " + " ".join("%#x/%d" % (p, n) for p, n, k in sorted(lst)))

if __name__ == "__main__":
    main()
