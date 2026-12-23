# The Unity reimplementation â€” the plan

Status: **decisions taken 2026-12-07** â€” one-player v1, corner/bottom cockpit anchoring, native
resolution by default with a 320Ã—200 option, and the simpler ID-registry content path.  Step 0 is
next.  This document starts where [PLAN.md](../PLAN.md) ends: steps 1-7 are done, the oracle
exists, and the question is no longer *whether* the state can be made identical but *how* the
Unity game is built around it.

**Status (2026-12-20):** sections 0b-0d below record the decisions taken since; section 0d is the
verified list of remaining gaps, and the dated progress paragraphs in Steps 4 and 5 are kept as
history.

It is a working plan in the same style as PLAN.md: one step per session (or more), each with a
goal, an exit criterion, an artifact and a risk note.  Read the step you are on at the start of a
session and update it at the end.

---

## 0. Scope and the two tiers, restated

The rewrite is a **new implementation of the rules**, not the translated C compiled into a player.
`build32\slipstrm32.exe` remains the reference oracle; it is never shipped.

**Tier A â€” must be byte-identical for the same inputs and the same clock tape**

* craft and opponent state per step: 16.16 position/velocity, heading and angular rate,
  engine/throttle, control surfaces, damage, contacts, the slot, the entity record, the driver
  record, lap/sector/finish/rank/phase/countdown;
* every table lookup, physics constant, AI parameter, and **every random draw**;
* the **time base**: the original is time-based, not frame-based (`FUN_00012E7B` computes a
  per-frame delta from a 70 Hz PIT tick and `FUN_00012F2C` derives `[0x12D70]`), so the delta
  sequence is Tier A.

**Tier B â€” free to diverge**

Rendering (resolution, aspect, HDR, shaders, effects), UI (uGUI/TMP, layout, fonts), audio
(synthesis, mixing, 3D), input *mapping*, and the presentation of the framebuffer.

The boundary is an interface: the simulation may assume a rendered frame at most once per visual
frame, audio as events, UI as events.  It may not assume the reverse.  The simulation advances on
its own clock; a rendered frame may observe 0, 1 or N new simulation states, and the renderer
never runs a step.

### v1 scope (agreed 2026-12-07)

* one player only: **Practice, Single Race, Championship**, all ten tracks;
* the garage (Weapons/Turbo/Systems), driver profile, saved game, best drivers, configuration;
* the attract race and the results/standings screens;
* the original assets are **user-supplied** (see step 2).

**Still out of scope** (an accepted deviation with a reason, not a silent gap): the serial/modem/
network two-player link modes.  The Replay button was implemented on 2026-12-18
(`RaceResults`/`RaceSession.StartReplay`, docs/formats/results.md section 1.2) and MIDI music is
rendered through the HMI sequencer and a General MIDI SoundFont (Tier B audio, docs/formats/hmp.md),
so the link modes are the only v1 exclusion that remains.  The full list of remaining gaps is in
section 0d.  (The two-player split-screen race was in this list until 2026-12-18 and is
implemented now: docs/formats/race-config.md "Two players", docs/race-screen.md §8.1.)

---

## 0b. Gameplay executes the original's code (decision, 2026-12-09)

The rule in §0a - transcribe each rule into C# and check it against the oracle - is replaced for
**gameplay** by a stronger one: the race runs the original program's own translated code, in process,
on the machine the translation was verified against.  Physics, the AI, weapons, laps, ranks and the
standings are then the original's instructions, so Tier A holds *by construction* rather than by a
transcription being faithful, and the proof is a byte comparison instead of a reading.

**The host.**  `tools/recomp32/plugin32.c` (built by `tools/recomp32/build-plugin.ps1` into
`Assets/Plugins/x86_64/slipstream_native.dll`) runs `re\recomp32` on the machine in
`tools/recomp32`.  Two properties make it a game rather than a batch job:

* the guest **parks itself at its own frame boundary** - the rising edge of the VGA retrace bit it
  waits on (`FUN_0002CB82`) - so the caller advances exactly one original frame per call, and the
  state it reads is a consistent frame.  Parking adds no time to the machine: the virtual clock
  advances in `host_poll`, which a parked guest never reaches;
* the caller asks for a **millisecond the original's clock must reach** (`slip_run_until_ms`), so
  the simulation keeps the original's speed and a render frame sees 0, 1 or N frames - D1, exactly.

The player's keys are delivered the way IRQ1 delivers them (the guest's own INT 15h hook, then the
BIOS buffer), at the frame boundary the machine is parked on.  The front end is walked by the
measured click script (`OriginalRaceScript`, the numbers in tools/README.md) until the race's own
phase word says a race has started.

**The proof.**  `tools/machinecheck` (dotnet, links the Unity project's own
`Slipstream.Sim.OriginalMachine`) builds the image from the user's `SLIPSTRM.EXE` and compares it
byte for byte with `re/import/slipstrm.img`, then boots the plugin to a race and compares **every
frame's version-2 simulation-state record** with a harness run of the same script that snapshots at
the same retrace edge (`SLIP_SIM_FRAME=1`).  400 frames of a Single Race and 60 of a Practice race
are identical in the clock, the axes, the PRNG and all ten driver and twenty entity records.

**What changes in this plan.**

* **the translation is part of the game** - `build32\slipstrm32.exe` is no longer only the oracle.
  What stays absolute is that **no original byte ships**: the image is built at run time from the
  user's own executable by `le32.c` (a C port of `le-image.ps1`, verified byte-identical), and the
  plugin itself is this repository's own compiled code;
* `Slipstream.Sim`'s C# race keeps two jobs: it *is* the contract (the record layout, snapshots,
  `RaceState`) and it is the fallback for a machine that cannot start (no plugin, no user copy).
  It is no longer the road to parity;
* presentation stays the port's work (Tier B): the ships, the camera, the HUD, the sky.  What is
  *drawn* is still only what the code and data say - the opponents' ships are `RACER<type-1>.ART`,
  their heading is the entity's own attitude matrix at `+0x48` (its forward row, `+0x5A`, measured
  against movement; its up row is the bank);
* the front end, once Step 5 exists, drives the same machine through the original's own hit tests;
  until then a measured script stands in, and that is written down here rather than hidden.

**Known gaps of the bridge** (updated 2026-12-20; the full list is in section 0d): the machine
needs the game's *installed folder* (`SLIPSTRM.EXE` + `SLIP*.RES`), not an ISO; the race and
preview fixtures (`race-0x11/0x12/0x13.slips32` and `preview.slips32` in
`Application.persistentDataPath`) are captured on first need by the Unity game itself from the
user's `SLIPSTRM.EXE` (`FixtureBuilder`, native `slip_machine_open_capture`), so a clean install
is self-contained.  Sound and music, the projectiles, effects and pickups, and the fast fixture
boot are implemented (sections 7.4-7.6 and 15 of docs/race-screen.md, and section 0c below).

## 0c. Starting a race without walking the front end (decision, 2026-12-10)

The bridge of §0b boots the user's `SLIPSTRM.EXE` at its entry and *drives the original's own front
end* with a measured click script until the race loader has built the race: 37 223 520 polls, about
ten seconds, and every race start pays it.  That is wrong for a game.  It is also the wrong thing to
build on, because it makes a race *a recorded route through menus*: the route is a script of poll
numbers and click coordinates, it is slow, and a menu whose timing shifts breaks it.

**A race is not a recorded permutation - it is a few words of configuration plus the loader.**
The front end does not build the race; it publishes a small set of globals, and the race setup reads
them and derives everything else (which track to open, how many driver records, which `RACER<n>.ART`
each one gets, the grid slots).  So the port boots into a *fixed* machine state and writes the
configuration the chosen race needs, and the original builds the race from it - the same code path,
the same bytes, for any track, vehicle, mode and field, with nothing enumerated in advance.

### How it works

1. **One fixture, independent of the race.**  `tools/recomp32/state32.c` already defines a complete
   machine fixture (registers, x87, all 64 MiB of guest RAM RLE-packed, every device model, the
   virtual clock) and `state_apply()` already loads one into a live machine - the oracle's replay uses
   it.  The fixture the port boots from is captured **at the entry of the race setup**, so it is the
   same file for every race; the differences between races are words written after it is applied.
2. **`RaceConfig` is a measured surface, not an invented one.**  The words the setup reads are found
   the project's way: vary *one* menu choice through the front end (track row 1 vs 2, vehicle 1 vs 5,
   mode `0x12` vs `0x11`), capture at the setup entry both times, diff guest memory.  The differing
   bytes are the config; each one is written down with the site that reads it
   (`docs/formats/race-config.md`).  What the loader *derives* stays the loader's business.
3. **Boot = fixture + config + one call.**  `slip_machine_open(exe, res, fixture)` applies the state,
   `slip_race_config_set(...)` writes the words, and the plugin enters the race setup routine instead
   of the program entry.  Milliseconds, not ten seconds.  No script, no click geometry, no poll
   numbers.
4. **Our UI is the only front end.**  The Unity menu writes the same words the original's menu would
   have written (Step 5).  The original's menus are then not needed at all: they exist to produce
   this configuration, and the configuration is ours to author.

**One machine-state correction this boot path needed (2026-12-12).**  A fixture is entered at a
body's first instruction with a stack the *host* builds, so a `POPFD`/`IRETD` early in that body can
restore flags from whatever happens to be there and clear **IF**.  The retrace tick is the only thing
that advances the guest's clock `[0x12e54]` and it is delivered only with IF set (`runtime32.c`
`host_poll`, [formats/clock.md](./formats/clock.md)), so such a boot ran frames at full speed with
the race's clock frozen at the fixture's own value: `[0x12e54]` stayed at 34 214, the game's frame
delta sat at its 14 ms floor, and `RaceSession.StepOriginal` - which steps frames until that clock
reaches the step's target - ran its full eight-frame cap on every step (64 machine frames per
rendered frame at 16.5 ms each), which is the 1 fps the scene showed.  `slip_machine_open_state` now
re-arms the gates after `state_apply` (`runtime_irq_reset()`, a frame boundary has interrupts enabled
by construction), and `slip_irq_state` reports the three gates, the PIT's tick and delivery counts,
the programmed divisor and the clock, so this is read from a running scene instead of inferred.
Measured on `20_Race` before/after: clock frozen at 34 214, delta 14, ~0.7 fps -> clock advancing at
the 70 Hz rate (delta 72/57), every tick delivered, ~500 fps in Play Mode.

### The surface, as far as it is measured today

| word | meaning | where it comes from |
|---|---|---|
| `[0x543F0]` | mode `0x11` Practice / `0x12` Single Race / `0x13` Championship | written from the menu item's own record by `0x59C76` (`formats/constants.md` §9a); **measured** at the setup entry |
| `[0x54440]` | field size: `0xA` ten driver records / `0x2` two players (not the player count - measured) | `0x4CE5E`/`0x4CE6D`/`0x4CED6`, copied into `[0x54444]` |
| `[0x543F8]` | vehicle `1..10` (the console index is `[0x543F8] - 1`) | `0x5588E` (`race-screen.md` §2) |
| `[0x5B358]` | chosen track **row** `1..10`, mapped to a track id by `byte[0x54E0F + row]` | `0x5B1BB` (`formats/constants.md` §10) - **menu state**: only the list reads it |
| `[0x543FC]` | the track **id** the race setup reads | the write list of Step 5 (measured, this document) |
| `[0x54008]` | the front end's "allowed track" gate (not part of the race) | same section |
| `[0x54444]` | driver-record count - written by the **front end**, read by the record builder `FUN_00058448` at `0x584AC` (measured; it was listed as loader-written until 2026-12-10) | `0x55B58`/`0x55A9A`/`0x55C7A` |

