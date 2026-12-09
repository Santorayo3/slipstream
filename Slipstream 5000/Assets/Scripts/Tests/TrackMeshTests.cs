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

        static TrackMeshResult BuildTrack(string name, bool withTextures = false)
        {
            var graph = TrackSlotGraph.Parse(Entry(name, ".TRD"), name + ".TRD");
            Assert.IsTrue(graph.Ok, graph.Problem?.ToString());
            var offsets = new List<int>();
            foreach (var slot in graph.Value.Slots)
                if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
            var geometry = TrackGeometry.Parse(Entry(name, ".TRC"), offsets, name + ".TRC");
            Assert.IsTrue(geometry.Ok, geometry.Problem?.ToString());
            var materials = MaterialFile.Parse(Entry(name, ".MAT"), name + ".MAT");
            Assert.IsTrue(materials.Ok, materials.Problem?.ToString());
            var palette = PaletteFile.ParseTrackPalette(Entry(name, ".PAL"), name + ".PAL");
            Assert.IsTrue(palette.Ok, palette.Problem?.ToString());

            // with a resolver the groups carry their texture id, which is what the hydration and the bake do;
            // the two variants of a family resolve to *different* pictures, as the real one does
            Func<string, bool, string> resolve = withTextures
                ? (family, covered) => family + (covered ? "#cut-out" : "")
                : (Func<string, bool, string>)null;
            return TrackMeshBuilder.Build(graph.Value, geometry.Value, materials.Value, palette.Value, name, resolve);
        }

        /// <summary>
        /// The panels the mesh should carry, counted from the files with the builder's own rule
        /// (<see cref="TrackMeshBuilder.IsDrawn"/>): the `Dummy` shells and the untextured cell lids are
        /// left out, everything else is drawn.  Returns the panel count and the corners, and the total the
        /// files hold, so a test can tell "the rule removed these" from "the builder lost some".
        /// </summary>
        static void CountPanels(string name, out int keptPanels, out int keptCorners, out int totalPanels)
        {
            var graph = TrackSlotGraph.Parse(Entry(name, ".TRD"), name + ".TRD");
            Assert.IsTrue(graph.Ok, graph.Problem?.ToString());
            var offsets = new List<int>();
            foreach (var slot in graph.Value.Slots)
                if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
            var geometry = TrackGeometry.Parse(Entry(name, ".TRC"), offsets, name + ".TRC");
            Assert.IsTrue(geometry.Ok, geometry.Problem?.ToString());
            var materials = MaterialFile.Parse(Entry(name, ".MAT"), name + ".MAT");
            Assert.IsTrue(materials.Ok, materials.Problem?.ToString());

            keptPanels = 0;
            keptCorners = 0;
            totalPanels = 0;
            foreach (var box in geometry.Value.Boxes.Values)
            {
                foreach (var panel in box.Panels)
                {
                    totalPanels++;
                    if (panel.Indices.Count < 3 || !TrackMeshBuilder.IsDrawn(panel, materials.Value)) continue;
                    keptPanels++;
                    keptCorners += panel.Indices.Count;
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
                        if (cross.sqrMagnitude < 1e-8f) { degenerate++; continue; }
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
        public void TheCoveredFloorDrawsTheCutOutMemberOfItsFamily()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // CAN's tunnel floor family `canfl1*` holds two members that differ in exactly one thing: the
            // separated picture `canfl12` has the blue water band opaque and `canfl13` has that band
            // transparent.  The panels the river covers must draw the cut-out member, or the opaque band
            // paints over the river; the bare floor keeps the ordinary one.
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
                Func<string, bool, string> resolve = (family, preferTransparent) =>
                {
                    var resolved = TextureFamily.Resolve(registry, family, preferTransparent ? cutOut : null);
                    return resolved.HasValue ? resolved.Value.Value : null;
                };

                var graph = TrackSlotGraph.Parse(Entry("CAN", ".TRD"), "CAN.TRD");
                var offsets = new List<int>();
                foreach (var slot in graph.Value.Slots)
                    if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
                var geometry = TrackGeometry.Parse(Entry("CAN", ".TRC"), offsets, "CAN.TRC");
                var materials = MaterialFile.Parse(Entry("CAN", ".MAT"), "CAN.MAT");
                var palette = PaletteFile.ParseTrackPalette(Entry("CAN", ".PAL"), "CAN.PAL");

                var built = TrackMeshBuilder.Build(graph.Value, geometry.Value, materials.Value, palette.Value,
                                                   "CAN", resolve);
                try
                {
                    var floor = built.Groups.Where(g => g.MaterialName.StartsWith("TRNCFloor")).ToList();
                    var covered = floor.Where(g => g.IsCovered).ToList();
                    var bare = floor.Where(g => !g.IsCovered).ToList();
                    Assert.Greater(covered.Count, 0, "the river covers part of the floor");
                    Assert.Greater(bare.Count, 0, "part of the floor is in the open");

                    ContentId id;
                    foreach (var group in covered)
                    {
                        Assert.IsTrue(ContentId.TryParse(group.TextureId, out id), group.TextureId);
                        Assert.IsTrue(cutOut(id), group.TextureId + " is the cut-out member");
                    }
                    foreach (var group in bare)
                    {
                        Assert.IsTrue(ContentId.TryParse(group.TextureId, out id), group.TextureId);
                        Assert.IsFalse(cutOut(id), group.TextureId + " keeps its opaque picture");
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(built.Mesh);
                }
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

                // the floor in the open keeps the plain material: it is not cut out for anything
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
        public void TheOverlayLayersAreLiftedOffTheSurfacesTheyCover()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // The original has no depth buffer: it paints the later record over the earlier one.  CAN's river
            // and the bank that carries its sand fringe are *coincident* (both at y = 16.000), so the mesh
            // separates them by a real step per overlay rank - otherwise the river always wins the depth test
            // and the bank is never seen.
            var built = BuildTrack("CAN", true);
            try
            {
                int water = -1, bank = -1;
                for (int g = 0; g < built.Groups.Count; g++)
                {
                    var group = built.Groups[g];
                    if (!group.IsDecal) continue;
                    if (group.MaterialName.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0 && water < 0)
                        water = g;
                    if (group.MaterialName.StartsWith("TRNCBank")) bank = g;
                }
                Assert.GreaterOrEqual(water, 0, "the river is an overlay");
                Assert.GreaterOrEqual(bank, 0, "the bank is an overlay");
                Assert.Less(built.Groups[water].OverlayOrder, built.Groups[bank].OverlayOrder, "the bank is the later layer");

                var vertices = built.Mesh.vertices;
                float waterLift = MinHeight(built.Mesh, vertices, water) - 16f;
                float bankLift = MinHeight(built.Mesh, vertices, bank) - 16f;
                Assert.AreEqual(TrackMeshBuilder.OverlayStep * built.Groups[water].OverlayOrder, waterLift, 0.001f);
                Assert.AreEqual(TrackMeshBuilder.OverlayStep * built.Groups[bank].OverlayOrder, bankLift, 0.001f);
                Assert.Greater(bankLift, waterLift, "the later layer sits above the earlier one");
                Assert.Less(bankLift, 1f, "the lift is a separation, not scenery");

                // and it must stay an exception: the track's ordinary surfaces are not moved
                Assert.Less(built.Groups.Count(g => g.IsDecal), built.Groups.Count / 3);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>The lowest vertex of one submesh: the overlay layers all start from the floor's 16.0.</summary>
        static float MinHeight(Mesh mesh, Vector3[] vertices, int submesh)
        {
            float lowest = 1e9f;
            foreach (int index in mesh.GetIndices(submesh)) lowest = Math.Min(lowest, vertices[index].y);
            return lowest;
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

            // the host suite proves the same numbers from the files alone
            Assert.AreEqual(814, slots);

            // every panel the rule keeps is in the mesh, and nothing else is
            Assert.AreEqual(keptPanels, panels);
            Assert.AreEqual(keptCorners, corners);
        }
    }
}
