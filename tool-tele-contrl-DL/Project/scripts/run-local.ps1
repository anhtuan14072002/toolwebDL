param([switch]$ServerOnly, [switch]$Legacy)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
if (!$Legacy -and !$ServerOnly) { & "$PSScriptRoot\run-personal.ps1"; return }
Set-Location -LiteralPath $projectRoot
$serverExe = Join-Path $projectRoot 'artifacts\Server\TelegramControl.Server.exe'
if (!(Test-Path -LiteralPath $serverExe)) { & "$PSScriptRoot\build.ps1" }
dotnet dev-certs https --check --trust
if ($LASTEXITCODE -ne 0) { throw 'Run .\scripts\setup-local.ps1 first.' }
$dataPath = Join-Path $projectRoot 'data'
New-Item -ItemType Directory -Path $dataPath -Force | Out-Null
$ready = $false
try { $health = Invoke-RestMethod 'https://localhost:7243/health' -TimeoutSec 2; $ready = $health.app -eq 'TelegramControl' -and $health.status -eq 'ok' } catch { }
if (!$ready) {
    $server = Start-Process -FilePath $serverExe -WorkingDirectory (Split-Path $serverExe) -ArgumentList @('--DataDir', "`"$dataPath`"") -WindowStyle Hidden -RedirectStandardOutput "$dataPath\server.log" -RedirectStandardError "$dataPath\server-error.log" -PassThru
    $server.Id | Set-Content -LiteralPath "$dataPath\server.pid"
    for ($attempt = 0; $attempt -lt 40; $attempt++) {
        Start-Sleep -Milliseconds 500
        if ($server.HasExited) { throw "Server failed. See $dataPath\server-error.log and server.log" }
        try { $health = Invoke-RestMethod 'https://localhost:7243/health' -TimeoutSec 2; if ($health.app -eq 'TelegramControl' -and $health.status -eq 'ok') { $ready = $true; break } } catch { }
    }
    if (!$ready) { throw "Server not ready. See $dataPath\server.log" }
}
if (!$ServerOnly) {
    Start-Process -FilePath "$projectRoot\artifacts\Admin\TelegramControl.Admin.exe" -WorkingDirectory "$projectRoot\artifacts\Admin"
    Start-Process -FilePath "$projectRoot\artifacts\Client\TelegramControl.Client.exe" -WorkingDirectory "$projectRoot\artifacts\Client"
}
Write-Host 'Server: https://localhost:7243 | DEMO admin / DemoAdmin!2026 | staff duong,hieu,kieu / DemoStaff!2026'
Write-Host 'First login requires password change. Closing Admin/Client does not stop Server. Stop: .\scripts\stop-local.ps1'
