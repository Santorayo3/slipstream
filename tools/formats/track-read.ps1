# track-read.ps1 - reader for a track's two gameplay files inside the .RES archive.
#
#   .\track-read.ps1 -Track NORWAY            # header, the slot graph, the boxes, the route
#   .\track-read.ps1 -Track CAN -Route        # ... only the route line (compare with
#                                             #     tools/recomp32/routes/course-1.slots)
#
# Formats (docs/formats/track.md).  Everything here is relative to the start of the entry:
#
#   .TRD  slot graph                .TRC  box table + geometry
#   +0x00 u16 size                  +0x00 u16 size
#   +0x02 u16 format = 0x000A       +0x02 u16 0
#   +0x04 u16 first slot offset     +0x04 u16 format = 0x000A
#   +0x06 u16 last slot offset      +0x06 u16 end of the box table
#   +0x08 u16 pool end              +0x08 .. (not decoded)
#   +0x0A .. (not decoded)
#
#   slot record (0x22 bytes, offsets are relative to the .TRD entry base)
#   +0x00 u16 type          +0x04/+0x08/+0x0C u16 neighbour slot offset (0 = none)
#   +0x02 u16 box offset    +0x06/+0x0A/+0x0E u16 that neighbour's mesh offset
#   +0x10 u16 0             +0x12 i32 origin x, +0x16 y, +0x1A z (16.16)
#   +0x1E u16 (0x1E.. range) +0x20 u16 flags
#
#   box record (offset relative to the .TRC entry base, as stored at slot+0x02)
#   +0x00 u16 id, +0x02 u16 next?, +0x04 u16 mesh offset (0 = no geometry: not enterable)
#   +0x06 u16 ?     +0x08 3 * (i16 lo, i16 hi) = x lo/hi, y lo/hi, z lo/hi, 1/64 of 1/1024 world
param(
  [string]$Res = 'res\game\SLIPSTRM.RES',
  [Parameter(Mandatory = $true)][string]$Track,
  [switch]$Route
)

$ErrorActionPreference = 'Stop'
$key = 'SOFTWAREREFINERY'

function Entries([string]$path) {
  $fs = [IO.File]::OpenRead((Resolve-Path $path))
  try {
    $fs.Seek($fs.Length - 4, [IO.SeekOrigin]::Begin) | Out-Null
    $t = New-Object byte[] 4; $fs.Read($t, 0, 4) | Out-Null
    $dir = [BitConverter]::ToUInt32($t, 0)
    $fs.Seek($dir, [IO.SeekOrigin]::Begin) | Out-Null
    $h = New-Object byte[] 4; $fs.Read($h, 0, 4) | Out-Null
    $word = [BitConverter]::ToUInt32($h, 0); $n = $word -band 0x7fffffff
    $enc = ($word -band 0x80000000) -ne 0
    $b = New-Object byte[] ($n * 0x1c); $got = 0
    while ($got -lt $b.Length) { $r = $fs.Read($b, $got, $b.Length - $got); if ($r -le 0) { throw 'short directory' }; $got += $r }
    $out = @{}
    for ($e = 0; $e -lt $n; $e++) {
      $o = $e * 0x1c; $f = ''
      for ($i = 0; $i -lt 16; $i++) {
        $c = $b[$o + 4 + $i]; if ($enc) { $c = $c -bxor [byte][char]$key[$i] }
        $f += [char]$c
      }
      $out[$f.Substring(0, 8).Trim() + $f.Substring(8, 4).Trim()] = [pscustomobject]@{
        Offset = [BitConverter]::ToUInt32($b, $o + 0x14); Size = [BitConverter]::ToUInt32($b, $o + 0x18) }
    }
    return $out
  } finally { $fs.Close() }
}

function Blob([string]$path, $e) {
  $fs = [IO.File]::OpenRead((Resolve-Path $path))
  try {
    $fs.Seek($e.Offset, [IO.SeekOrigin]::Begin) | Out-Null
    $b = New-Object byte[] $e.Size; $got = 0
    while ($got -lt $b.Length) { $r = $fs.Read($b, $got, $b.Length - $got); if ($r -le 0) { throw 'short entry' }; $got += $r }
    return $b
  } finally { $fs.Close() }
}

function U16($b, $o) { [BitConverter]::ToUInt16($b, $o) }
function S16($b, $o) { [BitConverter]::ToInt16($b, $o) }
function I32($b, $o) { [BitConverter]::ToInt32($b, $o) }
function F1616($b, $o) { (I32 $b $o) / 65536.0 }

