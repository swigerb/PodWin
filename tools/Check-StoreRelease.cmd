@echo off
setlocal
title PodWin - Microsoft Store release
set "checkout=%~dp0.."
if exist "%~dp0PodWin\.git" set "checkout=%~dp0PodWin"
pwsh.exe -NoLogo -NoProfile -NonInteractive -File "%~dp0Invoke-StoreReleaseCheck.ps1" -Checkout "%checkout%" -CommandWindow
set "result=%errorlevel%"
if not "%result%"=="0" (
    echo.
    echo STOP: do not tag, publish or submit. Resolve the error above first.
    pause
)
exit /b %result%
