# The asset pipeline: baked in the Editor, stripped from the build, rehydrated at runtime

The project must *feel* like a normal Unity project: a `Mesh` you can select on a `MeshFilter` and
move, a `Material` you can tune in the Inspector, a `Sprite` on an `Image` inside a real `Canvas`, a
prefab you drop into a scene.  At the same time the player may not contain a single byte of the
original data ([unity-plan.md](./unity-plan.md) §3.4) and the build audit is a test, not a promise
(§3.5).  This document is how both hold at once.

Status: **ships and sprites verified end to end 2026-12-07** - baked, stripped (692 packed assets,
0 from `Assets/Generated/` over the six build scenes), and rehydrated in a player build: the ship logs `RACER0.SHP -> 866
vertices, 9 material slots` and the Canvas logs `GREMLOGO.SPR -> 320x200 RawImage texture`, with the
same palette indices the Editor shows.  The `.ST0`/`.ST1`/`.ST2`/`.ART` screens and the fonts arrive
with their decoders ([tier-b-plan.md](./formats/tier-b-plan.md)).

## 1. The rule that shapes everything

No original, and no *converted* copy of an original, is committed or shipped.  A baked `Mesh` is
converted original data exactly like a copied `.RES`, so it can never be added to the repository or
pulled into a build.  What it *can* be is a local, regenerable derivative — the same arrangement a
normal project uses for lightmaps, navmeshes or imported `.fbx`: produced on the machine that has the
source, ignored by version control.

* baked assets live in **`Assets/Generated/`**, which is git-ignored;
* the baker is one command and reproducible;
* every reference is stable without the binaries (section 3).

## 2. Three states of the same object

| state | lives in | produced by | what the serialised data holds |
|---|---|---|---|
| **authored** | `Assets/Generated/…` (this machine) | `ContentBaker` from the extracted cache | a real object reference (`Mesh`, `Material`, `Sprite`, …) **and** the content id |
| **stripped** | the player's data | `ContentBuildStripper` per built scene, in memory | the content id only; the reference is `null` |
| **rehydrated** | the running game | the hydrator, from the archive the user supplied | the content id only, resolved at load |

The invariant that makes this trustworthy: **the Editor and the player run the same builder.** A
baked mesh is `ShpMeshBuilder.Build(ShpFile, MaterialFile, PaletteFile)` — the identical call the
runtime hydrator makes.  A difference between the two is a bug, never a tuning question, and it is
checked as state (vertex count, submesh count, bounds, per-group palette index), not as a picture.

## 3. Deterministic GUIDs — why committed scenes keep working

Every Unity reference is a GUID.  If a baked asset got the GUID Unity invents at import, a scene
committed with that reference would dangle on every other machine and on every re-bake.  So the baker
writes the GUID itself:

```
ContentId.Guid  =  first 16 bytes of SHA-256("slipstream:" + id), set to the v5 version/variant bits
GUID for asset =  the same derivation over a per-asset key, e.g. "norway.pal#RedMetal"
```

Recipe per asset: `AssetDatabase.CreateAsset` → rewrite the `guid:` line of its `.meta` →
`AssetDatabase.ImportAsset(path, ForceUpdate)`.  The GUID depends on the id and the asset's role
only — never on the machine, the archive path, or the bake order — so a bake on a second machine
reconnects every committed reference without a repair step.  Material and prefab keys add a role
suffix (`<paletteId>#<material name>`) because one `.MAT` record yields one material per palette.

Missing content is therefore a named, repairable state: a reference that does not resolve is reported
as `missing baked asset for racer0.shp - run Slipstream > Bake original content`, never as a pink
prefab.

## 4. What the baker writes

`Assets/Generated/` mirrors the ids, **one asset per file** (a sub-asset would need a deterministic
local file id as well; one asset per file keeps a reference equal to a single GUID):

| path | asset | built from |
|---|---|---|
| `Meshes/<id>.asset` | `Mesh`, one submesh per `.SHP` material name | `ShpMeshBuilder.Build` |
| `Palettes/<id>.asset` | 256×1 point-sampled palette texture | `PaletteFile.ToEightBitImage()` |
| `Materials/<paletteId>/<materialId>/<Name>.mat` | `PaletteLit` material with the LUT and `_PaletteIndex` | `MaterialFile` record → `ShpMeshBuilder.NearestPaletteIndex` |
| `Sprites/<id>.asset` | RGBA32 `Texture2D`, point-sampled, rows flipped to Unity's origin | `SpriteFile.ToRgb` through the sprite's own palette or a fallback `.PAL` |
| `Fonts/<id>.asset` | `BakedFont` (cell size, character range, the advance of every glyph) with the glyph atlas as a **sub-asset** | `BakedFont.FromFont` over `FontFile` |
| `Prefabs/<id>.prefab` | `MeshFilter` + `MeshRenderer` + `ShipMeshHydrator` (ids set) | the two above |
| `bake.json` | the manifest: every id, its asset GUIDs, the source archive hash, the counts | the run |

