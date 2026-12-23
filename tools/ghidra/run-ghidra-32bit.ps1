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
    [switch]$KeepProject,
    # Heap cap for each headless JVM.  This is NOT the protection against a runaway pass:
    # Ghidra's native decompile.exe is outside the JVM heap (it committed 116 GB once while
    # java.exe held 1.5 GB).  MemoryLimitMB below is what actually bounds a pass.
    [string]$MaxMem = '3G',
    # Ceiling on the committed memory of each pass's whole process tree (java.exe +
    # decompile.exe + children); run-guarded.ps1 kills the tree when it is reached.
    [int]$MemoryLimitMB = 12000,
    # Skip DecompileAll / DumpListing / ExportModel.  They need the native decompiler over
    # every function, which is the expensive and fragile part; the C translation does not
    # need them, so they are opt-in.
    [switch]$NoExport
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (-not $env:GHIDRA_HEADLESS_MAXMEM) { $env:GHIDRA_HEADLESS_MAXMEM = $MaxMem }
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

    # Every Ghidra launch goes through run-guarded.ps1, which watches the committed memory
    # of the whole process tree and kills it at $MemoryLimitMB.  A full decompile pass was
    # once observed at 116 GB committed (native decompile.exe, invisible to -Xmx) while the
    # JVM stayed at 1.5 GB; the commit charge - not the resident size - is what took the
    # machine down.  One pass at a time, each in its own JVM.
    $guard = Join-Path $PSScriptRoot 'run-guarded.ps1'
    $passNo = 0
    function Invoke-Ghidra([string[]]$a, [string]$label) {
        $script:passNo++
        $log = Join-Path $root ("re\ghidra-pass{0}-{1}.log" -f $script:passNo, $label)
        # the argument list goes through a file: "powershell -File" cannot carry an array,
        # and these arguments contain spaces
        $argFile = Join-Path $root ("re\ghidra-pass{0}-{1}.args" -f $script:passNo, $label)
        [IO.File]::WriteAllLines($argFile, [string[]]$a, [Text.Encoding]::UTF8)
        Write-Host ("=== pass {0} ({1}) - memory ceiling {2} MB, log {3}" -f $script:passNo, $label, $MemoryLimitMB, $log)
        & powershell -ExecutionPolicy Bypass -NoProfile -File $guard -Exe $gh -ArgumentFile $argFile `
            -LimitMB $MemoryLimitMB -LogFile $log
        $code = $LASTEXITCODE
        $script:lastCode = $code
        if ($code -eq 99) {
            throw ("pass {0} ({1}) was killed at the {2} MB memory ceiling - see {3}" -f
                $script:passNo, $label, $MemoryLimitMB, $log)
        }
        return $code
    }

    if (-not $ExportOnly) {
        $args1 = @($common + @(
            '-import', $img,
            '-processor', 'x86:LE:32:default',
            '-loader', 'BinaryLoader',
            '-loader-baseAddr', '0x0',
            '-loader-blockName', 'image',
            '-preScript', 'LePrep.java', $layout, $prepReport,
            '-preScript', 'NoDecompilerAnalyzers.java', (Join-Path $root "re\$Target-nodecomp.txt"),
            '-postScript', 'ProgramStats.java', $stats,
            '-overwrite'
        ))
        $null = Invoke-Ghidra $args1 'import'
        if ($script:lastCode -ne 0) { throw "analyzeHeadless failed with exit code $script:lastCode" }

        # The aggressive instruction finder ignores block permissions, so drop the code
        # it invented inside LOADER/GAP/DATA before exporting.
        $args2 = @($common + @(
            '-process', "$Target.img",
            '-postScript', 'LeClean.java', (Join-Path $root "re\$Target-clean.txt"),
            '-noanalysis'
        ))
        $null = Invoke-Ghidra $args2 'clean1'
        if ($script:lastCode -ne 0) { throw "LeClean pass failed with exit code $script:lastCode" }

        # Code that is only reachable through a pointer table or a code address loaded as
        # an immediate never gets a function from the flow analysis.  The 16-bit pipeline
        # used a hand-maintained entry list; here the tables are found by scanning the
        # image (386 callbacks, 288 dispatch entries, ...), and the analysis is then re-run
        # so those seeds get proper bodies and their own callees.
        $args3 = @($common + @(
            '-process', "$Target.img",
            '-postScript', 'ExtraEntries32.java', (Join-Path $root "re\$Target-entries32.txt"),
            '-noanalysis'
        ))
        $null = Invoke-Ghidra $args3 'entries'
        if ($script:lastCode -ne 0) { throw "ExtraEntries32 pass failed with exit code $script:lastCode" }

        # the second analysis pass must keep the decompiler out too - it is the pass that
        # once decompiled the ~1 000 recovered functions and ran away to 116 GB
        $args4 = @($common + @(
            '-process', "$Target.img",
            '-preScript', 'NoDecompilerAnalyzers.java', (Join-Path $root "re\$Target-nodecomp2.txt")
        ))
        $null = Invoke-Ghidra $args4 'analysis2'
        if ($script:lastCode -ne 0) { throw "second analysis pass failed with exit code $script:lastCode" }

        $args5 = @($common + @(
            '-process', "$Target.img",
            '-postScript', 'LeClean.java', (Join-Path $root "re\$Target-clean.txt"),
            '-noanalysis'
        ))
        $null = Invoke-Ghidra $args5 'clean2'
        if ($script:lastCode -ne 0) { throw "second LeClean pass failed with exit code $script:lastCode" }
    }

    if ($NoExport) {
        # only the analysis and the model stats: what EmitC32 needs
        $args6 = @($common + @(
            '-process', "$Target.img",
            '-postScript', 'ProgramStats.java', $stats,
            '-noanalysis'
        ))
        $null = Invoke-Ghidra $args6 'stats'
        Write-Host "no export (-NoExport): decompiled C, listing and model were not regenerated"
        return
    }

    $args6 = @($common + @(
        '-process', "$Target.img",
        '-postScript', 'ProgramStats.java', $stats,
        '-postScript', 'DecompileAll.java', $decompOut,
        '-postScript', 'DumpListing.java', $asmOut, $dataOut,
        '-postScript', 'ExportModel.java', $modelOut,
        '-noanalysis'
    ))
    $null = Invoke-Ghidra $args6 'export'
    # analyzeHeadless reports 1 when a script logged a warning (the decompiler does that
    # for the functions it cannot finish), so judge this pass by its output instead.
    $code = $script:lastCode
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
