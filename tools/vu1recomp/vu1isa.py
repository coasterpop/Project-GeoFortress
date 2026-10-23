"""VU1 instruction decoding for the VU1 microprogram recompiler.

Encodings follow the runtime's VU1 interpreter (ps2xRuntime/src/lib/vu/ps2_vu1_upper.cpp,
ps2_vu1_lower.cpp), which is the reference the recompiled code is checked against.

A VU instruction pair is 8 bytes: lower word at pc, upper word at pc + 4.
"""

from dataclasses import dataclass, field

UPPER_FLAGS = {"I": 31, "E": 30, "M": 29, "D": 28, "T": 27}

BC = "xyzw"

UPPER_OPS = {}
for i, base in enumerate(["ADD", "SUB", "MADD", "MSUB", "MAX", "MINI", "MUL"]):
    for b in range(4):
        UPPER_OPS[i * 4 + b] = (base + "bc", b)
UPPER_OPS.update({
    0x1C: ("MULq", None), 0x1D: ("MAXi", None), 0x1E: ("MULi", None), 0x1F: ("MINIi", None),
    0x20: ("ADDq", None), 0x21: ("MADDq", None), 0x22: ("ADDi", None), 0x23: ("MADDi", None),
    0x24: ("SUBq", None), 0x25: ("MSUBq", None), 0x26: ("SUBi", None), 0x27: ("MSUBi", None),
    0x28: ("ADD", None), 0x29: ("MADD", None), 0x2A: ("MUL", None), 0x2B: ("MAX", None),
    0x2C: ("SUB", None), 0x2D: ("MSUB", None), 0x2E: ("OPMSUB", None), 0x2F: ("MINI", None),
})

UPPER_SPECIAL = {}
for i, base in enumerate(["ADDA", "SUBA", "MADDA", "MSUBA"]):
    for b in range(4):
        UPPER_SPECIAL[i * 4 + b] = (base + "bc", b)
for b in range(4):
    UPPER_SPECIAL[0x18 + b] = ("MULAbc", b)
UPPER_SPECIAL.update({
    0x10: ("ITOF0", None), 0x11: ("ITOF4", None), 0x12: ("ITOF12", None), 0x13: ("ITOF15", None),
    0x14: ("FTOI0", None), 0x15: ("FTOI4", None), 0x16: ("FTOI12", None), 0x17: ("FTOI15", None),
    0x1C: ("MULAq", None), 0x1D: ("ABS", None), 0x1E: ("MULAi", None), 0x1F: ("CLIP", None),
    0x20: ("ADDAq", None), 0x21: ("MADDAq", None), 0x22: ("ADDAi", None), 0x23: ("MADDAi", None),
    0x24: ("SUBAq", None), 0x25: ("MSUBAq", None), 0x26: ("SUBAi", None), 0x27: ("MSUBAi", None),
    0x28: ("ADDA", None), 0x29: ("MADDA", None), 0x2A: ("MULA", None), 0x2C: ("SUBA", None),
    0x2D: ("MSUBA", None), 0x2E: ("OPMULA", None), 0x2F: ("NOP", None), 0x30: ("NOP", None),
})

LOWER_OPS = {
    0x00: "LQ", 0x01: "SQ", 0x04: "ILW", 0x05: "ISW", 0x08: "IADDIU", 0x09: "ISUBIU",
    0x10: "FCEQ", 0x11: "FCSET", 0x12: "FCAND", 0x13: "FCOR", 0x14: "FSEQ", 0x15: "FSSET",
    0x16: "FSAND", 0x17: "FSOR", 0x18: "FMEQ", 0x1A: "FMAND", 0x1B: "FMOR", 0x1C: "FCGET",
    0x20: "B", 0x21: "BAL", 0x24: "JR", 0x25: "JALR", 0x28: "IBEQ", 0x29: "IBNE",
    0x2C: "IBLTZ", 0x2D: "IBGTZ", 0x2E: "IBLEZ", 0x2F: "IBGEZ",
}
LOWER_SPECIAL1 = {0x30: "IADD", 0x31: "ISUB", 0x32: "IADDI", 0x34: "IAND", 0x35: "IOR"}
LOWER_SPECIAL2 = {
    0x30: "MOVE", 0x31: "MR32", 0x34: "LQI", 0x35: "SQI", 0x36: "LQD", 0x37: "SQD",
    0x38: "DIV", 0x39: "SQRT", 0x3A: "RSQRT", 0x3B: "WAITQ", 0x3C: "MTIR", 0x3D: "MFIR",
    0x3E: "ILWR", 0x3F: "ISWR", 0x40: "RNEXT", 0x41: "RGET", 0x42: "RINIT", 0x43: "RXOR",
    0x64: "MFP", 0x68: "XTOP", 0x69: "XITOP", 0x6C: "XGKICK", 0x70: "ESADD", 0x71: "ERSADD",
    0x72: "ELENG", 0x73: "ERLENG", 0x74: "EATANxy", 0x75: "EATANxz", 0x76: "ESUM",
    0x78: "ESQRT", 0x79: "ERSQRT", 0x7A: "ERCPR", 0x7B: "WAITP", 0x7C: "ESIN", 0x7D: "EATAN",
    0x7E: "EEXP",
}

