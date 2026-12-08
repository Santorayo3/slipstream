# `.GDV` - the cutscene container and its frame codec

Two files ship: `INTRO.GDV` (4 632 040 bytes) and `LOGO_S.GDV` (741 736 bytes).  They are played
by a **second executable**, `PLAYGDV.EXE` (`SLIP.BAT`: `logo.exe`, `playgdv intro.gdv`,
`slipstrm 5000`), which is its own DOS/4GW module - nothing in `SLIPSTRM.EXE` reads a `.GDV`.

**Status: the container is decoded and proved by tiling, and the frame codec is decoded from the
player's own instructions (two variants, below).**  What is still missing is the *state* proof -
one decoded frame compared with the frame buffer the player itself produces - because the player's
decode step is driven by its sound driver and the machine model does not complete Sound Blaster
DMA transfers yet.  The exact place to continue is in "What is not decoded, and why".

## Header (24 bytes, `0x18`)

`FUN_00010A10` is the whole player set-up.  It reads 24 bytes (`FUN_00014669` is `fread`, and the
caller rejects any other length: `if (fread(...) != 0x18) return 3`), then uses these fields:

| offset | size | meaning | INTRO | LOGO_S |
|---|---|---|---|---|
| `+0x00` | `u32` | magic `0x29111994` - the bytes `94 19 11 29`, `CMP dword [0x53950],0x29111994` at `0x10B88` | ✓ | ✓ (at `+0x34`) |
| `+0x04` | `u16` | **video mode index**, `<= 0x20`, used to look up width/height in the two tables below | 3 → 320×180 | 1 → 640×200 |
| `+0x06` | `u16` | **frame count** - `"Frames: %d @ %d fps."` and `frameCount / fps` for `"Duration: %02dmm%02dss."` | 385 | 82 |
| `+0x08` | `u16` | **frames per second** | 12 | 9 |
| `+0x0A` | `u16` | 1 in both files; `== 0` clears a flag, `!= 1` is an error when the audio flag is set | 1 | 1 |
| `+0x0C` | `u16` | **audio bytes per second** - `"Audio size: %d bytes per frame."` prints `+0x0C / (fps)` | 22050 → 1837/frame | 22050 → 2450/frame |
| `+0x0E` | `u16` | **version**: `1` or `2`; `2` sets a shift of 1 on the width (`_DAT_00053a18`); `"Version: %d."` | 1 | 1 |
| `+0x10` | `u16` | **video bytes per frame** - `"Video size: %d bytes per frame."`; the ring slot is `this + 0x1000` | 20608 | 15274 |
| `+0x12` | `u16` | type words, printed as `"Video type: %s."` / `"Audio type: %s."` from the table `"True colour"`, `"8 bit mono"`, `"256 colour"`, `"None"` | 0x0504 | 0x0403 |
| `+0x14` | 4 bytes | zero in both; part of the 24 bytes the reader insists on | 0 | 0 |
| `+0x18` | ... | the frame stream | | |

The label strings are in the player's own data (`0x10860`..`0x10A00`), reached by the `-i` banner in
`FUN_00010A10`; they are what turns the numbers into meanings:

```
"Audio size:   %d bytes per frame."   "Video size:   %d bytes per frame."
"Duration:     %02dmm%02dss."         "Image size:   %d x %d [%d]."
"Frames:       %d @ %d fps."          "Version:      %d."
"Read ahead:   %d."                   "Magic:        %lx."
"Video type:   %s."                   "Audio type:   %s."
"True colour"  "8 bit mono"  "256 colour"  "None"
```

The **frame size** is computed from the mode tables, not stored:
`frameSize = (width << shift) * height` - `320*180 = 57 600` for `INTRO`, `640*200 = 128 000` for
`LOGO_S`.  Those tables are in the player's data at `0x5056C` (width) and `0x505AC` (height); the
first eighteen entries are

```
index  0    1    2    3    4    5    6    7    8..15   16   17
width 320  640  320  320  320  320  160  160   -      640  640
height 200  200  167  180  400  170   85   83    -     400  200
```

