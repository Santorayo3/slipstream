# The Championship track preview (`FUN_00057a79`)

After the Championship track introduction `FUN_000573b7` (EBX = 0) returns, `FUN_00055CB9` calls
`FUN_00057a79`: the selected track is shown in 3D with one `RACER0.ART` craft and the TV camera while
the track's `*PREV.ANN` script puts captions and voice-over at the bottom of the screen.  When the
preview finishes (or is skipped) `0x55CBE` restarts `INTRO.HMP`, `0x55CCB` selects the craft's music
theme, `0x55CD1`/`0x55CD6` calls `FUN_000573b7` again with **EBX = 1** (the `*IN1.ANN` report from
the same commentator), and `0x55CE0`/`0x55CEA` opens player 1's garage (`FUN_0004BAEE`).

Implemented by:

* [TrackPreview.cs](../../Slipstream%205000/Assets/Scripts/Game/Menus/TrackPreview.cs) - the tables
  (PREV script names by track id, the four INGAME music entries, caption layout constants);
* [TrackPreviewView.cs](../../Slipstream%205000/Assets/Scripts/Game/Menus/TrackPreviewView.cs) - the
  3D pass (track, `RACER0.ART`, TV camera, sky, panel visibility) and the original machine's
  step/pose/progress reader;
* [TrackPreviewScreen.cs](../../Slipstream%205000/Assets/Scripts/Game/Menus/TrackPreviewScreen.cs) -
  the script dispatcher, caption layout, voice, map and skip input;
* the scene-authored `Track Preview` canvas in `11_Menus.unity` (UGUI + TMP, no runtime UI is built);
* [MachineHost.cs](../../Slipstream%205000/Assets/Scripts/Game/Race/MachineHost.cs) `StartPreview` -
  loads the captured preview state and runs the original preview body's first frame.

## 1. Flow and the calls around the preview

