# The race configuration: the words a race is started from

**Status: being measured (2026-12-10).**  This document is the table `Slipstream.Sim.RaceConfig`
mirrors and the plugin writes (docs/unity-plan.md §0c).  A row exists here only when a *measurement*
puts it here - the diff of two runs that differ in exactly one menu choice.  A field nobody has
measured is not in the table and not in `RaceConfig`; the open questions at the end list what is
still owed.

Why this table exists: the original's front end does not build a race, it *publishes a few words*,
and the race setup reads them and derives everything else - which track to open, how many driver
records, which `RACER<n>.ART` each one gets, the grid slots.  So the port can boot into a fixed
machine state, write these words, and let the original build the chosen race.  Nothing is enumerated
per track or per vehicle; the mapping below is what makes that true.

## The table

| address | width | meaning | values | where the setup reads it / who writes it | evidence |
|---|---|---|---|---|---|
| `0x543F0` | word | mode | `0x11` Practice, `0x12` Single Race, `0x13` Championship | written from the selected menu item's record by `0x59C76` (`[0x543F0] = word[item+6]`) | `formats/constants.md` §9a |
| `0x54440` | word | player count | 1, 2 | same store (`word[item+8]`) | `formats/constants.md` §9a |
| `0x543F8` | word | selected vehicle | 1..10 (console sprite is `CON<n>` with `n = [0x543F8] - 1`) | the select screen cycles it at `0x5587A`, stores at `0x5588E` | `race-screen.md` §2 |
| `0x5B358` | word | chosen track **row** | 1..10 | confirm gate `0x5B1BB` stores the hovered row | `formats/constants.md` §10 |
| `0x543FC` | word | track **id** | 1..10 (the row maps through `byte[0x54E0F + row]`) | the front end's track write | Step 5's write list, `docs/unity-plan.md` |
| `0x54008` | word | the front end's "allowed track" gate | 1 during the list | boot path `0x104FC` validates it against `1..10` | `formats/constants.md` §10 - **not** part of a race config; it only gates the menu |

`0x54444` (driver-record count) is **not** in this table on purpose: the loader writes it from the
mode, so writing it ourselves would be inventing what the loader derives.

## How a row gets here (the recipe)

The project's method, applied to configuration:

1. run the front end twice through the harness (`build32/slipstrm32.exe`), identical except for **one**
   choice - the track row via `SLIP_POKE=<poll>:0x54008:4:<row>`, the vehicle via a select-screen
   click, the mode via the race-type item;
2. stop both at the same point (`--polls`) - the race setup's entry, or any poll before it;
3. `--dump-mem <range>` on both, and diff the two files: the differing bytes are the words that
   choice wrote;
4. confirm by writing the word back on the other side and checking the race that results, not by
   reading the value's shape.  A row is only accepted with the *site* that reads it, not just the
   address that changes - otherwise a store of a derived copy looks like the input.

Two runs that differ in one choice also differ in "everything downstream of that choice", so the dump
range has to be taken **before** the loader runs.  Taking it after the loader starts reports the whole
driver table as a difference, which is a true statement about the race and a useless one about the
config.

## Open questions (what a later session owes)

* **Opponents and their order.**  Nine records are built by the loader; whether the front end
  *chooses* the field or the loader derives it from the mode is not measured yet.  If the front end
  chooses, those words belong in the table; if the loader derives it, the field is content and stays
  out (Tier B choice or the original's own rule, decided by reading the code).
* **The player's tuned record.**  The garage writes the player's damage/power/weapon fields into the
  driver record (or into a profile the loader copies).  Which of the two decides whether a config can
  carry a tuned vehicle, or whether the original's garage routine has to be called with the values.
* **Difficulty / number of laps.**  Both are likely words; neither is measured.
* **Championship state** (round, points carried between races): the loader may read a series table
  that a single race does not.
* **Two players.**  `[0x54440] = 2` changes the view and the second record; whether anything else is
  read is unmeasured.

## The fixture this table is written into

`state32.c`'s container (registers, x87, guest RAM, every device model, the virtual clock) captured at
the race setup's entry - one file for every race, because the differences between races are the words
above.  Captured by the original's own code, from the user's own `SLIPSTRM.EXE`, stored with the rest
of the derived content (never committed, never shipped), and re-recorded whenever the script that
produces it changes.
