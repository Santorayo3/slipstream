# `.ST0`, `.ST1`, `.ST2` — the localised UI string tables (52 screens × 3 languages)

The Tier B plan expected images here (`.ST0` alongside `.SPR` as "screens and billboards").  They are
**text**: the menus' vocabulary, once per language.

| extension | language |
|---|---|
| `.ST0` | English |
| `.ST1` | French |
| `.ST2` | German |

52 screens each (`MAINMENU`, `GARAGE`, `CONTROLS`, `VIEWCAR`, `2PLAYER`, the ten track cards
`NORMENU`-style triplets `*IN1`/`*INT`/`*PREV`, the results and pause screens, …), 156 entries,
1161 + 468 strings, 93 KB in total.

Status: **decoded and proved 2026-12-07**.

## Layout

An entry is a chain of chunks, each one a key/value pair, closed by a four-byte terminator:

| field | size | meaning |
|---|---|---|
| tag | 4 | the key the code looks the string up by, printable ASCII (`MOD1`, `TITL`, `BUT1`, `CANC`) |
| length | `u16` | payload length **including** the terminating NUL |
| text | `length` | CP437 characters, NUL-terminated |
| … | | repeat |
| terminator | 4 | `FF FF FF FF` — the end marker, not a byte count |

```
2PLAYER.ST1 (French, 117 bytes):
  42 41 55 44 0e 00 "Taux de baud:" 00
  50 4f 52 54 06 00 "Port:" 00
  4d 4f 44 30 0a 00 "Un joueur" 00
  4d 4f 44 31 0d 00 90 "cran divis" 82 00      <- "Écran divisé" in CP437
  ...
  ff ff ff ff
```

The text is **CP437** (the DOS code page), not UTF-8: `0x90` is `É`, `0x82` is `é`, `0x81` is `ü`.
[Cp437.cs](../../Slipstream%205000/Assets/Scripts/Content/Cp437.cs) decodes it with a built-in table
instead of `Encoding.GetEncoding(437)`, because only the host can register the code-page provider and
the same text has to come out in the Editor and in a player build.

## What is proved

1. **The chain is exact in all 156 entries.**  Every chunk header fits, every payload ends in NUL, the
   chunks tile the entry, and the last four bytes are `FF FF FF FF` — no slack, no padding, no file
   that needs a special case.
2. **The three languages cover the same keys.**  For each of the 52 screens, `.ST0`, `.ST1` and `.ST2`
   have identical tag sets, so a language switch is a lookup rather than a rebuild.  (`LINKSET` is the
   degenerate case: 90 bytes, the same three strings in all three files.)
3. **The text decodes to the expected words.**  `2PLAYER`: `MOD1` is `Split-Screen` / `Écran divisé` /
   `Geteilter Bildschirm`, `MOD0` is `One Player` / `Un joueur` / `Ein Spieler`.  The first of those
   French strings is what pins the code page: the raw bytes are `90 63 72 61 6e 20 64 69 76 69 82`.
4. **The vocabulary is the UI's.**  321 distinct tags over the whole set, led by `TITL` (33 uses),
   `BUT1`/`BUT2` (the menu buttons), `OFF0`/`OFF1`, `CAT1`–`CAT4`, `OPT1`/`OPT3`, `CANC`.

`tools/contenttests` (`StringTableTests`) replays all of it: the chain over the archive, the tag-set
invariant, the CP437 strings, and the rejections (`BadTrailer`, `BadHeader`, `BadFormat`,
`SizeMismatch`, `TooShort`, `DuplicateName`).

## Reader

`StringTableFile` in [StringTableFile.cs](../../Slipstream%205000/Assets/Scripts/Content/StringTableFile.cs):

```csharp
var table = StringTableFile.Parse(bytes, "2PLAYER.ST1").Value;
table.Count            // 7
table.Entries          // StringTableEntry { Tag, Text, Offset, Bytes }
table.Get("MOD1")      // "Écran divisé"; null when the key is not there
table.TryGet("MOD1", out string text)
```

`Cp437.Decode(bytes, offset, count)` is public because `.FNT` and the credits text will need the same
code page.

## What this unlocks, and what it needs

With `.SPR` (the backgrounds) and these tables, the front end is data-complete: a screen is a
background plus a set of labelled positions.  The positions come from `.ART` (see below) and the glyphs
from `.FNT`, which is the next decoder — then a `Canvas` can be authored with `Text` on the sprites and
switched by loading another `.ST` entry, exactly like the original.

## `.ART` — still open (and not artwork)

11 entries (`RACER0`–`RACER9`, `DRONE`), 0x228–0x1848.  The header is understood:

| offset | size | meaning |
|---|---|---|
| `+0x00` | `u32` | `0x12` in every file (a count or a version — not settled) |
| `+0x04` | 6 × `i32` | minimum and maximum x, y, z of the model (e.g. `DRONE` is ±5632, ±1792, ±5632) |
| `+0x1C` | `u32` | the entry's own length (`DRONE`: 0x228) |

After that come `.SHP` names with three `i32` offsets each — `Drone.ShP`, `DrFrg00.ShP` …
`DrFrg53.ShP` in `DRONE.ART`, each with a position — i.e. an **assembly/part table**, not an image.
The record framing is not yet pinned down (the names are fixed-width, the count `0x12` does not equal
the number of names), so nothing here is claimed beyond the header.
