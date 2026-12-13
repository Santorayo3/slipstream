# `.SPR` — sprite banks (886 entries)

A `.SPR` is an **uncompressed 8-bit indexed bitmap**: a 16-byte header, `width * height` palette
indices, and — in 58 of the 886 files — a palette of its own.  There is no compression, no mask and
no frame table; the earlier "long index runs, so expect RLE" guess was wrong, and the arithmetic
below is what rules it out.

Entries: 886, sizes `0xD6` (`0x34A4F` is the largest).  They are the game's screens, menus, icons,
track scenery and driver pictures.

Status: **decoded and proved 2026-12-07; the transparent index is proved and the Unity export is
complete 2026-12-08.**  Header `+0x08` is either `0xFFFF` (opaque) or the palette index the blitter
skips, so transparency is in the file and no mask plane is needed.  All 886 entries bake as a real
`Sprite` plus its RGBA texture (alpha from `+0x08`); the 58 with an embedded palette use it, and the
828 without resolve through `SpritePaletteTable` (screen groups, track prefixes) and the nearest
preceding screen palette, with `norway.pal` as the generic-effect default.  The race HUD's own groups
(`POS0..9`, `CON<n>_T*`, `CON<n>_B*`, `CONS_*`, `TURBO_*`, `TSIGHT*`, `NSIGHT`) are named to a track
palette instead: entries 6..37 are the console's grey ramp in all ten track `.PAL`s, and the ink
indices 0xFC/0xFE/0xFD/0xFF are the DAC's system tail, which `PaletteFile.TryComponent` appends after
entry 247.  `SpriteHydrator.paletteId` overrides it per scene at runtime.

The same tail rule reaches the **fonts**: a `.FNT` byte is a palette index (docs/formats/fnt.md), so a
glyph whose ink is 0xFD/0xFF (the rank sprites, the weapon text) resolves through the DAC image too.
`FontPaletteTable` names `smallest.fnt` -> a track palette (its two inks, 0x88 and 0x8D, are the same
orange ramp in every track), and `TmpFontHydrator.paletteId` overrides a font's palette per scene.

## Layout

| offset | size | meaning |
|---|---|---|
| `+0x00` | `u16` | **width** in pixels |
| `+0x02` | `u16` | **height** in pixels |
| `+0x04` | `u16` | default screen X for the blitter's `CX=0x7FFF` path |
| `+0x06` | `u16` | default screen Y for the same path |
| `+0x08` | `u16` | **transparent palette index** (the low byte), or `0xFFFF` = opaque |
| `+0x0A` | `u16` | zero in all 886 entries |
| `+0x0C` | `u16` | zero in all 886 entries |
| `+0x0E` | `u16` | palette block offset (`16 + width*height`) in the 58 entries that carry one, else `0` |
| `+0x10` | `width * height` | palette indices, one byte per pixel, row by row from the **top**, no padding |
| then (58 files) | `4 + 3 * count` | palette: `u16 firstIndex`, `u16 count`, `count` × (R, G, B) VGA bytes |

The palette block is an ordinary palette in the same shape as a `.PAL` (`PaletteFile.Parse` reads it
directly): the 38 full-screen 320×200 images carry 248 entries (`0x2EC` bytes, `BESTBACK`, `CONNECT`,
`TITLE`, …), and 20 driver pictures carry 185 (`DRIVER0`, spare = 559 = 4 + 185 × 3).

**A block need not start at entry 0.**  The driver pictures' blocks begin at **64** and run to 248, so
their picture indices 0..63 are *not* in the file.  Measured in guest RAM at `0x2B2B4` (the current
palette the DAC is programmed from, `docs/formats/pal.md`) with the vehicle screen's panel up: entries
0..63 read `0,0,0`, `1,1,1`, … `63,63,63` - a **64-step grey ramp** - entries 64..248 are the portrait's
own block, and 249..255 the system tail.  The artists painted with those entries (the highlights and
the wet-look shading of a portrait are low indices), so resolving them as black - which is what a
`TryComponent` miss used to do - puts black holes in the picture.  `PaletteFile.TryBaseRamp` +
`ToDacImageOverRamp` and `SpriteFile.ToRgb` now fill that range with the ramp, which is why the baked
`driver3.spr` has 57 black pixels (its index-0 ones) instead of ~7100.

```
GREMLOGO.SPR 0xFC9C:
  40 01 c8 00 | 00 00 00 00 | ff ff 00 00 | 00 00 10 fa     w=320 h=200, six more words
  <64000 index bytes>
  00 00 f8 00 | 00 01 01 01 02 02 02 03 03 03 ...            firstIndex 0, count 248, RGB ramp
```

## What is proved

1. **The arithmetic holds on all 886 entries.**  828 are exactly `16 + w*h` bytes; the other 58 are
   `16 + w*h + 4 + count*3` with `count` ∈ {185, 248}.  Nothing is left over, so the payload cannot be
   an RLE stream that merely happens to fit.
