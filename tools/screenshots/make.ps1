<#
.SYNOPSIS
  Regenerates docs\screenshots\*.png: the real pages rendered with demo data (tests\PitChief.Tests\Docs\ScreenshotPages.cs)
  and photographed with headless Edge. Needs Microsoft Edge. These are renders of the real UI, not captures of a running PitChief.
#>
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$work = Join-Path $env:TEMP 'pitchief-shots'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$env:PITCHIEF_SHOTS = $work
dotnet test (Join-Path $root 'tests\PitChief.Tests') --filter 'FullyQualifiedName~ScreenshotPages'
if ($LASTEXITCODE) { throw 'rendering the pages failed' }

$edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) { throw 'Microsoft Edge not found' }
$out = Join-Path $root 'docs\screenshots'
New-Item -ItemType Directory -Force $out | Out-Null
$height = @{ start = 560; live = 1500; standings = 760; telemetry = 1500; 'settings-voice' = 1320; 'voice-phrases' = 1500; 'settings-pitchief' = 700 }
$ErrorActionPreference = 'Continue'   # Edge writes harmless errors to stderr
foreach ($name in $height.Keys) {
    & $edge --headless=new --disable-gpu --hide-scrollbars --force-device-scale-factor=1 --window-size=1280,$($height[$name]) `
        --screenshot="$out\$name.png" "file:///$($work.Replace('\','/'))/$name.html" 2>&1 | Out-Null
}
Get-ChildItem $out -Filter *.png | Select-Object Name, Length
