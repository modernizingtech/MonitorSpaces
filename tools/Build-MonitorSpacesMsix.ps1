[CmdletBinding()]
param(
    [ValidateSet('LocalDevelopment', 'PartnerCenter')]
    [string]$Mode = 'LocalDevelopment',
    [string]$PackageVersion = '1.0.0.0',
    [string]$PublishDirectory = (Join-Path $PSScriptRoot '..\artifacts\publish\monitorspaces-win-x64-1.0.0'),
    [string]$PackageIdentityName,
    [string]$Publisher,
    [string]$CertificateThumbprint,
    [switch]$SkipPublish
)

$ErrorActionPreference = 'Stop'
$repo = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$artifacts = [System.IO.Path]::GetFullPath((Join-Path $repo 'artifacts'))
$publish = [System.IO.Path]::GetFullPath($PublishDirectory)
$layout = Join-Path $artifacts 'msix-layout'
$validation = Join-Path $artifacts 'msix-validation'
$release = Join-Path $artifacts 'release'

foreach ($path in @($publish, $layout, $validation, $release)) {
    $resolved = [System.IO.Path]::GetFullPath($path)
    if (-not $resolved.StartsWith($artifacts + [System.IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to operate outside ${artifacts}: $resolved"
    }
}

$parsedVersion = $null
if (-not [version]::TryParse($PackageVersion, [ref]$parsedVersion) -or $PackageVersion.Split('.').Count -ne 4) {
    throw 'PackageVersion must be a four-part numeric MSIX version, such as 1.0.0.0.'
}

$sdkBinRoot = 'C:\Program Files (x86)\Windows Kits\10\bin'
$sdk = Get-ChildItem -LiteralPath $sdkBinRoot -Directory |
    Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
    Sort-Object { [version]$_.Name } -Descending |
    Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'x64\makeappx.exe') } |
    Select-Object -First 1
if ($null -eq $sdk) { throw 'A Windows 10/11 SDK containing MakeAppx and SignTool is required.' }
$makeAppx = Join-Path $sdk.FullName 'x64\makeappx.exe'
$signTool = Join-Path $sdk.FullName 'x64\signtool.exe'

