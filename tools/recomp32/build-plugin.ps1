<#
.SYNOPSIS
    Builds the recompiled machine as the Unity player's native plugin.

.DESCRIPTION
    Compiles re\recomp32\slipstrm_*.c (the whole translation) plus tools\recomp32\*.c (the
    machine, the DOS/4GW loader and the plugin host) into slipstream_native.dll with the
    **x64** MSVC toolchain, then copies it where Unity loads it:
    "Slipstream 5000\Assets\Plugins\x86_64\".  If Visual Studio's vcvars64.bat is not
    installed, the same sources are built with clang (MSYS2 clang64, x86_64-w64-windows-gnu);
    pass -Clang <path> to name it explicitly.

    Unity maps that file at import and keeps it mapped for the life of the process: the copy
    succeeds while the editor runs, but a play session after a rebuild still runs the old
    binary (and once the file is newer, binding fails with DllNotFoundException) - so the
    loop for **native** changes is build, quit the editor, reopen.  Managed changes need no
    restart at all - play mode picks them up when the editor recompiles.

    Why x64 and why a DLL: g_mem is one flat 64 MiB array and every guest address in the
    emitted C is a uint32_t, so the translation is host-width independent (measured: the
    same two hashes from build32 and build64, tools/README.md "The differential oracle for
    this port").  The plugin is a build product of this repository's own code - it contains
    no original bytes; the image it runs is built at runtime from the user's SLIPSTRM.EXE by
    le32.c.

    main() is excluded with -DSLIP_PLUGIN_NO_MAIN: a DLL has no command line, plugin32.c
    starts the guest thread instead.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\recomp32\build-plugin.ps1
#>
param(
    [string]$Src = 're\recomp32',
    [string]$Out = 'build64plugin',
    [string]$Dest = 'Slipstream 5000\Assets\Plugins\x86_64',
    # Leaves the copy in Assets alone, so the DLL can be rebuilt while the editor has it
    # mapped and checked with tools/machinecheck --plugin <build dir>.
    [switch]$SkipInstall,
    [string]$VcVars = '',
    [string]$Clang = '',
    # /wd4101: unreferenced uNNNN temporaries (the emitter keeps them per function)
    # /wd4102: labels that are never a static goto target (call_near() re-enters bodies)
    [string]$ExtraFlags = '/W3 /O2 /GL /TC /wd4101 /wd4102 /D_CRT_SECURE_NO_WARNINGS /DSLIP_PLUGIN_NO_MAIN'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Push-Location $root
$script = $null
try {
    $useClang = $false
    if (-not $VcVars) {
        $cand = Get-ChildItem 'C:\Program Files*\Microsoft Visual Studio\*\*\VC\Auxiliary\Build\vcvars64.bat' -ErrorAction SilentlyContinue |
                Sort-Object FullName -Descending | Select-Object -First 1
        if ($cand) {
            $VcVars = $cand.FullName
        } else {
            if (-not $Clang) {
                $cmd = Get-Command clang.exe -ErrorAction SilentlyContinue
                if ($cmd) { $Clang = $cmd.Source }
            }
            if (-not $Clang) {
                $candidates = @(
                    'H:\Meine Pgoramme\MSYS2\clang64\bin\clang.exe',
                    'C:\msys64\clang64\bin\clang.exe'
                )
                if ($env:MSYS2_ROOT) { $candidates = @((Join-Path $env:MSYS2_ROOT 'clang64\bin\clang.exe')) + $candidates }
                foreach ($p in $candidates) {
                    if (Test-Path $p) { $Clang = $p; break }
                }
            }
            if (-not $Clang) { throw "vcvars64.bat not found and no clang.exe - pass -VcVars or -Clang" }
            $useClang = $true
        }
    }
    $srcDir = (Resolve-Path $Src).Path
    $incDir = (Resolve-Path 'tools\recomp32').Path
    $outDir = Join-Path $root $Out
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    $shell = $env:ComSpec
    if (-not $shell) { $shell = Join-Path $env:SystemRoot 'System32\cmd.exe' }

    $sources = @(Get-ChildItem $srcDir -Filter '*.c' | Sort-Object Name | ForEach-Object { $_.FullName })
    $sources += @(Get-ChildItem $incDir -Filter '*.c' | Sort-Object Name | ForEach-Object { $_.FullName })

    # the oracle's two tables are derived from the emitted C being compiled here
    & (Join-Path $incDir 'gen-oracle-tables.ps1') -Src $Src -Out (Join-Path $Out 'oracle_tables.c')
    if (-not $?) { throw "gen-oracle-tables.ps1 failed" }
    $sources += (Join-Path $root (Join-Path $Out 'oracle_tables.c'))

    if ($useClang) {
        $objDir = Join-Path $outDir 'clang'
        New-Item -ItemType Directory -Force -Path $objDir | Out-Null
        $dll = Join-Path $outDir 'slipstream_native.dll'
        $clangFlags = @('--target=x86_64-w64-windows-gnu', '-c', '-O2', '-fms-extensions', '-w',
                        '-Wno-error=implicit-function-declaration',
                        '-D_CRT_SECURE_NO_WARNINGS', '-DSLIP_PLUGIN_NO_MAIN',
                        "-Itools\recomp32", "-I$Src")
        $clangObjs = @()
        Write-Host "clang: $($sources.Count) translation units -> $objDir (x64, -DSLIP_PLUGIN_NO_MAIN)"
        foreach ($source in $sources) {
            $obj = Join-Path $objDir ([IO.Path]::GetFileNameWithoutExtension($source) + '.obj')
            $clangObjs += $obj
            & $Clang @clangFlags $source '-o' $obj
            if ($LASTEXITCODE -ne 0) { throw "build failed on $source with exit code $LASTEXITCODE" }
        }
        & $Clang '--target=x86_64-w64-windows-gnu' '-shared' '-O2' @clangObjs '-o' $dll '-lwinmm'
        if ($LASTEXITCODE -ne 0) { throw "link failed with exit code $LASTEXITCODE" }
        if (-not $SkipInstall) {
            $destDir = Join-Path $root $Dest
            New-Item -ItemType Directory -Force -Path $destDir | Out-Null
            Copy-Item $dll (Join-Path $destDir 'slipstream_native.dll') -Force
            Write-Host "installed: $(Join-Path $destDir 'slipstream_native.dll')"
        }
        Write-Host "plugin: $dll"
        return
    }

    $quoted = ($sources | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $clLine = 'cl /nologo /c ' + $ExtraFlags + ' /I"' + $incDir + '" /I"' + $srcDir + '" /Fo"' + $outDir + '\\" ' + $quoted

    $objs = @($sources | ForEach-Object {
        '"' + (Join-Path $outDir ([IO.Path]::GetFileNameWithoutExtension($_) + '.obj')) + '"'
    })
    $mapFile = Join-Path $outDir 'slipstream_native.map'
    $dll = Join-Path $outDir 'slipstream_native.dll'
    $linkLine = 'link /nologo /DLL /LTCG /OPT:NOICF /OPT:NOREF /DYNAMICBASE:NO /MAP:"' + $mapFile + '" /out:"' + $dll + '" ' + ($objs -join ' ')

    $lines = New-Object 'System.Collections.Generic.List[string]'
    $lines.Add('@echo off')
    $lines.Add('call "' + $VcVars + '" >nul')
    $lines.Add('cd /d "' + $root + '"')
    $lines.Add($clLine)
    $lines.Add('if errorlevel 1 exit /b 1')
    $lines.Add($linkLine)
    $lines.Add('exit /b %ERRORLEVEL%')

    $script = Join-Path $env:TEMP ("slipstream-plugin-" + $PID + ".cmd")
    [IO.File]::WriteAllText($script, (($lines -join "`r`n") + "`r`n"), [Text.Encoding]::ASCII)

    Write-Host "cl: $($sources.Count) translation units -> $outDir (x64, -DSLIP_PLUGIN_NO_MAIN)"
    & $shell /c "`"$script`""
    if ($LASTEXITCODE -ne 0) { throw "build failed with exit code $LASTEXITCODE" }

    $destDir = Join-Path $root $Dest
    if (-not $SkipInstall) {
        New-Item -ItemType Directory -Force -Path $destDir | Out-Null
        Copy-Item $dll (Join-Path $destDir 'slipstream_native.dll') -Force
        Write-Host "installed: $(Join-Path $destDir 'slipstream_native.dll')"
    }
    Write-Host "plugin: $dll"
}
finally {
    if ($script -and (Test-Path $script)) { Remove-Item $script -Force -ErrorAction SilentlyContinue }
    Pop-Location
}
