param([switch]$Legacy)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
if (!$Legacy) { & "$PSScriptRoot\build-personal.ps1"; return }
Set-Location -LiteralPath $projectRoot
dotnet build TelegramControl.slnx -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
foreach ($app in @('Server', 'Admin', 'Client')) {
    dotnet publish "src/TelegramControl.$app/TelegramControl.$app.csproj" -c Release --no-build --no-restore -o "artifacts/$app" --nologo
    if ($LASTEXITCODE -ne 0) { throw "Publish $app failed" }
}
Write-Host 'Build/publish OK. Run .\scripts\run-local.ps1'
