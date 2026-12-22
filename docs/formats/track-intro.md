# The track introduction screen (`FUN_000573b7`)

The Championship mode's first screen is not the Choose Track list: the round fixes the track, and
`FUN_000573b7` shows a **news reporter talking about it** over the Choose Track screen's globe.  It
is a variation of [Choose Track](./track-select.md) with the ten rows replaced by a talking head
`FACE.SPR` at (182,25) - a 132x100 portrait with four animated expression layers - a caption in the
box below it and a voice-over sample.

This is the design of record for `TrackIntro`, `TrackIntroScript`, `FaceAnimScript`,
`TrackIntroArt`, `FaceAnimator`, `TrackIntroScreen` and the scene-authored `Track Introduce` canvas
in `11_Menus.unity`.

## 1. Where it sits

```
One Player -> Race Type -> Championship -> vehicle showroom (FUN_000458c8) -> Accept
  -> round = [0x543FE] (1)
  -> track = byte[0x54E0F + round] = 6 (Arizona for round 1)
  -> FUN_000573b7(AX = track, EBX = 0)   <- this screen (the INT script)
  -> FUN_00057a79                        - the 3D track preview (track-preview.md)
  -> FUN_000573b7(AX = track, EBX = 1)   - the commentator's IN1 report
  -> FUN_0004BAEE(1)                    - the garage / loadout
```

The branch is at `0x55C09` in `FUN_000557B6` (see [mainmenu.md](./mainmenu.md)):

| site | what the branch does |
|---|---|
| `0x55C09` | `FUN_000458c8` vehicle showroom with `AX = [0x53FDC]` (0), result -> `[0x543F8]`; split-screen (`[0x543F4] == 1`) runs a second showroom for player 2 -> `[0x543FA]` |
| `0x55C53` | `[0x543FE] = 1`, or `[0x53FD8]` when nonzero - the Championship round |
| `0x55C70` | `[0x54444] = [0x54440]` (10 driver records), `FUN_00058448` builds them with `AX = [0x543F8]`, `BX = [0x543FA]` |
| `0x55C8F` | `AX = [0x543FE]`; `AL = byte[0x54E0F + AX]`; `[0x543FC] = AL` - the round's track |
| `0x55CA1` | `0x20111`; then `AX = [0x543FC]`, `EBX = 0`, `FUN_000573b7` - the track's **introduction** |

The table at `0x54E0F` is the same permutation the Choose Track rows use (`0x54E10`): round 1 -> 6
(Arizona), 2 -> 1 (Chicago), 3 -> 7 (Amazon), 4 -> 8 (London), 5 -> 4 (Norway), 6 -> 9 (Egypt),
7 -> 5 (France), 8 -> 2 (Hawaii), 9 -> 3 (Tokyo), 10 -> 10 (New York).

The same function runs a second variant with `EBX = 1` after the preview (`0x55CD6` loads the `*IN1`
script and the F face set when the script header asks for it); that caller is implemented in
`MenuController.OpenChampionshipReport`, and the results-screen entry point that reuses it after a
race is still owed.

## 2. The script files and the string tables

The track introduction's script is one of the twenty `.ANN` files `nnnINT.ANN` / `nnnIN1.ANN`
(`CHI`, `HAW`, `TOK`, `NOR`, `CAV`, `COL`, `AMA`, `LON`, `EGY`, `NYC`), listed in the image at
`0x5792C`/`0x57930`.  The file-stem mapping is `TrackIntro.ScriptId`:

| track id | name | prefix | INT script | IN1 script |
|---|---|---|---|---|
| 1 | Chicago | `CHI` | `CHIINT.ANN` | `CHIIN1.ANN` |
| 2 | Hawaii | `HAW` | `HAWINT.ANN` | `HAWIN1.ANN` |
| 3 | Tokyo | `TOK` | `TOKINT.ANN` | `TOKIN1.ANN` |
| 4 | Norway | `NOR` | `NORINT.ANN` | `NORIN1.ANN` |
| 5 | France | `CAV` | `CAVINT.ANN` | `CAVIN1.ANN` |
| 6 | Arizona | `COL` | `COLINT.ANN` | `COLIN1.ANN` |
| 7 | Amazon | `AMA` | `AMAINT.ANN` | `AMAIN1.ANN` |
| 8 | London | `LON` | `LONINT.ANN` | `LONIN1.ANN` |
| 9 | Egypt | `EGY` | `EGYINT.ANN` | `EGYIN1.ANN` |
| 10 | New York | `NYC` | `NYCINT.ANN` | `NYCIN1.ANN` |

