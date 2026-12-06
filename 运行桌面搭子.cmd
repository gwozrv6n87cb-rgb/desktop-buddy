@echo off
setlocal
set "APP_DIR=%~dp0dist\Desktop Buddy Native"
for %%F in ("%APP_DIR%\*.exe") do (
  if exist "%%~fF" (
    start "" "%%~fF"
    exit /b 0
  )
)
echo Desktop Buddy was not found. Run scripts\build-native.ps1 first.
pause
exit /b 1
