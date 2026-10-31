@echo off
setlocal
set "PS2X_60FPS=1"
rem Fiber-based EE runtime (PS2X_EE_FIBERS, out\build-clang-fibers) with the run_current.bat settings, 60 fps mode on.
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "& '%~dp0check_blockers_local.ps1' -KeepCards -Unmuted -Runner 'C:/sfexa/PS2Recomp/out/build-clang-fibers/ps2xRuntime/ps2EntryRunner.exe' -Tag ('manual_'+(Get-Date -Format 'yyyyMMdd_HHmmss')+'_fibers')"
if errorlevel 1 pause
