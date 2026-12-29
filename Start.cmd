@echo off
setlocal
pushd "%~dp0" || exit /b 1
where node.exe >nul 2>&1
if not errorlevel 1 (
    node.exe server.mjs --open
) else if exist "%ProgramFiles%\nodejs\node.exe" (
    "%ProgramFiles%\nodejs\node.exe" server.mjs --open
) else (
    echo Node.js 22 or later is required. Download it from https://nodejs.org/
    pause
    exit /b 1
)
if errorlevel 1 pause
popd
