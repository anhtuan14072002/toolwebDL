$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
& "$PSScriptRoot\stop-local.ps1"
$probe = New-Object Net.Sockets.TcpClient
try {
    $connectionAttempt = $probe.ConnectAsync('localhost', 7243)
    try { $null = $connectionAttempt.Wait(500) } catch { }
    if ($probe.Connected) { throw 'Port 7243 is still in use. Stop any manually started Server before resetting the database.' }
} finally { $probe.Dispose() }
$dataPath = [IO.Path]::GetFullPath((Join-Path $projectRoot 'data'))
$workspacePath = [IO.Path]::GetFullPath($projectRoot).TrimEnd('\')
if ($dataPath -ne "$workspacePath\data") { throw 'Unexpected data path; refusing reset.' }
if (Test-Path -LiteralPath $dataPath) {
    $backupPath = "$dataPath-backup-$(Get-Date -Format 'yyyyMMdd-HHmmss')-$([guid]::NewGuid().ToString('N').Substring(0,6))"
    Move-Item -LiteralPath $dataPath -Destination $backupPath
    Write-Host "Previous database/logs preserved: $backupPath"
}
Write-Host 'Run .\scripts\run-local.ps1 to seed a fresh DEMO. Close existing desktop windows and sign in again.'
