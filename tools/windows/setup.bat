@echo off
setlocal EnableExtensions
rem ======================================================================
rem Project GeoFortress - one-time setup on Windows (ASCII-only file).
rem Creates C:\sfexa with PS2Recomp, this repo and a disc folder that
rem hard-links your game files (no 3 GB copy, no Cyrillic in build paths).
rem Requirements: Git, CMake 3.20+ (4.2+ for VS 2026), Python 3, Visual Studio 2022/2026 with
rem "Desktop development with C++".
rem ======================================================================
set "WS=C:\sfexa"
set "SRC=%USERPROFILE%\Desktop\Shining Force EXA"
set "PS2RECOMP_COMMIT=eb8688b2fd191129f103a39543002c005b33409c"
set "REPO=https://github.com/coasterpop/Project-GeoFortress.git"

echo [1/5] Checking tools...
set "MISSING="
where git >nul 2>&1 || set "MISSING=%MISSING% Git"
where cmake >nul 2>&1 || set "MISSING=%MISSING% CMake"
where python >nul 2>&1 || set "MISSING=%MISSING% Python"
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" set "MISSING=%MISSING% VisualStudio2022"
if defined MISSING (
  echo [!] Not installed:%MISSING%
  echo     Git:    https://git-scm.com/download/win
  echo     CMake:  https://cmake.org/download/  ^(check "Add to PATH"^)
  echo     Python: https://www.python.org/downloads/ ^(check "Add to PATH"^)
  echo     VS2022/2026: https://visualstudio.microsoft.com/ ^(workload "Desktop development with C++"^)
  pause
  exit /b 1
)
for /f "usebackq delims=" %%i in (`"%VSWHERE%" -latest -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSPATH=%%i"
if not defined VSPATH (
  echo [!] Visual Studio found, but C++ workload is missing.
  pause
  exit /b 1
)
echo     OK: %VSPATH%
for /f "tokens=3" %%v in ('cmake --version ^| findstr /b "cmake version"') do set "CMAKEVER=%%v"
echo     CMake %CMAKEVER%  ^(VS 2026 needs CMake 4.2+^)

echo [2/5] Workspace %WS%
if not exist "%WS%" mkdir "%WS%" || (echo [!] Cannot create %WS% & pause & exit /b 1)

echo [3/5] PS2Recomp @ %PS2RECOMP_COMMIT%
if not exist "%WS%\PS2Recomp\.git" (
  git clone --recurse-submodules https://github.com/ran-j/PS2Recomp.git "%WS%\PS2Recomp" || goto :fail
)
pushd "%WS%\PS2Recomp"
git fetch --quiet origin
git checkout --quiet %PS2RECOMP_COMMIT% || (popd & goto :fail)
git submodule update --init --recursive --quiet
popd

echo [4/5] Project-GeoFortress
if not exist "%WS%\Project-GeoFortress\.git" (
  git clone %REPO% "%WS%\Project-GeoFortress" || goto :fail
) else (
  git -C "%WS%\Project-GeoFortress" pull --ff-only
)

echo [5/5] Game files from "%SRC%"
if not exist "%SRC%\SLUS_215.67" (
  echo [!] SLUS_215.67 not found in "%SRC%"
  pause
  exit /b 1
)
if not exist "%WS%\disc" mkdir "%WS%\disc"
for %%f in (SLUS_215.67 SYSTEM.CNF DIRIMAGE.DAT dirinfo.bin sfbgm.afs ioprp310.img modules.bin 0FLIST.DIR) do (
  if exist "%SRC%\%%f" if not exist "%WS%\disc\%%f" (
    mklink /H "%WS%\disc\%%f" "%SRC%\%%f" >nul 2>&1 || copy /Y "%SRC%\%%f" "%WS%\disc\%%f" >nul
  )
)
set "GAME=%WS%\Project-GeoFortress\game"
if not exist "%GAME%" mkdir "%GAME%"
for %%f in (SLUS_215.67 SYSTEM.CNF modules.bin ioprp310.img dirinfo.bin 0FLIST.DIR) do (
  if exist "%SRC%\%%f" copy /Y "%SRC%\%%f" "%GAME%\%%f" >nul
)
python "%WS%\Project-GeoFortress\tools\unpack_modules.py" "%GAME%\modules.bin" "%GAME%\irx" >nul

echo.
echo [OK] Setup done. Next: run build.bat (first build takes 30-60 min).
pause
exit /b 0

:fail
echo [!] Setup failed, see messages above.
pause
exit /b 1
