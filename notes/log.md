# Журнал

## 2026-10-21
- Проект заведён. PS2Recomp собран под Linux. Ghidra недоступна в облачной среде — первый проход через ps2_analyzer.

### Первый проход анализатора и рекомпилятора
- ps2_analyzer (эвристика + встроенная база SCE SDK): 8215 функций, 187 SDK-функций привязаны к стабам рантайма,
  326 SDK-функций без обработчиков (`untracked_stubs`), 40 патчей, 8 jump-таблиц. Конфиг: config/sfexa.toml.
- Цепочка старта: `_start` 0x100008 → `_InitSys` (0x1001e8) → sub_001026A0 → sub_001A3F10 (вероятно main).
- ps2_recomp: 8233 файла C++, ~230 МБ, 43 872 `[error] unhandled-instruction`.
- Почти все ошибки — **данные, принятые за код** (секция `main` смешивает код и данные):
  - sub_003A7FA0 (32 118 ошибок), sub_00357E40 (7 939): начинаются с нормального пролога, но границы «перелезают» в данные.
  - 0x3A5010–0x3A7FA0: таблицы/вероятно VU-микрокод.
  - 0x43B700 и дальше: float-константы и строки ("DiskReady ended", "DVD-ROM", "Size=%d[sector]") — это уже секция данных.
- Вывод: нужна Ghidra-разметка (ExportPS2Functions.java), чтобы получить точные границы функций. Эвристика годится только для первого запуска.
- Сборка рантайма под GCC требует `-msse4.2` (иначе ошибка `_mm_extract_epi64` в ps2_memory.cpp).

### Карта функций из Ghidra 12.1.4 (headless, JDK 25, без R5900-расширения)
- Экспорт: 9393 функции + 5597 меток entry_* = 14 990 записей (config/ghidra/sfexa_functions.csv).
- Сырая карта сделала хуже: 207 860 ошибок, 2,6 ГБ C++. Причина — 969 функций с разорванным
  телом: End указывает на самый дальний кусок (FUN_001a85a0: размер 500 байт, End = 0x4A88D4),
  а ps2_recomp считает [Start, End) непрерывным.
- tools/fix_ghidra_map.py: End := min(End, Start+Size, следующая запись); entry_* > 4096 байт выкидываются.
  Результат (sfexa_functions.fixed.csv): 14 970 записей, **349 ошибок** (было 43 872 с эвристикой), 82 МБ C++.
  Порог 2048 даёт 211 ошибок, но выкидывает больше меток — возможно, реального кода.
- Ghidra на Windows: путь с кириллицей (C:\Users\Алексей) ломает log4j-конфиг → INFO-логи не пишутся,
  но анализ и экспорт работают.
