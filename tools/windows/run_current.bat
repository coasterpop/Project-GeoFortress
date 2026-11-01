@echo off
setlocal
rem Same current build/settings/cards as the accepted local diagnostic launcher, native 60 fps.
rem Set PS2X_60FPS=0 before this file for the original 30 fps.
if not defined PS2X_60FPS set PS2X_60FPS=1
if not defined PS2X_PRESENT_PACING set PS2X_PRESENT_PACING=vsync
if not defined PS2X_EE_CYCLE_SCALE set PS2X_EE_CYCLE_SCALE=0
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "& '%~dp0check_blockers_local.ps1' -KeepCards -Tag ('manual_'+(Get-Date -Format 'yyyyMMdd_HHmmss')+'')"
if errorlevel 1 pause