(`TrackIntro.ScriptId` returns the lowercase archive id, e.g. `colint.ann`, `nycint.ann`.)

The `.ANN` header (0x10 bytes) is:

```
+0x00 char[8] the screen name, space padded       -> <screen>.ST0/.ST1/.ST2 (e.g. COLINT.ST0)
+0x08 u32     face set: 0 = FACE.SPR + MOUTH_/EYES_/LIDS_/BROWS_
              1 = FFACE.SPR + FMOUTH_/FEYES_/FLIDS_/FBROWS_  (0x5752a -> 0x41c0a)
+0x0C u32     0 on all twenty entries
```

The face set is a per-track/per-script property, not the INT/IN1 flag: the five tracks `TOK`, `COL`,
`AMA`, `LON`, `NYC` carry `1` in both their INT and IN1 headers; the other five carry `0` in both.
The full record format and the record-kind semantics are in [ann.md](./ann.md).

`FUN_000285f5` opens the script's own screen name from the header and loads `<screen>.ST<language>`
for the current language.  Every caption tag in a script is a key of its screen's string table
(`CHIINT.ST0` etc.); the three languages share the same tags.

`FUN_0005816e` (`InitScript`) walks the script before playback: for every kind-2 record it builds
the voice-over sample name from the record's 4-character tag by replacing the first character with
the language's letter (`E`/`F`/`G`, the table at `0x49D75` for language index 0/1/2), adding
`.SMP`, loads it and patches the record's trailing word (`+6`) with the handle.  It does not alter
the face streams.

## 3. The screen and its frame loop

The canvas is the Choose Track screen's 320x200 picture (mode 13h, 4:3 on a 320x240 design frame;
the `Screen` rect is 320x200 with local scale (1, 1.2, 1), exactly `Track Select`).  The setup
`0x573b7`:

| step | site | what happens |
|---|---|---|
| store inputs | `0x573d5` | `AX` -> track id `[0x57A23]`, `EBX` -> variant `[0x57A25]` (0 = INT, nonzero = IN1) |
| load common art | `0x573f0` | `0x49A15`, `GLOBE.MAT`, `STARFONT.FNT`, `CH_TRACK.SPR` |
| stamp the title | `0x574a7`..`0x574bf` | the track's name from `0x54E25` (id - 1) into `CH_TRACK.SPR`, centred, pen y = 3, ink `0xFFFF` (`FUN_0005B9A4`) |
| load the script | `0x574e2`..`0x57519` | `*INT.ANN` or `*IN1.ANN` (byte `+5` of the file table patched `'T'` / `'1'`), screen name -> `.ST<language>` via `0x285F5`; script pointer `ANN + 0x10` -> `[0x57920]` |
| voice samples | `0x5753c` | `FUN_0005816e` (InitScript) |
| face tables | `0x57543` | `FUN_00041c0a(header + 0x08)` loads FACE/FFACE and the 15/20/4/6 frame families and sets the record-table pointer `[0x41b04]` to `0x41a80` or `0x41ac2` |
| idle face | `0x57553` | `FUN_00041d6c` spawns the static idle/blink program at `0x57a29` |
| load screen art | `0x5755d`.. | `STARS.SPR`, `GLOBE.SHP`, `FLAG.SHP`; upload `STARS.SPR`'s 248-entry palette (`0x32c9f`); centre the window `0x18b71(0x5b, 0x6d)`; `0x12e5c` |

The frame loop (`0x575e2`..`0x5789c`) runs on the original's real-millisecond delta (`0x12e7b`,
clamped to 1000 ms by `0x12f2c`):

