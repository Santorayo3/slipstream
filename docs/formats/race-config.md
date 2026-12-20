# The race configuration: the words a race is started from

**Status: measured at the race setup (2026-12-10, docs/unity-plan.md §0c Phase 1).**  This document
is the table `Slipstream.Sim.RaceConfig` mirrors.  A row exists here only when a *measurement* puts
it here - the diff of two fixtures captured at the same body entry from two walks that differ in
exactly one menu choice - and each row names the site that **writes** the word and the site that
**reads** it.  A changed byte without a reading site is not a row.

Why this table exists: the original's front end does not build a race, it *publishes a few words*,
and the race setup reads them and derives everything else - which track to open, how many driver
records, which `RACER<n>.ART` each one gets, the grid slots.  So the port can boot into a fixed
machine state, write these words, and let the original build the chosen race.

## Where the setup begins (measured)

There is no single "race setup function".  The words are read by the **mode branch of the front-end
screen loop `FUN_000557B6`**, which then builds the driver records and enters the race:

```
FUN_000557B6 (front-end screen loop, entered once; PUSHAD at 0x557B6)
  test [0x54004] ... dispatch on the selected item          0x557E5
  0x559D8 / 0x55ADF / 0x55C09   switch on [0x543F0] (0x11 / 0x12 / 0x13)
    Single Race (0x12), 0x55B4E:
      [0x54444] = [0x54440]                                0x55B4E-0x55B58   record count
      AX = [0x543F8], BX = [0x543FA], ESI = 0x54444
      CALL FUN_00058448                                    0x55B68           builds the driver records
      ... screens / countdown (0x5BC8C)                    0x55B99-0x55BB9
      AX = [0x543FC]
      CALL FUN_0005A7F8                                    0x55BC4           -> sets [0x543D9]=0
        CALL FUN_000586F2                                  0x5A805           the race (setup + loop)
    Practice (0x11), 0x55A16:
      AX = [0x543F8] ... [0x54444] = 1 (2 with two players) 0x55A85-0x55A9A
      CALL FUN_00058448                                    0x55AAA
      AX = [0x543FC]; [0x543D9] = 0
      CALL FUN_000586F2                                    0x55AD0           directly
```

Evidence, in the project's order:

* **the entry ring at the first instant `slip_is_race()` is true** (poll 37 223 520): the recent
  entries are `000586f2 ...` and the ring under them holds `0005a7f8 00055bc4 000557b6` - the chain
  above;
* **the guest stack at the first entry of `0x586f2`** (fixture `esp=0x0007a644`): `[esp] = 0x55BC9`,
  the instruction after `CALL 0x5A7F8`, so the caller is the Single Race branch of `FUN_000557B6`;
* **the captured entry**: `--state-entry 586f2:<file>` reports `poll 34718480`, i.e. the setup body
  is first entered 2.5 M polls before the race is detectable (`slip_is_race()` also needs the
  spawned craft, which the loader writes);
* the decompiled bodies in `build32/decomped/` (`5a7f8.c` = `FUN_0005a7f8`) and the listing
  (`re/disasm/slipstrm.asm`, sections at the addresses above).

**Consequence for a fixture.**  The fixture the port boots from is captured at the **first entry of
`FUN_000586F2`** (`--state-entry 586f2:...`): one file for every race.  But the record builder
(`FUN_00058448`) has already run at that point, so the words it consumed are *derived* into the
driver records, not read again.  `RaceConfig` therefore cannot change the player's car by writing
`[0x543F8]` after this fixture; it has to write `[0x543FC]`/`[0x54444]` (read after the fixture) and,
for the car, either capture at `FUN_00058448`'s entry or call the builder after writing the words.
Measured, not assumed: see "What the fixture carries" below.

## The table

Each value in the "measured" column is read out of a fixture captured at `586f2` (Single Race,
Arizona, player record 0 unless stated).

