@echo off
setlocal
cd /d "%~dp0" || exit /b 1
if not exist "bin\Partner\Kdbx\net10.0-windows\partner\GardenDesk.exe" (
    echo Please run pwsh -NoProfile -File .\check-partner.ps1 first.
    pause
    exit /b 1
)
pwsh -NoProfile -File .\check-partner.ps1 -Mode demo -NoBuild
if errorlevel 1 pause
