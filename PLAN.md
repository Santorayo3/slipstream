# Plan — what must be true before the Unity reimplementation starts

Status: **agreed 2026-12-06**.  Seven steps, executed one per session (or more, if a step
turns out bigger than it looks).  Each step has an exit criterion, an artifact and a risk
note, so a later session can start from the table and not from memory.

The reimplementation that follows this plan — the Unity architecture, the content layer and the
implementation steps — is in [docs/unity-plan.md](docs/unity-plan.md).

This document exists because the port is now good enough to *ask* the question.  It is a
working plan: at the start of a session read the status table and the step you are on; at the
end, update the status and add a row to the log at the bottom, and commit the artifact the
step produced.

---

## 1. The goal and the fidelity contract

The reimplementation is a **rewrite in Unity**, not the translated C compiled into the
player.  The 32-bit build (`build32\slipstrm32.exe`) stays as the **reference and test
oracle** — it is what "correct" means, and it is not shipped.

Two tiers, and they are decided, not open:

### Tier A - must be identical to the original (gameplay / simulation)

Verified **state against state**, never picture against picture:

* craft and opponent simulation state per step: position and velocity (16.16), heading and
  angular rate, engine/throttle model, control angles, damage, contact/collision flags;
* which slot the craft is in and how it changes (the track containment test), the lap and
  sector transitions, the finish line, the ranking, the race phase and the start countdown;
* the per-driver record (`0x54444`, stride `0x4E`) and the per-entity record
  (`[0x26628]`, stride `0xAE`) - the fields we have decoded, and any we add;
* every input to a gameplay decision: table lookups, physics constants, the AI's
  parameters, and any random number drawn;
* the **timing** of the simulation: the same number of steps, the same per-step integer
  arithmetic, the same truncation.  No `float` lerp, no `Time.deltaTime`, no frame-rate
  dependent smoothing inside the simulation.

### Tier B - free to diverge (presentation)

Rendering (resolution, aspect ratio, HDR, Built-in RP, shaders, effects), UI (uGUI, TMP,
layout, fonts), audio (synthesis, mixing, 3D), input *mapping*, and any framebuffer-level
presentation.  Divergence here is wanted - higher resolution, other aspect ratios, a higher
frame rate - and issues are fixable in the Editor.

### Consequences of the split (decisions, not options)

* **D1 - the simulation runs one step per original frame, decoupled from the render frame.**
  The original advances its world once per pass through its frame loop, and the loop is paced
  by the VGA retrace (a frame is ≈ 69 000 polls, and the game's own clock sometimes measures
  seven retraces, so the pacing is *not* a constant - see the open question below).  Unity
  therefore drives a fixed-step accumulator whose step is the original's frame step, and the
  visual layer only samples the last one or two simulation states; a rendering frame may run
  0, 1 or N simulation steps.  The renderer must never feed back into the simulation.
* **D2 - the oracle is over state, not pixels.** A "verifiably identical" claim is a diff of
  simulation state between the C# build and the 32-bit build on identical inputs.  Screenshots
  only say "this looks like the right screen".
* **D3 - the translated C is not embedded.** It is the reference implementation we test
  against; the Unity side reimplements the same behaviour.
