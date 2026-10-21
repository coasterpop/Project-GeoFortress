#!/usr/bin/env python3
"""Чистит карту функций из ExportPS2Functions.java перед подачей в ps2_recomp.

Проблемы сырого экспорта на SLUS_215.67:
  * Функции с разорванным телом (Ghidra склеивает общие хвосты): End = самый дальний
    кусок, а ps2_recomp считает [Start, End) непрерывным и тащит в C++ мегабайты данных.
  * Метки entry_* без следующей функции растягиваются на сотни КБ данных.

Правила:
  1. End := min(End, Start + Size, начало следующей записи).
  2. entry_* длиннее --max-label байт после обрезки выбрасываются (это данные или
     код, который Ghidra не смогла декодировать без R5900-расширения).

Использование: fix_ghidra_map.py in.csv out.csv [--max-label 4096]
"""
import argparse
import csv

ap = argparse.ArgumentParser()
ap.add_argument("src")
ap.add_argument("dst")
ap.add_argument("--max-label", type=int, default=4096)
a = ap.parse_args()

rows = list(csv.DictReader(open(a.src, newline="")))
for r in rows:
    r["_s"] = int(r["Start"], 16)
    r["_e"] = int(r["End"], 16)
    r["_n"] = int(r["Size"])
rows.sort(key=lambda r: (r["_s"], 0 if r["Name"].startswith(("FUN_", "thunk")) else 1))

# убираем дубликаты по стартовому адресу (оставляем FUN_ раньше entry_)
uniq, seen = [], set()
for r in rows:
    if r["_s"] in seen:
        continue
    seen.add(r["_s"])
    uniq.append(r)

out, clamped, dropped = [], 0, 0
for i, r in enumerate(uniq):
    nxt = uniq[i + 1]["_s"] if i + 1 < len(uniq) else r["_e"]
    end = min(r["_e"], nxt)
    if r["Name"].startswith(("FUN_", "thunk")):
        end = min(end, r["_s"] + max(r["_n"], 4))
    if end != r["_e"]:
        clamped += 1
    if r["Name"].startswith("entry_") and end - r["_s"] > a.max_label:
        dropped += 1
        continue
    if end <= r["_s"]:
        dropped += 1
        continue
    out.append((r["Name"], r["_s"], end))

with open(a.dst, "w", newline="") as f:
    w = csv.writer(f)
    w.writerow(["Name", "Start", "End", "Size"])
    for name, s, e in out:
        w.writerow([name, f"0x{s:08X}", f"0x{e:08X}", e - s])

print(f"in={len(rows)} unique={len(uniq)} out={len(out)} clamped={clamped} dropped={dropped}")
