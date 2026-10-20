@echo off
rem Builds EVE-ALT-Preview.exe from Main.ahk with Ahk2Exe.
rem Name, version, icons and metadata come from the ;@Ahk2Exe-* directives in Main.ahk.
rem Override tool locations with the AHK2EXE and AHK_BASE environment variables.
setlocal
cd /d "%~dp0"

if not defined AHK2EXE set "AHK2EXE=%ProgramFiles%\AutoHotkey\Compiler\Ahk2Exe.exe"
if not defined AHK_BASE set "AHK_BASE=%ProgramFiles%\AutoHotkey\v2\AutoHotkey64.exe"

if not exist "%AHK2EXE%" (
    echo Ahk2Exe not found at "%AHK2EXE%".
    echo Install it from AutoHotkey Dash ^(Compile^) or set AHK2EXE to Ahk2Exe.exe.
    goto :fail
)
if not exist "%AHK_BASE%" (
    echo AutoHotkey v2 base not found at "%AHK_BASE%".
    echo Install AutoHotkey v2 or set AHK_BASE to AutoHotkey64.exe.
    goto :fail
)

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
