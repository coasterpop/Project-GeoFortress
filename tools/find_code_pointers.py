#!/usr/bin/env python3
"""Finds functions that are reachable only through code pointers stored in data.

Ghidra discovers functions mostly from direct calls. Virtual-method tables, callback tables
and state-machine handlers are reached only via `jalr`, so many of them end up unmapped
(no function) or buried inside a neighbouring function. At runtime every such indirect call
fails with `[guest-branch:missing-target] kind=IndirectCall` (e.g. 0x14E9F8, 0x14A2C0).

A 32-bit word in the data part of the ELF is treated as a code pointer when:
  * it points into the code range, is 4-aligned and is not already a function start;
  * the preceding word is a nop or the word before that is `jr $ra` (function boundary);
  * the target looks like a function: `addiu $sp, $sp, -N` prologue, a tail-call thunk `j target`
    (also `lui aN, hi; j target; addiu aN, aN, lo`),
    or a leaf with `jr $ra` within the first 16 instructions; or it sits right after the previous
    function's `jr $ra` + delay slot + zero padding (any first instruction, e.g. the FPU leaf
    0x28E1F0 whose `jr $ra` is its 28th instruction).

With --code-refs, addresses built in code by `lui rX, hi` + `addiu/ori rY, rX, lo` (within 8
instructions) are candidates too: callbacks registered with a setter call, e.g. the CRI ADX SIF
transfer done-callback 0x150248 (`lui a1, 0x15; addiu a1, a1, 0x248`). Same filters apply.

Output CSV (Name,Start,End,Size) for fix_ghidra_map.py --manual. End = next function start
or pointer target (labels are ignored), capped at --max-size.

Usage: find_code_pointers.py game/SLUS_215.67 config/ghidra/sfexa_functions.csv out.csv
                             [--code-end 0x3A5000] [--max-size 0x4000] [--code-refs]
"""
import argparse
import bisect
import csv
import struct

ap = argparse.ArgumentParser()
ap.add_argument("elf")
ap.add_argument("ghidra_csv", help="raw Ghidra export (all functions and labels)")
ap.add_argument("out")
ap.add_argument("--code-end", type=lambda s: int(s, 0), default=0x3A5000,
                help="end of the code part of the main section (data/VU microcode after it)")
ap.add_argument("--max-size", type=lambda s: int(s, 0), default=0x4000)
ap.add_argument("--code-refs", action="store_true",
                help="only report addresses built by lui+addiu/ori in code (not data pointers)")
a = ap.parse_args()

data = open(a.elf, "rb").read()
phoff, = struct.unpack_from("<I", data, 0x1C)
p_type, p_off, p_vaddr, _, p_filesz = struct.unpack_from("<5I", data, phoff)
assert p_type == 1, "expected the first program header to be LOAD"
count = p_filesz // 4
words = struct.unpack_from("<%dI" % count, data, p_off)
seg_start, seg_end = p_vaddr, p_vaddr + count * 4


