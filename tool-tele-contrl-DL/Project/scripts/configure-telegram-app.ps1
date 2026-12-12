param([string]$OutputPath = (Join-Path (Split-Path $PSScriptRoot -Parent) 'telegram-app.json'))
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
Write-Host 'Publisher setup only. Obtain your application credentials from https://my.telegram.org/apps.'
$appIdText = Read-Host 'Telegram application API ID'
$applicationId = 0
if (![int]::TryParse($appIdText, [ref]$applicationId) -or $applicationId -le 0) { throw 'Invalid application API ID' }
$secureHash = Read-Host 'Telegram application API Hash (hidden)' -AsSecureString
$hashPointer = [IntPtr]::Zero
try {
    $hashPointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secureHash)
    $applicationHash = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($hashPointer)
    if ($applicationHash -notmatch '^[a-fA-F0-9]{32}$') { throw 'Invalid application API Hash' }
    @{ ApiId = $applicationId; ApiHash = $applicationHash } | ConvertTo-Json | Set-Content -LiteralPath $OutputPath -Encoding UTF8
    Write-Host 'Application configuration saved locally. Do not commit this file. Run build-personal.ps1 to package the employee app.'
} finally {
    if ($hashPointer -ne [IntPtr]::Zero) { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($hashPointer) }
    $applicationHash = $null
    $secureHash.Dispose()
}
