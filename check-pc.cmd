@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoProfile -NoLogo -File "%~dp0tools\device-summary.ps1"
pause
