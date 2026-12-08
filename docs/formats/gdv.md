# `.GDV` - the cutscene container (header decoded, frame codec **not** decoded)

Two files ship: `INTRO.GDV` (4 632 040 bytes) and `LOGO_S.GDV` (741 736 bytes).  They are played
by a **second executable**, `PLAYGDV.EXE` (`SLIP.BAT`: `logo.exe`, `playgdv intro.gdv`,
`slipstrm 5000`), which is its own DOS/4GW module - nothing in `SLIPSTRM.EXE` reads a `.GDV`.

**Status: the 24-byte header is decoded from the file *and* from the player's own loader; the
compressed frame stream is not.**  The section "What is not decoded, and why" records the blocker
and the exact place to continue.

## Header (24 bytes, `0x18`)

`FUN_00010A10` is the whole player set-up.  It reads 24 bytes (`FUN_00014669` is `fread`, and the
caller rejects any other length: `if (fread(...) != 0x18) return 3`), then uses these fields:

| offset | size | meaning | INTRO | LOGO_S |
|---|---|---|---|---|
| `+0x00` | `u32` | magic `0x29111994` - the bytes `94 19 11 29`, `CMP dword [0x53950],0x29111994` at `0x10B88` | ✓ | ✓ (at `+0x34`) |
| `+0x04` | `u16` | **video mode index**, `<= 0x20`, used to look up width/height in the two tables below | 3 → 320×180 | 1 → 640×200 |
| `+0x06` | `u16` | **frame count** (the player computes `frameCount / fps` for its banner, `0x10DD4`) | 385 | 82 |
| `+0x08` | `u16` | **frames per second** | 12 | 9 |
| `+0x0A` | `u16` | 1 in both files; `== 0` clears a flag, `!= 1` is an error when the audio flag is set | 1 | 1 |
| `+0x0C` | `u16` | sample rate - `0x5622` = **22 050** in both files | 22050 | 22050 |
| `+0x0E` | `u16` | **version**: `1` or `2`; `2` sets a shift of 1 on the width (`_DAT_00053a18`) | 1 | 1 |
| `+0x10` | `u16` | used by the audio set-up (the player stores `+8` of it, `0x120` block size) | 0x5080 | 0x3BAA |
| `+0x12` | `u16` | second audio word | 0x0504 | 0x0403 |
| `+0x14` | 4 bytes | zero in both; part of the 24 bytes the reader insists on | 0 | 0 |
| `+0x18` | ... | the frame stream | | |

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

Both frame streams begin with three zero bytes (`INTRO` at `0x18`, `LOGO_S` at `0x4C`) followed by
the first frame's data.

## Where it is read

`PLAYGDV.EXE` (335 936 bytes) is an LE module with four objects (code `0x10000`, `0x30000`,
`0x40000`, stack `0x50000`), entry `0x1405C`, stack top `0x55A00`, 23 pages, 2 164 fixups.  Its
build is reproducible with

```powershell
powershell -ExecutionPolicy Bypass -File tools\ghidra\le-image.ps1 -Exe res\game\PLAYGDV.EXE -OutDir re\import
powershell -ExecutionPolicy Bypass -File tools\ghidra\run-ghidra-32bit.ps1 -Target playgdv
```

| function | role |
|---|---|
| `FUN_00010160` | `main`: takes `argv[1]` as the file name, `malloc(0x200000)`, opens it `"rb"` |
| `FUN_00010A10` | the whole player: reads the 24-byte header, validates it, sets up, runs the frame loop |
| `FUN_00010E50` | the frame **ring buffer** inside the 2 MB block (per-frame `frameSize + 0x1000`, the ring holds `(0x200000 - …) / (…)` frames) |
| `FUN_00010FA0` | video/audio set-up after the first frame is read |
| `FUN_000111C0` | the per-frame scheduler (`_DAT_00053974 + 1) / _DAT_00053a1a`) |
| `FUN_000114E0` | reads frames from the file (`fread` twice per frame - a small record, then the payload) |
| `FUN_00014669` | `fread` (strips `\r`, treats `0x1A` as EOF - the text-mode path) |
| `FUN_0001524D` / `FUN_00015264` | `kbhit` / `getch` (the "press a key to skip" loop) |

## What the machine can already do with it

The harness runs the *second image* on the same machine model:

```powershell
cd build32
$env:SLIP_RES='..\res\game'
$env:SLIP_ENTRY='0x1405C'          # PLAYGDV's entry (playgdv.layout.txt)
$env:SLIP_ESP='0x55A00'            # its stack top
$env:SLIP_EXE_PATH='C:\SLIP5000\PLAYGDV.EXE'
$env:SLIP_CMDLINE=' INTRO.GDV'
.\slipstrm32.exe ..\re\import\playgdv.img --oracle --polls 5000000
```

Measured with that command (all state, no pictures):

* `INT 21h 3Dh` opens `INTRO.GDV`, reads 4 096 bytes into the heap, seeks to the end and then to
  `0x18`; it then opens `CONFIG.INI` and reads 230 bytes.
* `INT 2Fh 1600h` (Windows), `INT 2Fh 1686h` and `INT 31h 0400h` (DPMI version) are the host probe
  at `0x15452` - it has to answer "a DPMI host is here" or the player takes its no-DPMI path.
* `INT 21h 2C00h` is polled in a loop at `0x1A16A` until the DOS clock's hundredths change: the
  player paces itself on the DOS clock, so a frozen timestamp is an endless spin.
* **The player does not reach its first frame yet.**  It runs its main loop
  (`0x16932 → 0x168DC → 0x12B8E/0x12BF8 → 0x140BF → 0x1656B`) with no `INT 10h`, no VGA port
  write and a zero frame buffer, spending its polls at `0x12D37` - inside `FUN_00012C80`, the
  INI "key = value" reader, whose `while (*p != '=') p++` scan (`0x12D27`..`0x12D37`) has no
  end-of-buffer test.  The scan pointer reaches `0x81554`, thousands of bytes past the 230-byte
  text, through the previous 4 096-byte read's stale contents and then the zeroed heap.  This is
  the blocker for the frame proof, and the next thing to close.

## What is *not* decoded, and why

* **The frame codec.**  The chunk record read by `FUN_000114E0` (length + payload) and the
  decompressor behind it are not decoded.  Reading them off the decompiled player is mechanical but
  the *proof* is what the project requires - a decoded frame against the page the player leaves in
  mode 13h - and that needs the player to reach a frame (previous section).
* **The audio.**  `+0x0C` is 22 050 Hz in both files and `+0x10`/`+0x12` feed a driver set-up
  (`_DAT_00053990 = 2`, block size `0x120`), but where the samples sit relative to the frames is not
  established.
* **The three leading zero bytes** of each stream, and the `+0x18` record shape.

**Next**: close the `FUN_00012C80` scan (an INI line without `=` must end at `\0`, not run into the
heap - the question is what the real DOS run leaves at the end of the buffer), then decode one frame
and compare it with `0xA0000`.
