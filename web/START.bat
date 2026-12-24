@echo off
title Truck dash
cd /d "%~dp0"
where node >nul 2>nul
if errorlevel 1 (
  echo Truck dash needs Node.js. Install the LTS version from https://nodejs.org then run this again.
  pause
  exit /b 1
)
node bridge.js
pause
