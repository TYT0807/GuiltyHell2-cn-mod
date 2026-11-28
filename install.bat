@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"

rem  Install the Chinese translation + interface mod.
rem  This file only starts the program in .\app. Nothing else happens here.

if exist "app\runtime\python.exe" (
    "app\runtime\python.exe" -m gh2mod --home "%~dp0." install
    goto done
)

echo.
echo  ERROR: the app folder is missing or was not extracted.
echo  Unzip the whole archive first, then double-click this file again.
echo  (Do not run it from inside the zip.)
echo.

:done
pause
