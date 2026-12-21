@echo off
rem Publishes a GitHub Release with the installer and the Stream Deck plugin attached. See tools\release.ps1.
rem   release.cmd            build, review the notes, then publish after you type "publish"
rem   release.cmd -DryRun    build and write the notes only
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\release.ps1" %*
set "RESULT=%errorlevel%"
pause
exit /b %RESULT%
