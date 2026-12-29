@echo off
rem Orchestrator passes /Y for unattended cleanup. Manual calls keep the confirmation.
call "%~dp0CleanUp.cmd" %*
exit /b %errorlevel%
