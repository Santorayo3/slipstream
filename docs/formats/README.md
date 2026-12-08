# Formats - index

Byte maps of the data the reimplementation consumes, each written from the files **and** proven
against the running game.  Method, for every format:

1. a reader in `tools/formats/` parses the real shipped data;
2. the same bytes are dumped out of the running program with the harness (`--dump-mem`), or a
   number the game itself displayed/used is compared;
3. the two agree - that is the proof, not a plausible-looking hexdump.

| format | reader | proof |
|---|---|---|
| [`.RES` archive container](./res-container.md) | [res-read.ps1](../../tools/formats/res-read.ps1) + [ResArchive.cs](../../Slipstream%205000/Assets/Scripts/Content/ResArchive.cs) | all 2 447 names decrypt to printable names + one of 19 extensions; the payload is flat and the last entry ends exactly at the directory offset; `CAN.TRC` is **byte-identical** to the box table the game holds at `[0x33D44]` |
| [track: `.TRD` slot graph + `.TRC` box table](./track.md) | [track-read.ps1](../../tools/formats/track-read.ps1) + [TrackData.cs](../../Slipstream%205000/Assets/Scripts/Content/TrackData.cs) | `.TRD` equals the slot array at `[0x33D40]` byte for byte; a slot's origin decodes to the position the game reports, its box bounds to the box `FUN_00038524` tests; the C# walk reproduces the recorded NORWAY route |
| [driver record `0x4E` and entity record `0xAE`](./records.md) | [records.ps1](../../tools/formats/records.ps1) + [RaceRecords.cs](../../Slipstream%205000/Assets/Scripts/Content/RaceRecords.cs) | the values decode to numbers the game showed: `CASH: $750`, lap 5 057 ms, rank, slot `0x0836`, entity handle `0x6CC`, and the entity list the renderer walks |
| [`.PAL` track palette](./pal.md) | [PaletteFile.cs](../../Slipstream%205000/Assets/Scripts/Content/PaletteFile.cs) | a header of `first=0, count=248` plus 744 body bytes equals the game's own palette buffers `0x2B2B4`/`0x2B5B4` **byte for byte** in a running attract race (0 differing bytes), and the eight system colours after it are the constant at image `0x54308` |
| [gameplay constants](./constants.md) | [GameplayTables.cs](../../Slipstream%205000/Assets/Scripts/Sim/GameplayTables.cs) / [IntegerMath.cs](../../Slipstream%205000/Assets/Scripts/Sim/IntegerMath.cs) / [GameplayConstants.cs](../../Slipstream%205000/Assets/Scripts/Sim/GameplayConstants.cs) | the documented generator reproduces all 20 483 `MATHS.BIN` entries and the whole file byte for byte; the trig wrappers match the mathematical definition; every scalar appears in the doc and is read back by [tools/gameplaytests](../../tools/gameplaytests/Program.cs) |
| [x87 audit](./x87-audit.md) | [ProbeAddr.java](../../tools/ghidra/scripts/ProbeAddr.java) + the emitted C | 46 x87 opcode sites: 18 in the three real math bodies, 28 in data/decode artifacts that no run enters; the simulation is integer-only |
| [the time base](./clock.md) | [SimulationClock.cs](../../Slipstream%205000/Assets/Scripts/Sim/SimulationClock.cs) + `tools/simrun --verify` | the ISR model reproduces **697 of 697** recorded clock accumulators exactly, and all 697 recorded frame deltas obey the scale/inverse rules; `tools/simrun --check` re-derives them from the tape |
| `.TRK`, `.CAM`, `.ANN` | - | **not decoded yet**: sizes and headers are in the catalogue below, the payloads are Tier B - the plan for them is [tier-b-plan.md](./tier-b-plan.md) |
| `.PAL` | decoded - see the row above | |
| [`.SHP` mesh](./shp.md) | [ShpFile.cs](../../Slipstream%205000/Assets/Scripts/Content/ShpFile.cs) | header, face table, vertex pool (a `u16` count and six-byte `1/64` positions), per-face index/normal/UV records and the name table; the `+0x20` bounds are the pool's bounds times `2^(+0x02)` on **all 280 entries**; every face of the ten race ships walks exactly to `+0x10`; the renderer reads the count (pc `0x26242`) and the vertices with the six-byte stride (pc `0x1DD7C`), and the ten ships' in-RAM copies equal the decode vertex for vertex |
| [`.MAT` materials](./mat.md) | [MaterialFile.cs](../../Slipstream%205000/Assets/Scripts/Content/MaterialFile.cs) | `u16 count`, `u16 version` (must be 1) and `count` 46-byte records = the entry's length on all 23 libraries; the loader `FUN_00018D0F` builds 0x54-byte entries (R, the clamped green shade, four 2.14 factors, a shift, the texture name, B) and the dumped NORWAY table equals the decode field by field (50 of 50) |
| [`.SPR` sprites](./spr.md) | [SpriteFile.cs](../../Slipstream%205000/Assets/Scripts/Content/SpriteFile.cs) | `u16` width, `u16` height, six more words, then `width*height` **uncompressed** palette indices and - in 58 of 886 files - an embedded palette (`u16 firstIndex`, `u16 count`, `count*3` VGA bytes, 185 or 248 entries); the arithmetic fills all 886 entries with nothing left over, at poll 1 000 000 the mode 13h page at `0xA0000` equals GREMLOGO.SPR's pixel block **64 000 of 64 000 bytes**, the header `+0x08` transparent index is proved from `FUN_000328e8` (214 of 886 use one; the rest are `0xFFFF` opaque), and all 886 bake as real `Sprite` assets with that alpha |
| [`.FNT` fonts](./fnt.md) | [FontFile.cs](../../Slipstream%205000/Assets/Scripts/Content/FontFile.cs) | `"FONT"`, cell width and height, first/last character, a table of `{record offset, advance}` per character and the `w*h`-byte glyphs (one byte per pixel, `0` transparent); `FUN_00032a14` reads exactly those fields, and a `GUEST_WATCH_READ` over `MENUFONT` while the main menu is up logs the record offsets of **"One Player"** in order - the reader's own prediction; the length is exact on all 18 entries |
| [`.ST0`/`.ST1`/`.ST2` strings](./st.md) | [StringTableFile.cs](../../Slipstream%205000/Assets/Scripts/Content/StringTableFile.cs) | **not screens - text**: 52 screens each in English/French/German - a chain of `char tag[4]`, `u16 length` and NUL-terminated **CP437** text closed by `FF FF FF FF`; the chain is exact in all 156 entries, the three languages of a screen carry identical tag keys, and `MOD1` decodes to `Split-Screen` / `Écran divisé` / `Geteilter Bildschirm` |
| [`.ART` model assemblies](./art.md) | [ArtFile.cs](../../Slipstream%205000/Assets/Scripts/Content/ArtFile.cs) | not artwork: a 0x58-byte header plus a tree of `0x1CC`-byte nodes (tag, child, sibling, class word, position, two 8-slot banks of 12-byte `.SHP` names, two 4-slot banks of names *with* positions, a mount tail of `{char tag[4]; i32 x,y,z}` records); the nodes tile all eleven entries exactly to EOF, **all 253 names resolve** to archive entries, `FUN_00011808`/`FUN_00011FCC`/`FUN_000120AC` read those very offsets, and the eleven in-RAM copies in an attract race (`RACER0` at `0x8BEC18`) equal the decode byte for byte; **assembled into eleven prefabs** - 47 nodes, 253 placements and 60 mounts with world positions ([../assemblies.md](../assemblies.md)) |
| [`.HMP` music](./hmp.md) | [HmpFile.cs](../../Slipstream%205000/Assets/Scripts/Content/HmpFile.cs) | **decoded and exported as General MIDI**: a `HMIMIDIP` header (track count, time base 384, 120 ticks/s at `0x30`..`0x3F`), per-track device lists at `0x80`, the track table at `0x388` (a 12-byte header plus MIDI events), and HMI waits whose high bit means last. The tracks tile the `0x20` end pointer exactly and every event stream ends on `FF 2F 00`; the seven converted files are **byte-identical** to the MIT `hmi2mid` reference with its base moved to `0x388`, and the hashes are pinned by [HmpTests.cs](../../tools/contenttests/HmpTests.cs) |
| [`.SMP` sound samples](./smp.md) | [SoundSample.cs](../../Slipstream%205000/Assets/Scripts/Content/SoundSample.cs) | **decoded**: raw 8-bit **unsigned** mono PCM, no header - the entry's size is the sample's size; 980 entries, 2 439..379 315 bytes, 44 639 506 in all, every entry's mean on 128 (the middle of the unsigned range, which is what the driver's 1024-byte idle block is made of). Proved from the running game: the SOS driver's play service (`0x800403`) hands the card `EDI` as the 8237 address and `ECX - 1` as the count, the card is told **11 025 Hz** once (`0x41` = `0x2B11`, the game's own field at `0x79610`), and a 50 M-poll attract race holds `BLASTER.SMP` (9 445 bytes at `0x9748b4`) and `MINEDROP.SMP` (8 500 at `0x9844e0`) **byte-identical** to the archive entries at exactly the entry length |
| [`.GDV` cutscenes](./gdv.md) | [GdvFile.cs](../../Slipstream%205000/Assets/Scripts/Content/GdvFile.cs) | **container and codec decoded**: 24-byte header (magic `0x29111994`, a video **mode index** into the player's own width/height tables, frame count, fps, version, audio bytes/second, video bytes/frame - the player's `Audio size:` / `Video size:` banner strings name the last two), a 768-byte palette, then per frame `audio (22050/fps) + {0x1305, len, type} + payload`; type 2 is a picture, type 3 (8 zero bytes) repeats the previous one. `INTRO.GDV` tiles to **341 pictures + 44 repeats, ending exactly at EOF**; the codec is an LZ77-style delta read out of the player's second code object (`0x30071` byte oriented, `0x30000` word oriented): 2 bits per operation from a control byte, literal / back-reference (window 4 KiB or 8 KiB) / *unchanged run* / end.  All 341 payloads account for exactly 320×180 bytes and every back-reference stays inside the frame.  `LOGO_S.GDV` is the **second record layout** (two extra bytes per record) with 320×200 pictures, and walks to EOF the same way (64 pictures + 18 repeats).  The per-frame audio blocks (8-bit unsigned mono, 1 837 / 2 450 bytes) are decoded into one stream and played at the rate they fill (22 044 / 22 050 Hz); the sound is accepted by playback (source and listener RMS 0.0915).  The deeper frame/SB16-DMA state proof is documented as an optional check, not a gate |
The `.RES` container and the track/record formats are **Tier A** (gameplay); the models, textures,
sprites and sound banks are **Tier B** (assets) and are only catalogued here - see
[PLAN.md](../../PLAN.md) step 6 for why that split is allowed.

