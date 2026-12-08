<#
.SYNOPSIS
    Splits a DOS/4GW Linear Executable (LE) into the flat image that Ghidra imports
    and a layout description the pre-script uses to set up the program.

.DESCRIPTION
    A DOS/4GW program is an MZ file whose e_lfanew is unusable (the stub leaves other
    data at 0x3C), so the LE header is found by scanning for "LE\0\0".

    Every LE object is placed at its e32_vbase, which is the address space the program
    itself uses once the DLLs' bases are taken into account: the linker stores object
    relative offsets, and the loader adds the object base to them.  The image is
    therefore the program "loaded at base 0", i.e. the fixups are applied here with the
    module load address set to 0 (see below), so a stored 32-bit value is a linear
    address that Ghidra can follow.

    Page placement is not guessed.  The object page map entry for page n is a big-endian
    dword: low byte = page flags (0 legal, 3 zero-filled), high 24 bits = the 1-based
    number of the file page that holds it.  The start of the page area is found by
    testing candidate offsets against the fixup records, which are the only part of the
    file that knows where the pages really are: for every fixup the 32-bit value at
    (page, offset) must equal the plain target offset the record names.  The offset that
    makes all 17,665 records agree is the page area (0x247B0 for SLIPSTRM.EXE; nothing
    in the header states it - e32_datapage says 0x27200, which is 0x2A50 bytes past the
    end of the file).

    Applying the fixups means: value += e32_vbase[target object].  Two source types occur,
    both with an internal target and a 32-bit field: type 7 (OFFSET32), whose field becomes
    the target's linear address, and type 8 (32-bit self-relative), whose field becomes the
    distance from the field to the target - this is how the linker encodes a `CALL`/`JMP`
    to another object, and in the file the displacement is zero (`E8 00 00 00 00`): the
    loader fills it in, so an image that leaves it at zero turns every cross-object call
    into a call to its own next instruction, which pushes a return address that the callee
    never pops.  No addend, chain or import case occurs.  The source offset is a *signed*
    16-bit displacement from the page start: ten records use the negative form, where the
    32-bit field starts in the page before the one the record names (the linker records a
    field that straddles a page end in both pages it touches).  Those resolve to an address
    already patched by the other copy, so each field is relocated exactly once.

.PARAMETER Exe
    Path of the LE executable.

.PARAMETER OutDir
    Directory for <name>.img and <name>.layout.txt.

.PARAMETER ObjectBase
    Optional comma-separated list of object base addresses that overrides e32_vbase.
    DOS/4GW does not place every object where the header says: for SLIPSTRM.EXE it puts
    the automatic-data object (e32_autodata) at the next 64 KB boundary after the code
    object and the small object just below it, so the runtime bases are
    0x10000 / 0x6F000 / 0x70000 instead of the stored 0x10000 / 0x70000 / 0x80000
    (measured: object 2's interrupt handler is at load+0x6F21E, object 3's data at
    load+0x70000, and ESP = 0x70000 + 0xA6A0 is the top of object 3).
#>
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [string]$OutDir = "re\import",
    [string]$ObjectBase = ''
)

$ErrorActionPreference = 'Stop'
$exePath = (Resolve-Path $Exe).Path
$b = [System.IO.File]::ReadAllBytes($exePath)
if ($b.Length -lt 0x40 -or $b[0] -ne 0x4D -or $b[1] -ne 0x5A) { throw "$Exe is not an MZ file" }

$le = -1
for ($i = 0; $i -lt $b.Length - 4; $i++) {
    if ($b[$i] -eq 0x4C -and $b[$i + 1] -eq 0x45 -and $b[$i + 2] -eq 0 -and $b[$i + 3] -eq 0) { $le = $i; break }
}
if ($le -lt 0) { throw "$Exe has no LE header (plain MZ program?)" }

function U32([int]$o) { [BitConverter]::ToUInt32($b, $le + $o) }
function U16([int]$o) { [BitConverter]::ToUInt16($b, $le + $o) }

