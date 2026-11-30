@echo off
cd /d "%~dp0"
net session >nul 2>&1
if errorlevel 1 goto :needadmin
where wt >nul 2>&1
if errorlevel 1 goto :direct
if not "%WT_SESSION%"=="" goto :direct
set "V=?"
if exist "%~dp0installer\version.txt" set /p V=<"%~dp0installer\version.txt"
start "" wt.exe -w new --title "GAMMA Coop - installer %V% - simulation" powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0installer\gamma_coop.ps1" -Simulate
exit /b
:direct
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0installer\gamma_coop.ps1" -Simulate
exit /b
:needadmin
powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
exit /b
