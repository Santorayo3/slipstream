# `.SHP` - the ship and scenery meshes (work in progress)

280 entries, `0xD6`..`0x4770`.  **Status: the load and the header access are measured; the mesh
layout is not written down yet.**  What follows is exactly what machine state has proved so far, and
what the next experiment is.  No structure is guessed here.

## What is measured

Names and sizes (from the archive, `SLIPCD.RES`):

* race ships `RACER0`..`RACER9` (`0x2510`..`0x3F3A`), each with parts and fragments:
  `RACERnA/B/C/D/E`, `RACERnH`, `RACERnS`, `RACERnSD/SH/SS`, `RACERnF0/F1`, `RnFRG00..03`,
  `RnFRG50..53`;
* scenery `LON*` (London), `HAW*` (Hawaii), `EGY*` (Egypt), `NYBOAT1`, `TOKBR`, `LIBERTX`, `STAND1/2`;
* objects `GLOBE`, `FLAG`, `HYPER`, `AIRMINE`, `AMBLER`, `BOMBER`, `SEEKER`, `BLASTER`, `SCRAMBLE`,
  `DRONE*`, `CHITW*`, `FRAG`.

The game loads a `.SHP` **verbatim into guest RAM and reads it in place**.  In an attract race that
chose `RACER0`, the entry (`0x3D9C` bytes) sits at **`0x8BF430`**, and 15 563 of its 15 772 bytes are
still the file's bytes after the load.  The two hundred-odd bytes that differ are patches the loader
makes in place:

