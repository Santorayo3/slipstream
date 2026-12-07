<#
.SYNOPSIS
    Builds tools\simdiff\simdiff.c into build32\simdiff.exe with the MSVC x86 toolchain.

.DESCRIPTION
    Same toolchain rule as tools\recomp32\build32.ps1: vcvars32.bat and cl must run in one
    cmd.exe process, so the command lines go into a temporary .cmd.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\simdiff\build-simdiff.ps1
#>
param(
    [string]$Out = 'build32',
    [string]$VcVars = '',
    [string]$ExtraFlags = '/W3 /O2 /D_CRT_SECURE_NO_WARNINGS'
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
    $outDir = Join-Path $root $Out
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    $shell = $env:ComSpec
    if (-not $shell) { $shell = Join-Path $env:SystemRoot 'System32\cmd.exe' }
    $src = (Resolve-Path 'tools\simdiff\simdiff.c').Path
    $inc = (Resolve-Path 'tools\recomp32').Path
    $exe = Join-Path $outDir 'simdiff.exe'
    $clLine = 'cl /nologo ' + $ExtraFlags + ' /I"' + $inc + '" /Fe:"' + $exe + '" /Fo"' + $outDir + '\\" "' + $src + '"'
    $lines = New-Object 'System.Collections.Generic.List[string]'
    $lines.Add('@echo off')
    $lines.Add('call "' + $VcVars + '" >nul')
    $lines.Add('cd /d "' + $root + '"')
    $lines.Add($clLine)
    $lines.Add('exit /b %ERRORLEVEL%')
    $script = Join-Path $env:TEMP ("slipstream-simdiff-" + $PID + ".cmd")
    [IO.File]::WriteAllText($script, (($lines -join "`r`n") + "`r`n"), [Text.Encoding]::ASCII)
    & $shell /c "`"$script`""
    if ($LASTEXITCODE -ne 0) { throw "build failed with exit code $LASTEXITCODE" }
    Write-Host "built $exe"
}
finally {
    if ($script -and (Test-Path $script)) { Remove-Item $script -Force -ErrorAction SilentlyContinue }
    Pop-Location
}
