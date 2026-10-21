#!/usr/bin/env python3
"""Чистит карту функций из ExportPS2Functions.java перед подачей в ps2_recomp.

Проблемы сырого экспорта на SLUS_215.67:
  * Функции с разорванным телом (Ghidra склеивает общие хвосты): End = самый дальний
    кусок, а ps2_recomp считает [Start, End) непрерывным и тащит в C++ мегабайты данных.
  * Метки entry_* (точки входа внутри функций и висячий код) могут тянуться в данные.

Правила:
  1. Функции (FUN_*, thunk_*, entry, именованные): End := min(End, начало следующей
     ФУНКЦИИ). Только для разорванных тел (End-Start > Size+64) берётся Start+Size+4.
     НЕ резать по Size у обычных функций: Size не учитывает delay slot после jr $ra.
  2. Метка внутри функции выбрасывается: ps2_recomp сам находит внутренние точки
     входа и делает entry_-обёртки (с --keep-inner-labels: End := конец функции).
  3. Метка вне функций длиннее --max-label байт выбрасывается (данные или код,
     который Ghidra не смогла декодировать).

Использование: fix_ghidra_map.py in.csv out.csv [--max-label 4096] [--manual config/ghidra/manual_functions.csv]

Ручные записи не обрезаются и заменяют запись Ghidra с тем же адресом начала.
"""
import argparse
import bisect
import csv

ap = argparse.ArgumentParser()
ap.add_argument("src")
ap.add_argument("dst")
ap.add_argument("--max-label", type=int, default=4096)
ap.add_argument("--manual", default=None,
                help="CSV ручных правок (Name,Start,End[,Size]); перекрывает записи Ghidra с тем же Start")
ap.add_argument("--keep-inner-labels", action="store_true",
                help="оставлять метки внутри функций (раздувает вывод: каждая метка = копия хвоста)")
a = ap.parse_args()


# Метки Ghidra (не начала функций): точки входа entry_*, LAB_*, ветки switch
# (caseD_*, default*, switchD_*). Если считать caseD_* функциями, они режут
# функцию со switch на куски, и поток управления ломается (см. 0x1a3fb0).
LABEL_PREFIXES = ("entry_", "LAB_", "caseD_", "switchD_", "default")


def is_label(name):
    return name.startswith(LABEL_PREFIXES)


DISCONTIG_SLACK = 64  # End-Start больше Size на столько байт — считаем тело разорванным

rows = list(csv.DictReader(open(a.src, newline="")))
manual = []
if a.manual:
    manual = [m for m in csv.DictReader(open(a.manual, newline="")) if m.get("Name")]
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

# 1. функции
fstarts = [f["_s"] for f in funcs]
clamped = 0
for i, f in enumerate(funcs):
    nxt = funcs[i + 1]["_s"] if i + 1 < len(funcs) else f["_e"]
    span = f["_e"] - f["_s"]
    if f.get("_manual"):
        end = f["_e"]
    elif span - f["_n"] <= DISCONTIG_SLACK:
        # Обычная функция: End из Ghidra точнее Size (Size часто не учитывает
        # delay slot после jr $ra — обрезка по Size теряла `addiu sp, N` в эпилоге
        # и ломала стек, см. FUN_001a1b90).
        end = min(f["_e"], nxt)
    else:
        # Разорванное тело: основной кусок ~Size байт (+delay slot).
        end = min(f["_e"], f["_s"] + max(f["_n"], 4) + 4, nxt)
    if end != f["_e"]:
        clamped += 1
    f["_end"] = end

# 2-3. метки
kept_labels, dropped = [], 0
for l in labels:
    i = bisect.bisect_right(fstarts, l["_s"]) - 1
    if i >= 0 and funcs[i]["_s"] <= l["_s"] < funcs[i]["_end"]:
        if not a.keep_inner_labels:
            dropped += 1
            continue
        l["_end"] = min(l["_e"], funcs[i]["_end"])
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

out = sorted(funcs + kept_labels, key=lambda r: (r["_s"], is_label(r["Name"])))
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
      f"clamped_funcs={clamped} dropped_labels={dropped}")
