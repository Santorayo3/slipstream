<#
.SYNOPSIS
    Splits an MS-DOS MZ executable into the load-module image that Ghidra imports
    and a layout description the pre-script uses to set up the program.

.DESCRIPTION
    The MZ header is not part of the loaded image: DOS loads the file from
    e_cparhdr*16 to EOF at the load segment.  Removing the header therefore turns
    the file into a flat image whose offsets are the real-mode linear addresses
    (segment*16 + offset) of the running program, which is exactly what the
    x86:LE:16:Real Mode language expects (segment(base,inner) = base*16+inner).

    Segment values inside the image are relative to the load module, so with the
    image based at 0 they already are the segment numbers the program uses.

.PARAMETER Exe
    Path of the MZ executable.

.PARAMETER OutDir
    Directory for <name>.img and <name>.layout.txt.
#>
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [string]$OutDir = "re\import"
)

$ErrorActionPreference = 'Stop'
$exePath = (Resolve-Path $Exe).Path
$d = [System.IO.File]::ReadAllBytes($exePath)
if ($d[0] -ne 0x4D -or $d[1] -ne 0x5A) { throw "$Exe is not an MZ executable" }

$cblp     = [BitConverter]::ToUInt16($d, 0x02)
$cp       = [BitConverter]::ToUInt16($d, 0x04)
$crlc     = [BitConverter]::ToUInt16($d, 0x06)
$cparhdr  = [BitConverter]::ToUInt16($d, 0x08)
$minalloc = [BitConverter]::ToUInt16($d, 0x0A)
$maxalloc = [BitConverter]::ToUInt16($d, 0x0C)
$ss       = [BitConverter]::ToUInt16($d, 0x0E)
$sp       = [BitConverter]::ToUInt16($d, 0x10)
$ip       = [BitConverter]::ToUInt16($d, 0x14)
$cs       = [BitConverter]::ToUInt16($d, 0x16)
$lfarlc   = [BitConverter]::ToUInt16($d, 0x18)
$ovno     = [BitConverter]::ToUInt16($d, 0x1A)

$load = $cparhdr * 16
if ($load -ge $d.Length) { throw "header size $load is larger than the file" }
$image = New-Object byte[] ($d.Length - $load)
[Array]::Copy($d, $load, $image, 0, $image.Length)

$relocs = New-Object System.Collections.ArrayList
$segCount = @{}
for ($i = 0; $i -lt $crlc; $i++) {
    $off = [BitConverter]::ToUInt16($d, $lfarlc + 4 * $i)
    $seg = [BitConverter]::ToUInt16($d, $lfarlc + 4 * $i + 2)
    $site = $seg * 16 + $off
    if ($site + 2 -gt $image.Length) { throw ("relocation {0} site 0x{1:X} outside the image" -f $i, $site) }
    $value = [BitConverter]::ToUInt16($image, $site)
    [void]$relocs.Add([pscustomobject]@{ Site = $site; Value = $value })
    if (-not $segCount.ContainsKey($value)) { $segCount[$value] = 0 }
    $segCount[$value]++
}

# The linker emits one relocated segment constant per far/near data reference it
# had to resolve; in a small/compact model program every one of them is DGROUP.
# The most frequent value is used as the data segment, and only when the whole
# relocation table agrees is the image a clean two-segment layout (code at 0,
# data at DGROUP) that can be split into separate memory blocks.
$dgroup = -1
$uniform = $false
if ($segCount.Count -gt 0) {
    $dgroup = ($segCount.GetEnumerator() | Sort-Object -Property Value -Descending | Select-Object -First 1).Key
    $uniform = ($segCount.Count -eq 1)
}
$codeEnd = if ($uniform) { $dgroup * 16 } else { -1 }
if ($uniform -and ($codeEnd -le 0 -or $codeEnd -ge $image.Length)) { $uniform = $false; $codeEnd = -1 }

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$base = [System.IO.Path]::GetFileNameWithoutExtension($exePath).ToLowerInvariant()
$imgPath = Join-Path $OutDir "$base.img"
[System.IO.File]::WriteAllBytes($imgPath, $image)

$entry = $cs * 16 + $ip
$stackBase = $ss * 16

$layout = Join-Path $OutDir "$base.layout.txt"
$lines = New-Object System.Collections.ArrayList
[void]$lines.Add("exe=$([System.IO.Path]::GetFileName($exePath))")
[void]$lines.Add(("file={0}" -f $d.Length))
[void]$lines.Add(("header=0x{0:X}" -f $load))
[void]$lines.Add(("image={0}" -f $image.Length))
[void]$lines.Add(("image_end=0x{0:X}" -f $image.Length))
[void]$lines.Add(("entry=0x{0:X}" -f $entry))
[void]$lines.Add(("cs=0x{0:X}" -f $cs))
[void]$lines.Add(("ip=0x{0:X}" -f $ip))
[void]$lines.Add(("ss=0x{0:X}" -f $ss))
[void]$lines.Add(("sp=0x{0:X}" -f $sp))
[void]$lines.Add(("stack=0x{0:X}" -f $stackBase))
[void]$lines.Add(("reloc_count={0}" -f $crlc))
[void]$lines.Add(("minalloc={0}" -f $minalloc))
[void]$lines.Add(("maxalloc={0}" -f $maxalloc))
[void]$lines.Add(("overlay={0}" -f $ovno))
[void]$lines.Add(("uniform={0}" -f ([int]$uniform)))
[void]$lines.Add(("dgroup=0x{0:X}" -f $dgroup))
[void]$lines.Add(("code_end=0x{0:X}" -f $(if ($uniform) { $codeEnd } else { 0 })))
foreach ($r in $relocs) {
    [void]$lines.Add(("reloc=0x{0:X},0x{1:X}" -f $r.Site, $r.Value))
}
[System.IO.File]::WriteAllLines($layout, $lines)

Write-Host ("{0}: image {1} bytes (header {2}), entry 0x{3:X}, data seg 0x{4:X}, code end 0x{5:X}, stack 0x{6:X}, relocs {7}" -f `
    $base, $image.Length, $load, $entry, $dgroup, $(if ($uniform) { $codeEnd } else { 0 }), $stackBase, $crlc)
Write-Host "  image  : $imgPath"
Write-Host "  layout : $layout"
