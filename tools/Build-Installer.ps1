<#
.SYNOPSIS
    Publishes RegLens (self-contained) and builds the MSI installer.
.EXAMPLE
    ./tools/Build-Installer.ps1                       # x64, version from Directory.Build.props
    ./tools/Build-Installer.ps1 -Platform arm64 -Version 1.0.1
.NOTES
    Output: artifacts/installer/RegLens-<version>-<platform>.msi (unsigned; sign it with your code-signing
    certificate, for example: signtool sign /fd SHA256 /tr <timestamp-url> /td SHA256 <msi>).
#>
param(
    [ValidateSet('x64', 'arm64')] [string] $Platform = 'x64',
    [string] $Version
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not $Version) {
    [xml] $props = Get-Content (Join-Path $root 'Directory.Build.props')
    $Version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
}
$publish = Join-Path $root "artifacts/publish/win-$Platform"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

dotnet publish (Join-Path $root 'src/RegLens.App/RegLens.App.csproj') -p:PublishProfile="win-$Platform" -p:Version=$Version -nologo
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }

dotnet build (Join-Path $root 'installer/RegLens.Installer.wixproj') -t:Rebuild -c Release -p:ProductVersion=$Version -p:InstallerPlatform=$Platform -p:PublishDir="$publish\" -nologo
if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }

Get-Item (Join-Path $root "artifacts/installer/RegLens-$Version-$Platform.msi")
