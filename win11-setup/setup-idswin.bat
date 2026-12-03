@echo off
rem IDS Charting - Windows 10/11 preparation. Run as administrator.
net session >nul 2>&1 || (echo Please right-click and "Run as administrator". & pause & exit /b 1)
if not exist "C:\IDSWin\IdsWinV2.exe" (echo C:\IDSWin\IdsWinV2.exe not found - copy the program folder first. & pause & exit /b 1)

mkdir "C:\IDSWin\NetDir" 2>nul
icacls "C:\IDSWin" /grant *S-1-5-32-545:(OI)(CI)M /T /Q

rem BDE shared memory fix (32-bit registry view)
reg add "HKLM\SOFTWARE\Borland\Database Engine\Settings\SYSTEM\INIT" /v SHAREDMEMLOCATION /d 5BDE /f /reg:32
reg add "HKLM\SOFTWARE\Borland\Database Engine\Settings\SYSTEM\INIT" /v SHAREDMEMSIZE /d 4096 /f /reg:32

powershell -NoProfile -Command "$s=(New-Object -ComObject WScript.Shell).CreateShortcut([Environment]::GetFolderPath('CommonDesktopDirectory')+'\IDS Charting.lnk');$s.TargetPath='C:\IDSWin\IdsWinV2.exe';$s.WorkingDirectory='C:\IDSWin';$s.Save()"

reg query "HKLM\SOFTWARE\Borland\BLW32" /reg:32 >nul 2>&1 || echo WARNING: BDE language drivers not registered - install BDE 5.2 (README step 2).
echo Done. Now set NET DIR in BDE Administrator (README step 4).
pause
