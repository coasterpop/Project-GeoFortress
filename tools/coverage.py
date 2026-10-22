#!/usr/bin/env python3
"""Accuracy metric 1: static code coverage of the function map + runtime misses.

Static part: share of non-zero words in the code range of SLUS_215.67 that belong to a
mapped function/entry in the cleaned map (config/ghidra/sfexa_functions.fixed.csv).
Runtime part (optional): unique `[guest-branch:missing-target]` targets found in run logs.

Usage: coverage.py game/SLUS_215.67 config/ghidra/sfexa_functions.fixed.csv [run.log ...]
                   [--code-end 0x3A5000] [--json out.json]
"""
import argparse
import csv
import json
import re
import struct

ap = argparse.ArgumentParser()
ap.add_argument("elf")
ap.add_argument("map_csv")
ap.add_argument("logs", nargs="*")
ap.add_argument("--code-end", type=lambda s: int(s, 0), default=0x3A5000)
ap.add_argument("--json", default=None)
a = ap.parse_args()

data = open(a.elf, "rb").read()
phoff, = struct.unpack_from("<I", data, 0x1C)
_, p_off, p_vaddr, _, p_filesz = struct.unpack_from("<5I", data, phoff)
code_start = p_vaddr
n = (min(a.code_end, p_vaddr + p_filesz) - code_start) // 4
words = struct.unpack_from("<%dI" % n, data, p_off)

covered = bytearray(n)
entries = 0
for row in csv.DictReader(open(a.map_csv, newline="")):
    s, e = int(row["Start"], 16), int(row["End"], 16)
    entries += 1
    lo, hi = max(s, code_start), min(e, code_start + n * 4)
    for k in range((lo - code_start) // 4, (hi - code_start) // 4):
        covered[k] = 1

nonzero = [k for k in range(n) if words[k] != 0]
nz_cov = sum(covered[k] for k in nonzero)
result = {
    "map_entries": entries,
    "code_range": f"0x{code_start:X}-0x{code_start + n * 4:X}",
    "nonzero_words": len(nonzero),
    "nonzero_covered": nz_cov,
    "coverage_pct": round(100.0 * nz_cov / max(1, len(nonzero)), 2),
}

misses = {}
pat = re.compile(r"\[guest-branch:missing-target\] kind=(\w+).*?source=0x([0-9a-f]+) target=0x([0-9a-f]+)")
for path in a.logs:
    for line in open(path, encoding="utf-8", errors="replace"):
        m = pat.search(line)
        if m:
            misses.setdefault(int(m.group(3), 16), (m.group(1), int(m.group(2), 16)))
if a.logs:
    result["runtime_missing_targets"] = len(misses)
    result["missing"] = [f"0x{t:X} ({k} from 0x{s:X})" for t, (k, s) in sorted(misses.items())]

print(f"map entries        : {result['map_entries']}")
print(f"code range         : {result['code_range']}")
print(f"coverage (non-zero): {result['nonzero_covered']}/{result['nonzero_words']} words = {result['coverage_pct']}%")
if a.logs:
    print(f"runtime misses     : {result['runtime_missing_targets']}")
    for m in result["missing"]:
        print(f"  {m}")
if a.json:
    json.dump(result, open(a.json, "w"), indent=2)
