<#
.SYNOPSIS
  Builds artifacts\PitChief-Setup-<version>.exe (self-contained, so the target needs no .NET) and prints its SHA-256.
.PARAMETER Release
  Also creates the GitHub release v<version> with the setup attached (needs `gh auth login`; the tag must not exist yet).
#>
param([switch]$Release)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$publish = Join-Path $root 'artifacts\publish'
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

dotnet publish (Join-Path $root 'src\PitChief.Host\PitChief.Host.csproj') -c Release -r win-x64 --self-contained -o $publish
if ($LASTEXITCODE) { throw 'dotnet publish failed' }

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found: winget install JRSoftware.InnoSetup' }
& $iscc "/DAppVersion=$version" "/DSourceDir=$publish" (Join-Path $PSScriptRoot 'PitChief.iss')
if ($LASTEXITCODE) { throw 'ISCC failed' }

$setup = Join-Path $root "artifacts\PitChief-Setup-$version.exe"
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash
"$setup`nSHA-256 $hash"

if ($Release) {
    gh release create "v$version" $setup --title "PitChief $version" --generate-notes
    if ($LASTEXITCODE) { throw 'gh release create failed' }
}
