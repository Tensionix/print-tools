@echo off
if "%~1"=="" (
  dotnet "%~dp0App\AudionPrintTools.dll" help
  exit /b 2
)
dotnet "%~dp0App\AudionPrintTools.dll" %*
exit /b %errorlevel%
