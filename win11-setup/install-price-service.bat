@echo off
rem IDS Price Service - install or update. Right-click -> Run as administrator,
rem signed in as the person who uses IDS Charting (the settings are per user).
setlocal
set "SRC=%~dp0IdsPriceService"
set "DEST=%ProgramFiles(x86)%\IDS Price Service"
fltmc >nul 2>&1
if errorlevel 1 (echo Please right-click and choose "Run as administrator". & pause & exit /b 1)
if not exist "%SRC%\IdsPriceService.exe" (echo The IdsPriceService folder must be next to this file. & pause & exit /b 1)
if not exist "C:\IDSWin\IdsWinV2.exe" (echo IDS Charting is not in C:\IDSWin - run setup-idswin.bat first. & pause & exit /b 1)
tasklist /fi "imagename eq IdsWinV2.exe" | find /i "IdsWinV2.exe" >nul
if not errorlevel 1 (echo Close IDS Charting first. & pause & exit /b 1)
tasklist /fi "imagename eq IdsPriceService.exe" | find /i "IdsPriceService.exe" >nul
if not errorlevel 1 (echo IDS Price Service is running: right-click its dot by the clock, choose Exit, then run this again. & pause & exit /b 1)

rem 1. Copy the program
robocopy "%SRC%" "%DEST%" /mir /njh /njs /nfl /ndl >nul
if errorlevel 8 (echo Copying to "%DEST%" failed. & pause & exit /b 1)

rem 2. Register IDS's own price server, which fetches the live prices for the charts
"C:\IDSWin\ReutersPriceServer.exe" /regserver
if errorlevel 1 (echo Registering ReutersPriceServer.exe failed: the daily prices still work, but not today's bar. Please send a photo of this. & pause)

rem 3. Point Price Tails at IDS Price Service (the old values are kept for uninstalling)
rem    and start it with Windows
"%DEST%\IdsPriceService.exe" --install
if errorlevel 1 (echo Setting up failed - see "%LOCALAPPDATA%\IDS Price Service\logs". & pause & exit /b 1)

rem 4. Start it now, as the signed-in user rather than as administrator
start "" explorer.exe "%DEST%\IdsPriceService.exe"
echo.
echo Done. The coloured dot by the clock is IDS Price Service. The first update downloads
echo the price history (10 to 20 minutes): keep IDS Charting closed until the dot turns green.
pause
