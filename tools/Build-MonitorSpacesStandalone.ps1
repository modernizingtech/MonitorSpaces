[CmdletBinding()]
param(
    [string]$Version = '1.0.0',
    [string]$PublishDirectory = (Join-Path $PSScriptRoot '..\artifacts\publish\monitorspaces-win-x64-1.0.0'),
    [switch]$SkipPublish
)

$ErrorActionPreference = 'Stop'
$repo = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$artifacts = [System.IO.Path]::GetFullPath((Join-Path $repo 'artifacts'))
$publish = [System.IO.Path]::GetFullPath($PublishDirectory)
$layout = [System.IO.Path]::GetFullPath((Join-Path $artifacts "standalone\MonitorSpaces-$Version-win-x64"))
$release = [System.IO.Path]::GetFullPath((Join-Path $artifacts 'release'))
$archive = [System.IO.Path]::GetFullPath((Join-Path $release "MonitorSpaces-$Version-win-x64.zip"))

$parsedVersion = $null
if (-not [version]::TryParse($Version, [ref]$parsedVersion) -or $Version.Split('.').Count -ne 3) {
    throw 'Version must be a three-part numeric product version, such as 1.0.0.'
}

foreach ($path in @($publish, $layout, $release, $archive)) {
    if (-not ($path -eq $artifacts -or $path.StartsWith(
                $artifacts + [System.IO.Path]::DirectorySeparatorChar,
                [StringComparison]::OrdinalIgnoreCase))) {
        throw "Refusing to operate outside ${artifacts}: $path"
    }
}

if (-not $SkipPublish) {
    & (Join-Path $PSScriptRoot 'Publish-MonitorSpaces.ps1') -OutputDirectory $publish
    if ($LASTEXITCODE -ne 0) { throw 'MonitorSpaces publish failed.' }
}

$engine = Join-Path $publish 'MonitorSpaces.exe'
$settings = Join-Path $publish 'Settings\MonitorSpaces.Settings.exe'
if (-not (Test-Path -LiteralPath $engine) -or -not (Test-Path -LiteralPath $settings)) {
    throw 'The complete portable publish payload was not found.'
}

if (Test-Path -LiteralPath $layout) {
    Remove-Item -LiteralPath $layout -Recurse -Force
}
[System.IO.Directory]::CreateDirectory($layout) | Out-Null
Get-ChildItem -LiteralPath $publish | Copy-Item -Destination $layout -Recurse

Copy-Item -LiteralPath (Join-Path $repo 'packaging\Standalone-README.txt') `
    -Destination (Join-Path $layout 'README.txt')

$noticeDirectory = Join-Path $layout 'NOTICES'
[System.IO.Directory]::CreateDirectory($noticeDirectory) | Out-Null
$dotnetRoot = Join-Path $artifacts '.dotnet-sdk-10.0.404'
if (-not (Test-Path -LiteralPath (Join-Path $dotnetRoot 'LICENSE.txt'))) {
    $dotnetRoot = Join-Path $repo '.dotnet'
}
$dotnetLicense = Join-Path $dotnetRoot 'LICENSE.txt'
$thirdPartyNotices = Join-Path $dotnetRoot 'ThirdPartyNotices.txt'
if (-not (Test-Path -LiteralPath $dotnetLicense) -or
    -not (Test-Path -LiteralPath $thirdPartyNotices)) {
    throw 'The Microsoft .NET redistribution license/notices were not found.'
}
Copy-Item -LiteralPath $dotnetLicense -Destination (Join-Path $noticeDirectory 'DOTNET-LICENSE.txt')
Copy-Item -LiteralPath $thirdPartyNotices -Destination (Join-Path $noticeDirectory 'DOTNET-THIRD-PARTY-NOTICES.txt')

if (Get-ChildItem -LiteralPath $layout -Filter '*.pdb' -Recurse) {
    throw 'Debug symbols must not be included in the standalone release.'
}

[System.IO.Directory]::CreateDirectory($release) | Out-Null
if (Test-Path -LiteralPath $archive) {
    Remove-Item -LiteralPath $archive -Force
}
Compress-Archive -Path (Join-Path $layout '*') -DestinationPath $archive -CompressionLevel Optimal

$hash = Get-FileHash -LiteralPath $archive -Algorithm SHA256
Write-Host "Standalone ZIP: $archive"
Write-Host "SHA-256: $($hash.Hash)"
Write-Host 'All functionality is enabled; the standalone build performs no Store entitlement or activation check.'
