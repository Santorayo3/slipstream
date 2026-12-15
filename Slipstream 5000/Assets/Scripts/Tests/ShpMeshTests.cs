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
    /// <summary>
    /// The ship mesh the decoders build (docs/formats/shp.md and mat.md, docs/unity-plan.md Step 2).
    /// The numbers come from the files and from the guest dump the host suite compares; here they are
    /// checked as Unity sees them - vertices, submeshes, normals, UVs and the palette LUT.
    /// </summary>
    public class ShpMeshTests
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

        [Test]
        public void Racer0BecomesAMeshWithOneSubmeshPerMaterial()
        {
            string archive = Archive();
            if (archive == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var shape = ShpFile.Parse(Entry("RACER0", ".SHP"), "RACER0.SHP");
            Assert.IsTrue(shape.Ok, shape.Problem?.ToString());
            var materials = MaterialFile.Parse(Entry("CARS", ".MAT"), "CARS.MAT");
            Assert.IsTrue(materials.Ok, materials.Problem?.ToString());

            var built = ShpMeshBuilder.Build(shape.Value, materials.Value, "RACER0.SHP");
            try
            {
                // one corner per drawn face vertex: 802 of the file's 866, because the model authors
                // sixteen faces a second time for the other side of the surface (Build keeps the first)
                Assert.AreEqual(802, built.Mesh.vertexCount);
                Assert.AreEqual(802, built.Mesh.vertices.Length);
                Assert.AreEqual(802, built.Mesh.normals.Length);
                Assert.AreEqual(16, built.CoincidentFaces);

                var names = new List<string>();
                foreach (var group in built.Groups) names.Add(group.Name);
                Assert.Contains("REDMETAL", names);
                Assert.Contains("BLUEGLASS", names);
                Assert.AreEqual(built.Mesh.subMeshCount, CountWithFaces(built.Groups));

                // every group resolved to its .MAT record's shade ramp (ShipShading, not a guessed RGB)
                foreach (var group in built.Groups)
                {
                    Assert.That(group.PaletteIndex, Is.InRange(0, PaletteFile.TrackPaletteEntries - 1));
                    Assert.That(group.PaletteTop, Is.GreaterThanOrEqualTo(group.PaletteIndex));
                }

                // the bounds are the pooled vertices in Unity units (1/64), in the game's own axes
                Bounds bounds = built.Mesh.bounds;
                Assert.AreEqual(3596 / 64f, bounds.extents.x, 0.01f);
                Assert.AreEqual(1055 / 64f, bounds.extents.y, 0.7f);   // y is not symmetric about 0
                Assert.AreEqual(5361 / 64f, bounds.extents.z, 0.01f);

                // every normal is a unit vector (the per-vertex ones or the face normal)
                foreach (var normal in built.Mesh.normals)
                    Assert.AreEqual(1f, normal.magnitude, 0.02f);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>
        /// `PaletteLit`'s `_ShipLit` fog samples a face's min-corner depth (`FUN_0001cce9` calls
        /// `FUN_00019354` once per face), so every corner of a drawn face has to carry the same face id
        /// in TEXCOORD2.x and every triangle has to stay inside one face.
        /// </summary>
        [Test]
        public void EveryCornerCarriesItsDrawnFaceId()
        {
            string archive = Archive();
            if (archive == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var shape = ShpFile.Parse(Entry("RACER0", ".SHP"), "RACER0.SHP");
            Assert.IsTrue(shape.Ok, shape.Problem?.ToString());
            var materials = MaterialFile.Parse(Entry("CARS", ".MAT"), "CARS.MAT");
            Assert.IsTrue(materials.Ok, materials.Problem?.ToString());

            var built = ShpMeshBuilder.Build(shape.Value, materials.Value, "RACER0.SHP");
            try
            {
                Vector2[] faces = built.Mesh.uv3;
                Assert.IsNotNull(faces);
                Assert.AreEqual(built.Mesh.vertexCount, faces.Length);

                int next = 0;
                for (int i = 0; i < faces.Length; i++)
                {
                    int id = Mathf.RoundToInt(faces[i].x);
                    Assert.AreEqual(id, faces[i].x, 1e-4f, "a face id is a whole number");
                    Assert.That(id, Is.EqualTo(next).Or.EqualTo(next - 1), "face ids run in face order");
                    if (id == next) next++;
                }
                Assert.AreEqual(shape.Value.Faces.Count - built.CoincidentFaces, next, "one id per drawn face");

                for (int sub = 0; sub < built.Mesh.subMeshCount; sub++)
                {
                    int[] triangles = built.Mesh.GetTriangles(sub);
                    for (int t = 0; t + 2 < triangles.Length; t += 3)
                    {
                        int a = Mathf.RoundToInt(faces[triangles[t]].x);
                        Assert.AreEqual(a, Mathf.RoundToInt(faces[triangles[t + 1]].x));
                        Assert.AreEqual(a, Mathf.RoundToInt(faces[triangles[t + 2]].x));
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        static int CountWithFaces(IReadOnlyList<ShpMeshGroup> groups)
        {
            int n = 0;
            foreach (var group in groups) if (group.FaceCount > 0) n++;
            return n;
        }

        /// <summary>
        /// A model authors a two-sided surface twice: the same face again with the winding reversed and
        /// usually the inside's material.  `RACER8`'s pod is the measured example - faces 6..13 are its
        /// outer walls (`REDMETAL`/`WHITEPLASTIC`) and 16..23 the same eight quads again, reversed and
        /// painted `INTAKES`.  The pair is one plane, so the original (which draws a mesh in face order and
        /// has no depth buffer) shows one of them, and a depth buffer makes them fight: that was the black
        /// plate sitting on a pod's outside.  Culling cannot separate them (a hull's faces point out, a
        /// canopy's glass points in), so the builder keeps the first of the pair.
        /// </summary>
        [Test]
        public void AFaceAuthoredTwiceIsDrawnOnce()
        {
            string archive = Archive();
            if (archive == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var materials = MaterialFile.Parse(Entry("CARS", ".MAT"), "CARS.MAT");
            Assert.IsTrue(materials.Ok, materials.Problem?.ToString());

            var pod = ShpFile.Parse(Entry("RACER8J0", ".SHP"), "RACER8J0.SHP");
            Assert.IsTrue(pod.Ok, pod.Problem?.ToString());
            var built = ShpMeshBuilder.Build(pod.Value, materials.Value, "RACER8J0.SHP");
            try
            {
                Assert.AreEqual(26, pod.Value.Faces.Count);
                Assert.AreEqual(8, built.CoincidentFaces, "the pod's eight lining quads");
                Assert.AreEqual(18, pod.Value.Faces.Count - built.CoincidentFaces, "drawn faces");
                Assert.AreEqual(80, built.Mesh.vertexCount);

                // the lining is gone; the inlet disc (the same material, a plane of its own) stays
                foreach (var group in built.Groups)
                    if (group.Name == "INTAKES")
                        Assert.AreEqual(1, group.FaceCount, "the INTAKES lining is not drawn");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }

            // the whole hull: sixteen repeats on RACER0's main mesh, none of them a coloured surface's twin
            var hull = ShpFile.Parse(Entry("RACER0", ".SHP"), "RACER0.SHP");
            Assert.IsTrue(hull.Ok, hull.Problem?.ToString());
            var body = ShpMeshBuilder.Build(hull.Value, materials.Value, "RACER0.SHP");
            try
            {
                Assert.AreEqual(16, body.CoincidentFaces);
                Assert.AreEqual(802, body.Mesh.vertexCount);
                foreach (var group in body.Groups)
                    if (group.Name == "REDMETAL")
                        Assert.AreEqual(119, group.FaceCount, "the hull's own faces are all kept");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(body.Mesh);
            }
        }

        /// <summary>
        /// The face attribute word (+0x0A) bit 2 hides a face: `FUN_000260FC` tests it before drawing
        /// (`000260fc TEST word ptr [EDI+0xA],0x4`).  CHICAGO's towers use it for the closing `Dummy`
        /// face, so the port must not place it in the mesh at all.
        /// </summary>
        [Test]
        public void HiddenFacesAreNotDrawn()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var materials = MaterialFile.Parse(Entry("CHICAGO", ".MAT"), "CHICAGO.MAT");
            Assert.IsTrue(materials.Ok, materials.Problem?.ToString());
            var tower = ShpFile.Parse(Entry("CHITWA", ".SHP"), "CHITWA.SHP");
            Assert.IsTrue(tower.Ok, tower.Problem?.ToString());
            Assert.AreEqual(4, tower.Value.Faces.Count);
            Assert.AreEqual(0x0004, tower.Value.Faces[3].Attribute);
            Assert.IsTrue(tower.Value.Faces[3].Hidden, "CHITWA's Dummy face is hidden");

            var built = ShpMeshBuilder.Build(tower.Value, materials.Value, "CHITWA.SHP");
            try
            {
                int corners = 0, hidden = 0;
                foreach (var face in tower.Value.Faces)
                {
                    if (face.Hidden) { hidden++; continue; }
                    corners += face.VertexCount;
                }
                Assert.AreEqual(1, hidden);
                Assert.AreEqual(corners, built.Mesh.vertexCount, "the hidden face adds no corner");
                int dummyFaces = -1;
                foreach (var group in built.Groups)
                    if (group.Name == "DUMMY") dummyFaces = group.FaceCount;
                Assert.AreEqual(0, dummyFaces, "the hidden Dummy face is not in the mesh");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>
        /// A plane can carry a whole group of surfaces of *different* outline - `RACER0`'s tail is an
        /// `INTAKES` panel at x = 1055 with a `REDMETAL` lining on the very same plane, under skins of yet
        /// another outline, some of them a third of a pool word apart - and those cannot be told apart by
        /// their vertex set, so they all stay.  The builder orders them instead: every face after the first
        /// of a plane steps back by `StackStepWords`, so one of them wins the depth test (the earliest, which
        /// is the order the original paints a mesh in) and none of them fight.
        /// </summary>
        [Test]
        public void APlaneCarriedBySeveralFacesIsOrdered()
        {
            string archive = Archive();
            if (archive == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var materials = MaterialFile.Parse(Entry("CARS", ".MAT"), "CARS.MAT");
            Assert.IsTrue(materials.Ok, materials.Problem?.ToString());

            var hull = ShpFile.Parse(Entry("RACER0", ".SHP"), "RACER0.SHP");
            Assert.IsTrue(hull.Ok, hull.Problem?.ToString());
            var body = ShpMeshBuilder.Build(hull.Value, materials.Value, "RACER0.SHP");
            try
            {
                Assert.AreEqual(35, body.RecessedFaces, "faces sharing a plane with an earlier one");

                // the order is what changes; every group keeps all of its faces
                var intakes = 0;
                foreach (var group in body.Groups)
                    if (group.Name == "INTAKES") intakes = group.FaceCount;
                Assert.AreEqual(8, intakes, "the intake panels are still there, only ordered");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(body.Mesh);
            }

            // the pod's lining is a *repeat*, so it is dropped and nothing needs ordering
            var pod = ShpFile.Parse(Entry("RACER8J0", ".SHP"), "RACER8J0.SHP");
            Assert.IsTrue(pod.Ok, pod.Problem?.ToString());
            var built = ShpMeshBuilder.Build(pod.Value, materials.Value, "RACER8J0.SHP");
            try
            {
                Assert.AreEqual(0, built.RecessedFaces);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        [Test]
        public void PaletteLutIsA256x1PointTexture()
        {
            string archive = Archive();
            if (archive == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var palette = PaletteFile.ParseTrackPalette(Entry("NORWAY", ".PAL"), "NORWAY.PAL");
            Assert.IsTrue(palette.Ok, palette.Problem?.ToString());

            var texture = ShpMeshBuilder.PaletteTexture(palette.Value, "lut");
            try
            {
                Assert.AreEqual(256, texture.width);
                Assert.AreEqual(1, texture.height);
                Assert.AreEqual(FilterMode.Point, texture.filterMode);
                byte[] expected = palette.Value.ToEightBitImage();
                Color32[] pixels = texture.GetPixels32();
                Assert.AreEqual(expected[0], pixels[0].r);
                for (int i = 0; i < 256; i++)
                {
                    Assert.AreEqual(expected[i * 3], pixels[i].r, "entry " + i + " red");
                    Assert.AreEqual(expected[i * 3 + 1], pixels[i].g, "entry " + i + " green");
                    Assert.AreEqual(expected[i * 3 + 2], pixels[i].b, "entry " + i + " blue");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }
    }
}
