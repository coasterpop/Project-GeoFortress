#!/usr/bin/env python3
"""Ahead-of-time recompiler for VU1 microprograms.

Input: 16 KiB VU1 code memory images (vu1_<fnv64>.bin, saved by the runner with PS2X_VU1_DUMP).
Output: one C++ file per image under the given directory (ROM-derived: never commit it). Each file
defines a Vu1CompiledProgram registered by the image hash; the runtime runs it instead of the VU1
interpreter whenever the VU1 code memory hashes to that value.

The generated code must behave exactly like the interpreter (ps2xRuntime/src/lib/vu/ps2_vu1_*.cpp).
The model is documented in ps2xRuntime/include/runtime/vu/vu1_exec.h; here:
  - instruction usage (reads that stall, write latencies) mirrors decodeUpperUsage/decodeLowerUsage;
  - a pair computes its upper result into temporaries, runs the lower instruction, then commits the
    upper result (the interpreter's upperVfShadowReg / suppressedLowerVf rules);
  - branches and the E bit execute their delay slot, as VU1Interpreter::run does;
  - interlock checks that can never fire are left out (stall_bounds), FMACs on 2+ lanes use SSE/AVX
    (Vu1Exec::V4, fmacExact4), XGKICK is caught up lazily before stores (Vu1Exec::syncKick).
Anything outside the supported census raises an error at generation time; PS2X_VU1_VERIFY=1 checks
the generated code against the interpreter run by run.

Usage: vu1recomp.py <out_dir> <image.bin> [<image.bin> ...]
"""
import glob
import hashlib
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import vu1isa  # noqa: E402

LANES = "xyzw"


def lane_bit(c):
    return 1 << (3 - c)


def lanes_of(dest):
    return [c for c in range(4) if dest & lane_bit(c)]


class Unsupported(Exception):
    pass


def share_chunk(lines, start, chunks):
    """Give an identical emitted chunk the same link-once symbol in every image."""
    parameters = lines[start]
    definition = "\n".join([parameters, *lines[start + 1:]])
    symbol = "chunk_" + hashlib.sha256(definition.encode("ascii")).hexdigest()
    if symbol in chunks:
        del lines[start:]
    else:
        lines[start] = "inline uint32_t " + symbol + parameters
        chunks.add(symbol)
    return symbol


# ---------------------------------------------------------------- instruction fields
def DEST(i): return (i >> 21) & 0xF
def FT(i): return (i >> 16) & 0x1F
def FS(i): return (i >> 11) & 0x1F
def FD(i): return (i >> 6) & 0x1F
def VIT(i): return (i >> 16) & 0xF
def VIS(i): return (i >> 11) & 0xF
def VID(i): return (i >> 6) & 0xF


def imm11(i):
    v = i & 0x7FF
    return v - 0x800 if v & 0x400 else v


def imm15(i):
    # IADDIU/ISUBIU take an unsigned 15-bit immediate (0..0x7FFF), like the interpreter.
    return ((i >> 21) & 0xF) << 11 | (i & 0x7FF)


def imm5(i):
    v = (i >> 6) & 0x1F
    return v - 32 if v & 0x10 else v


class Usage:
    def __init__(self):
        self.vf_read = []          # (reg, lanes)
        self.vf_write = (0, 0)     # (reg, lanes)
        self.vi_read = set()
        self.vi_write = set()
        self.acc_read = 0
        self.acc_write = 0
        self.latency = 0
        self.vf_latency = 0
        self.vi_latency = 0
        self.pipeline = None
        self.wait_q = False
        self.wait_p = False
        self.delays_branch = False

    def rvf(self, reg, lanes):
        if reg != 0 and lanes:
            self.vf_read.append((reg, lanes))

    def wvf(self, reg, lanes):
        if reg != 0:
            self.vf_write = (reg, lanes)


# ---------------------------------------------------------------- upper instructions
PRODUCT_SUM_OPS = set(range(0x08, 0x10)) | {0x21, 0x23, 0x25, 0x27, 0x29, 0x2D, 0x2E}
PRODUCT_SUM_SPECIAL = set(range(0x08, 0x10)) | {0x21, 0x23, 0x25, 0x27, 0x29, 0x2D}


def upper_usage(w):
    u = Usage()
    u.pipeline = "fmac"
    u.latency = 4
    op = w & 0x3F
    dest, fs, ft, fd = DEST(w), FS(w), FT(w), FD(w)
    if op <= 0x2F:
        u.rvf(fs, dest)
        u.wvf(fd, dest)
        if op <= 0x1B:
            u.rvf(ft, lane_bit(op & 3))
        elif op >= 0x28:
            u.rvf(ft, 0xE if op == 0x2E else dest)
        if op in PRODUCT_SUM_OPS:
            u.acc_read = dest
        return u
    if op >= 0x3C:
        sp = (w & 3) | ((w >> 4) & 0x7C)
        writes_acc = sp <= 0x0F or 0x18 <= sp <= 0x1C or sp == 0x1E or 0x20 <= sp <= 0x2A or 0x2C <= sp <= 0x2E
        if writes_acc:
            u.rvf(fs, dest)
            if sp <= 0x1B:
                u.rvf(ft, lane_bit(sp & 3))
            elif 0x28 <= sp <= 0x2E:
                u.rvf(ft, 0xE if sp == 0x2E else dest)
            u.acc_write = dest
            if sp in PRODUCT_SUM_SPECIAL:
                u.acc_read = dest
        elif 0x10 <= sp <= 0x17 or sp == 0x1D:
            u.rvf(fs, dest)
            u.wvf(ft, dest)
        elif sp == 0x1F:
            u.rvf(fs, 0xE)
            u.rvf(ft, 0x1)
        elif sp not in (0x2F, 0x30):
            raise Unsupported("reserved upper %08x" % w)
        return u
    raise Unsupported("reserved upper %08x" % w)


def vf(reg, c):
    return "s.vf[%d][%d]" % (reg, c)


# Flag pipelines the image being compiled needs (compile_image sets them). An image that never reads the
# MAC/status flags (FMEQ/FMAND/FMOR/FSEQ/FSAND/FSOR) gets FMAC code without flags: the same float
# expression, clamped like the interpreter's results (denormal -> signed zero, overflow -> signed max),
# no flag queue. Likewise CLIP is dropped when nothing reads the clip flags (FCEQ/FCAND/FCOR/FCGET).
# VU1RECOMP_EXACT_FLAGS=1 keeps every flag.
FLAGS = {"mac_status": True, "clip": True}
MAC_STATUS_READS = {0x14, 0x16, 0x17, 0x18, 0x1A, 0x1B}
STATUS_READS = {0x14, 0x16, 0x17}
MAC_READS = {0x18, 0x1A, 0x1B}
CLIP_READS = {0x10, 0x12, 0x13, 0x1C}
# Pairs whose FMAC flags no MAC read can observe (flag_liveness), and whether the pair being emitted is one.
LEAN_PCS = set()
CURRENT = {"lean": False}
# pc -> {(kind, index): bound} from stall_bounds; empty: every read is checked
STALL_BOUNDS = {}
# FMACs without flags on two or more lanes compute all four lanes with SSE (VU1RECOMP_VECTOR=0: per lane)
VECTOR = os.environ.get("VU1RECOMP_VECTOR", "1") == "1"
FLAG_LATENCY = 4  # an FMAC's flags land 4 cycles after issue; every pair takes at least one cycle


def writes_mac(w):
    """The upper instruction queues MAC/status flags (fmac/cross_fmac in emit_upper)."""
    if not lanes_of(DEST(w)):
        return False
    op = w & 0x3F
    if op < 0x3C:
        return not (0x10 <= op <= 0x17 or op in (0x1D, 0x1F, 0x2B, 0x2F))
    sp = (w & 3) | ((w >> 4) & 0x7C)
    return sp <= 0x0F or 0x18 <= sp <= 0x1C or sp == 0x1E or 0x20 <= sp <= 0x2E


def max_stall(p):
    """Upper bound of the cycles pair p can stall before it issues (FLAG_LATENCY: unknown), from the same
    interlock terms emit_pair checks."""
    bound = STALL_BOUNDS.get(p.pc)
    if bound is None:
        return FLAG_LATENCY
    lu, uu = p.lu, p.uu
    if lu.pipeline in ("fdiv", "efu", "xgkick") or lu.wait_q or lu.wait_p:
        return FLAG_LATENCY
    keys = []
    for usage in (uu, lu):
        keys += [("vf", (reg, c)) for reg, lanes in usage.vf_read for c in lanes_of(lanes)]
        keys += [("vi", reg) for reg in usage.vi_read]
        keys += [("acc", c) for c in lanes_of(usage.acc_read)]
    return min(FLAG_LATENCY, max([0] + [bound.get(k, 0) for k in keys]))


def flag_liveness(pairs):
    """Pairs whose MAC flags some MAC read (FMEQ/FMAND/FMOR) can see. A read sees the newest FMAC that has
    landed (issued at least FLAG_LATENCY cycles before the read). Walking back from each read with the
    least and the most cycles since each pair (one per pair; the most adds max_stall), an FMAC that cannot
    have landed yet is skipped, one that may have landed is kept, and the walk ends at the first one that
    has surely landed. Program ends, dynamic jumps (JR/JALR: the code there may read), exits to the
    interpreter and D/T halts count as reads, so the flags are exact wherever execution leaves the code
    that was analysed."""
    succ = {pc: set() for pc in pairs}
    exits = set()

    def link(src, dst):
        if dst in pairs:
            succ[src].add(dst)
        else:
            exits.add(src)

    for pc, p in pairs.items():
        if p.d_bit or p.t_bit:
            exits.add(pc)
        if p.branch:
            kind, cond, tgt, dyn = p.branch
            ds = pc + 8
            link(pc, ds)
            if kind == "cond":
                link(ds, tgt)
                link(ds, pc + 16)
            elif kind == "jump":
                link(ds, tgt)
            else:
                exits.add(ds)
            link(ds, ds + 8)  # if the delay slot is also entered on its own
        elif p.e_bit:
            link(pc, pc + 8)
            exits.add(pc + 8)
        else:
            link(pc, pc + 8)
    preds = {pc: set() for pc in pairs}
    for src, dsts in succ.items():
        for dst in dsts:
            preds[dst].add(src)

    reads = {pc for pc, p in pairs.items() if not p.i_bit and ((p.lower >> 25) & 0x7F) in MAC_READS}
    stall = {pc: max_stall(p) for pc, p in pairs.items()}
    live = set()
    for start in reads | exits:
        # (pair, least cycles, most cycles) from that pair's issue to the read's issue; after an exit any
        # number of cycles may pass before the next read.
        stack, seen = [(start, 0, 0 if start in reads else FLAG_LATENCY)], set()
        while stack:
            node, low, high = stack.pop()
            if (node, low, high) in seen:
                continue
            seen.add((node, low, high))
            if writes_mac(pairs[node].upper) and high >= FLAG_LATENCY:
                live.add(node)
                if low >= FLAG_LATENCY:
                    continue
            for prev in preds[node]:
                stack.append((prev, min(low + 1, FLAG_LATENCY), min(high + 1 + stall[node], FLAG_LATENCY)))
    return {pc for pc, p in pairs.items() if writes_mac(p.upper)} - live


def pair_writes(p):
    """(kind, index, latency) of the register ready cycles a pair sets, as emit_pair writes them."""
    w = []
    lreg, llanes = p.lu.vf_write
    if lreg and not p.suppress_lower_vf:
        w += [("vf", (lreg, c), p.lu.vf_latency or p.lu.latency) for c in lanes_of(llanes)]
    ureg, ulanes = p.uu.vf_write
    if ureg:
        w += [("vf", (ureg, c), p.uu.vf_latency or p.uu.latency) for c in lanes_of(ulanes)]
    w += [("vi", reg, p.lu.vi_latency or p.lu.latency) for reg in p.lu.vi_write]
    w += [("acc", c, 1) for c in lanes_of(p.uu.acc_write)]
    return w


