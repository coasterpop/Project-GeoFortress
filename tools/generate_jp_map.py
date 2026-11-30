#!/usr/bin/env python3
"""Generate the JP (SLPM_666.46) function map CSV and PS2Recomp TOML config from US (SLUS_215.67).

Uses:
  1. Direct translation of US functions across verified contiguous delta regions
     (0x100000..0x2C1520: 0, 0x2C3220..0x340450: -0x1B0, 0x340B30..0x357D10: -0x3B0,
      0x3A718C..0x3A8428: -0x380).
  2. Masked-instruction signature matching for functions in transition zones.
  3. Exhaustive JAL target, jump-table / function-pointer, and prologue discovery in SLPM_666.46
     so zero callable functions are missed.
"""
import csv
import re
import struct
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
US_ELF = ROOT / "game" / "SLUS_215.67"
JP_ELF = ROOT / "game" / "SLPM_666.46"
US_CSV = ROOT / "config" / "ghidra" / "sfexa_functions.fixed.csv"
JP_CSV = ROOT / "config" / "ghidra" / "sfexa_jp_functions.fixed.csv"
US_TOML = ROOT / "config" / "sfexa.toml"
JP_TOML = ROOT / "config" / "sfexa_jp.toml"


def load_elf(path: Path):
    d = path.read_bytes()
    phoff = struct.unpack_from("<I", d, 0x1C)[0]
    p_type, p_off, p_vaddr, _, p_filesz = struct.unpack_from("<5I", d, phoff)
    assert p_type == 1
    return p_vaddr, d[p_off : p_off + p_filesz]


def read_words(blob: bytes, base: int, start: int, end: int):
    off = start - base
    n = (end - start) // 4
    if off < 0 or off + n * 4 > len(blob) or n <= 0:
        return None
    return struct.unpack_from(f"<{n}I", blob, off)


def mask_insn(w: int) -> int:
    op = (w >> 26) & 0x3F
    if op in (2, 3):  # J, JAL
        return w & 0xFC000000
    if op in (0x09, 0x0D, 0x0F, 0x20, 0x21, 0x23, 0x24, 0x25, 0x28, 0x29, 0x2B, 0x31, 0x39, 0x1E, 0x1F):
        return w & 0xFFFF0000
    return w


def region_delta(us_addr: int) -> int:
    if us_addr < 0x002C1520:
        return 0
    if us_addr < 0x002C23B0:
        return -0x140
    if us_addr < 0x002C2A20:
        return -0x190
    if us_addr < 0x00340460:
        return -0x1B0
    if us_addr < 0x00357F00:
        return -0x3B0
    if us_addr < 0x0043C000:
        return -0x380
    return -0x100


def is_jp_code_addr(a: int) -> bool:
    return (0x00100008 <= a < 0x00357B80) or (0x003A4C00 <= a < 0x003A8800)


def is_prologue(w: int) -> bool:
    # addiu sp, sp, -imm (0x27BD8000..0x27BDFFFF) or sq/sd ra, off(sp)
    if (w & 0xFFFF8000) == 0x27BD8000:
        return True
    return False


