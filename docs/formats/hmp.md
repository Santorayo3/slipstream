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
exactly at the `0x20` pointer.  The remaining bytes are a trailer (six zero bytes on `WIN`/`LOSE`,
a small 24-byte-record table on the others) and are not part of the music; they are not read.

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

## Playing the sequences at runtime

The port does not ship anything derived from the music: the seven `.HMP` entries stay in the
user's `SLIPCD.RES` and `MusicPlayer`
([`Assets/Scripts/Game/Music/MusicPlayer.cs`](../../Slipstream%205000/Assets/Scripts/Game/Music/MusicPlayer.cs))
reads the entry from the content store (`ContentRuntime`), renders it with
[MeltySynth](https://github.com/sinshu/meltysynth) (MIT, vendored under
`Assets/Scripts/Game/Music/MeltySynth`) through a General MIDI SoundFont, and routes the result
into the `Music` group of `Assets/Audio/MainMixer` (the `MusicVolume` parameter).

* **The arrangement** - `HmpFile.ToStandardMidi(true)` is the same format-1 file as the export,
  except that the two loop controllers stay controller events (`B0 6E vv` / `B0 6F vv`) instead
  of the `Loop start` / `Loop end` text markers.  (The text markers are what `hmi2mid` writes
  and what the exported `.mid` files carry; the hashes above are of that variant.)
* **Looping** - the driver loops at CC111: it jumps back to the CC110 before it and repeats that
  section for ever.  Measured on the translation, not assumed: `build32\slipstrm32.exe` run from
  the race fixture (`--state build32\race.slips32`) with the OPL2 write stream logged
  (`SLIP_OPLLOG=<file>`), its writes from poll 66 118 041 onward recur byte for byte every
  55 924 467 polls (55.925 s) to the end of the 402 M-poll run.  That period is 6711 HMI ticks -
  `INGAME3`'s first section, CC110 at tick 2 to CC111 = 129 at tick 6713, at 120 ticks a second.
  The sections after it (CC111 = 131, 133) never play: the run ends four loop iterations later
  still in the first one.  That is MeltySynth's `MidiFileLoopType.IncredibleMachine` with
  `Play(loop: true)`: the CC110 is the loop start, the CC111 the loop end, and the sequencer
  jumps back to the last loop start.  `WIN` and `LOSE` carry no loop controllers (their branch
  counts are zero), so they play once.
* **Which sequence** - the front end plays `INTRO.HMP` (FUN_00055dfa, string at `0x54092`);
  a race picks one of the four `INGAME` entries from the table at `0x5801a` (FUN_00057a79).  The
  port's choice (`MusicTracks.PickRace`) draws from the presentation's own generator, so it does
  not consume the simulation's random stream.
* **The SoundFont** - `MuseScore_General.sf2` (MIT: (c) Frank Wen's FluidR3, Michael Cowgill's
  FluidR3Mono conversion, S. Christian Collins' MuseScore_General; licence, readme, changelog and
  sample-source table are next to it) in `Assets/StreamingAssets/Music`.  It is 206 MiB, so
  `.gitignore` keeps the `.sf2` out of the repository and
  [`tools/fetch-soundfont.ps1`](../../tools/fetch-soundfont.ps1) downloads it.  MeltySynth reads
  16-bit SF2 only - no SF3/Ogg sample data - and ignores the SF2's modulator list.
* **What is not reproduced** - the rest of the branch table (the CC109/CC110 value 255, the
  CC113/CC114/CC121 callbacks, the CC103/CC104 controller-restore mask).  The measured run
  stayed in the CC111 = 129 loop for all 402 M polls, so nothing in the port depends on them;
  they are not implemented and stay open.
