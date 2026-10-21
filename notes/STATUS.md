# Текущее состояние (точка возобновления)

Обновляй этот файл в конце каждой рабочей сессии. Начало новой сессии: прочитать
этот файл + хвост notes/log.md.

## Где мы (22.10.2026)
- Карта функций: Ghidra 12.1.4 + ghidra-emotionengine-reloaded (r5900), очищенная
  tools/fix_ghidra_map.py → 10 814 функций, 38 ошибок рекомпиляции (все в данных 0x43ED80).
- Пройдены блокеры: №1 0x10008C (карта), №2 sceCdLayerSearchFile 0x116C58 (стаб),
  №3 прыжок на 0x481650 (caseD_-метки в карте — исправлено в a731657, ждёт проверки запуском).
- Игра доходит до: SifInitRpc → поиск \MODULES.BIN → отправка IRX на IOP.

## Следующие шаги
1. Запустить сборку с исправленной картой (облако: tools/build_runner.sh; Windows: build.bat → run.bat).
2. Проверить, что 0x481650 больше нет; найти блокер №4 в run.log / ps2_log.txt.
3. Ожидаемые дальше: перезагрузка IOP с IOPRP310.IMG, загрузка IRX (dbcman, libsd, SNDF, CRI ADX),
   RPC 0x80004000 (вероятно SNDF — HLE нет), чтение DIRIMAGE.DAT.
4. 60 fps — план в notes/60fps.md (начинать после выхода в геймплей).

## Окружение
- Windows ПК владельца: C:\sfexa (PS2Recomp @ eb8688b, этот репо, disc\ — жёсткие ссылки на файлы диска).
  Скрипты: tools/windows/setup.bat, build.bat (git pull + инкрементальная сборка, VS 2026), run.bat.
  Логи: C:\sfexa\build*.log, C:\sfexa\run.log, C:\sfexa\disc\ps2_log.txt.
- Ghidra: Desktop\ghidra\ghidra_12.1.4_PUBLIC (+ расширение в Ghidra\Extensions), запуск
  Desktop\Shining Force EXA\ghidra_export\run_ghidra_r5900.bat → out_r5900\sfexa_functions.csv
  → копировать в config/ghidra/sfexa_functions.csv.
- Облако (если сессия жива): /root/PS2Recomp (сборка Linux, -msse4.2), /root/run (ELF + sparse-заглушки
  DIRIMAGE.DAT/sfbgm.afs), запуск через xvfb-run.
