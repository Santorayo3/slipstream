<#
.SYNOPSIS
    Decompiles the MS-DOS executables of Tubular Worlds with Ghidra.

.DESCRIPTION
    Pipeline for one executable:
      mz-image.ps1                            split the MZ file into a flat load image
      analyzeHeadless -import <img>           x86:LE:16:Real Mode, base 0
        preScript  MzPrep                    CODE/DATA/STACK blocks, DS/SS context,
                                              analyzer options, complete disassembly
        analysis                             full auto analysis
        postScript DisassembleRest           safety net: code the analyzers still left undefined
        postScript FixOrphans                give orphaned instruction runs a function
        postScript NarrowRet                 every function returns in AX (16 bit)
        postScript SanitizeSymbols           C-safe function/global names
        postScript NameInterrupts            name the vector wrappers
        postScript DecompileAll              re\decomp_all\<name> (ALL.c + one file/function)
        postScript DumpListing               re\disasm\<name>.asm / .data.txt
        postScript ProgramStats              re\<name>-stats.txt
        postScript ExportModel               re\model\<name> (functions/globals/strings/xrefs)
      EmitC                                   build\recompiled\<name>\recomp.{c,h} (p-code -> C)

    The program layout (DGROUP, entry, stack, relocations) is written next to the
    image, so the pipeline is fully reproducible from assets\install.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\ghidra\run-ghidra.ps1 -Target all
    powershell -ExecutionPolicy Bypass -File tools\ghidra\run-ghidra.ps1 -Target part2 -ExportOnly
#>
param(
    [ValidateSet('part1', 'part2', 'checkms', 'all')]
    [string]$Target = 'all',
    [string]$InstallDir = 'assets\install',
    [string]$GhidraHome = $(if ($env:GHIDRA_HOME) { $env:GHIDRA_HOME } else { 'H:\Meine Programme\Ghidra' }),
    [string]$ProjectDir = 're\ghidra',
    [string]$ProjectName = 'tubular',
    [int]$AnalysisTimeout = 3600,
    [int]$OrphanPasses = 25,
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
    New-Item -ItemType Directory -Force -Path $prj, (Join-Path $root 're\import'),
        (Join-Path $root 're\decomp_all'), (Join-Path $root 're\disasm'), (Join-Path $root 're\model') | Out-Null

    $targets = if ($Target -eq 'all') { @('part1', 'part2') } else { @($Target) }

    if (-not $ExportOnly -and -not $KeepProject) {
        # Rebuild the whole project once: the programs of every target live in it.
        Remove-Item (Join-Path $prj "$ProjectName.rep") -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item (Join-Path $prj "$ProjectName.gpr") -Force -ErrorAction SilentlyContinue
        Remove-Item (Join-Path $prj "$ProjectName.lock*") -Force -ErrorAction SilentlyContinue
    }

    foreach ($t in $targets) {
        $exe = Join-Path $InstallDir ($t.ToUpperInvariant() + '.EXE')
        if (-not (Test-Path $exe)) { throw "missing $exe" }
        $img = Join-Path $root "re\import\$t.img"
        $layout = Join-Path $root "re\import\$t.layout.txt"
        $prepReport = Join-Path $root "re\$t-prep.txt"
        $decompOut = Join-Path $root "re\decomp_all\$t"
        $asmOut = Join-Path $root "re\disasm\$t.asm"
        $dataOut = Join-Path $root "re\disasm\$t.data.txt"
        $stats = Join-Path $root "re\$t-stats.txt"
        $orphans = Join-Path $root "re\$t-orphans.txt"
        $modelOut = Join-Path $root "re\model\$t"

        Write-Host "=== $t ==="
        & powershell -ExecutionPolicy Bypass -NoProfile -File (Join-Path $PSScriptRoot 'mz-image.ps1') -Exe $exe
        if ($LASTEXITCODE -ne 0) { throw "mz-image failed for $t" }

        $common = @($prj, $ProjectName, '-scriptPath', $scripts, '-analysisTimeoutPerFile', "$AnalysisTimeout")
        $recompOut = Join-Path $root "build\recompiled\$t"
        $entries = Join-Path $root "tools\ghidra\entries\$t.txt"
        $entryReport = Join-Path $root "re\$t-entries.txt"

        if ($ExportOnly) {
            # Re-run the export scripts on the already analysed program (fast).
            $args1 = @($common + @(
                '-process', "$t.img",
                '-postScript', 'ExtraEntries.java', $entries, $entryReport,
                '-postScript', 'NarrowRet.java', (Join-Path $root "re\$t-narrow-returns.txt"),
                '-postScript', 'SanitizeSymbols.java', (Join-Path $root "re\$t-symbols.txt"),
                '-postScript', 'NameInterrupts.java', (Join-Path $root "re\$t-interrupts.txt"),
                '-postScript', 'DecompileAll.java', $decompOut,
                '-postScript', 'DumpListing.java', $asmOut, $dataOut,
                '-postScript', 'ProgramStats.java', $stats,
                '-postScript', 'ExportModel.java', $modelOut,
                '-postScript', 'EmitC.java', (Join-Path $recompOut 'recomp.c'),
                              (Join-Path $recompOut 'recomp.h'), '0x10', $layout,
                '-noanalysis'
            ))
            & $gh @args1
            if ($LASTEXITCODE -ne 0) { throw "analyzeHeadless failed with exit code $LASTEXITCODE" }
        }
        else {
            $args1 = @($common + @(
                '-import', $img,
                '-processor', 'x86:LE:16:Real Mode',
                '-loader', 'BinaryLoader',
                '-loader-baseAddr', '0x0',
                '-loader-blockName', 'image',
                '-preScript', 'MzPrep.java', $layout, $prepReport,
                '-postScript', 'DisassembleRest.java', (Join-Path $root "re\$t-disasm-rest.txt"),
                '-postScript', 'FixOrphans.java', $orphans, "$OrphanPasses",
                '-postScript', 'ExtraEntries.java', $entries, $entryReport,
                '-postScript', 'NarrowRet.java', (Join-Path $root "re\$t-narrow-returns.txt"),
                '-postScript', 'SanitizeSymbols.java', (Join-Path $root "re\$t-symbols.txt"),
                '-postScript', 'NameInterrupts.java', (Join-Path $root "re\$t-interrupts.txt"),
                '-postScript', 'DecompileAll.java', $decompOut,
                '-postScript', 'DumpListing.java', $asmOut, $dataOut,
                '-postScript', 'ProgramStats.java', $stats,
                '-postScript', 'ExportModel.java', $modelOut,
                '-postScript', 'EmitC.java', (Join-Path $recompOut 'recomp.c'),
                              (Join-Path $recompOut 'recomp.h'), '0x10', $layout,
                '-overwrite'
            ))
            & $gh @args1
            if ($LASTEXITCODE -ne 0) { throw "analyzeHeadless failed with exit code $LASTEXITCODE" }
        }
        Write-Host "decompiled : $decompOut"
        Write-Host "disassembly: $asmOut"
        Write-Host "model      : $modelOut"
    }
}
finally {
    Pop-Location
}
