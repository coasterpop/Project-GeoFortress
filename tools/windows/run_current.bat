@echo off
setlocal
rem GPT6: same current build/settings/cards as the accepted local diagnostic launcher.
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "& '%~dp0check_blockers_local.ps1' -KeepCards -Unmuted -Tag ('manual_'+(Get-Date -Format 'yyyyMMdd_HHmmss')+'_gpt6')"
if errorlevel 1 pause
