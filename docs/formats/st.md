# `.ST0`, `.ST1`, `.ST2` — the localised UI string tables (52 screens × 3 languages)

The Tier B plan expected images here (`.ST0` alongside `.SPR` as "screens and billboards").  They are
**text**: the menus' vocabulary, once per language.

| extension | language |
|---|---|
| `.ST0` | English |
| `.ST1` | French |
| `.ST2` | German |

52 screens each (`MAINMENU`, `GARAGE`, `CONTROLS`, `VIEWCAR`, `2PLAYER`, the ten track cards
`NORMENU`-style triplets `*IN1`/`*INT`/`*PREV`, the results and pause screens, …), 156 entries, **1161 strings**,
93 KB in total.

Status: **decoded and proved 2026-12-07**.

**Port status (2026-12-17):** `Localisation` (`Slipstream.Game`) maps the configuration's language word
(`[0x492E8]`, 0 English / 1 French / 2 German) to `<stem>.st<n>` and reads a table/tag for every
screen.  `ConfigurationSettings.Changed` makes live changes reach every implemented front-end screen:
the start and race-type menus (`mainmenu`), the vehicle showroom and View panel (`ch_team`, `viewcar`),
the Choose Track title (`chtrack`), the garage rows and grid cancels (`garage`) and the Configuration
panels (`config`, `general`).  `TmpFontHydrator` rewrites any scene-authored `.st0` preview binding to
the current language before it reads.  Still the original's own limits: track names in `CHTRACK`,
weapon/turbo names and the garage panel's English words are not `.ST` content and stay as authored.

`docs/formats/mainmenu.md`'s sixth main-menu row is the port's **Quit Game** (`MenuArt.QuitGameTag`): the label is not in the original `MAINMENU.ST` tables and is supplied in the three languages by `MenuArt.QuitGameLabels`; confirming it calls `Application.Quit`.

**Not implemented:** the four link tables (`2PLAYER`, `LINKSET`, `CONNECT`, `WAITING`) belong to
the serial/modem/network screens the port omits, and `CWL` is the "Enter Code" screen (also not
built, see [mainmenu.md](./mainmenu.md)).  `DETAIL.ST<n>` supplies the title and Ok of the port's
Detail panel (its Resolution and Reflections rows use the port's own three-language strings); its
six original graphics rows are not implemented.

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
background plus a set of labelled positions.  The positions are **not** in `.ART` after all - the
eleven `.ART` entries are ship assemblies (below, [art.md](./art.md)) - so where each tag's text is
placed is still open (the front-end screen family `0x4E000`..`0x4EFFF` is the one group step 5 never
opened).  The glyphs come from `.FNT` ([fnt.md](./fnt.md)); with those two, a `Canvas` can be authored
with `Text` on the sprites and switched by loading another `.ST` entry, exactly like the original.

## `.ART` — decoded, [art.md](./art.md)

The eleven entries are **model assemblies**, not artwork: a 0x58-byte header and a tree of fixed
`0x1CC`-byte nodes.  Each node has a `char[4]` tag stored back to front (`niam` = `main`), the first
sub-part at `+0x04` and the next one at the same level at `+0x08`, a class word, a position, two
8-slot banks of 12-byte `.SHP` names, two 4-slot banks of names *with* a position, and a tail of
`{char tag[4]; i32 x, y, z}` mount records.  Proved by the loader (`FUN_00011FCC` load,
`FUN_00011808` record build, `FUN_000120AC` release, all three over these offsets), by the node
sizes tiling all eleven entries exactly to EOF, by all 253 names resolving to archive entries, and by
the eleven in-RAM copies in an attract race (0 differing bytes, `RACER0` at `0x8BEC18`).

