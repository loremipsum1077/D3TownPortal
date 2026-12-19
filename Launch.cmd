@echo off
cd /d "%~dp0"
python portal.py
if errorlevel 1 (
  echo Install Python 3.10 or newer with Tcl/Tk and add Python to PATH.
  pause
)
