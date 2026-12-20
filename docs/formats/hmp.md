# `.HMP` - the music sequences (7 entries, `INTRO` 0x12A46 … `LOSE` 0xAAD)

The game's HMI sound system plays seven `HMIMIDIP` sequences.  They are MIDI events in an HMI
container: the note, controller, program-change, pitch-bend, meta and sysex bytes are the MIDI
ones, and the only translation needed is the *time base* - the HMI sequencer's ticks per second -
plus the choice of the General MIDI tracks.  The reader is
[`HmpFile.cs`](../../Slipstream%205000/Assets/Scripts/Content/HmpFile.cs); the exporter is
`Slipstream > Export music as MIDI` (`ContentBaker.ExportMusic`), which writes
`Assets/Generated/Music/<id>.mid` in the same baked tree as the meshes and sprites.

## The header (measured on all seven entries)

| offset | size | value |
|---:|---:|---|
| `0x00` | 8 | `HMIMIDIP` |
| `0x08` | 8 | version string, `013195` followed by NULs in all seven |
| `0x10` | `0x10` | zero |
| `0x20` | 4 | end of the track data (the last track's end), e.g. `0xE17` on `WIN` |
| `0x24` | `0x0C` | zero |
| `0x30` | 4 | track count |
| `0x34` | 4 | time base: **384** on all seven |
| `0x38` | 4 | HMI ticks per second: **120** on all seven |
| `0x3C` | 4 | the song's nominal duration in seconds |
| `0x40` | `0x40` | priority table: 16 dwords, indexed by MIDI channel |
| `0x80` | `20 * tracks` | device list per track, 5 entries of `{id, 0xA0, 0, 0}` |
| `0x388` | - | the first track header |

The device ids are HMI's device catalogue: `0` = General MIDI, `2` = FM (AdLib), `3` = C, `4` =
MT-32, `5` = digital, `6` = internal speaker, `7` = W, `10` = Ultrasound.  A track with no
`0xA0` entry is device-independent (track 0 is the conductor and has none).  `0x388` is this
release's fixed header size; the MIT `hmi2mid` converter targets a revision whose table starts at
`0x308`.  The bytes between the device table's end and `0x388` are zero on all seven entries.

## A track

```
+0x00 u32  track number (0 .. count-1, in order)
+0x04 u32  byte length, including this 12-byte header
+0x08 u32  MIDI channel (0..15; the event status bytes agree)
+0x0C ...  events
```

The events tile `[header+12, header+length)` exactly and end on `FF 2F 00`; the last track ends
exactly at the `0x20` pointer.  The remaining bytes are the branch table (§ below) - six zero
bytes on `WIN`/`LOSE` (no records) and the records plus their controller lists on the others.

### Waits and events

A wait is HMI's own variable-length number: each byte contributes its low seven bits, the **high
bit means last** (the opposite of SMF's VLQ), lowest group first.  Waits accumulate until an event
is emitted.  The event then uses the MIDI encoding - status, one or two data bytes, running status
when the status' high bit is clear, `FF` meta with a one-byte length, `F0` sysex with a one-byte
length.

Two HMI controls sit inside the MIDI controller range:

* controllers 102..119 except 110/111 are HMI bookkeeping; they are dropped and their wait is
  carried into the next emitted event;
* 110 (`Loop start`) and 111 (`Loop end`) become SMF text meta events (`FF 01`), so the loop
  points survive the export.

## The conversion

`HmpFile.ToStandardMidi` writes SMF format 1:

* division = the header's time base (384);
* the conductor (track 0) gets a `FF 51 03 07 A1 20` tempo - 500 000 µs per quarter, 120 BPM -
  because the HMI file has no tempo event of its own;
* the included tracks are the conductor plus every track whose device list contains 0 (General
  MIDI) or is empty; the AdLib-only variants are left out;
* a track's wait `t` HMI ticks becomes `(t * 2 * timeBase + remainder) / ticksPerSecond` SMF ticks,
  the division remainder carrying into the next delta (the factor 2 is 1 000 000 / 500 000);
* the track name is the device list in brackets, with the channel's priority appended on part
  tracks - `[GUFW]`, `[GUMF9]` - exactly as `hmi2mid` names them.

## Measured

| entry | bytes | tracks | duration | data end | notes | `.mid` bytes |
|---|---:|---:|---:|---:|---:|---:|
| `INTRO.HMP` | 76 358 | 10 | 302 s | `0x1131C` | 8 024 | 69 835 |
| `INGAME2.HMP` | 29 907 | 8 | 131 s | `0x6E9F` | 3 330 | 27 700 |
| `INGAME3.HMP` | 117 748 | 14 | 299 s | `0x1C052` | 14 028 | 115 706 |
| `INGAME4.HMP` | 33 160 | 11 | 129 s | `0x78B3` | 3 616 | 29 957 |
| `INGAME6.HMP` | 21 354 | 7 | 92 s | `0x4E25` | 2 305 | 19 234 |
| `WIN.HMP` | 3 613 | 6 | 17 s | `0xE17` | 318 | 2 846 |
| `LOSE.HMP` | 2 733 | 6 | 10 s | `0xAA7` | 208 | 1 903 |

Every part track in these files lists General MIDI, so all tracks are exported.  The tracks are
parallel: their end times agree with the duration field to within a second or two.  `INTRO`'s
nominal 302 s is shorter than its 419 s of sequence because it is an attract loop, not a fixed
jingle.

## What is proved

The conversion was checked against an independent implementation: the MIT
[`NRS-NewRisingSun/hmi2mid`](https://github.com/NRS-NewRisingSun/hmi2mid) converter with its
`0x308` base moved to this release's `0x388`.  All seven outputs match **byte for byte**; the
hashes are pinned in [`HmpTests.cs`](../../tools/contenttests/HmpTests.cs):

```
INTRO   84a92eae7292a18cc2bf4c326f8ffcb808563aa4cb62be65fd81d6644d4f3c05
INGAME2 ec838830951b0387ad96939e3b2a1c411f2940018e9a0e5f3727abfa988d202b
INGAME3 14bd09e3d03984484235d0dde419e3e18d1bd77b74b8e1ef1d0d70e03c4b0cf0
INGAME4 36640538061867387ea3692009710a4bd1536f1d82b770b574feb35b0adc13b6
INGAME6 bce7a1e078c47b7079604a2882bdb508176d16c804b2e195338783d0ec600521
WIN     cca961630909b387dcf9675bd08b008a5c4086d7d4536dd68ead5bdf852568a4
LOSE    5ba4fab3ec9749a5fc6d7ad3811645ae31c320fdeabd4e6cfff68b60db519067
```

The test also walks the emitted `MThd`/`MTrk` chunks to the last byte and checks every track ends
on its own `FF 2F 00`; the structural half does not depend on the reference.

The `.BNK` entries (`DRUM`, `MELODIC`, 5 404 bytes each) are AdLib instrument banks for the FM
driver, not part of a General MIDI arrangement, so they are not read.

## The branch table

After the last track's events the entry carries the driver's branch table; `HmpFile.Parse` reads it
into `HmpFile.Branches(track)`.  The record is the HMIBranch of NBlood's `hmpplay.h`:

```
at the header's 0x20 end pointer
  counts    one byte per track: how many records the track has
  records   sum(counts) * 24 bytes, in track order
  cc lists  the pairs the records' cc offsets point at
```

| offset | size | field |
|---:|---:|---|
| 0x00 | 4 | byte offset into the track's event data (from its first delta) where the branch resumes |
| 0x04 | 1 | id: the number controllers 109..121 name the branch by |
| 0x05 | 1 | patch: the program the driver sends on entry when `ccrestore[108]` is set |
| 0x06 | 1 | loop count: 255 = always, 0 = never, otherwise the repeats left (the file carries 0; CC109 writes it at run time) |
| 0x07 | 1 | controller count: bytes the cc offset reads (`{controller, value}` pairs) |
| 0x08 | 4 | pad, the same value as the cc offset in these entries |
| 0x0C | 4 | cc offset: byte offset into the entry of the controller list |
| 0x10 | 8 | reserved (0) |

Measured (the ids in file order; every part carries the same list, the conductor carries none):

| entry | records per part | ids |
|---|---:|---|
| `INTRO.HMP` | 22 | BF 81 BE 83 BD 85 BC 87 BB 89 BA 8B B9 8D B8 8F B7 91 B6 93 B5 95 |
| `INGAME2.HMP` | 8 | BE 81 BD 83 BC 85 BB 87 |
| `INGAME3.HMP` | 8 | BE 81 BD 83 BC 85 BB 87 |
| `INGAME4.HMP` | 8 | BF 81 BE 83 BD 85 BC 87 |
| `INGAME6.HMP` | 8 | BE 81 BD 83 BC 85 BB 87 |
| `WIN.HMP`, `LOSE.HMP` | 0 | - |

The `0x81`, `0x83`, .. ids are the **loop** records; `0xB5`..`0xBF` are **themes**.  `INTRO.HMP` is
not one piece but eleven sections - ten craft themes (0xB5..0xBE) and the default (0xBF) - and each
race entry carries four (0xBB..0xBE; `INGAME4` 0xBC..0xBF).  Every record's controller list is one
controller 119 pair (`77 vv`), and the restore mask is all zero (the header bytes 0x300..0x387), so
a branch sends no controller on entry.

## The HMI sequencer

`HmiSequencer` ([`Assets/Scripts/Game/Music/HmiSequencer.cs`](../../Slipstream%205000/Assets/Scripts/Game/Music/HmiSequencer.cs))
is a transcription of the original driver's song handler (FUN_0006794E..; the reference
implementation is NBlood's `source/hmpplay/src/hmpplay.cpp`, `HMISongHandler` /
`HMIBranchToSongLocation` / `HMISetTrackState`).  It emits the sequence through `MidiOut`;
`MusicPlayer` forwards that to MeltySynth's `Synthesizer`.

* **The clock** - a wait is an HMI variable-length number (seven bits a byte, the byte with the
  high bit set ends it - the opposite of an SMF's) counted in ticks at the header's
  ticks-per-second.  The handler ticks per sample: `accumulator += ticksPerSecond` per sample,
  a tick runs whenever it passes the sample rate (NBlood: `song_timeraccum += song_timerrate`).
* **The controllers** (0xB0):
  * 109 / 115 set the loop count of the record their value names to the byte **six past the
    controller event** (`B0 6D 81` is followed by `B0 6E FF`, so the count is 255);
  * 111 / 112 (117 / 118 for the track alone) count that loop count down - 255 and 0 do not
    count - and while it is not zero jump every live track to the record of that id;
  * 114 (all tracks) and 121 (the one) branch there; 119 calls the game's trigger callback with
    its value; 103 / 104 fill the controller-restore mask; 108, 110, 113, 116 and 120 do nothing;
  * everything else - notes, program changes, controllers, bends - is General MIDI and goes on.
* **Loops** - the jump lands at the record's offset, which is the delta right behind the CC110
  (loop start) event of the section, so the section repeats for ever.  110's value 255 is not a
  count the driver reads: it is only what CC109's `[6]` picks up.
* **Theme jumps** - `JumpToBranch(id)` is the game's 0x624F2: every live track is set to the
  offset of the record with that id and its first delta.  It is what the trigger callback does
  when the front end has named a theme (below).

## The craft themes

The per-vehicle music is not a file per craft: it is the theme sections of `INTRO.HMP`.

* `FUN_00055EFC(zone)` - called with the craft's zone when the vehicle panel opens (0x45D37,
  after the fade) and with 0 when the panel is cancelled (0x46172) - reads the table at
  `0x55F24` (zones 1..10: `38 3B 37 3A 3E 35 3C 39 3D 36`, 0x3F for 0) and hands
  `[0x5408C]` (the front-end sequence's handle) and that value to `FUN_00011038`, which stores
  them as the driver's pending branch (0x79504 / 0x79580).  `VehicleThemes` carries the table
  as branch ids (`0x80 | value`).
* The driver's **trigger callback** (0x10F08, registered for every controller 119 value by
  0x10F44 / 0x622AC) applies it: for a 119 value with `value & 0x7F < 4`, if the pending branch
  is set and the song matches, it calls 0x624F2 with it and clears the pending branch.  So the
  theme changes at the song's next controller 119, not at the click - INTRO's section up to
  its first 119 is silent of triggers for up to 3.75 s (450 ticks).
* Measured on the sequencer (HmiSequencerTests): a jump to a theme restarts every track at its
  record offset wherever in the song it happens - the six seconds after a jump to 0xB5 at 10 s
  and at 20 s are the same stream - and the theme sections are what the craft table names.
* The races have their own theme changes: every 10 s `FUN_00051F85` picks an entry of the
  per-song sequence at 0x59366.. (`{0x3E, 0x3C, 0x3B, 0x3D, ...}`; rank 1..9 maps through the
  dwords at 0x59116, and finished/rank 0 takes the second entry), the driver gets its id
  (0x59143 / 0x5916B, OR 0x80 in `FUN_000624F2`) and the sequence jumps there.  The port is
  implemented: `RaceMusic` holds the four per-song tables and the rank table, and `RaceSession`
  reads the machine's song (`0x59312`) and resolved theme (`0x5930a`) after adoption and every
  original frame (`SyncRaceMusic`), calling `MusicPlayer.Play(MusicTracks.Race[song])` and
  `MusicPlayer.SetTheme(0x80 | theme)`.  `MusicPlayer`'s pending theme now survives a SoundFont
  load (`ApplyWanted` no longer clears `_pendingTheme`), so a race or vehicle-screen `SetTheme`
  before the first sound-font load is kept.
* The four race entries' branch records are the theme ids the rank table selects: `INGAME2/3/6`
  hold `0xBE 0x81 0xBD 0x83 0xBC 0x85 0xBB 0x87`; `INGAME4` holds
  `0xBF 0x81 0xBE 0x83 0xBD 0x85 0xBC 0x87` (docs above).  `MusicTracks.PickRace` remains the
  fallback for a race with no original machine; with the machine running `RaceSession` reads the
  actual `[0x59312]` instead.

## Playing the sequences at runtime

The port does not ship anything derived from the music: the seven `.HMP` entries stay in the
user's `SLIPCD.RES` and `MusicPlayer`
([`Assets/Scripts/Game/Music/MusicPlayer.cs`](../../Slipstream%205000/Assets/Scripts/Game/Music/MusicPlayer.cs))
reads the entry from the content store (`ContentRuntime`), plays it with `HmiSequencer` and
renders what it emits with [MeltySynth](https://github.com/sinshu/meltysynth) (MIT, vendored under
`Assets/Scripts/Game/Music/MeltySynth`) through a General MIDI SoundFont, routing the result into
the `Music` group of `Assets/Audio/MainMixer` (the `MusicVolume` parameter).

* **Looping** - measured on the translation, not assumed: `build32\slipstrm32.exe` run from the
  race fixture (`--state build32\race.slips32`) with the OPL2 write stream logged
  (`SLIP_OPLLOG=<file>`), its writes from poll 66 118 041 onward recur byte for byte every
  55 924 467 polls (55.925 s) to the end of the 402 M-poll run.  That period is 6711 HMI ticks:
  `INGAME3`'s first section.  The sequencer repeats the same period to the tick
  (`HmiSequencerTests` measures 6711 between every fourteenth controller 119 trigger of
  `INGAME3`), and `WIN`/`LOSE`, which have no branch records, end on their last track.
* **Which sequence** - the front end plays `INTRO.HMP` (FUN_00055dfa, string at `0x54092`);
  a race picks one of the four `INGAME` entries from the table at `0x5801a` (FUN_00057a79).  The
  port's choice (`MusicTracks.PickRace`) draws from the presentation's own generator, so it does
  not consume the simulation's random stream.
* **The themes** - `MusicPlayer.SetTheme(branchId)` is the original's theme select
  (`FUN_00055EFC`): it sets the pending branch and the sequencer jumps at the next controller
  119.  `VehicleScreen` calls it with `VehicleThemes.ForZone(SelectedZone)` when the vehicle
  panel opens and `MusicPlayer.ClearTheme()` (the default theme, branch 0xBF) when the panel is
  cancelled.
* **The SoundFont** - `MuseScore_General.sf2` (MIT: (c) Frank Wen's FluidR3, Michael Cowgill's
  FluidR3Mono conversion, S. Christian Collins' MuseScore_General; licence, readme, changelog and
  sample-source table are next to it) in `Assets/StreamingAssets/Music`.  It is 206 MiB, so
  `.gitignore` keeps the `.sf2` out of the repository and
  [`tools/fetch-soundfont.ps1`](../../tools/fetch-soundfont.ps1) downloads it.  MeltySynth reads
  16-bit SF2 only - no SF3/Ogg sample data - and ignores the SF2's modulator list.
* **The arrangement export** - `HmpFile.ToStandardMidi` still writes the General MIDI SMF the
  editor exports (`Slipstream > Export music as MIDI`); its `ToStandardMidi(true)` variant, with
  the loop controllers left as controller events for MeltySynth's `MidiFileSequencer`, is no
  longer on the runtime path.
* **What is not reproduced** - the controller-restore mask / patch on branch entry (ccrestore is
  zero in every shipped entry, and the sequencer sends the record's controller list when it is set),
  and the branch records of a track that lacks the id jumped to (the original scans off the end of
  the record list; the sequencer leaves that track where it is, which no shipped theme hits).
