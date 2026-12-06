[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$RuntimeIdentifier = 'win-x64',
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\artifacts\publish\monitorspaces-win-x64-1.0.0')
)

$ErrorActionPreference = 'Stop'
$repo = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$dotnet = Join-Path $repo 'artifacts\.dotnet-sdk-10.0.404\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) {
    $dotnet = Join-Path $repo '.dotnet\dotnet.exe'
}
if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet' }
$output = [System.IO.Path]::GetFullPath($OutputDirectory)
$settingsOutput = Join-Path $output 'Settings'
$artifactsRoot = [System.IO.Path]::GetFullPath((Join-Path $repo 'artifacts'))
if (-not $output.StartsWith($artifactsRoot + [System.IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw "OutputDirectory must resolve beneath $artifactsRoot."
}

& (Join-Path $PSScriptRoot 'Generate-BrandAssets.ps1')

if (Test-Path -LiteralPath $output) {
    Remove-Item -LiteralPath $output -Recurse -Force
}
[System.IO.Directory]::CreateDirectory($output) | Out-Null
[System.IO.Directory]::CreateDirectory($settingsOutput) | Out-Null

& $dotnet publish (Join-Path $repo 'src\MonitorSpaces.App\MonitorSpaces.App.csproj') `
    -c $Configuration -r $RuntimeIdentifier --self-contained true -p:PublishAot=true `
    -p:DebugType=None -p:DebugSymbols=false -o $output
if ($LASTEXITCODE -ne 0) { throw 'Native AOT engine publish failed.' }

& $dotnet publish (Join-Path $repo 'src\MonitorSpaces.Settings\MonitorSpaces.Settings.csproj') `
    -c $Configuration -r $RuntimeIdentifier --self-contained true -p:PublishSingleFile=true `
    -p:DebugType=None -p:DebugSymbols=false -o $settingsOutput
if ($LASTEXITCODE -ne 0) { throw 'Settings UI publish failed.' }

$packageRoot = Join-Path $repo 'artifacts\package-layout-1.0.0'
if (Test-Path -LiteralPath $packageRoot) {
    Remove-Item -LiteralPath $packageRoot -Recurse -Force
}
Copy-Item -LiteralPath $output -Destination $packageRoot -Recurse
Copy-Item -LiteralPath (Join-Path $repo 'packaging\Package.appxmanifest') -Destination (Join-Path $packageRoot 'AppxManifest.xml')
Copy-Item -LiteralPath (Join-Path $repo 'packaging\Assets') -Destination (Join-Path $packageRoot 'Assets') -Recurse

Write-Host "MonitorSpaces release: $output"
Write-Host "MSIX layout: $packageRoot"