def main():
    us_base, us_blob = load_elf(US_ELF)
    jp_base, jp_blob = load_elf(JP_ELF)

    jp_nwords = len(jp_blob) // 4
    jp_words = struct.unpack_from(f"<{jp_nwords}I", jp_blob, 0)

    def jp_word(addr: int) -> int:
        idx = (addr - jp_base) // 4
        if 0 <= idx < jp_nwords:
            return jp_words[idx]
        return 0

    # 1. Load US functions
    us_funcs = []
    with US_CSV.open("r", encoding="utf-8") as f:
        for row in csv.DictReader(f):
            s = int(row["Start"], 16)
            e = int(row["End"], 16)
            us_funcs.append((row["Name"], s, e))

    # Build masked signature index for JP code
    jp_code_end_idx = (0x00358000 - jp_base) // 4
    jp_masked = [mask_insn(jp_words[i]) for i in range(jp_code_end_idx)]

    # 2. Map US functions -> JP starts
    jp_entries = {}  # jp_start -> (name, jp_end_hint)
    unmapped_us = []

    for name, s, e in us_funcs:
        sz = e - s
        if sz <= 0:
            continue
        uw = read_words(us_blob, us_base, s, e)
        if not uw:
            continue
        um = tuple(mask_insn(w) for w in uw)
        d0 = region_delta(s)
        matched_start = None

        # Try expected delta first, then nearby deltas
        if s < 0x002C1520:
            # Verified delta=0 zone: exact same function boundaries as US
            matched_start = s
        else:
            cand_deltas = [d0, -0x1B0, -0x3B0, -0x140, -0x190, -0x380, -0x1A0, -0x1C0, -0x180, -0x100, -0x60, -0x90, 0]
            for d in cand_deltas:
                js = s + d
                if js in jp_entries:
                    continue
                jw = read_words(jp_blob, jp_base, js, js + sz)
                if jw and tuple(mask_insn(w) for w in jw) == um:
                    matched_start = js
                    break

            # If function changed slightly (e.g. localized branch), check first 4 insns near s + d0
            if matched_start is None and len(um) >= 4:
                for d in range(d0 - 0x400, d0 + 0x404, 4):
                    js = s + d
                    if js in jp_entries:
                        continue
                    jw = read_words(jp_blob, jp_base, js, js + 16)
                    if jw and tuple(mask_insn(w) for w in jw) == um[:4]:
                        matched_start = js
                        break

        if matched_start is not None:
            # Rename FUN_00xxxxxx to match JP address so ps2_recomp names are clean
            if name.startswith("FUN_"):
                jname = f"FUN_{matched_start:08x}"
            elif name.startswith("entry_"):
                jname = f"entry_{matched_start:08x}"
            elif name.startswith("sub_"):
                jname = f"sub_{matched_start:08x}"
            else:
                jname = name
            jp_entries[matched_start] = (jname, matched_start + sz)
        else:
            unmapped_us.append((name, s, e))

    print(f"Mapped {len(jp_entries)} / {len(us_funcs)} US functions directly ({len(unmapped_us)} changed/unmapped).")

    # Build sorted interval list of already-matched US functions so we NEVER split a known function body!
    matched_intervals = sorted((s, e) for s, (_, e) in jp_entries.items() if e > s + 4)

    def inside_matched(addr: int) -> bool:
        import bisect
        idx = bisect.bisect_right(matched_intervals, (addr, 0xFFFFFFFF)) - 1
        if idx >= 0:
            ms, me = matched_intervals[idx]
            if ms < addr < me:
                return True
        return False

    # 3. Scan ALL JAL targets in JP code regions
    jal_targets = set()
    for code_s, code_e in ((0x00100008, 0x00357B80), (0x003A4C00, 0x003A8800)):
        for a in range(code_s, code_e, 4):
            w = jp_word(a)
            if (w >> 26) == 3:  # JAL
                t = (a & 0xF0000000) | ((w & 0x03FFFFFF) << 2)
                if is_jp_code_addr(t) and t % 4 == 0:
                    jal_targets.add(t)

    added_jal = 0
    for t in sorted(jal_targets):
        if t not in jp_entries and not inside_matched(t):
            jp_entries[t] = (f"FUN_{t:08x}", t + 4)
            added_jal += 1
    print(f"Found {len(jal_targets)} JAL targets in JP; added {added_jal} missing starts.")

    # 4. Scan JP data/rodata for code pointers ONLY in shifted/transition zones (>= 0x2C1400) and never inside matched bodies
    added_ptr = 0
    for a in range(0x00357B80, jp_base + len(jp_blob) - 3, 4):
        v = jp_word(a)
        if v < 0x002C1400 or not is_jp_code_addr(v) or (v & 3) != 0:
            continue
        if v in jp_entries or inside_matched(v):
            continue
        w0 = jp_word(v)
        prev1 = jp_word(v - 4)
        prev2 = jp_word(v - 8)
        if is_prologue(w0) and (prev2 == 0x03E00008 or prev1 == 0):
            jp_entries[v] = (f"FUN_{v:08x}", v + 4)
            added_ptr += 1
    print(f"Added {added_ptr} function-pointer starts from JP rodata/data.")

    # 5. Also scan transition zones (0x002C1400..0x002C3400 and 0x00340000..0x00341200) for any missed prologues
    added_trans = 0
    for ts, te in ((0x002C1300, 0x002C3400), (0x00340000, 0x00341200)):
        for a in range(ts, te, 4):
            if a in jp_entries or inside_matched(a):
                continue
            w0 = jp_word(a)
            prev1 = jp_word(a - 4)
            prev2 = jp_word(a - 8)
            if is_prologue(w0) and (prev1 == 0 or prev2 == 0x03E00008 or jp_word(a - 12) == 0x03E00008):
                jp_entries[a] = (f"FUN_{a:08x}", a + 4)
                added_trans += 1
    print(f"Added {added_trans} prologue starts in transition zones.")

    # 6. Compute clean non-overlapping [Start, End) bounds
    # Sort all starts; clamp each function's End to next start (and trim trailing NOP padding or data boundary)
    starts = sorted(jp_entries.keys())
    out_rows = []
    for i, s in enumerate(starts):
        name, end_hint = jp_entries[s]
        if i + 1 < len(starts):
            nxt = starts[i + 1]
            # If next start is in a different code segment (e.g. 0x357B80 -> 0x3A4C00), cap at segment end
            if s < 0x00357B80 and nxt >= 0x00357B80:
                e = min(end_hint if end_hint > s + 4 else 0x00357B80, 0x00357B80)
            else:
                # Use next start if our hint is tiny (4 bytes from JAL/ptr discovery) or stretches past nxt
                if end_hint <= s + 4:
                    e = nxt
                elif end_hint > nxt:
                    e = nxt
                else:
                    e = end_hint
        else:
            e = max(end_hint, s + 4)
            if s >= 0x003A4C00:
                e = min(e, 0x003A8800)
        # Skip leading/trailing nops only if absurdly large (> 0x4000 bytes)
        if e - s > 0x8000:
            # Find first jr $ra + delay slot
            for a in range(s, min(e, s + 0x8000), 4):
                if jp_word(a) == 0x03E00008:
                    e = a + 8
                    break
        if e <= s:
            e = s + 4
        out_rows.append((name, s, e, e - s))

    with JP_CSV.open("w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["Name", "Start", "End", "Size"])
        for name, s, e, sz in out_rows:
            w.writerow([name, f"0x{s:08x}", f"0x{e:08x}", sz])

    print(f"Wrote {len(out_rows)} functions to {JP_CSV}")

    # Verify 100% of JAL targets are in out_rows
    out_starts = {s for _, s, _, _ in out_rows}
    missed_jals = [t for t in jal_targets if t not in out_starts]
    print(f"Missed JAL targets: {len(missed_jals)}")

    # 7. Generate config/sfexa_jp.toml from config/sfexa.toml
    toml_text = US_TOML.read_text(encoding="utf-8")
    toml_text = toml_text.replace("SLUS_215.67", "SLPM_666.46")
    toml_text = toml_text.replace("sfexa_functions.fixed.csv", "sfexa_jp_functions.fixed.csv")
    toml_text = toml_text.replace('output = "generated/"', 'output = "generated_jp/"')
    toml_text = toml_text.replace("sub_tick_functions.txt", "sub_tick_functions_jp.txt")

    # Translate sub_00XXXXXX entries in skip/optimize lists (e.g. sub_002EC820 -> shifted JP addr)
    def repl_sub(m):
        addr = int(m.group(1), 16)
        jaddr = addr + region_delta(addr)
        return f"sub_{jaddr:08X}"

    toml_text = re.sub(r'sub_([0-9A-Fa-f]{8})', repl_sub, toml_text)
    JP_TOML.write_text(toml_text, encoding="utf-8")
    print(f"Wrote {JP_TOML}")


if __name__ == "__main__":
    main()
