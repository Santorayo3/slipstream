# `.SHP` - the ship and scenery meshes (work in progress)

280 entries, `0xD6`..`0x4770`.  **Status: the load, the header, both tables and the face-record stride
are proved; the vertex semantics are not.**  What follows is exactly what the code and machine state
have established so far, and what the next experiment is.  Nothing is guessed here.

## What the walker's code says (`FUN_00026167`, helpers `0x261D3`, `0x25CF1`)

```c
FUN_00026167(mesh):
    [0x25C44] = mesh
    if (mesh[0x18] == 0) goto end          ; +0x18 = offset of the NAME table
    if (mesh[0x14] == 0) goto end          ; +0x14 = offset of the FACE table
    p = mesh + mesh[0x14]                  ; RACER0: +0x52
    n = u16[p]                             ; 200
    mesh[0x04] |= 1                        ; the loader-set flag word
    p += 2                                 ; 0x54 = the first record
    repeat n times:
        material = u16[p + 8]              ; the face's material index (0x5C in record 0)
        FUN_000261D3(material, mesh)       ; maps it and rewrites the name table entry
        record[8] = material               ; restored - the patch is temporary
        FUN_00026020(p, mesh)              ; the geometry pass
```

and `FUN_000261D3` walks the name table:

```c
FUN_000261D3(material, mesh):
    if (mesh[0x18] == 0) return
    t = mesh + mesh[0x18]                  ; RACER0: +0x3CF8
    n = u16[t]                             ; number of names
    p = t + 2
    repeat n times:
        if (u16[p + 0x10] >= material) { rewrite the 16-byte name at p; return }
        p += 0x12
```

So the two tables are:

```
+0x14 -> u16 faceCount, then faceCount face records from +0x16 (RACER0: 200 records at 0x54)
         face record (measured fields):
           +0x00  u16  flags           0x4003, 0x4004, 0x4006, 0x4007, 0x4008, 0x4009 on RACER0
           +0x08  u16  material index  0xFF = none; otherwise a small index the renderer maps to +0x2F/+0x30
+0x18 -> u16 nameCount, then nameCount 0x12-byte records (RACER0: 16 bytes of name + index)
           +0x00  16 bytes  material name, space padded ("FLAT     ", "MATTBLACK", "BLUEGLASS", ...)
           +0x10  u16       the material index that name applies to
```

The face record is **not a fixed size in the file's own terms**: the read addresses step `0x24`
mostly but `0x2C` in places, so a record grows by eight bytes under a condition `FUN_00026020`
applies (the geometry pass, which is the next function to read - it holds the vertex/face decode).

The material index the renderer computes (`file + 0x2F`, or `+0x30` for some values) is a remap into
the track's material space: the name table is what ties a face to a `.MAT` name, which is why `.MAT`
is the next format.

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
| each face record's `+0x08` | replaces the material index with `file + 0x2F` (or `+0x30`) while the face is drawn, then restores it | `pc=0x1A083`, caller `0x719140`; restore in `FUN_00026167` |
| the name table (`+0x18` onwards) | rewrites the 16-character material names (`"REDMETAL"`, `"FLAT"`, `"INTAKES"`, `"MATTBLACK"`, `"BLUEGLASS"`, ...) | `pc=0x265E4` |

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
`RACER0` and `HAWPALM1` do **not** share a single statically-obvious layout from `+0x18` on - the
`+0x14` face-table offset (82) does, and the `+0x18` name-table offset follows the table's size.

The renderer's reads confirm the record addressing (one captured frame, stop poll `45 210 000`,
`GUEST_WATCH_READ=8bf430:3d9c`, 331 reads):

| offset in the entry | read as | value on `RACER0` | by | what it is |
|---|---:|---:|---|---|
| `0x5C, 0x80, 0xA4, 0xC8, …` | `u16` | `0x1E` (then `0x1F`, `0x1C`, `0x12`, …) | `pc=0x26189`, caller `0x71909D` | **the material index**, at record `+0x08` |
| `0x54, 0x78, 0x9C, 0xC0, …` | `u16` | `0x4003`, `0x4004`, `0x4006`, `0x4007`, `0x4008`, `0x4009` | `pc=0x1E240`, caller `0x605B69` | **flags**, at record `+0x00` |
| `0x52` (via `+0x14` = 82) | `u16` | `0x00C8` = 200 | `pc=0x26167`, caller `0x718F2B` | **the face count**, just before the records |

Consecutive records are `0x24` bytes apart in most of the frame but `0x2C` apart at some points
(`0x1C4 → 0x1F0`).  The drawer `FUN_0001E240` (called through the trampoline `FUN_00026020`) computes
the stride from the flags word:

