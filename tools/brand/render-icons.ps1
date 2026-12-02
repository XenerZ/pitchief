<#
.SYNOPSIS
    Renders the PitChief mark (assets\brand\*.svg) to PNGs and packs assets\brand\pitchief.ico.

.DESCRIPTION
    Uses the headless Microsoft Edge already on Windows (nothing is downloaded). Every size is rendered from the SVG
    itself, not scaled down from a big PNG, so small sizes stay sharp; 16-24 px use pitchief-mark-small.svg (the wave
    only). The .ico holds PNG-compressed entries (Windows Vista and later).

    Run after changing an SVG:  powershell -ExecutionPolicy Bypass -File tools\brand\render-icons.ps1
#>
[CmdletBinding()]
param(
    [string]$Edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$brand = Resolve-Path (Join-Path $PSScriptRoot '..\..\assets\brand')
$pngFolder = Join-Path $brand 'png'
$iconSizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$bigSizes = 256, 512, 1024
$canvas = 1100   # the headless window; every render is cropped from its top-left corner

if (-not (Test-Path $Edge)) { throw "Microsoft Edge not found at $Edge" }

$work = Join-Path $env:TEMP ("pitchief-icons-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $work | Out-Null
New-Item -ItemType Directory -Force $pngFolder | Out-Null

function Render([string]$svgName, [int]$size, [string]$target) {
    $svg = Get-Content -Raw -Encoding UTF8 (Join-Path $brand $svgName)
    $html = Join-Path $work "render-$size.html"
    $shot = Join-Path $work "shot-$size.png"
    $page = '<!doctype html><html><head><meta charset="utf-8"><style>html,body{margin:0;padding:0;background:transparent;overflow:hidden}' +
            "svg{display:block;width:${size}px;height:${size}px}</style></head><body>$svg</body></html>"
    [IO.File]::WriteAllText($html, $page, (New-Object Text.UTF8Encoding $false))
    $arguments = @(
        '--headless=new', '--disable-gpu', '--hide-scrollbars', '--no-first-run', '--no-default-browser-check',
        # Quoted: Windows PowerShell joins -ArgumentList with spaces and a TEMP path may contain one ("C:\Users\Jan Kowalski").
        "--user-data-dir=`"$(Join-Path $work 'profile')`"", '--force-device-scale-factor=1',
        '--default-background-color=00000000', "--window-size=$canvas,$canvas",
        "--screenshot=`"$shot`"", ([Uri]$html).AbsoluteUri)
    $process = Start-Process -FilePath $Edge -ArgumentList $arguments -Wait -PassThru -WindowStyle Hidden
    if (-not (Test-Path $shot)) { throw "Edge made no screenshot for $size px (exit $($process.ExitCode))" }

    $full = [Drawing.Bitmap]::FromFile($shot)
    try {
        $crop = $full.Clone((New-Object Drawing.Rectangle 0, 0, $size, $size), [Drawing.Imaging.PixelFormat]::Format32bppArgb)
        try { $crop.Save($target, [Drawing.Imaging.ImageFormat]::Png) } finally { $crop.Dispose() }
    }
    finally { $full.Dispose() }
}

try {
    $entries = @()
    foreach ($size in $iconSizes) {
        $svgName = if ($size -le 24) { 'pitchief-mark-small.svg' } else { 'pitchief-mark.svg' }
        $png = Join-Path $work "icon-$size.png"
        Render $svgName $size $png
        $entries += [pscustomobject]@{ Size = $size; Bytes = [IO.File]::ReadAllBytes($png) }
    }
    foreach ($size in $bigSizes) {
        Render 'pitchief-mark.svg' $size (Join-Path $pngFolder "pitchief-$size.png")
    }

    # ICONDIR, then one ICONDIRENTRY per image, then the PNG data.
    $stream = New-Object IO.MemoryStream
    $writer = New-Object IO.BinaryWriter $stream
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$entries.Count)
    $offset = 6 + 16 * $entries.Count
    foreach ($e in $entries) {
        $dim = if ($e.Size -ge 256) { 0 } else { $e.Size }
        $writer.Write([byte]$dim); $writer.Write([byte]$dim)
        $writer.Write([byte]0); $writer.Write([byte]0)
        $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([uint32]$e.Bytes.Length); $writer.Write([uint32]$offset)
        $offset += $e.Bytes.Length
    }
    foreach ($e in $entries) { $writer.Write($e.Bytes) }
    $writer.Flush()
    [IO.File]::WriteAllBytes((Join-Path $brand 'pitchief.ico'), $stream.ToArray())
    $writer.Dispose()

    Write-Host "pitchief.ico: $($iconSizes -join ', ') px; png: $($bigSizes -join ', ') px"
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
