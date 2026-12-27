@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Restore-Desktop.ps1" %*
pause
