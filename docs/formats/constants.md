# Gameplay constants — frozen for the Unity rewrite

This is the reference for every number the simulation compares or stores that is not track or
vehicle *content*.  Two tiers, the same split as [PLAN.md](../../PLAN.md):

* **frozen in code** — scalars the program compares, and the *layout* of the parameter tables.
  They live in
  [GameplayConstants.cs](../../Slipstream%205000/Assets/Scripts/Sim/GameplayConstants.cs)
  and the block at the bottom of this file is read back by
  [tools/gameplaytests](../../tools/gameplaytests/Program.cs), so a change on either side fails a
  test;
* **hydrated content** — the parameter *values* (per vehicle, per track) and the sin/asin/atan
  tables.  They ship inside `SLIPSTRM.EXE` and `MATHS.BIN`; the content layer reads them from
  the user's files at setup time and they are never committed or embedded in a build.

Every claim below names the site that makes it.  Addresses are guest linear addresses of the
flat image (`re/import/slipstrm.img`, the program loaded at base 0), built by
[tools/ghidra/le-image.ps1](../../tools/ghidra/le-image.ps1).

---

## 1. `MATHS.BIN` — the trig tables

**It is required gameplay content.**  It is one entry (`MATHS    `, 40 972 bytes) of the CD
archive `SLIPCD.RES` and is in no other archive; `SLIPMAX.RES`/`SLIPSTRM.RES` differ from
`SLIPCD.RES` by exactly this entry.  A folder with only an *installed* copy is not enough.

```powershell
powershell -File tools\formats\res-read.ps1 -Res res\game\SLIPCD.RES -Extract MATHS -Out build32\maths.bin
```

### Layout

All values are little-endian `u16`.  The first three words are the table offsets; the program
reads them from the file (`FUN_000211CE`: `_LAB_00021198 = base + word[0]` (T1),
`_LAB_00021194 = base + word[2]` (T3), `_LAB_0002119C = base + word[1]` (T2)), so a release with
a different header still loads.

| table | offset | entries | identity | output scale |
|---|---:|---:|---|---|
| T1 | `0x0006` | 8 193 | `sin` over 0…90° in 8 192 steps | 16 384 = 1.0 |
| T2 | `0x4008` | 8 193 | `asin` over 0…1 in 8 192 steps | 1/65 536 turn (16 384 = 90°) |
| T3 | `0x800A` | **4 097** | `atan` over 0…1 in 4 096 steps | 1/65 536 turn (8 192 = 45°) |

T3 has **4 097** entries, not 4 096: the entry at `0xA008` is `atan(4095/4096)` = `0x1FFE`
and the entry at `0xA00A` is `atan(1)` = `0x2000`; the file ends there.  The atan lookup can
reach index 4 096 because its input is `0…0x4000` and the index is `v >> 2`.

### The generator (proved entry by entry)

```
T1[i] = floor(16384 * sin(pi/2 * i/8192))          i = 0 .. 8192
T2[i] = floor(65536 * asin(i/8192) / (2*pi))       i = 0 .. 8192
T3[i] = floor(65536 * atan(i/4096) / (2*pi))       i = 0 .. 4096
```

* `floor` — not `round`: rounding differs in 4 131 / 4 118 / 2 057 entries.
* the endpoints are exact and are written literally (`T1[8192] = 16384`,
  `T2[8192] = 16384`, `T3[4096] = 8192`); every other entry is at least
  **5.6e-5** away from an integer boundary (closest: `T3[3319]`), so a double-precision
  generator is not at the mercy of the last bit.
* proof: `dotnet run --project tools\gameplaytests` compares all 20 483 entries against the
  user's `MATHS.BIN` and rebuilds the whole file **byte for byte** (including the header and the
  `0x2000` slack), then proves the wrapper arithmetic below against the mathematical definition.

| what the loader names | address of the pointer | set from |
|---|---|---|
| T1 (sin) | `_LAB_00021198` (`0x21198`) | `MATHS.BIN + word[0]` |
| T2 (asin) | `_LAB_0002119C` (`0x2119C`) | `MATHS.BIN + word[1]` |
| T3 (atan) | `_LAB_00021194` (`0x21194`) | `MATHS.BIN + word[2]` |

`FUN_000211CE` runs once at startup; if the resource fails to load it takes the error path in
`FUN_00024820`, so the tables are always present before the first frame that uses them.

---

## 2. The integer trig wrappers