| address | call | what happens |
|---|---|---|
| `0x55CB4` | `CALL 0x55E3C` | stop the intro music (`[0x54088]` enabled, handle `[0x54090]`) |
| `0x55CB9` | `CALL 0x57A79` | the preview; EAX = track id `[0x543FC]` survives (`PUSHAD`/`POPAD`) |
| `0x55CBE` | `CALL 0x55DFA` | load and play `INTRO.HMP` (string at `0x54092`) |
| `0x55CCB` | `CALL 0x55EFC` | vehicle theme select (`0x55F24`, `HMI` branch id; `MusicPlayer.SetTheme`) |
| `0x55CD1` | `EBX = 1`; `CALL 0x573B7` | the report/commentary screen, using the same track id |
| `0x55CDB` | `CALL 0x20104` | hide the front end's own mouse pointer |
| `0x55CE0`/`0x55CEA` | `CALL 0x4BAEE` | player 1's garage (`VehicleLoadoutScreen`) |
| `0x55D02` | `CALL 0x20111` | show the pointer again (also after player 2's garage, `0x55B8A`) |

`MenuController` transcribes the stages as `Stage.Intro` -> `Stage.Preview` -> `Stage.Intro`
(`Report = true`) -> `Stage.Loadout`.  `FUN_00020104` is not a wait: it sets `byte[0x1FBB5] = 1` and
calls `FUN_00032D48`, which saves the pixels under the front end's own pointer and sets `[0x2B9CA]`,
and `FUN_00020111` clears both and restores the pixels (`FUN_00032D6B`).  The championship flow
brackets the garages with the pair; the mouse still works there (the garage screens read its
position with `FUN_0002011E`), so the bracket only takes the arrow off the screen.  The port has no
software pointer, so the pair has no port state to change: the operating system's pointer stays
visible through `Stage.Loadout` (`MenuController`) - the garage is mouse-driven and its hover
highlight alone would leave the player without a pointer to aim (2026-12-21).

## 2. `FUN_00057A79` setup (`0x57a79`..`0x57c9e`)

* **Music:** `EAX = 3`, `CALL 0x242C0` picks an index 0..3 into the pointer table at `0x5801A`:
  `INGAME2.HMP`, `INGAME3.HMP`, `INGAME4.HMP`, `INGAME6.HMP` (`0x242C0` increments its argument
  before the random multiply, so `3` means four entries).  The port uses `TrackPreview.Music` and
  `MusicPlayer.Play(TrackPreview.PickMusic())` after stopping the intro music.
* **World:** `CALL 0x49A15` reset, `[0x54418] = 1`, `[0x5441C] = 1`, `CALL 0x594B3(track)`.
* **Preview script:** table `0x580D4[track]` names the `*PREV.ANN` entry.  `FUN_00057a79` loads it,
  stores the header's screen name at `0x5805A` and opens the matching `.ST<lang>` table with
  `0x285F5`; `[0x580C1]` is the script handle, `[0x580C3]` its pointer.
* **Fonts/handles:** `0x2A5FD([0x54382] = SMALL.FNT)` then the screen/text setup calls
  `0x2CA33`, `0x2CA61`, `0x2CC14`, `0x2CA9A`, `0x2CC14`.  `RACER0.ART` is loaded (`[0x5805E]`,
  `0x11FA8`).
* **The craft:** `EAX = 1`, `ESI = 0x5806F`, `CALL 0x58448` builds one driver record; the code then
  sets its slot word `+0x02 = 2` (AI), turbo `+0x42 = -1`, systems `+0x46 = 0`, and calls
  `0x593A6` with model handle `RACER0.ART` to create the entity.  The entity record is the only
  craft on screen.
* **View mode:** `EAX = track`, `EBX = 1`, `CALL 0x43B4A` loads the track's `.CAM` into `0x42E1C`
  and sets `[0x43233] = 1` (the no-HUD flag; the race loop clears it).  Because bit 0 is set, `0x43B4A` calls
  `0x44054(0x3E)`; `0x3E` is F4 and selects **view mode 6 = TV camera** (`0x45197`), which picks a
  `.CAM` station nearest the craft and aims it with `FUN_0002260A` (the same basis
  `RaceCamera.FinishedBasis` implements).
* **Timer:** `[0x54408] = 1`, `[0x5440A] = word [0x5805A]` (the PREV header `+0x0C`), and the frame
  loop decrements it (`0x57d5d..0x57d85`) with `delta = 0x12F03`: underflow adds 1000 and decrements
  `[0x54408]`.  The no-text-HUD flag suppresses the HUD text that would draw this countdown, so in
  the preview it only survives as state; the port keeps the same two words
  (`TrackPreviewScreen.CountdownNumber`/`CountdownMs`).
* **Caption layout:** `0x44511` selects `[0x54384]` = **SHADE.FNT**, `0x2A62A(-1)` (stored palette
  indices, not a solid ink), `0x2A631(EAX=2, EBX=-1, ECX=8, EDX=0x137)` = centred in x 8..311, then
  `0x18BAD` and `0x29EA8(0xAA, 0xC5)` = block band y 170..197.  The font is 6x9 (glyph cell), pitch
  9+1 = 10; the longest wrapped caption over all ten scripts in the three languages is 5 lines
  (`TOKPREV.ST1`, tag `EJ14`), so the scene authors **five** TMP lines.

## 3. Per-frame loop (`0x57c9e`..`0x57f90`)

1. `0x55F50`, `0x44654(1)` draw the world; `0x49E78` reads the General Track map flag
   (`[0x492FE]`); when on, `0x3AF50` draws the minimap with the race tables `0x55680`/`0x556A8`,
   outline ink `0xFC`, finish `0xFF`, opponents `0xFB`, player `0xFF00FE` and the preview craft as
   `SI = [0x543DD]`.
2. Caption: if `[0x580CB]` is non-zero, `0x28685` resolves the tag's string from the PREV `.ST`
   table, `0x4429D` draws it through `0x44511`, and `0x286F2` frees the string; with no tag
   `0x4429D(0)` still runs.  `0x4429D`'s last block is the **console frame**: when `[0x4322F]` is
   not zero it decrements it and paints the screen's border black - rows 0..7 the full width
   (`0x4448B`: `(0,0)-(0x13F,7)`), then columns 0..3 and `0x13C..0x13F` from row 8 to row `0xC0`
   (`0x444B7..0x444D5`).  `[0x4322F]` is set to **2** by `FUN_0004426A`, which every kind-2 and
   kind-5 record calls (the caption reset), so each caption change repaints that border for two
   frames.  The `(0,0xC1)-(0x13F,0xC7)` bottom bar is skipped because the preview runs with the
   no-HUD flag `[0x43233]` bit 0 set, and the 31-row top bar needs the cockpit overlay `[0x492FC]`
   (`FUN_00049E67`, 0 here).
3. `0x2CA9A` present, `0x43EA3`, `0x12B8E`, `0x50446`, `0x26925`, `0x137A2`, `0x4F36C`, `0x34494`,
   `0x34B6A`, `0x26967` update the world/effects/sound state; the timer block then runs.
4. The script dispatcher (`0x57D85`..`0x57F2C`) processes the PREV records; full record semantics
   are in [ann.md](./ann.md).  Kind 0 is the pair wait: `FUN_00035372` returns the pointer to the
   preview craft's current box name (`[0x33D44]` + `word[slot+2]` + `0x1A`, or 0 when the box's
   name flag `word[box+0x18]` is clear), and the record's two dwords at `+2`/`+6` are compared with
   the eight name bytes before it advances 10 bytes.
