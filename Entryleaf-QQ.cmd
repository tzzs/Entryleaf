@echo off
setlocal
cd /d "%~dp0" || exit /b 1
if not exist "bin\QQ\Entryleaf.QQ.exe" (
    echo Build test\qq\Entryleaf.QQ.csproj first. See QQ.md
    pause
    exit /b 1
)
start "" "bin\QQ\Entryleaf.QQ.exe"
