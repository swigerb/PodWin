@echo off
setlocal
title PodWin - Microsoft Store release
pwsh.exe -NoLogo -NoProfile -NonInteractive -File "%~dp0Invoke-StoreReleaseCheck.ps1" -CommandWindow
set "result=%errorlevel%"
if not "%result%"=="0" (
    echo.
    echo STOP: do not tag, publish or submit. Resolve the error above first.
    pause
)
exit /b %result%
