$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
dotnet --version
if ($LASTEXITCODE -ne 0) { throw 'Install .NET 10 SDK first.' }
dotnet dev-certs https --trust
if ($LASTEXITCODE -ne 0) { throw 'HTTPS certificate trust failed.' }
Write-Host 'HTTPS localhost ready. Run .\scripts\build.ps1 then .\scripts\run-local.ps1'
