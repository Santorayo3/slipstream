// The mesh a .TRC/.TRD pair describes, as Unity sees it (docs/formats/trc-geometry.md, "the mesh").
//
// The decode is the game's own composition: a slot names a box (`slot+0x02`), the box names a vertex pool
// and a panel list, and every panel corner is a pool index.  The culling walker composes world positions
// the same way - it reads the slot's 16.16 origin (`ESI+0x12`) and adds it to the panel centre it built
// out of the pool (`0x3C518`..`0x3C52A`) - so a corner becomes `slot.origin + pool vertex`, with the pool
// value in 1/1024 of a world unit.
//
// Two presentation choices are marked as such:
//   * the vertices stay in the game's own axes (x, y, z).  The simulation's positions - slot origins,
//     entity positions - live in that frame, so a track mesh and a placed craft share one coordinate
//     system; the ship builder's (x, y, -z) is model space and step 3 reconciles the two.
//   * the triangle order follows the panel's own normal (the fan is reversed when its geometric normal
//     opposes the stored one), because the file does not say which side is "front" and the palette
//     material draws both.
//   * a panel carries the original's own paint order: its position in its box's panel list, which is the
//     order `FUN_00039ACA` hands the panels to the drawer (TEXCOORD1.x).  A coincident surface is settled
//     by that index in the depth test (`PaletteTexturedLit`, `_LayerDepthBias`), so the picture is the
//     original's painter's order without either panel moving: a panel sits exactly where
//     `slot.origin + pool vertex` puts it, as the original computes it.
using System;
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>
    /// The flat-fill shade the original computes from a slot's light and a material's factors
    /// (`FUN_00039427`, `FUN_0001C4B6`, `FUN_0001CCE9`).  Values are 2.14 fixed point (0x4000 = 1.0).
    /// </summary>
    public static class TrackShading
    {
        public const int Scale = 0x4000;
        public const int AmbientBase = 0x1000;   // [0x33E48], set by FUN_00034CAA
        public const int DiffuseBase = 0x4000;   // [0x33E4C], set by FUN_00034CAA
        public const int RefuelBase = 0x40;      // FUN_0001abd1(0x40, 0x4F) on the refuel slot
        public const int RefuelTop = 0x4F;

        static void Normalize(ref int ambient, ref int diffuse)
        {
            int sum = ambient + diffuse;
            if (sum <= Scale) return;
            int k = 0x10000000 / sum;
            diffuse = (int)(((long)diffuse * k) >> 14);
            ambient = (int)(((long)ambient * k) >> 14);
        }

        /// <summary>
        /// The per-slot ambient/diffuse the walker installs (`FUN_00039427` called with the slot's
        /// +0x20 word): ambient = 0x1000*flags >> 14, diffuse = 0x4000*flags >> 14, each published
        /// through `FUN_00019560`/`FUN_00019571`, whose `FUN_0001958F` renormalises the pair to 0x4000.
        /// A slot drawn repeatedly settles at a fixed point (0x4000 -> 3128/13255, the state measured in a
        /// race frame); starting from the cleared state and iterating gives the same canonical pair.
        /// </summary>
        public static void SlotLight(int slotFlags, out int ambient, out int diffuse)
        {
            int flags = slotFlags & 0xFFFF;
            int a = 0, d = 0, pa = -1, pd = -1;
            for (int i = 0; i < 32; i++)
            {
                if (a == pa && d == pd) break;
                pa = a; pd = d;
                int nextA = (int)(((long)AmbientBase * flags >> 14) & 0xFFFF);
                a = nextA;
                Normalize(ref a, ref d);
                int nextD = (int)(((long)DiffuseBase * flags >> 14) & 0xFFFF);
                d = nextD;
                Normalize(ref a, ref d);
            }
            ambient = a;
            diffuse = d;
        }

        /// <summary>
        /// The walker's flat-fill shade (`FUN_0001C4B6` with the light dot from `FUN_0001CCE9`).
        /// Factor16 is a fixed shade; with all three factors zero the shade is ambient + diffuse;
        /// otherwise Factor18 scales ambient and Factor1A scales the diffuse term from the panel normal
        /// against the track light.  The view record's light is `[0x181F8]+0x18..20 = (0, 0xC000, 0)`
        /// (signed -1.0 in 2.14), and the code negates the dot, so the diffuse term is `max(0, n.y)`;
        /// Factor1C multiplies a third term that is zero on the flat-fill path.
        /// </summary>
        public static int FlatFillShade(MaterialRecord record, int normalY, int ambient, int diffuse)
        {
            if (record.Factor16 != 0) return record.Factor16;
            if (record.Factor18 == 0 && record.Factor1A == 0 && record.Factor1C == 0)
                return ambient + diffuse;
            long shade = 0;
            if (record.Factor18 != 0)
                shade += ((long)record.Factor18 * ambient) >> 14;
            if (record.Factor1A != 0 && normalY > 0)
            {
                long diffuseTerm = ((long)normalY * diffuse) >> 14;
                if (diffuseTerm > 0)
                    shade += ((long)record.Factor1A * diffuseTerm) >> 14;
            }
            if (shade > Scale) shade = Scale;
            return (int)shade;
        }

        /// <summary>The ramp index `base + (((top - base) * shade) >> 14)` (0x1A313..0x1A321).</summary>
        public static int ShadeIndex(int baseIndex, int topIndex, int shade)
        {
            int delta = topIndex - baseIndex;
            if (delta <= 0) return baseIndex;
            return baseIndex + (int)(((long)delta * shade) >> 14);
        }

        /// <summary>
        /// The shade-ramp index while `FUN_0001abd1(0x40, 0x4F)` is installed: every ramp lookup
        /// maps straight onto palette 0x40..0x4F instead of the material record's own colour family.
        /// </summary>
        public static int RefuelIndex(int shade) => ShadeIndex(RefuelBase, RefuelTop, shade);

        /// <summary>
        /// A span/pass steps one ramp entry from the flat or diffuse index.  Below the ramp's base the
        /// original returns the record's B byte (`FUN_0001A98C` / `FUN_0001A1C8`); high-mode passes clamp
        /// above the top, low-mode spans do not (`clampTop` false).
        /// </summary>
        public static int OffsetIndex(int index, int offset, int baseIndex, int topIndex, int belowIndex,
                                      bool clampTop)
        {
            int value = index + offset;
            if (value < baseIndex) return belowIndex;
            if (clampTop && value > topIndex) return topIndex;
            return value < 0 ? 0 : value > 255 ? 255 : value;
        }
    }

    /// <summary>One material slot of a built track mesh: a .MAT record and the palette entry it samples.</summary>
    public sealed class TrackMeshGroup
    {
        public TrackMeshGroup(int materialIndex, string materialName, int paletteIndex, string textureId = null,
                              int overlayOrder = 0, bool isCovered = false, bool isOverlayLayer = false,
                              int paletteTop = -1, int paletteOffset = 0, bool isCeilingLight = false,
                              bool isShadedFill = false, bool usesFlatFillShade = false, int paletteBelow = 0,
                              bool isLightPulse = false, int noiseMask = 0, float viewDepthBias = 0f)
        {
            MaterialIndex = materialIndex;
            MaterialName = materialName;
            PaletteIndex = paletteIndex;
            PaletteTop = paletteTop >= 0 ? paletteTop : paletteIndex;
            PaletteOffset = paletteOffset;
            IsCeilingLight = isCeilingLight;
            IsLightPulse = isLightPulse;
            IsShadedFill = isShadedFill;
            UsesFlatFillShade = usesFlatFillShade;
            PaletteBelow = paletteBelow;
            TextureId = textureId;
            OverlayOrder = overlayOrder;
            IsCovered = isCovered;
            IsOverlayLayer = isOverlayLayer;
            NoiseMask = noiseMask;
            ViewDepthBias = viewDepthBias;
        }

        /// <summary>The panel's +0x0A value: the .MAT record index.</summary>
        public int MaterialIndex { get; }
        /// <summary>The record's name ("Rock 1 Bottom", "TrackFloor1", ...).</summary>
        public string MaterialName { get; }
        /// <summary>
        /// The bottom of the record's shade ramp: the .MAT byte at +0x10, which the loader copies to the
        /// runtime entry's +0x10.  A flat panel is painted with an index inside [PaletteIndex, PaletteTop]
        /// (TrackMeshBuilder.ShadeIndex), not with a colour.
        /// </summary>
        public int PaletteIndex { get; }
        /// <summary>
        /// The top of the record's shade ramp: the runtime entry's +0x14, which the loader computes as
        /// `R + clamp(G - R) - (2^shift - 1)` (MaterialRecord.ShadeGreen).
        /// </summary>
        public int PaletteTop { get; }
        /// <summary>
        /// A step inside that ramp, applied to the shaded index: +1 or -1 for the spans of a strip fill
        /// (`FUN_00040FAA` draws them with `[0x3f06c]`/`[0x3f068]`, measured 8 and 6 around a body of 7 on
        /// TrackFloor1), -1 for mode 0x90's second pass (`EBX = colour - 1`), and 0 for every ordinary surface.
        /// </summary>
        public int PaletteOffset { get; }

        /// <summary>
        /// True when this group carries a ramp step (`PaletteOffset` +1/-1): a strip fill's **span** line
        /// painted over the panel it belongs to, or mode 0x90's stepped pass (which only gets the same depth
        /// bias, no geometry move), so the material leans it towards the camera by
        /// <see cref="TrackMeshBuilder.SpanQuadsLean"/> to settle the coincidence.
        /// </summary>
        public bool IsSpan => PaletteOffset != 0;

        /// <summary>
        /// True when this group is a ceiling-light fill: its quads are drawn in a fixed palette index and
        /// the one the animation phase names in another (TrackLightTable.BaseIndex / LitIndex), with the
        /// quad's state carried per vertex in TEXCOORD1.y.
        /// </summary>
        public bool IsCeilingLight { get; }

        /// <summary>
        /// True when this ceiling-light group is the pulsing one of mode 0x1E: its quads walk the record's
        /// ramp with the triangle-wave value instead of blinking between the two ends.
        /// </summary>
        public bool IsLightPulse { get; }

        /// <summary>
        /// True when the panels of this group are the walker's own flat fill (`FUN_00019DD8` ->
        /// `FUN_0001DFA8` -> `FUN_0001CCE9`): an ordinary panel or a low mode's body.  Its colour is the
        /// single palette index computed from the material's factors and the slot's ambient/diffuse in
        /// the per-vertex shade channel, optionally plus the material-shift noise fill.  A high mode
        /// (0x86..0x8F) paints its passes at the slot's diffuse shade instead, so those groups are not
        /// shaded - the two cannot share a material.
        /// </summary>
        public bool IsShadedFill { get; }

        /// <summary>
        /// True when this group's baked shade is the flat-fill value (`TrackShading.FlatFillShade`,
        /// channel x): every ordinary/low-mode body and the spans of a low mode (which step from the body
        /// index, `FUN_0001A98C`).  False for a high mode's passes/spans, which use the slot's diffuse
        /// shade (`FUN_0001A1C8`, channel y).
        /// </summary>
        public bool UsesFlatFillShade { get; }

        /// <summary>
        /// The material record's B byte (+0x12, runtime +0x50), returned when a span/pass step lands
        /// below the ramp's base (`FUN_0001A98C` / `FUN_0001A1C8`).
        /// </summary>
        public int PaletteBelow { get; }

        /// <summary>
        /// The procedural noise mask of a walker fill (`FUN_000312D4`, fill mode 4): `(1 &lt;&lt; shift) - 1`
        /// from the record's +0x1E for a flat surface whose record has a non-zero shift, else 0.  The
        /// original adds one LCG draw masked by this to the truncated ramp index, per pixel.
        /// </summary>
        public int NoiseMask { get; }
        /// <summary>
        /// World units the material leans towards the camera in the depth test (TrackMeshBuilder.
        /// SpanQuadsLean for a strip's span or LightQuadsLean for a light quad, and the small pass-order
        /// step for overlapping strip passes).  Zero for an ordinary panel.
        /// </summary>
        public float ViewDepthBias { get; }
        /// <summary>
        /// The record's texture family resolved to one archive entry ("candk11.spr"), or null when the
        /// record names no texture and the panel is a flat palette surface.
        /// </summary>
        public string TextureId { get; }

        /// <summary>
        /// Which overlay layer this group is, as a coarse sort key for the submeshes: 0 for an ordinary
        /// surface, 1..N for a surface laid on another.  The submesh order is a *tie-breaker* only - two
        /// coincident panels are settled by their own paint index (see <see cref="TrackMeshBuilder.PaintChannel"/>),
        /// which is the original's order for the box they are in.  No vertex moves.
        /// </summary>
        public int OverlayOrder { get; }

        /// <summary>True when this group is one of the overlay layers.</summary>
        public bool IsOverlayLayer { get; }

        /// <summary>True when this group takes part in the layer stack (an overlay, or the surface cut out
        /// for one) and is therefore given a rank in the draw order.</summary>
        public bool IsDecal => OverlayOrder > 0;

        /// <summary>
        /// True when another layer is laid on this surface.  Such a group draws the family member whose
        /// picture is cut out where the layer above shows through - CAN's tunnel floor uses the opaque
        /// `canfl12` where it is bare and the cut-out `canfl13` where the river covers it, and the two differ
        /// only in that the cut-out's blue water band is transparent.
        /// </summary>
        public bool IsCovered { get; }
        /// <summary>How many triangles the group holds (for logging and tests).</summary>
        public int TriangleCount { get; set; }
        public override string ToString() => MaterialName + " x" + TriangleCount + " @" + PaletteIndex +
                                             (string.IsNullOrEmpty(TextureId) ? "" : " " + TextureId);
    }

    /// <summary>
    /// Where one corner of the built mesh comes from: the slot the box was placed at, the box, and the
    /// panel's position in the box's own panel list - the same identity the original's data has, so a face
    /// picked in the Editor can be looked up in the `.TRD`/`.TRC` without guessing.
    /// </summary>
    public sealed class TrackCornerSource
    {
        public TrackCornerSource(int slotIndex, int slotOffset, int boxOffset, int panelIndex, int panelOffset,
                                 int cornerIndex, int materialIndex, byte flags, byte unknown09, int panelId = -1)
        {
            SlotIndex = slotIndex;
            SlotOffset = slotOffset;
            BoxOffset = boxOffset;
            PanelIndex = panelIndex;
            PanelOffset = panelOffset;
            CornerIndex = cornerIndex;
            MaterialIndex = materialIndex;
            Flags = flags;
            Unknown09 = unknown09;
            PanelId = panelId;
        }

        /// <summary>The slot's position in the placed set (<see cref="TrackMeshBuilder.Placements"/>).</summary>
        public int SlotIndex { get; }
        /// <summary>The slot record's offset in the `.TRD`.</summary>
        public int SlotOffset { get; }
        /// <summary>The box's offset in the `.TRC` (`slot+0x02`).</summary>
        public int BoxOffset { get; }
        /// <summary>The panel's position in the box's panel list - the order the renderer draws in.</summary>
        public int PanelIndex { get; }
        /// <summary>The panel record's offset in the `.TRC`.</summary>
        public int PanelOffset { get; }
        /// <summary>Which of the panel's corners this is.</summary>
        public int CornerIndex { get; }
        /// <summary>The panel's `.MAT` record index (`panel+0x0A`).</summary>
        public int MaterialIndex { get; }
        public byte Flags { get; }
        public byte Unknown09 { get; }
        /// <summary>The placed panel's index in <see cref="TrackMeshResult.PanelInstances"/>.</summary>
        public int PanelId { get; }
    }

    /// <summary>
    /// One placed panel: the box visibility word the original gates it with, the material/box identity and
    /// the panel's own world corners.  The runtime atmosphere computes the per-panel visibility
    /// (`FUN_00039a6e`) and the panel's fog depth (`FUN_00019354` takes the nearest corner).
    /// </summary>
    public sealed class TrackPanelInstance
    {
        public TrackPanelInstance(int id, int slotIndex, int slotOffset, int boxOffset, int boxVisibility,
                                  int panelIndex, int panelOffset, int materialIndex, bool textured, int normalY,
                                  Vector3[] corners)
        {
            Id = id;
            SlotIndex = slotIndex;
            SlotOffset = slotOffset;
            BoxOffset = boxOffset;
            BoxVisibility = boxVisibility;
            PanelIndex = panelIndex;
            PanelOffset = panelOffset;
            MaterialIndex = materialIndex;
            IsTextured = textured;
            NormalY = normalY;
            Corners = corners ?? new Vector3[0];
        }

        public int Id { get; }
        public int SlotIndex { get; }
        public int SlotOffset { get; }
        public int BoxOffset { get; }
        /// <summary>The .TRC box's raw word at +0x16 (the box visibility gate).</summary>
        public int BoxVisibility { get; }
        public int PanelIndex { get; }
        public int PanelOffset { get; }
        public int MaterialIndex { get; }
        public bool IsTextured { get; }
        /// <summary>The panel normal's Y component in 2.14 fixed point (the flat-fill shade term).</summary>
        public int NormalY { get; }
        /// <summary>The panel's main polygon corners in world units, in file order.</summary>
        public IReadOnlyList<Vector3> Corners { get; }
    }

    public sealed class TrackMeshResult
    {
        public TrackMeshResult(Mesh mesh, IReadOnlyList<TrackMeshGroup> groups, int slots, int panels, int corners,
                               int skippedPanels, int clampedPanels,
                               IReadOnlyList<TrackCornerSource> cornerSources = null,
                               IReadOnlyList<TrackPanelInstance> panelInstances = null)
        {
            Mesh = mesh;
            Groups = groups;
            Slots = slots;
            Panels = panels;
            Corners = corners;
            SkippedPanels = skippedPanels;
            ClampedPanels = clampedPanels;
            CornerSources = cornerSources ?? new TrackCornerSource[0];
            PanelInstances = panelInstances ?? new TrackPanelInstance[0];
        }

        public Mesh Mesh { get; }
        public IReadOnlyList<TrackMeshGroup> Groups { get; }
        /// <summary>One entry per mesh corner, in the mesh's own vertex order (empty when not asked for).</summary>
        public IReadOnlyList<TrackCornerSource> CornerSources { get; }
        /// <summary>One entry per drawn panel, in the order the mesh builder placed them.</summary>
        public IReadOnlyList<TrackPanelInstance> PanelInstances { get; }
        /// <summary>How many slots with a box were placed.</summary>
        public int Slots { get; }
        /// <summary>How many panels were turned into triangles.</summary>
        public int Panels { get; }
        public int Corners { get; }
        /// <summary>Panels with fewer than three corners, which cannot be a polygon.</summary>
        public int SkippedPanels { get; }
        /// <summary>Panels whose +0x0A was not a record index and fell back to record 0.</summary>
        public int ClampedPanels { get; }
    }

    public static class TrackMeshBuilder
    {
        /// <summary>Pool vertices are in 1/1024 of the world unit the slot origins use.</summary>
        public const float VertexScale = 1f / 1024f;
        /// <summary>Normals and texture coordinates are in 1/16384.</summary>
        public const float DirectionScale = 1f / 16384f;

        /// <summary>
        /// How far one step of the paint order leans towards the camera, in **world units of view depth**.
        /// The original has no depth buffer: two coincident surfaces are settled by which panel is painted
        /// last, and the mesh reproduces that by carrying each panel's index in its box's panel list (the
        /// order `FUN_00039ACA` draws them in) in <see cref="PaintChannel"/> and leaning the fragment by
        /// that index in the depth test.  No vertex moves: the mesh keeps the original's positions exactly.
        ///
        /// One pool unit is 1/1024 = 0.0009766 world units.  CAN box 0x4e06 puts its water panel 7 one
        /// pool unit above the bank panel 11 at one corner (the water's sixth vertex), and the bank is
        /// painted later: a step smaller than a pool unit let the tilted water win at close range and cut
        /// triangular holes through the bank texture.  The lean is subtracted from interpolated view depth
        /// before projection rather than added in NDC: an NDC step shrank below one pool unit at close
        /// range and grew into a multi-unit world offset at distance.  At 0.001 a single paint step clears
        /// one pool unit and a whole box's indices stay well below <see cref="SpanQuadsLean"/>.
        /// </summary>
        public const float LayerDepthBias = 0.001f;

        /// <summary>
        /// How far the ceiling-light quads lean towards the camera, in **world units** - not in paint steps,
        /// because a step is an NDC offset and an NDC offset is a world distance that grows with the square
        /// of the distance: the 1 000 steps this constant used to be are 9 cm at 3 units and 16 units at 40,
        /// which is why the lights were drawn over walls that stood metres in front of them.
        ///
        /// The quads are built from a block of the roof panel's own corners (TrackLightTable), i.e. they are
        /// bilinear points of the panel's four corners, while the panel itself is drawn as a triangle fan of
        /// the same corners: the two surfaces are coplanar only up to that warp.  Measured over every
        /// shipped track's light panels (25 roof panels and 600 quads on CAN, 96 panels in all), the worst
        /// distance between a quad's corner and the panel's triangles is **0.0079 world units**, so 0.05
        /// clears it six times over while staying far below the clearance to a wall in front.
        /// </summary>
        public const float LightQuadsLean = 0.05f;
        /// <summary>
        /// How far a strip fill's **span quads** lean towards the camera, in **world units**.
        ///
        /// A span is painted *over* the surface it belongs to: the walker fills the panel's own polygon
        /// first (or, in a high mode, the pass polygons that tile it) and then draws the spans on top of it
        /// (`FUN_0003F2C8` -> the mode's `FUN_00019F48`), and the original has no depth buffer, so the span
        /// simply overwrites.  In this renderer the two are coincident, and half a paint step (the span's
        /// `paint.x` is `panelIndex + 0.5`) is only 5e-7 in NDC - far inside one quantum of a 24-bit depth
        /// buffer at any track distance, which is the fighting seen on the bridge's struts.
        ///
        /// The gap is not what needs clearing here (measured on the shipped tracks with spans, 3 816 span
        /// quads of the strip/bridge modes: the worst warp was 0.00118 world units, HAWAII's box 0xB5F0
        /// panel 3; the Chicago-era low modes 0x02..0x06 add spans on non-planar quads, worst 0.03092) -
        /// so this constant is above all of them with room for the depth quantisation underneath.
        /// </summary>
        public const float SpanQuadsLean = 0.08f;
        /// <summary>
        /// How far each strip-fill pass leans towards the camera, in **world units**, per pass index.
        /// The original draws a strip mode's passes sequentially (`FUN_0003F53B` loop) and has no depth
        /// buffer, so a later pass overwrites an earlier one where they overlap - mode 0x90's road-line
        /// strip (pass 2) lies over both panel halves (passes 0 and 1).  The port's passes are coincident
        /// triangles in different materials, so they fight without a lean; 0.01 world units per pass puts
        /// pass 1 at 0.01 and the road-line group (passes 2-4, the highest order of the group) at 0.04,
        /// still below <see cref="SpanQuadsLean"/> so spans painted after their passes keep winning.
        /// </summary>
        public const float PassQuadsLean = 0.01f;
        /// <summary>
        /// How far the earlier-drawn panel of two **identical** polygons (the same world corners) is
        /// recessed behind the later one, in world units, when the two come from different slots of one
        /// scenery group (LONDON slot 0x50c2 box 0xc panel 0 and slot 0x5216 box 0x8865 panel 0 are the same
        /// wall; the original's front-side tree walk draws 0x5216 first and 0x50c2 later, so the wide
        /// textured 0x50c2 covers the flat 0x5216 and its mode 0x07 spans).  The original has no depth
        /// buffer and shows the later draw only; the port's per-box paint index is 0 for both (and the
        /// earlier panel's spans lean <see cref="SpanQuadsLean"/> forward), so the earlier duplicate is
        /// recessed by this much: SpanQuadsLean plus 0.02 so even its spans end 2 cm behind the winner.
        /// </summary>
        public const float DuplicatePanelRecess = SpanQuadsLean + 0.02f;
        /// <summary>
        /// The mesh UV channel that carries a panel's paint order - its position in its box's panel list,
        /// 0 for the first panel the box draws.  The track shaders read it as `TEXCOORD1.x` and lean the
        /// fragment towards the camera by `x * _LayerDepthBias`.
        /// </summary>
        public const int PaintChannel = 1;
        /// <summary>
        /// The mesh UV channel that carries the original's per-panel shades in 2.14: x is the flat-fill
        /// shade (`TrackShading.FlatFillShade`), y is the slot's diffuse shade (`TrackShading.SlotLight`),
        /// both 0..0x4000.  PaletteLit reads it as TEXCOORD3.
        /// </summary>
        public const int ShadeChannel = 3;

        /// <summary>
        /// The panel's texture coordinate as Unity samples it.  The panel's V counts down the picture from
        /// its top row - the order the .SPR files are stored in and the one the original's blitter uses -
        /// while <see cref="SpriteTexture.Build"/> uploads row 0 at the top of the texture, i.e. V = 1, so V
        /// is flipped here.  U needs no change: the panel's U counts rightwards, as the picture does.
        /// </summary>
        public static Vector2 TextureCoordinate(TrackTexCoord uv) => new Vector2(uv.TextureU, 1f - uv.TextureV);

        /// <summary>
        /// The panels that become triangles - the renderer's own gate, read off the original: `FUN_0003948C`
        /// walks a box's panel list and skips a panel whose flag byte `+0x08` has bit 0 or bit 2
        /// (`0x394B8: MOV AL,[EDI+0x8] / TEST AL,0x5 / JNZ 0x396A7`, the same skip the screen-space
        /// rejection jumps to).  Measured on CAN's 180 downward-facing panels: the 37 cell lids carry `0x0C`
        /// and are skipped, the 5 `Dummy` shells carry `0x01` and are skipped, and the 134 tunnel ceilings
        /// carry `0x00` and are *drawn* - they are the black roof of the covered sections (the start area's
        /// and the tunnel's), which is why facing or texture is the wrong test: a lid and a tunnel roof are
        /// both untextured and both face down.
        ///
        /// The bits say what kind of closure a panel is: bit 0 is the collision shell (`Dummy`, 250,250,0 -
        /// the original's race screen shows no such surface), bit 2 the collision wall and the sky lid
        /// (`TrackWall1`, `TrackRoof1` at y = 18.25).  A *visible* wall is an ordinary panel: CAN's tunnel
        /// walls are `Dark Wall 1A` with `0x00`, and its canyon walls are rock with `0x02`/`0x08`.
        ///
        /// <paramref name="materials"/> is kept for the callers that judge a panel without a flag byte of
        /// its own; the gate itself no longer needs it.
        ///
        /// <paramref name="scenery"/> selects the second list's gate: a box has two panel lists and
        /// `FUN_00039a6e` walks the first with `FUN_0003948c` (`0x394b8: TEST AL,0x5`) and the second with
        /// `FUN_0003872c` (`0x38736: TEST word[EDI+8],0x15`), so a scenery panel also skips bit 4.
        /// </summary>
        public static bool IsDrawn(TrackPanel panel, MaterialFile materials, bool scenery = false)
        {
            if (panel == null) return false;
            if ((panel.Flags & (scenery ? 0x15 : 0x05)) != 0) return false;

            // The placeholder record `Dummy` is the shell of the cell, not scenery, and five tracks flag some
            // of its panels without bit 0 (AMAZON 10, CAVE 2, HAWAII 3, NEWYORK 4, TOKYO 1), so the gate alone
            // would draw their 250,250,0 colour - which the original's screen never shows.
            if (materials != null && panel.MaterialIndex >= 0 && panel.MaterialIndex < materials.Count &&
                string.Equals(materials.Materials[panel.MaterialIndex].Name, "Dummy", StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }

        /// <summary>
        /// <summary>
        /// The panels that are laid *on* other panels - the decals.  A panel is an overlay when its polygon
        /// strictly contains the centroid of another panel that lies in exactly the same plane, anywhere in
        /// the track.
        ///
        /// The data lays whole surfaces on the surfaces they cover, and the shapes tell the two apart: the
        /// water is one polygon over a *finely tiled* floor.  Measured on CAN (1166 panels): 37
        /// `WaterTRRF` panels contain another coplanar panel's centroid, and the 45 `TRNCFloor1` + 35
        /// `TRNCFloor2` panels under the river only have theirs contained - no floor panel is ever the
        /// container.  So the rule is asymmetric, which "all corners shared" is not (a tiled floor shares
        /// every corner with its neighbours).  The same measurement on AMAZON puts 140 water panels over
        /// `TRNC Bank1`/`TRNC Bank2`, and CAVE, NORWAY and LONDON have their own water the same way
        /// (docs/formats/trc-geometry.md, "a surface laid on another").
        ///
        /// The original has no depth buffer, so it resolves such a tie by draw order and shows the later
        /// surface - the panel with the higher index in its box's panel list, which every corner carries.
        /// Until that index was found, the port nudged the overlay's material towards the camera instead,
        /// which cannot settle a tie inside one box (see <see cref="TrackMeshBuilder.PaintChannel"/>).
        /// </summary>
        public static HashSet<TrackPanel> FindOverlays(TrackSlotGraph graph, TrackGeometry geometry)
        {
            HashSet<TrackPanel> covered;
            return FindLayers(graph, geometry, out covered);
        }

        /// <summary>
        /// The two sides of the same measurement: <paramref name="overlays"/> are the panels that cover
        /// another coplanar panel, <paramref name="covered"/> the ones that are covered.  A covered surface
        /// must draw the family member whose picture is cut out where the layer above shows through
        /// (docs/formats/trc-geometry.md, "a surface laid on another").
        /// </summary>
        public static HashSet<TrackPanel> FindLayers(TrackSlotGraph graph, TrackGeometry geometry,
                                                    out HashSet<TrackPanel> covered) =>
            FindLayers(graph, geometry, out covered, out _);

        /// <summary>
        /// As above, plus <paramref name="coverage"/>: for every covered panel, the panel that covers it -
        /// the layer it is cut out for.  <paramref name="scenery"/> widens the candidate set to the slots
        /// the scenery groups name (see <see cref="Placements"/>), which is the set the renderer draws.
        /// </summary>
        public static HashSet<TrackPanel> FindLayers(TrackSlotGraph graph, TrackGeometry geometry,
                                                    out HashSet<TrackPanel> covered,
                                                    out Dictionary<TrackPanel, TrackPanel> coverage,
                                                    TrackScenery scenery = null)
        {
            var overlays = new HashSet<TrackPanel>();
            covered = new HashSet<TrackPanel>();
            coverage = new Dictionary<TrackPanel, TrackPanel>();
            if (graph == null || geometry == null) return overlays;

            // world corners, bucketed by plane: a river runs across several slots, so the panel it lies on
            // can be in the next box and the test has to see the whole track
            var byPlane = new Dictionary<string, List<Placed>>();
            var boxes = new HashSet<int>();
            foreach (var slot in Placements(graph, scenery))
            {
                TrackBoxGeometry box;
                if (slot.BoxOffset == 0 || !geometry.Boxes.TryGetValue(slot.BoxOffset, out box)) continue;
                if (!boxes.Add(slot.BoxOffset)) continue;

                float originX = slot.Origin.X, originY = slot.Origin.Y, originZ = slot.Origin.Z;
                for (int panelIndex = 0; panelIndex < box.PanelCount; panelIndex++)
                {
                    var panel = box.PanelAt(panelIndex);
                    if (panel.Indices.Count < 3) continue;
                    var placed = new Placed(panel, box, originX, originY, originZ);
                    if (!placed.Valid) continue;
                    string key = placed.PlaneKey;
                    List<Placed> list;
                    if (!byPlane.TryGetValue(key, out list)) byPlane[key] = list = new List<Placed>(4);
                    list.Add(placed);
                }
            }

            foreach (var plane in byPlane.Values)
            {
                if (plane.Count < 2) continue;
                for (int i = 0; i < plane.Count; i++)
                {
                    for (int j = 0; j < plane.Count; j++)
                    {
                        if (i == j) continue;
                        if (!plane[i].Contains(plane[j].Centroid)) continue;
                        overlays.Add(plane[i].Panel);
                        covered.Add(plane[j].Panel);
                        if (!coverage.ContainsKey(plane[j].Panel)) coverage[plane[j].Panel] = plane[i].Panel;
                    }
                }
            }
            return overlays;
        }

        /// <summary>One panel placed in world space, with the arithmetic the overlay test needs.</summary>
        sealed class Placed
        {
            readonly double _nx, _ny, _nz;      // unit normal
            readonly int _drop;                 // the axis with the largest |normal| component
            readonly double[] _u, _v;           // the polygon projected onto the other two axes
            readonly double _offset;            // plane distance along the normal

            public Placed(TrackPanel panel, TrackBoxGeometry box, float originX, float originY, float originZ)
            {
                Panel = panel;
                int n = panel.Indices.Count;
                var x = new double[n];
                var y = new double[n];
                var z = new double[n];
                for (int i = 0; i < n; i++)
                {
                    var vertex = box.Pool.Vertices[panel.Indices[i]];
                    x[i] = originX + vertex.WorldX;
                    y[i] = originY + vertex.WorldY;
                    z[i] = originZ + vertex.WorldZ;
                }

                double nx = panel.NormalX / 16384.0, ny = panel.NormalY / 16384.0, nz = panel.NormalZ / 16384.0;
                double length = System.Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (length < 1e-9) { Valid = false; _u = _v = null; return; }

                _nx = nx / length;
                _ny = ny / length;
                _nz = nz / length;
                _offset = _nx * x[0] + _ny * y[0] + _nz * z[0];

                double ax = System.Math.Abs(_nx), ay = System.Math.Abs(_ny), az = System.Math.Abs(_nz);
                _drop = ax >= ay && ax >= az ? 0 : (ay >= az ? 1 : 2);
                _u = new double[n];
                _v = new double[n];
                for (int i = 0; i < n; i++)
                {
                    _u[i] = _drop == 0 ? z[i] : x[i];
                    _v[i] = _drop == 1 ? z[i] : y[i];
                }

                double cx = 0, cy = 0, cz = 0;
                for (int i = 0; i < n; i++) { cx += x[i]; cy += y[i]; cz += z[i]; }
                Centroid = (cx / n, cy / n, cz / n);

                // the plane bucket: the unit normal and the plane distance, at the precision the data needs
                // (1/1024 of a world unit is one pool unit)
                PlaneKey = System.Math.Round(_nx, 3) + "/" + System.Math.Round(_ny, 3) + "/" +
                           System.Math.Round(_nz, 3) + "@" + System.Math.Round(_offset, 3);
                Valid = true;
            }

            public TrackPanel Panel { get; }
            public bool Valid { get; }
            public string PlaneKey { get; }
            public (double x, double y, double z) Centroid { get; }

            /// <summary>True when <paramref name="point"/> is strictly inside the polygon, seen along the
            /// dropped axis.  A point on an edge counts as outside: two neighbouring tiles only touch.</summary>
            public bool Contains((double x, double y, double z) point)
            {
                double a = _drop == 0 ? point.z : point.x;
                double b = _drop == 1 ? point.z : point.y;
                bool inside = false;
                for (int i = 0, j = _u.Length - 1; i < _u.Length; j = i++)
                {
                    if ((_v[i] > b) == (_v[j] > b)) continue;
                    double crossing = (_u[j] - _u[i]) * (b - _v[i]) / (_v[j] - _v[i]) + _u[i];
                    if (a < crossing) inside = !inside;
                }
                return inside;
            }

            /// <summary>True when this panel's plane is <paramref name="other"/>'s, within a pool unit.</summary>
            public bool SamePlane(in Placed other) =>
                _nx * other._nx + _ny * other._ny + _nz * other._nz > 0.9995 &&
                System.Math.Abs(_offset - other._offset) < 0.002;
        }

        /// <summary>
        /// The slots the mesh places.  The renderer draws the slots a scenery group names
        /// (<see cref="TrackScenery.Slots"/> - NEWYORK's 205 and LONDON's 208, of which their driving graphs
        /// reach 49 and 88); the graph is the route through them, and on every shipped track its slots are
        /// a subset of the scenery's.  A slot the graph reaches that no group names is still placed, so a
        /// file that leaves one out does not lose the road, and a slot named twice is placed once
        /// (`FUN_0003a597`'s dedupe by offset).
        /// </summary>
        public static List<TrackSlot> Placements(TrackSlotGraph graph, TrackScenery scenery = null)
        {
            var slots = new List<TrackSlot>();
            var seen = new HashSet<int>();
            if (scenery != null)
                foreach (var slot in scenery.Slots)
                    if (seen.Add(slot.Offset)) slots.Add(slot);
            if (graph != null)
                foreach (var slot in graph.Slots)
                    if (seen.Add(slot.Offset)) slots.Add(slot);
            return slots;
        }

        /// <summary>
        /// The depth recess each duplicate panel takes behind the one the original paints last, keyed by
        /// <see cref="PanelKey"/>: panels that are the same polygon (the same world corners) and are placed
        /// by two or more slots of one scenery group are ordered by that group's front-side tree walk
        /// (<see cref="TrackScenery.SlotDrawRank"/>), then by panel index in the box; every panel before the
        /// last steps back by <see cref="DuplicatePanelRecess"/>, so the original's last draw wins without
        /// the depth test fighting.  A slot only the graph names, or a duplicate that crosses groups, keeps
        /// the per-box paint order alone.
        /// </summary>
        static Dictionary<long, float> CoincidentRecesses(
            IReadOnlyList<KeyValuePair<TrackSlot, TrackBoxGeometry>> placements, TrackScenery scenery,
            MaterialFile materials)
        {
            var recesses = new Dictionary<long, float>();
            if (scenery == null || placements == null) return recesses;

            var byPolygon = new Dictionary<string, List<Duplicate>>(StringComparer.Ordinal);
            for (int p = 0; p < placements.Count; p++)
            {
                var slot = placements[p].Key;
                var box = placements[p].Value;
                int group, rank;
                if (!scenery.SlotGroup.TryGetValue(slot.Offset, out group) ||
                    !scenery.SlotDrawRank.TryGetValue(slot.Offset, out rank)) continue;
                for (int panelIndex = 0; panelIndex < box.PanelCount; panelIndex++)
                {
                    var panel = box.PanelAt(panelIndex);
                    if (panel.Indices.Count < 3 ||
                        !IsDrawn(panel, materials, box.IsSceneryPanel(panelIndex))) continue;
                    string key = PolygonKey(slot, box, panel);
                    List<Duplicate> list;
                    if (!byPolygon.TryGetValue(key, out list)) byPolygon[key] = list = new List<Duplicate>(2);
                    list.Add(new Duplicate
                    {
                        SlotOffset = slot.Offset,
                        PanelIndex = panelIndex,
                        Group = group,
                        Rank = rank,
                    });
                }
            }

            foreach (var list in byPolygon.Values)
            {
                if (list.Count < 2) continue;
                bool sameGroup = true, differentSlots = false;
                for (int i = 1; i < list.Count; i++)
                {
                    if (list[i].Group != list[0].Group) sameGroup = false;
                    if (list[i].SlotOffset != list[0].SlotOffset) differentSlots = true;
                }
                if (!sameGroup || !differentSlots) continue;
                list.Sort((a, b) => a.Rank != b.Rank
                    ? a.Rank.CompareTo(b.Rank)
                    : a.PanelIndex.CompareTo(b.PanelIndex));
                for (int i = 0; i + 1 < list.Count; i++)
                    recesses[PanelKey(list[i].SlotOffset, list[i].PanelIndex)] =
                        (list.Count - 1 - i) * DuplicatePanelRecess;
            }
            return recesses;
        }

        struct Duplicate
        {
            public int SlotOffset;
            public int PanelIndex;
            public int Group;
            public int Rank;
        }

        /// <summary>
        /// A placed slot panel's world polygon as an order-independent key: perpendiculars of the pool
        /// unit (1/1024 world units), so two slots that place the same corners on the same plane - their
        /// origins and pool words differ - hash alike.
        /// </summary>
        static string PolygonKey(TrackSlot slot, TrackBoxGeometry box, TrackPanel panel)
        {
            var corners = new string[panel.Indices.Count];
            for (int i = 0; i < corners.Length; i++)
            {
                var vertex = box.Pool.Vertices[panel.Indices[i]];
                corners[i] = Quantize(slot.Origin.X + vertex.WorldX) + "," +
                             Quantize(slot.Origin.Y + vertex.WorldY) + "," +
                             Quantize(slot.Origin.Z + vertex.WorldZ);
            }
            Array.Sort(corners, StringComparer.Ordinal);
            return string.Join("|", corners);
        }

        static int Quantize(double value) => (int)Math.Round(value * 1024.0);

        static long PanelKey(int slotOffset, int panelIndex) => ((long)slotOffset << 32) | (uint)panelIndex;

        /// <summary>
        /// The boxes a .TRC has to be parsed for: every placed slot's `slot+0x02`, once each, in the order
        /// the slots name them - the list <see cref="TrackGeometry.Parse"/> takes, since the box pool has no
        /// fixed stride and the only way in is the slots.
        /// </summary>
        public static List<int> BoxOffsets(TrackSlotGraph graph, TrackScenery scenery = null)
        {
            var offsets = new List<int>();
            foreach (var slot in Placements(graph, scenery))
                if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
            return offsets;
        }

        /// <summary>
        /// Builds one mesh for the whole track: every slot the scenery names (and every slot the graph
        /// reaches, see <see cref="Placements"/>), both of its box's panel lists as triangle fans, one
        /// submesh per .MAT record the panels name.  <paramref name="materials"/> may be null (then every
        /// panel falls back to record 0 and the group is named "NONE").
        /// </summary>
        public static TrackMeshResult Build(TrackSlotGraph graph, TrackGeometry geometry, MaterialFile materials,
                                            PaletteFile palette, string meshName = "track",
                                            Func<string, bool, string> resolveTexture = null,
                                            TrackScenery scenery = null)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            if (geometry == null) throw new ArgumentNullException(nameof(geometry));

            // pass 1: the material slots, in the order the slots first name them (the file's own order, so
            // the submesh order follows the course)
            //
            // A strip panel (TrackPatternTable) needs two more colour slots of its material: its spans are
            // drawn in the panel's colour stepped by +1 or -1 inside the same shade ramp, so the group key
            // carries that offset (`_PaletteOffset` in PaletteLit.shader).  An ordinary panel is offset 0.
            var groupOfVariant = new Dictionary<(int Material, bool Covered, int Offset, bool Light, bool Shaded, bool FlatShade, bool Pulse, bool AllowTexture, float Bias), int>();
            var groupOfTexture = new Dictionary<(int Material, string Texture, int Offset, bool Light, bool Shaded, bool FlatShade, bool Pulse, float Bias), int>();
            var groupMaterials = new List<int>();
            var groupOffsets = new List<int>();
            var groupLights = new List<bool>();
            var groupPulse = new List<bool>();
            var groupShaded = new List<bool>();
            var groupFlatShade = new List<bool>();
            var groupPaletteBelow = new List<int>();
            var groupTextures = new List<string>();
            var groupCovered = new List<bool>();
            var groupNoiseMasks = new List<int>();
            var groupViewDepthBiases = new List<float>();
            int corners = 0, panels = 0, skipped = 0, clamped = 0;
            var placements = new List<KeyValuePair<TrackSlot, TrackBoxGeometry>>();
            HashSet<TrackPanel> coveredPanels;
            Dictionary<TrackPanel, TrackPanel> coverage;
            var overlays = FindLayers(graph, geometry, out coveredPanels, out coverage, scenery);
            var panelGroup = new Dictionary<TrackPanel, int>();
            var drawnOfGroup = new List<int>();
            var overlayOfGroup = new List<int>();
            var coveredOfGroup = new List<int>();
            int borderMaterial = FindBorderMaterial(materials);

            int Group(int material, bool covered, int offset, bool light = false, bool shaded = false,
                      bool flatShade = false, bool pulse = false, bool allowTexture = false,
                      float viewDepthBias = 0f)
            {
                // Only the panel's own fill is shaded, and only when no picture is blitted over it.
                bool shadedFill = shaded && offset == 0 && !light;
                var variant = (Material: material, Covered: covered, Offset: offset, Light: light, Shaded: shadedFill,
                               FlatShade: flatShade, Pulse: pulse, AllowTexture: allowTexture, Bias: viewDepthBias);
                if (groupOfVariant.TryGetValue(variant, out int existing)) return existing;
                string textureName = material >= 0 && materials != null
                    ? materials.Materials[material].TextureName : null;
                // A span is a flat fill inside the panel's ramp, a ceiling light takes fixed palette
                // indices, and a flat panel has no texture coordinates: only a wide panel shows its
                // record's picture (`FUN_00019e0d` checks the panel's bit 0x8000 before blitting).
                string textureId = allowTexture && offset == 0 && !light && resolveTexture != null &&
                                   !string.IsNullOrEmpty(textureName)
                    ? resolveTexture(textureName, covered) : null;
                // a textured panel blits its picture, so the record's shade ramp never runs on it: keep it
                // in the unshaded group, or one record would end up with two identical materials
                if (textureId != null && variant.Shaded)
                {
                    var unshaded = variant;
                    unshaded.Shaded = false;
                    unshaded.FlatShade = false;
                    if (groupOfVariant.TryGetValue(unshaded, out existing))
                    {
                        groupOfVariant.Add(variant, existing);
                        return existing;
                    }
                    variant = unshaded;
                }
                int noiseMask = 0;
                if (variant.Shaded && offset == 0 && !light && textureId == null && materials != null &&
                    material >= 0 && material < materials.Count)
                {
                    int shift = materials.Materials[material].Shift;
                    if (shift > 0) noiseMask = (1 << (shift & 31)) - 1;
                }
                var byTexture = (Material: material, Texture: textureId, Offset: offset, Light: light,
                                 Shaded: variant.Shaded, FlatShade: variant.FlatShade, Pulse: pulse,
                                 Bias: viewDepthBias);
                if (!groupOfTexture.TryGetValue(byTexture, out int group))
                {
                    group = groupMaterials.Count;
                    groupOfTexture.Add(byTexture, group);
                    groupMaterials.Add(material);
                    groupTextures.Add(textureId);
                    groupCovered.Add(covered);
                    groupOffsets.Add(offset);
                    groupLights.Add(light);
                    groupPulse.Add(pulse);
                    groupShaded.Add(variant.Shaded);
                    groupFlatShade.Add(variant.FlatShade);
                    groupPaletteBelow.Add(material >= 0 && materials != null ? materials.Materials[material].Blue : 0);
                    groupNoiseMasks.Add(noiseMask);
                    groupViewDepthBiases.Add(viewDepthBias);
                    drawnOfGroup.Add(0);
                    overlayOfGroup.Add(0);
                    coveredOfGroup.Add(0);
                }
                groupOfVariant.Add(variant, group);
                return group;
            }

            // Which panels are drawn is the renderer's own gate: `FUN_0003948C` skips a panel whose flag byte
            // `+0x08` has bit 0 or bit 2 (0x394B8: TEST AL,0x5), which is the collision shells (`Dummy`,
            // `TrackWall1`) and the cell's sky lid (`TrackRoof1` at y = 18.25) - and *not* the tunnel roofs,
            // which carry 0x00 and are the black ceiling of the covered sections (docs/race-screen.md
            // section 9).  IsDrawn carries that rule and is the only place it lives, so the tests count the
            // kept panels with the same call.
            foreach (var slot in Placements(graph, scenery))
            {
                TrackBoxGeometry box;
                if (slot.BoxOffset == 0 || !geometry.Boxes.TryGetValue(slot.BoxOffset, out box)) continue;
                placements.Add(new KeyValuePair<TrackSlot, TrackBoxGeometry>(slot, box));
                for (int panelIndex = 0; panelIndex < box.PanelCount; panelIndex++)
                {
                    var panel = box.PanelAt(panelIndex);
                    if (panel.Indices.Count < 3 || !IsDrawn(panel, materials, box.IsSceneryPanel(panelIndex)))
                    {
                        skipped++;
                        continue;
                    }
                    panels++;
                    int material = panel.MaterialIndex;
                    if (materials == null || material < 0 || material >= materials.Count)
                    {
                        if (materials != null) clamped++;
                        material = 0;
                    }
                    // A strip panel does not draw its own polygon at close range: it draws the mode's pass
                    // polygons and spans out of the slot block, so it contributes a different vertex count.
                    // A ceiling-light panel is the same idea: 24 quads out of a 146-slot block.
                    var pattern = PatternFor(panel, materials, borderMaterial);
                    var lights = LightFor(panel, materials);
                    // a low fill mode draws its pattern *over* the panel's own polygon (see below)
                    corners += pattern != null ? pattern.VertexCount + (panel.Unknown09 < 0x80 ? panel.Indices.Count : 0)
                             : lights != null ? panel.Indices.Count + lights.VertexCount : panel.Indices.Count;

                    // A *record* is one layer: the data tags a whole surface as the one laid on another (CAN's
                    // river is 37 of its 38 panels over the floor; the floor is 1 of its 49 over its twin).
                    // So the overlay decision is per material and by majority - splitting per panel
                    // fragmented the river into an offset and a plain half, and the plain half fought again.
                    // (Counted per group below, once the panel's group is known.)

                    // The *texture* decision is per panel: a surface with another layer laid on it draws the
                    // family member whose picture is cut out where that layer shows through (CAN's `canfl13`,
                    // not the opaque `canfl12`), so covered and bare panels of one record can resolve to
                    // different pictures and then form a group each.  When both resolve to the same picture
                    // (every family with a single member, and the river itself) they stay one group.
                    bool coveredPanel = coveredPanels.Contains(panel);
                    // `FUN_0003948C` splits on bit 7 of +0x09 (0x39510/0x395A8): a low mode is filled by the
                    // walker first, at the shaded colour; a high mode paints its passes at the mode's
                    // constant shade and never fills the panel, so the two fills are two materials.
                    bool lowMode = panel.Unknown09 < 0x80;
                    // mode 0x8F is the exception among the high modes: it fills the panel body itself (its
                    // first call is the walker's shaded fill, TrackLightTable.ShadedBody)
                    bool shadedFill = lowMode || (lights != null && lights.ShadedBody);
                    int group = Group(material, coveredPanel, 0, false, shadedFill, shadedFill, false,
                                      panel.HasWideEntries);
                    if (pattern != null)
                    {
                        // A border pass takes the block's second material (SDYellow), a named pass its own
                        // record (mode 0x90's "SDRoadLine"), a panel-material pass with a step its panel's
                        // ramp offset, and the spans the panel's +-1.
                        for (int p = 0; p < pattern.Passes.Count; p++)
                        {
                            var pass = pattern.Passes[p];
                            float passLean = p * PassQuadsLean;
                            if (pass.MaterialName != null)
                                Group(PassMaterial(pass, borderMaterial, materials), false, pass.Offset,
                                      false, false, false, false, false, passLean);
                            else if (pass.Offset != 0)
                                Group(material, coveredPanel, pass.Offset, false, false, false, false,
                                      panel.HasWideEntries, passLean);
                        }
                        for (int s = 0; s < pattern.Spans.Count; s++)
                            Group(material, coveredPanel, pattern.Spans[s].Offset, false, false, lowMode, false,
                                  false, SpanQuadsLean);
                    }
                    if (lights != null)
                    {
                        int lightMaterial = FindRecord(materials, lights.MaterialName);
                        Group(lightMaterial >= 0 ? lightMaterial : material, false, 0, true, false, false,
                              lights.Pulse, false, LightQuadsLean);
                    }

                    panelGroup[panel] = group;
                    drawnOfGroup[group]++;
                    if (overlays.Contains(panel)) overlayOfGroup[group]++;
                    if (coveredPanel) coveredOfGroup[group]++;
                }
            }

            // The rank a group gets here sorts the *submeshes*.  The original has no depth buffer, so a
            // surface that coincides with another is settled by which panel is painted last (CAN's river and
            // the bank in it are both at y = 16.000, in the file and in the running game alike); the exact
            // order is the panel's own index in its box, which every corner carries (see PaintChannel
            // below).  The rank only breaks a tie between two panels of *different* boxes, so it does not
            // have to be exact - it is the file's record order, which is what a box usually follows.
            //
            // Two measured relations decide it.  A record whose panels mostly drop onto other surfaces
            // is an overlay layer, and the overlays follow the file's own record order (CAN: the river is
            // record 30, the bank that carries its sand fringe record 41).  A *covered* surface is drawn
            // after the layer it is cut out for - that is the only reading of a picture that has a
            // transparent hole exactly where the layer above it lies (CAN's floor: `canfl13` is `canfl12`
            // with its water band cut away), and it is what gives the river its winding shore instead of
            // the straight edge of the water quad.
            var coverOfGroup = new Dictionary<int, HashSet<int>>();
            foreach (var pair in coverage)
            {
                int me, above;
                if (!panelGroup.TryGetValue(pair.Key, out me) || !panelGroup.TryGetValue(pair.Value, out above)) continue;
                HashSet<int> set;
                if (!coverOfGroup.TryGetValue(me, out set)) coverOfGroup[me] = set = new HashSet<int>();
                set.Add(above);
            }

            var rankOfGroup = new int[groupMaterials.Count];
            var overlayGroups = new List<int>();
            for (int g = 0; g < groupMaterials.Count; g++)
                if (drawnOfGroup[g] > 0 && overlayOfGroup[g] * 2 > drawnOfGroup[g]) overlayGroups.Add(g);
            // record order, and one free rank between two overlays for the surface that is cut out for it
            overlayGroups.Sort((a, b) => groupMaterials[a] != groupMaterials[b]
                ? groupMaterials[a].CompareTo(groupMaterials[b]) : a.CompareTo(b));
            for (int i = 0; i < overlayGroups.Count; i++) rankOfGroup[overlayGroups[i]] = 2 * i + 1;

            // The ceiling lights lie *on* the roof panel they light, and a coplanar pair cannot be settled by
            // the half-step paint lean alone (the depth difference it buys is a few ulps at tunnel distance).
            // The original paints them after the panel, so their group is drawn last: with an equal-depth test
            // the later draw wins, which keeps the quads in front of the roof from either side.
            for (int g = 0; g < groupMaterials.Count; g++)
                if (groupLights[g]) rankOfGroup[g] = 1000;

            for (int g = 0; g < groupMaterials.Count; g++)
            {
                if (coveredOfGroup[g] == 0) continue;
                HashSet<int> above;
                if (!coverOfGroup.TryGetValue(g, out above)) continue;
                foreach (int cover in above)
                    rankOfGroup[g] = Math.Max(rankOfGroup[g], rankOfGroup[cover] + 1);
            }

            var triangles = new List<int>[groupMaterials.Count];
            for (int g = 0; g < triangles.Length; g++) triangles[g] = new List<int>(256);

            var positions = new Vector3[corners];
            var normals = new Vector3[corners];
            var uvs = new Vector2[corners];
            var colors = new Color32[corners];
            var paintOrder = new List<Vector2>(corners);    // TEXCOORD1.x: the panel's index in its box
            var panelChannel = new Vector2[corners];        // TEXCOORD2: x runtime id, y recess (world units)
            var shadeChannel = new Vector2[corners];        // TEXCOORD3: x flat-fill shade, y diffuse shade (2.14)
            var cornerSources = new TrackCornerSource[corners];
            var panelInstances = new List<TrackPanelInstance>();
            var slotIndices = new Dictionary<TrackSlot, int>();
            var placedSlots = Placements(graph, scenery);
            for (int i = 0; i < placedSlots.Count; i++) slotIndices[placedSlots[i]] = i;
            var tintByGroup = new Color32[groupMaterials.Count];
            var recesses = CoincidentRecesses(placements, scenery, materials);

            int at = 0;
            foreach (var placement in placements)
            {
                var slot = placement.Key;
                var box = placement.Value;
                float originX = slot.Origin.X, originY = slot.Origin.Y, originZ = slot.Origin.Z;
                int slotIndex;
                if (!slotIndices.TryGetValue(slot, out slotIndex)) slotIndex = -1;

                for (int panelIndex = 0; panelIndex < box.PanelCount; panelIndex++)
                {
                    var panel = box.PanelAt(panelIndex);
                    int n = panel.Indices.Count;
                    if (n < 3 || !IsDrawn(panel, materials, box.IsSceneryPanel(panelIndex))) continue;

                    float recess = 0f;
                    recesses.TryGetValue(PanelKey(slot.Offset, panelIndex), out recess);

                    int material = panel.MaterialIndex;
                    if (materials == null || material < 0 || material >= materials.Count) material = 0;
                    bool coveredPanel = coveredPanels.Contains(panel);
                    var pattern = PatternFor(panel, materials, borderMaterial);
                    var lights = LightFor(panel, materials);
                    bool lowMode = panel.Unknown09 < 0x80;
                    bool shadedFill = lowMode || (lights != null && lights.ShadedBody);
                    var record = materials != null ? materials.Materials[material] : default(MaterialRecord);
                    TrackShading.SlotLight(slot.Flags, out int ambientShade, out int diffuseShade);
                    int flatShade = TrackShading.FlatFillShade(record, panel.NormalY, ambientShade, diffuseShade);
                    var shade = new Vector2(flatShade, diffuseShade);
                    int group = Group(material, coveredPanel, 0, false, shadedFill, shadedFill, false,
                                      panel.HasWideEntries);
                    // A textured panel shows its picture, not the record's colour, so its vertex colour is
                    // white (the textured shader multiplies by it).  A flat panel takes its palette index
                    // from the record's ramp in the shader, so its vertex colour is white too - the record's
                    // three bytes are a *shade ramp* of palette indices, never a colour to tint with.
                    tintByGroup[group] = new Color32(255, 255, 255, 255);

                    var normal = new Vector3(panel.NormalX * DirectionScale, panel.NormalY * DirectionScale,
                                             panel.NormalZ * DirectionScale);
                    // The vertex is the game's own composition and nothing else: `(i16 pool value << 6) +
                    // slot origin`, both in 16.16 (FUN_00038709 adds [0x33D70..78], which FUN_00039ACA set
                    // from the slot's +0x12/+0x16/+0x1A).  A layer is *not* moved off the surface it lies
                    // on - the river and the bank over it are coincident in the original too (y = 16.000 in
                    // CAN's slot 0x1d32), and the original separates them by painting order, not by lifting
                    // one of them (docs/formats/trc-geometry.md, "a surface laid on another").
                    int panelId = panelInstances.Count;
                    var panelCornerPositions = new Vector3[n];
                    for (int v = 0; v < n; v++)
                    {
                        var vertex = box.Pool.Vertices[panel.Indices[v]];
                        panelCornerPositions[v] = new Vector3(originX + vertex.WorldX, originY + vertex.WorldY,
                                                              originZ + vertex.WorldZ);
                    }
                    panelInstances.Add(new TrackPanelInstance(panelId, slotIndex, slot.Offset, box.BoxOffset,
                                                              box.Visibility, panelIndex, panel.Offset, material,
                                                              groupTextures[group] != null, panel.NormalY,
                                                              panelCornerPositions));
                    int first = at;
                    if (lights != null)
                    {
                        // The ceiling lights: 24 quads out of the block, each carrying its state index in
                        // TEXCOORD1.y so the shader can light the ones the phase names (the original fills
                        // every quad in palette index 18 and the current state in 47 - fixed entries, not the
                        // panel's ramp, hence a group of its own).
                        //
                        // The panel *behind* them is drawn too, in its own material: mode 0x01 paints nothing
                        // but the quads, so in the original the cleared black screen shows through, and the
                        // port must not show its skybox there.  The panel is a low mode, so its own fill is
                        // the walker's shaded one (TrackMeshGroup.IsShadedFill), which takes TrackRoof1's
                        // 2..8 ramp to 6..8 - the dark the original shows there.
                        var cornerPos = new Vector3[n];
                        for (int v = 0; v < n; v++)
                        {
                            var vertex = box.Pool.Vertices[panel.Indices[v]];
                            cornerPos[v] = new Vector3(originX + vertex.WorldX, originY + vertex.WorldY,
                                                       originZ + vertex.WorldZ);
                        }
                        int panelFirst = at;
                        for (int v = 0; v < n; v++)
                        {
                            Put(ref at, positions, normals, uvs, colors, paintOrder, cornerSources, panelChannel,
                                shadeChannel, cornerPos[v], normal, Vector2.zero, tintByGroup[group],
                                new Vector2(panelIndex, 0f), shade, panelId, slotIndex, slot, panelIndex, panel,
                                v, material, recess);
                        }
                        Triangulate(triangles[group], positions, panelFirst, n, normal);

                        int lightRecord = FindRecord(materials, lights.MaterialName);
                        if (lightRecord < 0) lightRecord = material;
                        int lightGroup = Group(lightRecord, false, 0, true, false, false, lights.Pulse, false,
                                               LightQuadsLean);
                        tintByGroup[lightGroup] = new Color32(255, 255, 255, 255);
                        // the block projects the descriptor's four corners; a fifth corner of the panel is
                        // not part of the pattern (FUN_0003F32A never looks at it)
                        var lightCorner = new Vector3[lights.CornerCount];
                        for (int v = 0; v < lightCorner.Length; v++) lightCorner[v] = cornerPos[v];
                        for (int q = 0; q < lights.Quads.Count; q++)
                        {
                            var quad = lights.Quads[q];
                            int quadFirst = at;
                            // Painted after the panel (their group is drawn last) and leaned towards the
                            // camera by a fixed *world* distance: the panel's surface and theirs differ by up
                            // to 0.0079 units of warp (TrackMeshBuilder.LightQuadsLean), and the lean is a
                            // material property (_ViewDepthBias) rather than a paint-order step, because a
                            // step is an NDC offset - a world distance that grows with the square of the
                            // depth and let the quads through walls.  The paint channel still carries the
                            // panel's own index, so the channel keeps meaning "position in the box".
                            var paint = new Vector2(panelIndex, quad.State);
                            for (int s = 0; s < quad.Slots.Count; s++)
                            {
                                var position = PatternPoint(lights, quad.Slots[s], lightCorner, lightCorner.Length);
                                Put(ref at, positions, normals, uvs, colors, paintOrder, cornerSources, panelChannel,
                                    shadeChannel, position, normal, Vector2.zero, tintByGroup[lightGroup], paint,
                                    shade, panelId, slotIndex, slot, panelIndex, panel, quad.Slots[s], material,
                                    recess);
                            }
                            // A quad is emitted as two triangles wound with the panel's own normal.  Ear
                            // clipping cannot be trusted here: it falls back to the file order when it cannot
                            // finish, and the block's slot ring is not ordered the way the panel's corners are,
                            // which left the lights facing the wrong way (invisible from inside the tunnel).
                            TriangulateQuad(triangles[lightGroup], positions, quadFirst, normal);
                        }
                        continue;
                    }
                    if (pattern != null)
                    {
                        // The mode's fill: the block's pass polygons and its spans.  A pass vertex is the
                        // weighted sum of the panel's own corners (TrackPatternTable.Lambda: every slot
                        // after the corners is the midpoint of two earlier slots), so the pattern is part of
                        // the mesh and moves with the model exactly like the panel it replaces.  The block
                        // takes the *descriptor's* corner count (`FUN_0003F32A` projects exactly that many),
                        // so a panel with more corners than the block expects simply has the rest ignored.
                        //
                        // A *low* mode (< 0x80) is drawn **on top of the panel's own flat fill**: the walker
                        // (`0x39514`) sends every low mode through `FUN_00019DD8` -> `FUN_0001BA7D` first,
                        // which fills the polygon with the record's ramp shade and leaves that colour in
                        // `[0x18217]` - the very value the mode steps +-1 from for its lines (`FUN_0001A98C`).
                        // A high mode has no such base: the walker calls `FUN_0001995B` there, which only
                        // projects and clips, and the mode's passes are the whole fill.  That is why CAN's
                        // bridge is a solid surface with the girder lines painted on it, why the ceiling
                        // lights (mode 0x01, also low) show the roof behind them, and why the wire modes
                        // (0x80..0x8D - TOKYO's cage) are lines over whatever lies behind the panel.
                        int patternCorners = pattern.CornerCount;
                        var cornerPos = new Vector3[patternCorners];
                        for (int v = 0; v < patternCorners; v++)
                        {
                            var vertex = box.Pool.Vertices[panel.Indices[v]];
                            cornerPos[v] = new Vector3(originX + vertex.WorldX, originY + vertex.WorldY,
                                                       originZ + vertex.WorldZ);
                        }
                        if (panel.Unknown09 < 0x80)
                        {
                            int bodyFirst = at;
                            for (int v = 0; v < n; v++)
                            {
                                var vertex = box.Pool.Vertices[panel.Indices[v]];
                                // A wide panel's body is its picture (the walker fills it through the
                                // textured filler before the mode draws its spans on top); a flat one
                                // has no coordinates and takes its record's ramp colour.
                                Vector2 uv = panel.HasWideEntries && v < panel.TextureCoordinates.Count
                                    ? TextureCoordinate(panel.TextureCoordinates[v])
                                    : Vector2.zero;
                                Put(ref at, positions, normals, uvs, colors, paintOrder, cornerSources, panelChannel,
                                    shadeChannel, new Vector3(originX + vertex.WorldX, originY + vertex.WorldY,
                                                              originZ + vertex.WorldZ),
                                    normal, uv, tintByGroup[group], new Vector2(panelIndex, 0f), shade, panelId,
                                    slotIndex, slot, panelIndex, panel, v, material, recess);
                            }
                            Triangulate(triangles[group], positions, bodyFirst, n, normal);
                        }
                        for (int passIndex = 0; passIndex < pattern.Passes.Count; passIndex++)
                        {
                            var pass = pattern.Passes[passIndex];
                            float passLean = passIndex * PassQuadsLean;
                            int passGroup;
                            if (pass.MaterialName != null)
                                passGroup = Group(PassMaterial(pass, borderMaterial, materials), false, pass.Offset,
                                                  false, false, false, false, false, passLean);
                            else if (pass.Offset != 0)
                                passGroup = Group(material, coveredPanel, pass.Offset, false, false, false, false,
                                                  panel.HasWideEntries, passLean);
                            else
                                passGroup = group;
                            tintByGroup[passGroup] = new Color32(255, 255, 255, 255);
                            int passFirst = at;
                            for (int s = 0; s < pass.Slots.Count; s++)
                            {
                                int slotNumber = pass.Slots[s];
                                var lambda = pattern.Lambda(slotNumber);
                                var position = Vector3.zero;
                                for (int j = 0; j < patternCorners; j++) position += cornerPos[j] * lambda[j];
                                Put(ref at, positions, normals, uvs, colors, paintOrder, cornerSources, panelChannel,
                                    shadeChannel, position, normal, Vector2.zero, tintByGroup[passGroup],
                                    new Vector2(panelIndex, 0f), shade, panelId, slotIndex, slot, panelIndex, panel,
                                    slotNumber, material, recess);
                            }
                            Triangulate(triangles[passGroup], positions, passFirst, pass.Slots.Count, normal);
                        }

                        // A span is one thin quad along the line between its two slots.  Its colours are the
                        // panel's own index +1 / -1, and it is drawn after the body it lies on, so it takes
                        // the next paint step and wins the coincident tie in the depth test.
                        float half = TrackPatternTable.SpanThickness * LongestEdge(cornerPos) * 0.5f;
                        for (int s = 0; s < pattern.Spans.Count; s++)
                        {
                            var span = pattern.Spans[s];
                            var from = PatternPoint(pattern, span.From, cornerPos, patternCorners);
                            var to = PatternPoint(pattern, span.To, cornerPos, patternCorners);
                            var delta = to - from;
                            if (delta.sqrMagnitude < 1e-10f) continue;
                            var side = Vector3.Cross(normal, delta);
                            if (side.sqrMagnitude < 1e-10f) continue;
                            side = side.normalized * half;
                            int spanGroup = Group(material, coveredPanel, span.Offset, false, false, lowMode, false,
                                                  false, SpanQuadsLean);
                            tintByGroup[spanGroup] = new Color32(255, 255, 255, 255);
                            int spanFirst = at;
                            var paint = new Vector2(panelIndex + 0.5f, 0f);
                            var quad = new[] { from - side, to - side, to + side, from + side };
                            for (int q = 0; q < 4; q++)
                                Put(ref at, positions, normals, uvs, colors, paintOrder, cornerSources, panelChannel,
                                    shadeChannel, quad[q], normal, Vector2.zero, tintByGroup[spanGroup], paint,
                                    shade, panelId, slotIndex, slot, panelIndex, panel, span.From, material, recess);
                            Triangulate(triangles[spanGroup], positions, spanFirst, 4, normal);
                        }
                        continue;
                    }

                    for (int v = 0; v < n; v++)
                    {
                        var vertex = box.Pool.Vertices[panel.Indices[v]];
                        positions[at] = new Vector3(originX + vertex.WorldX, originY + vertex.WorldY,
                                                    originZ + vertex.WorldZ);
                        normals[at] = normal;
                        colors[at] = tintByGroup[group];
                        if (panel.HasWideEntries && v < panel.TextureCoordinates.Count)
                        {
                            var uv = panel.TextureCoordinates[v];
                            // The panel's V counts down the picture from its top row (the same top-down order
                            // the original's blitter uses), and SpriteTexture uploads row 0 at the top of the
                            // Unity texture, so V is flipped here.  Without it every textured surface is
                            // mirrored vertically.
                            uvs[at] = TextureCoordinate(uv);
                        }
                        else uvs[at] = Vector2.zero;
                        paintOrder.Add(new Vector2(panelIndex, 0f));
                        panelChannel[at] = new Vector2(panelId, recess);
                        shadeChannel[at] = shade;
                        cornerSources[at] = new TrackCornerSource(slotIndex, slot.Offset, slot.BoxOffset, panelIndex,
                                                                 panel.Offset, v, material, panel.Flags,
                                                                 panel.Unknown09, panelId);
                        at++;
                    }

                    var list = triangles[group];
                    Triangulate(list, positions, first, n, normal);
                }
            }

            // The submeshes are one material each, in the order the coarse rank puts them, so a renderer
            // draws a layer after the layer it covers.  The rank is a *tie-breaker* only: two coincident
            // panels are settled by the paint order each one carries in TEXCOORD1 (the original's own panel
            // order for its box), which is frame-independent and needs no particular submesh order.
            var drawOrder = new List<int>(groupMaterials.Count);
            for (int g = 0; g < groupMaterials.Count; g++)
                if (triangles[g].Count != 0) drawOrder.Add(g);    // a group always has triangles; kept for safety
            drawOrder.Sort((a, b) => rankOfGroup[a] != rankOfGroup[b]
                ? rankOfGroup[a].CompareTo(rankOfGroup[b])
                : a.CompareTo(b));

            var groups = new List<TrackMeshGroup>(drawOrder.Count);
            var submeshes = new List<List<int>>(drawOrder.Count);
            foreach (int g in drawOrder)
            {
                int material = groupMaterials[g];
                bool isLight = groupLights[g];
                string name = material >= 0 && materials != null ? materials.Materials[material].Name
                            : isLight ? "SDRoofLights" : "NONE";
                var record = material >= 0 && materials != null ? materials.Materials[material] : default(MaterialRecord);
                // A flat surface is a shade *inside the record's ramp*: base = the byte at +0x10, top = the
                // runtime entry's +0x14 (the loader's rounded green).  The shade itself is the light term the
                // shader computes from the panel normal (see PaletteLit.shader), because the original's light
                // is a constant of the track mode and not a scene light.
                // A light pattern's two indices are the named record's own ramp too (FUN_0001A024 looks the
                // name up at load and FUN_0001A165 reads its +0x10/+0x14): "SDOrangeLight" on the ceiling
                // lights and "SDFloorLight" on the road cells, whose bases differ per track (0..128 for
                // SDOrangeLight, 132 on NEWYORK's SDFloorLight).  The old constants were CAN's values.
                int paletteIndex = material >= 0 && materials != null ? record.Red : 0;
                int paletteTop = material >= 0 && materials != null ? record.ShadeGreen : 0;
                // a material is the overlay layer when most of its panels lie on another surface: the rank
                // then applies to the whole sheet, which is what the river needs (one continuous surface)
                int order = rankOfGroup[g];
                groups.Add(new TrackMeshGroup(material, name, paletteIndex, groupTextures[g], order, coveredOfGroup[g] > 0,
                                            overlayOfGroup[g] * 2 > drawnOfGroup[g], paletteTop, groupOffsets[g],
                                            isLight, groupShaded[g], groupFlatShade[g], groupPaletteBelow[g],
                                            groupPulse[g], groupNoiseMasks[g], groupViewDepthBiases[g])
                           { TriangleCount = triangles[g].Count / 3 });
                submeshes.Add(triangles[g]);
            }

            var mesh = new Mesh { name = meshName };
            if (corners > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = positions;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.colors32 = colors;
            mesh.uv2 = paintOrder.ToArray();
            mesh.uv3 = panelChannel;
            mesh.uv4 = shadeChannel;

            mesh.subMeshCount = Math.Max(1, submeshes.Count);
            for (int i = 0; i < submeshes.Count; i++) mesh.SetTriangles(submeshes[i], i);
            if (submeshes.Count == 0) mesh.SetTriangles(new int[0], 0);
            mesh.RecalculateBounds();

            return new TrackMeshResult(mesh, groups, placements.Count, panels, corners, skipped, clamped,
                                       cornerSources, panelInstances);
        }

        /// <summary>
        /// The fill table a panel's flag byte `+0x09` names, or null when the panel is an ordinary one -
        /// its mode has no fill in the code or its table has not been read yet.  A panel with *fewer*
        /// corners than the block expects keeps the flat fill (the original would project past the end of
        /// its corner list); a panel with more is fine, because `FUN_0003F32A` projects exactly the
        /// descriptor's corner count and ignores the rest - CAN's bridge has one five-corner panel that
        /// draws the same 4-corner pattern as its neighbours.
        ///
        /// A panel that is not understood stays an ordinary flat surface (never an invented pattern).
        /// </summary>
        public static TrackPatternTable PatternFor(TrackPanel panel, MaterialFile materials, int borderMaterial)
        {
            if (panel == null) return null;
            // `FUN_0003948c` sends a wide panel with a picture through `FUN_00019e0d` (the texture
            // blit) and never reaches the mode dispatch `FUN_0003f2c8`: a panel that shows a sprite
            // draws that picture, not a fill pattern over it.  Only flat panels (or wide ones whose
            // record names no picture) take the mode tables.
            if (HasTexture(panel, materials)) return null;
            var pattern = TrackPatternTable.For(panel.Unknown09);
            if (pattern == null || panel.Indices.Count < pattern.CornerCount) return null;
            // A pattern with border passes still needs the SDYellow record; mode 0x90 has none (it uses
            // "SDRoadLine", which the original treats as record 0 when the library lacks it).
            if (pattern.UsesBorder && borderMaterial < 0) return null;
            return pattern;
        }

        /// <summary>
        /// The material a named pass draws in.  `FUN_0003F15C` stores 0 in each named-material global
        /// before its lookup and only overwrites on success, so a missing name falls back to record 0,
        /// while SDYellow keeps the port's existing "no border record, no pattern" rule.
        /// </summary>
        static int PassMaterial(TrackPatternPass pass, int borderMaterial, MaterialFile materials)
        {
            if (pass.MaterialName == null) return 0;
            if (pass.Border) return borderMaterial >= 0 ? borderMaterial : 0;
            int found = FindRecord(materials, pass.MaterialName);
            return found >= 0 ? found : 0;
        }

        /// <summary>
        /// The ceiling-light table a panel's flag byte `+0x09` names (mode 0x01), or null.  Its block expects
        /// four corners, so a panel with fewer keeps the ordinary fill (extra corners are ignored, as above).
        /// </summary>
        public static TrackLightTable LightFor(TrackPanel panel, MaterialFile materials)
        {
            if (panel == null) return null;
            if (HasTexture(panel, materials)) return null;
            var lights = TrackLightTable.For(panel.Unknown09);
            if (lights == null || panel.Indices.Count < lights.CornerCount) return null;
            return lights;
        }

        /// <summary>True for a wide panel whose material record names a picture - the texture path of the walker.</summary>
        static bool HasTexture(TrackPanel panel, MaterialFile materials) =>
            panel.HasWideEntries && materials != null && panel.MaterialIndex >= 0 &&
            panel.MaterialIndex < materials.Count &&
            !string.IsNullOrEmpty(materials.Materials[panel.MaterialIndex].TextureName);

        /// <summary>
        /// The index of the .MAT record a strip fill searches its material table for by name
        /// (`FUN_0001A05F`: four dwords of each 0x54-byte runtime entry compared against a constant; measured
        /// 15 = "SDYellow" on every strip panel of a CAN race), or -1 when the library has no such record -
        /// then the strips are not built and those panels keep their ordinary flat fill.
        /// </summary>
        public static int FindBorderMaterial(MaterialFile materials) =>
            FindRecord(materials, TrackPatternTable.BorderMaterialName);

        /// <summary>
        /// The index of the .MAT record a mode looks up by name (`FUN_0001A024`, which uppercases and
        /// compares 16-byte names, so the match is case-insensitive here), or -1 when the library has no
        /// such record.  The light modes use it for "SDOrangeLight" (ceiling lights, mode 0x01) and
        /// "SDFloorLight" (road cells, mode 0x8F).
        /// </summary>
        public static int FindRecord(MaterialFile materials, string name)
        {
            if (materials == null || string.IsNullOrEmpty(name)) return -1;
            for (int i = 0; i < materials.Count; i++)
                if (string.Equals(materials.Materials[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    return i;
            return -1;
        }

        /// <summary>
        /// Two triangles for a quad of four consecutive vertices, wound so the triangle turns the way
        /// <paramref name="normal"/> does.  Used for the ceiling lights, whose slot ring is not ordered like
        /// the panel's corners: ear clipping would fall back to the ring order and leave them facing away.
        /// </summary>
        static void TriangulateQuad(List<int> list, Vector3[] positions, int first, Vector3 normal)
        {
            var a = positions[first];
            var b = positions[first + 1];
            var c = positions[first + 2];
            var d = positions[first + 3];
            bool forward = Vector3.Dot(Vector3.Cross(b - a, c - a), normal) >= 0f;
            if (forward)
            {
                list.Add(first); list.Add(first + 1); list.Add(first + 2);
                list.Add(first); list.Add(first + 2); list.Add(first + 3);
            }
            else
            {
                list.Add(first); list.Add(first + 2); list.Add(first + 1);
                list.Add(first); list.Add(first + 3); list.Add(first + 2);
            }
        }

        static Vector3 PatternPoint(TrackPatternTable pattern, int slot, Vector3[] corners, int count)
        {
            var lambda = pattern.Lambda(slot);
            var position = Vector3.zero;
            for (int j = 0; j < count; j++) position += corners[j] * lambda[j];
            return position;
        }

        static Vector3 PatternPoint(TrackLightTable lights, int slot, Vector3[] corners, int count)
        {
            var lambda = lights.Lambda(slot);
            var position = Vector3.zero;
            for (int j = 0; j < count; j++) position += corners[j] * lambda[j];
            return position;
        }

        static float LongestEdge(Vector3[] corners)
        {
            float longest = 0f;
            for (int i = 0; i < corners.Length; i++)
                for (int j = i + 1; j < corners.Length; j++)
                    longest = Math.Max(longest, (corners[j] - corners[i]).magnitude);
            return longest;
        }

        static void Put(ref int at, Vector3[] positions, Vector3[] normals, Vector2[] uvs, Color32[] colors,
                        List<Vector2> paintOrder, TrackCornerSource[] cornerSources, Vector2[] panelChannel,
                        Vector2[] shadeChannel, Vector3 position, Vector3 normal, Vector2 uv, Color32 tint,
                        Vector2 paint, Vector2 shade, int panelId, int slotIndex, TrackSlot slot, int panelIndex,
                        TrackPanel panel, int cornerIndex, int material, float recess = 0f)
        {
            positions[at] = position;
            normals[at] = normal;
            uvs[at] = uv;
            colors[at] = tint;
            paintOrder.Add(paint);
            panelChannel[at] = new Vector2(panelId, recess);
            shadeChannel[at] = shade;
            cornerSources[at] = new TrackCornerSource(slotIndex, slot.Offset, slot.BoxOffset, panelIndex,
                                                      panel.Offset, cornerIndex, material, panel.Flags,
                                                      panel.Unknown09, panelId);
            at++;
        }

        /// <summary>
        /// Triangulates one panel.  The corners are planar (measured: 0 of 8 850 panels bends by more than
        /// 1/16 unit) but 158 of them are concave, and a fan over a concave polygon covers area outside it -
        /// so the corners are ear-clipped in the panel's own plane.  The winding follows the stored normal:
        /// the corner list is walked in whichever direction turns with it.  A collinear corner is clipped
        /// without a triangle (303 panels have one, so a fan would emit slivers), and a polygon ear clipping
        /// cannot finish (self-intersecting, which none of the shipped panels are) falls back to a fan.
        /// </summary>
        static void Triangulate(List<int> list, Vector3[] positions, int first, int count, Vector3 normal)
        {
            var n = normal.normalized;
            Vector3 u;
            var edge = positions[first + 1] - positions[first];
            if (edge.sqrMagnitude > 1e-8f) u = (edge - n * Vector3.Dot(edge, n));
            else u = Vector3.Cross(n, Vector3.right);
            if (u.sqrMagnitude < 1e-12f) u = Vector3.Cross(n, Vector3.up);
            if (u.sqrMagnitude < 1e-12f)
            {
                Fan(list, positions, first, count);
                return;
            }
            u = u.normalized;
            var v = Vector3.Cross(n, u);

            var origin = positions[first];
            var flat = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                var rel = positions[first + i] - origin;
                flat[i] = new Vector2(Vector3.Dot(rel, u), Vector3.Dot(rel, v));
            }

            // the corner list, in the direction that turns with the normal
            var remaining = new List<int>(count);
            if (SignedArea(flat) >= 0f) for (int i = 0; i < count; i++) remaining.Add(i);
            else for (int i = count - 1; i >= 0; i--) remaining.Add(i);

            var emitted = 0;
            while (remaining.Count > 3)
            {
                bool clipped = false;
                for (int i = 0; i < remaining.Count; i++)
                {
                    int a = remaining[(i + remaining.Count - 1) % remaining.Count];
                    int b = remaining[i];
                    int c = remaining[(i + 1) % remaining.Count];
                    float turn = Cross2(flat[a], flat[b], flat[c]);
                    if (Math.Abs(turn) < 1e-6f)
                    {
                        remaining.RemoveAt(i);         // a straight corner: no triangle for it
                        clipped = true;
                        break;
                    }
                    if (turn < 0f) continue;           // reflex
                    bool contains = false;
                    foreach (int other in remaining)
                    {
                        if (other == a || other == b || other == c) continue;
                        if (Cross2(flat[a], flat[b], flat[other]) > 0f &&
                            Cross2(flat[b], flat[c], flat[other]) > 0f &&
                            Cross2(flat[c], flat[a], flat[other]) > 0f) { contains = true; break; }
                    }
                    if (contains) continue;

                    list.Add(first + a);
                    list.Add(first + b);
                    list.Add(first + c);
                    emitted++;
                    remaining.RemoveAt(i);
                    clipped = true;
                    break;
                }
                if (clipped) continue;

                Fan(list, positions, first, count);    // cannot finish: keep the file order
                return;
            }

            if (remaining.Count == 3 &&
                Math.Abs(Cross2(flat[remaining[0]], flat[remaining[1]], flat[remaining[2]])) > 1e-6f)
            {
                list.Add(first + remaining[0]);
                list.Add(first + remaining[1]);
                list.Add(first + remaining[2]);
                emitted++;
            }

            if (emitted == 0) Fan(list, positions, first, count);
        }

        static void Fan(List<int> list, Vector3[] positions, int first, int count)
        {
            var normal = Vector3.Cross(positions[first + 1] - positions[first],
                                       positions[first + 2] - positions[first]);
            for (int v = 1; v + 1 < count; v++)
            {
                list.Add(first);
                if (Vector3.Dot(Vector3.Cross(positions[first + v] - positions[first],
                                              positions[first + v + 1] - positions[first]), normal) >= 0f)
                {
                    list.Add(first + v);
                    list.Add(first + v + 1);
                }
                else
                {
                    list.Add(first + v + 1);
                    list.Add(first + v);
                }
            }
        }

        static float Cross2(Vector2 a, Vector2 b, Vector2 c) =>
            (b.x - a.x) * (c.y - b.y) - (b.y - a.y) * (c.x - b.x);

        static float SignedArea(Vector2[] points)
        {
            float area = 0f;
            for (int i = 0; i < points.Length; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Length];
                area += a.x * b.y - b.x * a.y;
            }
            return area * 0.5f;
        }
    }
}








