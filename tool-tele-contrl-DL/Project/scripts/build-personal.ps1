param([string]$AppConfigPath = (Join-Path (Split-Path $PSScriptRoot -Parent) 'telegram-app.json'), [switch]$AllowUnconfigured,
    [string]$RestoreSource = '')
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
Set-Location -LiteralPath $projectRoot
$appConfig = $null
if (Test-Path -LiteralPath $AppConfigPath) {
    $appConfig = Get-Content -LiteralPath $AppConfigPath -Raw | ConvertFrom-Json
    $appApiId = 0
    if (![int]::TryParse([string]$appConfig.ApiId, [ref]$appApiId) -or $appApiId -le 0 -or $appConfig.ApiHash -notmatch '^[a-fA-F0-9]{32}$') { throw 'Invalid Telegram app API configuration' }
}
elseif (!$AllowUnconfigured) { throw 'Release requires preconfigured app credentials. Run configure-telegram-app.ps1 once on the publisher machine; employees never enter API ID/Hash. Use -AllowUnconfigured only for development.' }
$publishPath = Join-Path $projectRoot 'artifacts\Personal-staging'
if (![IO.Path]::GetFullPath($publishPath).StartsWith([IO.Path]::GetFullPath($projectRoot) + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Staging directory escaped project root' }
if (Test-Path -LiteralPath $publishPath) { Remove-Item -LiteralPath $publishPath -Recurse -Force }
$configArgument = if ($appConfig) { '-p:TelegramAppConfigPath=' + (Resolve-Path -LiteralPath $AppConfigPath).Path } else { '-p:TelegramAppConfigPath=' }
$restoreArguments = if ($RestoreSource) { @('--source', $RestoreSource, ('-p:RestorePackagesPath=' + $RestoreSource), '-p:NuGetAudit=false') } else { @() }
dotnet publish src/TelegramControl.Client/TelegramControl.Client.csproj -c Release -r win-x64 --self-contained true -p:RuntimeFrameworkVersion=10.0.14 -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false $configArgument @restoreArguments -o $publishPath --nologo
if ($LASTEXITCODE -ne 0) { throw 'Standalone publish failed' }
$outputPath = Join-Path (Split-Path $projectRoot -Parent) 'TelegramControl.Client.exe'
Move-Item -LiteralPath (Join-Path $publishPath 'TelegramControl.Client.exe') -Destination $outputPath -Force
Remove-Item -LiteralPath $publishPath -Recurse -Force
Write-Host "Ready: $outputPath (single executable)"
if (!$appConfig) { Write-Host 'App API keys not bundled. Tool owner must configure them once before employees can log in by QR.' }
