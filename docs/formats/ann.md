# `.ANN`: a screen's caption script

The `.ANN` files are not track geometry.  Each one names a **screen** and then holds the script that
screen plays: waits, string tags and a terminator.  The eight bytes at the front are the screen's name
(`NORPREV `, `CHIPREV `, `CHIINT  ` ...), and that name is a `.ST0`/`.ST1`/`.ST2` entry - so a tag in
the script resolves to the screen's own **localized text**, which is the check that makes this a
script and not a table of numbers.

There are **two record layouts** under the same extension:

* the ten `*PREV.ANN` preview scripts (`FUN_00057a79`, the Championship track preview) - decoded
  from the runtime dispatcher and implemented;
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

The PREV dispatcher is the block at `0x57d85`..`0x57f2c` inside `FUN_00057a79` (disassembly
`re/disasm/slipstrm.asm`); the screen itself and its caption rules are in
[track-preview.md](./track-preview.md).

## 1. The PREV records

The ten entries are **156 .. 272 bytes**: one per track id 1..10, table `0x580d4`.  The game id 6
uses the gameplay name `CAN`; its annotation is **`COLORADO.ANN`**.

```
+0x00 char[8] the screen's name, space padded   -> a .ST0/.ST1/.ST2 entry (`NORPREV `)
+0x08 u32     0 on all ten entries - not decoded
+0x0C u32     initial timer in milliseconds, varies per track (2000..18000); FUN_00057a79
              stores it at 0x5805A, then at 0x5440A with [0x54408] = 1 (0x57c36..0x57c44)
+0x10        the script: seven record kinds (0..6) that tile the entry exactly and end on kind 3
```

```
kind 0, 10 bytes: u16 kind, i32 value, i32 value2   wait until FUN_00035372 returns this pair (not
                                                     used by the shipped scripts)
kind 1,  4 bytes: u16 kind, u16 milliseconds         wait (0x57eaa sets [0x580bf], moves on)
kind 2,  8 bytes: u16 kind, char[4] tag, u16 handle  caption + voice sample (0x57e48).  The handle is
                                                     patched by InitScript 0x5816e; the tag's first
                                                     letter is replaced by E/F/G and ".SMP" appended
kind 3,  2 bytes: u16 kind                            wait for the voice, then leave (0x57dfc; last)
kind 4,  4+N:     u16 kind, u16 N, N bytes            skip N bytes (0x57e21; unused in the shipped data)
kind 5,  6 bytes: u16 kind, char[4] tag               caption only (0x57e2c; COLORADO.ANN only)
kind 6,  6 bytes: u16 kind, i32 progress              wait while FUN_0003BD0D > progress (0x57eb9)
```

The earlier reading of this format was mistaken in two places: it treated a kind-6 record as a
single 14-byte record (a 6-byte wait followed by a normal 8-byte kind-2 caption), and it missed the
`COLORADO.ANN` entry (it looked for `CAN.ANN`).  With the runtime sizes every entry tiles exactly
and no other kind appears:

| track id | entry | screen | bytes | +0x0C | records | tags |
|---|---|---|---|---|---|---|
| 1 | `CHICAGO.ANN` | `CHIPREV` | 156 | 2000 | k1=4, k2=10, k3=1, k6=7 | 10 |
| 2 | `HAWAII.ANN` | `HAWPREV` | 172 | 4000 | k1=3, k2=11, k3=1, k6=9 | 11 |
| 3 | `TOKYO.ANN` | `TOKPREV` | 222 | 9000 | k1=6, k2=15, k3=1, k6=10 | 15 |
| 4 | `NORWAY.ANN` | `NORPREV` | 246 | 11000 | k1=7, k2=16, k3=1, k6=12 | 16 |
| 5 | `CAVE.ANN` | `CAVPREV` | 216 | 10000 | k1=5, k2=14, k3=1, k6=11 | 14 |
| 6 | `COLORADO.ANN` | `COLPREV` | 198 | 6800 | k1=13, k2=13, k3=1, k5=2, k6=2 | 15 |
| 7 | `AMAZON.ANN` | `AMAPREV` | 272 | 8000 | k1=9, k2=19, k3=1, k6=11 | 19 |
| 8 | `LONDON.ANN` | `LONPREV` | 208 | 7000 | k1=6, k2=14, k3=1, k6=9 | 14 |
| 9 | `EGYPT.ANN` | `EGYPREV` | 268 | 4500 | k1=7, k2=18, k3=1, k6=13 | 18 |
| 10 | `NEWYORK.ANN` | `NYCPREV` | 172 | 18000 | k1=6, k2=11, k3=1, k6=7 | 11 |