def stall_bounds(pairs, dynamic_targets):
    """For every pair, an upper bound of (ready cycle - current cycle) per register read when the pair
    issues: a read whose bound is 0 can never stall, so its interlock check is left out. Every pair takes
    at least one cycle (tick), so a write of latency L leaves at most L - 1 after its pair, one less per
    pair after that. The compiled code is entered from outside only with every write landed (bound 0);
    dynamic jumps (JR/JALR) reach only dynamic_targets, which take the join of all their sources."""
    succ = {pc: set() for pc in pairs}
    dyn_sources = set()
    for pc, p in pairs.items():
        def link(src, dst):
            if dst in pairs:
                succ[src].add(dst)
        if p.branch:
            kind, cond, tgt, dyn = p.branch
            ds = pc + 8
            link(pc, ds)
            if kind == "cond":
                link(ds, tgt)
                link(ds, pc + 16)
            elif kind == "jump":
                link(ds, tgt)
            else:
                dyn_sources.add(ds)
            link(ds, ds + 8)  # the delay slot entered on its own runs on
        elif p.e_bit:
            link(pc, pc + 8)
        else:
            link(pc, pc + 8)
    writes = {pc: pair_writes(p) for pc, p in pairs.items()}
    bound_in = {pc: {} for pc in pairs}

    def out_of(pc):
        out = {k: v - 1 for k, v in bound_in[pc].items() if v > 1}
        for kind, idx, lat in writes[pc]:
            if lat > 1:
                out[(kind, idx)] = max(out.get((kind, idx), 0), lat - 1)
            else:
                out.pop((kind, idx), None)
        return out

    def merge(dst, src):
        changed = False
        for k, v in src.items():
            if v > dst.get(k, 0):
                dst[k] = v
                changed = True
        return changed

    work = list(pairs)
    while work:
        pc = work.pop()
        out = out_of(pc)
        targets = set(succ[pc])
        if pc in dyn_sources:
            targets |= dynamic_targets
        for nxt in targets:
            if merge(bound_in[nxt], out):
                work.append(nxt)
    return bound_in


def norm_bit(reg, c):
    return 1 << (reg * 4 + c)


ACC_BITS = 128  # bit 128 + c: ACC lane c
VF0_MASK = sum(norm_bit(0, c) for c in range(4))  # vf0 is (0, 0, 0, 1): always normalized


def upper_result_normalized(w):
    """The upper result is what N() would leave unchanged: FMAC, MINI/MAX and ABS results go through
    N()/normalizeResult (or come from normalized operands), ITOF of a 32-bit integer cannot be denormal
    or infinite. Only FTOI writes raw integer bits."""
    if (w & 0x3F) < 0x3C:
        return True
    sp = (w & 3) | ((w >> 4) & 0x7C)
    return not 0x14 <= sp <= 0x17


def norm_analysis(pairs, forced_entries):
    """For every pair, the VF/ACC lanes (norm_bit / ACC_BITS mask) that are surely normalized when it
    issues, so their operand N() can be left out. Lower writes (LQ, MOVE, MFIR, ...) are unknown, upper
    results are normalized (upper_result_normalized). forced_entries (program starts, JR targets) know
    nothing; the compiled code checks the mask of any other pair it is entered at from outside
    (normEntryOk) and leaves the run to the interpreter when a lane is not normalized."""
    succ = {pc: set() for pc in pairs}
    for pc, p in pairs.items():
        def link(src, dst):
            if dst in pairs:
                succ[src].add(dst)
        if p.branch:
            kind, cond, tgt, dyn = p.branch
            ds = pc + 8
            link(pc, ds)
            if kind in ("cond", "jump"):
                link(ds, tgt)
            link(ds, pc + 16)
        else:
            link(pc, pc + 8)
    full = (1 << (ACC_BITS + 4)) - 1
    norm_in = {pc: (0 if pc in forced_entries else full) for pc in pairs}

    def out_of(pc):
        p = pairs[pc]
        m = norm_in[pc]
        lreg, llanes = p.lu.vf_write
        if lreg and not p.suppress_lower_vf:
            for c in lanes_of(llanes):
                m &= ~norm_bit(lreg, c)
        ureg, ulanes = p.uu.vf_write
        ok = upper_result_normalized(p.upper)
        for c in (lanes_of(ulanes) if ureg else []):
            m = (m | norm_bit(ureg, c)) if ok else (m & ~norm_bit(ureg, c))
        for c in lanes_of(p.uu.acc_write):
            m |= 1 << (ACC_BITS + c)
        return m

    work = list(pairs)
    while work:
        pc = work.pop()
        out = out_of(pc)
        for nxt in succ[pc]:
            if nxt in forced_entries:
                continue
            merged = norm_in[nxt] & out
            if merged != norm_in[nxt]:
                norm_in[nxt] = merged
                work.append(nxt)
    return {pc: m | VF0_MASK for pc, m in norm_in.items()}


# pc -> mask of lanes known normalized at the pair's issue (norm_analysis); CURRENT["norm"] for the pair
# being emitted (VF0_MASK: N() on every operand except vf0)
NORM_IN = {}


