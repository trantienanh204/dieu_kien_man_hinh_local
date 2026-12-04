@echo off
if not exist "%~dp0bin\NexLink.exe" (
  call "%~dp0build.bat"
  if errorlevel 1 exit /b 1
)
start "" "%~dp0bin\NexLink.exe" %*
