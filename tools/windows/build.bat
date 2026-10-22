@echo off
setlocal EnableExtensions
rem ======================================================================
rem Project GeoFortress - recompile SLUS_215.67 and build ps2EntryRunner.
rem Incremental: only changed generated files are copied (robocopy),
rem so only affected unity blocks are rebuilt.  Log: C:\sfexa\build.log
rem ======================================================================
set "WS=C:\sfexa"
set "PROJ=%WS%\Project-GeoFortress"
set "RECOMP=%WS%\PS2Recomp"
set "CFG=Release"
set "LOG=%WS%\build.log"
rem MSBuild keeps worker nodes alive after a build; they inherit the log handle
rem and lock build.log ("file is used by another process"). Disable node reuse
rem and stop leftover nodes from a previous (closed) build window.
set "MSBUILDDISABLENODEREUSE=1"
taskkill /f /im MSBuild.exe >nul 2>&1
taskkill /f /im VBCSCompiler.exe >nul 2>&1
rem Orphaned compiler/linker processes of a closed build lock cmake_pch.pch and .obj files
taskkill /f /im cl.exe >nul 2>&1
taskkill /f /im link.exe >nul 2>&1
taskkill /f /im mspdbsrv.exe >nul 2>&1
timeout /t 3 /nobreak >nul
2>nul (>>"%LOG%" echo.) || set "LOG=%WS%\build_%RANDOM%.log"
rem Generator: CMake picks the newest installed Visual Studio (2022 = 17, 2026 = 18).
rem VS 2026 needs CMake 4.2 or newer.
> "%LOG%" echo build started %DATE% %TIME%

if not exist "%RECOMP%\out\build\ps2xRecomp\%CFG%\ps2_recomp.exe" (
  echo [1/4] Configuring and building PS2Recomp tools...
  cmake -S "%RECOMP%" -B "%RECOMP%\out\build" -A x64 >>"%LOG%" 2>&1 || goto :fail
  cmake --build "%RECOMP%\out\build" --config %CFG% --target ps2_recomp ps2_analyzer -- /m /nodeReuse:false >>"%LOG%" 2>&1 || goto :fail
) else (
  echo [1/4] PS2Recomp tools already built.
)

echo [2/4] Updating project, cleaning Ghidra map and recompiling...
rem Local clone is a mirror: drop changes to tracked files (build outputs) so pull never conflicts.
rem Untracked files (game\, generated\) are kept.
git -C "%PROJ%" reset --hard HEAD >>"%LOG%" 2>&1
git -C "%PROJ%" pull --ff-only >>"%LOG%" 2>&1 || echo     [warn] git pull failed, building local version
pushd "%PROJ%"
python tools\fix_ghidra_map.py config\ghidra\sfexa_functions.csv config\ghidra\sfexa_functions.fixed.csv --manual config\ghidra\manual_functions.csv --manual config\ghidra\pointer_functions.csv --elf game\SLUS_215.67 >>"%LOG%" 2>&1 || (popd & goto :fail)
"%RECOMP%\out\build\ps2xRecomp\%CFG%\ps2_recomp.exe" config\sfexa.toml > notes\recomp.log 2>&1 || (popd & goto :fail)
popd

echo [3/4] Syncing generated code into runtime...
del /Q "%RECOMP%\ps2xRuntime\src\runner\register_functions.cpp" 2>nul
robocopy "%PROJ%\generated" "%RECOMP%\ps2xRuntime\src\runner" *.cpp /PURGE /XF main.cpp /NFL /NDL /NJH /NJS /NP >>"%LOG%"
if errorlevel 8 goto :fail
if exist "%PROJ%\overrides\*.cpp" (
  robocopy "%PROJ%\overrides" "%RECOMP%\ps2xRuntime\src\runner" *.cpp /NFL /NDL /NJH /NJS /NP >>"%LOG%"
  if errorlevel 8 goto :fail
)
robocopy "%PROJ%\generated" "%RECOMP%\ps2xRuntime\include" *.h /NFL /NDL /NJH /NJS /NP >>"%LOG%"
if errorlevel 8 goto :fail

echo [4/4] Building ps2EntryRunner (first time: 30-60 min)...
cmake -S "%RECOMP%" -B "%RECOMP%\out\build" -A x64 >>"%LOG%" 2>&1 || goto :fail
powershell -NoProfile -ExecutionPolicy Bypass -File "%PROJ%\tools\windows\build_progress.ps1" -Recomp "%RECOMP%" -Cfg %CFG% -Log "%LOG%"
if errorlevel 1 (
  rem Fallback without progress bar: also catches a broken progress script.
  echo     re-checking build without progress bar...
  cmake --build "%RECOMP%\out\build" --config %CFG% --target ps2EntryRunner -- /m /nodeReuse:false >>"%LOG%" 2>&1 || goto :fail
)

echo.
echo [OK] Built: %RECOMP%\out\build\ps2xRuntime\%CFG%\ps2EntryRunner.exe
echo     Now run run.bat
pause
exit /b 0

:fail
echo.
echo [!] Build failed. Log: %LOG%
pause
exit /b 1