`LOGO_S.GDV` is preceded by a 52-byte text preamble, `"GDV Format (C) Gremlin Interactive
1994/95"` + `1A FF 00 00` + zeros, which is why its magic sits at `0x34`; `INTRO.GDV` starts with
the magic.  After the preamble both files carry the same 24-byte header, so the reader is given the
header's address, not a fixed file offset.

Both frame streams begin with three zero bytes (`INTRO` at `0x18`, `LOGO_S` at `0x4C`) - they are
the first three bytes of the first frame's audio block, i.e. the start of the silence, not a
separate field.

## The stream layout - proved by tiling

```
+0x00  24 bytes  header (magic 0x29111994 ... the +0x14 zeros)
+0x18  768 bytes palette: 256 VGA RGB triples (INTRO at 0x18, LOGO_S at 0x4C)
then, per frame:   audio (audioBytesPerSecond / fps)  +  record header (8)  +  video payload (len)
```

A record header is `{u16 magic 0x1305; u16 len; u16 type; u16 0}`.  A **type 2** record carries a picture
(`len` = its payload length, and `len <= videoBytesPerFrame` on every frame); a **type 3** record
carries none - `len` is 8 and the payload is 8 zero bytes, and the player's record handler does nothing
with it (`FUN_00011600`: type 3 jumps straight to the return at `0x117A8`), so the picture already on
screen stays for another `1/fps` of a second.  `INTRO.GDV` is **385 records = 341 pictures + 44
repeats**, the repeats all at the end (records 341..384), which is why the header's "385 frames" is a
duration and not a picture count.

Walking `INTRO.GDV` with that rule gives **385 of 385 frames, 3 920 923 payload bytes, ending at
`0x46ADE8` = the end of the file with 0 bytes left** - the container tiles exactly, which is the
structural proof this format can have without a running player.  The player's own reads match the
order: it reads `audio + 8` bytes into the ring slot (the audio, then the header), then
`word[header + 2]` bytes of video.

```
INTRO.GDV    header 0x0   palette 0x18  audio/frame 1837  records 385 (341 pictures + 44 repeats)
             first record 0xA45, last payload ends at 0x46ADE8 = EOF, 0 bytes left
LOGO_S.GDV   header 0x34  palette 0x4C  audio/frame 2450* records  82  first record 0xCDE
```

`LOGO_S.GDV` is a **different variant** and is not decoded here: its audio blocks are 2 450 bytes for
the first frame and **2 452** for every later one, and its payloads do not begin with the codec's
control byte - they begin with a two-byte prefix (`00 28`) and only then the same `AA FF FF FF FF`
skip pattern, which the codec would read as "four literals, then end of frame".  `SLIP.BAT` runs
`logo.exe` *before* `playgdv intro.gdv`, so the logo most likely has its own reader; both anomalies
(two extra bytes per frame, a two-byte payload prefix) are recorded as open rather than smoothed over.

## The frame codec

The decoder is `PLAYGDV.EXE`'s **second code object** (linear `0x30000`), reached from the record
handler `FUN_00011600`:

```
0x116F2  CMP word [0x53A18],0     version 1 -> the byte codec
0x11709  CALL 0x30071            (FUN_00030071)
0x1171D  CALL 0x30000            version 2 -> the word codec (FUN_00030000)
```

