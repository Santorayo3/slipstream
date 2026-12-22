# The garage: the loadout screen after the track choice

**Status: decoded and implemented (2026-12-14 .. 2026-12-26).**  This document records what has been *proved* about
the screen that follows Choose Track - the hangar with the Weapons / Turbo / Systems / Start Race rows
and the loadout panel.  The transcription is `VehicleLoadoutScreen`/`GarageArt`/`Garage` (section 7),
including the fitted mark on the systems grid (`0x4C444`, section 7.5).  Addresses are flat image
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
            -> FUN_0004DB5F              **not** systems - see below
            -> FUN_0004E4A8              the fourth category screen
```

**Correction (measured):** `FUN_0004DB5F` is not the systems shop.  It loads three sprites and
`MENUFONT.FNT`, then reads the keyboard and accepts only `0-9`, `A-F` (in one state), `A-Z`, space and
return, with a `LINKSET` table and a `CNACLLACWSNA` template - a text-entry screen for the
serial/modem link, not an item grid.  The systems screen is `FUN_0004E4A8` or a body reached from
`FUN_000472FB`; its picture is `GARBOX4` (289x76, one row of four cells: the three upgrades and the
cancel cell), loaded at `0x4BB7E` together with the other three grids.

Measured on the reference run: the **Weapons** row does not open the weapon grid directly - it opens a
pod chooser (`Left Pod` / `Right Pod`, the two slots the panel shows as `EMPTY`), and the grid follows
the pod.  That grid is a **4 x 3 layout of eleven weapons plus `CANCEL`** - `Disrupter`, `Frag`,
`Super Frag`, `Seeker` / `Super Seeker`, `Ambler`, `Scrambler`, `Hyper Neuro` / `Smoker`, `Bomber`,
`Mini Mines`, `CANCEL` - i.e. the twelve-record table **without `Blaster`**, which is the free weapon the
pods start with.  The **Turbo** row opens a **3 x 2** grid directly: the five turbos then `CANCEL`, in
table order.

Each of the four bodies has exactly one hit table of its own (`0x4D3B2` weapons, `0x4DAA5` turbo,
`0x4E3A6` systems, `0x4E888` the fourth), used for the *sub-panel* a purchase opens (a `u16` count and
8-byte rects in panel-local coordinates, after `SUB ECX,0x29` / `SUB EDX,0x36`); the **grid itself is
not in a table** - it is laid out by arithmetic in the body's drawing loop, which is why the tile
rectangles have to come from the listing rather than from a data dump.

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
and the turbo line at the bottom.  Its rows are `FUN_00029DF4` calls (that routine takes `ESI` = the
format string, `EDI` = the block its arguments were patched into, and **`EDX` = the row**), all in
panel-local coordinates:

| row | what | site |
|-----|------|------|
| `0x0E` | `Cash: $%ld` | `0x4CA23`..`0x4CA32` |
| (the two pod labels, patched into `0x4CCBA` and `0x4CCD2`) | `Empty` or the weapon's name | `0x4CB8C`..`0x4CBC8` |
| `0x3B`, `0x42`, `0x49` | the three systems, `%s: %s` | `0x4CAEF` with `iVar3 = 0x3B`, `+ 7` |
| `0x58` | `Turbo: %s` | `0x4CAA5`..`0x4CAB9` |

The panel's origin (the box's top-left, which those rows are relative to) is set before the block and
the box itself is drawn by the same template; the origin and the box's size are the last numbers
missing from this section.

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

**Turbos - `0x5BD46`, records of a name then three dwords** (the name field is padded to a multiple of
four, so the stride varies: `0x20`, `0x1C`, `0x2A`, ...).  Read in table order - which is the order the
turbo grid draws them in:

| # | name | price | factor | duration |
|---|------|-------|--------|----------|
| 0 | `Delphine Injection` | 480 | `0x4666` | `0x1000` |
| 1 | `Corolis Dynamic` | 720 | `0x4999` | `0xC00` |
| 2 | `Dual Derwent` | 960 | `0x4CCC` | `0xA00` |
| 3 | `Cleric Quinn` | 1450 | `0x5000` | `0x800` |
| 4 | `Tech Tech 301` | 2010 | `0x5333` | `0x400` |

The thrust rises with the price and the duration falls - the dearest turbo is the strongest and the
shortest-lived.  The reference frame's `TURBO: DELPHINE INJECTION` is record 0, the cheapest, which is
what a fresh profile carries.

The **systems** tables (the buyable chargers / targetters / loaders) have not been found yet: the three
pointer names above are the *panel's labels*, and the image carries no other `Charger` string, so the
items' names must be reached through a table rather than a string match.

## 5. Assets and state

* `GARAGEA.SPR` (`0x471F0`) - the hangar picture, loaded at `0x4726C`.
* `GARAGEB.SPR` (`0x471FC`) - the second layer (the ship and the foreground), loaded at `0x47288`.
* `GARAGE<n>A.SPR` / `GARAGE<n>B.SPR`, n = 0..9 - the same two layers with the **accepted craft**
  hanging in the picture.  Measured: each pair differs from the plain `GARAGEA`/`GARAGEB` by about 4000
  of 64000 pixels (the craft and its shadow), and vehicle 0's pair shows a different craft than the plain
  pair, so the plain two are not "vehicle 0" - they are the pair with no craft.  The port draws
  `garage<vehicle>a/b` and falls back to the plain pair only when a craft's own pair is missing.
* `MENUFONT.FNT`, `SELECT.SPR` (in the data before `0x4DA90` and `0x4E390`), and the weapons' own tile
  pictures, whose family names are not yet read.
* Cash is driver record `+0x04` (`docs/formats/records.md`: 750 on a fresh profile).
* The loadout is written into the player's driver record: the pod ids `+0x32`/`+0x36`, their
  rounds `+0x3A`/`+0x3E`, the turbo index `+0x42`, the systems mask `+0x46` and the cash `+0x04`.
  `FUN_00051248` cycles the *selected* weapon type in the vehicle block's `+0x14` using those
  inventory fields (`+0x42 != -1` makes type 3, Turbo, available).

## 6. What was owed before the transcription (closed 2026-12-19)

All five items below were read from the listing and implemented; section 7 is the record and
section 7.5 lists the one remaining drawing gap.

1. **The three category screens' bodies.**  `FUN_0004CF09` (weapons), `FUN_0004D4BB` (turbo),
   `FUN_0004DB5F` (systems) and `FUN_0004E4A8` have to be read from the listing, block by block,
   including the patched text templates they jump into (the `0x4ACC0` region for the weapons grid).
   What they own: the grid's **tile rectangles, which are computed in the drawing loop rather than
   tabulated** (the only table each body carries is the purchase sub-panel's), each tile's
   name/picture/price draw, the cost overlay and its green/red choice, the buy/cancel sub-panel, and
   the state writes.
2. **The systems' item tables** - names, prices, pictures (not found by string search; they will come
   out of `FUN_0004DB5F`'s tables).
3. **The panel's exact geometry** (`FUN_0004C9B2`) and the framed border, so the box matches the
   reference frame to the pixel.
4. **The tile pictures' sprite families** - which `.SPR` each weapon/turbo/system tile draws.
5. **The start-race words.**  Which of the front end's words the garage publishes (`[0x543F8]`,
   `[0x543FA]`, `[0x543FC]`, `[0x54440]`, `[0x543F0]`) once Start Race is taken, per
   `docs/formats/race-config.md`; then the port can enter its race scene with the same loadout.

## 7. What the port has today

* `Slipstream.Game.Garage` - the two item tables transcribed with their addresses (twelve weapons with
  their three pod prices and sight angles, five turbos with price/factor/duration) plus the
  affordability rule the hover overlay uses (`CanAfford`).  Pinned by `GarageTests`.
* `Slipstream.Game.GarageArt` - the pictures, the fonts, the string table and the text composers; the
  measured layout constants live here.
* `Slipstream.Game.VehicleLoadoutScreen` - the screen, a component on the `Vehicle Loadout` canvas in
  `11_Menus.unity` (sorting order 4, `CanvasScaler` `Expand`, `BlackBackground` + `Screen`, the five
  layers as scene objects): `Stage.Menu` (Weapons / Turbo / Systems / Start Race), `Stage.Pods` (the pod
  chooser), the three grids, the purchases and the panel; Start Race raises `StartRaceRequested`, which
  `MenuController` answers by loading `20_Race`.
* `Slipstream.Tests.VehicleLoadoutTests` - the row rectangles and their hit tests, the row and tile
  labels, the panel's row constants, the grid shapes, the pod pricing, and the archive's own string
  block (read from `SLIPCD.RES`).
* the port's **item tooltips**: a `Tooltip` child of the grid (`tooltip_box.png` at its native
  162x31 pixels, centred above the grid's top edge) with a vertically centred `GARWEAP.FNT` label,
  the same face as the tile names. Hovering a weapon, turbo or system tile shows the action from
  the game's own manual (`res/game/Manual.PDF`, "Weapons Info" / "Turbo Info" / "Targeting
  Systems"), with the record's sight and round count where relevant; Cancel and Exit hide the
  tooltip. The texts live in `Garage.WeaponDescription` / `TurboDescription` / `SystemDescription`
  in English, French and German and follow the configured language; because `GARWEAP` covers only
  characters 32..122, the translations use ASCII letters without accents or umlauts. The box is not
  scaled and is hidden outside the grids.

### 7.1 The screen's strings are data

The four button labels are not in the hardware image at all: they are the archive entry
**`garage.st0`** (139 bytes, `SLIPCD.RES` offset `0xDC165B`; `.st1`/`.st2` are the French and German
tables), in the same `tag + u16 length + NUL-terminated text` form as the other `.ST` tables
(`docs/formats/st.md`):

    REP3 "Ok"          BUT1 "Weapons"     BUT2 "Turbo"      BUT3 "Systems"
    BUT4 "Start Race"  WEP0 "Load..."     WEP1 "Left Pod"   WEP2 "Right Pod"
    CANC "Cancel"      EXIT "Exit"

The port reads all three (`GarageArt.TryBuild(vehicle, language, ...)` / `ReloadStrings` via
`Localisation`): the four row labels, the pod-chooser labels, and the grids' `CANC`/`EXIT` tiles
follow the live language setting (`VehicleLoadoutScreen.TileLabels`).  Weapon/turbo names and the
panel's `Cash:`/`Charger:`/`Turbo:` lines are the image's own English table and are not localised by
the original.

### 7.2 The pod chooser is four rows, not two

`FUN_0004BF26` draws `WEP0` with the button routine at screen rect `(13,83)-(113,105)` and then
`WEP1`, `WEP2`, `REP3` from the row table at `0x4C124`.  Only **three** rows are in its hit table
(`0x4C122`), and the two purchase paths it takes are hit rows 1 and 2, which are *screen* rows 2 and
3 - so `Load...` is a header and the clickable rows are Left Pod (111), Right Pod (139) and Ok (167).
That is exactly what the captured frame shows, and it is what `VehicleLoadoutScreen.PodFirstRow`
encodes.

### 7.3 The two fonts, measured

The row labels use **MENUFONT** - the same face the start menu's rows use, which is what the front
end's own frames show; the button routine keeps whatever font the front end has current (`0x5611c`
hands `0x28685` the handle).  The panel and the grids use the 6x6 **GARWEAP**: in the original's own frame `Cash: $750`
spans x 199..236 at y 97..101 and `Turbo: Delphine Injection` spans x 171..264, i.e. 3.8 pixels per
character - `GARWEAP` measures 39 and 95 for those strings, `MENUFONT.FNT` would give 86 and 206.
Composed with those fonts the port's panel lands on x 198..235 and 170..263, within a pixel of the
capture.  The cost overlay uses the solid-colour blitter (`StampSolid`), as the original does for its
green/red price.

### 7.4 The 4:3 frame

The garage is a canvas in `11_Menus.unity` like every other menu (`Vehicle Loadout`, sorting order 4,
`CanvasScaler` on `Expand` against the 320x240 reference), with a `BlackBackground` image that stretches
with the canvas and a `Screen` rect of 320x200 stretched by 1/PixelAspect.  Nothing is built at run time:
the two hangar layers, the panel, the grid and the row band are scene objects referenced by the screen
component, so they can be edited in the Editor.  `Expand` is what keeps the 4:3 frame at its own size at
any window aspect, the surplus width becoming the black surround - matching by width (which is what an
earlier version did) cropped the top and bottom.

### 7.5 Still owed

Everything below was read and implemented (2026-12-17 .. 2026-12-19), and the *fitted* marks
(`0x4C444`) were implemented on 2026-12-26 (`GarageArt.ComposeGrid(kind, systemsMask)` blits
`GARGOT.SPR` at the three points, `VehicleLoadoutScreen.FittedMask`): the garage has no drawing gap
left.

1. ~~**The button chrome.**~~ - **done**: `GarageArt` composes the four `FUN_0005609F` lines in
   palette indices `0x25`/`0x2B`/`0x0A` and the `GARAGE?A` hover patch, with the label centred at
   row top + 5 ([configuration.md](./configuration.md)).
2. ~~**`CNFBLOCK.SPR`**~~ - **explained and built**: the 119x19 checkerboard is the Configuration
   screen's Difficulty blocker ([configuration.md](./configuration.md)), not a garage asset;
   `GarageArt` loads it under `HoverPatternId` as a probe and nothing uses it (the garage's hover
   patch is `GARAGE?A`'s own pixels).
3. **The grid's own drawing loop** (`FUN_0004C476`, `FUN_0004C6FE`): the cells, the pen rows and the
   two price colours are read out of those loops and their tables (section 7.7) and implemented.
   The systems grid's fitted marks (`0x4C2A7..0x4C2DB`) are in as well: the mask at `0x4C466` is
   shifted one bit per system and every set bit blits the picture at `0x4BA86` - `GARGOT.SPR`,
   40x34, loaded at `0x4BC38` from the name at `0x4BA5B`, no palette of its own and index 0
   transparent - 24 px left and 18 px up from the system's point in the table at `0x4C444`, i.e.
   screen `(30,120)`, `(98,120)`, `(166,120)`.
4. ~~**The systems' items**~~ - **read and implemented (2026-12-17)**: the systems screen is
   `FUN_0004C19F` (the garage loop's row 3, `0x4BE27`), not `FUN_0004E4A8`; `FUN_0004DB5F` is the
   serial/modem text-entry screen.  Prices are `300 / 500 / 700` (`0x4C46A`); `BuySystem` keeps
   the mask in `_fitted` and writes it into the player's record with the rest of the loadout.
5. ~~**The race set-up**~~ - **done**: the port publishes the picked track and the loadout and
   loads `20_Race`; the machine writes the loadout into the player's driver record before the
   original's setup reads it (section 7.6).

### 7.10 The pod's rounds and the panel's opening

**Rounds.**  The pod line is built as `name[<digit>]` and *split at the bracket*: `FUN_0005C00F`
copies the weapon record's name into a scratch buffer and appends the three bytes at `0x5C069` -
`'[' 0x5B`, a patched digit, `']' 0x5D` - when the count is ≥ 0; the body then measures the buffer
(`FUN_00028493`), sees the trailing `]` (`0x4CB91`), blanks the `[` and draws the name on row `0x1C`,
then restores the byte and draws `[n]` from there on row **`0x28`** (`0x4CBC8`).  The digit is the pod
count word (`record +0x3A` / `+0x3E`) and the `Blaster`'s is -1, so it gets no bracket.

The count word is set at purchase, and the order explains it: `FUN_0005C06D` takes the cash first,
then **`FUN_0005C0B3` overwrites EBX with the weapon's +0x1C** - the rounds (`EBX = [0x5D612 + id*0x38
+ 0x1C]`, which Ghidra decompiles as an empty stub but the assembly is explicit) - doubling it when
the **loader** is fitted (bit 2 of the systems mask `+0x46`) and capping at 9 (`0x4C067..0x4C07C`).
Rounds are per weapon: Blaster -1, Disrupter 8, Frag/Super Frag/Seeker/Ambler/Scrambler/Hyper
Neuro/Smoker/Bomber 3, Super Seeker 4, Mini Mines 8.

**Which price.**  `FUN_0005C06D` indexes `record + 0x10 + slot*4` by the value `FUN_00049F04`
answers.  The garage sets `[0x47234]` to **-1** on entry (`0x4CD71`), so the getter returns the
configured difficulty word `[0x492EA]` (0 Easy, 1 Normal, 2 Hard) from the Configuration screen's
Difficulty panel: Easy shows and charges `+0x10`, Normal `+0x14` and Hard `+0x18`.  The shipped
image's default difficulty is 1 (Normal), so both pods pay the **middle** price (`+0x14`) - Frag
550, which is why the reference frame reads `CASH: $200` after one purchase (750 - 550).
`VehicleLoadoutScreen` reads `ConfigurationSettings.difficulty` for both `HoveredPrice()` and
`BuyWeapon()`.

**The cheat switch.**  When `[0x53FC8]` (the REFINERY cheat, toggled from any menu list; see
`docs/formats/mainmenu.md`) is non-zero the garage's purchase checks skip both the cash comparison
and the deduction: the two pod paths at `0x4C041`/`0x4C0A0` (`JNZ 0x4C05F`/`0x4C0BE`), the turbo path
at `0x4C17F` (`JNZ 0x4C19A`), the systems path at `0x4C3B2` (`JNZ 0x4C3D4`), and the grid confirm
checks at `0x4C603`/`0x4C8C2` (`JNZ 0x4C622`/`0x4C8EA`).  The price label still colours by the cash
on hand.  `VehicleLoadoutScreen.CanPurchase`/`CashAfterPurchase` implement the rule; the item is
still fitted and its rounds/mask written as normal.

**The opening.**  The garage loop sets `[0x4BECC] = 0` and `[0x4BECE] = 0x4000` on entry
(`0x4BC3F`, `0x4BC48`) and each frame adds `(0x8000 * delta) >> 14` = **2·delta**, clamped to the
target (`0x4BCBA..0x4BCF1`).  Each frame then draws the panel picture through `FUN_0005BA9C(sprite,
scale = [0x4BECC], CX = 137, DX = 83, BX = 217, BP = 118)`: it lerps the destination rect between
the picture's own box `(137,83)-(298,189)` and the point `(217,118)` and hands it to
`FUN_00032234`, a nearest-neighbour scaled blitter.  So the panel grows out of `(217,118)` - its
horizontal centre, 35 rows below its top edge - over `0x4000 / (2·delta)` frames; with `delta` in
the same unit the Choose Track level ramp was measured in (`0x4000` units per second) that is **half
a second**.  The port sets the panel's position from the same lerp each frame
(`VehicleLoadoutScreen.PopupRect`), but keeps the picture at its own size and scales the *transform*
by the lerped width and height, so the window's lines - TMP labels parented to it - are scaled with
the picture exactly as the original's stamped bitmap was.

### 7.9 A fitted pod shows its weapon's picture (FUN_0004C9B2)

The panel's pod boxes are `(18,25)-(77,49)` and `(86,25)-(146,49)`, panel-local (0x4CB0D, 0x4CBE6),
and the body draws each pod in this order:

| at | what |
|---|---|
| `0x4CA37`, `0x4CA66` | `EAX = [rec+0x32]` / `[rec+0x36]` - the pod's weapon id; `EBX = [rec+0x3A]` / `[+0x3E]` - its count |
| `0x4CA51` | a fitted pod's line comes from `FUN_0005C00F`: `EAX` id → `0x5D612 + id*0x38`, copy the record's **name**, and append `BL + '0'` **only when the count is ≥ 0**; an empty pod keeps the literal at `0x4CD05` = "Empty" |
| `0x4CB39` | **the picture**: the weapon's own cell from the weapons *grid* picture (`SI = [0x4BA6A]` = GARBOX2), its table entry `0x4BA86 + id*8`, drawn with the cell's top-left at the box's top-left and clipped to the box |
| `0x4CB82` | **the name** over the picture: row `0x1C` = 28, centred in the box (18..77 / 86..146) |

So the picture is not a separate sprite: it is the cell region of GARBOX2 copied pixel for pixel, which
is why the port's `GarageArt.DrawPod` reads the same table entry it uses for the grid tile and copies
it into the panel.  The weapons' cell table is indexed by **weapon id** (`0x4BA86 + id*8`); its entry 0
is the Blaster's own (a degenerate 1-pixel entry, since the Blaster is never in a grid) and the grid's
twelfth tile, CANCEL, is the entry after Mini Mines at `0x4BAE6`.

The panel's text ranges, also from the body: the cash, the three systems and the turbo are centred in
`x 15..148` (`0x4CA10`), each pod's line in its own box.  The picture is drawn **before** the name, so
the name stays legible over the cell's dark top rows.

### 7.8 How a button is actually drawn (FUN_0005609F, read line by line)

The four rows are **not filled boxes**.  The routine takes the rectangle in `EAX, EBX, ECX, EDX`
(left, top, right, bottom), the label's tag in `EDI`, the string table in `EBP` and a *sprite* in `SI`,
and does exactly this:

| at | what |
|---|---|
| `0x560AD` | line `(left,top)-(right,top)`, colour **0x25** (194,194,194) |
| `0x560BC` | line `(left,top)-(left,bottom)`, colour **0x2B** (222,222,222) |
| `0x560CA` | line `(left,bottom)-(right,bottom)`, colour **0x0A** (48,48,48) |
| `0x560D8` | line `(right,top)-(right,bottom)`, colour **0x0A** |
| `0x560E6` | clip to `(left+1, top+1)-(right-1, bottom-1)`, then blit `SI` at `(0,0)` |
| `0x56117` | label: centred between `left` and `right`, pen row **top + 5**, in the current font - MENUFONT |

The blit at `(0,0)` clipped to the inside is what makes a button look transparent: it redraws the
*screen's own picture* inside the rectangle.  The caller decides which picture: `FUN_0004FB…`'s menu
loop sets `SI` to **GARAGE?B** for an ordinary row and to **GARAGE?A** for the row under the pointer
(`0x4BD66..0x4BD70`), so the hovered button is the one *without* the second layer - it looks lighter,
and that is the whole of the "highlight".  The port composes the four lines in `GarageArt.ComposeRows`
and puts a `Hover patch` RawImage (the GARAGE?A texture, cropped by `uvRect` to the row) over the
overlay for the hovered row.

`CNFBLOCK.SPR` is not part of this routine; it is the Configuration screen's Difficulty blocker
([configuration.md](./configuration.md)).

### 7.7 The cells and the text inside them (read out of the drawing loops)

The tiles are **data**, not arithmetic: each grid's loop walks a table of eight-byte entries
`left, top, right, bottom` in *screen* coordinates, and the text inside a cell is centred in that box.

| grid | picture at | table | cells | name pen | price pen |
|---|---|---|---|---|---|
| weapons | (12, 0x52) `0x4C4BE` | `0x4BA8E` | 12: `24..84 / 92..152 / 160..220 / 228..288` by `99..122 / 129..152 / 159..182` | top + 1 | top + 10 |
| turbo | (13, 0x53) `0x4C74C` | `0x4C920` | 6: `23..105 / 113..195 / 203..285` by `101..138 / 144..181` | top + 2 | top + 10 |
| systems | (12, 0x65) `0x4C1F3` | `0x4C400` + exit `0x4C418` | 4: `24..84 / 92..152 / 160..220 / 228..288` by `112..165` | top + 2 | - |

The price is drawn with palette index **0xFC** when the cash covers it and **0xFD** when it does not
(`MOV EAX,0xfc` / `0xfd` before the colour call), so the port takes the two colours out of GARAGEA's own
palette instead of inventing green and red.  The price label's `TmpFontHydrator` is `solidInk`: the
original stamps the price with the solid-colour blitter, so its atlas is a white mask and the label
tint is the palette colour; the ordinary palette-resolved atlas would carry RESULTS.FNT's single `0x3A`
index through GARAGEA (dark red) and multiply the green/red tint nearly to black in a player build.
The systems grid's fourth cell is the `EXIT` tag ("Exit"),
not `CANC` - which is why the port labels it *Exit* - and its three upgrade cells are the panel's own
names, with a fitted mark blitted 24 px left and 18 px up from the points at `0x4C444`
(`(54,138)`, `(122,138)`, `(190,138)`): `GARGOT.SPR` (a tick, 40x34, index 0 transparent) at screen
`(30,120)`, `(98,120)`, `(166,120)` - grid-picture-local `(18,19)`, `(86,19)`, `(154,19)` - for each
bit of the mask at `0x4C466` (`GarageArt.FittedMarkX`/`FittedMarkY`/`FittedMarkOffsetX`/`Y`).

The panel's two pod boxes are the picture's own dark cells, `x 16..79` and `x 85..148` (measured on
`GARBOX1`); the port centres "Empty" in those, which is where the previous version was six pixels out.

### 7.6 The race hand-off

`MenuController.OnStartRace` publishes the words the original's own setup reads - the mode `[0x543F0]`
the race-type row wrote, the track id `[0x543FC]` the confirmed row answered with and the garage's
loadout - as a `Slipstream.Sim.RaceConfig` on `GameBootstrap`, the one object that survives a scene
load (`GameBootstrap.StartRace`), and loads `20_Race`.  The loadout is a `RaceLoadout` carrying
exactly the fields the original garage writes into the player's driver record: cash at `+0x04`, the
two pod weapon ids at `+0x32`/`+0x36`, their rounds at `+0x3A`/`+0x3E` (the loader doubles them at
purchase, capped at 9), the turbo index at `+0x42` (default 0, the Delphine Injection) and the
systems mask at `+0x46` (bit 0 Charger, bit 1 Targetter, bit 2 Loader).  That record is the one at
`0x54446` whose `+0x02` word is 0, the record `FUN_0004BAEF` selects for the garage.
`slip_race_config_set` writes those fields on a fixture boot before the guest starts; the record
builder `FUN_00058448` has already run by the fixture's entry, and `FUN_000586F2` does not reset the
loadout words (the race's own `+0x201` reset only clears the record's race counters, including
engine/control damage at `0x50585`/`0x5058C`), so the original
race code sees the same inventory it would have seen after the garage: `FUN_00051248` cycles the
selected weapon across slots 1..3 when `+0x32`/`+0x36`/`+0x42` are in use, `FUN_000521E4` names
them, the fire body decrements `+0x3A`/`+0x3E`, the charger reads bit 0 of `+0x46`, and the turbo
update reads the table record at `+0x42`.  The front-end-walk fallback has no fixture to write the
words earlier, so `MachineHost` applies the same `slip_loadout_set` once the race has been reached
(before the spawn pass, while the guest is parked).  The race scene takes the published words before
it does anything else (`RaceSession.Awake`): `trackId`, `bootMode` and the loadout become the chosen
track and mode, so the machine's fixture boot writes the same track and loadout into the guest
(`MachineHost.StartFromFixture` -> `RaceConfig.Track`), and the scene's own content - the track
model, the sky, the minimap, the palette ids it resolves - is the chosen track's.  The guest needs **both** copies of the id: `[0x543FC]` is
what the asset loader reads, `[0x592D6]` (and the `AX` the setup saves into it) is what the globe,
the per-track tables and the start grid read - writing only the word draws the chosen track's mesh
over the fixture's grid (measured 2026-12-14, [race-config.md](./race-config.md) "The id lives in two
places").  A `20_Race` opened on its own (Play Mode from the scene, the
presentation tests) has no published race and keeps the words its inspector carries (track 6, Arizona /
`CAN`); the words are taken once, so a scene reload cannot replay a stale choice.

**One scene, not ten.**  The scene carries no specific track prefab.  `RaceSession` uses a plain
`TrackMeshHydrator` placeholder if the scene has one, otherwise it creates a `Track` object at runtime,
and points it at the chosen track (`TrackMeshHydrator.ShowTrack`), which always rebuilds it from that
track's own `.TRD`/`.TRC`/`.MAT`/`.PAL` on the runtime path.  That is the content layer's own rule
([asset-pipeline.md](../asset-pipeline.md)): a scene stores ids and the bytes come from the user's copy,
so a per-track scene would be ten copies of the same hierarchy to keep in step (and the camera, HUD and
mirror with them).  The baked `Tracks/<id>.prefab` assets are Editor inspection copies only: their mesh,
materials and `Scenery Objects` children follow the same builders as the runtime path, but a race never
trusts their baked mesh.  The HUD's *own* pictures keep the track palette they were baked with - the
console's grey ramp is identical in all ten (`SpritePaletteTable.TrackPalette`), which is why one baked
track can serve them all.

The scene's bootstrap (`GameBootstrap` + `SimulationRunner` + `InputRouter`) used to sit **on the race's
content root**, so `GameBootstrap.Awake`'s duplicate-instance `Destroy(gameObject)` - which fires
whenever the front end's persistent bootstrap is already alive - took the whole race hierarchy with it
and the scene rendered black.  It now lives on its own `Bootstrap` object in `20_Race`, like `Menus` in
`11_Menus`.  The race scene boots the machine from its fixture (`MachineHost.FixturePath`) and adopts it
as soon as it reaches the race (about 3.7 s, 10 driver records at poll 37 223 520 on a Single Race).


