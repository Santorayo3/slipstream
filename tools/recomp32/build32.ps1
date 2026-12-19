<#
.SYNOPSIS
    Compiles the 32-bit translation emitted by EmitC32.java.

.DESCRIPTION
    Builds re\recomp32\slipstrm_*.c plus tools\recomp32\runtime32.c into
    build32\slipstrm32.exe with the MSVC x86 toolchain (a 32-bit compiler, so the
    guest's 32-bit addresses are the host's pointer width).

    vcvars32.bat and cl have to run in the same cmd.exe process - the compiler's
    PATH/INCLUDE/LIB come from the batch file - so the commands are written to a
    temporary .cmd and executed once (a quoted command line passed straight through
    PowerShell mangles the paths, which contain spaces).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\recomp32\build32.ps1
    powershell -ExecutionPolicy Bypass -File tools\recomp32\build32.ps1 -CompileOnly
#>
param(
    [string]$Src = 're\recomp32',
    [string]$Out = 'build32',
    [string]$VcVars = '',
    [switch]$CompileOnly,
    # /wd4101: every uNNNN temporary the emitter declares is used on the paths that
    # matter; the model keeps them per function, so unreferenced ones are expected.
    # /wd4102: every instruction address carries a label so call_near() can re-enter a
    # body anywhere; most labels are never the target of a static goto.
    [string]$ExtraFlags = '/W3 /O2 /GL /TC /wd4101 /wd4102 /D_CRT_SECURE_NO_WARNINGS'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Push-Location $root
$script = $null
try {
    if (-not $VcVars) {
        $cand = Get-ChildItem 'C:\Program Files (x86)\Microsoft Visual Studio\*\*\VC\Auxiliary\Build\vcvars32.bat' -ErrorAction SilentlyContinue |
                Sort-Object FullName -Descending | Select-Object -First 1
        if (-not $cand) { throw "vcvars32.bat not found - pass -VcVars" }
        $VcVars = $cand.FullName
    }
    $srcDir = (Resolve-Path $Src).Path
    $incDir = (Resolve-Path 'tools\recomp32').Path
    $outDir = Join-Path $root $Out
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    $shell = $env:ComSpec
    if (-not $shell) { $shell = Join-Path $env:SystemRoot 'System32\cmd.exe' }

    $sources = @(Get-ChildItem $srcDir -Filter '*.c' | Sort-Object Name | ForEach-Object { $_.FullName })
    # the hand-written runtime side of the contract (machine, services)
    $sources += @(Get-ChildItem $incDir -Filter '*.c' | Sort-Object Name | ForEach-Object { $_.FullName })

    # The oracle's two tables (poll sites and body ranges) are derived from the emitted C
    # this build is about to compile - see gen-oracle-tables.ps1.  Deriving them here keeps
    # them from ever describing a different translation than the one in build32\.
    & (Join-Path $incDir 'gen-oracle-tables.ps1') -Src $Src -Out (Join-Path $Out 'oracle_tables.c')
    if (-not $?) { throw "gen-oracle-tables.ps1 failed" }
    $sources += (Join-Path $root (Join-Path $Out 'oracle_tables.c'))

    # Build each command line in a scalar first.  A `+` concatenation written inside an
    # @( ) literal is parsed as several array elements by PowerShell 5.1, which splits the
    # line at every quote and makes cmd.exe execute the quoted paths one by one (a .c
    # path then opens Visual Studio by file association).  Keep every expression flat.
    $quoted = ($sources | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $clLine = 'cl /nologo /c ' + $ExtraFlags + ' /I"' + $incDir + '" /I"' + $srcDir + '" /Fo"' + $outDir + '\\" ' + $quoted

    $lines = New-Object 'System.Collections.Generic.List[string]'
    $lines.Add('@echo off')
    $lines.Add('call "' + $VcVars + '" >nul')
    $lines.Add('cd /d "' + $root + '"')
    $lines.Add($clLine)
    # a compile error must stop the build: the link below would otherwise succeed from the
    # previous run's objects and ship a stale executable (that is how a broken runtime32.c went
    # unnoticed once).
    $lines.Add('if errorlevel 1 exit /b 1')
    if (-not $CompileOnly) {
        # object names come from the source list, never from what happens to be in the
        # output directory (a stale or missing .obj would otherwise go unnoticed)
        $objs = @($sources | ForEach-Object {
            '"' + (Join-Path $outDir ([IO.Path]::GetFileNameWithoutExtension($_) + '.obj')) + '"'
        })
        # /MAP: the access ring records the caller of every access, so a fault can be
        # named as the emitted body (fn_XXXXXXXX) instead of a bare address.  That only
        # works when the image loads where the map says: /DYNAMICBASE:NO pins it at the
        # preferred base 0x400000 (with ASLR on, every run prints different host
        # addresses for the same instruction and a map lookup names the wrong body).
        # /OPT:NOICF: the hole-filled bodies are byte-identical to each other, and folding
        # them would make the map name the wrong body; /OPT:NOREF keeps every body so a
        # target reached only through a computed jump still has a symbol.
        $mapFile = Join-Path $outDir 'slipstrm32.map'
        $linkLine = 'link /nologo /LTCG /OPT:NOICF /OPT:NOREF /DYNAMICBASE:NO /MAP:"' + $mapFile + '" /out:"' + (Join-Path $outDir 'slipstrm32.exe') + '" ' + ($objs -join ' ')
        $lines.Add($linkLine)
    }
    $lines.Add('exit /b %ERRORLEVEL%')

    $script = Join-Path $env:TEMP ("slipstream-build32-" + $PID + ".cmd")
    $text = ($lines -join "`r`n") + "`r`n"
    [IO.File]::WriteAllText($script, $text, [Text.Encoding]::ASCII)

    # Refuse to run anything that does not look like the five-odd well-formed lines above:
    # a line that starts or ends with a lone quote is exactly the failure this guards.
    foreach ($l in [IO.File]::ReadAllLines($script)) {
        if ($l.Trim() -eq '"' -or $l.Trim() -eq 'call "') {
            throw "generated command file is malformed: <$l>"
        }
    }

    Write-Host "cl: $($sources.Count) translation units -> $outDir"
    & $shell /c "`"$script`""
    $code = $LASTEXITCODE
    if ($code -ne 0) { throw "build failed with exit code $code" }
    if ($CompileOnly) { Write-Host "objects in $outDir" }
    else { Write-Host "built $(Join-Path $outDir 'slipstrm32.exe')" }
}
finally {
    if ($script -and (Test-Path $script)) { Remove-Item $script -Force -ErrorAction SilentlyContinue }
    Pop-Location
}
