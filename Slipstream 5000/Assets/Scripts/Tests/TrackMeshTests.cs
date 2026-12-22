// The track mesh the decoders build (docs/formats/trc-geometry.md "the mesh", docs/unity-plan.md Step 2).
// The numbers come from the files and from the host suite's structural proof; here they are checked as
// Unity sees them - vertices, submeshes, UVs, normals and the palette LUT - and the triangle order is
// checked against the panel normal it was built from.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using UnityEngine;

namespace Slipstream.Tests
{
    public class TrackMeshTests
    {
        static string Archive()
        {
            string path = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            return File.Exists(path) ? path : null;
        }

        static byte[] Entry(string name, string extension)
        {
            using (var archive = ResArchive.Open(Archive()).Value)
            {
                var read = archive.Read(ContentId.FromEntry(name, extension));
                Assert.IsTrue(read.Ok, read.Problem?.ToString());
                return read.Value;
            }
        }

        /// <summary>
        /// Opens the content source for the runtime-path check: the project's settings when they name a
        /// source, otherwise <c>res/game</c> - the same rule as <c>ShipColourTests.OpenStore</c>.
        /// </summary>
        static bool OpenStore()
        {
            if (ContentRuntime.Ready) return true;

            var settings = UnityEditor.AssetDatabase.LoadAssetAtPath<ContentSettings>(ContentSetup.SettingsPath);
            if (settings != null && !string.IsNullOrEmpty(settings.ResolveSourcePath()))
                return ContentPreview.EnsureStarted(settings);

            if (Archive() == null) return false;

            var probe = ScriptableObject.CreateInstance<ContentSettings>();
            probe.hideFlags = HideFlags.DontSave;
            probe.SetPaths(Path.Combine(BuildAudit.RepositoryRoot(), "res", "game"), null);
            return ContentPreview.EnsureStarted(probe);
        }

        static TrackMeshResult BuildTrack(string name, bool withTextures = false)
        {
            var trd = Entry(name, ".TRD");
            var graph = TrackSlotGraph.Parse(trd, name + ".TRD");
            Assert.IsTrue(graph.Ok, graph.Problem?.ToString());
            var scenery = TrackScenery.Parse(trd, name + ".TRD");
            Assert.IsTrue(scenery.Ok, scenery.Problem?.ToString());
            var materials = MaterialFile.Parse(Entry(name, ".MAT"), name + ".MAT");
            Assert.IsTrue(materials.Ok, materials.Problem?.ToString());
            var geometry = TrackGeometry.Parse(Entry(name, ".TRC"),
                                               TrackMeshBuilder.BoxOffsets(graph.Value, scenery.Value), name + ".TRC",
                                               materials.Value);
            Assert.IsTrue(geometry.Ok, geometry.Problem?.ToString());
            var palette = PaletteFile.ParseTrackPalette(Entry(name, ".PAL"), name + ".PAL");
            Assert.IsTrue(palette.Ok, palette.Problem?.ToString());

            // with a resolver the groups carry their texture id, which is what the hydration and the bake do;
            // the two variants of a family resolve to *different* pictures, as the real one does
            Func<string, bool, string> resolve = withTextures
                ? (family, covered) => family + (covered ? "#cut-out" : "")
                : (Func<string, bool, string>)null;
            return TrackMeshBuilder.Build(graph.Value, geometry.Value, materials.Value, palette.Value, name, resolve,
                                          scenery.Value);
        }

        /// <summary>
        /// The panels the mesh should carry, counted from the files with the builder's own rule
        /// (<see cref="TrackMeshBuilder.IsDrawn"/>): the `Dummy` shells and the untextured cell lids are
        /// left out, everything else is drawn, from both of a box's panel lists - the second one (the
        /// scenery list) is gated on `flags &amp; 0x15` instead of `flags &amp; 0x05`.  Returns the panel
        /// count and the corners, and the total the files hold, so a test can tell "the rule removed these"
        /// from "the builder lost some".
        /// </summary>
        static void CountPanels(string name, out int keptPanels, out int keptCorners, out int totalPanels)
        {
            var trd = Entry(name, ".TRD");
            var graph = TrackSlotGraph.Parse(trd, name + ".TRD");
            Assert.IsTrue(graph.Ok, graph.Problem?.ToString());
            var scenery = TrackScenery.Parse(trd, name + ".TRD");
            Assert.IsTrue(scenery.Ok, scenery.Problem?.ToString());
            var materials = MaterialFile.Parse(Entry(name, ".MAT"), name + ".MAT");
            Assert.IsTrue(materials.Ok, materials.Problem?.ToString());
            var geometry = TrackGeometry.Parse(Entry(name, ".TRC"),
                                               TrackMeshBuilder.BoxOffsets(graph.Value, scenery.Value), name + ".TRC",
                                               materials.Value);
            Assert.IsTrue(geometry.Ok, geometry.Problem?.ToString());

            keptPanels = 0;
            keptCorners = 0;
            totalPanels = 0;
            foreach (var slot in TrackMeshBuilder.Placements(graph.Value, scenery.Value))
            {
                TrackBoxGeometry box;
                if (slot.BoxOffset == 0 || !geometry.Value.Boxes.TryGetValue(slot.BoxOffset, out box)) continue;
                for (int panelIndex = 0; panelIndex < box.PanelCount; panelIndex++)
                {
                    var panel = box.PanelAt(panelIndex);
                    totalPanels++;
                    if (panel.Indices.Count < 3 ||
                        !TrackMeshBuilder.IsDrawn(panel, materials.Value, box.IsSceneryPanel(panelIndex))) continue;
                    keptPanels++;
                    // a strip panel draws the pass polygons of its slot block instead of its own polygon
                    var pattern = TrackMeshBuilder.PatternFor(panel, materials.Value,
                                                              TrackMeshBuilder.FindBorderMaterial(materials.Value));
                    var lights = TrackMeshBuilder.LightFor(panel, materials.Value);
                    // a low fill mode draws its pattern over the panel's own polygon, a high one replaces it
                    keptCorners += pattern != null
                                 ? pattern.VertexCount + (panel.Unknown09 < 0x80 ? panel.Indices.Count : 0)
                                 : lights != null ? panel.Indices.Count + lights.VertexCount
                                 : panel.Indices.Count;
                }
            }
        }


