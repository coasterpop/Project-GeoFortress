"""Static translation of the engine's VU1 model programs into GPU vertex code (SLUS_215.67 only).

Each program found by vu1_programs.py is run symbolically: its setup (MSCAL 0 up to the E bit), then two
batches (MSCNT) whose rows are symbols: header rows H(k), vertex rows R(k) and the constant rows C(addr)
the engine uploaded. The VU pair semantics follow vu1recomp.py (upper result committed after the lower
instruction, a lower VF write to the upper's register dropped, Q visible DIV latency cycles after issue,
reads interlocked). Loop counts are concrete (3 vertices per batch).

What the GPU does instead of the program:
  - the clipper (JALR to the resident clip code) -> GPU clipping: the path that does not call it is kept;
  - ADC (backface: ISW of bit 15 into the XYZ row) -> cull mode: the path that does not set it is kept;
  - branches on constants stay as `if` in the generated code;
  - the GIF packet each XGKICK sends is described per row: STQ / RGBAQ / XYZF expressions of vertex 0
    (the other vertices must be the same expressions shifted by the vertex stride: checked).

usage: python vu1_to_hlsl.py <elf> [--hlsl out.hlsli] [--header out.h] [-v]
"""
import collections, copy, os, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import vu1isa as I
from vu1_programs import TABLES, load, mpg_blocks, program_packets
from vu1recomp import upper_usage, lower_usage, lanes_of, Unsupported

LANES = "xyzw"
CLIPPER_MIN = 0x2000  # byte address: resident clip code (JALR vi = 0x400 pairs)
VERTICES = 3
# VU rows the programs read at fixed addresses (UV/fog, material, local->screen, projection, options, UV and
# light matrices); copied per draw into GPU constant block 1 in this order.
CONST_ROWS = [0xDA, 0xDB] + list(range(0x1F0, 0x200)) + list(range(0x2DA, 0x2E0)) + list(range(0x3F0, 0x400))

class Fail(Exception):
    pass

# ---------------------------------------------------------------- expression nodes (hash-consed tuples)
def kf(v): return ("kf", struct.unpack("<f", struct.pack("<f", v))[0])
def ku(v): return ("ku", v & 0xFFFFFFFF)
F0, F1 = kf(0.0), kf(1.0)

def is_float(n):
    return n[0] in ("kf", "asf", "add", "sub", "mul", "max", "min", "div", "sqrt", "abs", "itof", "neg")

def asf(n):
    if is_float(n): return n
    if n[0] == "asu": return n[1]
    if n[0] == "ku": return kf(struct.unpack("<f", struct.pack("<I", n[1]))[0])
    return ("asf", n)

def asu(n):
    if not is_float(n): return n
    if n[0] == "asf": return n[1]
    if n[0] == "kf": return ku(struct.unpack("<I", struct.pack("<f", n[1]))[0])
    return ("asu", n)

def add(a, b):
    a, b = asf(a), asf(b)
    if a == F0: return b
    if b == F0: return a
    if a[0] == "kf" and b[0] == "kf": return kf(a[1] + b[1])
    return ("add", a, b)

def sub(a, b):
    a, b = asf(a), asf(b)
    if b == F0: return a
    if a[0] == "kf" and b[0] == "kf": return kf(a[1] - b[1])
    return ("sub", a, b)

def mul(a, b):
    a, b = asf(a), asf(b)
    if a == F1: return b
    if b == F1: return a
    if a == F0 or b == F0: return F0
    if a[0] == "kf" and b[0] == "kf": return kf(a[1] * b[1])
    return ("mul", a, b)

def fmax(a, b): return ("max", asf(a), asf(b))
def fmin(a, b): return ("min", asf(a), asf(b))

# Integer (VI) values: (symbol or None, 16-bit offset).
def vi_const(v): return (None, v & 0xFFFF)
def vi_node(v):
    sym, off = v
    if sym is None: return ku(off)
    return sym if off == 0 else ("iadd", sym, ku(off))
def vi_from_node(n):
    if n[0] == "ku": return (None, n[1] & 0xFFFF)
    return (n, 0)

def lo16(n):
    n = asu(n)
    if n[0] == "ku": return (None, n[1] & 0xFFFF)
    return (("lo16", n), 0)

def vi_add(a, b):
    if a[0] is None: return (b[0], (a[1] + b[1]) & 0xFFFF)
    if b[0] is None: return (a[0], (a[1] + b[1]) & 0xFFFF)
    return (("iadd", vi_node((a[0], 0)), vi_node((b[0], 0))), (a[1] + b[1]) & 0xFFFF)

def vi_bin(op, a, b):
    if a[0] is None and b[0] is None:
        x, y = a[1], b[1]
        return (None, {"iand": x & y, "ior": x | y, "isub": (x - y) & 0xFFFF}[op])
    return ((op, vi_node(a), vi_node(b)), 0)

def has(n, kinds):
    if not isinstance(n, tuple): return False
    if n and n[0] in kinds: return True
    return any(has(c, kinds) for c in n[1:] if isinstance(c, tuple))

# ---------------------------------------------------------------- machine state
class State:
    def __init__(self):
        self.vf = [[("init", r, c) for c in range(4)] for r in range(32)]
        self.vf[0] = [F0, F0, F0, F1]
        self.vi = [vi_const(0)] + [(("vinit", r), 0) for r in range(1, 16)]
        self.acc = [("init", "acc", c) for c in range(4)]
        self.I = ("init", "I")
        self.Q = ("init", "Q")
        self.q_pending = None  # (value, ready cycle)
        self.mem = {}          # (base symbol or None, row) -> [4 lane nodes]
        self.cyc = 0
        self.vf_ready = collections.defaultdict(int)
        self.vi_ready = collections.defaultdict(int)
        self.acc_ready = 0
        self.kicks = []        # (address vi value, packet rows {row: lanes}, path note)
        self.batch = None      # current batch symbol
        self.conds = []        # constant conditions taken: (node, truth)
        self.clipper = False
        self.flags = 0
        self.adc = 0

    def clone(self):
        s = copy.copy(self)
        s.vf = [list(r) for r in self.vf]
        s.vi = list(self.vi)
        s.acc = list(self.acc)
        s.mem = {k: list(v) for k, v in self.mem.items()}
        s.vf_ready = collections.defaultdict(int, self.vf_ready)
        s.vi_ready = collections.defaultdict(int, self.vi_ready)
        s.kicks = list(self.kicks)
        s.conds = list(self.conds)
        return s

def mem_key(st, addr):
    sym, off = addr
    off &= 0x3FF
    if sym is None: return (None, off)
    if sym == st.batch: return (st.batch, off)
    return (sym, off)  # dynamic (bone palette): constant area at sym + off

