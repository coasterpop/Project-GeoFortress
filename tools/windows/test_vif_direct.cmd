@echo off
set VSCMD_SKIP_SENDTELEMETRY=1
call "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat" >nul
cmake --build C:\sfexa\PS2Recomp\out\build-clang --target ps2x_tests -j 12 > C:\sfexa\build_vif_tests.log 2>&1
if errorlevel 1 exit /b 1
cd /d C:\sfexa\PS2Recomp
out\build-clang\ps2xTest\ps2x_tests.exe > C:\sfexa\test_vif_direct.log 2>&1
exit /b %errorlevel%
