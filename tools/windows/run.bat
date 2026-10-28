@echo off
setlocal
rem GPT6: owner-confirmed progressive default for the current renderer.
set "PS2X_480P=0"
set "PS2X_PROGRESSIVE_TEST=1"
set "PS2X_FORCE_POINT=0"
set "PS2X_PRESENT_FILTER="
set "PS2X_SHARP_SCANOUT=0"
set "PS2X_PCSX2_SCANOUT=1"
set "PS2X_GS_DETAIL=0"
rem GPT6: current native-density16:9 implementation, original guest HUD.
set "PS2X_SIDE_EXPANSION=1"
set "PS2X_SIDE_GS_READY=1"
set "PS2X_GIF_VIEWPORT_QWORD=0x2DA"
set "PS2X_SIDE_PACKET_TRACE="
set "PS2X_WIDESCREEN=0"
set "PS2X_ORIGINAL_43=0"
rem Project GeoFortress - run the recompiled game.
rem Disc files are read from C:\sfexa\disc (folder of the ELF).
rem Console output -> C:\sfexa\run.log (call trace C:\sfexa\disc\ps2_log.txt only with "build.bat trace")
set "WS=C:\sfexa"
rem clang build (build.bat default); "run.bat msbuild" runs the MSBuild one.
set "EXE=%WS%\PS2Recomp\out\build-clang\ps2xRuntime\ps2EntryRunner.exe"
if /i "%~1"=="msbuild" set "EXE=%WS%\PS2Recomp\out\build\ps2xRuntime\Release\ps2EntryRunner.exe"
if /i "%~1"=="ninja" set "EXE=%WS%\PS2Recomp\out\build-ninja\ps2xRuntime\ps2EntryRunner.exe"
if not exist "%EXE%" (
  echo [!] Not built yet. Run build.bat first.
  pause
  exit /b 1
)
cd /d "%WS%\disc"
rem "run.bat padlog": log pad input and SIO2 traffic ([pad:raw], [pad:input], [IOP:sio2] in run.log).
if /i "%~1"=="padlog" set "PS2X_SIO2_LOG=1"
rem Call-trace log from a previous run (only written by "build.bat trace" builds) can be huge.
del /q "%WS%\disc\ps2_log.txt" 2>nul
echo Running... close the game window to stop. Log: %WS%\run.log
"%EXE%" "%WS%\disc\SLUS_215.67" > "%WS%\run.log" 2>&1
echo Exit code %ERRORLEVEL%. Log: C:\sfexa\run.log
pause