| offset | what the loader does | who |
|---|---|---|
| `+0x04` | writes `6`, then later `7` (the file's own word is `7` for `RACER0`, `0` for `HAWPALM1`, so it is *computed*, not content) | `pc=0x25CF1` / `0x26159`, `0x26167` |
| `+0x24`-strided records from `0x38` | replaces the leading `u16` with `file + 0x2F` (or `+0x30`) - a material index mapped into the track's material space | `pc=0x1A083`, caller `0x719140` |
| the tail (`0x3CFA`..) | rewrites the 16-character material names (`"REDMETAL"`, `"FLAT"`, `"INTAKES"`, `"MATTBLACK"`, `"BLUEGLASS"`, ...) | `pc=0x265E4` |

The header words the code reads (watched reads, `GUEST_WATCH_READ=8bf430:40`):

| offset | `RACER0` | `HAWPALM1` | read by | shape |
|---|---:|---:|---|---|
| `+0x00` | `0x000C` | `0x000C` | `pc=0x25CF1` (u16) | a count - 12 in both |
| `+0x02` | `0x0000` | `0x0001` | - | varies |
| `+0x04` | `0x0007` | `0x0000` | `pc=0x25CF1`, `0x26159`, `0x26167` (u16, loop bound) | **written by the loader** |
| `+0x06` | `0xFFFF` | `0xFFFF` | - | -1 |
| `+0x08` | `0x3D9C` | `0x00EE` | - | **the entry size**, as in `.TRD`/`.TRC` |
| `+0x0C` | `0x2A06` | `0x0000` | - | an offset (inside the file for RACER0) |
| `+0x10` | `0x24C4` | `0x00A8` | - | an offset |
| `+0x14` | `0x0052` | `0x0052` | `pc=0x26167` (u32) | **82 in both** - a fixed offset |
| `+0x18` | `0x3CF8` | `0x00DA` | `pc=0x26167`, `0x261D3` (u32) | an offset near the end (`0x3CFA` is the name area, `0xDA` starts a name record) |
| `+0x1C` | `0x1536` | `0x5798` | - | - |
| `+0x20`.. | `-3596,+3596, -1055,+1055, -5361,+5361` | `-12322,+15702, -21192,+16010` | - | symmetric pairs on `RACER0` (a bounding box in 1/64), **not** on `HAWPALM1` |

So the file begins with a header of at least `0x20` bytes whose words mix counts and offsets, and
`RACER0` and `HAWPALM1` do **not** share a single statically-obvious layout from `+0x18` on.

The body between `0x38` and `0x2A06` is a sequence of records.  The renderer's reads name its fields
(one captured frame, stop poll `45 210 000`, `GUEST_WATCH_READ=8bf430:3d9c`, 331 reads):

| offset in the entry | read as | value on `RACER0` | by | what it is |
|---|---:|---:|---|---|
| `0x5C, 0x80, 0xA4, 0xC8, …` | `u16` | `0x1E` (then `0x1F`, `0x1C`, `0x12`, …) | `pc=0x26189`, caller `0x71909D` | **the material index** of a face, at `+0x00` of its record |
| `0x54, 0x78, 0x9C, 0xC0, …` | `u16` | `0x4003`, `0x4004`, `0x4006`, `0x4007`, `0x4008`, `0x4009` | `pc=0x1E240`, caller `0x605B69` | **flags** at `+0x1C` of the same record |
| `0x52` (via `+0x14` = 82) | `u16` | `0x00C8` = 200 | `pc=0x26167`, caller `0x718F2B` | a field at `+0x1A` of the first record |
| `+0x14`, `+0x18` | `u32` | `0x52`, `0x3CF8` | `pc=0x26167`, `0x261D3` | offsets the walker reads once per frame |

So a face record starts at `0x38`, has its `u16` material index at `+0x00` and its `u16` flags at
`+0x1C`, and **is not a fixed size**: the read addresses step `0x24` mostly but `0x2C` in places
(`0x1C4 → 0x1F0`), so the record grows when a field is present.  That is why the stride is not being
written down from the hexdump: the rule that adds the eight bytes has to come from the walker.

The walker is `FUN_00026159` (helpers `0x26167`, `0x26189`, `0x261D3`; its caller is
`0x718xxx`), i.e. the next thing to decompile - Ghidra has it, and the emitted C is in
`re/recomp32/`.

The tail holds 16-character material names preceded by a `u16`:

```
RACER0 @0x3D0A:  "FLAT     " ... "SHINYM   " ... "COCKPIT  " ... "YELLOW   " ... "INTAKES  " ...
                 "MATTBLACK" ... "BLUEGLASS" ...
HAWPALM1 @0xDA:  01 00 "HAWTREE2        "
```

## The next experiment (what will settle the layout)

The read pattern above gives the record start (`0x38`), the material field (`+0x00`), the flags field
(`+0x1C`) and the variable stride (`0x24`/`0x2C`), but not the rule that makes it grow.  That comes
from the walker's code:

* decompile `FUN_00026159` (callers `0x718xxx`, helpers `0x26167`/`0x26189`/`0x261D3`) in Ghidra, or
  read it in `re/recomp32/slipstrm_p*.c`; the `ADD` that moves the record pointer is the stride rule;
* then check it by watching the *vertex* reads: the walker must read the vertex array next, and the
  vertex index fields must reproduce the `±3596`-style bounds at `+0x20` after the 1/64 scale.

Two further questions the same log answers:

1. are the vertices `i16` in 1/64 world units (the symmetric bounds at `+0x20` of `RACER0` suggest
   it), and does the face record hold three vertex indices or an indexed vertex list?
2. is `+0x04` (6 then 7 after the load) a count of *visible parts*, and `+0x00` = 12 a count of
   parts in the file?

Reproducing the log:

```powershell
cd build32
$env:SLIP_RES='..\res\game'
$env:SLIP_PRESS='400000:1c:100000,600000:39:100000,800000:1c:100000'
$env:GUEST_WATCH_READ='8bf430:3d9c'
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 45210000 2>&1 | Select-String 'read  008b'
```

(the load lands at poll `45 199 569`; one frame after that is enough, and the run must pick a
`RACER0` attract race - the base address is where the archive read put it, `watch #0` in the write
log says so).

## What the Unity side will need

`ShpMesh` (vertices, triangles, material slot per triangle, the material names) plus an OBJ writer
for the reference dump.  The material index the loader computes (`file + 0x2F/0x30`) maps into the
track's `.MAT` list, so `.MAT` should be decoded next - the two are checked together.
