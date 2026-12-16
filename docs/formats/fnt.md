# `.FNT` — the bitmap fonts (18 entries, 0xE46..0x7444)

Each `.FNT` is one font: a header, a per-character table of `{ record offset, advance }`, and the
glyph bitmaps.  One byte is one pixel — the glyphs are **8-bit indexed**, not 1-bit masks, which is
why the shaded fonts can draw anti-aliased-looking edges and why the same font can be blitted flat in
any colour.

Status: **decoded and proved 2026-12-07**.

## Layout

| offset | size | field |
|---|---|---|
| `+0x00` | 4 | `"FONT"` |
| `+0x04` | `u16` | **cell width** in bytes per row = pixels (6 … 30) |
| `+0x06` | `u16` | **cell height** in rows (6 … 23) |
| `+0x08` | `u8` | **first character code** |
| `+0x09` | `u8` | **last character code** |
| `+0x0A` | `u16` | **character-table offset**, relative to the font (`0x0E` in all 18) |
| `+0x0C` | `u16` | reserved, `0` in all 18 |
| `+0x0E` | N × 4 | `{ u16 record offset, u16 pen advance }` per character |
| `0x0E + 4N` | N × w × h | the glyph bitmaps, row-major, top row first |

`N = last - first + 1` and each record's `offset` is `0x0E + 4N + i·w·h` — the records are
consecutive, so the table is a lookup by *character code*, not by index:

```
SMALL.FNT (0x1EC2 bytes): "FONT" | 7 | 8 | 0x18 | 0x9A | 0x000E | 0
  131 entries: ' ' is table[0x20-0x18=8], 'A' is table[65-24=41] = { 0x0B12, 6 }
  glyphs start at 0x0E + 4·131 = 0x21A, 56 bytes each
```

Note that `0x18` (24) is **not** ASCII 32 in `SMALL`: the font covers `\x18`-`\x9A` and its first
eight table entries belong to control codes.  `SPD` is the extreme case - 12 entries, `0x30`-`0x3B`,
digits and colon only.

## What the bytes mean

* A glyph byte of `0` is **transparent**: the blitter does not store it, so the background shows
  through.
* Any other byte is a **palette index** and is written as-is by the plain blitter.  `SMALL` uses the
  single index `0xFE`; `SMALLEST`, `SHADE`, `SHADE1`, `VIEWDESC` and `GARWEAP` store several indices
  per glyph (a shaded edge).  The variant blitter writes one colour instead of the stored byte, which
  is how the same glyph is drawn white on one screen and green on another.
* The **advance** in the table is how far the pen moves after the glyph; the cell width is only the
  storage width.  Glyphs are proportional: `MENUFONT` advances 11 for `O`, 5 for `l`, 7 for a space.

## The proof

The loader keeps the entry **verbatim** (no patching: the copy of `SMALL` at `0x831164` in a menu
dump is byte-identical to `SMALL.FNT`), and the blitter is the reference:

* `FUN_00032a14` reads `+4` (bytes per row), `+6` (rows), `+8`/`+9` (the character range) and
  `+0x0A` (the table), takes `entry = table + 4·(c - first)`, then copies `width·height` bytes,
  skipping the zero ones, into `rowptr[y] + x` (the row-pointer table at `0x2AF70`, row stride
  `[0x2B290]` = 320) and advances `x` by the entry's second word.  `FUN_00032b94` is the same
  routine with the colour patched into its own code at `0x32C5A`.
* `GUEST_WATCH_READ=888acc:7268` over `MENUFONT` while the main menu is up logs exactly this pattern:
  `+4`, `+6`, `+8`, `+9`, `+0x0A`, then the *advance* word of `O`, `n`, `e` …, then a run of 234
  consecutive glyph bytes (13 × 18) per character.  The run starts are
  `0x2CF0 0x4946 0x410C 0x01FA 0x2DDA 0x4772 0x3D64 0x5354 0x410C 0x4CEE` — which is the reader's
  own offsets for **"One Player"**, the main menu's first entry, in order.  That is the acceptance
  test: a known string, the offsets and positions the decode predicts.
