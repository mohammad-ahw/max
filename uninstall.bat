@echo off
setlocal
set "DEST=%USERPROFILE%\.gemini\config\plugins\quota-guard"
set "LNK=%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\Quota Guard.lnk"
set "DESK=%USERPROFILE%\Desktop\Quota Guard.lnk"

echo This removes Quota Guard from Antigravity, Desktop, and Windows startup.
choice /C YN /N /M "Remove it? [Y/N] "
if errorlevel 2 goto cancelled

taskkill /IM QuotaGuard.exe /F >nul 2>&1
if exist "%LNK%" del /F /Q "%LNK%"
if exist "%DESK%" del /F /Q "%DESK%"
powershell -NoProfile -ExecutionPolicy Bypass -Command "$d=Join-Path ([Environment]::GetFolderPath('Desktop')) 'Quota Guard.lnk'; if(Test-Path -LiteralPath $d){ Remove-Item -LiteralPath $d -Force -ErrorAction SilentlyContinue }" >nul 2>&1
if not exist "%DEST%" (
  echo Quota Guard is not installed.
  pause
  exit /b 0
)

rmdir /S /Q "%DEST%"
echo Quota Guard removed. Quit Antigravity and open it again.
pause
exit /b 0

:cancelled
echo Cancelled.
pause
exit /b 0
