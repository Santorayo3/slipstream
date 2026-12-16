<#
.SYNOPSIS
    Downloads the MIT-licensed General MIDI SoundFont the runtime music player renders the
    original .HMP sequences with (docs/formats/hmp.md).

.DESCRIPTION
    MuseScore_General.sf2 is the bank MeltySynth loads (the synthesizer has no SF3/Ogg support
    and no modulators, so a plain 16-bit SF2 is what it can use).  It is 206 MiB - too big for
    the repository, so .gitignore keeps the .sf2 out and this script fetches it into
    Slipstream 5000/Assets/StreamingAssets/Music, where the player reads it at runtime
    (Application.streamingAssetsPath).  The licence, readme, changelog and sample-source table
    next to it are tracked; the script refreshes them as well.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\fetch-soundfont.ps1
#>
param(
    [string]$Destination = '',
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Destination) { $Destination = Join-Path $root 'Slipstream 5000\Assets\StreamingAssets\Music' }
$source = 'https://ftp.osuosl.org/pub/musescore/soundfont/MuseScore_General'

New-Item -ItemType Directory -Force -Path $Destination | Out-Null

$files = @(
    'MuseScore_General_License.md',
    'MuseScore_General_Readme.md',
    'MuseScore_General_Changelog.md',
    'MuseScore_General_Sample_Sources.csv',
    'VERSION',
    'MuseScore_General.sf2'
)

foreach ($name in $files) {
    $path = Join-Path $Destination $name
    $big = $name.EndsWith('.sf2')
    if ((Test-Path $path) -and -not $Force) {
        $size = (Get-Item $path).Length
        if (-not $big -or $size -eq 215614036) {
            Write-Host "have    $name ($size bytes)"
            continue
        }
    }
    Write-Host "fetch   $name"
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    & curl.exe -s -L --fail -o $path "$source/$name"
    if ($LASTEXITCODE -ne 0) { throw "download of $name failed (curl exit $LASTEXITCODE)" }
    $sw.Stop()
    Write-Host ("got     {0} ({1:N0} bytes, {2:N1} s)" -f $name, (Get-Item $path).Length, $sw.Elapsed.TotalSeconds)
}

$sf2 = Join-Path $Destination 'MuseScore_General.sf2'
$head = [System.IO.File]::ReadAllBytes($sf2)
if ([System.Text.Encoding]::ASCII.GetString($head, 0, 4) -ne 'RIFF') {
    throw "$sf2 is not a SoundFont (no RIFF header)"
}
Write-Host "soundfont ready: $sf2"
