# The `.RES` archive container

Slipstream 5000 ships its data in one flat archive per "size" flavour:

| file | bytes | directory at | entries |
|---|---|---|---|
| `SLIPSTRM.RES` | 58 737 788 | `0x37F38D0` | 2 447 |
| `SLIPMAX.RES` | 58 737 788 | `0x37F38D0` | 2 447 |
| `SLIPCD.RES` | 58 778 788 | `0x37FD8DC` | 2 448 |
| `SLIPMED.RES` | 14 531 362 | `0xDD1806` | 1 491 |
| `SLIPMIN.RES` | 11 592 | `0x2D08` | 2 (`SMALL`, `SMALLEST`) |

The program reads its own resource path out of the DOS environment block and opens the archive,
preferring `SLIPCD.RES` (see [../README.md](../../tools/README.md), "Where the run stands": it reads
the trailer, seeks to the directory it names, reads `count * 0x1C` bytes and decrypts the names).

## Byte map

```
file
  +0x00000000   payload, flat: entry 0, entry 1, ... with no gaps
  +0x........   directory (at the offset in the trailer)
  [size-4]      u32 directory offset

directory
  +0x00         u32 count, bit 31 = "the names are XOR-encrypted"
  +0x04         count * 0x1C bytes of entries

entry (0x1C bytes)
  +0x00  u32    type (2 = a file; the only value the shipped archives use)
  +0x04  8      name, ASCII, space padded
  +0x0C  4      extension, ASCII, ".SMP" / ".SPR" / ".TRD" / ...
  +0x10  4      zero
  +0x14  u32    offset of the data in the file
  +0x18  u32    size in bytes
```

The 16 bytes at `+0x04` are XORed with the **16-byte** key at guest address `0x1F180` when the
count word's bit 31 is set.  The key is not a guess: the decrypt loop in `FUN_0001F01A` is

```
0001f130  MOV EAX,[0x1f178] ; OR EAX,EAX ; JNS skip       ; the count word, *signed*
0001f13b  ESI = 0x1f180                                   ; the key, 16 bytes
0001f140  EDI = entry + 4                                 ; the field, 16 bytes
0001f143  MOV ECX,0x10                                    ; sixteen bytes
0001f144  MOV AL,[ESI++] / XOR [EDI],AL / DEC ECX / JNZ   ; one byte per pass
```

and `--dump-mem 1f178:20` shows the word `0x00000000` and the key
`53 4f 46 54 57 41 52 45 52 45 46 49 4e 45 52 59` = **`SOFTWAREREFINERY`**.  Decrypting with it
gives names like `REFINERY.SMP`, so the field is name(8) + extension(4) + four zero bytes - the
"four bytes that are not part of the name" seen before the key was read were the encrypted zero
padding.

## Proof

* **Every name decrypts.** All 2 447 names come out as 8 printable characters and one of 19
  extensions (`.SMP` 980, `.SPR` 886, `.SHP` 280, `.ST0`/`.ST1`/`.ST2` 52 each, `.ANN` 32,
  `.MAT` 23, `.FNT` 18, `.ART` 11, `.TRC`/`.TRD`/`.TRK`/`.CAM`/`.PAL` 10 each, `.HMP` 7,
  `.ZON`/`.BNK` 2 each = 2 447; `SLIPCD.RES` adds the single `.BIN`, `MATHS   .BIN`, for 2 448).
  A wrong key cannot do that.
* **The payload is flat.** The last entry ends exactly at the directory offset
  (`0x37F38D0` for `SLIPSTRM.RES`), so a read is `seek(offset); read(size)` with no decompression
  and no framing.
* **The bytes reach the game unchanged.** `CAN.TRC` (offset `0x1C82CF`, size `0xB9B6`) compared
  with `--dump-mem 94aad8:7000` in a race on track id 6: **0 differing bytes** in the first
  `0x7000`.  `CAN.TRD` against `--dump-mem 947c50:2e66`: identical up to `0x1EC1`, and the only
  later differences are the game's own scratch fields (5 words it writes while racing).

## Reader

```powershell
tools\formats\res-read.ps1 -List                       # every entry: name, type, offset, size
tools\formats\res-read.ps1 -List -Find TRK             # filtered by a name substring
tools\formats\res-read.ps1 -Extract CAN -Out can.bin   # one entry's bytes
```

`-Extract` pads the name to 8 characters and matches on the name only, so a name that occurs with
several extensions (`CAN` has six entries) needs a specific offset; the listing gives them.

Example (`SLIPSTRM.RES`, first six entries):

```
e0  REFINERY.SMP  off=0x000000  size=0x01A6E8
e1  MINEDROP.SMP  off=0x01A6E8  size=0x002134
e2  WATERHIT.SMP  off=0x01C81C  size=0x00299F
e3  LASERHIT.SMP  off=0x01F1BB  size=0x001820
e4  BLASTER .SMP  off=0x0209DB  size=0x0024E5
e5  DISRUPTR.SMP  off=0x022EC0  size=0x002250
```
