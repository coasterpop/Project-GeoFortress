@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0backup_runner.ps1"
if errorlevel 1 exit /b 1
rem GPT6: retain newly dumped images locally; never commit the disc-derived corpus.
if exist C:\sfexa\Project-GeoFortress\generated\vu1_profile\*.bin powershell -NoProfile -Command "Copy-Item C:\sfexa\Project-GeoFortress\generated\vu1_profile\*.bin C:\sfexa\Project-GeoFortress\game\vu1 -Force -ErrorAction Stop"
if errorlevel 1 exit /b 1
rem GPT6: regenerate every locally captured image before the incremental source sync.
"%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe" C:\sfexa\Project-GeoFortress\tools\windows\expand_vu_overlays.py
if errorlevel 1 exit /b 1
"%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe" C:\sfexa\Project-GeoFortress\tools\vu1recomp\vu1recomp.py C:\sfexa\Project-GeoFortress\generated "C:\sfexa\Project-GeoFortress\game\vu1\*.bin" "C:\sfexa\Project-GeoFortress\generated\vu1_overlay_candidates\*.bin"
if errorlevel 1 exit /b 1
"%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe" C:\sfexa\Project-GeoFortress\tools\windows\install_current_gs.py
if errorlevel 1 exit /b 1
"%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe" C:\sfexa\Project-GeoFortress\tools\windows\install_vu1_patch.py
if errorlevel 1 exit /b 1
set VSCMD_SKIP_SENDTELEMETRY=1
rem vcvars64 calls vswhere by name; without the Installer folder on PATH it prints "vswhere.exe is not recognized".
set "PATH=%PATH%;C:\Program Files (x86)\Microsoft Visual Studio\Installer"
call "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
robocopy C:\sfexa\Project-GeoFortress\generated C:\sfexa\PS2Recomp\ps2xRuntime\src\runner *.cpp /XF main.cpp /NFL /NDL /NJH /NJS /NP > C:\sfexa\build_blockers_sync.log
if errorlevel 8 exit /b 1
robocopy C:\sfexa\Project-GeoFortress\overrides C:\sfexa\PS2Recomp\ps2xRuntime\src\runner *.cpp *.h /NFL /NDL /NJH /NJS /NP >> C:\sfexa\build_blockers_sync.log
if errorlevel 8 exit /b 1
robocopy C:\sfexa\Project-GeoFortress\generated C:\sfexa\PS2Recomp\ps2xRuntime\include *.h /NFL /NDL /NJH /NJS /NP >> C:\sfexa\build_blockers_sync.log
if errorlevel 8 exit /b 1
rem Percentage bar in the console; the full Ninja output ends up in build_blockers_runner.log.
del /q C:\sfexa\build_blockers_runner.log C:\sfexa\build_blockers_runner.log.ninja C:\sfexa\build_blockers_runner.log.stderr 2>nul
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0ninja_progress.ps1" -BuildDir C:\sfexa\PS2Recomp\out\build-clang -Log C:\sfexa\build_blockers_runner.log -Jobs 16
exit /b %errorlevel%
