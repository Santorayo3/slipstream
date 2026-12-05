<#
.SYNOPSIS
    Per-function differential: replays every function the oracle recorded in both builds
    and diffs the resulting machine state byte for byte.

.DESCRIPTION
    The whole-run comparison (--mem-hash on both builds) localises a divergence to a
    window of polls; this harness localises it to a function.  An interpreted run
    (--oracle --state-dir) writes a fixture the first time the program enters each
    function: the whole machine state - registers, x87 stack, guest RAM and every device
    model - plus the virtual clock (state32.c).  Each fixture is then replayed by the
    translation (--state F) and by the interpreter (--oracle --state F), the state each
    produced is written (--state-out) and the two are compared (--diff-state).

    A difference is a translation or analysis bug in that one function by construction:
    both builds share g_mem, the register file, the device models, the clock and the
    input scripts, so only the execution engine differs.

    Recording scenarios accumulate: a fixture that already exists is never overwritten,
    so a plain run, a scripted menu walk and a race start add their coverage together.
    Delete build32\fixtures\slipstrm to start over.

    Functions no recorded run enters are replayed from the state of another function
    ("synthetic entry": -SyntheticBases base states spread over the run, --call ADDR).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\oracle\function-diff32.ps1
    powershell -ExecutionPolicy Bypass -File tools\oracle\function-diff32.ps1 -Polls 200000
    powershell -ExecutionPolicy Bypass -File tools\oracle\function-diff32.ps1 -ReplayOnly
    powershell -ExecutionPolicy Bypass -File tools\oracle\function-diff32.ps1 -Only 00063b44
#>
param(
    [string]$Image = 're\import\slipstrm.img',
    [long]$Polls = 0x200000,
    [switch]$RecordOnly,
    [switch]$ReplayOnly,
    [string]$Only = '',
    [int]$Budget = 200000,
    [int]$SyntheticBases = 1,
    [int]$SynthBudget = 20000,
    [switch]$NoReport
)

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$exe = Join-Path $root 'build32\slipstrm32.exe'
$fxDir = Join-Path $root 'build32\fixtures\slipstrm'
$outDir = Join-Path $root 'build32\fixtures\slipstrm-out'

# One replay: restore the fixture, call the entry, write what it produced.
function Invoke-Replay([string[]]$Extra, [string]$state, [string]$out, [string]$call, [int]$budget)
{
    $a = @($Image, '--state', $state, '--state-out', $out, '--polls', "$budget")
    if ($call) { $a += @('--call', $call) }
    $a += $Extra
    Push-Location $root
    $txt = @(& $exe @a 2>&1 | ForEach-Object { "$_" })
    Pop-Location
    [pscustomobject]@{
        line = ($txt | Where-Object { $_ -like 'replay: *' } | Select-Object -First 1)
        err  = ($txt | Where-Object { $_ -like 'unsupported opcode*' -or $_ -like 'cpu: STOP*' } | Select-Object -First 1)
        bad  = ($txt | Where-Object { $_ -like 'guest: call to 0x*' -or $_ -like 'guest: re-entry*' } | Select-Object -First 1)
    }
}

# What a pair of replays proved.  `ok`, `differs`, or why the comparison cannot say
# anything: `budget` (the function waits on the clock, so the two replays stopped at
# different depths and the states are not comparable), `exit` (it terminated the program),
# `data` (the entry has no instructions - a table the sweep turned into a function) or
# `interp` (the interpreter refused the bytes).
function Get-Verdict([object]$r, [object]$o, [int]$diffCode, [bool]$synthetic)
{
    if ($null -eq $r.line -and $null -eq $o.line) { return 'data' }
    if ($diffCode -eq 0) { return 'ok' }
    if ($synthetic -and ($r.bad -or $o.bad)) { return 'wildjump' }
    if ($o.err -or $r.err) { return 'interp' }
    if (($r.line -match 'cause=budget') -or ($o.line -match 'cause=budget')) { return 'budget' }
    return 'differs'
}

