<#
.SYNOPSIS
  Builds a DEV copy of PitChief next to the installed one, to try changes before they are released.
.DESCRIPTION
  Publishes (self-contained, like the installer) to %LOCALAPPDATA%\Programs\PitChief-Dev, writes the PitChief.dev marker
  (AppPaths.IsDev: own settings/sessions/logs in %APPDATA%\PitChief-Dev, own single-instance lock, no self-update, a DEV
  badge) and puts a "PitChief DEV" shortcut on the Desktop. The installed PitChief is not touched. Does not start it.
  Close the DEV app before building again.
#>
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$target = Join-Path $env:LOCALAPPDATA 'Programs\PitChief-Dev'

$running = Get-Process PitChief -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($target, 'OrdinalIgnoreCase') }
if ($running) { throw 'PitChief DEV is running: close it first.' }

dotnet publish (Join-Path $root 'src\PitChief.Host\PitChief.Host.csproj') -c Release -r win-x64 --self-contained -o $target
if ($LASTEXITCODE) { throw 'dotnet publish failed' }
New-Item -ItemType File -Force -Path (Join-Path $target 'PitChief.dev') | Out-Null

$lnk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'PitChief DEV.lnk'
$shell = New-Object -ComObject WScript.Shell
$s = $shell.CreateShortcut($lnk)
$s.TargetPath = Join-Path $target 'PitChief.exe'
$s.WorkingDirectory = $target
$s.Save()
"DEV build: $target`nShortcut: $lnk"
