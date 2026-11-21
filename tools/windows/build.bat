@echo off
setlocal EnableExtensions EnableDelayedExpansion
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
rem Per-function call trace (ps2_log.txt, hundreds of MB, slows the game a lot): off by default.
rem Enable for debugging with:  build.bat trace
set "TRACE=OFF"
rem Runner build modes (any order):  build.bat [trace] [clang|ninja|msbuild]   (default: clang)
rem   ninja: Ninja instead of MSBuild for ps2EntryRunner (out\build-ninja)
rem   clang: clang-cl with Ninja (out\build-clang; needs the VS "C++ Clang" components)
rem Default since 2026-10-24: clang (VU1/EE code ~1.5x faster than MSVC, minutes-long links).
set "GEN=clang"
for %%A in (%*) do (
  if /i "%%A"=="trace" set "TRACE=ON"
  if /i "%%A"=="ninja" set "GEN=ninja"
  if /i "%%A"=="clang" set "GEN=clang"
  if /i "%%A"=="msbuild" set "GEN=msbuild"
)
rem MSBuild keeps worker nodes alive after a build; they inherit the log handle
rem and lock build.log ("file is used by another process"). Disable node reuse
rem and stop leftover nodes from a previous (closed) build window.
set "MSBUILDDISABLENODEREUSE=1"
rem MSBuild /m only runs projects in parallel; without /MP one cl.exe compiles all ~500 unity
rem blocks of ps2EntryRunner one after another. CL is read by every cl.exe. 12 jobs used 3.4 GB;
rem override with  set SFEXA_JOBS=N  before running build.bat.
if not defined SFEXA_JOBS set "SFEXA_JOBS=16"
set "CL=/MP%SFEXA_JOBS%"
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

echo [1/5] Updating project...
rem Keep the previous executable beside its DLLs for comparison / rollback.
set "PREVIOUS_EXE=%RECOMP%\out\build-%GEN%\ps2xRuntime\ps2EntryRunner.exe"
if "%GEN%"=="msbuild" set "PREVIOUS_EXE=%RECOMP%\out\build\ps2xRuntime\%CFG%\ps2EntryRunner.exe"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0backup_runner.ps1" -Exe "%PREVIOUS_EXE%" >>"%LOG%" 2>&1
if errorlevel 1 goto :fail
rem Preserve local source work; never reset the project during a build.
git -C "%PROJ%" pull --ff-only >>"%LOG%" 2>&1 || echo     [warn] git pull failed, building local version

