@echo off
title GeoFortress - VU1 build
rem Native EE threads are part of this build (notes\native_ee.md); PS2X_EE_FIBERS=0 at run time = old dispatcher.
set "BDIR=C:\sfexa\PS2Recomp\out\build-clang"
set "BLOG=C:\sfexa\build_blockers_runner.log"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0backup_runner.ps1" -Exe "%BDIR%\ps2xRuntime\ps2EntryRunner.exe"
if errorlevel 1 exit /b 1
rem Retain newly dumped images locally; never commit the disc-derived corpus.
if exist C:\sfexa\Project-GeoFortress\generated\vu1_profile\*.bin powershell -NoProfile -Command "Copy-Item C:\sfexa\Project-GeoFortress\generated\vu1_profile\*.bin C:\sfexa\Project-GeoFortress\game\vu1 -Force -ErrorAction Stop"
if errorlevel 1 exit /b 1
rem Regenerate every locally captured image before the incremental source sync.
"%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe" C:\sfexa\Project-GeoFortress\tools\windows\expand_vu_overlays.py
if errorlevel 1 exit /b 1
"%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe" C:\sfexa\Project-GeoFortress\tools\vu1recomp\vu1recomp.py C:\sfexa\Project-GeoFortress\generated "C:\sfexa\Project-GeoFortress\game\vu1\*.bin" "C:\sfexa\Project-GeoFortress\generated\vu1_overlay_candidates\*.bin"
if errorlevel 1 exit /b 1
"%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe" C:\sfexa\Project-GeoFortress\tools\windows\install_current_gs.py "%BDIR%"
if errorlevel 1 exit /b 1
set VSCMD_SKIP_SENDTELEMETRY=1
rem vcvars64 calls vswhere by name; without the Installer folder on PATH it prints "vswhere.exe is not recognized".
set "PATH=%PATH%;C:\Program Files (x86)\Microsoft Visual Studio\Installer"
call "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
rem Disc IRX modules (sound, pad, memory card) recompiled to C++ (tools\iop_recomp); used unless PS2X_IOP_NATIVE=0.
"%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe" C:\sfexa\Project-GeoFortress\tools\iop_recomp\iop_recomp.py C:\sfexa\Project-GeoFortress\generated\iop C:\sfexa\Project-GeoFortress\game\irx\10_SNDF_Driver.irx:sndf C:\sfexa\Project-GeoFortress\game\irx\09_CRI_ADX_Driver.irx:cri C:\sfexa\Project-GeoFortress\game\irx\07_sdr_driver.irx:sdrdrv C:\sfexa\Project-GeoFortress\game\irx\06_Sound_Device_Library.irx:libsd C:\sfexa\Project-GeoFortress\game\irx\00_sio2man.irx:sio2man C:\sfexa\Project-GeoFortress\game\irx\01_sio2d.irx:sio2d C:\sfexa\Project-GeoFortress\game\irx\02_Dbc_Manager.irx:dbcman C:\sfexa\Project-GeoFortress\game\irx\03_ds1o_d.irx:ds1o C:\sfexa\Project-GeoFortress\game\irx\04_mcman.irx:mcman C:\sfexa\Project-GeoFortress\game\irx\05_mcserv.irx:mcserv >C:\sfexa\build_iop_recomp.log
if errorlevel 1 exit /b 1
robocopy C:\sfexa\Project-GeoFortress\generated\iop C:\sfexa\PS2Recomp\ps2xIOP\src\native\generated *.cpp /PURGE /NFL /NDL /NJH /NJS /NP > C:\sfexa\build_blockers_sync.log
if errorlevel 8 exit /b 1
robocopy C:\sfexa\Project-GeoFortress\generated C:\sfexa\PS2Recomp\ps2xRuntime\src\runner *.cpp /XF main.cpp /NFL /NDL /NJH /NJS /NP >> C:\sfexa\build_blockers_sync.log
if errorlevel 8 exit /b 1
robocopy C:\sfexa\Project-GeoFortress\overrides C:\sfexa\PS2Recomp\ps2xRuntime\src\runner *.cpp *.h /NFL /NDL /NJH /NJS /NP >> C:\sfexa\build_blockers_sync.log
if errorlevel 8 exit /b 1
robocopy C:\sfexa\Project-GeoFortress\generated C:\sfexa\PS2Recomp\ps2xRuntime\include *.h /NFL /NDL /NJH /NJS /NP >> C:\sfexa\build_blockers_sync.log
if errorlevel 8 exit /b 1
rem Percentage bar in the console; the full Ninja output ends up in build_blockers_runner.log.
del /q "%BLOG%" "%BLOG%.ninja" "%BLOG%.stderr" 2>nul
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0ninja_progress.ps1" -BuildDir "%BDIR%" -Log "%BLOG%" -Jobs 16
exit /b %errorlevel%