Angles are **1/65 536 of a turn**: `0x4000` = 90°, `0x8000` = 180°, `0x2000` = 45°.  Trig
outputs are 16-bit fixed point with `16 384` = 1.0.  Nothing in this path is floating point.

### Table lookups (the three leaf functions)

| function | index | domain of the argument `AX` |
|---|---|---|
| `FUN_00024226` T1 | `(AX & 0xFFFE) >> 1` | `0 … 0x4000` |
| `FUN_0002423E` T2 | `(AX & 0xFFFE) >> 1` | `0 … 0x4000` |
| `FUN_0002420C` T3 | `((AX >> 1) & 0xFFFE) >> 1` = `AX >> 2` | `0 … 0x4000` (so index `0 … 0x1000`) |

### `FUN_00023270` sin, `FUN_0002329D` cos

```
a = angle;  negative = a < 0;  if (negative) a = -a          (16-bit)
if (a >= 0x4000) a = 0x8000 - a                              (the 90° mirror)
r = T1(a);  return negative ? -r : r
```

cos is the same function on `angle + 0x4000` (`ADD AX,0x4000` first).  The compare is the
*unsigned* 16-bit compare of the original, so `0x4000 … 0xFFFF` mirrors through 90°.

### `FUN_00023231` tan

```
if (a == 0x2000) return 0x4000;                 // 45°, special-cased
sin = T1(a);
cos = T1(0x4000 - a);                           // NEG/ADD AX: 0x4000 - a
return (sin << 14) / cos;                       // 32/16 DIV, quotient in AX
```

### `FUN_000232CE` asin

```
s = |value|                                     (16-bit)
if (s <= 0x2D42) r = T2(s);                     // 11586 = sin 45°, the direct table
else r = 0x4000 - T2(sqrt(0x10000000 - s*s));   // 0x10000000 = 16384^2
return value < 0 ? -r : r
```

The threshold is `0x2D42` (`CMP AX,0x2D42; JG`): above it, `asin(a) = 90° - asin(sqrt(1-a²))`.
The ladder uses `FUN_000233BD`, so the sqrt is the integer floor.

### `FUN_00023365` asin2

```
s = |a|
if (s <= 0x2D42) r = T2(s)
else { r = 0x4000 - T2(|b|); }
if (b < 0) { r = -r; r += 0x8000; }
if (a < 0) r = -r
```

`FUN_000231F4` (a 3D transform helper) calls it after `FUN_00022826`; the `b` argument selects
the half-turn and the function keeps the original's 16-bit `ADD AX,0x4000` width.

### `FUN_0002317D` atan2

Arguments are two `i16` at `[EDI+2]` (`A`) and `[EDI+8]` (`B`); the result is an angle in
1/65 536 turn.  This one is on the gameplay path: `FUN_00051B0A`, the vehicle update, calls it
unconditionally.

```
if (B == 0)          r = 0x4000
else {
  ax = |A|; ay = |B|
  if (ax == ay)      r = 0x2000
  else if (ax < ay)  r = T3((ax << 14) / ay)
  else               r = 0x4000 - T3((ay << 14) / ax)
}
if (A >= 0) r = -r
if (B < 0)  r = 0x8000 - r
```