def emit_upper(w, out):
    """Code computing the upper result. Returns (commit lines, kind) where kind tells which register
    the temporaries go to."""
    op = w & 0x3F
    dest, fs, ft, fd = DEST(w), FS(w), FT(w), FD(w)
    L = lanes_of(dest)
    commit = []
    special = (w & 3) | ((w >> 4) & 0x7C) if op >= 0x3C else None

    known = CURRENT.get("norm", VF0_MASK)

    def nv(reg, c):
        """Operand lane: N() unless norm_analysis proved it normalized."""
        return vf(reg, c) if known & norm_bit(reg, c) else "Vu1Exec::N(%s)" % vf(reg, c)

    def nv4(reg):
        if all(known & norm_bit(reg, c) for c in L):
            return "Vu1Exec::load4(s.vf[%d])" % reg
        return "Vu1Exec::N4(Vu1Exec::load4(s.vf[%d]))" % reg

    def nacc(c):
        return "s.acc[%d]" % c if known >> (ACC_BITS + c) & 1 else "Vu1Exec::N(s.acc[%d])" % c

    def nacc4():
        if all(known >> (ACC_BITS + c) & 1 for c in L):
            return "Vu1Exec::load4(s.acc)"
        return "Vu1Exec::N4(Vu1Exec::load4(s.acc))"

    def arith(expr):
        # Operands of an FMAC without flags: denormals-are-zero does N()'s denormal half (Vu1Exec::NI).
        return expr.replace("Vu1Exec::N4(", "Vu1Exec::NI4(").replace("Vu1Exec::N(", "Vu1Exec::NI(")

    def plain(kind, a, b, acc=None):
        # The expression Vu1Exec::add/sub/mul/madd/msub computes before its flag checks.
        return {"add": "%s + %s" % (a, b), "sub": "%s - %s" % (a, b), "mul": "%s * %s" % (a, b),
                "madd": "%s + %s * %s" % (acc, a, b), "msub": "%s - %s * %s" % (acc, a, b)}[kind]

    def fmac(kind, rhs, target, sticky_rhs=None, cross=False):
        # kind: add sub mul madd msub; rhs(c) -> expression of the right operand for lane c
        skip_flags = not FLAGS["mac_status"] or CURRENT["lean"]
        # A rounded product can flush to zero before adding to ACC. Use the interpreter's
        # exact-result fixup for accumulator MADD/MSUB even when their flags are unused.
        exact_acc = target == "acc" and kind in ("madd", "msub")
        if skip_flags and not exact_acc and len(L) > 1 and VECTOR:
            # all four lanes in one go (the unused ones are computed and dropped: no flags to disturb)
            out.append("float t[4];")
            vec = {"add": "Vu1Exec::add4(a, b)", "sub": "Vu1Exec::sub4(a, b)", "mul": "Vu1Exec::mul4(a, b)",
                   "madd": "Vu1Exec::add4(acc, Vu1Exec::mul4(a, b))",
                   "msub": "Vu1Exec::sub4(acc, Vu1Exec::mul4(a, b))"}[kind]
            out.append(arith("{ const Vu1Exec::V4 a = %s, b = %s;" % (nv4(fs), rhs.vec)))
            if kind in ("madd", "msub"):
                out.append(arith("  const Vu1Exec::V4 acc = %s;" % nacc4()))
            out.append("  Vu1Exec::store4(t, Vu1Exec::NR4(%s)); }" % vec)
            for c in L:
                if target == "acc":
                    commit.append("s.acc[%d] = t[%d];" % (c, c))
                elif target != 0:
                    commit.append("s.vf[%d][%d] = t[%d];" % (target, c, c))
            return
        if skip_flags and not exact_acc:
            out.append("float t[4];")
            for c in L:
                expr = arith(plain(kind, nv(fs, c), rhs(c), nacc(c)))
                out.append("t[%d] = Vu1Exec::NR(%s);" % (c, expr))
            for c in L:
                if target == "acc":
                    commit.append("s.acc[%d] = t[%d];" % (c, c))
                elif target != 0:
                    commit.append("s.vf[%d][%d] = t[%d];" % (target, c, c))
            return
        if len(L) > 1 and VECTOR:
            # Exact-result fixup in double precision, with flag masks when needed.
            out.append("float t[4];")
            out.append("uint32_t mac = 0, st = 0;" if skip_flags else "uint32_t mac = 0, st = 0, ex = 0;")
            out.append("{ const Vu1Exec::V4 a = %s, b = %s;" % (nv4(fs), rhs.vec))
            acc_v = nacc4() if kind in ("madd", "msub") else "a"
            lanes = sum(1 << c for c in L)
            ex_arg = "&ex" if not skip_flags and sticky_rhs is not None else "nullptr"
            out.append("  Vu1Exec::fmacExact4<Vu1Exec::k%s>(t, a, b, %s, 0x%xu, mac, st, %s); }"
                       % (kind.capitalize(), acc_v, lanes, ex_arg))
            if not skip_flags:
                out.append("x.fmacFlags(mac, st, ex);")
            for c in L:
                if target == "acc":
                    commit.append("s.acc[%d] = t[%d];" % (c, c))
                elif target != 0:
                    commit.append("s.vf[%d][%d] = t[%d];" % (target, c, c))
            return
        out.append("float t[4];")
        if not skip_flags:
            out.append("uint32_t mac = 0, st = 0, ex = 0;")
        for c in L:
            a = nv(fs, c)
            acc = nacc(c)
            if kind in ("add", "sub", "mul"):
                expr = "Vu1Exec::%s(%s, %s, t[%d])" % (kind, a, rhs(c), c)
            else:
                expr = "Vu1Exec::%s(%s, %s, %s, t[%d])" % (kind, acc, a, rhs(c), c)
            if skip_flags:
                out.append("(void)%s;" % expr)
                continue
            out.append("{ const uint8_t f = %s; mac |= Vu1Exec::macBits(f, %du); st |= f; }" % (expr, lane_bit(c)))
            if sticky_rhs is not None:
                out.append("ex |= Vu1Exec::productSticky(%s, %s);" % (a, sticky_rhs(c)))
        if L and not skip_flags:
            out.append("x.fmacFlags(mac, st, ex);")
        for c in L:
            if target == "acc":
                commit.append("s.acc[%d] = t[%d];" % (c, c))
            elif target != 0:
                commit.append("s.vf[%d][%d] = t[%d];" % (target, c, c))

    def cross_fmac(kind, target, sticky):
        left, right = (1, 2, 0, 3), (2, 0, 1, 3)
        if not FLAGS["mac_status"] or CURRENT["lean"]:
            out.append("float t[4];")
            for c in L:
                if c == 3:
                    out.append("t[3] = 0.0f;")
                else:
                    a = nv(fs, left[c])
                    b = nv(ft, right[c])
                    expr = arith(plain(kind, a, b, nacc(c)))
                    out.append("t[%d] = Vu1Exec::NR(%s);" % (c, expr))
            for c in L:
                if target == "acc":
                    commit.append("s.acc[%d] = t[%d];" % (c, c))
                elif target != 0:
                    commit.append("s.vf[%d][%d] = t[%d];" % (target, c, c))
            return
        out.append("float t[4];")
        out.append("uint32_t mac = 0, st = 0, ex = 0;")
        for c in L:
            if c == 3:
                out.append("t[3] = 0.0f;")
                out.append("{ const uint8_t f = Vu1Exec::exact(t[3], 0.0); mac |= Vu1Exec::macBits(f, %du); st |= f; }" % lane_bit(3))
            else:
                a = nv(fs, left[c])
                b = nv(ft, right[c])
                if kind == "msub":
                    expr = "Vu1Exec::msub(%s, %s, %s, t[%d])" % (nacc(c), a, b, c)
                else:
                    expr = "Vu1Exec::mul(%s, %s, t[%d])" % (a, b, c)
                out.append("{ const uint8_t f = %s; mac |= Vu1Exec::macBits(f, %du); st |= f; }" % (expr, lane_bit(c)))
            if sticky:
                out.append("ex |= Vu1Exec::productSticky(%s, %s);" % (nv(fs, left[c]), nv(ft, right[c])))
        if L:
            out.append("x.fmacFlags(mac, st, ex);")
        for c in L:
            if target == "acc":
                commit.append("s.acc[%d] = t[%d];" % (c, c))
            elif target != 0:
                commit.append("s.vf[%d][%d] = t[%d];" % (target, c, c))

    def minmax(is_max, rhs, target):
        out.append("float t[4];")
        for c in L:
            a = nv(fs, c)
            out.append("{ const float a = %s, b = %s; t[%d] = (a %s b) ? a : b; }" % (a, rhs(c), c, ">" if is_max else "<"))
        for c in L:
            if target != 0:
                commit.append("s.vf[%d][%d] = t[%d];" % (target, c, c))

    class Rhs:
        """Right operand: rhs(c) is lane c, rhs.vec all four lanes."""
        def __init__(self, lane, vec):
            self.lane, self.vec = lane, vec

        def __call__(self, c):
            return self.lane(c)

    # broadcast first, then N4: the same value in every lane, less code than a scalar N()
    bc = lambda b: Rhs(lambda c: nv(ft, b), "Vu1Exec::splat(%s)" % vf(ft, b) if known & norm_bit(ft, b)
                       else "Vu1Exec::N4(Vu1Exec::splat(%s))" % vf(ft, b))
    vt = Rhs(lambda c: nv(ft, c), nv4(ft))
    q = Rhs(lambda c: "Vu1Exec::N(s.q)", "Vu1Exec::splat(Vu1Exec::N(s.q))")
    i = Rhs(lambda c: "Vu1Exec::N(s.i)", "Vu1Exec::splat(Vu1Exec::N(s.i))")

    if op < 0x3C:
        b = op & 3
        if op <= 0x03: fmac("add", bc(b), fd)
        elif op <= 0x07: fmac("sub", bc(b), fd)
        elif op <= 0x0B: fmac("madd", bc(b), fd, sticky_rhs=bc(b))
        elif op <= 0x0F: fmac("msub", bc(b), fd, sticky_rhs=bc(b))
        elif op <= 0x13: minmax(True, bc(b), fd)
        elif op <= 0x17: minmax(False, bc(b), fd)
        elif op <= 0x1B: fmac("mul", bc(b), fd)
        elif op == 0x1C: fmac("mul", q, fd)
        elif op == 0x1D: minmax(True, i, fd)
        elif op == 0x1E: fmac("mul", i, fd)
        elif op == 0x1F: minmax(False, i, fd)
        elif op == 0x20: fmac("add", q, fd)
        elif op == 0x21: fmac("madd", q, fd, sticky_rhs=q)
        elif op == 0x22: fmac("add", i, fd)
        elif op == 0x23: fmac("madd", i, fd, sticky_rhs=i)
        elif op == 0x24: fmac("sub", q, fd)
        elif op == 0x25: fmac("msub", q, fd, sticky_rhs=q)
        elif op == 0x26: fmac("sub", i, fd)
        elif op == 0x27: fmac("msub", i, fd, sticky_rhs=i)
        elif op == 0x28: fmac("add", vt, fd)
        elif op == 0x29: fmac("madd", vt, fd, sticky_rhs=vt)
        elif op == 0x2A: fmac("mul", vt, fd)
        elif op == 0x2B: minmax(True, vt, fd)
        elif op == 0x2C: fmac("sub", vt, fd)
        elif op == 0x2D: fmac("msub", vt, fd, sticky_rhs=vt)
        elif op == 0x2E: cross_fmac("msub", fd, True)
        elif op == 0x2F: minmax(False, vt, fd)
        else:
            raise Unsupported("upper op %02x" % op)
        return commit

    sp = special
    b = sp & 3
    if sp <= 0x03: fmac("add", bc(b), "acc")
    elif sp <= 0x07: fmac("sub", bc(b), "acc")
    elif sp <= 0x0B: fmac("madd", bc(b), "acc", sticky_rhs=bc(b))
    elif sp <= 0x0F: fmac("msub", bc(b), "acc", sticky_rhs=bc(b))
    elif 0x10 <= sp <= 0x13:
        div = {0x10: None, 0x11: "16.0f", 0x12: "4096.0f", 0x13: "32768.0f"}[sp]
        out.append("float t[4];")
        for c in L:
            out.append("{ int32_t iv; std::memcpy(&iv, &%s, 4); t[%d] = static_cast<float>(iv)%s; }"
                       % (vf(fs, c), c, (" / " + div) if div else ""))
        for c in L:
            if ft != 0:
                commit.append("s.vf[%d][%d] = t[%d];" % (ft, c, c))
    elif 0x14 <= sp <= 0x17:
        scale = {0x14: "1.0f", 0x15: "16.0f", 0x16: "4096.0f", 0x17: "32768.0f"}[sp]
        out.append("float t[4];")
        for c in L:
            out.append("{ const int32_t iv = Vu1Exec::floatToInt(%s, %s); std::memcpy(&t[%d], &iv, 4); }"
                       % (nv(fs, c), scale, c))
        for c in L:
            if ft != 0:
                commit.append("s.vf[%d][%d] = t[%d];" % (ft, c, c))
    elif 0x18 <= sp <= 0x1B: fmac("mul", bc(b), "acc")
    elif sp == 0x1C: fmac("mul", q, "acc")
    elif sp == 0x1D:
        out.append("float t[4];")
        for c in L:
            out.append("t[%d] = std::fabs(%s);" % (c, nv(fs, c)))
        for c in L:
            if ft != 0:
                commit.append("s.vf[%d][%d] = t[%d];" % (ft, c, c))
    elif sp == 0x1E: fmac("mul", i, "acc")
    elif sp == 0x1F and not FLAGS["clip"]:
        pass  # CLIP: nothing in this image reads the clip flags
    elif sp == 0x1F:
        out.append("{ uint32_t wb; std::memcpy(&wb, &%s, 4);" % vf(ft, 3))
        out.append("  const int32_t limit = (wb & 0x7F800000u) != 0u ? static_cast<int32_t>(wb & 0x7FFFFFFFu) : 0x007FFFFF;")
        out.append("  auto over = [limit](float v, uint32_t m) { uint32_t b; std::memcpy(&b, &v, 4); b ^= m; int32_t o; std::memcpy(&o, &b, 4); return o > limit; };")
        out.append("  uint32_t cf = 0;")
        for c in range(3):
            out.append("  if (over(%s, 0u)) cf |= 0x%02xu;" % (vf(fs, c), 1 << (2 * c)))
            out.append("  if (over(%s, 0x80000000u)) cf |= 0x%02xu;" % (vf(fs, c), 2 << (2 * c)))
        out.append("  x.clipFlags(cf); }")
    elif sp == 0x20: fmac("add", q, "acc")
    elif sp == 0x21: fmac("madd", q, "acc", sticky_rhs=q)
    elif sp == 0x22: fmac("add", i, "acc")
    elif sp == 0x23: fmac("madd", i, "acc", sticky_rhs=i)
    elif sp == 0x24: fmac("sub", q, "acc")
    elif sp == 0x25: fmac("msub", q, "acc", sticky_rhs=q)
    elif sp == 0x26: fmac("sub", i, "acc")
    elif sp == 0x27: fmac("msub", i, "acc", sticky_rhs=i)
    elif sp == 0x28: fmac("add", vt, "acc")
    elif sp == 0x29: fmac("madd", vt, "acc", sticky_rhs=vt)
    elif sp == 0x2A: fmac("mul", vt, "acc")
    elif sp == 0x2C: fmac("sub", vt, "acc")
    elif sp == 0x2D: fmac("msub", vt, "acc", sticky_rhs=vt)
    elif sp == 0x2E: cross_fmac("mul", "acc", False)
    elif sp in (0x2F, 0x30):
        pass
    else:
        raise Unsupported("upper special %02x" % sp)
    return commit


# ---------------------------------------------------------------- lower instructions
def lower_usage(w):
    u = Usage()
    if w == 0 or w == 0x8000033C:
        return u
    hi = (w >> 25) & 0x7F
    vT, vS, iT, iS, iD, dest = FT(w), FS(w), VIT(w), VIS(w), VID(w), DEST(w)

    def rvi(r):
        if r:
            u.vi_read.add(r)

    def wvi(r):
        if r:
            u.vi_write.add(r)

    def set_(pipe, lat):
        u.pipeline = pipe
        u.latency = lat

    if hi == 0x00: set_("lsu", 4); rvi(iS); u.wvf(vT, dest)
    elif hi == 0x01: set_("lsu", 1); rvi(iT); u.rvf(vS, dest)
    elif hi == 0x04: set_("lsu", 4); rvi(iS); wvi(iT)
    elif hi == 0x05: set_("lsu", 1); rvi(iS); rvi(iT)
    elif hi in (0x08, 0x09): set_("ialu", 1); u.delays_branch = True; rvi(iS); wvi(iT)
    elif hi in (0x10, 0x12, 0x13): set_("ialu", 1); wvi(1)
    elif hi == 0x11: set_("fmac", 4)
    elif hi in (0x14, 0x16, 0x17): set_("ialu", 1); wvi(iT)
    elif hi == 0x15: set_("fmac", 4)
    elif hi in (0x18, 0x1A, 0x1B): set_("ialu", 1); rvi(iS); wvi(iT)
    elif hi == 0x1C: set_("ialu", 1); wvi(iT)
    elif hi == 0x20: set_("branch", 0)
    elif hi == 0x21: set_("branch", 1); wvi(iT)
    elif hi == 0x24: set_("branch", 0); rvi(iS)
    elif hi == 0x25: set_("branch", 1); rvi(iS); wvi(iT)
    elif hi in (0x28, 0x29): set_("branch", 0); rvi(iS); rvi(iT)
    elif hi in (0x2C, 0x2D, 0x2E, 0x2F): set_("branch", 0); rvi(iS)
    elif hi == 0x40:
        direct = w & 0x3F
        if direct in (0x30, 0x31, 0x34, 0x35):
            set_("ialu", 1); u.delays_branch = True; rvi(iS); rvi(iT); wvi(iD)
        elif direct == 0x32:
            set_("ialu", 1); u.delays_branch = True; rvi(iS); wvi(iT)
        elif direct < 0x3C:
            raise Unsupported("reserved lower %08x" % w)
        else:
            sp = (w & 3) | ((w >> 4) & 0x7C)
            if sp in (0x30, 0x31):
                set_("fmac", 4); u.rvf(vS, 0xF if sp == 0x31 else dest); u.wvf(vT, dest)
            elif sp in (0x34, 0x36):
                set_("lsu", 4); u.vi_latency = 1; u.delays_branch = True; rvi(iS); wvi(iS); u.wvf(vT, dest)
            elif sp in (0x35, 0x37):
                set_("lsu", 1); u.delays_branch = True; rvi(iT); wvi(iT); u.rvf(vS, dest)
            elif sp == 0x38:
                set_("fdiv", 7); u.rvf(vS, lane_bit((w >> 21) & 3)); u.rvf(vT, lane_bit((w >> 23) & 3))
            elif sp == 0x39:
                set_("fdiv", 7); u.rvf(vT, lane_bit((w >> 23) & 3))
            elif sp == 0x3A:
                set_("fdiv", 13); u.rvf(vS, lane_bit((w >> 21) & 3)); u.rvf(vT, lane_bit((w >> 23) & 3))
            elif sp == 0x3B:
                u.pipeline = "fdiv"; u.wait_q = True
            elif sp == 0x3C:
                set_("ialu", 1); u.delays_branch = True; u.rvf(vS, lane_bit((w >> 21) & 3)); wvi(iT)
            elif sp == 0x3D:
                set_("fmac", 4); rvi(iS); u.wvf(vT, dest)
            elif sp == 0x3E:
                set_("lsu", 4); rvi(iS); wvi(iT)
            elif sp == 0x3F:
                set_("lsu", 1); rvi(iS); rvi(iT)
            elif sp in (0x40, 0x41):
                set_("fmac", 4); u.wvf(vT, dest)
            elif sp in (0x42, 0x43):
                set_("ialu", 1); u.rvf(vS, lane_bit((w >> 21) & 3))
            elif sp == 0x64:
                set_("fmac", 4); u.wvf(vT, dest)
            elif sp in (0x68, 0x69):
                set_("ialu", 1); wvi(iT)
            elif sp == 0x6C:
                set_("xgkick", 2); rvi(iS)
            elif sp == 0x7B:
                u.pipeline = "efu"; u.wait_p = True
            else:
                raise Unsupported("lower special %02x (EFU and others not in the census)" % sp)
    else:
        raise Unsupported("reserved lower %08x" % w)
    return u


