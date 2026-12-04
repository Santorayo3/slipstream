<#
.SYNOPSIS
    Builds the oracle: the original MZ image executed by the interpreter, on exactly the
    same runtime (memory, ports, DOS/BIOS, VGA, OPL, clock, input) as the recompiled build.

.DESCRIPTION
      build\part1-oracle.exe   PART1 executed from re\import\part1.img
      build\part2-oracle.exe   PART2 executed from re\import\part2.img

    The command line is the headless frontend's, so a run can be repeated on both sides:

      build\part2.exe        re\import\part2.img re\import\part2.layout.txt --frames N ...
      build\part2-oracle.exe re\import\part2.img re\import\part2.layout.txt --frames N ...

    Every difference in the resulting machine state is a translation/analysis bug by
    construction, because both binaries link the same src\recomp\*.c.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\oracle\build-oracle.ps1
    powershell -ExecutionPolicy Bypass -File tools\oracle\build-oracle.ps1 -Target part1
#>
param(
    [ValidateSet('part1', 'part2', 'all')]
    [string]$Target = 'all',
    [string]$Clang = $(if ($env:CLANG) { $env:CLANG } else { 'H:\Meine Pgoramme\MSYS2\clang64\bin\clang.exe' })
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Push-Location $root
try {
    if (-not (Test-Path $Clang)) { throw "clang not found: $Clang" }
    $runtime = @(
        'src\recomp\machine.c', 'src\recomp\vga.c', 'src\recomp\dos.c',
        'src\recomp\bios.c', 'src\recomp\opl.c', 'src\recomp\sound.c',
        'src\recomp\state.c', 'src\recomp\settings.c', 'src\recomp\overlay.c',
        'src\recomp\cheat.c', 'src\recomp\shield.c', 'src\recomp\lives.c',
        'src\recomp\music.c', 'src\recomp\pack.c'
    )
    $targets = if ($Target -eq 'all') { @('part1', 'part2') } else { @($Target) }
    foreach ($t in $targets) {
        $recomp = "build\recompiled\$t\recomp.c"
        if (-not (Test-Path $recomp)) { throw "missing $recomp - run tools\ghidra\run-ghidra.ps1 first" }
        & (Join-Path $PSScriptRoot 'gen-poll-sites.ps1') -Target $t | Out-Host
        $sites = "build\recompiled\$t\recomp_sites.c"
        $exe = "build\$t-oracle.exe"
        Write-Host "=== $exe"
        & $Clang -std=gnu11 -O2 -w -static -DORACLE -o $exe `
            'src\oracle\cpu86.c' 'src\oracle\backend.c' 'src\recomp\main.c' $sites @runtime `
            '-Isrc\recomp' '-Isrc\oracle' "-Ibuild\recompiled\$t" -lm -pthread -lwinmm
        if ($LASTEXITCODE -ne 0) { throw "build of $t-oracle failed" }
    }
}
finally {
    Pop-Location
}