5. `0x4B4DB`/`0x4B498` update effects and play; `0x204F5` checks scan codes **1 (Escape)**,
   **0x1C (Enter)** and **0x80 (left mouse)**; any of them jumps to the exit at `0x57F79`.
6. Exit (`0x57F79`): stop voice `0x1148C`, `0x4B41F`, `0x5837A`, free script/table, free model,
   `0x59808`, clear `[0x54418]`/`[0x5441C]`, `0x11064` stops the music; `PUSHAD`/`POPAD` restores
   EAX so the caller still has the track id.

## 4. The Unity implementation

### 3D pass (`TrackPreviewView`)

* The track is built through `TrackMeshHydrator.ShowTrack` from the track's own `.TRD`/`.TRC`/`.MAT`/
  `.PAL`; the craft is `RACER0.ART` with `CARS.MAT` and the track palette, at
  `RaceSession.CraftScale` (1/1024).
* The TV camera sits at the station the preview machine's own TV camera (`FUN_00044654` -> `0x45196`)
  chose and left in `[0x430F4]` (`TrackPreviewView.TryMachineStation`; cell test, line-of-sight test
  and the `0x430EC`/`0x430F0`/`0x45340` hysteresis are the machine's) and aims with
  `RaceCamera.FinishedBasis(craft - station)`, the same `FUN_0002260A` basis; `CameraFile.Nearest` is
  the fallback before the machine writes a station.  Focal 256 pixels (`0x18108`) becomes the vertical
  field of view.
* The sky is the track's `SkyRamp` through `Slipstream/PaletteSky`.  The track and craft use the
  race scene's lighting: two directional lights (`Sun`, white 1.25; `Fill`, (0.7, 0.8, 1) 0.35)
  and the same sky/equator/ground trilight ambient, restored when the preview hides.  The track's
  materials carry `_UsePanelData`, so the pass publishes an all-visible `_SlipPanelData` table (no
  `RaceSession`/`RaceAtmosphere` runs in the front end).
* On the five flat-water tracks `TrackPreviewView` mounts the same `WaterReflection` as the race
  (`CAN`, `AMAZON`, `LONDON`, `NORWAY`, `HAWAII`), handing it the preview camera; the mirror pass
  reads the configuration's `Reflections` setting live, so the preview's river reflects exactly
  as the race track does.
* The craft's shadow is the race's own `CraftShadow` (docs/race-screen.md section 18): the model's
  bank-2 silhouette (`RACER0S`), rotated with the craft and projected onto the road panel under it
  (`TrackModel.TryFindShadowPlane`, parsed from the track's `.TRC`, with the horizontal
  `PlaneDrop` fallback).  It is placed every frame after the craft pose is read from the machine.
* The `RenderTexture` is at `TrackPreviewView.RenderScale` (4) pixels per original
  pixel: 800 px high, its width following the display's aspect ratio in `Wide` and fixed to 4:3
  when Detail/Aspect Ratio is `4:3` (`TrackPreviewView.RenderTargetSize`, the same policy as
  `RaceResolutionRenderer`).  `TrackPreviewScreen` lays its 320x200 frame the same way: `Wide`
  fills the canvas width (Hor+, caption block centred in the extra width, map anchored top-left
  as in the race HUD, console frame spanning the displayed width), while `4:3` keeps the centred
  original 320x200 frame; changing the Aspect Ratio setting updates both live.

### Flight: the original preview machine (`MachineHost.StartPreview`)

The flight is not reimplemented: the original preview body runs it, exactly like the race runs the
original race loop.  A **preview fixture** is captured at the first instruction of `FUN_00057a79`
(entry `0x57A79`, before the setup loads the track) from the Championship front-end walk; see
section 6 for the capture command.  `MachineHost.StartPreview` opens it with `OpenState`, runs
`FUN_00057a79`'s setup and first frame on a background thread (the intro starts it so the several
seconds of setup overlap the reporter), and parks the machine at the first preview frame.
`MenuController`'s intro stage calls `StartPreview(trackId)` for the round's track.

