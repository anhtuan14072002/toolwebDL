$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
foreach ($file in Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.ps1') {
    $tokens = $null
    $parseErrors = $null
    $null = [Management.Automation.Language.Parser]::ParseFile($file.FullName, [ref]$tokens, [ref]$parseErrors)
    if ($parseErrors.Count) { throw "$($file.Name): $parseErrors" }
}
function dotnet {
    if ((Get-Location).Path -ne $projectRoot) { throw 'Wrong project working directory' }
    if ($args[-1] -ne $projectRoot) { throw 'Wrong test data root' }
    $global:LASTEXITCODE = 0
}
function Start-Process {
    param($FilePath, $WorkingDirectory)
    if ($FilePath -ne (Join-Path (Split-Path $projectRoot -Parent) 'TelegramControl.Client.exe')) { throw 'Wrong executable path' }
    if ($WorkingDirectory -ne (Split-Path $projectRoot -Parent)) { throw 'Wrong executable working directory' }
}
$previousLocation = Get-Location
try {
    Set-Location -LiteralPath (Split-Path $projectRoot -Parent)
    & "$PSScriptRoot\test.ps1"
    & "$PSScriptRoot\run-personal.ps1"
} finally { Set-Location -LiteralPath $previousLocation }
Write-Host 'PASS: script syntax, test delegation and app paths (external commands mocked).'
