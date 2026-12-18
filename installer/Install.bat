@echo off
title Easy HKMP installer
if not exist "%~dp0files\install.ps1" (
    echo Please extract the whole zip first: right-click it and choose "Extract All".
    echo Then open the extracted folder and run Install again.
    echo.
    pause
    exit /b 1
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0files\install.ps1"
echo.
pause
