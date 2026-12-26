@echo off
setlocal
rem Opens inbound access for RemoteDesk from the local network (Wi-Fi / LAN).
rem Double-click: it asks for administrator rights (UAC) and adds firewall rules.
rem Pass "remove" to delete the rules:  "Открыть доступ в сети.bat" remove
set "EXE=%LOCALAPPDATA%\RemoteDesk\RemoteDesk.exe"
set "RULE1=RemoteDesk Inbound"
set "RULE2=RemoteDesk Port 5566"
fltmc >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~f0' -Verb RunAs -ArgumentList '%~1'"
  exit /b
)
if /I "%~1"=="remove" goto :remove
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-NetFirewallRule -DisplayName '%RULE1%' -ErrorAction SilentlyContinue | Remove-NetFirewallRule; Get-NetFirewallRule -DisplayName '%RULE2%' -ErrorAction SilentlyContinue | Remove-NetFirewallRule; New-NetFirewallRule -DisplayName '%RULE1%' -Direction Inbound -Program '%EXE%' -Action Allow -Profile Any -RemoteAddress LocalSubnet -ErrorAction Stop | Out-Null; New-NetFirewallRule -DisplayName '%RULE2%' -Direction Inbound -Protocol TCP -LocalPort 5566 -Action Allow -Profile Any -RemoteAddress LocalSubnet -ErrorAction Stop | Out-Null; Write-Host 'Firewall rules added: RemoteDesk Inbound, RemoteDesk Port 5566 (local network only)'"
if errorlevel 1 goto :failed
echo.
echo OK: inbound access for RemoteDesk from the local network is allowed.
pause
exit /b 0
:remove
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-NetFirewallRule -DisplayName '%RULE1%' -ErrorAction SilentlyContinue | Remove-NetFirewallRule; Get-NetFirewallRule -DisplayName '%RULE2%' -ErrorAction SilentlyContinue | Remove-NetFirewallRule; Write-Host 'Firewall rules removed.'"
if errorlevel 1 goto :failed
echo.
echo OK: firewall rules removed.
pause
exit /b 0
:failed
echo.
echo Failed to change firewall rules. Close RemoteDesk if it is running and try again.
pause
exit /b 1
