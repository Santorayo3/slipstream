# The track verifier: every panel's material and texture against the original

**Status: implemented 2026-12-15.**  `Slipstream > Track verifier` (Editor window,
[TrackVerifierWindow.cs](../../Slipstream%205000/Assets/Scripts/Editor/TrackVerifierWindow.cs)) runs
`TrackMeshVerifier` over one track or all ten and writes a report plus the complete per-panel table.

The verifier answers one question for every polygon of a track: *does the mesh the runtime
`TrackMeshHydrator` builds give this panel the material, the texture and the fill path the original
game's code gives it?*  A false positive costs a look; a false negative would hide a wrong texture, so
**every panel that is not proven OK is listed in a finding** — including cases whose rule has not been
decoded yet, which are listed as `Uncertain` with the code site to read next.

## What is compared

The expected side is `OriginalTrackRules` ([OriginalTrackRules.cs](../../Slipstream%205000/Assets/Scripts/Content/OriginalTrackRules.cs)),
an independent reading of the raw `.TRC`/`.MAT` bytes that follows the original's code:

| original site | rule |
| --- | --- |
| `FUN_0003948C` (0x394B8), `FUN_0003872C` (0x38736) | the draw gate: list A (`box+0x04`) skips `flags & 0x05`, list B (`box+0x06`) skips `flags & 0x15` |
| `FUN_00038B9F` / `FUN_00038C03` / `FUN_0001A024` | the panel's `+0x0A` word is a key into the `.TRC` name table (15 bits, first record with that key); the record's 16-byte name is looked up in the `.MAT` table by uppercase space-padded name; a failed lookup sets bit 15 and the walker uses material 0 (`TEST DX,0x8000` at 0x394C7 / 0x3873B) |
| `FUN_0003948C` at 0x39503, `FUN_0003872C` at 0x38778 | a wide panel (kind bit 15) whose material has a texture handle at the current detail level is blitted as that sprite (`FUN_0001A342` -> `FUN_00019E0D`); otherwise — flat panel, or wide panel whose texture did not resolve — it takes the `+0x09` fill-mode path (`FUN_0003F2C8`, mode 0 = `FUN_00019DD8` shaded ramp fill) |
| `FUN_0001E2F3` | the `.MAT` texture field (12 bytes at record `+0x22`) is resolved once into **four LOD slots** at runtime `+0x40..+0x4C`: an exact name fills all four; `prefix*.ext` (the `*` must be followed by NUL or `.`, 0x1E365) tries `prefix0.ext`..`prefix3.ext`, each found member filling its own and every higher slot, and the exact `prefix.ext` fills whatever is left empty |
| `FUN_000350C7` / `[0x33CCA]` | the detail word 0..3 ("Very Low" .. "High", initialised to **3** at `0x492F2`) selects the slot at draw time (`FUN_0001A342`: `[mat + 0x40 + 4*detail]`) |

Because the default detail word is 3 and the port draws the highest detail elsewhere
(`ShipAssemblyBuilder.HighestDetail`), the verifier expects **detail 3 ("High")**.  A family whose
only member is at a lower digit resolves to that member through the slot rule; a family with several
members is reported in the material table as LOD-dependent.

The actual side is the runtime build a race uses:

