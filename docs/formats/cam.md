# `.CAM`: the track's camera stations

Every .CAM is the same size: **720 bytes** (`0x2D0`), 60 records of 12 bytes, three `i32` in 16.16.
It is not a path and not an animation - it is the set of **camera stations** the race view picks from.

The reader is `CameraFile` in
[CameraFile.cs](../../Slipstream%205000/Assets/Scripts/Content/CameraFile.cs).

## Byte map

```
+0x000   60 records of 12 bytes:
         +0x00 i32 x, +0x04 i32 y, +0x08 i32 z      16.16, the same units as a slot origin
         a record whose x is -1 is an empty slot: the game skips it
```

No header, no count, no name table: the length is the format.

## What the game does with it

`FUN_00043b4a` (the race view setup, called from `FUN_000586f2` / `FUN_00057a79`) opens the track's own
entry through the name table at `0x430F8` (`CHICAGO.CAM` .. `NEWYORK.CAM`) and copies it to `0x42E1C`
with a fixed `MOVSB.REP` of **exactly `0x2D0` bytes** - that one instruction is the whole layout claim:

```
00043b6b  MOV ESI,[EAX*4 + 0x430f8]     ; the track's .CAM name
00043b72  CALL 0x00024b4e               ; load
00043b85  MOV EDI,0x42e1c
00043b8a  MOV ECX,0x2d0
00043b8f  MOVSB.REP ES:EDI,ESI          ; copy 720 bytes
```

The same `EAX` (the game's track id - 1) also indexes three tables beside the names: `0x42C18`, the
sky/background draw callback `FUN_00043B4A` stores in `[0x42C40]`, `0x42C44`, the track's sky
initialiser, and `0x42C6C`, its teardown - see [race-screen.md](../race-screen.md) section 11.

`FUN_00044ccc` then uses it (called from `FUN_00044654`, the finished-position camera):

```
EDI = 0x42E1C ; ECX = 0x3C (60) ; EBP = 0x7FFFFFFF ; EBX = 0
loop:  if (dword[EDI] == -1) skip                      ; an empty slot
       (EAX,EBX,ECX) = the subject's position
       EAX -= [EDI] ; EBX -= [EDI+4] ; ECX -= [EDI+8]  ; the vector to this station
       CALL 0x21f67                                    ; squared length
       if (that < EBP) { EBP = it; EBX = EDI }          ; keep the nearest station
       EDI += 12
```

It then places the camera at the winning station and aims it at the subject
(`CALL 0x270ed`, then `FUN_00022314` / `FUN_00022734` and the matrix builder `FUN_0002260a`).  So a
track's cameras are a **spatial lookup**: whichever station is closest to the car gets used, which is
why a station can be repeated and why some slots are empty (`-1`).

## Proof

1. **The running game holds the entry verbatim.**  In an attract race on NORWAY, `0x42E1C` (0x2D0
   bytes, `--dump-mem 42e1c:2d0`) equals `NORWAY.CAM` **byte for byte, 0 differing bytes of 720**.
2. **The length is the game's own constant.**  The copy is `MOV ECX,0x2D0` and the walk is
   `MOV ECX,0x3C` records of 12 bytes - 60 × 12 = 720 on the nose.
3. **The `-1` marker is the game's own test.**  `CMP dword ptr [EDI],-0x1` skips a record, and the
   shipped entries use it: 8 (CAN) up to 43 (NEWYORK) empty slots.
4. **The stations are spread over the track.**  x spans 4.1..152.5 and z 1.6..158.3 across the ten;
   y is not an invariant (NEWYORK 0.10..0.83, LONDON 18.88..24.78), which is measured and pinned in
   [CameraTests.cs](../../tools/contenttests/CameraTests.cs) as "how high is not asserted".

Measured per track (placed stations, x/y/z range in world units):

| track | placed | x | y | z |
|---|---|---|---|---|
| CHICAGO | 41 | 26.9 .. 71.7 | 13.39 .. 15.27 | 6.3 .. 87.2 |
| CAN | 52 | 8.9 .. 94.3 | 13.26 .. 18.13 | 3.6 .. 94.0 |
| NEWYORK | 17 | 68.7 .. 107.2 | 0.10 .. 0.83 | 98.2 .. 158.3 |
| AMAZON | 27 | 24.6 .. 77.0 | 0.02 .. 0.98 | 37.6 .. 123.4 |
| EGYPT | 43 | 4.1 .. 94.1 | 11.08 .. 18.37 | 1.6 .. 78.2 |
| LONDON | 30 | 18.5 .. 77.4 | 18.88 .. 24.78 | 25.4 .. 150.2 |
| NORWAY | 29 | 17.2 .. 89.7 | 0.15 .. 4.89 | 67.2 .. 143.3 |
| HAWAII | 30 | 17.5 .. 66.1 | 14.35 .. 23.30 | 21.0 .. 117.1 |
| TOKYO | 26 | 72.9 .. 152.5 | 0.09 .. 9.38 | 64.9 .. 125.5 |
| CAVE | 33 | 18.8 .. 83.7 | 0.21 .. 16.79 | 5.2 .. 102.1 |

## What is not decoded

Nothing in the record itself.  What is *not* established is the tie-breaking rule of the game's own
loop at a distance that repeats a station, and whether the camera's angle has a per-station offset -
the selection (`Nearest`, ties to the lower index) reproduces the mode-2 loop (`FUN_00044CCC`) as it is
written, not as it was observed frame by frame.  The TV camera (mode 6, `FUN_00045196`) does not use
this port code: its selection - cell test, line-of-sight test, previous-station fallback and the
`0x430EC`/`0x430F0`/`0x45340` hysteresis - runs in the machine, and the port reads its result from
`[0x430F4]` (an address into the `0x42E1C` copy).

## Baked?

No, and nothing needs to be: 720 bytes per track, ten tracks, read at load time by a reader that is
part of the player.  A Unity scene that wants the race camera reads `CameraFile.Nearest` (mode 2) or
the machine's `[0x430F4]` station (mode 6) from the user's own copy like any other track file; there
is no texture, mesh or font to bake.

## Reproducing it

```powershell
cd tools\contenttests ; dotnet test --filter "FullyQualifiedName~CameraTests"

# the game's own copy (an attract race on NORWAY)
cd build32
$env:SLIP_RES='..\res\game'
$env:SLIP_PRESS='400000:1c:100000,600000:39:100000,800000:1c:100000'
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000 --dump-mem 42e1c:2d0:..\NorwayCAM.bin
# compare NorwayCAM.bin with NORWAY.CAM: 0 differing bytes
```
