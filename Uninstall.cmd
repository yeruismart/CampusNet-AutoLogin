@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Uninstall.ps1" %*
if errorlevel 1 (
  echo.
  echo Uninstall did not complete. Read the message above.
  pause
  exit /b 1
)
endlocal
