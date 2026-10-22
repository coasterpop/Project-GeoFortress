#!/usr/bin/env python3
"""Finds functions that are reachable only through code pointers stored in data.

Ghidra discovers functions mostly from direct calls. Virtual-method tables, callback tables
and state-machine handlers are reached only via `jalr`, so many of them end up unmapped
(no function) or buried inside a neighbouring function. At runtime every such indirect call
fails with `[guest-branch:missing-target] kind=IndirectCall` (e.g. 0x14E9F8, 0x14A2C0).

A 32-bit word in the data part of the ELF is treated as a code pointer when:
  * it points into the code range, is 4-aligned and is not already a function start;
  * the preceding word is a nop or the word before that is `jr $ra` (function boundary);
  * the target looks like a function: `addiu $sp, $sp, -N` prologue, or a leaf with
    `jr $ra` within the first 16 instructions.

Output CSV (Name,Start,End,Size) for fix_ghidra_map.py --manual. End = next function start
or pointer target (labels are ignored), capped at --max-size.

Usage: find_code_pointers.py game/SLUS_215.67 config/ghidra/sfexa_functions.csv out.csv
                             [--code-end 0x3A5000] [--max-size 0x4000]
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


def looks_like_function(addr):
    first = word(addr)
    if first is None or first == 0:
        return False
    if (first >> 16) == 0x27BD and (first & 0x8000):  # addiu sp, sp, -N
        return True
    return any(word(addr + 4 * k) == JR_RA for k in range(16))


targets = {}
for i, value in enumerate(words):
    src = seg_start + i * 4
    if src < a.code_end:                    # only pointers stored in data
        continue
    if not (seg_start <= value < a.code_end) or value % 4 or value in func_starts:
        continue
    if word(value - 4) != 0 and word(value - 8) != JR_RA:
        continue
    if not looks_like_function(value):
        continue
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
        w.writerow([f"PTR_FUN_{t:08x}", f"0x{t:08X}", f"0x{end:08X}", end - t])

print(f"pointer targets: {len(targets)} -> {a.out}")
