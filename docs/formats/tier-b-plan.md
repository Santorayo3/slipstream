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

`.PAL` (done) → `.SHP` (done) → `.MAT` (done) → `.SPR` (done) / `.ST0` / `.ST1` / `.ST2` (done - the
localised UI strings, [st.md](./st.md)) / `.ART` (screens and
billboards) → `.FNT` (fonts, needed for any text) → `.GDV` (the cutscenes, [../video.md](../video.md))
→ `.SMP` (audio) → `.TRC` geometry → `.TRK` / `.CAM` /
`.ANN` (scenery, camera, annotations - the riskiest and the least necessary; the plan allows them to
ship as "not decoded" in v1).

## `.PAL` - the palette (768 bytes, trivial? - measured 748) - **done, [pal.md](./pal.md)**

Measured: `u16 first=0`, `u16 count=248`, 248 × 3 six-bit components = 748 bytes, and the eight DAC
entries beyond it are a code constant (image `0x54308`).  Proved against the game's own palette
buffers at `0x2B2B4`/`0x2B5B4` in an attract race: **0 differing bytes**; the test compares all ten
palettes against all three buffers.  `PaletteFile` in `Slipstream.Content`.

## `.SHP` - the ship and scenery meshes (280 entries, 0xD6..0x4770) - **done, [shp.md](./shp.md)**

Decoded: the entry is loaded **verbatim** into guest RAM (a `RACER0` attract race puts it at
`0x8BF430`), the face table (`+0x14`) walks with the drawer's stride formula (`12 + n*w`, `w = 2 (+6
bit 14) (+4 bit 15)`, `n = flags & 0x3FFF`) to the header's `+0x10` word on every file, and that word
starts the **vertex pool**: a `u16` count and six-byte `i16 x,y,z` positions in 1/64 world units.  The
`+0x20` words are the pool's bounds times `2^(+0x02)` on all 280 entries, and in a running race the
renderer reads the count (pc `0x26242`) and every vertex with the six-byte stride (pc `0x1DD7C`).  The
name table (`+0x18`) is `u16 count` + `{char[16]; u16}` records.  `ShpMeshBuilder` +
`ShipMeshHydrator` turn it into a Unity `Mesh` with one submesh per material name.

## `.MAT` - materials (23 entries, 0x146..0x1538) - **done, [mat.md](./mat.md)**

Decoded: `u16 count`, `u16 version` (1) and `count` 46-byte records - name (16), RGB, three flags, four
2.14 factors, a shift, and an `.SPR` texture name.  The loader `FUN_00018D0F` builds 0x54-byte runtime
entries (R, `(R + clamp(G-R)) - (2^shift - 1)`, the factors, the uppercased name, the texture, B) and
the table dumped from a NORWAY attract race matches the decode field for field.

## `.SPR`, `.ST0`, `.ST1`, `.ST2`, `.ART` - sprites, backdrops, artwork - **`.SPR` done ([spr.md](./spr.md)), `.ST` done ([st.md](./st.md))**

**Known**: `.SPR` 886 entries, 0xD6..0x34A4F - **decoded**: a 16-byte header (width, height, six more
words), `width*height` **uncompressed** palette indices and, in 58 files, an embedded palette.  There
is no RLE; the earlier "expect RLE" guess was wrong.  Proved against the framebuffer byte for byte
(64 000 of 64 000 at poll 1 000 000) - [spr.md](./spr.md).

`.ST0`/`.ST1`/`.ST2` are **not screens**: they are the localised UI string tables (English, French,
German), a chain of `char tag[4]`, `u16 length` and NUL-terminated CP437 text closed by `FF FF FF FF`
- [st.md](./st.md).  The plan's "52 each in IFF-like `EZ03`/`EZ04` chunks" was the 4-character key of
the first chunk in `COLPREV.ST0`, not a chunk format.

Still open in this group: `.ART`, 11 entries - a **part table**, not artwork: a header with six `i32`
bounds and the entry length, then `.SHP` names with three `i32` offsets each (`DRONE.ART` lists
`Drone.ShP` and `DrFrg00`..`DrFrg53`).  The record framing is not settled (see [st.md](./st.md)).

**What to find**: for `.ART` the record framing and where the assembly is spawned; for `.ST` nothing -
it is complete.

**Acceptance**: the expanded index buffer equals the framebuffer the game blits, byte for byte.
That is a *pixel-index* comparison, not a PNG comparison - the PNG is for the human.  (`SPR` meets
it: [spr.md](./spr.md) section "What is proved".)

**Artifact**: [spr.md](./spr.md) + `SpriteFile.cs` and [st.md](./st.md) + `StringTableFile.cs` (done);
then `ArtFile.cs` when the part table is settled, and `.FNT` for the glyphs the `.ST` text needs.

## `.FNT` - fonts (18 entries, 0x1EC2 for `SMALL.FNT`)

**Known (measured 2026-12-07, 18 of 18 entries)**: the container is understood, the glyph bit packing
is not.

| offset | size | meaning |
|---|---|---|
| `+0x00` | 4 | `"FONT"` |
| `+0x04` | `u16` | glyph **height** in rows (6 … 30) |
| `+0x06` | `u16` | glyph **stride** in bytes per row (6 … 15) |
| `+0x08` | 4 | varies per file, looks like a heap pointer baked in at load time (`0x000E7A20`, `0x000E9A18`, …) |
| `+0x0C` | `N` × 4 | per glyph: `u16 width`, `u16 offset` (absolute file offset) |
| `+0x0C + 4N` | 2 | two bytes before the glyph block, value varies |
| first offset | `N × height × stride` | the glyph bitmaps |

The arithmetic is exact on every entry: `firstOffset = 0x0C + 4N + 2` and
`length = firstOffset + N × height × stride` hold for all 18 fonts (`SMALLEST` 6×6×91, `SMALL` 7×8×131,
`SPD` 30×15×12, `MENUFONT` 18×13×123, `TIME` 23×7×91, `TEAMFONT` 10×8×59, …), and each glyph's
`offset` is `firstOffset + i × height × stride`.  Glyph 0 is the space (offset = `firstOffset`,
`width 0`, zeroed bitmap) in every font that has one.

**Open**: which bit is ink and how the bits map to the glyph box.  `SMALLEST`'s `'!'` (glyph 1,
`width 4`) is six rows of `8d 00 00 00 00 00`; reading MSB-first as 1 = ink puts ink outside the
declared width, and every other reading tried so far (LSB-first, transposed, inverted) is equally
inconsistent with `'#'` (glyph 3) and `'%'` (glyph 5).  The next step is the one the plan already
names: `GUEST_WATCH_READ` on a glyph byte while the menu draws a string, which names the blitter and
therefore the packing.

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
