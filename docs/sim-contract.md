# The simulation-state contract, version 2

The reimplementation is correct when its **simulation state** matches the translation's, step for
step.  This document is that contract: what a state is, how it is written, how two streams are
compared, and what the C# side has to produce.

Version 2 fixes a real v1 defect and adds the time base and the random source.  v1's
`game_clock` read eight bytes of the ISR's own code at `0x12E3A`; the clock is the 64-bit
accumulator the ISR advances at `0x12E54` (hi) and `0x12E58` (lo).  v2 stores that accumulator
and adds the frame delta (`0x12D6C`), the delta scale (`0x12D70`), `1000 / delta` (`0x12D68`) and
the three-word PRNG state (`0x24254`, `0x24256`, `0x24258`).

* writer: the harness, `SLIP_SIM_SNAPSHOT=<path>[:<every N polls>]` (default cadence one frame,
  `0x10000` polls)
* reader / differ: `tools/simdiff/simdiff.c` â†’ `build32\simdiff.exe`
* C# end: [SimulationState.cs](../../Slipstream%205000/Assets/Scripts/Sim/SimulationState.cs)
  (the struct, the field table and the writer - Unity-free, so `tools/simstub` links that exact
  file to prove the format from outside Unity)
* worked example: [tools/simstub](../../tools/simstub) reproduces the front-end record; its bytes
  are identical to the harness's (`simdiff: identical - 1 step(s), 22 field(s) in the table`)

## What a step is

