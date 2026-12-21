@echo off
setlocal
cd /d "%~dp0"
if not exist "Service\ManagerPC.Service.exe" (
  echo Run tools\package.ps1 and open preview.cmd inside the build folder.
  pause
  exit /b 1
)
start "" "Admin\ManagerPC.Admin.exe" --preview --desktop