At that entry `EAX` is the track id the body stores into `[0x5806b]` and uses to load the track's
`.PAL`, `.TRD`/`.TRC` and `*PREV.ANN`; the fixture was recorded on track 6, so `StartPreview` copies
the fixture to a temporary file and patches the saved `EAX` (`g_regs[0]` at container offset 56) to
the selected track id before `OpenState`, and writes `[0x543fc]` before the first step because the
setup's sound bank (`FUN_0004b298`) and the map (`0x57cc4`) read that word.  One capture therefore
serves all ten tracks.

`TrackPreviewScreen` keeps the script's captions, voice and countdown held while the machine is
still booting (`PreviewBooting` for this track), so the speech and text box start with the original
preview's first frame rather than during the seconds `FUN_00057a79` spends loading the track.

`TrackPreviewView` steps the machine with the frame time (1 guest ms per real ms, the same pacing
as `RaceSession.StepOriginal`, at most 8 steps per rendered frame) and reads:

* **pose:** the entity pool pointer at `[0x26628]`; entity 1 (handle `0xAE`) has the position at
  `+0x14/+0x18/+0x1C` (16.16, world units = `/65536`) and the attitude matrix at `+0x48` (nine
  words: right, up, forward).  `Quaternion.LookRotation(forward, up)` is the same mapping as
  `RaceSession.HeadingOf`, so the smooth curves and bank come from the AI controller (`0x5135e`),
  the vehicle update (`0x51b0a`) and the track-cell lookahead unchanged.
* **kind-6 progress (`FUN_0003BD0D`):** the follower at `[0x33DE8] + word[entity+0x0E]`, its
  current slot pointer `dword[follower+0xD0]`, the slot's cell offset `word[slot+0x1E]` into the
  `.TRD` load at `[0x33D40]`; `0x21F87` distance (the same formula as `RaceAudio.Distance`)
  from the craft to the cell origin `+0x0C/+0x10/+0x14` plus the cell's cumulative distance
  `+0x24` (filled by `FUN_0003BAF8` at track load).
* **kind-0 pair (`FUN_00035372`):** the same follower and slot, the slot's box offset
  `word[slot+0x02]` into the `.TRC` load at `[0x33D44]`, the box's name flag `word[box+0x18]` and
  its eight name bytes at `box+0x1A` (`TrackPreviewView.TryReadBoxName`).  `TrackPreviewScreen.RunScript`
  case 0 compares the two dwords with the record's `Value`/`Value2` and advances when they match.

**What is left:** the script's captions, voice and countdown are still driven by
`TrackPreviewScreen` rather than by the machine's own dispatcher (the machine's copy runs too and
stalls on its voice waits, since the SB16 model never finishes a voice; the UGUI timings are the
port's).  Everything else `0x57a79` does is now reproduced:

* **the effect sounds** (`0x4B4DB`/`0x4B498`): `RaceAudio` reads the sound module's tables from the
  preview machine (`RaceAudio.Preview`, driven by `TrackPreviewView.FrameAdvanced`), so the engine
  loops (asked for at `0x57C6A`, `LOW.SMP` pitched by `[slot+8]`) and the one-shot voices play as
  they do in a race;
* **the console frame**: `TrackPreviewScreen.TickConsoleFrame` paints the border for the two frames
  the caption reset arms (`_consoleFrames`, set in `SetCaption`), over the 3D view and the map and
  under the caption lines;
* **the exit checks** (`0x57F4B`): `TrackPreviewScreen.Tick(deltaTime, exitScan)` takes the scan code
  the player pressed (1 Escape, 0x1C Enter, 0x80 the posted mouse button) and taps it into the
  machine's key table (`OriginalMachine.TapKey`) before the frame steps, so the guest's own preview
  loop takes its `0x57F4B` test and leaves at `0x57F79` as well.

### Caption and voice

* `TrackPreviewScreen` reads `LOCALISATION` tables for the script's screen name, wraps the current
  tag with the SHADE.FNT metrics (`TrackPreview.WrapCaption`), lays the block out with
  `VehicleView.BlockTop` in band 170..197 and `LineLeft` in x 8..311, and places the five scene TMP
  labels with `ScreenText.Place`.
* Each caption label carries `TmpFontHydrator` with `fontId = shade.fnt`, `solidInk = false` and a
  per-track `paletteId` (`can.pal` for track 6 etc), so SHADE's own indices resolve through the
  selected track's DAC (the `FontPaletteTable` row for `shade.fnt` is the `TrackPalette` fallback).
