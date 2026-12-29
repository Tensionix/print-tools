@echo off
setlocal
set "PSModulePath="
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install\CleanUp.ps1" %*
exit /b %errorlevel%
