@echo off
rem Installs (or updates) the app on the plugged-in Quest.
rem Usage: install-apk.bat [path\to\app.apk]
rem Default: unity\QuestMediaCenter\Builds\QuestMediaCenter.apk
setlocal
cd /d "%~dp0.."
set "APK=%~1"
if "%APK%"=="" set "APK=unity\QuestMediaCenter\Builds\QuestMediaCenter.apk"

if not exist "%APK%" (
  echo [!] APK not found: %APK%
  echo     In Unity: File ^> Build Profiles ^> Android ^> Build, save it as the path above.
  pause
  exit /b 1
)

call "%~dp0find-adb.bat"
if not defined ADB (
  echo [!] adb not found. See README.md.
  pause
  exit /b 1
)

"%ADB%" devices
echo Installing %APK% ...
"%ADB%" install -r -g "%APK%"
if errorlevel 1 (
  echo [!] Install failed. Is the headset plugged in with USB debugging allowed?
  pause
  exit /b 1
)
echo.
echo Done. In the headset: Library ^> Unknown Sources ^> Quest Media Center.
pause
