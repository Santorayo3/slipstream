# Tier B: the asset decoders - the plan

Step 2's second slice.  The first slice (the Tier A readers, the source picker, the cache, the ID
registry and the build audit) is done and green - see [../content-pipeline.md](../content-pipeline.md)
and the Step 2 progress block in [../unity-plan.md](../unity-plan.md).  That is the gate this plan
was waiting on: the audit proves the exclusion, the cache delivers bytes by id, and every decoder
below plugs into `ContentHydrator` without touching a scene.

**Read this first.** A decoder is proven by a *state* comparison, never by a picture.  The method is
the project's method, unchanged:

1. find the loader in the emitted C (`re/recomp32/slipstrm_p*.c`, git-ignored) or in Ghidra, and
   note the guest addresses it fills and the values it reads from the entry;
2. run the reference and dump those addresses
   (`build32\slipstrm32.exe ..\re\import\slipstrm.img --polls <n> --dump-mem <addr>:<len>:<file>`,
   hex addresses, `SLIP_RES=..\res\game`);
3. compare the dump with the decode of the archive bytes: **byte equality of the decoded values**;
4. `GUEST_WATCH=<addr:len>` logs reads/writes with the writing pc when a field's origin is unclear;
   `SLIP_COUNT=<addr,...>` and `SLIP_ENTRY_SET=<file>` say which bodies a run entered.

A screenshot is orientation ("this is the ship model screen"); it is never the acceptance test.

## Ground rules for every format

* **One format per commit**, with the byte map in `docs/formats/<format>.md` written from the file
  *and* the loader, and a reference dump that is checked in the test suite (not in the repository -
  the dump comes from `res/`, which is ignored; the *test* regenerates and compares it).
* The reader lives in `Slipstream.Content` (engine-free) as `XxxFile.Parse(byte[])` returning
  `ContentResult<T>` with a named `ContentError`; the dump comparison lives in `tools/contenttests`
  when it needs no Unity types.
* Nothing decoded is written into `Assets/`; the audit must stay clean after every commit.
* When a format is not understood, stop and write down what the dump and the file disagree on.  Do
  not "make it look right".

## Order, and why

`.PAL` (smallest, unlocks every palette-indexed surface) → `.SHP` (the ship meshes, the single most
valuable decode) → `.MAT` (materials, needed to shade a `.SHP`) → `.SPR` / `.ST0` / `.ST1` / `.ST2` /
`.ART` (screens and billboards) → `.FNT` (fonts, needed for any text) → `.SMP` (audio) → `.TRC`
geometry → `.TRK` / `.CAM` / `.ANN` (scenery, camera, annotations - the riskiest and the least
necessary; the plan allows them to ship as "not decoded" in v1).

## `.PAL` - the palette (768 bytes, trivial? - measured 748)

**Known**: ten entries, one per track, `0x2EC` (748) bytes each.  The head is RGB triples from the
first byte:

```
NORWAY.PAL  00 00 f8 | 00 00 00 | 01 01 01 | 02 02 02 | 03 03 03 | 04 04 04 | 06 06 06 | ...
CAN.PAL     00 00 f8 | 00 00 00 | 01 01 01 | ...                      (identical head)
```

748 is **not** 768: it is 4 + 248×3 or 20 + 236×3 or 768 − 20, and the head looks like colour data
rather than a header.  The loader decides it, not the eye.