- TODO: поставить ghidra-emotionengine-reloaded (R5900: MMI, LQ/SQ, VU0 macro), сейчас Ghidra
  разбирает код как обычный MIPS и обрывает поток на инструкциях R5900 ("Pcode error ... Program does
  not contain referenced instruction").

### Первый запуск ps2EntryRunner (карта Ghidra/MIPS, очищенная)
- Сборка раннера: OK (Linux, GCC 13, -msse4.2), бинарник ~32 МБ.
- Запуск (xvfb, без звука): ELF загружен, сегмент 0x100000–0x4d9c80, старт с 0x100008.
- **Блокер №1:** `[guest-branch:missing-target] kind=DirectJump source=0x10008c target=0x10008c`.
  Ghidra (plain MIPS) оборвала `entry` на 0x10008C, следующая запись только 0x100218 — участок
  0x10008C–0x100218 не размечен (там вызовы _InitSys 0x1001e8 и main). Ожидаем исправления от
  анализа с ghidra-emotionengine-reloaded (r5900:LE:32:default).

### Ghidra + ghidra-emotionengine-reloaded 12.1.4 (r5900:LE:32:default)
- Экспорт: 10 814 функций + 36 766 меток, 53 обёртки syscall ядра опознаны по паттернам.
- `entry` теперь 0x100008–0x100218 целиком — блокер 0x10008C закрыт на уровне карты.
- tools/fix_ghidra_map.py переписан: функции режутся только по следующей функции; метки внутри
  функций выбрасываются (ps2_recomp сам делает entry_-обёртки; с метками было 325 МБ дублей).
- Итог: 12 296 функций, 15 305 файлов, 164 МБ C++, **38 ошибок** (все в entry_0043ed80 — данные).
- 0x1026A0 = FlushCache (а не «шаг к main», как думали по эвристике).
- Обёртки syscall в stubs не добавлены: patch_syscalls=false, SYSCALL обрабатывается рантаймом.

### Запуск №2 (карта R5900)
- 0x10008C пройден. Дошли: _InitSys, CreateSema, AddIntcHandler, OSD config, [SetupHeap], [SifInitRpc].
- **Блокер №2:** вечный цикл в FUN_00116c58: sceSifBindRpc(client, 0x80000597) → server==0 → delay → retry.
  - SDK DB анализатора: 0x116C58 = **sceCdLayerSearchFile** (в untracked_stubs — без обработчика).
  - SID-ы libcdvd (PS2SDK): 0x592 init, 0x593 scmd, 0x595 ncmd, **0x597 searchfile**, 0x59A diskready, 0x59C poweroff.
  - Фикс: `sceCdSearchFile@0x00116C58` (аргументы совпадают, слой DVD в a2 игнорируется).
- Карта RPC-клиентов игры (функция → SID):
  0x107430 fileio 0x80000001 · 0x10a858 iopheap 0x80000003 · 0x10ada8 loadfile 0x80000006 ·
  0x1112c0/0x1117b8/0x1138e8 → **0x80004000** (вероятно SNDF) · 0x1182d0 libsd 0x80000701 ·
  0x1187b0 mcserv 0x80000400 · 0x11ab80–0x11bd4c dbcman 0x80001300–0x8000131d.
- CD root рантайма = папка ELF. В облаке DIRIMAGE.DAT (1 ГБ) и sfbgm.afs (2 ГБ) не переносятся
  (лимит 400 МБ на файл) — для отладки поставлены sparse-заглушки нужного размера (нули).
  Полноценный запуск с данными — только на ПК владельца.
- tools/build_runner.sh: rsync --checksum вместо cp → пересобираются только изменённые unity-блоки.

### Запуск №3
- Блокер №2 пройден: `[sceCdSearchFile:ok] \MODULES.BIN;1`, модули IRX отправлены на IOP по SIF DMA.
- Цепочка старта: entry → FlushCache → 0x1a3f10 → 0x1a21d0 → 0x1a1af0 (SifInitRpc, sceCdInit,
  цикл sceSifRebootIop("cdrom0:\IOPRP310.IMG"), sceSifSyncIop, iopheap, fileio, sceCdInit) → 0x1a1b90 (загрузка IRX).
- 0x1a2480 возвращает 0x481650 — глобальная структура игры в BSS (нули внутри LOAD-сегмента).
- **Блокер №3:** scheduler прыгает на 0x481650 (pc=ra=s0). Причина — **ошибка в fix_ghidra_map.py**:
  метки Ghidra `caseD_*` / `default*` (ветки switch) считались функциями и резали FUN_001a3fb0
  на куски; при возобновлении потока выполнялась цепочка caseD_4→…→caseD_0 и портила ra.
- Фикс: caseD_, switchD_, default, LAB_ — метки. Функций теперь ровно 10 814 (= Ghidra function_count).
- build.bat / build_runner.sh теперь делают git pull перед сборкой.

### Блокер №3 — настоящая причина (запуск на Windows с исправленными caseD_)
- Прыжок на 0x481650 остался. Разбор стека: FUN_001a1b90 (загрузчик IRX) вернулась без
  `addiu sp, 0xb0` → эпилог 0x1a1af0 прочитал ra из слота, где 0x1a1b90 сохранила s0 (=0x481650).
- Причина — fix_ghidra_map.py резал функции по Start+Size: Size из Ghidra не включает delay slot
  после `jr $ra` (End=0x1A1DBC, Start+Size=0x1A1DB8). Пострадали 741 функция (последняя
  инструкция) + 296 (до 64 байт).
- Фикс: End из Ghidra (с обрезкой по следующей функции); Start+Size+4 — только для 33 функций
  с разорванным телом (End-Start > Size+64).
- Экран: сиреневая заливка = рантайм не получил ни одного кадра (gif=0, gsw=0) — игра падает до рендера.

### Запуск №4 (Windows, исправлен delay slot)
- **Блокер №3 пройден.** Первые пакеты GIF/GS (PRMODECONT, FRAME, SCISSOR…), sceGsSyncVCallback=0x1a1de0
  вызывается каждый кадр. dma=1 gif=1 vif=3. Экран пока сиреневый (кадров ещё нет).
- **Блокер №4:** FUN_0018cf30 крутит sceSifBindRpc на SID 0x534E4446 ("SNDF"), затем 0x53465356 ("SFSV") —
  RPC-серверы звукового драйвера SNDF_Driver.irx. Сервера нет, потому что **ни один IRX не загрузился**:
  - FUN_001a1b90 кладёт IRX из MODULES.BIN в IOP RAM (sceSifSetDma → dst 0x120000…) и вызывает
    _sceSifLoadModuleBuffer@0x10AF70 с IOP-адресом (как в SDK);
  - HLE рантайма sceSifLoadModuleBuffer читает ELF из **EE**-памяти по этому адресу (там код игры) →
    тихий отказ (-1), лога нет.
- Фикс: overrides/sfexa_overrides.cpp — 0x10AF70: если в IOP RAM лежит ELF, копируем образ во временную
  область EE (0x1E00000), вызываем штатный загрузчик, восстанавливаем память; *modRes = 0.
  Лог: `[sfexa:LoadModuleBuffer] iop=0x... (IOP RAM) id=N`.
- Кандидат на апстрим-фикс в PS2Recomp (sceSifLoadModuleBuffer должен читать IOP RAM).
- Заметка: рекомпилятор сам снимает ведущий '_' в именах стабов (_sceSifLoadModuleBuffer → sceSifLoadModuleBuffer).