Everything else in the table still has to be measured each way (opponents and their order, the
garage's tuned record for the player, difficulty words if the setup reads any).  A field nobody has
measured is **not** filled in with a plausible value: it stays out of `RaceConfig` and the gap is
listed here.  **Measured 2026-12-10** (fixtures captured at the setup entry, `formats/race-config.md`):
the track-row pair (row 1 -> id 6, row 2 -> id 1, nothing else moves) and the mode pair (Single Race
-> `0x12` with ten records, Practice -> `0x11` with one).  The vehicle pair is **open**: the car
screen's hit-test table is built at run time, so the front end has no mapped route to a second value
and `[0x543F8]` stays out of `RaceConfig` as a choice (it is a measured *word*, not a measured
*menu*).  Also measured, and it shapes Phase 2: the record builder `FUN_00058448` runs before the
fixture's entry, so a config written after the fixture cannot change the car through `[0x543F8]`.

### Phases and their exit criteria

1. **Find the entry and prove it (the risky one).**  Locate the race setup routine's entry, capture
   the fixture there, then apply it, write the config and call it.  The capture mechanism is decided:
   a narrow `--state-entry <addr>:<file>` option on the harness (`oracle32.c`, a dozen lines on top of
   `oracle_state_at` / `state_save_file`), which records the machine at the *first entry* of a named
   body - not `--state-dir`, which writes a fixture for every body in the run.  *Exit:* the resumed
   run's frame records are `parity: identical` to a walked run of the same race, matched by poll
   (`machinecheck --state ...`).  If they are not, the difference names what the fixture does not
   carry, and that is the next thing to close - not something to work around.

   **Done (2026-12-10).**  The entry is the first entry of `FUN_000586F2` at poll **34 718 480**,
   reached from the Single Race branch of `FUN_000557B6` at `0x55BC4` -> `FUN_0005A7F8` (and directly
   from `0x55AD0` for Practice); the ring and the guest stack at the capture name the chain, and
   `docs/formats/race-config.md` has it with the sites.  The gate: `build32/race.slips32` replayed with
   `--state` and the measured script, `SLIP_SIM_FRAME=1` on both sides, compared with
   `simdiff build32\reference-singlerace.simrec build32\resumed.simrec -from 34718480` ->
   **`identical - 404 step(s), 22 field(s)`, 37 223 520 -> 71 291 472 polls** (the whole race the
   walked run covers).  The gate found and closed three container gaps (DOS file handles were saved
   compacted instead of by number; the interrupt vectors' selector half was not saved; the real-mode
   alias cache was not saved) and one input gap (a replay re-delivered the whole past script -
   `input_skip_before()` drops it).  Measured consequence for Phase 2: the record builder
   `FUN_00058448` runs *before* this entry, so `[0x543F8]` written after the fixture does not change
   the player's car; `[0x543FC]` and `[0x54444]` do change the race.  `machinecheck --sessions 2`
   stays green, so the walked path is unchanged.
2. **Plugin API.**  `slip_machine_open` with a fixture, `slip_race_config_set`, and the entry the
   plugin calls.  *Exit:* a host can boot straight into a race in under a second, no script.

   **Done (2026-12-10).**  `slip_machine_open_state(exe, res, fixture)` (plugin32.c) does everything
   `slip_machine_open` does, then applies the fixture over the booted machine and sets the guest's
   entry to the recorded one; the guest thread starts lazily, so `slip_race_config_set(&cfg, ...)`
   writes the words first.  Measured with `machinecheck --plugin build64plugin --fixture
   build32\race.slips32 --frames 200 --polls 0x4400000 --sessions 2`: race at **37 223 520 polls,
   2.0 s** per session (the walked path on the same build: 7.2 s) and `parity: identical` for both
   sessions - the same 200 frames matched by poll.  The remaining 2 s are the original's own race
   load from the setup entry to the first race frame, not a menu: the fixture starts at poll
   34 718 480 and the loader spends 2.5 M polls reading the track and building the field (the
   guest's own work at ~1.3 M polls/s; the open itself is 40-60 ms).  In the editor the same boot
   reaches the race at the same poll in **2.1 s**; the host must adopt it *at* the machine's own
   park - one extra frame costs 5.4 M polls (5 s) here, which is what made a correct boot look like
   a 6-11 s one.  **The ~2 s is accepted (decision, 2026-12-10):** it is the original's loader doing
   its job, and the front end will present it with a loading animation - presentation is Tier B, so
   *how* it looks is free, but the wait itself is not a defect to engineer away (a fixture captured
   after the loader would be instant and would freeze the track, which is the wrong trade).  **Update 2026-12-19:** the 2 s was later measured to be host overhead in the recompiled runtime (a `getenv` on every REP, un-inlined runtime calls, always-on diagnostic bookkeeping), not the loader's own work; after caching those, gating diagnostics and enabling `/GL`+`/LTCG` the same fixture boot is ~0.4 s with identical state parity (`tools/README.md`, "Runtime hot paths") and the fixture still starts at the setup entry.  The
   config writes the track (row -> id through the guest's own
   `byte[0x54E0F+row]`): the same fixture with `--row 2` loads **track 1** with ten records and no
   script.  A mode or vehicle that differs from the fixture is **refused** with the reason (those
   words are consumed before the recorded entry), and so is a row/id pair that disagrees with the
   guest's table.
3. **`RaceConfig.cs`** as the typed mirror of the measured table, and `MachineHost` using it.
   *Exit:* the Unity scene reaches a race with no click script, on at least two tracks and both
   single-player modes.

   **Done (2026-12-10).**  `Slipstream.Sim.RaceConfig` carries only measured words
   (`Fixture`/`Track`/`Row`; a caller cannot name an unmeasured one) and
   `MachineHost.StartFromFixture` opens the fixture, writes the words and runs to the race;
   `RaceSession` prefers the fixture when one exists and keeps the walk as the fallback.  The
   fixture is looked for at `SLIP_RACE_FIXTURE` or `<persistentDataPath>/race-0x<mode>.slips32`,
   one per mode because the mode is consumed before the fixture's entry.  Verified in play mode
   (20_Race, the installed plugin, `unity command script eval` reading the session's own state):
   read from `race-0x12.slips32` the scene runs `Source = Original` on **track 6** and, with the
   scene's `trackId` set to 1, on **track 1** (`State.Track = 1`, `State.Phase = 0x12`); from
   `race-0x11.slips32` it runs **Practice** (`State.Phase = 0x11`).  No click script in any of
   them; the machine log names the fixture, its poll and the recorded entry (`000586f2`) for
   each.  The scene was restored to its committed values afterwards, and `machinecheck` against
   the installed plugin stays green on both paths (walk 7.4 s, fixture 1.9 s, `parity:
   identical`, two sessions each).  **The field is presented from the record set itself, and it
   arrives late:** the machine is adopted at its park, where the driver records' entity handle
   (`+0x1A`) is still 0, so the crafts are created as the records name their entities instead of
   once at adoption (`RaceSession.EnsureCrafts`, `tools/README.md` has the measurement).  Verified
   in play mode on the installed plugin: ten driver records, ten craft roots, every root on the
   machine's own entity position (worst distance 0.0 over all twenty entity slots) and no record
   without a handle.
4. **Cover the surface.**  Measure the remaining choices (all ten track rows, the three modes,
   vehicles, opponents), one differential at a time.  *Exit:* `docs/formats/race-config.md` complete,
   and per-configuration parity for a representative set (not all permutations: it is the *mapping*
   that must be proved).
5. **Fallback stays, presentation does not grow.**  A fixture is produced from the user's own copy
   (never shipped, like the rest of the derived content) and a machine without one falls back to the
   §0b walk.  The fallback is a *diagnosis*, not a mode: no UI is built around it, no progress
   indicator, no "booting" experience - the walk exists to record fixtures and to get a machine to a
   race when a fixture is missing, and it is allowed to look like what it is.

### Risks, named

* The setup may read state that the fixture and the config do not cover (an open file whose handle
  state matters, a table the front end pre-computed).  `dos32` saves its file table *with names* so a
  replay can reopen them, and the loader's own state is in guest RAM, but this is the thing Phase 1
  is for.
* A choice the front end *derives in code* rather than reading as data (the roster is the candidate).
  Then `RaceConfig` calls the original's own routine with the config as input - it does not
  re-implement it.  If that routine cannot be called without its menu, the field moves out of
  `RaceConfig` and the item is listed as not yet possible.
* The fixture is a snapshot of a *machine*, not of the program's intent: it is only valid for this
  executable (checked by the image hash) and becomes invalid if the analysis of the setup's inputs
  changes.  It is therefore recorded, not computed - and re-recorded when the script that produces it
  changes.

### What this replaces, and what it does not

It replaces the *route* to a race (menus, clicks, poll numbers), not the race itself: the loader,
the AI, the lap and rank rules, the standings still run as the original's code, and parity is still
measured frame by frame against the harness.  The §0b bridge - `plugin32.c`, the frame boundary, the
input hook, the record export - is unchanged; only *how the machine is brought to a race* changes.

## 0d. Status: the remaining gaps (inventory 2026-12-20)

This is the verified list of what the Unity port still does not implement, or only approximates,
compared with the original game.  Older "owed" paragraphs elsewhere in this document and in the
format docs are kept as history; where they conflict with the code, this section wins.  Serial /
Modem / Network is the only whole mode still out of scope, but it is not the only gap.

**Closed since the inventory:** moving track doors are implemented (CHICAGO 1, EGYPT 2, HAWAII 2,
LONDON 1, TOKYO 5).  `TrackDoorTable` transcribes `FUN_0003C324`'s group-run panel scan and the
record geometry; `RaceDoors` reads the original machine's live door table and object pool (and
falls back to the transcribed `FUN_0003BF86` motion when no machine runs), renders the DOORS
texture per door, and is attached by `RaceSession.ShowTrackObject`.  See
[formats/doors.md](./formats/doors.md).

### Missing modes and screens

* **Serial / Modem / Network two-player modes.**  Their rows are removed from `Two Players`
  (`MenuController`), and with them the `2PLAYER`/`LINKSET`/`CONNECT`/`WAITING` string tables,
  `LINK_*.SPR`, the serial/modem text-entry screen `FUN_0004DB5F`, the link session packet
  `FUN_00059AE3`, and the IPX LAN host/join in `multi.bat` (see
  [formats/mainmenu.md](./formats/mainmenu.md) and [formats/garage.md](./formats/garage.md)).
* **The `.bat`'s Gremlin cutscene (`LOGO.EXE`/`LOGO_S.GDV`) is deliberately not played.**  The
  launch flow runs `INTRO.GDV` (`GdvVideoPlayer`), the executable's static `GREMLOGO.SPR`
  screen (`FUN_000565FE`), the Software Refinery credits/globe screen (`FUN_00056766`) and then
  `11_Menus` ([video.md](./video.md)); `32_CutscenePreview.unity` still plays either clip for
  inspection.  `INTRO.GDV` itself is **optional** (2026-12-21): a player supplies only
  `SLIPCD.RES` and `SLIPSTRM.EXE`, and a missing cutscene is skipped straight to the static logo.
* **The "Enter Code" screen.**  `CWL.ST0`, `CWLBOX.SPR`, `SLIPSTRM.CWL` and `FUN_0004E98C` (called
  from the menu widget at `0x4CFAB` when `[0x54300] != 0`) are not implemented.  No writer of
  `[0x54300]` was found in the image, so the trigger is probably dead or external, but the code
  and data are shipped.
* **Unreferenced shipped data**: `DEMOEND.ANN`/`DEMOEND.SPR` and `GARAGE.ANN` are leftovers of the
  separate Slipstream 5000 Demo build (named in the shipped `res/game/READ.ME`):
  `DEMOEND.SPR` is the demo's end-of-demo promo card, and the scripts' tags `DLE1..4` /
  `DLG1..5` exist in no retail `.ST` table or sample name.  The retail image references none of
  the three names (see [formats/ann.md](./formats/ann.md) §4).  `10_FrontEnd.unity` is also an
  unused scene left in the build settings.

### Gameplay and simulation

* **Configuration Difficulty and Damage reach the original machine, but the C# fallback's
  vehicle update still cannot issue a contact.**  `MachineHost` writes `[0x492EA]` and
  `[0x492EE]` (and clears the `[0x47234]`/`[0x47238]` overrides to `-1`) before the guest starts
  or when the front-end walk reaches the race, so machine-driven AI difficulty and Damage Off
  reach `FUN_00051B0A` and `FUN_00052035`.  The C# fallback's `RaceSimulation` carries the
  configured `Difficulty`/`DamageEnabled` and `RaceSimulation.ApplyContact` calls
  `RaceRules.ApplyContact`, but no vehicle update (`IRaceVehicleModel`) detects contacts and
  calls it yet ([formats/configuration.md](./formats/configuration.md)).
* **Race and preview fixtures are produced by the game on demand (2026-12-20).**
  `race-0x11.slips32`, `race-0x12.slips32`, `race-0x13.slips32` and `preview.slips32` are
  captured from the user's `SLIPSTRM.EXE` by `FixtureBuilder` (`Assets/Scripts/Game/Race/`)
  through the native plugin when the expected file is missing: `slip_machine_open_capture`
  arms a capture at the first entry of `FUN_000586F2` or `FUN_00057A79`, the measured
  `OriginalRaceScript` reaches it, and `slip_run_until_capture` writes the state to a temp
  file moved into place.  Practice and Single Race use their own clicks; Championship uses
  the measured `es_champr` route (single-race clicks with the mode words forced to `0x13`);
  the preview uses the Championship route at `FUN_00057A79`.  If the machine cannot run at
  all, the old front-end-walk fallback remains ([formats/race-config.md](./formats/race-config.md),
  [formats/track-preview.md](./formats/track-preview.md)).
* **An ISO alone cannot run the machine**: content extraction accepts an ISO, but the machine
  looks for `SLIPSTRM.EXE` in a source folder
  ([RaceSession.cs](../Slipstream%205000/Assets/Scripts/Game/Race/RaceSession.cs)).
* **No-text-HUD flag `0x43233` bit 0** (2026-12-21): `RaceSession.ScreenFlags`/`NoHud` reads it and
  `RaceHud` hides the text HUD, damage bars, weapon display and turbo lamp on it, as
  `FUN_000453B8` and `FUN_00044557` do; the console art, view name and comment stay.  Corrected
  finding: the race loop passes EBX=0 at `0x58947`, so the attract race does *not* suppress the
  HUD; only the preview `FUN_00057a79` passes 1 to `FUN_00043B4A`.
* **Escape at the main menu** is inert: the original runs the `0x5592F` cleanup and returns to
  its front-end loop at `0x557BD` ([formats/mainmenu.md](./formats/mainmenu.md)).
* **Split-screen divider art `0x4322F`** is deliberately not drawn: the black bars/divider added
  on 2026-12-21 were removed again on 2026-12-22 because they looked bad
  ([race-screen.md](./race-screen.md)).  A second `RaceRefuelEffect` on `Player 2 Camera` draws
  player 2's own tunnel bolts, isolated from the main view by layers 30/31.
* **After-race `*IN1` report entry point** (`FUN_000573B7` with `EBX = 1` from the results path)
  and the `[0x53FD8]` round override are not built/decoded
  ([formats/track-intro.md](./formats/track-intro.md)).
* **Persistence format**: the original writes its settings and fastest-lap book to
  `SLIPSTRM.CFG`; the port uses `slipstream-config.json` and `slipstream-records.json` and does
  not import an existing `SLIPSTRM.CFG` ([formats/results.md](./formats/results.md)).

### Race presentation, input and audio

* **Moving track doors** are presented (2026-12-22): `TrackDoorTable` (`Assets/Scripts/Content/TrackDoors.cs`)
  transcribes `FUN_0003C324`'s scan of every group-run slot's first panel list for flag bit `0x20`
  and builds the record geometry (half extents, 2.14 basis, motion axis, two stops), and
  `RaceDoors` (`Assets/Scripts/Game/Race/RaceDoors.cs`) reads the live door table at
  `0x339A4`/`0x339A6` and each scene object's position and matrix from the pool `[0x26628]` each
  frame, scales the quad with `FUN_0003C813`'s template extents (swapped when `motionY == 0` and
  quantized to 1/64), and applies `FUN_0003C22A`'s clip plane through record `+0x18` with normal
  `-storedAxis`; the transcription `RaceDoors.StepMotion` covers traces/fallback without a
  machine.  The original machine keeps running the animation and collision.  See
  [formats/doors.md](./formats/doors.md).  The static track builder still skips the same panels
  through its existing `flags & 0x05` gate.
* **Free-camera movement keys** are delivered (2026-12-20): `FreeZoomIn`..`FreeFast` carry numpad
  +/- , Insert/Delete, Page Up/Down and left Shift as held keys (`OriginalMachine.HoldKey` ->
  `slip_hold_key`, bit 1 of the guest key table that `FUN_00020514` tests), so the machine's own
  `FUN_00044FB4` does the zoom, the clearance clamp and the basis turn.
* **TV camera station hysteresis** is read (2026-12-20): `FUN_00045196` selects the station (cell
  test, line-of-sight, previous-station fallback and `0x430EC`/`0x430F0`/`0x45340`) inside the
  machine and leaves it in `[0x430F4]`; `RaceCamera` and `TrackPreviewView` sit at that station
  (the split screen's shared word belongs to the last TV caller, player 2, so player 1 falls back
  to the nearest station when both are in TV view).
* **Chase camera** is complete (mode 4, 2026-12-20): the damped basis `0x42DD8`/`0x42DEA` with
  the `0x2000` damping budget and fixed `0xFC00` pitch, the `0x34CED` track-clearance clamp, and
  the viewport-centre damage/speed jitter `0x42DBC`/`0x42DBE` (`(rnd & 7) - 3` pixels) are applied
  in `RaceCamera`; `0x2000` is the damping budget, not a random shake (`0x44DFE` has no random call).
* **Weapon tracer** (2026-12-21): `FUN_0003db46`'s branch `+0x28 == 0` offsets the red quad by
  `-/+0xA0` and the yellow core by `-/+0x3C` in 16.16 view space along
  `normalize(viewForward x dir)`, which is a fixed world width that narrows with distance;
  `RaceProjectiles` now uses those widths and the `0x211bc` right-axis fallback.  The turned
  burst's shape and sense are measured (two crossed one-pixel lines, positive turn about camera +Z)
  and the `FUN_0003DB46` flame record is the shot's own queued tracer segment
  (`0x3D4B7`/`0x3E26C`, `+0x2C` bit 31, `+0x30` zero), drawn at its second endpoint.
* **Refuel tunnel lightning** is drawn (2026-12-21): `TrackModel.RefuelSlot` transcribes
  `FUN_0003d568` (the group-run slot whose first panel list names `REFUEL 3`, CHICAGO `0x1A42`) and
  `RaceRefuelEffect` transcribes `FUN_0003d8c0`/`FUN_00035aae`/`FUN_0003db46` - eight bolts per
  craft in the slot, alternating the `lasr`/`lasl` mounts, 14.8926 units long, clipped to the slot,
  eight zigzag quads each, palette `0x40..0x4F`, with a local copy of the `FUN_0003667b` LFSR
  (seed `0x5A4A`) so the guest's RNG is not consumed.  `RaceSession` exposes the laser mounts and a
  per-original-frame `FrameSerial`.  Presentation choices: the `0x40` half-width is floored to one
  original row and the quads keep the Tracer shader's depth test.  The slot's light pulse
  (`FUN_00039aca`'s LFSR draw when `[0x3d560]` is set) and panel shade override
  (`FUN_0001abd1(0x40, 0x4F)`) are in `RaceRefuelEffect`/`RaceAtmosphere`/`PaletteLit`, and the
  split screen's second view has its own `RaceRefuelEffect` on `Player 2 Camera`.  See
  [race-screen.md](./race-screen.md) section 19.
* **Race music theme changes**: the original's 10-second `FUN_00051F85`/`0x59366` sequence jump is
  implemented — `RaceMusic` carries the four per-song theme arrays (0x59366..) and the rank table
  (0x59112), and `RaceSession.SyncRaceMusic` reads `[0x59312]`/`[0x5930a]` after adoption and every
  original frame and calls `MusicPlayer.Play`/`SetTheme(0x80 | theme)`; `MusicPlayer.ApplyWanted` no
  longer clears a theme set while the SoundFont loads
  ([formats/hmp.md](./formats/hmp.md)).
* **Race sound triggers verified in the oracle**: ids 7, 8, 9, 11, 13, 15, 16 and `JETPASS1` have been
  produced and logged in `build32\slipstrm32.exe` runs (ids 7/11/13/15/16 by poked player pods,
  id 8 by the CAN wall material renamed to `WATE`, id 9 in the baseline race, `JETPASS1` by F4's TV
  camera station change — it is a camera-station sound, not a craft fly-by); the SOS start service
  `FUN_00062718` allocates a fresh voice slot per call (the machine restarts/overlaps re-issued
  voices; the port's continuing clip is a Tier B choice), and the engine slot's `+0x10` is the
  touched-this-frame counter (cleared after every play pass; `RaceAudio.EngineActive` now tests it)
  while `+0x0c` is written and never read ([race-sounds.md](./race-sounds.md)).
* **Front-end sounds**: `REFINERY.SMP` and `SELECT.SMP`, and the vehicle panel's own per-craft
  sample (`0x45842`/`0x460B3`), are played by `FrontEndAudio` (`SELECT` on the list widget's entry
  and confirm; `REFINERY` once when the Software Refinery startup screen opens and stopped when it
  leaves; the panel sample Speech-gated on a mouse click of the craft silhouette, while Enter/
  gamepad still accepts) ([formats/configuration.md](./formats/configuration.md),
  [formats/vehicle-select.md](./formats/vehicle-select.md)).
* **Vehicle screen** is complete (2026-12-26): the 1000 ms idle script (`0x45A8A..0x45ACF`,
  `[0x46A90]`, `VehicleScreen.IdleWords`), the fan/jet-pod animation (`FUN_00046DD1`'s step and
  ping-pong off the library's frame delta `[0x12D70]`, `VehicleView.NodeRotation`), the `0x469BE`
  table as the panel's craft record (`VehicleArt.PanelCraftRects`) and the hull's corrected turn
  rate (0x4000 a second, one turn in 4 s, was 16.384 s) are in
  ([formats/vehicle-select.md](./formats/vehicle-select.md)).  The bank-1 vs bank-2 silhouette
  question was closed as moot: `0x26CC5` never registers the shadow body, so bank 1 is the chain
  the View draws.
* **Track Select globe**: `TrackGlobeView.SiteRotation` is a measured prototype (the orientation
  rule, turn interpolation law/level unit and flag-stand `0x18CF4` call are unread)
  ([formats/track-select.md](./formats/track-select.md)).
* **Track intro/preview** is complete except that the script's captions and voice timing are the
  port's rather than the machine's dispatcher (2026-12-26): kind 0's `FUN_00035372` box-name pair
  (`TrackPreviewView.TryReadBoxName`), the preview effect sounds `0x4B4DB`/`0x4B498`
  (`RaceAudio.Preview`), the `0x4429D(0)` console frame (`TrackPreviewScreen.TickConsoleFrame`),
  the `0x57F4B` exit scan codes tapped into the machine's key table, and the `0x20104`/`0x20111`
  pair around the garage (`MenuController`; the pair hides the front end's own *drawn* pointer, not
  a wait - the port has no software pointer, so the operating system's pointer stays visible there)
  are in
  ([formats/ann.md](./formats/ann.md), [formats/track-preview.md](./formats/track-preview.md)).
* **Garage** is complete: the fitted marks on the systems grid (`0x4C444`, `GARGOT.SPR`) are drawn
  by `GarageArt.ComposeGrid(kind, systemsMask)` ([formats/garage.md](./formats/garage.md)).
* **Attract RNG — accepted as is (2026-12-21).**  The picks draw from the game's own generator and its
  rule (see [formats/mainmenu.md](./formats/mainmenu.md)), but each port subsystem keeps a copy seeded
  from the shipped image rather than one global `0x24254..58` state.  That only changes *which* track
  and vehicle the demo race picks, and the attract race has no player and no effect on the game's
  state, so the values do not need to match the original's session.  What is owed is the *rule*, and
  that is implemented.

### Data still unknown

* the rest of the driver record (`+0x4A`, the undecoded tail) and entity `+0xD0` outside the
  stride ([formats/records.md](./formats/records.md));
* the `.TRK` header words and the 32 bytes at `+0x90`, and the `.TRD`/`.TRC` box header words
  ([formats/trk.md](./formats/trk.md), [formats/track.md](./formats/track.md));
* the `.CAM` equal-distance tie-break and any per-station angle offset
  ([formats/cam.md](./formats/cam.md));
* the `.BNK` AdLib instrument banks are unused because music is rendered as General MIDI through
  a SoundFont (an accepted Tier B audio divergence).

### Packaging and verification (Steps 6 and 7)

* no dynamic-resolution pass, no `authentic` 320x200 mode and no recorded visual review at 4:3,
  16:9 and 21:9;
* no installer/launcher, clean-machine validation, accepted-deviations list or final parity run;
* full-length race parity for tracks beyond the measured ones, and per-vehicle/per-loadout parity,
  are still listed as owed ([formats/race-config.md](./formats/race-config.md));
* older doc passages that read "not implemented" where the code now implements the item (the
  garage, vehicle-select Accept and the attract loop) were corrected in this pass.

---

## 0a. How an item is implemented (decision, 2026-12-08)
**Every item that goes into the final project is transcribed from the original's code.**  Before an
item is implemented, the function(s) that implement it are read - decompiled C, the p-code translation
in `re/recomp32`, the listing in `re/disasm/slipstrm.asm`, and the data the original reads - and what
they do is written down (the addresses, the arithmetic, the order, the assets).  Only then is the C#
written.

An image or a play session is allowed to name *what* to look at, never *how* it works: that the view
is first person, that a minimap exists, that the cockpit has damage bars - those are the original's
behaviour and are read from the code that draws them, at the coordinates and with the assets that code
uses.  Inferring them from a screenshot produces a rough approximation, and this project does not ship
approximations.

Consequences, which apply to this document:

* **prototypes are marked as prototypes** - a scaffold that only proves a path (a scene renders, a
  state streams) is labelled here and in the file, and is replaced by the code-derived version;
* **Tier B covers quality, not content** - resolution, smoothing, fonts and effects are free, but which
  HUD element exists, what it shows, where it sits and which asset it uses are the original's;
* **an unread rule stays unimplemented** - a guess that looks right is worse than a named gap,
  because it hides the work still owed.

---

## 1. The shape of the port

```
res/game (user-owned)                       Unity Editor (authoring)                player build
       â”‚                                            â”‚                                    â”‚
       â–¼                                            â–¼                                    â–¼
 Slipstream.Content  â”€â”€ plain data â”€â”€â–º  ScriptedImporters (local package)      Hydration components
 (Unity-free decoders)                  + editor-only AssetReferences           + runtime providers
       â”‚                                            â”‚                                    â”‚
       â–¼                                            â–¼                                    â–¼
 Slipstream.Sim  â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â–º  Play Mode / headless simrun  â—„â”€â”€â”€â”€  Slipstream.Game
 (Unity-free rules)      SimulationState stream   (dotnet, no Unity)            (MonoBehaviours)
```

Four assemblies, and the dependency arrows only point one way:

| assembly | contains | may reference |
|---|---|---|
| `Slipstream.Content` | `.RES`, `.TRD`, `.TRC`, `.TRK`, `.CAM`, `.MAT`, `.PAL`, `.SHP`, `.SPR`, `.SMP`, `.FNT` readers; plain `MeshData`/`TextureData`/`AudioData`; the content manifest and cache | `System.*` only |
| `Slipstream.Sim` | the clock, the race state, entities, track graph, physics, AI, weapons, race rules; `SimulationState` | `System.*`, `Slipstream.Content` only |
| `Slipstream.Game` | scene bootstrap, sim runner, input, presentation, audio, UI, hydration components | all of the above, UnityEngine |
| `Slipstream.Editor` | importers, content wizard, track/record inspectors, snapshot viewer, validators, build audit | Editor API |

`Slipstream.Sim` and `Slipstream.Content` are compiled **twice**: by Unity (asmdef with
`noEngineReferences`) and by a plain .NET project in `tools/simrun`.  That is how the parity
harness runs headless from a plain .NET process, without the Editor.  The existing
[SimulationState.cs](../Slipstream%205000/Assets/Scripts/Sim/SimulationState.cs) is the first
piece of this and already proves the pattern: `tools/simstub` links the very same file.

### One decoder, two hosts

Every content format is decoded once into plain data.  The Editor importer turns that data into a
`Mesh`/`Texture2D`/`AudioClip` asset for authoring; the runtime turns the same data into a
`Mesh`/`Texture2D`/`AudioClip` object.  No second parser, no "the Editor sees something different
from the game".

---

## 2. Time: a virtual 70 Hz machine, rendered at 60+ fps

The measured facts (disassembly, not inference):

* `FUN_00012D80` installs the PIT tick (the detected rate is capped at 70 Hz); the ISR at
  `0x12E3A` adds a fixed 64-bit constant to the clock at `0x12E54/0x12E58`;
* `FUN_00012E7B` runs once per game frame, reads the clock, computes `delta = clock - last`,
  clamps it to `[0x12D60, 1000]` (the minimum is the tick length, 14 at 70 Hz), stores it at
  `0x12D6C`;
* `FUN_00012F2C` computes, with integer arithmetic,
  `[0x12D70] = ((delta >> 2) << 16) / 1000` and `[0x12D68] = 1000 / delta`.

Every gameplay integration multiplies by `[0x12D70]`.  A 60 Hz or `Time.deltaTime` simulation
would therefore be a **different game**, even if it looks the same.

**Decision D1: the simulation runs at the original's cadence, the renderer at the display's.**

* The simulation exposes one entry point, `Step(input, deltaMs)`, with **no clock of its own**.
  `PitClock` owns the same 64-bit accumulator and delta extraction as the original, and supplies
  the delta.  The rule the original implements is: one update per frame-loop pass, with `delta` =
  elapsed clock since the previous pass, clamped to `[14, 1000]` exactly as `FUN_00012E7B` does.
* The **parity tape** feeds the original's actual delta sequence, including hitches (a 28 ms or
  71 ms frame is one step with that delta, not two or five steps).  That is the sequence the
  snapshot must match.
* The **runtime** feeds a canonical 70 Hz sequence: one step per 1/70 s, delta from the same
  accumulator (14/15 ms).  If the machine falls behind, it catches up with the same canonical
  steps rather than merging them, so simulated time stays true and a hitch is a presentation
  hiccup.  This is a Tier B choice about which delta sequence the player experiences; the rule
  itself is unchanged.
* The renderer runs at the display refresh (60 Hz baseline), samples the latest state and
  interpolates between the last two for presentation only.  It never runs a step and never feeds a
  value back.  A render frame may observe 0, 1 or 2 new states.

`SimulationState` version 2 must therefore carry the clock, the frame delta, the delta scale and
the PRNG state (see Â§8), not only `game_clock`.

---

## 3. Content: original files in the Editor, never in the build

The hard constraint: scenes and prefabs must show and use the real ships, tracks, textures and
sounds while authoring, and the player must not contain a single byte of them.  The player points
the game at their own copy once; the game extracts and caches it.

### 3.1 Addressables versus a plain ID registry

Addressables is useful but not sufficient:

* a **direct reference** (a `MeshFilter.sharedMesh`, a `Material` field, a `Texture2D` field)
  creates an asset dependency; the asset is pulled into the build **regardless** of Addressables
  group settings;
* an **`AssetReference`** serialises only a GUID, so it does *not* create that dependency, and a
  group (or entry) can have **Include in Build = false**;
* a **custom `ResourceProvider`** can return a `Mesh`/`Texture2D`/`Material`/`AudioClip` that was
  created at runtime.  That is the piece that lets the player hydrate from the user's files.

**Decision (2026-12-07, revised the same day): a plain ID registry, assets baked locally into
`Assets/Generated/`, and a build step that strips them.**  The first draft used editor-only
`AssetReference` fields with a `HideFlags.DontSave` preview, which keeps originals out of the build
for free but leaves `MeshFilter`, `Image` and `Material` fields empty in the Inspector â€” a scene could
not be *authored* like a Unity scene.  The revision bakes real assets from the user's own copy (git-
ignored), lets scenes reference them directly, and nulls those references inside each packed scene
(`IProcessSceneWithReport`) so the player serialises ids only.  The full design is
[asset-pipeline.md](./asset-pipeline.md).

Addressables is kept as an optional later layer for async loading, ref-counting and lifetime if the
ID registry becomes awkward; it is not a prerequisite, and the hydration component API is the same
either way.

### 3.2 The hydration pattern

Every presentation object that comes from original data is represented by a small component that
carries the **content id**, while the scene holds the **real reference**:

```csharp
[SerializeField] string assetId;                 // "racer0.shp"
// the ordinary Unity fields next to it are the authored ones:
MeshFilter.sharedMesh                           // the baked Mesh asset
MeshRenderer.sharedMaterials                    // the baked Material assets
Image.sprite                                    // the baked Sprite asset
```

* **In the Editor** the baked assets from `Assets/Generated/` are assigned normally, so the ship is a
  mesh you can select, move and rotate, the material is one you can tune, and a canvas is a canvas.
* **At build time** `ContentBuildStripper` nulls every reference under `Assets/Generated/` in each
  packed scene, in memory â€” the authored scene on disk is untouched â€” so the player serialises the id
  and nothing else.
* **At runtime** the same component asks the content library for `assetId`, rebuilds the object from
  the user's archive and assigns it to the same fields.

Deterministic GUIDs (Â§3.3) are what make the committed references survive a re-bake and a second
machine.  The design, the folder layout, the strip's rationale and its tests are in
[asset-pipeline.md](./asset-pipeline.md).

### 3.3 Stable IDs and deterministic GUIDs

* The manifest (`Assets/Scripts/Content/manifest.json`, committed) lists every logical asset
  ID, its archive entry, offset/length (or decode rule), type and **deterministic GUID**.
* A deterministic GUID is derived from the logical ID (e.g. the first 16 bytes of
  `SHA-256(id)`), so every machine that imports the same original files produces the same GUIDs
  and every prefab reference reconnects without manual repair.
* Missing content is therefore a named, repairable state: the content wizard reports
  `missing: ship.cobra.hull` rather than showing a pink prefab.

### 3.4 First-run extraction

A `ContentSetup` scene runs when `Application.persistentDataPath/Slipstream5000/content/<ver>/`
is absent or stale:

1. ask for the source: a **folder** containing the original CD files, a **mounted CD**, or an
   **ISO/CUE image**.  A folder/mounted CD is the simple path; an ISO is read through a small
   ISO 9660 reader (or the user mounts/copies it) and the CD's `SLIPCD.RES` is located inside it.
   If several archives are present, use the original's preference order (`SLIPCD.RES` first) and
   show which one will be used;
2. **validate structurally**, not by a fixed hash: the trailer points at a directory inside the
   file, the count word is plausible, if bit 31 is set the 16-byte key `SOFTWAREREFINERY`
   XOR-decrypts every name (otherwise the names are plain), and the expected entry
   names/extensions are present.  This accepts GOG, CD and other releases without hard-coding one
   file; the SHA-256 is recorded, and a known-good hash is a green check rather than a gate;
3. extract only the entries the v1 game needs (ten tracks and their `.TRD/.TRC/.TRK/.CAM/.MAT/
   .PAL`, the `.SHP/.SPR/.PAL/.FNT` sets, `.SMP`, and **`MATHS.BIN`**), writing a manifest with
   name, offset, length and SHA-256.  `MATHS.BIN` is **required**: it is the sin/asin/atan table
   set the gameplay uses (see Â§10).  It is in the CD archive; the maximum/standard/minimum
   **install** archives do not contain it, so an installed folder alone is not enough;
4. decode once into a cache (`meshes/`, `textures/`, `audio/`) so a second launch does not re-parse
   the 58 MB archive; the cache is versioned and invalidated by the source hash;
5. show progress, allow re-locate/re-extract, and never write the original bytes into the
   repository or the player build.

Legal text: the game is useless without the original data; the player supplies it; no original or
converted asset is distributed.  The repository keeps `res/game` git-ignored and no generated
original asset is ever committed.

### 3.5 Build audit (a test, not a promise)

An Editor test fails the build if any of these is true:

* the `BuildReport` lists an asset under the local original package;
* the `BuildReport` lists an asset under `Assets/Generated/` â€” a baked mesh, material, sprite or
  prefab that the strip missed;
* `git ls-files` shows anything under `Assets/Generated/` (the folder is a local derivative);
* the Addressables layout contains a bundle for the `OriginalContent` group;
* the built player's data contains a known original signature (the `.RES` trailer/directory shape,
  `SOFTWAREREFINERY`, or entry names such as `REFINERY`, `CAN.TRD`);
* the repo contains a `.RES`, `.EXE`, `.GDV` or a generated original asset.

---

## 4. Presentation: Built-in RP, Gouraud, palette, uGUI/TMP

The project is already Built-in RP (`m_CustomRenderPipeline: 0`) and the new Input System is the
active input handler; uGUI and TextMesh Pro are installed.

* **Color space: Gamma**, not Linear.  The original is an 8-bit palette; Gamma avoids a
  linear/sRGB round trip that would shift every colour.
* **Materials/shaders**: custom vertex-lit shaders.
  * `Slipstream/GouraudLit`: per-vertex diffuse from one directional light plus ambient, no
    specular, no shadows, vertex colour output; supports flat (face normal, duplicated vertices)
    and Gouraud (averaged vertex normals) modes per material.
  * `Slipstream/PaletteLit`: samples a 256Ã—1 palette LUT with the vertex/texture index, so a
    palette swap (fade, damage flash, track palette) is one texture update.
  * The lighting formula, light direction and ambient are taken from the original's renderer code
    and checked against machine state, not tuned by eye.  Perspective-correct versus affine
    texture mapping is a presentation option (Tier B), not a correctness claim.
* **Textures**: `FilterMode.Point`, no mipmaps, no anisotropy, `wrapMode = Clamp`; palette-indexed
  textures stay indexed until the shader samples the LUT.
* **Cockpit and HUD**: uGUI canvas (Screen Space â€“ Overlay) with TMP.  The original bitmap fonts
  can be rendered by a custom bitmap-text graphic if pixel fidelity matters; TMP is the default
  for menus and layout.  Gauges, the weapon bar, the lap/timer text and the track map are UI
  elements driven by simulation state, not by screen-space hacks in the sim.  The race HUD's
  elements are *scene content*: they live in `20_Race.unity` with placeholder
  values and `RaceHud` only feeds them values, sprites and visibility - it builds nothing at run
  time, so the layout is editable in the Inspector.
* **Rear-view mirror**: a second camera to a low-resolution `RenderTexture` (the original mirror is
  low resolution anyway), clipped to the mirror rectangle.  Update at 30/60 Hz, not per frame, if
  the budget needs it.  **Implemented** (`RaceMirror`, [race-screen.md](./race-screen.md) section
  14): the camera is the main view's eye turned 180 degrees about its own up axis, the projection is
  the original's fixed 64-pixel focal in a 90x47 texture, and the box and `Rear` label are the
  original's own rectangle (210,99)-(301,147).
* **Water reflection (experiment, Tier B, 2026-12-22)**: `WaterReflection` renders the race view
  mirrored across the river's plane into a half-resolution `RenderTexture`, and the water
  materials' `PaletteTexturedLit` branch (`_WaterReflection`) samples it at the pixel's screen
  position with a Fresnel weight and a small ripple.  The mirror pass discards the water panels and
  clips surfaces below the plane (`_SlipWaterClip` in `PaletteLit` / `PaletteTexturedLit`).  It is
  enabled on the five flat-water tracks (`CAN`, `AMAZON`, `LONDON`, `NORWAY`, `HAWAII`; the planes
  are y = 16, 0, 23.71, 0 and 18.10 for the volcano crater), added by `RaceSession.ShowTrackObject`
  in a race and by `TrackPreviewView` in the track preview;
  `WaterReflection` turns a water group off when its panels are more than one unit off the track's
  plane (LONDON's sewer) and the shader drops vertical water panels (NORWAY's waterfall), while the
  other five tracks and the baked Editor materials keep the plain water panels.  The Configuration screen's Detail / **Reflections** row
  (`ConfigurationSettings.reflections`, default On) turns the mirror pass on and off live; removing
  the component and the shader branch reverts it completely.
* **Track and ships**: hydrated meshes from `.TRC`/`.TRK`/`.SHP`, `MeshFilter` + our shaders.
  Static batching for track geometry; GPU instancing for repeated scenery.
* **Sprites**: `.SPR`/`.ST*`/`.ART` decoded into RGBA textures (or palette textures + LUT) and
  shown as uGUI `Image`s or billboards, depending on the screen.

---

## 5. Display: native by default, 60 fps, any aspect

**Decision D2: render at display refresh (60 Hz baseline), simulate at 70 Hz, interpolate.**
**The interpolation runs on the guest's clock, not on the 70 Hz step** (`FrameTimeline`,
`RaceSession`): a race frame lasts 71-114 ms on the machine's clock, so the renderer blends the two
original frames that bracket a moment a little over one frame behind the newest.  Blending the two
most recent *steps* is not the same thing and leaves a 12 Hz staircase (measured: §0b).
**Default render resolution is native; 320Ã—200 is an option, not the default.**

* **Native resolution** is the default.  **Dynamic resolution** is the performance fallback:
  render the 3D world to a `RenderTexture` whose size is `screen size Ã— scale` (a manual resize
  with hysteresis; `ScalableBufferManager` is used only if the target platform scales the RT
  reliably), then a full-screen blit.  UI is drawn by an overlay canvas at native resolution, so
  text stays crisp.
* **320Ã—200 is a separate aesthetic mode, never a performance setting.**  It is for a player who
  wants the original look: point filtering, no AA, the original pixel aspect, and the HUD/cockpit
  authored to look right at that size.  It is never selected automatically.  The content pipeline
  and the cockpit layout are designed so the same scene reads correctly at native and at 320Ã—200.
* A `DynamicResolutionController` watches frame time (a rolling median, not a single spike),
  moves the scale in steps (0.5 â€¦ 1.0, maybe 0.4 â€¦ 1.0 at 4K), and has a floor and hysteresis so it
  does not oscillate.  The resolution menu offers **Native** (default), **Dynamic** (performance
  fallback) and **320x200** (aesthetic).
* **Aspect policy**: the original is 320x200 displayed at 4:3 (a 5/6 column aspect).  For 4:3 ... 21:9
  use **Hor+**: a constant vertical FOV, extra width appears.  Beyond 21:9 letterbox.  The HUD's
  `CanvasScaler` is `ScaleWithScreenSize` on a 320x200 reference with `MatchWidthOrHeight` and
  match = 1, so one canvas unit is one of the original's rows at every screen size and the extra
  width appears beside the anchored elements; they do not stretch.  Each text's `localScale.x` is
  the original column aspect (5/6), so the glyphs keep the shape they had on the 4:3 screen.
  The Configuration screen's Detail/**Aspect Ratio** row (2026-12-23) exposes a **4:3** mode that
  opts out of Hor+: `RaceResolutionRenderer` fits the race into a centred 4:3 rectangle (black bars
  outside on a wider display, top/bottom bars on a narrower one, plus the original's 4-column black
  margins so the 312-column console meets the bars exactly), insets the `RaceCamera` viewports
  (or renders the virtual texture at 4:3 and fits the presenter), and wraps each HUD canvas's
  corner-anchored elements in a `RaceAspectFrame` of that rectangle; **Wide** (the default) keeps
  the Hor+ layout above.  The track preview consumes the same setting: in `Wide` its frame and
  3D target fill the display, in `4:3` they stay the centred original 320x200 frame
  (`TrackPreviewScreen`/`TrackPreviewView`).
* **Cockpit**: do **not** stretch the 4:3 cockpit bitmap.  The elements are anchored where
  the original draws them (docs/race-screen.md section 6): the speed readout in the
  **top-left**, the rank sprite, lap clock, lap line and best lap in the **top-right**, and
  the console (both `CON<n>_` halves) with the damage bars in it on the **bottom centre**,
  where the 3D view fills the rest.  At 16:9/21:9 the elements stay on their edges and the
  centre of the cockpit does not grow; the cockpit is authored as anchored elements rather
  than one stretched image, so its art keeps the original column aspect (5/6) instead of
  widening with the screen.  The 4:3 layout is the reference; the wider layout is a
  presentation decision with a visual review, not a simulation one.
* **Performance budget**: the scene is low-poly, one directional light, no shadows, no
  post-processing by default.  The expensive items are the mirror camera and the content
  decoding at load; the simulation itself is cheap integer math.  Targets: 60 fps at 1080p on the
  reference machine at render scale 1.0, â‰¤ 16.6 ms frame, no per-frame allocations in the sim or
  the HUD.

---

## 6. Input: New Input System, sampled at the simulation step

**Decision D3: the input *sampling rule* is Tier A; the mapping is Tier B.**

The original samples the keyboard/mouse once per game frame and latches a button bitmap:

* bit 0 = throttle (Space), bit 1 = fire (Alt), bit 2 = weapon select (Ctrl);
* the arrow keys drive a **sticky analogue stick** at `[0x54420]`/`[0x54422]`/`[0x54424]`; the
  value ramps while held and decays on release (measured, not assumed);
* the countdown gates throttle and attitude;
* the menus use the mouse cursor and the list widget's hit test.

The Unity side:

* **one `InputActionAsset`** — `Assets/Resources/InputSystem_Actions.inputactions`, action map
  **`Race`** — holds the whole mapping, so a control is changed in the asset's window (or by an
  override at run time) and never in code.  The defaults are the original's own keys:

  | action | default | the original |
  |---|---|---|
  | `Throttle` | Space (+ gamepad south) | button bit 0 |
  | `Fire` | Left Alt (+ west) | bit 1 |
  | `SelectWeapon` | Left Ctrl (+ north) | bit 2 |
  | `Yaw` | Right/Left arrows (+ left stick X) | the sticky stick at `0x54420` |
  | `Pitch` | Up/Down arrows (+ left stick Y) | `0x54422` |
  | `Roll` | E/Q (+ right stick X) | **not the original's**: the craft banks with the turn, so this axis belongs to the port's own vehicle model and is free to be rebound |
  | `Pause` | Escape (+ start) | - |
  | `Point` / `Click` / `MouseDelta` | the mouse | the menus' cursor and buttons |
  | `ViewCockpit`..`ViewExternal`, `P2ViewCockpit`..`P2ViewExternal` | F1..F5 and F6..F10 | the view table's own key columns (`0x42CAB`, scan codes `0x3B..0x3F` and `0x40..0x44`): `0x43EA3` polls them out of the guest's key table, so a press is a key tap (`slip_tap_key`) and the machine selects the view |

  The template's `UI` map stays in the same asset (`InputTests` checks it); the screens poll the
  devices directly rather than using it.
* `InputRouter` loads the asset (`Resources.Load`, so it needs no scene wiring and ships in the
  build) and looks every action up **by name**; `InputRouter.ActionNames` lists them and
  `InputTests` fails if the asset loses one, so a rename cannot silently unbind a control.  The
  race's two binding records (`ConfigurationSettings.controls1`/`controls2`, `ControlBinding`)
  now drive `Sample`/`SampleSecond`: keyboard scan codes, up to two Gamepad/Joystick devices,
  mouse scheme, and Reverse Accelerator's bit-0 XOR; the asset continues to supply Roll, Pause,
  the mouse pointer/delta and the view keys.
* `InputRouter` latches the action state **once per simulation tick** (not per render frame) and
  writes the same bit values and axis targets the original reads; a render frame that runs two
  ticks applies the same latch to both.  `RaceSession.ControlsOf` turns the sample's held
  buttons into the `MachineControls` bits the original's key table is sampled into;
* `InputRouter` applies the original's `FUN_00059A05` keyboard-axis ramp (step
  `min(delta_scale << 2, 0x4000)` toward ±0x4000, decay to 0 on release) with the step's
  `DeltaScale`; gamepad sticks are mapped to the two original joystick ports (the first two
  `Gamepad`/`Joystick` devices, with `JoystickCalibration` normalizing observed ranges, as modern
  devices are calibrated by the OS);
