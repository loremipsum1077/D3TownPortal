@echo off
cd /d "%~dp0"
if exist "dist\D3TownPortal.exe" (
  start "" "dist\D3TownPortal.exe"
) else (
  echo The desktop app is not built. See README.md for packaging instructions.
  pause
)