BRANCHES = {"B", "BAL", "JR", "JALR", "IBEQ", "IBNE", "IBLTZ", "IBGTZ", "IBLEZ", "IBGEZ"}
CONDITIONAL = {"IBEQ", "IBNE", "IBLTZ", "IBGTZ", "IBLEZ", "IBGEZ"}


def upper_name(word):
    op = word & 0x3F
    if op >= 0x3C:
        sub = (word & 0x3) | ((word >> 4) & 0x7C)
        return UPPER_SPECIAL.get(sub, ("?upper_special_%02x" % sub, None))[0]
    return UPPER_OPS.get(op, ("?upper_%02x" % op, None))[0]


def lower_name(word):
    if word == 0x00000000 or word == 0x8000033C:
        return "NOP"
    primary = (word >> 25) & 0x7F
    if primary == 0x40:
        low = word & 0x3F
        if low >= 0x3C:
            sub = (word & 0x3) | ((word >> 4) & 0x7C)
            return LOWER_SPECIAL2.get(sub, "?lower_special2_%02x" % sub)
        return LOWER_SPECIAL1.get(low, "?lower_special1_%02x" % low)
    return LOWER_OPS.get(primary, "?lower_%02x" % primary)


def imm11(word):
    value = word & 0x7FF
    return value - 0x800 if value & 0x400 else value


def branch_target(pc, word):
    """Byte address of a B/BAL/IBxx target (imm11 counts pairs from the delay slot)."""
    return (pc + 8 + imm11(word) * 8) & 0x3FFF


@dataclass
class Pair:
    pc: int
    lower: int
    upper: int
    lname: str = ""
    uname: str = ""
    flags: set = field(default_factory=set)


def decode_pair(code, pc):
    lower = int.from_bytes(code[pc:pc + 4], "little")
    upper = int.from_bytes(code[pc + 4:pc + 8], "little")
    p = Pair(pc, lower, upper)
    p.flags = {name for name, bit in UPPER_FLAGS.items() if upper >> bit & 1}
    p.uname = upper_name(upper)
    p.lname = "LOI" if "I" in p.flags else lower_name(lower)
    return p


def reachable(code, entries):
    """Pairs reachable from the given entry pcs. A program stops after the delay slot of an
    E-bit pair; JR/JALR targets are dynamic and reported separately."""
    seen = {}
    work = list(entries)
    dynamic = []
    resumes = set()
    while work:
        pc = work.pop()
        while 0 <= pc < len(code) and pc not in seen:
            p = decode_pair(code, pc)
            seen[pc] = p
            if p.lname in BRANCHES:
                if p.lname in ("JR", "JALR"):
                    dynamic.append(pc)
                else:
                    work.append(branch_target(pc, p.lower))
                if p.lname in ("BAL", "JALR"):
                    work.append(pc + 16)  # return address
                ds = pc + 8
                if ds not in seen:
                    seen[ds] = decode_pair(code, ds)
                if p.lname in CONDITIONAL:
                    pc = pc + 16
                    continue
                break
            if "E" in p.flags:
                ds = pc + 8
                if ds not in seen:
                    seen[ds] = decode_pair(code, ds)
                resumes.add(pc + 16)  # MSCNT continues after the delay slot
                break
            pc += 8
    return seen, dynamic, resumes
