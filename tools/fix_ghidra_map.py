#!/usr/bin/env python3
"""Cleans the function map exported by ExportPS2Functions.java before feeding it to ps2_recomp.

Problems with the raw export of SLUS_215.67:
  * Functions with a discontiguous body (Ghidra merges shared tails): End is the farthest
    chunk, while ps2_recomp treats [Start, End) as contiguous and pulls megabytes of data into C++.
  * entry_* labels (entry points inside functions and dangling code) can stretch into data.

Rules:
  1. Functions (FUN_*, thunk_*, entry, named): End := min(End, start of the next FUNCTION).
     Only for discontiguous bodies (End-Start > Size+64) is Start+Size+4 used.
     Do NOT clamp ordinary functions by Size: Size excludes the delay slot after jr $ra.
  2. A label inside a function is dropped: ps2_recomp finds inner entry points itself and
     emits entry_ wrappers (with --keep-inner-labels: End := end of the enclosing function).
     If the label extends past the end of its function, the part beyond the end becomes its
     own entry (code reachable only through pointers, e.g. 0x14E9F8).
  3. A label outside any function longer than --max-label bytes is dropped (data, or code
     Ghidra could not decode).

Usage: fix_ghidra_map.py in.csv out.csv [--max-label 4096] [--manual config/ghidra/manual_functions.csv]
                         [--elf game/SLUS_215.67]

Manual entries are never clamped and replace the Ghidra entry with the same start address.
"""
import argparse
import bisect
import csv

ap = argparse.ArgumentParser()
ap.add_argument("src")
ap.add_argument("dst")
ap.add_argument("--max-label", type=int, default=4096)
ap.add_argument("--manual", action="append", default=[],
                help="CSV of manual fixes (Name,Start,End[,Size]); overrides Ghidra entries with the same Start; repeatable")
ap.add_argument("--elf", default=None,
                help="game ELF; used to skip nop padding at the start of tail entries")
ap.add_argument("--keep-inner-labels", action="store_true",
                help="keep labels inside functions (bloats output: each label = a copy of the tail)")
a = ap.parse_args()


# Ghidra labels (not function starts): entry_* entry points, LAB_*, switch cases
# (caseD_*, default*, switchD_*). Treating caseD_* as functions splits a function
# with a switch into pieces and breaks control flow (see 0x1a3fb0).
LABEL_PREFIXES = ("entry_", "LAB_", "caseD_", "switchD_", "default")


def is_label(name):
    return name.startswith(LABEL_PREFIXES)


def load_elf_words(path):
    """Return a word reader for the single LOAD segment of the PS2 ELF (or None)."""
    if not path:
        return None
    import struct
    data = open(path, "rb").read()
    phoff, = struct.unpack_from("<I", data, 0x1C)
    phnum, = struct.unpack_from("<H", data, 0x2C)
    segs = []
    for k in range(phnum):
        p_type, p_off, p_vaddr, _, p_filesz = struct.unpack_from("<5I", data, phoff + k * 32)
        if p_type == 1 and p_filesz:
            segs.append((p_vaddr, p_off, p_filesz))

    def word(addr):
        for vaddr, off, size in segs:
            if vaddr <= addr < vaddr + size - 3:
                return struct.unpack_from("<I", data, off + addr - vaddr)[0]
        return None
    return word


elf_word = load_elf_words(a.elf)


DISCONTIG_SLACK = 64  # if End-Start exceeds Size by more than this, the body is discontiguous

rows = list(csv.DictReader(open(a.src, newline="")))
manual = []
if a.manual:
    for path in a.manual:
        manual += [m for m in csv.DictReader(open(path, newline="")) if m.get("Name")]
    mstarts = {int(m["Start"], 16) for m in manual}
    rows = [r for r in rows if int(r["Start"], 16) not in mstarts]
    for m in manual:
        m["Size"] = m.get("Size") or str(int(m["End"], 16) - int(m["Start"], 16))
        m["_manual"] = True
    rows += manual
