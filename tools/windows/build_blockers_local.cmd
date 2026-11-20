@echo off
setlocal
title GeoFortress - VU1 build
rem Native EE threads are part of this build (notes\native_ee.md); PS2X_EE_FIBERS=0 at run time = old dispatcher.
set "BDIR=C:\sfexa\PS2Recomp\out\build-clang"
set "BLOG=C:\sfexa\build_blockers_runner.log"
findstr /l /c:"perfOverlay.draw(" "%BDIR%\..\..\ps2xRuntime\src\lib\ps2_runtime.cpp" >nul
if errorlevel 1 (
    echo [!] Performance overlay patch missing from PS2Recomp. Run build.bat to apply the project patch set.
    exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0backup_runner.ps1" -Exe "%BDIR%\ps2xRuntime\ps2EntryRunner.exe"
if errorlevel 1 exit /b 1
rem Retain newly dumped images locally; never commit the disc-derived corpus.
if exist C:\sfexa\Project-GeoFortress\generated\vu1_profile\vu1_*.bin powershell -NoProfile -Command "Copy-Item C:\sfexa\Project-GeoFortress\generated\vu1_profile\vu1_*.bin C:\sfexa\Project-GeoFortress\game\vu1 -Force -ErrorAction Stop"
if errorlevel 1 exit /b 1
rem Build gameplay captures by default. SFEXA_VU1_INCLUDE_CANDIDATES=1 also builds the saved candidate corpus.
set "VU1_CANDIDATES="
if "%SFEXA_VU1_INCLUDE_CANDIDATES%"=="1" set VU1_CANDIDATES="C:\sfexa\Project-GeoFortress\generated\vu1_overlay_candidates\vu1_*.bin"
"%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe" C:\sfexa\Project-GeoFortress\tools\windows\vu1_coverage_report.py
if errorlevel 1 exit /b 1
"%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe" C:\sfexa\Project-GeoFortress\tools\vu1recomp\vu1recomp.py C:\sfexa\Project-GeoFortress\generated "C:\sfexa\Project-GeoFortress\game\vu1\vu1_*.bin" %VU1_CANDIDATES%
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
robocopy C:\sfexa\Project-GeoFortress\generated C:\sfexa\PS2Recomp\ps2xRuntime\src\runner *.cpp /XF main.cpp host_draw_queue_test.cpp native_draw_receiver_test.cpp native_mesh_test.cpp native_rigid_gpu_test.cpp native_texture_legacy_oracle.cpp /NFL /NDL /NJH /NJS /NP >> C:\sfexa\build_blockers_sync.log
if errorlevel 8 exit /b 1
rem Remove stale VU1 registrations whose chunks no longer belong to the current corpus.
powershell -NoProfile -Command "$ErrorActionPreference='Stop'; Get-ChildItem -File -LiteralPath 'C:\sfexa\PS2Recomp\ps2xRuntime\src\runner' -Filter 'vu1_*.cpp' | Where-Object { $_.Name -cmatch '^vu1_[0-9a-f]{16}\.cpp$' -and -not (Test-Path -LiteralPath (Join-Path 'C:\sfexa\Project-GeoFortress\generated' $_.Name)) } | ForEach-Object { Remove-Item -LiteralPath $_.FullName }"
if errorlevel 1 exit /b 1
robocopy C:\sfexa\Project-GeoFortress\overrides C:\sfexa\PS2Recomp\ps2xRuntime\src\runner *.cpp *.h /NFL /NDL /NJH /NJS /NP >> C:\sfexa\build_blockers_sync.log
if errorlevel 8 exit /b 1
robocopy C:\sfexa\Project-GeoFortress\generated C:\sfexa\PS2Recomp\ps2xRuntime\include *.h /NFL /NDL /NJH /NJS /NP >> C:\sfexa\build_blockers_sync.log
if errorlevel 8 exit /b 1
rem Percentage bar in the console; the full Ninja output ends up in build_blockers_runner.log.
del /q "%BLOG%" "%BLOG%.ninja" "%BLOG%.stderr" 2>nul
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0ninja_progress.ps1" -BuildDir "%BDIR%" -Log "%BLOG%" -Jobs 16
if errorlevel 1 exit /b 1
rem The VU watcher launches after releasing its queue lock.
if /i "%~1"=="--no-run" exit /b 0
set "SFEXA_LAUNCHER_RUNNER=%BDIR%\ps2xRuntime\ps2EntryRunner.exe"
call "%~dp0run_current.bat"
exit /b %errorlevel%
