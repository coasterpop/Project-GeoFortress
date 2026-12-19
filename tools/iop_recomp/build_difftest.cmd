@echo off
rem Builds tools\iop_recomp\native_difftest.exe against ps2xIOP with the generated modules
rem (C:\sfexa\PS2Recomp\ps2xIOP\src\native\generated, filled by build_blockers_local.cmd).
set VSCMD_SKIP_SENDTELEMETRY=1
set "PATH=%PATH%;C:\Program Files (x86)\Microsoft Visual Studio\Installer"
call "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
set "OUT=C:\sfexa\PS2Recomp\out\iop-native"
if not exist %OUT%\build.ninja cmake -S C:\sfexa\PS2Recomp\ps2xIOP -B %OUT% -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_C_COMPILER=clang-cl -DCMAKE_CXX_COMPILER=clang-cl -DCMAKE_LINKER=lld-link -DPS2X_IOP_BUILD_TESTS=ON
if errorlevel 1 exit /b 1
cmake --build %OUT% -j %NUMBER_OF_PROCESSORS% --target ps2_iop
if errorlevel 1 exit /b 1
clang-cl /nologo /O2 /EHsc /MD -std:c++20 -IC:\sfexa\PS2Recomp\ps2xIOP\include -IC:\sfexa\PS2Recomp\ps2xIOP\src "%~dp0native_difftest.cpp" /Fo%OUT%\native_difftest.obj /Fe%OUT%\native_difftest.exe /link /LIBPATH:%OUT% ps2_iop.lib
exit /b %errorlevel%
