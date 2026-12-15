# `.SHP` - the ship and scenery meshes (decoded)

280 entries, `0xD6` (`R3FRG01`) .. `0x4770` (`LIBERTX`).  **Status: decoded.**  The load, the header,
the face table, the material-name table, the vertex pool, the per-face index/normal/UV records and the
vertex semantics are all proved - against the files, the loader/renderer code and the running game.

The decisive file-internal proof: the six `i32` words at `+0x20`..`+0x34` are the **minimum and maximum
of the vertex pool times `2^(+0x02)`**, on **all 280 entries** (one field of `TOKBR` is clamped to
`-32767`, which is the only exception in 1 680 fields).  The decisive state proof: in an attract race
the game reads the pool count at `+0x10` and then every vertex two bytes at a time with the six-byte
stride, and the ten race ships' in-RAM copies equal the decode byte for byte
(`tools/contenttests`, `ShpTests.DecodedShipEqualsTheGuestDump`).

## Byte map

```
+0x00  u16  ?              12 on all 280 entries (a constant, not a count)
+0x02  u16  scale exponent  the world scale is 2^this; 0 on 245 entries, 1..6 on the scenery
                           (the drawer applies it per vertex: `v x M >> (14 - exponent)`)
+0x04  u16  ?              written by the loader (6, then 7); the file's own word is 7 or 0
+0x06  u16  0xFFFF or 0
+0x08  u32  size           equals the entry's length
+0x0C  u32  tail offset    where the optional section after the vertex pool starts, or 0
+0x10  u32  vertex pool    (u16 count, then count * 6 bytes)
+0x14  u32  face table     0x52 on every entry seen
+0x18  u32  name table     (u16 count, then count * 0x12 bytes)
+0x1C  u32  cull radius    88 .. 482 662; equals the largest half-extent of the bounds below, and a
                           track scenery object's record copies it (`track.md`, "the scenery objects")
+0x20  i32  xMin  xMax     the pool's bounds times 2^scale
+0x28  i32  yMin  yMax     minus yMin is the lift a scenery object record carries, so the shape's
                           lowest vertex rests on the anchor
+0x30  i32  zMin  zMax
+0x38  ..   the face table's own count follows at +0x14's target
```

### The vertex pool (`+0x10`)

```
u16 count
count * { i16 x; i16 y; i16 z }       1/64 of the world unit the .TRC boxes use
```

Measured on RACER0: 224 vertices, and their bounds are exactly `(-3596..3596, -1055..1055,
-5361..5361)` - the `+0x20` words.  HAWPALM1 has 8 vertices and `+0x02` = 1, so its bounds are each
vertex doubled.

### The face table (`+0x14`)

```
u16 count
count * record:
  +0x00  u16  flags   bits 0..13 vertex count n, bit 14 = +6 bytes/vertex, bit 15 = +4 bytes/vertex
  +0x02  i16  normalX
  +0x04  i16  normalY                 the face normal, a unit vector in 1/16384 (0x4000 is 1.0)
  +0x06  i16  normalZ
  +0x08  u16  material index          0xFF = none, 0 = none; the renderer adds 0x2F or 0x30 while drawing
  +0x0A  u16  attribute word          bit 2 hides the face (`FUN_000260FC`: `TEST word ptr [EDI+0xA],4`);
                                      zero on 7 310 of 7 611 faces, 301 non-zero (294 with bit 2 set -
                                      CHICAGO's `Dummy` tower shells, LIBERTX's hidden panels, ...)
  +0x0C  the face's vertex data, n * w bytes, **grouped by attribute**:
           n * u16 index             into the vertex pool (always present)
           n * [i16 x; i16 y; i16 z] the per-vertex normal, only when bit 14 is set
           n * [i16 u; i16 v]        the texture coordinate, only when bit 15 is set
  record size = 12 + n * w,  w = 2 (+6 when bit 14) (+4 when bit 15)
```

The three arrays are **not** interleaved.  `FUN_0001C753` proves it for the texture coordinates: it
points at the vertex records, adds `n*2` (or `n*8` when bit 14 is set) and reads the u,v pairs from
there, i.e. after *all* the indices and *all* the normals; `ShpFile` reads them the same way.  Reading
the record per vertex instead gives u,v the value of a normal of the next vertex (the globe's faces
show `word 0xC000` where a coordinate belongs), which is how the first attempt at the earth's picture
went wrong.

