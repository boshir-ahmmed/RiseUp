@echo off
setlocal
cd /d "%~dp0"
where py >nul 2>&1
if errorlevel 1 (
    python tools\ai\run.py %*
) else (
    py -3 tools\ai\run.py %*
)
if errorlevel 1 pause
