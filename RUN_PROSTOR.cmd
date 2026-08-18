@echo off
setlocal
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\start.ps1"
set EXIT_CODE=%ERRORLEVEL%
echo.
if not "%EXIT_CODE%"=="0" (
  echo PROSTOR did not start successfully.
  echo Run scripts\doctor.ps1 for diagnostics.
)
pause
exit /b %EXIT_CODE%
