# `.MAT` - the material libraries (decoded)

23 entries, `0x146` (`GLOBE`, `SPDTEST`) .. `0x1538` (`LONDON`).  **Status: decoded.**  The record
layout is the loader's own, and the 0x54-byte runtime table it builds was dumped from a running NORWAY
attract race and compared field by field.

## The file

```
+0x00  u16  count
+0x02  u16  version       must be 1; the loader's other branch prints
                          "raw3DSetMaterials - material data wrong version"
+0x04  count * 46-byte records
```

`4 + count * 46` is exactly the entry's length on all 23 libraries (1 233 records in total), so the
record size is not a guess - `CAN.MAT` is 2 764 = 4 + 60 * 46, `LONDON.MAT` 5 432 = 4 + 118 * 46.

### Record (46 bytes)

```
+0x00  char[16]  name                 the loader stores it uppercased
+0x10  u8        ramp base            a palette index, the bottom of the shade ramp
+0x11  u8        ramp top             a palette index, the top of the shade ramp
+0x12  u8        ?                     copied verbatim to the runtime entry's +0x50
+0x13  u8        flag                 0 or 1 in the shipped data
+0x14  u8        flag                 0 or 1
+0x15  u8        flag                 0 or 1
+0x16  u16       2.14 factor          0 or 0x4000 (= 1.0) on all but two records
+0x18  u16       2.14 factor          0, 0x4000, or a value in 3 018 .. 4 886
+0x1A  u16       2.14 factor          0, 0x4000, or a value in 7 904 .. 13 222
+0x1C  u16       2.14 factor          0, 0x4000, or one of six larger values
+0x1E  u16       shift                0, 1, 2 or 3
+0x20  u16       unused               0 on all 1 233 records; the loader does not read it
+0x22  char[12]  texture              an .SPR name ("nrtri*.spr"), or 0xFF padding when none
```

The three bytes are **not an RGB colour**: they are the two ends of a *shade ramp* of palette indices,
plus one byte the renderer copies to `+0x50` and no read of which is decoded.  `FUN_0001a290` paints an
untextured panel by picking an index inside the ramp:

```
0x1a313  EAX = mat[+0x14] - mat[+0x10]     ; the ramp's top minus its base
0x1a319  MUL BP                            ; BP = the shade, 0..0x4000
0x1a31c  SHRD AX,DX,0xe                    ; >> 14, so the product truncates
0x1a321  ADD EAX,mat[+0x10]                ; + the base
```

The shade is a constant of the track mode: measured in the running game with the fill probe
(`SLIP_FILL_LOG`, tools/README.md), the fog is off during the race (`[0x18228] = 0`), so the fill keeps
`[0x1825c]` = **0x1000** and the index is simply `base + (top - base)/4`.  Logged at two depths on two
materials: `TrackFloor1` (4..18) → **7** and `SDYellow` (80..92) → **83**.

`FUN_0001a1c8` returns more than that one colour: it also hands back `colour - 1` (0x1a27b) and
`colour + 1` (0x1a27c), and the mode's filler draws the panel as three polygons plus a **stipple** of
spans that alternate between those neighbours (measured: body 7 with spans of 8 and 6).  The pattern is
the mode's own six-row table (`0x410b8` for mode 9, `0x40bbc` for mode 6, `0x4124c…` for 0x0A) - a
procedural 1-bit stipple mapped onto the panel's corners by `FUN_0001ab34`/`FUN_0001ac5d`, which is why
it moves with the model and looks like a texture although no `.SPR` holds it.  Two of the three polygons
are drawn with a **second material** (`[0x3f034]`, measured = 15 `SDYellow`) and those are the yellow
edges of the road.

That is why every track palette's entries 0..186 are a grey ramp: the flat surfaces are shaded *inside
the palette*, and the artist picked the two ends per material.  `TrackMeshBuilder.ShadeIndex` is the
colour formula and `TheFlatSurfaceTakesItsColourFromTheRecordsShadeRamp` holds it; the stipple pattern and
the border passes are **not transcribed yet**.

### The runtime table (0x54 bytes per material, built by `FUN_00018D0F`)