2. **The loader copies the entry verbatim into guest RAM.**  In an attract run `GREMLOGO.SPR` sits at
   `0x835B30` with **0 differing bytes of 64 764**.
3. **The drawer reads the header's first two words as the size.**  A read watch on the loaded entry
   reports, at draw time, `+0x00 -> 0x140` and `+0x02 -> 0xC8` (pc `0x25A23` for the field reads), and
   the pixel bytes are consumed one at a time by the emulated `rep movsb` at pc `0x32941`.
4. **The decoded pixels are the screen.**  Mode 13h lives at `0xA0000` (320×200, linear, 64 000
   bytes).  At poll `1 000 000` of the reference harness the page is **byte-for-byte identical to
   `GREMLOGO.SPR`'s pixel block — 64 000 of 64 000 bytes**, compared as palette indices, not as a
   picture.  That is the acceptance criterion in [tier-b-plan.md](./tier-b-plan.md).
5. **The transparent index is header `+0x08`.**  `FUN_000328e8` reads the word; `0xFFFF` takes the
   opaque `rep movsb` branch, otherwise it sets `AH = AL` (the low byte) and skips a pixel whose byte
   equals `AL` instead of storing it.  The archive uses `0x0000` (138 entries), `0x0090` (22), `0x00FF` (54) and
   `0xFFFF` (672); the first three really do have that byte as their background - `AMACLD1A` has
   2 126 of 5 187 pixels = `0x00`, `CONS_TH1` 715 of 2 496 = `0x90`, `SMKBLK1` 795 of 2 304 = `0xFF`.
   There is no separate mask plane.

Reproduce the two state proofs:

```powershell
# the entry in RAM, then the pixel reads
SLIP_PRESS="400000:1c:100000,600000:39:100000,800000:1c:100000" `
  .\build32\slipstrm32.exe re\import\slipstrm.img --polls 50000000 --dump-mem 835b30:fd0c:build32\gremlogo.spr.bin
$env:GUEST_WATCH_READ = "835b40:8"
.\build32\slipstrm32.exe re\import\slipstrm.img --polls 50000000        # -> pc=0x32941 reads

# the framebuffer after the logo screen is up (the dump contenttests compare against)
.\build32\slipstrm32.exe re\import\slipstrm.img --polls 1000000 `
  --dump-mem a0000:fa00:build32\gremlogo_frame.bin
```

`tools/contenttests` (`SpriteTests`) replays all three: the size identity over the archive, the
framebuffer comparison when `build32/gremlogo_frame.bin` (or `SLIP_SPR_FRAME`) exists, and the
rejection cases.

## The race's effect families, and what a picture handle actually is

