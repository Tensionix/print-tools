@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "PSModulePath="
set "BASE_DIR=%~dp0"
cd /d "%BASE_DIR%" || exit /b 1
set "RAW=%~1"
if not defined RAW goto BUILD_APP
if /I "%RAW%"=="01" goto BUILD_APP
if /I "%RAW%"=="build_app" goto BUILD_APP
if /I "%RAW%"=="71" goto VERIFY
if /I "%RAW%"=="verify" goto VERIFY
if /I "%RAW%"=="70" goto CACHE
if /I "%RAW%"=="clean_cache" goto CACHE
echo [01] BUILD APP ^| build_app ^| Build Release, self-test and Start.exe
echo [71] VERIFY ^| verify ^| Check release files, PDFium notices and symbols
echo [70] CLEAN CACHE ^| clean_cache ^| Retire generated build files only
if /I "%RAW%"=="--help" exit /b 0
exit /b 2

:BUILD_APP
call ".\Build.cmd"
exit /b %errorlevel%

:VERIFY
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File ".\install\Verify-Release.ps1"
exit /b %errorlevel%

:CACHE
call ".\CleanUp.cmd" --build-cache /Y
exit /b %errorlevel%
