@echo off
setlocal EnableExtensions EnableDelayedExpansion
set "WS=C:\sfexa"
set "PROJ=%WS%\Project-GeoFortress"
set "RECOMP=%WS%\PS2Recomp"
set "BDIR=%RECOMP%\out\build-clang-jp"
set "LOG=%WS%\build_clang_jp.log"

> "%LOG%" echo JP clang build started %DATE% %TIME%

echo [1/3] Syncing generated_jp and overrides into runner_jp...
if not exist "%RECOMP%\ps2xRuntime\src\runner_jp" mkdir "%RECOMP%\ps2xRuntime\src\runner_jp"
if not exist "%RECOMP%\ps2xRuntime\include_jp" mkdir "%RECOMP%\ps2xRuntime\include_jp"
robocopy "%PROJ%\generated_jp" "%RECOMP%\ps2xRuntime\src\runner_jp" *.cpp /PURGE /NFL /NDL /NJH /NJS /NP >>"%LOG%"
if errorlevel 8 goto :fail
robocopy "%PROJ%\overrides" "%RECOMP%\ps2xRuntime\src\runner_jp" *.cpp *.h /NFL /NDL /NJH /NJS /NP >>"%LOG%"
if errorlevel 8 goto :fail
robocopy "%PROJ%\generated_jp" "%RECOMP%\ps2xRuntime\include_jp" *.h /NFL /NDL /NJH /NJS /NP >>"%LOG%"
if errorlevel 8 goto :fail

echo [2/3] Configuring CMake (build-clang-jp)...
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
for /f "usebackq delims=" %%I in (`"%VSWHERE%" -latest -property installationPath`) do set "VSDIR=%%I"
set "VSCMD_SKIP_SENDTELEMETRY=1"
call "%VSDIR%\VC\Auxiliary\Build\vcvars64.bat" >nul 2>&1 || goto :fail
set "CL="
set "LLVM=%VSDIR%\VC\Tools\Llvm\x64\bin"
set "DXC_ARG=-DPS2X_DXC=C:/sfexa/tools/dxc-v1.9.2609/bin/x64/dxc.exe"
set "PYEXE=%LOCALAPPDATA%\Python\bin\python.exe"
set "PY_ARG="
if exist "%PYEXE%" set "PY_ARG=-DPython3_EXECUTABLE=%PYEXE:\=/%"

cmake -S "%RECOMP%" -B "%BDIR%" -G Ninja ^
  -DCMAKE_BUILD_TYPE=Release ^
  -DPS2X_ENABLE_LTO=OFF ^
  -DPS2X_ENABLE_AGRESSIVE_LOGS=OFF ^
  -DPS2X_BUILD_ANALYZER=OFF ^
  -DPS2X_BUILD_RECOMP=OFF ^
  -DPS2X_BUILD_STUDIO=OFF ^
  -DPS2X_BUILD_TEST=OFF ^
  -DSFEXA_REGION_JP=ON ^
  -DSFEXA_RUNNER_SRC_DIR="C:/sfexa/PS2Recomp/ps2xRuntime/src/runner_jp" ^
  -DSFEXA_RUNNER_INC_DIR="C:/sfexa/PS2Recomp/ps2xRuntime/include_jp" ^
  -DFETCHCONTENT_SOURCE_DIR_RAYLIB="C:/sfexa/PS2Recomp/out/build-clang/_deps/raylib-src" ^
  -DFETCHCONTENT_SOURCE_DIR_SDL3="C:/sfexa/PS2Recomp/out/build-clang/_deps/sdl3-src" ^
  -DFETCHCONTENT_SOURCE_DIR_IMGUI="C:/sfexa/PS2Recomp/out/build-clang/_deps/imgui-src" ^
  -DFETCHCONTENT_SOURCE_DIR_PARALLEL_GS="C:/sfexa/PS2Recomp/out/build-clang/_deps/parallel_gs-src" ^
  -DFETCHCONTENT_SOURCE_DIR_GSN_VMA="C:/sfexa/PS2Recomp/out/build-clang/_deps/gsn_vma-src" ^
  -DFETCHCONTENT_SOURCE_DIR_GSN_VOLK="C:/sfexa/PS2Recomp/out/build-clang/_deps/gsn_volk-src" ^
  -DFETCHCONTENT_SOURCE_DIR_GSN_VULKAN_HEADERS="C:/sfexa/PS2Recomp/out/build-clang/_deps/gsn_vulkan_headers-src" ^
  -DFETCHCONTENT_SOURCE_DIR_ZSTD="C:/sfexa/PS2Recomp/out/build-clang/_deps/zstd-src" ^
  -DFETCHCONTENT_UPDATES_DISCONNECTED=ON ^
  -DFFMPEG_PREBUILT_URL="C:/sfexa/PS2Recomp/out/build-clang/ThirdParty/ffmpeg-prefix/src/ffmpeg-n7.1-241205-lgpl-amd64-shared.zip" ^
  "%PY_ARG%" ^
  -DCMAKE_C_COMPILER="%LLVM:\=/%/clang-cl.exe" ^
  -DCMAKE_CXX_COMPILER="%LLVM:\=/%/clang-cl.exe" ^
  -DCMAKE_LINKER="%LLVM:\=/%/lld-link.exe" ^
  %DXC_ARG% >>"%LOG%" 2>&1 || goto :fail

echo [3/3] Building ps2EntryRunner_jp.exe...
cmake --build "%BDIR%" --target ps2EntryRunner -- -j %NUMBER_OF_PROCESSORS% >>"%LOG%" 2>&1 || goto :fail
echo [OK] Built: %BDIR%\ps2xRuntime\ps2EntryRunner_jp.exe
exit /b 0

:fail
echo [FAIL] JP build failed. Tail of %LOG%:
powershell -NoProfile -Command "Get-Content '%LOG%' -Tail 40"
exit /b 1
