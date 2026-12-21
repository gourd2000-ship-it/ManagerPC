@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoProfile -NoLogo -ExecutionPolicy RemoteSigned -File "%~dp0tools\device-summary.ps1"
pause
