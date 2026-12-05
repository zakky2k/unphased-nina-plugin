@echo off
setlocal
cd /d "%~dp0.." || exit /b 1
where py.exe >nul 2>nul
if errorlevel 1 (set "BENCH_PYTHON=python") else (set "BENCH_PYTHON=py -3")
%BENCH_PYTHON% -c "import sys; sys.exit(sys.version_info < (3, 11))" >nul 2>nul
if errorlevel 1 (
  echo Python 3.11 or later is required. See benchmarks\README.md.
  if "%~1"=="" pause
  exit /b 1
)
if not "%~1"=="" (
  %BENCH_PYTHON% "%~dp0lunar-atlas-benchmark.py" %*
  exit /b
)

choice /C CG /M "Run CPU only (C) or CPU and GPU (G)"
set "BENCH_CPU_ONLY="
if errorlevel 255 exit /b 1
if not errorlevel 1 exit /b 1
if errorlevel 2 goto start
if errorlevel 1 set "BENCH_CPU_ONLY=--display-cpu-only"
:start
%BENCH_PYTHON% "%~dp0lunar-atlas-benchmark.py" run --only display-modes --wait-for-idle 90 %BENCH_CPU_ONLY%
if errorlevel 1 (
  pause
  exit /b 1
)
start "" "%~dp0results\report.html"
