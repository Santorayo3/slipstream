<#
.SYNOPSIS
    Per-function differential: replays every recorded function entry of the game in
    the recompiled build and in the oracle and diffs the resulting machine state.

.DESCRIPTION
    The whole-run oracle diff (see docs/oracle.md) proves parity for the frames the
    attract loop and a played game reach.  This harness cuts the run into functions:
    an interpreted run records the whole machine state at the first entry of every
    function it enters (--state-dir), then each of those states is replayed in both
    builds (--state FILE) and the state the function produced is compared byte for
    byte (--diff-state).  A difference is a translation or analysis bug in that
    function, by construction - both builds share the machine.

    Recording scenarios accumulate: a fixture that already exists is never
    overwritten, so the attract loop, a played game and any extra command line add
    their coverage together.  Delete build\fixtures\<target> to start over.

    Functions no recorded run enters are replayed from the state of another function
    ("synthetic entry", -SyntheticBases base states spread over the run).  A few
    entry points are not code at all - tables and fonts that the pre-disassembly
    sweep turned into functions - and are reported separately.

    The run also rewrites the "Validation coverage" block of README.md, so the
    percentage of validated functions is always the last measured one.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\oracle\function-diff.ps1
    powershell -ExecutionPolicy Bypass -File tools\oracle\function-diff.ps1 -Target part1 -Frames 700
    powershell -ExecutionPolicy Bypass -File tools\oracle\function-diff.ps1 -ReplayOnly
    powershell -ExecutionPolicy Bypass -File tools\oracle\function-diff.ps1 -Only 512b
#>
param(
    [ValidateSet('part1', 'part2', 'all')]
    [string]$Target = 'part2',
    [int]$Frames = 60000,
    [switch]$RecordOnly,
    [switch]$ReplayOnly,
    [string]$Only = '',
    [int]$Budget = 2000000,
    [int]$SyntheticBases = 4,
    [switch]$NoReadme
)

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

# The frame a fixture was recorded at (header: magic, version, target, entry_sp,
# frame) - used to spread the base states of the synthetic replays over the run.
function Fmt([double]$v) { return $v.ToString('0.0', [System.Globalization.CultureInfo]::InvariantCulture) }

function Get-FixtureFrame([string]$path)
{
    try {
        $fs = [System.IO.File]::OpenRead($path)
        $buf = New-Object byte[] 24
        [void]$fs.Read($buf, 0, 24)
        $fs.Close()
        return [BitConverter]::ToUInt32($buf, 20)
    }
    catch { return 0 }
}

# Run one function of one build from a fixture.  Returns the report line and the
# diagnostics that tell an invalid replay from a real divergence.
function Invoke-Replay([string]$exe, [string]$img, [string]$layout, [string]$saves,
                       [string]$state, [string]$out, [string]$call, [int]$budget)
{
    $a = @($img, $layout, '--saves', $saves)
    if ($call) { $a += @('--call', $call) }
    $a += @('--state', $state, '--state-out', $out, '--call-polls', $budget)
    $txt = @(& $exe @a 2>&1 | ForEach-Object { "$_" })
    [pscustomobject]@{
        line = ($txt | Where-Object { $_ -like 'replay: fn=*' } | Select-Object -First 1)
        err  = ($txt | Where-Object { $_ -like 'cpu86:*' } | Select-Object -First 1)
        bad  = ($txt | Where-Object { $_ -like 'machine: bad call*' } | Select-Object -First 1)
        wild = ($txt | Where-Object { $_ -like 'machine: entry *is not an instruction*' } | Select-Object -First 1)
    }
}

# What a pair of replays proved.  `ok`, `differs`, or why the comparison cannot say
# anything: `data` (the entry has no instructions - a table the sweep turned into a
# function), `interp` (the interpreter refuses the bytes), `selfmod` (the function
# writes into its own code segment, which only the interpreter sees) or `wildjump` (a
# computed call went to bytes that are not an instruction, which a static
# recompilation cannot execute at all - that only happens when a synthetic entry hands
# the function a garbage pointer, so it is `differs` for a recorded entry).
function Get-Verdict([object]$r, [object]$o, [int]$diffCode, [bool]$synthetic)
{
    if ($o.err) {
        # an entry whose first instructions the interpreter refuses is not a routine:
        # it is a table or a font (0x189 in PART1 starts mid-data, 0xffcb in PART2 is
        # the junk entry point at the end of the image)
        if ($o.err -match 'insn (\d+)' -and [int]$matches[1] -lt 10) { return 'data' }
        return 'interp'
    }
    if ($r.line -match 'exit=99' -or $o.line -match 'exit=99') { return 'data' }
    if ($diffCode -eq 0) { return 'ok' }
    if ($r.line -match 'code=(\d+)' -and [int]$matches[1] -gt 0) { return 'selfmod' }
    if ($synthetic -and ($r.wild -or $r.bad)) { return 'wildjump' }
    return 'differs'
}