def word(addr):
    if seg_start <= addr < seg_end:
        return words[(addr - seg_start) // 4]
    return None


JR_RA = 0x03E00008
rows = list(csv.DictReader(open(a.ghidra_csv, newline="")))
func_starts = {int(r["Start"], 16) for r in rows if not r["Name"].startswith(("entry_", "LAB_", "caseD_", "switchD_", "default"))}
# Switch jump tables are data full of code addresses, but their targets are case labels inside
# the switch's function: splitting them off as functions breaks the code after the case.
case_labels = {int(r["Start"], 16) for r in rows if r["Name"].startswith(("caseD_", "switchD_"))}


def looks_like_function(addr):
    first = word(addr)
    if first is None or first == 0:
        return False
    if (first >> 16) == 0x27BD and (first & 0x8000):  # addiu sp, sp, -N
        return True
    # Tail-call thunk `j target` (+ delay slot) into the code range, e.g. the vtable entries
    # 0x27F360/0x27F370/0x27F380: no prologue and no jr $ra of their own.
    if (first >> 26) == 0x02:
        target = ((addr + 4) & 0xF0000000) | ((first & 0x03FFFFFF) << 2)
        if seg_start <= target < a.code_end:
            return True
    # Argument-setting tail thunk: lui aN, hi; j target; addiu aN, aN, lo.
    # 0x2D8160 and its siblings have no jr $ra; scanning for one misses their entries.
    jump, delay = word(addr + 4), word(addr + 8)
    reg = (first >> 16) & 31
    if (first >> 26) == 0x0F and 4 <= reg <= 7 and jump is not None and delay is not None:
        target = ((addr + 8) & 0xF0000000) | ((jump & 0x03FFFFFF) << 2)
        if (jump >> 26) == 0x02 and seg_start <= target < a.code_end:
            if (delay >> 26) == 0x09 and ((delay >> 21) & 31) == reg and ((delay >> 16) & 31) == reg:
                return True
    return any(word(addr + 4 * k) == JR_RA for k in range(16))


def after_function_end(addr):
    """True when addr follows `jr $ra`, its delay slot and only zero padding."""
    for k in range(2, 9):
        if word(addr - 4 * k) == JR_RA:
            return all(word(addr - 4 * j) == 0 for j in range(1, k - 1))
    return False


def candidate(value, need_shape=True):
    if not (seg_start <= value < a.code_end) or value % 4 or value in func_starts or value in case_labels:
        return False
    first = word(value)
    if (word(value - 8) or 0) >> 26 == 0x02 and first is not None and (first >> 16) == 0x27BD and first & 0x8000:
        # The previous function ends in a tail jump `j` + delay slot and this one opens with a
        # stack frame (0x1EFD10 after the thunk-like 0x1EFCF0).
        return True
    if word(value - 4) != 0 and word(value - 8) != JR_RA:
        return False
    if after_function_end(value):
        return word(value) not in (None, 0)
    # An address the code builds explicitly at a function boundary is evidence enough; such
    # callbacks often start with a NULL check that parks in a long loop (no early jr $ra).
    return looks_like_function(value) if need_shape else word(value) not in (None, 0)


def code_refs():
    """Yields (address, site) for lui+addiu/ori pairs in the code part."""
    end = (a.code_end - seg_start) // 4
    for i in range(min(end, count)):
        w = words[i]
        if (w >> 26) != 0x0F:               # lui
            continue
        rt, hi = (w >> 16) & 31, w & 0xFFFF
        for k in range(1, 9):
            if i + k >= count:
                break
            x = words[i + k]
            op, rs, rd = x >> 26, (x >> 21) & 31, (x >> 16) & 31
            if op in (0x09, 0x0D) and rs == rt:  # addiu / ori from the lui register
                lo = x & 0xFFFF
                value = (hi << 16) + (lo - 0x10000 if op == 0x09 and lo & 0x8000 else lo)
                yield value & 0xFFFFFFFF, seg_start + i * 4
                break
            if rd == rt and op not in (0x2B, 0x29, 0x28, 0x3F, 0x1F):  # rt overwritten (not a store)
                break


targets = {}
if a.code_refs:
    for value, src in code_refs():
        if candidate(value, need_shape=False):
            targets.setdefault(value, src)
else:
    for i, value in enumerate(words):
        src = seg_start + i * 4
        if src < a.code_end:                    # only pointers stored in data
            continue
        if candidate(value):
            targets.setdefault(value, src)

# Clamp only at function starts and other pointer targets, never at Ghidra labels:
# labels in unmapped code are usually branch targets inside the same function.
boundaries = sorted(func_starts | set(targets))
with open(a.out, "w", newline="") as fh:
    w = csv.writer(fh)
    w.writerow(["Name", "Start", "End", "Size"])
    for t in sorted(targets):
        j = bisect.bisect_right(boundaries, t)
        nxt = boundaries[j] if j < len(boundaries) else t + a.max_size
        end = min(nxt, t + a.max_size)
        if (word(t) >> 26) == 0x0F and (word(t + 4) or 0) >> 26 == 0x02:
            # The jump and its delay slot complete this thunk; do not swallow later labels.
            end = min(end, t + 12)
        w.writerow([f"{'REF' if a.code_refs else 'PTR'}_FUN_{t:08x}", f"0x{t:08X}", f"0x{end:08X}", end - t])

print(f"{'code-ref' if a.code_refs else 'pointer'} targets: {len(targets)} -> {a.out}")
