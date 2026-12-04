<#
.SYNOPSIS
    Builds the recompiled game: the headless frontends and the windowed one.

.DESCRIPTION
    Inputs are the p-code translation of tools\ghidra\run-ghidra.ps1
    (build\recompiled\<target>\recomp.c) and the runtime in src\recomp.

      build\part1.exe    headless, PART1 (logo screen)
      build\part2.exe    headless, PART2 (the game)
      build\tubular.exe  windowed PART2 with sound and keyboard input, with PART1's logo
                         screen in front of it (both translations in one binary) and the
                         game's icon from assets\custom\app_icon.png

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\recomp\build.ps1
    powershell -ExecutionPolicy Bypass -File tools\recomp\build.ps1 -Target part2 -NoWindow
#>
param(
    [ValidateSet('part1', 'part2', 'all')]
    [string]$Target = 'all',
    [switch]$NoWindow,
    [string]$Clang = $(if ($env:CLANG) { $env:CLANG } else { 'H:\Meine Pgoramme\MSYS2\clang64\bin\clang.exe' }),
    [string]$Python = $(if ($env:PYTHON) { $env:PYTHON } else { 'H:\Meine Pgoramme\MSYS2\clang64\bin\python.exe' }),
    [string]$Rc = $(if ($env:LLVM_RC) { $env:LLVM_RC } else { '' })
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Push-Location $root
try {
    if (-not (Test-Path $Clang)) { throw "clang not found: $Clang" }
    if (-not $Rc) { $Rc = Join-Path (Split-Path -Parent $Clang) 'llvm-rc.exe' }
    $runtime = @(
        'src\recomp\machine.c', 'src\recomp\vga.c', 'src\recomp\dos.c',
        'src\recomp\bios.c', 'src\recomp\opl.c', 'src\recomp\sound.c',
        'src\recomp\state.c', 'src\recomp\settings.c', 'src\recomp\overlay.c',
        'src\recomp\cheat.c', 'src\recomp\shield.c', 'src\recomp\lives.c',
        'src\recomp\music.c', 'src\recomp\pack.c'
    )
    New-Item -ItemType Directory -Force -Path 'build' | Out-Null

    $targets = if ($Target -eq 'all') { @('part1', 'part2') } else { @($Target) }
    foreach ($t in $targets) {
        $recomp = "build\recompiled\$t\recomp.c"
        if (-not (Test-Path $recomp)) { throw "missing $recomp - run tools\ghidra\run-ghidra.ps1 first" }
        $extra = @()
        if ($t -eq 'part2') {
            # the 16:9 build: rewrite the playfield constants in the generated C and
            # link the runtime hooks (docs/enhancements.md #5)
            if (-not (Test-Path $Python)) { throw "python not found: $Python (needed by patch-wide.py)" }
            $wide = "build\recompiled\$t\recomp_wide.c"
            & $Python 'tools\recomp\patch-wide.py' $recomp $wide
            if ($LASTEXITCODE -ne 0) { throw 'patch-wide.py failed' }
            $recomp = $wide
            $extra = @('src\recomp\wide.c')
        }
        $exe = "build\$t.exe"
        Write-Host "=== $exe"
        & $Clang -std=gnu11 -O2 -w -static -o $exe $recomp @runtime 'src\recomp\backend_recomp.c' @extra 'src\recomp\main.c' `
            '-Isrc\recomp' "-Ibuild\recompiled\$t" -lm -pthread -lwinmm
        if ($LASTEXITCODE -ne 0) { throw "build of $t failed" }
    }

    if (-not $NoWindow -and ($targets -contains 'part2')) {
        $recomp = 'build\recompiled\part2\recomp_wide.c'
        if (-not (Test-Path $recomp)) { throw "missing $recomp - run tools\ghidra\run-ghidra.ps1 -Target part2 first" }
        # PART1 (the publisher's logo screen) runs before the game, the way
        # TUBWORLD.BAT did: its translation is linked into the window as well, with
        # every symbol prefixed so the two translations can share one program
        # (src\recomp\backend_dual.c dispatches to whichever was booted)
        $logo = @()
        $p1 = 'build\recompiled\part1\recomp.c'
        $p1h = 'build\recompiled\part1\recomp.h'
        $p1ns = 'build\recompiled\part1\recomp_ns.c'
        $p1hns = 'build\recompiled\part1\recomp_ns.h'
        if (Test-Path $p1) {
            $utf8 = New-Object System.Text.UTF8Encoding($false)
            $text = [System.IO.File]::ReadAllText((Resolve-Path -LiteralPath $p1))
            $text = [regex]::Replace($text, '\bfn_([0-9a-f]{6})\b', 'p1_fn_$1')
            $text = [regex]::Replace($text, '\bcall_near\b', 'p1_call_near')
            $text = $text.Replace('#include "recomp.h"', '#include "recomp_ns.h"')
            [System.IO.File]::WriteAllText((Join-Path $root $p1ns), $text, $utf8)
            $head = [System.IO.File]::ReadAllText((Resolve-Path -LiteralPath $p1h))
            $head = [regex]::Replace($head, '\bfn_([0-9a-f]{6})\b', 'p1_fn_$1')
            $head = [regex]::Replace($head, '\bcall_near\b', 'p1_call_near')
            [System.IO.File]::WriteAllText((Join-Path $root $p1hns), $head, $utf8)
            $logo = @($p1ns)
            Write-Host '=== PART1 linked into the windowed build (the logo screen)'
        }
        else {
            Write-Host "=== PART1 not translated (no $p1): the window starts with the game"
        }
        # the game's icon: assets\custom\app_icon.png -> a multi-size .ico ->
        # src\recomp\tubular.rc -> build\tubular.res, linked into the executable.  A
        # missing PNG is not fatal - the window then shows the default icon, as before.
        $res = @()
        $png = 'assets\custom\app_icon.png'
        if (Test-Path $png) {
            if (-not (Test-Path $Python)) { throw "python not found: $Python (needed by make-icon.py)" }
            if (-not (Test-Path $Rc)) { throw "llvm-rc not found: $Rc (needed for the icon resource)" }
            & $Python 'tools\recomp\make-icon.py' $png 'build\app_icon.ico'
            if ($LASTEXITCODE -ne 0) { throw 'make-icon.py failed' }
            & $Rc /I build /I 'assets\custom' /I 'assets\export' /fo 'build\tubular.res' 'src\recomp\tubular.rc'
            if ($LASTEXITCODE -ne 0) { throw 'llvm-rc failed' }
            $res = @('build\tubular.res')
        }
        else {
            Write-Host "=== no icon PNG ($png): the window keeps the default icon"
        }
        Write-Host '=== build\tubular.exe'
        & $Clang -std=gnu11 -O2 -w -mwindows -static -o 'build\tubular.exe' $recomp @logo @runtime 'src\recomp\backend_dual.c' 'src\recomp\wide.c' 'src\recomp\frontend_win.c' @res `
            '-Isrc\recomp' '-Ibuild\recompiled\part2' -lm -pthread -lwinmm -lgdi32 -luser32 -ldwmapi -lgdiplus -lole32
        if ($LASTEXITCODE -ne 0) { throw 'build of the windowed frontend failed' }
    }
}
finally {
    Pop-Location
}