rem PS2Recomp = pinned commit + patches\ps2recomp-upstream-prs.patch (open upstream PRs we depend on)
rem + patches\sfexa-runtime.patch (our own runtime fixes and env-gated diagnostics)
rem + patches\sfexa-gs-workload.patch (native renderer: GS workload recorder/replay)
rem + patches\sfexa-iop-native.patch (recompiled IOP sound drivers, FIFO IOP thread order)
rem + patches\sfexa-host-menu.patch (in-game settings menu, R1+Select / F1)
rem + patches\sfexa-native-ee.patch (native EE threads: own host stack per guest thread, notes/native_ee.md).
rem + patches\sfexa-perf-overlay.patch (in-game performance overlay).
rem + patches\sfexa-gs-cross-state.patch (experimental cross-renderer GS import and Esc menu).
rem + patches\sfexa-host-registers.patch (host-built GS register runs for the native draw path).
rem + patches\sfexa-engine-renderer.patch (engine renderer) + patches\sfexa-host-io.patch (logs through a pipe, drained before exit)
rem + patches\sfexa-engine-only.patch (engine renderer as the only own renderer: the native GS front end removed).
rem + patches\sfexa-no-emulation.patch (engine path without the GS thread / latch, EE clock deadlines, emulation census).
rem + patches\sfexa-render-opt.patch (engine renderer: one-source blending, one-pass rectangle sets, GPU timing).
rem + patches\sfexa-engine-pacing.patch (engine path: one present per engine frame).
rem + patches\sfexa-exit.patch (stamped exit steps, hang watchdog, TerminateProcess exit).
rem + patches\sfexa-blend-overshoot.patch (engine renderer: blend weight above 1 in two hardware passes).
rem + patches\sfexa-sub-tick.patch (recompiler: sub-tick coefficients of tick counters in the listed draws).
rem Re-applied only when either patch changes, so unchanged builds stay incremental.
set "PS2RECOMP_COMMIT=eb8688b2fd191129f103a39543002c005b33409c"
set "PATCH=%PROJ%\patches\ps2recomp-upstream-prs.patch"
set "PATCH2=%PROJ%\patches\sfexa-runtime.patch"
set "PATCH3=%PROJ%\patches\sfexa-gs-workload.patch"
set "PATCH4=%PROJ%\patches\sfexa-iop-native.patch"
set "PATCH5=%PROJ%\patches\sfexa-host-menu.patch"
set "PATCH6=%PROJ%\patches\sfexa-native-ee.patch"
set "PATCH7=%PROJ%\patches\sfexa-perf-overlay.patch"
set "PATCH8=%PROJ%\patches\sfexa-gs-cross-state.patch"
set "PATCH9=%PROJ%\patches\sfexa-menu-restart.patch"
set "PATCH10=%PROJ%\patches\sfexa-vu-verify-details.patch"
set "PATCH11=%PROJ%\patches\sfexa-native-presentation.patch"
set "PATCH12=%PROJ%\patches\sfexa-host-draw-queue.patch"
set "PATCH13=%PROJ%\patches\sfexa-native-verify.patch"
set "PATCH14=%PROJ%\patches\sfexa-test-quiet.patch"
set "PATCH15=%PROJ%\patches\sfexa-host-registers.patch"
set "PATCH16=%PROJ%\patches\sfexa-engine-renderer.patch"
set "PATCH17=%PROJ%\patches\sfexa-host-io.patch"
set "PATCH18=%PROJ%\patches\sfexa-engine-only.patch"
set "PATCH19=%PROJ%\patches\sfexa-no-emulation.patch"
set "PATCH20=%PROJ%\patches\sfexa-render-opt.patch"
set "PATCH21=%PROJ%\patches\sfexa-engine-pacing.patch"
set "PATCH22=%PROJ%\patches\sfexa-exit.patch"
set "PATCH23=%PROJ%\patches\sfexa-blend-overshoot.patch"
set "PATCH24=%PROJ%\patches\sfexa-sub-tick.patch"
set "MARK=%RECOMP%\.sfexa-applied.patch"
set "COMBINED=%WS%\.sfexa-patches.tmp"
set "REBUILD_TOOLS="
copy /y /b "%PATCH%"+"%PATCH2%"+"%PATCH3%"+"%PATCH4%"+"%PATCH5%"+"%PATCH6%"+"%PATCH7%"+"%PATCH8%"+"%PATCH9%"+"%PATCH10%"+"%PATCH11%"+"%PATCH12%"+"%PATCH13%"+"%PATCH14%"+"%PATCH15%"+"%PATCH16%"+"%PATCH17%"+"%PATCH18%"+"%PATCH19%"+"%PATCH20%"+"%PATCH21%"+"%PATCH22%"+"%PATCH23%"+"%PATCH24%" "%COMBINED%" >nul
set "SFEXA_REFRESH_PATCHES="
fc /b "%COMBINED%" "%MARK%" >nul 2>&1
if errorlevel 1 set "SFEXA_REFRESH_PATCHES=1"
findstr /l /c:"perfOverlay.draw(" "%RECOMP%\ps2xRuntime\src\lib\ps2_runtime.cpp" >nul 2>&1
if errorlevel 1 set "SFEXA_REFRESH_PATCHES=1"
if defined SFEXA_REFRESH_PATCHES (
  echo [2/5] Applying upstream PR patch set to PS2Recomp...
  git -C "%RECOMP%" checkout -q --detach %PS2RECOMP_COMMIT% >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" checkout -q -- . >>"%LOG%" 2>&1
  rem checkout does not remove files the previous patch set added; apply would fail on them.
  rem src\runner holds the generated code synced below, keep it.
  git -C "%RECOMP%" clean -fdq -e ps2xRuntime/src/runner >>"%LOG%" 2>&1
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH2%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH3%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH4%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH5%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH6%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH7%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH8%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH9%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH10%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH11%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH12%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH13%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH14%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH15%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH16%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH17%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH18%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH19%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH20%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH21%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH22%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH23%" >>"%LOG%" 2>&1 || goto :fail
  git -C "%RECOMP%" apply --whitespace=nowarn "%PATCH24%" >>"%LOG%" 2>&1 || goto :fail
  copy /y "%COMBINED%" "%MARK%" >nul
  set "REBUILD_TOOLS=1"
) else (
  echo [2/5] PS2Recomp patch set unchanged.
)


