# The simulation-state contract, version 1

The reimplementation is correct when its **simulation state** matches the translation's, step for
step.  This document is that contract: what a state is, how it is written, how two streams are
compared, and what the C# side has to produce.

* writer: the harness, `SLIP_SIM_SNAPSHOT=<path>[:<every N polls>]` (default cadence one frame,
  `0x10000` polls)
* reader / differ: `tools/simdiff/simdiff.c` → `build32\simdiff.exe`
* C# end: [SimulationState.cs](../../Slipstream%205000/Assets/Slipstream/Sim/SimulationState.cs)
  (the struct, the field table and the writer - Unity-free, so `tools/simstub` links that exact
  file to prove the format from outside Unity)
* worked example: [tools/simstub](../../tools/simstub) reproduces the front-end record; its bytes
  are identical to the harness's (`simdiff: identical - 1 step(s)`)

## What a step is

A **step** is one capture of the state.  The harness captures on its poll clock (the same clock the
state hashes use, so a capture cadence is exactly reproducible); the record carries the step
index and the poll it was taken at.  Equality is defined **per index**: the k-th record of one
stream is compared with the k-th record of the other.  `polls` and `pc` are written for context
and are **never** compared - a reimplementation has no poll counter and no guest pc.

## Wire format

```
header                                    24 bytes
  +0x00  8   "SLIPSIM\0"
  +0x08  u32 version                 (1)
  +0x0C  u32 record size             (0x10E4 = 4 324)
  +0x10  u32 field count             (16)
  +0x14  u32 reserved (0)
  then, per field:
  u16 kind     1 u8, 2 u16, 3 u32, 4 i16, 5 i32, 6 u64, 7 bytes
  u16 count    elements (1 for a scalar)
  u32 offset   byte offset inside the record
  u16 name_len
  u16 flags    bit 0 = context (written, not compared)
  name bytes, padded with zeros to a 4-byte boundary

record, record size bytes each, back to back
  +0x000 u32 step               the capture index
  +0x004 u32 0
  +0x008 u64 polls              context
  +0x010 u32 pc                 context
  +0x014 u32 0
  +0x018 u64 game_clock         the guest's 64-bit time accumulator at 0x12E3A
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
  +0x040 780 driver records     10 × 0x4E, raw, from 0x54446 (["driver record"](./records.md))
  +0x34c 3480 entity records    20 × 0xAE, raw, from [0x26628] (the list head then 19 records)
```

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
   pass, so the C# fixed-step accumulator (PLAN D1) is what produces record *k*;
3. the raw record arrays are filled from the same structures the gameplay uses - if the C# side
   keeps the driver/entity records in its own layout, it must serialise them to the game's
   `0x4E`/`0xAE` layout here, because that layout *is* the contract.

## Proofs (measured 2026-12)

| what | command | result |
|---|---|---|
| the harness writes a stream | `SLIP_SIM_SNAPSHOT=build32\race.simrec:1000000`, the track-6 Practice script, `--polls 0x2700000` | 40 records, phase `0x11`, track 6, drivers 1, entity `+0xAE` handler `0x5047C` at `(68.135, 16.683, 62.277)`, entity `+0x15C` handler `0x42BD5` |
| the C# writer is byte-compatible | `dotnet run --project tools\simstub -- build32\menu_idle_stub.simrec` then `simdiff build32\menu_idle1.simrec build32\menu_idle_stub.simrec` | `simdiff: identical - 1 step(s), 16 field(s) in the table` |
| a broken field is named | `... --break track` | `step 0: track 0x0000 -> 0x0001`, exit 1 |
| a broken array byte is named | `... --break driver_records` | `step 0: driver_records first differs at +0x02e (A (all zero) | B +02e:01)` |

The worked example's record is the front end at 6 000 000 polls with one `Enter` pressed:
`phase 0`, `track 0`, `laps 6`, `drivers 0`, `opponents 10`, `game_clock 360569450222887248`, both
raw arrays zero - the values the harness produced, which is why the stub is a *stub*: it does not
simulate, it reproduces a known step to prove the two writers agree.

## What is not in the contract yet

* the **presentation** state (framebuffer, palette, sprites, sound) - Tier B, compared only as a
  hash when a screen is in question;
* the **input** state (key bitmap, mouse position) - input is an input, not state: the same key
  script produces the same steps;
* the x87 register file and the x87 stack - the simulation is integer, and the emitter's parity
  runs already compare them through `--mem-hash`.
