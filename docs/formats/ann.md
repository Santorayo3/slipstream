# `.ANN`: a screen's caption script

The `.ANN` files are not track geometry.  Each one names a **screen** and then holds the script that
screen plays: waits, string tags and a terminator.  The eight bytes at the front are the screen's name
(`NORPREV `, `CHIPREV `, `CHIINT  ` ...), and that name is a `.ST0`/`.ST1`/`.ST2` entry - so a tag in
the script resolves to the screen's own **localized text**, which is the check that makes this a
script and not a table of numbers.

There are **two record layouts** under the same extension:

* the nine `*PREV.ANN` entries (156..272 bytes, no `CAN.ANN`) - the track-preview scripts this file
  originally mapped; their record layout is decoded and proved, their numeric meanings are not;
* the twenty `*INT.ANN` / `*IN1.ANN` entries for the track introduction screen `FUN_000573b7`
  (both variants are decoded, implemented and documented in
  [track-intro.md](./track-intro.md)); the format and kinds are summarised below.

The reader is `AnnotationFile` in
[AnnotationFile.cs](../../Slipstream%205000/Assets/Scripts/Content/AnnotationFile.cs) for the PREV
records, `TrackIntroScript` in
[TrackIntroScript.cs](../../Slipstream%205000/Assets/Scripts/Content/TrackIntroScript.cs) for the
INT/IN1 records, and `FaceAnimScript` in
[FaceAnimScript.cs](../../Slipstream%205000/Assets/Scripts/Content/FaceAnimScript.cs) for the face
streams a kind-4 INT record carries.

