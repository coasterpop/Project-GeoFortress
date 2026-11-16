@echo off
setlocal
rem Same current build/settings/cards as the accepted local diagnostic launcher, native 60 fps.
rem Set PS2X_60FPS=0 before this file for the original 30 fps.
rem Native hardware GS renderer by default (set PS2X_GS_BACKEND=parallel before this file for paraLLEl-GS).
if not defined PS2X_GS_BACKEND set PS2X_GS_BACKEND=native
rem Hardware ROP (fixed-function depth/blend, DATE on the stencil) is on by default; PS2X_GSN_HWROP=0 = shader ROP.
if not defined PS2X_60FPS set PS2X_60FPS=1
if not defined PS2X_EE_CYCLE_SCALE set PS2X_EE_CYCLE_SCALE=0
rem Keep the synchronous GS statistics report out of normal gameplay. Profiling uses it for GPU timings.
if not defined PS2X_GSN_STATS if not defined PS2X_GSN_GPUTIME set PS2X_GSN_STATS=0
if defined SFEXA_LAUNCHER_RUNNER (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "$original43 = $env:PS2X_ASPECT -eq '4:3'; & '%~dp0check_blockers_local.ps1' -KeepCards -Original43:$original43 -Runner $env:SFEXA_LAUNCHER_RUNNER -Tag ('manual_'+(Get-Date -Format 'yyyyMMdd_HHmmss')+'')"
) else (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "& '%~dp0check_blockers_local.ps1' -KeepCards -Tag ('manual_'+(Get-Date -Format 'yyyyMMdd_HHmmss')+'')"
)
if errorlevel 1 pause
