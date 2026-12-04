<#
.SYNOPSIS
    Compares a built LE image with a memory dump of the running program.

.DESCRIPTION
    The image is "the program loaded at address 0", so at a run that loaded the module at
    LoadBase every byte has to satisfy

        dump[LoadBase + a] == image[a]

    except in the 32-bit slots the loader relocated, where it is

        dump[LoadBase + a] == image[a] + LoadBase

    (le-image.ps1 already added the object base to those slots, but not the module load
    address, which is a run-time property).  This script reports both kinds and names the
    first difference that neither rule explains - that is the byte to look at.

    It reads the <name>.layout.txt written next to the image to know the object ranges,
    so only the program's own bytes are compared and not the gaps between objects.

    How to take a dump: DOSBox-X debugger (Alt+Pause), `SELINFO cs` (flat selector),
    `MEMDUMPBIN cs:0 <len>` -> MEMDUMP.BIN in the process working directory.  Find the
    load base by searching the dump for a string whose image offset is known.

.PARAMETER Image
    The .img produced by le-image.ps1.

.PARAMETER Dump
    The memory dump.

.PARAMETER LoadBase
    The address the module was loaded at in that run.

.EXAMPLE
    verify-image.ps1 -Image re\import\slipstrm.img -Dump H:\TEMP\le\MEMDUMP.BIN -LoadBase 0x1DC000
#>
param(
    [Parameter(Mandatory = $true)][string]$Image,
    [Parameter(Mandatory = $true)][string]$Dump,
    [Parameter(Mandatory = $true)][long]$LoadBase,
    [string]$Layout = '',
    [int]$MaxReport = 12
)

$ErrorActionPreference = 'Stop'
$imgPath = (Resolve-Path $Image).Path
if (-not $Layout) { $Layout = [System.IO.Path]::ChangeExtension($imgPath, '.layout.txt') }
if (-not (Test-Path $Layout)) { throw "missing layout file $Layout (pass -Layout)" }

$img = [System.IO.File]::ReadAllBytes($imgPath)
$dmp = [System.IO.File]::ReadAllBytes((Resolve-Path $Dump).Path)

$objects = @()
foreach ($line in Get-Content $Layout) {
    if (-not $line.StartsWith('object=')) { continue }
    $f = @{}
    foreach ($kv in $line.Substring(7).Split(',')) {
        $p = $kv.IndexOf('=')
        if ($p -gt 0) { $f[$kv.Substring(0, $p)] = $kv.Substring($p + 1) }
    }
    $objects += [pscustomobject]@{
        Number = [int]$line.Substring(7).Split(',')[0]
        Base   = [long]([Convert]::ToInt64($f['base'].Substring(2), 16))
        VSize  = [long]([Convert]::ToInt64($f['vsize'].Substring(2), 16))
    }
}
if ($objects.Count -eq 0) { throw "no object= lines in $Layout" }

function Dwd([byte[]]$a, [long]$o) { [long][BitConverter]::ToUInt32($a, [int]$o) }

$totalBytes = 0
$totalDiff = 0
$totalReloc = 0
$report = New-Object System.Collections.ArrayList
foreach ($o in $objects) {
    $diff = 0; $reloc = 0; $first = -1
    $end = $o.Base + $o.VSize
    for ($a = $o.Base; $a -lt $end; $a++) {
        if ($img[[int]$a] -eq $dmp[[int]($LoadBase + $a)]) { continue }
        $diff++
        # a slot the loader relocated: some 4-byte window containing this byte satisfies
        # dump == image + LoadBase
        $explained = $false
        for ($w = [Math]::Max($o.Base, $a - 3); $w -le $a -and $w + 4 -le $end; $w++) {
            if ((Dwd $dmp ($LoadBase + $w)) -eq ((Dwd $img $w) + $LoadBase)) { $explained = $true; break }
        }
        if ($explained) { $reloc++ }
        elseif ($first -lt 0) { $first = $a }
    }
    $totalBytes += $o.VSize
    $totalDiff += $diff
    $totalReloc += $reloc
    $unexplained = $diff - $reloc
    [void]$report.Add(("obj{0}: {1} differ, {2} are relocated slots, {3} unexplained (first at 0x{4:X})" -f `
                $o.Number, $diff, $reloc, $unexplained, $(if ($first -ge 0) { $first } else { 0 })))
    if ($first -ge 0 -and $report.Count -le $MaxReport) {
        [void]$report.Add(("      img  0x{0:X5}: {1}" -f $first, ((($img[$first..([Math]::Min($first + 15, $end - 1))]) | ForEach-Object { $_.ToString('X2') }) -join ' ')))
        [void]$report.Add(("      dump 0x{0:X5}: {1}" -f $first, ((($dmp[($LoadBase + $first)..($LoadBase + [Math]::Min($first + 15, $end - 1))]) | ForEach-Object { $_.ToString('X2') }) -join ' ')))
    }
}
$report
"---"
"load base 0x{0:X}: {1} of {2} bytes differ ({3:P3}), {4} in relocated slots, {5} unexplained ({6:P4})" -f `
    $LoadBase, $totalDiff, $totalBytes, ($totalDiff / [double]$totalBytes), $totalReloc, ($totalDiff - $totalReloc), (($totalDiff - $totalReloc) / [double]$totalBytes)
