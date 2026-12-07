# `.PAL` - the track palettes (748 bytes: a header and 248 colours)

Ten entries, one per track, all `0x2EC` (748) bytes.  The palette is the VGA DAC: 256 entries of
three **6-bit** components.  The file carries 248 of them; the game appends its own eight system
colours in code, so a file that "looks 20 bytes short of 768" is exactly right.

## Byte map

```
+0x00  u16  first DAC entry the file writes          (0 on all ten tracks)
+0x02  u16  count                                     (248 on all ten tracks)
+0x04  count * 3 bytes: R, G, B, each 0..63 (6-bit)
```

`4 + 248 * 3 = 748 = 0x2EC` exactly, and the first body triple is `00 00 00` on every track, so the
head of the file looks like colour data only because the header is four bytes and the first entry is
black.  The greyscale ramp that follows (`01 01 01`, `02 02 02`, …) is the low-colour ramp of the
track's own palette.

The eight entries the file does **not** carry:

```
entry 248, 249, 250   black      00 00 00
entry 251             dark grey  20 20 20
entry 252             green      00 3f 00
entry 253             red        3f 00 00
entry 254             yellow     3f 3f 00
entry 255             white      3f 3f 3f
```

They are a constant in the program image at `0x54308..0x5431F` (24 bytes) and appear in guest RAM
right after the file's body.

## The three palette buffers and the DAC routines

| guest address | what it holds |
|---|---|
| `0x2B2B4` | the current palette (what the DAC is programmed from), 256 entries = 0x300 bytes |
| `0x2B5B4` | the full-brightness source |
| `0x2B8B4` | the fade target |
| `0x2A930` | a per-frame height/offset word the palette code reads (`MEM16(0x2B294)` = 0x140) |

* `FUN_00032CDA` walks all **256** entries: `OUT 3C8h, index` then three `OUT 3C9h` reads from
  `0x2B2B4` - so the DAC gets 248 file entries and the eight system colours.
* `FUN_0002C670` reads the DAC back: `OUT 3C7h, 0` and a `REP INSB` of `0x300` bytes from `0x3C9`
  into `0x2B2B4` (that is how the buffer can be trusted as "what the card shows").
* `FUN_00032C74` fills a palette buffer with `0xFF` and prepares the fade structures.

## Proof (state, not a picture)

A run that reaches the attract race (three key presses: Enter, Space, Enter, then the race-type
menu's 30-second timeout) loads the chosen track's palette.  Stopping at 50 000 000 polls and dumping
the three buffers:

```powershell
cd build32
$env:SLIP_RES='..\res\game'
$env:SLIP_PRESS='400000:1c:100000,600000:39:100000,800000:1c:100000'
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000 --dump-mem 2b2b4:900:palette_50m.bin
```

```
buffer 0 at 0x2b2b4 is NORWAY.PAL[4..748]     0 differing bytes in 744
buffer 1 at 0x2b5b4 is NORWAY.PAL[4..748]     0 differing bytes in 744
tail      at 0x2b2b4+744 is the eight system colours above
buffer 2 (the fade target) is all zero at this point
```

The 50 M-poll run happened to pick NORWAY; the test does not assume it - it tries all ten palettes
against all three buffers and requires one exact match, so any track the attract race picks works.

## Reader

`PaletteFile` in [PaletteFile.cs](../../Slipstream%205000/Assets/Slipstream/Content/PaletteFile.cs):

```csharp
var file = PaletteFile.ParseTrackPalette(bytes).Value;   // entries 0..247
byte[] dac = file.ToDacImage();                          // 768 bytes, six-bit, incl. the system tail
byte[] rgb = file.ToEightBitImage();                     // 768 bytes scaled v<<2 | v>>4, for a LUT texture
```

`ContentError.TooShort / BadHeader / SizeMismatch / ValueOutOfRange` name every way a file can be
wrong (count 0, count > 256, entries leaving the DAC, a body that disagrees with the count, a value
above `0x3F`).  `tools/contenttests` covers all ten tracks, the dump comparison and the rejections.

## Presentation note

The original is 6-bit on 8-bit hardware; the renderer builds a 256×1 LUT texture from
`ToEightBitImage()` (`FilterMode.Point`) and keeps the palette swap a texture upload, as planned in
[docs/unity-plan.md](../unity-plan.md) §4.
