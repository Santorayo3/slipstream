# records.ps1 - decode the driver records and the entity list out of a harness memory dump.
#
#   .\records.ps1 -Drivers build32\drivers.bin            # 0x54444, --dump-mem 54444:400
#   .\records.ps1 -Entities build32\entities.bin          # 0x8C32F0, --dump-mem 8c32f0:800
#
# Byte maps: docs/formats/records.md
param(
  [string]$Drivers,
  [string]$Entities
)

$ErrorActionPreference = 'Stop'
function U16($b, $o) { [BitConverter]::ToUInt16($b, $o) }
function S16($b, $o) { [BitConverter]::ToInt16($b, $o) }
function U32($b, $o) { [BitConverter]::ToUInt32($b, $o) }
function I32($b, $o) { [BitConverter]::ToInt32($b, $o) }

if ($Drivers) {
  $d = [IO.File]::ReadAllBytes($Drivers)
  $n = U16 $d 0
  "driver records: {0} (count word at 0x54444), first record at 0x54446, stride 0x4e" -f $n
  "{0,3} {1,5} {2,8} {3,7} {4,8} {5,8} {6,5} {7,5} {8,7} {9,7} {10,7}" -f `
    '#', 'index', 'cash', 'laptime', 'total', 'bestlap', 'lap', 'rank', 'slot', 'engine', 'control'
  for ($r = 0; $r -lt $n; $r++) {
    $o = 2 + $r * 0x4e
    if ($o + 0x4e -gt $d.Length) { break }
    "{0,3} {1,5} {2,8} {3,7} {4,8} {5,8} {6,5} {7,5} 0x{8:x4} {9,7} {10,7}" -f `
      $r, (U16 $d ($o + 0x0a)), (U32 $d ($o + 0x04)), (U16 $d ($o + 0x0e)), (U32 $d ($o + 0x12)),
      (U16 $d ($o + 0x16)), (U16 $d ($o + 0x20)), (U16 $d ($o + 0x24)), (U16 $d ($o + 0x28)),
      (S16 $d ($o + 0x2a)), (S16 $d ($o + 0x2e))
  }
  "  (finished byte at +0x0d, handle at +0x1a, progress at +0x1c, backwards flag at +0x22)"
  for ($r = 0; $r -lt $n; $r++) {
    $o = 2 + $r * 0x4e
    if ($o + 0x4e -gt $d.Length) { break }
    "  rec {0}: +0x00=0x{1:x8} +0x0c=0x{2:x8} finished={3} handle=0x{4:x} progress=0x{5:x8} flags=0x{6:x8}" -f `
      $r, (U32 $d $o), (U32 $d ($o + 0x0c)), $d[$o + 0x0d], (U16 $d ($o + 0x1a)), (U32 $d ($o + 0x1c)), (U32 $d ($o + 0x3a))
  }
}

if ($Entities) {
  $e = [IO.File]::ReadAllBytes($Entities)
  "entity list at 0x8C32F0 (= [0x26628]): head count {0}, next 0x{1:x}, prev 0x{2:x}" -f `
    (U16 $e 0), (U32 $e 4), (U32 $e 8)
  "{0,6} {1,10} {2,24} {3,10} {4,8} {5,8} {6,10}" -f 'handle', 'handler', 'position (16.16)', 'speed', 'power', '+0x30', '+0xd0'
  foreach ($i in 1..18) { $h = 0xAE * $i;
    $o = $h
    if ($o + 0xd4 -gt $e.Length) { break }
    $handler = U32 $e ($o + 0x38)
    if (-not $handler) { continue }
    "0x{0:x6} 0x{1:x8} ({2,8:F3},{3,8:F3},{4,8:F3}) {5,8:x} {6,8:x} {7,8:x} {8,8:x}" -f `
      $h, $handler, ((I32 $e ($o + 0x14)) / 65536.0), ((I32 $e ($o + 0x18)) / 65536.0),
      ((I32 $e ($o + 0x1c)) / 65536.0), (U32 $e ($o + 0x2c)), (U32 $e ($o + 0x6c)),
      (U32 $e ($o + 0x30)), (U32 $e ($o + 0xd0))
  }
}
