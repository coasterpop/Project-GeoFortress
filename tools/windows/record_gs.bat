@echo off
setlocal
rem Cold boot through run_current.bat on paraLLEl-GS (the backup renderer) with the GS workload recorder on.
rem The stream goes to generated\gs_streams\gs_<date>_<time>.gwl.zst; replay it offline with
rem   <build>\ps2xRuntime\gs_workload_replay.exe <stream.gwl.zst> [--dump <dir>] [--index]
set "PS2X_GS_BACKEND=parallel"
set "PS2X_NATIVE_DRAW=0"
set "PS2X_GS_RECORD=%~dp0..\..\generated\gs_streams"
if not exist "%PS2X_GS_RECORD%" mkdir "%PS2X_GS_RECORD%"
call "%~dp0run_current.bat"