The loader appends each library to one global material array; this is what the renderer reads (and what
a face's `+0x2F`/`+0x30` remap indexes).

```
+0x00  char[16]  name, uppercased
+0x10  u32       the ramp's base (source +0x10)
+0x14  u32       the ramp's top: (base + clamp(G-base, 0..0x70)) - (2^shift - 1)
+0x18  u16       sign-extended flag (+0x14)
+0x1A  u16       sign-extended flag (+0x15)
+0x1C  u32       factor (+0x16)
+0x20  u32       factor (+0x18)
+0x24  u32       factor (+0x1A)
+0x28  u32       factor (+0x1C)
+0x2C  u32       shift (+0x1E)
+0x30  u32       sign-extended flag (+0x13)
+0x34  char[12]  texture (+0x22)
+0x50  u32       B
```

Ghidra's decompilation of `FUN_00018D0F` is what settles `+0x14`:

```c
uVar5  = *(byte *)(src + 0x10);                 /* R                        */
uVar10 = *(byte *)(src + 0x11) - uVar5;         /* G - R                    */
if (0x70 < uVar10) uVar10 = 0x70;               /* a negative difference clamps too */
puVar4[4] = uVar5;                              /* runtime +0x10 = R        */
puVar4[5] = (uVar10 + uVar5) - ((1 << (shift & 0x1f)) + -1);   /* runtime +0x14 */
puVar4[0x14] = *(byte *)(src + 0x12);           /* runtime +0x50 = B        */
```

So the shade is the green channel with its distance from red clamped, rounded down for the shift the
renderer applies.  `Grass T` = (186, 196, 3), shift 3: the table holds 189, not 196.

## Proof (state, not a picture)

```powershell
cd build32
$env:SLIP_RES='..\res\game'
$env:SLIP_PRESS='400000:1c:100000,600000:39:100000,800000:1c:100000'
# 1. the source buffer: the DOS read of NORWAY.MAT lands at 0x8A4634 in this run
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000 --dump-mem 8a4634:900:norway_mat_dump.bin
# 2. the runtime table: [0x188AC] holds its address (0x3F8B5DC in this run), 0x54 per material
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000 --dump-mem 3f8b5dc:11f0:mat_table_dump.bin
```

* The source buffer is the file **byte for byte** (2304 differing bytes: 0) - the loader does not patch
  it.  (`SLIP_TRACE_DOS=1` names the read, and the 326-byte reads that look like .MATs are `GLOBE.MAT`
  and `SPDTEST.MAT`, which is why the dumps are taken with the entry's own size in hand.)
* The runtime table equals the decode field by field, all 50 NORWAY materials:
  `tools/contenttests` (`MaterialTests.RuntimeTableMatchesTheGuestDump`) checks the uppercased name, R,
  the shade, the three flags, the four factors, the shift, the texture and B, and the formula
  reproduces every one of the 50 shades.

## Reader

`MaterialFile` in [MaterialFile.cs](../../Slipstream%205000/Assets/Scripts/Content/MaterialFile.cs):

```csharp
var library = MaterialFile.Parse(bytes, "NORWAY.MAT").Value;
library.Count;                       // 50
library.Materials[2].Name;           // "Grass T"
library.Materials[2].Red;            // 186
library.Materials[2].ShadeGreen;     // 189   (the runtime +0x14 value)
library.Materials[2].TextureName;    // "nrtri*.spr"
library.Find("RedMetal");            // case-insensitive, for the .SHP name table
```

Rejections are named: `TooShort`, `BadHeader` (no records, a nameless record), `BadFormat` (the version
word is not 1) and `SizeMismatch` (the count and the length disagree).

## How it ties to `.SHP`

A face's material index is a name-table index; the name-table name (`REDMETAL`, `FLAT RED`, ...) is
exactly a record of `CARS.MAT` (`RedMetal`, `Flat Red`, ...), so a ship's materials are resolved by
**name**, which is what `ShipMeshHydrator` does.  The index arithmetic (`+0x2F`/`+0x30`) is the
renderer's remap into the *global* table built from all loaded libraries, so it is not a file offset and
must not be used as one.
