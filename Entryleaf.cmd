@echo off
cd /d "%~dp0" || exit /b 1
setlocal
set "app=%~dp0bin\Release\Kdbx\net10.0-windows"
for %%F in (Entryleaf.exe Entryleaf.dll Entryleaf.Vault.exe) do (
    if not exist "%app%\%%F" (
        echo Build Entryleaf first. See README.md.
        pause
        exit /b 1
    )
)
start "" "%app%\Entryleaf.exe"