The ratio is the plain `(small << 14) / large`: the `<` branch builds the 32-bit dividend with
`SHR DX,1 / RCR AH,1` twice (`AH` is the high byte, so the two low bits land at bits 15/14 —
the same value as the `>` branch's `SHRD DX,AX,2`).  Both branches therefore divide exactly and
the quotient is always below `0x4000`.  The result for `B > 0` is `-atan(A/B)`; the sign
folding is the game's own convention, not a mathematical one, and is what the port reproduces.

### Square roots

| function | input | result |
|---|---|---|
| `FUN_000233BD` | `u32` | `floor(sqrt(v))` |
| `FUN_00023452` | `u64` (high dword, low dword) | `floor(sqrt(v))` |

Both have an x87 fast path (see [x87-audit.md](x87-audit.md)) and an integer fallback, selected
by the FPU-present flag `[0x21190]`.  The x87 path runs with control word `0xF7F` (round toward
zero), so it truncates; the fallback is the Watcom restoring algorithm.  For the non-negative
inputs this game uses both give the same floor.  This machine's BIOS equipment word has no
coprocessor bit, so the corpus takes the **integer** fallback, and the C# port implements the
same floor.  `FUN_00023452`'s `FSCALE` branch (arguments whose high dword has bit 31 set) is
never entered in any measured run.

---

## 3. Vehicle, track and rank parameter tables

These are content that ships inside `SLIPSTRM.EXE`.  The values are never embedded in the port;
[GameplayData](../../Slipstream%205000/Assets/Scripts/Sim/GameplayConstants.cs) reads them
from the extracted image and checks the documented layout (the reader throws a named error if a
release's tables are laid out differently).

### 3.1 Per-vehicle engine block (10 × 7 dwords)

| what | address |
|---|---|
| pointer array, 10 entries | `0x502D0` (type `1..10` at `0x502D0 + 4*(type-1)`) |
| block 0, stride `0x1C` | `0x502F8` |

The vehicle update `FUN_00051B0A` does

```
block = *(int**)(((*driverRecordPtr) - 1) * 4 + 0x502D0);        // vehicle type, 1-based
if (!(buttons & 1))  target = -block[2];                          // coast / brake
else                 target = block[0] - ((t / block[3]) * (block[0] - block[1])) >> 16;
```

so `block[0]`/`block[1]`/`block[3]` are the throttle curve (power at `t = 0`, power at
`t = block[3]`, and that divisor), `block[2]` is the coast target, and `block[4..6]` are constant
per vehicle.  The AI reads the same blocks: `FUN_00051363` does
`DAT_0005134C = *(int*)((type - 1) * 4 + 0x502D0)`.

### 3.2 Per-track engine tables (3 classes × 10 tracks × 4 dwords)

`FUN_00051B0A` adds a track-dependent term:

```
iVar9 = *(int*)( *(int*)( (&PTR_PTR_0005409C)[class] + track*4 - 4 ) + field*4 );
```

| what | address |
|---|---|
| class pointer array, 3 entries | `0x5409C` → `0x540A8`, `0x540D0`, `0x540F8` |
| per-track pointer array, 10 entries each | at those three addresses |
| class 0 blocks, stride `0x10` | `0x54120`; class 1 at `0x541C0`, class 2 at `0x54260` |

The first class's blocks are `{0x3e00, 0x3600, 0x3500, 0x2100}` for track 1, then
`{0x3600, 0x3500, 0x2100, 0x4500}` … the four fields are read by `field` from the 64-bit
`FUN_00049F04` result (low dword = class, high dword = field).

### 3.3 Per-track power offset (10 dwords, tracks 1..10)

`if ([0x54404] != 0) iVar9 -= *(int*)(0x5040C + track*4)` — with 1-based tracks the first read
is `0x50410`, i.e. the table starts **after** the last vehicle block:

| track | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| offset | 0 | 0 | 0 | `0x2000` | `0x2000` | `0x1000` | `0x1800` | 0 | 0 | 0 |

### 3.4 Rank power bonus (11 dwords, `0x50252`)

`if ([0x54404] != 0) iVar9 += rankTable[*(u16*)(driverRecord + 0x24)]` — a non-increasing
rubber-band table over rank `0 … 10`:

| rank | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| bonus | 0 | `0x3000` | `0x2C00` | `0x2800` | `0x2000` | `0x1800` | `0x1000` | `0x0800` | `0x0400` | `0x0200` | `0x0100` |

---

## 4. Controls

| what | value | site |
|---|---|---|
| axis range | `[-0x4000, +0x4000]` | `FUN_00059A05` clamps after ramping |
| axis step per frame | `[0x12D70] << 2` (`delta_scale << 2`) | `FUN_00059A05`, both directions |
| live input copy | `[0x54420]` axis 1, `[0x54422]` axis 2, `[0x54424]` buttons | `FUN_00059869` |
| button bits | 0 throttle, 1 fire, 2 select weapon, 3 pause/end | `0x511B7`, `0x511xx`, `0x51248` reader, `0x58D58` |
| countdown gate | while `[0x54408] != 0`: clear bits 0 and 1, zero both axes | `0x51169` |

Bit 0 is the **only** throttle input: the four direction keys feed the axes, never the button
(the binding is `4B/4D/48/50` for the axes and `39/38/1D` for throttle/fire/select).  The AI
sets the same bit unconditionally (`0x513A2`), which is why an autopiloted craft accelerates
through the same gate.

The port's `ControlBinding` stores the same eight-word records for both players (scheme, two axis
pairs and three button codes); the tables at `0x201BF` name the codes and `ConfigurationScreen`'s
Controls dialogs rebind them.  On startup `FUN_0004989C` converts an unavailable device's record
to the keyboard, and the port's `InputRouter` samples keyboard codes, up to two joystick/gamepad
ports, and the mouse scheme with Reverse Accelerator XORing bit 0.  In the machine the joystick
schemes read the gameport at `0x201` (`FUN_0002089A` counts the reads an axis stays set for,
`FUN_000207BD` normalises it with the block at `0x1FBE8`); `runtime32.c` models that port from the
host's sticks (`docs/formats/configuration.md`, "Machine-path controls and the gameport").

---

## 5. Start countdown

| what | value | site |
|---|---|---|
| start value | 5 | `[0x54408] = 5` at the race load |
| step | 1 000 ms per count | `[0x5440A] += 1000` after it underflows |
| state machine | `[0x54408] != 0` → `[0x5440A] -= delta`; on underflow `+1000` and `[0x54408] -= 1` | `FUN_00057A79` |

The counter reaching 0 is the first frame the craft can be driven (measured: power stays 0
until the frame after `[0x54408]` = 0, then steps with that frame's delta).

---

## 6. Contacts and damage

`FUN_00052035` is the contact handler.  It sets a **3 000 ms** cooldown on the entity
(`+0x24`), plays the contact sound (`FUN_000440CA`), then adds the contact's arguments into the
driver record:

| field | step | clamp |
|---|---|---|
| `+0x2A` engine damage | `+0x20000` (2.0 in 16.16) | `0 … 0x640000` (100.0) |
| `+0x2E` control damage | `+0x10000` (1.0) | `0 … 0x640000` (100.0) |

The caller `0x50B6D` loads exactly those two arguments before the call; a value at the clamp
destroys the craft (`FUN_0004F414` with `0x640000`).  The HUD reads the same fields (measured:
fifteen contacts put it at 30.0 / 15.0).

---

## 7. AI controller (`FUN_00051363`)

| what | value | site |
|---|---|---|
| fire decision | random `< 0x2001` → set bit 1 | `FUN_0002428D` result compared, then `OR 4` on the control word |
| range threshold | `0x17D40` | compared with `[0x51350]` |
| near threshold | `0x7723F` | compared with the distance at `[0x51354]` |
| control when far / near | `0xA00` / `0x6000` | written into the control word |
| base control | `1` (throttle), `OR 2` (a trigger bit) | `0x513A2`, `0x5157E` |

The AI's per-vehicle parameter is the same block index as the player's (`0x502D0`, section 3.1).

---

## 8. Weapons

The selected weapon is driver record `+0x14`: `FUN_00051248` advances it through slots **1 … 3**
only when the corresponding inventory field is non-negative (`record+0x32`, `+0x36`, `+0x42`),
wrapping back to 0.  Firing (button bit 1) creates the projectile entities whose handler is
`0x5C481`; two projectiles per shot (measured).  Weapon ids are the slot numbers; the loadout
comes from the garage and is content, not a constant.

---

## 9. Spawn

`FUN_00042A9A` creates an entity: type 4 is remapped to type 2 unless the mode is Championship
(`[0x543EF] & 0xFF == 0x13`), and the per-frame handler is the word at
`0x42A5B + 2*(playerIndex != 0 ? 2 : 0)` — i.e. `0x5047C` for the player and `0x42BD5` for an
opponent.  The spawn *slot* is the track's `last` slot: the driver record `+0x28` starts at the
slot the track header names (measured `0x069C` on course 1, `0x1EB2` on the second track).

---

## 9a. The mode word `[0x543F0]`

Written by the front end from the selected menu item's own record: `0x59C76` does
`[0x543F0] = word[item+6]` and `[0x54440]` (the player count) `= word[item+8]`, so the mode lives in
the menu's data rather than in a code constant.  Measured in the reference runs: **Practice →
`0x11`**, **Single Race → `0x12`**, **Championship → `0x13`**.  The other stores are `0x12` at
`0x5584C` / `0x4CD8E`, `0x13` at `0x5598B`, and the race-type table at `0x4CF03`
(`0x13, 0x12, 0x12`); the image itself holds `0`.

Practice differs from Single Race in what it does *not* run: **no start countdown** (`0x57A79` is
never entered, measured `0` entries against 17 in a championship run) and no garage sub-screens.  It
is the free ride, and it reaches the same race loop `0x586F2` with the same track data.

---

## 10. Choose Track: the list, the confirm gate and the row-to-track map

The Single Race / Championship track picker draws ten rows and hit-tests them through
`FUN_0005B84E(rects, x, y)`: the table is a `u16` **count** at `0x5B360` followed by that many
8-byte records `x1, y1, x2, y2` (`u16` each, inclusive), filled at run time by the screen.  All ten
records share `x 182…313`; row `i` (1-based) is `y 25+17*(i-1) … 39+17*(i-1)`.  The routine returns
the 1-based row under the pointer, `0` for none, and the caller keeps it in `[0x5B35E]`.

The confirm (`0x5B1AD`) is gated on a word that has nothing to do with the row geometry:

```
0x5B199  mov  ax, [0x5B35E]          ; the hovered row
0x5B19F  or   ax, ax
0x5B1A2  jz   not-confirmed
0x5B1A4  cmp  dword ptr [0x53FC8], 0 ; non-zero skips the gate (REFINERY cheat, toggled at 0x4D207)
0x5B1AB  jnz  0x5B1BB
0x5B1AD  call FUN_0005B339           ; [0x543F4] ? 10 : FUN_00049A23()
0x5B1B3  mov  ebx, eax
0x5B1B5  pop  eax                    ; ax = hovered row again
0x5B1B6  cmp  ax, bx
0x5B1B9  jg   not-confirmed          ; signed: refuse only when hovered > allowed count
0x5B1BB  mov  [0x5B358], ax          ; the chosen row
```

`FUN_00049A23` reads `[0x493E6]` into `EAX` and, when `dword[0x54008]` is non-zero, returns
`[0x54008]` instead; `FUN_00049A39` writes `AX` back to `[0x493E6]`.  `FUN_0005B339` returns 10
when `[0x543F4]` (the link word) is non-zero, so split screen bypasses the gate; otherwise it
returns `FUN_00049A23()`.  The comparison at `0x5B1B6` is `CMP AX,BX; JG`, not equality: every
row with hovered row <= the count is accepted.  `[0x54008]` is the boot path's (`0x104FC`)
`AllowedTrack` config word (validated `1..10` at `0x1051E`/`0x10527`) and overrides `[0x493E6]`
whenever it is non-zero.  The setup at `0x5AF4C`..`0x5AFD0` stamps `CHTRACKB.SPR` (132x15,
transparent index 0, checkerboard index `0x78`) over both the normal and highlight bitmap of each
row above the count, which is what dims the locked rows.  The exit value is the chosen row mapped
through the byte table at `0x54E0F` (`byte[0x54E0F + row]`, rows 1…10; row 0 yields 0):

| row | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
|---|---|---|---|---|---|---|---|---|---|---|
| track id | 6 | 1 | 7 | 8 | 4 | 9 | 5 | 2 | 3 | 10 |

The map is a permutation of `1…10`, so one row per track reaches all ten.  The port implements
the gate (`TrackSelect.IsRowAllowed`/`IsRowLocked` and `TrackSelectScreen.AllowedRow`):
`MenuController.OpenTrack` sets `AllowedRow` to `FastLapBook.allowedTrack` (`[0x493E6]`) in a
single-player game and to 10 in split screen; rows above it are drawn with `CHTRACKB.SPR` stamped
in and refuse confirmation.  `AllowedRow = 0` is the port's no-gate probe convention.  The REFINERY
cheat (`[0x53FC8]`, toggled at `0x4D207` by typing the word at any menu list) is implemented too:
`TrackSelectScreen.IsRowAllowed` bypasses the gate while it is on, though the locked rows keep
their `CHTRACKB` overlay.  For the
reference runs the harness opens the gate with `SLIP_POKE=<poll>:0x54008:4:<row>`; the native
machine state still carries `[0x493E6]`/`[0x54008]` directly.

---

## 11. `CONFIG.INI` — the parameter-file keys

`CONFIG.INI` is the installer-written parameter file (`SourcePath` is read from it and the game
refuses to start without it: *"ERROR: The file CONFIG.INI is missing. Please run INSTALL."*).  The
parser's own key and message strings sit together at `0x70000…0x70600`, which is where this list
comes from — each key is scanned with a `%*s %*i …` format and range-checked:

| key | check (from the message next to it) |
|---|---|
| `SoundCard`, `SoundPort`, `SoundIRQ`, `SoundDMA` | install values (measured: `0xE015`, `0x220`, `7`, `1`) |
| `MusicCard`, `MusicPort` | install values (measured: `0xA002`, `0x388`) |
| `SourcePath` | where `SLIPCD.RES` is looked for |
| `DriversInRace` | `2<=DriversInRace<=10` |
| `AllowedTrack` | `2<=AllowedTrack<=10` |
| `Track` | `0<=Track<=10` |
| `ChampStart` | `0<=ChampStart<=10` |
| `MainMenu` | `0<=MainMenu<=6` |
| `Driver`, `CarNumber` | `0<=Driver<=10`, *"Invalid car number"* |
| `CollideCubes`, `NoTitles`, `CarTestWeap`, `SoundFiles`, `IgnoreMouse`, `Aimove`, `Framerate`, `RollingDemoSpeed` | debug/test switches, no range message |
| `Yaw`, `Pitch` | *"Yaw scale out of range"*, *"Pitch scale out of range"* |

The shipped `CONFIG.INI` (230 bytes) carries only `Language`, `SourcePath`, `DestinationPath`,
`Installation`, `CDTransferRate`, `SoundCard/SoundPort/SoundIRQ/SoundDMA` and `MusicCard/MusicPort`;
**none** of the gameplay or debug keys are present, so in every reference run they keep their code
defaults.  `Track`, `ChampStart`, `MainMenu` and `DriversInRace` are the interesting ones for the
port: they are the game's own "start here" switches.

---

## 12. The constants block

Read back by `tools/gameplaytests` (`constants/doc-readback`): every public `const` of
[GameplayConstants.cs](../../Slipstream%205000/Assets/Scripts/Sim/GameplayConstants.cs) and
[GameplayTables.cs](../../Slipstream%205000/Assets/Scripts/Sim/GameplayTables.cs) must appear
here with the same value, and no row may name a constant the code does not define.

<!-- constants:begin -->
| constant | value |
|---|---|
| HeaderBytes | 6 |
| SinEntries | 8193 |
| AsinEntries | 8193 |
| AtanEntries | 4097 |
| FileBytes | 40972 |
| SinOffset | 0x0006 |
| AsinOffset | 0x4008 |
| AtanOffset | 0x800A |
| QuarterTurn | 0x4000 |
| HalfTurn | 0x8000 |
| EighthTurn | 0x2000 |
| SinOne | 16384 |
| AsinDirectLimit | 0x2D42 |
| AsinUnitSquared | 0x10000000 |
| RaceModePractice | 0x11 |
| RaceModeSingleRace | 0x12 |
| RaceModeChampionship | 0x13 |
| AxisFullScale | 0x4000 |
| AxisRampShift | 2 |
| ButtonThrottle | 1 |
| ButtonFire | 2 |
| ButtonSelectWeapon | 4 |
| ButtonPause | 8 |
| CountdownStart | 5 |
| CountdownStepMs | 1000 |
| DamageEnginePerContact | 0x20000 |
| DamageControlPerContact | 0x10000 |
| DamageClamp | 0x640000 |
| ContactCooldownMs | 3000 |
| AiFireThreshold | 0x2001 |
| AiRangeThreshold | 0x17D40 |
| AiNearThreshold | 0x7723F |
| AiControlSlow | 0xA00 |
| AiControlFast | 0x6000 |
| WeaponStateMax | 3 |
| VehicleTableBase | 0x502D0 |
| VehicleBlockBase | 0x502F8 |
| VehicleBlockStride | 0x1C |
| VehicleCount | 10 |
| VehicleFields | 7 |
| TrackClassTableBase | 0x5409C |
| TrackClassBlockBase | 0x54120 |
| TrackClassStride | 0xA0 |
| TrackBlockStride | 0x10 |
| TrackClassCount | 3 |
| TrackCount | 10 |
| TrackFields | 4 |
| TrackPowerOffsetBase | 0x5040C |
| RankPowerBonusBase | 0x50252 |
| RankPowerBonusCount | 11 |
| TrackMenuRectBase | 0x5B360 |
| TrackMenuRows | 10 |
| TrackMenuRectX1 | 182 |
| TrackMenuRectX2 | 313 |
| TrackMenuRectY0 | 25 |
| TrackMenuRectPitch | 17 |
| TrackMenuRectHeight | 14 |
| AllowedTrackAddress | 0x54008 |
| AllowedTrackDefault | 1 |
| TrackMenuMapBase | 0x54E0F |
<!-- constants:end -->

---

## What is *not* frozen here

* the vehicle/track parameter **values** and the trig **bytes** — content, hydrated from the
  user's files (the layout above is what the reader checks);
* the per-track presentation data (palette, camera, artwork) — Tier B;
* the garage economy (prices, inventory) — content, read from the driver profile, not a
  constant of the simulation.