One bake of the current data writes **280 meshes, 10 palettes, 40 materials, 143 ship prefabs, 5
screens and 18 fonts** (the 320×200 images that carry their own palette: `BESTBACK`, `CONNECT`,
`GREMLOGO`, `MAINMENU`, `TITLE`; any other `.SPR` bakes through `ContentBaker.BakeSprite`).  A mesh
that no prefab uses is still a `Mesh` asset you can drop on a `MeshFilter`; only the prefabs come with
the material slots already wired.

The font is the one asset that carries a sub-asset, and deliberately: a text graphic needs both the
metrics (to lay out) and the atlas (to draw), and a scene must hold **one** reference so the strip
cannot remove half of a font.  `AssetDatabase.AddObjectToAsset` puts the texture inside the `.asset`,
so the single GUID derived from `<id>#font` covers both.

A material is palette-specific (the `_PaletteIndex` is resolved against one `.PAL`), which is why the
palette is part of its path and of its GUID key.  `bake.json` is what drift detection compares
against and what `BakeReport` reports on.

```
Slipstream > Bake original content…
unity command script eval --code 'Slipstream.Editor.ContentBaker.BakeAll();'
```

Baking needs the extracted cache from [unity-plan.md](./unity-plan.md) §3.4 (`Slipstream > Extract
original content…`); it never reads `res/game` directly and never writes outside `Assets/Generated/`.

## 5. The strip

`ContentBuildStripper` implements `IProcessSceneWithReport`.  For every scene the build packs it walks
each component's `SerializedObject` and nulls any object reference whose asset path starts with
`Assets/Generated/`.  It runs **in memory, during the build**, on the scene that is being serialised —
so the authored scene on disk keeps its references and a failed build can never leave the project
stripped.

Why this hook and not the alternatives:

* a second, stripped scene set breaks the "edit one scene" workflow and drifts;
* rewriting `EditorBuildSettings` from `IPreprocessBuildWithReport` is too late — the scene list is
  already in `BuildPlayerOptions`;
* rewriting the authored scenes on disk and restoring them in `IPostprocessBuildWithReport` risks the
  authoring data when the Editor dies mid-build.

The rule is a folder prefix rather than a per-type hook, so it covers meshes and materials today and
sprites, fonts and audio the day their bakes exist, without touching the stripper.

## 6. Rehydration at runtime

`ContentHydrator` already stores only the id (`racer0.shp`); `ShipMeshHydrator` rebuilds the mesh,
the LUT and the materials when `sharedMesh` is missing.  In the Editor the baked asset is present, so
the same component has nothing to do and the scene shows the real ship — which is the point of the
whole arrangement.

* **Play Mode** uses the baked assets by default (fast, no extraction).  A `RuntimePath` toggle on the
  hydrator (serialised `runtimePath`, settable from code) forces the shipping path so it can be
  exercised without building.
* **In the player** the reference is null and the hydrator fills it from `ContentRuntime`.
* A missing source, a bad id or a decode failure is reported with its name on the component and in the
  console; the baked asset is *not* a fallback in the player, because in the player there is none.

Two consequences that the first stripped player build made concrete:

