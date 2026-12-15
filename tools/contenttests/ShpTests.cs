using System;
using System.Collections.Generic;
using System.IO;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The `.SHP` decode (docs/formats/shp.md).  The structural proof is the file's own header: the
    /// six i32 words at +0x20..+0x34 are exactly the minimum and maximum of the six-byte vertex pool
    /// at +0x10, on all 280 entries.  The state proof is the guest dump: the game's own copy of a ship
    /// is compared vertex for vertex, face for face.
    /// </summary>
    public class ShpTests
    {
        static byte[] Mesh(string name)
        {
            string archive = TestContent.Archive();
            return archive == null ? null : TestContent.ReadEntry(archive, name, ".SHP");
        }

        static string ShipDumpPath()
        {
            string path = Environment.GetEnvironmentVariable("SLIP_SHP_DUMP");
            if (string.IsNullOrEmpty(path))
                path = Path.Combine(TestContent.RepoRoot(), "build32", "ship_mesh_dump.bin");
            return File.Exists(path) ? path : null;
        }

        [Fact]
        public void Racer0HasTheMeasuredShape()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            byte[] bytes = Mesh("RACER0");
            var mesh = ShpFile.Parse(bytes, "RACER0.SHP");
            Assert.True(mesh.Ok, mesh.Problem?.ToString());

            Assert.Equal(0x3D9C, bytes.Length);
            Assert.Equal(0x52, mesh.Value.FaceTableOffset);
            Assert.Equal(0x24C4, mesh.Value.FaceEnd);
            Assert.Equal(0x24C4, mesh.Value.VertexPoolOffset);   // the pool follows the faces
            Assert.Equal(0x3CF8, mesh.Value.NameTableOffset);
            Assert.Equal(0x2A06, mesh.Value.TailOffset);         // the pool ends here

            Assert.Equal(200, mesh.Value.Faces.Count);
            Assert.Equal(224, mesh.Value.Vertices.Count);
            Assert.Equal(202, mesh.Value.ExtraSectionCount);
            Assert.Equal(2 + 202 * 0x18, mesh.Value.ExtraSectionBytes);

            int normals = 0;
            foreach (var face in mesh.Value.Faces)
            {
                Assert.Equal(8, face.VertexStride);               // the 0x4000 form
                Assert.True(face.HasVertexNormals);
                Assert.False(face.HasTextureCoordinates);
                Assert.InRange(face.VertexCount, 3, 14);
                Assert.Equal(12 + face.VertexCount * 8, face.Bytes);
                foreach (int index in face.Indices) Assert.InRange(index, 0, 223);
                if (face.Normal.LengthSquared != 0)
                    Assert.InRange(face.Normal.LengthSquared, 16382L * 16382, 16386L * 16386);
                normals += face.VertexCount;
            }
            Assert.Equal(866, normals);                            // three..fourteen per face
            Assert.Equal(0x24C4, mesh.Value.Faces[199].TrailingOffset);
        }

        [Fact]
        public void Hawpalm1UsesTheSixByteForm()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            var mesh = ShpFile.Parse(Mesh("HAWPALM1"), "HAWPALM1.SHP");
            Assert.True(mesh.Ok, mesh.Problem?.ToString());

            Assert.Equal(0xEE, mesh.Value.Size);
            Assert.Equal(0xA8, mesh.Value.FaceEnd);
            Assert.Equal(0xDA, mesh.Value.NameTableOffset);
            Assert.Equal(0, mesh.Value.TailOffset);                // no section after the pool
            Assert.Equal(0, mesh.Value.ExtraSectionCount);
            Assert.Equal(8, mesh.Value.Vertices.Count);
            Assert.Equal(2, mesh.Value.Faces.Count);

            Assert.Equal(6, mesh.Value.Faces[0].VertexStride);     // index + texture coordinate
            Assert.Equal(4, mesh.Value.Faces[0].VertexCount);
            Assert.False(mesh.Value.Faces[0].HasVertexNormals);
            Assert.True(mesh.Value.Faces[0].HasTextureCoordinates);
            Assert.Equal(6, mesh.Value.Faces[1].VertexCount);

            // measured on the file: the second face is the strip whose first two texture coordinates
            // are (0,0) and (1,0) in the 1/16384 scale
            var strip = mesh.Value.Faces[1].TextureCoordinates;
            Assert.Equal(0, strip[0].U);
            Assert.Equal(0, strip[0].V);
            Assert.Equal(0x4000, strip[1].U);
            Assert.Equal(0, strip[1].V);

            Assert.Single(mesh.Value.MaterialNames);
            Assert.Equal("HAWTREE2", mesh.Value.MaterialNames[0].Name);
        }

        /// <summary>
        /// The face attribute word at +0x0A: 301 of the 7 611 shipped faces carry one, 294 with bit 2
        /// set - `FUN_000260FC` tests that bit and skips the face (CHICAGO's tower `Dummy` faces).
        /// </summary>
        [Fact]
        public void FaceAttributeBit2HidesAFace()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            using (var res = ResArchive.Open(archive).Value)
            {
                int nonzero = 0, hidden = 0;
                foreach (var entry in res.Entries)
                {
                    if (!string.Equals(entry.Extension, ".SHP", StringComparison.OrdinalIgnoreCase)) continue;
                    var parsed = ShpFile.Parse(res.Read(entry).Value, entry.FileName);
                    Assert.True(parsed.Ok, entry.FileName + ": " + parsed.Problem);
                    foreach (var face in parsed.Value.Faces)
                    {
                        if (face.Attribute != 0) nonzero++;
                        if (face.Hidden) hidden++;
                    }
                }
                Assert.Equal(301, nonzero);
                Assert.Equal(294, hidden);
            }

            var tower = ShpFile.Parse(Mesh("CHITWA"), "CHITWA.SHP");
            Assert.True(tower.Ok, tower.Problem?.ToString());
            Assert.Equal(0x0004, tower.Value.Faces[3].Attribute);
            Assert.True(tower.Value.Faces[3].Hidden);
        }

        [Fact]
        public void EveryMeshIsSelfConsistent()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            using (var res = ResArchive.Open(archive).Value)
            {
                int checkedMeshes = 0, checkedVertices = 0, checkedFaces = 0;
                foreach (var entry in res.Entries)
                {
                    if (!string.Equals(entry.Extension, ".SHP", StringComparison.OrdinalIgnoreCase)) continue;
                    var read = res.Read(entry);
                    Assert.True(read.Ok, entry.FileName + ": " + read.Problem);

                    var parsed = ShpFile.Parse(read.Value, entry.FileName);
                    Assert.True(parsed.Ok, entry.FileName + ": " + parsed.Problem);
                    var mesh = parsed.Value;

                    // the header's bounding box is the vertex pool's bounds times 2^ScaleExponent
                    int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue, maxY = int.MinValue,
                        minZ = int.MaxValue, maxZ = int.MinValue;
                    foreach (var v in mesh.Vertices)
                    {
                        if (v.X < minX) minX = v.X; if (v.X > maxX) maxX = v.X;
                        if (v.Y < minY) minY = v.Y; if (v.Y > maxY) maxY = v.Y;
                        if (v.Z < minZ) minZ = v.Z; if (v.Z > maxZ) maxZ = v.Z;
                    }
                    int scale = mesh.WorldScale;
                    var bounds = new[] { minX * scale, maxX * scale, minY * scale, maxY * scale,
                                         minZ * scale, maxZ * scale };
                    for (int k = 0; k < 6; k++)
                    {
                        int header = mesh.WorldBounds[k];
                        if (header == -32767 || header == 32767)
                        {
                            // TOKBR's own header clamps one field; every other field is exact
                            Assert.True(Math.Abs(header) - Math.Abs(bounds[k]) <= 2 * 0x8000,
                                        entry.FileName + " field " + k);
                            continue;
                        }
                        Assert.True(header == bounds[k],
                            entry.FileName + " field " + k + ": header " + header + ", vertices " + bounds[k] +
                            " (scale 2^" + mesh.ScaleExponent + ")");
                    }

                    // the optional section fills the gap exactly, and the pool ends at the tail word
                    if (mesh.TailOffset != 0) Assert.Equal(mesh.VertexPoolOffset + 2 + mesh.Vertices.Count * 6,
                                                            mesh.TailOffset);
                    int poolEnd = mesh.VertexPoolOffset + 2 + mesh.Vertices.Count * 6;
                    Assert.Equal(mesh.FaceEnd, mesh.VertexPoolOffset);
                    Assert.Equal(mesh.NameTableOffset - poolEnd, mesh.ExtraSectionBytes);

                    foreach (var face in mesh.Faces)
                    {
                        foreach (int index in face.Indices) Assert.InRange(index, 0, mesh.Vertices.Count - 1);
                        if (face.HasVertexNormals)
                            foreach (var normal in face.VertexNormals)
                                Assert.InRange(normal.LengthSquared, 16380L * 16380, 16388L * 16388);
                    }

                    checkedMeshes++;
                    checkedVertices += mesh.Vertices.Count;
                    checkedFaces += mesh.Faces.Count;
                }

                Assert.Equal(280, checkedMeshes);
                Assert.Equal(9290, checkedVertices);
                Assert.Equal(7611, checkedFaces);
                Console.WriteLine(checkedMeshes + " meshes: " + checkedVertices + " vertices, " +
                                  checkedFaces + " faces");
            }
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
        public void ObjWriterIsDeterministic()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            var mesh = ShpFile.Parse(Mesh("HAWPALM1"), "HAWPALM1.SHP").Value;
            string obj = mesh.ToObj("HAWPALM1");
            Assert.Equal(obj, mesh.ToObj("HAWPALM1"));

            string[] lines = obj.Split('\n');
            Assert.Equal("# Slipstream .SHP HAWPALM1", lines[0]);
            Assert.Equal("o HAWPALM1", lines[2]);
            Assert.Equal(8, Count(lines, "v "));
            Assert.Equal(2, Count(lines, "usemtl "));
            Assert.Equal(2, Count(lines, "f "));
            Assert.Contains("vt 0 0", obj);                        // the 1/16384 texture coordinates
            Assert.Contains("usemtl HAWTREE2", obj);
        }

        static int Count(string[] lines, string prefix)
        {
            int n = 0;
            foreach (string line in lines) if (line.StartsWith(prefix, StringComparison.Ordinal)) n++;
            return n;
        }

        [Fact]
        public void DecodedShipEqualsTheGuestDump()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            string dumpPath = ShipDumpPath();
            if (dumpPath == null)
            {
                Console.WriteLine("build32/ship_mesh_dump.bin (or SLIP_SHP_DUMP) is absent; the state half of " +
                                  "the .SHP proof is skipped");
                return;
            }

            byte[] dump = File.ReadAllBytes(dumpPath);
            int compared = 0;
            foreach (string ship in new[] { "RACER0", "RACER1", "RACER2", "RACER3", "RACER4",
                                            "RACER5", "RACER6", "RACER7", "RACER8", "RACER9" })
            {
                byte[] bytes = Mesh(ship);
                var mesh = ShpFile.Parse(bytes, ship + ".SHP");
                Assert.True(mesh.Ok, ship + ": " + mesh.Problem);

                int at = FindMesh(dump, bytes);
                if (at < 0)
                {
                    Console.WriteLine(ship + ".SHP is not in " + dumpPath + " (the attract race did not load it)");
                    continue;
                }

                // every vertex, six bytes each
                int pool = mesh.Value.VertexPoolOffset;
                Assert.Equal(mesh.Value.Vertices.Count, BitConverter.ToUInt16(dump, at + pool));
                for (int i = 0; i < mesh.Value.Vertices.Count; i++)
                {
                    int off = at + pool + 2 + i * 6;
                    Assert.Equal(mesh.Value.Vertices[i].X, BitConverter.ToInt16(bytes, pool + 2 + i * 6));
                    Assert.Equal(mesh.Value.Vertices[i].X, BitConverter.ToInt16(dump, off));
                    Assert.Equal(mesh.Value.Vertices[i].Y, BitConverter.ToInt16(dump, off + 2));
                    Assert.Equal(mesh.Value.Vertices[i].Z, BitConverter.ToInt16(dump, off + 4));
                }

                // every face: the index/normal bytes are identical, the material index was rewritten
                int rewrites = 0;
                foreach (var face in mesh.Value.Faces)
                {
                    for (int b = 0; b < face.VertexCount * face.VertexStride; b++)
                        Assert.Equal(bytes[face.VertexOffset + b], dump[at + face.VertexOffset + b]);
                    int runtime = BitConverter.ToUInt16(dump, at + face.Offset + 8);
                    int file = face.MaterialIndex;
                    if (file != 0xFF)
                    {
                        int delta = runtime - file;
                        // index 0 is "no material" and is left alone; every other one becomes +0x2F or +0x30
                        Assert.True(delta == 0 || delta == 0x2F || delta == 0x30,
                            ship + ": face at 0x" + face.Offset.ToString("x") + " material " + file +
                            " became " + runtime + " (expected +0x2F or +0x30)");
                        if (delta != 0) rewrites++;
                    }
                }
                Assert.True(rewrites > 0, ship + ": no material index was rewritten");
                compared++;
            }

            Assert.True(compared > 0, "none of the ten ships was in " + dumpPath);
            Console.WriteLine(compared + " ships compared vertex for vertex against " + dumpPath);
        }

        /// <summary>The dump offset of the copy of <paramref name="bytes"/>, or -1.</summary>
        static int FindMesh(byte[] dump, byte[] bytes)
        {
            int size = BitConverter.ToInt32(bytes, 8);
            for (int at = 0; at + size <= dump.Length; at++)
            {
                if (dump[at] != 0x0C || dump[at + 1] != 0x00) continue;
                if (dump[at + 6] != 0xFF || dump[at + 7] != 0xFF) continue;
                if (BitConverter.ToInt32(dump, at + 8) != size) continue;
                if (BitConverter.ToInt32(dump, at + 0x14) != 0x52) continue;
                if (BitConverter.ToInt32(dump, at + 0x18) != BitConverter.ToInt32(bytes, 0x18)) continue;
                return at;
            }
            return -1;
        }

        [Fact]
        public void RejectionsAreNamed()
        {
            Assert.Equal(ContentError.TooShort, ShpFile.Parse(new byte[8], "tiny").Problem.Code);

            var badSize = new byte[0x40];
            badSize[0x08] = 0x80;
            Assert.Equal(ContentError.SizeMismatch, ShpFile.Parse(badSize, "size").Problem.Code);

            var badFaceTable = Good(0x48);
            badFaceTable[0x14] = 0x90;                       // past the end
            Assert.Equal(ContentError.BadHeader, ShpFile.Parse(badFaceTable, "faces").Problem.Code);

            var faceRunsPast = Good(0x48);
            faceRunsPast[0x22] = 0x01;                       // one vertex ...
            faceRunsPast[0x23] = 0x40;                       // ... of the 8-byte form: 20 bytes, past the pool
            Assert.Equal(ContentError.BadHeader, ShpFile.Parse(faceRunsPast, "stride").Problem.Code);

            var badIndex = Good(0x48);
            badIndex[0x2E] = 0x05;                           // the face's only index is 5, the pool holds 3
            Assert.Equal(ContentError.BadHeader, ShpFile.Parse(badIndex, "index").Problem.Code);

            var badTail = Good(0x48);
            badTail[0x0C] = 0x20;                            // neither 0 nor the end of the pool
            Assert.Equal(ContentError.BadHeader, ShpFile.Parse(badTail, "tail").Problem.Code);
        }

        /// <summary>
        /// A minimal legal mesh: one 12-byte face header, one vertex of the index-only form, a
        /// three-vertex pool at 0x30 (ending at 0x44) and an empty name table there.
        /// </summary>
        static byte[] Good(int length)
        {
            var bytes = new byte[length];
            Write(bytes, 0x00, 0x000C);
            Write(bytes, 0x06, 0xFFFF);
            Write(bytes, 0x08, (uint)length);
            Write(bytes, 0x0C, 0u);
            Write(bytes, 0x10, 0x30u);                       // pool at 0x30
            Write(bytes, 0x14, 0x20u);                       // faces at 0x20
            Write(bytes, 0x18, 0x44u);                       // names at 0x44
            Write(bytes, 0x20, 0x0001);                      // one face
            Write(bytes, 0x22, 0x0001);                      // one vertex, index-only form (14 bytes to 0x30)
            Write(bytes, 0x30, 0x0003);                      // three vertices
            Write(bytes, 0x44, 0x0000);                      // no material names
            return bytes;
        }

        static void Write(byte[] bytes, int at, ushort value)
        {
            bytes[at] = (byte)value;
            bytes[at + 1] = (byte)(value >> 8);
        }

        static void Write(byte[] bytes, int at, uint value)
        {
            bytes[at] = (byte)value;
            bytes[at + 1] = (byte)(value >> 8);
            bytes[at + 2] = (byte)(value >> 16);
            bytes[at + 3] = (byte)(value >> 24);
        }
    }
}