rem The native GS shaders need a dxc with SPIR-V output; both build dirs get the same one.
set "DXC_ARG="
if exist "%WS%\tools\dxc-v1.9.2609\bin\x64\dxc.exe" set DXC_ARG=-DPS2X_DXC="%WS:\=/%/tools/dxc-v1.9.2609/bin/x64/dxc.exe"
if not exist "%RECOMP%\out\build\ps2xRecomp\%CFG%\ps2_recomp.exe" set "REBUILD_TOOLS=1"
if defined REBUILD_TOOLS (
  echo [3/5] Configuring and building PS2Recomp tools...
  cmake -S "%RECOMP%" -B "%RECOMP%\out\build" -A x64 %DXC_ARG% -DPS2X_ENABLE_AGRESSIVE_LOGS=%TRACE% >>"%LOG%" 2>&1 || goto :fail
  cmake --build "%RECOMP%\out\build" --config %CFG% --target ps2_recomp ps2_analyzer -- /m /nodeReuse:false >>"%LOG%" 2>&1 || goto :fail
) else (
  echo [3/5] PS2Recomp tools up to date.
)

echo [4/5] Cleaning Ghidra map and recompiling...
pushd "%PROJ%"
python tools\fix_ghidra_map.py config\ghidra\sfexa_functions.csv config\ghidra\sfexa_functions.fixed.csv --manual config\ghidra\manual_functions.csv --manual config\ghidra\pointer_functions.csv --manual config\ghidra\code_ref_functions.csv --elf game\SLUS_215.67 >>"%LOG%" 2>&1 || (popd & goto :fail)
"%RECOMP%\out\build\ps2xRecomp\%CFG%\ps2_recomp.exe" config\sfexa.toml > notes\recomp.log 2>&1 || (popd & goto :fail)
rem VU1 microprograms recompiled ahead of time from the code images in game\vu1 (saved by PS2X_VU1_DUMP).
rem Build gameplay captures by default. SFEXA_VU1_INCLUDE_CANDIDATES=1 also builds the saved candidate corpus.
set "VU1_CANDIDATES="
if "%SFEXA_VU1_INCLUDE_CANDIDATES%"=="1" set VU1_CANDIDATES="generated\vu1_overlay_candidates\vu1_*.bin"
if exist generated\vu1_profile\vu1_*.bin copy /Y generated\vu1_profile\vu1_*.bin game\vu1\ >nul || (popd & goto :fail)
if exist game\vu1\vu1_*.bin python tools\vu1recomp\vu1recomp.py generated "game\vu1\vu1_*.bin" %VU1_CANDIDATES% >> notes\recomp.log 2>&1 || (popd & goto :fail)
python tools\windows\vu1_coverage_report.py >> notes\recomp.log 2>&1 || (popd & goto :fail)
python tools\windows\install_current_gs.py >> notes\recomp.log 2>&1 || (popd & goto :fail)
popd

