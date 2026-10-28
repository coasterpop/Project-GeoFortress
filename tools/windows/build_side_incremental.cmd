@echo off
rem GPT6: installed side-GS sources only; no pull, regeneration or reference cards.
call "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
powershell -NoProfile -Command "if (Get-Process ps2EntryRunner -ErrorAction SilentlyContinue) { exit 1 }"
if errorlevel 1 exit /b 1
copy /Y C:\sfexa\Project-GeoFortress\overrides\sfexa_side_camera.cpp C:\sfexa\PS2Recomp\ps2xRuntime\src\runner\sfexa_side_camera.cpp >nul
if errorlevel 1 exit /b 1
copy /Y C:\sfexa\Project-GeoFortress\overrides\sfexa_side_camera_policy.h C:\sfexa\PS2Recomp\ps2xRuntime\src\runner\sfexa_side_camera_policy.h >nul
if errorlevel 1 exit /b 1
copy /Y C:\sfexa\Project-GeoFortress\overrides\sfexa_side_warning.cpp C:\sfexa\PS2Recomp\ps2xRuntime\src\runner\sfexa_side_warning.cpp >nul
if errorlevel 1 exit /b 1
copy /Y C:\sfexa\Project-GeoFortress\overrides\sfexa_side_warning_policy.h C:\sfexa\PS2Recomp\ps2xRuntime\src\runner\sfexa_side_warning_policy.h >nul
if errorlevel 1 exit /b 1
copy /Y C:\sfexa\Project-GeoFortress\overrides\sfexa_progressive.cpp C:\sfexa\PS2Recomp\ps2xRuntime\src\runner\sfexa_progressive.cpp >nul
if errorlevel 1 exit /b 1
copy /Y C:\sfexa\Project-GeoFortress\tools\windows\sfexa_pcsx2_scanout.h C:\sfexa\PS2Recomp\ps2xRuntime\src\lib\gs\sfexa_pcsx2_scanout.h >nul
if errorlevel 1 exit /b 1
cmake -S C:\sfexa\PS2Recomp -B C:\sfexa\PS2Recomp\out\build-clang > C:\sfexa\Project-GeoFortress\generated\configure_side_gpt6.log 2>&1
if errorlevel 1 exit /b 1
cmake --build C:\sfexa\PS2Recomp\out\build-clang --target ps2EntryRunner -j 12 > C:\sfexa\Project-GeoFortress\generated\build_side_gpt6.log 2>&1
exit /b %errorlevel%
