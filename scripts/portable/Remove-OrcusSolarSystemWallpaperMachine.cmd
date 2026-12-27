@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Remove-OrcusSolarSystemWallpaperMachine.ps1" %*
set "code=%errorlevel%"
pause
exit /b %code%
