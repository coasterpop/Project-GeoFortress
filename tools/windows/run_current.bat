@echo off
setlocal
rem Same current build/settings/cards as the accepted local diagnostic launcher.
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "& '%~dp0check_blockers_local.ps1' -KeepCards -Tag ('manual_'+(Get-Date -Format 'yyyyMMdd_HHmmss')+'')"
if errorlevel 1 pause