1. `0x575e2` helper `0x55f50` (debug/skip helper, not a rule);
2. `0x12e7b` update the delta;
3. `0x5b781(trackId)` the per-track globe tick;
4. blit `STARS.SPR` at (0, 0) solid;
5. `0x5b4d2(trackId, 0x4000, identity matrix 0x57a11, GLOBE.SHP, FLAG.SHP)` - the same globe draw as
   Choose Track;
6. `CX = 182, DX = 25; CALL 0x41f53` - draw `FACE.SPR` and its four expression layers;
7. blit `CH_TRACK.SPR` at its own header (72, 3);
8. if `[0x57928]` (the caption tag) is nonzero, draw the caption (section 6);
9. `0x2ca9a` present;
10. `0x57711` run the script (section 4);
11. `0x5787b` `CALL 0x41da2` advance the face slots, then test Enter (`0x204f5(0x1c)`) and the left
    mouse button (`0x204f5(0x80)`); either jumps to the cleanup at `0x578a1` and leaves the
    screen.  Escape is not checked.

A script that finishes (kind 3, section 4) leaves through `0x578a1` immediately, before step 11.  The
cleanup frees the face/globe/star/title/script resources and restores the screen state.  There is no
70-frame dissolve on entry or exit.

The port's `TrackIntroScreen.Tick` keeps that order: the face images are bound from the frames the
previous frame's `0x41da2` left, the script advances, `FaceAnimator.Update` runs, and only a still
unfinished screen sees the skip flag; a script that ended leaves before the update and skip.

## 4. The script records and the face bytecode

The `.ANN` record kinds (`TrackIntroScript`):

```
kind 1, 4 bytes:  u16 kind, u16 waitMs
kind 2, 8 bytes:  u16 kind, char[4] tag, u16 trailing   (voice + caption; trailing patched by InitScript)
kind 3, 2 bytes:  u16 kind                              (wait for the voice to finish, then leave)
kind 4, 4+N:      u16 kind, u16 faceLength, byte[faceLength]  (spawn a face-animation slot)
kind 5, 6 bytes:  u16 kind, char[4] tag                 (caption only - no voice)
```

All twenty entries tile exactly, end on kind 3, and no other kind occurs in them (the runtime's
kind 0/6 paths belong to the PREV scripts and end in the fatal string "Track was not found in the
data script." at `0x57850`).  The script loop (`0x57711`) is:

* `kind 1`: store `waitMs` in the timer `[0x5791c]` and end the frame; every frame subtracts the
  frame delta, clamping at 0, and the script continues only once the timer is 0.
* `kind 2`: byte-swap the 4-byte tag into `[0x57928]`, reset the caption pagination (`FUN_0004426a`),
  and if the trailing word is nonzero (InitScript patched a sample in) play it with `0x11184` and
  store the play handle in `[0x5792c]`.
* `kind 3`: if the voice handle is nonzero, call `0x114e4`; a nonzero return (finished) clears the
  handle and leaves the screen; zero rewinds the script pointer to this record, ends the frame and
  tries again.  With no voice handle it leaves at once.
* `kind 4`: if the language index ([0x492e8]) is 0, call `0x41d6c` on the `faceLength` bytes after
  the 4-byte header to spawn a face slot; non-English skips the spawn.
* `kind 5`: byte-swap the tag into `[0x57928]` and reset pagination; no voice.

Example (`CHIINT.ANN`, 3742 bytes): wait 500; kind 2 `EC01`; kind 4 face stream 3674 bytes; wait
7500; kind 5 `EC1a`; wait 7000; kind 5 `EC1b`; wait 6800; kind 5 `EC1c`; wait 9000; kind 3.

### Face animation streams (`FaceAnimator`, `FaceAnimScript`)

A face stream is a sequence of `u16` commands read by `0x41da2`:

| op | size | operands | meaning |
|---|---|---|---|
| 0 | 4 | `u16 waitMs` | wait the given milliseconds |
| 1 | 6 | `u32 target` | jump |
| 2 | 6 | `u32 target` | decrement the slot's loop counter (starts 5); negative stops the slot, else remember the return address and jump |
| 3 | 6 | `u32 target` | spawn another slot at the target on the same stream |
| 4 | 6 | `u16 layer, u16 delta` | `frame = (current + delta) mod 2^16`, then `0x41f27`: store it if below the layer's frame count, else 0 |
| 5 | 2 | - | stop this slot |
| 6 | 6 | `u16 layer, u16 frame` | store `frame` if below the layer's frame count, else 0 (`0x41f27`) |
| 7 | 6 | `u16 low, u16 high` | wait a random time in `[low, high)` |
| 8 | 4 | `u16 elapsedMs` | wait until the slot's elapsed time is **past** the operand (while `operand >= elapsed`, rewind and end the slot's frame) |
| other | - | - | stop this slot |