The archive also holds the twenty **INT/IN1** entries (`CHIINT.ANN` .. `NYCIN1.ANN`), plus
`COLORADO.ANN` (counted among the ten PREV entries) - 30 referenced `.ANN` files in all.  The
archive's remaining two entries, `DEMOEND.ANN` and `GARAGE.ANN` (32 `.ANN` files in total), use
the PREV record layout but reference tags (`DLE1..4`, `DLG1..5`) found in no `.ST` table or
sample name and are not referenced by the image; they are shipped but unused.  The next section
covers the introduction pair.

## 2. What the preview dispatcher does with the PREV records

`FUN_00057a79` runs the script loop at `0x57d85` once per frame after the view/render pass:

* **Wait kind 1** sets `[0x580bf]` to the word at +2, advances the script pointer and ends the frame
  (`0x57eaa`).  A non-zero `[0x580bf]` subtracts the frame delta next frame, clamps at 0 and skips the
  dispatcher until it expires (`0x57d93..0x57db3`).
* **Kind 2** waits while the voice handle `[0x580d4]` is still playing (the `0x114e4` check); once it
  stops (or there was none), it stores the tag at `[0x580cb]`, resets the text pagination
  (`0x4426a`) and starts the record's sample when its handle word at +6 is non-zero, advancing by 8
  bytes and continuing in the same frame (`0x57e48..0x57ea5`).
* **Kind 3** waits for the voice and then leaves the preview (`0x57dfc..0x57e1c`).
* **Kind 5** stores the tag and advances 6 bytes, continuing in the same frame (`0x57e2c..0x57e43`).
* **Kind 6** calls `FUN_0003BD0D` on driver record `[0x543dd]` and compares the returned distance
  with the dword at +2: while it is greater it stays on the record; otherwise it advances 6 bytes and
  ends the frame (`0x57eb9..0x57f08`).  `FUN_0003BD0D` adds the entity's distance from its current
  track cell origin (`FUN_00038c74`, `FUN_00036e57`, `FUN_000271b0`, `FUN_00021f87`) to the cell's
  remaining-distance word at +0x24 - so the thresholds are **remaining distance in 16.16 world
  units**, decreasing along the lap.
* **Kind 4** adds `4 + word(+2)` to the pointer and continues (`0x57e21..0x57e2a`).
* **Kind 0** compares the pair from `FUN_00035372` with the two dwords at +2/+6 and advances 10 bytes
  only on an exact match (`0x57f0a..0x57f2c`); no shipped preview entry uses it.  The pair is the
  eight bytes of the preview craft's current box **name**: `FUN_00035372` resolves the craft's
  follower (`FUN_00038c74`) and its current slot (`FUN_00036e57`), takes the slot's box offset
  `word[slot+0x02]` into the `.TRC` load at `[0x33D44]`, and answers the box name's pointer
  (`box + 0x1A`) when the box's name flag `word[box+0x18]` is set, or 0 when it is not.
* No other kind: the loop leaves the preview (`0x57f79`).

The `0x5816e` initialisation pass walks the PREV script once and patches every kind-2 record's handle
word, exactly as the INT/IN1 `0x5771e` pass does.  Voice sample ids are the tag with its first letter
replaced by `E`/`F`/`G` for English/French/German plus `.SMP` (`TrackIntro.VoiceSampleId`), and the
text comes from the screen's `.ST0`/`.ST1`/`.ST2` entries.  Several shipped strings are legitimately
empty (e.g. `AMAZON` `EA18`, `NEWYORK` `EY08`); the caption is then cleared.

