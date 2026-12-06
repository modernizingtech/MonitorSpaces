[CmdletBinding()]
param(
    [string]$PackagePath = (Join-Path $PSScriptRoot 'MonitorSpaces_1.0.0.0_x64_Local.msix'),
    [string]$CertificatePath = (Join-Path $PSScriptRoot 'MonitorSpaces-LocalDevelopment.cer'),
    [switch]$TrustDevelopmentCertificate
)

$ErrorActionPreference = 'Stop'
$package = [System.IO.Path]::GetFullPath($PackagePath)
$certificateFile = [System.IO.Path]::GetFullPath($CertificatePath)
if (-not (Test-Path -LiteralPath $package)) { throw "MSIX not found: $package" }
if (-not (Test-Path -LiteralPath $certificateFile)) { throw "Certificate not found: $certificateFile" }

$certificate = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($certificateFile)
$signature = Get-AuthenticodeSignature -LiteralPath $package
if ($null -eq $signature.SignerCertificate -or $signature.SignerCertificate.Thumbprint -ne $certificate.Thumbprint) {
    throw 'The package signer does not match the supplied development certificate.'
}

$trustedPath = "Cert:\CurrentUser\TrustedPeople\$($certificate.Thumbprint)"
if (-not (Test-Path -LiteralPath $trustedPath)) {
    if (-not $TrustDevelopmentCertificate) {
        throw 'The local development certificate is not trusted. Review it, then rerun with -TrustDevelopmentCertificate to trust it for the current user.'
    }

    Import-Certificate -FilePath $certificateFile -CertStoreLocation 'Cert:\CurrentUser\TrustedPeople' | Out-Null
}

Add-AppxPackage -Path $package
Write-Host 'MonitorSpaces was installed for the current user.'
