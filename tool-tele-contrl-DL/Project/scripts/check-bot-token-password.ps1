# Run with PowerShell 7 and enter the configured viewing password at the prompt.
$ErrorActionPreference = 'Stop'
$source = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '../src/TelegramControl.Client/AdminWindow.Telegram.cs')
$verifier = [regex]::Match($source, 'Convert\.FromHexString\("([0-9a-f]{32})"\),([\d_]+),HashAlgorithmName\.SHA256,32\);\s+password\.Clear\(\);\s+if\(!CryptographicOperations\.FixedTimeEquals\(hash,Convert\.FromHexString\("([0-9a-f]{64})"\)')
if (!$verifier.Success) { throw 'Bot Token password verifier was not found.' }
$salt = [Convert]::FromHexString($verifier.Groups[1].Value)
$iterations = [int]$verifier.Groups[2].Value.Replace('_', '')
$expected = $verifier.Groups[3].Value
$password = (New-Object System.Net.NetworkCredential('', (Read-Host 'Bot Token viewing password' -AsSecureString))).Password
$algorithm = [System.Security.Cryptography.HashAlgorithmName]::SHA256
$correct = [System.Security.Cryptography.Rfc2898DeriveBytes]::Pbkdf2($password, $salt, $iterations, $algorithm, 32)
$wrong = [System.Security.Cryptography.Rfc2898DeriveBytes]::Pbkdf2($password + 'x', $salt, $iterations, $algorithm, 32)
if ([Convert]::ToHexString($correct) -ne $expected -or [Convert]::ToHexString($wrong) -eq $expected) {
    throw 'Bot Token password check failed.'
}
'Bot Token password check passed.'