Both are entered with `EAX` = the frame block, `EDX` = the payload, `EBX` = `frameSize`
(`(width << shift) * height`, from the header's mode index).

**Version 1 (`FUN_00030071`, INTRO and LOGO_S), 8-bit:**

```
dest = base + 0x1000        end = dest + frameSize
loop:  c = *src++                                   one control byte = 4 operations,
       three times (and once more):                 most significant pair first
         op = bits 7:6 of c; c <<= 2
         op 0  *dest++ = *src++                                    literal, 1 byte
         op 1  w = word[src]; src += 2
               n = (w & 0x000F) + 3                               length, 3..18 bytes
               from = dest - 0x1000 + (w >> 4)                    distance 1..4096 back
               copy n bytes from `from` (forward, so it may overlap dest)
         op 2  n = *src++; dest += n + 2                           skip: leave 2..257 bytes
                                                                 as the previous frame had them
         op 3  stop
       until dest >= end
```

**Version 2 (`FUN_00030000`), 16-bit:** the same four operations on *words* - `dest = base +
0x2000`, literals are `MOVSW`, the back-reference is `n = (w & 0xF) + 3` **words** at distance
`0x2000 - (w >> 4) * 2`, and a skip advances `(n + 2) * 2` bytes.

Three properties fall out of that and are what the format actually is:

* **The frame buffer persists between frames.**  `op 2` writes nothing: the bytes there are
  whatever the *previous* frame left.  The codec is a delta against the frame already in the
  buffer, so a frame cannot be decoded on its own - it needs the one before it (the first frame is
  decoded over the zeroed buffer).
* **The window is the last 4 KiB (or 8 KiB) of the frame.**  `dest - 0x1000 + (w >> 4)` reaches back
  into the part of *this* frame already written, i.e. an ordinary LZ77 back-reference whose distance
  is at most 4 096 bytes.
* **The `0x1000` the buffer starts at is there for the window.**  `FUN_00010E50` allocates
  `frameSize + 0x1000` and decodes at `+0x1000`, so a back-reference near the start of the frame
  reads the prefix instead of running off the block; version 2's prefix is `0x8000` bytes and is
  filled with a ramp (`(0, 0, 0, 0), (0x20, ...), ...`, 32 bytes per step) - see the loop at
  `0x10F3E`.

The stream also confirms it: `INTRO.GDV`'s first payload begins `AA FF FF FF FF AA FF FF FF FF...`
= `10 10 10 10` (four `op 2` skips) followed by four `0xFF` counts (257 bytes each), i.e. 20 bytes
of stream say "1 028 bytes unchanged, three more times" - the intro fades in from a black frame, so
almost everything *is* unchanged.

## What the decoder is checked against

`GdvFile` (the content layer) implements both variants of the codec, and `tools/contenttests/GdvTests`
checks the three properties that would break if any part of the opcode table were read wrongly:

* **the container tiles**: `INTRO.GDV`'s 385 records walk from the palette to the last byte of the
  file with nothing over, and every audio block is exactly 1 837 bytes;
* **every payload accounts for the whole picture**: each of the 341 payloads decodes (writes *or*
  skips) to exactly `0x1000 + 320 * 180` and never past it - a wrong literal size, back-reference
  length, distance or skip width leaves the walk short or long on the first frame that uses it;
* **every back-reference stays inside the frame**: `4096 - (w >> 4)` never reaches in front of the
  picture, which is what pins the window size to `0x1000` rather than, say, `0x2000`.

The state proof - one decoded frame compared with the player's own frame buffer - is still open; the
blocker is in "What is not decoded, and why".

## Where it is read

`PLAYGDV.EXE` (335 936 bytes) is an LE module with four objects (code `0x10000`, the **codec**
`0x30000`, the **screen driver** `0x40000`, stack `0x50000`), entry `0x1405C`, stack top `0x55A00`,
23 pages, **2 254 fixups** (2 164 offset32 + 90 self-relative).  Its build is reproducible with

```powershell
powershell -ExecutionPolicy Bypass -File tools\ghidra\le-image.ps1 -Exe res\game\PLAYGDV.EXE -OutDir re\import
powershell -ExecutionPolicy Bypass -File tools\ghidra\run-ghidra-32bit.ps1 -Target playgdv
```

The 90 self-relative fixups are the reason the codec was invisible for so long: they are the
cross-object `CALL`s (source type 8), the file stores `E8 00 00 00 00` for each, and an image that
leaves them at zero turns every one of them into a call to its own next instruction.  With them
patched, `0x11709` is `CALL 0x30000` and `0x1171D` is `CALL 0x30071` - see `le-image.ps1`.

| function | role |
|---|---|
| `FUN_00010160` | `main`: takes `argv[1]` as the file name, `malloc(0x200000)`, opens it `"rb"` |
| `FUN_00010A10` | the whole player: reads the 24-byte header, validates it, sets up, runs the frame loop |
| `FUN_00010E50` | the frame buffer **and** the ring inside the 2 MB block: `[0x1000 prefix][frameSize][audio][slot]...` |
| `FUN_00010FA0` | video/audio set-up after the first frame is read |
| `FUN_000111C0` | the per-frame scheduler (`_DAT_00053974 + 1) / _DAT_00053a1a`) |
| `FUN_000114E0` | reads frames from the file (`fread` twice per frame - `audio + 8` bytes, then the payload) |
| `FUN_00011600` | the record handler: `type 1` = 768-byte palette into `0x53350`, `type 2` = **decode a frame** |
| `FUN_00030000` / `FUN_00030071` | the frame codec, 16-bit / 8-bit (above) |
| `FUN_00040000`..`FUN_000400B6` | the screen driver: DAC uploads (`OUT 3C8/3C9`), `INT 10h 4F02/4F05`, retrace wait |
| `FUN_00014669` | `fread` (strips `\r`, treats `0x1A` as EOF - the text-mode path) |
| `FUN_0001524D` / `FUN_00015264` | `kbhit` / `getch` (the "press a key to skip" loop) |

### The player's own state variables (from the image's data object)

| address | meaning |
|---|---|
| `0x539FC` | the frame block = `malloc` result; the decode buffer is `+0x1000` (v1) / `+0x2000` (v2) |
| `0x53A00` | the same pointer (`FUN_00010E50` copies it) - what `FUN_00011600` passes as `EAX` |
| `0x53A04` | `frameSize` (`0xE100` = 57 600 for INTRO) |
| `0x53A08` / `0x53A0C` | audio buffer / ring start (measured: `0x60F1A4` / `0x60F8D1`) |
| `0x53A18` | the version, `0` = the 8-bit codec |
| `0x53A1A` | how many ring slots fit (`0x200000 - block`) / slot stride - 90 for INTRO |
| `0x53A20` | the ring slot stride (`videoBytesPerFrame + 8` = `0x5088`) |
| `0x53A14` / `0x5396C` | frame counter / ring slot being consumed |

## What the machine can already do with it

The harness runs the *second image* on the same machine model:

```powershell
cd build32
$env:SLIP_RES='..\res\game'
$env:SLIP_ENTRY='0x1405C'          # PLAYGDV's entry (playgdv.layout.txt)
$env:SLIP_ESP='0x55A00'            # its stack top
$env:SLIP_EXE_PATH='C:\SLIP5000\PLAYGDV.EXE'
$env:SLIP_CMDLINE=' INTRO.GDV'
$env:SLIP_VGA_MODE='0x13'          # the display logo.exe leaves behind
.\slipstrm32.exe ..\re\import\playgdv.img --oracle --polls 5000000
```

Two inputs have to be staged for that run, and both are harness set-up rather than format facts:

* `SLIP_RES` must also hold `HMIDRV.386` (and the other `HMI*.*` files), because the player loads
  its sound driver from the same directory through `SOS_PATH`.  Without it, it exits with code 8.
* The directory needs a `CONFIG.INI` its own INI reader can parse.  The shipped file has a **blank
  line** (offset `0x22`: `3B 0D 0A 0D 0A 4C`), and `FUN_00012C80`'s `while (*p != '=') p++` scan
  (`0x12D27`) has no end-of-buffer test: on a blank line it walks out of its 144-byte line buffer.
  What stops it on the original machine is whatever uninitialised stack happened to contain, so
  that path is undefined behaviour and cannot be reproduced - the run uses a config with the six
  keys it asks for (`soundcard soundirq sounddma soundport soundvolume granularity`) and no blank
  lines.  Nothing in the video path depends on the values.

Measured with that command (all state, no pictures):

* `INT 21h 3Dh` opens `INTRO.GDV`, reads 4 096 bytes into the heap, seeks to the end and then to
  `0x18`; it then opens `CONFIG.INI` and reads 230 bytes.* `INT 2Fh 1600h` (Windows), `INT 2Fh 1686h` and `INT 31h 0400h` (DPMI version) are the host probe
  at `0x15452` - it has to answer "a DPMI host is here" or the player takes its no-DPMI path.
* `INT 21h 2C00h` is polled in a loop at `0x1A16A` until the DOS clock's hundredths change: the
  player paces itself on the DOS clock, so a frozen timestamp is an endless spin.
* The player loads **HMIDRV.386** - the HMI Sound Operating System driver - through its own loader
  (`SOS_PATH`, default `.\hmidrv.386`, into a DPMI block at `0x801000`) and then talks to it as a
  module (`0x437:0x14DE`, function index in `EAX`).
* Once the machine answers `INT 10h 4F03h`, the drivers are present, and the run starts in mode 13h
  (the display `logo.exe` leaves behind - `SLIP_VGA_MODE=0x13`), the player reaches its frame loop:
  it reads `audio + 8` and then `len` bytes per frame out of `INTRO.GDV` into the ring slots at
  `0x60F1A4`, and its screen driver switches VESA banks 9..0 (`INT 10h 4F05h`).
* **It does not decode a frame yet.**  The decode is `FUN_00011600`'s `type 2` branch, called from
  the SOS driver's block callback (`_DAT_0005399C = FUN_00011370`), i.e. once the *sound card* has
  consumed an audio block.  The model's SB16 never completes a DMA transfer, so the callback never
  runs: after the run the frame buffer (`[0x539FC] + 0x1000` = `0x6010A4`) is 57 600 zero bytes and
  the frame counter `[0x53A14]` is 0.  That is the blocker for the state proof.

Three machine-model gaps were closed to get this far, each measured rather than guessed: a **VESA
BIOS** (`INT 10h 4F00h..4F09h`, VBE 1.2, one mode - 13h - because that is the video hardware the
model has; `FUN_00010810` asks `4F03h` and refuses the cutscene when the answer is not the mode it
wants), the **x87 transcendentals** (`DD /7` FNSTSW and `FYL2X`/`F2XM1`/`FPATAN`/`FSIN`/`FCOS`,
because the player's timer set-up takes a logarithm: `FUN_00012438` is `FLDLG2/FLD1/FLDLN2 +
FYL2X`), and `SLIP_VGA_MODE` for a program that inherits its display from the program before it.

## What is *not* decoded, and why

* **The state proof for the codec.**  The algorithm above is read out of the player's instructions
  and it decodes every frame of `INTRO.GDV`, but the project's standard is a decoded frame compared
  with the machine's own bytes, and the machine has not produced one yet: the decode step runs in
  the sound driver's block callback and needs the SB16 to **complete a DMA transfer and raise its
  IRQ** (`sb16.c` accepts the DSP commands but never finishes a transfer, and its parameter table
  has `0x41` "set sample rate" taking 1 byte where the hardware takes 2, so the command stream
  desyncs right there).  Closing that is the next step; the frame buffer address and every state
  variable it needs are tabulated above.
* **The audio.**  1 837 bytes per frame of unsigned 8-bit PCM centred on `0x80` (the first frame's
  block is 1 837 x `0x80`, i.e. silence), interleaved per frame as the container says, but nothing
  has compared it with the SB16's DMA buffer yet.
* **`LOGO_S.GDV`'s 2-byte record spacing** - its first 63 records sit 2 452 bytes after the previous
  payload, 2 more than `22050/9`; INTRO needs no correction, so the extra 2 bytes stay recorded as
  an open detail.
* **The palette's DAC convention** - 768 bytes of VGA 6-bit RGB (entry 0 `00 00 00`, then
  `12 12 12`, `12 10 12`, `07 12 22` ...), which is what the player uploads through `OUT 3C8/3C9`
  (`FUN_00040000` copies exactly `0x300` bytes) - the same 6-bit form `PaletteFile` already reads.

**Next**: give `sb16.c` a DMA completion in virtual time (block size, rate, auto-init reload) that
raises the card's IRQ so the SOS driver's callback runs; then dump `[0x539FC] + 0x1000` after one
frame and compare it, byte for byte, with the decoder's own output for that frame.