* the temp `TrackMeshHydrator` builds the track through `TrackMeshBuilder.Build` and
  `TrackMaterialBuilder.Build` (the hydrator's own `ResolveTexture`, i.e. `TextureFamily.Resolve`);
* every `TrackPanelInstance` is matched to the expected panel by `(slot offset, panel index)` (panel
  index = list A then list B, the walker's order); `CornerSources` and the mesh submeshes say how many
  vertices the panel emitted and which submesh/group it landed in;
* per path the verifier checks:
  * **Texture** — exactly one submesh for the panel, its group's `TextureId` equals the original's
    detail-3 slot, `MaterialIndex` and material name equal the `.MAT` record, the panel emitted
    exactly its own corner count, and (Editor) the built Material uses
    `Slipstream/PaletteTexturedLit`, has a `_MainTex` whose size equals the archive `.SPR` and whose
    name names that sprite;
  * **Flat fill** (mode 0) — one flat submesh, no `TextureId`, the record's ramp `ShadeBase..ShadeGreen`
    on the group and on the built Material (`Slipstream/PaletteLit`, `_PaletteIndex`, `_PaletteTop`,
    `_UseShadeRamp`, non-null palette LUT), the panel's own corner count, and the walker's procedural
    noise fill when the material's `shift` is non-zero: `group.NoiseMask` and the built Material's
    `_NoiseMask` must both equal `(1 << shift) - 1` (`ProceduralNoiseFill`).  This also runs for a low
    mode's body group; high-mode pass groups (`IsShadedFill == false`) expect mask 0;
  * **Brightness** (`WrongBrightness`) — the slot's `+0x20` light flag (`FUN_00039ACA`/`FUN_00039427`),
    the material's four factors and the panel's normal (`FUN_0001C4B6`/`FUN_0001CCE9`) give a flat-fill
    shade and a diffuse shade (0..0x4000); `TrackMeshBuilder` bakes both into `TEXCOORD3` (`mesh.uv4.x/y`),
    and every corner of a drawn flat/mode panel is compared against the raw `.TRD`/`.TRC`/`.MAT`-derived
    expected pair.  The verifier also requires the group's `UsesFlatFillShade` (body/low span vs high
    pass), the Material's `_UseBakedShade` = 1, its `_FlatShadeSource` to match and `_PaletteBelow` /
    `group.PaletteBelow` to equal the record's B byte (+0x12).  This is what catches a constant mode
    shade such as 0x1000 or a missing slot light;
  * **Fill mode** (`+0x09 != 0`) — whether the port has a table (`TrackPatternTable.For`,
    `TrackLightTable.For`); the expected vertex count (`block + body` for patterns, `corners + quads`
    for lights) against the emitted count, which also catches a mode that was skipped; the allowed
    material set (panel record + the pattern's named pass materials — `SDYellow` border, `SDRoadLine`
    in mode 0x90, falling back to record 0 when the .MAT lacks a named record, as `FUN_0003F15C`'s
    globals do — or the named light record); the ramp of every flat group involved; no unexpected
    texture;
  * every drawn panel is expected to exist in the port's mesh, every skipped panel not to, and the
    parsed `TrackGeometry` panel fields (kind, flags, `+0x09`, remapped material, offset, list) are
    cross-checked against the raw walk.

## The report

`TrackVerifierWindow.Verify(trackId, outputDirectory)` writes two files (default directory
`<repo>/build32/track-verify`, which is git-ignored):

* `<TRACK>.md` — summary, **Findings** (grouped, each with the affected panels, the original rule and
  the next code site), the **Materials** table (texture field, all four LOD slots, archive members,
  port texture(s), panel counts, notes such as LOD dependence or missing archive entry);
* `<TRACK>.panels.tsv` — the complete table of every panel in every placed box, including skipped
  ones: slot/box/panel identity, `.TRC` offset, kind, flags, `+0x09`, wide, raw material word and key,
  expected path/texture, port submesh count/material/texture/vertex count, status and finding ids.

Finding categories: `WrongMaterial`, `WrongTexture`, `MissingTexture`, `UnexpectedTexture`,
`MissingSourceTexture`, `WrongMaterialRamp`, `BadBuiltMaterial`, `SpriteUnreadable`,
`FillModeNotImplemented`, `FillModeNotApplied`, `FillModeCornerMismatch`, `ProceduralNoiseFill`,
`MissingAuxiliaryMaterial`, `PanelNotDrawn`, `PanelDrawnButGateSkips`, `ExtraPanel`,
`ParserMismatch`, `MaterialFieldMismatch`, `OriginalRulesProblem`, `Unverified`.
`Issue` means the port's output differs from the original's rule; `Uncertain` means the rule or the
data needs a look (it is still listed, so nothing is silently passed).

## How to run

```powershell
# Editor window: Slipstream > Track verifier (track 8 is LONDON), "Verify track" / "Verify all ten tracks"
# or headless (Verify(id) writes to the default <repo>/build32/track-verify):
$proj = "E:\Meine Programme\Unity\Projects\slipstream\Slipstream 5000"
unity command script eval --project-path $proj --code 'Slipstream.Editor.TrackVerifierWindow.Verify(8)'
```

`Verify(id, dir)` returns the summary string and writes the two files; a null/empty directory uses
`<repo>/build32/track-verify` (the `unity` CLI's `--code` splits on whitespace, so pass a custom
directory through a `--file` script or the Editor window, not as a quoted argument).

## What it found on the shipped tracks (2026-12-15)

| track | result |
| --- | --- |
| NORWAY | **WrongTexture**: material 15 `Water TRRF` (`nrriv*.spr`) resolves to `nrriv23.spr` instead of the detail-3 member `NRRIV3.SPR` (46 panels) — `TextureFamily.Resolve` matches the prefix loosely (any entry starting `NRRIV`), the original tries only `nrriv0..3.spr` and `nrriv.spr` |
| CAN | **WrongTexture**: material 47 `TRNCDarkBank` (`canbkd*.spr`) resolves to `canbkd2.spr` instead of `CANBKD3.SPR` (2 panels; the two pictures differ in 204 bytes) |
| LONDON | **FillModeNotImplemented (fixed)**: modes `0x90` (material 39 `TrackFloor1`, 25 panels, `FUN_0004147E`) and `0x91`/`0x92`/`0x93` (material 33 `SDCage`, 22 panels, `FUN_00041690`/`FUN_000416FA`/`FUN_00041756`) were not transcribed — the port drew plain fills.  2026-12-15: transcribed (`TrackPatternTable.Mode90`/`Mode91`/`Mode92`/`Mode93`, `SDRoadLine` second material and pass ramp step in `TrackMeshBuilder`); the London report now has **0 issue findings** |
| LONDON | **MissingSourceTexture (Uncertain)**: materials 28 `Building 4` (`lontw4.spr`) and 29 `building 3` (`lontw3.spr`) name archive entries that do not exist; the archive holds `LONTW43.SPR` / `LONTW32.SPR` (the data appears to be missing the family `*`).  The original's loader resolves no slot either, so both sides draw flat; left original-faithful for a decision |
| LONDON, HAWAII×3, TOKYO, CAVE×2, AMAZON×20, NEWYORK×13 | **PanelNotDrawn (Uncertain)**: panels with material `Dummy` whose flags pass the original's gate are dropped by `TrackMeshBuilder.IsDrawn`'s extra name gate; that gate is not in the original's walker (`FUN_0003948C`/`FUN_0003872C`).  Check `FUN_000193FF` / a running-game view before deciding |
| HAWAII | material 28 `HawRock1` (`hawrock*.spr`) names a texture absent from the archive, but no panel of the placed boxes uses the record (so it is not reported; unused materials are skipped) |
| all ten tracks (2026-12-15) | **ProceduralNoiseFill**: flat panels of materials with a non-zero `shift` are drawn with the original's procedural noise (fill mode 4, `FUN_000312D4`, mask `(1 << shift) - 1`) — LONDON `ground` 12 panels (shift 2), TOKYO `Pavement` 93 (shift 1), EGYPT `stone` 36 (shift 2), LONDON `Branch Wall` 23, CAN `TrackOuter1`/`DamSide`, HAWAII `Concrete`/`TrackOuter1`, CAVE `Rough Wall`, TOKYO `GS Side` and others (the material table notes the shift/mask).  Port fixed (`TrackMeshGroup.NoiseMask` → `PaletteLit._NoiseMask`), verifier checks it on all ten tracks, 0 issues |
| others | CHICAGO, EGYPT: 0 findings; 561 / 730 drawn panels proven OK |

## What it does not cover

* the `.SHP` scenery objects (`TrackSceneryObjectBuilder`) — the pass covers the `.TRC` box panels;
* view-dependent culling (`FUN_000193FF`), visibility masks (`TrackVisibility`), fog and animation;
* the internal geometry of an implemented fill mode (only that the mode's table exists, the vertex
  count matches and the material/texture are right) — the per-mode tables are pinned by
  `TrackMeshTests`;
* the effect of the four `.MAT` lighting factor words on a textured panel (still open in
  [formats/trc-geometry.md](./formats/trc-geometry.md)).
