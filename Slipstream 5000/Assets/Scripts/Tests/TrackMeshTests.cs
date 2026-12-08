// The track mesh the decoders build (docs/formats/trc-geometry.md "the mesh", docs/unity-plan.md Step 2).
// The numbers come from the files and from the host suite's structural proof; here they are checked as
// Unity sees them - vertices, submeshes, UVs, normals and the palette LUT - and the triangle order is
// checked against the panel normal it was built from.
using System;
using System.Collections.Generic;
using System.IO;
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

        static TrackMeshResult BuildTrack(string name)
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

            return TrackMeshBuilder.Build(graph.Value, geometry.Value, materials.Value, palette.Value, name);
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
