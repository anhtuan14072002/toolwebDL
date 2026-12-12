$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
Set-Location -LiteralPath $projectRoot
dotnet run --project tests/TelegramControl.PersonalTests -c Release -- $projectRoot
if ($LASTEXITCODE -ne 0) { throw 'Standalone checks failed' }