def emit_lower(w, pc, out, vf_target_ok):
    """Direct execution of the lower instruction. vf_target_ok(reg) tells whether its VF write lands
    (False when the upper instruction of the pair writes the same register: the write is dropped)."""
    if w == 0 or w == 0x8000033C:
        return None
    hi = (w >> 25) & 0x7F
    vT, vS, iT, iS, iD, dest = FT(w), FS(w), VIT(w), VIS(w), VID(w), DEST(w)
    L = lanes_of(dest)

    def vfw(reg, c, expr):
        if reg != 0 and vf_target_ok(reg):
            out.append("s.vf[%d][%d] = %s;" % (reg, c, expr))

    def viw(reg, expr):
        if reg != 0:
            out.append("s.vi[%d] = static_cast<int16_t>(%s);" % (reg, expr))

    def load(addr_expr, reg):
        out.append("{ const uint32_t a = (%s) & mask; float m[4]; std::memcpy(m, mem + a, 16);" % addr_expr)
        for c in L:
            vfw(reg, c, "m[%d]" % c)
        out.append("}")

    def store(addr_expr, src):
        # an XGKICK in flight reads VU memory as it goes: catch it up before the store lands
        out.append("{ x.syncKick(); const uint32_t a = (%s) & mask;" % addr_expr)
        for c in L:
            out.append("  std::memcpy(mem + a + %d, &%s, 4);" % (4 * c, src(c)))
        out.append("}")

    def first_lane(dest):
        for c in range(4):
            if dest & lane_bit(c):
                return c
        return 3

    imm = imm11(w)
    if hi == 0x00:
        load("static_cast<uint32_t>(s.vi[%d] + %d) * 16u" % (iS, imm), vT)
    elif hi == 0x01:
        store("static_cast<uint32_t>(s.vi[%d] + %d) * 16u" % (iT, imm), lambda c: vf(vS, c))
    elif hi == 0x04:
        out.append("{ const uint32_t a = (static_cast<uint32_t>(s.vi[%d] + %d) * 16u) & mask; uint32_t v; std::memcpy(&v, mem + a + %d, 4);"
                   % (iS, imm, 4 * first_lane(dest)))
        viw(iT, "static_cast<int16_t>(v & 0xFFFFu)")
        out.append("}")
    elif hi == 0x05:
        out.append("{ const uint32_t val = static_cast<uint16_t>(s.vi[%d] & 0xFFFF);" % iT)
        store("static_cast<uint32_t>(s.vi[%d] + %d) * 16u" % (iS, imm), lambda c: "val")
        out.append("}")
    elif hi in (0x08, 0x09):
        viw(iT, "s.vi[%d] %s %d" % (iS, "+" if hi == 0x08 else "-", imm15(w)))
    elif hi == 0x10:
        viw(1, "(s.clip & 0xFFFFFFu) == 0x%xu ? 1 : 0" % (w & 0xFFFFFF))
    elif hi == 0x11:
        out.append("x.fcset(0x%xu);" % (w & 0xFFFFFF))
    elif hi == 0x12:
        viw(1, "(s.clip & 0x%xu) != 0u ? 1 : 0" % (w & 0xFFFFFF))
    elif hi == 0x13:
        viw(1, "(s.clip | 0x%xu) == 0xFFFFFFu ? 1 : 0" % (w & 0xFFFFFF))
    elif hi in (0x14, 0x15, 0x16, 0x17):
        imm12 = (((w >> 21) & 1) << 11) | (w & 0x7FF)
        if hi == 0x14: viw(iT, "(s.status & 0xFFFu) == 0x%xu ? 1 : 0" % imm12)
        elif hi == 0x15: out.append("x.fsset(0x%xu);" % imm12)
        elif hi == 0x16: viw(iT, "static_cast<int32_t>((s.status & 0xFFFu) & 0x%xu)" % imm12)
        else: viw(iT, "static_cast<int32_t>((s.status & 0xFFFu) | 0x%xu)" % imm12)
    elif hi == 0x18:
        viw(iT, "(s.mac & 0xFFFFu) == static_cast<uint32_t>(static_cast<uint16_t>(s.vi[%d])) ? 1 : 0" % iS)
    elif hi == 0x1A:
        viw(iT, "static_cast<int32_t>(s.mac & static_cast<uint32_t>(static_cast<uint16_t>(s.vi[%d])))" % iS)
    elif hi == 0x1B:
        viw(iT, "static_cast<int32_t>(s.mac | static_cast<uint32_t>(static_cast<uint16_t>(s.vi[%d])))" % iS)
    elif hi == 0x1C:
        viw(iT, "static_cast<int32_t>(s.clip & 0x0FFFu)")
    elif hi in (0x20, 0x21, 0x24, 0x25, 0x28, 0x29, 0x2C, 0x2D, 0x2E, 0x2F):
        # Branch conditions and targets are evaluated by the caller (branch_condition); links here.
        if hi in (0x21, 0x25):
            viw(iT, "%d" % ((pc + 16) // 8))
    elif hi == 0x40:
        direct = w & 0x3F
        if direct == 0x30: viw(iD, "s.vi[%d] + s.vi[%d]" % (iS, iT))
        elif direct == 0x31: viw(iD, "s.vi[%d] - s.vi[%d]" % (iS, iT))
        elif direct == 0x32: viw(iT, "s.vi[%d] + %d" % (iS, imm5(w)))
        elif direct == 0x34: viw(iD, "s.vi[%d] & s.vi[%d]" % (iS, iT))
        elif direct == 0x35: viw(iD, "s.vi[%d] | s.vi[%d]" % (iS, iT))
        else:
            sp = (w & 3) | ((w >> 4) & 0x7C)
            if sp == 0x30:
                out.append("{ float m[4]; std::memcpy(m, s.vf[%d], 16);" % vS)
                for c in L:
                    vfw(vT, c, "m[%d]" % c)
                out.append("}")
            elif sp == 0x31:
                out.append("{ const float m[4] = {%s, %s, %s, %s};" % (vf(vS, 1), vf(vS, 2), vf(vS, 3), vf(vS, 0)))
                for c in L:
                    vfw(vT, c, "m[%d]" % c)
                out.append("}")
            elif sp == 0x34:
                load("static_cast<uint32_t>(static_cast<uint16_t>(s.vi[%d])) * 16u" % iS, vT)
                viw(iS, "s.vi[%d] + 1" % iS)
            elif sp == 0x35:
                store("static_cast<uint32_t>(static_cast<uint16_t>(s.vi[%d])) * 16u" % iT, lambda c: vf(vS, c))
                viw(iT, "s.vi[%d] + 1" % iT)
            elif sp == 0x36:
                viw(iS, "s.vi[%d] - 1" % iS)
                load("static_cast<uint32_t>(static_cast<uint16_t>(s.vi[%d])) * 16u" % iS, vT)
            elif sp == 0x37:
                viw(iT, "s.vi[%d] - 1" % iT)
                store("static_cast<uint32_t>(static_cast<uint16_t>(s.vi[%d])) * 16u" % iT, lambda c: vf(vS, c))
            elif sp == 0x38:
                fsf, ftf = (w >> 21) & 3, (w >> 23) & 3
                out.append("{ const float num = Vu1Exec::N(%s), den = Vu1Exec::N(%s); uint32_t di = 0; float r;" % (vf(vS, fsf), vf(vT, ftf)))
                out.append("  if (den == 0.0f) { di = num == 0.0f ? 0x10u : 0x20u; r = std::signbit(num) != std::signbit(den) ? -std::numeric_limits<float>::max() : std::numeric_limits<float>::max(); }")
                out.append("  else r = num / den;")
                out.append("  x.queueQ(Vu1Exec::normalizeResult(r), 7u, di); }")
            elif sp == 0x39:
                ftf = (w >> 23) & 3
                out.append("{ const float v = Vu1Exec::N(%s); x.queueQ(std::sqrt(std::fabs(v)), 7u, v < 0.0f ? 0x10u : 0u); }" % vf(vT, ftf))
            elif sp == 0x3A:
                fsf, ftf = (w >> 21) & 3, (w >> 23) & 3
                out.append("{ const float num = Vu1Exec::N(%s), rad = Vu1Exec::N(%s); const float den = std::sqrt(std::fabs(rad));" % (vf(vS, fsf), vf(vT, ftf)))
                out.append("  uint32_t di = rad < 0.0f ? 0x10u : 0u; float r = 0.0f;")
                out.append("  if (den != 0.0f) r = num / den; else { di = num == 0.0f ? 0x10u : 0x20u; r = std::signbit(num) ? -std::numeric_limits<float>::max() : std::numeric_limits<float>::max(); }")
                out.append("  x.queueQ(Vu1Exec::normalizeResult(r), 13u, di); }")
            elif sp == 0x3B:
                pass  # WAITQ: the stall is in the pair's ready cycle
            elif sp == 0x3C:
                comp = (w >> 21) & 3
                out.append("{ uint32_t b; std::memcpy(&b, &%s, 4);" % vf(vS, comp))
                viw(iT, "static_cast<int16_t>(b & 0xFFFFu)")
                out.append("}")
            elif sp == 0x3D:
                out.append("{ const int32_t v = static_cast<int16_t>(s.vi[%d] & 0xFFFF); float m; std::memcpy(&m, &v, 4);" % iS)
                for c in L:
                    vfw(vT, c, "m")
                out.append("}")
            elif sp == 0x3E:
                out.append("{ const uint32_t a = (static_cast<uint32_t>(static_cast<uint16_t>(s.vi[%d])) * 16u) & mask; uint32_t v; std::memcpy(&v, mem + a + %d, 4);"
                           % (iS, 4 * first_lane(dest)))
                viw(iT, "static_cast<int16_t>(v & 0xFFFFu)")
                out.append("}")
            elif sp == 0x3F:
                out.append("{ const uint32_t val = static_cast<uint16_t>(s.vi[%d] & 0xFFFF);" % iT)
                store("static_cast<uint32_t>(static_cast<uint16_t>(s.vi[%d])) * 16u" % iS, lambda c: "val")
                out.append("}")
            elif sp == 0x64:
                for c in L:
                    vfw(vT, c, "s.p")
            elif sp == 0x68:
                viw(iT, "static_cast<int32_t>(s.top & 0x3FFu)")
            elif sp == 0x69:
                viw(iT, "static_cast<int32_t>(s.itop & 0x3FFu)")
            elif sp == 0x6C:
                out.append("x.xgkick(static_cast<uint32_t>(static_cast<uint16_t>(s.vi[%d])));" % iS)
            elif sp == 0x7B:
                pass  # WAITP
            else:
                raise Unsupported("lower special %02x at %x" % (sp, pc))
    else:
        raise Unsupported("lower %08x at %x" % (w, pc))
    return None


def branch_vi(r):
    """Vu1Exec::branchVi on the chunk's copy of the hazard record (bv, bvv) under LAZY_CYC."""
    if not LAZY_CYC:
        return "x.branchVi(%d)" % r
    if r == 0:
        return "0"
    return "(bv == %du ? bvv : static_cast<int32_t>(s.vi[%d]))" % (r, r)


def branch_info(w, pc):
    """(kind, condition C++ or None, static target or None, dynamic target C++ or None)."""
    hi = (w >> 25) & 0x7F
    iS, iT = VIS(w), VIT(w)
    tgt = (pc + 8 + imm11(w) * 8) & 0x3FFF
    bv = lambda r: "static_cast<int16_t>(%s)" % branch_vi(r)
    if hi in (0x20, 0x21):
        return ("jump", None, tgt, None)
    if hi in (0x24, 0x25):
        return ("indirect", None, None, "(static_cast<uint32_t>(static_cast<uint16_t>(%s)) * 8u) & 0x3FFFu" % branch_vi(iS))
    cond = {0x28: "%s == %s" % (bv(iS), bv(iT)), 0x29: "%s != %s" % (bv(iS), bv(iT)),
            0x2C: "%s < 0" % bv(iS), 0x2D: "%s > 0" % bv(iS), 0x2E: "%s <= 0" % bv(iS), 0x2F: "%s >= 0" % bv(iS)}.get(hi)
    if cond:
        return ("cond", cond, tgt, None)
    return None


# ---------------------------------------------------------------- pairs
class Pair:
    def __init__(self, code, pc):
        self.pc = pc
        self.lower = int.from_bytes(code[pc:pc + 4], "little")
        self.upper = int.from_bytes(code[pc + 4:pc + 8], "little")
        u = self.upper
        self.i_bit = bool(u >> 31 & 1)
        self.e_bit = bool(u >> 30 & 1)
        self.d_bit = bool(u >> 28 & 1)
        self.t_bit = bool(u >> 27 & 1)
        self.uu = upper_usage(u)
        self.lu = Usage() if self.i_bit else lower_usage(self.lower)
        ur = self.uu.vf_write[0]
        lower_reads = any(r == ur for r, _ in self.lu.vf_read)
        self.suppress_lower_vf = ur != 0 and self.lu.vf_write[0] == ur
        self.branch = None if self.i_bit else branch_info(self.lower, pc)
        # vf0/vi0 written by the upper half are visible to the lower half until the pair ends.
        if self.uu.vf_write[0] == 0 and (u & 0x3F) <= 0x2F and FD(u) == 0 and DEST(u) and any(r == 0 for r, _ in self.lu.vf_read):
            raise Unsupported("upper writes vf0 read by lower at %x" % pc)
        del lower_reads


# State the flag / Q / P pipelines commit into, or queue to (see emit_pair); VU1RECOMP_LAZY_COMMIT=0
# commits after every pair like Vu1Exec::tick.
PIPE_STATE = re.compile(r"\bs\.(q|p|mac|status|clip)\b|\bx\.(queueQ|queueP|fsset|fcset)\b")
COMMIT_CHECK = "if (cyc >= x.nextDue) x.commitDue();"
# A pair that only adds flag entries (FMAC with flags, CLIP) reads nothing that is due: entries wait in
# order until a reader commits them, as long as the queue (16 slots; exportAt hands the interpreter 8)
# keeps room.
FLAG_PUSH = re.compile(r"\bx\.(fmacFlags|clipFlags)\(")
PUSH_CHECK = "if (x.flagCount >= 4u && cyc >= x.nextDue) x.commitDue();"
LAZY_COMMIT = os.environ.get("VU1RECOMP_LAZY_COMMIT", "1") == "1"
# The cycle and the branch hazard record (x.bvReg / x.bvValue) live in chunk locals (cyc, bv, bvv) and
# are stored only before something reads them: a Vu1Exec call (they all may use x.cyc, except the ones
# below), an export, a return to the dispatcher. VU1RECOMP_LAZY_CYC=0 stores them after every pair.
LAZY_CYC = os.environ.get("VU1RECOMP_LAZY_CYC", "1") == "1" and os.environ.get("VU1RECOMP_TRACE") != "1"
CYC_USE = re.compile(r"\bx\.(?!branchVi\(|crossJr\()\w+\(")
SYNC_CYC = "x.cyc = cyc; x.bvReg = bv; x.bvValue = bvv;"

# The cycle budget (a host time slice, nothing the VU sees) is checked only where control flow joins:
# program entries, branch and JR targets. Every loop passes one, so a slice overruns its budget by at
# most one straight run of pairs; cycles and results stay those of the interpreter. None: every pair
# (VU1RECOMP_BLOCK_BUDGET=0). Set per image by compile_image.
BLOCK_BUDGET = os.environ.get("VU1RECOMP_BLOCK_BUDGET", "1") == "1"
BUDGET_PCS = None

READY_STORE = re.compile(r"^(vfR\[\d+\]\[\d\]|viR\[\d+\]|accR\[\d\]) = cyc \+ \d+u;$")
READY_REF = re.compile(r"\b(vfR\[\d+\]\[\d\]|viR\[\d+\]|accR\[\d\])")
# Lines that may leave the straight run (to the interpreter, the dispatcher, another label) or call code
# that reads the ready arrays (exportAt, finish): every ready cycle counts as read there.
READY_BARRIER = re.compile(r"\bx\.(exportAt|finish)\(|\breturn\b|\bgoto\b|\bswitch\b|\bcase\b")
LABEL = re.compile(r"^L_[0-9a-f]{4}:$")


def drop_dead_ready(lines):
    """Leaves out a ready-cycle store (vfR/viR/accR = cyc + n) that a later store of the same entry
    overwrites before anything can read it: no interlock check of that entry and no line that may leave
    the straight run in between. Labels are kept transparent: a label without a budget check is reached
    only from the pair before it or from the dispatcher, which enters with the interpreter's arrays.
    VU1RECOMP_READY_DSE=0 keeps every store."""
    if os.environ.get("VU1RECOMP_READY_DSE", "1") != "1":
        return lines, 0
    dead = set()
    pending = {}
    for i, line in enumerate(lines):
        s = line.strip()
        m = READY_STORE.match(s)
        if m:
            key = m.group(1)
            if key in pending:
                dead.add(pending[key])
            pending[key] = i
            continue
        if LABEL.match(s):
            continue
        # the jump to the pair right below is the fall-through
        g = re.match(r"^goto (L_[0-9a-f]{4});$", s)
        if g and i + 1 < len(lines) and lines[i + 1].strip() == g.group(1) + ":":
            continue
        if READY_BARRIER.search(s):
            pending.clear()
            continue
        for key in READY_REF.findall(s):
            pending.pop(key, None)
    return [l for i, l in enumerate(lines) if i not in dead], len(dead)

LANE_WRITE = re.compile(r"^s\.(vf\[\d+\]|acc)\[(\d)\] = (\w+)\[(\d)\];$")


def merge_lane_writes(lines):
    """Consecutive lane writes of one register from one array (s.vf[r][c] = t[c]; ...) become one
    16-byte write: the next pair reads the register with a 16-byte load, which cannot be forwarded from
    several 4-byte stores (a store-forwarding stall of ~15 cycles per read). Unwritten lanes keep the
    register's value."""
    out, k = [], 0
    while k < len(lines):
        m = LANE_WRITE.match(lines[k])
        if not m or m.group(2) != m.group(4):
            out.append(lines[k])
            k += 1
            continue
        reg, src = m.group(1), m.group(3)
        lanes = [int(m.group(2))]
        k += 1
        while k < len(lines):
            n = LANE_WRITE.match(lines[k])
            if not n or n.group(1) != reg or n.group(3) != src or n.group(2) != n.group(4) or int(n.group(2)) in lanes:
                break
            lanes.append(int(n.group(2)))
            k += 1
        if len(lanes) == 4:
            out.append("std::memcpy(s.%s, %s, 16);" % (reg, src))
        else:
            out.append("put4<%d>(s.%s, %s);" % (sum(1 << c for c in lanes), reg, src))
    return out


def emit_pair(p, out, delay_ctx=None):
    """delay_ctx: None for a plain pair, ('branch', taken_expr, target_expr) when this copy is the delay
    slot of a branch, ('ebit',) for the delay slot of an E-bit pair. Branch pairs leave the condition in
    `taken` and the target in `target` (for the caller)."""
    uu, lu = p.uu, p.lu
    o = []
    o.append("// %04x: %08x %08x  %s | %s%s" % (p.pc, p.upper, p.lower, vu1isa.upper_name(p.upper),
                                               "LOI" if p.i_bit else vu1isa.lower_name(p.lower),
                                               "  [E]" if p.e_bit else ""))
    o.append("{")
    if os.environ.get("VU1RECOMP_TRACE") == "1":
        o.append("x.trace(0x%xu);" % p.pc)
    # export arguments if the budget runs out before this pair
    if delay_ctx is None:
        exp = "x.exportAt(0x%xu)" % p.pc
    elif delay_ctx[0] == "branch":
        exp = "x.exportAt(0x%xu, %s, %s)" % (p.pc, delay_ctx[1], delay_ctx[2])
    else:
        exp = "x.exportAt(0x%xu, false, 0u, true)" % p.pc
    if BUDGET_PCS is None or (delay_ctx is None and p.pc in BUDGET_PCS):
        o.append("if (cyc >= bEnd) { %s; return; }" % exp)
    # D/T bits halt only when FBRST enables them; the interpreter handles that case from this pair on.
    halt = []
    if p.d_bit:
        halt.append("s.dBitEnabled")
    if p.t_bit:
        halt.append("s.tBitEnabled")
    if halt:
        o.append("if (%s) { %s; return; }" % (" || ".join(halt), exp))

    # ready cycle (calculatePairReadyCycle); reads that can never stall here are left out (stall_bounds)
    bound = STALL_BOUNDS.get(p.pc)
    terms = []

    def can_stall(key):
        return bound is None or bound.get(key, 0) > 0

    for usage in (uu, lu):
        for reg, lanes in usage.vf_read:
            for c in lanes_of(lanes):
                if can_stall(("vf", (reg, c))):
                    terms.append("vfR[%d][%d]" % (reg, c))
        for reg in sorted(usage.vi_read):
            if can_stall(("vi", reg)):
                terms.append("viR[%d]" % reg)
        for c in lanes_of(usage.acc_read):
            if can_stall(("acc", c)):
                terms.append("accR[%d]" % c)
    terms = list(dict.fromkeys(terms))
    extra = []
    if lu.pipeline == "fdiv" or lu.wait_q:
        extra.append("if (x.qValid && x.qReady > r) r = x.qReady;")
    if lu.pipeline == "efu":
        extra.append("if (x.efuResourceReady > r) r = x.efuResourceReady;")
    if lu.wait_p:
        extra.append("{ const uint64_t e = x.efuPendingReady(); if (e > r) r = e; }")
    if lu.pipeline == "xgkick":
        extra.append("if (x.xgkickActive() && cyc + 1u > r) r = cyc + 1u;")
    if terms or extra:
        loop = lu.pipeline == "xgkick"
        o.append("for (;;) {" if loop else "{")
        o.append("uint64_t r = cyc;")
        for t in terms:
            o.append("if (%s > r) r = %s;" % (t, t))
        o.extend(extra)
        o.append("if (r >= bEnd) { x.advanceTo(bEnd); %s; return; }" % exp)
        if loop:
            o.append("if (r <= cyc) break;")
            o.append("x.advanceTo(r); cyc = x.cyc; }")
        else:
            o.append("x.advanceTo(r); cyc = x.cyc; }")
    body_start = len(o)

    # VI write by the lower half: old value for the branch hazard
    vi_written = min(lu.vi_write) if lu.vi_write else 0
    if vi_written:
        o.append("const int32_t oldVi = s.vi[%d];" % vi_written)

    # branch condition (evaluated before this pair's own VI write lands, with the previous pair's hazard)
    if p.branch:
        kind, cond, tgt, dyn = p.branch
        if kind == "cond":
            o.append("taken = %s;" % cond)
            o.append("target = 0x%xu;" % tgt)
        elif kind == "jump":
            o.append("taken = true; target = 0x%xu;" % tgt)
        else:
            o.append("taken = true; target = %s;" % dyn)

    # upper into temporaries, lower, upper commit
    CURRENT["lean"] = p.pc in LEAN_PCS
    CURRENT["norm"] = NORM_IN.get(p.pc, VF0_MASK)
    commit = emit_upper(p.upper, o)
    CURRENT["lean"] = False
    CURRENT["norm"] = VF0_MASK
    if p.i_bit:
        imm = p.lower
        o.append("{ uint32_t b = 0x%08xu; float f; std::memcpy(&f, &b, 4); s.i = Vu1Exec::N(f); }" % imm)
    else:
        upper_reg = p.uu.vf_write[0]
        emit_lower(p.lower, p.pc, o, lambda reg: not (p.suppress_lower_vf and reg == upper_reg))
    o.extend(commit)

    # ready cycles of the writes (markPairWrites)
    lreg, llanes = lu.vf_write
    if lreg and not p.suppress_lower_vf:
        lat = lu.vf_latency or lu.latency
        for c in lanes_of(llanes):
            o.append("vfR[%d][%d] = cyc + %du;" % (lreg, c, lat))
    ureg, ulanes = uu.vf_write
    if ureg:
        lat = uu.vf_latency or uu.latency
        for c in lanes_of(ulanes):
            o.append("vfR[%d][%d] = cyc + %du;" % (ureg, c, lat))
    for reg in sorted(lu.vi_write):
        o.append("viR[%d] = cyc + %du;" % (reg, lu.vi_latency or lu.latency))
    for c in lanes_of(uu.acc_write):
        o.append("accR[%d] = cyc + 1u;" % c)

    # branch hazard record for the next pair (not after the delay slot of a taken branch)
    bvr, bvv = ("bv", "bvv") if LAZY_CYC else ("x.bvReg", "x.bvValue")
    if vi_written and lu.delays_branch:
        if delay_ctx is not None and delay_ctx[0] == "branch":
            o.append("if (!(%s)) { %s = %d; %s = oldVi; } else %s = 0;" % (delay_ctx[1], bvr, vi_written, bvv, bvr))
        else:
            o.append("%s = %d; %s = oldVi;" % (bvr, vi_written, bvv))
    else:
        o.append("%s = 0;" % bvr)
    # Vu1Exec::tick on the chunk's copy of the cycle (x.cyc stays current at every pair boundary). Flags,
    # Q and P that are due commit lazily (COMMIT_CHECK): before a pair that reads or queues them, before
    # finish(); advanceTo() commits on its way, exportAt() hands due entries to the interpreter, which
    # commits them before its first pair. Commits keep their order, so the state is the same.
    if LAZY_COMMIT:
        body = "\n".join(o[body_start:])
        if PIPE_STATE.search(body):
            o.insert(body_start, COMMIT_CHECK)
        elif FLAG_PUSH.search(body):
            o.insert(body_start, PUSH_CHECK)
        o.append("++cyc;" if LAZY_CYC else "++cyc; x.cyc = cyc;")
    else:
        o.append("++cyc; x.cyc = cyc; " + COMMIT_CHECK)
    if LAZY_CYC:
        # cyc changes only at the tick and after advanceTo (which reloads it), so one store at the start
        # of the pair covers every call in it; the budget exit stores it on its own.
        budget = next((k for k, l in enumerate(o) if l.startswith("if (cyc >= bEnd) {")), None)
        if budget is None:
            budget = next(k for k, l in enumerate(o) if l == "{")
        else:
            o[budget] = o[budget].replace("{ x.exportAt(", "{ %s x.exportAt(" % SYNC_CYC, 1)
        if any(CYC_USE.search(l) for l in o[budget + 1:]):
            o.insert(budget + 1, SYNC_CYC)
    o.append("}")
    out.extend(merge_lane_writes(o))


# ---------------------------------------------------------------- static pipeline (N64Recomp-style)
# VU1RECOMP_STATIC=1 (default): the generator runs the VU pipeline model itself. A pipeline state is what is
# in flight when a pair is about to issue: the cycles until each pending VF lane / VI / ACC lane write
# lands, the cycles until each queued flag entry (in order) and Q commit. Code is emitted per (pc, state):
# stalls, flag and Q commits are fixed at generation time, so the generated code only computes, commits
# with x.popFlags(n) / x.commitQ() where the interpreter would. Nothing reads a compiled program's cycle
# count, so none is kept: cyc stays at its entry value and an export's ready cycles are relative to it. States
# die out within 13 cycles, so few blocks get more than one version. The program runs to its end; XGKICK
# sends its packet at once (x.kickNow). A guard on backward jumps hands a run of more than 2^24 of them to
# the interpreter (x.exportAt with the static state written back), as do D/T halts and unknown JR targets.
STATIC = os.environ.get("VU1RECOMP_STATIC", "1") == "1"
EMPTY_STATE = ((), (), 0)
MAX_VERSIONS = 64  # per pc; more means the state model does not converge (raise rather than blow up)


def state_unpack(S):
    regs, flags, q = S
    return dict(regs), list(flags), q


def state_pack(regs, flags, q):
    return (tuple(sorted((k, v) for k, v in regs.items() if v > 0)), tuple(f for f in flags if f > 0), max(q, 0))


def pair_reads(p):
    keys = []
    for usage in (p.uu, p.lu):
        keys += [("vf", reg, c) for reg, lanes in usage.vf_read for c in lanes_of(lanes)]
        keys += [("vi", reg, 0) for reg in usage.vi_read]
        keys += [("acc", c, 0) for c in lanes_of(usage.acc_read)]
    return keys


def pair_pushes(p):
    """Flag entries the pair queues, in order: (upper pushes, lower pushes)."""
    up = 0
    w = p.upper
    sp = (w & 3) | ((w >> 4) & 0x7C) if (w & 0x3F) >= 0x3C else None
    if writes_mac(w) and FLAGS["mac_status"] and p.pc not in LEAN_PCS:
        up = 1
    elif sp == 0x1F and FLAGS["clip"]:
        up = 1
    low = 0
    if not p.i_bit:
        hi = (p.lower >> 25) & 0x7F
        if hi in (0x11, 0x15):
            low = 1
    return up, low


def q_latency(p):
    if p.i_bit or ((p.lower >> 25) & 0x7F) != 0x40 or (p.lower & 0x3F) < 0x3C:
        return 0
    sp = (p.lower & 3) | ((p.lower >> 4) & 0x7C)
    return {0x38: 7, 0x39: 7, 0x3A: 13}.get(sp, 0)


def commits_over(regs, flags, q, cycles, o):
    """Advance the state by `cycles`, emitting the commits that fall due on the way in the interpreter's
    order (each cycle: due flag entries oldest first, then Q). Returns (regs, flags, q)."""
    for j in range(1, cycles + 1):
        n = 0
        while n < len(flags) and flags[n] <= j:
            n += 1
        if n:
            o.append("x.popFlags(%d);" % n)
            flags = flags[n:]
        if q and q <= j:
            o.append("x.commitQ();")
            q = 0
        # (flags already popped keep their relative order; subtract below)
    regs = {k: v - cycles for k, v in regs.items() if v - cycles > 0}
    flags = [f - cycles for f in flags]
    q = q - cycles if q else 0
    return regs, flags, q


def static_export(S, pc_expr, branch_args=""):
    """Leave the compiled code with the pipeline state S written back for the interpreter."""
    lines = []
    regs, flags, q = state_unpack(S)
    for (kind, idx, c), rem in regs.items():
        if kind == "vf":
            lines.append("vfR[%d][%d] = cyc + %du;" % (idx, c, rem))
        elif kind == "vi":
            lines.append("viR[%d] = cyc + %du;" % (idx, rem))
        else:
            lines.append("accR[%d] = cyc + %du;" % (idx, rem))
    for i, rem in enumerate(flags):
        lines.append("x.flagReadyAt(%du, cyc + %du);" % (i, rem))
    if q:
        lines.append("x.qReady = cyc + %du;" % q)
    lines.append(SYNC_CYC)
    lines.append("x.exportAt(%s%s); return kStop;" % (pc_expr, branch_args))
    return "{ " + " ".join(lines) + " }"


STATIC_CALLS = [("x.syncKick(); ", ""), ("x.xgkick(", "x.kickNow("), ("x.queueQ(", "x.setQ("),
                ("x.fmacFlags(", "x.pushF("), ("x.clipFlags(", "x.pushClip(")]


def emit_pair_static(p, S, out, delay_ctx=None):
    """emit_pair with the pipeline resolved at generation time. Returns the state after the pair."""
    uu, lu = p.uu, p.lu
    o = []
    o.append("// %04x: %08x %08x  %s | %s%s" % (p.pc, p.upper, p.lower, vu1isa.upper_name(p.upper),
                                               "LOI" if p.i_bit else vu1isa.lower_name(p.lower),
                                               "  [E]" if p.e_bit else ""))
    o.append("{")
    if delay_ctx is None:
        args = ""
    elif delay_ctx[0] == "branch":
        args = ", %s, %s" % (delay_ctx[1], delay_ctx[2])
    else:
        args = ", false, 0u, true"
    halt = []
    if p.d_bit:
        halt.append("s.dBitEnabled")
    if p.t_bit:
        halt.append("s.tBitEnabled")
    if halt:
        o.append("if (%s) %s" % (" || ".join(halt), static_export(S, "0x%xu" % p.pc, args)))

    regs, flags, q = state_unpack(S)
    stall = max([0] + [regs.get(k, 0) for k in pair_reads(p)])
    if (lu.pipeline == "fdiv" or lu.wait_q) and q:
        stall = max(stall, q)
    if stall:
        regs, flags, q = commits_over(regs, flags, q, stall, o)

    vi_written = min(lu.vi_write) if lu.vi_write else 0
    if vi_written:
        o.append("const int32_t oldVi = s.vi[%d];" % vi_written)
    if p.branch:
        kind, cond, tgt, dyn = p.branch
        if kind == "cond":
            o.append("taken = %s;" % cond)
            o.append("target = 0x%xu;" % tgt)
        elif kind == "jump":
            o.append("taken = true; target = 0x%xu;" % tgt)
        else:
            o.append("taken = true; target = %s;" % dyn)

    body = []
    CURRENT["lean"] = p.pc in LEAN_PCS
    CURRENT["norm"] = NORM_IN.get(p.pc, VF0_MASK)
    commit = emit_upper(p.upper, body)
    CURRENT["lean"] = False
    CURRENT["norm"] = VF0_MASK
    if p.i_bit:
        body.append("{ uint32_t b = 0x%08xu; float f; std::memcpy(&f, &b, 4); s.i = Vu1Exec::N(f); }" % p.lower)
    else:
        upper_reg = p.uu.vf_write[0]
        emit_lower(p.lower, p.pc, body, lambda reg: not (p.suppress_lower_vf and reg == upper_reg))
    body.extend(commit)
    up_push, low_push = pair_pushes(p)
    text = []
    for line in body:
        for a, b in STATIC_CALLS:
            line = line.replace(a, b)
        # FSSET / FCSET drop the status / clip write of an entry queued in the same cycle (this pair's upper)
        line = re.sub(r"x\.fsset\((0x[0-9a-f]+u)\);", r"x.sFsset(\1, %s);" % ("true" if up_push else "false"), line)
        line = re.sub(r"x\.fcset\((0x[0-9a-f]+u)\);", r"x.sFcset(\1, %s);" % ("true" if up_push else "false"), line)
        text.append(line)
    o.extend(text)

    bvr, bvv = "bv", "bvv"
    if vi_written and lu.delays_branch:
        if delay_ctx is not None and delay_ctx[0] == "branch":
            o.append("if (!(%s)) { %s = %d; %s = oldVi; } else %s = 0;" % (delay_ctx[1], bvr, vi_written, bvv, bvr))
        else:
            o.append("%s = %d; %s = oldVi;" % (bvr, vi_written, bvv))
    else:
        o.append("%s = 0;" % bvr)

    # writes issued now, then the tick into the next cycle (and what falls due there)
    for kind, idx, lat in pair_writes(p):
        key = ("vf", idx[0], idx[1]) if kind == "vf" else (kind, idx, 0)
        regs[key] = max(regs.get(key, 0), lat)
    flags = flags + [FLAG_LATENCY] * (up_push + low_push)
    lat_q = q_latency(p)
    if lat_q:
        q = lat_q
    regs, flags, q = commits_over(regs, flags, q, 1, o)
    o.append("}")
    out.extend(merge_lane_writes(o))
    return state_pack(regs, flags, q)


def static_drain(S, o):
    """VU1Interpreter::flushPipelines at the end of a program: every write lands, every entry commits."""
    regs, flags, q = state_unpack(S)
    last = max([0] + list(regs.values()) + flags + [q])
    if last:
        commits_over(regs, flags, q, last, o)


def compile_image_static(code, name, pairs, pcs, starts, entries, dynamic_targets):
    labels = {}
    order = []
    work = []

    def label(pc, S):
        key = (pc, S)
        if key not in labels:
            labels[key] = len(order)
            order.append(key)
            work.append(key)
            if sum(1 for k in labels if k[0] == pc) > MAX_VERSIONS:
                raise Unsupported("pipeline state does not converge at %x" % pc)
        return labels[key]

    def region_of(pc):
        return max([0] + [r for r in starts if r <= pc])

    for e in sorted(entries & set(pairs)):
        label(e, EMPTY_STATE)

    bodies = {}
    cross = os.environ.get("VU1RECOMP_CROSS_JR", "1") == "1"
    while work:
        pc, S = work.pop()
        lid = labels[(pc, S)]
        o = ["L_%d:" % lid]
        p = pairs[pc]
        succ = []  # (kind, ...) resolved to gotos after the chunks are known: ("go", lid) placeholders

        def goto(target_pc, St, backward=False):
            tid = label(target_pc, St)
            guard = ""
            if backward:
                guard = "if (--x.loopsLeft == 0u) %s " % static_export(St, "0x%xu" % target_pc)
            return guard + "@GO%d@" % tid

        if p.branch:
            S1 = emit_pair_static(p, S, o)
            ds = pc + 8
            if ds not in pairs:
                raise Unsupported("delay slot of %x not decoded" % pc)
            dp = pairs[ds]
            if dp.branch or dp.e_bit:
                raise Unsupported("branch or E bit in the delay slot of %x" % pc)
            if p.e_bit:
                raise Unsupported("E bit on branch pair %x" % pc)
            kind, cond, tgt, dyn = p.branch
            S2 = emit_pair_static(dp, S1, o, ("branch", "taken", "target"))
            if kind in ("cond", "jump"):
                if tgt in pairs:
                    jump = goto(tgt, S2, tgt <= pc)
                else:
                    jump = static_export(S2, "0x%xu" % tgt)
                if kind == "cond":
                    o.append("if (taken) { %s }" % jump)
                    nxt = pc + 16
                    o.append(goto(nxt, S2) if nxt in pairs else static_export(S2, "0x%xu" % nxt))
                else:
                    o.append(jump)
            else:
                region = region_of(pc)
                parts = []
                for t in pcs:
                    if t not in dynamic_targets:
                        continue
                    if region_of(t) == region:
                        parts.append("case 0x%xu: %s" % (t, goto(t, S2, True)))
                    elif cross:
                        parts.append("case 0x%xu: x.crossJr(0x%xu, 0x%xu); %s" % (t, pc, t, goto(t, S2, True)))
                o.append("switch (target) { %s default: %s }" % (" ".join(parts), static_export(S2, "target")))
        elif p.e_bit:
            S1 = emit_pair_static(p, S, o)
            ds = pc + 8
            dp = pairs[ds]
            if dp.branch or dp.e_bit:
                raise Unsupported("branch or E bit in the E-bit delay slot of %x" % pc)
            S2 = emit_pair_static(dp, S1, o, ("ebit",))
            static_drain(S2, o)
            o.append("x.bvReg = bv; x.bvValue = bvv; x.finishStatic(0x%xu); return kStop;" % ((pc + 16) & 0x3FFF))
        else:
            S1 = emit_pair_static(p, S, o)
            nxt = pc + 8
            o.append(goto(nxt, S1) if nxt in pairs else static_export(S1, "0x%xu" % nxt))
        bodies[lid] = o

    # chunks of consecutive labels (by pc, then version)
    ids = sorted(range(len(order)), key=lambda i: (order[i][0], i))
    chunk_of = {lid: k // CHUNK for k, lid in enumerate(ids)}
    # Entered from outside only at program entries (kEntry) and from other chunks; other labels are plain
    # join points the compiler can merge across.
    entry = {pc: labels[(pc, EMPTY_STATE)] for pc in entries if (pc, EMPTY_STATE) in labels}
    entered = set(entry.values())
    for lid, body in bodies.items():
        for line in body:
            for m in re.finditer(r"@GO(\d+)@", line):
                t = int(m.group(1))
                if chunk_of[t] != chunk_of[lid]:
                    entered.add(t)
    out = []
    shared_chunks = set()
    chunk_names = []
    nchunks = max(chunk_of.values()) + 1
    for c in range(nchunks):
        members = [lid for lid in ids if chunk_of[lid] == c]
        start = len(out)
        out.append("(Vu1Exec &x, uint32_t label)")
        out.append("{")
        out.append("VU1State &s = x.s;")
        out.append("const uint64_t cyc = x.cyc;")
        out.append("uint8_t bv = x.bvReg;")
        out.append("int32_t bvv = x.bvValue;")
        out.append("std::array<uint64_t, 4> *const vfR = x.vfReady.data();")
        out.append("uint64_t *const viR = x.viReady.data();")
        out.append("uint64_t *const accR = x.accReady.data();")
        out.append("uint8_t *const mem = x.data;")
        out.append("const uint32_t mask = x.dataMask;")
        out.append("(void)bv; (void)bvv; (void)vfR; (void)viR; (void)accR; (void)mem; (void)mask; (void)cyc;")
        out.append("bool taken = false;")
        out.append("uint32_t target = 0;")
        out.append("(void)taken; (void)target;")
        out.append("switch (label)")
        out.append("{")
        for lid in members:
            if lid in entered:
                out.append("case %du: goto L_%d;" % (lid, lid))
        out.append("default: x.exportAt(x.s.pc); return kStop;")
        out.append("}")
        for lid in members:
            for line in bodies[lid]:
                def rep(m):
                    t = int(m.group(1))
                    if chunk_of[t] == c:
                        return "goto L_%d;" % t
                    return "{ x.bvReg = bv; x.bvValue = bvv; return %du; }" % t
                out.append(re.sub(r"@GO(\d+)@", rep, line))
        out.append("}")
        out.append("")
        chunk_names.append(share_chunk(out, start, shared_chunks))
    out.append("static void %s(Vu1Exec &x)" % name)
    out.append("{")
    out.append("static const ChunkFn kChunks[%d] = {" % len(order))
    table = [chunk_names[chunk_of[i]] for i in range(len(order))]
    for k in range(0, len(table), 8):
        out.append("    " + ", ".join(table[k:k + 8]) + ",")
    out.append("};")
    out.append("static const int32_t kEntry[%d] = {" % (0x4000 // 8))
    idx = [str(entry.get(pc, -1)) for pc in range(0, 0x4000, 8)]
    for k in range(0, len(idx), 32):
        out.append("    " + ", ".join(idx[k:k + 32]) + ",")
    out.append("};")
    if not (FLAGS["mac_status"] and FLAGS["clip"]) or LEAN_PCS:
        out.append("x.flagsUntracked = true;")
    out.append("uint32_t pc = x.s.pc;")
    masks = sorted({NORM_IN[pc] & ~VF0_MASK for pc in pcs if pc in NORM_IN} - {0})
    if masks:
        index = {m: k + 1 for k, m in enumerate(masks)}
        out.append("static const uint32_t kNormMasks[%d][5] = {" % (len(masks) + 1))
        out.append("    {0u, 0u, 0u, 0u, 0u},")
        for m in masks:
            out.append("    {" + ", ".join("0x%08xu" % ((m >> (32 * k)) & 0xFFFFFFFF) for k in range(5)) + "},")
        out.append("};")
        out.append("static const uint16_t kNormEntry[%d] = {" % (0x4000 // 8))
        nidx = [str(index.get(NORM_IN.get(pc, 0) & ~VF0_MASK, 0)) for pc in range(0, 0x4000, 8)]
        for k in range(0, len(nidx), 32):
            out.append("    " + ", ".join(nidx[k:k + 32]) + ",")
        out.append("};")
        out.append("if (pc < 0x4000u && kNormEntry[pc >> 3] != 0u && !normEntryOk(x.s, kNormMasks[kNormEntry[pc >> 3]]))")
        out.append("{ x.exportAt(pc); return; }")
    out.append("const int32_t start = pc < 0x4000u ? kEntry[pc >> 3] : -1;")
    out.append("if (start < 0) { x.exportAt(pc); return; }")
    out.append("x.loopsLeft = 1u << 24;")
    out.append("uint32_t label = static_cast<uint32_t>(start);")
    out.append("for (;;)")
    out.append("{")
    out.append("label = kChunks[label](x, label);")
    out.append("if (label == kStop) return;")
    out.append("}")
    out.append("}")
    compile_image.versions = len(order)
    return out, len(pcs)


def region_starts(code):
    """Start of every block of code separated by zeros: microprograms uploaded at their own address
    (SLUS_215.67 keeps a second one at 0x2000) are entered by MSCAL/MSCNT there."""
    starts = []
    zeros = 0x100  # a gap of at least this many zero bytes separates programs
    for pc in range(0, len(code), 8):
        if code[pc:pc + 8] == bytes(8):
            zeros += 8
            continue
        if zeros >= 0x100:
            starts.append(pc)
        zeros = 0
    return starts


CHUNK = 64  # pairs per generated function


def compile_image(code, name):
    starts = region_starts(code)
    entries = {0} | set(starts)
    for _ in range(16):
        seen, dynamic, resumes = vu1isa.reachable(code, entries)
        if resumes <= entries:
            break
        entries |= resumes
    pcs = sorted(seen)
    pairs = {pc: Pair(code, pc) for pc in pcs}

    lower_ops = {(p.lower >> 25) & 0x7F for p in pairs.values() if not p.i_bit}
    exact_flags = os.environ.get("VU1RECOMP_EXACT_FLAGS") == "1"
    FLAGS["mac_status"] = exact_flags or bool(lower_ops & MAC_STATUS_READS)
    FLAGS["clip"] = exact_flags or bool(lower_ops & CLIP_READS)
    # JR/JALR go only to entries and return addresses in the compiled code (anything else is exported to
    # the interpreter), which lets stall_bounds leave out interlock checks that can never fire.
    # VU1RECOMP_ALL_STALLS=1 keeps every check.
    dynamic_targets = set(entries) & set(pairs)
    for pc, p in pairs.items():
        if not p.i_bit and ((p.lower >> 25) & 0x7F) in (0x21, 0x25) and pc + 16 in pairs:  # BAL, JALR
            dynamic_targets.add(pc + 16)
    STALL_BOUNDS.clear()
    if os.environ.get("VU1RECOMP_ALL_STALLS") != "1":
        STALL_BOUNDS.update(stall_bounds(pairs, dynamic_targets))

    # Only MAC reads: FMACs no read can see skip their flags (flag_liveness uses the stall bounds). Status
    # reads see the sticky bits of every FMAC, so any of them keeps all flags.
    LEAN_PCS.clear()
    if FLAGS["mac_status"] and not exact_flags and not (lower_ops & STATUS_READS):
        LEAN_PCS.update(flag_liveness(pairs))
    compile_image.lean = len(LEAN_PCS)

    # Operand normalization known at each pair (VU1RECOMP_NORM=0: N() everywhere). Needs the restricted
    # JR targets of stall_bounds: with every pair a JR target nothing is known anyway.
    NORM_IN.clear()
    if STALL_BOUNDS and os.environ.get("VU1RECOMP_NORM", "1") == "1":
        NORM_IN.update(norm_analysis(pairs, entries | dynamic_targets))
    compile_image.norm = sum(1 for m in NORM_IN.values() if m != VF0_MASK)
    compile_image.writers = sum(1 for p in pairs.values() if writes_mac(p.upper))

    compile_image.dropped = 0
    compile_image.versions = 0
    if STATIC:
        return compile_image_static(code, name, pairs, pcs, starts, entries, dynamic_targets)

    global BUDGET_PCS
    BUDGET_PCS = None
    if BLOCK_BUDGET and STALL_BOUNDS:
        BUDGET_PCS = set(entries) | dynamic_targets
        for p in pairs.values():
            if p.branch and p.branch[2] is not None:
                BUDGET_PCS.add(p.branch[2])

    # Every reachable pair can be entered (MSCAL/MSCNT entries, branch and JR targets). The code is split
    # into chunk functions of CHUNK pairs: MSVC stops optimizing functions of ~1000 pairs (C4883).
    # Inside a chunk jumps are gotos; a jump to another chunk returns the target pc to the dispatcher.
    chunk_of = {pc: i // CHUNK for i, pc in enumerate(pcs)}
    current = [None]

    def region_of(pc):
        return max([0] + [r for r in starts if r <= pc])

    def go(target):
        if chunk_of[target] == current[0]:
            return "goto L_%04x;" % target
        if LAZY_CYC:
            return "{ %s return 0x%xu; }" % (SYNC_CYC, target)
        return "return 0x%xu;" % target

    def jump_to(target_expr, static_target, source_pc=None):
        if static_target is not None:
            if static_target in pairs:
                return go(static_target)
            return "{ x.exportAt(0x%xu); return; }" % static_target
        # JR/JALR may jump into another program block (JALR calls of the 0x2000 subroutine and its JR
        # back); such jumps are recorded for PS2X_VU1_VERIFY reports. VU1RECOMP_CROSS_JR=0 sends them
        # to the interpreter instead.
        region = region_of(source_pc) if source_pc is not None else None
        cross = os.environ.get("VU1RECOMP_CROSS_JR", "1") == "1"
        parts = []
        for pc in pcs:
            if STALL_BOUNDS and pc not in dynamic_targets:
                continue
            if region is None or region_of(pc) == region:
                parts.append("case 0x%xu: %s" % (pc, go(pc)))
            elif cross:
                parts.append("case 0x%xu: x.crossJr(0x%xu, 0x%xu); %s" % (pc, source_pc, pc, go(pc)))
        cases = " ".join(parts)
        return "switch (%s) { %s default: x.exportAt(%s); return; }" % (target_expr, cases, target_expr)

    def block(pc):
        o = []
        p = pairs[pc]
        o.append("L_%04x:" % pc)
        if p.branch:
            emit_pair(p, o)
            ds = pc + 8
            if ds not in pairs:
                raise Unsupported("delay slot of %x not decoded" % pc)
            dp = pairs[ds]
            if dp.branch or dp.e_bit:
                raise Unsupported("branch or E bit in the delay slot of %x" % pc)
            if p.e_bit:
                raise Unsupported("E bit on branch pair %x" % pc)
            kind, cond, tgt, dyn = p.branch
            emit_pair(dp, o, ("branch", "taken", "target"))
            if kind == "cond":
                o.append("if (taken) %s" % jump_to("target", tgt))
                nxt = pc + 16
                o.append(go(nxt) if nxt in pairs else "{ x.exportAt(0x%xu); return; }" % nxt)
            elif kind == "jump":
                o.append(jump_to("target", tgt))
            else:
                o.append(jump_to("target", None, pc))
        elif p.e_bit:
            emit_pair(p, o)
            ds = pc + 8
            dp = pairs[ds]
            if dp.branch or dp.e_bit:
                raise Unsupported("branch or E bit in the E-bit delay slot of %x" % pc)
            emit_pair(dp, o, ("ebit",))
            o.append(COMMIT_CHECK)
            o.append("x.finish(0x%xu);" % ((pc + 16) & 0x3FFF))
            o.append("return;")
        else:
            emit_pair(p, o)
            nxt = pc + 8
            if nxt in pairs:
                o.append(go(nxt))
            else:
                o.append("x.exportAt(0x%xu); return;" % nxt)
        # The jump after the last pair: an export or finish reads x.cyc.
        if LAZY_CYC:
            tail = next(k for k in range(len(o) - 1, -1, -1) if o[k] == "}") + 1
            if any(CYC_USE.search(l) for l in o[tail:]):
                o.insert(tail, SYNC_CYC)
        # Leaving the compiled code (export, finish) ends the dispatcher loop.
        return [l.replace("return;", "return kStop;") for l in o]

    o = []
    shared_chunks = set()
    chunk_names = {}
    chunks = sorted(set(chunk_of.values()))
    for c in chunks:
        current[0] = c
        members = [pc for pc in pcs if chunk_of[pc] == c]
        start = len(o)
        o.append("(Vu1Exec &x, uint32_t pc)")
        o.append("{")
        o.append("VU1State &s = x.s;")
        # Locals instead of members: clang-cl does not use type-based alias analysis, so every store into
        # a ready array would otherwise reload x.cyc and the array pointers. cyc is the chunk's copy of
        # x.cyc: stored at the end of each pair, reloaded after advanceTo().
        o.append("uint64_t cyc = x.cyc;")
        if LAZY_CYC:
            o.append("uint8_t bv = x.bvReg;")
            o.append("int32_t bvv = x.bvValue;")
            o.append("(void)bv; (void)bvv;")
        o.append("const uint64_t bEnd = x.budgetEnd;")
        o.append("std::array<uint64_t, 4> *const vfR = x.vfReady.data();")
        o.append("uint64_t *const viR = x.viReady.data();")
        o.append("uint64_t *const accR = x.accReady.data();")
        o.append("uint8_t *const mem = x.data;")
        o.append("const uint32_t mask = x.dataMask;")
        o.append("(void)vfR; (void)viR; (void)accR; (void)mem; (void)mask;")
        o.append("bool taken = false;")
        o.append("uint32_t target = 0;")
        o.append("(void)taken; (void)target;")
        o.append("switch (pc)")
        o.append("{")
        for pc in members:
            o.append("case 0x%xu: goto L_%04x;" % (pc, pc))
        o.append("default: x.exportAt(pc); return kStop;")
        o.append("}")
        body = []
        for pc in members:
            body.extend(block(pc))
        body, dropped = drop_dead_ready(body)
        compile_image.dropped += dropped
        o.extend(body)
        o.append("}")
        o.append("")
        chunk_names[c] = share_chunk(o, start, shared_chunks)
    o.append("static void %s(Vu1Exec &x)" % name)
    o.append("{")
    o.append("static const ChunkFn kChunks[%d] = {" % (0x4000 // 8))
    table = [chunk_names[chunk_of[pc]] if pc in chunk_of else "nullptr" for pc in range(0, 0x4000, 8)]
    for k in range(0, len(table), 8):
        o.append("    " + ", ".join(table[k:k + 8]) + ",")
    o.append("};")
    if not (FLAGS["mac_status"] and FLAGS["clip"]) or LEAN_PCS:
        o.append("x.flagsUntracked = true;")
    o.append("uint32_t pc = x.s.pc;")
    # Entered from outside at a pair whose operands are assumed normalized (a resume after an export):
    # check the assumption, else the interpreter runs this slice.
    masks = sorted({NORM_IN[pc] & ~VF0_MASK for pc in pcs if pc in NORM_IN} - {0})
    if masks:
        index = {m: k + 1 for k, m in enumerate(masks)}
        o.append("static const uint32_t kNormMasks[%d][5] = {" % (len(masks) + 1))
        o.append("    {0u, 0u, 0u, 0u, 0u},")
        for m in masks:
            o.append("    {" + ", ".join("0x%08xu" % ((m >> (32 * k)) & 0xFFFFFFFF) for k in range(5)) + "},")
        o.append("};")
        o.append("static const uint16_t kNormEntry[%d] = {" % (0x4000 // 8))
        idx = [str(index.get(NORM_IN.get(pc, 0) & ~VF0_MASK, 0)) for pc in range(0, 0x4000, 8)]
        for k in range(0, len(idx), 32):
            o.append("    " + ", ".join(idx[k:k + 32]) + ",")
        o.append("};")
        o.append("if (pc < 0x4000u && kNormEntry[pc >> 3] != 0u && !normEntryOk(x.s, kNormMasks[kNormEntry[pc >> 3]]))")
        o.append("{ x.exportAt(pc); return; }")
    o.append("for (;;)")
    o.append("{")
    o.append("const ChunkFn fn = pc < 0x4000u ? kChunks[pc >> 3] : nullptr;")
    o.append("if (!fn) { x.exportAt(pc); return; }")
    o.append("pc = fn(x, pc);")
    o.append("if (pc == kStop) return;")
    o.append("}")
    o.append("}")
    return o, len(pcs)


HEADER = """// Generated by tools/vu1recomp/vu1recomp.py from a VU1 code image of the game. Do not commit.
#include "runtime/vu/vu1_exec.h"

#include <cmath>
#include <cstring>
#include <limits>

// Built with the runtime's floating-point model (/fp:precise, no contraction), like the interpreter.
namespace vu1_aot
{
    inline constexpr uint32_t kStop = 0xFFFFFFFFu; // the program ended or exported its state
    using ChunkFn = uint32_t (*)(Vu1Exec &, uint32_t);

    // The lanes in Mask (bit c = lane c) of src into dst, as one 16-byte store (see merge_lane_writes).
    template <int Mask>
    inline void put4(float *dst, const float *src)
    {
#if defined(VU1X_SIMD)
        _mm_storeu_ps(dst, _mm_blend_ps(_mm_loadu_ps(dst), _mm_loadu_ps(src), Mask));
#else
        for (int c = 0; c < 4; ++c)
            if (Mask >> c & 1)
                dst[c] = src[c];
#endif
    }

    // Every lane in the mask (bit reg * 4 + lane, then 128 + ACC lane) is already what Vu1Exec::N makes of it.
    [[maybe_unused]] inline bool normEntryOk(const VU1State &s, const uint32_t (&words)[5])
    {
        for (uint32_t k = 0; k < 5u; ++k)
        {
            for (uint32_t word = words[k]; word != 0u; word &= word - 1u)
            {
                const uint32_t bit = k * 32u + static_cast<uint32_t>(__builtin_ctz(word));
                const float v = bit < 128u ? s.vf[bit >> 2][bit & 3u] : s.acc[bit - 128u];
                const float n = Vu1Exec::N(v);
                if (std::memcmp(&v, &n, 4) != 0)
                    return false;
            }
        }
        return true;
    }
"""


def main():
    if len(sys.argv) < 3:
        print(__doc__)
        sys.exit(2)
    out_dir = sys.argv[1]
    os.makedirs(out_dir, exist_ok=True)
    ok = 0
    paths = sorted(p for arg in sys.argv[2:] for p in glob.glob(arg))
    for path in paths:
        base = os.path.basename(path)
        h = base[len("vu1_"):-len(".bin")]
        code = open(path, "rb").read()
        name = "vu1_%s" % h
        try:
            body, count = compile_image(code, name)
        except Unsupported as e:
            print("%s: not compiled: %s" % (base, e))
            continue
        lines = [HEADER] + ["    " + l for l in body] + [
            "}", "",
            "static Vu1ProgramRegistrar g_register_%s(0x%sull, vu1_aot::%s);" % (h, h, name), ""]
        output_path = os.path.join(out_dir, "%s.cpp" % name)
        content = "\n".join(lines)
        previous = None
        if os.path.exists(output_path):
            with open(output_path, "r") as f:
                previous = f.read()
        # Preserve timestamps so adding an image only rebuilds new VU programs.
        if previous != content:
            with open(output_path, "w", newline="\n") as f:
                f.write(content)
        ok += 1
        dropped = [k for k in ("mac_status", "clip") if not FLAGS[k]]
        print("%s: %d pairs, %d with known-normalized operands, %d of %d FMACs without flags, %d dead ready stores%s%s" % (
            base, count, compile_image.norm, compile_image.lean, compile_image.writers, compile_image.dropped,
            ("; no " + "/".join(dropped) + " flags") if dropped else "",
            ("; %d static blocks" % compile_image.versions) if STATIC else ""))
    print("vu1recomp: %d of %d images compiled" % (ok, len(paths)))
    # Do not silently ship an incomplete AOT set and fall back to slow interpretation.
    if not paths or ok != len(paths):
        sys.exit(1)


if __name__ == "__main__":
    main()