$pageSize = U32 0x28
$lastPageSize = U32 0x2C
$pageCount = U32 0x14
$fixupSize = U32 0x30
$eipObject = U32 0x18
$eip = U32 0x1C
$espObject = U32 0x20
$esp = U32 0x24
$objectTable = $le + [int](U32 0x40)
$objectCount = U32 0x44
$pageMap = $le + [int](U32 0x48)
$fixPageTable = [int](U32 0x68)
$fixRecTable = [int](U32 0x6C)
$dataPageField = [int](U32 0x80)

if ($pageSize -le 0) { throw "LE header has a zero page size" }
if ($fixPageTable -le 0 -or $fixRecTable -le 0) { throw "LE header has no fixup tables" }

$objects = @()
for ($n = 0; $n -lt $objectCount; $n++) {
    $e = $objectTable + $n * 24
    $objects += [pscustomobject]@{
        Number    = $n + 1
        VSize     = [BitConverter]::ToUInt32($b, $e)
        Base      = [BitConverter]::ToUInt32($b, $e + 4)
        Flags     = [BitConverter]::ToUInt32($b, $e + 8)
        FirstPage = [BitConverter]::ToUInt32($b, $e + 12)
        PageCount = [BitConverter]::ToUInt32($b, $e + 16)
    }
}

# --- object bases -------------------------------------------------------------------
function ParseHex([string]$s) {
    $t = $s.Trim()
    if ($t.StartsWith('0x') -or $t.StartsWith('0X')) { $t = $t.Substring(2) }
    return [Convert]::ToInt64($t, 16)
}
if ($ObjectBase) {
    $override = @($ObjectBase.Split(',') | Where-Object { $_.Trim() } | ForEach-Object { ParseHex $_ })
    if ($override.Count -ne $objects.Count) {
        throw "$ObjectBase names $($override.Count) bases but the module has $($objects.Count) objects"
    }
    for ($n = 0; $n -lt $objects.Count; $n++) { $objects[$n].Base = $override[$n] }
}

# --- page map: flags byte + 24-bit big-endian file page number -----------------------
# A page map entry is a big-endian dword: the low byte of the value (its last byte in
# the file) holds the page flags, the upper 24 bits hold the 1-based file page number.
# flags 0 = legal (file page given), 1 = iterated, 2 = invalid, 3 = zero-filled.
function GetPageEntry([int]$index) {
    $o = $pageMap + $index * 4
    $flags = $b[$o + 3]
    $hi = [int]$b[$o]
    $mid = [int]$b[$o + 1]
    $lo = [int]$b[$o + 2]
    $filePage = ($hi * 65536) + ($mid * 256) + $lo
    return @($flags, $filePage)
}

$pages = @()      # one entry per object page: object number, page index in object, file page, size
foreach ($o in $objects) {
    for ($p = 0; $p -lt $o.PageCount; $p++) {
        $mapIndex = [int]$o.FirstPage - 1 + $p
        if ($mapIndex -lt 0 -or $mapIndex -ge $pageCount) { throw "object $($o.Number) page $p is outside the page map" }
        $entry = GetPageEntry $mapIndex
        $flags = [int]$entry[0]
        $filePage = [int]$entry[1]
        $size = if ($filePage -eq $pageCount -and $lastPageSize -gt 0) { [int]$lastPageSize } else { [int]$pageSize }
        $pages += [pscustomobject]@{
            MapIndex = $mapIndex; Object = $o.Number; Page = $p; Flags = $flags; FilePage = $filePage
            Size = [Math]::Min($size, [int]($o.VSize - $p * $pageSize))
        }
    }
}

# fixup page numbers are indexes into the page map (global), not per object
$owner = @{}
foreach ($pg in $pages) { $owner[$pg.MapIndex] = $pg }

