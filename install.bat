@echo off
setlocal
set "SRC=%~dp0plugin"
set "DEST=%USERPROFILE%\.gemini\config\plugins\quota-guard"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

if not exist "%SRC%\hooks.json" goto incomplete
if not exist "%SRC%\QuotaGuardHook.cs" goto incomplete
if not exist "%SRC%\QuotaGuard.cs" goto incomplete
if not exist "%SRC%\AlertCard.xaml" goto incomplete
if not exist "%SRC%\DashboardWindow.xaml" goto incomplete
if not exist "%CSC%" goto nocsc

if not exist "%USERPROFILE%\.gemini\config\plugins" mkdir "%USERPROFILE%\.gemini\config\plugins"
if not exist "%DEST%" mkdir "%DEST%"

for %%F in (Vazirmatn-Regular.ttf Vazirmatn-SemiBold.ttf Vazirmatn-Bold.ttf OFL.txt) do if not exist "%SRC%\fonts\%%F" goto incomplete
if not exist "%DEST%\fonts" mkdir "%DEST%\fonts"
for %%F in (Vazirmatn-Regular.ttf Vazirmatn-SemiBold.ttf Vazirmatn-Bold.ttf OFL.txt) do (
    copy /Y "%SRC%\fonts\%%F" "%DEST%\fonts\%%F" >nul
    if errorlevel 1 goto replacefail
)

for %%I in ("%CSC%") do set "FW=%%~dpI"
set "ICONFLAG="
if exist "%SRC%\maks.ico" set "ICONFLAG=/win32icon:"%SRC%\maks.ico""
"%CSC%" /nologo %ICONFLAG% /resource:"%SRC%\AlertCard.xaml",AlertCard.xaml /resource:"%SRC%\DashboardWindow.xaml",DashboardWindow.xaml /target:winexe /codepage:65001 /lib:"%FW%WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /out:"%DEST%\QuotaGuard.next.exe" "%SRC%\QuotaGuard.cs"
if errorlevel 1 goto compilefail

"%CSC%" /nologo /target:exe /codepage:65001 /r:System.Web.Extensions.dll /out:"%DEST%\QuotaGuardHook.next.exe" "%SRC%\QuotaGuardHook.cs"
if errorlevel 1 goto compilefail

taskkill /IM QuotaGuard.exe /F >nul 2>&1
move /Y "%DEST%\QuotaGuard.next.exe" "%DEST%\QuotaGuard.exe" >nul
if errorlevel 1 goto replacefail
move /Y "%DEST%\QuotaGuardHook.next.exe" "%DEST%\QuotaGuardHook.exe" >nul
if errorlevel 1 goto replacefail

copy /Y "%SRC%\plugin.json" "%DEST%\plugin.json" >nul
copy /Y "%SRC%\hooks.json" "%DEST%\hooks.json" >nul
if exist "%SRC%\quota-guard.ps1" copy /Y "%SRC%\quota-guard.ps1" "%DEST%\quota-guard.ps1" >nul
if exist "%~dp0google-apps-script\Code.gs" copy /Y "%~dp0google-apps-script\Code.gs" "%DEST%\Code.gs" >nul

powershell -NoProfile -ExecutionPolicy Bypass -Command "$ws=New-Object -ComObject WScript.Shell; $s=$ws.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Startup')) 'Quota Guard.lnk')); $s.TargetPath='%DEST%\QuotaGuard.exe'; $s.WorkingDirectory='%DEST%'; $s.WindowStyle=7; $s.Description='Quota Guard'; $s.Save(); $d=$ws.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Desktop')) 'Quota Guard.lnk')); $d.TargetPath='%DEST%\QuotaGuard.exe'; $d.Arguments='--show'; $d.WorkingDirectory='%DEST%'; $d.Description='Quota Guard Dashboard'; $d.Save()"

start "" "%DEST%\QuotaGuard.exe"

echo.
echo Quota Guard installed.
echo A Windows window will show the warning. Quit Antigravity completely, then open it again.
echo.
pause
exit /b 0

:incomplete
echo Quota Guard package is incomplete.
pause
exit /b 1

:nocsc
echo .NET Framework compiler was not found.
pause
exit /b 1

:compilefail
echo Quota Guard could not be built.
pause
exit /b 1

:replacefail
echo Could not replace the running Quota Guard app. Close it and retry.
pause
exit /b 1
