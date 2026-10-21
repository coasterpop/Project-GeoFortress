@echo off
chcp 65001 >nul
setlocal
rem === sfexa-recomp: headless-анализ SLUS_215.67 в Ghidra и экспорт карты функций ===
rem Лежит в: Desktop\shining force exa\ghidra_export\
set "HERE=%~dp0"
set "GHIDRA=%HERE%..\..\ghidra\ghidra_12.1.4_PUBLIC"
set "ELF=%HERE%..\SLUS_215.67"
set "PROJ=%HERE%proj"
set "OUT=%HERE%out"
if not exist "%GHIDRA%\support\analyzeHeadless.bat" (
  echo [!] Не найдена Ghidra: %GHIDRA%
  pause & exit /b 1
)
if not exist "%ELF%" (
  echo [!] Не найден ELF: %ELF%
  pause & exit /b 1
)
if not exist "%PROJ%" mkdir "%PROJ%"
if not exist "%OUT%" mkdir "%OUT%"
echo Анализ займёт 5-20 минут. Лог: %OUT%\ghidra.log
call "%GHIDRA%\support\analyzeHeadless.bat" "%PROJ%" SFEXA -import "%ELF%" -overwrite ^
  -scriptPath "%HERE%" -postScript ExportPS2Functions.java "%OUT%\sfexa_ghidra.toml" "%OUT%\sfexa_functions.csv" ^
  -analysisTimeoutPerFile 3600 -log "%OUT%\ghidra.log" -scriptlog "%OUT%\script.log"
echo.
if exist "%OUT%\sfexa_functions.csv" (
  echo [OK] Готово: %OUT%\sfexa_functions.csv
) else (
  echo [!] CSV не создан, смотрите %OUT%\ghidra.log
)
pause
