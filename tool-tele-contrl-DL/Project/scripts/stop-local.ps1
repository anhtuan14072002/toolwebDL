$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
$pidFile = Join-Path $projectRoot 'data\server.pid'
if (Test-Path -LiteralPath $pidFile) {
    $serverProcessId = [int](Get-Content -LiteralPath $pidFile)
    $process = Get-Process -Id $serverProcessId -ErrorAction SilentlyContinue
    $expectedPath = [IO.Path]::GetFullPath((Join-Path $projectRoot 'artifacts\Server\TelegramControl.Server.exe'))
    if ($process) {
        if ($process.Path -ne $expectedPath) { throw 'PID belongs to another process. Refusing to stop.' }
        Stop-Process -Id $serverProcessId
        $process.WaitForExit()
    }
    Remove-Item -LiteralPath $pidFile
}
Write-Host 'Local Server stopped. Admin/Client windows can be closed separately.'