if ($Mode -eq 'LocalDevelopment') {
    $PackageIdentityName = 'ModernizingTech.MonitorSpaces.LocalDevelopment'
    $Publisher = 'CN=Modernizing Tech Local Development'
    $certificate = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
        Where-Object { $_.Subject -eq $Publisher -and $_.NotAfter -gt (Get-Date).AddDays(30) } |
        Sort-Object NotAfter -Descending |
        Select-Object -First 1
    if ($null -eq $certificate) {
        $certificate = New-SelfSignedCertificate `
            -Type Custom `
            -Subject $Publisher `
            -FriendlyName 'MonitorSpaces local MSIX development signing' `
            -CertStoreLocation 'Cert:\CurrentUser\My' `
            -KeyAlgorithm RSA `
            -KeyLength 3072 `
            -HashAlgorithm SHA256 `
            -KeyUsage DigitalSignature `
            -KeyExportPolicy NonExportable `
            -NotAfter (Get-Date).AddYears(3) `
            -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3')
    }

    $CertificateThumbprint = $certificate.Thumbprint
}
else {
    $missing = @()
    if ([string]::IsNullOrWhiteSpace($PackageIdentityName)) { $missing += 'PackageIdentityName' }
    if ([string]::IsNullOrWhiteSpace($Publisher)) { $missing += 'Publisher' }
    if ([string]::IsNullOrWhiteSpace($CertificateThumbprint)) { $missing += 'CertificateThumbprint' }
    if ($missing.Count -gt 0) {
        throw "PartnerCenter mode requires Partner Center/certificate values: $($missing -join ', ')."
    }

    $certificate = Get-Item -LiteralPath "Cert:\CurrentUser\My\$CertificateThumbprint" -ErrorAction Stop
    if ($certificate.Subject -ne $Publisher) {
        throw "The signing certificate subject '$($certificate.Subject)' does not match Publisher '$Publisher'."
    }
}

if (-not $SkipPublish) {
    & (Join-Path $PSScriptRoot 'Publish-MonitorSpaces.ps1') -OutputDirectory $publish
    if ($LASTEXITCODE -ne 0) { throw 'MonitorSpaces publish failed.' }
}
if (-not (Test-Path -LiteralPath (Join-Path $publish 'MonitorSpaces.exe'))) {
    throw "Published MonitorSpaces.exe was not found at $publish."
}

foreach ($directory in @($layout, $validation)) {
    if (Test-Path -LiteralPath $directory) {
        Remove-Item -LiteralPath $directory -Recurse -Force
    }
    [System.IO.Directory]::CreateDirectory($directory) | Out-Null
}
[System.IO.Directory]::CreateDirectory($release) | Out-Null

Get-ChildItem -LiteralPath $publish | Copy-Item -Destination $layout -Recurse
Get-ChildItem -LiteralPath $layout -Filter '*.pdb' -Recurse | Remove-Item -Force
Copy-Item -LiteralPath (Join-Path $repo 'packaging\Assets') -Destination (Join-Path $layout 'Assets') -Recurse

$manifestTemplate = Get-Content -LiteralPath (Join-Path $repo 'packaging\Package.appxmanifest') -Raw
$manifest = $manifestTemplate.Replace(
    '__PACKAGE_IDENTITY_NAME__',
    [Security.SecurityElement]::Escape($PackageIdentityName))
$manifest = $manifest.Replace(
    '__PACKAGE_PUBLISHER__',
    [Security.SecurityElement]::Escape($Publisher))
$manifest = $manifest.Replace(
    '__PACKAGE_VERSION__',
    [Security.SecurityElement]::Escape($PackageVersion))
if ($manifest.Contains('__PACKAGE_', [StringComparison]::Ordinal)) {
    throw 'The generated manifest contains unresolved package identity tokens.'
}
Set-Content -LiteralPath (Join-Path $layout 'AppxManifest.xml') -Value $manifest -Encoding utf8NoBOM

$suffix = if ($Mode -eq 'LocalDevelopment') { 'Local' } else { 'Store' }
$package = Join-Path $release "MonitorSpaces_${PackageVersion}_x64_${suffix}.msix"
if (Test-Path -LiteralPath $package) { Remove-Item -LiteralPath $package -Force }

& $makeAppx pack /d $layout /p $package /o
if ($LASTEXITCODE -ne 0) { throw 'MakeAppx rejected the package layout.' }

& $signTool sign /fd SHA256 /sha1 $CertificateThumbprint /s My $package
if ($LASTEXITCODE -ne 0) { throw 'SignTool could not sign the MSIX.' }

& $makeAppx unpack /p $package /d $validation /o
if ($LASTEXITCODE -ne 0) { throw 'The signed MSIX could not be unpacked for structural validation.' }

$signature = Get-AuthenticodeSignature -LiteralPath $package
if ($null -eq $signature.SignerCertificate -or $signature.SignerCertificate.Thumbprint -ne $CertificateThumbprint) {
    throw 'The resulting MSIX does not contain the expected signing certificate.'
}

$certificatePath = Join-Path $release 'MonitorSpaces-LocalDevelopment.cer'
if ($Mode -eq 'LocalDevelopment') {
    Export-Certificate -Cert $certificate -FilePath $certificatePath -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Install-MonitorSpacesLocal.ps1') -Destination $release -Force
}

$hash = Get-FileHash -LiteralPath $package -Algorithm SHA256
Write-Host "MSIX: $package"
Write-Host "SHA-256: $($hash.Hash)"
Write-Host "Identity: $PackageIdentityName"
Write-Host "Publisher: $Publisher"
if ($Mode -eq 'LocalDevelopment') {
    Write-Host "Certificate: $certificatePath"
    Write-Host 'The certificate is intentionally not trusted automatically. Use Install-MonitorSpacesLocal.ps1 -TrustDevelopmentCertificate to opt in.'
}
