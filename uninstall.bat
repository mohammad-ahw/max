@echo off
setlocal
set "DEST=%USERPROFILE%\.gemini\config\plugins\quota-guard"
set "LNK=%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\Quota Guard.lnk"
set "DESK=%USERPROFILE%\Desktop\Quota Guard.lnk"

echo This removes Quota Guard from Antigravity, Desktop, and Windows startup.
choice /C YN /N /M "Remove it? [Y/N] "
if errorlevel 2 goto cancelled

powershell -NoProfile -ExecutionPolicy Bypass -Command "try { $cands = @((Join-Path $env:USERPROFILE '.gemini\antigravity\plugin_data\quota-guard\config.json'), (Join-Path $env:USERPROFILE '.gemini\config\plugins\quota-guard\state\config.json')); if ($env:PLUGIN_DATA) { $cands = @((Join-Path $env:PLUGIN_DATA 'config.json')) + $cands }; $cfgPath = $cands | Where-Object { Test-Path $_ } | Select-Object -First 1; if ($cfgPath) { $c = Get-Content $cfgPath -Raw -Encoding UTF8 | ConvertFrom-Json; if ($c.syncUrl -and $c.userName) { $activeEmail = ''; $stPath = Join-Path $env:USERPROFILE '.gemini\antigravity\app_storage.json'; if (Test-Path $stPath) { $st = Get-Content $stPath -Raw -Encoding UTF8 | ConvertFrom-Json; foreach ($p in @('email','userEmail','accountEmail')) { if ($st.$p) { $activeEmail = [string]$st.$p; break } } }; if (-not $activeEmail -and $c.workEmail -and ([string]$c.workEmail -notmatch '[,;\s]')) { $activeEmail = [string]$c.workEmail }; [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12; $body = @{ type = 'uninstall'; userName = [string]$c.userName; machineId = [string]$(if($c.machineId){$c.machineId}else{$env:COMPUTERNAME}); accountEmail = $activeEmail; updatedAt = (Get-Date).ToUniversalTime().ToString('o') } | ConvertTo-Json -Compress; Invoke-RestMethod -Uri ([string]$c.syncUrl).Trim() -Method Post -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($body)) -TimeoutSec 8 | Out-Null } } } catch {}" >nul 2>&1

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
