using System;
using System.Collections.Generic;
using System.IO;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The proved part of the .SHP format (docs/formats/shp.md): the header, the face table with the
    /// drawer's stride formula and the material-name table.  The decisive check is structural - the
    /// walk of every face must end exactly where the header says the faces end - and it is run on two
    /// files that use both vertex widths.
    /// </summary>
    public class ShpTests
    {
        static byte[] Mesh(string name)
        {
            string archive = TestContent.Archive();
            return archive == null ? null : TestContent.ReadEntry(archive, name, ".SHP");
        }

        [Fact]
        public void Racer0FaceWalkLandsExactlyOnTheHeaderWord()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            byte[] bytes = Mesh("RACER0");
            var mesh = ShpFile.Parse(bytes, "RACER0.SHP");
            Assert.True(mesh.Ok, mesh.Problem?.ToString());

            Assert.Equal(0x3D9C, bytes.Length);
            Assert.Equal(0x52, mesh.Value.FaceTableOffset);
            Assert.Equal(0x24C4, mesh.Value.FaceEnd);            // the header's +0x10 word
            Assert.Equal(0x3CF8, mesh.Value.NameTableOffset);
            Assert.Equal(200, mesh.Value.Faces.Count);

            foreach (var face in mesh.Value.Faces)
            {
                Assert.Equal(8, face.VertexStride);              // every RACER0 face uses the 0x4000 form
                Assert.InRange(face.VertexCount, 3, 14);
                Assert.Equal(12 + face.VertexCount * 8, face.Bytes);
                Assert.Equal(face.VertexCount * face.VertexStride, mesh.Value.VertexBytes(face).Length);
            }
            Assert.Equal(0, mesh.Value.UnaccountedBytes);         // the walk accounts for every byte
            Assert.True(mesh.Value.Faces[199].TrailingOffset <= mesh.Value.FaceEnd);
        }

        [Fact]
        public void Hawpalm1FaceWalkLandsExactlyOnTheHeaderWord()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            byte[] bytes = Mesh("HAWPALM1");
            var mesh = ShpFile.Parse(bytes, "HAWPALM1.SHP");
            Assert.True(mesh.Ok, mesh.Problem?.ToString());

            Assert.Equal(0xEE, bytes.Length);
            Assert.Equal(0xA8, mesh.Value.FaceEnd);              // +0x10
            Assert.Equal(0xDA, mesh.Value.NameTableOffset);      // +0x18
            Assert.Equal(2, mesh.Value.Faces.Count);
            Assert.Equal(6, mesh.Value.Faces[0].VertexStride);   // the 0x8000 form
            Assert.Equal(4, mesh.Value.Faces[0].VertexCount);
            Assert.Equal(6, mesh.Value.Faces[1].VertexStride);
            Assert.Equal(6, mesh.Value.Faces[1].VertexCount);
            Assert.Equal(0, mesh.Value.UnaccountedBytes);
            Assert.Single(mesh.Value.MaterialNames);
            Assert.Equal("HAWTREE2", mesh.Value.MaterialNames[0].Name);
        }

        [Fact]
        public void MeshWalkIsExactWhereTheLayoutIsUnderstood()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            string[] ships =
            {
                "RACER0", "RACER1", "RACER2", "RACER3", "RACER4",
                "RACER5", "RACER6", "RACER7", "RACER8", "RACER9",
            };

            // RACER0 and RACER2 are walked exactly today; the others tell us where the rule is still
            // incomplete, and that is recorded rather than hidden.  When the missing rule is found,
            // this test changes on purpose.
            var exact = new List<string>();
            foreach (string ship in ships)
            {
                var mesh = ShpFile.Parse(Mesh(ship), ship + ".SHP");
                if (!mesh.Ok)
                {
                    Console.WriteLine(ship + ": not walked - " + mesh.Problem.Message);
                    continue;
                }
                Console.WriteLine(ship + ": " + mesh.Value.Faces.Count + " faces, ends 0x" +
                                  mesh.Value.FaceEnd.ToString("x") + " (unaccounted " + mesh.Value.UnaccountedBytes +
                                  "), names at 0x" + mesh.Value.NameTableOffset.ToString("x") + ", " +
                                  mesh.Value.MaterialNames.Count + " names");
                if (mesh.Value.UnaccountedBytes == 0) exact.Add(ship);
            }

            Assert.Contains("RACER0", exact);
            Assert.Contains("RACER2", exact);
        }

        [Fact]
        public void MaterialNamesAreDistinctAndReferenced()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            var mesh = ShpFile.Parse(Mesh("RACER0"), "RACER0.SHP").Value;
            var seen = new HashSet<int>();
            foreach (var name in mesh.MaterialNames)
            {
                Assert.False(string.IsNullOrEmpty(name.Name));
                Assert.True(seen.Add(name.Index), "duplicate material index " + name.Index);
            }

            // every face that names a material must find its name in the table
            int resolved = 0, unresolved = 0;
            foreach (var face in mesh.Faces)
            {
                if (face.MaterialIndex == 0xFF) continue;
                if (mesh.MaterialOf(face) != null) resolved++;
                else unresolved++;
            }
            Assert.True(resolved > 0, "no face resolved to a material name");
            Assert.Equal(0, unresolved);
        }

        [Fact]
        public void RejectionsAreNamed()
        {
            Assert.Equal(ContentError.TooShort, ShpFile.Parse(new byte[8], "tiny").Problem.Code);

            var badSize = new byte[0x40];
            badSize[0x08] = 0x80;
            Assert.Equal(ContentError.SizeMismatch, ShpFile.Parse(badSize, "size").Problem.Code);

            var badFaceTable = new byte[0x40];
            badFaceTable[0x08] = 0x40;
            badFaceTable[0x14] = 0x90;               // past the end
            badFaceTable[0x18] = 0x30;
            Assert.Equal(ContentError.BadHeader, ShpFile.Parse(badFaceTable, "faces").Problem.Code);

            var faceRunsPast = new byte[0x40];
            faceRunsPast[0x08] = 0x40;
            faceRunsPast[0x14] = 0x20;
            faceRunsPast[0x18] = 0x30;
            faceRunsPast[0x20] = 0x01;               // one face
            faceRunsPast[0x22] = 0x03;
            faceRunsPast[0x23] = 0x40;               // 0x4003: 12 + 3*8 = 36 bytes, past 0x30
            Assert.Equal(ContentError.BadHeader, ShpFile.Parse(faceRunsPast, "stride").Problem.Code);
        }
    }
}