* The structural rule is exact on **all 18** entries: table at `0x0E`, reserved word `0`, records
  consecutive from `0x0E + 4N`, and `length = 0x0E + 4N + N·w·h` with nothing left over.
* The letters come out as letters.  `SMALL` `'A'` (7 wide, 8 tall, advance 6):

  ```
  .......
  .###...
  #...#..
  #####..
  #...#..
  #...#..
  #...#..
  .......
  ```

  Column-major, bit-per-pixel, mirrored or inverted readings do not produce a letter for `'A'`,
  `'B'`, `'O'`, `'R'`, `'k'` or `'m'`; this one does, for all eight probed.

Reproduce it (from the repository root):

```powershell
cd build32
$env:SLIP_RES='..\res\game'
$env:SLIP_PRESS='400000:1c:100000,600000:39:100000,800000:1c:100000'
$env:GUEST_WATCH_READ='888acc:7268'      # MENUFONT, as loaded at the main menu
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 9000000 2>&1 | Select-String 'watch:'
```

The font addresses are heap addresses; the dump that locates them for a given poll is
`--dump-mem 0:4000000:ram.bin` plus a scan for `"FONT"` headers (`width` 6…30, `height` 6…23).

## The catalogue

Only three usages are *measured* (they appear in the watch logs): `MENUFONT` draws the main-menu
entries, and `SMALL`/`SMALLEST` are the small labels the same screens use.  The rest are catalogued by
their cell and range alone - the names are the archive's, and they are not a claim.

| font | cell (w×h) | chars | size | note |
|---|---|---|---|---|
| `SMALL` | 7×8 | `\x18`..`\x9A` | 0x1EC2 | measured: HUD/menu labels; ink `0xFE` |
| `SMALLEST` | 6×6 | 32..122 | 0x0E46 | measured: smallest labels; shaded indices |
| `SHADE` / `SHADE1` | 6×9 | 32..156 / 32..126 | 0x1C60 / 0x1594 | shaded (multi-index) text |
| `VIEWDESC` | 6×9 | 32..154 | 0x1BEC | shaded |
| `GARWEAP` | 6×6 | 32..122 | 0x0E46 | shaded |
| `MENUFONT` | 18×13 | 32..154 | 0x7268 | measured: the main-menu entries |
| `CNFFONT` | 18×13 | 32..156 | 0x7444 | |
| `BESTDRV` | 18×13 | 32..126 | 0x5860 | |
| `STARFONT` | 18×12 | 32..153 | 0x68E6 | |
| `TEAMFONT` | 10×8 | 32..90 | 0x136A | |
| `RESULTS`, `RESULTSA`, `RESULTSB` | 12×11 | 32..126 | 0x3286 | |
| `RESULTSC`, `RESULTSD` | 14×12 | 32..126 | 0x3FE2 | |
| `TIME` | 23×7 | 32..122 | 0x3AB5 | wide and short |
| `SPD` | 30×15 | 48..59 | 0x1556 | digits and `:` only |

## Reader

`FontFile` in [FontFile.cs](../../Slipstream%205000/Assets/Scripts/Content/FontFile.cs):

```csharp
var font = FontFile.Parse(bytes, "MENUFONT.FNT").Value;
font.Width, font.Height          // 18, 13
font.FirstChar, font.LastChar    // 32, 154
font.Contains('A')               // true
font.Advance('O')                // 11
font.GlyphOffset('O')            // 0x2CF0 - where the blitter reads
font.Glyph('O')                  // 234 palette indices, row-major
font.PixelAt('O', 0, 0)          // the top-left pixel
font.Measure("One Player")       // 90
```

`ContentError.TooShort / BadHeader / SizeMismatch / BadFormat` name every way an entry can be wrong
(magic, cell size, an empty character range, a table that points into the header, a length that
disagrees with the count, and a record offset that breaks the consecutive-run rule - that one reports
the glyph index).  `tools/contenttests` (`FontTests`) covers the whole archive, the "One Player"
offset sequence, the letter shapes and the rejections.

