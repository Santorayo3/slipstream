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
plus one byte the renderer copies to `+0x50` (it is the substitute for a face one step *below* the ramp's
base, `0x1A282`).  `FUN_0001a290` paints an
untextured panel by picking an index inside the ramp:

```
0x1a313  EAX = mat[+0x14] - mat[+0x10]     ; the ramp's top minus its base
0x1a319  MUL BP                            ; BP = the shade, 0..0x4000
0x1a31c  SHRD AX,DX,0xe                    ; >> 14, so the product truncates
0x1a321  ADD EAX,mat[+0x10]                ; + the base
```

The shade is **not** one constant of the track mode: `FUN_00039ACA` loads the slot's `+0x20` light flag
at `0x39ADA` and calls `FUN_00039427`, which scales the base ambient (`0x1000`) and diffuse (`0x4000`)
by it and renormalises through `FUN_00019560`/`FUN_00019571`/`FUN_0001958F`.  A full-light slot
(`0x4000`) settles at ambient 3128 (0xC38) / diffuse 13255 (0x33C7); a dark slot (`0x0000`) is 0/0.
`FUN_0001C4B6` combines those with the record's factors and the panel normal (`max(0, n.y)` against the
straight-up light) for the walker's flat fill, while a high mode's passes use only the diffuse shade
(`FUN_0001A1C8`).  Logged examples: CAN's `TrackFloor1` (4..18, factors zero) gets **17** for a flat
fill at full light and **15** for a high-mode pass; `SDYellow` (80..92) gets **91** and **89**; a dark
slot leaves `TrackRoof1` at **2**.

`FUN_0001a1c8` returns more than that one colour: it also hands back `colour - 1` (0x1a27b) and
`colour + 1` (0x1a27c), and the mode's filler draws the panel as three polygons plus a **stipple** of
spans that alternate between those neighbours (measured: body 7 with spans of 8 and 6).  The pattern is
the mode's own six-row table (`0x410b8` for mode 9, `0x40bbc` for mode 6, `0x4124c…` for 0x0A) - a
procedural 1-bit stipple mapped onto the panel's corners by `FUN_0001ab34`/`FUN_0001ac5d`, which is why
it moves with the model and looks like a texture although no `.SPR` holds it.  Two of the three polygons
are drawn with a **second material** (`[0x3f034]`, measured = 15 `SDYellow`) and those are the yellow
edges of the road.

That is why every track palette's entries 0..186 are a grey ramp: the flat surfaces are shaded *inside
the palette*, and the artist picked the two ends per material.  `TrackShading.ShadeIndex` is the
colour formula and `TheFlatSurfaceTakesItsColourFromTheRecordsShadeRamp` holds it; the strip modes' pass
and span tables are transcribed in `TrackPatternTable`, and the shifted flat fill below is the other
procedural texture.

### `shift` is also the procedural noise mask (walker fill mode 4)

The record's `shift` (+0x1E, runtime +0x2C) does more than round the ramp's top.  On the walker's flat
fill path `FUN_0001BA7D` stores `[0x18210] = 4` when `[mat + 0x2C] != 0` (0x1BBC1; otherwise mode 0 is
a solid fill via `FUN_0002D1CF`), and `FUN_0001AE47` dispatches mode 4 to `FUN_000312D4`:

```c
mask  = (1 << shift) - 1;           /* FUN_000312D4: 0x313c4 */
state = 0x5a4a;                     /* the 16-bit LCG seed, shared with FUN_0002D614 */
for each pixel, left to right across the scanlines:
    state = ((state + 1) >> 1) ^ ((state + 1) & 1 ? 0xb400 : 0);
    pixel = (byte)state & mask;      /* the base colour from FUN_0001CCE9 is added by the pixel loop */
```

