# res-read.ps1 - reader for the Slipstream 5000 .RES archive container.
#
# Written from the format the game itself uses and checked against the shipped archives:
# see docs/formats/res-container.md.
#
#   .\res-read.ps1 -List                       # every entry: name, type, offset, size
#   .\res-read.ps1 -List -Find TRACK           # ... filtered by a substring of the name
#   .\res-read.ps1 -Extract CAN -Out can.bin   # write one entry's bytes out
#
# Layout (all little-endian):
#   file:    the payload lives flat from offset 0; the directory is at the offset named by the
#            last dword of the file, and the last entry's end == that offset (no slack).
#   dir:     dword count, bit 31 = the 8 name bytes of every entry are XOR-encrypted;
#            count * 0x1C bytes of entries follow.
#   entry:   +0x00 dword type (2 = a file; the only value the shipped archives use)
#            +0x04 8 bytes name, ASCII, space padded, XORed with "SOFTWAREFINERY" when the
#                       directory's bit 31 is set
#            +0x0C 4 bytes, one of 18 values in SLIPSTRM.RES (0x7C 0x16 0x0B 0x19 in 980 of
#                       2447 entries); not decoded yet, see the doc
#            +0x10 4 bytes "NERY", the tail of the key, stored unwrapped
#            +0x14 dword offset of the data in the file
#            +0x18 dword size in bytes
param(
  [string]$Res = 'res\game\SLIPSTRM.RES',
  [switch]$List,
  [string]$Find,
  [string]$Extract,
  [string]$Out
)

$ErrorActionPreference = 'Stop'
$key = 'SOFTWAREFINERY'

function Read-Directory([string]$path) {
  $fs = [IO.File]::OpenRead((Resolve-Path $path))
  try {
    $len = $fs.Length
    if ($len -lt 8) { throw "$path is too short to be an archive" }
    $fs.Seek($len - 4, [IO.SeekOrigin]::Begin) | Out-Null
    $tail = New-Object byte[] 4
    $fs.Read($tail, 0, 4) | Out-Null
    $dir = [BitConverter]::ToUInt32($tail, 0)
    if ($dir -ge $len) { throw ("directory offset 0x{0:x} is past the end of {1}" -f $dir, $path) }
    $fs.Seek($dir, [IO.SeekOrigin]::Begin) | Out-Null
    $head = New-Object byte[] 4
    $fs.Read($head, 0, 4) | Out-Null
    $word = [BitConverter]::ToUInt32($head, 0)
    $count = $word -band 0x7fffffff
    $enc = ($word -band 0x80000000) -ne 0
    $body = New-Object byte[] ($count * 0x1c)
    $got = 0
    while ($got -lt $body.Length) {
      $n = $fs.Read($body, $got, $body.Length - $got)
      if ($n -le 0) { throw "short directory: got $got of $($body.Length) bytes" }
      $got += $n
    }
    $entries = New-Object 'System.Collections.Generic.List[object]'
    for ($e = 0; $e -lt $count; $e++) {
      $o = $e * 0x1c
      $name = ''
      for ($i = 0; $i -lt 8; $i++) {
        $b = $body[$o + 4 + $i]
        if ($enc) { $b = $b -bxor [byte][char]$key[$i] }
        $name += [char]$b
      }
      $entries.Add([pscustomobject]@{
        Name   = $name
        Type   = [BitConverter]::ToUInt32($body, $o)
        Offset = [BitConverter]::ToUInt32($body, $o + 0x14)
        Size   = [BitConverter]::ToUInt32($body, $o + 0x18)
      })
    }
    return [pscustomobject]@{ Path = $path; Length = $len; DirOffset = $dir; Encrypted = $enc; Entries = $entries }
  } finally { $fs.Close() }
}

$arc = Read-Directory $Res

if ($List) {
  "archive {0}: {1} bytes, directory at 0x{2:x}, {3} entries, names {4}" -f `
    $arc.Path, $arc.Length, $arc.DirOffset, $arc.Entries.Count, $(if ($arc.Encrypted) { 'encrypted' } else { 'plain' })
  $sel = $arc.Entries
  if ($Find) { $sel = $sel | Where-Object { $_.Name -like "*$Find*" } }
  "{0,-10} {1,5} {2,10} {3,10} {4,10}" -f 'name', 'type', 'offset', 'size', 'end'
  foreach ($e in $sel) {
    "{0,-10} {1,5} {2,10:x} {3,10:x} {4,10:x}" -f $e.Name, $e.Type, $e.Offset, $e.Size, ($e.Offset + $e.Size)
  }
}

if ($Extract) {
  $name = $Extract.PadRight(8).Substring(0, 8)
  $e = $arc.Entries | Where-Object { $_.Name -eq $name } | Select-Object -First 1
  if (-not $e) { throw "no entry named '$name' in $Res" }
  $fs = [IO.File]::OpenRead((Resolve-Path $Res))
  try {
    $fs.Seek($e.Offset, [IO.SeekOrigin]::Begin) | Out-Null
    $buf = New-Object byte[] $e.Size
    $got = 0
    while ($got -lt $buf.Length) {
      $n = $fs.Read($buf, $got, $buf.Length - $got)
      if ($n -le 0) { throw "short entry: got $got of $($buf.Length) bytes" }
      $got += $n
    }
  } finally { $fs.Close() }
  $target = if ($Out) { $Out } else { "$($name.Trim()).bin" }
  [IO.File]::WriteAllBytes($target, $buf)
  "{0} -> {1} ({2} bytes)" -f $name, $target, $buf.Length
}