The readers that ship in the game are the C# ones in `Slipstream.Content`; the cache, the source
picker, the id registry and the build audit around them are described in
[../content-pipeline.md](../content-pipeline.md).  The PowerShell scripts stay as the independent
second opinion the byte maps were written from.

## What the archive holds (SLIPSTRM.RES)

| extension | count | what it is |
|---|---|---|
| `.SMP` | 980 | sound samples (`REFINERY`, `MINEDROP`, `BLASTER`, `ENGSTART`, ...) |
| `.GDV` (loose files) | 2 | cutscenes (`INTRO.GDV`, `LOGO_S.GDV`) - **not in the archive**: they sit next to it and belong to the second executable, [gdv.md](./gdv.md) |
| `.SPR` | 886 | sprites |
| `.SHP` | 280 | 3D shapes / meshes |
| `.ST0` `.ST1` `.ST2` | 52 each | backdrop / station art sets |
| `.ANN` | 32 | per-track annotation (10 of them are the tracks' own) |
| `.MAT` | 23 | materials |
| `.FNT` | 18 | fonts |
| `.ART` | 11 | the model assemblies: the `.SHP` parts of `RACER0`..`RACER9` and `DRONE`, their tree and their mount points |
| `.TRC` `.TRD` `.TRK` `.CAM` `.PAL` | 10 each | the ten tracks: boxes+geometry, slot graph, ?, camera, palette |
| `.HMP` | 7 | HMI music sequences - [General MIDI export](./hmp.md) |
| `.ZON` `.BNK` | 2 each | `DRUM`/`MELODIC` are AdLib instrument banks (not used by the GM export); `.ZON` is not decoded |

The ten track names in the data are `CHICAGO`, `CAN`, `NEWYORK`, `AMAZON`, `EGYPT`, `LONDON`,
`NORWAY`, `HAWAII`, `TOKYO`, `CAVE` - the Choose Track screen shows *Arizona* where the data says
`CAN` and *France* where the data says `CAVE`, so the screen's labels are not the entry names.
