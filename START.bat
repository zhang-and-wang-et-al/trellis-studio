@echo off
if not exist "%~dp0app\TrellisStudio.exe" (
  echo Trellis Studio ist noch nicht eingerichtet. Bitte zuerst EINRICHTEN.bat starten.
  pause
  exit /b 1
)
start "" "%~dp0app\TrellisStudio.exe"
