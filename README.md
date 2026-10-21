# Project GeoFortress

Статическая рекомпиляция **Shining Force EXA** (PS2, Neverland / Sega, 2007) в нативный PC-код
на базе [PS2Recomp](https://github.com/ran-j/PS2Recomp).

> Статус: **exploring**. Игра ещё не запускается, сейчас идёт разметка ELF и первые сборки.

## Что нужно

- Своя копия игры: **Shining Force EXA, USA, SLUS-21567**. Адреса в конфиге валидны только для этой сборки
  (SHA1 `SLUS_215.67`: `88cb9d8f5fec9a565fff6d38d10defb2b73904df`).
- [PS2Recomp](https://github.com/ran-j/PS2Recomp), склонированный рядом с этим репозиторием (`../PS2Recomp`).
- CMake 3.20+, компилятор C++20 (MSVC на Windows или GCC/Clang с `-msse4.2`).
- Ghidra 12.x + JDK 21 для точной разметки функций (необязательно, но сильно улучшает результат).

**В репозитории нет и не будет файлов игры.** Папка `game/` в `.gitignore`.

## Подготовка

1. Откройте образ диска в 7-Zip и скопируйте в `game/`:
   `SLUS_215.67`, `SYSTEM.CNF`, `MODULES.BIN`, `IOPRP310.IMG`.
2. Распакуйте IRX-модули:
   ```
   python tools/unpack_modules.py game/modules.bin game/irx
   ```

## Быстрый старт на Windows

1. Установите Git, CMake (с «Add to PATH»), Python 3 (с «Add to PATH») и Visual Studio 2022 или 2026 (для 2026 нужен CMake 4.2+)
   с нагрузкой «Desktop development with C++».
2. Положите файлы с диска (как минимум `SLUS_215.67`, `SYSTEM.CNF`, `DIRIMAGE.DAT`, `dirinfo.bin`,
   `sfbgm.afs`, `ioprp310.img`, `modules.bin`) в `Рабочий стол\Shining Force EXA`.
3. `tools\windows\setup.bat` — создаёт `C:\sfexa` (PS2Recomp на зафиксированном коммите, этот репозиторий,
   папка `disc` с жёсткими ссылками на файлы игры — без копирования 3 ГБ и без кириллицы в путях сборки).
4. `tools\windows\build.bat` — рекомпиляция и сборка (первый раз 30–60 минут, дальше инкрементально).
5. `tools\windows\run.bat` — запуск; логи в `C:\sfexa\run.log` и `C:\sfexa\disc\ps2_log.txt`.

## Сборка (Linux / вручную)

```
# 1. Собрать PS2Recomp (один раз)
cd ../PS2Recomp
cmake -S . -B out/build -DCMAKE_BUILD_TYPE=Release   # на Linux добавить -DCMAKE_CXX_FLAGS=-msse4.2
cmake --build out/build --config Release

# 2. Рекомпилировать игру и собрать раннер
cd ../Project-GeoFortress
tools/build_runner.sh ../PS2Recomp Release
```

## Ghidra (Windows)

`tools/ghidra/run_ghidra.bat` запускает headless-анализ `SLUS_215.67` и экспорт карты функций
патченной версией `ExportPS2Functions.java` (пути передаются аргументами вместо диалогов).
Результат (`sfexa_functions.csv`) указывается в `config/sfexa.toml` → `ghidra_output`.

## Структура

| Путь | Что |
|---|---|
| `config/sfexa.toml` | Конфиг ps2_recomp: стабы, патчи, jump-таблицы |
| `overrides/` | Game overrides для ps2xRuntime |
| `tools/` | Скрипты: распаковка MODULES.BIN, сборка раннера, Ghidra |
| `notes/` | Журнал работ, разбор диска, найденные функции |

## Заметки

Подробности: [notes/disc.md](notes/disc.md) (структура диска и IRX-модули), [notes/log.md](notes/log.md) (журнал).

Лицензия кода проекта следует PS2Recomp (GPL-3.0).
