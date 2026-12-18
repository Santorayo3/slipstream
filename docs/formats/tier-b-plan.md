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
localised UI strings, [st.md](./st.md)) / `.ART` (done - [art.md](./art.md)) → `.FNT` (done -
[fnt.md](./fnt.md)) → `.GDV` (done - the cutscenes, [gdv.md](./gdv.md), [../video.md](../video.md);
both files decode - container, frame codec and sound - and both play with their audio in the Editor's
cutscene scene; the sound is accepted by playback, the deeper state proof is optional)
→ `.HMP` (done - the music exports to General MIDI, [hmp.md](./hmp.md))
→ `.SMP` (done - [smp.md](./smp.md)) → `.TRC` geometry (done - [trc-geometry.md](./trc-geometry.md))
→ `.TRK` (done - [trk.md](./trk.md)) → `.CAM` (done - [cam.md](./cam.md)) → `.ANN` (the record layout is decoded - [ann.md](./ann.md) -
and the values inside it are not; they are a screen's caption script, not track data).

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

## `.SPR`, `.ST0`, `.ST1`, `.ST2`, `.ART` - sprites, string tables, model assemblies - **all decoded**

**Known**: `.SPR` 886 entries, 0xD6..0x34A4F - **decoded**: a 16-byte header (width, height, six more
words), `width*height` **uncompressed** palette indices and, in 58 files, an embedded palette.  There
is no RLE; the earlier "expect RLE" guess was wrong.  Proved against the framebuffer byte for byte
(64 000 of 64 000 at poll 1 000 000) - [spr.md](./spr.md).  The transparent index is header `+0x08`
(`0xFFFF` = opaque; 214 of the 886 use a real index), read by `FUN_000328e8`.  The Unity export now
bakes all 886 as real `Sprite` assets plus RGBA textures with that alpha; the completion record is in
[../unity-plan.md](../unity-plan.md#sprite-completion---done-2026-12-08).

`.ST0`/`.ST1`/`.ST2` are **not screens**: they are the localised UI string tables (English, French,
German), a chain of `char tag[4]`, `u16 length` and NUL-terminated CP437 text closed by `FF FF FF FF`
- [st.md](./st.md).  The plan's "52 each in IFF-like `EZ03`/`EZ04` chunks" was the 4-character key of
the first chunk in `COLPREV.ST0`, not a chunk format.

`.ART` is **not artwork either**: eleven model assemblies, a header plus a tree of `0x1CC`-byte nodes
whose four banks name the `.SHP` parts and whose tail lists the mount points - [art.md](./art.md).
The plan's "a header with six i32 bounds and the entry length, then `.SHP` names with three `i32`
offsets each" was right about the names and wrong about the framing: the "three offsets" are the
position of a part, the names come in two banks of 8 without a position and two of 4 with one, and a
node is a fixed `0x1D0 + 16·mounts` bytes.

**The visible half is done too** (2026-12-08): `ArtAssembly` gives every named mesh and mount an
accumulated world position (253 placements, 60 mounts), and the bake writes eleven
`Assemblies/<id>.prefab` - nodes as transforms, placed meshes as renderers, mount tags as anchors -
with `ShipAssemblyHydrator` rebuilding them in the player - [../assemblies.md](../assemblies.md).

**Acceptance**: the expanded index buffer equals the framebuffer the game blits, byte for byte.
That is a *pixel-index* comparison, not a PNG comparison - the PNG is for the human.  (`SPR` meets
it: [spr.md](./spr.md) section "What is proved".)

**Artifact**: [spr.md](./spr.md) + `SpriteFile.cs` and [st.md](./st.md) + `StringTableFile.cs` and
[art.md](./art.md) + `ArtFile.cs` (done).

## `.FNT` - fonts (18 entries) - **done, [fnt.md](./fnt.md)**

Decoded 2026-12-07.  The container was measured first (`"FONT"`, cell width, cell height, the
per-character table, then the glyphs, `length = 0x0E + 4N + N·w·h` exact on all 18), and the packing
was then settled by the blitter rather than by guesswork: `FUN_00032a14` reads `+4` (bytes per row),
`+6` (rows), `+8`/`+9` (the character codes) and `+0x0A` (the table), takes
`entry = table + 4·(c - first)` = `{ record offset, advance }` and copies the non-zero bytes of
`w·h` consecutive ones.  `GUEST_WATCH_READ` over `MENUFONT` at the main menu logs those very record
offsets, in the order of **"One Player"**, 234 bytes per glyph - the earlier readings (MSB-first-as-ink,
LSB-first, transposed, inverted) were all wrong because the glyphs are **8-bit indexed, one byte per
pixel, `0` = transparent**, and the "4-byte field" at `+8` is really `first`, `last` and the table
offset.  The letters come out as letters under that one reading and no other.

**What is left**: nothing in the decode.  `TmpFontBuilder` turns the decode into a complete TextMeshPro
bitmap font asset (table + atlas, usable like any font in the Editor), `TmpFontHydrator` draws it on a
`TextMeshProUGUI` with its string read from a `.ST` tag, and the build strip removes the font like the
sprite - so the player rebuilds it from the user's `.FNT` - see
[fnt.md](./fnt.md), [fnt.md#next](./fnt.md#next) and `docs/asset-pipeline.md` sections 4-6.

## `.HMP` - the music sequences (7 entries) - **done, [hmp.md](./hmp.md)**

Decoded 2026-12-08.  The entries are HMI `HMIMIDIP` sequences: a header with the track count,
the time base (384), 120 ticks per second and the end-of-tracks pointer, a per-track device list,
and a track table at this release's `0x388`.  Each track is a 12-byte header and MIDI events whose
waits use HMI's high-bit-means-last encoding; controllers 102..119 are HMI bookkeeping and 110/111
are the loop markers.  The tracks tile the header's end pointer exactly and every track ends on
`FF 2F 00`.  `HmpFile.ToStandardMidi` writes the General MIDI arrangement (the conductor plus every
track that lists device 0) as a format-1 SMF at 120 BPM, and `ContentBaker.ExportMusic` bakes the
seven files to `Assets/Generated/Music/`.  The conversion is byte-identical to the MIT `hmi2mid`
reference with its `0x308` base moved to `0x388`; the hashes are pinned in `HmpTests`.

**Played at runtime.**  `MusicPlayer` (`Assets/Scripts/Game/Music/MusicPlayer.cs`) reads the
entry from the content store and renders it with MeltySynth and a General MIDI SoundFont; the
sequencing is `HmiSequencer`, a transcription of the original driver's song handler (HMI waits,
the branch table's loops and branch jumps, the controller 119 trigger the front end's craft
themes arrive on).  The branch table also showed the entries are section collections - `INTRO` is
eleven themes (ten crafts + the default), a race four - see the sections at the end of
[hmp.md](./hmp.md).  The `.mid` files are still there for listening to and arranging with.

## `.SMP` - sound samples (980 entries, 0x1A6E8 for `REFINERY.SMP`) - **done, [smp.md](./smp.md)**

Decoded 2026-12-08.  There is no header at all: an entry is raw 8-bit **unsigned** mono PCM, byte 0
to EOF, silence `0x80` (the 1024-byte block the driver keeps on the card is all `0x80`, and every
entry's mean is on 128).  What the handover rightly refused to assume - that the audio path is the
same as the `.GDV` one - was settled by the driver instead: the SOS module's play service
(`0x800403`) takes a *pointed and a length*, writes the 8237 page/address/count itself and sends the
DSP `0xC4` with that count, so the card reads the buffer verbatim, and the module's `0x41` command
carries the **rate** (`0x2B11` = 11 025, the game's own field at `0x79610`), not a time constant.

**Acceptance met**: the game's own copies in the heap (`BLASTER.SMP` 9 445 bytes at `0x9748b4`,
`MINEDROP.SMP` 8 500 at `0x9844e0` in an attract race) are byte-identical to the archive entries at
exactly the entry length - `SoundSampleTests.TheGameOwnCopyIsTheDecodedEntry` redoes the comparison
from a `--dump-mem` of guest RAM.  The driver plumbing is measured on the block it is fed: 1024 bytes
-> `count 0x03FF` on the 8237 and `C4 00 FF 03` on the DSP.

**Artifact**: `docs/formats/smp.md`, `SoundSample.cs`, `SoundClip`/`SoundHydrator`, the bake kind
`Sounds/<id>.wav` (a lossless PCM `AudioClip`), and `AssetPipelineTests.TheBakedSoundEqualsTheDecodedEntry`.

**What was needed from the machine**: the harness had no 8237 and its DSP command table had the wrong
parameter count for `0x41` (1 instead of 2), which desynchronised the whole command stream - the
reason the sample path never started.  `tools/recomp32/dma32.c` now models the controller's address,
count, page, mode and mask registers, `sb16.c` uses the documented SB16 lengths and starts the
transfer from the channel the driver armed, and a transfer completes on the virtual clock and raises
the card's IRQ.  That needed one more thing from the delivery path: an IRQ whose handler is module
code (the driver installed it with its own selector through INT 21h 25h) is entered in the
interpreter at the selector-relative offset.

## The track's own asset files

* `.TRC` geometry - **done, and baked** (2026-12-08, [trc-geometry.md](./trc-geometry.md)): the box's
  `+0x02` is a vertex pool (`u16 count` + 6-byte `i16 x,y,z` in 1/1024 units) and its `+0x04` a panel
  list, not the sibling chain the first reading assumed; 8 850 panels parse across the ten tracks and
  every corner indexes its own pool.  The panel payload is `count` u16 indices **followed by** `count`
  (u, v) pairs - two arrays, not `(index, u, v)` records - and the panel's `+0x0A` is a **key into the
  `.TRC` name table** that the loader remaps by name to the track's `.MAT` record (`FUN_00038b31`); that
  remap changes 760 HAWAII panels (its `.TRC` key order differs from `.MAT`).  A track mesh is baked for
  all ten tracks (`TrackMeshBuilder` -> one Mesh per `.TRD`,
  `Assets/Generated/Tracks/<track>.trd.prefab`, preview scene `35_TrackPreview`); only `+0x09`, the flag
  bits and NEWYORK's one out-of-range panel stay undecoded.  The header is 0x0C bytes, not 0x12.
* `.TRK` - **done** (2026-12-08, [trk.md](./trk.md)): not scenery meshes but the **tree the renderer
  culls with** - a 0x13C header (the two table offsets, a unit facing vector, the ten grid positions,
  the start-line pair) and then two tables that tile each of the ten entries exactly: a `u16 count` +
  24-byte nodes (kind `-1` = leaf, two children, a draw entry, eight corners) and a `u16 count` +
  8-byte vertex records (three lattice indices plus two per-frame bytes).  650 nodes, 650 reached
  once, 650 exact 2 x 2 x 2 lattice boxes; `+0x02` (43) and the 32 bytes at `+0x90` stay undecoded and
  are documented as such.  Nothing is baked: the polygons live in the `.TRC` and the vertex lattice is
  resolved through a table the renderer builds per frame.
* `.CAM` - **done** (2026-12-08, [cam.md](./cam.md)): 720 bytes = 60 records of three 16.16 positions;
  `FUN_00043b4a` copies exactly 0x2D0 bytes to `0x42E1C` and an attract race on NORWAY leaves the entry
  there byte for byte, and `FUN_00044ccc` keeps the station nearest the subject (`-1` marks an empty
  slot).  Nothing to bake - the player reads it.
* `.ANN` - **decoded and implemented** (2026-12-08, corrected [ann.md](./ann.md)): it is not track
  data but a **screen caption script** - eight bytes name a `.ST` screen, then the preview
  dispatcher's record kinds 0..6 tile all ten entries exactly and end on the kind-3 terminator
  (`FUN_00057a79`; track 6's entry is `COLORADO.ANN`).  The reading is checked cross-format: every
  tag in those scripts is a key of the screen's own string table.  The INT/IN1 scripts are the
  track introduction's (`0x573b7`, [track-intro.md](./track-intro.md)); the values are waits in
  milliseconds, captions + voice samples, and kind-6 remaining-distance thresholds
  ([track-preview.md](./track-preview.md)).

### The small unknowns, closed where they could be

* `.TRD` words `0x0A..0x12` - **closed**: the word at `+0x02` is the offset of a **group table**
  whose count sits at `+0x0A` on all ten tracks and whose variable-size records each name a run of
  0x22-byte slot records.  The count equals the `.TRK` leaf count and the record starts equal the
  leaves' entry offsets on all ten tracks (330 groups, 1 206 slot records).  Only the three dwords a
  group carries at `+0x0A/+0x0E/+0x12` stay undecoded.
* `.TRC` wording - the same mistake was in [trc-geometry.md](./trc-geometry.md): its `+0x06` word is
  the offset of a variable-size box table (1 211 boxes), not a format.
* `.ZON` (2 entries) and `.BNK` (2, the AdLib `DRUM`/`MELODIC` banks) are **still open**, and stay open
  by choice: nothing in the reimplementation reads them - the music is the General MIDI export of the
  `.HMP` files, so the FM banks would only matter for an AdLib-accurate soundtrack.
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