There are eight 0x20-byte slots at `0x41b0a`: active word `+0`, program/IP `+2`, loop counter `+6`
(starts 5), five return-address slots at `+8`, timer `+0x1c`, elapsed `+0x1e`.  `0x41d6c` takes the
first inactive slot and sets active = 1, loop = 5, timer = 0, elapsed = 0xFFFF (the first
`0x41da2` turns 0xFFFF into 0, later frames add the delta as a 16-bit word).  The per-frame update
(`0x41da2`):

* elapsed as above;
* if the timer is nonzero, subtract the frame delta: exactly 0 -> run commands immediately; signed
  positive -> skip this slot this frame; signed negative -> store `-timer` in the shared overflow
  word `[0x41f0c]`, set the timer 0 and run the commands immediately;
* commands run in a loop in the same frame; op 0 and the random wait subtract the overflow from
  their delay: a result <= 0 replaces the overflow and continues to the next command in the same
  frame, a positive result sets the timer and ends the slot's frame;
* the random wait uses `FUN_0002428d` (three `u16` state words at `0x24254..0x24259`, image seed
  `0x5A4A, 0x0248, 0xB753`, add-with-carry recurrence) and the delay is
  `low + high16(rand * (high - low))`;
* the layer frames are the four word fields at record `+0` of the table selected by `0x41c0a`.

Two streams run at once: the static idle/blink program (`0x57a29`, 80 bytes, at the screen setup)
and the embedded lip-sync stream of kind 4 (English only).  Both write the same four layer frames.

The idle program at `0x57a29` (absolute targets 0x57a49 in the image; `TrackIntro.IdleProgram`
normalises them to the stream offset 0x20) is:

```
A (0x00):  6,1,7   6,2,0   6,3,0   6,0,13   3,0x20   5
B (0x20):  6,2,1   0,50   4,2,1   0,50   4,2,0xFFFF   0,50   4,2,0xFFFF   7,300,5000   1,0x20
```

so the first update opens with mouth 13, eyes 7, lids 0, brows 0, spawns the blink slot, which
sets lids 1, waits 50 ms, steps 2 -> 1 -> 0 in 50 ms steps, then waits a random 300..5000 ms and
loops.

Every one of the twenty shipped kind-4 streams is a straight timeline (no op 1/2/3) ending in op 5;
`CHIINT`'s 3674-byte stream begins `8,0; 6,0,11; 6,1,7; 6,2,0; 6,3,0; 8,120; 6,2,1; 8,160; ...` and
its last elapsed mark is 29800 ms.  `FaceAnimScript` keeps target fields raw and validates the
opcode sizes, exact tiling and layer indices.

## 5. The face overlays

`FUN_00041c0a` loads the face base and the four sprite families; `FUN_00041f53` blits the base at
`0x41fac`/`0x41fae` (CX=182, DX=25) and then walks four 16-byte records:

```
+0x00 u16 current frame        (0x41f27 writes it)
+0x02 u16 frame count
+0x04 u16 x offset from the face origin
+0x06 u16 y offset
+0x08 u32 handle array pointer (one `u16` archive handle per frame)
+0x0C u32 name pointer
```

The table's count word is at `0x41a80` (talk, `0x5752a` -> `0x41c0a(0)`) or `0x41ac2` (F set,
`0x41c0a(nonzero)`); records start at `0x41a82`/`0x41ac4`.

