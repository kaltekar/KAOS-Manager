@echo off
rem Builds the programs, the Stream Deck plugin and the installer into dist\. See tools\build.ps1.
rem   build.cmd              test, then build
rem   build.cmd -SkipTests   build only
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\build.ps1" %*
set "RESULT=%errorlevel%"
exit /b %RESULT%
