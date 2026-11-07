@echo off
setlocal
rem Cold boot through run_current.bat with the native hardware GS renderer (notes/native_hw_renderer.md)
rem instead of paraLLEl-GS. Same 16:9 side expansion and sharp scanout (anti_blur / circuit plan) as the
rem paraLLEl-GS path; falls back to paraLLEl-GS without a suitable Vulkan device.
set "PS2X_GS_BACKEND=native"
call "%~dp0run_current.bat"
