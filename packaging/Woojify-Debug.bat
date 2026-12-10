@echo off
title Woojify - debug console
echo Starting Woojify with console logging...
echo.
echo If Woojify does not start, any error will appear below and in:
echo   %APPDATA%\Woojify\crash.txt
echo   %APPDATA%\Woojify\woojify.log
echo.
"%~dp0Woojify.exe" --console
echo.
echo Woojify exited (code %ERRORLEVEL%). Press a key to close this window.
pause >nul