* **D4 - "interface, not implementation" for the Tier B boundary.** The gameplay side may
  assume: a rendered frame at most once per visual frame, audio as events, UI as events.
  It must not assume the reverse (that a frame was drawn, that audio played, that a key was
  sampled at a particular moment).  Where the original reads an input device, the *sampling
  rule* is Tier A (see step 2's input note); the mapping from Unity input to that rule is
  Tier B.

## 2. What is already retired - do not redo it

Measured facts, for the record (details and evidence in [README.md](README.md) and
[tools/README.md](tools/README.md)):

* LE loading, page placement, **relocation** (including the straddling-fixup rule that cost
  12 bytes in 10 windows) and the run-time object bases.
* The Watcom C/C++32 runtime, flat memory, DPMI/DOS services, INT 21h/31h/33h/2Fh, timer and
  interrupt delivery, the BIOS tick chain.
* VGA mode 13h, the DAC, the frame loop against the retrace, the 8253 delay loop.
* The `.RES` container, resource loading, the SOS/HMIDRV sound drivers loaded and run against
  a modelled SB16 + YM3812.
* The translation is at **parity with an independent interpreter**: 1 314 boot/menu hash
  points, 19 race-window points, 511 flown-course points, all with 0 real differences in
  guest RAM.
* Single Race reaches the countdown (`[0x54408]` 5->0), the opponents fly, and the whole
  5 033 164 800-poll run is fault-free.

What that does **not** buy: only **32.4 %** of the 3 832 bodies are entered in a 100 M-poll
Single Race run, and 32.8 % in the Practice flown course.  Parity certifies code that runs;
two thirds of the program has never run in any parity-checked execution.

## 3. The seven steps

| # | step | why it matters for the rewrite | risk | state |
|---|---|---|---|---|
| 1 | complete a lap (counter -> 2) | the lap/sector/finish rules *are* the race; only 0->1 has ever been observed | medium | **done** |
| 2 | reach race-over and the results | the largest never-executed state machine (rank, best lap, phase) | medium | **done** |
| 3 | explain the opponents' stop at poll 134.2 M | an unexplained state is an unexplained rule; we would reimplement it by accident | low | **done** |
| 3b | input -> response, measured (not a lap) | the input chain is the only unproven link, and the thrust rule is still unexplained | medium | **done** |
| 4 | a second track | validates the track *format*, not one dataset | medium | **done** |
| 5 | coverage per **gameplay** module | turns "32 % of bodies" into "which rules are unobserved" | low | **done** |
| 6 | write the data formats down | this is the artifact Unity actually consumes | medium | **done** |
| 7 | the simulation-state contract | without it the oracle cannot drive a C# build at all | low | **done** |

Steps 1 -> 2 -> 3 are sequential (a lap is needed to reach the finish, and the freeze must be
understood before the race-over state can be trusted).  Step 3b builds on the same races and
must come before step 5, because it decides which input paths exist at all.  Step 4 can run in
parallel with any of them.  Step 5 should follow 1-4 so it measures the final set of runs.
Steps 6 and 7 are independent and can be done at any point; 7 should be done before the first
C# gameplay commit.

---

### Step 1 - Complete a lap, lap counter 2

**Why.** The lap counter reached 1 exactly once (poll 39 614 179, Practice, the autopilot
crossing the line after 95 % of the circuit).  A second lap has never been produced, because
the autopilot cannot get through the doorway between slots `0x1068` and `0x1234`.  Until a
lap completes *twice*, the finish-line rule, the sector transitions, the lap-time bookkeeping
and the "backwards over the line" flag are unvalidated - and those are precisely the rules a
rewrite has to reproduce.

**How.**
1. Derive the closed **59-slot route** from `[0x33D40]` by walking the neighbours at
   `+4`/`+8`/`+0xC` from `0x087A`, and store it as a file the harness can load
   (e.g. `tools/recomp32/routes/course-1.slots`, fed to `SLIP_AUTO_SLOTS`).  A dump mode in
   the harness (`SLIP_DUMP_SLOTS=1`) is the cleanest way to produce and re-check it.
2. Fly it with `SLIP_AUTO_SLOTS` and, as a cross-check, with `SLIP_AUTO_PATH` built from the
   opponent traces (the AI does complete the course - step 3 explains when it stops).
3. Tune only the *driver* (steering policy, throttle, approach to the doorway), never the
   game model.

**Exit criterion.**
* `[0x54466]` reaches **2** in one run, with no `body fell off the end`, no bad call, no fault.
* `+0x0E`/`+0x12` (lap time / total time) advance on the second lap and `+0x16` (best lap) is
  set from the first.
* The same run repeated on `--oracle` has **0 real differences** (`--mem-hash 0x40000`).

**Artifact.** The route file + a paragraph in [tools/README.md](tools/README.md) with the
measured lap times and the counter addresses.

**Risk.** Medium: it is a control problem (the doorway), not a model problem - but if the
route file reveals that the graph is not closed in the way the docs claim, that is a finding
worth having before the rewrite.

---

### Step 2 - Reach race-over and the results

**Why.** Nothing has ever run the race-over tail (`0x5A662`, the mode check that Practice
skips).  The ranking (`+0x24`/`+0x26`), the best-lap bookkeeping, the phase transitions after
the flag and whatever the results screen writes are all unobserved - and they are gameplay.

**How.**
* Let the race finish (step 1's driver, or a shorter race if the game supports one).
* Watch `[0x54408]` past the finish, the driver records, and the phase/ranking words; use
  `SLIP_COUNT` on the race-over bodies to prove they were entered.
* Also record the **non-finishing** path (what the game does when the player never crosses),
  because the rewrite needs to reproduce it too.

**Exit criterion.** A documented state machine for the race phases: every state, the write
that enters it, and the input that leaves it - plus a parity run that covers the whole race
with 0 real differences.  The results/ranking fields are named and their values are explained.

**Artifact.** A section in [tools/README.md](tools/README.md) ("race states and results") and
the parity numbers.

**Risk.** Medium: reaching the finish depends on step 1; the results screen may pull in the
high-score/record persistence path, which is gameplay-adjacent and would need a decision (see
open questions).

---

### Step 3 - Explain the opponents' stop at poll 134.2 M

**Why.** In Single Race the opponents fly for about 76 M polls and then **stop dead at the
same positions in both builds** (poll 134.2 M, found by `SLIP_AI_LOG`).  Because the oracle
does it too, it is the game's behaviour - but *which* rule stops them is unknown, and an
unknown rule will be re-invented wrongly in C#.

**How.** `SLIP_COUNT` on the AI update and the entity handler (`0x42BD5`, the creator
`0x42A9A`), a watch on the entity records' state fields, and the race phase - narrow it to the
condition that stops the per-frame drive (a "finished/removed" flag, a race-over phase, a
distance or time limit, or an entity-pool state).

**Exit criterion.** One paragraph that names the condition, the address that tests it and the
write that sets it, with the poll at which it happens.  If it turns out to be a defect rather
than a design (it should not, both builds agree), fix it and re-run steps 1-2.

**Risk.** Low - it is reading, not modelling.

---

### Step 3b - Input produces the response we expect (measured, not played)

**Why.** Every race so far has been flown by the game's own controller (`[0x50254]=1`); the
keyboard path has never moved the craft.  The chain *scancode -> key table (`FUN_00020514`) ->
axis ramp (`FUN_00059a05`) -> button mask -> control triple (`FUN_000512d9`) -> engine power
(`entity+0x6c`) -> speed (`entity+0x2c`) -> position* is only proven at its two ends.  The one
rule we cannot explain is why the power stays **0** while a key is held, and an unexplained
rule gets re-invented wrongly in C# - the same argument as step 3.

**Step 5 cannot substitute for this.**  Coverage counts *bodies entered*, and the stick branch
is already entered (`0x512d9` reads `[0x54420]` ~2 600 times in 100 M polls).  The bodies run;
the value they produce is wrong.  A counts test is blind to that.

**How - probes, not a lap.**  No route, no steering policy, no control problem.  Each probe is
an **A/B pair of short runs that differ only in one held key**, and the answer is the first
guest variable that changes, by address and value, on both builds:

* the four axis keys `4B`/`4D`/`48`/`50`;
* the bound buttons - the saved record at `0x492ba` holds **scheme 1** with `0x82`/`0x83`/`0x1f`
  (joystick codes plus `S`), while the older notes assume `39`/`38`/`1d`; whichever the game
  actually reads, plus whatever the controls/options screen writes there;
* Enter / Esc (pause, quit) and the fire path (mask bit 4 -> `FUN_00051248` + `0x440ca`);
* collisions: point the craft at a wall and watch the event handlers behind the `0x5047c`
  dispatch (events `0x101..0x108`, `0x200..0x202`), which no run has entered yet.

Start with the thrust gate (`entity+0x6c`), then the table, then one short scripted
"forward, bump, shoot" to show the links compose - a few seconds of flight, not a circuit.

**Exit criterion.**
* The thrust rule is named: the address that sets `entity+0x6c` non-zero, the condition it
  tests, and why the AI path satisfies it and the stick path does not.
* A table: **input -> first variable written (address, value) -> what changes downstream**
  (power, speed, position, a spawned entity, a damage field) -> the same on `--oracle`.
* The damage/event handlers are entered at least once, at parity.
* Explicitly **not** required: a keyboard-driven lap.

**Artifact.** A "controls and input" section in [tools/README.md](tools/README.md) naming every
link of the chain, plus the probe command lines.  The bindings table feeds step 6 and the input
state (axes, mask, power) must appear in the step 7 snapshot, or a C# build cannot be driven
reproducibly.

**Risk.** Medium: if the answer is "this configuration needs the joystick", the honest path is
the controls screen, which is another front-end state machine - but one the rewrite needs
anyway, and worth entering regardless.

**Result (measured 2026-12, real Practice race - mode `0x11` from the menu path, `[0x50254] = 0`,
i.e. *not* the attract race).**  Detail and numbers in
[tools/README.md](tools/README.md#controls-and-input-the-chain-measured-plan-step-3b-2026-12).

* **The thrust rule.**  The vehicle update stores the incoming **buttons** word at `[0x51EBE]`
  (`0x51B75`), tests **bit 0** at `0x51BB6` and writes the new engine power to
  `dword [entity+0x6C]` at `0x51D6B`.  Without the bit the power target is the negative table
  value at `+8`, so it decays.  Bit 0 of the keyboard path is the key bound at profile
  `+0xA` (scancode **`0x39`, Space**); the arrows feed only the two axes, which is why "power
  stays 0 while a key is held" was true for every arrow and false for Space (measured: power
  `0x22EF6`, speed 1.09, +27 units in 14.7 M polls).  The **AI satisfies it unconditionally**:
  `FUN_00051363` sets its control word to 1 at `0x513A2` and ORs 2/4 for its trigger/shoot
  decisions (the shoot one is a random draw, `FUN_0002428D < 0x2000`).
* **The chain.**  hook byte `0x3490+scancode` (make = 3) -> bitmap `[0x1FC0C+id]` (bit 0 tested
  by `FUN_00020514`) -> `FUN_00059904` (mask from `+A/+C/+E`; direction keys `+2/+4/+6/+8`) ->
  `FUN_00059A05` ramps both axes (`[0x12D70]<<2` per frame, ±0x4000, **and back to 0 on release**)
  -> `[0x54420]`/`[0x54422]`/`[0x54424]` -> `FUN_000512D9` (triple) -> per-record drive (clears
  bit 0 on `[0x53FF4]`; clears bits 0/1 and zeroes both axes while the countdown `[0x54408]`) ->
  `FUN_00051B0A`.
* **The table** (input -> first write -> downstream -> end state) is in the artifact: Space
  (throttle), `4B/4D` (axis 1 -/+, yaw), `48/50` (axis 2 -/+, pitch), Alt (mask bit 1 -> the
  shot: two `0x5C481` projectile records per press), Ctrl (mask bit 2 -> `FUN_00051248` weapon
  state at accessor `+0x14`), Enter/Esc (**no effect in a race**; the old "Space quits" note is
  retracted - `0x58D3A` reads the button bitmap, not the key table).
* **Damage/event handlers** are entered: contacts write the record's `+0x2A`/`+0x2E`
  (+2.0/+1.0 each) from `FUN_00052035` (`pc=0x520D7`), 2-6 entries a run.
* **Countdown gate**: holding Space from before the load keeps power 0 until the frame after
  `[0x54408]` reaches 0 (poll 36 460 867), then it steps `0x1131`, `0x271A`, ...
* **Parity**: one script (Space + left + right + Alt + Ctrl) is **201 of 201** hash points
  identical (`--mem-hash 0x40000 --polls 0x3200000`, exit `ram=24b167535e282a07
  all=58e5a9fbec66ccfe`), entering every link (`0x51B0A` 170, `0x5C481` 500, `0x51248` 1,
  `0x52035` 3, damage 4.0/2.0).
* **Deliberately not claimed**: a keyboard-driven lap (not required by this step), and the
  Single-Race AI-mask reading - the Practice race's 14 opponent entities stand still, so the AI's
  bit 0 is named from the code (`0x513A2`) and the earlier attract-race measurement, not from a
  keyboard probe.

---

### Step 4 - A second track

**Why.** As far as the record shows, exactly one track has ever been loaded.  That validates
one *dataset*, not the track **format** - and the rewrite's level loader depends on the
format.  Different tracks may have different slot counts, heights, box tables and spawn
tables.

**How.** Find how the track is chosen (race setup / menu / resource id), load a different one,
run the same scripted start, and derive its route with the step 1 machinery.  If the game has
a "training" track and separate race tracks, check both.

**Exit criterion.** A second track: craft spawns, slot graph rebuilds from its own data, the
opponents fly, one run at parity with the oracle (hash points, 0 real differences), and the
track data explained in the format notes of step 6 with a second dataset as evidence.

**Risk.** Medium: if the track is selected by a menu we have not decoded, this may uncover
another menu state machine.

**Result (measured 2026-12).** Detail, the two headers and the byte layouts are in
[tools/README.md](tools/README.md#tracks-one-format-two-datasets-measured-plan-step-4-2026-12).

* **Selection is a number.**  The Choose Track screen (ten rows) stores the row's field `+4` into
  `[0x543FC]` at `0x5A1EF`; the id is *not* the row index - the first row (Arizona) is id **6** -
  and the attract race randomises it (`EAX=9; CALL 0x242C0; INC EAX` at `0x55860`), which is how
  id **4** got loaded in every idle run so far.
* **Track 6** (Arizona from the menu): array `0x947C50`/boxes `0x94AAD8` installed at poll
  31 841 829, header `2e66 000a 087a 1eb2 1ef6 0018 00c0 006c 0086 0022`, finish pair
  `0x087A`/`0x1EB2`; the craft spawns at the `last` slot; Practice, so the 14 opponent entities
  are parked; **parity 201 of 201** hash points (`--mem-hash 0x40000` to 52 428 800 polls, exit
  `ram=13cd140dac76a613 all=b4db622ff21f4894`).
* **Track 4** (the attract race's pick): header `2faa 000a 067a 069c 1f40 0012 02aa 015c 01c6
  0022`, finish pair `0x067A`/`0x069C`, the already-committed **59-slot closed** route; nine AI
  opponents fly and finish it; parity from step 1 (576 points, 0 differences).
* **The format is the same on both, byte for byte**: a header (size, `0x000A`, first, last, pool
  end = highest slot + `0x22`, three loader words, and `0x12 = 0x22`), `0x22`-byte slot records
  (type, box offset, three *neighbour + its box* pairs, origin x/y/z as 16.16) and box records
  (validity word at `+4`, six signed 1/1024-unit bounds at `+8..+0x13` = x lo/hi, y lo/hi,
  z lo/hi).  Only the values differ.
* **Honest limit**: the greedy route walk (`SLIP_DUMP_SLOTS`) dead-ends on track 6 at `0x10CE`,
  a leaf reached by the side lane at `0x1068`; that is the harness's "furthest along" policy, not
  the track data, and a driver for this track needs a better one (step 5).

**Result artifact.** [tools/README.md](tools/README.md) section *Tracks: one format, two datasets
measured*, with both header dumps, the record layouts and the reproduce commands.

---

### Step 5 - Coverage per gameplay module (the gate)

**Why.** "32 % of bodies" mixes Watcom/DOS/resource code the rewrite throws away with game
logic it must reproduce.  The number that matters is per module: the slot/course module
(`0x33000..0x37000`), the physics/collision helpers, the entity handlers, the race rules
(`0x58Axx`, `0x5A4EC`), the AI, the menu logic that writes game state (`[0x543F0]` etc.).

**How.** Extend the coverage report (`--bodies-report`) to bucket entries by address range
(or feed `SLIP_COUNT` a generated list of entries per module).  Map ranges to modules from
[tools/README.md](tools/README.md) and the decompiled C in `re\decomp_all\`.

**Exit criterion.** A table: gameplay module x bodies entered / not entered, for the union of
the step 1-4 runs.  **Gate:** no module the rewrite must reimplement has unentered bodies,
or each remaining one is explicitly listed with a reason.

**Risk.** Low.

**Result (measured 2026-12).**  Done as a harness switch instead of a post-processing pass:
`SLIP_ENTRY_SET=<path>` marks every body start entered (`guest_entry()`) and writes the marked
addresses at exit, aligned with the 3 829 bodies of `build32\oracle_tables.c`.

* **Ten runs, union 1 505 of 3 829 bodies (39.3 %).**  boot 284, five-`Enter` front end 1 087,
  track-6 Practice race 1 273, attract lap 1 325, a real Single Race 1 388, that race plus the
  teardown release -> the standings 1 413, and the four other main-menu entries 498/528/498/529.
* **Every documented gameplay entry point is entered**: list widget and race-type menu, front-end
  loop, race runner, lap/finish rule, normal end, standings, AI, vehicle update, drive dispatch,
  weapon select, contacts, mask/axis ramps, course and route, entity accessor, retrace, frame
  delta, dispatch.  Two exceptions, both written up: `0x55bc4` is a mid-body address (its body
  `0x55adf` is entered), and the front-end screen family `0x4e000-0x4efff` (69 bodies, sole caller
  `0x4d485`) is never opened.
* **A real Single Race is now reachable by script** - One Player (60,33), the race-type row at
  (60,55) for mode `0x12`, vehicle, Accept, Arizona, Start Race - and the row under the pointer is
  what selects the mode: 33 -> `0x11`, 55 -> `0x12`, 73 -> `0x13`.
* **The standings screen was a model gap, not a missing input**: two runs (301 989 888 and
  805 306 368 polls) reached the normal end at poll 156 567 264 and then entered nothing, because
  the teardown waits for 32 sound voices the harness never completes; clearing `[0x54084]` after
  the finish enters `0x5a820` once.
* **The gate is not met.**  2 324 bodies remain, listed per module with a reason in
  [tools/README.md](tools/README.md) section *Coverage: which bodies the runs reach*: the
  front-end screens no script opens (302), the garage's turbo/weapon systems and the second player
  (199), the two-player race, championship series and replay (218), eight unvisited tracks (127),
  the other sound configurations and the joystick (264), runtime paths and unused stubs (542), and
  the entity/sprite/input/helper variants (632).

**Result artifact.** [tools/README.md](tools/README.md) section *Coverage: which bodies the runs
reach, per module*, with the ten runs, the module table, and the click script for a real Single
Race.

---

### Step 6 - Write the data formats down

**Why.** The artifact Unity consumes is **data + rules**, not a faithful executable.  The
formats must be written as readers, not as prose.

**How / what.** For each:
* track: slot array (`[0x33D40]`), box table (`[0x33D44]`), heights, the spawn table
  (`[[0x592D6]*4+0x5502C]`), the cell grid (`FUN_0003A99B`);
* entity record `0xAE` (positions, handlers at `+0x38`/`+0x3C`, state fields);
* driver record `0x4E` (all fields we know, plus the ones steps 1-2 add);
* the `.RES` container (already decoded - write it up for the asset side);
* AI parameters and physics constants (the tables the AI and collision code read);
* for Tier B (needed as assets, not as rules): palettes, sprites, model/texture data, sound
  banks - at least enough to extract them.

**Exit criterion.** `docs/formats/*.md`, each with a byte map, and each proven by the harness
(or a small reader script) reading the real data and reproducing the game's own numbers
(e.g. a slot's origin and box bounds decoded from the file match what the running game
holds in memory).

**Risk.** Medium: the format of the *models/textures* is the largest unknown and the least
urgent (Tier B), but the track and the records are Tier A.

**Result (measured 2026-12).**  [docs/formats/](../docs/formats/README.md) now holds three byte
maps, each proven against the running game rather than against a plausible hexdump, plus three
readers in `tools/formats/`:

* **`.RES` container** ([res-container.md](../docs/formats/res-container.md)).  Trailer dword =
  directory offset; directory = a count word (bit 31 = names encrypted) and `count * 0x1C` entries;
  entry = `u32` type, an 8-character name plus a 4-character extension plus four zero bytes, then
  offset and size.  The 16-byte field is XORed with the **16-byte** key at guest `0x1F180`, which the
  dump shows to be `SOFTWAREREFINERY` (the decrypt loop is `FUN_0001F01A`, `MOV ECX,0x10`).  All
  2 447 names decrypt to printable names + one of 18 extensions, and the last entry ends exactly at
  the directory offset, so the payload is flat.  The archive's own catalogue: `.SMP` 980 (sounds),
  `.SPR` 886, `.SHP` 280, `.ST0/1/2` 52 each, `.ANN` 32, `.MAT` 23, `.FNT` 18, `.ART` 11, and the ten
  tracks' `.TRC`/`.TRD`/`.TRK`/`.CAM`/`.PAL`.
* **Track** ([track.md](../docs/formats/track.md)).  `.TRD` (slot graph: header `size / format 0x0A /
  first / last / pool end`, `0x22`-byte slot records with the box at `+0x02`, three neighbours at
  `+0x04/+0x08/+0x0C` and the 16.16 origin at `+0x12/+0x16/+0x1A`) loads to `[0x33D40]`; `.TRC` (box
  table: `+0x04` mesh offset, six 1/1024 bounds at `+0x08..+0x13`) loads to `[0x33D44]`, and the slot's
  `+0x02` is an offset into it.  Proof: `CAN.TRC` is byte-identical to the memory dump (0 differing
  bytes in `0x7000`), `CAN.TRD` differs only in five words the game writes while racing, and
  `track-read.ps1 -Track NORWAY -Route` reproduces the committed 59-slot route
  (`tools/recomp32/routes/course-1.slots`) character for character **from the file alone**.
* **Records** ([records.md](../docs/formats/records.md)).  Driver record `0x4E` at `0x54446` (count
  word at `0x54444`) and entity record `0xAE` at `[0x26628]`.  Proof: the decoded dump of a finished
  one-lap race shows the winner with `total == best lap == 63 543 ms`, the player as record 10 of 10
  with rank 8 and slot `0x0836`, every record carrying `750` (the `CASH: $750` the garage screen
  prints), handles stepping down by `0xAE`, and the player's entity position `(74.969, 17.270,
  78.822)` matching slot `0x0836`'s origin `(75.348, 17.125, 78.318)`.
* **Not decoded, and listed as such**: `.TRK` (`0x638`-`0x1c28`), `.CAM`, `.ANN`, `.SMP` (980 sound
  samples), the `.TRD` words `0x0A..0x12` and `.TRC`'s geometry section.  The Tier B formats below
  this point have since closed - `.PAL`, `.MAT`, `.SHP`, `.SPR`, `.FNT`, `.ART`, `.HMP` (as General
  MIDI) and `.GDV` are decoded and baked into the Editor, with `.SMP` the only one of them still open
  ([docs/formats/README.md](../docs/formats/README.md) is the live status table).

**Result artifact.** [docs/formats/](../docs/formats/README.md), [res-container.md](../docs/formats/res-container.md),
[track.md](../docs/formats/track.md), [records.md](../docs/formats/records.md) and the readers
`tools/formats/{res-read,track-read,records}.ps1`.

---

### Step 7 - The simulation-state contract

**Why.** Without it, "verifiably the same gameplay" is unenforceable, and the rewrite's
correctness collapses back to screenshots - which this project's method rejects.

**How.**
* Define a versioned **snapshot**: frame/step index, the Tier A register subset, the
  gameplay RAM region (or a named field list), the driver records, the entity records.
* Implement it in the harness: `SLIP_SIM_SNAPSHOT=<path>:<every N steps>` writes one binary
  record per step (or per N), and a `simdiff` tool diffs two streams with a per-field report.
* Specify the same interface for C#: a `SimulationState` struct with exactly those fields,
  produced at the same step boundaries.

**Exit criterion.** A translation run produces a snapshot stream; a deliberately broken stub
(or a hand-edited snapshot) is diffed to a named field by the tool; the C# side has the
specification and one worked example (e.g. the menu idle state, or the first 10 000 steps of a
race) reproduced by a stub.

**Risk.** Low technically, high value - do it before the first C# gameplay commit.

**Result (measured 2026-12).**  The contract is [docs/sim-contract.md](docs/sim-contract.md), and it
has two working ends:

* **writer** - `SLIP_SIM_SNAPSHOT=<path>[:<every N polls>]` in the harness writes a versioned,
  self-describing stream: `"SLIPSIM"`, version 1, the field table (16 fields, kinds/offsets/names),
  then one 4 324-byte record per capture - step, harness clock and pc (marked *context*, never
  compared), the guest's 64-bit clock at `0x12E3A`, the phase words (`0x543F0`, `0x543FC`,
  `0x5440E`, `0x54408`, `0x54440`, `0x54444`, `0x50254`), the three stick axes, and the driver and
  entity record arrays **raw** (10 × `0x4E`, 20 × `0xAE`), so a field found later is already in the
  stream.  Measured: 40 records over the track-6 Practice run (phase `0x11`, track 6, entity
  `+0xAE` = handler `0x5047C`, entity `+0x15C` = `0x42BD5`).
* **differ** - `build32\simdiff.exe` (from `tools/simdiff/simdiff.c`, built by
  `tools/simdiff/build-simdiff.ps1`): checks the headers match (a contract error is exit 2, not a
  state difference), compares every record field by field, skips the context fields and reports by
  name: `step 0: track 0x0000 -> 0x0001`, `step 0: driver_records first differs at +0x02e`.
* **the C# side** - `Slipstream 5000/Assets/Scripts/Sim/SimulationState.cs`: the struct, the same
  field table and the writer, deliberately Unity-free so it can be proven outside the Editor.
  `tools/simstub` links that exact file and reproduces the front-end step; `simdiff` says
  **identical - 1 step(s), 16 field(s)**, and with `--break track` / `--break driver_records` the
  tool names the broken field.  That is the exit criterion: a stream, a named diff of a
  deliberately broken stub, and a C# worked example.

**Result artifact.** [docs/sim-contract.md](docs/sim-contract.md), `tools/recomp32/simstate.h`,
`tools/simdiff/`, `tools/simstub/`, and `Slipstream 5000/Assets/Scripts/Sim/SimulationState.cs`.

---

## 4. Definition of done - "the reimplementation can start"

All of:

1. Steps 1-7 complete, with their artifacts in the repo.
2. Every **gameplay** module has been entered at least once, or is listed with a reason
   (step 5's gate).
3. Each race mode that will be reimplemented has been driven to completion once at parity:
   Practice, Single Race, Championship (`0x11`/`0x12`/`0x13`) - at least one full race each.
4. At least two tracks at parity (step 4).
5. Track, record and AI/physics tables documented and read back by a reader (step 6).
6. The snapshot contract implemented on the C side and specified for C# (step 7).
7. A written list of **accepted deviations**.  For Tier A it should be empty; anything on it
   needs a reason and an owner.

## 5. Open questions to settle as the steps run

* **x87 precision.** The physics path uses x87 (`53 x87 instructions` in the whole program).
  The translation keeps `fpu_t` as a host double; the original keeps 80-bit intermediates.
  For "identical" gameplay we must decide: reproduce the x87 arithmetic (80-bit) in C#, or
  prove the physics is integer-only in the paths that matter.  Resolve before step 7, it
  changes the snapshot format.
* **Frame-based or time-based?  Answered (step 1, measured): time-based.**  The original measures
  a per-frame delta from a 70 Hz PIT counter (`FUN_00012D80` installs it, `0x12E3A` is the ISR),
  clamps it to [14, 1000] ms and derives `[0x12D70] = delta * 16.384` (truncated).  Every gameplay
  integration multiplies by it - the entity integrator `FUN_00026A97` does
  `speed * [0x12D70] >> 14` into the 16.16 position, and the vehicle update does the same for each
  control surface.  The delta is *not* constant (28, 29 and 71 ms were all measured in one run), so
  a Unity fixed step is only correct if it reproduces this delta sequence: the frame delta is
  Tier A and belongs in the step 7 snapshot.  Details in
  [tools/README.md](tools/README.md#a-lap-completed-and-the-four-readings-that-unblocked-the-driver-measured-2026-12).
* **Random numbers.** Find every random source used by gameplay (start positions, damage,
  AI) and pin it: a seeded generator whose sequence is part of Tier A, or a reproduction of
  the original's seed source.  If the original seeds from the timer, "identical" means
  "identical for the same sequence", and the snapshot must carry the generator state.
* **Persistence.** If the game stores best laps/high scores, the on-disk format is gameplay
  adjacent (a reimplementation should read/write the same file).  Decide in step 2.
* **Input sampling.** The original samples devices once per frame; a rewrite that reads input
  per rendered frame would change the simulation.  The sampling *rule* is Tier A; the mapping
  is Tier B.
* **Race setup.** Craft selection / track selection / difficulty (if any) change gameplay
  parameters; whoever implements the Unity UI must still write the same values into the same
  simulation inputs.  Enumerate them in step 4.

## 6. What we deliberately do **not** validate

Rendering, palette, aspect, resolution, frame rate; UI layout, fonts, TMP; audio synthesis
and mixing; input mapping; the intro/logo executables (`LOGO.EXE`, `PLAYGDV.EXE`, `.GDV`) -
they are presentation and can be re-shot in Unity.  The 1:1 pixel behaviour of the cockpit
and the track view is *not* a target, only the state they are drawn from.

## 7. Log

| date | step | result |
|---|---|---|
| 2026-12-06 | plan | agreed; steps 1-7 opened |
| 2026-12-06 | 1 | **done.** `[0x54466]` reaches 2 in one run (Single Race, 150 994 944 polls, no fall-off/bad call/fault); lap 74 785 ms, best lap set from it, total time advances, `+0x0D` finished = 1. Same run on `--oracle` `--mem-hash 0x40000`: 576 points, 0 real differences. Route committed as [tools/recomp32/routes/course-1.slots](tools/recomp32/routes/course-1.slots) (59 slots, closed) and produced by the new `SLIP_DUMP_SLOTS`. Four readings changed the picture: the driver records start at `0x54446` (the list at `0x54444` has a u16 count first), the simulation is **time-based** (frame delta from a 70 Hz PIT counter, open question answered above), the player's craft is entity 10 (found through the record's handle at `+0x1A`), and the arrows drive a *sticky* analogue stick at `[0x54420]`/`[0x54422]` while Space quits the race. Details: [tools/README.md](tools/README.md#a-lap-completed-and-the-four-readings-that-unblocked-the-driver-measured-2026-12). **Correction (later, measured):** that lap was flown by the game's own autopilot - the press script idles the front end into the attract race, whose prologue writes `[0x543F0]=0x12` at `0x5584C` (watch: `pc=0x55843`) and sets `[0x50254]=1`, `[0x5440E]=1`, `[0x54410]=[0x54414]=1`, so `FUN_000512D9` feeds `FUN_0005135E`'s triple to the physics instead of the stick at `[0x54420]`; with no driver at all entity 10 flies the circuit. The lap, the race loop, the finish rule, the best-lap bookkeeping and the parity claim all hold; "the craft accelerates by itself" does not (retracted in the README). Driving the craft from real input is unproven and is now part of step 2. |
| 2026-12-07 | 3b | **done.** Input -> response measured in a real Practice race (mode `0x11` written by the menu path at `pc=0x25C09`; `[0x50254]` stays **0**, so *not* the attract race). The thrust rule is named: the vehicle update saves the control word at `[0x51EBE]` (`0x51B75`), tests **bit 0** at `0x51BB6` and writes `dword [entity+0x6C]` at `0x51D6B`; keyboard bit 0 is the key bound at profile `+0xA` = **`0x39` Space** (alt `0x38` -> bit 1 = trigger/shot, ctrl `0x1D` -> bit 2 = `FUN_00051248` weapon select), and the AI sets bit 0 unconditionally at `0x513A2`. Measured per key (A/B, one key each): Space -> power `0x22EF6`, speed 1.09, +27 units; `4B/4D` -> `[0x54420]` ramps to ±0x4000 (yaw); `48/50` -> `[0x54422]` (pitch); Alt -> two `0x5C481` projectiles per press; Ctrl -> `0x51248` once per press, no projectile; Enter/Esc do nothing in a race. Two old claims retracted: the stick self-centres on release (measured decay) and Space does not quit (`0x58D3A` reads the button bitmap `[0x1FC0C]`). Countdown `[0x54408]` gates throttle and attitude (bits 0/1 and both axes; measured: power stays 0 until the frame after it reaches 0). Contacts write record `+0x2A`/`+0x2E` from `FUN_00052035`. Parity: the Space+left+right+Alt+Ctrl script is **201 of 201** hash points identical (`--mem-hash 0x40000 --polls 0x3200000`, exit `ram=24b167535e282a07 all=58e5a9fbec66ccfe`). Details and the probe command lines: [tools/README.md](tools/README.md#controls-and-input-the-chain-measured-plan-step-3b-2026-12). |
| 2026-12-07 | 4 | **done.** Two tracks through the same loader. Selection is `[0x543FC]` = the Choose Track row's field `+4` (`0x5A1EF`); the id is not the row index (first row = id 6) and the attract race randomises it 1..9 (`0x55860`), which is where id 4 came from. **Track 6**: array `0x947C50`/boxes `0x94AAD8` at poll 31 841 829, header `2e66 000a 087a 1eb2 1ef6 0018 00c0 006c 0086 0022`, finish pair `087A`/`1EB2`, craft spawns at `last`, Practice (opponents parked), **parity 201/201** (`--mem-hash 0x40000` to 52 428 800 polls, exit `ram=13cd140dac76a613 all=b4db622ff21f4894`). **Track 4**: header `2faa 000a 067a 069c 1f40 0012 02aa 015c 01c6 0022`, finish pair `067A`/`069C`, the committed 59-slot closed route, nine AI opponents fly and finish it, parity from step 1 (576 points). The format is identical on both: header (size, 0x000A, first, last, pool end = highest slot + 0x22, three loader words, `0x12` = 0x22), `0x22`-byte slot records (type, box offset, three neighbour+box pairs, 16.16 origin) and box records (validity at +4, six signed 1/1024 bounds at +8..+13). The greedy route walk dead-ends on track 6 at `0x10CE` (side lane at `0x1068`) - a harness policy limit, noted for step 5. Also added the mouse position to `SLIP_TRACE_MOUSE` so a script's click geometry is checkable. Details: [tools/README.md](tools/README.md#tracks-one-format-two-datasets-measured-plan-step-4-2026-12). |
| 2026-12-07 | 5 | **done, gate not met.** New harness switch `SLIP_ENTRY_SET=<path>`: a 1 MiB bitmap marked in `guest_entry()`, written at exit as the ascending list of body starts entered, aligned with the 3 829 bodies of `build32\oracle_tables.c`. Ten runs (boot, five-`Enter` front end, the track-6 Practice race of step 3b, the attract lap, a **real Single Race** through the menus, that race plus the teardown release -> the standings, and the four other main-menu entries) union to **1 505 of 3 829 bodies = 39.3 %**. Per module: startup 267/531, runtime helpers 38/45, input 107/228, entity/records 294/527, timer/video/sound wrappers 62/135, course 147/274, string/maths/resource 134/372, front end 124/426, vehicle 64/263, race family 52/270, dispatch/runtime 216/758. Every documented gameplay entry point is entered (two notes: `0x55bc4` is a mid-body address, and the front-end screen family `0x4e000-0x4efff`, 69 bodies with sole caller `0x4d485`, is never opened). Two findings: a **real Single Race is now scriptable** - One Player (60,33), the race-type list's row under the pointer picks the mode ((60,55) -> `[0x543f0]=0x12`, (60,73) -> `0x13`), vehicle, Accept, Arizona, Start Race - and the **standings screen was a model gap, not an input gap**: two runs (301 989 888 and 805 306 368 polls) reached the normal end at poll 156 567 264 and entered nothing afterwards because the teardown waits for 32 sound voices; clearing `[0x54084]` after the finish enters `0x5a820` once. The 2 324 unentered bodies are listed per module with a reason (unopened screens 302, garage/weapons and second player 199, two-player race + championship + replay 218, eight unvisited tracks 127, other sound configs and joystick 264, runtime paths and unused stubs 542, entity/sprite/input/helper variants 632). Details and the click script: [tools/README.md](tools/README.md#coverage-which-bodies-the-runs-reach-per-module-plan-step-5-2026-12). |
| 2026-12-07 | 6 | **done.** Three byte maps in [docs/formats/](docs/formats/README.md), each proven against the running game: the `.RES` container (trailer dword = directory offset, count word with bit 31 = names encrypted, `0x1C`-byte entries; the 16-byte field is XORed with the key at guest `0x1F180`, `SOFTWAREREFINERY`, dump-verified and 16 bytes in `FUN_0001F01A`; all 2 447 names decrypt to printable names + one of 18 extensions, and the last entry ends exactly at the directory), the track (`.TRD` slot graph -> `[0x33D40]`, `.TRC` box table -> `[0x33D44]`, slot `+0x02` indexes it, `0x22`-byte slots with neighbours at `+0x04/+0x08/+0x0C` and 16.16 origin at `+0x12/+0x16/+0x1A`, boxes with a mesh word at `+0x04` and six 1/1024 bounds at `+0x08..+0x13`) and the records (driver `0x4E` at `0x54446` with cash `+0x04`, lap times `+0x0E/+0x12/+0x16`, handle `+0x1A`, counter `+0x20`, rank `+0x24`, slot `+0x28`; entity `0xAE` at `[0x26628]` with position `+0x14/+0x18/+0x1C` and handler `+0x38`). Proofs: `CAN.TRC` byte-identical to the memory dump (0 differences in `0x7000`), `CAN.TRD` differing only in five runtime scratch words, `track-read.ps1 -Track NORWAY -Route` reproducing the committed 59-slot route from the file alone, and the finished-race record dump matching the numbers the game itself uses (winner `total == best lap == 63 543`, `CASH: $750` on all ten records, handles stepping down by `0xAE`, slot `0x0836` origin against the player entity position). Readers: `tools/formats/{res-read,track-read,records}.ps1`. Not decoded and listed as such: `.TRK`, `.CAM`, `.MAT`, `.ANN`, `.PAL`, the `.TRD` words `0x0A..0x12`, the `.TRC` geometry, and all models/textures/sprites/sounds (Tier B). |
| 2026-12-07 | 7 | **done.** The simulation-state contract, [docs/sim-contract.md](docs/sim-contract.md): a versioned self-describing stream (`"SLIPSIM"` v1, field table then 4 324-byte records) written by the new harness option `SLIP_SIM_SNAPSHOT=<path>[:<every N polls>]`, holding the step index, the harness clock and pc as *context* (written, never compared), the guest clock, the phase words, the three stick axes and the driver/entity record arrays **raw** (10 × `0x4E`, 20 × `0xAE`). The differ is `build32\simdiff.exe` (`tools/simdiff/`), which checks the headers, compares field by field and reports by name (`step 0: track 0x0000 -> 0x0001`). The C# end is `Slipstream 5000/Assets/Scripts/Sim/SimulationState.cs` (Unity-free, the same field table, same writer); `tools/simstub` links that very file and reproduces the front-end step at 6 000 000 polls, and `simdiff` reports the two streams **identical** - with `--break track` and `--break driver_records` it names the broken field and exits 1. Measured streams: 40 records over the track-6 Practice run (phase `0x11`, entity `+0xAE` handler `0x5047C`, `+0x15C` handler `0x42BD5`) and the 10-record front-end stream. Not in the contract yet, and said so: presentation state, input state and the x87 file (covered by the existing hashes). |
| 2026-12-08 | 2 (Tier B) | **the format work is closed; the track is the one asset that cannot be baked yet.** Fourteen of the nineteen archive extensions now have a byte map, an engine-free reader and tests, and eleven of them bake, strip and rehydrate with a parity test (280 meshes, 10 palettes, 41 materials, 143 ship prefabs, 11 assemblies, 886 sprites, 18 fonts, 980 sounds, 7 music). New this session: `.SMP` (raw unsigned PCM at the game's 11 025 Hz, proved from the 8237/SB16 DMA path), the `.ART` assemblies, the `.TRC` geometry (a box's `+0x02` is a vertex pool and `+0x04` a panel list - 8 850 panels, 17 931 proved indices), `.TRK` (the scenery tree: 650 nodes, all reached once, all exact 2x2x2 lattice boxes), `.CAM` (60 stations, held byte for byte at `0x42E1C`), `.ANN` (a screen caption script: 128 of 128 tags resolve in its string table) and the `.TRD` group table (330 groups, one per `.TRK` leaf, which also corrects the `+0x02`-as-format reading in both `.TRD` and `.TRC`). **Open:** the `.TRC` 6-byte panel entries (the only thing blocking a track mesh, so step 2's "a real ship *and* a real track" criterion is not met), the `.TRD` group record's three dwords, and `.ZON`/`.BNK` by choice. Also still unwritten: the accepted-deviations list (§4 item 7) and the persistence decision (§5). |
| 2026-12-08 | 2 (Tier B, closed) | **the track is decoded and baked, so Step 2's exit criterion is met.** The last structure - the `.TRC` panel payload - is two parallel arrays, `count` u16 vertex indices then `count` (i16 u, i16 v) pairs in 1/16384, not `count` records of `(index, u, v)`: read as records 568 of NORWAY's 600 first words run past the pool, read as arrays all 4 812 wide panels of the ten tracks keep every index inside its own pool, every coordinate inside `[0, 0x4000]`, and 2 057 of the 2 375 quads are exact UV rectangles. The panel word `+0x0A` is the index of the track's `.MAT` record (below the library count on nine tracks, the counts one to three above the highest index used; the flat/wide split follows the record's texture field; one NEWYORK panel holds 0x8048 and is recorded as such). `TrackMeshBuilder` composes a corner as `slot.origin + pool vertex` (the culling walker's own arithmetic at `0x3C518`), keeps the game's axes so a track and a placed entity share one frame, ear-clips instead of fanning (158 concave panels, 303 with a collinear corner) and winds each triangle with the stored normal; one submesh per `.MAT` record through the track's `.PAL`. NORWAY: 82 slots, 976 panels, 3 852 corners, 40 material slots, bounds `(63.16, 7.33, 79.62)`. Bake: `Meshes/<track>.trd.asset` + `Tracks/<track>.trd.prefab` for all ten (the run now reports `290 meshes, 428 materials, 10 tracks`), `TrackMeshHydrator` rebuilds the same mesh in the player, `AssetPipelineTests.TheBakedTrackEqualsTheRuntimeBuild` compares them. Scene: `35_TrackPreview.unity` (`SceneBuilder.BuildTrackPreview`, `Slipstream.Editor.TrackPreview.Render`), camera framed from the baked mesh. Tests: `contenttests` 162/162 (three new track tests), `TrackMeshTests` 3/3, `AssetPipelineTests` 15/15. Still open and said so: `+0x09`, the flag-bit meanings, NEWYORK's one panel word, and the panel textures (the `.MAT` record names a `*` `.SPR` family; the UVs are in the mesh). |
