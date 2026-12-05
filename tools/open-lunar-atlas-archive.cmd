@echo off
if exist "%~dp0python\python.exe" (
    "%~dp0python\python.exe" -E -s -B "%~dp0view-lunar-archive.py" %*
    if errorlevel 1 pause
    exit /b
)
where py.exe >nul 2>nul
if errorlevel 1 (
    python "%~dp0view-lunar-archive.py" %*
) else (
    py -3 "%~dp0view-lunar-archive.py" %*
)
if errorlevel 1 pause