`ContentError.BadFormat` failures carry the glyph index in `EntryIndex`, so a broken font names the
record, not just the file.

## Next

`.FNT` is what the `.ST` text needed, and it is in place: `TmpFontBuilder` turns the decode into a
complete TextMeshPro *bitmap* font asset (one glyph per character code, the cell as the rect, the
table's advance, an RGBA atlas on a fixed 16-cell grid with a transparent border per cell, the atlas as
a sub-asset), so `Assets/Generated/Fonts/<id>.asset` goes on a `TextMeshProUGUI` like any imported
font - it previews, lays out and takes every TMP setting in the Editor.  `TmpFontHydrator` adds the
`.ST` string, and the build strip removes the font with the same rule as the sprite, so the player
rebuilds table and atlas from the user's entry at first run (`docs/asset-pipeline.md` sections 4-6).
The next decoder is `.GDV` for the cutscenes ([../video.md](../video.md)).

One detail worth keeping, and it corrects an earlier reading: the byte is **not** a coverage mask, it is a
palette index.  The blitter's inner loop at `0x32A92` loads the source byte and stores *that byte* into
the framebuffer (`MEMW8(pixel, glyphByte)`), so the letter is a run of palette indices - the original
menu text is a white face (`0xA5`), a grey anti-aliasing ramp (`0x69`, `0x68`, `0x66`, `0x65`, `0x62`)
and a coloured drop shadow (`0x88`, `0x5B`, `0x5D`, `0x47`) painted into the cell.  Measured against
the original: at poll 16 000 000 the mode 13h page of the main menu holds exactly those indices, and
through `MAINMENU.SPR`'s palette they are (252,252,252) for the face, (100,100,156) for the shadow and
(164,176,228) for the highlight.  Two screens share at most 95 of 768 palette components, so the same
font is a different colour on every screen - which is why `FontPaletteTable` names the screen a font's
indices were authored against (`menufont.fnt` -> `mainmenu.spr`) and both the bake and the player
resolve through it.  A font with no entry, or one whose cells hold a single value, still bakes as white
ink.

TMP cannot show those colours out of the box: its bitmap shader keeps only the atlas *alpha*
(`fixed4(color.rgb, color.a * tex.a)`), so the atlas must carry the colours and the material needs
`Slipstream/TMP Bitmap Palette`, the same shader with `tex.rgb * vertexColour` in the fragment (it lives
in a `Resources` folder because the material that would reference it is stripped).  An ink-only font
(the vehicle screen's `solidInk` labels: a white mask the label's tint colours) uses that same shader
with a palette-less atlas - TMP's stock `TextMeshPro/Mobile/Bitmap` is referenced by no packed asset
and is stripped from a player build, which left those labels in TMP's default font there.
`TmpFontTests` pins both parts: every ink pixel of `'O'` equals the palette colour of its index, and the
border TMP samples stays transparent.

The second detail is TMP's, and it bit the first render: the bitmap shader declares no `_Padding`
property, so `ShaderUtilities.GetPadding` returns **1** and TMP draws - and samples - every glyph
rect one pixel wider on every side.  An atlas of tightly packed cells therefore samples the
neighbour's first column (the visible symptom was a stray mark after the last letter).  The cells are
laid out with a one-texel transparent border for that reason, and `TmpFontTests` pins both the border
and the cell contents.

The code has one unsupported step, stated here because it is the kind of thing that breaks on a TMP
upgrade: `m_GlyphTable`, `m_CharacterTable`, `m_AtlasWidth`, `m_AtlasHeight`, `m_AtlasPadding`,
`m_AtlasRenderMode` and `m_Version` are `internal`, so `TmpFontBuilder` fills them by reflection, and
`m_Version` must be `"1.1.0"` or TMP takes its legacy upgrade path (which needs a font file and NREs
without one).  Everything else - `atlasTextures`, `faceInfo`, `material`, `ReadFontAssetDefinition` -
is public API, and `TmpFontTests` proves the result on the real archive.
