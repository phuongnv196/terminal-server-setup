# deploy-vps.ps1 - Cai TunnelServer (.NET 8) len VPS Windows
# Chay bang PowerShell Admin, o thu muc chua TunnelServer.exe (publish/win-x64/server)
# KHONG con token nua (2026-12-03): client dang ky chi can UID.
# Neu truoc day da set TUNNEL_TOKEN, script nay xoa no di.
# LUU Y: bo token nghia la ai cung dang ky duoc bat ky UID nao — dung UID kho doan.
$ErrorActionPreference = "Stop"
$InstallDir = "C:\tunnel\dotnet"
$TaskName = "TunnelDotnetServer"

Write-Host "== Cai TunnelServer (.NET 8) ==" -ForegroundColor Green
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Copy-Item (Join-Path $PSScriptRoot "TunnelServer.exe") (Join-Path $InstallDir "TunnelServer.exe") -Force
if (Test-Path (Join-Path $PSScriptRoot "appsettings.json")) {
  Copy-Item (Join-Path $PSScriptRoot "appsettings.json") (Join-Path $InstallDir "appsettings.json") -Force
}
if (Test-Path (Join-Path $PSScriptRoot "web.config")) {
  Copy-Item (Join-Path $PSScriptRoot "web.config") (Join-Path $InstallDir "web.config") -Force
}

# Xoa token cu neu co (server moi khong doc no nua)
[Environment]::SetEnvironmentVariable("TUNNEL_TOKEN", $null, "Machine")
Remove-Item (Join-Path $InstallDir "token.txt") -ErrorAction SilentlyContinue

New-NetFirewallRule -DisplayName "TunnelServer 8080" -Direction Inbound -Protocol TCP -LocalPort 8080 -Action Allow -ErrorAction SilentlyContinue | Out-Null

$action = New-ScheduledTaskAction -Execute (Join-Path $InstallDir "TunnelServer.exe") -WorkingDirectory $InstallDir
$trigger = New-ScheduledTaskTrigger -AtStartup
$settings = New-ScheduledTaskSettingsSet -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
$principal = New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest
Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Settings $settings -Principal $principal -Force | Out-Null
Start-ScheduledTask -TaskName $TaskName
Start-Sleep -Seconds 5

Write-Host ""
Write-Host "XONG. TunnelServer dang chay (khong can token)." -ForegroundColor Green
Write-Host ""
Write-Host "Buoc tiep theo:"
Write-Host " 1. DNS: *.siuteam.com -> 165.99.16.120"
Write-Host " 2. IIS: deploy TunnelServer len IIS, map domain tunnel.siuteam.com; them binding *.siuteam.com cho site tunnel (xem fix-iis-tunnel.ps1), bat WebSocket"
Write-Host " 3. Tren may client: .\TunnelClient.exe --server ws://tunnel.siuteam.com --uid khach-a-01 --port 3000"
Write-Host "    (dung wss://tunnel.siuteam.com neu muon qua HTTPS/443)"
