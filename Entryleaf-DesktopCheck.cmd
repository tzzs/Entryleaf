@echo off
setlocal
cd /d "%~dp0" || exit /b 1
if not exist "bin\DesktopCheck\Entryleaf.DesktopCheck.exe" (
    echo Build test\desktop\Entryleaf.DesktopCheck.csproj first. See DESKTOP-CHECKS.md
    pause
    exit /b 1
)
start "" "bin\DesktopCheck\Entryleaf.DesktopCheck.exe" --video-preview
