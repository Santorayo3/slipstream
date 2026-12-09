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
        public void TheFlatSurfaceTakesItsColourFromTheRecordsShadeRamp()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // A .MAT record's three bytes are not a colour: +0x10 is the ramp's base and +0x11 its top, and
            // `FUN_0001a290` paints a flat panel with an index between them:
            //   0x1a313  EAX = mat[+0x14] - mat[+0x10]   ; the two ends of the ramp
            //   0x1a319  MUL BP                          ; BP = ambient + diffuse * dot(normal, light)
            //   0x1a31c  SHRD AX,DX,0xe                  ; >> 14 (truncating)
            //   0x1a321  ADD EAX,mat[+0x10]
            // The track's light is a constant of the mode: 0x595dd calls FUN_00034caa with direction
            // (0, 0xC000, 0) - straight up - ambient 0x4000 and diffuse 0x1000, which FUN_0001958f
            // normalises to 0x3333/0x0CCC.
            Assert.AreEqual(0x3333 + 0x0CCC, 0x3FFF, "the two halves of the light term sum to just under 1");

            var materials = MaterialFile.Parse(Entry("CAN", ".MAT"), "CAN.MAT");
            Assert.IsTrue(materials.Ok);
            var floor = materials.Value.Materials[17];
            Assert.AreEqual("TrackFloor1", floor.Name);
            Assert.AreEqual(4, floor.ShadeBase, "TrackFloor1's ramp starts at palette 4");
            Assert.AreEqual(18, floor.ShadeTop, "and ends at 18 (the loader's rounded green)");
            Assert.IsTrue(string.IsNullOrEmpty(floor.TextureName), "the record names no texture at all");

            // a floor faces the light, so it lands at the top of its ramp - the grey the original shows
            Assert.AreEqual(17, TrackMeshBuilder.ShadeIndex(floor.ShadeBase, floor.ShadeTop, 16264 / 16384f),
                            "a panel facing the light sits at the ramp's top");
            // a horizontal wall sits at the ambient: 4 + (14 * 0x3333 >> 14) = 15.  On a record whose ramp
            // is 2..16 (TrackWall1) the same term gives 13, and 12..15 are the indices the original's own
            // tunnel view is mostly made of.
            Assert.AreEqual(15, TrackMeshBuilder.ShadeIndex(floor.ShadeBase, floor.ShadeTop, 0f),
                            "a wall is lit by the ambient alone");
            Assert.AreEqual(13, TrackMeshBuilder.ShadeIndex(2, 16, 0f),
                            "TrackWall1's ramp lands on the grey the original's walls show");
            // and a downward face sits near the ramp's base, which is why the tunnel's ceiling is black
            var roof = materials.Value.Materials[32];
            Assert.AreEqual("TrackRoof1", roof.Name);
            Assert.AreEqual(8, roof.ShadeTop, "TrackRoof1's ramp is 2..8");
            Assert.LessOrEqual(TrackMeshBuilder.ShadeIndex(roof.ShadeBase, roof.ShadeTop, -16334 / 16384f), 5,
                               "the ceiling stays at the dark end of its ramp");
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
                var offsets = new List<int>();
                foreach (var slot in graph.Slots)
                    if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
                var geometry = TrackGeometry.Parse(Entry("CAN", ".TRC"), offsets, "CAN.TRC").Value;
                var materials = MaterialFile.Parse(Entry("CAN", ".MAT"), "CAN.MAT").Value;
                foreach (var slot in graph.Slots)
                {
                    TrackBoxGeometry box;
                    if (slot.BoxOffset == 0 || !geometry.Boxes.TryGetValue(slot.BoxOffset, out box)) continue;
                    foreach (var panel in box.Panels)
                    {
                        if (panel.Indices.Count < 3 || !TrackMeshBuilder.IsDrawn(panel, materials)) continue;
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
                    Assert.AreEqual(expected[i].x, drawn[i].x, 1e-3f, "corner " + i + " x is the file's");
                    Assert.AreEqual(expected[i].y, drawn[i].y, 1e-3f, "corner " + i + " y is the file's");
                    Assert.AreEqual(expected[i].z, drawn[i].z, 1e-3f, "corner " + i + " z is the file's");
                }

                // the two river levels the file holds, unaltered: the main channel at 16.000 (the canyon
                // floor's height, ±the file's 1/1024 quantum) and the pool behind the dam at 16.705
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
                var offsets = new List<int>();
                foreach (var slot in graph.Slots)
                    if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
                var geometry = TrackGeometry.Parse(Entry("CAN", ".TRC"), offsets, "CAN.TRC").Value;
                var materials = MaterialFile.Parse(Entry("CAN", ".MAT"), "CAN.MAT").Value;
                foreach (var slot in graph.Slots)
                {
                    TrackBoxGeometry box;
                    if (slot.BoxOffset == 0 || !geometry.Boxes.TryGetValue(slot.BoxOffset, out box)) continue;
                    for (int i = 0; i < box.Panels.Count; i++)
                    {
                        var panel = box.Panels[i];
                        if (panel.Indices.Count < 3 || !TrackMeshBuilder.IsDrawn(panel, materials)) continue;
                        for (int corner = 0; corner < panel.Indices.Count; corner++)
                            expected.Add(new Vector2(i, 0f));
                    }
                }

                var paint = built.Mesh.uv2;
                Assert.AreEqual(expected.Count, paint.Length, "one paint index per corner");
                for (int i = 0; i < paint.Length; i++)
                    Assert.AreEqual(expected[i].x, paint[i].x, "corner " + i + " carries its panel's index");

                // the index is per box and starts at 0, so a box's panels are told apart by it
                Assert.Greater(paint.Max(v => v.x), 5f, "a box draws more than five panels");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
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
