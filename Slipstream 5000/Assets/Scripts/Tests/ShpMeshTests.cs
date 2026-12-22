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
                // one corner per face vertex: the file's 866, because a two-sided surface is authored twice
                // (same corners, reversed normal) and both sides stay - the cull picks the visible one
                Assert.AreEqual(866, built.Mesh.vertexCount);
                Assert.AreEqual(866, built.Mesh.vertices.Length);
                Assert.AreEqual(866, built.Mesh.normals.Length);
                Assert.AreEqual(0, built.CoincidentFaces);

                var names = new List<string>();
                foreach (var group in built.Groups) names.Add(group.Name);
                Assert.Contains("REDMETAL", names);
                Assert.Contains("BLUEGLASS", names);
                // one submesh per group whether or not the group carries a face, so the material array
                // (`ShpMaterialBuilder` builds one per group) stays aligned with the slots
                Assert.AreEqual(built.Groups.Count, built.Mesh.subMeshCount);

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
        /// A material group with no face still takes a slot: `ShpMaterialBuilder` builds one material per
        /// group, so a dropped slot shifts every later group's material.  `RACER4`'s `DUMMY` group is
        /// empty and sits before its glass - its canopy was drawn with `DUMMY`'s ramp (250..250 in
        /// `CARS.MAT`, palette entry 250 = black), and `RACER1`'s `SPARK`, `RACER3`'s `DUMMY` and
        /// `RACER0SH`'s `SHINYMETAL` sit in the same place.
        /// </summary>
        [Test]
        public void AnEmptyMaterialGroupKeepsTheLaterSlotsAligned()
        {
            string archive = Archive();
            if (archive == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var materials = MaterialFile.Parse(Entry("CARS", ".MAT"), "CARS.MAT");
            Assert.IsTrue(materials.Ok, materials.Problem?.ToString());

            foreach (string name in new[] { "RACER4", "RACER1", "RACER3" })
            {
                var shape = ShpFile.Parse(Entry(name, ".SHP"), name + ".SHP");
                Assert.IsTrue(shape.Ok, shape.Problem?.ToString());
                var built = ShpMeshBuilder.Build(shape.Value, materials.Value, name + ".SHP");
                try
                {
                    Assert.AreEqual(built.Groups.Count, built.Mesh.subMeshCount, name + ": one slot per group");
                    int glass = -1, empty = 0;
                    for (int g = 0; g < built.Groups.Count; g++)
                    {
                        if (built.Groups[g].Name == "BLUEGLASS") glass = g;
                        if (built.Groups[g].FaceCount == 0) empty++;
                        Assert.AreEqual(built.Groups[g].FaceCount > 0, built.Mesh.GetTriangles(g).Length > 0,
                                        name + " slot " + built.Groups[g].Name);
                    }
                    Assert.Greater(empty, 0, name + ": the mesh this test is about has an empty group");
                    Assert.Greater(glass, 0, name + ": the glass sits behind an empty group");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(built.Mesh);
                }
            }
        }

        /// <summary>
        /// The original culls a face by its *stored normal*: `FUN_000193FF` returns the dot of the plane
        /// normal with the view vector and `0x26615` skips the face when it is positive, and the sort
        /// tree's nodes carry that same normal (checked on the tree itself: 200 of `RACER0`'s nodes agree
        /// with the face record, none flipped).  A renderer culls by the winding, so the builder winds each
        /// fan to agree with the face's own normal - the handful of faces the model wound the other way
        /// (4 of `RACER0`'s 198) are flipped here, because the original's cull follows the normal.
        /// </summary>
        [Test]
        public void EveryFanIsWoundToAgreeWithItsFaceNormal()
        {
            string archive = Archive();
            if (archive == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var materials = MaterialFile.Parse(Entry("CARS", ".MAT"), "CARS.MAT");
            Assert.IsTrue(materials.Ok, materials.Problem?.ToString());

            foreach (string name in new[] { "RACER0", "RACER2", "RACER4" })
            {
                var shape = ShpFile.Parse(Entry(name, ".SHP"), name + ".SHP");
                Assert.IsTrue(shape.Ok, shape.Problem?.ToString());
                var built = ShpMeshBuilder.Build(shape.Value, materials.Value, name + ".SHP");
                try
                {
                    var positions = built.Mesh.vertices;
                    var faces = built.Mesh.uv3;
                    // the mesh's face id counts *drawn* faces, so map it back to the file's face record: a
                    // two-sided pair is kept (reversed normal), a same-direction repeat is dropped
                    var drawnFaces = new List<int>();
                    var firstNormal = new Dictionary<string, Vector3>(StringComparer.Ordinal);
                    for (int f = 0; f < shape.Value.Faces.Count; f++)
                    {
                        var face = shape.Value.Faces[f];
                        if (face.Hidden) continue;
                        var indices = new int[face.Indices.Length];
                        Array.Copy(face.Indices, indices, indices.Length);
                        Array.Sort(indices);
                        string key = string.Join(",", indices);
                        var normal = new Vector3(face.Normal.X, face.Normal.Y, face.Normal.Z);
                        Vector3 first;
                        if (firstNormal.TryGetValue(key, out first))
                        {
                            if (Vector3.Dot(normal, first) > 0f) continue;
                        }
                        else firstNormal[key] = normal;
                        drawnFaces.Add(f);
                    }
                    var wound = new Dictionary<int, Vector3>();
                    for (int sub = 0; sub < built.Mesh.subMeshCount; sub++)
                    {
                        int[] triangles = built.Mesh.GetTriangles(sub);
                        for (int t = 0; t + 2 < triangles.Length; t += 3)
                        {
                            int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                            int id = Mathf.RoundToInt(faces[a].x);
                            Vector3 cross = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
                            Vector3 sum;
                            wound.TryGetValue(id, out sum);
                            wound[id] = sum + cross;
                        }
                    }
                    Assert.AreEqual(drawnFaces.Count, wound.Count, name + ": one winding per drawn face");
                    foreach (var pair in wound)
                    {
                        if (pair.Value.sqrMagnitude < 1e-9f) continue;   // a face with no area has no winding
                        var stored = shape.Value.Faces[drawnFaces[pair.Key]].Normal;
                        Assert.Greater(Vector3.Dot(pair.Value.normalized,
                                                   new Vector3(stored.X, stored.Y, stored.Z).normalized),
                                       0f, name + ": face " + drawnFaces[pair.Key] + " is wound against its stored normal");
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(built.Mesh);
                }
            }
        }

        /// <summary>
        /// A model authors a two-sided surface twice: the same corners again with the normal reversed,
        /// usually with the inside's material.  `RACER8`'s pod is the measured example - faces 6..13 are
        /// its outer walls (`REDMETAL`/`WHITEPLASTIC`) and 16..23 the same eight quads again, reversed and
        /// painted `INTAKES` - and every fan blade is such a pair as well (`RACER0F0`: eight `FLAT METAL`
        /// blades, 16 faces).  The original draws only the one whose normal faces the eye (`FUN_000193FF`;
        /// the sort tree's node test `0x273e2`), so both sides stay in the mesh: the cull picks the
        /// visible one and the two can never fight, because only one of them is ever drawn.  Dropping the
        /// second side instead (as the port did while its materials were `Cull Off`) left the fan showing
        /// only the blades whose first side happened to face the camera.
        /// </summary>
        [Test]
        public void ATwoSidedFaceKeepsBothSides()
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
                Assert.AreEqual(0, built.CoincidentFaces, "no face repeats another with the same normal");
                Assert.AreEqual(112, built.Mesh.vertexCount);

                // the lining stays: eight INTAKES quads against the eight outer ones, plus the inlet disc
                foreach (var group in built.Groups)
                    if (group.Name == "INTAKES")
                        Assert.AreEqual(9, group.FaceCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }

            // a fan blade: the rotor carries each of its eight blades twice, normals opposed
            var rotor = ShpFile.Parse(Entry("RACER0F0", ".SHP"), "RACER0F0.SHP");
            Assert.IsTrue(rotor.Ok, rotor.Problem?.ToString());
            var fan = ShpMeshBuilder.Build(rotor.Value, materials.Value, "RACER0F0.SHP");
            try
            {
                Assert.AreEqual(0, fan.CoincidentFaces);
                foreach (var group in fan.Groups)
                    if (group.Name == "FLAT METAL")
                        Assert.AreEqual(25, group.FaceCount, "every blade keeps both of its sides");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(fan.Mesh);
            }

            // the whole hull: all 200 of RACER0's faces, the sixteen lining quads included
            var hull = ShpFile.Parse(Entry("RACER0", ".SHP"), "RACER0.SHP");
            Assert.IsTrue(hull.Ok, hull.Problem?.ToString());
            var body = ShpMeshBuilder.Build(hull.Value, materials.Value, "RACER0.SHP");
            try
            {
                Assert.AreEqual(0, body.CoincidentFaces);
                Assert.AreEqual(866, body.Mesh.vertexCount);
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
        /// of a plane steps back by `StackStepWords`, so one of them wins the depth test (the earliest) and
        /// none of them fight.  The original has no depth buffer at all, so a coplanar overlap there is
        /// settled by its sort tree's order; the step is the port's stand-in for that.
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
                Assert.AreEqual(51, body.RecessedFaces, "faces sharing a plane with an earlier one");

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

            // the pod's lining is a two-sided pair (opposite normals) laid on its outer quads: the cull
            // picks the side, and the shared plane is ordered as well
            var pod = ShpFile.Parse(Entry("RACER8J0", ".SHP"), "RACER8J0.SHP");
            Assert.IsTrue(pod.Ok, pod.Problem?.ToString());
            var built = ShpMeshBuilder.Build(pod.Value, materials.Value, "RACER8J0.SHP");
            try
            {
                Assert.AreEqual(8, built.RecessedFaces);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
        }

        /// <summary>
        /// Coplanar ordering is a depth step in TEXCOORD2.y, not a vertex move: every corner stays at
        /// its pooled position so adjacent polygons stay connected (moving later faces back tore seams
        /// into the hull).
        /// </summary>
        [Test]
        public void CoplanarOrderingStepsDepthWithoutMovingVertices()
        {
            string archive = Archive();
            if (archive == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var materials = MaterialFile.Parse(Entry("CARS", ".MAT"), "CARS.MAT");
            Assert.IsTrue(materials.Ok, materials.Problem?.ToString());

            foreach (string name in new[] { "RACER0", "RACER5", "RACER8J0" })
            {
                var shape = ShpFile.Parse(Entry(name, ".SHP"), name + ".SHP");
                Assert.IsTrue(shape.Ok, shape.Problem?.ToString());
                var built = ShpMeshBuilder.Build(shape.Value, materials.Value, name + ".SHP");
                try
                {
                    var seen = new Dictionary<string, Vector3>();
                    int corner = 0;
                    int stepped = 0;
                    foreach (var face in shape.Value.Faces)
                    {
                        if (face.Hidden) continue;
                        var ids = (int[])face.Indices.Clone();
                        Array.Sort(ids);
                        string key = string.Join(",", ids);
                        var normal = new Vector3(face.Normal.X, face.Normal.Y, face.Normal.Z);
                        Vector3 first;
                        if (seen.TryGetValue(key, out first))
                        {
                            if (Vector3.Dot(normal, first) > 0f) continue;
                        }
                        else seen[key] = normal;

                        float step = built.Mesh.uv3[corner].y;
                        if (step > 0f) stepped++;
                        for (int v = 0; v < face.VertexCount; v++)
                        {
                            var source = shape.Value.Vertices[face.Indices[v]];
                            var expected = new Vector3(source.X, source.Y, source.Z) * ShpMeshBuilder.VertexScale;
                            Assert.Less((built.Mesh.vertices[corner + v] - expected).magnitude, 1e-6f,
                                        name + " corner " + (corner + v) + " stays at its pool vertex");
                            Assert.AreEqual(step, built.Mesh.uv3[corner + v].y, 1e-6f,
                                            "the whole face carries one depth step");
                        }
                        corner += face.VertexCount;
                    }
                    Assert.AreEqual(built.Mesh.vertexCount, corner);
                    Assert.AreEqual(built.RecessedFaces, stepped);
                    if (name == "RACER0") Assert.Greater(stepped, 0, "RACER0 still orders its shared planes");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(built.Mesh);
                }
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