| address | width | meaning | measured | written by | read by |
|---|---|---|---|---|---|
| `0x543F0` | dword | mode: `0x11` Practice, `0x12` Single Race, `0x13` Championship | `0x12` (single), `0x11` (practice) | menu item dispatch `0x4CE7F` / `0x4CED0`; also `0x5584C`, `0x5598B` | mode branch `0x559D8`/`0x55ADF`/`0x55C09`; post-race `0x5A82F` (`CMP [0x543F0],0x13`) |
| `0x54440` | dword | **field size** the mode needs: `0xA` = ten driver records, `0x2` = two players | `0xA` in both single-player modes | `0x4CE5E` (2), `0x4CE6D`/`0x4CED6` (10) | copied into `[0x54444]` at `0x558A2`, `0x55B53`, `0x55C75`; HUD `0x4417B`/`0x441BD` |
| `0x54444` | word | driver-record **count** (the array at `0x54446` is walked with it) | `0x000A` (single), `0x0001` (practice) | **the front end**: `0x55B58` (= `[0x54440]`), `0x55A9A` (1, or 2 with two players), `0x55C7A` | `FUN_00058448` at `0x584AC` (the builder's loop count); `FUN_000557B6`'s own record walk `0x559A4` |
| `0x543F8` | word | driver/vehicle `1..10` (record 0's first word becomes the `.ART` index) | `7` in all three fixtures | `0x5588E` (attract), `0x55A30` (practice), `0x55AF9` (single), `0x55C23` (championship), from `[0x53FDC]` or `FUN_000458C8`'s return | `0x55B5B` -> `FUN_00058448` (builds record 0; **before** the fixture); `0x5A841` -> `0x5842C`; `0x5A17B`; console `0x43CF8` |
| `0x5B358` | word | chosen track **row** `1..10` - menu state, **not read by the race** | `1` (row 1), `2` (row 2) | confirm gate `0x5B1BB` (the row under the pointer, gated by `[0x54008]`) | only the track list itself (`0x5B284`, `0x5B313`); the setup reads `[0x543FC]` instead |
| `0x543FC` | word | track **id** `1..10` | `6` (row 1), `1` (row 2) | from the row: `byte[0x54E0F+row]` at `0x55B3D`/`0x55C94`; menu write at `0x55874` | **`FUN_0004B298` at `0x4B2C3`** (the track loader, called by `FUN_000586F2` and `FUN_00057A79`); per-track physics `0x51950`, `0x51C1C`, `0x51C55` (`FUN_00051B0A`); passed as `AX` at `0x55BBE` |
| `0x592D6` | word | the setup's **own copy** of the track id - `FUN_000586F2`'s `AX` argument, saved at its entry | `6` (the Arizona fixture's) | `0x586F8` (`MOV [0x592D6],AX`; the caller loads `AX = [0x543FC]` at `0x55BBE`, Single Race, and `0x55AD0`, Practice); the plugin writes it too (2026-12-14) | the globe loader `0x587BE`, the per-track tables `0x58940`/`0x58A9C`, the spawn's start slot `0x591DF` |
| `0x54008` | dword | the track list's **confirm gate** (`FUN_00049A23` returns it, or `[0x493E6]` when zero) | `0` normally; `2` when the harness pokes it | nothing in the program - a shared scratch word (the boot path also validates it as `AllowedTrack`) | confirm gate `0x5A862` -> `0x5A867` (`CMP EAX,0xA`) |

`0x54444` was previously listed as "written by the loader": **that is wrong** and the measurement
replaces it.  It is written by the front end's mode branch, and the *builder* reads it to know how
many drivers to create.  Likewise `0x54440` is not "the player count": it is the mode's field size
(ten drivers, or two records for two players).

## The measured pairs

Two walks, identical except for one choice, both captured at the first entry of `0x586f2`
(`--state-entry 586f2:<file>`), then the two fixtures' RAM compared below the first 512 KiB.  Every
difference at a config address is in the table above; the rest of a pair's diff is the screen's own
state (the list cursors, the background buffer), which is why a word is only a row when the listing
shows a reader for it.

**Track row 1 vs 2** (one click row lower, `SLIP_POKE=1b00000:0x54008:4:2` opening the gate; the
"Start Race" move then has to be `dy=127` instead of `143`, because the pointer starts 16 px lower):

| fixture | polls | `[0x5B358]` | `[0x543FC]` | `[0x543F8]` | `[0x543F0]` | `[0x54444]` |
|---|---|---|---|---|---|---|
| `cfg-single-row1` | 34 718 480 | 1 | 6 | 7 | 0x12 | 0x0A |
| `cfg-single-row2` | 34 718 480 | 2 | 1 | 7 | 0x12 | 0x0A |

`byte[0x54E0F + 2] = 1`, so the row picks the id and nothing else at a config address moves.

**Mode Single Race vs Practice** (the race-type row is `(60,38)` instead of `(60,55)`, and the
vehicle click then has to be `dy=57` because the pointer starts 17 px higher):

| fixture | polls | `[0x543F0]` | `[0x54444]` | `[0x543F8]` | `[0x543FC]` |
|---|---|---|---|---|---|
| `cfg-single-row1` | 34 718 480 | 0x12 | 0x000A | 7 | 6 |
| `cfg-practice` | 30 555 752 | 0x11 | 0x0001 | 7 | 6 |

The practice race has **one** driver record (the player, no opponents) and reaches the setup body
4.2 M polls earlier; that is the free ride `docs/formats/constants.md` §9a describes, and it is now
measured at the word that carries it.

**Vehicle 1 vs 5: not measured end to end, and why.**  `[0x543F8]` is the word (measured `7` in all
three fixtures; write and read sites in the table).  What is missing is a *front-end route* to
another value:

* the car screen's hit-test table is **built at run time** (like the track list), so the click
  geometry cannot be read out of the image; the static candidate at `0x4E3A6` (ten rows, and the row
  the script hits is row 10) has not been proved to be that screen;
* `Driver=` / `driver=` in `CONFIG.INI` (the boot path's `0x10739` store into `[0x53FDC]`, which
  `0x55ADF` prefers when non-zero) was tried in a copy of the game folder and **did not change**
  `[0x53FDC]` (measured: still 0, vehicle still 7), so that route is not usable as it stands.

What a future session needs: capture the screen's rect table at run time (a `--dump-mem` of the
table address while the car screen is up) or find the key path that moves the selection, then repeat
the pair diff.  Until then `RaceConfig` must not carry a vehicle choice - the row is not measured.

## How a row gets here (the recipe, as run)

1. capture the setup entry for each variant from the *same* walk, varying one choice:
   `build32\slipstrm32.exe re\import\slipstrm.img --polls 0x3000000 --state-entry 586f2:Temp\cfg-<variant>.bin`
   with `SLIP_PRESS`/`SLIP_MOUSE` from `machinecheck --print-script --mode single` (or `practice`);
2. decode both fixtures' RAM below `0x80000` and diff the bytes - every difference is a candidate;
3. keep only the words for which the listing shows a **reader** that runs *after* the capture point
   (the table's last column), and record the writer too;
4. a pair whose diff is a single word at a config address is the strong case; a word that only the
   menu reads (`0x5B358`) is menu state, not configuration.

The fixtures are derived content (never committed): `build32\cfg-*.slips32` came from this
measurement, `build32\race.slips32` is the one the port boots from, and
`build32\resumed-singlerace.simrec` is the stream the gate compared.

## What the fixture carries (measured by the §0c gate)

The fixture at the first entry of `FUN_000586F2` resumes into a race **byte-identically**: 404 frame
records (37 223 520 -> 71 291 472 polls) match the walked run field by field
(`simdiff -from 34718480`: `identical - 404 step(s), 22 field(s)`).  Three things it did *not* carry
until this measurement, all now fixed in the container: the DOS **file handles by number** (they
were saved compacted, so the first seek after a replay read the wrong handle), the **selector half
of the interrupt vectors**, and the **real-mode segment -> selector alias cache**.  Script inputs
whose poll is already past are dropped on a replay (`input_skip_before`), because the fixture's
machine had already delivered them.

## Phase 2: writing the words (implemented 2026-12-10)

The plugin exposes the table as one struct (`tools/recomp32/plugin32.h`):

```c
slip_race_config cfg = { 0, 0, 2, 0 };        /* row 2, id derived, mode/vehicle = keep */
slip_machine_open_state(exe, res, "build32/race.slips32", err, sizeof err);
slip_race_config_set(&cfg, err, sizeof err);  /* the guest starts on the first slip_run_* */
slip_run_to_race(20000);
```

* `track_row` writes `[0x5B358]`, `track_id` writes `[0x543FC]`; with the id left 0 it is read from
  the guest's own `byte[0x54E0F + row]`, and a row/id pair that disagrees with that byte is refused;
* since 2026-12-14 the id also moves with the words the setup *already holds*: `track_id` writes
  `[0x592D6]` and, when the fixture is entered at `0x586F2`, the guest's `AX` (register `eax`'s low
  word in the fixture), because the setup saves its argument there in its first instructions and
  every later read uses that copy - see "The id lives in two places" below;
* `mode` and `vehicle` are **checked**, not written: they must equal the fixture's (`0x12`, `7`) or
  the call fails with the reason (`FUN_00058448` has already built the records and the countdown is
  already set), so a caller learns at once that the car cannot change from this fixture - except
  in two cases: the two-player race, whose records are rebuilt instead of checked ("Two players"
  below), and the **Practice** fixture (mode `0x11`, one driver record), where the showroom's craft
  is the only vehicle-dependent word `FUN_00058448` consumed (`FUN_0005854F`'s AX, written to record
  0's `+0x00` and `[0x543F8]`, the console's index at `0x43CF8`; the plugin's
  `apply_practice_vehicle`, written through `RaceConfig.Practice(trackId, vehicle)`);
* measured with the plugin: race at 37 223 520 polls in 2.0 s (walked path 7.2 s),
  `parity: identical` over 200 frames for two sessions in one process, and `row 2` on the same
  fixture loads **track 1** with ten driver records and no script.

The Unity side is `Slipstream.Sim.RaceConfig` (the typed mirror: `Fixture(mode)`,
`Track(mode, id)`, `Row(mode, row)` and, for the Practice branch, `Practice(trackId, vehicle)` with
the showroom's craft) and `Slipstream.Game.MachineHost.StartFromFixture`, which
`RaceSession` prefers over the walk when a fixture exists.  The fixture is looked for at
`SLIP_RACE_FIXTURE` or `<persistentDataPath>/race-0x<mode>.slips32` - one file per mode, because the
mode is consumed before the fixture's entry and a mismatch is refused, not guessed.  Verified in
play mode (20_Race): track 6 and track 1 in Single Race, and Practice from its own fixture, each
with `Source = Original` and no click script.

**Capture by the game (implemented 2026-12-20).**  A missing fixture is produced on demand from
the user's `SLIPSTRM.EXE`: `FixtureBuilder` opens a machine with `slip_machine_open_capture(entry)`
(the plugin arms `oracle_arm_state_entry` and runs with diagnostics on), schedules
`OriginalRaceScript.Enqueue` and calls `slip_run_until_capture`.  The capture is written to a
temporary file and moved to the expected path when the entry is reached:
* Practice and Single Race use their own measured click scripts and `entry = 0x586F2`;
* Championship uses the measured `es_champr` route - the Single Race click script plus
  `SLIP_POKE`-style writes at poll `0x1800000` forcing `[0x543F0] = 0x13`, `[0x543EF] = 0x13`
  and round `[0x543FE] = 1` - captured at `0x586F2`; this is the generator for
  `race-0x13.slips32` that the measured front-end walk could not provide (it stalls at
  `FUN_0004B41F`), and the resulting fixture carries the Championship mode word and round;
* `preview.slips32` uses the corrected Championship click script at `entry = 0x57A79`
  (docs/formats/track-preview.md).

`MachineHost.Boot` runs the capture on its background boot thread when `StartFromFixture` is
called with a missing path; if the machine cannot run (no executable/plugin) the existing
front-end-walk fallback remains.

## The id lives in two places (measured 2026-12-14)

The first port of the track choice wrote `[0x543FC]` only, and that is **half** a track switch.  A
fixture is resumed at the first instruction of `FUN_000586F2`, whose `AX` is the id
(`0x586F8 MOV [0x592D6],AX`), and the setup then reads `[0x592D6]` everywhere it needs the track -
the globe loader, the per-track tables and the start grid - while only `FUN_0004B298` (the
`.TRD`/`.TRC`/`.MAT`/`.PAL` loader at `0x4B2C3`) reads `[0x543FC]`.  Measured on a Single Race
asked for Amazon (id 7) with `[0x543FC]` written and `AX` left at the fixture's 6:

| word | asked 7, AX left alone | after the fix |
|---|---|---|
| `[0x543FC]` | 7 | 7 |
| `[0x592D6]` | **6** | 7 |
| record 0's slot (`+0x28`) | **`0x1EB2`, CAN's last slot** | `0x1F9A`, Amazon's |

and on Egypt (id 9) the half-switched machine did not merely misplace the cars: it stopped at poll
40 484 410 with `call to 0x0003ff2c, which is not inside any translated function`.  `0x3FF2C` is
command 4 of the dispatcher `FUN_0003F2C8` (a command byte in `BL` through the tables at `0x3F080`
and `0x3F10C`); Arizona and Amazon never issue it, Egypt does, and the analysis had left it as data.
It and four more table entries are in `tools/ghidra/extra32.txt` now.  After both fixes, Egypt
reaches the race at poll 36 189 888, `[0x543FC]` = `[0x592D6]` = 9, record 0's slot is `0x2704`
(EGYPT's last slot), and over 400 frames 9 of the 10 craft travel (the player's stays put because
nobody presses a key - `machinecheck` drives no input unless asked).

Track ids 1-10 in Single Race were all booted in `machinecheck` after the fix, 200 frames each, with
ten driver records and the fixture's own track id replaced by the asked one (`0x38C8`, `0x2A2E`,
`0x2178`, `0x69C`, `0xC30`, `0x1EB2`, `0x1F9A`, `0x51B0`, `0x2704`, `0x3D86` - each track's own last
slot); a full-length race per track is still owed, as are the vehicle and the loadout (both consumed
before the fixture's entry).

## Testing a track from the scene (measured 2026-12-14)

`20_Race` boots whichever track its `RaceSession` names, so a track can be tried without walking the
front end: set **Track Id** (`1..10`) in the inspector and press Play.  Both halves follow it - the
machine's words (`[0x543FC]`/`[0x592D6]`, "The id lives in two places" above) and the scene's track
object (a plain placeholder, or one `RaceSession` creates at runtime), which
`TrackMeshHydrator.ShowTrack` points at that track's own `.TRD`/`.TRC`/`.MAT`/`.PAL` and always builds on
the runtime path.  The **Track panel picker** window's **Show in scene** button builds the chosen track
in the open scene without Play Mode, marked not to save, for inspection.

What the switch must not do is *move the course*.  `TrackMeshBuilder`'s corners are the game's own
coordinates - a slot origin is where the simulation puts the craft standing on it - so the object that
carries the mesh sits at the scene origin.  A track object copied from another scene can carry an
authored offset of its own; measured on track 10 with the object left at
`(89.34, 0.87, 128.57)` - the NEWYORK mesh's own centre, which doubled every coordinate - the course was
drawn 89 units away from the crafts, which reads as "the race is running on another track" although the
machine was right (`[0x543FC]` = `[0x592D6]` = 10, and all ten crafts were 0.3-2.3 units from a NEWYORK
mesh corner).  `TrackMeshHydrator` therefore clears the object's local position, rotation and scale
whenever it shows a track (`docs/asset-pipeline.md` section 6).

## Open questions (what a later session owes)

* **The vehicle/driver choice** - open for Single Race, measured for Practice.  The Unity showroom
  is the car screen and returns the craft in `SelectedVehicle`; on the Practice fixture the record
  builder's only vehicle-dependent word is `FUN_0005854F`'s AX, so `slip_race_config_set` writes it
  into record 0's `+0x00` and `[0x543F8]` (measured with `tools/machinecheck --plugin build64plugin
  --no-reference --no-image --fixture build32/cfg-practice.slips32 --mode practice --vehicle 3
  --track 6`: `record 0: vehicle 3 -> racer2.art`, one record, no fault).  Single Race still
  checks the vehicle: `FUN_00058448` shuffles the ten entrants at `0x586C9` and assigns the AI
  records the remaining vehicles from that same permutation, so a different player craft rebuilds
  the whole field rather than one word.
* **Opponents and their order.**  `FUN_00058448` shuffles the ten entrants (`0x58467-0x584A7`: ten
  entries at `0x586C9` swapped by `FUN_000242C0`) and then builds the records, so the field is
  *derived* by the builder, not published as a word.  Whether the shuffle's seed (the PRNG at
  `[0x24254]`, part of the simulation-state record) is configurable is unmeasured.
* **The player's tuned record — answered 2026-12-17.**  The garage (`FUN_00055FEA` from the race
  loop's pause menu) runs *after* `FUN_00058448` and edits the built player record in place:
  cash `+0x04`, pod weapons `+0x32`/`+0x36`, rounds `+0x3A`/`+0x3E`, turbo `+0x42`, systems mask
  `+0x46` (docs/formats/garage.md).  `FUN_000586F2` does not reset those fields, so writing them
  into record 0 (the record whose `+0x02` is 0) after the fixture is applied and before the guest
  starts is exactly the state the original garage leaves.  The plugin's `slip_race_config` now
  carries that loadout (`has_loadout` + `slip_loadout`), and `slip_loadout_set` writes it on a
  parked machine for the front-end-walk fallback (measured in a fixture run: the fields survive
  the setup and the first frames, and the player's entity sees them).
* **Difficulty / number of laps.**  `[0x5440E]` (laps) is read by the HUD (`0x4478F`, `0x51C8E`) and by
  the finish test in `FUN_0005A4EC` (`0x5A66D`).  The image initialises it to **6** and nothing in the
  front end writes another value: the listing's only writes are the attract-mode loop forcing `1`
  (`0x55826`) and restoring the saved word afterwards (`0x558E5`).  So every Single Race and
  Championship race is **six laps**, with no lap-count choice.
  The finish rule (`FUN_0005A4EC`, `0x5A5C6`..`0x5A676`): on a `last -> first` slot transition the
  record's lap counter `+0x20` is incremented (`0x5A62F`), and when the value **before** the increment
  is `>= [0x5440E]` the finished byte `+0x0D` is set (`0x5A676`) and the rank `+0x24` becomes the
  number of records already finished.  The first transition only moves the counter 0 -> 1 (the grid
  sits in the track's last slot), so the flag falls on the crossing that completes lap 6.  The HUD's
  "LAP n" is that counter as it stands (0 hides the line), so the sixth lap reads "LAP 6" and the
  counter reads 7 while the race's own 5 000 ms run-out (`[0x5440C]`) elapses.
  Practice (`[0x543F0] = 0x11`) skips the finish test entirely (`0x5A662`), so it has no lap limit.
  The race itself ends 5 000 ms after the last human record is finished: `FUN_0005A4EC` arms
  `[0x5440C] = 0x1388` (`0x5A78A`) when no unfinished human record remains, the loop counts it down
  (`0x5909C`), and `FUN_0005A461` then writes estimated totals for the records still racing and flags
  them finished too (see `docs/formats/results.md`).
  What the player sees and hears when the flag falls (the run-out's feedback):
  * `FUN_000441E2` (`0x5A69A`, human records only) sets the view index `[0x42DAE]`/`[0x42DB0]` to **2**
    and clears the view-name timers: the finished-position camera `FUN_00044CCC` - the track `.CAM`
    station nearest to the craft, aimed at it - with the yellow `"Finished Position %d"` line
    (`0x44D9E`, the rank from `FUN_00051F85`) centred at `y0 + 5` (`docs/race-screen.md` Â§3);
  * the lap crossing also runs the lap-complete block, so the player's just-completed lap time is
    latched for 4 000 ms (`FUN_0004422D`, `[0x42E08]`/`[0x42E0C]`) and shown under the lap clock, and
    the announcer asks for the rank line (`FUN_000530B8(dword[0x5A7A4 + 4*rank])`, ids 65..74);
  * an **AI** record's finish plays that driver's line instead (`0x5A6B4`, ids 75..84), and the comment
    box prints `"FINISHED"` in place of the rank for any finished speaker (`0x58C42`).
* **Championship state - implemented 2026-12-19.**  The series' carried state is in
  `Assets/Scripts/Sim/ChampionshipSeries.cs`: the round (`[0x543FE]`), the ten records'
  vehicle `+0x00`, slot `+0x02`, cash `+0x04`, points `+0x08`, standing `+0x0A`, grid
  `+0x24`/`+0x26`, AI class `+0x4A` and the save format's per-record damage/weapon/turbo/system
  words (`+0x2A`/`+0x2E`/`+0x32`/`+0x3A`/`+0x36`/`+0x3E`/`+0x42`/`+0x46`), plus the series length
  from `0x543E4` (`{6,8,10}`, default difficulty 1 = 8 rounds) and the round track from
  `byte[0x54E0F+round]` (`{6,1,7,8,4,9,5,2,3,10}`).  The plugin's
  `slip_championship_set(records, count=10, round, roster_known)` writes `[0x543F0]=0x13`,
  `[0x543FE]`, `[0x54440]=10`, `[0x54444]=10` and those record words; it is called from
  `MachineHost.Boot` **before** `slip_race_config_set`, which then sees mode `0x13` and applies
  the round's track and the garage loadout.
  For rounds after 1 (`roster_known=1`) all ten records are written verbatim, including every
  record's damage/weapon/turbo/system words from `slip_champ_record` (the save's compact record).
  The original race load then sends message `+0x201` to every car (`FUN_000586F2` at `0x58908`);
  `FUN_0005047C`'s handler zeroes the record's race counters at `0x50585`/`0x5058C`, so engine and
  control damage are reset to 0 at race start just as in the original, while the weapon ids/rounds,
  turbo and systems words survive the race setup (measured 2026-12-20).  For round 1
  (`roster_known=0`) the field is rebuilt by `FUN_00058448`'s own rule from the guest's shuffled
  vehicle table at `0x586C9` (the fixture's own FUN_00058448 shuffle order): record 0 is the
  showroom's craft (FUN_0005854F), and the AI records take the remaining table entries in order
  (0x58528 skips AX and BX), numbered 9..1 by the builder's count with the AI class table at
  `0x586DB` and the weapons from the vehicle tables of `FUN_00058641`.  The shuffle's PRNG
  sequence is the one the fixture was captured with, so a non-default showroom craft uses the
  same permutation with the chosen craft skipped instead of the old swap.
  `RaceSession` boots Championship from `race-0x13.slips32`; when that file is missing the
  game first captures it with the measured `es_champr` route (mode `[0x543F0] = 0x13`, handler
  byte `[0x543EF] = 0x13`, round `[0x543FE] = 1`, Single Race clicks; see "Capture by the game"
  above), and only when the machine cannot run falls back to the Single Race fixture
  `race-0x12.slips32` with the mode word overwritten.  The measured front-end walk cannot
  reach Championship (it waits at the countdown's sound check `FUN_0004B41F`).  The points
  step, grid reversal and screens are documented in `docs/formats/results.md` §1.4.
* **Two players - implemented 2026-12-18, see "Two players" below.**

## Two players (implemented 2026-12-18)

The split-screen race is the **single-race fixture patched into it** - no second fixture is
captured or shipped.  `slip_race_config` carries `two_player`, `second_vehicle`,
`has_second_loadout` + `second_loadout` and `field` (2 = Head to Head OP21, 10 = Single Race OP22,
0 = 10); `RaceConfig.SplitScreen(mode, trackId, vehicle, secondVehicle, loadout, secondLoadout,
field)` is the Unity side and `MenuController.OnSplitScreenStartRace` publishes it after player 2's
Start Race.

`slip_race_config_set` with `two_player` rebuilds, before the guest starts, what `FUN_00058448`
builds when `[0x543F4]` is 1 (`0x584DE..0x58640`):

| word / record | written |
|---|---|
| `[0x543F4]`, `[0x54402]` | 1, 1 |
| `[0x543F8]`, `[0x543FA]` | player 1's vehicle, player 2's vehicle |
| `[0x54440]`, `[0x54444]` | `field`: 2 or 10 driver records |
| record 0 (`FUN_0005854F`) | `+0x00` vehicle 1, `+0x02` = 0, `+0x04` = 0xBB8 (the two-player cash, `0x585FB`), `+0x08` = 0, `+0x0A`/`+0x24`/`+0x26` = field, `+0x4A` = 3, damage 0, weapon block -1/-1/0/0/0/0 (`0x585C2`, `0x585D1`) |
| record 1 (`FUN_00058580`) | `+0x00` vehicle 2, `+0x02` = 1, the same defaults, field index `field - 1` |
| records 2..9 (field 10) | `+0x0A`/`+0x24`/`+0x26` = `field - r` (8..1), `+0x4A` = the AI class table at `0x586DB` indexed by that number (`0,0,0,1,1,1,2,2,3,3`), the eight vehicles that are neither player's, and their weapons from the per-vehicle tables `0x58675`/`0x5869D` (`0x58641`) |

then the two loadouts into record 0 and record 1 (`+0x04`, `+0x32`/`+0x36`, `+0x3A`/`+0x3E`,
`+0x42`, `+0x46`, docs/formats/garage.md).  Refused: a fixture whose mode is not 0x12, a fixture
with fewer records than `field`, a second vehicle that is not 1..10 or equals the first (player 2's
showroom refuses player 1's craft), a `field` other than 2 or 10.

Player 2's controls are the **second binding record** (`0x492CA`): `slip_set_controls2` sends the
same seven bits as scan codes `0x32` M throttle, `0x2D` X fire, `0x2C` Z select, `0x10` Q /
`0x1E` A and `0x18` O / `0x19` P.  `FUN_00059869` reads them only when `[0x543DF]` is set, which
the setup does for record 1 (`0x588D9`).

Measured (`tools/machinecheck --plugin build64plugin --fixture build32/race.slips32 --two-player
--track 6 --vehicle 8 --second-vehicle 3 --frames 400 --drive 2`): race loaded at 37 223 520
polls, ten records with `+0x02` 0, 1, 2×8, vehicles 8 / 3 and the eight remaining 1,4,5,6,9,10,2,7,
and **only record 1's entity moves** (4.1 M units, heading 1.00 along its travel) while player 1's
stays put; `--drive 1` moves record 0 only; `--field 2` gives two records (vehicles 4 / 9) and the
same holds with one player driving.  What the original itself does with `[0x543F4]` = 1 is in
`docs/race-screen.md`: the viewports (`FUN_00044812`, §4), the two console compositor branches
(`FUN_0004429D`, §5), the `[0x522B8]` = 1 branch of the gauges (`FUN_000521E4`, §7) and the
two-player loop skipping the map, rear view and comments (`0x58B32`, §13-§16).

The port's split screen: `20_Race.unity` carries a second camera (`Player 2 Camera`, `RaceCamera`
player 2) and a second HUD canvas (`HUD 2`, `RaceHud`/`RaceSight` player 2), both authored
inactive; `RaceSession` switches them on when the race is two-player, and `RaceCamera` /
`RaceHud` place themselves from the viewport rows above.  `RaceAtmosphere` keeps one atlas of
view masks for the two views' scenery objects (the union - objects are scene-wide) and fills the
per-panel shader data before each camera renders.

## The attract race (decoded; implemented 2026-12-20)

The front end's idle timeout (docs/formats/mainmenu.md, "The attract loop") runs a race nobody
asked for: `FUN_000557B6`'s prologue (0x5581A..0x558CB) writes these words and calls
`FUN_00058448` and `FUN_0005A7F8` directly - no showroom, track list, garage, countdown screen or
results screen.  The words and the sites that write them in the original:

| address | value | site | meaning |
|---|---|---|---|
| `0x543F0` | `0x12` | `0x5584C` | Single Race |
| `0x543F4` | `0` | `0x55856` | one player |
| `0x543FC` | random 1..10 | `0x55860..0x55874` | the track id (and `0x592D6`/AX, as any track) |
| `0x543F8` | random 1..10 | `0x5587A..0x5588E` | the vehicle (record 0's `+0x00`) |
| `0x543FA` | `0` | `0x55894` | no second player |
| `0x54440`, `0x54444` | `10` | `0x5589D..0x558A7` | the ten-record field |
| `0x5440E` | `1` | `0x55826` | **one lap** (`[0x55919]` saves the old limit, restored on exit) |
| `0x54410` | `1` | `0x5582F` | `0x43EA3`: the 15 s TV Camera / External Camera view cycle |
| `0x54414` | `1` | `0x55839` | quit keys ignored, pause exits the loop; the AI skips a control tweak |
| `0x50254` | `1` | `0x55843` | player 1's craft on the game's own AI |

The two random picks are `FUN_000242C0(9)` + 1 (1..10), repeated while the result equals the word
it replaces; `FUN_000242C0` divides the 16-bit draw of `FUN_0002428D` by 10 (`(draw * 10) >> 16`).

The records: `FUN_00058448` shuffles the ten-vehicle table at `0x586C9` and builds ten records
with the picked vehicle in record 0 and the other nine in the AI records.  From the Single Race
fixture (`race-0x12.slips32`) the port's native `slip_race_config.attract` (set by
`RaceConfig.AttractRace(trackId, vehicle)`) writes the words above and rebuilds the field from
the guest's shuffled table at `0x586C9` (the fixture's own FUN_00058448 shuffle order) exactly as
`FUN_00058448` does for that craft: record 0 is the picked vehicle, the remaining nine entries
are the AI records in order, and each AI record's weapon block is rebuilt from the vehicle
tables at `0x58675`/`0x5869D` (`FUN_00058641`) - the same rule `slip_championship_set`'s round-1
path uses.  The attract prologue's own RNG state is the separate open item above
(`Attract RNG`); the table at `0x586C9` is the shuffle the fixture carries.  Refused: a fixture
whose mode is not 0x12 or has fewer than ten records.

The loop (`FUN_000557B6` 0x558D9): `FUN_0005A7F8` returns the race loop's answer (`[0x592D4]`,
0 = normal end, 1 = quit); 0 jumps back to 0x55843 (a new random pair and another race), 1 restores
`[0x5440E]`, clears `[0x50254]`/`[0x54410]`/`[0x54414]` and returns to the menu.

In Unity, `RaceConfig.Attract` marks the pending race, `RaceSession` repeats it on a 0 return (via
`GameBootstrap.Attract.NextRace()`) and returns to the menu on a 1 (or on the pause key, which the
original maps to the quit path at 0x58D69).

## The fixture this table is written into

`state32.c`'s container (registers, x87, guest RAM, every device model, the virtual clock) captured
at the first entry of `FUN_000586F2`.  Recorded by the original's own code from the user's own
`SLIPSTRM.EXE`, stored with the rest of the derived content (never committed, never shipped), and
re-recorded whenever the script that produces it or the container's contents change - the DOS block
grew on 2026-12-10 (file handles by number, interrupt-vector selectors, the real-mode alias cache),
and a fixture from before that change is rejected by the block-length check.
