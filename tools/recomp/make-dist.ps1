<#
.SYNOPSIS
    Builds the self-contained distribution of the game in dist\.

.DESCRIPTION
    dist\Tubular Worlds Custom.exe            the windowed game (PART1's logos, then
                                              PART2), with the icon and no console
    dist\gamedata.bin                         the original data tree and the recompiled
                                              program images (pack.h)
    dist\musicdata.bin                        the remastered .OGG soundtrack

    The executable finds both data files beside itself, so the three files can be
    copied anywhere together and started by double-clicking the .exe; settings.ini,
    the hall of fame and the rest of the writable overlay are kept in a saves\
    directory created beside it on first use.  Delete musicdata.bin to play with the
    game's own AdLib music.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\recomp\make-dist.ps1
    powershell -ExecutionPolicy Bypass -File tools\recomp\make-dist.ps1 -NoBuild
#>
param(
    [switch]$NoBuild,
    [string]$Clang = $(if ($env:CLANG) { $env:CLANG } else { 'H:\Meine Pgoramme\MSYS2\clang64\bin\clang.exe' }),
    [string]$Python = $(if ($env:PYTHON) { $env:PYTHON } else { 'H:\Meine Pgoramme\MSYS2\clang64\bin\python.exe' })
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Push-Location $root
try {
    if (-not (Test-Path 'assets\install\PART2.EXE')) {
        throw 'the game files are missing: assets\install\PART2.EXE'
    }
    if (-not (Test-Path 're\import\part2.img')) {
        throw 're\import\part2.img is missing - run tools\ghidra\run-ghidra.ps1 -Target all'
    }
    if (-not (Test-Path $Python)) { throw "python not found: $Python" }

    if (-not $NoBuild) {
        & powershell -NoProfile -ExecutionPolicy Bypass -File 'tools\recomp\build.ps1' -Clang $Clang -Python $Python
        if ($LASTEXITCODE -ne 0) { throw 'tools\recomp\build.ps1 failed' }
    }
    if (-not (Test-Path 'build\tubular.exe')) { throw 'build\tubular.exe is missing (do not use -NoBuild yet)' }

    $dist = 'dist'
    New-Item -ItemType Directory -Force -Path $dist | Out-Null
    $exe = Join-Path $dist 'Tubular Worlds Custom.exe'
    $data = Join-Path $dist 'gamedata.bin'
    $music = Join-Path $dist 'musicdata.bin'

    # the names an earlier build of this script used
    foreach ($old in 'Tubular Worlds Custom.dat', 'Tubular Worlds Custom Music.dat') {
        $stale = Join-Path $dist $old
        if (Test-Path -LiteralPath $stale) { Remove-Item -LiteralPath $stale -Force }
    }

    Write-Host "=== $exe"
    Copy-Item -LiteralPath 'build\tubular.exe' -Destination $exe -Force

    Write-Host "=== $data"
    & $Python 'tools\recomp\make-pack.py' --out $data --install 'assets\install' --image 're\import'
    if ($LASTEXITCODE -ne 0) { throw 'make-pack.py failed (the data files)' }

    Write-Host "=== $music"
    & $Python 'tools\recomp\make-pack.py' --out $music --music 'assets\music'
    if ($LASTEXITCODE -ne 0) { throw 'make-pack.py failed (the soundtrack)' }

    Write-Host ''
    Write-Host 'dist:'
    Get-ChildItem -LiteralPath $dist -File | Sort-Object Name |
        Format-Table Name, @{ n = 'MB'; e = { '{0:N1}' -f ($_.Length / 1MB) } } -AutoSize
}
finally {
    Pop-Location
}
