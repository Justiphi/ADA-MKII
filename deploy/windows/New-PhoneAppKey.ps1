<#
.SYNOPSIS
    Makes the key that signs ADA's phone app. Run it once, on your own PC.

.DESCRIPTION
    Android installs an update over an app only if both were signed with the same
    key. This makes one, saves a copy in your Documents folder, and puts it on the
    clipboard in the form GitHub needs. Paste it there as a secret named
    ANDROID_SIGNING_KEY.

    Keep the saved copy private and do not lose it. Anyone who has it can make an app
    that your phone accepts as an ADA update, and without it you would have to
    uninstall ADA before installing a newer version.
#>

[CmdletBinding()]
param(
    [string] $Path = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'ADA phone app key.txt')
)

$ErrorActionPreference = 'Stop'

if (Test-Path $Path) {
    throw "There is already a key at $Path. Use that one, because the app on your phone may be signed with it."
}

$random = New-Object byte[] 24
$generator = [Security.Cryptography.RandomNumberGenerator]::Create()
$generator.GetBytes($random)
$password = -join ($random | ForEach-Object { $_.ToString('x2') })

$rsa = [Security.Cryptography.RSA]::Create()
$rsa.KeySize = 4096
$request = New-Object Security.Cryptography.X509Certificates.CertificateRequest(
    'CN=ADA', $rsa, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
$certificate = $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddDays(-1), [DateTimeOffset]::UtcNow.AddYears(30))
$store = $certificate.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $password)

$secret = "${password}:$([Convert]::ToBase64String($store))"
Set-Content -Path $Path -Value $secret -NoNewline -Encoding Ascii
Set-Clipboard -Value $secret

Write-Host 'The key is on your clipboard, and saved in:'
Write-Host "  $Path"
Write-Host ''
Write-Host 'On the page that opens, enter the name ANDROID_SIGNING_KEY, paste the key as the'
Write-Host 'secret, and press Add secret.'
Start-Process 'https://github.com/Justiphi/ADA-MKII/settings/secrets/actions/new'
