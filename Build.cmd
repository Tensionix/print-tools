@echo off
setlocal
set "PSModulePath="
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "%~dp0install\Build.ps1"
exit /b %errorlevel%