| layer | family (talk / F) | frames | relative x,y | screen place (face at 182,25) |
|---|---|---|---|---|
| 0 | `MOUTH_A..O` / `FMOUTH_A..O` | 15 | (26,45) / (32,51) | (208,70) / (214,76) |
| 1 | `EYES_A..T` / `FEYES_A..T` | 20 | (31,40) / (32,45) | (213,65) / (214,70) |
| 2 | `LIDS_A..D` / `FLIDS_A..D` | 4 | (31,40) / (32,45) | (213,65) / (214,70) |
| 3 | `BROWS_A..F` / `FBROWS_A..F` | 6 | (28,25) / (31,30) | (210,50) / (213,55) |

The base is `FACE.SPR` or `FFACE.SPR` (132x100).  Native frame sizes: mouth 50x44, eyes 39x4, lids
39x4, brows 46x15.  Draw order is the base, then layers 0..3 (mouth, eyes, lids, brows).

All of them resolve through `STARS.SPR`'s 248-entry palette (`0x32c9f`); FACE/FFACE carry a copy
of that palette and it is byte-identical to STARS'.  The caption inks are palette entries `0x84`
(six-bit (12,9,13), eight-bit (48,36,52)) and `0x8D` (six-bit (43,30,15), eight-bit (174,121,60)).

## 6. The caption box

The caption is drawn at `0x5764f`..`0x5770c` when the tag `[0x57928]` is nonzero and the language
gate passes (`language == 0 || [0x54084] == 0 || [0x492e4] == 0`).  `[0x492e4]` is the Sound
panel's **Speech** setting (`SOUND.ST<lang>`, see [configuration.md](./configuration.md)); in the
port `[0x54084]` (digital audio present) is always nonzero.  The original hides the caption for
non-English languages while Speech is On; the **port deliberately always draws the localised
caption** (`TrackIntroScreen.CaptionAllowed` returns true) so German/French players can read the
translated text over the voice-over:

1. select the font `[0x54382]` = **SMALL.FNT** (`0x2a5fd`);
2. `0x2a631(mode = 2, gutter = -1, left = 0xB8 = 184, right = 0x134 = 308)` - centred lines, 125
   pixels inclusive;
3. resolve the tag through the script's `.ST<language>` table (`0x28685`);
4. ink `0x84` (`0x2a62a`), then `0x29ea8(0x7F = 127, 0xC4 = 196)` lays the block in the band;
5. repeat the setup with `left = 0xB9 = 185`, `right = 0x135 = 309`, ink `0x8D`, and the same
   `0x29ea8(127, 196)` - the same text **one pixel right** (a dark edge at `0x84` under a teal
   pass at `0x8D`).

The layout rules are the ones `VehicleView` measured:

* line pitch = `font.Height + 1` = 9 for SMALL.FNT (glyph cell 7x8);
* word wrap keeps a line while `width < right - left` (124), splitting at the last space that fits;
* each line is centred in its 125-pixel box: `left + (right - left + 1 - measure(line)) / 2`;
* the block top is `bandTop + (70 - lines * 9) / 2` when the span is >= 0, else `bandTop` (127..196).

Across all twenty scripts and all three languages the largest wrapped caption is 9 lines
(`NORIN1.ST2`, tag `EN02`); the ten INT introductions peak at 8 (`NORINT` `EN1a`, `CAVINT` `EV01`,
`EGYINT` `EE1b`).  A 9-line block has a negative span and starts at the band top 127, overflowing
the band.  The scene authors **nine** TMP labels for the dark pass and nine for the highlight pass
(`TrackIntro.CaptionMaxLines = 9`); lines beyond the wrapped count are inactive.

Example: `CHIINT.ST0` tag `EC01` wraps to 7 lines of widths 114, 80, 114, 93, 111, 82, 71; its top
is 130, the first line starts at x = 189 in the dark box and 190 in the highlight box.

## 7. Voice-over and language rules

* A kind-2 record's sample id is the tag with its first character replaced by the language letter
  (E/F/G) and `.SMP`, e.g. `EC01.SMP`, `FC01.SMP`, `GC01.SMP`; `CHIINT`'s `EC01.SMP` is 329490 bytes
  (~29.9 s at the 11025 Hz the sample driver uses).
* Kind 5 only changes the caption; the current voice (if any) keeps playing.
* Kind 3 waits until the voice handle reports finished (`0x114e4` nonzero); the port uses
  `AudioSource.isPlaying` as that report.
