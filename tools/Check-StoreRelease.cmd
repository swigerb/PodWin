@echo off
setlocal
pwsh.exe -NoLogo -NoProfile -NonInteractive -File "%~dp0Invoke-StoreReleaseCheck.ps1"
set "result=%errorlevel%"
if not "%result%"=="0" echo STOP: do not tag, publish or submit. Resolve the error above first.
pause
exit /b %result%