for r in rows:
    r["_s"] = int(r["Start"], 16)
    r["_e"] = int(r["End"], 16)
    r["_n"] = int(r["Size"])

funcs = sorted((r for r in rows if not is_label(r["Name"])), key=lambda r: r["_s"])
labels = [r for r in rows if is_label(r["Name"])]

# 1. functions
fstarts = [f["_s"] for f in funcs]
clamped = 0
for i, f in enumerate(funcs):
    nxt = funcs[i + 1]["_s"] if i + 1 < len(funcs) else f["_e"]
    span = f["_e"] - f["_s"]
    if f.get("_manual"):
        end = f["_e"]
    elif span - f["_n"] <= DISCONTIG_SLACK or nxt >= f["_e"]:
        # Ordinary function: Ghidra's End is more accurate than Size (Size often excludes
        # the delay slot after jr $ra - clamping by Size dropped `addiu sp, N` from the
        # epilogue and corrupted the stack, see FUN_001a1b90).
        # A body with no other function inside its range is contiguous whatever Size says:
        # Ghidra leaves switch case blocks out of Size (FUN_001141c8, libmpeg picture decode,
        # jumped through its table into a clamped-off case).
        end = min(f["_e"], nxt)
    else:
        # Discontiguous body: the main chunk is ~Size bytes (+ delay slot).
        end = min(f["_e"], f["_s"] + max(f["_n"], 4) + 4, nxt)
    if end != f["_e"]:
        clamped += 1
    f["_end"] = end

# 2-3. labels
kept_labels, dropped, tails = [], 0, []
for l in labels:
    i = bisect.bisect_right(fstarts, l["_s"]) - 1
    if i >= 0 and funcs[i]["_s"] <= l["_s"] < funcs[i]["_end"]:
        fend = funcs[i]["_end"]
        if l["_e"] > fend:
            # The label runs past the end of its function into code no function covers
            # (e.g. 0x14E9F8, a callback setter reached only through a pointer table).
            # Keep that tail as its own entry so indirect calls have a target.
            nxt_i = bisect.bisect_right(fstarts, fend - 1)
            nxt = fstarts[nxt_i] if nxt_i < len(fstarts) else l["_e"]
            tail_end = min(l["_e"], nxt)
            start = fend
            if elf_word:
                while start < tail_end and elf_word(start) == 0:   # skip nop padding
                    start += 4
            if 0 < tail_end - start <= a.max_label:
                tails.append({"Name": f"entry_{start:08x}", "_s": start, "_end": tail_end})
        if not a.keep_inner_labels:
            dropped += 1
            continue
        l["_end"] = min(l["_e"], fend)
    else:
        nxt_i = bisect.bisect_right(fstarts, l["_s"])
        nxt = fstarts[nxt_i] if nxt_i < len(fstarts) else l["_e"]
        l["_end"] = min(l["_e"], nxt)
        if l["_end"] - l["_s"] > a.max_label:
            dropped += 1
            continue
    if l["_end"] > l["_s"]:
        kept_labels.append(l)
    else:
        dropped += 1

out = sorted(funcs + kept_labels + tails, key=lambda r: (r["_s"], is_label(r["Name"])))
seen, n = set(), 0
with open(a.dst, "w", newline="") as fh:
    w = csv.writer(fh)
    w.writerow(["Name", "Start", "End", "Size"])
    for r in out:
        if r["_s"] in seen or r["_end"] <= r["_s"]:
            continue
        seen.add(r["_s"])
        w.writerow([r["Name"], f"0x{r['_s']:08X}", f"0x{r['_end']:08X}", r["_end"] - r["_s"]])
        n += 1

print(f"manual={len(manual)} in={len(rows)} funcs={len(funcs)} labels={len(labels)} out={n} "
      f"clamped_funcs={clamped} dropped_labels={dropped} tail_entries={len(tails)}")