`FUN_000313CC` writes `truncated ramp index + (state & mask)`: the colour is `FUN_0001CCE9`'s
`base + ((top - base) * shade >> 14)`, which truncates, and the per-pixel value is one uniform draw in
`0..mask`.  That is why the loader subtracts `(1 << shift) - 1` from the ramp's top: the base colour
plus the largest noise draw reaches the record's original green byte.  LONDON's material 45 `ground`
(R=16, G=19, shift 2) therefore has top 16 and fills its 12 flat panels with palette entries 16..19;
TOKYO's `Pavement` (shift 1) mixes 226/227.  The noise applies to the walker's flat fill and a low mode's body, not to the
constant-colour strip passes (`FUN_00019F0A`).  The port carries the mask as
`TrackMeshGroup.NoiseMask` / `PaletteLit._NoiseMask` and picks the same uniform `0..mask` range with a
per-pixel hash (the original's exact sequential LCG is presentation-only in a rasteriser); the verifier
checks it as `ProceduralNoiseFill` on every track.

### The runtime table (0x54 bytes per material, built by `FUN_00018D0F`)

The loader appends each library to one global material array; this is what the renderer reads (and what
a face's `+0x2F`/`+0x30` remap indexes).

```
+0x00  char[16]  name, uppercased
+0x10  u32       the ramp's base (source +0x10)
+0x14  u32       the ramp's top: (base + clamp(G-base, 0..0x70)) - (2^shift - 1)
+0x18  u16       sign-extended flag (+0x14)
+0x1A  u16       sign-extended flag (+0x15)
+0x1C  u32       f16 - a constant shade, when set (the navigation markers)
+0x20  u32       f18 - multiplies the ambient light
+0x24  u32       f1A - multiplies the diffuse (the face's light term)
+0x28  u32       f1C - multiplies the third term (0 on every material a racer's faces name)
+0x2C  u32       shift (+0x1E)
+0x30  u32       sign-extended flag (+0x13)
+0x34  char[12]  texture (+0x22)
+0x50  u32       B
```

The four factors are the record's **lighting equation**, read by `FUN_0001C4B6` - see "The `.SHP`
shade" below.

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
renderer applies.  `Grass T` = (186, 196, 3), shift 3: the table holds 189, not 196.  The same `shift`
is the procedural noise mask of the walker's flat fill (fill mode 4, `FUN_000312D4`, above).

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

## The `.SHP` shade: which entry of the ramp (2026-12-12)

A panel's index comes from the mode's constant shade; a **`.SHP` face's** index comes from the face's own
light term, and this is where a ship's colour comes from:

* `FUN_0001CE38` (0x1CEAA..0x1CF03) - the light term.  The inputs are the face's (or the vertex's) normal
  in `AX`/`BX`/`CX` and the view record `[0x181F8]`, whose `+0x18`/`+0x1C`/`+0x20` are the light.  That
  light is `(0, 0xC000, 0)` - dumped from the record at four different race frames, always the same -
  and it is read as a *signed* word (`IMUL word ptr [EDI+0x1C]`), so the word is `(0, -1, 0)` and
  `-(n . L)` is exactly `+n.y`: 0 for a face whose normal points down, the whole light for one pointing
  up.  Then `MUL word [0x1825C]` and `>> 14`, where `[0x1825C]` is the light's **diffuse**
  coefficient (measured 13255 = `0x33C7`).
* `FUN_0001C4B6` - the record's own four 2.14 factors (`+0x16`..`+0x1C`, the runtime entry's
  `+0x1C`..`+0x28`):

  ```
  shade = (ambient * f18 >> 14) + (f1A * term >> 14)      ; clamped to 0x4000
  ```

  with `[0x18234]` the **ambient** coefficient (measured 3128; the two are normalised by `FUN_0001958F` so
  their sum is 0x4000).  A record whose three factors are all zero - the lasers - takes the whole light.
  A record with `f16` set takes that factor as a constant shade instead; no material a racer's faces name
  does (the navigation markers do).
* `colour = base + ((top - base) * shade >> 14)` at 0x1CF5B..0x1CF75 (and 0x1CF64 in the flat variant
  `FUN_0001CCE9`), the same expression the panel fill uses, with `base`/`top` the runtime entry's
  `+0x10`/`+0x14`.

So **a material never takes one fixed colour**: it walks its own sixteen-entry family.  The families are
laid out the same in every track palette - 48..63 red, 64..79 blue, 80..95 yellow, 96..111 purple,
112..127 green, 128..143 orange, 144..156 sky, 0..47 grey - which is why a ship keeps its colour on every
track, and why the ten opponents look different:

| racer | hull material of its faces | ramp |
|---|---|---|
| `RACER0` | `REDMETAL` x119, `SHINYMETAL` x32, `BLUEGLASS` x15 | 48..63 |
| `RACER1` | `SHINYBLACK` x101, `BLUEGLASS` x12 | 0..47 |
| `RACER2` | `GREENMETAL` x59, `YELLOWMETAL` x52, `FLAT GREEN` x34 | 112..127 |
| `RACER3` | `PURPLEMETAL` x120, `SHINYMETAL` x35, `FLAT PURPLE` x26 | 96..111 |
| `RACER4` | `ORANGEMETAL` x37, `WHITEPLASTIC` x24, `SHINYMETAL` x20 | 128..143 |
| `RACER5` | `SHINYBLACK` x75, `SHINYMETAL` x50, `MATTBLACK` x20 | 0..47 |
| `RACER6` | `BLUEMETAL` x69, `YELLOWMETAL` x38, `REDMETAL` x27 | 64..79 |
| `RACER7` | `YELLOWMETAL` x75, `BLUEMETAL` x45, `FLAT YELLOW` x9 | 80..95 |
| `RACER8` | `WHITEPLASTIC` x46, `FLAT RED` x31, `REDMETAL` x27 | 32..47 / 48..63 |
| `RACER9` | `ORANGEMETAL` x57, `BLUEGLASS` x28, `PURPLEMETAL` x23 | 128..143 |

Unlit (`n.y <= 0`) a face sits at `base` (a lit face's neighbourhood is `base + small`), fully lit at
`top`: `RedMetal` is 50 and 63 respectively, `ShinyBlack` 0 and 10 (its `f18` is 0, so it has no ambient
light at all - hence "black").

The port transcribes this in `ShipShading` (Game/Content) and `PaletteLit.shader`'s `_ShipLit` path: the
material carries the ramp (`_PaletteIndex`/`_PaletteTop`) and the two coefficients,
`_ShipShade`/`_ShipGain`, and the shader takes the entry from the interpolated normal.  Before that the
viewer looked up the nearest palette entry to the record's three ramp bytes - which is not a colour, so
every ship came out the same muddy green.  `ShipColourTests` holds the ends of the ramp, the ten
families and the material the built ship carries.