def load_row(st, addr):
    key = mem_key(st, addr)
    if key in st.mem: return list(st.mem[key])
    sym, off = key
    if sym is None:
        return [("C", ku(off), c) for c in range(4)]
    if sym == st.batch:
        if off == 0:
            return [ku(VERTICES)] + [("H", st.batch, 0, c) for c in range(1, 4)]
        if off == 1:
            return [("H", st.batch, 1, c) for c in range(4)]
        return [("R", st.batch, off - 2, c) for c in range(4)]
    if any(k[0] == sym for k in st.mem):
        raise Fail("load through a dynamic address that was also stored to")
    return [("C", vi_node((sym, off)), c) for c in range(4)]

def store_row(st, addr, lanes, dest):
    key = mem_key(st, addr)
    if key[0] not in (None, st.batch):
        raise Fail("store through a dynamic address")
    row = st.mem.get(key) or load_row(st, addr)
    for c in lanes_of(dest):
        row[c] = lanes[c]
    st.mem[key] = row

# ---------------------------------------------------------------- one pair
def bc_src(st, w):
    return st.vf[(w >> 16) & 31][w & 3]

def exec_upper(st, w, q, flags_out):
    """Upper result: list of (target, lane, node); target 'acc' or vf index."""
    name = I.upper_name(w)
    dest = (w >> 21) & 15
    fs, ft, fd = (w >> 11) & 31, (w >> 16) & 31, (w >> 6) & 31
    S, T = st.vf[fs], st.vf[ft]
    out = []
    if name == "NOP":
        return out
    base = name
    to_acc = False
    if base.endswith("bc"):
        base, srcT = base[:-2], [bc_src(st, w)] * 4
    elif base[-1] in "qi" and base[:-1].upper() == base[:-1]:
        srcT = [asf(q) if base[-1] == "q" else asf(st.I)] * 4
        base = base[:-1]
    else:
        srcT = T
    if base in ("ADDA", "SUBA", "MADDA", "MSUBA", "MULA", "OPMULA"):
        to_acc, base = True, base[:-1]
    target = "acc" if to_acc else fd
    if base in ("ITOF0", "ITOF4", "ITOF12", "ITOF15"):
        sh = int(base[4:])
        for c in lanes_of(dest):
            out.append((ft, c, ("itof", sh, asu(S[c]))))
        return out
    if base in ("FTOI0", "FTOI4", "FTOI12", "FTOI15"):
        sh = int(base[4:])
        for c in lanes_of(dest):
            out.append((ft, c, ("ftoi", sh, asf(S[c]))))
        return out
    if base == "ABS":
        for c in lanes_of(dest):
            out.append((ft, c, ("abs", asf(S[c]))))
        return out
    if base == "CLIP":
        flags_out.append("clip")
        return out
    if base == "OPMUL":  # OPMULA: ACC.xyz = fs.yzx * ft.zxy
        for c in range(3):
            out.append(("acc", c, mul(S[(c + 1) % 3], T[(c + 2) % 3])))
        return out
    if base == "OPMSUB":
        for c in range(3):
            out.append((fd, c, sub(st.acc[c], mul(S[(c + 1) % 3], T[(c + 2) % 3]))))
        flags_out.append("mac")
        return out
    for c in lanes_of(dest):
        a, b = S[c], srcT[c]
        if base == "ADD": v = add(a, b)
        elif base == "SUB": v = sub(a, b)
        elif base == "MUL": v = mul(a, b)
        elif base == "MADD": v = add(st.acc[c], mul(a, b))
        elif base == "MSUB": v = sub(st.acc[c], mul(a, b))
        elif base == "MAX": v = fmax(a, b)
        elif base == "MINI": v = fmin(a, b)
        else: raise Fail("upper " + name)
        out.append((target, c, v))
    flags_out.append("mac")
    return out

def flag_node(st, pc, kind):
    st.flags += 1
    return (("flag", kind, pc, st.flags), 0)

def cond_kind(n):
    if has(n, ("flag", "H")): return "flag"
    if has(n, ("R",)): return "vertex"
    if has(n, ("init", "vinit")): return "init"
    return "const"

def run(st, pc, code, results, budget):
    """Runs from pc until the E bit's delay slot; forks on unknown conditions. Appends end states."""
    while True:
        budget[0] -= 1
        if budget[0] < 0: raise Fail("path budget")
        if not (0 <= pc < len(code)) or code[pc] is None:
            raise Fail("pc %#x outside the program" % pc)
        lw, uw = code[pc]
        ebit = uw >> 30 & 1
        branch = issue(st, pc, lw, uw)
        if branch is None and not ebit:
            pc += 8
            continue
        # delay slot
        dlw, duw = code[pc + 8]
        if branch is not None and branch[0] == "fork":
            _, node, t_pc, f_pc, kind = branch
            for truth, nxt in ((True, t_pc), (False, f_pc)):
                s2 = st.clone()
                if kind == "const": s2.conds.append((node, truth))
                if issue(s2, pc + 8, dlw, duw) is not None: raise Fail("branch in a delay slot")
                run(s2, nxt, code, results, budget)
            return
        if issue(st, pc + 8, dlw, duw) is not None: raise Fail("branch in a delay slot")
        if ebit:
            results.append((st, pc + 16))
            return
        kind, target = branch
        if kind == "clipper":
            st.clipper = True
            results.append((st, None))
            return
        pc = target

def issue(st, pc, lw, uw):
    """Executes one pair; returns None or ('jump', pc) / ('fork', cond, taken pc, fallthrough pc, kind)."""
    loi = uw >> 31 & 1
    uu = upper_usage(uw)
    lu = lower_usage(lw) if not loi else upper_usage(0x2FF)
    # issue cycle (interlocks)
    t = st.cyc + 1
    for u in (uu, lu):
        for reg, lanes in u.vf_read:
            for c in lanes_of(lanes):
                t = max(t, st.vf_ready[(reg, c)])
        for r in u.vi_read:
            t = max(t, st.vi_ready[r])
        if u.acc_read:
            t = max(t, st.acc_ready)
    if not loi and (lu.pipeline == "fdiv" or lu.wait_q) and st.q_pending:
        t = max(t, st.q_pending[1])
    st.cyc = t
    if st.q_pending and st.q_pending[1] <= t:
        st.Q, st.q_pending = st.q_pending[0], None
    flags = []
    up = exec_upper(st, uw, st.Q, flags)
    up_regs = {tg for tg, _, _ in up if tg != "acc"}
    result = None
    if loi:
        st.I = ku(lw)
    else:
        result = exec_lower(st, pc, lw, lu, up_regs, t)
    for tg, c, v in up:
        if tg == "acc":
            st.acc[c] = v
        elif tg != 0:
            st.vf[tg][c] = v
            st.vf_ready[(tg, c)] = t + 4
    if any(tg == "acc" for tg, _, _ in up):
        st.acc_ready = t + 4
    return result

