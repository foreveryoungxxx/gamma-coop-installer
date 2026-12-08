@echo off
cd /d "%~dp0"
set "GC_PS=%~dp0installer\gamma_coop.ps1"
set "GC_EXTRA= -Simulate"
if /i "%~1"=="console" goto :console
if not exist "%~dp0installer\webview2\Microsoft.Web.WebView2.WinForms.dll" goto :console
rem window mode: a hidden PowerShell (elevated when needed) opens the window, no console stays on screen
set "GC_VERB="
net session >nul 2>&1
if errorlevel 1 set "GC_VERB=-Verb RunAs"
powershell -NoProfile -Command "Start-Process powershell %GC_VERB% -WindowStyle Hidden -ArgumentList ('-NoProfile -ExecutionPolicy Bypass -File ' + [char]34 + $env:GC_PS + [char]34 + '%GC_EXTRA%')"
if errorlevel 1 pause
exit /b 0
:console
rem console mode (old text interface): "GAMMA Coop.bat console", or when the window files are missing
net session >nul 2>&1
if errorlevel 1 goto :needadmin
where wt >nul 2>&1
if errorlevel 1 goto :direct
if not "%WT_SESSION%"=="" goto :direct
set "V=?"
if exist "%~dp0installer\version.txt" set /p V=<"%~dp0installer\version.txt"
start "" wt.exe -w new --title "GAMMA Coop - installer %V% - simulation" powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0installer\gamma_coop.ps1" -Console -Simulate
exit /b
:direct
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0installer\gamma_coop.ps1" -Console -Simulate
exit /b
:needadmin
powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -ArgumentList 'console' -Verb RunAs"
exit /b
