# Содержимое диска SLUS-21567 (USA)

| Файл | Размер | Что это |
|---|---|---|
| SLUS_215.67 | 4 038 300 | Основной ELF EE. Stripped, одна секция `main` 0x100000–0x451080 (код+данные), heap с 0x4d9c80, entry 0x100008. SHA1 88cb9d8f5fec9a565fff6d38d10defb2b73904df |
| SYSTEM.CNF | 57 | BOOT2 = cdrom0:\SLUS_215.67;1, NTSC |
| IOPRP310.IMG | 278 353 | Замена ROM-модулей IOP (SDK 3.1.0): SYSMEM, LOADCORE, SIFCMD, CDVDMAN, CDVDFSV, FILEIO… |
| MODULES.BIN | 375 152 | Контейнер IRX (распаковка: tools/unpack_modules.py) |
| DIRIMAGE.DAT | 1 091 723 264 | Архив игровых данных (индекс в dirinfo.bin) |
| dirinfo.bin | 38 576 | Индекс DIRIMAGE.DAT |
| sfbgm.afs | 2 015 485 952 | CRI AFS — музыка/голоса (ADX) |
| 0FLIST.DIR | 38 | Список: sfbgm.afs, DIRIMAGE.DAT, dirinfo.bin |

## IRX в MODULES.BIN
| # | Модуль | Назначение | Что нужно в рантайме |
|---|---|---|---|
| 0 | sio2man | SIO2 | HLE пады/MC |
| 1 | sio2d | SIO2 драйвер (dbc) | HLE |
| 2 | Dbc_Manager (dbcman) | Менеджер падов (libdbc, не libpad!) | HLE ввода — проверить поддержку в ps2xIOP |
| 3 | ds1o_d | DualShock драйвер | HLE ввода |
| 4 | mcman | Memory Card | HLE сохранений |
| 5 | mcserv | Memory Card RPC | HLE сохранений |
| 6 | Sound_Device_Library (libsd) | SPU2 | Аудио |
| 7 | sdr_driver (sdrdrv) | RPC к libsd | Аудио |
| 9 | CRI_ADX_Driver | Стриминг ADX из sfbgm.afs | Отдельная задача: декодер ADX на хосте |
| 10 | SNDF_Driver | Собственный звуковой драйвер Neverland/Sega | Скорее всего RPC — разобрать протокол |

Запись #8 в таблице — служебная (type=3), не модуль.

## Выводы
- Ввод идёт через **libdbc/dbcman**, а не стандартный libpad — вероятный ранний блокер.
- Звук: SNDF + ADX. На первом этапе — заглушки, звук позже.
