# The garage: the loadout screen after the track choice

**Status: mapped, not implemented (2026-12-13).**  This document records what has been *proved* about
the screen that follows Choose Track - the hangar with the Weapons / Turbo / Systems / Start Race rows
and the loadout panel - and what is still owed before it can be transcribed.  Addresses are flat image
addresses (`re/import/slipstrm.img`); the screens are read out of the listing
(`re/disasm/slipstrm.asm`), the data out of the image itself.

## 1. Where it sits

```
Choose Track confirm (0x5B1AD, [0x5B358] = the row)
  -> FUN_000557B6 (the front-end screen loop, docs/formats/race-config.md)
       -> FUN_00055FEA -> FUN_000472FB   the garage menu (the hangar, the four rows)
            -> FUN_0004BF26              the loadout panel loop
                 -> FUN_0004C9B2         one frame of the panel (cash, slots, systems, turbo)
       -> FUN_0004CD6B                   the category screens' picker
            -> FUN_0004CF09              weapons   (grid of eleven + Cancel)
            -> FUN_0004D4BB              turbo     (FUN_0004D485 dispatches)
            -> FUN_0004DB5F              systems
            -> FUN_0004E4A8              the fourth category screen
```

`FUN_000472FB`, `FUN_0004CF09`, `FUN_0004D4BB`, `FUN_0004DB5F` and `FUN_0004E4A8` **all fail to
decompile**: each builds its text frame by *patching call arguments into its own code stream* (the
`_DAT_0004CD2C = *puVar4` idiom in `FUN_0004C9B2`: a label pointer and a state pointer are written into
the immediates of print calls, and `']'` bytes are swapped in and out of the stream as the state
changes).  Ghidra reports "Bad instruction count exceeded" because it follows a branch into a patched
block.  They have to be read from the listing block by block - that is the work item in section 6.

## 2. The rows and their hit test

The garage's own loop (`FUN_0004BF26`) hit-tests its rows through the same generic routine the track
list uses, `FUN_0005B84E(rects, x, y)`: a `u16` count followed by 8-byte records `x1, y1, x2, y2`
(inclusive).  The tables are loaded into `EDI` immediately before each call:

| site | table | contents |
|------|-------|----------|
| `0x4BF2F` | `0x4C122` | 3 rects: (13,111)-(113,133), (13,139)-(113,161), (13,167)-(113,189) |
| `0x4C1C5` | `0x4C3FE` | the panel's sub-panel |
| `0x4C490` | `0x4BA8C` | |
| `0x4C71E` | `0x4C91E` | |
| `0x4D17F` | `0x4D3B2` | the category screen's sub-panel |
| `0x4D67A` | `0x4DAA5` | |
| `0x4DDC7` | `0x4E3A6` | |
| `0x4E634` | `0x4E888` | |

The four main rows are `y 83..105, 111..133, 139..161, 167..189` (measured in the reference runs:
`tracks2.ps1` "the garage screen after the track choice has its four rows between the separators at
y = 83/111/139/167", and the Start Race click at y = 181; the first row is not in the table above
because the table at `0x4C122` starts at 111).  Their label positions are `(63, 122)`, `(63, 150)`,
`(63, 178)` - the three `u16` pairs at `0x4C152` - in `MENUFONT.FNT` (`0x4CD36`).

## 3. The loadout panel

Drawn by `FUN_0004C9B2` (one frame; `FUN_0004BF26` calls it before its input loop).  Its strings are
in the image:

| address | text | role |
|---------|------|------|
| `0x4CC94` | `Cash: $%ld` | the player's cash, from driver record `+0x04` (docs/formats/records.md) |
| `0x4CCA3` | `Turbo: %s` | the fitted turbo's name, or nothing when none is fitted |
| `0x4CD05` | `Empty` | an unfilled weapon slot |
| `0x4CD0B` | `Not Fitted` | a system slot with nothing in it |
| `0x4CD16` | `Fitted` | a system slot that is filled |
| `0x4CD25` | `%s: %s` | the system line: the label and the state |
| `0x4CD36` | `MENUFONT.FNT` | the panel's font |

The three system labels are a pointer table at `0x4B9C8` -> `0x4B9D4` `"Charger"`, `0x4B9DC`
`"Targetter"`, `0x4B9E6` `"Loader"`; the panel prints each as `%s: %s` with `Not Fitted` / `Fitted`, at
rows `y = 0x3B + 7i` (`0x4C9xx`: `iVar3 = 0x3B`, `+= 7`).

