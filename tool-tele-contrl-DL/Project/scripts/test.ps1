param([switch]$Legacy)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
if (!$Legacy) { & "$PSScriptRoot\test-personal.ps1"; return }
Set-Location -LiteralPath $projectRoot
dotnet build TelegramControl.slnx -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
dotnet run --project tests/TelegramControl.UnitTests -c Release --no-build
if ($LASTEXITCODE -ne 0) { throw 'Unit checks failed' }
dotnet run --project tests/TelegramControl.DesktopTests -c Release --no-build -- $projectRoot
if ($LASTEXITCODE -ne 0) { throw 'WPF layout checks failed' }
dotnet run --project tests/TelegramControl.IntegrationTests -c Release --no-build -- $projectRoot
if ($LASTEXITCODE -ne 0) { throw 'Integration checks failed. See test-results/*/server.log' }
Write-Host 'All M1 checks passed. Tests use isolated SQLite databases; your data/ is unchanged.'
