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
using System;
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>One material slot of a built track mesh: a .MAT record and the palette entry it samples.</summary>
    public sealed class TrackMeshGroup
    {
        public TrackMeshGroup(int materialIndex, string materialName, int paletteIndex, string textureId = null)
        {
            MaterialIndex = materialIndex;
            MaterialName = materialName;
            PaletteIndex = paletteIndex;
            TextureId = textureId;
        }

        /// <summary>The panel's +0x0A value: the .MAT record index.</summary>
        public int MaterialIndex { get; }
        /// <summary>The record's name ("Rock 1 Bottom", "TrackFloor1", ...).</summary>
        public string MaterialName { get; }
        /// <summary>The nearest track-palette entry to the record's RGB (0 when it has no record).</summary>
        public int PaletteIndex { get; }
        /// <summary>
        /// The record's texture family resolved to one archive entry ("candk11.spr"), or null when the
        /// record names no texture and the panel is a flat palette surface.
        /// </summary>
        public string TextureId { get; }
        /// <summary>How many triangles the group holds (for logging and tests).</summary>
        public int TriangleCount { get; set; }
        public override string ToString() => MaterialName + " x" + TriangleCount + " @" + PaletteIndex +
                                             (string.IsNullOrEmpty(TextureId) ? "" : " " + TextureId);
    }

    public sealed class TrackMeshResult
    {
        public TrackMeshResult(Mesh mesh, IReadOnlyList<TrackMeshGroup> groups, int slots, int panels, int corners,
                               int skippedPanels, int clampedPanels)
        {
            Mesh = mesh;
            Groups = groups;
            Slots = slots;
            Panels = panels;
            Corners = corners;
            SkippedPanels = skippedPanels;
            ClampedPanels = clampedPanels;
        }

        public Mesh Mesh { get; }
        public IReadOnlyList<TrackMeshGroup> Groups { get; }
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
        /// The panel's texture coordinate as Unity samples it.  The panel's V counts down the picture from
        /// its top row - the order the .SPR files are stored in and the one the original's blitter uses -
        /// while <see cref="SpriteTexture.Build"/> uploads row 0 at the top of the texture, i.e. V = 1, so V
        /// is flipped here.  U needs no change: the panel's U counts rightwards, as the picture does.
        /// </summary>
        public static Vector2 TextureCoordinate(TrackTexCoord uv) => new Vector2(uv.TextureU, 1f - uv.TextureV);

        /// <summary>
        /// The panels that become triangles.  Two kinds are the *closure* of a cell rather than scenery and
        /// are left out (docs/race-screen.md section 9, provisional until the renderer's gate is read): the
        /// placeholder material `Dummy`, and a downward-facing panel with no texture - the cell's lid,
        /// where the sky is.  A textured roof is scenery and stays.
        /// </summary>
        public static bool IsDrawn(TrackPanel panel, MaterialFile materials)
        {
            if (panel == null) return false;

            if (materials != null && panel.MaterialIndex >= 0 && panel.MaterialIndex < materials.Count)
            {
                var record = materials.Materials[panel.MaterialIndex];
                if (string.Equals(record.Name, "Dummy", StringComparison.OrdinalIgnoreCase)) return false;
                if (panel.NormalY <= -11469 && string.IsNullOrEmpty(record.TextureName)) return false;
                return true;
            }

            // no material library: only the facing can be judged
            return panel.NormalY > -11469;
        }

        /// <summary>
        /// Builds one mesh for the whole track: every slot the graph reaches, its box's panels as triangle
        /// fans, one submesh per .MAT record the panels name.  <paramref name="materials"/> may be null (then
        /// every panel falls back to record 0 and the group is named "NONE").
        /// </summary>
        public static TrackMeshResult Build(TrackSlotGraph graph, TrackGeometry geometry, MaterialFile materials,
                                            PaletteFile palette, string meshName = "track",
                                            Func<string, string> resolveTexture = null)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            if (geometry == null) throw new ArgumentNullException(nameof(geometry));

            // pass 1: the material slots, in the order the slots first name them (the file's own order, so
            // the submesh order follows the course)
            var groupOfMaterial = new Dictionary<int, int>();
            var groupMaterials = new List<int>();
            var textureOfMaterial = new Dictionary<int, string>();
            int corners = 0, panels = 0, skipped = 0, clamped = 0;
            var placements = new List<KeyValuePair<TrackSlot, TrackBoxGeometry>>();

            // Every track's material 0 is the placeholder `Dummy` (CAN: rgb 250,250,0, no texture) - the
            // panels that close each track segment's box - and every cell's top face is a downward-facing
            // panel with no texture (CAN's `TrackRoof1`, rgb 2,8,0).  Both are the box's closure, not
            // scenery: the original's Arizona screen has neither surface, and the renderer's own gate for
            // them is not read yet (docs/race-screen.md section 9).  IsDrawn carries that rule and is the
            // only place it lives, so the tests count the kept panels with the same call.
            foreach (var slot in graph.Slots)
            {
                TrackBoxGeometry box;
                if (slot.BoxOffset == 0 || !geometry.Boxes.TryGetValue(slot.BoxOffset, out box)) continue;
                placements.Add(new KeyValuePair<TrackSlot, TrackBoxGeometry>(slot, box));
                foreach (var panel in box.Panels)
                {
                    if (panel.Indices.Count < 3 || !IsDrawn(panel, materials))
                    {
                        skipped++;
                        continue;
                    }
                    panels++;
                    corners += panel.Indices.Count;
                    int material = panel.MaterialIndex;
                    if (materials == null || material < 0 || material >= materials.Count)
                    {
                        if (materials != null) clamped++;
                        material = 0;
                    }
                    if (groupOfMaterial.ContainsKey(material)) continue;
                    groupOfMaterial.Add(material, groupMaterials.Count);
                    groupMaterials.Add(material);
                    if (materials != null && resolveTexture != null &&
                        !string.IsNullOrEmpty(materials.Materials[material].TextureName))
                        textureOfMaterial[material] = resolveTexture(materials.Materials[material].TextureName);
                }
            }

            var triangles = new List<int>[groupMaterials.Count];
            for (int g = 0; g < triangles.Length; g++) triangles[g] = new List<int>(256);

            var positions = new Vector3[corners];
            var normals = new Vector3[corners];
            var uvs = new Vector2[corners];
            var colors = new Color32[corners];
            var tintByGroup = new Color32[groupMaterials.Count];

            int at = 0;
            foreach (var placement in placements)
            {
                var slot = placement.Key;
                var box = placement.Value;
                float originX = slot.Origin.X, originY = slot.Origin.Y, originZ = slot.Origin.Z;

                foreach (var panel in box.Panels)
                {
                    int n = panel.Indices.Count;
                    if (n < 3 || !IsDrawn(panel, materials)) continue;

                    int material = panel.MaterialIndex;
                    if (materials == null || material < 0 || material >= materials.Count) material = 0;
                    int group = groupOfMaterial[material];
                    var record = materials != null ? materials.Materials[material] : default(MaterialRecord);
                    // A textured panel shows its picture, not the record's colour: the .MAT RGB is how the
                    // original shades a *flat* panel (mat.md, the runtime table's shade fields), and tinting
                    // a picture by it turns CAN's water green - the record is (166,170,9), the water texture
                    // is blue.  So the vertex colour of a textured group is white; a flat group carries the
                    // nearest palette index instead (see the group list below).
                    tintByGroup[group] = textureOfMaterial.ContainsKey(material)
                        ? new Color32(255, 255, 255, 255)
                        : materials != null
                            ? new Color32((byte)record.Red, (byte)record.Green, (byte)record.Blue, 255)
                            : new Color32(255, 255, 255, 255);

                    var normal = new Vector3(panel.NormalX * DirectionScale, panel.NormalY * DirectionScale,
                                             panel.NormalZ * DirectionScale);
                    int first = at;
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
                        at++;
                    }

                    var list = triangles[group];
                    Triangulate(list, positions, first, n, normal);
                }
            }

            var groups = new List<TrackMeshGroup>(groupMaterials.Count);
            var submeshes = new List<List<int>>(groupMaterials.Count);
            for (int g = 0; g < groupMaterials.Count; g++)
            {
                if (triangles[g].Count == 0) continue;      // a group always has triangles; kept for safety
                int material = groupMaterials[g];
                string name = materials != null ? materials.Materials[material].Name : "NONE";
                var record = materials != null ? materials.Materials[material] : default(MaterialRecord);
                int paletteIndex = materials != null && palette != null
                    ? ShpMeshBuilder.NearestPaletteIndex(palette, record.Red, record.Green, record.Blue)
                    : 0;
                string textureId = null;
                if (materials != null && resolveTexture != null && !string.IsNullOrEmpty(record.TextureName))
                    textureId = resolveTexture(record.TextureName);
                groups.Add(new TrackMeshGroup(material, name, paletteIndex, textureId) { TriangleCount = triangles[g].Count / 3 });                submeshes.Add(triangles[g]);
            }

            var mesh = new Mesh { name = meshName };
            if (corners > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = positions;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.colors32 = colors;

            mesh.subMeshCount = Math.Max(1, submeshes.Count);
            for (int i = 0; i < submeshes.Count; i++) mesh.SetTriangles(submeshes[i], i);
            if (submeshes.Count == 0) mesh.SetTriangles(new int[0], 0);
            mesh.RecalculateBounds();

            return new TrackMeshResult(mesh, groups, placements.Count, panels, corners, skipped, clamped);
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