The stride formula is the drawer `FUN_0001E240`'s: `w = 2` unconditionally, `+6` for `0x4000`, `+4`
for `0x8000`; walking every face of the ten race ships with it ends **exactly** on each file's `+0x10`
word:

```
RACER0 200 faces -> 0x24c4   RACER1 122 -> 0x161c   RACER2 184 -> 0x218c   RACER3 211 -> 0x2644
RACER4 152 -> 0x1b40         RACER5 161 -> 0x1f16   RACER6 179 -> 0x21f0   RACER7 162 -> 0x1bac
RACER8 134 -> 0x188c         RACER9 186 -> 0x220a
```

Facts measured over all 7 611 faces of all 280 entries: every index is below the pool's count; every
per-vertex normal (9 290 of them) is a unit vector in 1/16384; the flag word's high byte takes all four
values `0x00/0x40/0x80/0xC0`.

### The optional section (`+0x0C`)

When `+0x0C` is not zero it equals the end of the vertex pool, and the bytes between the pool and the
name table are `u16 count` plus `count * 0x18` records - exactly, on all 155 entries that have one (the
other 125 have `+0x0C = 0` and the name table immediately after the pool).  RACER0: 202 records.  The
first `u32` of each record is the offset of the *next* record inside the section; the rest is not
decoded and the mesh does not need it (it is exposed as `ShpFile.ExtraSection()`).

### The name table (`+0x18`)

```
u16 count
count * { char[16] name; u16 index }
```

RACER0: nine names (`REDMETAL`, `FLAT RED`, `SHINYMETAL`, `COCKPIT 0`, `FLAT YELLOW`,
`YELLOWMETAL`, `INTAKES`, `MATTBLACK`, `BLUEGLASS`) whose indices are the small values the faces carry.
HAWPALM1: one, `HAWTREE2`, index 1.

The 16-byte names are *not* XORed; the walker (`FUN_00026167` -> `FUN_000265E4`) rewrites each byte
with the same value, which is why the write watch sees 16 stores per name and the dumped copies equal
the file.

## What the code says

* `FUN_00026167` is the per-mesh first pass: for every face it reads the flags (`+0x00`), the material
  index (`+0x08`), resolves the name (`FUN_000261D3`) and advances with `FUN_00026020` ->
  `FUN_0001E240` (the 12 + n*w stride).  It sets bit 0 of the mesh's `+0x04` word when it is done, and
  then walks the name table, rewriting each 16-byte name with itself.