echo     Syncing generated code into runtime...
del /Q "%RECOMP%\ps2xRuntime\src\runner\register_functions.cpp" 2>nul
robocopy "%PROJ%\generated" "%RECOMP%\ps2xRuntime\src\runner" *.cpp /PURGE /XF main.cpp host_draw_queue_test.cpp native_draw_receiver_test.cpp native_mesh_test.cpp native_rigid_gpu_test.cpp native_texture_legacy_oracle.cpp /NFL /NDL /NJH /NJS /NP >>"%LOG%"
if errorlevel 8 goto :fail
if exist "%PROJ%\overrides\*.cpp" (
  robocopy "%PROJ%\overrides" "%RECOMP%\ps2xRuntime\src\runner" *.cpp *.h /NFL /NDL /NJH /NJS /NP >>"%LOG%"
  if errorlevel 8 goto :fail
)
robocopy "%PROJ%\generated" "%RECOMP%\ps2xRuntime\include" *.h /NFL /NDL /NJH /NJS /NP >>"%LOG%"
if errorlevel 8 goto :fail
rem Engine renderer mesh shaders: the translated vertex programs (GPU functions) and the per-set generator.
robocopy "%PROJ%\generated" "%RECOMP%\ps2xRuntime\src\lib\gs\native\shaders" sfexa_native_vu1.hlsli /NFL /NDL /NJH /NJS /NP >>"%LOG%"
if errorlevel 8 goto :fail
robocopy "%PROJ%\tools\vu1recomp" "%RECOMP%\ps2xRuntime\src\lib\gs\native\shaders" mesh_shader_sets.py /NFL /NDL /NJH /NJS /NP >>"%LOG%"
if errorlevel 8 goto :fail
rem Disc IRX modules (sound, pad, memory card) recompiled to C++ (tools\iop_recomp); used unless PS2X_IOP_NATIVE=0.
echo     Recompiling IOP sound drivers...
python "%PROJ%\tools\iop_recomp\iop_recomp.py" "%PROJ%\generated\iop" "%PROJ%\game\irx\10_SNDF_Driver.irx:sndf" "%PROJ%\game\irx\09_CRI_ADX_Driver.irx:cri" "%PROJ%\game\irx\07_sdr_driver.irx:sdrdrv" "%PROJ%\game\irx\06_Sound_Device_Library.irx:libsd" "%PROJ%\game\irx\00_sio2man.irx:sio2man" "%PROJ%\game\irx\01_sio2d.irx:sio2d" "%PROJ%\game\irx\02_Dbc_Manager.irx:dbcman" "%PROJ%\game\irx\03_ds1o_d.irx:ds1o" "%PROJ%\game\irx\04_mcman.irx:mcman" "%PROJ%\game\irx\05_mcserv.irx:mcserv" >>"%LOG%" 2>&1 || goto :fail
robocopy "%PROJ%\generated\iop" "%RECOMP%\ps2xIOP\src\native\generated" *.cpp /PURGE /NFL /NDL /NJH /NJS /NP >>"%LOG%"
if errorlevel 8 goto :fail

if not "%GEN%"=="msbuild" goto :ninja_build

echo [5/5] Building ps2EntryRunner (first time: 30-60 min)...
cmake -S "%RECOMP%" -B "%RECOMP%\out\build" -A x64 %DXC_ARG% -DPS2X_ENABLE_AGRESSIVE_LOGS=%TRACE% >>"%LOG%" 2>&1 || goto :fail
powershell -NoProfile -ExecutionPolicy Bypass -File "%PROJ%\tools\windows\build_progress.ps1" -Recomp "%RECOMP%" -Cfg %CFG% -Log "%LOG%"
if errorlevel 1 (
  rem Fallback without progress bar: also catches a broken progress script.
  echo     re-checking build without progress bar...
  cmake --build "%RECOMP%\out\build" --config %CFG% --target ps2EntryRunner -- /m /nodeReuse:false >>"%LOG%" 2>&1 || goto :fail
)

