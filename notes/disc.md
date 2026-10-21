# Disc contents, SLUS-21567 (USA)

| File | Size | What it is |
|---|---|---|
| SLUS_215.67 | 4,038,300 | Main EE ELF. Stripped; one `main` section 0x100000–0x451080 (code + data), LOAD segment up to 0x4d9c80 (zero-filled BSS at the end), heap from 0x4d9c80, entry 0x100008. SHA1 88cb9d8f5fec9a565fff6d38d10defb2b73904df |
| SYSTEM.CNF | 57 | BOOT2 = cdrom0:\SLUS_215.67;1, NTSC |
| IOPRP310.IMG | 278,353 | IOP ROM module replacement (SDK 3.1.0): SYSMEM, LOADCORE, SIFCMD, CDVDMAN, CDVDFSV, FILEIO… |
| MODULES.BIN | 375,152 | IRX container (unpack with tools/unpack_modules.py) |
| DIRIMAGE.DAT | 1,091,723,264 | Game data archive (index in dirinfo.bin) |
| dirinfo.bin | 38,576 | DIRIMAGE.DAT index |
| sfbgm.afs | 2,015,485,952 | CRI AFS — music / voices (ADX) |
| 0FLIST.DIR | 38 | List: sfbgm.afs, DIRIMAGE.DAT, dirinfo.bin |

## IRX modules in MODULES.BIN
| # | Module | Purpose | Runtime needs |
|---|---|---|---|
| 0 | sio2man | SIO2 | HLE pads / memory card |
| 1 | sio2d | SIO2 driver (dbc) | HLE |
| 2 | Dbc_Manager (dbcman) | Pad manager (libdbc, not libpad!) | Input HLE — ps2xIOP has a DBCMAN service |
| 3 | ds1o_d | DualShock driver | Input HLE |
| 4 | mcman | Memory card | Save HLE |
| 5 | mcserv | Memory card RPC | Save HLE |
| 6 | Sound_Device_Library (libsd) | SPU2 | Audio |
| 7 | sdr_driver (sdrdrv) | RPC to libsd | Audio |
| 9 | CRI_ADX_Driver | ADX streaming from sfbgm.afs | Separate task: host-side ADX decoder |
| 10 | SNDF_Driver | Neverland/Sega custom sound driver; RPC servers "SNDF" (0x534E4446) and "SFSV" (0x53465356) | Must run on the emulated IOP or get an HLE |

Entry #8 in the table is a service record (type=3), not a module.

## Conclusions
- Input goes through **libdbc/dbcman**, not the standard libpad.
- Audio: SNDF + ADX. The game blocks on the SNDF RPC servers during boot, so the SNDF driver
  has to work (emulated or HLE) before the game can progress.