* **The face draw skips hidden faces.**  `FUN_000265EF` walks the face table and calls `FUN_000193FF`
  (the back-face test: dot of the face normal with the view direction) before `FUN_000260FC`.  That
  routine begins with `000260fc TEST word ptr [EDI+0xA],4 / JNZ ret`, so bit 2 of the attribute word
  (`+0x0A`) is a hard "do not draw" - CHICAGO's towers use it for their closing `Dummy` face.  Faces
  without bit 15 go to the flat filler `FUN_00019DD8`; those with bit 15 go through `FUN_00019354`
  and the textured filler `FUN_00019F04`.  `ShpMeshBuilder` skips `ShpFace.Hidden` faces and draws
  both sides of the rest (its depth buffer stands in for the original's normal cull, a tier-B choice).
* **The geometry is not read by that pass.**  The stretch that draws is `FUN_00025D80`: it culls with
  the `+0x20` bounds (`FUN_00018B00`, `FUN_00018AE5`), draws the box outline (`FUN_0001A732`,
  `FUN_0001A816`) and then calls `FUN_00026242`, which reads `u16 [mesh+0x10]` - the pool count - and
  passes the pool and the six-byte stride to `FUN_0001DCF7` (`stride = 6` at `0x26289`).
* `FUN_0001DCF7` copies each vertex three words at a time (`rep movsw` at `0x1DD87`, pc `0x1DD7C`).
  That is the read watch's `pc=0001dd7c`, 33 828 hits for 198 vertices over 57 drawn frames.

## Proof (state, not a picture)

An attract race loads the chosen ships verbatim into guest RAM; `RACER0` lands at `0x8BF430`.  Dump the
mesh heap at a frame and compare:

```powershell
cd build32
$env:SLIP_RES='..\res\game'
$env:SLIP_PRESS='400000:1c:100000,600000:39:100000,800000:1c:100000'
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000 --dump-mem 8b0000:300000:ship_mesh_dump.bin
```

`tools/contenttests` (`ShpTests.DecodedShipEqualsTheGuestDump`) finds every ship's copy in that dump and
compares **every vertex** and **every face record's index/normal bytes** with the decode; it also
requires the face material index to differ by `0x2F` or `0x30` (the renderer's rewrite) where the file
has a material.

The runtime copy differs from the file in exactly two ways, both measured: the face material index is
patched to `file + 0x2F` for the duration of a draw (RACER0's `0x1E` becomes `0x4D`), and the name
table's index word is patched the same way.  The vertex pool and the per-face index/normal bytes are
byte-identical.

## Reader

`ShpFile` in [ShpFile.cs](../../Slipstream%205000/Assets/Scripts/Content/ShpFile.cs):

```csharp
var mesh = ShpFile.Parse(bytes, "RACER0.SHP").Value;
mesh.Vertices          // ShpVertex { X, Y, Z } in 1/64
mesh.Faces             // ShpFace: Flags, VertexCount, VertexStride, MaterialIndex, Attribute, Normal,
                       //          Indices[], VertexNormals[], TextureCoordinates[] (Hidden = Attribute bit 2)
mesh.MaterialNames     // ShpMaterialName { Index, Name }
mesh.WorldBounds       // the +0x20 words
mesh.ScaleExponent     // +0x02
string obj = mesh.ToObj("RACER0");   // deterministic reference dump
```

Every way a file can be wrong has a name: `TooShort`, `SizeMismatch` (`+0x08` against the length),
`BadHeader` (a face record or the pool leaving its neighbour, an index outside the pool, a tail word
that is neither 0 nor the pool's end, a section that does not fit).

## The Unity side

`ShpMeshBuilder` (`Slipstream.Game`) turns a `ShpFile` into a `Mesh`: one fan per face, positions
`(x, y, z) / 64` - i.e. in `.TRC` pool words, since a pooled vertex is 1/64 of a pool word and a pool
word is 1/1024 of a world unit ([trc-geometry.md](./trc-geometry.md); the craft root applies that last
factor, `RaceSession.CraftScale`) - the per-vertex normals when present (the face normal
otherwise), the texture coordinates when present, and **one submesh per .SHP material name**.
`ShipMeshHydrator` adds the `MeshRenderer`, resolves each name against `CARS.MAT` and gives the
material the track palette LUT (`PaletteFile.ToEightBitImage()` through `Slipstream/PaletteLit`) **and the
record's own shade ramp**: a face is painted with an entry inside `[base, top]` chosen by its normal
(`ShipShading`, [mat.md](./mat.md) "The `.SHP` shade"), never with one fixed colour.  The scene is
`Assets/Scenes/30_ShipPreview.unity` (never
hand-edited) and the mesh is checked in `Slipstream.Tests` (`ShpMeshTests`, 802 corners and 9 slots for
RACER0).

The **track's scenery objects** go through the same builder and the same material rule
(`ShpMaterialBuilder`, shared by both hydrators): `TrackMeshHydrator` reads each `.SHP` the `.TRD`'s
objects name, resolves its material names against the *track's* `.MAT` through the track's `.PAL`, and
places it at the record's anchor, lift, 3x3 and `2^exponent` scale - [track.md](./track.md), "the
scenery objects" (`NYBOAT1.SHP` is `LIBERTY`/`CROWD`/`TOP`, `LIBERTX.SHP` the statue's `LIBERTY`,
`LAND`, `LAND2`, `LAND3`, `SDWHITELIGHT` and `DUMMY`; `CROWD` and `TOP` are textured through
`gscrowd.spr` and `cantop.spr`).  A record's texture is usually a **family** (`chctwhl*.spr` on
CHICAGO's `TowerH_L`), so `ShpMaterialBuilder.ReadTexture` resolves it through
`TextureFamily.Resolve` against the registry rather than treating the `*.spr` string as a concrete id:
CHICAGO's 16 tower shapes name 29 such families, each with one archive member (`CHCTWHL3.SPR` 86x188,
`CHICBRI3.SPR` 552x58 for the bridge), and every textured face gets the picture through
`Slipstream/PaletteTexturedLit` with its UVs projected by `ShpMeshBuilder.PictureCoordinate`.

**A two-sided surface is authored twice.**  A model repeats a face with the winding reversed (and usually
with the inside's material) whenever both sides can be seen: `RACER8`'s pod is the clean example - faces
6..13 are its outer walls (`REDMETAL`/`WHITEPLASTIC`) and faces 16..23 the *same eight quads* again,
reversed and painted `INTAKES`, with an `INTAKES` disc (face 15) closing the inlet plane.  Measured over
the ten racers' twenty-one meshes: **100 such repeats**, always with the coloured surface first.  The
original draws a mesh's faces in face-table order and has no depth buffer, so only one of a coincident
pair is ever seen; a depth buffer shows both and they fight (the black plate that sat on a pod's outside).
Back-face culling cannot separate them - a hull's normals point out of the solid but a canopy's glass
normals point *into* the cockpit, so either cull direction breaks one of the two - and `ShpMeshBuilder`
therefore keeps the first face of each coincident set and drops the repeat (`ShpMeshResult.CoincidentFaces`,
logged by `ShipMeshHydrator`).  `ShpMeshTests.AFaceAuthoredTwiceIsDrawnOnce` holds it.

**A plane can carry several surfaces of *different* outline, and those are ordered.**  `RACER0`'s tail is
an `INTAKES` panel at x = 1055 with a `REDMETAL` lining on the *very same* plane, under skins of yet
another outline, and some of those planes are only a third of a pool word apart (`RACER0` faces 20 vs 89,
95 vs 101, 99 vs 183), which cannot be told apart by their vertex set.  They all stay - the lining is the
dark backdrop of an opening - but the group is *ordered*: every face after the first of one plane steps
back by `StackStepWords` (3 pool words, 0.03 % of the craft, more than a depth quantum at any scale the
port draws at), so the earliest face of the group wins the depth test, which is the order the original's
painter shows.  Measured: 35 such faces on `RACER0`, 10 on `RACER8`, 18 on `RACER6`, none on a pod (its
lining is a repeat and is dropped instead).  `ShpMeshResult.RecessedFaces`;
`ShpMeshTests.APlaneCarriedBySeveralFacesIsOrdered` holds it.

**The axes are the game's own, and they are read out of the code.**  Nothing is mirrored any more:

* the entity's rotation matrix has the craft's **direction of travel in its third column**:
  `FUN_0002260a` stores the direction into words 6..8 of the 3x3 (byte `+0xC`), which is column 2, and
  the chase camera reads that same `+0xC` triple as "forward" (`docs/race-screen.md` section 3);
* the point transform dots the model point with each column in turn - component `j` is
  `x*M[j] + y*M[3+j] + z*M[6+j]` (`FUN_00021fab`, the single component `FUN_00022023`) - so column 2 is
  the image of the model's local `+Z`.  A model's nose is therefore at **local +Z**;
* column 0 is `(CX, 0, -AX)` (`FUN_0002260a`'s first row), the horizontal perpendicular of the
  direction: `+x` for a craft looking down `+Z`, i.e. the pilot's **right**;
* the screen projection puts `+X` to the right and `+Y` up (`FUN_0001cb9b`:
  `screenX = centre + x*K/z`, `screenY = centre - y*K/z`), the same convention Unity uses.

So a vertex, a normal and an `.ART` position all keep their signs, and the race screen's own picture -
`head` in front of the origin, `smok` behind it, `lasl` on the pilot's left - falls out of the data.
`AssetPipelineTests.TheBakedAssemblyEqualsTheRuntimeBuild` pins that (cockpit at `+Z`, exhaust at `-Z`,
`lasl` at `-X`); a mirrored bake fails it.

The same builder feeds `ContentBaker`: a ship also exists as a real `Mesh` asset (and a prefab)
under `Assets/Generated/`, so the Editor shows a mesh you can select and move, and the build strips
the asset and the hydrator rebuilds it from the user's copy - [asset-pipeline.md](../asset-pipeline.md).
Both paths call `ShpMeshBuilder.Build`, which is what makes the parity test meaningful.