        [Test]
        public void NorwayBecomesOneMeshWithOneSubmeshPerMaterial()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var built = BuildTrack("NORWAY");
            try
            {
                Assert.AreEqual(82, built.Slots);

                // the mesh carries every panel the rule keeps, and only those: the `Dummy` shells and the
                // untextured lids are the difference (docs/race-screen.md section 9)
                int keptPanels, keptCorners, totalPanels;
                CountPanels("NORWAY", out keptPanels, out keptCorners, out totalPanels);
                Assert.AreEqual(976, totalPanels);
                Assert.AreEqual(keptPanels, built.Panels);
                Assert.AreEqual(keptCorners, built.Corners);
                Assert.AreEqual(totalPanels - keptPanels, built.SkippedPanels);
                Assert.Less(keptPanels, totalPanels, "the closure panels are what the rule removes");

                // a corner per panel corner, one submesh per .MAT record the panels name
                Assert.AreEqual(built.Corners, built.Mesh.vertexCount);
                Assert.AreEqual(built.Groups.Count, built.Mesh.subMeshCount);
                Assert.That(built.Groups.Count, Is.InRange(20, 50));

                var names = new List<string>();
                foreach (var group in built.Groups) names.Add(group.MaterialName);
                Assert.Contains("Rock 1 Bottom", names);
                Assert.Contains("TrackFloor1", names);
                Assert.Contains("Tunnel1", names);

                // every group resolved to a palette entry from the .PAL's 248 and carries triangles
                foreach (var group in built.Groups)
                {
                    Assert.That(group.PaletteIndex, Is.InRange(0, PaletteFile.TrackPaletteEntries - 1));
                    Assert.Greater(group.TriangleCount, 0, group.MaterialName);
                }

                // the corners are the pool vertices plus their slot's origin, in the game's own axes
                var offsetX = built.Mesh.bounds.center.x;
                Assert.That(offsetX, Is.Not.EqualTo(0f).Within(0.001f),
                            "the slot origins are what put the course somewhere other than the origin");
                Assert.Greater(built.Mesh.bounds.size.x, 10f);
                Assert.Greater(built.Mesh.bounds.size.y, 1f);
                Assert.Greater(built.Mesh.bounds.size.z, 10f);

                // wide panels carry their texture coordinates, flat ones carry none
                var uvs = built.Mesh.uv;
                bool sawFullUv = false, sawZeroUv = false;
                foreach (var uv in uvs)
                {
                    Assert.That(uv.x, Is.InRange(0f, 1.0001f));
                    Assert.That(uv.y, Is.InRange(0f, 1.0001f));
                    if (uv.x > 0.4f && uv.y > 0.4f) sawFullUv = true;
                    if (uv == Vector2.zero) sawZeroUv = true;
                }
                Assert.IsTrue(sawFullUv, "a wide panel's corners reach the far side of its texture");
                Assert.IsTrue(sawZeroUv, "a flat panel has no texture coordinates");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>
        /// A strip panel (the tunnel floor and the start line, mode 0x89/0x8A) is not drawn as its own
        /// polygon: the mode fills three slot polygons out of a 29-slot block whose slots are a dyadic
        /// subdivision of the panel, then six spans.  The fractions below are the ones the running game was
        /// measured on (docs/formats/trc-geometry.md, "the strip pattern").
        /// </summary>
        [Test]
        public void TheStripBlockIsThePanelsDyadicSubdivision()
        {
            var pattern = TrackPatternTable.For(0x89);
            Assert.IsNotNull(pattern, "mode 0x89 is transcribed");
            Assert.AreSame(pattern, TrackPatternTable.For(0x8A), "0x8A's tables are a copy of 0x89's");
            Assert.AreEqual(3, pattern.CornerCount);
            Assert.AreEqual(29, pattern.BlockSize);
            Assert.AreEqual(3, pattern.Passes.Count);
            Assert.AreEqual(6, pattern.Spans.Count);

            // slot 3 is the midpoint of the panel's first two corners: measured in the running game, the
            // record's projected x was (-59164 + 62864)/2 = 1850 = the projected midpoint of corners 0 and 1
            var midpoint = pattern.Lambda(3);
            Assert.That(midpoint[0], Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(midpoint[1], Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(midpoint[2], Is.EqualTo(0f).Within(1e-6f));

            // every slot is a weight over the three corners summing to one
            for (int slot = 0; slot < pattern.BlockSize; slot++)
            {
                var lambda = pattern.Lambda(slot);
                Assert.That(lambda[0] + lambda[1] + lambda[2], Is.EqualTo(1f).Within(1e-5f), "slot " + slot);
                Assert.That(lambda[0], Is.InRange(-1e-5f, 1f + 1e-5f), "slot " + slot);
                Assert.That(lambda[1], Is.InRange(-1e-5f, 1f + 1e-5f), "slot " + slot);
                Assert.That(lambda[2], Is.InRange(-1e-5f, 1f + 1e-5f), "slot " + slot);
            }

            // the two border passes are the bands at lambda1 <= 1/8 (along the edge corner0-corner2) and at
            // lambda1 >= 7/8 (the sliver at corner 1); the body is what lies between them
            for (int p = 0; p < pattern.Passes.Count; p++)
            {
                var pass = pattern.Passes[p];
                for (int s = 0; s < pass.Slots.Count; s++)
                {
                    float l1 = pattern.Lambda(pass.Slots[s])[1];
                    if (!pass.Border) Assert.That(l1, Is.InRange(1f / 8f - 1e-5f, 7f / 8f + 1e-5f),
                                                  "body slot " + s);
                    else if (p == 0) Assert.That(l1, Is.InRange(-1e-5f, 1f / 8f + 1e-5f), "first border slot " + s);
                    else Assert.That(l1, Is.InRange(7f / 8f - 1e-5f, 1f + 1e-5f), "second border slot " + s);
                }
            }

            // the six spans are the transverse lines at lambda0 = k/8, each running from lambda1 = 1/8 to the
            // edge corner1-corner2 (lambda0 + lambda1 = 1): the staircase that reads as the "ramp" on screen
            for (int s = 0; s < pattern.Spans.Count; s++)
            {
                var span = pattern.Spans[s];
                var from = pattern.Lambda(span.From);
                var to = pattern.Lambda(span.To);
                Assert.That(from[0], Is.EqualTo((s + 1) / 8f).Within(1e-5f), "span " + s);
                Assert.That(to[0], Is.EqualTo((s + 1) / 8f).Within(1e-5f), "span " + s);
                Assert.That(Math.Min(from[1], to[1]), Is.EqualTo(1f / 8f).Within(1e-5f), "span " + s);
                Assert.That(Math.Max(from[1], to[1]), Is.EqualTo(1f - (s + 1) / 8f).Within(1e-5f), "span " + s);
                Assert.AreEqual(s % 2 == 0 ? 1 : -1, span.Offset, "the spans alternate the ramp step");
            }
        }

        /// <summary>
        /// The strip fills cover the panel they replace: CAN's tunnel floor panel (slot 0x87A, box 0x6543,
        /// panel 9, `+0x09` = 0x89) is a triangle, and the mode splits it into the band along the
        /// corner0-corner2 edge (lambda1 &lt;= 1/8, border, SDYellow), the sliver at corner 1
        /// (lambda1 &gt;= 7/8, border) and the trapezoid between them (body, TrackFloor1).  Their areas are
        /// 15/64, 1/64 and 48/64 of the panel's, which is what this measures from the emitted mesh - so this
        /// is the check that the slot geometry lands on the panel, in the right proportions.
        /// </summary>
        [Test]
        public void TheStripPassesCoverThePanelTheyReplace()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var built = BuildTrack("CAN");
            try
            {
                var graph = TrackSlotGraph.Parse(Entry("CAN", ".TRD"), "CAN.TRD").Value;
                var offsets = new List<int>();
                foreach (var slot in graph.Slots)
                    if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
                var geometry = TrackGeometry.Parse(Entry("CAN", ".TRC"), offsets, "CAN.TRC").Value;
                var materials = MaterialFile.Parse(Entry("CAN", ".MAT"), "CAN.MAT").Value;

                // the panel's own corners, as the mesh composes them
                TrackSlot floorSlot = default(TrackSlot);
                bool foundFloor = false;
                foreach (var slot in graph.Slots)
                    if (slot.Offset == 0x087A) { floorSlot = slot; foundFloor = true; }
                Assert.IsTrue(foundFloor, "CAN has the tunnel floor's slot");
                var box = geometry.Boxes[floorSlot.BoxOffset];
                Assert.AreEqual(0x6543, floorSlot.BoxOffset, "the tunnel floor's box");
                var panel = box.Panels[9];
                Assert.AreEqual(0x89, panel.Unknown09, "the floor panel runs the strip mode");
                Assert.AreEqual(3, panel.Indices.Count, "a triangular panel");
                var corners = new Vector3[3];
                for (int v = 0; v < 3; v++)
                {
                    var vertex = box.Pool.Vertices[panel.Indices[v]];
                    corners[v] = new Vector3((float)(floorSlot.Origin.X + vertex.WorldX),
                                             (float)(floorSlot.Origin.Y + vertex.WorldY),
                                             (float)(floorSlot.Origin.Z + vertex.WorldZ));
                }
                float panelArea = Vector3.Cross(corners[1] - corners[0], corners[2] - corners[0]).magnitude * 0.5f;
                Assert.Greater(panelArea, 1f, "the floor panel is a real piece of the road");

                float body = 0f, border = 0f;
                var vertices = built.Mesh.vertices;
                for (int g = 0; g < built.Groups.Count; g++)
                {
                    var group = built.Groups[g];
                    if (group.PaletteOffset != 0) continue;          // the spans are lines, not coverage
                    bool isBorder = group.MaterialName == TrackPatternTable.BorderMaterialName;
                    int[] triangles = built.Mesh.GetTriangles(g);
                    for (int t = 0; t < triangles.Length; t += 3)
                    {
                        var source = built.CornerSources[triangles[t]];
                        if (source.BoxOffset != floorSlot.BoxOffset || source.PanelIndex != 9) continue;
                        var a = vertices[triangles[t]];
                        var b = vertices[triangles[t + 1]];
                        var c = vertices[triangles[t + 2]];
                        float area = Vector3.Cross(b - a, c - a).magnitude * 0.5f;
                        if (isBorder) border += area; else body += area;
                    }
                }
                Assert.That(border, Is.EqualTo(panelArea * 16f / 64f).Within(panelArea * 0.002f),
                            "the band along one edge (15/64) and the sliver at the far corner (1/64)");
                Assert.That(body, Is.EqualTo(panelArea * 48f / 64f).Within(panelArea * 0.01f),
                            "the body is the trapezoid between them");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>
        /// The strip fills cover the panel they replace, in the 4-corner mode: CAN's canyon floor panel
        /// (slot 0x88, box 0xAC66, panel 2, `+0x09` = 0x86) is a quad whose strip is the two border bands
        /// (`v &lt;= 1/8` and `v &gt;= 7/8`, SDYellow) and the body between them (TrackFloor1).  The middle
        /// pass record is four slots - `0x40BAC` holds 8, 13, 2, **3**, the far-left corner - and read as
        /// three it leaves a triangular hole along one long edge: 6% of the panel uncovered, widest at the
        /// far edge, which renders as a crack that widens towards the camera.  So this samples the panel's
        /// own quad and asks the emitted passes to cover it.
        /// </summary>
        [Test]
        public void TheFourCornerStripTilesItsPanel()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var built = BuildTrack("CAN");
            try
            {
                var graph = TrackSlotGraph.Parse(Entry("CAN", ".TRD"), "CAN.TRD").Value;
                var offsets = new List<int>();
                foreach (var slot in graph.Slots)
                    if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
                var geometry = TrackGeometry.Parse(Entry("CAN", ".TRC"), offsets, "CAN.TRC").Value;

                TrackSlot floorSlot = default(TrackSlot);
                bool found = false;
                foreach (var slot in graph.Slots)
                    if (slot.Offset == 0x88) { floorSlot = slot; found = true; }
                Assert.IsTrue(found, "CAN has slot 0x88");
                Assert.AreEqual(0xAC66, floorSlot.BoxOffset, "the box the panel picker named");
                var box = geometry.Boxes[floorSlot.BoxOffset];
                var panel = box.Panels[2];
                Assert.AreEqual(0x86, panel.Unknown09, "the floor panel runs the 4-corner strip mode");
                Assert.AreEqual(4, panel.Indices.Count, "a quad");

                var corners = new Vector3[4];
                for (int v = 0; v < 4; v++)
                {
                    var vertex = box.Pool.Vertices[panel.Indices[v]];
                    corners[v] = new Vector3((float)(floorSlot.Origin.X + vertex.WorldX),
                                             (float)(floorSlot.Origin.Y + vertex.WorldY),
                                             (float)(floorSlot.Origin.Z + vertex.WorldZ));
                }

                // the panel's own plane, and its quad as c0..c1 along one edge and c0..c3 along the other
                var normal = Vector3.Cross(corners[1] - corners[0], corners[3] - corners[0]).normalized;
                var uAxis = (corners[1] - corners[0]).normalized;
                var vAxis = Vector3.Cross(normal, uAxis).normalized;
                Func<Vector3, Vector2> project = point =>
                {
                    var relative = point - corners[0];
                    return new Vector2(Vector3.Dot(relative, uAxis), Vector3.Dot(relative, vAxis));
                };
                Func<float, float, Vector3> surface = (u, v) =>
                    (1f - u) * (1f - v) * corners[0] + u * (1f - v) * corners[1] +
                    u * v * corners[2] + (1f - u) * v * corners[3];

                var passes = new List<Vector2[]>();
                var vertices = built.Mesh.vertices;
                for (int g = 0; g < built.Groups.Count; g++)
                {
                    if (built.Groups[g].PaletteOffset != 0) continue;      // the spans are lines, not coverage
                    var triangles = built.Mesh.GetTriangles(g);
                    for (int t = 0; t < triangles.Length; t += 3)
                    {
                        var source = built.CornerSources[triangles[t]];
                        if (source.BoxOffset != floorSlot.BoxOffset || source.PanelIndex != 2) continue;
                        if (source.SlotOffset != floorSlot.Offset) continue;
                        passes.Add(new[]
                        {
                            project(vertices[triangles[t]]),
                            project(vertices[triangles[t + 1]]),
                            project(vertices[triangles[t + 2]]),
                        });
                    }
                }
                Assert.Greater(passes.Count, 3, "the three passes come out of the block as triangles");

                const int steps = 40;
                int uncovered = 0;
                for (int row = 0; row < steps; row++)
                {
                    float v = (row + 0.5f) / steps;
                    for (int col = 0; col < steps; col++)
                    {
                        float u = (col + 0.5f) / steps;
                        var point = project(surface(u, v));
                        bool inside = false;
                        for (int i = 0; i < passes.Count && !inside; i++)
                            inside = InTriangle(passes[i], point);
                        if (!inside) uncovered++;
                    }
                }
                // a sample landing exactly on the seam between two passes can fall through both
                Assert.LessOrEqual(uncovered, 4, "of " + (steps * steps) + " samples of the panel, uncovered");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        static bool InTriangle(Vector2[] triangle, Vector2 point)
        {
            float a = Edge(triangle[0], triangle[1], point);
            float b = Edge(triangle[1], triangle[2], point);
            float c = Edge(triangle[2], triangle[0], point);
            bool negative = a < 0f || b < 0f || c < 0f;
            bool positive = a > 0f || b > 0f || c > 0f;
            return !(negative && positive);
        }

        static float Edge(Vector2 from, Vector2 to, Vector2 point) =>
            (to.x - from.x) * (point.y - from.y) - (to.y - from.y) * (point.x - from.x);

        /// <summary>
        /// The ceiling lights (mode 0x01): CAN's tunnel roof panel (slot 0x12BC, box 0xB1A8, panel 9,
        /// `+0x09` = 0x01) is not filled as a panel - it draws 24 quads out of a 146-slot block, every one in
        /// palette index 18 and the ones whose state is the animation phase in 47.  The block's slots are
        /// *not* in dependency order (slots 142..145 are the 1/32 inner corners and are referenced by slot
        /// 81 and 129), so the weights resolve recursively; this pins that and the quad count in the mesh.
        /// </summary>
        [Test]
        public void TheCeilingLightsAreTwentyFourQuadsOfTheBlock()
        {
            var lights = TrackLightTable.For(0x01);
            Assert.IsNotNull(lights, "mode 0x01 is transcribed");
            Assert.AreEqual(4, lights.CornerCount);
            Assert.AreEqual(146, lights.BlockSize);
            Assert.AreEqual(24, lights.Quads.Count, "four states of two quads, then eight states of two");
            for (int i = 0; i < 8; i++) Assert.AreEqual(i / 2, lights.Quads[i].State, "the 0x3F6C0 group, quad " + i);
            for (int i = 0; i < 16; i++) Assert.AreEqual(i / 2, lights.Quads[8 + i].State, "the 0x3F6E0 group, quad " + i);

            // every slot resolves and is a weight over the four corners; the inner corners are 1/32 in
            for (int slot = 0; slot < lights.BlockSize; slot++)
            {
                var lambda = lights.Lambda(slot);
                float sum = lambda[0] + lambda[1] + lambda[2] + lambda[3];
                Assert.That(sum, Is.EqualTo(1f).Within(1e-5f), "slot " + slot);
                Assert.That(lambda[0], Is.InRange(-1e-5f, 1f + 1e-5f), "slot " + slot);
            }
            var inner = lights.Lambda(142);
            Assert.That(inner[0], Is.EqualTo(0.96875f).Within(1e-5f), "slot 142 is the inner corner 0 (1 - 1/32)");
            Assert.That(inner[3], Is.EqualTo(0.03125f).Within(1e-5f), "… and 1/32 of corner 3");

            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var built = BuildTrack("CAN");
            try
            {
                var graph = TrackSlotGraph.Parse(Entry("CAN", ".TRD"), "CAN.TRD").Value;
                var offsets = new List<int>();
                foreach (var slot in graph.Slots)
                    if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
                var geometry = TrackGeometry.Parse(Entry("CAN", ".TRC"), offsets, "CAN.TRC").Value;
                var materials = MaterialFile.Parse(Entry("CAN", ".MAT"), "CAN.MAT").Value;

                TrackSlot roofSlot = default(TrackSlot);
                bool found = false;
                foreach (var slot in graph.Slots) if (slot.Offset == 0x12BC) { roofSlot = slot; found = true; }
                Assert.IsTrue(found, "CAN has the roof panel's slot");
                var box = geometry.Boxes[roofSlot.BoxOffset];
                Assert.AreEqual(0xB1A8, roofSlot.BoxOffset, "the roof panel's box");
                var panel = box.Panels[9];
                Assert.AreEqual(0x01, panel.Unknown09, "the roof panel runs the light mode");
                Assert.AreEqual(4, panel.Indices.Count, "the block expects four corners");

                var group = new List<TrackMeshGroup>(built.Groups)
                    .FindIndex(g => g.IsCeilingLight);
                Assert.GreaterOrEqual(group, 0, "the lights are a group of their own");
                Assert.AreEqual(TrackLightTable.BaseIndex, built.Groups[group].PaletteIndex);
                // they lie *on* the panel they light, and must be drawn after it: a coplanar pair is settled
                // by the draw order (the original paints the quads last), not by the paint lean
                Assert.Greater(built.Groups[group].OverlayOrder, 1, "the light group is drawn after the roof");
                // the panel behind them is drawn in its own material, so the sky cannot show through: the
                // original paints only the quads and its cleared screen (black) is what shows behind them
                var roofGroup = new List<TrackMeshGroup>(built.Groups)
                    .FindIndex(g => g.MaterialName == "TrackRoof1");
                Assert.GreaterOrEqual(roofGroup, 0, "the roof panel's own surface is drawn too");
                int[] triangles = built.Mesh.GetTriangles(group);
                int quads = 0;
                var vertices = built.Mesh.vertices;
                var roof = box.Pool.Vertices;
                // the panel's own bounding box, so a quad that escaped it would be caught
                var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                var panelCorners = new List<Vector3>(4);
                foreach (int index in panel.Indices)
                {
                    var v = roof[index];
                    var p = new Vector3((float)(roofSlot.Origin.X + v.WorldX), (float)(roofSlot.Origin.Y + v.WorldY),
                                        (float)(roofSlot.Origin.Z + v.WorldZ));
                    panelCorners.Add(p);
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
                var planeNormal = Vector3.Cross(panelCorners[1] - panelCorners[0],
                                                panelCorners[2] - panelCorners[0]).normalized;
                for (int t = 0; t < triangles.Length; t += 3)
                {
                    var source = built.CornerSources[triangles[t]];
                    if (source.BoxOffset != roofSlot.BoxOffset || source.PanelIndex != 9) continue;
                    quads++;
                    // the quad turns the way the panel's own normal does, so it is visible from inside the
                    // tunnel and not only from above
                    {
                        var na = vertices[triangles[t]];
                        var nb = vertices[triangles[t + 1]];
                        var nc = vertices[triangles[t + 2]];
                        Assert.Greater(Vector3.Dot(Vector3.Cross(nb - na, nc - na), planeNormal), 0f,
                                       "the light quad is wound with the roof's normal");
                    }
                    for (int k = 0; k < 3; k++)
                    {
                        var p = vertices[triangles[t + k]];
                        Assert.That(p.x, Is.InRange(min.x - 1e-3f, max.x + 1e-3f), "a light lies inside the panel");
                        Assert.That(p.z, Is.InRange(min.z - 1e-3f, max.z + 1e-3f), "a light lies inside the panel");
                        // and in the panel's own plane: the quads are lit *on* the roof, never above it (the
                        // tolerance is the file's own bend - panels measured up to 1/16 unit off-plane)
                        Assert.That(Vector3.Dot(p - panelCorners[0], planeNormal), Is.EqualTo(0f).Within(0.02f),
                                    "a light lies on the roof's plane");
                    }
                }
                Assert.GreaterOrEqual(quads, 24 * 2 - 4, "24 quads of two triangles each");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>
        /// The road cells (mode 0x8F, `FUN_0003FA5C`): NEWYORK's 41 `TrackFloor1` panels (and its walls and
        /// 45 `Cage Inside` panels) build a block of 82 slots from the descriptor at `0x3FBE0` and fill
        /// **16 quads** - eight states of two, from the pointer table at `0x3FB00` - in `SDFloorLight`'s base
        /// index (132 on NEWYORK), the ones whose `state & 3` is the phase in its top (143).  Unlike the
        /// other high modes it also fills the panel body itself (`FUN_0003F53B` with EDX = -1 is
        /// `FUN_0001A711`, the walker's shaded fill), so the road surface is not left to the sky.
        /// </summary>
        [Test]
        public void TheRoadCellsAreSixteenQuadsOfTheBlockOverTheShadedBody()
        {
            var floor = TrackLightTable.For(TrackLightTable.FloorMode);
            Assert.IsNotNull(floor, "mode 0x8F is transcribed");
            Assert.AreEqual("SDFloorLight", floor.MaterialName);
            Assert.IsTrue(floor.ShadedBody, "the mode fills the panel body itself");
            Assert.AreEqual(4, floor.CornerCount);
            Assert.AreEqual(0x52, floor.BlockSize, "the descriptor at 0x3FBE0 holds 0x52 slots");
            Assert.AreEqual(16, floor.Quads.Count, "eight states of two quads");
            for (int i = 0; i < 16; i++) Assert.AreEqual(i / 2, floor.Quads[i].State, "quad " + i);
            for (int slot = 0; slot < floor.BlockSize; slot++)
            {
                var lambda = floor.Lambda(slot);
                Assert.That(lambda[0] + lambda[1] + lambda[2] + lambda[3], Is.EqualTo(1f).Within(1e-5f), "slot " + slot);
                for (int j = 0; j < 4; j++)
                    Assert.That(lambda[j], Is.InRange(-1e-5f, 1f + 1e-5f), "slot " + slot + " corner " + j);
            }

            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var built = BuildTrack("NEWYORK");
            try
            {
                var groups = new List<TrackMeshGroup>(built.Groups);
                int cells = groups.FindIndex(g => g.IsCeilingLight && g.MaterialName == "SDFloorLight");
                Assert.GreaterOrEqual(cells, 0, "NEWYORK's road cells are a group of the mesh");
                Assert.AreEqual(132, groups[cells].PaletteIndex, "SDFloorLight's +0x10");
                Assert.AreEqual(143, groups[cells].PaletteTop, "SDFloorLight's runtime +0x14, the lit cell");
                Assert.Greater(groups[cells].TriangleCount, 0);

                // the body behind the cells is the panel's own material, shaded from its normal (not a low
                // mode's constant) - the road would otherwise be the sky showing through
                int body = groups.FindIndex(g => g.MaterialName == "TrackFloor1");
                Assert.GreaterOrEqual(body, 0, "the road surface behind the cells is drawn");
                Assert.IsTrue(groups[body].IsShadedFill, "mode 0x8F fills its body with the shaded fill");
                Assert.IsTrue(groups[body].UsesFlatFillShade,
                              "the flat body takes the slot-light flat shade, not a mode constant");

                // a road-cell vertex carries its state in TEXCOORD1.y (0..7), the channel the shader reads
                int[] triangles = built.Mesh.GetTriangles(cells);
                var paint = built.Mesh.uv2;
                bool[] seen = new bool[8];
                foreach (int vertex in triangles)
                {
                    int state = Mathf.RoundToInt(paint[vertex].y);
                    Assert.That(state, Is.InRange(0, 7), "a cell's state is 0..7");
                    seen[state] = true;
                }
                for (int s = 0; s < 8; s++) Assert.IsTrue(seen[s], "state " + s + " is in the mesh");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>
        /// A strip fill's spans are painted *over* the surface they belong to.  The original has no depth
        /// buffer - the walker fills the panel's polygon and then the mode draws its spans on top of it, so
        /// a span always wins.  In this renderer the two are coincident and the span's `paint.x` is only
        /// `panelIndex + 0.5`, i.e. 5e-7 of NDC per step, which is inside a single quantum of a 24-bit
        /// depth buffer at any track distance: that is the fighting on the bridge's struts.
        ///
        /// So the span's material leans it towards the camera by a **world** distance, exactly like the
        /// ceiling lights.  The measured warp (every shipped track with spans, 3 816 span quads, worst
        /// 0.00118 units on HAWAII's box 0xB5F0 panel 3) is what the lean has to clear, and it does so with
        /// room for the quantisation underneath.
        /// </summary>
        [Test]
        public void TheStrutsLeanOverThePanelTheySitOn()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            float worst = 0f;
            int quads = 0;
            foreach (string track in new[] { "CAN", "NORWAY", "CAVE", "AMAZON", "LONDON", "HAWAII", "TOKYO" })
            {
                var graph = TrackSlotGraph.Parse(Entry(track, ".TRD"), track + ".TRD");
                if (!graph.Ok) continue;
                var offsets = new List<int>();
                foreach (var slot in graph.Value.Slots)
                    if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
                var materials = MaterialFile.Parse(Entry(track, ".MAT"), track + ".MAT");
                Assert.IsTrue(materials.Ok, materials.Problem?.ToString());
                var geometry = TrackGeometry.Parse(Entry(track, ".TRC"), offsets, track + ".TRC", materials.Value);
                if (!geometry.Ok) continue;
                int border = TrackMeshBuilder.FindBorderMaterial(materials.Value);

                var boxes = new HashSet<int>();
                foreach (var slot in graph.Value.Slots)
                {
                    TrackBoxGeometry box;
                    if (slot.BoxOffset == 0 || !geometry.Value.Boxes.TryGetValue(slot.BoxOffset, out box)) continue;
                    if (!boxes.Add(slot.BoxOffset)) continue;
                    foreach (var panel in box.Panels)
                    {
                        if (panel.Indices.Count < 3 || !TrackMeshBuilder.IsDrawn(panel, materials.Value)) continue;
                        var pattern = TrackMeshBuilder.PatternFor(panel, materials.Value, border);
                        if (pattern == null) continue;
                        int n = pattern.CornerCount;
                        var corner = new Vector3[n];
                        for (int v = 0; v < n; v++)
                        {
                            var vertex = box.Pool.Vertices[panel.Indices[v]];
                            corner[v] = new Vector3((float)vertex.WorldX, (float)vertex.WorldY, (float)vertex.WorldZ);
                        }
                        // the panel as Triangulate draws it: a fan of its corners
                        var fans = new List<Vector3[]>();
                        for (int t = 1; t + 1 < n; t++) fans.Add(new[] { corner[0], corner[t], corner[t + 1] });
                        foreach (var span in pattern.Spans)
                        {
                            quads++;
                            foreach (int slotNumber in new[] { span.From, span.To })
                            {
                                var lambda = pattern.Lambda(slotNumber);
                                var point = Vector3.zero;
                                for (int j = 0; j < n; j++) point += corner[j] * lambda[j];
                                foreach (var fan in fans)
                                {
                                    var normal = Vector3.Cross(fan[1] - fan[0], fan[2] - fan[0]);
                                    if (normal.sqrMagnitude < 1e-12f) continue;
                                    float gap = Mathf.Abs(Vector3.Dot(point - fan[0], normal.normalized));
                                    if (gap > worst) worst = gap;
                                }
                            }
                        }
                    }
                }
            }
            Assert.Greater(quads, 1000, "the tracks draw their spans");
            Assert.Less(worst, TrackMeshBuilder.SpanQuadsLean * 0.5f,
                        "a " + TrackMeshBuilder.SpanQuadsLean.ToString("0.###") + "-unit lean clears the " +
                        worst.ToString("0.00000") + "-unit warp a span can have to the panel under it");

            var built = BuildTrack("CAN");
            try
            {
                var palette = PaletteFile.ParseTrackPalette(Entry("CAN", ".PAL"), "CAN.PAL");
                Assert.IsTrue(palette.Ok, palette.Problem?.ToString());
                var span = built.Groups.FirstOrDefault(g => g.IsSpan);
                Assert.IsNotNull(span, "CAN's strip fills draw spans");
                var body = built.Groups.First(g => !g.IsSpan && !g.IsCeilingLight && !g.IsShadedFill &&
                                                   g.MaterialName == span.MaterialName);
                var materials = TrackMaterialBuilder.Build(new[] { body, span }, palette.Value, "CAN", null);
                Assert.That(materials[0].GetFloat("_ViewDepthBias"), Is.EqualTo(0f),
                            "the surface a span sits on is not leaned");
                Assert.That(materials[1].GetFloat("_ViewDepthBias"), Is.EqualTo(TrackMeshBuilder.SpanQuadsLean),
                            "and the span leans by a world distance, so it wins the tie");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>
        /// The ceiling lights are leaned towards the camera by the *gap* they have to clear, measured in
        /// world units - not by a paint step.  A paint step is an NDC offset, and an NDC offset is a world
        /// distance that grows with the square of the depth: the 1 000 steps this lean used to be are 9 cm
        /// at 3 units and 16 units at 40, which drew the lights over walls that stood metres in front of
        /// them.
        ///
        /// Measured here on every track that has light panels (CAN: 25 roof panels, 600 quads; 96 panels
        /// over the eight shipped tracks): a quad's corner is at most 0.0079 world units off the roof
        /// panel's own triangles, so the lean only has to clear that.  The mesh's paint channel keeps
        /// meaning what it says - the panel's index in its box - and the lean is the light material's
        /// business, not a 1 000-step offset in the channel.
        /// </summary>
        [Test]
        public void TheCeilingLightsLeanByTheGapTheyHaveToClear()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            float worst = 0f;
            int panels = 0;
            foreach (string track in new[] { "CAN", "NORWAY", "CAVE", "AMAZON", "LONDON", "HAWAII", "TOKYO" })
            {
                var graph = TrackSlotGraph.Parse(Entry(track, ".TRD"), track + ".TRD");
                if (!graph.Ok) continue;
                var offsets = new List<int>();
                foreach (var slot in graph.Value.Slots)
                    if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
                var materials = MaterialFile.Parse(Entry(track, ".MAT"), track + ".MAT");
                Assert.IsTrue(materials.Ok, materials.Problem?.ToString());
                var geometry = TrackGeometry.Parse(Entry(track, ".TRC"), offsets, track + ".TRC", materials.Value);
                if (!geometry.Ok) continue;

                var boxes = new HashSet<int>();
                foreach (var slot in graph.Value.Slots)
                {
                    TrackBoxGeometry box;
                    if (slot.BoxOffset == 0 || !geometry.Value.Boxes.TryGetValue(slot.BoxOffset, out box)) continue;
                    if (!boxes.Add(slot.BoxOffset)) continue;
                    foreach (var panel in box.Panels)
                    {
                        var lights = TrackLightTable.For(panel.Unknown09);
                        if (lights == null || panel.Indices.Count < 3) continue;
                        panels++;
                        int n = panel.Indices.Count;
                        var corner = new Vector3[n];
                        for (int v = 0; v < n; v++)
                        {
                            var vertex = box.Pool.Vertices[panel.Indices[v]];
                            corner[v] = new Vector3((float)vertex.WorldX, (float)vertex.WorldY, (float)vertex.WorldZ);
                        }
                        // the panel as Triangulate draws it: a fan of its corners
                        var fans = new List<Vector3[]>();
                        for (int t = 1; t + 1 < n; t++) fans.Add(new[] { corner[0], corner[t], corner[t + 1] });
                        foreach (var quad in lights.Quads)
                        {
                            foreach (int slotNumber in quad.Slots)
                            {
                                var lambda = lights.Lambda(slotNumber);
                                var point = Vector3.zero;
                                for (int j = 0; j < n; j++) point += corner[j] * lambda[j];
                                foreach (var fan in fans)
                                {
                                    var normal = Vector3.Cross(fan[1] - fan[0], fan[2] - fan[0]);
                                    if (normal.sqrMagnitude < 1e-12f) continue;
                                    float gap = Mathf.Abs(Vector3.Dot(point - fan[0], normal.normalized));
                                    if (gap > worst) worst = gap;
                                }
                            }
                        }
                    }
                }
            }
            Assert.Greater(panels, 50, "the tracks that carry ceiling lights");
            Assert.Greater(worst, 0f, "the quads are not exactly on the panel's triangles, so a lean is needed");
            Assert.Less(worst, TrackMeshBuilder.LightQuadsLean * 0.5f,
                        "a " + TrackMeshBuilder.LightQuadsLean.ToString("0.###") + "-unit lean clears the " +
                        worst.ToString("0.00000") + "-unit gap a quad can have to the roof it lights");

            var built = BuildTrack("CAN");
            Material light = null;
            try
            {
                var palette = PaletteFile.ParseTrackPalette(Entry("CAN", ".PAL"), "CAN.PAL");
                Assert.IsTrue(palette.Ok, palette.Problem?.ToString());
                var groups = new List<TrackMeshGroup>(built.Groups);
                int index = groups.FindIndex(g => g.IsCeilingLight);
                Assert.GreaterOrEqual(index, 0, "CAN's ceiling lights are a group of the mesh");
                Assert.Greater(groups[index].TriangleCount, 0);

                // the channel still means "the panel's position in its box"
                var paint = built.Mesh.uv2;
                var vertices = built.Mesh.GetTriangles(index);
                for (int i = 0; i < vertices.Length; i++)
                {
                    int vertex = vertices[i];
                    Assert.AreEqual(built.CornerSources[vertex].PanelIndex, Mathf.RoundToInt(paint[vertex].x),
                                    "corner " + vertex + " carries its panel's index, not a lean");
                }

                // and the lean itself is the light material's, in world units
                light = TrackMaterialBuilder.Build(new[] { groups[index] }, palette.Value, "CAN", null)[0];
                Assert.That(light.GetFloat("_ViewDepthBias"), Is.EqualTo(TrackMeshBuilder.LightQuadsLean),
                            "the light material leans by the gap, in world units");
                Assert.That(light.GetFloat("_LayerDepthBias"), Is.EqualTo(TrackMeshBuilder.LayerDepthBias),
                            "and keeps the ordinary paint step for a coincident tie");
            }
            finally
            {
                if (light != null) UnityEngine.Object.DestroyImmediate(light);
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>
        /// CAN's bridge (`TrackOuter1`) and its dam (`DamSide`) run fill mode 0x07: 16 records at `0x40580`
        /// that close four elongated quadrilaterals of four segments each, built from the 44-slot block at
        /// `0x405E2`, two edges in one ramp step and two in the other (that is the relief of the pattern).
        ///
        /// The lines are drawn **on top of the panel's own flat fill**, because 0x07 is a *low* mode: the
        /// walker (`0x39514`) sends every low mode through `FUN_00019DD8` -> `FUN_0001BA7D`, which fills the
        /// polygon with the record's ramp shade and leaves that colour in `[0x18217]` - the value the mode
        /// then steps +-1 from.  A high mode (0x86..0x8B) has no such base.  So the bridge is a solid
        /// surface with the girder lines painted on it, and the mesh must hold both: 32 span triangles *and*
        /// the panel's own triangles in its plain group.
        ///
        /// One of them (`0x2E40` panel 11) is a *five*-corner panel: `FUN_0003F32A` projects exactly the
        /// descriptor's corner count, so it draws the same 4-corner pattern and its fifth corner is ignored -
        /// while its *body* is filled with all five, as `FUN_0001BA7D` uses the panel's own corner count.
        /// </summary>
        [Test]
        public void TheBridgeIsSixteenLinesOverASolidPanel()
        {
            var table = TrackPatternTable.For(0x07);
            Assert.IsNotNull(table, "mode 0x07 is transcribed");
            Assert.AreEqual(4, table.CornerCount);
            Assert.AreEqual(44, table.BlockSize);
            Assert.AreEqual(0, table.Passes.Count, "the mode never calls the pass fill");
            Assert.AreEqual(16, table.Spans.Count, "four outlines of four segments");
            for (int slot = 0; slot < table.BlockSize; slot++)
            {
                var lambda = table.Lambda(slot);
                float sum = 0f;
                for (int j = 0; j < lambda.Length; j++)
                {
                    Assert.That(lambda[j], Is.GreaterThanOrEqualTo(-1e-6f), "slot " + slot + " is inside the panel");
                    sum += lambda[j];
                }
                Assert.That(sum, Is.EqualTo(1f).Within(1e-5f), "slot " + slot);
            }

            for (int outline = 0; outline < 4; outline++)
            {
                int at = outline * 4;
                string label = "outline " + outline;
                Assert.AreEqual(table.Spans[at].To, table.Spans[at + 1].From, label + " continues");
                Assert.AreEqual(table.Spans[at + 1].To, table.Spans[at + 2].From, label + " continues");
                Assert.AreEqual(table.Spans[at + 2].To, table.Spans[at + 3].From, label + " continues");
                Assert.AreEqual(table.Spans[at + 3].To, table.Spans[at].From, label + " closes");
                Assert.AreEqual(table.Spans[at].Offset, table.Spans[at + 1].Offset, label + ": one shade");
                Assert.AreEqual(table.Spans[at + 2].Offset, table.Spans[at + 3].Offset, label + ": the other shade");
                Assert.AreNotEqual(table.Spans[at].Offset, table.Spans[at + 2].Offset,
                                   label + ": the two long edges take different ramp steps");
            }

            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var built = BuildTrack("CAN");
            try
            {
                // the eight bridge panels, with the corner count each one's *body* is filled with
                var panels = new Dictionary<string, int>
                {
                    { "2e40/8", 4 }, { "2e40/9", 4 }, { "2e40/10", 4 }, { "2e40/11", 5 },
                    { "2b7a/9", 4 }, { "2b7a/10", 4 }, { "2b7a/11", 4 }, { "2b7a/12", 4 },
                };
                var lines = new Dictionary<string, int>();
                var body = new Dictionary<string, int>();
                for (int s = 0; s < built.Mesh.subMeshCount; s++)
                {
                    var group = built.Groups[s];
                    var triangles = built.Mesh.GetTriangles(s);
                    for (int t = 0; t < triangles.Length; t += 3)
                    {
                        var source = built.CornerSources[triangles[t]];
                        string key = source.BoxOffset.ToString("x") + "/" + source.PanelIndex;
                        int corners;
                        if (!panels.TryGetValue(key, out corners)) continue;
                        int n;
                        if (group.PaletteOffset == 0)
                        {
                            body.TryGetValue(key, out n);
                            body[key] = n + 1;
                        }
                        else
                        {
                            lines.TryGetValue(key, out n);
                            lines[key] = n + 1;
                        }
                    }
                }
                foreach (var panel in panels)
                {
                    int count;
                    Assert.IsTrue(lines.TryGetValue(panel.Key, out count), "panel " + panel.Key + " draws its lines");
                    Assert.AreEqual(32, count, "panel " + panel.Key + " draws sixteen spans of two triangles");
                    Assert.IsTrue(body.TryGetValue(panel.Key, out count), "panel " + panel.Key + " is a solid surface");
                    Assert.AreEqual(panel.Value - 2, count,
                                    "panel " + panel.Key + " is filled with its own " + panel.Value + "-corner polygon");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>
        /// The bridge's own fill is the walker's flat fill (FUN_0001DFA8 -> FUN_0001CCE9), and its
        /// girder lines are not: a low mode's body uses the flat shade channel, while a high mode's
        /// passes use the slot's diffuse shade (FUN_0001A1C8).  CAN's TrackOuter1 record has all its
        /// factors zero, so FUN_0001C4B6 returns ambient + diffuse for the deck and the vertical girder
        /// plane alike - the original paints both at the top of the 9..22 ramp, not at the base.
        /// </summary>
        [Test]
        public void TheBridgeTakesTheShadedFillAndItsLinesDoNot()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var built = BuildTrack("CAN");
            try
            {
                bool body = false, spans = false, bodyFlat = false, spanFlat = false;
                float bodyRamp = 0f;
                int bodyVerts = 0;
                var shade = built.Mesh.uv4;
                for (int s = 0; s < built.Mesh.subMeshCount; s++)
                {
                    var group = built.Groups[s];
                    if (group.MaterialName != "TrackOuter1") continue;
                    if (group.PaletteOffset != 0)
                    {
                        spans |= group.IsShadedFill;
                        spanFlat |= group.UsesFlatFillShade;
                        continue;
                    }
                    body |= group.IsShadedFill;
                    bodyFlat |= group.UsesFlatFillShade;
                    if (!group.IsShadedFill) continue;
                    var indices = built.Mesh.GetIndices(s);
                    for (int i = 0; i < indices.Length; i++)
                    {
                        int v = indices[i];
                        float flat = shade[v].x / 16384f;
                        float ramp = group.PaletteIndex + (group.PaletteTop - group.PaletteIndex) * flat;
                        bodyRamp = Mathf.Max(bodyRamp, ramp);
                        bodyVerts++;
                    }
                }
                Assert.IsTrue(body, "the bridge's own fill is the shaded one");
                Assert.IsTrue(bodyFlat, "the body takes its shade from the flat-fill channel");
                Assert.IsFalse(spans, "a girder line is not itself a shaded fill");
                Assert.IsTrue(spanFlat, "a low mode's spans step from the flat-fill index");
                Assert.That(bodyVerts, Is.GreaterThan(0), "the bridge has body vertices");
                // ramp 9..22; CAN's TrackOuter1 factors are all zero, so the flat shade is the slot's
                // ambient + diffuse (the full-light slot has 0x3FFF) and the original shows 20..22
                Assert.That(bodyRamp, Is.GreaterThan(20f), "the bridge body is light grey, not the ramp's base");
                Assert.That(bodyRamp, Is.LessThanOrEqualTo(22f), "and inside the ramp");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>
        /// Every strip mode's three passes tile the panel they replace.  The panel is the block's first
        /// `CornerCount` slots - a unit square for a 4-corner mode, a unit triangle for a 3-corner one - so a
        /// pass is a set of points of that shape and a gap is an uncovered sample of it.  This is the check
        /// that caught mode 0x86's middle pass stopping one slot short (a 6% triangle along one edge); it
        /// holds every mode on the table at once, without the archive.
        ///
        /// The grid is offset by a fraction of a step so no sample lands exactly on a pass edge, where the
        /// crossing test would call it outside both neighbours.
        /// </summary>
        [Test]
        public void EveryStripModesPassesTileThePanel()
        {
            foreach (byte mode in new byte[] { 0x86, 0x87, 0x88, 0x89, 0x8A, 0x8B, 0x90 })
            {
                var table = TrackPatternTable.For(mode);
                Assert.IsNotNull(table, "mode 0x" + mode.ToString("x2") + " is transcribed");
                int n = table.CornerCount;
                Assert.That(n == 3 || n == 4, "a strip panel is a triangle or a quad");

                // every slot is a point of the panel: a corner or the midpoint of two earlier slots
                for (int slot = 0; slot < table.BlockSize; slot++)
                {
                    var lambda = table.Lambda(slot);
                    float sum = 0f;
                    for (int j = 0; j < n; j++)
                    {
                        Assert.That(lambda[j], Is.GreaterThanOrEqualTo(-1e-6f),
                                    "0x" + mode.ToString("x2") + " slot " + slot + " is inside the panel");
                        sum += lambda[j];
                    }
                    Assert.That(sum, Is.EqualTo(1f).Within(1e-5f), "0x" + mode.ToString("x2") + " slot " + slot);
                }

                var corners = n == 3
                    ? new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f) }
                    : new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
                var passes = new List<Vector2[]>();
                foreach (var pass in table.Passes)
                {
                    var polygon = new Vector2[pass.Slots.Count];
                    for (int i = 0; i < polygon.Length; i++)
                    {
                        var lambda = table.Lambda(pass.Slots[i]);
                        var point = Vector2.zero;
                        for (int j = 0; j < n; j++) point += corners[j] * lambda[j];
                        polygon[i] = point;
                    }
                    passes.Add(polygon);
                }

                const int steps = 64;
                int uncovered = 0, sampled = 0;
                for (int row = 0; row < steps; row++)
                {
                    for (int col = 0; col < steps; col++)
                    {
                        float u = (col + 0.37f) / steps;
                        float v = (row + 0.37f) / steps;
                        if (n == 3 && u + v > 1f) continue;
                        sampled++;
                        var point = new Vector2(u, v);
                        bool inside = false;
                        foreach (var polygon in passes)
                            if (Inside(polygon, point)) { inside = true; break; }
                        if (!inside) uncovered++;
                    }
                }
                Assert.AreEqual(0, uncovered, "samples of the panel outside mode 0x" + mode.ToString("x2") +
                                              "'s three passes, of " + sampled);
            }
        }

        /// <summary>Crossing-number test: true when the point is inside the polygon.</summary>
        static bool Inside(IReadOnlyList<Vector2> polygon, Vector2 point)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                if ((polygon[i].y > point.y) == (polygon[j].y > point.y)) continue;
                float crossing = (polygon[j].x - polygon[i].x) * (point.y - polygon[i].y) /
                                 (polygon[j].y - polygon[i].y) + polygon[i].x;
                if (point.x < crossing) inside = !inside;
            }
            return inside;
        }

        /// <summary>
        /// The four-corner strip (mode 0x86) has its own block: 44 slots over a quad panel, 15 spans; its
        /// table is transcribed the same way, and building CAN shows the fills reaching the mesh as groups.
        /// </summary>
        [Test]
        public void TheFourCornerStripAndTheMeshesStripGroups()
        {
            var quad = TrackPatternTable.For(0x86);
            Assert.IsNotNull(quad, "mode 0x86 is transcribed");
            Assert.AreEqual(4, quad.CornerCount);
            Assert.AreEqual(44, quad.BlockSize);
            Assert.AreEqual(15, quad.Spans.Count);
            for (int slot = 0; slot < quad.BlockSize; slot++)
            {
                var lambda = quad.Lambda(slot);
                float sum = lambda[0] + lambda[1] + lambda[2] + lambda[3];
                Assert.That(sum, Is.EqualTo(1f).Within(1e-5f), "slot " + slot);
            }

            // a mode whose fill has not been read yet is not invented
            Assert.IsNull(TrackPatternTable.For(0x8F), "0x8F - NEWYORK's eight-line cage with a pass - is not read yet");

            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var built = BuildTrack("CAN");
            try
            {
                var groups = new List<TrackMeshGroup>(built.Groups);
                var border = groups.FindIndex(g => g.MaterialName == TrackPatternTable.BorderMaterialName);
                Assert.GreaterOrEqual(border, 0, "the strip panels' second material is a group of its own");
                Assert.Greater(groups[border].TriangleCount, 0);
                Assert.IsTrue(groups.Exists(g => g.PaletteOffset == 1), "the +1 ramp step is a group");
                Assert.IsTrue(groups.Exists(g => g.PaletteOffset == -1), "the -1 ramp step is a group");
                // a stepped group is the *same* record as an ordinary one, one entry up or down in its ramp
                var plain = new HashSet<int>();
                foreach (var group in groups)
                    if (group.PaletteOffset == 0) plain.Add(group.MaterialIndex);
                foreach (var group in groups)
                    if (group.PaletteOffset != 0)
                        Assert.IsTrue(plain.Contains(group.MaterialIndex),
                                      group.MaterialName + ": the ramp step belongs to a record the body uses");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>
        /// The **wire** modes (`0x80`, `0x81`, `0x82`, `0x84`, `0x85`, `0x8C`, `0x8D`) draw lines and
        /// nothing else: their routines build the block, take the panel's own ink (`FUN_0001A1C8`) and loop
        /// over a handful of `FUN_00019F48` records - they never call `FUN_0003F53B`, and because they are
        /// *high* modes the walker does not fill the panel either.  That is TOKYO's cage over the street
        /// (`Cage`, mode 0x8D, `FUN_000401C6`): four bars along the quad's edges and one between the
        /// midpoints, with the sky visible between them.
        ///
        /// Mode 0x80's ladder names *later* slots as parents (`mid(0,5)` at slot 4), which the original
        /// accepts because a slot is projected on demand; `Lambda` resolves those too.
        /// </summary>
        [Test]
        public void TheWireModesDrawTheirLinesAndNoFill()
        {
            // 0x8D, the cage: 4 corners, 6 slots, five lines, no pass
            var cage = TrackPatternTable.For(0x8D);
            Assert.IsNotNull(cage, "mode 0x8D is transcribed");
            Assert.AreEqual(4, cage.CornerCount);
            Assert.AreEqual(6, cage.BlockSize);
            Assert.AreEqual(0, cage.Passes.Count, "the cage fills nothing");
            Assert.AreEqual(5, cage.Spans.Count);
            Assert.AreEqual("0-1 1-2 2-3 3-0 4-5", Spans(cage), "the quad's four edges and the bar at the middle");
            AssertWeights(cage.Lambda(4), 0.5f, 0.5f, 0f, 0f);
            AssertWeights(cage.Lambda(5), 0f, 0f, 0.5f, 0.5f);

            // 0x84/0x85: the one-rung triangle, one edge variant apart
            var rung = TrackPatternTable.For(0x84);
            Assert.IsNotNull(rung, "mode 0x84 is transcribed");
            Assert.AreEqual(0, rung.Passes.Count);
            Assert.AreEqual("0-1 1-2 3-4", Spans(rung));
            AssertWeights(rung.Lambda(3), 0.5f, 0.5f, 0f);
            AssertWeights(rung.Lambda(4), 0.5f, 0f, 0.5f);
            Assert.AreEqual("0-2 1-2 3-4", Spans(TrackPatternTable.For(0x85)), "0x85 closes the other edge");

            // 0x80 (and 0x8C, its word-for-word copy): the 3x3 ladder over a quad
            var ladder = TrackPatternTable.For(0x80);
            Assert.IsNotNull(ladder, "mode 0x80 is transcribed");
            Assert.AreSame(ladder, TrackPatternTable.For(0x8C), "0x8C's tables are 0x80's");
            Assert.AreEqual(10, ladder.BlockSize);
            Assert.AreEqual(0, ladder.Passes.Count);
            Assert.AreEqual("0-1 1-2 2-3 3-0 6-9 5-8 4-7", Spans(ladder), "the border and three rungs");
            AssertWeights(ladder.Lambda(5), 0.5f, 0.5f, 0f, 0f);
            AssertWeights(ladder.Lambda(4), 0.75f, 0.25f, 0f, 0f);
            AssertWeights(ladder.Lambda(6), 0.25f, 0.75f, 0f, 0f);
            AssertWeights(ladder.Lambda(8), 0f, 0f, 0.5f, 0.5f);
            AssertWeights(ladder.Lambda(7), 0f, 0f, 0.25f, 0.75f);
            AssertWeights(ladder.Lambda(9), 0f, 0f, 0.75f, 0.25f);

            // 0x81/0x82: the same ladder over a triangle, three rungs and two of the three edges
            var triangle = TrackPatternTable.For(0x81);
            Assert.IsNotNull(triangle, "mode 0x81 is transcribed");
            Assert.AreEqual(9, triangle.BlockSize);
            Assert.AreEqual("0-1 1-2 3-6 4-7 5-8", Spans(triangle));
            Assert.AreEqual("0-2 1-2 3-6 4-7 5-8", Spans(TrackPatternTable.For(0x82)));
            AssertWeights(triangle.Lambda(4), 0.5f, 0.5f, 0f);
            AssertWeights(triangle.Lambda(3), 0.75f, 0.25f, 0f);
            AssertWeights(triangle.Lambda(5), 0.25f, 0.75f, 0f);
            AssertWeights(triangle.Lambda(7), 0.5f, 0f, 0.5f);
            AssertWeights(triangle.Lambda(6), 0.75f, 0f, 0.25f);
            AssertWeights(triangle.Lambda(8), 0.25f, 0f, 0.75f);

            // LONDON's three wire modes: 0x91 outlines a quad, 0x92 and 0x93 two edges of a triangle
            var outline = TrackPatternTable.For(0x91);
            Assert.IsNotNull(outline, "mode 0x91 is transcribed");
            Assert.AreEqual(4, outline.CornerCount);
            Assert.AreEqual(4, outline.BlockSize);
            Assert.AreEqual(0, outline.Passes.Count);
            Assert.AreEqual("0-1 1-2 2-3 3-0", Spans(outline), "the quad's four edges");
            var edge92 = TrackPatternTable.For(0x92);
            Assert.IsNotNull(edge92, "mode 0x92 is transcribed");
            Assert.AreEqual(3, edge92.CornerCount);
            Assert.AreEqual(0, edge92.Passes.Count);
            Assert.AreEqual("0-1 1-2", Spans(edge92), "0x92 closes edges 0-1 and 1-2");
            var edge93 = TrackPatternTable.For(0x93);
            Assert.IsNotNull(edge93, "mode 0x93 is transcribed");
            Assert.AreEqual(3, edge93.CornerCount);
            Assert.AreEqual(0, edge93.Passes.Count);
            Assert.AreEqual("0-2 1-2", Spans(edge93), "0x93 closes edges 0-2 and 1-2");

            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // and in TOKYO's own mesh the cage is those lines: every vertex of the record's group carries a
            // span's paint step (panelIndex + 0.5), never a panel corner's integer one
            var built = BuildTrack("TOKYO");
            try
            {
                var paint = built.Mesh.uv2;
                bool found = false;
                for (int submesh = 0; submesh < built.Groups.Count && submesh < built.Mesh.subMeshCount; submesh++)
                {
                    if (!string.Equals(built.Groups[submesh].MaterialName, "Cage", StringComparison.OrdinalIgnoreCase))
                        continue;
                    found = true;
                    Assert.Greater(built.Groups[submesh].TriangleCount, 0, "the cage reaches the mesh");
                    foreach (int vertex in built.Mesh.GetTriangles(submesh))
                        Assert.That(paint[vertex].x - Mathf.Floor(paint[vertex].x), Is.EqualTo(0.5f).Within(1e-3f),
                                    "a cage bar is a span, not the panel's own polygon");
                }
                Assert.IsTrue(found, "TOKYO's cage is a group of the mesh");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>
        /// Mode 0x90 (`FUN_0004147E`), LONDON's road panel: a high mode with a 56-slot block and five
        /// passes, the first two in the panel's own material (the second one ramp step lower, `EBX =
        /// colour - 1`) and the last three in the named record "SDRoadLine".  In LONDON's mesh the 25 drawn
        /// panels each emit 20 vertices (five four-slot passes) in three groups - TrackFloor1 at offset 0,
        /// TrackFloor1 at offset -1 and SDRoadLine - and the road-line group holds triangles.
        /// </summary>
        [Test]
        public void TheLondonRoadPanelModeDrawsItsPassesInThePanelAndRoadLineMaterials()
        {
            var road = TrackPatternTable.For(0x90);
            Assert.IsNotNull(road, "mode 0x90 is transcribed");
            Assert.AreEqual(4, road.CornerCount);
            Assert.AreEqual(56, road.BlockSize);
            Assert.AreEqual(5, road.Passes.Count);
            Assert.AreEqual(0, road.Spans.Count);
            Assert.IsFalse(road.UsesBorder, "mode 0x90 has no SDYellow pass");
            Assert.AreEqual(1, road.PassMaterialNames.Count);
            Assert.AreEqual(TrackPatternTable.RoadLineMaterialName, road.PassMaterialNames[0]);
            Assert.IsNull(road.Passes[0].MaterialName, "the first pass is the panel's own material");
            Assert.AreEqual(0, road.Passes[0].Offset);
            Assert.IsNull(road.Passes[1].MaterialName, "the second pass is the panel's own material too");
            Assert.AreEqual(-1, road.Passes[1].Offset, "one ramp step below the first pass (FUN_0001A1C8's EBX)");
            for (int p = 2; p < 5; p++)
            {
                Assert.AreEqual(TrackPatternTable.RoadLineMaterialName, road.Passes[p].MaterialName, "pass " + p);
                Assert.AreEqual(0, road.Passes[p].Offset, "pass " + p);
            }
            for (int slot = 0; slot < road.BlockSize; slot++)
            {
                var lambda = road.Lambda(slot);
                float sum = 0f;
                for (int j = 0; j < road.CornerCount; j++)
                {
                    Assert.That(lambda[j], Is.InRange(-1e-5f, 1f + 1e-5f), "slot " + slot + " weight " + j);
                    sum += lambda[j];
                }
                Assert.That(sum, Is.EqualTo(1f).Within(1e-5f), "slot " + slot);
            }

            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var built = BuildTrack("LONDON");
            try
            {
                int roadLineGroup = -1;
                bool lowered = false;
                for (int g = 0; g < built.Groups.Count; g++)
                {
                    var group = built.Groups[g];
                    if (string.Equals(group.MaterialName, TrackPatternTable.RoadLineMaterialName, StringComparison.OrdinalIgnoreCase))
                    {
                        roadLineGroup = g;
                        Assert.AreEqual(0, group.PaletteOffset, "the road lines take SDRoadLine's own colour");
                    }
                    if (group.MaterialName == "TrackFloor1" && group.PaletteOffset == -1 && group.TriangleCount > 0 &&
                        Math.Abs(group.ViewDepthBias - TrackMeshBuilder.PassQuadsLean) < 1e-6f)
                        lowered = true;
                }
                Assert.GreaterOrEqual(roadLineGroup, 0, "SDRoadLine is a group of its own in the mesh");
                Assert.Greater(built.Groups[roadLineGroup].TriangleCount, 0, "the road-line passes reach the mesh");
                Assert.IsTrue(lowered, "the second pass is a TrackFloor1 ramp -1 group leaning by one pass step");
                // pass 2 lies over the two halves (passes 0 and 1), and the original paints later passes
                // over earlier ones: pass 1 leans by one pass step, the road-line group (passes 2-4) by four
                Assert.That(built.Groups[roadLineGroup].ViewDepthBias,
                            Is.EqualTo(4f * TrackMeshBuilder.PassQuadsLean).Within(1e-6f),
                            "the road-line passes lean past the panel halves they overlap");
                Assert.Less(built.Groups[roadLineGroup].ViewDepthBias, TrackMeshBuilder.SpanQuadsLean,
                            "and still stay behind a span painted after its passes");

                var verticesPerPanel = new Dictionary<int, int>();
                foreach (var source in built.CornerSources)
                {
                    if (source.Unknown09 != 0x90) continue;
                    int count;
                    verticesPerPanel.TryGetValue(source.PanelId, out count);
                    verticesPerPanel[source.PanelId] = count + 1;
                }
                Assert.AreEqual(25, verticesPerPanel.Count, "LONDON has 25 drawn mode 0x90 panels");
                foreach (var pair in verticesPerPanel)
                    Assert.AreEqual(20, pair.Value, "five four-slot passes on panel " + pair.Key);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>
        /// A flat record with a non-zero shift is filled with the original's procedural noise
        /// (`FUN_0001BA7D` sets `[0x18210] = 4` at 0x1BBC1 when material +0x2C != 0, and `FUN_000312D4`
        /// masks a per-pixel LCG draw by `(1 &lt;&lt; shift) - 1` and adds it to the truncated ramp index).
        /// LONDON's material 45 "ground" has shift 2: its 12 flat panels carry `_NoiseMask` 3 (noise
        /// +0..3 over the ramp's base 16), and the 93 Tokyo `Pavement` panels carry mask 1.
        /// </summary>
        [Test]
        public void AFlatRecordWithAShiftGetsTheProceduralNoiseFill()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var built = BuildTrack("LONDON");
            try
            {
                TrackMeshGroup ground = null;
                foreach (var group in built.Groups)
                    if (group.MaterialName == "ground") ground = group;
                Assert.IsNotNull(ground, "LONDON's ground material is a group of the mesh");
                Assert.AreEqual(3, ground.NoiseMask, "shift 2 -> mask (1 << 2) - 1 = 3");
                Assert.IsTrue(ground.IsShadedFill, "the noise fill still takes its base colour from the panel shade");
                var palette = PaletteFile.ParseTrackPalette(Entry("LONDON", ".PAL"), "LONDON.PAL").Value;
                var material = TrackMaterialBuilder.Build(new[] { ground }, palette, "LONDON", null)[0];
                Assert.AreEqual(3f, material.GetFloat("_NoiseMask"), "the material carries the mask to PaletteLit");

                var floor = built.Groups.FirstOrDefault(g => g.MaterialName == "TrackFloor1");
                Assert.IsNotNull(floor, "LONDON's TrackFloor1 group");
                Assert.AreEqual(0, floor.NoiseMask, "shift 0 = the ordinary flat fill, no noise");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }

            var tokyo = BuildTrack("TOKYO");
            try
            {
                var pavement = tokyo.Groups.FirstOrDefault(g => g.MaterialName == "Pavement");
                Assert.IsNotNull(pavement, "TOKYO's Pavement group");
                Assert.AreEqual(1, pavement.NoiseMask, "TOKYO's Pavement has shift 1 -> mask 1");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tokyo.Mesh);
            }
        }

        static string Spans(TrackPatternTable pattern)
        {
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < pattern.Spans.Count; i++)
            {
                if (i > 0) text.Append(' ');
                text.Append(pattern.Spans[i].From).Append('-').Append(pattern.Spans[i].To);
            }
            return text.ToString();
        }

        static void AssertWeights(float[] lambda, params float[] expected)
        {
            Assert.AreEqual(expected.Length, lambda.Length, "the block's corner count");
            for (int i = 0; i < expected.Length; i++)
                Assert.That(lambda[i], Is.EqualTo(expected[i]).Within(1e-6f), "weight " + i);
        }

        /// <summary>
        /// Every emitted triangle turns the way the panel's own normal says (the builder reverses the fan
        /// when the pool corners and the stored normal disagree).  This is the check that the normal in the
        /// file is the normal of the polygon in Unity's frame, i.e. that the axes are not rotated.
        /// </summary>
        [Test]
        public void EveryTriangleTurnsTheWayItsPanelNormalDoes()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var built = BuildTrack("NORWAY");
            try
            {
                var vertices = built.Mesh.vertices;
                var normals = built.Mesh.normals;
                int checkedTriangles = 0, degenerate = 0, opposing = 0;
                for (int submesh = 0; submesh < built.Mesh.subMeshCount; submesh++)
                {
                    var indices = built.Mesh.GetTriangles(submesh);
                    for (int i = 0; i + 2 < indices.Length; i += 3)
                    {
                        Vector3 a = vertices[indices[i]], b = vertices[indices[i + 1]], c = vertices[indices[i + 2]];
                        var cross = Vector3.Cross(b - a, c - a);
                        // a span is a 1/256-width strip and may be a few millimetres long on a narrow
                        // panel, so only an exact-zero sliver counts; anything visible must turn with
                        // the panel normal
                        if (cross.sqrMagnitude < 1e-12f) { degenerate++; continue; }
                        checkedTriangles++;
                        if (Vector3.Dot(cross.normalized, normals[indices[i]]) < -1e-3f) opposing++;
                    }
                }

                Assert.Greater(checkedTriangles, 500);
                Assert.AreEqual(0, opposing, "a triangle turns against the normal it was built from");
                Assert.AreEqual(0, degenerate, "ear clipping emits no sliver triangles");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        [Test]
        public void ATexturedPanelShowsItsPictureUntinted()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // CAN's water is the case that made this visible: the record is (166,170,9) - yellow-green - and
            // its picture is blue, so tinting the picture by the record turned the water green.
            var built = BuildTrack("CAN", true);
            try
            {
                var colors = built.Mesh.colors32;
                int textured = 0, flat = 0;
                for (int g = 0; g < built.Groups.Count; g++)
                {
                    var group = built.Groups[g];
                    if (group.TriangleCount == 0) continue;
                    var indices = built.Mesh.GetIndices(g);
                    if (group.TextureId != null)
                    {
                        textured++;
                        foreach (int index in indices)
                        {
                            Assert.AreEqual(255, colors[index].r, group.MaterialName);
                            Assert.AreEqual(255, colors[index].g, group.MaterialName);
                            Assert.AreEqual(255, colors[index].b, group.MaterialName);
                        }
                    }
                    else
                    {
                        flat++;
                        // a flat surface keeps the record's colour as its vertex colour
                        Assert.That(colors[indices[0]].r + colors[indices[0]].g + colors[indices[0]].b,
                                    Is.GreaterThan(0), group.MaterialName);
                    }
                }

                Assert.Greater(textured, 5, "CAN has textured surfaces");
                Assert.Greater(flat, 5, "CAN has flat surfaces too");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        [Test]
        public void TrackTexturesClampAtThePanelEdgeInsteadOfWrapping()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // Wide panels' texture coordinates are all inside [0, 1].  Repeating the picture made an
            // interpolated V a hair over 1 (or under 0) sample the opposite edge, drawing thin seams
            // along shared panel boundaries; NORWAY's nrrc1t3 rock-top strip is the reproduction case.
            using (var archive = ResArchive.Open(Archive()).Value)
            {
                var palette = PaletteFile.ParseTrackPalette(
                    archive.Read(ContentId.FromEntry("NORWAY", ".PAL")).Value, "NORWAY.PAL").Value;
                Texture2D texture = null;
                try
                {
                    texture = TrackMaterialBuilder.LoadTexture("nrrc1t3.spr", id =>
                    {
                        ContentId parsed;
                        Assert.IsTrue(ContentId.TryParse(id, out parsed), id);
                        return archive.Read(parsed).Value;
                    }, palette, "NORWAY");
                    Assert.IsNotNull(texture, "NORWAY's rock-top picture loads");
                    Assert.AreEqual(FilterMode.Point, texture.filterMode);
                    Assert.AreEqual(TextureWrapMode.Clamp, texture.wrapMode,
                                    "a panel edge samples its own edge texel, not the wrapped opposite edge");
                }
                finally
                {
                    if (texture != null) UnityEngine.Object.DestroyImmediate(texture);
                }
            }
        }

        [Test]
        public void TheFlatSurfaceTakesItsColourFromTheRecordsShadeRamp()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // A .MAT record's three bytes are not a colour: +0x10 is the ramp's base and +0x11 its top, and a
            // flat panel is painted with an index between them (FUN_0001CCE9 / FUN_0001A1C8):
            //   0x1a313  EAX = mat[+0x14] - mat[+0x10]   ; the two ends of the ramp
            //   0x1a319  MUL BP                          ; BP = the shade, 0..0x4000
            //   0x1a31c  SHRD AX,DX,0xe                  ; >> 14 (truncating)
            //   0x1a321  ADD EAX,mat[+0x10]
            // The shade is the slot's +0x20 light (FUN_00039427): L=0x4000 settles at ambient 3128 /
            // diffuse 13255 (FUN_0001C4B6 returns ambient + diffuse when a record's factors are zero, so a
            // flat fill reaches the top while a high mode's passes use only the diffuse shade).
            TrackShading.SlotLight(0x4000, out int ambient, out int diffuse);
            Assert.AreEqual(3128, ambient, "0x4000 settles at the measured ambient 0xC38");
            Assert.AreEqual(13255, diffuse, "and diffuse 0x33C7");
            TrackShading.SlotLight(0x0000, out int darkAmbient, out int darkDiffuse);
            Assert.AreEqual(0, darkAmbient, "a slot without light has no ambient");
            Assert.AreEqual(0, darkDiffuse, "and no diffuse");

            var materials = MaterialFile.Parse(Entry("CAN", ".MAT"), "CAN.MAT");
            Assert.IsTrue(materials.Ok);
            var floor = materials.Value.Materials[17];
            Assert.AreEqual("TrackFloor1", floor.Name);
            Assert.AreEqual(4, floor.ShadeBase, "TrackFloor1's ramp starts at palette 4");
            Assert.AreEqual(18, floor.ShadeTop, "and ends at 18 (the loader's rounded green)");
            Assert.IsTrue(string.IsNullOrEmpty(floor.TextureName), "the record names no texture at all");
            int floorFlat = TrackShading.FlatFillShade(floor, 0, ambient, diffuse);
            Assert.AreEqual(ambient + diffuse, floorFlat, "zero factors return ambient + diffuse");
            Assert.AreEqual(17, TrackShading.ShadeIndex(floor.ShadeBase, floor.ShadeTop, floorFlat),
                            "the full-light flat fill reaches the top of TrackFloor1's ramp");
            Assert.AreEqual(15, TrackShading.ShadeIndex(floor.ShadeBase, floor.ShadeTop, diffuse),
                            "a high mode's passes use only the diffuse shade");
            var yellow = materials.Value.Materials[15];
            Assert.AreEqual("SDYellow", yellow.Name);
            Assert.AreEqual(80, yellow.ShadeBase, "SDYellow's ramp is 80..92");
            Assert.AreEqual(91, TrackShading.ShadeIndex(yellow.ShadeBase, yellow.ShadeTop,
                                                        TrackShading.FlatFillShade(yellow, 0, ambient, diffuse)),
                            "the flat fill reaches near the ramp's top");
            Assert.AreEqual(89, TrackShading.ShadeIndex(yellow.ShadeBase, yellow.ShadeTop, diffuse),
                            "the border pass uses the diffuse shade");
            var roof = materials.Value.Materials[32];
            Assert.AreEqual("TrackRoof1", roof.Name);
            Assert.AreEqual(2, TrackShading.ShadeIndex(roof.ShadeBase, roof.ShadeTop,
                                                      TrackShading.FlatFillShade(roof, 0, darkAmbient, darkDiffuse)),
                            "a dark slot leaves the ceiling at the ramp's base");
        }

        /// <summary>
        /// The two LONDON panels from the brightness report: slot 0x5304 box 0xB95F panel 3 (mode 0x02,
        /// TrackWall1) is in a dark tunnel slot (flag 0x0000) and must stay at its ramp base, while slot
        /// 0x41D0 box 0x35A0 panel 2 (mode 0x90, TrackFloor1) is in a full-light slot (flag 0x4000) and
        /// its high-mode passes must use the slot diffuse shade.  Both shades are baked per vertex in
        /// TEXCOORD3 (mesh.uv4), not a single constant 0x1000.
        /// </summary>
        [Test]
        public void TheSlotLightAndMaterialFactorsSetTheBakedBrightness()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var built = BuildTrack("LONDON");
            try
            {
                var shade = built.Mesh.uv4;
                Assert.IsNotNull(shade, "the track mesh carries the baked shade channel");

                var wall = built.PanelInstances.First(i => i.SlotOffset == 0x5304 && i.PanelIndex == 3);
                Assert.AreEqual(0xb95f, wall.BoxOffset);
                Assert.AreEqual(0xb9e9, wall.PanelOffset);
                Assert.AreEqual(41, wall.MaterialIndex);
                int wallVertex = -1;
                for (int v = 0; v < built.CornerSources.Count; v++)
                    if (built.CornerSources[v].PanelId == wall.Id) { wallVertex = v; break; }
                Assert.GreaterOrEqual(wallVertex, 0, "the tunnel wall's corner is in the mesh");
                Assert.AreEqual(0f, shade[wallVertex].x, "the dark slot's flat shade is 0");
                Assert.AreEqual(0f, shade[wallVertex].y, "and its diffuse shade is 0");
                Assert.AreEqual(3, TrackShading.ShadeIndex(3, 16, (int)shade[wallVertex].x),
                                "TrackWall1 stays at its ramp base in the dark tunnel");

                var floor = built.PanelInstances.First(i => i.SlotOffset == 0x41d0 && i.PanelIndex == 2);
                Assert.AreEqual(0x35a0, floor.BoxOffset);
                Assert.AreEqual(0x3622, floor.PanelOffset);
                Assert.AreEqual(39, floor.MaterialIndex);
                int floorVertex = -1;
                for (int v = 0; v < built.CornerSources.Count; v++)
                    if (built.CornerSources[v].PanelId == floor.Id) { floorVertex = v; break; }
                Assert.GreaterOrEqual(floorVertex, 0, "the outdoor road's corner is in the mesh");
                Assert.AreEqual(16383f, shade[floorVertex].x, "zero factors give ambient + diffuse = 0x3FFF");
                Assert.AreEqual(13255f, shade[floorVertex].y, "the full-light slot's diffuse shade is 0x33C7");
                Assert.AreEqual(15, TrackShading.ShadeIndex(3, 18, (int)shade[floorVertex].y),
                                "mode 0x90's passes use the slot diffuse shade, palette 15");

                Assert.IsTrue(built.Groups.Any(g => g.MaterialName == "TrackWall1" && g.UsesFlatFillShade),
                              "the low mode's body uses the flat-fill shade");
                Assert.IsTrue(built.Groups.Any(g => g.MaterialName == "TrackFloor1" && !g.UsesFlatFillShade),
                              "mode 0x90's passes use the diffuse shade");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        [Test]
        public void TheRendererGateKeepsTheTunnelRoofsAndDropsTheSkyLids()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // The renderer's own gate, read off `FUN_0003948C`: a box's panel list is walked and a panel
            // whose flag byte +0x08 has bit 0 or bit 2 is skipped (0x394B8: MOV AL,[EDI+0x8] / TEST AL,0x5 /
            // JNZ the next-panel label).  In CAN's data both populations are untextured and face down, so
            // only the flag byte tells them apart: the 37 sky lids over the open canyon carry 0x0C and must
            // stay out of the mesh, the tunnel roofs (and the start area's) carry 0x00 and must be in it.
            var graph = TrackSlotGraph.Parse(Entry("CAN", ".TRD"), "CAN.TRD");
            var offsets = new List<int>();
            foreach (var slot in graph.Value.Slots)
                if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
            var geometry = TrackGeometry.Parse(Entry("CAN", ".TRC"), offsets, "CAN.TRC");
            var materials = MaterialFile.Parse(Entry("CAN", ".MAT"), "CAN.MAT");
            Assert.IsTrue(geometry.Ok && materials.Ok);

            int lids = 0, roofs = 0, lidKept = 0, roofKept = 0;
            var seen = new HashSet<int>();
            foreach (var slot in graph.Value.Slots)
            {
                if (slot.BoxOffset == 0 || !geometry.Value.Boxes.TryGetValue(slot.BoxOffset, out var box)) continue;
                if (!seen.Add(slot.BoxOffset)) continue;
                foreach (var panel in box.Panels)
                {
                    if (panel.Indices.Count < 3 || panel.NormalY > -11469) continue;
                    var record = materials.Value.Materials[panel.MaterialIndex];
                    if (!string.IsNullOrEmpty(record.TextureName)) continue;      // a textured roof is scenery
                    if ((panel.Flags & 0x01) != 0) continue;                      // the collision shell
                    bool kept = TrackMeshBuilder.IsDrawn(panel, materials.Value);
                    if ((panel.Flags & 0x04) != 0) { lids++; if (kept) lidKept++; }
                    else { roofs++; if (kept) roofKept++; }
                }
            }
            Assert.Greater(lids, 20, "CAN's sky lids carry bit 2");
            Assert.AreEqual(0, lidKept, "bit 2 is the renderer's skip, so no lid is drawn");
            Assert.Greater(roofs, 50, "CAN's tunnel roofs carry no gate bit");
            Assert.AreEqual(roofs, roofKept, "a tunnel roof is drawn");

            // and the mesh carries them: they are its only untextured downward surface
            var built = BuildTrack("CAN");
            try
            {
                var roof = built.Groups.FirstOrDefault(g => g.MaterialName.StartsWith("TrackRoof1"));
                Assert.IsNotNull(roof, "the tunnel's roof is a material group of the mesh");
                Assert.Greater(roof.TriangleCount, 30, "the tunnel's roof is more than a token triangle");
            }
            finally
            {
                if (built != null) UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        [Test]
        public void TheShoreAlwaysDrawsTheCutOutMemberOfItsFamily()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // CAN's shore family `canfl1*` holds two members that differ in exactly one thing: `canfl12` has
            // the blue water band the river runs through, and `canfl13` is the same shore with that band
            // transparent.  The shore is a picture of the river's edge, so the band is water wherever the
            // strip is drawn - above the water, below it, next to it - and the family's cut-out member is
            // the one to draw.  Baking follows the game's own transparency rule for it: header +0x08 names
            // the index the blitter skips (docs/formats/spr.md), and `SpriteTexture` uploads those pixels
            // with alpha 0.
            using (var archive = ResArchive.Open(Archive()).Value)
            {
                var registry = ContentRegistry.FromArchive(archive);
                Func<ContentId, bool> cutOut = id =>
                {
                    var read = archive.Read(id);
                    if (!read.Ok) return false;
                    var sprite = SpriteFile.Parse(read.Value, id.FileName);
                    return sprite.Ok && sprite.Value.TransparentIndex >= 0;
                };

                // the rule the bake and the hydrator use: the member that stores transparency, always
                var resolved = TextureFamily.Resolve(registry, "canfl1*.spr", cutOut);
                Assert.IsTrue(resolved.HasValue, "the shore family holds a cut-out member");
                var cut = SpriteFile.Parse(archive.Read(resolved.Value).Value, resolved.Value.FileName).Value;
                Assert.IsTrue(cutOut(resolved.Value), resolved.Value.Value + " is the member with transparency");

                // and it is the opaque member's band, cut out: same size, and where the cut-out is
                // transparent the opaque one carries one and the same index
                ContentId twin;
                Assert.IsTrue(ContentId.TryParse("canfl12.spr", out twin), "the opaque twin is in the archive");
                var opaque = SpriteFile.Parse(archive.Read(twin).Value, "canfl12.spr").Value;
                Assert.AreEqual(opaque.Width, cut.Width);
                Assert.AreEqual(opaque.Height, cut.Height);
                Assert.IsTrue(cut.TransparentIndex >= 0, "the cut-out member names a transparent index");
                Assert.IsFalse(opaque.TransparentIndex >= 0, "the twin is opaque");

                int bandPixels = 0;
                var histogram = new Dictionary<int, int>();
                for (int i = 0; i < opaque.Indices.Length; i++)
                {
                    if (cut.Indices[i] != cut.TransparentIndex) continue;
                    bandPixels++;
                    int index = opaque.Indices[i];
                    histogram[index] = histogram.TryGetValue(index, out int count) ? count + 1 : 1;
                }
                Assert.Greater(bandPixels, 1000, "the cut-out removes the water band");
                int band = histogram.OrderByDescending(pair => pair.Value).First().Key;
                float share = (float)histogram[band] / bandPixels;
                Assert.Greater(share, 0.99f, "the cut-out is the opaque picture's water band (index " + band + ")");
                Assert.AreNotEqual(opaque.TransparentIndex, band, "the band is not the opaque member's own cut-out");
            }
        }

        [Test]
        public void PanelTextureCoordinatesFlipVForUnity()
        {
            // the panel counts V down from the picture's top row; the uploaded texture has row 0 at V = 1
            var mapped = TrackMeshBuilder.TextureCoordinate(new TrackTexCoord(0x2000, 0x1000));
            Assert.AreEqual(0.5f, mapped.x, 1e-6f);
            Assert.AreEqual(0.75f, mapped.y, 1e-6f);
            var corner = TrackMeshBuilder.TextureCoordinate(new TrackTexCoord(0, 0));
            Assert.AreEqual(1f, corner.y, 1e-6f);
        }

        [Test]
        public void TheShoreIsDrawnOverTheRiverItIsCutOutFor()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // CAN's floor is cut out exactly where the river lies (`canfl13` is `canfl12` with its water band
            // removed), and a hole is only meaningful if the river is already behind it - so the floor draws
            // *after* the river.  That is what gives the river its winding coastline: without it the water
            // quad's straight edge shows instead of the shore's ragged one.
            var built = BuildTrack("CAN", true);
            try
            {
                var water = built.Groups.Where(g => g.MaterialName.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0
                                                     && g.IsOverlayLayer).ToList();
                var shore = built.Groups.Where(g => g.MaterialName.StartsWith("TRNCFloor") && g.IsCovered).ToList();
                Assert.Greater(water.Count, 0, "the river is an overlay layer");
                Assert.Greater(shore.Count, 0, "the floor the river covers is a layer too");

                int riverRank = water.Min(w => w.OverlayOrder);
                foreach (var floor in shore)
                {
                    Assert.IsTrue(floor.IsDecal, floor.MaterialName);
                    Assert.Greater(floor.OverlayOrder, riverRank,
                                   "the cut-out floor draws after the river it is cut out for");
                }

                // the floor in the open is not a layer of its own: nothing is laid on it, so it keeps rank 0
                // and the renderer's submesh order never has to decide anything about it
                var plain = built.Groups.Where(g => g.MaterialName.StartsWith("TRNCFloor") && !g.IsCovered
                                                    && !g.IsOverlayLayer).ToList();
                Assert.Greater(plain.Count, 0);
                foreach (var group in plain) Assert.AreEqual(0, group.OverlayOrder, group.MaterialName);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        [Test]
        public void TheOverlayLayersKeepTheFilesOrder()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // the river is record 30 and the bank whose picture carries its water fringe is record 41, so the
            // bank must stack above the water - otherwise the river paints over the bank (or the bank's flat
            // fringe paints over the ripples)
            var built = BuildTrack("CAN", true);
            try
            {
                var overlays = built.Groups.Where(g => g.IsOverlayLayer && g.OverlayOrder > 0)
                                           .OrderBy(g => g.OverlayOrder).ToList();
                Assert.GreaterOrEqual(overlays.Count, 2, "CAN has more than one overlay layer");
                for (int i = 1; i < overlays.Count; i++)
                    Assert.Less(overlays[i - 1].OverlayOrder, overlays[i].OverlayOrder,
                                "every layer has a rank of its own");
                int water = overlays.FindIndex(g => g.MaterialName.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0);
                int bank = overlays.FindIndex(g => g.MaterialName.StartsWith("TRNCBank"));                Assert.GreaterOrEqual(water, 0, "the river is an overlay");
                Assert.GreaterOrEqual(bank, 0, "the bank is an overlay");
                Assert.Less(water, bank, "the bank stacks above the river");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        [Test]
        public void TheTrackKeepsTheOriginalsVertexPositions()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // The original composes every corner as `(i16 pool value << 6) + slot origin` in 16.16
            // (FUN_00038709 adds [0x33D70..78], which FUN_00039ACA/FUN_00039E67 set from the slot's
            // +0x12/+0x16/+0x1A) and nothing else.  A layer is *not* moved off the surface under it - the
            // file's river and the bank drawn over it are both at y = 16.000, and the running game computes
            // 16.000 for both too (traced through 0x38709 on an Arizona lap) - so the mesh must reproduce the
            // file's positions exactly, layer rank or not.
            var built = BuildTrack("CAN", true);
            try
            {
                var expected = new List<Vector3>();
                var graph = TrackSlotGraph.Parse(Entry("CAN", ".TRD"), "CAN.TRD").Value;
                var scenery = TrackScenery.Parse(Entry("CAN", ".TRD"), "CAN.TRD").Value;
                var geometry = TrackGeometry.Parse(Entry("CAN", ".TRC"),
                                                   TrackMeshBuilder.BoxOffsets(graph, scenery), "CAN.TRC").Value;
                var materials = MaterialFile.Parse(Entry("CAN", ".MAT"), "CAN.MAT").Value;
                int borderMaterial = TrackMeshBuilder.FindBorderMaterial(materials);
                foreach (var slot in TrackMeshBuilder.Placements(graph, scenery))
                {
                    TrackBoxGeometry box;
                    if (slot.BoxOffset == 0 || !geometry.Boxes.TryGetValue(slot.BoxOffset, out box)) continue;
                    for (int panelIndex = 0; panelIndex < box.PanelCount; panelIndex++)
                    {
                        var panel = box.PanelAt(panelIndex);
                        if (panel.Indices.Count < 3 ||
                            !TrackMeshBuilder.IsDrawn(panel, materials, box.IsSceneryPanel(panelIndex))) continue;
                        // A strip panel's corners are not the file's: it draws the pass polygons of its slot
                        // block, whose corners are weighted sums of the panel's (TrackPatternTable, checked
                        // by TheStripBlockIsThePanelsDyadicSubdivision).  Its vertex count still has to be
                        // the one the builder reserves, which the end-of-test length check holds.
                        var pattern = TrackMeshBuilder.PatternFor(panel, materials, borderMaterial);
                        var lights = TrackMeshBuilder.LightFor(panel, materials);
                        if (lights != null)
                        {
                            for (int k = 0; k < panel.Indices.Count + lights.VertexCount; k++) expected.Add(new Vector3(float.NaN, 0f, 0f));
                            continue;
                        }
                        if (pattern != null)
                        {
                            // a low mode's pattern sits on the panel's own fill, whose corners are the file's
                            if (panel.Unknown09 < 0x80)
                            {
                                foreach (int index in panel.Indices)
                                {
                                    var corner = box.Pool.Vertices[index];
                                    expected.Add(new Vector3((float)(slot.Origin.X + corner.WorldX),
                                                             (float)(slot.Origin.Y + corner.WorldY),
                                                             (float)(slot.Origin.Z + corner.WorldZ)));
                                }
                            }
                            for (int k = 0; k < pattern.VertexCount; k++) expected.Add(new Vector3(float.NaN, 0f, 0f));
                            continue;
                        }
                        foreach (int index in panel.Indices)
                        {
                            var vertex = box.Pool.Vertices[index];
                            expected.Add(new Vector3((float)(slot.Origin.X + vertex.WorldX),
                                                     (float)(slot.Origin.Y + vertex.WorldY),
                                                     (float)(slot.Origin.Z + vertex.WorldZ)));
                        }
                    }
                }

                var drawn = built.Mesh.vertices;
                Assert.AreEqual(expected.Count, drawn.Length, "one corner per drawn panel corner");
                for (int i = 0; i < drawn.Length; i++)
                {
                    if (float.IsNaN(expected[i].x)) continue;   // a strip panel's weighted corners
                    Assert.AreEqual(expected[i].x, drawn[i].x, 1e-3f, "corner " + i + " x is the file's");
                    Assert.AreEqual(expected[i].y, drawn[i].y, 1e-3f, "corner " + i + " y is the file's");
                    Assert.AreEqual(expected[i].z, drawn[i].z, 1e-3f, "corner " + i + " z is the file's");
                }

                // the two river levels the file holds, unaltered: the main channel at 16.000 (the canyon
                // floor's height, Â±the file's 1/1024 quantum) and the pool behind the dam at 16.705
                // (slot 0x1cee) - a layer rank must never show up as a height
                var riverHeights = new List<float>();
                for (int submesh = 0; submesh < built.Groups.Count; submesh++)
                {
                    if (built.Groups[submesh].MaterialName.IndexOf("Water", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var indices = built.Mesh.GetIndices(submesh);
                    Assert.Greater(indices.Length, 0, built.Groups[submesh].MaterialName + " has triangles");
                    foreach (int index in indices) riverHeights.Add(drawn[index].y);
                }
                Assert.Greater(riverHeights.Count, 0, "CAN carries its river");
                float lowest = riverHeights.Min();
                Assert.AreEqual(16f, lowest, 0.002f, "the river is level with the canyon floor, not lifted off it");
                float highest = riverHeights.Max();
                Assert.AreEqual(16.705f, highest, 0.002f, "the pool behind the dam is the only higher level");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        [Test]
        public void TheLayersAreInTheMeshesDrawOrder()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // The original has no depth buffer: it settles two coincident surfaces by painting the later
            // panel over the earlier one.  The mesh reproduces that as the submesh order (one renderer draws
            // its submeshes in index order, and the track material keeps `ZTest LEqual`, so the later layer
            // wins the tie), which is why a rank is a draw order and not a displacement.
            var built = BuildTrack("CAN", true);
            try
            {
                for (int i = 1; i < built.Groups.Count; i++)
                    Assert.LessOrEqual(built.Groups[i - 1].OverlayOrder, built.Groups[i].OverlayOrder,
                                       "submesh " + i + " (" + built.Groups[i].MaterialName + ") draws after " +
                                       built.Groups[i - 1].MaterialName);

                var water = built.Groups.First(g => g.MaterialName.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0);
                var bank = built.Groups.Last(g => g.MaterialName.StartsWith("TRNCBank"));
                Assert.Less(IndexOf(built.Groups, water), IndexOf(built.Groups, bank),
                            "the bank is painted after the river it carries the fringe of");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        static int IndexOf(IReadOnlyList<TrackMeshGroup> groups, TrackMeshGroup group)
        {
            for (int i = 0; i < groups.Count; i++) if (ReferenceEquals(groups[i], group)) return i;
            return -1;
        }

        [Test]
        public void EveryCornerCarriesItsPanelsPaintOrder()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // The original has no depth buffer: `FUN_00039ACA` hands a box's panels to the drawer in the
            // order they sit in the box's panel list, so a panel drawn later paints over one drawn earlier.
            // The mesh carries that index per corner (TEXCOORD1.x, TrackMeshBuilder.PaintChannel) and the
            // shader leans the fragment by it, which is what puts CAN's sand bar over the river it lies in
            // and the river's shore over the river - both coincident to 1/1024.
            var built = BuildTrack("CAN", true);
            try
            {
                var expected = new List<Vector2>();
                var graph = TrackSlotGraph.Parse(Entry("CAN", ".TRD"), "CAN.TRD").Value;
                var scenery = TrackScenery.Parse(Entry("CAN", ".TRD"), "CAN.TRD").Value;
                var geometry = TrackGeometry.Parse(Entry("CAN", ".TRC"),
                                                   TrackMeshBuilder.BoxOffsets(graph, scenery), "CAN.TRC").Value;
                var materials = MaterialFile.Parse(Entry("CAN", ".MAT"), "CAN.MAT").Value;
                int borderMaterial = TrackMeshBuilder.FindBorderMaterial(materials);
                foreach (var slot in TrackMeshBuilder.Placements(graph, scenery))
                {
                    TrackBoxGeometry box;
                    if (slot.BoxOffset == 0 || !geometry.Boxes.TryGetValue(slot.BoxOffset, out box)) continue;
                    for (int i = 0; i < box.PanelCount; i++)
                    {
                        var panel = box.PanelAt(i);
                        if (panel.Indices.Count < 3 ||
                            !TrackMeshBuilder.IsDrawn(panel, materials, box.IsSceneryPanel(i))) continue;
                        var pattern = TrackMeshBuilder.PatternFor(panel, materials, borderMaterial);
                        var lights = TrackMeshBuilder.LightFor(panel, materials);
                        if (lights != null)
                        {
                            for (int k = 0; k < panel.Indices.Count + lights.VertexCount; k++) expected.Add(new Vector2(float.NaN, 0f));
                            continue;
                        }
                        if (pattern != null)
                        {
                            // a low mode's pattern sits on the panel's own fill (its index), then the
                            // pattern's own corners carry the mode's paint values
                            for (int k = 0; k < (panel.Unknown09 < 0x80 ? panel.Indices.Count : 0); k++)
                                expected.Add(new Vector2(i, 0f));
                            for (int k = 0; k < pattern.VertexCount; k++) expected.Add(new Vector2(float.NaN, 0f));
                            continue;
                        }
                        for (int corner = 0; corner < panel.Indices.Count; corner++)
                            expected.Add(new Vector2(i, 0f));
                    }
                }

                var paint = built.Mesh.uv2;
                Assert.AreEqual(expected.Count, paint.Length, "one paint index per corner");
                for (int i = 0; i < paint.Length; i++)
                {
                    if (float.IsNaN(expected[i].x)) continue;   // a strip panel's passes
                    Assert.AreEqual(expected[i].x, paint[i].x, "corner " + i + " carries its panel's index");
                }

                // the index is per box and starts at 0, so a box's panels are told apart by it
                Assert.Greater(paint.Max(v => v.x), 5f, "a box draws more than five panels");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        [Test]
        public void PaintOrderStepClearsTheCanWaterBankOnePoolUnitOffset()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // CAN box 0x4e06 lists water panel 7 (`WaterTRRF`) before the bank panel 11 (`TRNCBank`).
            // The bank is flat at y = 16.000, while one water vertex sits one pool unit higher
            // (0.0009766 world).  The original paints the later bank over the water; the port's paint
            // step must be larger than that one-unit slope or the water cuts through the bank.
            var graph = TrackSlotGraph.Parse(Entry("CAN", ".TRD"), "CAN.TRD").Value;
            var scenery = TrackScenery.Parse(Entry("CAN", ".TRD"), "CAN.TRD").Value;
            var offsets = TrackMeshBuilder.BoxOffsets(graph, scenery);
            var materials = MaterialFile.Parse(Entry("CAN", ".MAT"), "CAN.MAT").Value;
            var geometry = TrackGeometry.Parse(Entry("CAN", ".TRC"), offsets, "CAN.TRC", materials).Value;

            TrackSlot boxSlot = default;
            bool found = false;
            foreach (var slot in TrackMeshBuilder.Placements(graph, scenery))
                if (slot.BoxOffset == 0x4e06) { boxSlot = slot; found = true; break; }
            Assert.IsTrue(found, "CAN places box 0x4e06");
            var box = geometry.Boxes[0x4e06];
            TrackPanel water = box.PanelAt(7), bank = box.PanelAt(11);
            Assert.AreEqual("WaterTRRF", materials.Materials[water.MaterialIndex].Name);
            Assert.AreEqual("TRNCBank", materials.Materials[bank.MaterialIndex].Name);

            double bankY = boxSlot.Origin.Y + box.Pool.Vertices[bank.Indices[0]].WorldY;
            double maxWaterOffset = 0;
            foreach (int index in water.Indices)
            {
                double waterY = boxSlot.Origin.Y + box.Pool.Vertices[index].WorldY;
                maxWaterOffset = System.Math.Max(maxWaterOffset, waterY - bankY);
            }
            Assert.Greater(maxWaterOffset, 0.0, "the water is tilted one pool unit above the bank");
            Assert.Greater(TrackMeshBuilder.LayerDepthBias, maxWaterOffset,
                           "one paint step must clear the one-pool-unit water corner");
        }

        [Test]
        public void TheDecalDetectionFollowsThePanelGeometry()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // counted from the files: CAN's river is 37 overlays over the tiled floor, and no floor panel is
            // ever the overlay (measured: 37 WaterTRRF contain a coplanar centroid, 45 + 35 TRNCFloor1/2 only
            // have theirs contained)
            var graph = TrackSlotGraph.Parse(Entry("CAN", ".TRD"), "CAN.TRD");
            var offsets = new List<int>();
            foreach (var slot in graph.Value.Slots)
                if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
            var geometry = TrackGeometry.Parse(Entry("CAN", ".TRC"), offsets, "CAN.TRC");
            var materials = MaterialFile.Parse(Entry("CAN", ".MAT"), "CAN.MAT");

            var overlays = TrackMeshBuilder.FindOverlays(graph.Value, geometry.Value);
            Assert.Greater(overlays.Count, 20, "the detection finds the river's overlays");

            int water = 0, waterOverlays = 0, floor = 0, floorOverlays = 0;
            foreach (var box in geometry.Value.Boxes.Values)
                foreach (var panel in box.Panels)
                {
                    if (panel.Indices.Count < 3) continue;
                    string name = materials.Value.Materials[panel.MaterialIndex].Name;
                    bool overlay = overlays.Contains(panel);
                    if (name.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        water++;
                        if (overlay) waterOverlays++;
                    }
                    else if (name.StartsWith("TRNCFloor"))
                    {
                        floor++;
                        if (overlay) floorOverlays++;
                    }
                }

            Assert.Greater(water, 30, "CAN's water panels");
            Assert.Greater(waterOverlays, 30, "the river lies on the floor, so its panels are overlays");
            Assert.AreEqual(89, floor, "CAN's tunnel floor: TRNCFloor1 49 + TRNCFloor2 40");

            // the floor is what is *covered*: only two of its 89 panels contain another coplanar centre, and
            // that is a measurement, not a tolerance - the probes measured the same two (a floor panel laid
            // over its own twin where the river's floor is doubled)
            Assert.AreEqual(2, floorOverlays, "the floor is covered, not the overlay");
        }

        /// <summary>
        /// The scenery groups (docs/formats/track.md, "the group table"): `FUN_00037819` walks the .TRD's
        /// 92 group records - 49 with a scenery tree at +0x06, 43 with a single slot at +0x04 - and draws
        /// the 205 slots they name.  The driving graph reaches only 49 of those, so the 156 the scenery adds
        /// (every tower, the skyline, the river, the lifts) were missing from the port until the groups were
        /// read.
        /// </summary>
        [Test]
        public void NewYorkSceneryIsTheGroupsTreesAndRuns()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var trd = Entry("NEWYORK", ".TRD");
            var groups = TrackGroupTable.Parse(trd, "NEWYORK.TRD");
            Assert.IsTrue(groups.Ok, groups.Problem?.ToString());
            Assert.AreEqual(92, groups.Value.Groups.Count);
            int trees = 0, runs = 0;
            foreach (var group in groups.Value.Groups)
            {
                if (group.Value06 != 0) trees++;
                else if (group.SlotRunOffset != 0) runs++;
                Assert.AreNotEqual(0, group.Value02, "the group's point table gates the whole group");
            }
            Assert.AreEqual(49, trees, "49 groups have a scenery tree");
            Assert.AreEqual(43, runs, "43 name one slot each");

            var scenery = TrackScenery.Parse(trd, "NEWYORK.TRD");
            Assert.IsTrue(scenery.Ok, scenery.Problem?.ToString());
            Assert.AreEqual(205, scenery.Value.Slots.Count, "the groups draw 205 slots");
            foreach (var slot in scenery.Value.Slots)
                Assert.AreNotEqual(0, slot.BoxOffset, "slot 0x" + slot.Offset.ToString("x") + " names a box");

            var graph = TrackSlotGraph.Parse(trd, "NEWYORK.TRD").Value;
            Assert.AreEqual(49, graph.Slots.Count);
            foreach (var slot in graph.Slots)
                Assert.IsTrue(scenery.Value.Slots.Any(s => s.Offset == slot.Offset),
                              "the driving graph's slot 0x" + slot.Offset.ToString("x") + " is one the scenery draws");

            // group 1 has no tree, so FUN_000378ad draws its single slot at +0x04 + 2: 0x0276, the bridge
            // deck (box 0x737b, material 8 Bridge1 in the second panel list)
            var bridge = scenery.Value.Slots.First(s => s.Offset == 0x0276);
            Assert.AreEqual(0x737b, bridge.BoxOffset);
            Assert.AreEqual(104f, bridge.Origin.X, 0.001f);
            Assert.AreEqual(256f, bridge.Origin.Z, 0.001f);
            var geometry = TrackGeometry.Parse(Entry("NEWYORK", ".TRC"), new List<int> { 0x737b }, "NEWYORK.TRC");
            Assert.IsTrue(geometry.Ok, geometry.Problem?.ToString());
            var deck = geometry.Value.Boxes[0x737b];
            Assert.AreEqual(0, deck.Panels.Count, "no panel in the first list");
            Assert.AreEqual(1, deck.SceneryPanels.Count, "one in the scenery list - the bridge deck");
            Assert.AreEqual("Bridge1", MaterialFile.Parse(Entry("NEWYORK", ".MAT"), "NEWYORK.MAT").Value
                                               .Materials[deck.SceneryPanels[0].MaterialIndex].Name);

            // the four .SHP objects the groups name: three boats on the river and a liberty-shaped one
            Assert.AreEqual(4, scenery.Value.Objects.Count);
            Assert.AreEqual(3, scenery.Value.Objects.Count(o => o.Shape == "nyboat1.shp"));
            Assert.AreEqual(1, scenery.Value.Objects.Count(o => o.Shape == "libertx.shp"));
            foreach (var entity in scenery.Value.Objects)
                Assert.IsTrue(ContentId.TryParse(entity.Shape, out _), entity.Shape + " is an archive entry");
        }

        /// <summary>
        /// The scenery objects `FUN_00037931` draws (docs/formats/track.md, "the scenery a group draws"):
        /// the 0x46-byte records' fields, the loader's copies of the shape's own header words
        /// (`+0x1C` the cull radius, `-yMin` the lift), the placement and the 2^exponent scale.  The
        /// three boats sit on the river at y = 0 with their hulls lifted to the waterline; the Statue
        /// stands on its island 0.29 up, 0.73 above it.
        /// </summary>
        [Test]
        public void NewYorkSceneryObjectsAreThreeBoatsAndTheStatueOfLiberty()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var scenery = TrackScenery.Parse(Entry("NEWYORK", ".TRD"), "NEWYORK.TRD").Value;
            Assert.AreEqual(4, scenery.Objects.Count);

            var boats = scenery.Objects.Where(o => o.Shape == "nyboat1.shp").OrderBy(o => o.Offset).ToList();
            Assert.AreEqual(3, boats.Count);
            for (int i = 0; i < boats.Count; i++)
            {
                var boat = boats[i];
                Assert.AreEqual(118012, boat.CullRadius, "the shape's own radius (nyboat1.shp +0x1C)");
                Assert.AreEqual(25704, boat.Lift, "-yMin: the hull starts at -0.392");
                Assert.AreEqual(0x0001, boat.VisibilityMask);
                Assert.IsFalse(boat.Billboard);
                Assert.AreEqual(0, boat.Position.RawY, "the anchor is at the waterline");
            }
            Assert.AreEqual(93.218f, boats[0].World.X, 0.001f);
            Assert.AreEqual(159.276f, boats[0].World.Z, 0.001f);
            Assert.AreEqual(0.392f, boats[0].World.Y, 0.001f);
            Assert.AreEqual(5, boats[0].PointIndex);
            Assert.AreEqual(7, boats[1].PointIndex);
            Assert.AreEqual(8, boats[2].PointIndex);
            Assert.AreEqual(84.153f, boats[1].World.X, 0.001f);
            Assert.AreEqual(157.827f, boats[1].World.Z, 0.001f);
            Assert.AreEqual(88.902f, boats[2].World.X, 0.001f);
            Assert.AreEqual(154.604f, boats[2].World.Z, 0.001f);

            var liberty = scenery.Objects.Single(o => o.Shape == "libertx.shp");
            Assert.AreEqual(50549, liberty.CullRadius);
            Assert.AreEqual(47832, liberty.Lift);
            Assert.AreEqual(0x0001, liberty.VisibilityMask);
            Assert.IsFalse(liberty.Billboard);
            Assert.AreEqual(6, liberty.PointIndex);
            Assert.AreEqual(103.086f, liberty.World.X, 0.001f);
            Assert.AreEqual(0.292f, liberty.Position.Y, 0.001f);
            Assert.AreEqual(1.022f, liberty.World.Y, 0.001f, "anchor 0.292 plus the lift 0.730");
            Assert.AreEqual(104.785f, liberty.World.Z, 0.001f);

            // the loader copies the shape's header words: the radius at +0x1C and minus the shape's yMin
            foreach (var entity in scenery.Objects)
            {
                var bytes = Entry(entity.Shape.Replace(".shp", ""), ".SHP");
                var shape = ShpFile.Parse(bytes, entity.Shape);
                Assert.IsTrue(shape.Ok, shape.Problem?.ToString());
                Assert.AreEqual(BitConverter.ToInt32(bytes, 0x1C), entity.CullRadius, entity.Shape + " radius");
                Assert.AreEqual(-shape.Value.WorldBounds[2], entity.Lift, entity.Shape + " lift");
            }

            // the rotations: the boats are yawed along the river (the third one's matrix is 6/16384 off the
            // axis, so it is 0.02 degrees shy of -90), the statue stands square to the axes
            Assert.That(Angle(TrackSceneryObjectBuilder.RotationOf(boats[0])), Is.EqualTo(90f).Within(0.01f));
            Assert.That(Angle(TrackSceneryObjectBuilder.RotationOf(boats[1])), Is.EqualTo(80f).Within(0.01f));
            Assert.That(Angle(TrackSceneryObjectBuilder.RotationOf(boats[2])), Is.EqualTo(-89.98f).Within(0.01f));
            Assert.AreEqual(Quaternion.identity, TrackSceneryObjectBuilder.RotationOf(liberty));
            foreach (var boat in boats)
            {
                // world +Y is the matrix's middle row: a yaw never tips the hull
                Assert.AreEqual(0, boat.Rotation[1]);
                Assert.AreEqual(0, boat.Rotation[3]);
                Assert.AreEqual(TrackSceneryObject.RotationOne, boat.Rotation[4]);
                Assert.AreEqual(0, boat.Rotation[5]);
                Assert.AreEqual(0, boat.Rotation[7]);
            }

            // the scale: the shape's own exponent, 2^3 for the boats and 2^2 for the statue
            Assert.AreEqual(8f / 1024f, TrackSceneryObjectBuilder.ScaleOf(3));
            Assert.AreEqual(4f / 1024f, TrackSceneryObjectBuilder.ScaleOf(2));
            var boatShape = ShpFile.Parse(Entry("NYBOAT1", ".SHP"), "nyboat1.shp").Value;
            Assert.AreEqual(3, boatShape.ScaleExponent);
            Assert.AreEqual(8f / 1024f, TrackSceneryObjectBuilder.ScaleOf(boatShape));
            Assert.AreEqual(2, ShpFile.Parse(Entry("LIBERTX", ".SHP"), "libertx.shp").Value.ScaleExponent);
        }

        /// <summary>The yaw about +Y of a rotation, in degrees.</summary>
        static float Angle(Quaternion rotation)
        {
            return Mathf.Atan2(2f * (rotation.x * rotation.z + rotation.y * rotation.w),
                               1f - 2f * (rotation.y * rotation.y + rotation.z * rotation.z)) * Mathf.Rad2Deg;
        }

        /// <summary>
        /// The objects of all ten tracks: LONDON's towers and dome, CHICAGO's bridge, HAWAII's ships and
        /// its eleven billboarded palms, EGYPT's sphinx - 76 in all, and every one of them a .SHP the
        /// archive holds whose own header agrees with the record.  NEWYORK names four, and the tracks
        /// with none (NORWAY, CAN, TOKYO, CAVE, AMAZON) stay empty.
        /// </summary>
        [Test]
        public void EveryTracksSceneryObjectsResolveToTheirShapes()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var counts = new Dictionary<string, int>();
            int total = 0;
            using (var archive = ResArchive.Open(Archive()).Value)
            {
                foreach (string track in ContentRequirements.TrackNames)
                {
                    var scenery = TrackScenery.Parse(Entry(track, ".TRD"), track + ".TRD");
                    Assert.IsTrue(scenery.Ok, track + ": " + scenery.Problem);
                    counts[track] = scenery.Value.Objects.Count;
                    total += scenery.Value.Objects.Count;

                    foreach (var entity in scenery.Value.Objects)
                    {
                        Assert.IsTrue(ContentId.TryParse(entity.Shape, out var id), track + ": " + entity.Shape);
                        var read = archive.Read(id);
                        Assert.IsTrue(read.Ok, track + ": " + entity.Shape + " is not in the archive");
                        var shape = ShpFile.Parse(read.Value, entity.Shape);
                        Assert.IsTrue(shape.Ok, track + ": " + shape.Problem);
                        Assert.AreEqual(BitConverter.ToInt32(read.Value, 0x1C), entity.CullRadius, entity.Shape);
                        Assert.AreEqual(-shape.Value.WorldBounds[2], entity.Lift, entity.Shape);
                    }
                }
            }

            Assert.AreEqual(4, counts["NEWYORK"]);
            Assert.AreEqual(13, counts["LONDON"]);
            Assert.AreEqual(46, counts["CHICAGO"]);
            Assert.AreEqual(11, counts["HAWAII"]);
            Assert.AreEqual(2, counts["EGYPT"]);
            foreach (string empty in new[] { "NORWAY", "CAN", "TOKYO", "CAVE", "AMAZON" })
                Assert.AreEqual(0, counts[empty], empty);
            Assert.AreEqual(76, total, "the ten tracks' scenery objects");
        }

        /// <summary>
        /// HAWAII's panel material words are keys into the .TRC name table, not .MAT indices
        /// (FUN_00038b31/FUN_00038b9f): box 0x32c6 panel 5's key 31 is HAWVOLCANO3B, which is .MAT
        /// record 30, while the thin top edge's key 32 is HAWVOLCANO3T, .MAT record 31.  Reading the
        /// word as a .MAT index swapped the rock wall and the tree-silhouette strip.
        /// </summary>
        [Test]
        public void HawaiisVolcanoPanelsTakeTheirMaterialsFromTheNameTable()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var graph = TrackSlotGraph.Parse(Entry("HAWAII", ".TRD"), "HAWAII.TRD").Value;
            var scenery = TrackScenery.Parse(Entry("HAWAII", ".TRD"), "HAWAII.TRD").Value;
            var materials = MaterialFile.Parse(Entry("HAWAII", ".MAT"), "HAWAII.MAT").Value;
            var geometry = TrackGeometry.Parse(Entry("HAWAII", ".TRC"),
                TrackMeshBuilder.BoxOffsets(graph, scenery), "HAWAII.TRC", materials).Value;

            var box = geometry.Boxes[0x32c6];
            var wall = box.Panels.First(p => p.Offset == 0x3497);
            Assert.AreEqual(30, wall.MaterialIndex);
            Assert.AreEqual("HawVolcano3B", materials.Materials[wall.MaterialIndex].Name);
            Assert.AreEqual("hawvl3b*.spr", materials.Materials[wall.MaterialIndex].TextureName);

            var edge = box.Panels.First(p => p.Offset == 0x33e3);
            Assert.AreEqual(31, edge.MaterialIndex);
            Assert.AreEqual("hawVolcano3T", materials.Materials[edge.MaterialIndex].Name);
            Assert.AreEqual("hawvl3T*.spr", materials.Materials[edge.MaterialIndex].TextureName);

            Assert.IsTrue(geometry.NameRecords.Any(r => r.Name == "HAWVOLCANO3B" && r.MaterialKey == 31));
            Assert.IsTrue(geometry.NameRecords.Any(r => r.Name == "HAWVOLCANO3T" && r.MaterialKey == 32));
        }

        /// <summary>
        /// The object hierarchy: one child per record, at the anchor (record position + lift), the
        /// record's rotation and 2^exponent scale, with a `TrackSceneryBillboard` only on the objects
        /// whose `+0x38` says so.  HAWAII is the track with billboards - its palms.  The shapes are
        /// supplied by the caller, as the hydrator supplies them.
        /// </summary>
        [Test]
        public void TheSceneryObjectHierarchyCarriesTheRecordsPlacement()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var scenery = TrackScenery.Parse(Entry("HAWAII", ".TRD"), "HAWAII.TRD").Value;
            var root = new GameObject("track");
            var mesh = new Mesh();
            try
            {
                var problems = new List<string>();
                int placed = TrackSceneryObjectBuilder.Fill(root.transform, scenery,
                    shape => new TrackSceneryShape(mesh, null, 3), problems);
                Assert.AreEqual(0, problems.Count);
                Assert.AreEqual(scenery.Objects.Count, placed);
                Assert.AreEqual(scenery.Objects.Count, root.transform.childCount);

                for (int i = 0; i < scenery.Objects.Count; i++)
                {
                    var entity = scenery.Objects[i];
                    var child = root.transform.GetChild(i);
                    Assert.AreEqual(TrackSceneryObjectBuilder.PositionOf(entity), child.localPosition, entity.Shape);
                    Assert.AreEqual(TrackSceneryObjectBuilder.RotationOf(entity), child.localRotation, entity.Shape);
                    Assert.AreEqual(Vector3.one * TrackSceneryObjectBuilder.ScaleOf(3), child.localScale, entity.Shape);
                    Assert.AreSame(mesh, child.GetComponent<MeshFilter>().sharedMesh);
                    Assert.AreEqual(entity.Billboard, child.GetComponent<TrackSceneryBillboard>() != null,
                                    entity.Shape + " billboard flag");
                }
                Assert.IsTrue(scenery.Objects.Any(o => o.Billboard), "HAWAII's palms turn to the eye");
                Assert.IsTrue(scenery.Objects.Any(o => !o.Billboard), "and its ships do not");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(mesh);
            }
        }

        /// <summary>
        /// The two NEWYORK shapes through the track's own .MAT (docs/formats/track.md, "the scenery a
        /// group draws"): the boats' `LIBERTY`, `CROWD` and `TOP`, the statue's `LIBERTY`, `LAND`,
        /// `LAND2`, `LAND3`, `SDWHITELIGHT` and `DUMMY` - the names the .SHP carries resolve to NEWYORK's
        /// records by name (FUN_00026167), which is what ShpMeshBuilder does.
        /// </summary>
        [Test]
        public void TheNewYorkSceneryShapesResolveThroughTheTracksMaterials()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var materials = MaterialFile.Parse(Entry("NEWYORK", ".MAT"), "NEWYORK.MAT").Value;
            var boat = ShpMeshBuilder.Build(ShpFile.Parse(Entry("NYBOAT1", ".SHP"), "nyboat1.shp").Value,
                                            materials, "nyboat1.shp");
            var names = boat.Groups.Select(g => g.Name).ToList();
            CollectionAssert.Contains(names, "LIBERTY");
            CollectionAssert.Contains(names, "CROWD");
            CollectionAssert.Contains(names, "TOP");
            var crowd = boat.Groups.First(g => g.Name == "CROWD");
            Assert.AreEqual(67, crowd.PaletteIndex, "NEWYORK.MAT's Crowd record: ramp 67..87");
            Assert.AreEqual(87, crowd.PaletteTop);
            Assert.AreEqual("gscrowd.spr", materials.Find("CROWD")?.TextureName);
            Assert.AreEqual("cantop.spr", materials.Find("TOP")?.TextureName);
            Assert.AreEqual(171, boat.Groups.First(g => g.Name == "LIBERTY").PaletteIndex);
            Assert.Greater(boat.Mesh.vertexCount, 40);
            UnityEngine.Object.DestroyImmediate(boat.Mesh);

            var statue = ShpMeshBuilder.Build(ShpFile.Parse(Entry("LIBERTX", ".SHP"), "libertx.shp").Value,
                                              materials, "libertx.shp");
            var statueNames = statue.Groups.Select(g => g.Name).ToList();
            foreach (string name in new[] { "LIBERTY", "LAND", "LAND2", "LAND3", "SDWHITELIGHT", "DUMMY" })
                CollectionAssert.Contains(statueNames, name);
            Assert.AreEqual(0, statue.CoincidentFaces, "two-sided pairs carry the same corners but oppose their normals");
            Assert.AreEqual(251, statue.Groups.Sum(g => g.FaceCount),
                            "263 faces less the 12 hidden by attribute bit 2 (FUN_000260FC); the seven "
                            + "two-sided pairs stay, the cull picks their side");
            UnityEngine.Object.DestroyImmediate(statue.Mesh);
        }

        /// <summary>
        /// CHICAGO's 46 skyscraper objects draw their track pictures.  Every tower material record names a
        /// family (`chctwhl*.spr`), and the archive holds its one member (`CHCTWHL3.SPR`); the runtime
        /// path resolves that family through the registry and gives the face's group a
        /// `Slipstream/PaletteTexturedLit` material with the picture (the bridge's `chicbri*.spr` is
        /// `CHICBRI3.SPR`).  Before the fix `ContentId.TryParse` accepted the wildcard string as a
        /// complete id, so the lookup failed and every tower drew with the flat ramp.
        /// </summary>
        [Test]
        public void ChicagosSkyscrapersCarryTheirTrackTextures()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            if (!OpenStore()) Assert.Ignore("no content source (res/game or the settings asset)");

            var host = new GameObject("chicago scenery probe");
            host.SetActive(false);
            try
            {
                var hydrator = host.AddComponent<TrackMeshHydrator>();
                hydrator.ForceRuntimePath = true;
                hydrator.Configure("chicago.trd", "chicago.mat", "chicago.pal");
                hydrator.LoadContentAsync().GetAwaiter().GetResult();
                Assert.IsNotNull(hydrator.BuiltMesh, "the runtime path built no track: " + hydrator.LastProblem);

                var container = host.transform.Find(TrackSceneryObjectBuilder.ContainerName);
                Assert.IsNotNull(container, "CHICAGO built no scenery objects");
                Assert.AreEqual(46, container.childCount, "the 46 .SHP objects the .TRD's groups name");

                Material Of(Transform child, string group)
                {
                    foreach (var material in child.GetComponent<MeshRenderer>().sharedMaterials)
                        if (material != null && material.name == child.name.Split(' ')[0].ToUpperInvariant() + " " + group)
                            return material;
                    return null;
                }

                int texturedChildren = 0;
                for (int i = 0; i < container.childCount; i++)
                {
                    var child = container.GetChild(i);
                    bool any = false;
                    foreach (var material in child.GetComponent<MeshRenderer>().sharedMaterials)
                        if (material != null && material.shader.name == "Slipstream/PaletteTexturedLit") any = true;
                    if (any) texturedChildren++;
                }
                Assert.AreEqual(46, texturedChildren, "every CHICAGO object carries a textured group");

                // CHITWA: TOWERH_L -> chctwhl*.spr = CHCTWHL3.SPR (86x188), TOWERH_D -> CHCTWHD3 (86x188)
                Transform tower = null;
                for (int i = 0; i < container.childCount; i++)
                    if (container.GetChild(i).name.StartsWith("chitwa.shp", StringComparison.OrdinalIgnoreCase))
                        tower = container.GetChild(i);
                Assert.IsNotNull(tower, "no CHITWA object");
                var side = Of(tower, "TOWERH_L");
                Assert.IsNotNull(side, "TOWERH_L material");
                Assert.AreEqual("Slipstream/PaletteTexturedLit", side.shader.name);
                var picture = side.GetTexture("_MainTex");
                Assert.IsNotNull(picture, "TOWERH_L has no picture");
                Assert.AreEqual(86, picture.width);
                Assert.AreEqual(188, picture.height);
                var dark = Of(tower, "TOWERH_D");
                Assert.IsNotNull(dark);
                Assert.AreEqual("Slipstream/PaletteTexturedLit", dark.shader.name);
                Assert.IsNotNull(dark.GetTexture("_MainTex"));

                // the mesh's UVs were projected through the picture's size (0..1, never past the last texel)
                float maxU = 0f, maxV = 0f;
                foreach (var uv in tower.GetComponent<MeshFilter>().sharedMesh.uv)
                {
                    Assert.That(uv.x, Is.InRange(0f, 1f));
                    Assert.That(uv.y, Is.InRange(0f, 1f));
                    maxU = Mathf.Max(maxU, uv.x);
                    maxV = Mathf.Max(maxV, uv.y);
                }
                Assert.Greater(maxU, 0f);
                Assert.Greater(maxV, 0f);

                // CHIBRA: NTBRIDGE -> chicbri*.spr = CHICBRI3.SPR (552x58); GREYSTONE stays a flat ramp
                Transform bridge = null;
                for (int i = 0; i < container.childCount; i++)
                    if (container.GetChild(i).name.StartsWith("chibra.shp", StringComparison.OrdinalIgnoreCase))
                        bridge = container.GetChild(i);
                Assert.IsNotNull(bridge, "no CHIBRA object");
                var deck = Of(bridge, "NTBRIDGE");
                Assert.IsNotNull(deck);
                Assert.AreEqual("Slipstream/PaletteTexturedLit", deck.shader.name);
                Assert.AreEqual(552, deck.GetTexture("_MainTex").width);
                Assert.AreEqual(58, deck.GetTexture("_MainTex").height);
                var stone = Of(bridge, "GREYSTONE");
                Assert.IsNotNull(stone);
                Assert.AreEqual("Slipstream/PaletteLit", stone.shader.name);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        /// <summary>
        /// NEWYORK's city is the second panel list: the boxes' `+0x06` lists hold the 33 tower panels
        /// (materials 11..37), the 33 skyline panels (38..42), the 34 river panels (45 `nyriv*.spr`), the
        /// two bridge decks (8, 9) and the six spectator stands (`Cage Inside`/`Cage Outside`, 43/44), and
        /// each material's family is a *single* archive entry on this track - `nyriv3.spr`, `nysla2.spr`,
        /// `nytw5b2.spr` - so the family name resolves to the picture the original blits.
        /// </summary>
        [Test]
        public void TheSceneryPanelsOfNewYorkAreTheTowersSkylineAndRiver()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var built = BuildTrack("NEWYORK", true);
            try
            {
                var names = new List<string>();
                foreach (var group in built.Groups) names.Add(group.MaterialName);
                Assert.Contains("Tower 5B", names);
                Assert.Contains("SkyLine 1", names);
                Assert.Contains("Water", names);
                Assert.Contains("Bridge1", names);
                Assert.Contains("Cage Outside", names);

                var water = built.Groups.First(g => g.MaterialName == "Water");
                var skyline = built.Groups.First(g => g.MaterialName == "SkyLine 1");
                var tower = built.Groups.First(g => g.MaterialName == "Tower 5B");
                var bridge = built.Groups.First(g => g.MaterialName == "Bridge1");
                Assert.AreEqual("nyriv*.spr", water.TextureId);
                Assert.AreEqual("nysla*.spr", skyline.TextureId);
                Assert.AreEqual("nytw5b*.spr", tower.TextureId);
                Assert.AreEqual("nybra*.spr", bridge.TextureId);
                foreach (var group in new[] { water, skyline, tower, bridge })
                    Assert.Greater(group.TriangleCount, 0, group.MaterialName);

                // every slot the scenery names is placed, not only the route's 49
                Assert.AreEqual(205, built.Slots);

                // the skyline stands far outside the road: the route's own boxes reach about 200 units, the
                // scenery reaches the edge of the city
                int keptPanels, keptCorners, totalPanels;
                CountPanels("NEWYORK", out keptPanels, out keptCorners, out totalPanels);
                Assert.AreEqual(keptPanels, built.Panels);
                Assert.AreEqual(keptCorners, built.Corners);
                Assert.Greater(keptPanels, 700, "the road plus the city's scenery");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>
        /// The five low-mode patterns `+0x09` 0x02..0x06 (docs/formats/trc-geometry.md): the blocks and span
        /// records transcribed from `FUN_0003FD2C`, `FUN_0003FEA6`, `FUN_0003FF2C`, `FUN_0003FFF0` and
        /// `FUN_00040074`; every slot's weights sum to 1, and CHICAGO's wall panels really carry span
        /// geometry of the panel material (its `Light Wall A` panels are mode 0x02, 171 panels).
        /// </summary>
        [Test]
        public void TheLowModePatternsAreTheModesTwoToSix()
        {
            var two = TrackPatternTable.For(0x02);
            var three = TrackPatternTable.For(0x03);
            var four = TrackPatternTable.For(0x04);
            var five = TrackPatternTable.For(0x05);
            var six = TrackPatternTable.For(0x06);
            Assert.IsNotNull(two); Assert.IsNotNull(three); Assert.IsNotNull(four);
            Assert.IsNotNull(five); Assert.IsNotNull(six);
            Assert.AreSame(three, four, "0x04's tables are 0x03's word for word");
            Assert.AreEqual(4, two.CornerCount);
            Assert.AreEqual(44, two.BlockSize);
            Assert.AreEqual(16, two.Spans.Count);
            Assert.AreEqual(0, two.Passes.Count);
            Assert.AreEqual(3, three.CornerCount);
            Assert.AreEqual(15, three.BlockSize);
            Assert.AreEqual(5, three.Spans.Count);
            Assert.AreEqual(15, five.BlockSize);
            Assert.AreEqual(5, five.Spans.Count);
            Assert.AreEqual(5, six.Spans.Count);

            // the two 15-slot blocks resolve every slot (including their forward references) to weights
            // over the three corners, and the slot tables differ where the data differs
            foreach (var table in new[] { two, three, five, six })
                for (int slot = 0; slot < table.BlockSize; slot++)
                {
                    var lambda = table.Lambda(slot);
                    float sum = 0f;
                    foreach (float weight in lambda)
                    {
                        Assert.That(weight, Is.InRange(-0.001f, 1.001f), table.Mode + " slot " + slot);
                        sum += weight;
                    }
                    Assert.AreEqual(1f, sum, 1e-4f, table.Mode + " slot " + slot);
                }
            Assert.AreEqual(0.5f, two.Lambda(4)[0], 1e-5f, "mode 0x02 slot 4 = mid(0,3)");
            Assert.AreEqual(0.5f, two.Lambda(4)[3], 1e-5f);
            Assert.AreEqual(0.5f, three.Lambda(3)[0], 1e-5f, "mode 0x03 slot 3 = mid(0,2)");
            Assert.AreEqual(0.5f, three.Lambda(3)[2], 1e-5f);
            Assert.AreEqual(0.5f, five.Lambda(3)[0], 1e-5f, "mode 0x05 slot 3 = mid(0,1)");
            Assert.AreEqual(0.5f, five.Lambda(3)[1], 1e-5f);

            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var built = BuildTrack("CHICAGO", true);
            try
            {
                // A wide panel whose record names a picture takes the texture path of FUN_0003948c
                // (FUN_00019e0d) and never reaches the mode dispatch FUN_0003f2c8: its +0x09 value is
                // ignored.  CHICAGO's Light Wall A (0x6526 panel 2, +0x09 0x02) and redarrows_d
                // (0x428e panel 3, +0x09 0x02) are the walls that exposed the old spans-over-flat-colour
                // rendering; their groups carry the picture and have no +-1 span groups, and the wide
                // panel's corners carry its own texture coordinates.
                var wall = built.Groups.FirstOrDefault(g => g.MaterialName == "Light Wall A" && g.TextureId != null);
                Assert.IsNotNull(wall, "CHICAGO's Light Wall A body is textured");
                Assert.IsFalse(built.Groups.Any(g => g.MaterialName == "Light Wall A" && g.IsSpan),
                               "the textured wall does not draw the mode-0x02 span pattern");
                var arrows = built.Groups.FirstOrDefault(g =>
                    string.Equals(g.MaterialName, "redarrows_d", StringComparison.OrdinalIgnoreCase) &&
                    g.TextureId != null);
                Assert.IsNotNull(arrows, "CHICAGO's redarrows_d body is textured");
                Assert.IsFalse(built.Groups.Any(g =>
                    string.Equals(g.MaterialName, "redarrows_d", StringComparison.OrdinalIgnoreCase) && g.IsSpan),
                    "redarrows_d does not draw the mode-0x02 span pattern");
                Assert.IsTrue(built.Groups.Any(g => g.IsSpan),
                              "flat mode-0x02 panels keep their spans");

                int wallCorners = 0;
                var uvsSeen = new List<Vector2>();
                for (int corner = 0; corner < built.CornerSources.Count; corner++)
                {
                    if (built.CornerSources[corner].PanelOffset != 0x65C4) continue;
                    wallCorners++;
                    var uv = built.Mesh.uv[corner];
                    if (!uvsSeen.Contains(uv)) uvsSeen.Add(uv);
                }
                Assert.AreEqual(4, wallCorners, "the 0x65c4 Light Wall A panel is in the mesh");
                Assert.AreEqual(4, uvsSeen.Count,
                                "the wide wall's corners carry its panel's four texture coordinates, not zero");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>
        /// Mode 0x1E (`FUN_00040865`, `TrackLightTable.For(0x1E)`): the eight quads over the panel body,
        /// pulsing through "SDBlueLight"'s ramp with the triangle-wave value of `FUN_0003F26E`.  CHICAGO's
        /// 12 Refuel panels carry it; the built mesh has a light group in SDBLUELIGHT (ramp 64..79) with
        /// 12 x 8 quads = 192 triangles, and its material turns the pulse on and the blink off.
        /// </summary>
        [Test]
        public void TheRefuelQuadsAreModeOneE()
        {
            var refuel = TrackLightTable.For(0x1E);
            Assert.IsNotNull(refuel);
            Assert.AreEqual(0x1E, refuel.Mode);
            Assert.AreEqual("SDBlueLight", refuel.MaterialName);
            Assert.IsTrue(refuel.Pulse, "the refuel quads pulse instead of blinking");
            Assert.IsFalse(refuel.ShadedBody);
            Assert.AreEqual(4, refuel.CornerCount);
            Assert.AreEqual(78, refuel.BlockSize);
            Assert.AreEqual(8, refuel.Quads.Count);
            for (int slot = 0; slot < refuel.BlockSize; slot++)
            {
                float sum = 0f;
                foreach (float weight in refuel.Lambda(slot)) sum += weight;
                Assert.AreEqual(1f, sum, 1e-4f, "slot " + slot);
            }

            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var built = BuildTrack("CHICAGO");
            try
            {
                var pulse = built.Groups.FirstOrDefault(g =>
                    string.Equals(g.MaterialName, "SDBlueLight", StringComparison.OrdinalIgnoreCase));
                Assert.IsNotNull(pulse, "CHICAGO's refuel quads");
                Assert.IsTrue(pulse.IsCeilingLight);
                Assert.IsTrue(pulse.IsLightPulse);
                Assert.AreEqual(64, pulse.PaletteIndex, "CHICAGO.MAT's SDBLUELIGHT base");
                Assert.AreEqual(79, pulse.PaletteTop, "its runtime top");
                Assert.AreEqual(12 * 8 * 2, pulse.TriangleCount, "12 Refuel panels, 8 quads each");

                var palette = PaletteFile.ParseTrackPalette(Entry("CHICAGO", ".PAL"), "CHICAGO.PAL").Value;
                var materials = TrackMaterialBuilder.Build(new[] { pulse }, palette, "CHICAGO", null);
                Assert.AreEqual(1f, materials[0].GetFloat("_UseLightPulse"));
                Assert.AreEqual(0f, materials[0].GetFloat("_UseLightBlink"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>
        /// The atmosphere's per-panel channel: every corner carries a placed panel id (TEXCOORD2.x on the
        /// mesh and <see cref="TrackCornerSource.PanelId"/>), one panel instance per drawn panel, and
        /// HAWAII's panels carry the box visibility words the mask gates (0x10 / 0x1010 underwater boxes
        /// among the surface 0x1 ones).
        /// </summary>
        [Test]
        public void EveryCornerCarriesItsPlacedPanelAndTheBoxVisibilityWord()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var built = BuildTrack("HAWAII");
            try
            {
                Assert.AreEqual(built.Panels, built.PanelInstances.Count);
                Assert.AreEqual(built.Corners, built.CornerSources.Count);
                Assert.AreEqual(built.Corners, built.Mesh.uv3.Length);
                for (int corner = 0; corner < built.Corners; corner++)
                {
                    var source = built.CornerSources[corner];
                    Assert.That(source.PanelId, Is.InRange(0, built.PanelInstances.Count - 1));
                    Assert.AreEqual(source.PanelId, Mathf.RoundToInt(built.Mesh.uv3[corner].x));
                    var panel = built.PanelInstances[source.PanelId];
                    Assert.AreEqual(source.BoxOffset, panel.BoxOffset);
                    Assert.AreEqual(source.PanelOffset, panel.PanelOffset);
                    Assert.GreaterOrEqual(panel.Corners.Count, 3);
                    Assert.AreEqual(panel, built.PanelInstances[panel.Id]);
                }

                Assert.IsTrue(built.PanelInstances.Any(p => (p.BoxVisibility & 0x10) != 0),
                              "HAWAII has underwater-layer panels");
                Assert.IsTrue(built.PanelInstances.Any(p => TrackVisibility.IsVisible(p.BoxVisibility, 0x10)));
                Assert.IsTrue(built.PanelInstances.Any(p => TrackVisibility.IsVisible(p.BoxVisibility, 0x01)));
                Assert.IsFalse(built.PanelInstances.Any(p => TrackVisibility.IsVisible(p.BoxVisibility, 0x10) &&
                                                             (p.BoxVisibility & 0x01) != 0),
                               "a surface box is not drawn from the underwater layer");

                var undersea = MaterialFile.Parse(Entry("HAWAII", ".MAT"), "HAWAII.MAT").Value.Find("UnderSea");
                Assert.IsTrue(undersea.HasValue, "HAWAII.MAT names the underwater background material");
                Assert.AreEqual(164, undersea.Value.ShadeBase);
                var palette = PaletteFile.ParseTrackPalette(Entry("HAWAII", ".PAL"), "HAWAII.PAL").Value;
                Assert.IsTrue(palette.TryComponent(164, out byte r, out byte g, out byte b));
                Assert.AreEqual(1, r);
                Assert.AreEqual(16, g);
                Assert.AreEqual(28, b);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        [Test]
        public void EveryTrackBuildsAClosedMesh()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            int slots = 0, panels = 0, corners = 0, keptPanels = 0, keptCorners = 0;
            foreach (string track in ContentRequirements.TrackNames)
            {
                var built = BuildTrack(track);
                try
                {
                    Assert.Greater(built.Mesh.vertexCount, 400, track);
                    Assert.Greater(built.Mesh.subMeshCount, 4, track);
                    Assert.GreaterOrEqual(built.Groups.Count, built.Mesh.subMeshCount, track);
                    var bounds = built.Mesh.bounds;
                    Assert.IsTrue(float.IsFinite(bounds.center.x) && float.IsFinite(bounds.size.z), track);
                    Assert.That(bounds.size.magnitude, Is.InRange(1f, 20000f), track);
                    slots += built.Slots;
                    panels += built.Panels;
                    corners += built.Corners;

                    int kept, cornersOfKept, total;
                    CountPanels(track, out kept, out cornersOfKept, out total);
                    keptPanels += kept;
                    keptCorners += cornersOfKept;
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(built.Mesh);
                }
            }

            // the host suite proves the same numbers from the files alone: the slots the scenery groups name
            // (the driving graph's are a subset of them on every track - 814 of these, the 392 the route
            // alone reaches), 205 of NEWYORK's 1206 in all
            Assert.AreEqual(1206, slots);

            // every panel the rule keeps is in the mesh, and nothing else is
            Assert.AreEqual(keptPanels, panels);
            Assert.AreEqual(keptCorners, corners);
        }

        /// <summary>
        /// Two slots of one scenery group can place the same polygon: LONDON's box 0xc panel 0 (slot
        /// 0x50c2, wide -> `lonbank*.spr`) and box 0x8865 panel 0 (slot 0x5216, flat -> the RightBank
        /// shade ramp plus mode 0x07 spans) are the same wall with the same normal.  The original has no
        /// depth buffer and paints whichever the group's tree walk reaches last; from the front side of
        /// the wall (`FUN_000193ff` returns "front", `JNC` at 0x273e7) the walk takes child B, then the
        /// node's value, then child A (`0x27427`), which draws 0x5216 first and 0x50c2 last.  The port
        /// gives the earlier duplicate `DuplicatePanelRecess` so the later panel wins the depth test
        /// instead of the two fighting.
        /// </summary>
        [Test]
        public void ACoincidentPanelFromAnEarlierSlotStepsBackBehindTheLaterOne()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var trd = Entry("LONDON", ".TRD");
            var scenery = TrackScenery.Parse(trd, "LONDON.TRD");
            Assert.IsTrue(scenery.Ok, scenery.Problem?.ToString());
            Assert.AreEqual(scenery.Value.SlotGroup[0x50c2], scenery.Value.SlotGroup[0x5216],
                            "both wall slots are drawn by the same scenery group");
            Assert.Less(scenery.Value.SlotDrawRank[0x5216], scenery.Value.SlotDrawRank[0x50c2],
                        "the front-side tree walk draws the flat bank wall before the wide river-tile wall");

            var built = BuildTrack("LONDON", true);
            try
            {
                var later = built.PanelInstances.First(p => p.SlotOffset == 0x50c2 && p.PanelIndex == 0);
                var earlier = built.PanelInstances.First(p => p.SlotOffset == 0x5216 && p.PanelIndex == 0);
                Assert.IsTrue(later.IsTextured, "the wide wall shows RightBank's picture");
                Assert.IsFalse(earlier.IsTextured, "the flat wall is the RightBank shade ramp with its mode 0x07 spans");

                var uv3 = built.Mesh.uv3;
                for (int corner = 0; corner < built.CornerSources.Count; corner++)
                {
                    int id = built.CornerSources[corner].PanelId;
                    if (id == earlier.Id)
                        Assert.AreEqual(TrackMeshBuilder.DuplicatePanelRecess, uv3[corner].y, 1e-5f,
                                        "the earlier slot's wall (and its spans) step back behind the later one");
                    else if (id == later.Id)
                        Assert.AreEqual(0f, uv3[corner].y, 1e-5f, "the later slot's wall stays at its own depth");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        [Test]
        public void TheCanRiverIsAFlatMirrorPlaneAt16()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var built = BuildTrack("CAN", true);
            try
            {
                var materials = MaterialFile.Parse(Entry("CAN", ".MAT"), "CAN.MAT");
                Assert.IsTrue(materials.Ok, materials.Problem?.ToString());
                Assert.IsTrue(WaterReflection.TryFindWaterPlane(built, materials.Value, out float planeY),
                              "CAN's river panels give a mirror plane");
                Assert.AreEqual(16f, planeY, 0.01f, "the river surface is y = 16");
                Assert.IsTrue(WaterReflection.IsWaterMaterial("WaterTRRF"));
                Assert.IsTrue(WaterReflection.IsWaterMaterial("WaterDTRRF"));
                Assert.IsTrue(WaterReflection.IsEnabledTrack("can.trd"));
                Assert.IsTrue(WaterReflection.IsEnabledTrack("amazon.trd"));
                Assert.IsTrue(WaterReflection.IsEnabledTrack("london.trd"));
                Assert.IsTrue(WaterReflection.IsEnabledTrack("norway.trd"));
                Assert.IsTrue(WaterReflection.IsEnabledTrack("hawaii.trd"));
                Assert.IsFalse(WaterReflection.IsEnabledTrack("tokyo.trd"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        [Test]
        public void TheOtherFlatRiverTracksFindTheirMirrorPlanes()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            string[] tracks = { "AMAZON", "LONDON", "NORWAY", "HAWAII" };
            float[] planes = { 0f, 23.71f, 0f, 18.102f };
            for (int i = 0; i < tracks.Length; i++)
            {
                var built = BuildTrack(tracks[i], true);
                try
                {
                    var materials = MaterialFile.Parse(Entry(tracks[i], ".MAT"), tracks[i] + ".MAT");
                    Assert.IsTrue(materials.Ok, materials.Problem?.ToString());
                    Assert.IsTrue(WaterReflection.TryFindWaterPlane(built, materials.Value, out float planeY),
                                  tracks[i] + " has a horizontal water plane");
                    Assert.AreEqual(planes[i], planeY, 0.05f, tracks[i] + " water plane");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(built.Mesh);
                }
            }
        }

        [Test]
        public void TheEnabledTracksWaterMaterialsGetTheReflectionBranch()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var palette = PaletteFile.ParseTrackPalette(Entry("CAN", ".PAL"), "CAN.PAL");
            Assert.IsTrue(palette.Ok, palette.Problem?.ToString());
            var water = new TrackMeshGroup(30, "WaterTRRF", 166, "canwat3.spr");
            var road = new TrackMeshGroup(3, "TrackFloor1", 4, "canfl12.spr");
            byte[] Read(string id)
            {
                ContentId parsed;
                return ContentId.TryParse(id, out parsed) ? Entry(parsed.Name, parsed.Extension) : null;
            }

            foreach (string track in new[] { "CAN.TRD", "AMAZON.TRD", "LONDON.TRD", "NORWAY.TRD", "HAWAII.TRD" })
            {
                var built = TrackMaterialBuilder.Build(new[] { water, road }, palette.Value, track, Read);
                try
                {
                    Assert.AreEqual(1f, built[0].GetFloat("_WaterReflection"), track + " water reflects");
                    Assert.AreEqual(0f, built[1].GetFloat("_WaterReflection"), track + " road does not");
                }
                finally
                {
                    foreach (var material in built) UnityEngine.Object.DestroyImmediate(material);
                }
            }

            var other = TrackMaterialBuilder.Build(new[] { water }, palette.Value, "CAVE.TRD", Read);
            try
            {
                Assert.AreEqual(0f, other[0].GetFloat("_WaterReflection"), "tracks without a flat river stay plain");
            }
            finally
            {
                foreach (var material in other) UnityEngine.Object.DestroyImmediate(material);
            }
        }
    }
}
