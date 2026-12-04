<#
.SYNOPSIS
    Reports the Linear Executable (LE) header of a DOS/4GW-bound MS-DOS executable.

.DESCRIPTION
    DOS/4GW programs are MZ files whose e_lfanew is unusable (e_lfarlc overlaps it), so
    the LE header is located by scanning for the "LE\0\0" signature.  This prints the
    header fields, the object table (virtual size, base, flags, first page, page count)
    and the page map entries of the entry point, which is what a le-image.ps1 / LePrep
    pair needs to build the flat load image.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\ghidra\le-info.ps1 -Exe "res\game\SLIPSTRM.EXE"
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$Exe
)

$ErrorActionPreference = 'Stop'
$b = [System.IO.File]::ReadAllBytes((Resolve-Path $Exe).Path)

if ($b.Length -lt 0x40 -or $b[0] -ne 0x4D -or $b[1] -ne 0x5A) {
    throw "$Exe is not an MZ file"
}

# Find "LE\0\0".  A plain for-loop over ~1 MB is fine, but [Array]::IndexOf is faster.
$le = -1
$i = 0
while (($i = [System.Array]::IndexOf($b, [byte]0x4C, $i)) -ge 0 -and $i -lt $b.Length - 4) {
    if ($b[$i + 1] -eq 0x45 -and $b[$i + 2] -eq 0 -and $b[$i + 3] -eq 0) { $le = $i; break }
    $i++
}
if ($le -lt 0) {
    throw "$Exe has no LE header (it is a plain MZ program, e.g. INSTALL.EXE/LOADPATS.EXE)"
}

function U16([int]$off) { return [BitConverter]::ToUInt16($b, $le + $off) }
function U32([int]$off) { return [BitConverter]::ToUInt32($b, $le + $off) }

$pageSize  = U32 0x28
$pageCount = U32 0x14
$lastPage  = U32 0x2C
$eipObject = U32 0x18
$eip       = U32 0x1C
$espObject = U32 0x20
$esp       = U32 0x24
$objectTable = $le + (U32 0x40)
$objectCount = U32 0x44
$pageMap     = $le + (U32 0x48)

$objects = @()
for ($n = 0; $n -lt $objectCount; $n++) {
    $e = $objectTable + $n * 24
    $objects += [pscustomobject]@{
        Number   = $n + 1
        VSize    = [BitConverter]::ToUInt32($b, $e)
        Base     = [BitConverter]::ToUInt32($b, $e + 4)
        Flags    = [BitConverter]::ToUInt32($b, $e + 8)
        FirstPage = [BitConverter]::ToUInt32($b, $e + 12)
        PageCount = [BitConverter]::ToUInt32($b, $e + 16)
    }
}

$cpuName = @{ 1 = '80286'; 2 = '80386'; 3 = '80486' }[[int](U16 0x08)]
if (-not $cpuName) { $cpuName = '0x{0:X}' -f (U16 0x08) }
$osName = @{ 1 = 'DOS'; 2 = 'OS/2'; 3 = 'Windows' }[[int](U16 0x0A)]
if (-not $osName) { $osName = '0x{0:X}' -f (U16 0x0A) }

"LE header       : 0x{0:X} (file size 0x{1:X})" -f $le, $b.Length
"format level    : 0x{0:X}  cpu {1}  os {2}  module flags 0x{3:X}" -f (U32 0x04), $cpuName, $osName, (U32 0x10)
"pages           : {0} x 0x{1:X} (last page 0x{2:X})" -f $pageCount, $pageSize, $lastPage
"entry           : obj {0}:0x{1:X}  (linear 0x{2:X})" -f $eipObject, $eip, ($objects[$eipObject - 1].Base + $eip)
"stack           : obj {0}:0x{1:X}  (top 0x{2:X})" -f $espObject, $esp, ($objects[$espObject - 1].Base + $esp)
"object table    : 0x{0:X}  entries {1}" -f (U32 0x40), $objectCount
"page map table  : 0x{0:X}" -f (U32 0x48)
""
"objects:"
$objects | Format-Table Number, @{n = 'VSize'; e = { '0x{0:X}' -f $_.VSize } },
    @{n = 'Base'; e = { '0x{0:X}' -f $_.Base } }, @{n = 'Flags'; e = { '0x{0:X}' -f $_.Flags } },
    @{n = 'End'; e = { '0x{0:X}' -f ($_.Base + $_.VSize) } }, FirstPage, PageCount -AutoSize | Out-String -Width 120

$entryObject = $objects[$eipObject - 1]
$entryPage = [int][math]::Floor($eip / $pageSize)
$entryPageIndex = $entryObject.FirstPage + $entryPage
$mapEntry = [BitConverter]::ToUInt32($b, $pageMap + $entryPageIndex * 4)
$mapOffset = [int](($mapEntry -shr 16) -band 0xFFFF)
$entryInPage = [int]($eip % $pageSize)
$entryFile = [long]$le + [long]$mapOffset * $pageSize + $entryInPage

"entry page      : object page {0} -> page map entry {1}" -f $entryPage, $entryPageIndex
"page map entry  : 0x{0:X8}  (page offset {1})" -f $mapEntry, $mapOffset
"page map first  : " + (($objects | ForEach-Object {
    $p = [BitConverter]::ToUInt32($b, $pageMap + $_.FirstPage * 4)
    "obj{0} entry {1} -> page offset {2}" -f $_.Number, $_.FirstPage, (($p -shr 16) -band 0xFFFF)
}) -join '; ')
"entry file      : 0x{0:X}  (LE + {1}*0x{2:X} + 0x{3:X})" -f $entryFile, $mapOffset, $pageSize, $entryInPage
if ($entryFile -ge 0 -and $entryFile + 16 -le $b.Length) {
    "entry bytes     : " + (($b[$entryFile..($entryFile + 15)] | ForEach-Object { '{0:X2}' -f $_ }) -join ' ')
}
""
"page data       : page map entry i has page offset i+1; a page is at"
"                  LE + pageOffset * pageSize (verified against code bytes)."