$arc = Entries $Res
$td = $arc["$Track.TRD"]; $tc = $arc["$Track.TRC"]
if (-not $td) { throw "no $Track.TRD in $Res" }
$slot = Blob $Res $td
$box = if ($tc) { Blob $Res $tc } else { $null }

if (-not $Route) {
  "== {0}.TRD  {1} bytes" -f $Track, $slot.Length
  "   size 0x{0:x}  format 0x{1:x}  first 0x{2:x}  last 0x{3:x}  pool end 0x{4:x}" -f `
    (U16 $slot 0), (U16 $slot 2), (U16 $slot 4), (U16 $slot 6), (U16 $slot 8)
  if ($tc) { "== {0}.TRC  {1} bytes  format 0x{2:x}  box pool end 0x{3:x}" -f $Track, $box.Length, (U16 $box 6), (U16 $box 8) }
}

# ---- walk the graph the way a driver does: the neighbour furthest along the current heading --
$first = U16 $slot 4; $last = U16 $slot 6
if (-not $first -or -not $last) { throw "$Track.TRD has no first/last slot" }
$walk = New-Object 'System.Collections.Generic.List[int]'
$cur = $first; $prev = $last; $closed = $false
for ($i = 0; $i -lt 256; $i++) {
  $walk.Add($cur)
  $ox = F1616 $slot ($cur + 0x12); $oz = F1616 $slot ($cur + 0x1a)
  $hx = $ox - (F1616 $slot ($prev + 0x12)); $hz = $oz - (F1616 $slot ($prev + 0x1a))
  $hn = [Math]::Sqrt($hx * $hx + $hz * $hz)
  if ($hn -gt 0) { $hx /= $hn; $hz /= $hn }
  $best = 0; $bestdot = -2.0
  for ($k = 0; $k -lt 3; $k++) {
    $cand = U16 $slot ($cur + 4 + 4 * $k)
    if (-not $cand -or $cand -eq $prev) { continue }
    $cx = (F1616 $slot ($cand + 0x12)) - $ox; $cz = (F1616 $slot ($cand + 0x1a)) - $oz
    $cn = [Math]::Sqrt($cx * $cx + $cz * $cz); if ($cn -le 0) { continue }
    $dot = ($cx * $hx + $cz * $hz) / $cn
    if ($walk.Contains($cand)) { $dot -= 0.5 }
    if ($dot -gt $bestdot) { $bestdot = $dot; $best = $cand }
  }
  if ($best -eq 0) { break }
  if ($best -eq $first) { $closed = $true; break }
  $prev = $cur; $cur = $best
}

if ($Route) {
  ($walk | ForEach-Object { '{0:x4}' -f $_ }) -join ','
  return
}

"== the lap: {0} slot(s), {1}" -f $walk.Count, $(if ($closed) { 'closed' } else { 'NOT closed' })
"{0,3} {1,-6} {2,-4} {3,-6} {4,22} {5,10} {6}" -f '#', 'slot', 'type', 'box', 'origin (x,y,z)', 'n0/n1/n2', 'box bounds x / y / z'
$n = 0
foreach ($s in $walk) {
  if ($n -ge 14) { '   ...'; break }
  $bo = U16 $slot ($s + 2)
  $bnd = ''
  if ($box -and ($bo + 0x14) -le $box.Length) {
    $v = @(); for ($k = 0; $k -lt 3; $k++) {
      $v += ('[{0:F2}..{1:F2}]' -f ((S16 $box ($bo + 8 + 4 * $k)) * 64 / 65536), ((S16 $box ($bo + 0xa + 4 * $k)) * 64 / 65536)) }
    $bnd = $v -join ' '
  }
  "{0,3} 0x{1:x4} {2,-4} 0x{3:x4} ({4,7:F3},{5,7:F3},{6,7:F3}) {7,4}/{8:x4}/{9:x4} {10}" -f `
    $n, $s, (U16 $slot $s), $bo, (F1616 $slot ($s + 0x12)), (F1616 $slot ($s + 0x16)), (F1616 $slot ($s + 0x1a)),
    (U16 $slot ($s + 4)), (U16 $slot ($s + 8)), (U16 $slot ($s + 0xc)), $bnd
  $n++
}
"== route: " + (($walk | ForEach-Object { '{0:x4}' -f $_ }) -join ',')