* **The palette shader must be in the build on its own.** Materials are created at runtime with
  `Shader.Find("Slipstream/PaletteLit")`, and the baked materials that used to reference the shader are
  stripped — so Unity would drop it.  It therefore lives in
  `Assets/Scripts/Game/Rendering/Resources/PaletteLit.shader`: a `Resources` asset is always included,
  which is cheaper than touching `Project Settings > Graphics > Always Included Shaders` (that save
  rewrites `GraphicsSettings.asset`'s `serializedVersion`).  The first strip-then-run reported
  `ShipMeshHydrator: the Slipstream/PaletteLit shader is missing`; after the move the same build logs
  the full `RACER0.SHP -> 866 vertices, 9 material slots`.
* **A player without a settings asset still needs a source.** Nothing ships a `ContentSettings`
  (`Resources.Load` finds none) until the first-run setup exists, so `ContentPreview` falls back to an
  in-memory settings object when `SLIP_CONTENT_SOURCE` is set.  That is how the player probe (section
  7) opens the user's folder.
* **UI is the same machinery.**  `SceneBuilder.BuildUiPreview` writes `31_UiPreview.unity`: a plain
  `Canvas` (Screen Space Overlay, 320×200 reference) with a `RawImage` whose texture is the baked
  `Sprites/gremlogo.spr.asset`, plus a `SpriteHydrator` carrying the id.  In the Editor that is an
  ordinary Canvas you can move and resize; the strip nulls the texture and the hydrator rebuilds it
  (`SpriteRenderer` works the same way - the component checks for either).
* **Text is a graphic, not Text/TMP.**  `BitmapText` is a `MaskableGraphic` that emits one quad per
  glyph: the cell from `BakedFont.cellWidth/cellHeight`, the pen advanced by the `.FNT` table's own
  advance per character, the UV from the atlas grid, the colour from the graphic's tint.  It holds the
  id (`menufont.fnt`), the baked `BakedFont` and - optionally - a `.ST` entry plus tag, so the string is
  read from the localised table instead of being copied into the scene (`mainmenu.st0` / `OPT1` is
  "One Player").  In the Editor it lays out from the baked metrics with no content source open; the
  strip nulls the `BakedFont` and the player rebuilds the identical object from the user's `.FNT`
  through `BakedFont.FromFont`, the same call the bake makes.  `ForceRuntimePath` exercises that path
  in the Editor; the probe recorded `BitmapText: MENUFONT.FNT -> 288x104 atlas (123 glyphs)`.

## 7. Audit and tests

| check | kind | what it pins |
|---|---|---|
| build report | audit | the build packed nothing under `Assets/Generated/` (measured: **693 packed assets, 0 generated**, six scenes) |
| `tracked-generated` | audit | nothing under `Assets/Generated/` is tracked by git |
| bake → strip → rehydrate parity, mesh | EditMode test | the rehydrated mesh equals the baked one: vertex count, submesh count, bounds, per-group palette index (RACER0: 866 / 9) |
| bake → strip → rehydrate parity, sprite | EditMode test | the baked texture and `SpriteTexture.Build` over the same entry are pixel-for-pixel equal, and its GUID is `GuidFor("<id>#sprite")` |
| bake → strip → rehydrate parity, font | EditMode test | the baked `BakedFont` and `BakedFont.FromFont` over the same entry agree on cell size, range, **every advance** and every atlas pixel; the asset holds exactly two objects (font + atlas) under `GuidFor("<id>#font")` |
| text layout | EditMode test | "One Player" in `MENUFONT` makes ten quads, each one cell wide, the pen advancing by the table's advance (11 for `O`), and the UV is the atlas grid cell of that character |
| strip leaves the ids | EditMode test | a stripped scene still names every content id, loses the baked material, the baked `RawImage` texture **and** the baked font, and keeps a runtime-created material |
| player rehydration | manual probe, recorded | a build of the stripped ship scene logs `RACER0.SHP -> 866 vertices, 9 material slots (…REDMETAL x119 @119…)`; a build of the stripped UI scene logs `GREMLOGO.SPR -> 320x200 RawImage texture (own palette)`; the font path logs `BitmapText: MENUFONT.FNT -> 288x104 atlas (123 glyphs)` |
| fresh clone | EditMode test | the suites pass with no baked assets; the bake-dependent tests skip with their reason, like the `MATHS.BIN` oracle tests |

The parity tests are the load-bearing ones: they are the state equivalent of "it still looks the
same", and they are the only thing that may be called evidence here.

## 8. What a fresh clone looks like

`git clone` → open the Editor → the preview scenes show empty `MeshFilter`s and one warning per
missing baked asset → `Slipstream > Extract original content…` then `Slipstream > Bake original
content…` → the scenes show the ships.  Committed scenes, prefabs and canvases never need repair,
because every reference is derived from an id (section 3).

## 9. Order of work

1. **ships** — mesh, materials, palette LUT, prefab (done);
2. **sprites and UI** — `SpriteFile` + `SpriteTexture` + `SpriteHydrator`, a real `Canvas` with a
   `RawImage` in `31_UiPreview.unity` (done for `.SPR`); the `.ST0`/`.ST1`/`.ST2`/`.ART` screens need
   their decoders first;
3. **fonts** — `.FNT` → `BitmapText` (one quad per glyph, the `.ST` tag read at runtime), baked as a
   `BakedFont` with its atlas as a sub-asset (done); a TMP variant stays optional, since a TMP font from
   these glyphs would add a dependency for no fidelity the quad mesh does not already have;
4. **cutscenes** — `.GDV` decoded at runtime into a `RenderTexture`, with the replacement order of
   [video.md](./video.md) so a licensed upscale or an own clip drops in without a code change;
5. **scenery** — `.TRK` / `.CAM` / `.ANN`, the riskiest and least necessary.

## 10. Limits, stated up front

* baked assets are machine-local and regenerable; **never hand-edit them**, the baker overwrites them;
* a generated asset may never live outside `Assets/Generated/`, or the strip will not see it;
* one material asset per (palette, library, name) — hundreds of small files, not one per object;
* the editor mesh and the runtime mesh are the same code path today, but nothing stops a future
  optimiser from splitting them — if it does, the parity test is what fails.
