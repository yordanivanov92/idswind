@echo off
rem IDS Price Service - uninstall. Right-click -> Run as administrator, signed in as the person
rem who uses IDS Charting.
setlocal
set "DEST=%ProgramFiles(x86)%\IDS Price Service"
net session >nul 2>&1
if errorlevel 1 (echo Please right-click and choose "Run as administrator". & pause & exit /b 1)
tasklist /fi "imagename eq IdsPriceService.exe" | find /i "IdsPriceService.exe" >nul
if not errorlevel 1 (echo IDS Price Service is running: right-click its dot by the clock, choose Exit, then run this again. & pause & exit /b 1)

rem Put the old Price Tails settings back and stop starting with Windows
if exist "%DEST%\IdsPriceService.exe" (
  "%DEST%\IdsPriceService.exe" --uninstall
  if errorlevel 1 (echo Putting the old settings back failed - see "%LOCALAPPDATA%\IDS Price Service\logs". & pause & exit /b 1)
)
rmdir /s /q "%DEST%"
echo.
echo Done. The charts keep the prices already written. The price data, logs and backups stay in
echo "%LOCALAPPDATA%\IDS Price Service" - delete that folder to remove them too.
pause