A **step** is one capture of the state.  The harness captures on its poll clock (the same clock the
state hashes use, so a capture cadence is exactly reproducible); the record carries the step
index and the poll it was taken at.  Equality is defined **per index**: the k-th record of one
stream is compared with the k-th record of the other.  `polls`, `pc` and `step` are written for
context and are **never** compared - a reimplementation has no poll counter, no guest pc, and a
stream that starts mid-run (a fixture replay) numbers its first record 0.  A comparison of two
streams that start at different points first aligns them by `polls`
(`simdiff A B -from <poll>`, the fixture's poll).

## Wire format

```
header                                    24 bytes
  +0x00  8   "SLIPSIM\0"
  +0x08  u32 version                 (2)
  +0x0C  u32 record size             (0x2EE0 = 12 000)
  +0x10  u32 field count             (22)
  +0x14  u32 reserved (0)
  then, per field:
  u16 kind     1 u8, 2 u16, 3 u32, 4 i16, 5 i32, 6 u64, 7 bytes
  u16 count    elements (1 for a scalar)
  u32 offset   byte offset inside the record
  u16 name_len
  u16 flags    bit 0 = context (written, not compared)
  name bytes, padded with zeros to a 4-byte boundary

record, record size bytes each, back to back
  +0x000 u32 step               the capture index (context: a stream from a fixture starts at 0)
  +0x004 u32 0
  +0x008 u64 polls              context
  +0x010 u32 pc                 context
  +0x014 u32 0
  +0x018 u64 game_clock         the 64-bit accumulator at 0x12E54:0x12E58 (hi:lo)
  +0x020 u32 phase              [0x543F0]  0 front end, 0x11 Practice, 0x12 Single Race, 0x13 Championship
  +0x024 u16 track              [0x543FC]
  +0x026 u16 laps               [0x5440E]
  +0x028 u16 countdown          [0x54408]
  +0x02a u16 drivers            word at 0x54444: how many driver records exist
  +0x02c u16 opponents          [0x54440]
  +0x02e u16 ai_player          [0x50254]
  +0x030 i32 axis_yaw           [0x54420]
  +0x034 i32 axis_pitch         [0x54422]
  +0x038 i32 axis_roll          [0x54424]
  +0x03c u32 0
  +0x34c 11136 entity records  64 x 0xAE, raw, from [0x26628] (the list head, then 63) - the
                                whole pool: the ten cars, the track's pickups, the shots and the
                                exhaust puffs (docs/formats/records.md)
  +0x2ecc u32 frame_delta       [0x12D6C]  this frame's delta in ms
  +0x2ed0 u32 delta_scale       [0x12D70]  ((delta >> 2) << 16) / 1000
  +0x2ed4 u32 inverse_delta     [0x12D68]  1000 / delta
  +0x2ed8 u16 rng_a             [0x24254]
  +0x2eda u16 rng_b             [0x24256]
  +0x2edc u16 rng_c             [0x24258]
  +0x2ede .. pad to 0x2EE0

The two raw arrays are the records **byte for byte** rather than a re-encoded subset: they are the
game's own layout, so the C# side has exactly one place to get them right, and a new field
discovered later is already in the stream.

## Comparing

```powershell
build32\simdiff.exe reference.simrec candidate.simrec [-q] [-max N]
```

* the headers must match (same version, same field table) - otherwise it is a *contract* error,
  exit 2, not a state difference;
* then every record pair is compared field by field, skipping `SIM_F_CONTEXT` fields;
* a difference prints by name and value, and the tool exits 1:

```
step 12: track 0x0006 -> 0x0007
step 40: driver_records first differs at +0x02e (A (all zero) | B +02e:01)
```

## The C# side

`SimulationState` is the struct the C# simulation must produce once per step, with the same field
table (so a version bump is a compile-time change on both sides), and `SnapshotWriter` writes it.
Rules:

1. one `SimulationState` per simulation step, in the same order as the reference stream;
2. the simulation's step must be the original's step - the frame loop advances the world once per
   pass, with the same `delta` the original measured.  The C# `Step(input, deltaMs)` takes the
   delta as an argument (the runner or a parity tape supplies it); it must not derive it from
   `Time.deltaTime`;
3. the raw record arrays are filled from the same structures the gameplay uses - if the C# side
   keeps the driver/entity records in its own layout, it must serialise them to the game's
   `0x4E`/`0xAE` layout here, because that layout *is* the contract;
4. the clock and the PRNG are part of the state, not helpers around it: the C# side carries the
   same 64-bit accumulator and the same three-word generator, and advances them in the same
   order as the original.

## Proofs (measured 2026-12)

| what | command | result |
|---|---|---|
| the harness writes a stream | `SLIP_SIM_SNAPSHOT=build32\race.simrec:1000000`, the track-6 Practice script, `--polls 0x2700000` | 40 records, phase `0x11`, track 6, drivers 1, entity `+0xAE` handler `0x5047C` at `(68.135, 16.683, 62.277)`, entity `+0x15C` handler `0x42BD5` |
| the C# writer is byte-compatible | `SLIP_SIM_SNAPSHOT=build32\menu_idle_v2.simrec:6000000 SLIP_PRESS=400000:1c:100000` + `--polls 0x5b8d80`, then `dotnet run --project tools\simstub -- build32\menu_idle_stub_v2.simrec`, then `simdiff build32\menu_idle_v2.simrec build32\menu_idle_stub_v2.simrec` | `simdiff: identical - 1 step(s), 22 field(s) in the table` |
| a broken field is named | `... --break frame_delta` | `step 0: frame_delta 0x0000002b -> 0x0000002c`, exit 1 |
| a broken clock is named | `... --break game_clock` | `step 0: game_clock 23622305710080 -> 23622305710081`, exit 1 |
| a broken array byte is named | `... --break driver_records` | `step 0: driver_records first differs at +0x02e (A (all zero) | B +02e:01)` |

The worked example's record is the front end at 6 000 000 polls with one `Enter` pressed:
`phase 0`, `track 0`, `laps 6`, `drivers 0`, `opponents 10`,
`game_clock 23622305710080` (`0x157B:0xFF240000`), `frame_delta 43`, `delta_scale 655`,
`inverse_delta 23`, PRNG `0x5A4A/0x0248/0xB753`, both raw arrays zero - the values the harness
produced, which is why the stub is a *stub*: it does not simulate, it reproduces a known step to
prove the two writers agree.

The v1 record's `game_clock` (`360569450222887248`, `0x050100012D64A150`) was the eight bytes of
the ISR at `0x12E3A`; v2 replaces it with the accumulator.  A v1 stream and a v2 stream are not
comparable, which is why the version is checked before any record is read.

## The input/time tape (version 1)

The snapshot says what the machine held; the **tape** says what it was fed.  It is written by the
same harness with `SLIP_TAPE=<path>[:<every N polls>]`, at the same cadence as the snapshot when
both are enabled, so record *k* of the tape belongs to record *k* of the snapshot.

```
header 32 bytes
  +0x00  8  "SLIPTAPE"
  +0x08  u32 version (1)
  +0x0C  u32 record size (356)
  +0x10  u32 key bytes (264)
  +0x14  u32 max events (8)
  +0x18  u32 reserved
  +0x1C  u32 reserved

record 356 bytes
  +0x00  u32 step
  +0x04  u32 polls                  context
  +0x08  u32 delta                  [0x12D6C]
  +0x0C  u32 delta_scale            [0x12D70]
  +0x10  u32 inverse_delta          [0x12D68]
  +0x14  u16 mouse_buttons
  +0x16  i16 mouse_x
  +0x18  i16 mouse_y
  +0x1A  u16 event_count
  +0x1C  events[8], 8 bytes each:
           u8 kind   1 key make, 2 key break, 3 mouse event
           u8 code   scan code for keys, 0 for mouse
           i16 x     mouse dx for a mouse event
           i16 y     mouse dy for a mouse event
           u16 buttons  the event mask for a mouse event
  +0x5C  key_table[264]             the input module's key table at the capture
```

The **event list** is the input the machine was given in this step; that is what the C# side
replays.  The key table and the mouse state are the sampled result, kept for diagnosis: the game
consumes a key and clears its bit immediately (the front-end menu does that with `Enter`), so the
table can already be zero at the capture even though the event is in the list.

Proof (2026-12-07): a 6 000 000-poll front-end run with `SLIP_TAPE=build32\menu_v2.tape:100000`
wrote 60 records; the `Enter` make/break (scan `0x1C`) appears at steps 41/52 with the expected
delta, and a second run with a mouse move, down and up wrote `kind 3` events at steps 41/42/43 with
`mouse_buttons` going 0 -> 1 -> 0 and the position moving from `(160,100)` to `(170,110)`.

## What is not in the contract yet

* the **presentation** state (framebuffer, palette, sprites, sound) - Tier B, compared only as a
  hash when a screen is in question;
* the **input** state (key bitmap, mouse position) - input is an input, not state: it is carried
  by the tape above, not by the snapshot; the same tape produces the same steps;
* the x87 register file and the x87 stack - the simulation is integer, and the emitter's parity
  runs already compare them through `--mem-hash`.