* **the machine's controls (2026-12-21)**: `MachineHost.ApplyConfigurationWords` writes the two
  binding records into guest RAM (0x492BA / 0x492CA) from the session's effective bindings
  (`ControlBinding.MachineRecord`: each binding keeps its own scheme - Keyboard, Joystick 1/2 or
  Mouse; the seven key words are always the scan codes the plugin presses, arrows + Space/Alt/Ctrl
  for player 1 and O/P/Q/A + M/X/Z for player 2).  The **keyboard scheme** puts its direction keys
  into the guest key table and the guest itself ramps them with `FUN_00059A05`; no direction keys
  are sent for a joystick or mouse scheme.  The **joystick schemes** read the gameport at port
  0x201: `RaceSession.SendAxes` hands the analog sample to `slip_set_axes`, the plugin sets the
  gameport's axis timers (`runtime32.c`, `gameport_set_stick`: `REST` reads at centre, 0..2*REST
  over the travel) and `gameport_calibrate` writes the guest's calibration block at 0x1FBE8
  (centre `REST+1`, ranges ±REST, both flags set), so the guest's own joystick branch
  (`FUN_00059904` -> `FUN_000207BD`) normalises the counted reads straight back to the stick value:
  proportional, with only the original's 0x400 deadzone and no ramp.  The **mouse scheme** keeps
  scheme 3: the guest's own branch (`0x5999C..0x599E3`) drains the motion counters
  `[0x1FBC8]`/`[0x1FBCA]` (which `FUN_00020068` accumulates from `INT 33h 0Bh`) and moves the axes
  by `dx << 5` / `dy << 6`, clamped to ±0x4000, with no ramp and the deflection held;
  `InputRouter` accumulates `Mouse.current.delta` per host frame, inverts Y (the port's one
  mouse preference) and drains it once per mouse-scheme sample at the original's count scale,
  `RaceSession.FeedMouseMotion` adds the counts into the guest counters while the machine is
  parked (all steps between two race frames accumulate, as `FUN_00020068` adds timer ticks), and
  `OriginalMouseAxis` applies the same formula on the trace/transcribed path.  The Mouse scheme
  only samples while `RaceSession.PlayerInControl` holds (a live race past its countdown, not
  paused, not in a menu, not attract/AI/replay): `InputRouter.MouseControlActive` gates both
  accumulation and sampling so pointer motion in the pause/options screens cannot steer, and on
  entering control the host and parked guest mouse axes/counters are cleared so countdown or menu
  motion cannot veer the start.  While the race runs `RaceSession` hides and locks the OS pointer
  and releases it for the pause popup, Configuration and results.  See
  `docs/formats/configuration.md`;
* **rebinding**: the Configuration screen's Controls / Player Controls dialogs transcribe the
  original key-code table and records into `slipstream-config.json`; `InputRouter.Rebind` /
  `SaveOverrides` / `ResetOverrides` / `Describe` remain available for the Input System action
  asset's own overrides;
* menus and dialogs poll the Input System devices directly - `Mouse.current`, `Keyboard.current`
  and `Gamepad.current` (see the gamepad front end below) - because the original's screens
  hit-test a 320x200 pointer rather than EventSystem widgets; the template's `UI` map stays in the
  asset unused.
