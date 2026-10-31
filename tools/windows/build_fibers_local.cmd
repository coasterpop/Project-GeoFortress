@echo off
rem The separate fiber-based EE runtime (PS2X_EE_FIBERS): same sources, out\build-clang-fibers.
call "%~dp0build_blockers_local.cmd" fibers
exit /b %errorlevel%
