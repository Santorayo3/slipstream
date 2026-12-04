# Runs one command and kills its whole process tree if its committed memory exceeds a
# limit.
#
# Why this exists: Ghidra's memory is NOT bounded by the JVM heap.  analyzeHeadless spawns
# a native decompile.exe beside java.exe, and that process alone committed 116 GB
# (Event 2004 Resource-Exhaustion-Detector, 2026-12-04) while java.exe sat at 1.5 GB;
# Decompiler.jar exposes no option to cap it.  The commit charge - not the resident
# working set - is what exhausts the page file and takes Windows down, and most of it is
# paged out, which is why a process list shows only a couple of GB while the machine is at
# 99 %.  So the metric watched here is PrivateMemorySize64 (commit) summed over the whole
# process tree.
#
#   -Exe        executable or .bat
#   -Arguments  its arguments (quoted automatically when they contain spaces)
#   -LimitMB    tree commit ceiling in megabytes (default 12000)
#   -PollSeconds sampling interval
#   -LogFile    optional; stdout+stderr of the child go there
#
# Exits with the child's exit code, or 99 when the limit was hit.
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [string[]]$Arguments = @(),
    # One argument per line - avoids every quoting problem when the args contain spaces or
    # commas and this script is started through "powershell -File" (which cannot carry an
    # array).  Takes precedence over -Arguments.
    [string]$ArgumentFile = '',
    [int]$LimitMB = 12000,
    [int]$PollSeconds = 2,
    [string]$LogFile = ''
)

$ErrorActionPreference = 'Stop'

function Get-TreeIds([int]$rootPid) {
    $all = Get-CimInstance Win32_Process -ErrorAction SilentlyContinue |
           Select-Object ProcessId, ParentProcessId
    $ids = New-Object System.Collections.Generic.List[int]
    $ids.Add($rootPid)
    $i = 0
    while ($i -lt $ids.Count) {
        $parent = $ids[$i]; $i++
        foreach ($p in $all) {
            $pid2 = [int]$p.ProcessId
            if ([int]$p.ParentProcessId -eq $parent -and -not $ids.Contains($pid2)) { $ids.Add($pid2) }
        }
    }
    return $ids
}

function Get-TreeCommit([int]$rootPid) {
    $total = 0
    $detail = @()
    foreach ($id in (Get-TreeIds $rootPid)) {
        $proc = Get-Process -Id $id -ErrorAction SilentlyContinue
        if (-not $proc) { continue }
        $mb = [int]($proc.PrivateMemorySize64 / 1MB)
        $total += $mb
        if ($mb -gt 200) { $detail += ("{0}({1}):{2}MB" -f $proc.ProcessName, $id, $mb) }
    }
    return @{ Total = $total; Detail = ($detail -join ' ') }
}

# The command goes into a .cmd file: passing a quoted command line through
# Start-Process -ArgumentList mangles any argument that itself contains quotes.
if ($ArgumentFile) {
    $Arguments = @([IO.File]::ReadAllLines($ArgumentFile) |
                   Where-Object { $_.Trim().Length -gt 0 })
}
$quoted = @($Arguments | ForEach-Object {
    if ($_ -match '\s') { '"' + $_ + '"' } else { $_ }
})
# "call" is required: invoking a .bat directly transfers control and never comes back, so
# the exit code would never be recorded and analyzeHeadless.bat would look successful.
$line = 'call "' + $Exe + '"'
if ($quoted.Count -gt 0) { $line += ' ' + ($quoted -join ' ') }
if ($LogFile) { $line += ' > "' + $LogFile + '" 2>&1' }

$bat = Join-Path $env:TEMP ("slip-guarded-" + $PID + ".cmd")
$codeFile = Join-Path $env:TEMP ("slip-guarded-" + $PID + ".code")
$null = Remove-Item $codeFile -Force -ErrorAction SilentlyContinue
$text = "@echo off`r`ncd /d `"" + (Get-Location).Path + "`"`r`n" + $line + "`r`n" +
        "echo %ERRORLEVEL% > `"" + $codeFile + "`"`r`nexit /b 0`r`n"
[IO.File]::WriteAllText($bat, $text, [Text.Encoding]::ASCII)

$shell = $env:ComSpec
if (-not $shell) { $shell = Join-Path $env:SystemRoot 'System32\cmd.exe' }

try {
    $child = Start-Process -FilePath $shell -ArgumentList ('/c "' + $bat + '"') -PassThru -NoNewWindow
    $peak = 0
    while (-not $child.HasExited) {
        Start-Sleep -Seconds $PollSeconds
        $m = Get-TreeCommit $child.Id
        if ($m.Total -gt $peak) { $peak = $m.Total }
        if ($m.Total -gt $LimitMB) {
            Write-Host ("run-guarded: tree commit {0} MB exceeds the {1} MB limit ({2}) - killing it" -f
                $m.Total, $LimitMB, $m.Detail)
            $ids = Get-TreeIds $child.Id
            for ($k = $ids.Count - 1; $k -ge 0; $k--) {
                Stop-Process -Id $ids[$k] -Force -ErrorAction SilentlyContinue
            }
            Write-Host ("run-guarded: peak was {0} MB" -f $peak)
            if ($LogFile) {
                Add-Content -Path $LogFile -Encoding ASCII -Value ("run-guarded: killed at the {0} MB limit, peak {1} MB" -f $LimitMB, $peak)
            }
            exit 99
        }
    }
    $child.WaitForExit()
    # the child's exit code is read from the marker file: a Process object obtained through
    # Start-Process can report a null ExitCode once the handle is gone
    $code = 0
    if (Test-Path $codeFile) {
        $raw = (Get-Content $codeFile -ErrorAction SilentlyContinue | Select-Object -First 1)
        if ($raw -match '^\s*-?\d+\s*$') { $code = [int]$raw.Trim() }
    }
    Write-Host ("run-guarded: exit {0}, peak tree commit {1} MB" -f $code, $peak)
    # also into the pass log: a nested "powershell -File" writes Write-Host to the console,
    # so the pipeline's log would otherwise have no record of the peak
    if ($LogFile) {
        Add-Content -Path $LogFile -Encoding ASCII -Value ("run-guarded: exit {0}, peak tree commit {1} MB" -f $code, $peak)
    }
    exit $code
}
finally {
    Remove-Item $bat -Force -ErrorAction SilentlyContinue
    Remove-Item $codeFile -Force -ErrorAction SilentlyContinue
}