* **gamepad front end**: the whole UI can be driven with a gamepad.  `GamepadUi`
  (`Assets/Scripts/Game/GamepadUi.cs`) takes one navigation step from the d-pad or the left
  stick (a press is one step; a held direction repeats after 0.4 s every 0.12 s); South, West
  or North are the confirm press (`ConfirmButtonPressed` - the same select the mouse click or
  Enter is) and **East is the Escape key** (`BackButtonPressed`): it does on every screen what
  key 1 (0x01) does there - back from Race Type / Two Players to the parent menu, cancel the
  showroom / vehicle panel / track list / garage, leave a configuration sub-panel or dialog
  (`ConfigurationScreen.Cancel`), Cancel on the Saved Game load screen, Skip the track
  introduction / preview, Close the race pause popup (row 1, Continue Race), Continue on the
  race results (0x5AB28's key 1), Save Game on the Championship positions (0x5623E's key 1),
  and dismiss the content boot message.  Only added, enabled `Gamepad` devices are read
  (`Gamepad.all`), so a stale disabled device cannot shadow the working pad.  `MenuController`,
  `ConfigurationScreen`, `SaveGameScreen`, `BestDriversScreen`, `ChampionshipStandingsScreen`,
  `RacePauseMenu`, `RaceResults`, `VehicleScreen`, `TrackSelectScreen`, `VehicleLoadoutScreen`
  and `ContentBoot` read it and move their existing highlight state (`MenuScreen.SetHover`,
  `VehicleScreen.HoverZone`/`HoverSlot`, `TrackSelectScreen.HoveredRow`,
  `VehicleLoadoutScreen.HoveredRow`/`HoveredTile`, the configuration option list, the Saved
  Game zone, the Best Drivers box, the standings/results button, the pause row).
  `GamepadUi.Navigate` follows the on-screen order where it differs from the hit table (Best
  Drivers walks `<`, `Ok`, `>`).  The vehicle showroom keeps its three horizontal rows
  (CH_TEAM's layout, the measured `CAR<n>_FR1` rectangles in docs/formats/vehicle-select.md:
  top 10-9-5, middle 7-6-8-4, bottom 2-1-3, left to right by their x positions):
  left/right step to the craft beside the hovered one on the same row (a row's ends hold, and
  the reserved craft is passed over); up/down move to the row above/below and land on the
  craft of that row nearest in x.  The panel's Accept / Cancel / View are stacked, so Up/Down
  walk them and left/right stay put.  While
  `GamepadUi.Connected` is true every screen pre-selects its first option as it opens or
  changes panel/stage (the first list row, the first selectable craft and the panel's Accept,
  track row 1, the first garage row / pod row / grid tile, the first option of each
  configuration panel, slot 1 or Cancel when there is nothing to load, `<` in Best Drivers,
  Save Game / Replay, Continue Race), so the highlight is visible before any button is pressed.
  `UiHighlightBox` (`Assets/Scripts/Game/UiHighlightBox.cs`) marks the
  highlighted option with one semi-transparent `#fea700` box (`GamepadUi.HighlightColour`, alpha
  `0x80`), built on demand as a child of the option's own rect and inserted just before its label,
  so it draws above the button graphic and below the text (the row bitmap, the frame's body and
  edges, the slot pictures, the garage's row frames or tile cell, the track row, the portrait).
  The vehicle showroom is the exception: instead of a highlight box, `arrow.png` is drawn above
  the hovered craft (centred over it, with the arrow's bottom edge at the craft's top) and bobs up
  and down by `VehicleScreen.ArrowBobAmplitude` with a `VehicleScreen.ArrowBobPeriod` loop; it is
  hidden outside the showroom, and the panel's Accept / Cancel / View are marked by their own lit
  button pictures.
  A pointer that is resting does not clear the pad's highlight; moving or clicking the mouse takes
  the hover back.  The Saved Game name entry is fully gamepad-driven: it opens pre-filled with
  `SaveGameScreen.DefaultNamePrefix` + the slot number ("Save1".."Save6") instead of the
  original's empty field (so a save needs no typing), a select button confirms it like Enter and
  East cancels it like Escape; typing and backspace stay on the keyboard.  The Best Drivers name
  entry is also gamepad-driven (a port addition, since the original has no pad name entry):
  left/right move the caret, up/down step the character at it through empty and A..Z - the first
  slot upper case, the others lower case - a select button ends the entry like Enter and East
  exits like Escape; no highlight box is drawn because there is no list to highlight.

---

## 7. The steps

Each step is one or more sessions and has an exit criterion that can be checked without a
picture.  The order is deliberate: the contract, the content layer and the vertical slice come
before the breadth work, because they prove the pipeline end to end.

### Step 0 â€” Freeze the gameplay contract and close the oracle gaps for v1

**Why.** "Identical" is only meaningful against a complete reference.  The current union covered
1 505 of 3 829 bodies (39.3 %) when this plan was written; the garage, championship, eight tracks
and several screen families had never run.  The clock and PRNG are not in the snapshot yet.

**Work.**

* Extend `SimulationState` to v2: the 70 Hz clock (`0x12E54/0x12E58`), the frame delta
  (`0x12D6C`), the delta scale (`0x12D70`), `1000/delta` (`0x12D68`), and the PRNG state
  (`0x24254/0x24256/0x24258`).  Update `simstate.h`, `simdiff`, the C# struct and
  `docs/sim-contract.md`.
* Extend the harness with a **tape writer**: per simulation step, the frame delta and the
  scan-code/mouse events delivered since the last step, plus the key table and the mouse state
  for diagnosis.  `SLIP_TAPE=<path>[:<every N polls>]`, paired with a snapshot at the same
  cadence.
* Close the v1 coverage gaps, in cheapest-first order: Configuration and Best Drivers, the garage
  sub-screens, the other eight track rows, a Championship race.  Add the runs to the coverage
  table and the parity matrix.
* Extract and freeze the gameplay constants: thrust table, control-surface parameters, AI
  parameters, spawn table, contact/damage rules, weapon tables, countdown timings, and the
  `MATHS.BIN` sin/asin/atan tables.  Write `docs/formats/constants.md` and a generated
  `GameplayTables.cs` whose test compares every value to a `--dump-mem` of the running game.
  Small scalar constants may live in code; the large trig tables are regenerated or hydrated from
  the user's file, never embedded in the build.
* Resolve the x87 question with a written audit.  A disassembly pass finds 27 x87 mnemonics in
  10 bodies; most are **orphan/data regions** (their bytes decode as `PUSHAD`/`POPFD`/`FADD` and
  the body is not a real function).  The real FPU code is the FPU control-word setup in
  `FUN_00021255` and the two **integer square-root helpers** `FUN_000233BD`/`FUN_00023452`, which
  have an integer fallback and an x87 fast path selected by `[0x21190]`.  The CD-archive
  `MATHS.BIN` is **required gameplay content**, not a fallback: it holds the sin/asin/atan tables
  the vehicle update and other rules call.  Extract those tables, port the integer wrappers
  (`FUN_0002317D`, `FUN_00023270`, `FUN_0002329D`, `FUN_000232CE`, `FUN_00023365`), and record
  everything in `docs/formats/constants.md`; no 80-bit emulation is expected, but the audit must
  prove that before the sim is declared integer-only.
* Record the PRNG's seeding: `FUN_0002425A` warms the generator from the BIOS tick byte at
  `0x46C`, so a parity tape must carry the seed state; gameplay runs carry it too.

**Exit criterion.** `simdiff` compares a v2 tape end to end; a deliberately broken clock/PRNG
field is named; every v1 gameplay module and track has a parity run; `constants.md` is read back
by a test.

**Artifact.** v2 contract, tape writer, coverage rows, constants table, integer-sqrt port.
**Risk.** The garage/championship screens are the largest remaining input scripts; if one refuses
to script, that module moves to v1.1 and the deviation is written down.

**Progress (2026-12-07).** The contract v2 and the tape writer are **done and proven**:
`simstate.h`/`runtime32.c`/`SimulationState.cs`/`simdiff`/`simstub` all speak v2; the 6 000 000-
poll front-end example writes `identical - 1 step(s), 22 field(s)`, and `--break frame_delta`,
`--break game_clock` and `--break rng_a` are named by `simdiff`.  The v1 `game_clock` bug (the
ISR's code bytes at `0x12E3A`) is fixed to the accumulator at `0x12E54:0x12E58`.  `SLIP_TAPE`
records 60 steps of delta plus the `Enter` make/break and the mouse move/down/up events at the
expected steps.

The rest of Step 0 is **done** (same day):

* **`MATHS.BIN` and the integer trig are frozen** - [docs/formats/constants.md](formats/constants.md)
  Â§1-2.  The three tables are `floor()` of a documented formula (all 20 483 entries verified, and
  the whole 40 972-byte file rebuilt byte for byte), the five wrappers and the two `floor(sqrt)`
  helpers are ported as [IntegerMath.cs](../../Slipstream%205000/Assets/Scripts/Sim/IntegerMath.cs)
  over hydrated tables
  ([GameplayTables.cs](../../Slipstream%205000/Assets/Scripts/Sim/GameplayTables.cs)), and
  [tools/gameplaytests](../../tools/gameplaytests/Program.cs) proves the generator, the wrappers
  (against the mathematical definition and exact quadrant vectors), the square roots (against
  `BigInteger`), and reads every scalar back out of the doc.  The vehicle/track parameter tables
  are content: their *layout* is frozen and
  [GameplayData](../../Slipstream%205000/Assets/Scripts/Sim/GameplayConstants.cs) hydrates the
  values from the extracted executable, checking the pointers.
* **The x87 audit is written** - [docs/formats/x87-audit.md](formats/x87-audit.md).  46 x87 opcode
  sites: 18 in three real bodies (the control-word probe and the two truncating integer square
  roots), 28 in data regions neither the program nor any run enters.  The model reports no maths
  coprocessor, so the corpus never executes one of them; both square-root paths are
  `floor(sqrt)` for the values the game passes.  The simulation is integer-only.
* **The v1 coverage gaps: closed for the tracks and the modes** - the garage's three sub-screens, the
  Best Drivers and Configuration top-level screens, the Championship front end, the **countdown
  state machine** (`0x57A79`, never entered before), **all ten tracks** and **all three modes**
  (Practice `0x11` with no countdown, Single Race `0x12`, Championship `0x13`) are now run and at
  parity; the union is **1591 of 3829 bodies (41.6 %)**.  The ten Choose Track rows were
  the puzzle: the confirm at `0x5B1AD` requires the row under the mouse to *equal* `[0x54008]`,
  which holds `1` while the list is up (the same address the boot path uses for the `AllowedTrack`
  config entry, but it is a shared scratch word - adding `AllowedTrack=5` to `CONFIG.INI` does not
  change what the list sees), so with the shipped configuration only row 1 can ever be confirmed.
  Opening the gate
  with the harness input `SLIP_POKE=1b00000:0x54008:4:<row>` (both builds, so parity stands) makes
  the ten rows return `6,1,7,8,4,9,5,2,3,10` - a permutation, so every v1 track is loaded and
  raced.  The table, the gate and the geometry are in
  [tools/README.md](../tools/README.md) "Step 0: the v1 gaps".  **Not closed**: the Championship
  cutscene and countdown play (the countdown `0x57A79` runs) and then the run spins forever in
  `FUN_0004B41F` - `while (FUN_000114BC() == 0)`, a pump that wants one of the 32 slots at `0x70D28`
  to go busy and never gets one - so the *series* (rounds, standings, the field) is uncovered; the
  championship **race** itself is covered by forcing the mode word (`es_champr`, at parity).  The
  Configuration screen's Controls / Detailed / Difficulty panels were never reached - Configuration
  opens onto a panel titled *Sound* whose four rows toggle (that panel is covered), but the screen
  shows one panel at a time and no tab or arrow control was found.  Those stay v1.1 with the
  deviation recorded, as this step's risk note allows.

**Step 0 status: done, with those two recorded deviations.**  Both are carried forward by name: the
championship *series* has to be cracked before Step 5 (it needs the rule behind the `0x4B41F` wait,
and the evidence so far is in [tools/README.md](../tools/README.md)), and the Configuration panels
before Step 6.  Everything the simulation itself needs - the three modes, the garage, all ten tracks,
the constants and the trig - has a parity run and a written contract.


### Step 1 â€” Unity skeleton, headless runner

**Why.** The sim must be developable and testable without the Editor, and the Editor must not
become the only place where the game runs.

**Work.**

* Create the four asmdefs; set `noEngineReferences` on `Slipstream.Content` and `Slipstream.Sim`.
* Add `com.unity.test-framework` to `Packages/manifest.json` if the CLI's `unity test` needs it
  (Addressables is added only if the later async layer becomes necessary).
* Move `SimulationState` into `Slipstream.Sim`; keep the `tools/simstub` link working.
* `tools/simrun` (plain .NET): reads a tape + content cache, runs the sim, writes `.simrec`.
  `dotnet test` for the clock, fixed-point helpers, the integer sqrt and the snapshot writer.
* `SimulationRunner` MonoBehaviour: ticks â†’ steps â†’ snapshot ring â†’ interpolation.
* Input System actions asset and `InputRouter`; one sample per tick.
* Scenes `00_Boot`, `10_FrontEnd`, `20_Race`, `90_ContentSetup`; a bootstrap that survives scene
  loads.  Build them from an editor script checked into `Slipstream.Editor` and drive the work
  through the `unity` CLI (`open`, `recompile`, `test`, `build`, `command script eval`); do not
  hand-edit scene or prefab YAML.
* ~~CI: `dotnet test` + a small `simdiff` matrix on every commit; Unity EditMode/PlayMode tests via
  `unity test` nightly (the Editor is slow to boot).~~  Dropped on 2026-12-07: the suites are run
  locally before every commit (see the Step 1 progress note below); a hosted runner has neither
  `res/`, `build32/` nor a licensed Editor, so it could only check a weaker subset.

**Exit criterion.** A 70 Hz clock test reproduces the original's 14/15 ms delta sequence; a
10-second tape of the front end and of a parked race produces identical `.simrec` files from
`simrun` and from the oracle; `unity recompile` is clean.

**Artifact.** Assemblies, simrun, scenes.
**Risk.** Low.  The one trap is letting a `UnityEngine` type leak into the sim; the asmdef makes
that a compile error.

**Progress (2026-12-07).** The skeleton exists and `unity recompile` is **clean**:

* **Four assemblies** - `Slipstream.Sim` and `Slipstream.Content` both set `noEngineReferences`
  (the sim cannot see UnityEngine, and that is a compile error, not a habit), `Slipstream.Game`
  references them plus `Unity.InputSystem`, `Slipstream.Editor` is Editor-only.  `Slipstream.Tests`
  is the EditMode suite.  `SimulationState` moved under `Slipstream.Sim` and the tools still link
  the same files, so the code that ships and the code that is proven are one source.
* **The time base is frozen and proven** - [docs/formats/clock.md](formats/clock.md) and
  [SimulationClock.cs](../../Slipstream%205000/Assets/Scripts/Sim/SimulationClock.cs).  The ISR
  model (`lo += 0x49240000`, `ms += 14 + carry`) reproduces **697 of 697** clock accumulators of a
  10-second front-end run exactly, both dwords, and all 697 recorded frame deltas obey
  `delta_scale = ((delta >> 2) << 16) / 1000` and `1000 / delta`.  The 14/15 and 28/29 sequences are
  unit tests; the accumulator's first real value `0x1C92480000` is the anchor.
* **`tools/simrun`** (plain .NET): `--check <tape>` re-derives every step's derived values from the
  tape (691/691 in the reference tape), `--verify <tape> <simrec>` replays the model against a
  recorded stream, and `<tape> <out.simrec>` writes a state stream.
* **`tools/simtests`** (`dotnet test`, 28 tests) runs the clock, the tape, the integer square roots
  and the state writer with no Unity assemblies at all - which is also the proof that the Sim layer
  is engine-free.
* **`SimulationRunner`** drives one original frame per step from a real-time accumulator, keeps an
  eight-frame ring for interpolation and can never feed the render state back (D1);
  **`InputRouter`** builds its action map in code and takes exactly one sample per step;
  **`GameBootstrap`** survives scene loads.  The scenes (`00_Boot`, `10_FrontEnd`, `11_Menus`,
  `20_Race`, `90_ContentSetup` and the preview scenes) are ordinary assets - edited in the Editor and
  committed with everything else - and registered in the build settings.  Nothing generates them: the
  code that once rebuilt them from script is gone, so a scene is exactly what the Editor saved.
* **No CI** (deliberate, 2026-12-07).  A GitHub Actions workflow existed from Step 1 and was
  removed: it could only run the host half of the suites, without `res/`, `build32/` or an Editor,
  so it was strictly weaker than the local gate below and its skips hid a broken step for weeks.
  **The gate is local**, run before every commit:
  `dotnet test tools/simtests` (28), `dotnet test tools/contenttests` (68),
  `dotnet run --project tools/gameplaytests` (17), `unity recompile`, EditMode and PlayMode.
  The one thing CI did check - that a fresh clone with none of the ignored files still builds and
  passes - is reproduced by cloning into a temp directory and running the same commands.
* **It builds and it runs.**  `unity build ... --target StandaloneWindows64` produces
  `build\Slipstream.exe` (the licensing chatter in the Editor log is the only error line), the
  EditMode suite passes 4/4 and the PlayMode suite 1/1 - the latter drives the runner through a
  real play loop and checks it steps whole frames rather than render frames.

**Exit criterion status.** The clock test is **met** (14/15 and 28/29, and the accumulator matches
the recorded values exactly); `unity recompile` is **met**; the EditMode (4) and PlayMode (1) suites
pass and a standalone player builds.  The last
clause - "a 10-second tape of the front end and of a parked race produces identical `.simrec` files
from `simrun` and from the oracle" - is **not met yet and cannot be**: it needs the rule layer
(Steps 3-4).  What is met today is its time half, `simrun --verify`: the clock field of the stream
is reproduced exactly (697/697) and the delta fields obey the rules; the memory-image fields are
still zero.  That is the gate to close when the first real rule lands.

### Step 2 â€” Content pipeline: extraction, decoders, hydration, build audit

**Why.** This is the largest unknown and it gates every visual.  It must be spiked before the
world work, not after.

**Work.**

* `.RES` reader in `Slipstream.Content` (the format is already proven in
  [res-container.md](formats/res-container.md)); structural validation of a user-supplied file.
* Decode the **Tier A** data first: `.TRD`/`.TRC` (already documented in
  [track.md](formats/track.md)), the driver/entity record layouts
  ([records.md](formats/records.md)), and **`MATHS.BIN`** (the sin/asin/atan tables the gameplay
  calls; see Â§10).
* Decode the **Tier B** formats with the oracle watching the loaders: `.SHP` (meshes), `.MAT`
  (materials), `.SPR`/`.ST0`/`.ST1`/`.ST2`/`.ART` (sprites/backdrops), `.PAL` (palettes), `.TRK`
  (scenery), `.CAM` (camera path), `.FNT` (fonts), `.SMP` (PCM).  Each gets a byte map in
  `docs/formats/` and a reference dump (OBJ/PNG/WAV) that is checked against the values the
  renderer reads, not against a screenshot.
* **Build the simpler content mechanism first**: a plain ID registry + hydration components with
  editor-only `AssetReference` fields.  It has fewer moving parts and the build audit can prove
  the exclusion.  Leave the component API shaped so Addressables can be added later as an async
  loading/lifetime layer (a custom `ResourceProvider` with `Include in Build = false`) without
  rewriting scenes; only add `com.unity.addressables` if that becomes necessary.
* Deterministic GUIDs for imported assets; the content wizard and the manifest.
* First-run extraction + cache + progress UI, including the source picker: a folder, a mounted
  CD, or an ISO 9660 image (a minimal root-directory reader is enough to find `SLIPCD.RES`; the
  user can also mount/copy the CD).
* Build audit test (Â§3.5).
* A track/ship viewer Editor window that loads a track from the archive and renders it with the
  hydration components, so the decoders can be debugged visually while the state stays the
  evidence.

**Exit criterion.** The Editor shows a real ship and a real track from the user's files; a player
build of the same scene contains **zero** original assets (the audit passes) and renders the same
ship/track from the extracted cache; `.RES`/`.TRD`/`.TRC` round-trip a byte-identical dump.

**Artifact.** Readers, importers, hydrators, wizard, audit, format docs.
**Risk.** **High.** The mesh/sprite/material formats are the least understood part of the
program.  Schedule the decoders against the oracle's loader functions, and accept that some
presentation assets (`.TRK` scenery, `.CAM`, `.ANN`) may ship as "not decoded" in v1 if the
geometry already looks right without them.

**Progress (2026-12-07): the first slice is done and green; the decoders are next.**

The design of record is [content-pipeline.md](content-pipeline.md) - the two decisions a later
session cannot cheaply undo are stated there first: **the cache is a directory tree outside the
project, keyed by the archive's SHA-256 and described by a line-based manifest**, and **the registry
is a plain `ContentId` -> entry map with an async-shaped store, not Addressables**.

* **Tier A readers, engine-free, in `Slipstream.Content`** -
  [ResArchive.cs](../../Slipstream%205000/Assets/Scripts/Content/ResArchive.cs) (the `.RES`
  container over a stream plus a base offset, so an ISO extent reads like a file),
  [TrackData.cs](../../Slipstream%205000/Assets/Scripts/Content/TrackData.cs) (slot graph, the
  proven walk, the box table), [RaceRecords.cs](../../Slipstream%205000/Assets/Scripts/Content/RaceRecords.cs)
  (0x4E/0xAE layouts) and [Iso9660.cs](../../Slipstream%205000/Assets/Scripts/Content/Iso9660.cs).
  Every reader returns a `ContentResult` with a named `ContentError` and the offending path and
  entry; nothing throws on user data.  MATHS.BIN keeps its one parser in `Sim`
  (`GameplayTables.TryFromMathsBin`).
* **What the real archives prove** - `SLIPCD.RES` has 2 448 entries, its directory at `0x37FD8DC`,
  a flat payload ending exactly there, and `MATHS   .BIN` (40 972 bytes at `0xDD1806`) equal to
  `GameplayTables.Generate().ToMathsBin()` byte for byte; all four archives parse; the C# walk
  reproduces the 59-slot NORWAY route recorded from the running game and CAN ends at `0x10CE`.
  Two byte-map corrections came out of the work: slot types run to 31, and HAWAII's `.TRC` header
  word is `0x2EEA` (recorded, not gated, because its boxes parse identically).
* **Source picker** - [ContentSource.cs](../../Slipstream%205000/Assets/Scripts/Content/ContentSource.cs):
  a folder (GOG install, mounted CD, extracted CD), a single `.RES`, an ISO 9660 image, or a loose
  MATHS.BIN, with `SLIPCD.RES` first because it is the only archive with MATHS.BIN.
* **Cache** - [ContentCache.cs](../../Slipstream%205000/Assets/Scripts/Content/ContentCache.cs):
  `%LOCALAPPDATA%\Slipstream 5000\content` by default, `SLIP_CONTENT` overrides the root,
  `<first 16 hex of the archive's SHA-256>/manifest.txt` plus `entries/`.  It extracts the 61
  required Tier A entries and the per-track `.ANN` annotations (ten PREV plus the twenty INT/IN1
  scripts; the archive's remaining `.ANN` entries are optional), reports progress, fails with
  `MissingEntry` before writing anything, is a no-op on a second run and repairs a truncated entry.
  The Editor drives it
  through `Slipstream.Editor.ContentSetup` (menu item and a scriptable `Extract`).
* **Registry and hydration skeleton** - `ContentId` (lowercase canonical string, deterministic
  GUID from `SHA-256("slipstream:" + id)`), `ContentRegistry` over **every** entry,
  `ContentStore` with `ReadAsync` on the interface, `ContentSettings` (a ScriptableObject holding
  two paths and no bytes), `ContentRuntime`, and `ContentHydrator` whose editor reference is a GUID
  **string** (no `AssetReference`: Addressables is not installed, and a string cannot create a
  dependency).
* **Build audit** - [BuildAudit.cs](../../Slipstream%205000/Assets/Scripts/Editor/BuildAudit.cs),
  an EditMode test that fails on the offending path.  It is clean on this repository (every tracked
  file, every file under `Assets/` - the baked tree included when it exists - and the built player's
  data) and it *fires*: a copied `SLIPMIN.RES` in `Assets/` is caught by
  its extension, the same bytes renamed to `disguised.bin` by the structural `.RES` test, and a copy
  in `build/Slipstream_Data` as `player-data-archive`.
* **Tests** - `tools/contenttests` (`dotnet test`, no Unity assemblies - which is also the proof that
  `Content` is engine-free), the EditMode suite, and the unchanged `tools/simtests` (28) and
  `tools/gameplaytests` (17).  All of them are run locally (see the Step 1 note: there is no CI).

**What is left in Step 2** is the rest of Tier B: the decoders (plan in
[formats/tier-b-plan.md](formats/tier-b-plan.md)), the concrete hydrators they feed, and the
track/ship viewer window.  (2026-12-08: the decoders are done and the track is baked - see the last
progress block, and the exit criterion below is met.)

**Progress (2026-12-07, second slice): `.PAL`, `.SHP` and `.MAT` are decoded; a real ship is in the
Editor.**

* **`.PAL`** - proved earlier against the game's own palette buffers ([formats/pal.md](formats/pal.md)).
* **`.SHP`** is decoded end to end ([formats/shp.md](formats/shp.md)).  The header's `+0x10` word
  starts a `u16` count and `count` six-byte `i16 x,y,z` positions in 1/64 world units; a face is a
  12-byte header (flags, a 1/16384 face normal, the material index) and `n` records of a `u16` pool
  index plus an optional 1/16384 normal (bit 14) and texture coordinate (bit 15).  Two independent
  proofs: the `+0x20` words are the pool's bounds times `2^(+0x02)` on **all 280 entries** (1 680 of
  1 681 fields exact), and in an attract race the renderer reads the pool count (pc `0x26242`) and
  every vertex with the six-byte stride (pc `0x1DD7C`), with the ten ships' in-RAM copies equal to the
  decode vertex for vertex (`ShpTests.DecodedShipEqualsTheGuestDump`, 10 ships, 9290 vertices).
* **`.MAT`** is decoded ([formats/mat.md](formats/mat.md)): `u16 count`, `u16 version` (1), `count`
  46-byte records; the loader `FUN_00018D0F` builds 0x54-byte runtime entries and the dumped NORWAY
  table matches the decode field for field on all 50 materials, including the green shade
  `(R + clamp(G-R)) - (2^shift - 1)`.
* **The ship in the Editor** - `ShpMeshBuilder` + `ShipMeshHydrator` (a `ContentHydrator`) build a
  `Mesh` from `racer0.shp` with one submesh per material name (866 corners, 9 slots), resolve the names
  against `cars.mat` and sample the `norway.pal` LUT through `Slipstream/PaletteLit`.  The scene is
  `Assets/Scenes/30_ShipPreview.unity`, rendered by `Slipstream.Editor.ShipPreview.Render`;
  `Slipstream.Tests.ShpMeshTests` checks the mesh and the LUT.
* **The baked asset layer** - [asset-pipeline.md](asset-pipeline.md).  `ContentBaker` writes the ship
  and screen data as real assets under the git-ignored `Assets/Generated/`: 280 `Mesh` assets, 10
  palette LUTs, 40 materials, 143 ship prefabs and 886 sprites (a `Sprite` and its texture each),
  each with the GUID derived from its content id (so a committed scene reconnects on any machine).
  `30_ShipPreview.unity` instantiates the baked prefab and `31_UiPreview.unity` is a normal
  `Canvas` whose `Image` holds the baked `GREMLOGO` Sprite; `ContentBuildStripper`
  (`IProcessSceneWithReport`) nulls exactly those
  references inside every packed scene.  Measured: the strip logs `30_ShipPreview - 10 baked
  reference(s)` and `31_UiPreview - 4` (the screen texture, the two baked fonts and their materials),
  and the build report lists **693 packed assets over the build scenes, 0 from `Assets/Generated/`**.
  The packed UI scene was checked byte-wise: it holds the hydrators' ids, the preview text and no font
  asset at all.  Players built from the stripped scenes and pointed at the user's copy with
  `SLIP_CONTENT_SOURCE` log
  `RACER0.SHP -> 866 vertices, 9 material slots (REDMETAL x119 @119, â€¦)` and
  `GREMLOGO.SPR -> 320x200 Image sprite (own palette)` - the geometry, materials, palette indices
  and pixels the Editor shows.  The palette shader moved into `Game/Rendering/Resources/` because the
  stripped materials no longer reference it and the first stripped build reported it missing.
* **`.SPR` sprites** - [formats/spr.md](formats/spr.md): 16-byte header (`u16` width, `u16` height, six
  more words), `width*height` uncompressed palette indices, and an embedded palette in 58 of the 886
  files.  The decode is proved against the game itself: at poll 1 000 000 the mode 13h page at
  `0xA0000` equals `GREMLOGO.SPR`'s pixel block **64 000 of 64 000 bytes**.  `SpriteTexture` +
  `SpriteHydrator` put it on an `Image`/`RawImage`/`SpriteRenderer`, and `SpriteTests` replays the
  arithmetic, the framebuffer comparison and the rejections.  The transparent index (`+0x08`, 214 of
  886) is proved and used as alpha; all 886 entries bake as a real `Sprite` plus its texture - see
  **Sprite completion**.
* **`.ST0`/`.ST1`/`.ST2` localisation** - [formats/st.md](formats/st.md).  They are text, not screens:
  52 screens each in English/French/German as a chain of `char tag[4]`, `u16 length` and
  NUL-terminated **CP437** text closed by `FF FF FF FF`.  The chain is exact in all 156 entries, the
  three languages of a screen carry identical tag keys (a language switch is a lookup), and the French
  `MOD1` pins the code page: `90 63 72 61 6e 20 64 69 76 69 82` decodes to `Ã‰cran divisÃ©`.
  `StringTableFile` + `Cp437` (a built-in table - only the host can register the code-page provider)
  are engine-free; `.FNT` is what the strings still need to be drawn.
* **`.FNT` fonts** - [formats/fnt.md](formats/fnt.md).  `"FONT"`, a cell width and height, the first
  and last character code, a per-character table of `{record offset, advance}` and the glyphs as
  `w*h` bytes with one **8-bit palette index per pixel** (`0` transparent) - not 1-bit masks, which is
  what made every earlier packing guess fail.  The blitter `FUN_00032a14` reads exactly those fields
  (and `FUN_00032b94` is the same routine with the colour patched into its own code), and a
  `GUEST_WATCH_READ` over `MENUFONT` at the main menu logs the record offsets of **"One Player"** in
  order, 234 bytes per glyph.  `FontFile` is engine-free; `FontTests` pins the archive's 18 cells, that
  offset sequence, the letter shapes and the rejections.
* **Text on a Canvas (TextMeshPro)** - a decoded `.FNT` becomes a **complete** TMP *bitmap* font asset
  (`AtlasPopulationMode.Static`, `GlyphRenderMode.RASTER`, `Slipstream/TMP Bitmap Palette`, an RGBA
  atlas, the atlas as a sub-asset) with one glyph per character code: the cell as the glyph rect and
  the `.FNT` table's own advance, so layout is the original's.  A glyph byte is a *palette index* -
  the blitter at `0x32A92` stores it straight into the framebuffer - so the bake resolves it through
  the palette of the screen the text sits on (`FontPaletteTable`: `menufont.fnt` -> `mainmenu.spr`),
  which is what gives the letters their white face, slate shadow and light-blue highlight instead of a
  flat tint; TMP's own bitmap shader keeps only the atlas alpha, hence the custom shader.  It is put on
  a `TextMeshProUGUI` exactly like an imported font - previews, alignment, wrapping - which is
  what makes the screens authorable in the Editor.  The strip removes it whole (the folder rule, no
  exception), so in a player `TmpFontHydrator` rebuilds table *and* atlas from the user's `.FNT` with
  the same builder the bake uses.  The string comes from a `.ST` tag (`mainmenu.st0` / `OPT1` = "One
  Player"), with the English caption written into the scene as preview text so a screen is never
  blank; the probe logged `TmpFontHydrator: MENUFONT.FNT -> 320x120 atlas on MENUFONT.FNT TMP`.
  **Two ink paths**, because the original has two blitters: `FUN_00032A14` copies the glyph byte (a
  palette index) straight into the framebuffer - that is the index path, so the atlas keeps the
  resolved colours - while the variant `FUN_00032B94` fills the mask with **one** colour patched into
  its own code (the vehicle screen's title `0x90`, its slot labels `0xFF`).  A solid-ink line is built
  with `TmpFontHydrator.SolidInk` (white atlas) and the ink colour as the label's tint, which is the
  same result and keeps TMP's per-label colour (`ScreenText.Create(..., solidInk: true)`).
* **`.ART` model assemblies** (2026-12-08) - [formats/art.md](formats/art.md).  Not artwork: a 0x58-byte header
  and a tree of fixed `0x1CC`-byte nodes.  A node carries a `char[4]` tag stored **back to front**
  (`niam` = `main`), the first sub-part at `+0x04` and the next one at the same level at `+0x08` (a
  list of two or more is closed by pointing the last node back at the first - that is the `CMP
  EBX,EBP` guard at `0x1207E`), a class word, a position, two 8-slot banks of 12-byte `.SHP` names,
  two 4-slot banks of names *with* a position, and a tail of `{char tag[4]; i32 x, y, z}` mount
  records (`lasl`/`lasr`/`weap`/`head`/`smok`).  Proved by the game's three passes over exactly those
  offsets (`FUN_00011FCC` load, `FUN_00011808` record build, `FUN_000120AC` release), by the node
  sizes tiling all eleven entries exactly to EOF, by **all 253 names resolving** to archive entries,
  and by the eleven in-RAM copies in an attract race (`RACER0` `0x8BEC18`, 0 differing bytes).
  `ArtFile` is engine-free; `ArtTests` pins the measured trees of `RACER0`/`RACER8`/`DRONE`, the
  totals (47 nodes, 253 names, 88 positioned records, 60 mounts), the mirrored mounts, the dump
  comparison and the rejections.  **What the banks are** was answered on 2026-12-12: bank 1 is the
  node's level-of-detail chain - nearest slot first, picked by `FUN_00011E2F` from the header's `+0x28`
  distances, `RACER0` falling 466, 270, 118, 66, 38, 22 triangles - bank 2 the shadow chain
  (`FUN_00011EEC`, also the chain the garage and showroom draw; see race-screen.md section 18),
  banks 3/4 the crash fragments.  The port draws bank 1's slot 0 only
  ([assemblies.md](assemblies.md), [formats/art.md](formats/art.md) "The banks are levels of detail").
* **The second executable (2026-12-08)** - `PLAYGDV.EXE`, the `.GDV` cutscene player, is an LE
  module of its own (`SLIP.BAT`: `logo.exe`, `playgdv intro.gdv`, `slipstrm 5000`); the same
  `le-image.ps1` + Ghidra pipeline builds and decompiles it, and the same harness runs it in
  **foreign-image mode** (`SLIP_ENTRY`/`SLIP_ESP`/`SLIP_EXE_PATH`/`SLIP_CMDLINE`).  Getting there
  added `0F 01`/`0F 06`/`0F 20`/`0F 22`/`9B` and a carried CR0 to the interpreter, put the DOS clock
  (`INT 21h 2Ch`) on the virtual clock, and made `INT 2Fh 1686h` / `INT 31h 0400h` agree that a DPMI
  host is present.  SLIPSTRM parity is unchanged (`--polls 12000000 --mem-hash 4000000`, identical
  hashes on both builds).  What the player does and where it stops: [formats/gdv.md](formats/gdv.md).
* **The `.GDV` cutscenes (2026-12-08)** - the container, its frame codec *and* its sound are decoded
  ([formats/gdv.md](formats/gdv.md)): an LZ77-style delta on palette indices read out of `PLAYGDV`'s
  second code object, which only became reachable when `le-image.ps1` learned the self-relative LE
  fixups (source type 8 - cross-object `CALL`s the file stores as `E8 00 00 00 00`).  `INTRO.GDV` tiles
  to the byte (341 pictures + 44 repeats of the previous one) and every payload accounts for exactly
  320Ã—180 bytes with all back-references inside the frame; `LOGO_S.GDV` is the second record layout
  (two extra bytes per record) and 320Ã—200.  `GdvFile` + `GdvVideoPlayer` play both in the Editor
  through the clip's own palette, with the interleaved audio blocks as an `AudioClip` on a plain
  `AudioSource` (`Assets/Scenes/32_CutscenePreview.unity`, or `Slipstream/Play cutscene`), the clip
  picked from a `GdvClip` enum in the inspector; `contenttests` 122 at that point (127 now).  The
  cutscene sound is accepted
  as verified by playing both clips: the interleaved blocks are the clip's own 8-bit PCM, the RMS
  through the source and the listener is 0.0915, and block size Ã— frame rate is the sample rate, so
  sound and pictures stay on one clock.  No SB16/DMA state proof is required for the cutscenes; the
  optional deeper recipe stays in [formats/gdv.md](formats/gdv.md).
* **Suites**: `tools/contenttests` 127, `tools/simtests` 28, `tools/gameplaytests` 17, `unity
  recompile` clean, EditMode 29/29 (32/32 now), PlayMode 1/1, and a player build whose data the audit still
  proves contains no original bytes (`1468 files scanned, player data scanned`).

What is left: `.SMP` (audio), then `.TRC` geometry and `.TRK`/`.CAM`/`.ANN` scenery, plus the ship
assembly built from `.ART`, the track half of the viewer, and the same bake/strip for audio as its
decoder lands.  The `.GDV` cutscenes are done: the sound is accepted by playback and needs no
machine-state audio proof.  The sprite completion slice is done (below).

### Sprite completion - done (2026-12-08)

The `.SPR` decode is proved (886 entries, [formats/spr.md](formats/spr.md)), and the export now
matches it.  The header work that mattered was solved: `+0x08` is the transparent index (`0xFFFF` =
opaque, proved in `FUN_000328e8`); `+0x04`/`+0x06` are the blitter's default screen position on its
`CX=0x7FFF` path (767 of 886 in screen); `+0x0E` matches the palette block offset; `+0x0A`/`+0x0C`
are zero and unread.

* **Reader/API** - `SpriteFile.TransparentIndex` (`-1` for `0xFFFF`), `DefaultX`/`DefaultY` and
  `PaletteOffset`; `HeaderWords` keeps the unproved bits.  `SpriteTests` pins the transparent pixel
  counts (`AMACLD1A` 2 126/5 187 = index 0, `CONS_TH1` 715/2 496 = `0x90`, `SMKBLK1` 795/2 304 =
  `0xFF`) and the opaque `GREMLOGO`.
* **All 886, as real sprites** - `ContentBaker` bakes every `.SPR` as `Sprites/<id>.asset` (a `Sprite`
  with a top-left pivot) plus `Sprites/<id>.texture.asset` (RGBA32 with alpha from `+0x08`), each with
  its deterministic GUID.  The 58 that carry a palette bake directly; the 828 that draw over a screen
  resolve through `SpritePaletteTable` (`BESTF*` -> `BESTBACK`, `DRIVER0A` -> `DRIVER0`, track
  prefixes -> the track `.PAL`) and the nearest preceding screen palette, with `norway.pal` as the
  generic-effect default.  `SpriteHydrator.paletteId` (a `.PAL` or a `.SPR`'s embedded palette)
  selects the track/menu palette at runtime.  The indexed texture + LUT material remains an
  optimisation for palette swaps that avoid a texture rebuild.
* **UGUI and world** - `31_UiPreview.unity` now uses an `Image` with the baked `GREMLOGO` Sprite;
  `33_SpritePreview.unity` shows a transparent `SMKBLK1` on a world `SpriteRenderer` over the camera
  background.  `SpriteHydrator` rebuilds for `Image`, `RawImage` and `SpriteRenderer`, and the strip
  nulls the sprite exactly like a mesh.  A `.MAT` texture name that points at a `.SPR` is the
  mesh-texture path, not a `Sprite`; that stays with `PaletteLit` and the material work.
* **Verified** - a full bake reports `280 meshes, 10 palettes, 40 materials, 143 prefabs, 886 sprites,
  18 fonts, 980 sounds, 7 music` plus 11 assemblies; `AssetPipelineTests` checks the baked Sprite/texture GUIDs, the 320Ã—200 shape,
  the top-left pivot, the alpha count and the 886-entry manifest, and compares `blaster.smp`'s baked clip, its decode and its runtime rebuild sample by sample; the UGUI and world previews render
  in Play Mode; `contenttests` 139/139, EditMode 35/35, and the build audit stay green.

### Sound completion - done (2026-12-08)

The `.SMP` decode is proved (980 entries, [formats/smp.md](formats/smp.md)) and the export matches it.
The one open Tier B format with no reader turned out to have no header at all - raw 8-bit unsigned
PCM at the game's own 11 025 Hz - and the export has the same shape as the sprites': bake, strip,
rehydrate.

* **Reader/API** - `SoundSample.Parse` (engine-free): the entry's bytes as `Pcm`, `Length`,
  `Duration` at `GameSampleRate` (11 025, measured from the driver's `0x41` command and the game's
  own field at `0x79610`) and `ToFloatSamples()`.  `SoundSampleTests` pins the archive's arithmetic
  (980 entries, 2 439..379 315 bytes, 44 639 506 in all, every mean on 128), four decode hashes, and
  the guest-RAM proof.
* **The state proof** - the game's own in-heap copies (`BLASTER.SMP` 9 445 bytes at `0x9748b4`,
  `MINEDROP.SMP` 8 500 at `0x9844e0` in an attract race) are byte-identical to the archive entries at
  exactly the entry length.  `TheGameOwnCopyIsTheDecodedEntry` redoes the comparison from
  `build32/smp-proof/heap.bin`.
* **All 980, as real clips** - `ContentBaker` bakes every `.SMP` as `Sounds/<id>.wav` (a RIFF/WAVE
  copy: PCM, 8-bit, mono, 11 025 Hz) imported with PCM/DecompressOnLoad and the deterministic `.meta`
  GUID, so the asset *is* an `AudioClip` whose samples are the decode.  An `AudioClip` made with
  `AudioClip.Create` was tried first and rejected: Unity serialises no sample data for one (the asset
  file was ~600 bytes).
* **Runtime** - `SoundHydrator` (a `ContentHydrator` on an `AudioSource`) rebuilds the clip through the
  same `SoundClip.Build` the bake uses; the strip removes the baked clip by the folder rule like any
  other generated asset and keeps the id.
* **Verified** - the bake reports `980 sounds`; `AssetPipelineTests.TheBakedSoundEqualsTheDecodedEntry`
  compares the baked clip, the decode and the runtime rebuild sample by sample, `TheBakeExportsEverySound`
  checks the manifest count, and the strip probe now also asserts that an `AudioSource` loses its baked
  clip while the hydrator keeps `blaster.smp`.

### Assembly completion - done (2026-12-08)

The `.ART` decode was already proved ([formats/art.md](formats/art.md)); what was missing was the
ship.  `ArtAssembly` (engine-free) turns a model into placements and mounts with accumulated world
positions - **47 nodes, 253 placements, 60 mounts** over the eleven entries - and the bake now writes
`Assemblies/<id>.prefab` for each (node transforms, a `MeshFilter`/`MeshRenderer` per placed mesh, an
empty transform per mount tag), with `ShipAssemblyHydrator` rebuilding the same hierarchy in the
player from the user's archive.

* **Reader/API** - `ArtAssembly.Create` (engine-free) plus `ShipAssemblyBuilder` in `Slipstream.Game`;
  positions stay in the file's integers until Unity needs a float.
* **The two decisions** - a node's position is relative to its parent's (the data: `RACER8`'s two
  drivers are both at `(0, 205, 0)` under shields at different places), and positions are divided by
  the measured 1.199 unit factor between the `.ART` box and the body mesh's box.  Both are written
  down in [assemblies.md](assemblies.md).
* **Parity** - `AssetPipelineTests.TheBakedAssemblyEqualsTheRuntimeBuild` compares the two hierarchies
  path by path (21 placements on `RACER0`), then every local position, then the mirrored `lasl`/`lasr`
  pair; the strip probe also asserts a part mesh inside the hierarchy is removed and the model id kept.
* **Scene** - `34_AssemblyPreview.unity` shows the
  assembled `RACER0`; it instantiates the baked prefab when it exists and a bare hydrator otherwise.
* **Verified** - the bake reports `40 materials, 11 assemblies`, `contenttests` 139/139 and EditMode
  35/35 stay green, and the build audit stays clean (the prefabs live under `Assets/Generated/`, which
  the strip owns).

### Track completion - done (2026-12-08): Step 2's exit criterion is met

The last Tier B asset was the track: the `.TRC` panel payload was the one structure that kept a mesh
from being built, and it is decoded ([formats/trc-geometry.md](formats/trc-geometry.md), "the corner
payload").  With it, the Editor shows a real ship **and a real track** from the user's files.

* **The decode** - a panel's payload is `count` u16 vertex indices **followed by** `count` (i16 u,
  i16 v) pairs in 1/16384, i.e. two parallel arrays, not `count` records of `(index, u, v)`.  Read as
  records, 568 of NORWAY's 600 first words run past the pool; read as two arrays, all 4 812 wide
  panels of the ten tracks keep every index inside its own pool, every coordinate inside
  `[0, 0x4000]`, and 2 057 of the 2 375 quads are exact UV rectangles.  The panel word at `+0x0A` is
  remapped by the loader through the `.TRC` name table to the track's `.MAT` record
  ([trc-geometry.md](./formats/trc-geometry.md), "`+0x0A` is a key into the name table"): the flat/wide
  split follows the resolved record's texture field, and nine tracks' keys happen to equal their `.MAT`
  indices while HAWAII's do not.
* **The mesh** - `TrackMeshBuilder` composes a corner as `slot.origin + pool vertex` (the culling
  walker's own arithmetic, `0x3C518`), keeps the game's axes, ear-clips instead of fanning (158
  concave panels, 303 with a collinear corner) and winds each triangle with the stored normal.  One
  submesh per `.MAT` record, shaded through the track's `.PAL` like the ships.  NORWAY: 82 slots, 976
  panels, 3 852 corners, 40 material slots.
* **Bake, strip, rehydrate** - `Meshes/<track>.trd.asset` and `Tracks/<track>.trd.prefab` for all ten
  tracks (the bake now reports `290 meshes, 428 materials, 10 tracks`), with `TrackMeshHydrator`
  rebuilding the same mesh in the player; `AssetPipelineTests.TheBakedTrackEqualsTheRuntimeBuild`
  compares them and `TheBakeExportsEveryTrack` checks the manifest.
* **Scene** - `35_TrackPreview.unity` (`Slipstream.Editor.TrackPreview.Render` opens it),
  camera framed from the baked mesh's bounds, so the same code frames any of the ten tracks.
* **Still open, and said so** - `+0x09`, the flag-bit meanings, and the panel *textures* at this step
  (the `.MAT` record names a `.SPR` family with a `*`; the UVs are in the mesh, the mapping is the
  texture pass).  NEWYORK's one out-of-range panel word `0x8048` resolves to material 0 through the
  name-table remap.
* **Verified** - `contenttests` 162/162 (three new track tests), `TrackMeshTests` 3/3 (including
  "every track builds" and "every triangle turns the way its panel normal does"),
  `AssetPipelineTests` 15/15.

### Step 3 â€” Track, entities, and the vertical slice

**Why.** One complete race on one track proves the whole stack: content â†’ sim â†’ presentation â†’
input â†’ audio.

**Work.**

* Track graph: slots, boxes, the cell grid, the route walk, the spawn table, finish pair,
  `FUN_000384ED`/`FUN_00038524` containment, `FUN_00034BE0` slot query, `FUN_0003BD0D` progress.
* Entity list: `0xAE` records, handles, next/prev, allocator semantics, handler dispatch
  (`0x5047C` player, `0x42BD5` AI, `0x5C481` shot), `+0x38`/`+0x3C`.
* Driver records: `0x4E` stride, the count word at `0x54444`, the player as the last record.
* The vehicle update (`0x51B0A`), the drive dispatch (`0x512D9`), the thrust table, the sticky
  axes (`0x59904`/`0x59A05`), contacts/damage (`0x52035`), the weapon select (`0x51248`).
* Cockpit camera, ship view, track view, HUD (speed/timer/lap/weapons/damage), one weapon.
* A Practice race on Arizona (track 6) with the player craft, driven by a real tape, at parity for
  the whole run.

**Exit criterion.** A tape of Practice on Arizona (launch, countdown, drive, fire, a lap) has
**every** v2 snapshot step identical; the rendered scene shows the craft in the right slot at the
right time; the HUD values come from the snapshot, not from a parallel calculation.

**Artifact.** Vertical slice scene + test.
**Risk.** Medium.  The first place where fixed-point interpolation and presentation disagree;
keep interpolation out of the state.

### Step 3 â€” Track, entities, and the vertical slice (started 2026-12-08)

**Status, precisely.**  The *simulation* half below is transcribed from the original's functions (each
name is its address) and is what the final project keeps.  The *presentation* half of `20_Race.unity` -
the camera placement, the HUD layout and styling, the texture variant choice, the craft scale and the
model yaw - was built as a **prototype** to prove that a scene can render a measured state
stream; it is labelled as such and must be replaced by implementations read out of the original's code:

| prototype item | the code to read before it is final |
|---|---|
| the first-person camera | **read (2026-12-08)** - `FUN_00044AF6`: the camera is the world position of the model node `head` of model `main` (`FUN_00011D36`) with the craft's own rotation (`FUN_000270ED`/`FUN_00027152`).  Implemented in `RaceCamera`; the screen's start camera (mode 0, `FUN_00044B85`) is implemented too, and Chase (4, `FUN_00044DFE`) was implemented 2026-12-20 with the `FUN_00034CED` track query, damped basis and viewport jitter; Rear (5), TV (6), External (7) and Dropped (8) are implemented in `RaceCamera` |
| the HUD | **read (2026-12-08)** - `FUN_000453B8` (text and bars) and `FUN_0004429D`/`FUN_00044557` (console and gauges): every element, its asset, its colour index and its coordinate, in [race-screen.md](./race-screen.md) sections 4-6.  Implemented in `RaceHud`; the weapon display (`FUN_000521E4`) and the sight (`FUN_000522C0` -> `FUN_0005C234`, section 7.3) are in as well - `RaceSight` draws `NSIGHT` on the projection centre and the blinking `TSIGHT*` lock on the target's own pixel, with the aim scan's near and range tests |
| the cockpit dashboard | **read** - `CON<n>_TN1` bottom-anchored on the viewport and `CON<n>_BN1` at `(4, y1+1)`, `n` from `[0x543F8]`; the labels (ENGINE DAMAGE â€¦) are the sprite's own pixels, the numbers come from the record's `+0x2A`/`+0x2E` |
| the track's textures | **the four conventions settled from the data, plus the layering (2026-12-09)**: a textured panel shows its picture *untinted* (a record's three bytes are **not** a colour - they are the two ends of a shade ramp of palette indices; `FUN_0001a290`/`FUN_0001A1C8` paint a flat panel with an index inside it at a shade derived from the slot's `+0x20` light and the material's factors (`FUN_00039ACA`/`FUN_00039427`/`FUN_0001C4B6`, full slot ambient 3128/diffuse 13255; see `docs/formats/trc-geometry.md` and `TrackShading`) rather than a constant, and the mode's six-row table then draws spans with the ramp's two neighbours while two further passes in a second material (measured 15 = SDYellow) draw the road's yellow edges); the panel's V counts down from the picture's top row, so `TrackMeshBuilder.TextureCoordinate` flips it for Unity's bottom-up sampling; a sprite's transparent index is a cut-out, because the original's blitter skips those pixels; and **a record whose family holds a cut-out member always draws it** (CAN's shore: `canfl12` is the brown shore with the river as an opaque blue band, `canfl13` the same shore with that band transparent - so the water shows through wherever the shore is drawn, whatever is above or below it), decided by `TextureFamily.Resolve(registry, name, prefer)` with "the sprite names a transparent index" as the predicate - the game's own transparency rule (spr.md header `+0x08`), applied to the member we choose and to its pixels.  The layers themselves are ranked (overlays in `.MAT` record order, a covered surface *after* the layer it is cut out for) and the rank sorts the submeshes, but the coincident tie is decided by **the panel's own index in its box's panel list** - the order `FUN_00039ACA` draws a box's panels in - which every corner carries in `TEXCOORD1.x`: the track shaders subtract `index * LayerDepthBias` (world units of view depth) before projecting `SV_Depth`, so a later panel wins the depth test exactly where the file paints it later (the same material pair is ordered both ways in different boxes, so no per-material rank can do it).  **No vertex is moved**: measured, the river and the bank on it are *coincident* (both y = 16.000) in the file and in the running game alike (traced through `0x38709`), and the earlier 5 cm-per-rank lift was a divergence from the original that floated the river up to 45 cm above the canyon floor.  Reference frames of the working look live in `build32/reference/`, and `tools/compare-shots.ps1` diffs a new render against them. The panel's `+0x0A` is not a `.MAT` index: `FUN_00038b31` remaps it through the `.TRC` name table at load ([trc-geometry.md](./formats/trc-geometry.md), "`+0x0A` is a key into the name table"), which is what fixes HAWAII's volcano - 760 panels change material, box `0x32c6` panel 5's key 31 becomes `HawVolcano3B` (record 30). Still open: which family member a panel picks inside a family that holds no cut-out member (CAN's `+0x09` is 0 on every panel, so that byte is not the selector there), and the `.MAT` factor/shift shading |
| the sky and the fog | the sky is **read and implemented (2026-12-09, all ten tracks 2026-12-14)**: the ramp the draw callback fills it with - the `Sky` record's two indices, the 16 levels at `45/16` degrees, the `2 * EBP / 0x4000` band compression and the `tan^2` offsets' conversion to world elevation - in [race-screen.md](./race-screen.md) section 11 (`SkyRamp`, `RaceSky`, `PaletteSky.shader`), and the billboards over it in section 10 (`TrackSky`, `RaceClouds`).  The scene no longer creates a `Skybox/Procedural` sky.  The per-track table is read: every draw callback in the table at `0x42C18` (its own `EBP`: `0x600` on CHICAGO/CAVE/CAN/EGYPT, `0xC00` on NORWAY, `0x1200` on AMAZON/LONDON/NEWYORK, `0x1800` on HAWAII), each track's own `Sky` record found by name (144/159 everywhere but NEWYORK's flat 184, and TOKYO's, which its callback never reads), and TOKYO's callback `0x43698`, which paints palette index 1 in the viewport instead of a ramp - so `SkyRamp.ForTrack` answers for all ten and `SkyTests` holds every pair against the archive's `.MAT`/`.PAL`.  Below the horizon the same callback fills the "Ground" record's colour (`SkyRamp.GroundIndex`), which `PaletteSky.shader` paints.  The billboards are transcribed for CAN, HAWAII and NEWYORK, and they bank with the horizon: the sky callback builds a 2x2 rotation out of the camera matrix (`0x1d2ff`, `(cos, sin)` = the camera matrix's `[0][1]`/`[1][1]`) and `FUN_0001a600` turns each blit rectangle's corners by it, so a picture is upright in the *world* (`RaceClouds.BillboardRotation`) - a screen-aligned sprite stayed level on a banked camera and was a divergence.  The fog is **read and implemented (2026-12-15)**: the only non-zero fog in the original is HAWAII's underwater layer (mask exactly `0x10`, `FUN_0003aa60`), with the `UnderSea` background fill, far clip `0xEE480`, and `FUN_000195f1(0x3B920, 0x8EF80, 0)` applied to flat palette panels/faces at their min-corner projected depth (`FUN_00019354`); textured fills keep their picture.  It is a custom implementation (`RaceAtmosphere` + track/shape shaders, `TrackVisibility`/`UnderwaterFog`), not Unity fog, and all other tracks have no fog call - see [race-screen.md](./race-screen.md) section 17 and [formats/trc-geometry.md](./formats/trc-geometry.md), "The draw mask and the underwater fog" |
| the craft scale (1/64) and the model yaw from `head` | **scale read (2026-12-10)**, yaw still owed.  The chain is the data's, stage by stage: a `.SHP` pool vertex is 1/64 of a `.TRC` pool word ([shp.md](./formats/shp.md)) and a pool word is 1/1024 world units ([trc-geometry.md](./formats/trc-geometry.md)), which the original's own code confirms - the containment test compares a 16.16 position with `bound << 6`, and the mesh transform adds a **raw** vertex to a 16.16 origin (`FUN_000262d8`: `SAR 14` against a matrix of ±0x4000 = 1.0 written by `FUN_000228a0`; the `.SHP` `+0x02` exponent is 0 on every racer, read from the ten meshes in `build32/ship_mesh_dump.bin`).  A baked prefab is authored in pool words, so `RaceSession.CraftScale` is 1/1024 - the same factor `TrackMeshBuilder.VertexScale` applies - and the earlier 1/64 made a craft 16x too big.  Measured ratio: `CAN`'s slot box at the player's first race frame is 5.86 x 1.37 x 12.87 world units, the craft assembly 0.21 x 0.14 x 0.22 (3.6% of the tunnel's width) |
| the `Dummy` box shells and the sky lids | **settled (2026-12-09)**: `FUN_0003948C` skips a panel whose flag byte `+0x08` has bit 0 or bit 2 (`0x394B8: TEST AL,0x5`), which covers the `Dummy` shells (`0x01`) and the `TrackRoof1` lids over the open canyon (`0x0C`) - and leaves CAN's tunnel roofs and the start area's in the mesh, because they carry `0x00`.  `TrackMeshBuilder.IsDrawn` is that test ([race-screen.md](./race-screen.md) section 9) |
| the baked track's textures | **checked (2026-12-08)**: a `ContentBaker.BakeAll` run followed by a reimport resolves every track material's `_MainTex` (verified on CAN: `Dark Wall 1C` â†’ `candk1c1.spr.texture`, 320x30).  A bake split across passes can leave a material pointing at a texture that is not yet imported - re-run the bake once the sprites are in |

**What is transcribed already.**  `Slipstream.Sim/Race/`, Unity-free, hosted by `tools/simtests`:
  * `TrackModel` - the `.TRD`/`.TRC` graph with the game's own containment arithmetic: a position is
    made relative to the slot's 16.16 origin and compared with the box's six `i16` bounds `<< 6`, and a
    box whose `+0x04` word is zero is not enterable (`FUN_00038524`).  The panel *plane* test that
    follows the bounds in the same function is not transcribed yet and is not approximated.
  * `DriverRecordTable` / `EntityRecordTable` - the two record arrays as the game's own bytes (0x4E and
    0xAE), so the bytes the rules write are the bytes the contract compares.  Only measured fields are
    exposed (docs/formats/records.md).
  * `RaceRules` - the lap transition (`last -> first` increments the counter, `first -> last` sets the
    backwards flag, and a last->first while it is set is swallowed), the countdown state machine, and
    the contact damage clamp.
  * `RaceSimulation` - the frame order: input copy, countdown gate + countdown, the per-entity update,
    then each driver record's slot and crossing.  The vehicle update is a seam
    (`IRaceVehicleModel`), because `FUN_00051B0A` is 277 instructions over a global 3D transform
    library; with no model attached the craft does not move and the transcribed parts still run.
  * `RaceTrace` - reads the version-2 state stream back (`SLIP_SIM_SNAPSHOT`), which is how the scene
    shows a measured race today and how a test compares a replay with a capture.

**The race now runs the original program (2026-12-09).**  `RaceSession`'s preferred source is the
native machine (§0b): `20_Race` boots the user's `SLIPSTRM.EXE`, walks the measured front end into a
Single Race on Arizona, and then presents the frame the machine parks on.  The player's keys go to
the machine, the opponents are driven by the original's AI, and laps, ranks, damage and the finish
are the original's own writes.  Every driver record becomes one ship, assembled from the model its
vehicle type names (`RACER<type-1>.ART`, the loader's own table at `0x54D78`), placed at the entity's
16.16 position and turned to the entity's own attitude matrix (`+0x48`, whose forward row is the
direction at `+0x5A` - measured against movement at a dot product of 0.99-1.00 - and whose up row is
the bank the vehicle update rolls).  The trace and the C# race remain as fallbacks for a machine that
cannot start, and the status line says which source is live.

**Prototype presentation (marked as such, to be replaced).**  A scene of its own - `20_Race.unity` - shows the race's chosen track (Arizona, the data's `CAN` id 6, by default) rebuilt from content at runtime with the
player's craft assembled from `RACER0.ART`, and a camera and HUD whose values come from the state.
`RaceSession` steps the state; `RaceCamera` and `RaceHud` only read it.  Since 2026-12-08 the camera
and the HUD are transcribed from the original's own code instead of guessed - see
[race-screen.md](./race-screen.md) - so what is left in the scene as a prototype is the model **yaw**
and the parts of the HUD and the view table that are still unread (the table above says which); the
craft's **scale** was read on 2026-12-10 (the data's 1/64 pool word x 1/1024 world unit, the same
factor the track's own pool uses - the table row has the chain and the measured ratio).
The sky is no longer a prototype either: `SkyRamp`/`RaceSky` paint the original's own palette ramp
(every track's `Sky` record, its callback's shade and Tokyo's flat fill, section 11) and the "Ground"
record's colour below the horizon, and `RaceClouds` draws the executable's tables - CAN's six clouds
and NEWYORK's fourteen `NYCL` skyline pictures plus the `NYSUNS` sun on the far list - in `0x12BB6`'s
order (section 10), both at the original's colour depth, so the picture and the ramp behind it come
from the same 256-entry palette.
The track's road cells are no longer missing either: mode `0x8F` (`FUN_0003FA5C`, NEWYORK's floor,
walls and `Cage Inside` panels) is transcribed in `TrackLightTable` with its 16 state quads in
`SDFloorLight`'s two colours and its shaded body fill (docs/formats/trc-geometry.md).
The **scenery is in the mesh** since 2026-12-15: the `.TRD`'s group table is the renderer's own slot
list (`TrackScenery`: `FUN_00037819` -> a scenery tree at `+0x06`, a `.SHP` object at `+0x08`, or the
single slot at `+0x04`) and a box has a second panel list at `+0x06` (`FUN_0003872c`, gate
`flags & 0x15`) - so NEWYORK now places its 205 slots instead of the 49 the driving graph reaches and
draws the city that lives in that second list: 33 `Tower` panels, 33 `SkyLine`, 34 `Water`
(`nyriv3.spr`), the bridge decks and the stands.
The `.SHP` objects are in since 2026-12-16: `TrackScenery` reads the whole 0x46-byte record
(anchor, lift, 3x3, mask, billboard flag) and `TrackMeshHydrator` places one child per object through
`TrackSceneryObjectBuilder` - NEWYORK's three `nyboat1.shp` on the river and `libertx.shp`, the Statue
of Liberty, on its island; the other nine tracks' 72 objects come with them (docs/formats/track.md,
"the scenery objects").  They are built on the **runtime** path, which is the one a race and the player
take (`ShowTrack` always forces it; the race scene has no baked track prefab, and creates a plain
`Track` object if it has no placeholder); the baked track prefabs now carry the same `Scenery Objects`
children and materials as the runtime build, for Editor inspection.  The clipped re-draw of the objects
(`FUN_0003A491`, the rear-view pass) is not ported, and every track's scenery beyond NEWYORK's is
drawn, not played.  Since 2026-12-16 the objects carry their pictures: a `.MAT` record's texture is a
family name (`chctwhl*.spr` -> `CHCTWHL3.SPR`), and `ShpMaterialBuilder.ReadTexture` resolves it
through `TextureFamily.Resolve` instead of treating the wildcard string as a concrete id (CHICAGO's 16
tower shapes name 29 families, the bridge `chicbri*.spr` -> `CHICBRI3.SPR`); a face whose attribute
word (`+0x0A`) has bit 2 is skipped by `FUN_000260FC` and is no longer placed in the mesh
(`ShpMeshBuilder`), which removes CHICAGO's hidden `Dummy` closing faces and LIBERTX's 12 hidden
panels.  `TrackMeshTests.ChicagosSkyscrapersCarryTheirTrackTextures` and
`ShpMeshTests.HiddenFacesAreNotDrawn` hold both.

**Still unread, in the order the plan needs them:** the panel *plane* test of `FUN_00038524`
(`FUN_00021DC8`), the vehicle update `FUN_00051B0A` with its
transform helpers (which replaces the craft-scale prototype), the lap-time arithmetic of `FUN_0005A4EC`,
and the TV camera's station hysteresis (`0x430EC`/`0x430F0`).

**Naming a face (tool, 2026-12-09).**  A render is never the source of a rule, so a suspicious face has
to be named in the original's own terms before it can be looked up.  `Slipstream > Track panel picker`
(`Assets/Scripts/Editor/TrackPanelPicker.cs`) rebuilds a track with provenance - `TrackMeshBuilder`
now returns one `TrackCornerSource` per mesh corner (slot index and `.TRD` offset, box `.TRC` offset,
the panel's index in the box's panel list, the panel record's `.TRC` offset, the corner, the `.MAT`
record index, `+0x08` and `+0x09`) - and a Scene-view click ray-picks the track mesh, so the window can
print the identity of the face under the cursor, outline that panel, and copy a one-line identifier
(`can slot 0x1038 box 0x66b5 panel 1 (0x1f2c) mat 17 "TrackFloor1" flags 0x02 +09 0x86`).  The
identity survives the texture grouping, because the emission order does not depend on which picture a
panel draws; checked on every corner of CAN and NORWAY (5 798 corners, 0 mismatches).

**The strip fills (2026-12-09).**  `+0x09` is the fill *mode* and the six modes `0x86..0x8A` do not draw
their panel at all: `FUN_0003F2C8` hands the mode to a routine that first builds a block of vertex slots
from the panel's corners (the corners themselves, then `FUN_0001DCF7` fills the rest as **midpoints of
two earlier slots**, i.e. a dyadic subdivision of the panel), then fills three slot polygons
(`FUN_0003F53B`) and a list of spans (`FUN_00019F48`).  That is why a tunnel floor has no texture - the
mode never blits one.  `Assets/Scripts/Game/Content/TrackPatternTable.cs` transcribes the block
descriptors, pass tables and span records of modes `0x86`, `0x87`, `0x88`, `0x89`, `0x8A` and `0x8B`
verbatim (with the code addresses), and `TrackMeshBuilder` emits those polygons as mesh geometry: the two
border passes in a group named after the block's second material - looked up by name, measured
`SDYellow` - and the spans as thin quads in the panel's own ramp `+1`/`-1` (`TrackMeshGroup.PaletteOffset`,
`_PaletteOffset` in `PaletteLit.shader`).  Measured and pinned by tests: the slot arithmetic (slot 3 =
midpoint of slots 0 and 1, checked against the running game's projected values), the six spans at
`lambda0` = 1/8..6/8, the pass areas 15/64, 1/64 and 48/64 of CAN's tunnel-floor panel, and - for every
mode at once - that the three passes tile the panel they replace
(`TrackMeshTests.EveryStripModesPassesTileThePanel`).  The later modes (2026-12-10): `0x87` and `0x88` are
the same fill, their routines and both table sets word for word identical (the block at `0x40DFE`, the
passes `(1,12,7,0)`, `(2,5,14)`, `(7,12,14,5)`); `0x8B` is `0x86`'s three passes over a 14-slot block and
draws **no** spans.  Two choices are presentation, not rule: the spans' width (the original draws them one
pixel wide on a 320x200 screen; a baked quad is `TrackPatternTable.SpanThickness` of the panel instead) and
the far branch (the original fills flat beyond a projected depth of `0x29B300`; the port always draws the
near form).

**The bridge (2026-12-10).**  Fill mode `0x07` (`FUN_00040523`, the low table at `0x3F080`) draws 16 span
records at `0x40580` out of the 44-slot block at `0x405E2` that close four outlined struts - the bridge's
girder lines - and no pass polygons.  The surface under them is the walker's: every mode below `0x80` goes
through `FUN_00019DD8` -> `FUN_0001BA7D` before the fill (`0x39514`, `0x395B2`), which fills the panel's own
polygon with the record's ramp shade and leaves that colour in `[0x18217]` for the mode to step `±1` from; a
high mode (`0x86`..`0x8B`) skips it (`FUN_0001995B` only projects).  So a low mode is *solid with a pattern
on top* and a high mode *is* its pattern - `TrackMeshBuilder` emits the panel's polygon for the former and
only the passes/spans for the latter.  CAN is the only track that uses mode `0x07` (the eight `TrackOuter1`
panels of the bridge and four `DamSide` of the dam).  `PatternFor` now accepts a panel with *more* corners
than the block expects, because `FUN_0003F32A` projects exactly the descriptor's corner count - one bridge
panel has five corners and draws the same four-corner pattern on a five-corner body.
`TrackMeshTests.TheBridgeIsSixteenLinesOverASolidPanel` holds the loops, the two shades, the body and that
five-corner case.

**The bridge's fill is a flat fill, and the shade is per slot (corrected 2026-12-16).**  `FUN_00019DD8`
-> `FUN_0001DFA8` calls `FUN_0001CCE9` once for an untextured record and fills the polygon solid with
`FUN_0002D1CF`; only a material shift switches to fill mode 4's per-pixel noise, and only the `0x4000`
branch builds per-corner colours (`FUN_0001CE38`).  The shade is not a track constant: `FUN_00039ACA`
loads the slot's `+0x20` light flag (`0x39ADA`) and calls `FUN_00039427`, whose ambient/diffuse pair
(`0x1000`/`0x4000` scaled by the flag and renormalised by `FUN_00019560`/`FUN_00019571`/`FUN_0001958F`)
settles at 3128 (0xC38) / 13255 (0x33C7) for a full-light slot and 0/0 for a dark slot.  `FUN_0001C4B6`
combines that with the material's factors and the panel normal against the straight-up light
(`[0x181F8]+0x18..20 = (0, 0xC000, 0)`, read as a signed -1.0 and negated, so `max(0, n.y)`):
`Factor16` is a fixed shade, all-zero factors return ambient + diffuse, else `Factor18` scales ambient
and `Factor1A` scales the diffuse term.  A high mode's passes/spans use only the slot's diffuse shade
(`FUN_0001A1C8`), and a low mode's spans step the flat-fill index by ±1 (`FUN_0001A98C`), returning
the record's B byte below the base.  `TrackShading` holds the integer formulas, `TrackMeshBuilder`
bakes the flat and diffuse shades in `TEXCOORD3` (mesh.uv4), and `PaletteLit.shader`'s `_UseBakedShade`
path picks the channel and computes `base + ((top-base) * shade >> 14)`.  This is what fixes the LONDON
brightness mismatches: slot 0x5304 box 0xB95F panel 3 (TrackWall1, mode 0x02, dark slot 0) is palette 3
and slot 0x41D0 box 0x35A0 panel 2 (TrackFloor1, mode 0x90, full slot 0x4000) uses diffuse 13255 ->
palette 15 instead of the old constant 0x1000.  CAN's `TrackOuter1` record has all factors zero, so
both its pitched deck and the vertical mode-0x07 girder plane take ambient + diffuse and paint at the
top of the 9..22 ramp (the measured 20..22 / 8-bit 105, 109, 117).  `TheSlotLightAndMaterialFactorsSetTheBakedBrightness`
and `TheBridgeTakesTheShadedFillAndItsLinesDoNot` hold the values; `TrackMeshVerifier` reports a wrong
shade channel or shade source as `WrongBrightness`.

**Ground noise and overlapping passes (2026-12-15).**  The "noise pattern" of the original's flat fills
is its **walker fill mode 4** (`FUN_0001BA7D` at 0x1BBC1 sets `[0x18210] = 4` when the material record's
`shift` is non-zero; `FUN_000312D4`/`FUN_000313CC` add a per-pixel LCG draw masked by `(1 << shift) - 1`
to the truncated ramp index).  `TrackMeshGroup.NoiseMask` carries the mask and `PaletteLit._NoiseMask`
renders `floor(ramp) + floor(hash * (mask + 1))`; LONDON's `ground` (shift 2, mask 3) and 300+ panels on
the other tracks take it, and `TrackMeshVerifier` checks it as `ProceduralNoiseFill` on every track.
Mode 0x90's overlapping passes (road line over the panel halves) are ordered by
`TrackMeshBuilder.PassQuadsLean` (0.01 world units per pass, below `SpanQuadsLean`), which removed the
z-fighting the previous equal-depth coincident passes showed; see
`TrackMeshTests.TheLondonRoadPanelModeDrawsItsPassesInThePanelAndRoadLineMaterials`.

**The struts lean over their background (2026-12-11).**  With the plane light again the bridge's struts
fought it: the original paints a span *after* the surface it belongs to and has no depth buffer, so the
line always overwrites, while the port has two coincident triangles and a span's
`paint.x = panelIndex + 0.5` is only 5e-7 of NDC - inside one quantum of a 24-bit depth buffer at any
track distance.  Measured on all seven shipped tracks that draw spans (3 816 span quads): a span corner
is at most 0.00118 world units off the panel's own fan (HAWAII, box `0xB5F0` panel 3), so the geometry is
not what needs clearing - the quantisation is.  `TrackMeshBuilder.SpanQuadsLean` (0.05 world units, the
same value and unit as the ceiling lights' `LightQuadsLean`, for the identical reason) is set as
`_ViewDepthBias` on the span groups only, so the body underneath stays where it is and a wall in front
still occludes both.  `TrackMeshTests.TheStrutsLeanOverThePanelTheySitOn` holds the measured warp and the
two materials' lean.

**The ceiling lights (2026-12-09).**  `+0x09` mode `0x01` is the other procedural fill: the roof panel is
not filled at all, it draws **24 quads** out of a 146-slot block (four states of two, then - when
`FUN_0001ABCB` returns 3, measured - eight states of two), every quad in palette index 18 and the ones
whose state is the current phase in 47.  The phase is `(([0x3F078] & 0x1FFF) ^ 0x1FFF) >> 11`, a 1/16 ms
clock stepping every 128 ms (`TrackLightTable.UnitsPerSecond`).  `TrackLightTable.cs` transcribes the
block, the pointer tables and the quads; `TrackMeshBuilder` emits them with the quad's state in
`TEXCOORD1.y`, `PaletteLit.shader` lights the ones `_Time` names, and the block's slots resolve
**recursively** because the inner corners (slots `0x8E..0x91`) are referenced by earlier slots.  The mode
paints nothing but the quads, so the panel behind them is drawn in its own material as well (ramp 2..8,
which the walker's shaded fill takes to 6..8 - the dark the original's cleared screen shows there) -
otherwise the port's skybox shines through the tunnel roof.

* **The quads' depth lean is a world distance (2026-12-10).**  A quad is a bilinear point of the panel's
  corners while the panel is drawn as a fan of them, so the two differ by up to 0.0079 units (measured
  over 96 light panels of the eight tracks) and the quads need a lean to win the depth tie.  That lean
  used to be 1 000 paint steps - and a step is an *NDC* offset, i.e. a world distance that grows with the
  square of the depth: 9 cm at 3 units, 16 units at 40, which drew the lights over walls standing metres
  in front of them.  It is now `TrackMeshBuilder.LightQuadsLean` (0.05 world units) applied by
  `_ViewDepthBias` in `PaletteLit.shader`, and the paint channel again carries only the panel's index in
  its box; `TrackMeshTests.TheCeilingLightsLeanByTheGapTheyHaveToClear` measures the gap and holds the
  constant to it.  The shader subtracts the lean from each fragment's interpolated view depth and
  writes the resulting device depth through `SV_Depth` (`SlipTrackDepth` in `PaletteLit.shader`), so
  the screen position is untouched and the leaned depth is exact at every fragment.  (The first
  version added the linearised NDC derivative `k/depth^2 * bias`, which diverges at the eye and,
  clamped at `1e-4` for a vertex behind it, pushed the vertex's clip z out of the clip volume - it
  cut away the near triangle of LONDON's road at close range and let the grass show through.  The
  second scaled the view-space position along its own ray, which skipped a vertex behind the eye;
  the mode-0x90 road-line stripes have one end behind the eye when the camera stands on the panel,
  so their visible near part lost the lean and stopped behind the panel half they cross - see the
  per-fragment note in trc-geometry.md, "mode 0x90".)

* **A wall two slots place (2026-12-16).**  LONDON's slot 0x50c2 (box 0xc panel 0, wide `lonbank*.spr`)
  and slot 0x5216 (box 0x8865 panel 0, flat RightBank ramp with mode 0x07 spans) are the same polygon
  in group 0x4bde's tree; both panel indexes are 0, so nothing in the paint channel separated them and
  they z-fought (the flat panel's spans leaned 0.08 ahead too).  `FUN_000273c8`'s front-side walk
  (child B, value, child A) draws 0x5216 first and 0x50c2 last; `TrackScenery.SlotDrawRank` now records
  that order, `TrackMeshBuilder.CoincidentRecesses` steps every earlier identical-polygon panel of one
  group back by `DuplicatePanelRecess` (0.10 world units) through `TEXCOORD2.y`, and both track shaders
  add that world distance to the fragment's interpolated view depth before writing its device depth
  (`SV_Depth`).  The wide picture now wins deterministically; a duplicate
  that crosses groups keeps the per-box paint order.

* **The depth leans are exact per fragment (2026-12-16).**  LONDON slot 0x1a90 (box 0x7afe panel 2,
  `TrackFloor1`, mode 0x90) draws its lane stripes as three thin `SDRoadLine` passes leaned 0.02..0.04
  world units ahead of the road half (pass 1 leaned 0.01).  Standing on the panel, each stripe's near
  end is *behind the eye* (view depth about -0.2 against +1.5 at the far end); the vertex-scaling lean
  skipped the behind-eye endpoint, so the stripe's near visible part interpolated behind the leaned
  road half and visibly stopped mid-panel (in Scene view, where the camera is not standing on the
  panel, the stripe endpoints are in front and it looked right).  `PaletteLit.shader` and
  `PaletteTexturedLit.shader` now keep the
  rasterized position unchanged and write the leaned depth per fragment through `SV_Depth`
  (`SlipTrackDepth`: view depth minus `_ViewDepthBias` plus the duplicate-panel recess, converted with
  `UNITY_MATRIX_P` and the `_LayerDepthBias` paint step); the stripes then draw their full row of
  dashes at every camera distance, and the duplicate recess is exact where a panel crosses the eye too.

* **Measured, not invented**: `build32/capture-practice.ps1` and `capture-practice-drive.ps1` run the
  translation through the documented menu script (Practice at `(60,38)`, Arizona row 1, Start Race) and
  write `practice-arizona-drive.simrec` + `.tape`.  The driven capture flies the harness's closed-loop
  keyboard driver from the spawn slot `0x1EB2` round the `.TRD` walk: 1 535 records, the craft passes
  slots `0x0AA0`, `0x1234`, `0x19C8`, the lap counter reaches **1**, damage 2.0/1.0 from contacts.
  `tools/simtests` pins the spawn (`slot 0x1EB2`, handle `0xAE`, vehicle type 7, cash 750, index 1,
  rank 1, best-lap words `0xFFFF`), the finish pair, and the trace's own first driven record.
* **Textures (half derived, half open)**: a `.MAT` record names a texture *family* (`canpan*.spr`) - that
  is the data - and `TextureFamily` resolves it to an archive entry, `TrackMaterialBuilder` builds either
  a textured material (`Slipstream/PaletteTexturedLit`, the picture through the panel's own UVs, untinted)
  or a flat palette surface.  Which family *member* a panel draws is proved only where the choice is
  visible in the data (a covered surface takes the cut-out member, `canfl13`/`canfl23`); elsewhere the
  resolver picks the first member deterministically and the panel's `+0x09` byte is still the candidate.

**What Step 3 still needs, in order.**

1. ~~`FUN_00051B0A` and its transform library~~ - **closed by the machine (§0b)**: the vehicle update
   is executed, not transcribed, so a C# version is no longer needed for parity.
2. The panel plane test of `FUN_00038524` (needs the `.TRC` normals `FUN_00021DC8` builds) so a craft
   behind a wall is not "in" the slot.  (The machine answers it for its own state; the C# `TrackModel`
   still stops at the bounds.)
3. The lap-time arithmetic of `FUN_0005A4EC` (`+0x0E`/`+0x12`/`+0x16`), and `FUN_0003BD0D`'s progress.
   (Executed by the machine; the C# rules remain the partial version.)
4. ~~The entity's own orientation and vehicle type~~ - **done (2026-12-09)**: the vehicle type is
   record `+0x00` (the loader's model index, `RACER<type-1>.ART`), the heading is the entity's
   attitude matrix at `+0x48` (its forward row is the direction at `+0x5A`, measured against movement,
   dot 0.99-1.00; its up row is the bank), and the opponents get their own ships.
5. The per-panel texture selector, once `+0x09` is proved.
6. Then the exit criterion: a tape of the whole Practice run whose every v2 snapshot step is identical.
   **Met for the machine** by `tools/machinecheck` (400 Single-Race frames and 60 Practice frames,
   record for record - §0b), and on 2026-12-10 for a **whole race**: with the program's own AI switch
   set (`SLIP_POKE=3200000:50254:2:1,3200000:5440e:2:1`), `machinecheck --polls 0x20000000 --frames 1400`
   reports `1308 frame(s) matched by poll, 0 not found` and `parity: identical - clock, axes, PRNG,
   driver and entity records` across the finish of all six laps (nine driver records finished, each
   with the original's own total time).  Still owed: the *standings screen* itself - the run ends when
   the program leaves the retrace wait for the keyboard-waiting screen after the finish (Step 4, item 1).

**Artifact.** `20_Race.unity`, the two capture scripts, the driven capture, and the ten race tests in
`tools/simtests`.

### Step 4 â€” Race completeness

**Progress (2026-12-09, evening).**  With §0b the *rules* of this step are executed by the machine: the AI
controller (`0x5135E`) drives all nine opponents in a Single Race, weapons and projectiles exist in
the entity list, and laps, ranks, the finish and the standings are the original's own writes - all at
parity in `tools/machinecheck`.  What this step still owes is everything around them: drawing the
projectiles, the results screen in Unity, the other nine tracks actually presented (the machine loads
them; the scene's track and HUD content is Arizona-only - the sky answers for all ten since
2026-12-14), and the attract race as a visible mode.

**And the way a race is started changes (§0c).**  Today the scene reaches a race by walking the
original's front end for 37 M polls; §0c replaces that with a recorded machine fixture plus the
measured `RaceConfig` words, so the loader builds the chosen race directly.  Until Phase 1 of §0c
lands, the walk stays - and it stays afterwards as the fallback and as the way a fixture is recorded.

**Where the gameplay implementation stands (written 2026-12-09, end of session; corrected 2026-12-10)**

Everything below is *the original executing*, not a C# transcription of it: `20_Race` boots the
user's own `SLIPSTRM.EXE` on the machine of `tools/recomp32` (loaded by `le32.c` at run time) and
walks the measured front end into a Single Race with the script `tools/README.md` proves.
`SLIP_SIM_FRAME`-matched parity: `tools/machinecheck --polls 0x4400000 --frames 400` -> `machinecheck: OK`,
i.e. 400 frames of clock, axes, PRNG, ten driver records and every entity record **identical** to the
harness run of the same script; the image is byte-identical to `re/import/slipstrm.img`; nine AI
opponents move, each `heading 1.00 along travel` (the new column in `machinecheck`'s report: the
entity's `+0x5A/+0x5C/+0x5E` vector - the attitude matrix's forward row - against its own movement,
which is the fact the craft models and the cockpit camera are turned by; the same matrix's up row is
the bank they lean with).

* **The plugin** (`tools/recomp32/plugin32.c`, built by `build-plugin.ps1` into
  `Assets/Plugins/x86_64/slipstream_native.dll`): one guest thread that parks itself at the rising edge
  of the retrace bit the original waits on, so a caller steps exactly one original frame per call and
  reads a consistent state.  API: `slip_machine_open/close`, `slip_set_log`, `slip_script_press/mouse/poke`,
  `slip_run_frames`, `slip_run_to_race`, `slip_run_to_start`, `slip_step`, `slip_run_until_ms`,
  `slip_guest_ms`, `slip_set_controls`, `slip_polls`, `slip_record`, `slip_read/read32`, `slip_is_race`,
  `slip_ended`, `slip_frame_count`, `slip_build_image`.
* **The managed side**: `Assets/Scripts/Sim/OriginalMachine.cs` (bindings, record parse,
  `MachineControls`), `OriginalRaceScript.cs` (the measured click script and the boot modes),
  `Assets/Scripts/Game/Race/MachineHost.cs` (single owner of the machine's lifetime: the boot thread,
  the parked-only stepping, a synchronous stop, and the paths it hands the boot thread because
  `Application.*` may only be read on the main thread).
* **The scene**: `RaceSession` has three sources (`Original`, `Trace`, `Transcribed`); the Original one
  paces the machine by its *own* clock (`RunUntilMilliseconds`), reads a version-2 record per step and
  presents it: one craft per driver record, the assembly named by the record's vehicle type
  (`RACER<type-1>.ART`), turned by the entity's direction vector.  Player keys go in as the scan codes
  the original binds (Space/Alt/Ctrl/arrows) through the guest's INT 15h hook.
* **A ship's colour is a shade ramp walked by its own normal** (2026-12-12).  The opponents all came out
  the same green: the viewer had resolved each `.SHP` material to the *nearest palette entry* of the
  `.MAT` record's three ramp bytes, and those bytes are not a colour.  The original takes an entry
  **inside** the record's ramp - `colour = base + ((top - base) * shade >> 14)` - with
  `shade = ambient*f18 + f1A*max(0, n.y)` (`FUN_0001CE38` 0x1CEAA..0x1CF03 and `FUN_0001C4B6`; the race's
  light is `(0, 0xC000, 0)`, dumped from the view record `[0x181F8]` at four frames, read as a signed
  word, so the term is `+n.y`, and `[0x18234]`/`[0x1825C]` measured 3128/13255).  So a material walks its
  own sixteen-entry family - `RedMetal` 48..63, `BlueMetal` 64..79, `GreenMetal` 112..127 - and each
  racer's faces name different materials (`RACER0` `REDMETAL` x119, `RACER3` `PURPLEMETAL` x120,
  `RACER6` `BLUEMETAL` x69, ...).  `ShipShading` is the transcription, `PaletteLit.shader`'s `_ShipLit`
  path evaluates it per pixel from the interpolated normal, the material carries
  `_PaletteIndex`/`_PaletteTop`/`_ShipShade`/`_ShipGain`, and `ShipColourTests` holds the ramp's ends
  (50 and 63 for `RedMetal`), the ten families and the numbers the built ship's material carries.
  [formats/mat.md](formats/mat.md) "The `.SHP` shade".
* **A two-sided surface keeps both sides, a plane is drawn in order, and back faces are culled**
  (2026-12-12, corrected 2026-12-27).  Some ships showed black plates and z-fighting on their pods and
  along the body.
  1. the model authors a two-sided surface twice - the same corners with the normal reversed and the
     inside's material (`RACER8`'s pod: faces 6..13 outer `REDMETAL`/`WHITEPLASTIC`, 16..23 the same
     eight quads in `INTAKES`; every fan blade: `RACER0F0`'s eight `FLAT METAL` blades are 16 faces);
     measured 100 pairs over the ten racers' twenty-one meshes, every one with *opposite* stored normals
     and the coloured surface first.  Both sides stay (`CoincidentFaces` is 0: it counts only a repeat
     that points the same way), because the original draws only the one whose normal faces the eye
     (`FUN_000193FF`: `0x26615 JC` in the face walk, and the sort tree's node test at `0x273e2`, whose
     plane normals agree with the face records on all 200 of `RACER0`'s nodes) - so the cull picks the
     visible side and the two can never fight in a depth buffer.  Dropping the second side instead (the
     port's earlier rule, from while its materials were `Cull Off`) cost the fan half its blades the
     moment the cull came on;
  2. a plane carries surfaces of *different* outline that cannot be told apart by their vertex set
     (`RACER0`'s tail: the `INTAKES` panel at x = 1055 with a `REDMETAL` lining on the same plane under
     skins of another outline, some pairs a third of a pool word apart).  Those all stay and are
     *ordered*: every face after the first of one plane steps back by 3 pool words (`StackStepWords`), so
     the earliest wins the depth test and none fight.  The original has no depth buffer - its tail is a
     binary sort tree (`FUN_00025D80`'s `FUN_0002739C` walk) that orders a craft's faces back to front,
     node by node, and the port's z-buffer stands in for that.  Measured 51 on `RACER0` (35 before the
     two-sided pairs were kept), 8 on `RACER8J0`.
  The cull is the original's and the port now does it too: each fan is wound to agree with its face's
  stored normal and the shape materials carry `_Cull = 2` (`ShpMaterialBuilder`, and the baked ship and
  scenery materials in `ContentBaker`), which is what removed the black `INTAKES`/`DUMMY` lining plates
  that a two-sided draw had been showing on `RACER0`, `RACER2` and `RACER4` - their normals point into
  the hull, so the original never draws them.  The black that is left is the cockpit interior (`COCKPIT 0`'s
  ramp is 0..0, `DARK INSIDE`), whose faces do point at the eye; the models' glass is authored with its
  normals *into* the cockpit, so the original shows the pit through it.  A `.SHP`'s empty material groups
  also keep their submesh slot now: `RACER4`'s `DUMMY` group holds no face and sits before its glass, and
  the dropped slot had been shifting every later material by one (the canopy was drawn with `DUMMY`'s
  black ramp).  `ShpMeshTests` `EveryFanIsWoundToAgreeWithItsFaceNormal`,
  `AnEmptyMaterialGroupKeepsTheLaterSlotsAligned`, `ATwoSidedFaceKeepsBothSides` and
  `APlaneCarriedBySeveralFacesIsOrdered` hold all of it.  [formats/shp.md](formats/shp.md).
* **The camera**: `PresentedRotation` is the craft's own **attitude matrix** - `FUN_00027152` copies the  nine words at entity `+0x48` into the view entity, so the right/up/forward basis, and with it the
  bank the vehicle update rolls into it, is the original's own (`FUN_0002708f` + `FUN_00023003`); the
  port turns the craft models and the camera with `LookRotation(forward row, up row)`, their local `+Z`
  being the nose (the entity matrix's third column), so no per-assembly correction exists any more.
  Measured with the stick held left: the craft's roll runs 0 -> 44.1 degrees over twelve frames and
  settles near 45, and the Play Mode view banked 42.9 degrees in a corner.  Nothing else was added to
  the view: the pose is that matrix and the eye is the `head` node, both the original's.
  **The camera has no bank timing of its own** (read 2026-12-11, `docs/race-screen.md` section 8): the
  entity `FUN_0002723a` copies is the player's *car* (`[0x543DD]`, built by `FUN_000593a6`), so the view
  matrix *is* that frame's physics matrix, and the bank is therefore the vehicle update's first-order
  lag - target `[0x51EC0] >> 1` (the steering stick, 0x2000 = 45°), step `4 * delta_ms / 1000` of the
  remaining error (`[0x51EBC]` = `[0x12D70]`), i.e. **tau ~ 250 ms at any frame rate**, with the stick
  itself ramping `4 * [0x12D70]` per frame.  Measured on the machine (`SLIP_SIM_FRAME=1`, left held):
  `0, 5.1, 18.6, 29.2, 35.5, 39.3, 41.2, 42.9, 43.6, 44.1, 44.4 ... 45°` over ~1.8 s, ~100 °/s at the
  steepest; Play Mode on the same race follows that curve and reaches 45° in ~1.5 s, ~1.3 original
  frames behind.  A higher render rate only makes the curve smoother (the original holds each frame for
  71-114 ms); it cannot make the bank start or finish earlier, because the value shown is always a
  matrix the original's own camera would have read (2026-12-11, confirmed against the original).
* **The presentation is on the guest's clock** (2026-12-10, `FrameTimeline`; D2 said "interpolate" and
  this is what it has to interpolate between).  A race frame does not cost one 70 Hz step: measured on
  a fixture race, `[0x12E54]` advances 71-114 ms per frame (five to eight retraces), so the machine
  produces ~12 frames a second and a 60 fps renderer sees a new state only every sixth draw.  The
  scene used to blend the two most recent *steps* by `SimulationRunner.Alpha`, which cannot help: on
  five of those six steps the machine produced nothing, so both steps hold the same frame and the lerp
  is a no-op - the picture held the newest frame and jumped, and turning (a 2-3 degree step at 12 Hz)
  is where a player feels it.  `RaceSession` now keeps the frames the machine actually produced with
  the guest clock of each, and places the render moment a little over one frame behind the newest
  (`presentationDelayFrames`), blending position, heading and the camera across the two frames that
  bracket it.  Measured on the same race (60 fps draws over a turn and its release): the old path held
  the picture still on 58 of 100 draws and moved it up to 2.20 degrees when it did move; the new one
  holds on 4 and never moves more than 0.50.  The delay follows the frame length slowly (8% per frame)
  because a delay that jumped with each frame's own length would move the picture *backwards* whenever
  the machine took longer - a snap, and the reason the bracket is `at = now - delay` with a smoothed
  delay rather than `at = now - span`.  The price is one frame of presentation latency (~110 ms at
  this frame rate), which `presentationDelayFrames` exposes; 0 restores the staircase and 2 trades
  more delay for more margin.  What it does *not* do is guess past the newest frame - an extrapolated
  view overshoots on a turn and snaps back when the real state arrives, which is the complaint that
  started this.
* **Diagnostics**: the guest's own messages go to
  `%USERPROFILE%\AppData\LocalLow\DefaultCompany\Slipstream 5000\slipstream-machine.log` (unbuffered,
  truncated per session, first line names the build), and `runtime32.c`'s `END_RUN` means a guest fault
  parks the guest and reports through `MachineHost.Error` instead of calling `exit()` - a `fault` used
  to take the whole editor down with it (that is what the two hung editors were).

**The low-mode patterns (2026-12-16).**  The five low fill modes `+0x09` 0x02..0x06 and 0x1E are
transcribed from `FUN_0003FD2C`/`FUN_0003FEA6`/`FUN_0003FF2C`/`FUN_0003FFF0`/`FUN_00040074`/
`FUN_00040865`: 0x02 shares mode 0x07's 44-slot block and 16 spans (the same tables at `0x3FDF2` and
`0x3FD90`), 0x03 and 0x04 share a 15-slot block (`0x3FFB0`) and five spans (`0x3FF0C`), 0x05 and 0x06 a
different 15-slot block (`0x400F8`) and the same five lines with 0x06's steps reversed; 0x1E builds the
first 78 slots of mode 0x01's block (`0x4097C`) and fills eight quads in `[0x3F004]`, the triangle-wave
value `FUN_0003F26E` derives from the `[0x3F078]` clock inside "SDBlueLight"'s ramp
(`TrackLightTable.Refuel`, `_UseLightPulse` in `PaletteLit.shader`).  CHICAGO's flat panels in mode
0x02..0x06 and its 12 Refuel panels in 0x1E carry the original's geometry; the many *wide* panels that
also carry a nonzero `+0x09` (CHICAGO's `Light Wall A`/`redarrows_d` and 468 mode-0x02 panels across
the ten tracks) take the texture path of `FUN_0003948c`/`FUN_00019e0d` instead - a wide panel whose
record names a picture never reaches the mode dispatch, so `PatternFor`/`LightFor` return null for it
and its corners carry its panel's texture coordinates, while `Group` only resolves a picture for wide
panels.  `TrackMeshTests.TheLowModePatternsAreTheModesTwoToSix` and `TheRefuelQuadsAreModeOneE` hold the
tables and the built groups.

**What is still owed, in the order to do it tomorrow**

> **Update 2026-12-20:** this list is history.  Items 1-3 are implemented (the race returns at
> the results screen - `RaceResults` and `StartReplay`; the standings, projectiles, effects,
> pickups and attract race are drawn; the ten tracks boot through the fixture path).  The walk
> fallback still only reaches the first Choose Track row.  The current gaps are in section 0d.

1. A *whole* race from the machine: a driven Single Race needs the game's own AI switch `[0x50254]`
   set **before** the race loop builds its per-record AI state, so `RaceSession` now has a test-only
   `aiPlayer` flag that makes `MachineHost` enqueue the capture's own poke
   (`SLIP_POKE=3200000:50254:2:1,3200000:5440e:2:1`) at boot.  Measured today with it on
   (`machinecheck --frames 6000` and the same poke in the environment): the player's craft is driven
   (`FUN_000512d9` -> `FUN_0005135e`), **nine of the ten driver records finish the six laps with the
   original's own total times** (63 543 .. 104 943 ms, 113 885 ms of race time over 1 308 frames), and
   the run then stops at poll ~190 M with `no frame boundary within 5 s`.  That last part is the
   *screen after the finish*, not a fault: the standings screen waits for the keyboard and never reads
   0x3DA, so the frame-boundary park never comes.  The machine is alive (`slip_ended()` is false, the
   guest keeps polling) - a host just has no boundary to step by.  Two ways to close it, both honest:
   give the plugin an explicit "run N polls" call for screens that do not wait for retrace, or let the
   poll hook (`g_poll_hook`, already there for the close path) supply a boundary when the frame hook
   has not fired for a frame's worth of polls.  The first is smaller and does not change what a frame
   boundary means; it is the recommended one, and the standings screen needs its own reader anyway.
   Then the whole race under `machinecheck` against a harness run of the same script - Step 3's last
   exit criterion and the first honest check of the finish/rank/standings path.
2. Presentation the machine's state already carries but the scene does not draw: projectiles and
   the standings screen, the attract race.  The cockpit overlay sprites (`CON<n>_TN1` /
   `_BN1`, chosen by `PlayerConsoleIndex` = `[0x543F8] - 1`) are already drawn, as are the weapon
   display (`FUN_000521E4`) and the sight (**`RaceSight`, 2026-12-12**: `FUN_000522C0` ->
   `FUN_0005C234`, `NSIGHT` on the projection centre and the blinking `TSIGHT*` lock on the target's
   projected pixel, `docs/race-screen.md` section 7.3).  The lock reads the machine's own target word
   (entity `+0x7C`, written by the aim scan `FUN_000140BF`; its cone half-angle is the weapon record's
   `+0x2C` = 1.79 degrees, doubled by `word[vehicle + 0x46]` bit 1, measured 3.57 degrees in a race),
   so the presentation never re-decides the gameplay question.  **The timer-spawned drones are drawn
   (2026-12-22):** `RaceDrones` presents every live pool record whose draw body is `0x4A399` with the
   `DRONE.ART` assembly (`RaceSession.AttachModel`), its position and `+0x48` attitude and its
   bank-2 shadow - the original spawns these targets in Practice as well (`FUN_0004A291` has no mode
   test, up to six every 10 s), and they are what the cockpit lock can point at when no opponent is
   in the field.  The projectiles are drawn (**`RaceProjectiles`, 2026-12-12**): a shot is a record whose body is
   `0x5C481` and the original draws it as a tracer line (ink `0xFD00FE`) - and the sim contract now
   carries 64 entity records, so the shots (and all fourteen pickups) are in the state.  The tracer is
   a **stripe of world geometry** (2026-12-12): three rows of the original's 200-row view - red above
   and below a yellow core - at the render's own resolution, camera-facing in the view's plane,
   two-sided and drawn by `Slipstream/Tracer` with `ZTest LEqual`, so a wall in front of a shot hides
   it.  A 320x200 picture on the HUD canvas is neither sharp at native resolution nor occludable,
   which is why it is no longer one.  **The impact flash is a `Fire*.SPR` sprite, and it is drawn (2026-12-12):** the family is loaded once per race by `FUN_0004FB76` (`0x4FC1E`, the name `"Fire*.SPR"` at `0x4F13F`, four frames, table `0x4F25E`), registered beside the other effect families by `FUN_00035DE6` (pointer at `0x35DED`), and **the only routine in the program that draws one is `FUN_00035DF3`** - it advances the family's shared frame index (`0x35DF1`), picks that frame's handle and calls the camera-facing sprite square `FUN_00019ACC` with half-size `0xA00`.  It has one call site, `0x3DCDC` inside the 3D line draw `FUN_0003DB46`, gated on bit 31 of the queued tracer line entry's `+0x2C` ink word and on its `+0x30` being 0.  The entry is identified as the shot's own tracer segment (`0x3D4B7`/`0x3E26C`; `0x5C581` sets bit 31 when the shot hit or moved; `+0x30` is 0 for the unclipped same-slot segment), so the flame is drawn at the segment's second endpoint (the shot/hit point).  Measured in the harness on the same race with and without the trigger held: `FUN_00035DF3` 28 vs 8 entries and `FUN_00019ACC` 212 vs 192 - one fire sprite per shot segment/impact - and in the machine's own framebuffer the hit frame paints a 4x5 blob whose palette indices (`5A..5E`, `A0..A3`, `2E`, `2F`) are exactly `FIRE1.SPR`'s.  That flash record lives inside the frame that draws it, so it is never in the pool at a frame boundary; `RaceProjectiles` therefore draws it where a shot record ends its flight, holding the original's own picture for a presentation duration of a third of a second (`DefaultFlashSeconds`) and never dropping it in the pass that created it - the original's single 70 Hz frame reads as one flicker at a modern frame rate, and only the time the sprite stays is the port's choice.  **The rest of the effects are drawn (2026-12-12, burst corrected 2026-12-20):** `RaceEffects` reads the draw body of every live record - `0x1FB0C` is the original's SHP model draw (the debris of a destroyed craft: `R<n>FRG5x.SHP`, placed and turned by the record's own `+0x48` basis), `0x27DB6`/`0x27DA2` the camera-facing sprite square `FUN_00019ACC` draws for a pickup too (smoke, `EXPL*`), and `0x28253`/`0x2823E` **two crossed one-pixel lines** (`FUN_0002CDA9`/`FUN_0002CDBE`, not a filled quad) whose palette ink is the high word of `+0x30` and whose turn is the low one (positive about camera +Z) - the vanish bursts.  **The impact is measured (2026-12-12):** a shot hit creates the flash above plus *debris* - fourteen blaster hits in a ten-car race produced 23 fragment records and left every spark/particle spawner (`0x27F72`, `0x27C38`, `0x278ED`, `0x4FD93`, `0x4FF2E`) at 0 entries - while the craft's own track impact (`0x50A64`) bursts 32 `SPARK` (or `SPLASH` when the surface under it is the material `"WATE"`) plus 32 smoke puffs and 6 plates.  Every one of these primitives is smaller than a pixel at race distances (a plate is 0.0098 world units), so each is lifted to at least one row of the original's 320x200 view (`RaceEffects.RowSize`/`FragmentScale`/`SizeFloor`) - Unity's rasteriser drops sub-pixel geometry entirely, so without the floor the whole impact disappears at 1080p.  Every picture is resolved to its archive name through the machine's own resource table (`GameResourceTable`), because a handle is a load-order slot and not a constant.  `docs/race-screen.md` sections 7.5 and 7.6.  **The pickups are drawn (2026-12-11):** `RacePickups` presents every record whose
   draw body is `0x42B99` as the original's camera-facing square, at the track table's own position
   and `2 * (+0x34) / 65536` across (`docs/race-screen.md` section 12).
3. Tracks 2..10: the machine loads them; the scene's track and HUD content is Arizona-only (the sky
   answers for all ten since 2026-12-14, section 11), and
   the boot script only clicks the first Choose Track row ("Arizona (233,33)"), so the row geometry of
   the other nine is a measurement still to make.
4. ~~Sound: the SB16/OPL model runs inside the machine, but nothing in Unity listens yet.~~
   **Done (2026-12-12).**  `RaceAudio` presents the machine's own sound module: the 20 one-shot
   voices at `0x4b0f0`, the two engine loops at `0x4b0c4` and the three samples that go straight to
   the driver through the play block at `0x7950a`, read once per original frame (the module clears
   and re-registers its voice table inside every frame) and played at the volume the original's own
   distance rule gives.  Every source plays into the **Sound** group of `Assets/Audio/MainMixer`, so
   Sound and Music can be balanced separately.  The music is [formats/hmp.md](./formats/hmp.md)'s
   runtime path: `MusicPlayer` reads the user's `.HMP` entry, plays it with `HmiSequencer` (the
   HMI driver's branch loops, branch jumps and controller 119 trigger) and renders it with
   MeltySynth and a General MIDI SoundFont into the mixer's **Music** group (the front end plays
   `intro.hmp`, a race one of `ingame2/3/4/6.hmp`; the vehicle panel jumps the front end to the
   craft's theme branch - `VehicleThemes`, `MusicPlayer.SetTheme`).
   `docs/race-screen.md` section 15 has the tables, the id map and the call sites, and
   `docs/race-sounds.md` is the checklist of every sound a race can make.  Two rules were read
   wrong at first and are what made a played race silent apart from its engine: a race's listener
   is the *player's craft* (`0x4b5e6` resolves object 1 and ignores the block's stored position,
   which is a leftover), and a voice on the listener's own craft plays at **full volume**
   (`0x4b5c1`), it is not silenced.  With both corrected, `BLASTER`, `SCRAPE1`/`SCRAPE2` and
   `BONUSCOL` are heard in a driven race at volume 1.00 (`RaceAudioTests` pins the rules, and the
   oracle's own play pass logs the same ids through `SLIP_SOUNDLOG=1`).
6. ~~The craft's yaw correction is a **prototype** (`ModelYawOffset`, the `head` anchor as a stand-in for
   the assembly's forward axis) - replace it with the axis the assembly data actually gives.~~
   **Done (2026-12-10).**  The axis is read out of the code, not measured: the entity matrix's third
   column is the craft's direction (`FUN_0002260a` writes it to word 6..8) and the point transform dots
   the model point with each column (`FUN_00021fab` / `FUN_00022023`), so a model's local **+Z is its
   nose** and **+X its right**; the screen projection (`FUN_0001cb9b`: `+x*K/z`, `-y*K/z`) is Unity's
   convention.  `ShpMeshBuilder` and `ShipAssemblyBuilder` therefore keep `(x, y, z)` - the old `(x, y,
   -z)` was a mirror - `RaceSession.ModelYawOffset` is gone, and `AssetPipelineTests` pins the frame
   (cockpit at `+Z`, exhaust at `-Z`, `lasl` at `-X`).  The baked assemblies were rebuilt.

**The second play session (2026-12-10): what actually broke the opponents**

A play session that came *after* another one in the same editor stopped presenting opponents: the
scene showed one craft, the status line said `machine: stopped`, and the machine's log named a fault
right after the mode 13h set (`call to 0x0000fea5, which is not inside any translated function`,
`in_isr=1`).  `RaceSession` was behaving correctly - a machine that cannot start falls back to the
capture it has, which is a one-record Practice drive, hence no opponents at all.

Root cause: **the plugin never unloads, so the machine's statics are process state, and the second
boot inherited state that only a cold process may have.**  Two offenders, both in `tools/recomp32`:

* `dos32.c`'s `rm_alias()` cached real-mode *segment -> selector* aliases in function statics.  The
  descriptors they name are renumbered by `dos32_init()` on every boot, so the second session's
  `F000:FEA5` (the BIOS tick a timer handler chains to) resolved through a stale selector whose base
  was no longer `F0000` - the chain landed on `0x0000FEA5`, i.e. on nothing.  The trick: `0xFEA5` is
  `MACHINE_BIOS_TICK` with its segment dropped, which is why the fault looked like a wild call in the
  middle of unrelated code (it fired the first time the guest chained a tick, wherever that was).
  Fixed by making the cache machine state, cleared by `dos32_init()`.
* `pit.c` kept its counter phase (epoch, wraps) across a boot while the plugin now restarts the
  virtual clock at zero, so `pit_ticks(now) - pit_epoch_ticks` underflowed on the first poll and read
  as a wrap - one interrupt that never happened, delivered while the program was still initialising.
  Fixed with `pit_init()`, called from `machine_prepare` alongside `sb16_init`/`dma_init`/`intr_init`.
  `vga.c`'s VESA OEM block had the same shape of bug (a one-shot flag guarding bytes written into
  `g_mem`, which is rebuilt per session); it is written on every query now.

`tools/machinecheck --sessions 2` is the regression guard: two machines in one process, each checked
frame-for-frame against the harness.  Measured after the fix: both sessions load the race at the same
poll (37 223 520), 200 frames each, `parity: identical`, nine opponents moving with `heading 1.00
along travel` - and in the editor all ten driver records are present again (ten craft children, named
from their own `RACER<type-1>.ART`), moving along the track when the machine runs.

A third session found a second one of the same kind: the scheduled-input lists only ever grew, so after
a couple of play sessions `MAX_PRESSES` (16) was reached, the front-end script scheduled nothing, no
race was ever entered and - with no fault to point at it - the scene simply sat at "booting".  The
lists are cleared by their `*_init()` now, and `--sessions 4` passes.  Measured in the editor: three
consecutive play sessions, each with ten driver records and ten craft.

That search also exposed a host-side bug worth knowing: `slip_step` waited a flat 5 s for a frame
boundary, which a *slow* frame trips (a load can take ten seconds on a busy machine, and the host then
reads it as a dead machine and falls back to the capture - the same "no opponents" symptom, with
nothing wrong with the program).  The wait follows the machine's progress instead: polls moving means
the guest is working, 5 s without a poll means stopped, and 30 s with polls but no boundary means "on
a screen that does not wait for the display".

Two smaller things that made this hard to see, both fixed:

* a stopped machine reported only `machine: stopped`; the native side keeps its reason now
  (`slip_error()`) and `MachineHost` shows it (and logs it as an error, as does the fallback to the
  capture - that fallback is what "no opponents" looked like).
* `slip_machine_open` redirected `stderr` to the session log and never gave it back, so the *host's*
  own error output went into the log as well (that is why `machinecheck` printed nothing while
  failing).  The host's stderr is saved and restored around a session now.

**Editor workflow (learned the hard way).**  Managed changes need no restart: the editor
recompiles and the next play session runs them.  A **native** rebuild does: the DLL is mapped by
Unity at startup, so after `build-plugin.ps1` quit the editor and reopen - a play session before that
still runs the old binary, and once the file on disk is newer the binding fails
(`DllNotFoundException`).  Loading a copy from elsewhere does not help (Unity's Mono resolves a
`DllImport` only against the plugins it registered at startup - measured).  To iterate on the machine
itself without touching the editor, build with `build-plugin.ps1 -SkipInstall` (leaves `Assets\`
alone) and point `machinecheck` at the output: `machinecheck --plugin build64plugin --sessions 2`.
A killed editor leaves a
"Recovering Scene Backups" dialog (answer **No**: the scene on disk is the one that was saved), and
compile errors stop the editor at "Enter Safe Mode?"
(answer **Quit**, fix, reopen).  `unity command script eval` mangles string literals: call a static
method or read a property instead.

**Work.**

* AI controller (`0x5135E`): route following, the controller triple, the finished flag
  (`0x51549`), the ten opponents.
* All vehicles/driver profiles and their parameters; the garage's parameter effects.
* Weapons and projectiles, the entity pool, the two-barrel spawn, lifetime and movement.
* Laps, sectors, finish (`0x5A4EC`), rank (`0x5A67A`), race-over, normal end (`0x5A461`), the
  standings (`0x5A820`), the teardown and the results screen.
* Single Race and Championship (mode `0x12`/`0x13`); all ten tracks; the attract race.
* Race setup: vehicle/track/difficulty values written into the same simulation inputs the original
  writes.

**Exit criterion.** A full Single Race on at least two tracks and a full Championship series are
identical to the oracle tapes from start to standings; every AI opponent's position is identical
at every sample; the results table's times/ranks match.

**Artifact.** Complete race loop, test matrix rows.
**Risk.** Medium.  The AI is the largest single body of rules; if a rule is unobserved, it gets a
fixture and a written note, not a guess.

### Step 5 â€” Front end, garage, profiles, save

**Work.**

* uGUI/TMP screens: credits, main menu, race type, vehicle select, driver profile, Choose Track,
  garage (Weapons/Turbo/Systems/Start Race), Configuration, Best Drivers, Saved Game, standings.
* The list widget and its hit test, the mode writes (`0x543F0` = 0x11/0x12/0x13), the track id
  write (`0x543FC`), the profile/vehicle writes; every one validated by the same state diff.
* **The menu's job is to author a `RaceConfig`** (§0c): the screens collect vehicle, track, mode and
  field, and what the race needs is the measured set of words the race setup reads - so the front end
  is a *source of configuration*, not a route a recorded script has to reproduce.  The original's own
  menu screens are needed only for fidelity of *what the choice means* (which row is which track, what
  the garage changes), which is the measured table in `docs/formats/race-config.md`.
* Driver profile and cash, best laps, saved game format; read/write the original's file format if
  it is gameplay-adjacent, otherwise a compatible new format with an importer.
* Localization: the original string tables from the archive, with a fallback language.
* Attract mode and the idle timeout; the intro can be re-shot or played from the user's `.GDV`
  via `VideoPlayer` (presentation).

**Exit criterion.** A scripted click path through every v1 screen produces the same state writes as
the oracle; a new player can go from first launch to a race and back without a console.

**Artifact.** Front-end scenes/prefabs, UI tests, save format doc.
**Risk.** Medium.  The garage and configuration screens are broad; the oracle coverage from step 0
is the safety net.

**Progress (2026-12-13): the menu widget and the first two screens are decoded and built.**
`docs/formats/mainmenu.md` is the design of record: the list widget `FUN_0004CF09` and its tree
`FUN_0004CD6B`, the row rectangles out of each `MAINBT_<n>.SPR` header (`FUN_0005B87F`), the label
stamped *into* the button bitmap with `MENUFONT` (`FUN_0005B9A4`, centred, `y = 2` - measured in guest
RAM at `0x3FA5CE4`), the hover swap to `MAINBTH<n>`, and the screen change: not a fade but
`FUN_0003259E`'s 16-bit dissolve (`0x5A4A`, `v ^= 0xB400`) at a level tweened 0 → 0xFFFF over 70
frames on entry (`0x4D13E`) and back on confirm (`0x4D1CA`).  `11_Menus.unity` holds one uGUI Canvas
per menu - `Start Menu` (`OPT1`..`OPT5`, plus the port's `QUIT` Quit Game row) and `Race Type`
(`OP11`..`OP13`) - over `MAINMENU.SPR`, with `MenuArt` compositing the rows from the user's archive,
`MenuDissolve.shader` running the original's sequence, and `MenuController` walking One Player into
the race-type screen (the other four original rows show and highlight, a race type records the
measured `0x11`/`0x12`/`0x13` word and the ten-record field, and the port's sixth row calls
`Application.Quit`).  The frame is 4:3 with the CRT's pixel aspect - 320x200 stretched to 320x240 design units, one
column 5/6 of a row, the rule `RaceHud.PixelAspect` already states - so the menu is not shown as an
8:5 box of square pixels.

**Progress (2026-12-13, second pass): the vehicle selection screen.**  `docs/formats/vehicle-select.md`
is the design of record for `FUN_000458C8`: `CH_TEAM.SPR` as the whole showroom, ten `CAR<n>_FR1..4`
sprites at the positions their own headers carry (`FUN_0005B87F`), the pointer hit-tested against
`CH_TEAMZ.ZON` (a per-row run-length map, `FUN_0005B801`) rather than rectangles, the 100 ms frame
cycle of `FUN_00047150` (the hovered craft forward to frame 4, the rest rewinding), the fade of the
*showroom's* palette to its own grey ramp (`grey = (r*0x55 >> 8) + (g*0x55 >> 8) + (b*0x55 >> 8)`,
blended at a level that triples from 0 to 0x4000 - the panel itself stays in colour, because its
pictures are drawn after the palette is re-uploaded), the sixteen-frame zoom of `FUN_0005BA9C` (the
panel's rectangle interpolated out of the selected craft's centre) and the panel itself -
`DRIVER<n>.SPR` at (27,10) with `Accept` / `Cancel` / `View` stamped into its slots in ink `0xFF`, the
three lit pictures drawn at their own header places (`0x4605a`, `(235,148)`, `(235,160)`, `(235,172)`)
and the four-record hit list at `0x4699C`.  `11_Menus.unity` gained a third Canvas (`Vehicle Select`,
one per menu), `MenuGrey.shader` does the showroom's palette fade per pixel, and `MenuController` now
walks One Player → Race Type → Single Race into it.  The *exported* driver pictures had black holes
because their palette block starts at entry 64: measured in guest RAM at `0x2B2B4` with the panel up,
the DAC below the block is a 64-step grey ramp, so `PaletteFile.TryBaseRamp` /
`ToDacImageOverRamp` and `SpriteFile.ToRgb` fill it and the 886 sprites were rebaked (baked
`driver3.spr`: 57 black pixels, its index-0 ones, instead of ~7100).  The labels turned out to be
`SMALL.FNT`, not the title's `TEAMFONT`: `FUN_0005B9A4` stamps with whatever font is current,
`TEAMFONT` covers only 32..90 and cannot spell "Accept".

**Progress (2026-12-13, third pass): the View panel.**  `FUN_00046A94` replaces the panel: `viewcar<n>.spr`
(265x178 at (27,10), the driver's name already in the picture) with the description stamped under it from
`viewcar.st0`'s `CAR<n>` in `viewdesc.fnt` - the front end's own text engine, three measured rules: the
box (33,285) with each line centred in it, a line breaking when the next glyph would reach the right edge,
and the two arguments of `FUN_00029EA8` being the *band* (130,179) the block is centred in.  The model is
the craft's `.ART` assembly turning in the window (31,14)-(287,183) about Y at one turn per 16 384 ms
(`FUN_00046EB9`), through the library's projection (`screen = centre ± v * 256 / depth`, off centre by the
record's -17..-20 rows), with the camera tilted by the record's pitch (an angle in 0x10000-per-turn units:
22.5° on nine crafts, 16.875° on craft 7 - the angle of the matrix measured at `0x46FAA`) and the material
ramps resolving through the panel picture's palette (measured DAC at `0x2B2B4`: the 64-step ramp, the
picture's 185 entries, the tail).  `VIEW<n>.MAT` is the model's library and sound bank 2 (`0x52470`) the
voice line.  `VehicleViewTests` and `VehicleViewPlayModeTests` pin the lot; which mesh chain the original's
draw body picks (the port draws bank 1, as a race does) is the one open question, with the measured
silhouettes (135x89 against 142x79) recorded in `docs/formats/vehicle-select.md` §8b.  Accept, the panel's
own `.SMP` and the caller that enters the screen are still owed; they are listed at the end of the
document.  The
attract timeout, the `.ST1`/`.ST2` switch and the screens after this pair are still
owed as well; they are listed at the end of `docs/formats/mainmenu.md`.

**Progress (2026-12-13, fourth pass): the track list.**  Accept now opens `FUN_0005AD44`'s screen
(`docs/formats/track-select.md`): STARS.SPR's 320x200 starfield (its own 248-entry palette is the whole
screen's DAC), the 176x15 `CH_TRACK.SPR` title bar at (72,3) with `CHTRACK.ST0`'s `TITL` stamped in, and
the ten `TRKBT_0..9`/`TRKBTH0..9` rows at (182, 25+17n) with each track's name stamped centred in them
(STARFONT, pen row 3, measured at 36..95x3..12 for "Arizona").  The hit test, the row-to-track
permutation at `0x54E10`, the dissolve in and out over 70 frames, the hover swap and the chosen row drawn
solid all follow the code, and `TrackSelectTests` pins them.  The globe is assembled from `GLOBE.SHP` and
`GLOBE.MAT` (four Earth materials with their `EARTH1..4.SPR` textures, plus `FLAG.SHP` on the site) at
6500 distance units, radius 2000, focal 0x100, window centre (91,109), turned to the hovered track's
(longitude, latitude) by `0x5B6D6`'s two angles and blended over the level, which is measured to spread the
visible turn across the whole 21 845 ms ramp.  The earth's four `EARTH1..4.SPR` quadrants now reach the
faces (`ShipMeshHydrator.BuildMaterials` builds a `PaletteTexturedLit` surface for any `.MAT` record that
names a picture) and the 3D pass carries its own directional light, without which that shader renders
black.  The checkered flag rides the site and rises out of the surface as the level runs.  Still owed: the
globe's **orientation** - the settled frame measured against the original puts the site (and the flag)
~69 degrees up-and-left of the disc's centre; the draw path is read and shows an *identity* object matrix,
so `TrackGlobeView.SiteRotation` is a *prototype* pending the stage that actually turns the picture - the
flag's stand on its pole, the margins outside the 4:3 frame
and the confirm gate `[0x54008]` - listed at the end of `docs/formats/track-select.md` §7.

**Progress (2026-12-13, fifth pass): the earth's texture mapping.**  The seam is closed from the code,
not by eye: the original turns a face's 16-bit texture word into a texel in `FUN_0002D99C`
(`(word * ((size-1)<<16 | 0xFFFF)) >> 14`, i.e. `word * size * 4 - 1`) and builds its row table from the
picture's first row in `FUN_0002D91A`, so a word of 0x4000 is the picture's last texel and row 0 is its
top.  `ShpMeshBuilder.TexelCoordinate16`/`PictureCoordinate` and `ShipMeshHydrator.ProjectPicture`
implement it per material slot with V flipped for the sprite upload and the picture clamped instead of
repeated (`TrackSelectTests`).  The four pictures were read out of `GLOBE.SHP`'s own words: each material
quarter (x sign, y sign) carries one whole 200x200 picture over the full u and v range, with u mirrored
between the +X and -X halves, so `EARTH1`/`EARTH2` are the northern strip and `EARTH3`/`EARTH4` the
southern, joining at the +/-Z meridians.  The mapping was checked against the oracle's framebuffer: the
best-fitting orientation reproduces the frame's mean colour to 3/255 and its texel indices up to a
one-to-three-texel scatter - and that fit is what showed the globe's orientation to be a prototype.

**Progress (2026-12-13, seventh pass): the turn's speed and where the site goes.**  Two things the eye
gets immediately were wrong and are now measured off the original rather than taken from the raw step:
the level ramp `[0x5b4d0]` 0 -> 0x4000 takes **~1.33 s**, not 21.8 s (53 samples of 25 ms across a hover
change, beside the dissolve's 70 frames), so the turn and the flag's rise are no longer 16x too slow; and
the hovered site is **not** centred on the disc - ten settled row frames, one per row, fitted with the
same rasterizer as the texture work, put the site at `(-0.16, 0.36, -0.86)` in view space (about 21
degrees above the centre, 9 left) with meridian north at `(0.17, 0.94, 0.31)`, so the original looks at
the globe from above-left and the flag is always seen standing.  `TrackGlobeView.SiteRotation` now aims
the site and the meridian there, which reproduces the ten fitted rotations to a mean of 23.6 degrees; the
rule that produces those directions is still unread (the object matrix is the identity), and the flag
stands with its pole radial along the site (`SiteStand`), as `FUN_0002260a`/`0x22b40` compose it.

**Progress (2026-12-13, sixth pass): the 3D pass read out of the listing.**  The globe/flag draw is now
known in full detail: `FUN_0005B29D` calls `FUN_0005B4D2` with the hovered track id, the level and
`EDI = 0x5b4be`, the matrix a draw uses (`FUN_00025D5C` patches it and the position into six dwords inside
`FUN_00025D80`, which hands the matrix to `FUN_00026216` = `0x228A0` + `0x1DC1A`).  The globe is drawn at
`(0, 0, 6500)` with that **identity** matrix, which nothing ever writes - so the screen code does not
rotate the mesh at all - while the flag is drawn twice with complementary depth gates (`z - 0x157c` XOR
`[0x5b6ac]`), at `site x 2000` with `z + 6500`, in the site's own frame (`0x5b6c4 = basis(site) x
Rot(0xc000) x EDI`) and lifted along that frame's row 1 by `level * 0x280 >> 14`.  The earth's picture
nevertheless turns with the hover (99 % of the disc's pixels differ between the settled London and
Arizona frames, in every quadrant), so the turn is applied downstream of the object matrix; the unread
sites are `FUN_00022734`, `FUN_0001A816`/`FUN_0001A732` and the view record's other fields.
`TrackGlobeView.SiteRotation` therefore stays a labelled prototype, and the flag's stand is owed the frame
derived above.

**Progress (2026-12-13, eighth pass): the garage screen.**  The screen after the track choice is now
drawn from the original's own data and geometry (`docs/formats/garage.md` §7): the four rows at
`(13,83)-(113,105)` and 28 apart with the labels read out of the archive's `garage.st0` block (they are
*not* in the hardware image - `BUT1..BUT4`, `WEP0..WEP2`, `REP3`, `CANC`), the loadout panel `GARBOX1` at
`(137,83)` with its seven lines, and the three grid panels `GARBOX2/3/4`.  Two findings replace guesses:
the pod chooser is four rows with `Load...` as a header over Left Pod / Right Pod / Ok (only three rows
are in `FUN_0004BF26`'s hit table, which is why its two purchase paths are hit rows 1 and 2), and the
panel/grid font is the 6x6 `GARWEAP`, not `MENUFONT.FNT` - the original's `Cash: $750` spans 38 pixels
and the port now lands on the same 38 within one pixel, where `MENUFONT` would have been 86 wide.  The
canvas scales with `ScreenMatchMode.Expand` against the 320x240 reference like the scene's other menu
canvases, so the 4:3 frame keeps its size and the surplus width is the black surround (matching by width
cropped the top and bottom).  The garage is a canvas in the scene like the rest of the front end - a
`BlackBackground` image that stretches with the canvas plus the five layer objects the screen component
references - and nothing about it is built at run time.  Still owed: the button chrome routine, what
`CNFBLOCK.SPR` is blitted for, the systems' item tables, and the race set-up after Start Race (the port
goes straight to `20_Race`).

**Progress (2026-12-13, ninth pass): the garage in the scene, the craft and the race hand-off.**
`20_Race` was arriving black because the scene's `GameBootstrap` sat on the race's content root and
destroyed it as a duplicate instance whenever the front end's persistent bootstrap was alive; the
bootstrap now has its own `Bootstrap` object there and Start Race reaches "PREPARE TO RACE" with the
machine's 10 driver records.  The garage's hangar is the craft's own pair of pictures,
`GARAGE<n>A`/`GARAGE<n>B` for the zone the showroom accepted (each pair differs from the plain
`GARAGEA`/`GARAGEB` by the ~4000 pixels of the suspended craft, and vehicle 0's pair shows a different
craft), so `SelectedVehicle` is carried from Accept into the garage.  The systems row now opens
`GARBOX4` - one row of four cells, three upgrades and cancel - with the panel's own names; its prices are
still unread, and `FUN_0004DB5F`, which the garage notes used to call the systems screen, turns out to be
the serial/modem text-entry screen.

**Progress (2026-12-14, tenth pass): the race is started on the track the front end picked.**
Start Race published nothing, so `20_Race` always booted the words its inspector carries - track 6
(Arizona, `CAN`) - whatever the Choose Track row had answered with, in the machine *and* in the picture.
The hand-off is now the original's own words: `MenuController` publishes the mode `[0x543F0]` and the
track id `[0x543FC]` as a `RaceConfig` on the persistent `GameBootstrap` and loads the scene, and
`RaceSession.Awake` takes them before it loads anything (`RaceConfig.Track`, the same struct the fixture
boot writes into the guest).  The scene stays **one scene**: its track object (a plain placeholder, or
one `RaceSession` creates at runtime) is pointed at the chosen track by `TrackMeshHydrator.ShowTrack`,
which rebuilds it from that track's own `.TRD`/`.TRC`/`.MAT`/`.PAL` on the runtime path - which is how
every other content object in the scene already works ([asset-pipeline.md](./asset-pipeline.md)).  Ten
per-track scenes
would be ten copies of the same camera, HUD and mirror to keep in step, and the track is data, not
layout ([formats/garage.md](./formats/garage.md) section 7.6).  Still owed and named there: the vehicle
and the loadout are published but not carried into the machine, and the no-fixture measured walk has no
route to another Choose Track row (it now says so instead of silently racing Arizona).

**The machine needed two corrections to follow the track** (both measured, both in
[formats/race-config.md](./formats/race-config.md) "The id lives in two places").  The setup does not
read `[0x543FC]` for everything: `FUN_000586F2` takes the id in **AX** and saves it to `[0x592D6]`, and
the globe loader, the per-track tables and the start grid read that copy while only the asset loader
reads the word - so the first port switched the `.TRD/.TRC` the scene drew and left the grid and the
gameplay on the fixture's track (record 0's slot `0x1EB2`, CAN's last slot, with Amazon asked for).
`slip_race_config_set` now writes both and patches `AX` when the fixture is entered at `0x586F2`.  The
second was a real translation gap the choice exposed: Egypt issues command 4 of the dispatcher
`FUN_0003F2C8` and `0x3FF2C` had no body, so the machine stopped on
`call to 0x0003ff2c, which is not inside any translated function` at poll 40 484 410 - five
pointer-table entries are in `tools/ghidra/extra32.txt` now.  Measured after both: all ten track ids
boot in `machinecheck` (200 frames each, ten records, each track's own start slot), Egypt runs to
34.9 s of racing with 9 of 10 craft travelling, and the fixture's own race is still byte-identical to
the harness reference (`parity: identical`, 60 frames).

**The race boot is covered (2026-12-16).**  The machine's load and the original's spawn pass take
a moment, and until the spawn writes the player's entity handle and world position the scene's
camera reads the origin - an arbitrary view.  `RaceLoadingScreen` (added by `RaceSession`) puts a
full-screen black overlay with "Loading" above the HUD and camera from the first frame, and fades
it out over 0.35 s once `RaceSession.PlayerAtStart` holds: the player's entity exists, has a
non-zero world position, and both frames the presentation blends are past that spawn.  Verified
in Play Mode on the Single Race fixture (`RaceLoadingPlayModeTests`).

**The spawn frame starts the race timeline (2026-12-19).**  On the fast runtime the first
`slip_step` after adoption (the original's spawn pass and the rest of its track load) finishes in
~0.24 s but advances the guest clock by **5.4-6.7 s** (CAN 5 443 ms, CHICAGO 6 714 ms).  Pacing
from the adopted frame then held every later frame back until real time caught up with that jump,
and the presentation's delay (`1.3 x span`) kept the pre-spawn adopted frame in the blend, so
`PlayerAtStart` stayed false and the loading cover stayed up for the whole jump (measured ~8 s
after the boot's 0.36 s).  `RaceSession.RebaseAfterLoad` now makes the frame that places the
player the start of the pacing and presentation timeline (history and delay reset on it;
`_spawnRebased`).  Measured in the Editor: click Start Race -> cover gone in ~1.2 s (0.36 s boot,
0.24 s spawn frame, 0.35 s fade); `RaceLoadingPlayModeTests` asserts the cover lifts on the spawn
frame rather than after the load frame's clock jump.

**Progress (2026-12-16): the Configuration screen is its own scene.**  `docs/formats/configuration.md`
records the decode and the implementation: `FUN_000472fb` / `FUN_0004746a` (root) and `FUN_0004796a`
/ `FUN_00047a67` (General) with the measured hit tables (`0x4754c`, `0x47c44`), the `FUN_0005609f`
button routine (`GARAGEA`/`GARAGEB` interior slices, border indices `0x25`/`0x2b`/`0x0a`), the five
General values and their image globals, `CNFFONT`'s palette (`FontPaletteTable` -> `garagea.spr`,
re-baked; `TmpFontBuilder` now keys glyphs under their CP437 Unicode character so the French/German
tables render), `CNFBLOCK.SPR` at (163,65) when `[0x47230] == 0`, and the option-list arrays.
`Assets/Scenes/12_Configuration.unity` is a pure uGUI scene authored in the asset - Canvas,
`Image` backdrops/borders/CNFBLOCK, 14 `Button` rows and 19 TMP labels on the baked `cnffont.fnt`
asset with `TmpFontHydrator`s - nothing is built at runtime.  `ConfigurationScene` loads it
additively: `MenuController` from the start menu's OPT4 row and `RaceSession` from the in-race pause
menu's Configuration row while the simulation runner is frozen (from the race the screen is in the
`[0x47230] == 0` context, so Difficulty is locked and covered by `CNFBLOCK`).  The pause popup itself
is `docs/formats/pause-menu.md`: Escape opens the original four-row Continue Race / Configuration /
Quit Race / Exit To Dos uGUI menu in `20_Race` and freezes the runner; closing Configuration returns
to the paused popup, Quit Race loads `11_Menus` and Exit To Dos calls `Application.Quit()`.  Every setting saves immediately to the portable
`slipstream-config.json` beside the executable (the Editor uses the project folder), with the
shipped image's defaults; `RaceHud`'s speed unit follows `speedDisplay`.  `ConfigurationTests` and
`ConfigurationPlayModeTests` cover the tables, the palette/crops, the settings file, the language
cycle and the real additive scene.  The race's `RaceHud`, `RaceMinimap` and `RaceMirror` now consume
`speedDisplay`, `trackMap`, `rearMonitor` and `weaponsMonitor` live (`docs/formats/configuration.md`);
the weapons monitor tracks `[0x43237]` and draws the active player shot's pose and `TIME.FNT` weapon
name in the shared mirror box.  Controls, Difficulty and Sound are implemented
(`docs/formats/configuration.md`; Controls has the Player Controls and conflict dialogs, with
the calibration dialog kept internal after the two menu buttons were omitted, and the exact
`SMALL.FNT` 8 px solid `0x18` text, `0x37` row fill and `CONBLOCK` overlay; the conflict dialog
uses `CNFFONT` titles and Ok labels, the `FUN_000491AE` blue-bordered `JOYCAL`/`JOYCALD` button
slices and `SMALL.FNT` justified messages).

**Progress (2026-12-17): one front-end UI system, and the language applies everywhere.**
All front-end uGUI screens in `11_Menus.unity` are now authored scene content with serialized
references - `ScreenText` only places text.  The missing Vehicle Select and Track Select layers were
added to the scene (`Craft 1..10`, `Title`, `Portrait`, `Slot 1..3`, `Model`, `Description 1..5`,
`Globe view`, `Title text`, `Row 1..10`/`Row text`) and the screens no longer construct UI
elements at run time.  `Localisation` (`Game/Content/Localisation.cs`) maps the language word to `<stem>.st<n>`;
`MenuScreen`, `VehicleScreen`, `TrackSelectScreen`, `VehicleLoadoutScreen`, `ConfigurationScreen` and
`RaceHud` subscribe to `ConfigurationSettings.Changed` and refresh live.  `TmpFontHydrator` rewrites
scene `.st0` bindings to the current language.  Verified by `LocalisationTests` (three tables for
every implemented screen, the maximum five View lines), `MenusLocalisationPlayModeTests` (the real
`11_Menus` scene relabels to French live, including the garage on activation) and the updated
`VehicleViewPlayModeTests` (View from the authored scene).  Controls, Difficulty and Sound are
implemented (`docs/formats/configuration.md`); the race monitor and track-map options are wired
(`RaceMirror`, `RaceMinimap`).

**Progress (2026-12-17, second pass): the Two Players → Split Screen menu flow.**
The list tree (`FUN_0004CD6B`), the link dispatcher (`FUN_0004D485`) and the mode branch
(`FUN_000557B6` at `0x55ADF..0x55B85`) are read and transcribed into `MenuController`
(`docs/formats/mainmenu.md`, `docs/formats/vehicle-select.md`): `OPT2` opens the link-type menu
(**LNK1..LNK4** in the original; the port's `Two Players` canvas keeps only **LNK1**, Split
Screen - the Serial / Modem / Network rows are removed, not implemented), LNK1 writes `[0x543F4] = 1`
and opens **OP21..OP22**
(Head to Head / Single Race), whose rows write `[0x54440]` = 2 or 10 and mode `0x12`.  The mode
branch then runs the existing `VehicleScreen` for player 1 and, with `[0x543F4] == 1`, again for
player 2 (entered with player 1's vehicle in `[0x457F4]`, so the pointer refuses it and
`CAR<n>P1.SPR` is drawn at the `0x47128` table position; the `TITL` ↔ `PLY1`/`PLY2` title
alternation is now gated on `[0x543F4] == 1` as `0x47151` is), the existing `TrackSelectScreen`
once (a cancel restarts player 1's showroom, `0x55B3B`), and the existing
`VehicleLoadoutScreen` twice (`FUN_0004BAEE(1)` then `FUN_0004BAEE(2)` at `0x55B72`/`0x55B85`,
player 1's Start Race opening player 2's garage with player 2's craft).  `11_Menus.unity` gained the
two scene-authored menu canvases (`Two Players`, `Two Player Type`) and the `Reserved` image on
`Vehicle Select`; `VehicleTests` pins `CAR<n>P1.SPR` and the table, and
`TwoPlayerFlowPlayModeTests` walks the whole menu flow in the authored scene.

**Progress (2026-12-18): the split-screen two-player race.**
Player 2's Start Race now publishes `RaceConfig.SplitScreen(...)` and loads `20_Race`
(`docs/formats/race-config.md` "Two players" has the words and the measurements).

* **Machine (native, `tools/recomp32/plugin32.c`)** - `slip_race_config` carries `two_player`,
  `second_vehicle`, `has_second_loadout` + `second_loadout` and `field`; `slip_race_config_set`
  rebuilds the driver records the way `FUN_00058448` builds them with `[0x543F4]` = 1 (both player
  records, their field indices, the AI records renumbered and given the remaining eight vehicles
  and their per-vehicle weapons), writes `[0x543F4]`, `[0x54402]`, `[0x543F8]`, `[0x543FA]`,
  `[0x54440]`, `[0x54444]` and applies both loadouts.  **No new fixture**: the single-race
  ten-record fixture is patched.  Player 2's controls are `slip_set_controls2`, the second binding
  record's scan codes (`0x492CA`).  Measured with `tools/machinecheck --two-player` (new flags
  `--two-player`, `--second-vehicle`, `--field`, `--drive 1|2|3`): ten records with `+0x02` 0/1/2…,
  the two vehicles, all ten distinct, and only the driving player's craft moves.
* **C#** - `RaceConfig.SplitScreen`, `OriginalMachine.SetRaceConfig(RaceConfig)` /
  `SetControls2`, `MachineHost` passing the whole config, `DriverRecordTable.PlayerSlot` /
  `FindPlayerRecord`, `InputRouter.SampleSecond()` with the P2 actions (`P2Throttle` M, `P2Fire` X,
  `P2SelectWeapon` Z, `P2Yaw` P/O, `P2Pitch` Q/A - added to `InputSystem_Actions.inputactions`).
* **Scene and presentation** - `20_Race.unity` gained `Player 2 Camera` (Camera + `RaceCamera`
  `player = 2`) and `HUD 2` (a copy of the HUD canvas with its own `RaceHud`/`RaceSight`,
  `player = 2`), both inactive until `RaceSession` sees a two-player race.  `RaceCamera` sets its
  `Camera.rect` from `FUN_00044812`'s two viewports; `RaceHud` moves each player's HUD to its
  viewport's rows and the 20-row two-player console (`CONS_TH<n>`/`CONS_BH<n>`, `TURBO_H`, no
  READY line); `RaceSight` maps its camera-local projection through the camera's rect and reads
  the owner's record; `RaceAtmosphere` unions the two views' masks for the scenery objects and
  re-points the per-panel shader data per camera; `RaceMinimap`, `RaceMirror` and `RaceComments`
  stand down in a split race (`0x58B32`); `Player 2 Camera` carries its own `RaceRefuelEffect`.
* `SplitScreenTests` (EditMode) pins the two viewports, the console rows, the `+0x02` records and
  the per-owner weapon lookup; `InputTests` pins the P2 keys; `TwoPlayerFlowPlayModeTests` asserts
  the published split config (`GameBootstrap.DeferSceneLoad` keeps the single-mode scene load out
  of the test runner's scene).

**Progress (2026-12-18): the Practice mode.**  The One Player → Practice row was the last inert
one-player mode (`MenuController.Confirm` only opened the showroom for Single Race); it now runs
the original's Practice branch (`FUN_000557B6` at `0x55A16`) end to end.

* **Front end** - confirming OP11 row 0 records mode `0x11` / `[0x54440] = 10` (as the menu's
  `0x4CED6` does) and opens the vehicle showroom `FUN_000458C8`, like Single Race; Accept leads to
  Choose Track `FUN_0005AD44`.  A confirmed track on the Practice path calls
  `MenuController.StartPracticeRace` instead of opening the garage: the branch has no
  `FUN_0004BAEE` call and no countdown `0x5BC8C`, so `[0x54444] = 1` and `FUN_000586F2` runs
  directly (`0x55AD0`, docs/formats/race-config.md "Where the setup begins").  Cancel in the track
  list still returns to the showroom, as `0x55A16` restarts the branch.
* **Craft** - the showroom's accepted zone is `FUN_00058448`'s AX to `FUN_0005854F`; the fixture
  (`race-0x11.slips32`) holds one record built with the measured default craft 7, so the plugin's
  new `apply_practice_vehicle` writes the vehicle into record 0's `+0x00` and into `[0x543F8]`
  (the console index at `0x43CF8`) when `slip_race_config_set` sees a Practice fixture
  (`RaceConfig.Practice(trackId, vehicle)`).  The rest of the Practice record is
  vehicle-independent (`0x5854F` writes the fixed cash 750, empty weapon block and field index 1).
  Measured: `tools/machinecheck --plugin build64plugin --no-reference --no-image --fixture
  build32/cfg-practice.slips32 --mode practice --vehicle 3 --track 6` -> `record 0: vehicle 3 ->
  racer2.art`, one record, phase `0x11`, track 6; the default fixture (vehicle 7) still matches
  the harness reference on 20 frames.
* **Race** - `20_Race` boots from `race-0x11.slips32` with the chosen track (the plugin writes
  `[0x543FC]`, `[0x592D6]` and AX), presents one craft (`RACER<vehicle-1>.ART`), no countdown and
  no results screen; `OnRaceLoopReturned` already returns to `11_Menus` for Practice (no results
  or best-lap update, `docs/formats/results.md`).  The front-end walk fallback still runs the
  measured script's craft and now logs a warning when the requested vehicle differs.
* **Tests** - `PracticeModeTests` (EditMode: the config's words and validation) and
  `PracticeFlowPlayModeTests` (PlayMode: the authored `11_Menus` flow One Player -> Practice ->
  showroom -> Accept -> Choose Track -> race published with mode `0x11`, track, craft and no
  loadout/garage; and the race booted from the Practice fixture with 1 record, vehicle 3,
  CON2 console family and no countdown).
* **Championship track introduction, preview and series** - the `0x55C09` branch's showroom ->
  round track -> `0x573b7` intro -> `0x57a79` track preview -> `0x573b7` IN1 report -> `0x4baee`
  garage flow is built: the authored `Track Introduce` and `Track Preview` canvases in
  `11_Menus.unity`, the `TrackIntroScript` / `FaceAnimScript` / `AnnotationFile` readers,
  `FaceAnimator` interpreter, `TrackIntroArt`, `TrackPreviewView` and `TrackPreviewScreen`;
  `docs/formats/track-intro.md` and `docs/formats/track-preview.md` are the records.  The track
  introduction shows its localised caption and runs the lip-sync face stream in every language
  (2026-12-22; the original hides non-English captions with Speech On and gates the lip-sync slot
  to English).  The
  preview's flight and `FUN_0003bd0d` progress are the original machine's, running from a
  preview fixture captured at `FUN_00057a79`'s entry (`MachineHost.StartPreview`).
  The series after the race is now implemented too (2026-12-19): `ChampionshipSeries`
  transcribes the points/prize tables (`0x556E8`, `0x556FC`), the `FUN_000561cf` standing
  order (ties to the later record), the `0x543E4` lengths, the `0x54E0F` round tracks and the
  `0x55DAD..0x55DD7` grid reversal; `MachineHost`/`OriginalMachine.SetChampionship` install the
  series into the native race (`slip_championship_set`) from `race-0x13.slips32` when present,
  otherwise the Single Race fixture with mode set to `0x13`; `ChampionshipStandingsScreen`
  presents the scene-authored `Championship Positions` (`FUN_0005623e`) and `Final Positions`
  (`FUN_00056ff0`) canvases in `11_Menus.unity`; `MenuController` advances rounds after
  Continue, reopens the next round's intro (no showroom) and seeds the garage from the carried
  cash/loadout.  The round-1 field is now rebuilt by `FUN_00058448`'s rule from the fixture's
  own shuffled vehicle table at `0x586C9` (`slip_championship_set`, 2026-12-20), and the save's
  per-record damage/weapon/turbo/system words reach the next race setup (`slip_champ_record`
  carries them; the original `+0x201` reset then clears damage, as measured).  Still
  owed from this branch: the walk fallback's craft/track are still the measured script's; the
  preview's effect audio remains as noted above.

**Progress (2026-12-19): the Saved Game screen and `SLIPSTRM.SAV`.**  `docs/formats/save-game.md`
records the decode of `FUN_00053318` (main-menu OPT3 load screen), `FUN_00053536` (Save Game from
Championship Positions) and `FUN_000536e2` (name entry): `SAVED.ST0/1/2` (`CHSE`, `CHS1`, `ENTR`,
`LOAD`, `NOGA`, `CANC`), `RES_GAME.SPR` palette, `RES_GL1..6.SPR`, the 48 `RES_G0<slot>..RES_G7<slot>.SPR`
animation frames, `RESGAMEZ.ZON` zones, `SMALL.FNT` inks/coordinates, the 60 ms slot-number and
1000 ms caret timers, the 100 px width gate and 31-character limit, the LOAD settle loop, the
no-file 129..134 tower toggles and zone 7 / Escape rules, the 0xDC-byte template, the 6 x 0x24
slot table, the appended count/round/0x32-byte compact driver records (vehicle, slot, cash,
points, standing, grid, engine/control damage, left/right weapon ids and rounds, turbo, systems,
AI class), the ignored checksum and the `0x5596e`/`0x55d98`/`0x55dad` menu flow.
`SaveGameFile`/`SaveGameBridge` implement the format and series mapping (keeping the full
compact record in `ChampionshipSeries.Entry`), `SaveGameScreen` runs both modes, the scene-authored
`Saved Game` Canvas (background, 6 slots, 6 highlights, prompt/slot-name/cancel/entry/name/caret
labels) is in `11_Menus.unity`, and `MenuController` wires main menu OPT3 and Championship
Positions Save Game/Escape: Cancel returns to the positions screen and a successful save
continues to the next round.  `SaveGameFileTests` covers the bytes/append/checksum/corrupt slots/
CP437 names/series bridge; `SaveGameScreenPlayModeTests` and `SaveGameFlowPlayModeTests` cover the
authored screen, name entry, load/save and Championship resume.  `slip_champ_record` carries the
compact record's damage/weapon/turbo/system words too (2026-12-20), so `slip_championship_set`
writes every loaded record word into the driver table; the original `+0x201` race-start reset
clears the damage words while weapons/turbo/systems survive.

**Progress (2026-12-19): the view keys and all nine cameras.**
`docs/race-screen.md` Â§3 now carries the keys as the **scan codes** they are (`0x3B..0x3F` = F1..F5,
`0x40..0x44` = F6..F10; the earlier reading of them as the characters `; < = > ?` / `@ A B C D` is
corrected there), the view-name display and the state each view routine keeps its camera in.

* **Keys -> machine.** The ten function keys are actions of the input asset (`ViewCockpit` ..
  `ViewExternal`, `P2ViewCockpit` .. `P2ViewExternal`, `InputTests` pins the bindings and the scan
  codes of `RaceViews`).  A press is delivered as a key tap - new `slip_tap_key` in `plugin32.c`
  (make at the next frame boundary, break one frame later, queued up to 8 per frame) with
  `OriginalMachine.TapKey` - because `FUN_00043EA3` polls the guest's own key table with
  `FUN_000204F5`, which tests **and clears** the table word.  The machine's selector therefore does
  the work: the 4 <-> 8 toggle of F2, the single-player check that ignores the player-2 column, the
  activate routines (`0x44DD2` chase, `0x45181` TV) and the `0x1770` view-name timer.
* **Re-emitted translation.** The two view routines the keys reach that the linear sweep had
  decoded wrong are fixed: `0x44E10` (three instructions of Chase `0x44DFE` were decoded one byte
  early over `MOV [0x44F40],EAX` .. `MOV ESI,0x42DD8`) and `0x45356` (the head of Camera Dropped was
  undefined inside the padding behind `0x45344`) - `tools/ghidra/extra32.txt` plus the persisted
  `RepairEntry` bodies, re-emitted (`tools/README.md` "The 32-bit code emitter").  `machinecheck
  --mode single --frames 80` is identical.
* **Camera.** `RaceCamera` reads, once per original frame, the machine's view index
  (`0x42DAE`/`0x42DB0`) and name timer (`0x42E04`/`0x42E06`), and for the modes whose routine keeps
  its camera in its own words the pose it rendered with - Chase `[0x42DC0]`/`[0x42DCC]` + basis
  `[0x44F52]`, External craft `[0x4515D]` + basis `[0x4516B]` + distance `[0x4517D]`, Dropped the
  chase position + aim basis `[0x453A6]` - because entity record 0 (which the routines write) is
  overwritten by the mirror and console passes afterwards.  Cockpit (3) and Rear (5) ride the
  presented craft pose (Rear = a 180-degree turn about the camera's up axis, the craft matrix with
  rows 0 and 2 negated at `0x44F7E..0x44F91`); TV (6) is the station `FUN_00045196` chose, read
  from `[0x430F4]` (so its hysteresis state `0x430EC`/`0x430F0`/`0x45340` is the machine's own),
  plus `0x2260A`'s basis; the machine-written
  poses blend between the last two original frames (`RaceSession.PresentedFrames`).  The player's
  own craft is drawn in every view except the cockpit (`RaceSession.SetOwnCraftShown`).
* **HUD.** `FUN_00044654` draws the row's name with TIME.FNT in ink `0xFF`, centred across columns
  `0..0x13F`, on row `y0 + 0x0E` while the timer runs - `RaceHud` shows the `ViewName` TMP label
  (row `ViewY0 + 0x0E`, palette index `0xFF`) for `RaceCamera.ShowViewName`; when the scene has no
  such label the HUD makes a copy of the finished-position line instead.
**Progress (2026-12-18): the finished-position camera (race view mode 2).**
The run-out the original plays when a human record finishes is now presented
(`docs/race-screen.md` §3 row 2, §8, `docs/formats/race-config.md` "Difficulty / number of laps").

* **View index** - `RaceCamera` reads `[0x42DAE]` (player 1) / `[0x42DB0]` (player 2) once per
  original frame (`OriginalFrameAdvanced`, the `RaceComments` pattern); when the word is 2
  (`FUN_000441E2`, called at `0x5A69A` when `FUN_0005A4EC` writes the record's finished byte) the
  new `RaceViewMode.FinishedPosition` wins over the port's own view keys and clears the view-name
  timers.
* **Camera** - `FUN_00044CCC`: `CameraFile.Nearest` of the presented craft's 16.16 position over
  the track's `.CAM` (loaded beside `.TRD`/`.TRC` as `RaceSession.Cameras`; the original copies the
  same 720 bytes to `0x42E1C`), camera at the station, orientation from `FUN_0002260A`'s basis
  (column 2 = direction craft − station, column 0 = horizontal `(z, 0, −x)`, column 1 = `dir ×
  right`, the `0x22690`/`0x226a4` constants straight up/down).  The craft is drawn while the
  station camera is up (`RaceSession.SetOwnCraftShown`); `RaceAtmosphere` follows the new position.
* **Line and HUD** - `FUN_00044CCC` does not call `FUN_000453B8`: the HUD text (clock, lap-time
  line, lap, speed, rank sprite, countdown) is hidden and the console compositor's art, bars and
  gauges stay.  A scene-authored `Finished Position` TMP label (TIME.FNT, ink `0xFE`, centred at
  `y0 + 5`) on each of `HUD`/`HUD 2` shows `"Finished Position " + (rank & 0x7FFF)`.
* **Tests** - `RaceFinishCameraTests` (EditMode: the station pick's `-1` skip, tie to the lower
  index and 16.16 units; the basis axes and the straight-up/down constants) and
  `RaceSceneFinishCameraPlayModeTests` (PlayMode: the original's finish path writes 2, the camera sits at
  the nearest station aiming at the craft, the line shows the rank, the HUD text is hidden and the
  results screen appears after the 5 000 ms run-out).

**Progress (2026-12-17, third pass): the race results, the best-lap book and the Best Drivers screen.**
The tail of a Single Race is read and transcribed (`docs/formats/results.md`): the race loop
`FUN_000586F2` returns into the front end (`0x55BC9`), which shows the results screen
`FUN_0005A820`, then runs `FUN_000422EC` - the fastest-lap update with its name entry
(`FUN_00042389`) - and jumps back to the menu loop (`0x55C04`).

* **End of race** - the machine's entry *is* the race loop, so `OriginalMachine.Ended` after
  `Step` is the normal end: `FUN_0005A461` has written the totals and the teardown has run.
  Measured with `tools/machinecheck --fixture build32/race.slips32 --finish <polls>` (new flags
  `--finish`, `--ai`, `--laps`): 5 000 ms after the player record's finished byte is set, the
  countdown at `[0x5440C]` runs out and the entry returns with `[0x592D4] = 0`.
  `RaceSession` then freezes the runner, re-reads the state and presents the results itself -
  the original's own screen code lives beyond the fixture's call chain.
* **Results screen** - `RaceResults` (`Game/Race/RaceResults.cs`) with a scene-authored Canvas in
  `20_Race.unity` (`Results`: `Background` = RACERES.SPR, `Title` + `Replay` + `Continue` frames
  of four one-pixel edge Images and a TMP label, ten rows of three TMP labels).
  `RaceResultsModel` holds the table's rules (rows by rank, the names at `0x54E98`, `MM'SS"hh`
  from `FUN_00017DB4`, AI rows in RESULTSA, the announcement ids and WIN/LOSE.HMP).
  Fonts: `FontPaletteTable` now names RACERES.SPR for RESULTSA/B and BESTBACK.SPR for BESTDRV
  (rebaked); the two results fonts are built per screen by `ScreenFonts`, which `RaceResults`
  assigns to its title, button and row labels (the baked font is stripped in the player).
* **Best-lap book** - `FastLapBook` (`Game/Race/FastLapBook.cs`): the ten 3-entry tables with the
  shipped defaults, `Record` = `FUN_000422EC`, `TryUnlock` = the `0x5A82F` step on the ladder at
  `0x54E1A`, saved to `slipstream-records.json` beside `slipstream-config.json`.
* **Best Drivers** - `BestDriversScreen` (`Game/Menus/BestDriversScreen.cs`) with a
  scene-authored Canvas in `11_Menus.unity` (`Best Drivers`: BESTBACK.SPR, the title, `<`, `>`,
  `Ok`, three entry rows of icon, twin backdrop, name, time and caret); `MenuController` opens it
  on `OPT5` (`Show(0)`) and, for an entry the results left behind (`GameBootstrap.QueueNameEntry`),
  in name-entry mode (`ShowNameEntry`), which is `FUN_00042389`.  Its staggered row dissolve
  (`FUN_0004292A`: levels 0 / -0x8000 / -0x10000, step `((delta_ms >> 2) << 16) / 1000 * 0xC000
  >> 14`, reset on every `<` / `>` step) draws each 256x46 row through `MenuArt.Pattern(256, 46)`
  - the row root's BESTDARK backdrop, icon, BEST3DBK, craft window and caret on
  `Slipstream/Menu Dissolve` in its row-space mode, the name and time on the font's
  `Slipstream/TMP Bitmap Palette` material - and `HudContent.Palette` reads a `.SPR` palette
  source's trailing block (BESTF* through BESTBACK.SPR).  `MenuArt.Pattern` caches one texture
  per size.  The row-space mapping is in the canvas root's local space (what a UI vertex is in):
  the fragment's `v.vertex.xy` against the row's rect measured through the canvas, so the authored
  screen's 1.2x vertical stretch and the CanvasScaler are both handled (world position, mesh-local
  vertex and `SV_POSITION` were each measured wrong in Play Mode).  The craft window is
  `BestDriversModelView`: a 48x44 RenderTexture with the original's off-centre projection (focal
  0x100, centre (230, 22)) and `RACER<n>.SHP` at 0xF7D0, turned by the screen's shared basis
  0x42020 (`TurnAngle`/`TurnBasis`: pitch A about right, roll 2A about forward,
  re-orthonormalised; it keeps turning every frame and is not reset by a step or an open).  Each
  window has its own layer (28/29/30): the three crafts sit at the same place down their own
  view axis, so one shared layer drew all three stacked in every window.  Verified in Play Mode
  with screenshots of the dissolve at 500 ms, 1.5 s and 3 s (pixel holes over picture, text and
  craft; then racer0/racer1/racer2 distinct).
* Tests: `FastLapBookTests` and `RaceResultsTests` (EditMode), `ResultsPlayModeTests` (PlayMode).
* **Previously owed, all implemented**: the `[0x422E4] & 1` Best Drivers idle timeout
  (`BestDriversScreen.Show(trackIndex, callerFlag)` / `AdvanceIdleTimeout`, pinned by
  `ResultsPlayModeTests`), the Choose Track gate on `[0x493E6]` (`FUN_0005B339`,
  `CHTRACKB.SPR` overlays and the `0x5B1B6` `JG` refusal, wired from `MenuController.OpenTrack`
  and pinned by `TrackSelectTests`, `PracticeFlowPlayModeTests` and `TwoPlayerFlowPlayModeTests`),
  and the Championship branch after the results (`ChampionshipSeries`, `0x561CF`/`0x5623E`/
  `0x56FF0`/`0x55DAD`, covered by `ChampionshipSeriesTests` and the Championship PlayMode tests).
  The REFINERY cheat is implemented too: typing the word at any menu list toggles `[0x53FC8]`
  and shows the `0x4D463` line "Cheating will get you everywhere." in SMALL.FNT at pen row 190
  (`CheatState`, `MenuController.ProcessCheatInput`, scene-authored `Cheat Message` labels on the
  four menu canvases); the switch bypasses the Choose Track gate at `0x5B1A4` and makes the
  garage's purchases free at `0x4C3B2`/`0x4C603`/`0x4C8C2`.  (The Practice branch's return to the
  front end is a scene load to `11_Menus`; the original's `0x55AD5` jumps to its own menu loop
  `0x557D1` - the port's front end is the scene, so that is its equivalent.)

**Progress (2026-12-18, second pass): the Replay.**  The results screen's Replay is the original's
replay, not a fresh race (`docs/formats/results.md` §1.2): the Single Race front end installs the
key recorder before the race (`0x5BC8C` -> `0x20DD8`, a 100 000-byte buffer at `0x20DA4`, record
6 or 12 bytes), the race loop records the controls each frame (`0x5BCEB` -> `0x21100`) and the
replay flag `[0x543D9] = 1` (`0x5A80C`) makes the loop restore the saved driver records
(`0x5475A` -> `0x54A68`), restore the RNG state (`0x54752`/`0x54756` -> `0x24273`) and play the
recorded controls back (`0x5BCFA` -> `0x20F0F`/`0x20F27`, paced by the guest clock).

* **Native** - `slip_replay_start(track_id)` re-enters `FUN_000586F2` on the same machine with
  `[0x543D9] = 1` and `AX = track id`; the recorder's callbacks are the one-byte `RET` at
  `0x586F1`, now an entry in `tools/ghidra/extra32.txt` (the translation is re-emitted with
  `fn_000586f1`); `slip_race_config_set`'s two-player rewrite sets the recorder's record size
  `[0x20DAC] = 12`; `simstate_build` reads the driver records through `[0x592D0]` (the live
  table; `0x54444` while that word is 0).
* **Unity** - `OriginalMachine.ReplayRace` and `RaceSession.StartReplay` hide the results canvas,
  reset the frame ring and timeline at the replay's guest clock, re-read the state, restart the
  race music and re-enable the runner; the replayed race loop's return shows the results screen
  again (`0x5A888`) and `LoadResultsDrivers` puts the array at `0x54444` (the original screen's
  `[0x5ACF0]`) into the state the screen and Continue read.  A capture or the transcription has
  no machine, so it still reloads the race scene with the same `RaceConfig`.
* The replay ends the way the original's does: `0x20F27` reports carry when the record it consumed
  was the last one and `0x58E6A` jumps to `0x591CE`, so the loop returns `[0x592D4] = 1` before
  the frame after the recording.  The replayed working table at `0x54A68` stays a frame short of
  the totals; the results screen's table is the first race's `0x54444` and identical because the
  replay is deterministic.
* Measured (`tools/replayrec`, `build32/race.slips32`, the program's AI driving the player's
  craft, the lap limit `[0x5440E] = 1` written before the setup runs): the race runs 1217 frames
  to its normal end (`[0x592D4] = 0`, ten records finished, the player's rank 9, total
  94 214 ms).  The results screen's own Replay on that machine plays 1217 frames with the driver
  records identical on every one; its entity records are new allocations, so the raw record is
  never byte-identical.  A recording of the race played back on a fresh fixture is identical to
  the recorded race in every contract field from `phase` on except two the replay moves by
  construction: `entity_records[i] + 0x80` (the driver-record pointer, `+0x624` for the restored
  copy at `0x54A68`) and the timer's `frame_delta`/`delta_scale`/`inverse_delta` (the playback
  sets them from the record, the timer tick sets them again; 754 of the frames).  The replay
  ends with `[0x592D4] = 1`, `[0x592D0] = 0x54A68`, the play cursor at the write cursor and
  `0x54444` untouched.
* Tests: `ReplayPlayModeTests`.

**Progress (2026-12-18, third pass): the debug replay.**  To replay without having to drive a
race first, a recording is kept in a file and played on a machine booted from the race fixture
(`docs/formats/results.md` §1.3).  Developer tooling only - the key exists in the Editor and
development builds.

* **Native** - the recording (`debug-replay.slipreplay`: magic, the race words, the recorder's
  layout, the driver-record snapshot, the RNG words, the race's final table, the recorder's
  records) and three plugin calls: `slip_replay_save(path)` takes it from a machine whose race
  loop has returned, `slip_replay_load(path)` installs it into a fixture machine before the
  guest starts (recorder words and buffer, snapshot at `0x5475A`, RNG, table at `0x54444`, lap
  limit, AI switch, `[0x543D9] = 1`) so the race loop's own replay branch does the rest, and
  `slip_write` writes guest RAM (debug/test use).
* **Tool** - `tools/replayrec` records the race with the program's own AI at the controls
  (`[0x5440E] = 1`, `[0x50254] = 1` set before the setup runs), saves the recording and proves it
  on a fresh fixture frame for frame; `--baseline` also runs the results screen's own Replay on
  the machine that ran the race for comparison.
* **Unity** - `Slipstream.Game.DebugReplay`: **F9** reads the recording's header, publishes its
  race (track and mode) and opens `20_Race`; `RaceSession` takes the pending recording, boots
  through `MachineHost.StartFromFixture(..., replayPath)` and treats the race as a replay, so it
  ends on the recorded race's final table at the results screen - whose Replay button plays the
  recording again on the same machine.  The recording is looked for at `SLIP_DEBUG_REPLAY`, the
  player's data folder, then `build32/debug-replay.slipreplay`.  A recording of track 6, lap
  limit 1 is in `build32/debug-replay.slipreplay`.
* Tests: `DebugReplayPlayModeTests` (records its own race, starts the debug replay, checks the
  replay's flags, its end, the recorded final table and the screen's Replay over it).

**Progress (2026-12-20): the attract screen.**  Leaving a list menu (the main menu, the race-type
menu or either Two Players screen) untouched for 30 s now plays the original's attract race
(`docs/formats/mainmenu.md`, "The attract loop"; `docs/formats/race-config.md`, "The attract
race").  The list widget arms `[0x4D376]` = 0x7530 at each screen's entry (0x4CF0F) and subtracts
the 0..1000 ms frame delta (0x4D224) in `MenuController.ArmIdleTimeout`/`AdvanceIdleTimeout`;
below zero the widget ends and `MenuController.EnterAttract` publishes
`RaceConfig.AttractRace(track, vehicle)`.  The random track and vehicle come from
`AttractSequence` - the game's own 16-bit add-with-carry generator FUN_0002428D from the shipped
seed scaled by FUN_000242C0 (0x55860/0x5587A), each draw repeated while it equals the word it
replaces - kept on `GameBootstrap` across the race scene loads.

* **Native** - `slip_race_config.attract` (plugin32.c): on the ten-record Single Race fixture it
  writes the prologue's words (`[0x543F0] = 0x12`, `[0x543F4] = [0x543FA] = 0`, `[0x5440E] = 1`
  lap, `[0x54410] = [0x54414] = 1`, `[0x50254] = 1` the player's craft on the AI, the ten-record
  field) and rebuilds the field from the guest's own shuffled vehicle table at `0x586C9` with
  the picked vehicle in record 0 and the remaining entries in the AI records - `FUN_00058448`'s
  own rule for that craft, with each AI record's weapon block rebuilt from the vehicle tables
  (FUN_00058641).
* **Unity** - `RaceSession` marks the session as attract: the pause key leaves for the menu (the
  original's quit path), and when the race loop returns it reads `[0x592D4]` - 0 repeats the
  attract race with the next `AttractSequence.NextRace()`, 1 returns to the menu.  The results
  screen and the best-lap update do not run for an attract race.  On the walk fallback (no
  fixture) the player's AI poke is set so the demo still drives itself.  The attract race never
  enters the cockpit view (view 0 hands over to TV while `[0x54410]` is set, and the dwell cycle
  is TV / external), so `RaceSight` - which now draws only in the cockpit view, `FUN_000522C0`'s
  one caller - shows no crosshair and no target lock.
* Tests: `MenuTests` (the config and the generator), `AttractFlowPlayModeTests` (the menu's 30 s
  countdown, its 1000 ms cap and the config it publishes, and the attract race's words and AI
  driver on the machine).

**Progress (2026-12-20): the startup sequence.**  After `ContentBoot` extracts and opens the
archive, `StartupSequence` in `00_Boot` now runs the original startup before loading `11_Menus`:
`INTRO.GDV` through `GdvVideoPlayer` (any key/click skips, `Finished` advances), the executable's
static `GREMLOGO.SPR` screen `FUN_000565FE` (V version line, `PATPHELAN` alternate-credit toggle,
Enter/left mouse continues), and the Software Refinery screen `FUN_00056766` (`SOFTLOGO.SPR`
backdrop, `GLOBE.SHP`+`SPDTEST.MAT` with the 200..16500/350-tick depth tween, the exact 16-bit
fixed-point rotation steps and texture-row scroll, stepped on the original 70 Hz retrace clock,
`SHADE1.FNT` two-line credits at 2000 ms per page, `REFINERY.SMP`).  The `.bat`
`LOGO.EXE`/`LOGO_S.GDV` cutscene is skipped in favour of the static Gremlin logo.
`RefineryScreen.cs`, `RefineryGlobeView.cs` and `StartupSequence.cs` hold the implementation;
`docs/formats/mainmenu.md` records the code sites.  Tests: `RefineryScreenTests` and
`StartupSequencePlayModeTests`.

### Step 6 â€” Presentation pass

**Work.**

* The Gouraud/palette shaders and the material system; the exact lighting model from the renderer
  code; flat vs Gouraud per material.
* Ship models, track scenery, sprites, explosions, the cockpit, the HUD art, the mirror, the track
  map, the damage gauges.
* Palette fades/flashes; the intro/attract visuals.
* Audio: `.SMP` â†’ `AudioClip`, a mixer (SFX/UI), voice limits, 3D panning; music is played from
  the `.HMP` entries at runtime through MeltySynth and an MIT SoundFont
  ([formats/hmp.md](./formats/hmp.md)).
* Dynamic resolution, aspect policy, cockpit layout, pixel-perfect option, the 60 fps budget.
* An `authentic` visual mode (320Ã—200 render, point filtering, no AA) and a `native` mode.

**Exit criterion.** A visual review at 4:3, 16:9 and 21:9: the craft, track and cockpit are
recognisable and coherent at every aspect; the game holds 60 fps at 1080p with dynamic resolution
on the reference machine; the HUD never overlaps the safe area.

**Status (2026-12-20): not signed off.**  The race presentation, audio and the port's
virtual-resolution setting are implemented (section 0d), but there is no dynamic-resolution pass,
no `authentic` 320x200 mode and no recorded visual review at 4:3 / 16:9 / 21:9.

**Artifact.** Shaders, materials, audio mixer, display settings.
**Risk.** Medium.  Visual fidelity is not state parity; do not let a lighting tweak change a
simulation value.

### Step 7 â€” Packaging, performance, release

**Work.**

* First-run wizard polish, error handling (missing/corrupt files, wrong release), legal notice.
* Build audit before every release build (it is an EditMode test), a release build script
  (`unity build`), an installer/launcher.
* Save migration, settings, key rebinding, gamepad hot-plug.
* Performance: memory, load time, GC, mirror cost, dynamic-resolution behaviour over a 10-minute
  race; a profiling capture in the repo's docs.
* Documentation: `README` status, `docs/unity-plan.md` updated, an accepted-deviations list.
* A final parity run of the whole matrix from a clean machine.

**Exit criterion.** A clean install with no original files starts, explains what it needs,
extracts a user-supplied release, and plays every v1 mode at parity; the build contains no
original bytes; the accepted-deviations list is signed off.

**Status (2026-12-20): not complete.**  `ContentBoot`, the build audit and a Windows player build
exist; the first-run flow now captures the race/preview fixtures from the user's installed
program when they are missing (`FixtureBuilder`, section 0d), while the installer/launcher,
clean-machine validation, accepted-deviations list and final parity matrix run are outstanding.

**Artifact.** Installer, build audit, performance report, release notes.

---

## 8. Verification matrix

| test | what it proves | when |
|---|---|---|
| `dotnet test` (Content/Sim) | decoders, clock, fixed-point, sqrt, snapshot writer | every commit |
| `simrun` + `simdiff` on a short tape | front end + parked race | every commit |
| `simrun` + `simdiff` on the race tapes | Practice/Single/Championship, all tracks, full runs | nightly and before a release |
| `function-diff32.ps1` fixtures | individual bodies against the interpreter | while porting a module |
| `unity test --mode EditMode` | importers, hydration, build audit, UI wiring | per PR |
| `unity test --mode PlayMode` | scene boot, input mapping, race start/quit | per PR |
| build audit | no original bytes/assets in the player | every release build |
| performance capture | 60 fps, dynamic resolution, allocations | per milestone |
| visual review | orientation only, never a correctness claim | per milestone |

**Contract v2 (done 2026-12-07)**: `game_clock` is corrected from the v1 bug (it read the ISR's
code bytes at `0x12E3A`) to the real accumulator at `0x12E54:0x12E58`; the record adds
`frame_delta`, `delta_scale`, `inverse_delta`, `rng_a`, `rng_b`, `rng_c`.  The raw driver/entity
arrays stay as they are.  The matching **input/time tape** (v1) carries the per-step delta and
the scan-code/mouse events at the same cadence.

The contract is a floor, not a ceiling.  If a ported rule reads a value that is not in the
stream, that value is added to the field table (and to `simdiff`) before the rule is declared
done.  Validating around an unobserved variable is how a rewrite drifts.

**The one invariant to keep:** the simulation advances only through `Step(input, delta)` with a
clock supplied by the runner, the renderer only observes and interpolates, and the simulation
never reads a presentation value.  If a bug is only visible in a picture, go back to the state
diff; do not tune the model.

---

## 9. Immediate next actions (the first three sessions)

1. **Contract v2 + tape.** Add the clock/delta/PRNG fields to `simstate.h`, `simdiff`,
   `SimulationState.cs` and `docs/sim-contract.md`; add `SLIP_TAPE`; prove a short tape round-trips
   and a broken field is named.
2. **Sim skeleton.** Create the asmdefs, move `SimulationState`, implement `PitClock` and the
   fixed-point helpers, and make `tools/simrun` reproduce a parked front-end tape.
3. **Content proof.** Decode `.RES` + `.TRD`/`.TRC` in `Slipstream.Content`; build the ID-registry
   hydration path; import one track and one ship into the Editor; run the build audit on a player
   build and confirm zero original assets.  Only revisit Addressables if this is awkward.

If those three are green, the rest is breadth rather than risk.

---

## 10. Decisions

| date | decision |
|---|---|
| 2026-12-07 | **v1 scope is one player only** â€” Practice, Single Race, Championship, garage, all ten tracks.  Two-player/network/replay/MIDI are out of scope for now. |
| 2026-12-07 | **Cockpit layout**: anchor elements to the screen corners and bottom; the 3D view fills the middle; no stretching of the 4:3 cockpit. |
| 2026-12-07 | **Resolution**: native by default; dynamic resolution as the performance fallback; 320Ã—200 as a purely aesthetic option, never selected automatically. |
| 2026-12-07 | **Content mechanism**: the simpler ID registry + hydration components first; Addressables is an optional later async layer, not a prerequisite. |
| 2026-12-07 | **Release validation**: *accept any release that parses and contains the required entry set* (including `MATHS.BIN`), with a known-good hash list as an advisory warning (see below).  This is the recommended policy and is recorded as the default; it can be tightened later without changing the readers. |

### The release question, explained

The game shipped on CD with several resource archives: one CD archive and the installer's
minimum/standard/maximum install archives.  The GOG release contains `SLIPCD.RES`,
`SLIPSTRM.RES`, `SLIPMAX.RES`, `SLIPMED.RES` and `SLIPMIN.RES`; a different localisation or a
different install size may lay them out differently, and the program prefers `SLIPCD.RES`.

* **"Pin the GOG archive"** means the game would hard-code the exact bytes/hash of the GOG
  `SLIPCD.RES` and refuse anything else.  Simple to support, but it rejects legitimate CD copies
  or localisations that contain the same data in a slightly different archive.
* **"Accept any release that parses and has the required entry set"** means the game parses the
  archive, checks the directory, decrypts the names and verifies that the entries v1 needs are
  present â€” including `MATHS.BIN`.  It records the archive's SHA-256 and prints a warning if it is
  not on the known-good list, but a missing **required** entry is a hard refusal with a named
  error.  If a release supplies `MATHS.BIN` as a loose file next to the archive, the content setup
  can accept it too.

**Recommendation: the second.**  The readers are format-based, not hash-based, and the structural
check already rejects a corrupt or unrelated file.  The required-entry check is what makes the
difference between "a release we can run" and "a release that is missing the trig tables".  The
known-good list stays useful for support ("this archive is from a version we have tested"), but it
does not gate the game.  If several archives are present, use the original's preference order
(`SLIPCD.RES` first) and let the content setup show which one will be used.

### What the CD archive actually contains (measured 2026-12-07)

The game only ever shipped on CD; there is no "CD version" versus a "disk version".  The release
contains one **CD archive** and several **install archives**:

| archive | bytes | entries | role |
|---|---:|---:|---|
| `SLIPCD.RES` | 58 778 788 | 2 448 | **the CD archive** â€” complete, has `MATHS.BIN` |
| `SLIPMAX.RES` | 58 737 788 | 2 447 | Maximum/stream archive, no `MATHS.BIN` |
| `SLIPSTRM.RES` | 58 737 788 | 2 447 | Same entry set/size as `SLIPMAX.RES` |
| `SLIPMED.RES` | 14 531 362 | 1 491 | Standard install |
| `SLIPMIN.RES` | 11 592 | 2 | Minimum install stub |

The CD archive differs from the maximum install archive by exactly one entry: `MATHS.BIN`
(0xA00C = 40 972 bytes).  It is **not CD audio**; it is the **trig table set** loaded at startup
by `FUN_000211CE`: its header gives three table offsets (0x0006, 0x4008, 0x800A), and the tables
decode as

| table | offset | entries | samples | identity |
|---|---:|---:|---|---|
| T1 | 0x0006 | 8 193 | 0, 6 269, 11 585, 16 384 at 0Â°, 22.5Â°, 45Â°, 90Â° | **sin** over 0..90Â°, scale 16 384 |
| T2 | 0x4008 | 8 193 | 0, 2 635, 5 461, 16 384 at 0, 0.25, 0.5, 1.0 | **asin** over 0..1, scale 16 384 |
| T3 | 0x800A | 4 096 | 0, 2 555, 4 836, 8 190 at 0, 0.25, 0.5, 1.0 | **atan** over 0..1, scale 16 384 |

and the game's integer trig wrappers read them: `FUN_00024226` (T1, sin) is called by
`FUN_00023270`/`FUN_0002329D`/`FUN_00023231` for sin/cos, `FUN_0002423E` (T2, asin) by
`FUN_000232CE`/`FUN_00023365`, and `FUN_0002420C` (T3, atan) by `FUN_0002317D` for `atan2`.  The
vehicle update `FUN_00051B0A` calls `FUN_0002317D` unconditionally, so **the tables are on the
gameplay path**, not a no-FPU fallback.

For the port this means:

* `MATHS.BIN` is **required content for v1**, and it lives in the **CD archive**.  The maximum /
  standard / minimum **install** archives do not contain it, so a folder that contains only an
  installed copy is not enough: point the setup at the CD/ISO, or supply `MATHS.BIN` separately.
  The GOG folder works because it is a copy of the CD and includes `SLIPCD.RES`; its DOSBox
  config mounts only the game folder (`C ".."`) and no CD-ROM, which confirms the rip is just the
  CD files on disk.  An original CD as an ISO, a mounted CD, or a copied folder is the same case
  for us;
* the math **functions** are in the executable; `MATHS.BIN` is the table data they index.  This is
  not a "CD-only feature" â€” it is the same game, with the tables stored in the CD archive.  A
  player who has only an installed copy needs the CD/ISO (or the loose table file) once, and the
  extraction cache keeps it from then on;
* the tables are **content, not code**: they are either regenerated by a documented algorithm
  whose every entry is verified against the user's `MATHS.BIN`, or hydrated from that file at
  runtime â€” they are never committed or embedded in the build.  The port uses the exact values
  and the wrappers' quadrant/mirror arithmetic, not a libm approximation.  This is also why the
  x87 audit is small: the trig is table-based, and the only real FPU arithmetic outside the
  control-word setup is the two integer square-root helpers (`FUN_000233BD`/`FUN_00023452`);
* the FPU flag `[0x21190]` (set by `FUN_00021255`, read by `FUN_0002124F`) is the capability flag
  used by those sqrt helpers and copied into the multiplayer session packet
  (`FUN_00059AE3`); it does not select the trig tables;
* the CD music is not a separate set of files in these archives â€” the `.HMP`/`.SMP` entry names
  and sizes are identical on both sides (the `.HMP` sequences now export to General MIDI; playback
  is still deferred).

