@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"

rem  Undo everything install.bat did, using the copies stored in MOD-backup.

if exist "app\runtime\python.exe" (
    "app\runtime\python.exe" -m gh2mod --home "%~dp0." restore
    goto done
)

echo.
echo  ERROR: the app folder is missing or was not extracted.
echo.

:done
pause