def exec_lower(st, pc, w, lu, up_regs, t):
    name = I.lower_name(w)
    dest = (w >> 21) & 15
    it, is_, id_ = (w >> 16) & 15, (w >> 11) & 15, (w >> 6) & 15
    ft, fs = (w >> 16) & 31, (w >> 11) & 31
    fsf, ftf = (w >> 21) & 3, (w >> 23) & 3
    vi = st.vi

    def wvf(reg, lanes_nodes, lat=4):
        if reg == 0 or reg in up_regs: return
        for c in lanes_of(dest):
            st.vf[reg][c] = lanes_nodes[c]
            st.vf_ready[(reg, c)] = t + lat

    def wvi(reg, value):
        if reg:
            vi[reg] = value
            st.vi_ready[reg] = t + 1

    if name == "NOP": return None
    if name == "LQ": wvf(ft, load_row(st, vi_add(vi[is_], vi_const(I.imm11(w))))); return None
    if name == "SQ": store_row(st, vi_add(vi[it], vi_const(I.imm11(w))), st.vf[fs], dest); return None
    if name == "LQI": wvf(ft, load_row(st, vi[is_])); wvi(is_, vi_add(vi[is_], vi_const(1))); return None
    if name == "LQD": wvi(is_, vi_add(vi[is_], vi_const(-1))); wvf(ft, load_row(st, vi[is_])); return None
    if name == "SQI": store_row(st, vi[it], st.vf[fs], dest); wvi(it, vi_add(vi[it], vi_const(1))); return None
    if name == "SQD": wvi(it, vi_add(vi[it], vi_const(-1))); store_row(st, vi[it], st.vf[fs], dest); return None
    if name in ("ILW", "ILWR"):
        addr = vi_add(vi[is_], vi_const(I.imm11(w) if name == "ILW" else 0))
        lanes = list(lanes_of(dest))
        if len(lanes) != 1: raise Fail("ILW with several lanes")
        wvi(it, lo16(load_row(st, addr)[lanes[0]]))
        return None
    if name in ("ISW", "ISWR"):
        addr = vi_add(vi[is_], vi_const(I.imm11(w) if name == "ISW" else 0))
        v = vi_node(vi[it])
        if mem_key(st, addr)[0] == st.batch and dest == 1 and v[0] == "ior" and ku(0x8000) in v[1:]:
            st.adc += 1  # an integer store into the batch's output: the backface (ADC) path
        store_row(st, addr, [vi_node(vi[it])] * 4, dest)
        return None
    if name == "IADDIU": wvi(it, vi_add(vi[is_], vi_const((w & 0x7FF) | ((w >> 10) & 0x7800)))); return None
    if name == "ISUBIU": wvi(it, vi_add(vi[is_], vi_const(-((w & 0x7FF) | ((w >> 10) & 0x7800))))); return None
    if name == "IADDI":
        i5 = (w >> 6) & 31
        wvi(it, vi_add(vi[is_], vi_const(i5 - 32 if i5 & 16 else i5))); return None
    if name == "IADD": wvi(id_, vi_add(vi[is_], vi[it])); return None
    if name == "ISUB": wvi(id_, vi_bin("isub", vi[is_], vi[it])); return None
    if name == "IAND": wvi(id_, vi_bin("iand", vi[is_], vi[it])); return None
    if name == "IOR": wvi(id_, vi_bin("ior", vi[is_], vi[it])); return None
    if name == "MOVE": wvf(ft, st.vf[fs]); return None
    if name == "MR32": s = st.vf[fs]; wvf(ft, [s[1], s[2], s[3], s[0]]); return None
    if name == "MTIR": wvi(it, lo16(st.vf[fs][fsf])); return None
    if name == "MFIR": wvf(ft, [("sext16", vi_node(vi[is_]))] * 4); return None
    if name in ("DIV", "SQRT", "RSQRT"):
        b = asf(st.vf[ft][ftf])
        if name == "DIV": v = ("div", asf(st.vf[fs][fsf]), b)
        elif name == "SQRT": v = ("sqrt", ("abs", b))
        else: v = ("div", asf(st.vf[fs][fsf]), ("sqrt", ("abs", b)))
        st.q_pending = (v, t + (13 if name == "RSQRT" else 7))
        return None
    if name == "WAITQ": return None
    if name == "XTOP":
        if st.batch is None: raise Fail("XTOP in setup")
        wvi(it, (st.batch, 0)); return None
    if name == "XGKICK":
        addr = vi[is_]
        key = mem_key(st, addr)
        rows = {off: list(lanes) for (sym, off), lanes in st.mem.items() if sym == key[0]}
        st.kicks.append((key, rows))
        return None
    if name in ("FMAND", "FMEQ", "FMOR", "FSAND", "FSEQ", "FSOR", "FCAND", "FCEQ", "FCOR", "FCGET"):
        if name in ("FCAND", "FCEQ", "FCOR"): wvi(1, flag_node(st, pc, name))
        else: wvi(it, flag_node(st, pc, name))
        return None
    if name in ("FCSET", "FSSET"): return None
    if name in ("B", "BAL"):
        if name == "BAL": wvi(it, vi_const((pc + 16) // 8))
        return ("jump", I.branch_target(pc, w))
    if name in ("JR", "JALR"):
        target = vi[is_]
        if name == "JALR": wvi(it, vi_const((pc + 16) // 8))
        if target[0] is not None: raise Fail("JR to a symbolic address")
        dest_pc = target[1] * 8
        if dest_pc >= CLIPPER_MIN: return ("clipper", dest_pc)
        return ("jump", dest_pc)
    if name in I.CONDITIONAL:
        a, b = vi[is_], vi[it]
        tgt = I.branch_target(pc, w)
        if name in ("IBEQ", "IBNE"):
            if a == b: eq = True
            elif a[0] is None and b[0] is None: eq = False
            elif a[0] == b[0]: eq = a[1] == b[1]
            else: eq = None
            if eq is not None:
                return ("jump", tgt) if eq == (name == "IBEQ") else ("jump", pc + 16)
            node = ("eq", vi_node(a), vi_node(b))
            kind = cond_kind(node)
            if kind in ("vertex", "init"): raise Fail("branch on a %s value" % kind)
            t_pc, f_pc = (tgt, pc + 16) if name == "IBEQ" else (pc + 16, tgt)
            return ("fork", node, t_pc, f_pc, kind)
        if a[0] is None:
            v = a[1] - 0x10000 if a[1] & 0x8000 else a[1]
            taken = {"IBLTZ": v < 0, "IBGTZ": v > 0, "IBLEZ": v <= 0, "IBGEZ": v >= 0}[name]
            return ("jump", tgt if taken else pc + 16)
        node = (name.lower(), vi_node(a))
        kind = cond_kind(node)
        if kind in ("vertex", "init"): raise Fail("branch on a %s value" % kind)
        return ("fork", node, tgt, pc + 16, kind)
    raise Fail("lower " + name)

# ---------------------------------------------------------------- one program
def program_code(blocks):
    code = [None] * (0x4000 // 8)
    for base, body in blocks:
        for i in range(len(body) // 8):
            code[(base + i * 8) // 8] = struct.unpack_from("<II", body, i * 8)
    return {k * 8: v for k, v in enumerate(code) if v is not None}

class Code(dict):
    def __len__(self): return 0x4000
    def __getitem__(self, pc): return self.get(pc)

def rename_batch(n, frm, to):
    if not isinstance(n, tuple): return n
    if n[0] in ("R", "H") and n[1] == frm:
        return (n[0], to) + n[2:]
    return tuple(rename_batch(c, frm, to) if isinstance(c, tuple) else c for c in n)

def shift_rows(n, by):
    if not isinstance(n, tuple): return n
    if n[0] == "R": return ("R", n[1], n[2] + by, n[3])
    return tuple(shift_rows(c, by) if isinstance(c, tuple) else c for c in n)

def analyse_program(blocks):
    code = Code(program_code(blocks))
    st = State()
    ends = []
    budget = [200000]
    run(st, 0, code, ends, budget)
    if len(ends) != 1 or ends[0][1] is None: raise Fail("setup forks or calls the clipper")
    setup, resume = ends[0]
    # The setup's kicks send rows the engine uploaded (the material A+D block); the program writes none of them.
    setup_kicks = []
    for (sym, off), rows in setup.kicks:
        if sym is not None or any(k[0] is None and off <= k[1] < off + 16 for k in setup.mem):
            raise Fail("setup kicks rows it computes")
        setup_kicks.append(off)
    setup.kicks = []
    # Two batches: the second must compute the same as the first (no state carried between batches
    # other than what the setup and the constants give).
    per_batch = []
    s = setup
    for b in ("B0", "B1"):
        s = s.clone()
        s.batch = ("B", b)
        s.kicks, s.conds, s.adc = [], [], 0
        s.mem = {k: v for k, v in s.mem.items() if k[0] is None}
        res = []
        run(s, resume, code, res, budget)
        per_batch.append(res)
        # continue the next batch from a no-clip, no-ADC end state with the first condition set
        normal = [r for r in res if r[1] is not None and not r[0].adc]
        if not normal: raise Fail("no path without clipper and ADC")
        s, resume = normal[0]
    return setup_kicks, per_batch

def contiguous(rows, base):
    out, r = {}, base
    while r in rows:
        out[r - base] = rows[r]
        r += 1
    return out

def r_rows(n, acc):
    if isinstance(n, tuple):
        if n[0] == "R": acc.add(n[2])
        for c in n[1:]: r_rows(c, acc)
    return acc

def match_groups(pk, j, nreg, limit=None):
    """Vertex groups from row j. Returns (stride, fns, order): fns[k] = (first, other) per output vertex
    an input vertex emits (k: a program may emit several, e.g. normal lines or ribbons); `first` is the
    function for input vertex 0 of the batch (a register carried from the previous vertex differs there);
    order = [(vertex, k)] as the packet sends them. The input stride is the one that explains the packet
    with the fewest functions; every row of a group must belong to the same input vertex."""
    groups = []
    while j + nreg <= len(pk) and (limit is None or len(groups) < limit):
        grp = [list(pk[j + k]) for k in range(nreg)]
        if nreg == 3:
            grp[0][3] = ku(0)  # STQ of REGS 0x412: the GS ignores the fourth word (some programs leave junk)
        highs = []
        for row in grp:
            rs = set()
            for n in row: r_rows(n, rs)
            if rs: highs.append(max(rs))
        if not highs: break
        groups.append((highs, grp))
        j += nreg
    if len(groups) < 2: return None
    best = None
    for stride in range(1, 9):
        vs = []
        for highs, grp in groups:
            v = {h // stride for h in highs}
            if len(v) != 1: break
            vs.append(v.pop())
        else:
            if len(set(vs)) < 2: continue
            firsts, others, order = [], [], []
            for v, (highs, grp) in zip(vs, groups):
                norm = [[shift_rows(n, -v * stride) for n in row] for row in grp]
                pool = firsts if v == 0 else others
                if norm in pool: k = pool.index(norm)
                else: k = len(pool); pool.append(norm)
                order.append((v, k))
            if others and len(firsts) != len(others): continue
            cand = (len(firsts) + len(others), stride, list(zip(firsts, others or firsts)), order)
            if best is None or cand[0] < best[0]: best = cand
    return best and best[1:]

def segments(pk):
    """A kicked GIF packet as tags with their data: ('prim', tag, nreg, stride, fn, order) or ('ad', tag, rows)."""
    out, j = [], 0
    while j in pk:
        tag = pk[j]
        best = None
        tag_x = asu(tag[0])
        limit = tag_x[1] & 0x7FFF if tag_x[0] == "ku" else None
        for nreg in (3, 2, 4, 1):
            m = match_groups(pk, j + 1, nreg, limit)
            if m and (best is None or len(m[2]) * nreg > len(best[3]) * best[0]):
                best = (nreg,) + m
        if best:
            nreg, stride, fn, order = best
            if tag_x[0] == "ku": order = order[:tag_x[1] & 0x7FFF]
            out.append(("prim", tag, nreg, stride, fn, order))
            j += 1 + nreg * len(best[3])
            if tag_x[0] != "ku" and order != [(v, k) for v in range(VERTICES) for k in range(len(fn))]:
                raise Fail("strip without a vertex per input vertex")
            # EOP: a constant tag with bit 15, or the batch's own tag (the PXVB header sets EOP);
            # rows after it are leftovers the GIF never reads
            if (tag_x[0] == "ku" and tag_x[1] & 0x8000) or tag_x[0] == "H":
                break
            continue
        # register data (A+D) up to the next tag that is followed by vertex groups
        k = j + 1
        while k in pk and not any(match_groups(pk, k + 1, n) for n in (3, 2, 4, 1)):
            k += 1
        out.append(("ad", tag, [pk[r] for r in range(j + 1, k)]))
        j = k
    return out

def describe(per_batch):
    """Per constant-condition set: the packets a batch kicks, as segments (see segments())."""
    variants = collections.OrderedDict()
    for st, nxt in per_batch[0]:
        if st.clipper: continue
        variants.setdefault(tuple(st.conds), []).append(st)
    for st, nxt in per_batch[1]:
        if st.clipper or st.adc: continue
        key = tuple((rename_batch(c, ("B", "B1"), ("B", "B0")), t) for c, t in st.conds)
        if key not in variants: raise Fail("second batch takes another constant path")
    out = collections.OrderedDict()
    for key, states in variants.items():
        plain = [s for s in states if not s.adc]
        if not plain: raise Fail("no path without ADC")
        best = plain[0]
        packets = []
        for (sym, off), rows in best.kicks:
            if sym is None:
                packets.append(("state", off))
                continue
            rows = {r: [rename_batch(n, ("B", "B0"), "b") for n in lanes] for r, lanes in rows.items()}
            segs = segments(contiguous(rows, off))
            if not any(sg[0] == "prim" for sg in segs): raise Fail("kick without vertices")
            packets.append(("packet", off, segs))
        for s in states:
            if s.adc and len(s.kicks) != len(best.kicks): raise Fail("ADC path kicks differently")
        out[key] = packets
    return out

def row_kind(lanes):
    if all(n[0] == "ftoi" and n[1] == 4 for n in lanes[:3]): return "xyzf"
    if all(is_float(n) for n in lanes[:3]): return "stq"
    if all(not is_float(n) for n in lanes): return "rgba"
    return "?"

def census(at):
    progs = {}
    for ptr in program_packets(at):
        progs[ptr] = mpg_blocks(at, ptr)
    out, failed = {}, {}
    for p, blocks in sorted(progs.items()):
        if sum(len(c) for _, c in blocks) // 8 <= 5: continue
        try:
            setup_kicks, per_batch = analyse_program(blocks)
            # adc: some batch path sets ADC (backface) on a kicked vertex
            adc = any(st.adc for st, _ in per_batch[0] if not st.clipper)
            out[p] = (setup_kicks, describe(per_batch), adc)
        except (Fail, Unsupported) as e:
            failed[p] = str(e)
    return out, failed

def show(n, depth=0):
    if not isinstance(n, tuple): return repr(n)
    if n[0] == "kf": return "%g" % n[1]
    if n[0] == "ku": return "%#x" % n[1]
    if n[0] == "R": return "R%d.%s" % (n[2], LANES[n[3]])
    if n[0] == "H": return "H%d.%s" % (n[2], LANES[n[3]])
    if n[0] == "C": return "C[%s].%s" % (show(n[1]), LANES[n[2]])
    return "%s(%s)" % (n[0], ", ".join(show(c) for c in n[1:]))

# ---------------------------------------------------------------- code generation
class Emitter:
    """Expression DAG -> statements in HLSL or C++ (one temporary per shared node)."""
    def __init__(self, lang):
        self.lang, self.lines, self.memo, self.n = lang, [], {}, 0
        self.uses_bones = False

    def tmp(self, typ, text):
        name = "t%d" % self.n
        self.n += 1
        self.lines.append("%s %s = %s;" % (typ, name, text))
        return name

    def f(self, n): return self.expr(asf(n))
    def u(self, n): return self.expr(asu(n)) if is_float(n) else self.expr(n)

    def lit_f(self, v):
        bits = struct.unpack("<I", struct.pack("<f", v))[0]
        if self.lang == "hlsl": return "asfloat(0x%08xu)" % bits
        return "std::bit_cast<float>(0x%08xu)" % bits

    def expr(self, n):
        if n in self.memo: return self.memo[n]
        k = n[0]
        hl = self.lang == "hlsl"
        F, U = ("float", "uint") if hl else ("float", "uint32_t")
        asfloat = "asfloat" if hl else "std::bit_cast<float>"
        asuint = "asuint" if hl else "std::bit_cast<uint32_t>"
        if k == "kf": return self.lit_f(n[1])
        if k == "ku": return "0x%xu" % n[1]
        if k == "R":
            if hl: out = "Rows[row %s %d].%s" % ("+" if n[2] >= 0 else "-", abs(n[2]), LANES[n[3]])
            else: out = "row[%d][%d]" % (n[2], n[3])
        elif k == "H":
            out = ("Rows[hdr + %d].%s" if hl else "hdr[%d][%d]") % ((n[2], LANES[n[3]]) if hl else (n[2], n[3]))
        elif k == "C":
            if not hl:
                out = "vu[(%s) & 0x3FFu][%d]" % (self.u(n[1]), n[2])
            elif n[1][0] == "ku":
                addr = n[1][1] & 0x3FF
                if addr not in CONST_ROWS: raise Fail("constant row %#x outside the GPU block" % addr)
                out = "Consts[cbase + %du].%s" % (CONST_ROWS.index(addr), LANES[n[2]])
            else:
                # indexed rows (bone palette): VU 0x180..0x1FF, block 2
                self.uses_bones = True
                out = "Consts[bbase + (((%s) - 0x180u) & 0x7Fu)].%s" % (self.u(n[1]), LANES[n[2]])
        elif k == "asf": out = "%s(%s)" % (asfloat, self.u(n[1]))
        elif k == "asu": out = "%s(%s)" % (asuint, self.f(n[1]))
        elif k in ("add", "sub", "mul", "div"):
            op = {"add": "+", "sub": "-", "mul": "*", "div": "/"}[k]
            out = "%s %s %s" % (self.f(n[1]), op, self.f(n[2]))
        elif k == "max": out = ("max(%s, %s)" if hl else "std::max(%s, %s)") % (self.f(n[1]), self.f(n[2]))
        elif k == "min": out = ("min(%s, %s)" if hl else "std::min(%s, %s)") % (self.f(n[1]), self.f(n[2]))
        elif k == "sqrt": out = ("sqrt(%s)" if hl else "std::sqrt(%s)") % self.f(n[1])
        elif k == "abs": out = ("abs(%s)" if hl else "std::fabs(%s)") % self.f(n[1])
        elif k == "itof":
            out = ("float(asint(%s))" if hl else "float(int32_t(%s))") % self.u(n[2])
            if n[1]: out += " * %s" % self.lit_f(1.0 / (1 << n[1]))
        elif k == "ftoi":
            v = self.f(n[2]) + ((" * %s" % self.lit_f(float(1 << n[1]))) if n[1] else "")
            out = ("asuint(int(clamp(%s, -2147483648.0, 2147483520.0)))" if hl else
                   "uint32_t(int32_t(std::clamp(%s, -2147483648.0f, 2147483520.0f)))") % v
        elif k == "lo16": out = "(%s) & 0xFFFFu" % self.u(n[1])
        elif k == "iadd": out = "(%s + %s) & 0xFFFFu" % (self.u(n[1]), self.u(n[2]))
        elif k == "isub": out = "(%s - %s) & 0xFFFFu" % (self.u(n[1]), self.u(n[2]))
        elif k == "iand": out = "%s & %s" % (self.u(n[1]), self.u(n[2]))
        elif k == "ior": out = "%s | %s" % (self.u(n[1]), self.u(n[2]))
        elif k == "sext16":
            out = ("asuint(int(%s << 16) >> 16)" if hl else "uint32_t(int32_t(%s << 16) >> 16)") % self.u(n[1])
        elif k == "eq": out = "%s == %s" % (self.u(n[1]), self.u(n[2]))
        else: raise Fail("cannot emit %s" % k)
        typ = "bool" if k == "eq" else (F if is_float(n) else U)
        name = self.tmp(typ, out)
        self.memo[n] = name
        return name

def find_w(n, acc):
    if isinstance(n, tuple):
        if n[0] == "div" and n[1] == F1: acc.add(n[2])
        for c in n[1:]: find_w(c, acc)
    return acc

def gs_vertices(fn_rows):
    """Rows of one group -> GS vertices (STQ, RGBAQ, XYZF rows; REGS 0x412 or 0x44 order by position)."""
    roles = {3: ("stq", "rgba", "xyzf"), 2: ("xyzf", "xyzf"), 1: ("xyzf",)}.get(len(fn_rows))
    if not roles: raise Fail("group of %d rows" % len(fn_rows))
    out, stq, rgba = [], None, None
    for role, row in zip(roles, fn_rows):
        if role == "stq": stq = row
        elif role == "rgba": rgba = row
        else:
            if not all(n[0] == "ftoi" and n[1] == 4 for n in row):
                raise Fail("XYZF row is not FTOI4")
            out.append((stq, rgba, row))
    return roles, out

def emit_vertex(stq, rgba, xyzf, lang="hlsl"):
    """One GS vertex of a group as a function of the batch rows: HLSL (GPU) or C++ (host path: clipping
    and culling need the divisor w, which the packed GS rows no longer carry)."""
    e = Emitter(lang)
    body = []
    if lang == "cpp":
        pos = [n[2] for n in xyzf]
        ws = set()
        for n in pos[:2]: find_w(n, ws)
        if len(ws) > 1: raise Fail("several perspective divisors")
        w = e.f(ws.pop()) if ws else "1.0f"
        px = [e.f(n) for n in pos]
        body.append("o.screen[0] = %s; o.screen[1] = %s; o.screen[2] = %s; o.screen[3] = %s;" % tuple(px))
        body.append("o.w = %s;" % w)
        if stq:
            body.append("o.stq[0] = %s; o.stq[1] = %s; o.stq[2] = %s;" % tuple(e.f(n) for n in stq[:3]))
        else:
            body.append("o.stq[0] = 0.0f; o.stq[1] = 0.0f; o.stq[2] = 1.0f;")
        if rgba:
            body.append("o.rgba[0] = (%s) & 0xFFu; o.rgba[1] = (%s) & 0xFFu; o.rgba[2] = (%s) & 0xFFu; o.rgba[3] = (%s) & 0xFFu;"
                        % tuple(e.u(n) for n in rgba))
            body.append("o.hasColor = true;")
        else:
            body.append("o.rgba[0] = o.rgba[1] = o.rgba[2] = o.rgba[3] = 0; o.hasColor = false;")
        return "\n".join("    " + l for l in e.lines + body), e.uses_bones
    pos = [n[2] for n in xyzf]  # FTOI4 sources: screen x/y (pixels), Z (depth units), fog
    ws = set()
    for n in pos[:2]: find_w(n, ws)
    if len(ws) > 1: raise Fail("several perspective divisors")
    w = e.f(ws.pop()) if ws else "1.0"
    px = [e.f(n) for n in pos]
    body.append("o.screen = float4(%s, %s, %s, %s);" % tuple(px))
    body.append("o.w = %s;" % w)
    if stq:
        body.append("o.stq = float3(%s, %s, %s);" % tuple(e.f(n) for n in stq[:3]))
    else:
        body.append("o.stq = float3(0.0, 0.0, 1.0);")
    if rgba:
        body.append("o.rgba = uint4(%s, %s, %s, %s) & 0xFFu;" % tuple(e.u(n) for n in rgba))
        body.append("o.hasColor = true;")
    else:
        body.append("o.rgba = 0; o.hasColor = false;")
    return "\n".join("    " + l for l in e.lines + body), e.uses_bones

def order_rule(order, k_count, n):
    """'each': every input vertex sends its k outputs in turn; 'pairs': line pairs (i+1, i)."""
    if order == [(v, k) for v in range(n) for k in range(k_count)]: return "each"
    if k_count == 1 and order == [x for i in range(n - 1) for x in ((i + 1, 0), (i, 0))]: return "pairs"
    return None

def emit_rows_cpp(rows, name):
    """CPU evaluation of tag / A+D rows (constant rows and the batch header only)."""
    e = Emitter("cpp")
    outs = [[e.u(n) for n in row] for row in rows]
    body = e.lines + ["out[%d][%d] = %s;" % (i, c, v) for i, row in enumerate(outs) for c, v in enumerate(row)]
    return ("inline void %s(const uint32_t (*vu)[4], const uint32_t (*hdr)[4], uint32_t (*out)[4])\n{\n" % name +
            "".join("    %s\n" % l for l in body) + "    (void)vu;\n    (void)hdr;\n}\n")

def emit_cond_cpp(conds, name):
    e = Emitter("cpp")
    terms = ["%s(%s)" % ("" if t else "!", e.expr(c) if c[0] == "eq" else "%s != 0u" % e.u(c)) for c, t in conds]
    body = ["(void)vu;"] + e.lines + ["return %s;" % (" && ".join(terms) or "true")]
    return ("inline bool %s(const uint32_t (*vu)[4])\n{\n" % name + "".join("    %s\n" % l for l in body) +
            "}\n")

def emit_group_cpp(rows, name):
    """CPU evaluation of one output group: the rows exactly as the program writes them (verifier)."""
    e = Emitter("cpp")
    outs = [[e.u(n) for n in row] for row in rows]
    body = e.lines + ["out[%d][%d] = %s;" % (i, c, v) for i, row in enumerate(outs) for c, v in enumerate(row)]
    return ("inline void %s(const uint32_t (*row)[4], const uint32_t (*hdr)[4], const uint32_t (*vu)[4], "
            "uint32_t (*out)[4])\n{\n    (void)row;\n    (void)hdr;\n    (void)vu;\n" % name +
            "".join("    %s\n" % l for l in body) + "}\n")

def generate(at, hlsl_path, header_path):
    global VERTICES
    census3, failed = census(at)
    if failed: raise Fail("programs failed: %s" % failed)
    VERTICES = 4
    try:
        census4, failed4 = census(at)
    finally:
        VERTICES = 3
    if failed4: raise Fail("programs failed with 4 vertices: %s" % failed4)
    fn_ids, fn_bodies, cpu_bodies = {}, [], []
    cpp_ids, cpp_funcs = {}, []

    def cpp_fn(make, kind):
        key = make("X")
        if key not in cpp_ids:
            name = "%s%d" % (kind, len(cpp_ids))
            cpp_ids[key] = name
            cpp_funcs.append(make(name))
        return cpp_ids[key]

    def vertex_fn(stq, rgba, xyzf):
        body, bones = emit_vertex(stq, rgba, xyzf)
        if bones: cur_bones[0] = True
        if body not in fn_ids:
            fn_ids[body] = len(fn_bodies)
            fn_bodies.append(body)
            cpu_bodies.append(emit_vertex(stq, rgba, xyzf, "cpp")[0])
        return fn_ids[body]

    programs, bone_programs, cur_bones = [], set(), [False]
    for p in sorted(census3):
        cur_bones[0] = False
        setup_kicks = census3[p][0]
        variants3, variants4 = list(census3[p][1].items()), list(census4[p][1].items())
        if len(variants3) != len(variants4): raise Fail("%#x: variants differ with 4 vertices" % p)
        variants = []
        for (conds, packets), (_, packets4) in zip(variants3, variants4):
            cond = cpp_fn(lambda nm: emit_cond_cpp(conds, nm), "cond")
            if len(packets) != len(packets4): raise Fail("%#x: packets differ with 4 vertices" % p)
            pk_out = []
            for pk, pk4 in zip(packets, packets4):
                if pk[0] == "state":
                    pk_out.append(("state", pk[1]))
                    continue
                if len(pk[2]) != len(pk4[2]): raise Fail("%#x: segments differ with 4 vertices" % p)
                segs = []
                for sg, sg4 in zip(pk[2], pk4[2]):
                    if sg[0] == "ad":
                        rows = [sg[1]] + sg[2]
                        segs.append(("ad", cpp_fn(lambda nm: emit_rows_cpp(rows, nm), "rows"), len(rows)))
                        continue
                    _, tag, nreg, stride, fns, order = sg
                    rule = order_rule(order, len(fns), VERTICES)
                    if (not rule or sg4[0] != "prim" or sg4[3] != stride or
                            order_rule(sg4[5], len(sg4[4]), 4) != rule):
                        raise Fail("%#x: vertex order %s does not hold for any count" % (p, order))
                    # A constant NLOOP that changes with the vertex count is the count of output groups
                    # (the program counts them in its loop): the renderer sets it from the batch.
                    # (NLOOP = groups x a constant factor when the tag's NREG is smaller than the group)
                    count_nloop = 0
                    if sg4[1] != tag:
                        t3, t4 = asu(tag[0]), asu(sg4[1][0])
                        m = (t3[1] & 0x7FFF) // len(order) if t3[0] == "ku" else 0
                        if (t3[0] != "ku" or t4[0] != "ku" or list(sg4[1][1:]) != list(tag[1:]) or not m or
                                (t3[1] & ~0x7FFF) != (t4[1] & ~0x7FFF) or (t3[1] & 0x7FFF) != m * len(order) or
                                (t4[1] & 0x7FFF) != m * len(sg4[5])):
                            raise Fail("%#x: GIF tag changes with the vertex count" % p)
                        count_nloop = m
                        tag = [ku(t3[1] & ~0x7FFF)] + list(tag[1:])
                    tagfn = cpp_fn(lambda nm: emit_rows_cpp([tag], nm), "rows")
                    ks, gs = [], []
                    for first, other in fns:
                        gs.append((cpp_fn(lambda nm: emit_group_cpp(first, nm), "group"),
                                   cpp_fn(lambda nm: emit_group_cpp(other, nm), "group")))
                        roles, gv_first = gs_vertices(first)
                        _, gv_other = gs_vertices(other)
                        ks.append([(vertex_fn(*a), vertex_fn(*b)) for a, b in zip(gv_first, gv_other)])
                    segs.append(("prim", tagfn, nreg, stride, rule, ks, count_nloop, gs))
                pk_out.append(("packet", pk[1], segs))
            variants.append((cond, pk_out))
        programs.append((p, variants, setup_kicks, census3[p][2]))
        if cur_bones[0]: bone_programs.add(p)
    print("programs", len(programs), "vertex functions", len(fn_bodies), "cpu functions", len(cpp_funcs))
    lim = dict(variants=max(len(v) for _, v, _, _ in programs),
               packets=max(len(pk) for _, v, _, _ in programs for _, pk in v),
               segments=max(len(x[2]) for _, v, _, _ in programs for _, pk in v for x in pk if x[0] == "packet"),
               outputs=max(len(s[5]) for _, v, _, _ in programs for _, pk in v for x in pk if x[0] == "packet"
                           for s in x[2] if s[0] == "prim"),
               sub=max(len(k) for _, v, _, _ in programs for _, pk in v for x in pk if x[0] == "packet"
                       for s in x[2] if s[0] == "prim" for k in s[5]))
    print("limits", lim)
    head = ("// Generated by tools/vu1recomp/vu1_to_hlsl.py from SLUS_215.67 - do not edit, do not commit.\n")
    if hlsl_path:
        with open(hlsl_path, "w", newline="\n") as f:
            f.write(head + "// The engine's VU1 model programs as GPU vertex functions. Rows: the batch rows (hdr: its two\n"
                    "// header rows, row: this vertex's first row); Consts: the VU1 data rows the draw was made with.\n\n"
                    "struct VuOut\n{\n    float4 screen; // x, y in GS pixels, z in depth units, fog 0..255 (FTOI4 sources)\n"
                    "    float w;       // the program's perspective divisor (1 when it has none)\n"
                    "    float3 stq;\n    uint4 rgba;\n    bool hasColor; // false: the colour comes from GS state\n};\n\n")
            for i, body in enumerate(fn_bodies):
                f.write("void vuFn%d(uint row, uint hdr, uint cbase, uint bbase, out VuOut o)\n{\n%s\n}\n\n" % (i, body))
            f.write("void vuVertex(uint fn, uint row, uint hdr, uint cbase, uint bbase, out VuOut o)\n{\n    switch (fn)\n    {\n")
            for i in range(len(fn_bodies)):
                f.write("    case %du: vuFn%d(row, hdr, cbase, bbase, o); break;\n" % (i, i))
            f.write("    default: vuFn0(row, hdr, cbase, bbase, o); break;\n    }\n}\n")
    if header_path:
        L = lim
        with open(header_path, "w", newline="\n") as f:
            f.write(head + "// What each VU1 model program sends to the GS, per constant-condition variant, for one batch.\n"
                    "// Tags and A+D rows are evaluated here from the VU1 data rows and the batch header; vertices by\n"
                    "// the GPU functions vuFnN (sfexa_native_vu1.hlsli).\n#pragma once\n"
                    "#include <algorithm>\n#include <bit>\n#include <cmath>\n#include <cstdint>\n\n"
                    "namespace SfexaNative::Vu1Gen\n{\n")
            for text in cpp_funcs: f.write(text + "\n")
            f.write("// Host path: one GS vertex of a group (the same function as vuFnN in the HLSL), with its divisor w.\n"
                    "struct VuOut\n{\n    float screen[4]; // x, y in GS pixels, z in depth units, fog (FTOI4 sources)\n"
                    "    float w;         // perspective divisor (1 when the program has none)\n"
                    "    float stq[3];\n    uint32_t rgba[4];\n    bool hasColor;   // false: the colour comes from GS state\n};\n"
                    "using VertexFn = void (*)(const uint32_t (*row)[4], const uint32_t (*hdr)[4], const uint32_t (*vu)[4], VuOut &o);\n\n")
            for i, body in enumerate(cpu_bodies):
                f.write("inline void vuCpu%d(const uint32_t (*row)[4], const uint32_t (*hdr)[4], const uint32_t (*vu)[4], VuOut &o)\n"
                        "{\n    (void)row;\n    (void)hdr;\n    (void)vu;\n%s\n}\n\n" % (i, body))
            f.write("inline constexpr VertexFn kVertexFns[] = {%s};\n\n" % ", ".join("vuCpu%d" % i for i in range(len(cpu_bodies))))
            f.write("using RowsFn = void (*)(const uint32_t (*vu)[4], const uint32_t (*hdr)[4], uint32_t (*out)[4]);\n"
                    "using CondFn = bool (*)(const uint32_t (*vu)[4]);\n"
                    "using GroupFn = void (*)(const uint32_t (*row)[4], const uint32_t (*hdr)[4], const uint32_t (*vu)[4], uint32_t (*out)[4]);\n\n"
                    "// Each: every input vertex sends its outputs in turn; Pairs: lines (i+1, i) for i = 0..n-2.\n"
                    "enum class Order : uint8_t { Each, Pairs };\n"
                    "struct Fn { uint16_t first, other; }; // GPU function for input vertex 0 / the others\n"
                    "struct Segment\n{\n    bool prim;          // false: A+D register rows\n"
                    "    RowsFn rows;        // prim: the GIF tag; A+D: tag and register rows\n    uint8_t rowCount;\n"
                    "    uint8_t nloopPerGroup; // prim, non-zero: NLOOP = output groups of the batch x this (OR it into the tag)\n"
                    "    uint8_t nreg, stride; // rows per output group; input rows per vertex\n    Order order;\n"
                    "    uint8_t outputs;    // output groups per input vertex\n"
                    "    uint8_t gsVertices; // GS vertices per group (XYZF rows)\n"
                    "    Fn fn[%d][%d];\n" % (L["outputs"], L["sub"]) +
                    "    GroupFn group[%d][2]; // CPU: the group rows as the program writes them (first / other vertex)\n};\n" % L["outputs"] +
                    "// stateRow != 0: the program kicks the A+D packet the engine uploaded at that VU row; otherwise it\n"
                    "// kicks these segments from batch + offset.\n"
                    "struct Packet { uint16_t stateRow; uint16_t offset; uint8_t segmentCount; Segment segments[%d]; };\n" % L["segments"] +
                    "struct Variant { CondFn cond; uint8_t packetCount; Packet packets[%d]; };\n" % L["packets"] +
                    "// setupKick: VU row of the A+D block the program's setup sends on MSCAL (0: none). bones: reads rows\n"
                    "// 0x180 + index from the vertex data (GPU block 2, see kConstRows). adc: the program culls back faces\n"
                    "// (sets ADC on kicked vertices; the generated functions describe the path that does not).\n"
                    "struct Program { uint32_t packet; uint16_t setupKick; bool bones; bool adc; uint8_t variantCount; Variant variants[%d]; };\n\n" % L["variants"] +
                    "// GPU constant block 1: these VU rows, in this order; block 2: rows 0x180..0x1FF.\n"
                    "inline constexpr uint16_t kConstRows[] = {%s};\n\n" % ", ".join("%#x" % r for r in CONST_ROWS) +
                    "inline constexpr Program kPrograms[] = {\n")
            for p, variants, setup_kicks, adc in programs:
                vs = []
                for cond, pks in variants:
                    ps = []
                    for pk in pks:
                        if pk[0] == "state":
                            ps.append("{%#x, 0, 0, {}}" % pk[1])
                            continue
                        ss = []
                        for sg in pk[2]:
                            if sg[0] == "ad":
                                ss.append("{false, %s, %d, 0, 0, 0, Order::Each, 0, 0, {}, {}}" % (sg[1], sg[2]))
                            else:
                                _, tagfn, nreg, stride, rule, ks, cn, gs = sg
                                fn = "{%s}" % ", ".join("{%s}" % ", ".join("{%d, %d}" % x for x in k) for k in ks)
                                gf = "{%s}" % ", ".join("{%s, %s}" % g for g in gs)
                                ss.append("{true, %s, 1, %d, %d, %d, Order::%s, %d, %d, %s, %s}" % (
                                    tagfn, cn, nreg, stride, rule.capitalize(), len(ks), len(ks[0]), fn, gf))
                        ps.append("{0, %#x, %d, {%s}}" % (pk[1], len(ss), ", ".join(ss)))
                    vs.append("{%s, %d, {%s}}" % (cond, len(ps), ", ".join(ps)))
                if len(setup_kicks) > 1: raise Fail("%#x: several setup kicks" % p)
                f.write("    {%#08x, %#x, %s, %s, %d, {%s}},\n" % (p, setup_kicks[0] if setup_kicks else 0,
                        "true" if p in bone_programs else "false", "true" if adc else "false", len(vs), ", ".join(vs)))
            f.write("};\n} // namespace SfexaNative::Vu1Gen\n")

def main():
    at = load(sys.argv[1])
    verbose = "-v" in sys.argv
    if "--hlsl" in sys.argv or "--header" in sys.argv:
        generate(at, sys.argv[sys.argv.index("--hlsl") + 1] if "--hlsl" in sys.argv else None,
                 sys.argv[sys.argv.index("--header") + 1] if "--header" in sys.argv else None)
        return
    progs = {}
    for ptr in program_packets(at):
        progs[ptr] = mpg_blocks(at, ptr)
    ok, failed = 0, collections.Counter()
    for p, blocks in sorted(progs.items()):
        if sum(len(c) for _, c in blocks) // 8 <= 5: continue
        try:
            _, pb = analyse_program(blocks)
            d = describe(pb)
            ok += 1
            if verbose:
                print("%#08x variants %d paths %d/%d" % (p, len(d), len(pb[0]), len(pb[1])))
        except (Fail, Unsupported) as e:
            failed[str(e)] += 1
            if verbose: print("%#08x FAIL %s" % (p, e))
    print("analysed", ok, "failed", sum(failed.values()))
    if "--hlsl" in sys.argv or "--header" in sys.argv:
        generate(at, sys.argv[sys.argv.index("--hlsl") + 1] if "--hlsl" in sys.argv else None,
                 sys.argv[sys.argv.index("--header") + 1] if "--header" in sys.argv else None)
    for k, v in failed.most_common(): print("  %3d %s" % (v, k))

if __name__ == "__main__":
    main()

# ---------------------------------------------------------------- packet layout