* Kind 2 starts the tag's sample through `TrackIntro.VoiceSampleId`; kind 2 and 3 wait while the
  `AudioSource` is playing; empty strings clear the caption.

### Minimap

When the General Track map flag is on (default on), `TrackPreviewScreen` draws the same `.TRD` cell
outline, finish square and 5x5 craft marker as `RaceMinimap` using its public projection and
drawing primitives into a transparent 320x200 `RawImage` (`Preview Map`), with the track palette
inks.  The flag is polled every frame like `0x49E78`.

### Input and transitions

The pressed key is passed to `TrackPreviewScreen.Tick(deltaTime, exitScan)` as the original scan code
(`MenuController.PreviewExitScan`: Escape 0x01, confirm 0x1C); the screen finishes with
`Result.Skipped` and `MenuController` opens the `*IN1.ANN` report on the same track, then the garage.
A natural finish follows the PREV kind-3 record and waits for its voice before leaving.

## 5. Proof and tests

* [AnnotationTests.cs](../../tools/contenttests/AnnotationTests.cs): all ten PREV scripts parse with
  kinds 0..6 and tile exactly, all tags resolve in the screen's `.ST0`, `COLORADO.ANN`'s kind-5 and
  kind-6 pairs and `NORWAY.ANN`'s values are pinned.
* [TrackPreviewTests.cs](../../Slipstream%205000/Assets/Scripts/Tests/TrackPreviewTests.cs): script
  table, music table, SHADE.FNT 6x9 metrics, all ten scripts' captions in all three languages wrap
  within five lines (the widest is `TOKPREV.ST1` `EJ14`), and the `0x44511`/`0x2A631`/`0x29EA8`
  layout numbers.
* [ChampionshipFlowPlayModeTests.cs](../../Slipstream%205000/Assets/Scripts/Tests/PlayMode/ChampionshipFlowPlayModeTests.cs):
  the authored `11_Menus` flow Intro -> Preview (script `COLPREV`, track 6, map on, caption `EZ03`)
  -> Report (`COLIN1`, F face set) -> garage, with each screen hiding the previous one; and
  `PreviewMachineDrivesTheCraftFromTheCapturedPreviewState`, which opens the preview fixture,
  reads the pose/progress through `TrackPreviewView` and checks the original machine moves the
  craft and banks it (skipped when no `preview.slips32` is installed).

## 6. Result / state not yet closed

* **Preview fixture capture (implemented in the game 2026-12-20):** the preview fixture is
  captured at the first instruction of `FUN_00057a79` (`entry 0x57A79`, before the setup loads
  the track) with the corrected Championship click script (`OriginalRaceScript`:
  One Player -> Championship row 2 -> vehicle -> Accept -> Arizona -> Start) and the
  credits/menu press script.  `MachineHost.StartPreview` calls
  `FixtureBuilder.EnsurePreviewFixture` on its boot thread when `preview.slips32` is missing;
  the native `slip_machine_open_capture` writes the fixture atomically to
  `Application.persistentDataPath` (or `SLIP_PREVIEW_FIXTURE` when set).  The external command
  remains available for diagnostics: `build32\slipstrm32.exe re\import\slipstrm.img --polls
  0x2400000 --state-entry 57a79:<path>` with `SLIP_RES=..\res\game` and the same script.
  The saved `EAX` (track id) is still patched per requested track by `StartPreview`.
* **Effect audio and the pointer bracket (implemented 2026-12-26):** `0x4B4DB`/`0x4B498` are
  played from the preview machine's own tables (`RaceAudio.Preview`), and `0x20104`/`0x20111` are
  the front end's software-pointer hide/show - `MenuController` brackets the garage
  (`Stage.Loadout`) with the operating system's pointer.  The preview camera uses the station the
  preview machine's own TV camera (`FUN_00044654` -> `0x45196`) left in `[0x430F4]`, including its
  cell test, line-of-sight test and `0x430EC`/`0x430F0`/`0x45340` hysteresis
  (`TrackPreviewView.TryMachineStation`), and falls back to `CameraFile.Nearest` only before the
  machine has written a station.
* The `[0x54408]`/`[0x5440A]` timer is kept as state; the no-HUD flag means no visible countdown
  is drawn, matching the original's `0x453B8` early return.
* The `0x4429D(0)` console pass is reproduced as the border it paints (two frames after each
  caption change, `TickConsoleFrame`); the caption text itself is the scene's TMP lines over the
  Preview View RawImage.
