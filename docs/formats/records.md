# The race's two record arrays: driver `0x4E` and entity `0xAE`

Both are Tier A: they *are* the race state.  Everything below is either measured by the project
(see [../../tools/README.md](../../tools/README.md)) or decoded out of a `--dump-mem` capture; the
bytes that are still unknown are marked as such, not guessed.

## Driver records - `[0x592D0]` = `0x54444`

```
+0x000  u16   count                     (1 in Practice, 10 in a Single Race)
+0x002  ...   record 0                 (stride 0x4E, so record r is at 0x54446 + 0x4E * r)
```

Record map (offsets relative to `0x54446`; the player is the **last** record in a full field - its
index word is 10 of 10, and in Practice (1 record) it is 1):

| offset | type | meaning | evidence |
|---|---|---|---|
| `+0x00` | u16 | **vehicle type**, 1..10; the race loader indexes the ART table at `0x54D78` (RACER0..RACER9) with `type - 1` (`0x588A5`), so type 7 is `RACER6.ART` | `0x588A5..0x588B7`, dumps |
| `+0x02` | u16 | player slot: **0 on player 1's record**, 1 for player 2, **2 on every AI record**; the loader copies the record pointer into `0x543DD`/`0x543DF` for the values 0 and 1 (`0x588BD`..`0x588E5`).  The value 2's own branch is not read | dumps, `0x588BD` |
| `+0x04` | u32 | cash, `750` - the garage screen prints `CASH: $750` | dump below |
| `+0x0A` | u16 | index in the field, 1-based (player 10, opponents 1..9) | dump below |
| `+0x0C` | u32 | `+0x0D` = **finished** (the byte) | `0x5A676` writes it, `0x51549` tests it |
| `+0x0E` | u16 | lap time, ms (5 072 on the player's lap; 74 785 in the attract lap) | dump below, step 1 |
| `+0x12` | u32 | total time, ms | dump below |
| `+0x16` | u16 | best lap, ms (equals the total after one lap) | dump below |
| `+0x1A` | u16 | the racer's entity handle (`0x6CC` player, `0xAE`..`0x61E` opponents) | dump below |
| `+0x1C` | u32 | progress along the course, from `FUN_0003BD0D` | `tools/README.md` |
| `+0x20` | u16 | **lap counter** (0 -> 1 at the start line, 2 after a lap) | `0x5A62B`, dumps |
| `+0x22` | u16 | backwards-over-the-line flag (swallows a `first -> last` transition) | `FUN_0005A4EC` |
| `+0x24`, `+0x26` | u16 | **rank** (both carry it) | `0x5A67A` counts finished records into `+0x24` |
| `+0x28` | u16 | **current slot** (`0x0836` mid-race, `0x1EB2` at the spawn on track 6) | dumps |
| `+0x2A` | i32 | engine damage, 16.16 | `FUN_00052035` adds on contact |
| `+0x2E` | i32 | control damage, 16.16 | `FUN_00052035` adds on contact |
| `+0x32`, `+0x36` | i32 | **the two weapon pods' ids**, `-1` = empty: the index into the `0x38`-byte name table at `0x5D612` (race-screen.md section 7.2).  `FUN_000521E4` reads them as **dwords** (`MOV EAX,dword [EBX+0x32]` / `[+0x36]`), so the four `0xFFFF` words a spawn dump shows at `+0x32..+0x39` are these two ids followed by the two round counts | `0x521E4`, dumps; garage `0x4C05F`/`0x4C0BE` |
| `+0x3A`, `+0x3E` | i32 | **the two weapon pods' rounds**, `-1` = the Blaster (no bracket); the fire body decrements them (`FUN_0005047C`) and the garage sets them from the weapon record's `+0x1C`, doubling for the loader and capping at 9 | `0x521E4`, `0x5C00F`, `0x4C07C`/`0x4C0DB` |
| `+0x42` | i32 | **the fitted turbo index** into the table at `0x5BD46` (0..4; default 0 = Delphine Injection), `-1` = none; the garage writes it (`FUN_0004C168`) and the vehicle update reads it for the turbo's factor/duration (`0x510DF` -> `FUN_0005BE1D`) | `0x4C19A`, `0x510DF`, `0x51263` |
| `+0x46` | u32 | **the systems mask**: bit 0 Charger, bit 1 Targetter, bit 2 Loader; the garage's systems screen writes it (`FUN_0004C19F`, `0x4C3F0`) and the charger reads bit 0 in the weapon recharge (`0x50CA1`, `0x50F0B`/`0x50F50`/`0x50F95`) | `0x4C3F0`, `0x50CA1` |
| `+0x4A` | u16 | ? (3 on the player, 0 on opponents) | dump below |
| rest | | **not decoded** | |

## Entity records - `[0x26628]` = `0x8C32F0`

A doubly-linked list of `0xAE`-byte records: the head is the list itself (`+0` live count, `+4` next,
`+8` previous), and a record's **handle** is its byte offset in the list (`0xAE` = entity 1, `0x6CC`
= entity 10 - the player).  The driver record names its entity through `+0x1A`, which is that handle.