# --- fixup records ------------------------------------------------------------------
# Two source shapes occur, both with an internal target and a 32-bit field: type 7
# (OFFSET32) and type 8 (32-bit self-relative, the cross-object CALL/JMP).  Anything else
# is reported and left alone (the image would then contain a stale offset rather than an
# address).
$records = New-Object System.Collections.ArrayList
$skipped = 0
for ($p = 0; $p -lt $pageCount; $p++) {
    $q = $fixRecTable + [int](U32 ($fixPageTable + $p * 4))
    $stop = $fixRecTable + [int](U32 ($fixPageTable + ($p + 1) * 4))
    while ($q -lt $stop) {
        $src = $b[$le + $q]; $tgt = $b[$le + $q + 1]
        $q += 2
        $repeat = 0; $source = -1
        if ($src -band 0x20) { $repeat = [int]$b[$le + $q]; $q += 1 }
        else { $source = [int](U16 $q); $q += 2 }
        if ($tgt -band 0x40) { $obj = [int](U16 $q); $q += 2 } else { $obj = [int]$b[$le + $q]; $q += 1 }
        $target = -1
        if (($tgt -band 0x3) -eq 0 -and ($src -band 0xF) -ne 2) {
            if ($tgt -band 0x10) { $target = [long](U32 $q); $q += 4 } else { $target = [long](U16 $q); $q += 2 }
        }
        $addend = 0
        if ($tgt -band 0x4) {
            if ($tgt -band 0x20) { $addend = [long](U32 $q); $q += 4 } else { $addend = [long](U16 $q); $q += 2 }
        }
        $targets = @()
        if ($repeat -gt 0) {
            for ($r = 0; $r -lt $repeat; $r++) { $targets += [int](U16 $q); $q += 2 }
        }
        else { $targets += $source }
        $kind = $src -band 0xF
        $simple = ($kind -eq 7 -or $kind -eq 8) -and ($tgt -band 0xF) -eq 0 -and $target -ge 0
        foreach ($s in $targets) {
            if (-not $simple) { $skipped++; continue }
            [void]$records.Add([pscustomobject]@{
                    Page = $p; Offset = $s; Kind = $kind
                    TargetObject = $obj; TargetOffset = $target; Addend = $addend
                })
        }
    }
}

# --- page area: the offset where the fixup records all agree -------------------------
# Only the offset32 records can be used as evidence here: their field *is* the target's
# offset in the file, so it has to equal what the record names.  A self-relative record's
# field holds a displacement the linker never wrote (it is computed by the loader), so it
# says nothing about where the pages are.
function TestPageBase([int]$candidate, [int]$sample) {
    $step = [Math]::Max(1, [Math]::Floor($records.Count / $sample))
    $ok = 0; $n = 0
    for ($i = 0; $i -lt $records.Count; $i += $step) {
        $r = $records[$i]
        if ($r.Kind -ne 7) { continue }
        $off = [long]$r.Offset
        if ($off -ge 0x8000) { $off -= 0x10000 }     # signed: see the note at the fixups
        $fo = $le + $candidate + $r.Page * $pageSize + $off
        $n++
        if ($fo + 4 -gt $b.Length) { continue }
        if ([long]([BitConverter]::ToUInt32($b, $fo)) -eq $r.TargetOffset) { $ok++ }
    }
    return @($ok, $n)
}

$minBase = [int]($fixPageTable + $fixupSize)
$pageBytes = ($pageCount - 1) * $pageSize + $lastPageSize

