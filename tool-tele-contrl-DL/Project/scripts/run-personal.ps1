$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
$appPath = Join-Path (Split-Path $projectRoot -Parent) 'TelegramControl.Client.exe'
if (!(Test-Path -LiteralPath $appPath)) { & "$PSScriptRoot\build-personal.ps1" }
Start-Process -FilePath $appPath -WorkingDirectory (Split-Path $appPath)