rem A build with other GS shaders starts with a cold driver shader cache: one hidden, muted background start of
rem the game fills it, so the owner's first start does not compile every pipeline while it runs.
echo     Prewarming GS pipelines ^(hidden background start, up to 3 min^)...
powershell -NoProfile -ExecutionPolicy Bypass -File "%PROJ%\tools\windows\prewarm_pipelines.ps1" -Runner "%RECOMP%\out\build\ps2xRuntime\%CFG%\ps2EntryRunner.exe" -Elf "%WS%\disc\SLUS_215.67"
echo.
echo [OK] Built: %RECOMP%\out\build\ps2xRuntime\%CFG%\ps2EntryRunner.exe
set "SFEXA_LAUNCHER_RUNNER=%RECOMP%\out\build\ps2xRuntime\%CFG%\ps2EntryRunner.exe"
goto :launch

:ninja_build
set "BDIR=%RECOMP%\out\build-%GEN%"
echo [5/5] Building ps2EntryRunner with %GEN% (%BDIR%)...
rem A separate log: build.log can still be held by processes of the earlier steps.
set "LOG=%WS%\build_%GEN%.log"
> "%LOG%" echo %GEN% build started %DATE% %TIME%
rem Ninja needs the compiler environment that MSBuild sets up by itself.
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
for /f "usebackq delims=" %%I in (`"%VSWHERE%" -latest -property installationPath`) do set "VSDIR=%%I"
rem VsDevCmd starts a telemetry process in the background that inherits redirected handles and keeps
rem the log locked ("file is being used by another process"): skip it, and do not redirect vcvars.
set "VSCMD_SKIP_SENDTELEMETRY=1"
call "%VSDIR%\VC\Auxiliary\Build\vcvars64.bat" >nul 2>&1 || goto :fail
set "CL="
rem clang mode: the VS-bundled clang-cl and lld-link (vcvars does not put the LLVM folder on PATH).
set "COMPILERS="
set "LLVM=%VSDIR%\VC\Tools\Llvm\x64\bin"
if "%GEN%"=="clang" set COMPILERS=-DCMAKE_C_COMPILER="%LLVM:\=/%/clang-cl.exe" -DCMAKE_CXX_COMPILER="%LLVM:\=/%/clang-cl.exe" -DCMAKE_LINKER="%LLVM:\=/%/lld-link.exe"
cmake -S "%RECOMP%" -B "%BDIR%" -G Ninja -DCMAKE_BUILD_TYPE=%CFG% -DPS2X_ENABLE_LTO=OFF %COMPILERS% %DXC_ARG% -DPS2X_ENABLE_AGRESSIVE_LOGS=%TRACE% >>"%LOG%" 2>&1 || goto :fail
powershell -NoProfile -ExecutionPolicy Bypass -File "%PROJ%\tools\windows\ninja_progress.ps1" -BuildDir "%BDIR%" -Log "%LOG%" -Jobs %SFEXA_JOBS% || goto :fail
rem A build with other GS shaders starts with a cold driver shader cache: fill it now (see above).
echo     Prewarming GS pipelines ^(hidden background start, up to 3 min^)...
powershell -NoProfile -ExecutionPolicy Bypass -File "%PROJ%\tools\windows\prewarm_pipelines.ps1" -Runner "%BDIR%\ps2xRuntime\ps2EntryRunner.exe" -Elf "%WS%\disc\SLUS_215.67"
echo.
echo [OK] Built: %BDIR%\ps2xRuntime\ps2EntryRunner.exe
set "SFEXA_LAUNCHER_RUNNER=%BDIR%\ps2xRuntime\ps2EntryRunner.exe"

:launch
call "%~dp0run_current.bat"
exit /b %errorlevel%

:fail
echo.
echo [!] Build failed. Log: %LOG%
pause
exit /b 1
