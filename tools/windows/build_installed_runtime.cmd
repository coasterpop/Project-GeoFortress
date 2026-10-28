@echo off
rem GPT6: build installed sources only, preserving generated game code and saves.
call "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
set TASK_PYTHON=%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe
"%TASK_PYTHON%" C:\sfexa\Project-GeoFortress\tools\windows\test_gif_capture_window.py
if errorlevel 1 exit /b 1
"%TASK_PYTHON%" C:\sfexa\Project-GeoFortress\tools\windows\test_present_pixel_budget.py
if errorlevel 1 exit /b 1
if /i "%~1"=="test-only" exit /b 0
powershell -NoProfile -Command "if (Get-Process ps2EntryRunner -ErrorAction SilentlyContinue) { exit 1 }"
if errorlevel 1 exit /b 1
cmake --build C:\sfexa\PS2Recomp\out\build-clang --target ps2EntryRunner -j 12 > C:\sfexa\Project-GeoFortress\generated\build_installed_runtime_gpt6.log 2>&1
exit /b %errorlevel%