## 3. The track introduction scripts (`*INT.ANN`, `*IN1.ANN`)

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

1. **The records tile the entries.**  The runtime sizes add up to `length - 0x10` on all ten
   entries, and every entry ends on the kind-3 record.  A name is therefore known for every byte; no
   "rest of the file" is left.
2. **Every tag is a key of the screen's string table.**  `AnnotationTests` reads all ten archives,
   checks the screen name in the header is a real `.ST0` entry and resolves every tag in it; all
   ten scripts' tags resolve (the optional-file list now carries all ten PREV names including
   `COLORADO.ANN`).
3. **The values are meaningful and pinned.**  `NORWAY.ANN` starts with a 500 ms kind-1 step and the
   kind-2 tag `EN03`; its first kind-6 wait is `14864980` and is followed by the kind-2 caption
   `EN09`.  `COLORADO.ANN` (6, `COLPREV`) carries the two kind-5 captions `E13a`/`E14a`, the kind-6
   pair `12307511` / `6874747`, and every track's `+0x0C` timer varies (2000..18000).

## 4. What is implemented and what is still owed

* Implemented: `AnnotationFile` (kinds 0..6, all ten entries), the dispatcher's waits/captions/voice
  checks in [TrackPreviewScreen.cs](../../Slipstream%205000/Assets/Scripts/Game/Menus/TrackPreviewScreen.cs),
  the caption font/layout ([track-preview.md](./track-preview.md)), and content tests in
  [AnnotationTests.cs](../../tools/contenttests/AnnotationTests.cs) and
  [TrackPreviewTests.cs](../../Slipstream%205000/Assets/Scripts/Tests/TrackPreviewTests.cs).
  The preview craft's motion/speed and the `FUN_0003BD0D` progress are the original machine's
  (the preview fixture at `FUN_00057a79`'s entry: [track-preview.md](./track-preview.md) section 4).
* Still owed: the script's captions and voice timing are the port's own rather than the machine's
  dispatcher's.  Kind 0's `FUN_00035372` pair condition and the preview's `0x4b4db`/`0x4b498`
  effect audio are implemented (2026-12-26): the box name comes from
  `TrackPreviewView.TryReadBoxName` and the sounds play through `RaceAudio` with the preview
  machine as its source ([track-preview.md](./track-preview.md) section 4).  The camera station is
  the one preview machine's own TV camera (`FUN_00044654` -> `0x45196`) chose and left in
  `[0x430F4]`, so the `0x430ec`/`0x430f0`/`0x45340` hysteresis is the machine's own.
* Not implemented, because the retail image never references them: `DEMOEND.ANN`, `GARAGE.ANN`
  and `DEMOEND.SPR` are leftovers of the separate **Slipstream 5000 Demo** build (the shipped
  `res/game/READ.ME` still mentions it: *"The Slipstream 5000 Demo must be installed onto a hard
  drive in order for it to work"*).  `DEMOEND.SPR` is a full-screen 320x200 promo card (features
  list, 248-entry palette) - a demo's end-of-demo screen.  The two scripts use the PREV layout
  with the demo's own tags `DLE1..4` (demo end) and `DLG1..5` (demo garage); those tags resolve in
  no `.ST` table (there is no `DEMOEND.ST*`, and `GARAGE.ST*` carries none of `DLG1..5`) and the
  matching voice samples (`ELE1.SMP` / `ELG1.SMP`, ...) are absent from the archive.  Nothing in
  the retail image can load them: the image holds no `DEMOEND` string at all and only the 20
  shipping `.ANN` names (`0x57958` and `0x58100`), every resource load is by literal name, and the
  retail attract/rolling-demo paths (`FUN_000557B6` and the race loop, `[0x54004]`) end back in
  the menu, not on an end card.  The retail garage (`0x4BA7A` -> `FUN_000285F5`) opens
  `GARAGE.ST<lang>` and loads no script.