**Status of the PREV records: the record layout is decoded and proved (it tiles every entry exactly
and every tag resolves in the screen's string table); the meaning of the two header words and of the
numeric values is not.**  The INT/IN1 records are decoded and implemented (section 2 below).

## 1. The PREV records

The nine entries that exist are **156 .. 272 bytes**; the ten tracks have nine of them, because the
shipped archive has no `CAN.ANN`.

```
+0x00 char[8] the screen's name, space padded   -> a .ST0/.ST1/.ST2 entry (`NORPREV `)
+0x08 u32     0 on all nine entries - not decoded
+0x0C u32     0x2AF8 (11 000) on all nine entries - not decoded
+0x10        the script, four record kinds that tile the entry exactly:
```

```
kind 1,  4 bytes   u16 kind, u16 value                  (500, 2000, 2500, 3500, 4000, 5000 seen)
kind 2,  8 bytes   u16 kind, char[4] tag, u16 trailing  (trailing is 0 in every shipped record)
kind 3,  2 bytes   u16 kind                             (exactly one per file, always the last record)
kind 6, 14 bytes   u16 kind, i32 value, u16 flags, char[4] tag, u16 trailing
                                                        (flags 2 and trailing 0 in every record)
```

Every entry tiles exactly, with nothing left over and no other kind:

| track | screen | size | kind 1 | kind 2 | kind 3 | kind 6 | tags |
|---|---|---|---|---|---|---|---|
| CHICAGO | `CHIPREV` | 156 | 4 | 3 | 1 | 7 | 10 |
| CAN | - | - | - | - | - | - | the archive has no `CAN.ANN` |
| NEWYORK | `NYCPREV` | 172 | 6 | 4 | 1 | 7 | 11 |
| AMAZON | `AMAPREV` | 272 | 9 | 8 | 1 | 11 | 19 |
| EGYPT | `EGYPREV` | 268 | 7 | 5 | 1 | 13 | 18 |
| LONDON | `LONPREV` | 208 | 6 | 5 | 1 | 9 | 14 |
| NORWAY | `NORPREV` | 246 | 7 | 4 | 1 | 12 | 16 |
| HAWAII | `HAWPREV` | 172 | 3 | 2 | 1 | 9 | 11 |
| TOKYO | `TOKPREV` | 222 | 6 | 5 | 1 | 10 | 15 |
| CAVE | `CAVPREV` | 216 | 5 | 3 | 1 | 11 | 14 |

The archive also holds the twenty **INT/IN1** entries (`HAWINT.ANN`, `COLINT.ANN`, `CHIINT.ANN`,
`AMAINT.ANN`, `EGYINT.ANN`, `NORINT.ANN`, `CAVINT.ANN`, `TOKINT.ANN`, `NYCINT.ANN`, `LONINT.ANN` and
their `*IN1.ANN` twins), 32 `.ANN` files in all.  They sit next to `GLOBE.MAT`, `STARFONT.FNT`,
`CH_TRACK.SPR`, `STARS.SPR`, `GLOBE.SHP` and `FLAG.SHP` (Ghidra's strings at
`0x57930`..`0x57a04`), i.e. the track-selection globe screen's assets - the introduction variant.

## 2. The track introduction scripts (`*INT.ANN`, `*IN1.ANN`)

These use a different header and record set from the PREV files; the full semantics are in
[track-intro.md](./track-intro.md).  Header (0x10 bytes):

```
+0x00 char[8] the screen name, space padded     (`CHIINT  `, `COLIN1  ` ...) -> <screen>.ST0/.ST1/.ST2
+0x08 u32     face set: 0 = FACE.SPR + plain families, 1 = FFACE.SPR + F-prefixed families (0x41c0a)
+0x0C u32     0 on all twenty entries
```

Records (`TrackIntroScript`):

```
kind 1, 4 bytes:  u16 kind, u16 waitMs
kind 2, 8 bytes:  u16 kind, char[4] tag, u16 trailing   (voice + caption; InitScript patches trailing)
kind 3, 2 bytes:  u16 kind                              (wait for the voice, then leave; always last)
kind 4, 4+N:      u16 kind, u16 faceLength, byte[faceLength]  (embedded 0x41da2 face stream)
kind 5, 6 bytes:  u16 kind, char[4] tag                 (caption only)
```

All twenty entries tile exactly and end on kind 3.  Kind 2 samples are named by replacing the tag's
first character with the language letter `E`/`F`/`G` and adding `.SMP` (`EC01.SMP`); the embedded
streams are linear timelines ending in op 5 (face bytecode in [track-intro.md](./track-intro.md)).
Five tracks (`TOK`, `COL`, `AMA`, `LON`, `NYC`) carry face set 1 in both their INT and IN1 files.
Proof: [TrackIntroScriptTests.cs](../../tools/contenttests/TrackIntroScriptTests.cs) parses all 20
entries, checks the exact tiling, the kind lists, the string-table tags and the embedded streams;
[TrackIntroTests.cs](../../Slipstream%205000/Assets/Scripts/Tests/TrackIntroTests.cs) runs the
Chicago stream through `FaceAnimator` and wraps every caption in all three languages.

## Proof for the PREV records

1. **The records tile the entries.**  The four kinds' sizes add up to `length - 0x10` on all nine
   entries, and every entry ends on the kind-3 record.  A name is therefore known for every byte; no
   "rest of the file" is left.
2. **Every tag is a key of the screen's string table.**  The name in the header is a real entry:
   `StringTableFile.Parse` on `NORPREV.ST0` resolves all 16 of `NORWAY.ANN`'s tags, and the same holds
   for the other eight tracks - **128 of 128 tags resolve, 0 missing** (counted against the screen's
   `.ST0`/`.ST1`/`.ST2` entries outside the suite, and pinned against `.ST0` by
   [AnnotationTests.cs](../../tools/contenttests/AnnotationTests.cs)).
3. **The tags are the shipped ones.**  `NORWAY.ANN` starts with a kind-1 step of 500 followed by a
   kind-2 step tagged `EN03`, and its first kind-6 step carries `14864980` with flags `2` and tag
   `EN09` - pinned in the test, so a layout change cannot pass silently.

## What is not decoded (the PREV records)

* `+0x08` (0) and `+0x0C` (`0x2AF8`) - the second is the same on every entry, so it is a constant of
  the format and not a per-screen value; a "total duration in ms" reading is plausible and unproved.
* the meaning of a kind-1 value (a wait in ms would fit the round numbers, nothing proves it) and of
  the kind-6 value, which *decreases* along the script (`14 864 980`, `13 942 151`, `11 374 268`,
  ... `130 441`) before a kind-1 step and a second descending run - a countdown or a curve parameter,
  not established.
* the `flags`/`trailing` words: constant (`2` and `0`) in every shipped record, so their meaning cannot
  be learned from the data.
* which code walks the script: the globe/preview screen.  The race does not read `.ANN`, which is why
  the layout had to be settled from the bytes plus the string-table link rather than from a watchpoint.

## Baked?

No - and nothing would be baked even if the values were known: a script of string tags is data a scene
plays, not an asset.  `AnnotationFile` gives the player the steps and their tags; the text comes from
the `.ST` tables that are already read by `StringTableFile`.
