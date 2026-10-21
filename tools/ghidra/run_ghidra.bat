@echo off
setlocal
rem Project GeoFortress: headless Ghidra analysis of SLUS_215.67 + function map export.
rem Place in: Desktop\shining force exa\ghidra_export\  (ASCII-only file on purpose)
set "HERE=%~dp0"
set "GHIDRA=%HERE%..\..\ghidra\ghidra_12.1.4_PUBLIC"
set "ELF=%HERE%..\SLUS_215.67"
set "PROJ=%HERE%proj"
set "OUT=%HERE%out_r5900"
set "EXTSRC=%HERE%..\..\ghidra\ghidra-emotionengine-reloaded"
set "EXTDST=%GHIDRA%\Ghidra\Extensions\ghidra-emotionengine-reloaded"
if not exist "%OUT%" mkdir "%OUT%"
if not exist "%PROJ%" mkdir "%PROJ%"
> "%OUT%\run.log" echo started %DATE% %TIME%
>>"%OUT%\run.log" echo HERE=%HERE%
if not exist "%GHIDRA%\support\analyzeHeadless.bat" (
  >>"%OUT%\run.log" echo ERROR: Ghidra not found
  echo [!] Ghidra not found: "%GHIDRA%"
  pause
  exit /b 1
)
if not exist "%ELF%" (
  >>"%OUT%\run.log" echo ERROR: ELF not found
  echo [!] ELF not found: "%ELF%"
  pause
  exit /b 1
)
rem Install ghidra-emotionengine-reloaded (R5900 / PS2 Emotion Engine) once
if not exist "%EXTDST%\extension.properties" (
  if exist "%EXTSRC%\extension.properties" (
    echo Installing ghidra-emotionengine-reloaded...
    xcopy "%EXTSRC%" "%EXTDST%\" /E /I /Y /Q >>"%OUT%\run.log" 2>&1
  ) else (
    >>"%OUT%\run.log" echo WARNING: extension not found, using plain MIPS
  )
)
where java >>"%OUT%\run.log" 2>&1
java -version >>"%OUT%\run.log" 2>&1
echo Analysis takes 5-20 minutes. Do not close this window.
call "%GHIDRA%\support\analyzeHeadless.bat" "%PROJ%" SFEXA -import "%ELF%" -overwrite -processor r5900:LE:32:default -scriptPath "%HERE%." -postScript ExportPS2Functions.java "%OUT%\sfexa_ghidra.toml" "%OUT%\sfexa_functions.csv" -analysisTimeoutPerFile 3600 -log "%OUT%\ghidra.log" -scriptlog "%OUT%\script.log" >>"%OUT%\run.log" 2>&1
>>"%OUT%\run.log" echo finished %DATE% %TIME% errorlevel=%ERRORLEVEL%
echo.
if exist "%OUT%\sfexa_functions.csv" (
  echo [OK] Done: "%OUT%\sfexa_functions.csv"
) else (
  echo [!] CSV was not created. See "%OUT%\run.log"
)
pause
