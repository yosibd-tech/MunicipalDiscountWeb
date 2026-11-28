@echo off
rem Pushes the three repositories to GitHub (guide "2 - Updating the system", section 2).
rem Double-click it, or run it from PowerShell / cmd. A repository with nothing
rem new answers "Everything up-to-date", which is fine.

setlocal EnableDelayedExpansion
chcp 65001 >nul
set REPOS=C:\Users\User\source\repos
set FAILED=

for %%R in (MonicipalYBD MunicipalDiscount MunicipalDiscountWeb) do (
    echo.
    echo ===== %%R =====
    git -c core.quotepath=false -C "%REPOS%\%%R" status --short
    git -C "%REPOS%\%%R" push
    if errorlevel 1 set FAILED=!FAILED! %%R
)

echo.
if defined FAILED (
    echo *** Push FAILED for:%FAILED%
    echo     If GitHub asked you to sign in, sign in and run this file again.
) else (
    echo All three repositories were pushed.
)
echo.
pause
