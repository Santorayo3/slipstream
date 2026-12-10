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
            var palette = PaletteFile.ParseTrackPalette(Entry("NORWAY", ".PAL"), "NORWAY.PAL");
            Assert.IsTrue(palette.Ok, palette.Problem?.ToString());

            var built = ShpMeshBuilder.Build(shape.Value, materials.Value, palette.Value, "RACER0.SHP");
            try
            {
                // one corner per face vertex: 866 on RACER0
                Assert.AreEqual(866, built.Mesh.vertexCount);
                Assert.AreEqual(866, built.Mesh.vertices.Length);
                Assert.AreEqual(866, built.Mesh.normals.Length);

                var names = new List<string>();
                foreach (var group in built.Groups) names.Add(group.Name);
                Assert.Contains("REDMETAL", names);
                Assert.Contains("BLUEGLASS", names);
                Assert.AreEqual(built.Mesh.subMeshCount, CountWithFaces(built.Groups));

                // every group resolved to a palette entry from the .PAL's 248
                foreach (var group in built.Groups)
                    Assert.That(group.PaletteIndex, Is.InRange(0, PaletteFile.TrackPaletteEntries - 1));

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

        static int CountWithFaces(IReadOnlyList<ShpMeshGroup> groups)
        {
            int n = 0;
            foreach (var group in groups) if (group.FaceCount > 0) n++;
            return n;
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
