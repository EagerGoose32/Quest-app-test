@echo off
rem Quest Media Center: tunnel the server over USB and start it.
rem Run this every time you want to watch/listen, with the Quest plugged in.
setlocal
set "PORT=8080"
cd /d "%~dp0.."

call "%~dp0find-adb.bat"
if not defined ADB (
  echo [!] adb not found. Install Meta Quest Developer Hub or Android platform-tools,
  echo     or add Unity's SDK\platform-tools folder to PATH. See README.md.
  pause
  exit /b 1
)

where node >nul 2>nul
if errorlevel 1 (
  echo [!] Node.js not found. Install the LTS version from https://nodejs.org and reopen this window.
  pause
  exit /b 1
)

echo Using adb: %ADB%
"%ADB%" devices
"%ADB%" reverse tcp:%PORT% tcp:%PORT%
if errorlevel 1 (
  echo.
  echo [!] Could not set up the USB tunnel. Check that:
  echo     - the Quest is plugged in and awake
  echo     - you tapped "Allow" on the USB debugging prompt inside the headset
  echo     - Developer Mode is on ^(Meta Horizon phone app ^> Devices ^> Developer Mode^)
  echo     Starting the server anyway; re-run this script once the headset is connected.
  echo.
) else (
  echo USB tunnel ready: the Quest can reach this laptop at http://localhost:%PORT%
)

node server\media-server.js
pause
