@echo off
setlocal
pushd "%~dp0.." || exit /b 1
if not defined UNPHASED_BENCHMARK_RUNTIME set "UNPHASED_BENCHMARK_RUNTIME=%LOCALAPPDATA%\Unphased\benchmark-runtime"
if exist "%UNPHASED_BENCHMARK_RUNTIME%\dotnet\dotnet.exe" (
  set "DOTNET_ROOT=%UNPHASED_BENCHMARK_RUNTIME%\dotnet"
  set "PATH=%UNPHASED_BENCHMARK_RUNTIME%\dotnet;%PATH%"
)
if exist "%UNPHASED_BENCHMARK_RUNTIME%\python\python.exe" (
  set BENCH_PYTHON="%UNPHASED_BENCHMARK_RUNTIME%\python\python.exe"
  goto check_python
)
where py.exe >nul 2>nul
if errorlevel 1 (set "BENCH_PYTHON=python") else (set "BENCH_PYTHON=py -3")
:check_python
%BENCH_PYTHON% -B -c "import sys; sys.exit(sys.version_info < (3, 11))" >nul 2>nul
if errorlevel 1 goto python_missing
if "%~1"=="" goto interactive
%BENCH_PYTHON% -B "%~dp0lunar-atlas-benchmark.py" %*
set "BENCH_RESULT=%ERRORLEVEL%"
goto finish

:interactive
set "BENCH_CPU_ONLY="
set "BENCH_RESULT=1"
choice /C CG /M "Run CPU only (C) or CPU and GPU (G)"
if errorlevel 255 goto finish
if not errorlevel 1 goto finish
if errorlevel 2 goto start
if errorlevel 1 set "BENCH_CPU_ONLY=--display-cpu-only"
:start
%BENCH_PYTHON% -B "%~dp0lunar-atlas-benchmark.py" run --only display-modes --wait-for-idle 90 %BENCH_CPU_ONLY%
set "BENCH_RESULT=%ERRORLEVEL%"
if "%BENCH_RESULT%"=="0" if exist "%~dp0results\report.html" start "" "%~dp0results\report.html"
if not "%BENCH_RESULT%"=="0" pause
goto finish

:python_missing
echo Python 3.11 or later is required. See benchmarks\README.md.
set "BENCH_RESULT=1"
if "%~1"=="" pause

:finish
popd
exit /b %BENCH_RESULT%
