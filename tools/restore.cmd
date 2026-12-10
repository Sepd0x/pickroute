@echo off
rem Removes the Windows Firewall rules left by Pickroute (Pickroute - ..., and the older names CS2 IP Changer - ... and
rem ServerRouteTool v9 - ..., ServerRouteTool: ... and SRTv...), and its Start with Windows task (Pickroute, and CS2 IP Changer in older copies).
rem Use it if the app is gone or won't open. Routes are temporary: a restart clears them.

fltmc >nul 2>&1
if errorlevel 1 (
  echo Run this as administrator: right-click restore.cmd and pick "Run as administrator".
  pause
  exit /b 1
)

"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -Command "$r = Get-NetFirewallRule -DisplayName 'Pickroute - *','CS2 IP Changer - *','ServerRouteTool v9*','ServerRouteTool: *','SRTv*' -ErrorAction SilentlyContinue; if ($r) { $r | Remove-NetFirewallRule; Write-Host ('Removed ' + @($r).Count + ' rule(s).') } else { Write-Host 'No Pickroute rules found.' }"

rem Start with Windows: the app's scheduled task (Autostart.TaskName and LegacyTaskName in src/Core/Autostart.cs), and nothing said when there is none.
schtasks /Query /TN "Pickroute" >nul 2>&1 && schtasks /Delete /TN "Pickroute" /F >nul 2>&1 && echo Removed the Start with Windows task.
schtasks /Query /TN "CS2 IP Changer" >nul 2>&1 && schtasks /Delete /TN "CS2 IP Changer" /F >nul 2>&1 && echo Removed the older Start with Windows task.

rem Save mobile data: a phone adapter, or a Wi-Fi adapter (the phone's hotspot; NdisPhysicalMedium 9 is Wi-Fi), that ignores its default route gets it back (and its automatic metric).
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -Command "$p = Get-NetAdapter | Where-Object { $_.InterfaceDescription -match 'Remote NDIS|RNDIS|Internet Sharing Device|Mobile USB|Android|Apple Mobile Device Ethernet|iPhone|UsbNcm' -or $_.NdisPhysicalMedium -eq 9 } | ForEach-Object { Get-NetIPInterface -InterfaceIndex $_.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue } | Where-Object IgnoreDefaultRoutes -eq 'Enabled'; if ($p) { $p | Set-NetIPInterface -AutomaticMetric Enabled -IgnoreDefaultRoutes Disabled; Write-Host 'Phone or Wi-Fi connection set back to normal.' }"

echo Restart the PC to clear any routes the app added.
pause
