@echo off
rem Checks (and offers to install) the package prerequisites on this computer.
rem Runs check_prerequisites.ps1 from this folder, as administrator.

net session >nul 2>&1
if %errorlevel% neq 0 (
    echo Asking for administrator rights...
    powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0check_prerequisites.ps1"
echo.
pause
