@echo off
setlocal
rem Project GeoFortress - run the recompiled game.
rem Disc files are read from C:\sfexa\disc (folder of the ELF).
rem Console output -> C:\sfexa\run.log, runtime log -> C:\sfexa\disc\ps2_log.txt
set "WS=C:\sfexa"
set "EXE=%WS%\PS2Recomp\out\build\ps2xRuntime\Release\ps2EntryRunner.exe"
if not exist "%EXE%" (
  echo [!] Not built yet. Run build.bat first.
  pause
  exit /b 1
)
cd /d "%WS%\disc"
echo Running... close the game window to stop. Log: %WS%\run.log
"%EXE%" "%WS%\disc\SLUS_215.67" > "%WS%\run.log" 2>&1
echo Exit code %ERRORLEVEL%. Send me C:\sfexa\run.log and C:\sfexa\disc\ps2_log.txt
pause