The panel itself is the framed box the reference frame shows: a dark interior with a dashed
black/yellow border, the cash line at the top, two weapon slots side by side, the three system lines,
and the turbo line at the bottom.  Its exact geometry is in the `FUN_0004C9B2` text block and is not
yet transcribed (section 6).

## 4. The item tables (decoded)

**Weapons - `0x5D612`, 12 records of `0x38` bytes** (`RaceWeapons` already reads the names from here):

| +0x00 | 16 | name, NUL-terminated (`Blaster`, `Disrupter`, `Frag`, `Super Frag`, `Seeker`, `Super Seeker`, `Ambler`, `Scrambler`, `Hyper Neuro`, `Smoker`, `Bomber`, `Mini Mines`) |
| +0x10 | u32 | price when fitted in weapon **slot 1** |
| +0x14 | u32 | price for **slot 2** |
| +0x18 | u32 | price for **slot 3** |
| +0x1C | u32 | `-1` on Blaster, otherwise a small count (3, 8, ...) |
| +0x20 | u32 | `0x4000` on most |
| +0x24 | u32 | `0x4000` on most |
| +0x28 | u32 | the weapon's handler (a code address, e.g. `0x5C3BF`) |
| +0x2C | u16 | the sight half-angle, `0x145` = 325 (docs/formats/constants.md section 8) |
| +0x30 | u32 | `0x10000` / `0x20000` |
| +0x34 | u32 | `0x10000` / `0x000F0000` |

Measured against the reference frame: `Frag` carries 500 / **550** / 600 and the hover overlay in the
weapons grid showed `$550` - the price of the slot being filled.  `Blaster`'s three prices are 0, which
is why it is the free starting weapon.

**Turbos - `0x5BD46`, records of `0x20` bytes**: name (16) then `price`, a 16.16 factor (`0x4666`,
`0x4999`, `0x4CCC`), and a duration/thrust word (`0x1000`, `0xC00`, `0xA00`).  The first four names are
`Delphine Injection` (480), `Corolis Dynamic` (720), `Dual Derwent` (960), `Cleric Quinn` (prices
continue past the dump read so far).  The reference frame's
`TURBO: DELPHINE INJECTION` is the first record - the cheapest one.

The **systems** tables (the buyable chargers / targetters / loaders) have not been found yet: the three
pointer names above are the *panel's labels*, and the image carries no other `Charger` string, so the
items' names must be reached through a table rather than a string match.

## 5. Assets and state

* `GARAGEA.SPR` (`0x471F0`) - the hangar picture, loaded at `0x4726C`.
* `GARAGEB.SPR` (`0x471FC`) - the second layer (the ship and the foreground), loaded at `0x47288`.
* `MENUFONT.FNT`, `SELECT.SPR` (in the data before `0x4DA90` and `0x4E390`), and the weapons' own tile
  pictures, whose family names are not yet read.
* Cash is driver record `+0x04` (`docs/formats/records.md`: 750 on a fresh profile).
* The loadout is written into the player's driver record: the inventory fields are `+0x32`, `+0x36`,
  `+0x42` (docs/formats/constants.md section 8 reads them when it cycles the selected weapon), so the
  purchase screen's state is those words plus `+0x14` (the selected weapon).

## 6. What is owed before this screen can be transcribed

1. **The three category screens' bodies.**  `FUN_0004CF09` (weapons), `FUN_0004D4BB` (turbo),
   `FUN_0004DB5F` (systems) and `FUN_0004E4A8` have to be read from the listing, block by block,
   including the patched text templates they jump into (the `0x4ACC0` region for the weapons grid).
   What they own: the grid's tile rectangles, each tile's name/picture/price draw, the cost overlay and
   its green/red choice, the buy/cancel sub-panel and its hit table, and the state writes.
2. **The systems' item tables** - names, prices, pictures (not found by string search; they will come
   out of `FUN_0004DB5F`'s tables).
3. **The panel's exact geometry** (`FUN_0004C9B2`) and the framed border, so the box matches the
   reference frame to the pixel.
4. **The tile pictures' sprite families** - which `.SPR` each weapon/turbo/system tile draws.
5. **The start-race words.**  Which of the front end's words the garage publishes (`[0x543F8]`,
   `[0x543FA]`, `[0x543FC]`, `[0x54440]`, `[0x543F0]`) once Start Race is taken, per
   `docs/formats/race-config.md`; then the port can enter its race scene with the same loadout.

## 7. What the port has today

Nothing of this screen: after a confirmed track the port logs the id and re-shows the picker
(`docs/formats/track-select.md` section 7, item 7).  The race scene exists and runs from a captured
state, so the last step of the chain - Start Race into `20_Race.unity` with the chosen track and
loadout - is the piece this screen has to feed.
