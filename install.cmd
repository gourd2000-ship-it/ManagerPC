@echo off
setlocal
if not exist "%~dp0Admin\ManagerPC.Admin.exe" (
  echo Run install.cmd inside the extracted ManagerPC package.
  pause
  exit /b 1
)
start "" "%~dp0Admin\ManagerPC.Admin.exe" --register-parent