* The original spawns the embedded lip-sync slot only in English (`0x577c5`, language index 0);
  the port spawns the same language-independent face stream in **every** language
  (`TrackIntro.SpawnsLipSync` returns true) so German/French voice-overs also move the mouth.  The
  idle face always runs.

## 8. What the port implements

* `TrackIntro` - all constants, the round/track/title/script/sample mappings, the two layer tables,
  the idle program and the caption layout helpers.
* `TrackIntroScript` - the INT/IN1 `.ANN` parser (kinds 1..5).
* `FaceAnimScript` - the face-stream parser/validator (ops 0..8).
* `FaceAnimator` - the 0x41d6c/0x41da2 interpreter (eight slots, timer overflow, RNG, frame wrap).
* `TrackIntroArt` - builds STARS, CH_TRACK, FACE/FFACE and the 15/20/4/6 frame families from the
  archive with the STARS palette.
* `TrackIntroScreen` - the scene-authored canvas's component: `SetUp`, `Open`, the script timeline,
  captions, face binding, voice AudioSource, globe (`TrackGlobeView`), and the skip/complete outcome.
  Speech Off gates the kind-2 voice; captions are drawn in every language whether Speech is On or
  Off (a deliberate port deviation from the original's `0x5766e` gate), and the lip-sync stream is
  spawned in every language rather than English only (`SpawnsLipSync`).  The same Speech setting
  stops a playing voice live.
* `MenuController` - the Championship branch from the Race Type row (`championshipRow = 2`) through
  the showroom to `OpenChampionshipIntro` (`ChampionshipRound` default 1), then to the intro; when
  the intro finishes or is skipped it opens the track preview (`Stage.Preview`), then the IN1
  report (`Stage.Intro`, `Report = true`) and finally the garage (`Stage.Loadout`); see
  [track-preview.md](./track-preview.md).
* `11_Menus.unity` - `Track Introduce`: the `Screen` rect (320x200, scale (1,1.2,1)) with
  `Starfield`, `Globe view`, `Face`, `Mouth`, `Eyes`, `Lids`, `Brows`, `Title`/`Title text`, and nine
  `Caption n` / `Caption Glow n` TMP pairs (SMALL.FNT, solid ink, authored inactive, bound by
  `TrackIntroScreen`).  All UI is authored in the scene; only the sprite textures/font atlases are
  built at runtime.

Tests: `TrackIntroScriptTests` (contenttests: all 20 scripts parse and tile, tags resolve, the
Chicago timeline, malformed entries), `TrackIntroTests` (EditMode: mappings, layer table, idle
blink, Chicago lip-sync timeline, every caption in every language, Chicago caption layout, art for
both face sets and the palette), `ChampionshipFlowPlayModeTests` (PlayMode: One Player -> Race Type
-> Championship -> showroom -> Accept -> INTRO track 6 Arizona with COLINT and F set -> caption ->
skip -> track preview COLPREV -> skip -> IN1 report COLIN1 -> skip -> garage).

## 9. Still owed / not decoded

* **The track preview** that follows the introduction (`0x55CB4`/`0x55CB9`, `FUN_00057a79`) is
  implemented in [track-preview.md](./track-preview.md); its flight and kind-6 progress come from
  the captured preview state of the original machine (its remaining omissions are listed there).
* The Championship **series** beyond round 1 (round advance, points, the later rounds' garages and
  races) is implemented (2026-12-19: `ChampionshipSeries`, `ChampionshipStandingsScreen`,
  `MachineHost`/`slip_championship_set`, docs/formats/results.md section 1.4).  Still owed: the
  results-screen entry point for the `*IN1` after-race report.
* The `[0x53FD8]` override of the round is not decoded/implemented (`ChampionshipRound` is a
  property defaulting to 1).
* The original screen's timing is real milliseconds from `0x12e7b`; Unity passes
  `Time.unscaledDeltaTime` clamped to 0..1 s, i.e. the same 0..1000 ms delta `0x12f2c` clamps.
* Unknown bytes in the INT/IN1 header: `+0x0C` is 0 on all twenty entries; `+0x08`'s role as the
  face-set selector is proved by `0x5752a` and the shipped values.