```c
w = 2;                              /* the base, whether or not a format bit is set */
if (word & 0x4000) w += 6;          /* 8-byte vertices */
if (word & 0x8000) w += 4;          /* 6-byte vertices, 12 with both bits */
n = word & 0x3FFF;                  /* the vertex count */
stride = 12 + n * w;                /* the 12-byte header, then the vertices */
```

**Proved by the file itself**: walking every record of all ten race ships with that formula ends
exactly on each file's header `+0x10` word - not one byte off on any of them:

```
RACER0 200 faces -> 0x24c4   RACER1 122 -> 0x161c   RACER2 184 -> 0x218c   RACER3 211 -> 0x2644
RACER4 152 -> 0x1b40         RACER5 161 -> 0x1f16   RACER6 179 -> 0x21f0   RACER7 162 -> 0x1bac
RACER8 134 -> 0x188c         RACER9 186 -> 0x220a
```

(The first version of this page had `w = 0` when neither format bit was set, which left `RACER1` 0x68
bytes short and made five ships read a nonsense flags word part-way.  The emitted code has `w = 2`
unconditionally - the `(word & 0xC000) == 0` branch only skips the two additions.)

The flag words seen are `0x4003..0x400E` (3..14 vertices at 8 bytes each), so a face is a convex
polygon; `HAWPALM1` uses `0x8004`/`0x8006` (6-byte vertices):

```
face table   +0x14 -> u16 count, records from +0x16             (RACER0: 200 at 0x54, ends 0x24C4 = [+0x10])
face record  +0x00  u16  flags: bits 0..13 = vertex count, bit 14 = +6 bytes/vertex,
                             bit 15 = +4 bytes/vertex (base 2)
             +0x02  u16  ?
             +0x04  u16  ?
             +0x06  u16  ?
             +0x08  u16  material index (0xFF = none; the renderer rewrites it while drawing)
             +0x0A  u16  ?
             +0x0C  n * w bytes of vertex data
```

The remaining header words `+0x0C` (`0x2A06`), `+0x00` (`12`) and the 10 bytes of the record header
are not decoded yet; the vertex fields are read by the projector (`FUN_0001A024`, `0x1A083`), which
is the next function to read.

The tail holds the name table: `u16 count` at the `+0x18` offset, then `count` records of sixteen
characters and a `u16` index (`0x12` bytes each):

```
RACER0 @0x3CF8:  u16 count, then at 0x3CFA:  "FLAT     " / index ...
                                             "INTAKES  " / index ...
                                             "MATTBLACK" / index ...
                                             "BLUEGLASS" / index ...
HAWPALM1 @0xDA:  01 00 (count 1) "HAWTREE2        " u16 01
```

The file's indices are small (`0x1E`, `0x1F`, `0x1C`, `0x12`, `0x28`, `0x27`, `0x11`, `0x1A`, `0x2C` on
`RACER0`); the renderer adds `0x2F` (or `0x30`) in memory while it draws, which is the mapping into
the track's material space.
HAWPALM1 @0xDA:  01 00 "HAWTREE2        "
```

## The next step (what will settle the rest)

The header, both tables and every face of every race ship are proved.  What is missing is the
**vertex semantics**: which of the vertex bytes are x, y, z, what the rest is, and the scale.

The walker (`FUN_00026167`) only reads a face's flags (`+0x00`) and material (`+0x08`); it never
reads the vertex bytes individually, and a read watch over a face's vertex range logs nothing even
while the ship is drawn - so the part is transformed wholesale (a `REP MOVSD`-style copy into a work
buffer, which the harness reports as writes to the destination).  That is where the next session
starts: watch the *destinations* of the copy (or read the `0x718xxx` chain that calls the walker)
rather than the mesh.

`FUN_0001A024` is *not* the projector either: it looks up a material name and writes it into the
record (the `+0x2F`/`0x30` rewrite), which is why the walker restores the index afterwards.

Check the result against state, not a picture:

* watch the *vertex* reads (`GUEST_WATCH_READ` on the entry while one frame runs) and confirm the
  offsets are the ones the decode names - and if that logs nothing (as it does today), watch the
  *work buffer* the copy writes instead;
* the vertices must reproduce the symmetric bounds at `+0x20` of `RACER0` (`±3596`, `±1055`,
  `±5361`, 1/64 units) after the scale is applied.

Other open header words: `+0x00` (12), `+0x0C` (`0x2A06`), and the face record's `+0x02..+0x06`,
`+0x0A`.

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
