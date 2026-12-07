@echo off
rem Sets ADB to a working adb.exe: PATH first, then the usual install locations
rem (Android SDK, Meta Quest Developer Hub, SideQuest, Unity's bundled SDK).
set "ADB="
where adb >nul 2>nul && (set "ADB=adb" & goto :eof)

for %%P in (
  "%LOCALAPPDATA%\Android\Sdk\platform-tools\adb.exe"
  "%ProgramFiles%\Meta Quest Developer Hub\resources\bin\adb.exe"
  "%ProgramFiles%\Oculus Developer Hub\resources\bin\adb.exe"
  "%LOCALAPPDATA%\Programs\SideQuest\resources\app.asar.unpacked\build\platform-tools\adb.exe"
  "%ProgramFiles%\SideQuest\resources\app.asar.unpacked\build\platform-tools\adb.exe"
) do if exist %%P (set "ADB=%%~P" & goto :eof)

for /d %%U in ("%ProgramFiles%\Unity\Hub\Editor\*") do (
  if exist "%%U\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe" (
    set "ADB=%%U\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe"
  )
)
goto :eof
