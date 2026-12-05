@echo off
where py.exe >nul 2>nul
if errorlevel 1 (
    python "%~dp0view-lunar-archive.py" %*
) else (
    py -3 "%~dp0view-lunar-archive.py" %*
)
if errorlevel 1 pause