The race's own loaders name their families in code, and the built-in wildcard loader
(`FUN_00024B98`) turns `Name*.SPR` into `Name1..NameN` **numerically** (its name builder is
`FUN_00025AC8`: it copies the pattern up to the `*` into `0x25BFC`, counts the `*`s, then writes the
index's decimal digits from the table `0x25BF2` = 0, 1, 10, 100, 1000, i.e. `EXPL1`, `EXPL2`, … in
that order, not in the archive's order).  Two routines load the race's effect pictures once per race:

| routine | pattern | count | handle array | first index |
|---|---|---|---|---|
| `FUN_0004FB76` | `Expl*.SPR` | 6 | `0x4F280` | 1 |
| | `ExplF*.SPR` | 6 | `0x4F290` | 1 |
| | `SmkBlk*.SPR` | 6 | `0x4F1E4` | 1 |
| | `SmkBlkF*.SPR` | 9 | `0x4F1F4` | 1 |
| | `SmkGry*.SPR` | 6 | `0x4F238` | 1 |
| | `SmkGryF*.SPR` | 9 | `0x4F248` | 1 |
| | `Fire*.SPR` | 4 | `0x4F25E` | 1 |
| `FUN_0004FD0D` | `SPARK` | 1 | `0x4F094` (word) | – |
| | `SPLASH` | 1 | `0x4F098` | – |
| | `FRAGBACK` | 1 | `0x4F09C` | – |

`FUN_0004FC66` releases the same eight arrays (the counts 6/6/4/6/9/6/9) when the race unloads.
Element `k` of an array is `Name<first + k>`, so `word[0x4F1E4 + 2*n]` is `SMKBLK<n+1>`.

**A handle is a resource slot, not an archive index.**  `FUN_000248A5` scales it by `0x10`, adds the
slot table at `[0x2433C]`, and reads the slot's `+0xC`: the byte offset of the resource's entry in the
decrypted directory at `[0x244CC]`.  The in-memory directory is packed, one entry per resource:
`u16 handle`, `u16 entry size` (the ASCIIZ name included), then the name.  Measured on the running
translation at poll 67 108 864 of a ten-car Arizona race:

```
0x13F -> BONUS0.SPR   0x22F -> EXPL1.SPR    0x23B -> SMKBLK1.SPR   0x259 -> FIRE1.SPR
0x169 -> R1FRG50.SHP  0x187 -> R2FRG50.SHP   0x4F -> CAR4_FR1.SPR
```

The **same** handle read `0x4F = SPARK` at poll 35 651 584 (before `FUN_0004FB76` had run) and
`0x4F = CAR4_FR1.SPR` later: the numbers are the load order, so an effect record's picture must be
resolved through these tables and never by a constant.  `GameResourceTable.NameOf(machine, handle)`
does exactly that lookup, and `RaceEffects` uses it for every effect record.

Measured per family, on the live pool: an unrotated sprite square (`0x27DB6`) carries its handle in the
**low** word of `+0x30` (`0x00040240` drew `SMKBLK6.SPR`, `0x03f8025b` drew `FIRE3.SPR`), and a turned
one (`0x28253`) carries the handle in the **high** word with the turn in the low one
(`0x005e1bb3` drew `CAR7_FR4.SPR` at 0x1bb3).

## What is *not* decoded

The placement of `+0x04`/`+0x06` is only partly proved.  In `FUN_000328e8` the values are used as the
destination X/Y when the caller passes `CX=0x7FFF`; 767 of the 886 entries are inside 320×200, and the
other 119 are drawn at explicit coordinates (`AMACLD4A` at x 409, the `AMACLD*B/C` rows at y 218, …).
They are not a hotspot: the blit copies the bitmap at the position, and the larger-than-picture values
are positions where the caller supplies its own coordinates.  `+0x0A`/`+0x0C` are zero in every entry,
and `+0x0E` matches the palette block offset exactly in the 58 that carry one.  `SpriteFile.HeaderWords`
still exposes all six words verbatim; the palette index, the transparent index and the geometry are
complete without guessing the rest.

`.ST0`, `.ST1`, `.ST2` (the `EZ03`/`EZ04` IFF-like chunks) and `.ART` stay open for the next slice.

## Reader

`SpriteFile` in [SpriteFile.cs](../../Slipstream%205000/Assets/Scripts/Content/SpriteFile.cs):

```csharp
var sprite = SpriteFile.Parse(bytes, "GREMLOGO.SPR").Value;
sprite.Width, sprite.Height      // 320, 200
sprite.Indices                   // 64000 bytes, row-major from the top
sprite.IndexAt(x, y)             // bounds-checked
sprite.Palette                   // the embedded palette, or null
sprite.TransparentIndex          // +0x08 low byte, or -1 when the word is 0xFFFF
sprite.DefaultX, sprite.DefaultY // +0x04/+0x06, the CX=0x7FFF blit position
sprite.PaletteOffset             // +0x0E, 16 + w*h in the 58 with an embedded palette
sprite.HeaderWords               // the six words at +0x04..+0x0F
sprite.ToRgb(fallbackPalette)    // 8-bit RGB for a preview; 6-bit VGA components scaled as the DAC does
```

Error codes: `TooShort` (no 16-byte header), `BadHeader` (a zero or > 1024 dimension), `SizeMismatch`
(the pixels do not fit, or the trailing block's own count does not account for the remaining bytes).

## The Unity side

Implemented with the ship machinery ([asset-pipeline.md](../asset-pipeline.md)):
`SpriteTexture.Build` turns `Indices` into an RGBA32 `Texture2D` (rows flipped to Unity's origin,
`FilterMode.Point`, no mipmaps, clamp), `SpriteTexture.ToSprite` wraps it with a top-left pivot,
`SpriteHydrator` assigns it to a uGUI `Image.sprite`, a `RawImage.texture` or a
`SpriteRenderer.sprite` from the content id, `ContentBaker` writes the Sprite and its texture to
`Assets/Generated/Sprites/<id>.asset` / `<id>.texture.asset`, and the folder-prefix build strip
removes the scene reference.  `31_UiPreview.unity` is a normal Canvas (Screen Space Overlay, 320×200
reference) holding the logo; `33_SpritePreview.unity` shows a transparent sprite on a
`SpriteRenderer`.

Evidence, from `Player.log` of a build whose strip removed the baked texture:

```
SpriteHydrator: GREMLOGO.SPR -> 320x200 Image sprite (own palette)
```

Transparency is modelled from `+0x08`: `SpriteTexture.Build` writes alpha 0 for the transparent index
and 255 otherwise.  Every `.SPR` bakes as `Sprites/<id>.asset` (a real `Sprite`, top-left pivot) plus
`Sprites/<id>.texture.asset` (the RGBA texture), so `Image.sprite`, `RawImage.texture` and
`SpriteRenderer.sprite` all have a deterministic asset.  `SpriteHydrator` supports all three and
accepts a `.PAL` or a `.SPR` (embedded palette) as `paletteId`; `31_UiPreview` uses an `Image` and the
new `33_SpritePreview` a `SpriteRenderer`.  The indexed-texture + LUT material remains an optimisation
for palette swaps that avoid a texture rebuild.
