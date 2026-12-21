@echo off
setlocal
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\update.ps1"
if errorlevel 1 (
  pause
  exit /b 1
)
start "" "%ProgramFiles%\ManagerPC\Admin\ManagerPC.Admin.exe"
