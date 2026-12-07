# `.SPR` — sprite banks (886 entries)

A `.SPR` is an **uncompressed 8-bit indexed bitmap**: a 16-byte header, `width * height` palette
indices, and — in 58 of the 886 files — a palette of its own.  There is no compression, no mask and
no frame table; the earlier "long index runs, so expect RLE" guess was wrong, and the arithmetic
below is what rules it out.

Entries: 886, sizes `0xD6` (`0x34A4F` is the largest).  They are the game's screens, menus, icons,
track scenery and driver pictures.

Status: **decoded and proved 2026-12-07**; `.ST0`/`.ST1`/`.ST2` (the `EZ03`/`EZ04` chunk family) and
`.ART` are still open.

## Layout

| offset | size | meaning |
|---|---|---|
| `+0x00` | `u16` | **width** in pixels |
| `+0x02` | `u16` | **height** in pixels |
| `+0x04` | 6 × `u16` | six words, kept verbatim — see "what is not decoded" |
| `+0x10` | `width * height` | palette indices, one byte per pixel, row by row from the **top**, no padding |
| then (58 files) | `4 + 3 * count` | palette: `u16 firstIndex`, `u16 count`, `count` × (R, G, B) VGA bytes |

The palette block is an ordinary palette in the same shape as a `.PAL` (`PaletteFile.Parse` reads it
directly): the 38 full-screen 320×200 images carry 248 entries (`0x2EC` bytes, `BESTBACK`, `CONNECT`,
`TITLE`, …), and 20 driver pictures carry 185 (`DRIVER0`, spare = 559 = 4 + 185 × 3).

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

## What is *not* decoded

The six header words at `+0x04..+0x0F`.  The drawer reads `+0x04` and `+0x06` (both `0` for the
full-screen images), so they are *something* the blitter uses — an origin or a hotspot — but their
meaning is unproved: 444 of the 886 files have a `+0x04` larger than their own width and 576 a `+0x06`
larger than their height, which rules out "screen X/Y".  `+0x08..+0x0F` were never seen read.  They
are exposed verbatim as `SpriteFile.HeaderWords` so nothing is lost; the palette index and the
geometry are complete without them.

`.ST0`, `.ST1`, `.ST2` (the `EZ03`/`EZ04` IFF-like chunks) and `.ART` stay open for the next slice.

## Reader

`SpriteFile` in [SpriteFile.cs](../../Slipstream%205000/Assets/Scripts/Content/SpriteFile.cs):

```csharp
var sprite = SpriteFile.Parse(bytes, "GREMLOGO.SPR").Value;
sprite.Width, sprite.Height      // 320, 200
sprite.Indices                   // 64000 bytes, row-major from the top
sprite.IndexAt(x, y)             // bounds-checked
sprite.Palette                   // the embedded palette, or null
sprite.HeaderWords               // the six words at +0x04..+0x0F
sprite.ToRgb(fallbackPalette)    // 8-bit RGB for a preview; 6-bit VGA components scaled as the DAC does
```

Error codes: `TooShort` (no 16-byte header), `BadHeader` (a zero or > 1024 dimension), `SizeMismatch`
(the pixels do not fit, or the trailing block's own count does not account for the remaining bytes).

## The Unity side

Implemented with the ship machinery ([asset-pipeline.md](../asset-pipeline.md)):
`SpriteTexture.Build` turns `Indices` into an RGBA32 `Texture2D` (rows flipped to Unity's origin,
`FilterMode.Point`, no mipmaps, clamp), `SpriteHydrator` assigns it to a uGUI `RawImage.texture` or a
`SpriteRenderer.sprite` from the content id, `ContentBaker` writes the screens to
`Assets/Generated/Sprites/<id>.asset`, and the folder-prefix build strip removes that reference.
`31_UiPreview.unity` is a normal Canvas (Screen Space Overlay, 320×200 reference) holding the logo.

Evidence, from `Player.log` of a build whose strip removed the baked texture:

```
SpriteHydrator: GREMLOGO.SPR -> 320x200 RawImage texture (own palette)
```

Transparency is not modelled yet: no transparent index is proved by the traced blitter, so every
baked pixel is opaque.  That matters as soon as a sprite is drawn *over* another one, and it is the
first thing the `.ST0`/`.ART` slice has to settle.
