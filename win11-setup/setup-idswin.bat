@echo off
rem IDS Charting - Windows 10/11 preparation. Run as administrator AFTER installing bde52.exe.
net session >nul 2>&1
if errorlevel 1 (echo Please right-click and choose "Run as administrator". & pause & exit /b 1)
if not exist "C:\IDSWin\IdsWinV2.exe" (echo C:\IDSWin\IdsWinV2.exe not found - copy the program folder first. & pause & exit /b 1)
reg query "HKLM\SOFTWARE\Borland\BLW32" /reg:32 >nul 2>&1
if errorlevel 1 (echo The database engine is not installed - run bde52.exe first. & pause & exit /b 1)

rem 1. Move the old 1997 BDE files aside so the installed BDE 5.2 is used
mkdir "C:\IDSWin\_old_bde" 2>nul
for %%F in (IDAPI32.DLL IDPDX32.DLL IDR20009.DLL BLW32.DLL) do if exist "C:\IDSWin\%%F" move /y "C:\IDSWin\%%F" "C:\IDSWin\_old_bde\" >nul

rem 2. Lock-file folder and write permission for normal users
mkdir "C:\IDSWin\NetDir" 2>nul
icacls "C:\IDSWin" /grant *S-1-5-32-545:(OI)(CI)M /T /Q

rem 3. Program setting required for charts to draw
reg add "HKCU\Software\Investment Data Services\Charting Software\Version 2.0" /v "Price Tails" /t REG_DWORD /d 1 /f

rem 4. BDE shared memory fix (32-bit registry view)
reg add "HKLM\SOFTWARE\Borland\Database Engine\Settings\SYSTEM\INIT" /v SHAREDMEMLOCATION /d 5BDE /f /reg:32
reg add "HKLM\SOFTWARE\Borland\Database Engine\Settings\SYSTEM\INIT" /v SHAREDMEMSIZE /d 4096 /f /reg:32

rem 5. Desktop shortcut
powershell -NoProfile -Command "$s=(New-Object -ComObject WScript.Shell).CreateShortcut([Environment]::GetFolderPath('CommonDesktopDirectory')+'\IDS Charting.lnk');$s.TargetPath='C:\IDSWin\IdsWinV2.exe';$s.WorkingDirectory='C:\IDSWin';$s.Save()"

echo.
echo Done. Now set NET DIR in BDE Administrator (README step 4), then start IDS Charting.
pause