| offset | type | meaning |
|---|---|---|
| `+0x00` | u16 | live word: 1 while the record is allocated, 0 once it is freed (`FUN_00026c25` / `FUN_00026d98`) |
| `+0x04`, `+0x08` | u32 | next / previous record |
| `+0x14`, `+0x18`, `+0x1C` | i32 | position x, y, z, 16.16 |
| `+0x20` | u32 | the camera-space position `FUN_0002701E` caches (`+0x2` carries "valid") |
| `+0x2C` | i32 | speed, as the vehicle update leaves it |
| `+0x30` | dword | **the picture handle** on a sprite record: `FUN_00042A9A` stores `word[0x42A5B + 2 * type]`, i.e. the loaded `BONUS<type>.SPR`; the cars carry their assembly state here.  An **effect** record's picture is a resource slot (`FUN_00027266`) and only its low word is written (`MOV BP,word[0x1f79e]` then `MOV [ESI+0x30],EBP`, so the high half is the caller's `BP`): a fragment reads `0x110187` for the word 0x187, a sprite square `0x00040240` for 0x240.  On the **crossed-line burst** draw body (`0x28253`) the two halves are the frame's data - ink = the high word (a palette index), turn = the low word (`docs/race-screen.md` 7.5) | `FUN_00042A9A`, `FUN_00027266`, dumps |
| `+0x34` | i32 | **the sprite billboard's half-size**, 16.16: `0x1C98` (7320) on every bonus, which `FUN_00019ACC` draws as a camera-space square at ±this value.  On an **effect** particle it measures `0x200`..`0x3b0`; a debris fragment carries 0 and is drawn from its mesh header instead | `FUN_00027273`, dumps |
| `+0x38` | u32 | **the per-frame body**, called by `FUN_00026BA1` with a message in `AX`: `0x42BD5` on a bonus (the lifetime countdown, `0x5047C` is a car's vehicle update).  The earlier "not a handler" reading was wrong - see below |
| `+0x3C` | u32 | **the draw body**, called by the scene's draw pass `FUN_00026BA1`: `0x42B99` on a bonus (a `BONUS*.SPR` billboard), `0x5949A` on a car (the assembly), `0x1FB0C` on a debris fragment (the `.SHP` model draw), `0x27DB6`/`0x27DA2` on a sprite-square particle, `0x28253`/`0x2823E` on a filled, turned quad (`docs/race-screen.md` 7.5) |
| `+0x48`..`+0x59` | 9 × i16 | **the craft's attitude**: a 3x3 basis in row-major order with `0x4000` = 1.0 - words `0..2` the right axis, `3..5` **up**, `6..8` forward.  The cockpit view copies these 18 bytes into its view entity (`FUN_0002723a` -> `0x27254` -> `FUN_00027152`), so the up row is the **bank** the player sees; the vehicle update maintains it (`FUN_0002708f` rotates it about its own axes with `FUN_00022d61` as the roll, `FUN_00023003` re-orthonormalises).  Measured: held left, the player's craft read 0 -> 44.1 degrees of roll over twelve frames, and the camera has no timing of its own beyond this matrix (it copies these bytes every frame, so the ramp *is* the camera's bank - [race-screen.md](../race-screen.md) section 8).  The forward row is the same vector the vehicle update writes at `+0x5A..+0x5E` (measured equal to within one unit a frame) |
| `+0x5A`, `+0x5C`, `+0x5E` | i16 | **the craft's direction**, three components with `0x4000` = 1.0 - the attitude matrix's **forward row**, written beside it.  Measured against the movement of all nine AI cars in a Single Race over ten frames: dot product 0.99..1.00 (`single-arizona.simrec`, records 880/890) |
| `+0x60` | i32 | **the bonus type** on a sprite record, 0..5 (the picture index after the constructor's random pick and mode substitutions - docs/race-screen.md section 12).  On a **car** record `+0x60` is where its *vehicle block* starts: `FUN_00026F95` returns `entity + 0x60` and the cockpit gauges read it (the rows below).  On a **shot** record it is the **weapon id** (the table index at `0x5D612`; the fire helpers write it and `FUN_0005D5F8` reads it for the weapons monitor label) |
| `+0x68` | u16 | on a shot record, the firing helper's second (`DI`) argument (the helpers compare it with `[0x543DD]` for their weapon-fire announcer lines) |
| `+0x6A` | u16 | on a shot record, **the shooter's entity handle** (the helper's `SI` argument; `FUN_00043E92` compares it with the player's handle `[0x543DD]` before storing the shot in `[0x43237]`) |
| `+0x74` | u16 | the cockpit's **weapon type**, 0..3 (0 = blaster, 3 = turbo; docs/race-screen.md section 7.2) |
| `+0x76`, `+0x78`, `+0x7A` | u16 | the charge of weapon type 0, 1 and 2, `0x4000` = full |
| `+0x7C` | u16 | the vehicle block's `+0x1C`: **the aim scan's target handle** - the entity a shot would hit, or 0.  The vehicle update `fn_00050dd5` runs `FUN_000140BF` every frame and stores its result here (`0x510C7`; 0 when nothing is in the sight, `0x5108C`), and `FUN_000522C0` reads the same word to draw the cockpit's lock ([race-screen.md](../race-screen.md) section 7.3).  Measured in a CAN race: `0x570` (the craft two records along) held for the frames the AI player sat inside the sight cone |
| `+0x80` | u32 | the vehicle block's `+0x20`: a pointer to the driver's record - measured `0x54446` for the player, i.e. driver record 0 of the array above |
| `+0x8E`, `+0x94` | u16 | the **turbo lamp**'s two flags; either non-zero lights `TURBO_N` (section 7.1) |
| `+0x92` | u16 | the charge of weapon type 3 ("Turbo") |
| `+0x64` | i32 | **the bonus lifetime** in ms, `-1` = forever; `FUN_00042BD5` counts it down and frees the record |
| `+0x6C` | i32 | power (the vehicle update writes it from the thrust table at `0x51D6B`) |
| `+0x90`, `+0x9C` | u32 | fire state (the trigger changes `+0x90` 0 -> `0x1F4` and `+0x9C` 0 -> 1) |
| `+0xD0` | u32 | **past the stride** (see below): the reference script read it anyway |

`+0xD0` is 208, but a record is `0xAE` (174) bytes, so that word belongs to the *next* record's
`+0x22` area.  The C# reader (`EntityRecordList` in
[RaceRecords.cs](../../Slipstream%205000/Assets/Scripts/Content/RaceRecords.cs)) therefore exposes
every field up to `+0x9C` and not this one; it needs a re-measurement (a watchpoint on the slot it is
supposed to mirror) before anything may use it.

The entity list in a Practice race, measured with `SLIP_TRACE_ENTER` and a memory dump (the third
column is the `+0x38` word):

| slot | `+0x38` | what it is |
|---|---|---|
| 0 | - | the list head at `0x8C32F0` (its position is the camera's) |
| 1 | `0x5047C` | the player's car |
| 2-15 | `0x42BD5` | **the fourteen pickups of CAN's own list** (`0x55058`), not opponents: their `+0x3C` is `0x42B99`, their `+0x30` is one of `0x13F`..`0x144`, their `+0x60` is the type and their `+0x64` is `-1`.  That is why their positions never change |
| 16 | `0x4A3B2` | **a timer-spawned `DRONE` target** (`FUN_0004A291` at `0x59011` spawns up to six, model `DRONE.ART` at `0x4A234`; `FUN_0004A306` installs the per-frame body `FUN_0004A3B2`, the model-assembly draw `+0x3C` = `0x4A399` and the shadow body `+0x40` = `FUN_00011EEC`).  Its motion node is created with flags `7` (`0x4A349`), so `FUN_000140BF` accepts it as a sight target; message `0x104` runs the orbiting motion `FUN_0004A4CF`, and `0x202` emits `FUN_0004F3A0(5)` debris and spawns a `0x3A98`-lifetime pickup at its position |
| 17, 18 | `0x5C481` | a shot, two projectiles (one per barrel) once the trigger is held |

A real Single Race builds a *different* field: entities 1..9 are the nine opponents and entity 10 is
the player (`handle 0x6CC`), all ten records carry a vehicle type and a player index (`+0x02`), and
every car's `+0x38` reads `0x5047C`.  The race body then appends the track's pickups, so a ten-car
race on track 6 holds them in entity records **11..24** (measured with `--dump-mem 8c32f0:1116` at
poll 60 M of the Single Race fixture: all fourteen at exactly the values of `0x55058`, `+0x3C` =
`0x42B99`, `+0x34` = `0x1C98`).  `+0x38`/`+0x3C` are the record's bodies, and which pair they hold is
what the record *is*: a car's update and its assembly draw, or a pick-up's lifetime tick and its
`sprite` draw.

## Proof

`--dump-mem` of `0x54444` at the end of a finished one-lap Single Race (polls 161 480 704), decoded
by `tools/formats/records.ps1`:

```
driver records: 10, first record at 0x54446, stride 0x4e
  # index     cash laptime    total  bestlap   lap  rank    slot  engine control
  0    10      750    5072   103671    38135     2     8 0x0836       0  -12600
  1     9      750   43207   125262        0     1    10 0x0758       0       0
  2     8      750    3800   104943    39407     2     9 0x0858       0    7192
  ...
  9     1      750   45200    63543    63543     2     1 0x1848       0       0
```

* the **winner** (record 9, rank 1) has `total = best lap = 63 543` - a one-lap race, so the total
  and the best lap must be the same number, and they are;
* the player is record 0 of 10 with index 10, rank 8, slot `0x0836`;
* every record carries `750`, which is what the garage screen showed as `CASH: $750`;
* the handles `0x6CC`, `0x61E`, `0x570`, ... step down by `0xAE` - the entity list's stride;
* the same dump's entity record (handle `0x6CC`) has position `(74.969, 17.270, 78.822)` and handler
  `0x5047C`, and slot `0x0836` in `CAN.TRD` has origin `(75.348, 17.125, 78.318)` - the record says
  the car is in the slot the track geometry says it is in.

## Reader

```powershell
tools\formats\records.ps1 -Drivers  build32\drivers.bin     # --dump-mem 54444:400
tools\formats\records.ps1 -Entities build32\entities.bin    # --dump-mem 8c32f0:800
```