**What to find**: the code that loads `*.PAL` and programs the DAC (`INT 10h` subfunction 12h, or
direct 0x3C8/0x3C9 writes - the harness's `vga.c` models both).  Grep the emitted C for `0x3c8`,
`0x3c9` and for the read of the palette entry; the track race palette is reloaded per track, so a
`GUEST_WATCH` on the loaded buffer plus a DAC dump after loading gives the entry count and the
offset in one run.

**Dump**: the DAC's 256×3 registers after the track load (`--dump-mem` of the modelled DAC, or the
harness's palette dump), and the buffer the loader read from (`GUEST_WATCH`).

**Acceptance**: `PaletteFile.Parse(bytes).Rgb[i]` equals the DAC dump for every index the game
wrote, and the count/offset are the loader's.  A second proof: index 0's colour is what the border
shows during a load (that is orientation only - the DAC bytes are the evidence).

**Artifact**: `docs/formats/pal.md`, `PaletteFile.cs`, a test comparing the ten palettes' decoded
RGB to the dumped DAC.

## `.SHP` - the ship and scenery meshes (280 entries, 0xD6..0x4770)

**Known**: 280 entries, sizes from `0xD6` (`R3FRG01`) to `0x4770` (`LIBERTX`); the race ships are
`RACER0` (0x3D9C), `RACER3` (0x3F3A), ...; fragments are `R*FRG*`.  The head of a small one:

```
HAWPALM1.SHP 0xEE:
  0c 00 01 00 00 00 ff ff | ee 00 00 00 | 00 00 00 00 | a8 00 00 00 | 52 00 00 00 | da 00 00 00 |
  98 57 00 00 | de ca ff ff | 56 3d 00 00 | 38 ad ff ff | 8a 3e 00 00 | ...
```

Two readings are open and the loader settles them: either a `u16` count at `+0x00` (0x0C) with the
entry size at `+0x08` followed by `i32` triples, or a section table.  The values `0x5798`,
`0xFFFFCA DE` (−12 322) and `0x3D56` (15 702) look like 16.16 coordinates in the same world scale as
the track slots (0.34, −0.19, 0.24), which is the hypothesis to test first.

**What to find**: the mesh loader (`FUN_*` reached from the ship spawn / the model preview) and the
vertex/polygon buffers it fills.  A `GUEST_WATCH` on the `.SHP` buffer names the writes; the
destination arrays are large and separate (vertices vs faces), which is why the dump addresses must
come from the loader and not from a guess.

**Dump**: the vertex array and the face array the loader fills for `RACER0.SHP`, on the ship-select
screen (or `SLIP_POKE`d into the preview), plus the entry bytes.

**Acceptance**: the decoded vertex count, face count and every vertex/face value equal the dump.
The first reference dump is written as an OBJ from the dump (not from the decode), then the decoder
must reproduce it byte for byte after formatting.

**Artifact**: `docs/formats/shp.md`, `ShpMesh.cs` (+ `ShpMesh.ToObj` for the reference dump),
`ShipHydrator`/`MeshHydrator` in `Slipstream.Game`, the ship in a scene through the ID registry, and
a test that decodes `RACER0.SHP` and compares against the dump.

## `.MAT` - materials (23 entries, 0x146..0x1538)

**Known**: the head is a name list with pink-ish records:

```
CAN.MAT  3c 00 01 00 | "Dummy       " | fa fa 00 01 01 00 00 00 00 00 00 40 | ... | "Front Panel "
GLOBE.MAT 07 00 01 00 | "Dummy       " | ...
```

`0x3C` (60) and `0x07` are plausible material counts; the strings are fixed-width names.  The bytes
between them are colours/shading parameters the renderer multiplies - the loader and the renderer's
material table decide which.

**What to find**: the material loader and the structure the renderer reads per face (colour index,
shading mode, texture flag).  `SLIP_ENTRY_SET` on a race tells you whether the track's `.MAT` is the
one in use.

**Dump**: the material array after a track load (`GUEST_WATCH` on the `.MAT` destination).

**Acceptance**: name-by-name and field-by-field equality with the dump.

**Artifact**: `docs/formats/mat.md`, `MaterialFile.cs`, a `PaletteLit`/`GouraudLit` mapping from the
decoded parameters to the shader's material properties.

## `.SPR`, `.ST0`, `.ST1`, `.ST2`, `.ART` - sprites, backdrops, artwork

**Known**: `.SPR` 886 entries (`NYSUNS.SPR` 0x87F6 begins `f1 01 46 00 0a 00 14 00 ff ff ...` -
width 10, height 20 at `+0x04`/`+0x06` is the first thing to test - then long index runs, so expect
RLE); `.ST0/.ST1/.ST2` 52 each in IFF-like `EZ03`/`EZ04` chunks (`COLPREV.ST0` starts
`45 5a 30 33 1b 00 "Thanks a whole bunch Crys." 00 "EZ04"...`); `.ART` 11 (`RACER0.ART` starts
`12 00 00 00` then 16.16-like rectangles).

**What to find**: the sprite blit routine and its decode loop (`GUEST_WATCH` on the destination
pixels shows the RLE expansion), the screen mode (`EZ` chunk sizes bound the image), and for `.ART`
the rectangle list.

**Acceptance**: the expanded index buffer equals the framebuffer the game blits, byte for byte.
That is a *pixel-index* comparison, not a PNG comparison - the PNG is for the human.

**Artifact**: `docs/formats/spr.md` (and one page for the `EZ` chunk family), `SpriteFile.cs`,
`BackdropFile.cs`, `ArtFile.cs`, `SpriteHydrator` producing a `Texture2D` with `FilterMode.Point`
and a palette-LUT material.

## `.FNT` - fonts (18 entries, 0x1EC2 for `SMALL.FNT`)

**Known**: `"FONT"` magic, then `07 00 08 00 18 9a 0e 00` and a table of per-character records
(`06 00 52 02 06 00 8a 02 07 00 ...` - a width word and an offset/handle word, by the shape of it).

**What to find**: the text drawing routine and its glyph table.  A watchpoint on the font buffer plus
the glyph blits of one menu string gives the record layout.

**Acceptance**: for a known string, the sequence of glyph blits (positions and source offsets) equals
what the decode predicts.

**Artifact**: `docs/formats/fnt.md`, `FontFile.cs`, a `BitmapText` uGUI graphic (or a TMP font
generated from the decoded glyphs).

## `.SMP` - sound samples (980 entries, 0x1A6E8 for `REFINERY.SMP`)

**Known**: raw 8-bit data starting at `0x80` (silence), no obvious header in the first bytes, so the
sample rate and loop points come from the driver (`sb16.c`/`opl.c` in the harness model the card, the
game programs it).  The entry sizes are not multiples of 256, so a header is unlikely at the front.

**What to find**: the sample-load routine (the SOS driver path, `HMIDRV.386`/`HMIMDRV.386` loading is
already modelled) and the DMA buffer it fills.

**Acceptance**: the decoded PCM equals the DMA buffer contents the reference wrote, byte for byte.

**Artifact**: `docs/formats/smp.md`, `SoundSample.cs`, `AudioClip` hydration (8-bit → float).

## The track's own asset files

* `.TRC` geometry follows the box pool (`NORWAY` 0x8E25..0x90F7, 722 bytes; `CHICAGO` 0x242): the
  polygons the track renderer walks.  Decode after `.MAT` so materials and geometry can be checked
  together.
* `.TRK` (scenery; `0x658` on NORWAY, count word `0x2B` = 43 at `+0x02`), `.CAM` (60 × 12-byte 16.16
  points: `0x2D0` exactly divides by 12, and the values are in the slot-origin world scale) and
  `.ANN` (annotations; `CAN` has none) are **last**.  They are the ones the plan allows to ship
  undecoded if the geometry already reads correctly.

## What each commit must leave behind

1. the reader in `Slipstream.Content` with a named-error result and unit tests for the rejection
   cases (an entry truncated mid-record must fail with the record index);
2. `docs/formats/<format>.md` with the byte map, the loader address, the dump recipe and the
   measured values;
3. a comparison test against the dump (regenerate the dump from `res/` when it is present, skip
   loudly when it is not);
4. the audit still clean, `dotnet test tools/contenttests` and `tools/simtests` green,
   `unity recompile` and the EditMode suite green;
5. the hydration component that makes it visible, once the decode is proven - not before.