Push-Location $root
try {
    if (-not (Test-Path $exe)) { throw "missing $exe - build with tools\recomp32\build32.ps1" }
    New-Item -ItemType Directory -Force -Path $fxDir, $outDir | Out-Null

    # ------------------------------------------------------------- record ---
    if (-not $ReplayOnly) {
        $scenarios = @(
            @{ name = 'logo / no input'; args = @() },
            @{ name = 'menu walk';      args = @() }   # the SLIP_PRESS/SLIP_MOUSE env carries the script
        )
        foreach ($s in $scenarios) {
            Write-Host "=== record ($($s.name), $Polls polls)"
            Push-Location $root
            & $exe $Image --oracle --polls $Polls --state-dir $fxDir 2>&1 |
                Where-Object { "$_" -like 'state: recorded*' } | ForEach-Object { "$_" }
            Pop-Location
        }
    }
    if ($RecordOnly) { return }

    # ------------------------------------------------------------- replay ---
    $files = @(Get-ChildItem -Path $fxDir -Filter 'fn_*.bin' | Sort-Object Name)
    if ($Only) { $files = @($files | Where-Object { $_.BaseName -eq "fn_$Only" }) }
    if ($files.Count -eq 0) { throw "no fixtures in $fxDir - run without -ReplayOnly first" }

    $all = @(Select-String -Path 're\recomp32\slipstrm_recomp.h' -Pattern '^void (fn_[0-9a-f]{8})\(void\);' |
        ForEach-Object { $_.Matches[0].Groups[1].Value } | Sort-Object -Unique)

    $verdict = @{}
    $causes = @{}
    $entries = 0

    foreach ($f in $files) {
        $name = $f.BaseName
        $addr = $name -replace '^fn_', ''
        $a = Join-Path $outDir "$name-tr.bin"
        $b = Join-Path $outDir "$name-ora.bin"
        $r = Invoke-Replay @() $f.FullName $a '' $Budget
        $o = Invoke-Replay @('--oracle') $f.FullName $b '' $Budget
        $cause = 'none'
        if ($r.line -match 'cause=(\w+)') { $cause = $matches[1] }
        if (-not $causes.ContainsKey($cause)) { $causes[$cause] = 0 }
        $causes[$cause]++
        $entries++
        $d = @(& $exe $Image '--diff-state' $a '--diff-state' $b 2>&1 | ForEach-Object { "$_" })
        $code = $LASTEXITCODE
        $v = Get-Verdict $r $o $code $false
        $verdict[$name] = $v
        if ($v -eq 'ok') {
            Write-Host ("{0,-12} {1,-7} ok" -f $name, $cause)
            Remove-Item -Force $a, $b -ErrorAction SilentlyContinue
        }
        else {
            Write-Host ("{0,-12} {1,-7} {2}" -f $name, $cause, $v.ToUpper()) -ForegroundColor Red
            $d | Where-Object { $_ -like 'state diff:*' } | Select-Object -First 10 | ForEach-Object { Write-Host "    $_" }
            if ($r.line -ne $o.line) { Write-Host "    translation: $($r.line)"; Write-Host "    oracle     : $($o.line)" }
        }
    }

    # ---------------------------------------------- synthetic entries ---
    $missing = @($all | Where-Object { -not $verdict.ContainsKey($_) })
    $bases = @($files | Select-Object -First ([Math]::Min($SyntheticBases, $files.Count)))
    if ($bases.Count -gt 0 -and $missing.Count -gt 0) {
        Write-Host ""
        Write-Host ("=== synthetic entries: {0} functions x {1} base state(s)" -f $missing.Count, $bases.Count)
        foreach ($m in $missing) {
            $addr = $m -replace '^fn_', ''
            $seen = @()
            $passed = $false
            $buggy = $false
            $bi = 0
            foreach ($base in $bases) {
                $bi++
                $a = Join-Path $outDir "syn-$addr-$bi-tr.bin"
                $b = Join-Path $outDir "syn-$addr-$bi-ora.bin"
                $r = Invoke-Replay @() $base.FullName $a $addr $SynthBudget
                $o = Invoke-Replay @('--oracle') $base.FullName $b $addr $SynthBudget
                $d = @(& $exe $Image '--diff-state' $a '--diff-state' $b 2>&1 | ForEach-Object { "$_" })
                $code = $LASTEXITCODE
                $v = Get-Verdict $r $o $code $true
                Remove-Item -Force $a, $b -ErrorAction SilentlyContinue
                if ($v -eq 'ok') { $passed = $true; continue }
                if ($v -eq 'differs') {
                    $buggy = $true
                    Write-Host ("{0} (base {1}) DIFFERS" -f $m, $base.BaseName)
                    $d | Where-Object { $_ -like 'state diff:*' } | Select-Object -First 8 | ForEach-Object { Write-Host "    $_" }
                    continue
                }
                $seen += $v
            }
            if ($buggy) { $verdict[$m] = 'differs' }
            elseif ($passed) { $verdict[$m] = 'ok' }
            elseif (($seen | Where-Object { $_ -ne 'data' }).Count -eq 0) { $verdict[$m] = 'data' }
            else { $verdict[$m] = ($seen | Select-Object -First 1) }
        }
    }

    # ---------------------------------------------------------- score ---
    $counts = @{}
    foreach ($k in $verdict.Keys) {
        $v = $verdict[$k]
        if (-not $counts.ContainsKey($v)) { $counts[$v] = 0 }
        $counts[$v]++
    }
    $ok = [int]$counts['ok']
    $differs = [int]$counts['differs']
    $data = [int]$counts['data']
    $waits = [int]$counts['budget']
    $unreached = $all.Count - $verdict.Count
    $code = $all.Count - $data

    Write-Host ""
    Write-Host ("slipstrm: {0} of {1} functions validated ({2:0.0} % of the {3} that are code); {4} fixtures replayed" -f `
        $ok, $code, (100.0 * $ok / [Math]::Max(1, $code)), $code, $entries)
    Write-Host ("      {0} not reached yet, {1} diverging, {2} waits on the clock, {3} data entry points" -f `
        $unreached, $differs, $waits, $data)
    if ($differs -gt 0) {
        Write-Host ("      diverging: " + (($verdict.Keys | Where-Object { $verdict[$_] -eq 'differs' } | Sort-Object) -join ' '))
    }
    if ($waits -gt 0) {
        Write-Host ("      waits on the clock (raise -Budget): " + (($verdict.Keys | Where-Object { $verdict[$_] -eq 'budget' } | Sort-Object) -join ' '))
    }
    if (-not $NoReport) {
        Write-Host ("      causes: " + (($causes.Keys | Sort-Object | ForEach-Object { "$_=$($causes[$_])" }) -join ' '))
    }
    exit ([int]($differs -gt 0))
}
finally {
    Pop-Location
}
