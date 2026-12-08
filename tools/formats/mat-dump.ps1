# Dump a track's .MAT records (name, colour, texture name) from the CD archive.
param([string]$Track = 'CAN', [string]$Res = 'res\game\SLIPCD.RES')
$ErrorActionPreference = 'Stop'
$key = 'SOFTWAREREFINERY'
$fs = [IO.File]::OpenRead((Resolve-Path $Res))
try {
    $fs.Seek(-4, [IO.SeekOrigin]::End) | Out-Null
    $t = New-Object byte[] 4; $fs.Read($t, 0, 4) | Out-Null
    $dir = [BitConverter]::ToUInt32($t, 0)
    $fs.Seek($dir, [IO.SeekOrigin]::Begin) | Out-Null
    $h = New-Object byte[] 4; $fs.Read($h, 0, 4) | Out-Null
    $word = [BitConverter]::ToUInt32($h, 0); $n = $word -band 0x7fffffff
    $enc = ($word -band 0x80000000) -ne 0
    $b = New-Object byte[] ($n * 0x1c); $got = 0
    while ($got -lt $b.Length) { $r = $fs.Read($b, $got, $b.Length - $got); if ($r -le 0) { throw 'short directory' }; $got += $r }
    $found = $false
    for ($e = 0; $e -lt $n; $e++) {
        $o = $e * 0x1c; $f = ''
        for ($i = 0; $i -lt 16; $i++) { $c = $b[$o + 4 + $i]; if ($enc) { $c = $c -bxor [byte][char]$key[$i] }; $f += [char]$c }
        if ($f.Substring(0, 8).Trim() -eq $Track -and $f.Substring(8, 4).Trim() -eq '.MAT') {
            $found = $true
            $off = [BitConverter]::ToUInt32($b, $o + 0x14); $size = [BitConverter]::ToUInt32($b, $o + 0x18)
            $fs.Seek($off, [IO.SeekOrigin]::Begin) | Out-Null
            $m = New-Object byte[] $size; $fs.Read($m, 0, $size) | Out-Null
            $cnt = [BitConverter]::ToUInt16($m, 0)
            "materials in $Track.MAT: $cnt"
            for ($k = 0; $k -lt $cnt; $k++) {
                $at = 4 + $k * 46
                $name = [Text.Encoding]::ASCII.GetString($m, $at, 16).TrimEnd()
                $tex = [Text.Encoding]::ASCII.GetString($m, $at + 0x22, 12)
                $tex = $tex.Split([char]0)[0].Split([char]0xff)[0].Trim()
                "mat $k [$name] rgb($($m[$at + 0x10]),$($m[$at + 0x11]),$($m[$at + 0x12])) shift $([BitConverter]::ToUInt16($m, $at + 0x1E)) tex [$tex]"
            }
            break
        }
    }
    if (-not $found) { "no $Track.MAT" }
} finally { $fs.Close() }
