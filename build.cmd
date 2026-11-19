@echo off
rem Builds EVE-ALT-Preview.exe from Main.ahk with Ahk2Exe.
rem Name, version, icons and metadata come from the ;@Ahk2Exe-* directives in Main.ahk.
rem Uses the pinned AutoHotkey and Ahk2Exe in .tools\, fetching them first with
rem tools\get-build-tools.ps1 when they're missing. Set the AHK2EXE and AHK_BASE environment
rem variables to use other copies instead.
setlocal
cd /d "%~dp0"

if not defined AHK2EXE set "AHK2EXE=%~dp0.tools\Ahk2Exe\Ahk2Exe.exe"
if not defined AHK_BASE set "AHK_BASE=%~dp0.tools\AutoHotkey\AutoHotkey64.exe"

if not exist "%AHK2EXE%" goto :fetch
if not exist "%AHK_BASE%" goto :fetch
goto :build

:fetch
echo Build tools not found. Fetching them into .tools\ ...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\get-build-tools.ps1"
if errorlevel 1 goto :fail
if not exist "%AHK2EXE%" (
    echo Ahk2Exe not found at "%AHK2EXE%".
    goto :fail
)
if not exist "%AHK_BASE%" (
    echo AutoHotkey v2 base not found at "%AHK_BASE%".
    goto :fail
)

:build
"%AHK2EXE%" /in "%~dp0Main.ahk" /base "%AHK_BASE%" /silent verbose
if errorlevel 1 goto :fail

echo.
echo Built "%~dp0EVE-ALT-Preview.exe"
if "%~1"=="" pause
exit /b 0

:fail
echo.
echo Build failed.
if "%~1"=="" pause
exit /b 1
