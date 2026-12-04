<#
.SYNOPSIS
    Decompiles the DOS/4GW executables of Slipstream 5000 with Ghidra.

.DESCRIPTION
    Pipeline for one executable:
      le-image.ps1                            objects at their LE base -> flat image + layout
      analyzeHeadless -import <img>            x86:LE:32:default, BinaryLoader, base 0
        preScript  LePrep                    CODE/DATA/LOADER/GAP blocks, entry function,
                                              complete disassembly of the code objects,
                                              analyzer options for Watcom flat-model code
        analysis                             full auto analysis
        postScript ProgramStats              re\<name>-stats.txt
      analyzeHeadless -process               pass 2: LeClean drops the code the aggressive
                                              scanner invented inside LOADER/GAP/DATA
      analyzeHeadless -process               pass 3 (fast, no analysis):
        postScript DecompileAll              re\decomp_all\<name> (ALL.c + one file/function)
        postScript DumpListing               re\disasm\<name>.asm / .data.txt
        postScript ExportModel               re\model\<name> (functions/globals/strings/xrefs)

    The layout (page placement, object bases, entry, loader section) is written next to
    the image, so the pipeline is reproducible from res\game.  The page placement was
    verified against a memory dump of the running program - see tools\README.md.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\ghidra\run-ghidra-32bit.ps1
    powershell -ExecutionPolicy Bypass -File tools\ghidra\run-ghidra-32bit.ps1 -ExportOnly

.NOTES
    SLIPSTRM.EXE needs the runtime object bases (DOS/4GW ignores e32_vbase for the
    automatic-data object): see the ObjectBase note in le-image.ps1.  Start the pipeline
    for it with
        -ObjectBase '0x10000,0x6F000,0x70000'
#>
param(
    [string]$Target = 'slipstrm',
    [string]$InstallDir = 'res\game',
    [string]$GhidraHome = $(if ($env:GHIDRA_HOME) { $env:GHIDRA_HOME } else { 'H:\Meine Programme\Ghidra' }),
    [string]$ProjectDir = 're\ghidra',
    [string]$ProjectName = 'slipstream',
    [int]$AnalysisTimeout = 3600,
    [string]$ObjectBase = '',
    [switch]$ExportOnly,
    [switch]$KeepProject
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Push-Location $root
try {
    $gh = Join-Path $GhidraHome 'support\analyzeHeadless.bat'
    if (-not (Test-Path $gh)) { throw "analyzeHeadless.bat not found under $GhidraHome" }
    $scripts = (Resolve-Path 'tools\ghidra\scripts').Path
    $prj = Join-Path $root $ProjectDir

    $exe = Join-Path $InstallDir ($Target.ToUpperInvariant() + '.EXE')
    if (-not (Test-Path $exe)) { throw "missing $exe" }
    $img = Join-Path $root "re\import\$Target.img"
    $layout = Join-Path $root "re\import\$Target.layout.txt"
    $prepReport = Join-Path $root "re\$Target-prep.txt"
    $stats = Join-Path $root "re\$Target-stats.txt"
    $decompOut = Join-Path $root "re\decomp_all\$Target"
    $asmOut = Join-Path $root "re\disasm\$Target.asm"
    $dataOut = Join-Path $root "re\disasm\$Target.data.txt"
    $modelOut = Join-Path $root "re\model\$Target"

    New-Item -ItemType Directory -Force -Path $prj, (Split-Path $img),
        (Split-Path $decompOut), (Split-Path $asmOut), (Split-Path $modelOut) | Out-Null

    Write-Host "=== $Target ==="
    $imgArgs = @{ Exe = $exe; OutDir = (Split-Path $img) }
    if ($ObjectBase) { $imgArgs['ObjectBase'] = $ObjectBase }
    & powershell -ExecutionPolicy Bypass -NoProfile -File (Join-Path $PSScriptRoot 'le-image.ps1') @imgArgs
    if ($LASTEXITCODE -ne 0) { throw "le-image failed for $Target" }

    if (-not $ExportOnly -and -not $KeepProject) {
        Remove-Item (Join-Path $prj "$ProjectName.rep") -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item (Join-Path $prj "$ProjectName.gpr") -Force -ErrorAction SilentlyContinue
        Remove-Item (Join-Path $prj "$ProjectName.lock*") -Force -ErrorAction SilentlyContinue
    }

    $common = @($prj, $ProjectName, '-scriptPath', $scripts, '-analysisTimeoutPerFile', "$AnalysisTimeout")

    if (-not $ExportOnly) {
        $args1 = @($common + @(
            '-import', $img,
            '-processor', 'x86:LE:32:default',
            '-loader', 'BinaryLoader',
            '-loader-baseAddr', '0x0',
            '-loader-blockName', 'image',
            '-preScript', 'LePrep.java', $layout, $prepReport,
            '-postScript', 'ProgramStats.java', $stats,
            '-overwrite'
        ))
        & $gh @args1
        if ($LASTEXITCODE -ne 0) { throw "analyzeHeadless failed with exit code $LASTEXITCODE" }

        # The aggressive instruction finder ignores block permissions, so drop the code
        # it invented inside LOADER/GAP/DATA before exporting.
        $args2 = @($common + @(
            '-process', "$Target.img",
            '-postScript', 'LeClean.java', (Join-Path $root "re\$Target-clean.txt"),
            '-noanalysis'
        ))
        & $gh @args2
        if ($LASTEXITCODE -ne 0) { throw "LeClean pass failed with exit code $LASTEXITCODE" }
    }

    $args3 = @($common + @(
        '-process', "$Target.img",
        '-postScript', 'ProgramStats.java', $stats,
        '-postScript', 'DecompileAll.java', $decompOut,
        '-postScript', 'DumpListing.java', $asmOut, $dataOut,
        '-postScript', 'ExportModel.java', $modelOut,
        '-noanalysis'
    ))
    & $gh @args3
    # analyzeHeadless reports 1 when a script logged a warning (the decompiler does that
    # for the functions it cannot finish), so judge this pass by its output instead.
    $code = $LASTEXITCODE
    $missing = @($decompOut, $asmOut, $modelOut) | Where-Object { -not (Test-Path $_) }
    if ($missing) { throw "analyzeHeadless export produced nothing: $($missing -join ', ')" }
    if ($code -ne 0) { Write-Warning "analyzeHeadless export exited with $code; artefacts are complete" }

    Write-Host "decompiled : $decompOut"
    Write-Host "disassembly: $asmOut"
    Write-Host "model      : $modelOut"
}
finally {
    Pop-Location
}