# The page area is the last pageBytes of the file: "file length - pageBytes" is the offset found
# for SLIPSTRM.EXE by scanning (0x247B0), and it is the only candidate that explains every record
# of PLAYGDV.EXE / LOGO.EXE - whose page area is *not* 16-byte aligned (0x3BEA4), which the old
# 16-byte scan step skipped.  Try that offset first, then fall back to the scan.
$pageBase = -1
$direct = [int]($b.Length - $pageBytes) - $le
if ($direct -ge $minBase) {
    $t = TestPageBase $direct $records.Count
    if ($t[1] -gt 0 -and $t[0] -eq $t[1]) { $pageBase = $direct }
}
if ($pageBase -lt 0) {
    $scanStart = [int]([Math]::Floor($minBase / 4) * 4)
    for ($cand = $scanStart; $cand -lt $minBase + 0x10000 -and $cand + 0x1000 -lt $b.Length - $le; $cand += 4) {
        if ($cand -lt $minBase) { continue }
        $t = TestPageBase $cand 400
        if ($t[1] -gt 0 -and $t[0] -ge 0.98 * $t[1]) { $pageBase = $cand; break }
    }
}
if ($pageBase -lt 0) { throw "cannot locate the page area: no offset in the fixup section's tail matches the records" }

# the chosen offset has to explain (almost) every record, not just the sample
$all = TestPageBase $pageBase $records.Count
if ($all[0] -lt 0.98 * $all[1]) {
    throw ("page area 0x{0:X} explains only {1} of {2} fixup records" -f $pageBase, $all[0], $all[1])
}

$fromEnd = $b.Length - $le - $pageBytes

# --- image ---------------------------------------------------------------------------
$imageEnd = 0
foreach ($o in $objects) { if ($o.Base + $o.VSize -gt $imageEnd) { $imageEnd = $o.Base + $o.VSize } }
$image = New-Object byte[] $imageEnd

$copied = 0
foreach ($pg in $pages) {
    if ($pg.Flags -ne 0) { continue }                       # zero-filled / invalid: leave zeros
    if ($pg.FilePage -lt 1 -or $pg.FilePage -gt $pageCount) { throw "page map names file page $($pg.FilePage)" }
    if ($pg.Size -le 0) { continue }
    $fileOff = $le + $pageBase + ($pg.FilePage - 1) * $pageSize
    if ($fileOff + $pg.Size -gt $b.Length) { throw "page $($pg.Page) of object $($pg.Object) runs past the end of the file - truncated?" }
    $obj = $objects[$pg.Object - 1]
    $dst = $obj.Base + $pg.Page * $pageSize
    [Array]::Copy($b, $fileOff, $image, $dst, $pg.Size)
    $copied++
}

