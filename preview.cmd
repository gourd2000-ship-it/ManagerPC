@echo off
setlocal
cd /d "%~dp0"
if not exist "Service\ManagerPC.Service.exe" (
  echo Run tools\package.ps1 and open preview.cmd inside the build folder.
  pause
  exit /b 1
)
start "ManagerPC preview" /min "Service\ManagerPC.Service.exe" --preview
timeout /t 2 /nobreak >nul
start "" "Admin\ManagerPC.Admin.exe" --preview
start "" "Agent\ManagerPC.Agent.exe" --preview