Push-Location $root
try {
    $targets = if ($Target -eq 'all') { @('part1', 'part2') } else { @($Target) }
    $summary = @()

    foreach ($t in $targets) {
        $img = "re\import\$t.img"
        $layout = "re\import\$t.layout.txt"
        $recomp = "build\$t.exe"
        $oracle = "build\$t-oracle.exe"
        foreach ($e in @($img, $layout, $recomp, $oracle)) {
            if (-not (Test-Path $e)) { throw "missing $e - build with tools\recomp\build.ps1 and tools\oracle\build-oracle.ps1" }
        }

        $fx = "build\fixtures\$t"
        $outR = "$fx\out-recomp"
        $outO = "$fx\out-oracle"
        New-Item -ItemType Directory -Force -Path $fx, $outR, $outO | Out-Null
        $savesR = "build\fixtures\saves-recomp"
        $savesO = "build\fixtures\saves-oracle"

        # ---------------------------------------------------------- record ---
        if (-not $ReplayOnly) {
            if ($Only) {
                Write-Host "=== $t record fn_$Only"
                & $oracle $img $layout '--frames' $Frames '--saves' $savesO '--call' $Only '--state-out' "$fx\fn_$Only.bin" 2>&1 |
                    Where-Object { "$_" -like 'state:*' }
            }
            else {
                $scenarios = @(
                    @{ name = 'attract loop'; frames = $Frames; args = @() },
                    @{ name = 'played game';  frames = [Math]::Max($Frames, 30000); args = @('--press', '16900:1c') }
                )
                if ($t -eq 'part1') { $scenarios = @(@{ name = 'logo'; frames = $Frames; args = @() }) }
                foreach ($s in $scenarios) {
                    Write-Host "=== $t record ($($s.name), $($s.frames) frames)"
                    $recArgs = @($img, $layout, '--frames', $s.frames, '--state-dir', $fx, '--saves', $savesO) + $s.args
                    & $oracle @recArgs 2>&1 |
                        Where-Object { "$_" -like 'state:*' -or "$_" -like 'machine: exit*' }
                }
            }
        }
        if ($RecordOnly) { continue }

        # ---------------------------------------------------------- replay ---
        $files = @(Get-ChildItem -Path $fx -Filter 'fn_*.bin' | Sort-Object Name)
        if ($Only) { $files = @($files | Where-Object { $_.BaseName -eq "fn_$Only" }) }
        if ($files.Count -eq 0) { throw "no fixtures in $fx - run without -ReplayOnly first" }

        # denominators: every function EmitC emitted for this target
        $all = @(Select-String -Path "build\recompiled\$t\recomp.h" -Pattern '^void (fn_[0-9a-f]{6})\(void\);' |
            ForEach-Object { $_.Matches[0].Groups[1].Value } | Sort-Object -Unique)

        # Entry points that are not code at all.  fn_0053f9 holds the four parameter
        # bytes in front of 0x53fd: the routine patches them at run time (MOV
        # CS:[0x53f9],BP at 0x543c, read back at 0x5571) and nothing calls that address,
        # so a synthetic entry executes whatever the base state left there while the
        # static translation runs the bytes of the image (00 00 00 00) - the two cannot
        # agree by construction.  The interpreter-gap entries (fn_0090cb, fn_0099a3,
        # fn_00ffcb in PART2, fn_000189 in PART1) are recognised by their interpreter
        # error instead and are listed in the same way.
        $dataEntries = @('fn_0053f9')

        $verdict = @{}
        $detail = @{}
        $causes = @{}
        $entries = 0

        foreach ($f in $files) {
            $name = $f.BaseName
            $a = Join-Path $outR "$name.bin"
            $b = Join-Path $outO "$name.bin"
            $r = Invoke-Replay $recomp $img $layout $savesR $f.FullName $a '' $Budget
            $o = Invoke-Replay $oracle $img $layout $savesO $f.FullName $b '' $Budget
            $cause = 'none'
            if ($r.line -match 'cause=(\w+)') { $cause = $matches[1] }
            if (-not $causes.ContainsKey($cause)) { $causes[$cause] = 0 }
            $causes[$cause]++
            $entries++
            $d = @(& $recomp $img $layout '--diff-state' $a '--diff-state' $b 2>&1 | ForEach-Object { "$_" })
            $code = $LASTEXITCODE
            $v = Get-Verdict $r $o $code $false
            $verdict[$name] = $v
            if ($v -eq 'ok') {
                Write-Host ("{0,-12} {1,-7} ok" -f $name, $cause)
                Remove-Item -Force $a, $b -ErrorAction SilentlyContinue
            }
            else {
                $detail[$name] = $d
                Write-Host ("{0,-12} {1,-7} {2}" -f $name, $cause, $v.ToUpper()) -ForegroundColor Red
                if ($v -ne 'data' -and $v -ne 'interp') {
                    $d | Where-Object { $_ -notlike 'state diff:*' } | Select-Object -First 12 |
                        ForEach-Object { Write-Host "    $_" }
                    if ($r.line -ne $o.line) { Write-Host "    recomp: $($r.line)"; Write-Host "    oracle: $($o.line)" }
                }
                elseif ($o.err) { Write-Host "    $($o.err)" }
            }
        }

        # ---------------------------------------------- synthetic entries ---
        $missing = @($all | Where-Object { -not $verdict.ContainsKey($_) })
        $baseFixtures = @($files | ForEach-Object { [pscustomobject]@{ path = $_.FullName; frame = (Get-FixtureFrame $_.FullName) } } |
            Sort-Object frame)
        $bases = @()
        if ($SyntheticBases -gt 0 -and $baseFixtures.Count -gt 0) {
            $k = [Math]::Min($SyntheticBases, $baseFixtures.Count)
            for ($i = 0; $i -lt $k; $i++) {
                $idx = [int]([Math]::Floor($i * ($baseFixtures.Count - 1) / [Math]::Max(1, $k - 1)))
                $bases += $baseFixtures[$idx]
            }
        }
        if ($bases.Count -gt 0 -and $missing.Count -gt 0) {
            Write-Host ""
            Write-Host ("=== {0} synthetic entries: {1} functions x {2} base states" -f $t, $missing.Count, $bases.Count)
            foreach ($m in $missing) {
                if ($dataEntries -contains $m) {
                    Write-Host ("{0,-12} data" -f $m)
                    $verdict[$m] = 'data'
                    continue
                }
                $addr = $m -replace '^fn_', ''
                $seen = @()
                $passed = $false
                $buggy = $false
                $bi = 0
                foreach ($base in $bases) {
                    $bi++
                    $a = Join-Path $outR "syn-$addr-$bi.bin"
                    $b = Join-Path $outO "syn-$addr-$bi.bin"
                    $r = Invoke-Replay $recomp $img $layout $savesR $base.path $a $addr $Budget
                    $o = Invoke-Replay $oracle $img $layout $savesO $base.path $b $addr $Budget
                    $d = @(& $recomp $img $layout '--diff-state' $a '--diff-state' $b 2>&1 | ForEach-Object { "$_" })
                    $code = $LASTEXITCODE
                    $v = Get-Verdict $r $o $code $true
                    Remove-Item -Force $a, $b -ErrorAction SilentlyContinue
                    if ($v -eq 'ok') { $passed = $true; continue }
                    # A difference that is neither self-modifying code nor an interpreter
                    # gap is a real bug and is reported whatever the other bases say.
                    if ($v -eq 'differs') {
                        $buggy = $true
                        Write-Host ("{0} (base frame {1}) DIFFERS" -f $m, $base.frame)
                        $d | Where-Object { $_ -notlike 'state diff:*' } | Select-Object -First 10 |
                            ForEach-Object { Write-Host "    $_" }
                        if ($r.line -ne $o.line) { Write-Host "    recomp: $($r.line)"; Write-Host "    oracle: $($o.line)" }
                        continue
                    }
                    if ($v -eq 'selfmod') {
                        Write-Host ("{0} (base frame {1}) self-modifying code (code={2})" -f $m, $base.frame, $r.line)
                    }
                    elseif ($o.err) { Write-Host ("{0} (base frame {1}) {2}: {3}" -f $m, $base.frame, $v, $o.err) }
                    else { Write-Host ("{0} (base frame {1}) {2}" -f $m, $base.frame, $v) }
                    $seen += $v
                }
                if ($buggy) { $verdict[$m] = 'differs' }
                elseif ($passed) { $verdict[$m] = 'ok' }
                elseif (($seen | Where-Object { $_ -ne 'data' }).Count -eq 0) { $verdict[$m] = 'data' }
                elseif ($seen -contains 'selfmod') { $verdict[$m] = 'selfmod' }
                elseif ($seen -contains 'wildjump') { $verdict[$m] = 'wildjump' }
                else { $verdict[$m] = 'interp' }
            }
        }

        # ---------------------------------------------------------- score ---
        $counts = @{}
        foreach ($k2 in $verdict.Keys) {
            $v = $verdict[$k2]
            if (-not $counts.ContainsKey($v)) { $counts[$v] = 0 }
            $counts[$v]++
        }
        $okCount = [int]$counts['ok']
        $dataCount = [int]$counts['data']
        $interpCount = [int]$counts['interp']
        $selfmod = [int]$counts['selfmod']
        $wildjump = [int]$counts['wildjump']
        $differs = [int]$counts['differs']
        $unreached = $all.Count - $verdict.Count
        $codeCount = $all.Count - $dataCount
        $pct = 100.0 * $okCount / [Math]::Max(1, $codeCount)
        $synth = 0
        foreach ($k2 in $verdict.Keys) {
            if ($verdict[$k2] -eq 'ok' -and -not (Test-Path (Join-Path $fx "$k2.bin"))) { $synth++ }
        }

        Write-Host ""
        Write-Host ("{0}: {1} of {2} functions validated ({3} % of the {4} that are code); {5} from a recorded entry, {6} from a synthetic one" -f `
            $t.ToUpper(), $okCount, $codeCount, (Fmt $pct), $codeCount, ($okCount - $synth), $synth)
        Write-Host ("      {0} not reached yet, {1} diverging, {2} self-modifying, {3} wild jump, {4} interpreter gap, {5} data entry points" -f `
            $unreached, $differs, $selfmod, $wildjump, $interpCount, $dataCount)
        if ($differs -gt 0) {
            Write-Host ("      diverging: " + (($verdict.Keys | Where-Object { $verdict[$_] -eq 'differs' } | Sort-Object) -join ' '))
        }
        if ($dataCount -gt 0) {
            ($verdict.Keys | Where-Object { $verdict[$_] -eq 'data' -or $verdict[$_] -eq 'interp' } | Sort-Object) |
                Set-Content -Path "$fx\data-entries.txt" -Encoding ASCII
        }

        $summary += [pscustomobject]@{
            target    = $t
            total     = $all.Count
            code      = $codeCount
            validated = $okCount
            synth     = $synth
            data      = $dataCount
            interp    = $interpCount
            selfmod   = $selfmod
            wildjump  = $wildjump
            differs   = $differs
            unreached = $unreached
            entries   = $entries
            causes    = $causes
        }
    }

    # ------------------------------------------------------------- report ---
    if (-not $NoReadme) {
        $readme = 'README.md'
        $table = @('| program | functions | validated | coverage | entered by a recorded run |',
                   '|---|---|---|---|---|')
        foreach ($s in $summary) {
            $pct = 100.0 * $s.validated / [Math]::Max(1, $s.code)
            $table += ("| {0} | {1} | {2} | **{3} %** | {4} |" -f `
                $(if ($s.target -eq 'part1') { 'PART1 (logo)' } else { 'PART2 (game)' }),
                $s.code, $s.validated, (Fmt $pct), ($s.entries))
        }
        $table += ''
        $table += ('*validated* = the function was replayed on its own in both builds (the recompiled C and the original bytes on the same runtime) and produced a byte-identical machine state: registers, guest RAM, the video card, the DOS/BIOS state.  The entry state is either a real call recorded during a run of the game or, for code the shipped data never runs, the state of another function (*synthetic entry*).  Entry points that are not code (tables and fonts the pre-disassembly turned into functions) are excluded from the denominator.  See [docs/oracle.md](docs/oracle.md); regenerate with `powershell -ExecutionPolicy Bypass -File tools\oracle\function-diff.ps1`.')
        $block = ($table -join "`r`n")
        $text = [System.IO.File]::ReadAllText($readme)
        $begin = '<!-- coverage:begin -->'
        $end = '<!-- coverage:end -->'
        if ($text.Contains($begin) -and $text.Contains($end)) {
            $i = $text.IndexOf($begin) + $begin.Length
            $j = $text.IndexOf($end)
            $text = $text.Substring(0, $i) + "`r`n" + $block + "`r`n" + $text.Substring($j)
        }
        else {
            $text += "`r`n## Validation coverage`r`n`r`n" + $begin + "`r`n" + $block + "`r`n" + $end + "`r`n"
        }
        [System.IO.File]::WriteAllText($readme, $text, (New-Object System.Text.UTF8Encoding($false)))
        Write-Host "README.md: coverage block updated"
    }

    $bad = ($summary | Measure-Object -Property differs -Sum).Sum
    exit ([int]($bad -gt 0))
}
finally {
    Pop-Location
}