# --- apply the fixups (module load address 0) ---------------------------------------
# The source offset is a *signed* 16-bit displacement from the start of the page.  A 32-bit
# field whose last bytes fall past the page end is recorded twice by the linker: once in the
# page it starts in, and once in the page after it with the negative offset (page 36 offset
# 0xFFD also appears as page 37 offset 0xFFFD).  Both name the same linear address, and the
# field is patched once - DOS/4GW's relocated memory has the file's own bytes at all ten of
# these addresses (verified byte for byte against H:\TEMP\le\MEMDUMP.BIN).  Adding the page
# position to the raw offset instead put the second copy a whole 0x10000 past the field and
# its carry rewrote the two bytes behind it: the CALL at 0x44FFB read `E8 ED FC FE 00`
# instead of `E8 ED FC FE FF`, and the Single Race run called 0x01034CED - an address no
# loader ever produced.
$patched = 0
$patchedOffset = 0
$patchedRel = 0
$unpatched = 0
$straddling = 0
$patchedAt = @{}
foreach ($r in $records) {
    if ($r.TargetObject -lt 1 -or $r.TargetObject -gt $objectCount) { $unpatched++; continue }
    $pg = $owner[$r.Page]
    if ($null -eq $pg) { throw "fixup on page $($r.Page) has no owner" }
    $off = [long]$r.Offset
    if ($off -ge 0x8000) { $off -= 0x10000 }
    $lin = [long]$pg.Page * $pageSize + $off
    if ($lin -lt 0) { $unpatched++; continue }
    $addr = [long]$objects[$pg.Object - 1].Base + $lin
    if ($addr + 4 -gt $image.Length) { $unpatched++; continue }
    if ($patchedAt.ContainsKey($addr)) { $straddling++; continue }
    $patchedAt[$addr] = $true
    $delta = [long]$objects[$r.TargetObject - 1].Base + $r.Addend
    # type 7: the field becomes the target's linear address.  type 8: it becomes the
    # distance from the *field* to the target (the field's own address is `$addr`, and a
    # relative displacement is measured from the end of the 32-bit field).
    if ($r.Kind -eq 8) { $v = $delta + $r.TargetOffset - ($addr + 4) }
    else { $v = [long]([BitConverter]::ToUInt32($image, [int]$addr)) + $delta }
    $v = $v % 4294967296
    if ($v -lt 0) { $v += 4294967296 }
    [Array]::Copy([BitConverter]::GetBytes([uint32]$v), 0, $image, [int]$addr, 4)
    if ($r.Kind -eq 8) { $patchedRel++ } else { $patchedOffset++ }
    $patched++
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$base = [System.IO.Path]::GetFileNameWithoutExtension($exePath).ToLowerInvariant()
$imgPath = Join-Path $OutDir "$base.img"
[System.IO.File]::WriteAllBytes($imgPath, $image)

$entry = [long]$objects[$eipObject - 1].Base + $eip
$stack = [long]$objects[$espObject - 1].Base + $esp

$layout = Join-Path $OutDir "$base.layout.txt"
$lines = New-Object System.Collections.ArrayList
[void]$lines.Add("format=le")
[void]$lines.Add("exe=$([System.IO.Path]::GetFileName($exePath))")
[void]$lines.Add("file=0x{0:X}" -f $b.Length)
[void]$lines.Add("le_header=0x{0:X}" -f $le)
[void]$lines.Add("page_area=0x{0:X}" -f $pageBase)
[void]$lines.Add("page_size=0x{0:X}" -f $pageSize)
[void]$lines.Add("page_count=$pageCount")
[void]$lines.Add("last_page=0x{0:X}" -f $lastPageSize)
[void]$lines.Add("image=0x{0:X}" -f $image.Length)
[void]$lines.Add("image_end=0x{0:X}" -f $image.Length)
[void]$lines.Add("entry=0x{0:X}" -f $entry)
[void]$lines.Add("entry_eip=0x{0:X}" -f $eip)
[void]$lines.Add("entry_object=$eipObject")
[void]$lines.Add("stack=0x{0:X}" -f $stack)
[void]$lines.Add("stack_object=$espObject")
[void]$lines.Add("esp=0x{0:X}" -f $esp)
[void]$lines.Add("fixups=$patched")
foreach ($o in $objects) {
    [void]$lines.Add(("object={0},base=0x{1:X},vsize=0x{2:X},flags=0x{3:X},first_page={4},pages={5}" -f `
        $o.Number, $o.Base, $o.VSize, $o.Flags, $o.FirstPage, $o.PageCount))
}
[System.IO.File]::WriteAllLines($layout, $lines)

Write-Host ("{0}: LE at 0x{1:X}, {2} objects, {3} pages of 0x{4:X} at file 0x{5:X} ({6} copied)" -f `
    $base, $le, $objectCount, $pageCount, $pageSize, $pageBase, $copied)
Write-Host ("  fixups : {0} applied ({1} offset32, {2} self-relative), {3} skipped, {4} straddling duplicate(s)" -f `
    $patched, $patchedOffset, $patchedRel, ($unpatched + $skipped), $straddling)
if ($fromEnd -ne $pageBase) {
    Write-Host ("  note   : pages end 0x{0:X} bytes past the end of the file (e32_datapage says 0x{1:X})" -f `
        ($pageBase - $fromEnd), $dataPageField)
}
Write-Host ("  entry  : 0x{0:X} (obj {1}:0x{2:X})" -f $entry, $eipObject, $eip)
Write-Host ("  stack  : 0x{0:X} (obj {1}:0x{2:X})" -f $stack, $espObject, $esp)
Write-Host "  image  : $imgPath"
Write-Host "  layout : $layout"
