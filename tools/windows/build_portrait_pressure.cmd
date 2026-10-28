@echo off
rem GPT6: native-only resource-pressure build; preserve gameplay and memory cards.
powershell -NoProfile -Command "if (Get-Process ps2EntryRunner -ErrorAction SilentlyContinue) { Write-Error 'Runner is active; leave its window open and build after exit.'; exit 1 }"
if errorlevel 1 exit /b 1
set VSCMD_SKIP_SENDTELEMETRY=1
call "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
copy /Y C:\sfexa\Project-GeoFortress\overrides\sfexa_portrait_pressure.cpp C:\sfexa\PS2Recomp\ps2xRuntime\src\runner\sfexa_portrait_pressure.cpp >nul
if errorlevel 1 exit /b 1
cmake --build C:\sfexa\PS2Recomp\out\build-clang --target ps2EntryRunner -j 12 > C:\sfexa\Project-GeoFortress\generated\build_portrait_pressure_gpt6.log 2>&1
exit /b %errorlevel%
