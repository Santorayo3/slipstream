# The time base

The simulation is stepped in the original's frames, and a frame's length is *data*, not taste: the
game measures it, and every gameplay rule multiplies by it.  This page is the measured contract,
and [SimulationClock.cs](../../Slipstream%205000/Assets/Slipstream/Sim/SimulationClock.cs) is the
implementation.  Everything here was read out of a reference run and then re-checked against it
(`tools/simrun --check`, `tools/simtests`).

## The accumulator

The 70 Hz retrace ISR (`FUN_00012E3A`) advances a 64-bit accumulator in two words:

```
lo = [0x12E58] + 1227096064                       ; 0x49240000, [0x12D64]
carry = lo overflowed 32 bits
[0x12E58] = lo
[0x12E54] = [0x12E54] + 14 + carry                ; the millisecond reading, [0x12D60] = 14
```

So one retrace is **14 or 15 ms** depending on where the sub-millisecond fraction sits, and the
fraction wraps every 3.5 retraces - which is exactly the `14, 14, 14, 15` rhythm the game shows.
After two retraces the accumulator is **`0x1C92480000`** (28 ms and `0x92480000` of a
millisecond); that value is in the reference run's first real frame and is the test's anchor.

Replaying the tick model over a 10-second front-end tape reproduces **all 704 recorded
accumulator values**, high and low dword, with no exceptions.

## The frame rule

Every frame (`FUN_00012E7C` .. `FUN_00012F2C`) does:

```
delta  = [0x12E54] - last                         ; 32-bit subtract
last   = [0x12E54]
if (delta > 1000) delta = 1000                    ; a jump or a re-entry
if (delta < [0x12D60]) delta = [0x12D60]          ; one retrace is the floor (14)
[0x12D6C] = delta
[0x12D70] = ((delta >> 2) << 16) / 1000           ; the 16.16 scale the physics uses
[0x12D68] = 1000 / delta                          ; truncated
```

Note the `>> 2` before the shift: the scale is built from the delta **floored to a multiple of
four**, so 28 and 29 ms produce the same scale.

## What the reference runs actually produce

A 10-second tape of the front end (704 steps at the harness's 0x10000-poll cadence, 691 of them
with a running clock):

| delta (ms) | 14 | 15 | 28 | 29 | 42 | 43 | 57 | 58 |
|---|---|---|---|---|---|---|---|---|
| steps | 343 | 131 | 70 | 87 | 8 | 44 | 7 | 1 |

All 691 steps satisfy both derived rules, and no delta falls outside `14..1000`.  The values are
sums of 14/15 ms retraces, so a frame is 1, 2, 3 or 4 retraces - the game's loop is paced by the
retrace, and a single frame is not a constant number of retraces.

## What the port must do

* **One simulation step per original frame**, with the step's delta taken from this model - never
  from `Time.deltaTime` and never from a float.  The render layer may run 0, 1 or N steps per
  displayed frame ([SimulationRunner](../../Slipstream%205000/Assets/Slipstream/Game/SimulationRunner.cs)).
* The step is configurable (`--retraces` in `simrun`, `RetracesPerStep` on the runner) because a
  comparison run has to match the tape it is compared with; the default is one retrace, the most
  common frame.
* `game_clock` in the state contract is this accumulator, so a port that follows the model above
  matches it **exactly**, both dwords - there is no need to mark the field context.

## Reproducing the check

```
SLIP_TAPE=build32\fe.tape SLIP_SIM_SNAPSHOT=build32\fe.simrec  build32\slipstrm32.exe <image> --polls 0x2c00000
dotnet run --project tools\simrun -- --check build32\fe.tape
dotnet test tools\simtests            # with SLIP_REFTAPE=build32\fe.tape for the tape assertion
```
