using System;
using System.IO;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The `.MAT` decode (docs/formats/mat.md).  The structural facts are measured on all 23 entries;
    /// the decisive proof is the runtime table the loader builds, dumped from a NORWAY attract race
    /// and compared field for field.
    /// </summary>
    public class MaterialTests
    {
        static string Archive()
        {
            return TestContent.Archive();
        }

        static MaterialFile Materials(string name)
        {
            var parsed = MaterialFile.Parse(TestContent.ReadEntry(Archive(), name, ".MAT"), name + ".MAT");
            Assert.True(parsed.Ok, parsed.Problem?.ToString());
            return parsed.Value;
        }

        [Fact]
        public void EveryLibraryHasTheMeasuredShape()
        {
            string archive = Archive();
            if (TestContent.Skipped(archive)) return;

            using (var res = ResArchive.Open(archive).Value)
            {
                int libraries = 0, records = 0;
                foreach (var entry in res.Entries)
                {
                    if (!string.Equals(entry.Extension, ".MAT", StringComparison.OrdinalIgnoreCase)) continue;
                    var read = res.Read(entry);
                    Assert.True(read.Ok, entry.FileName + ": " + read.Problem);

                    var parsed = MaterialFile.Parse(read.Value, entry.FileName);
                    Assert.True(parsed.Ok, entry.FileName + ": " + parsed.Problem);
                    var file = parsed.Value;

                    Assert.Equal(1, file.Version);
                    Assert.Equal(4 + file.Count * MaterialFile.RecordBytes, read.Value.Length);
                    foreach (var record in file.Materials)
                    {
                        Assert.False(string.IsNullOrEmpty(record.Name));
                        Assert.InRange(record.Red, 0, 255);
                        Assert.InRange(record.Green, 0, 255);
                        Assert.InRange(record.Blue, 0, 255);
                        Assert.InRange(record.Shift, 0, 3);
                        Assert.InRange(record.ShadeGreen, 0, 0x1FF);
                        // the texture is either empty (0xFF padding) or a printable .SPR name
                        if (record.TextureName.Length != 0)
                            Assert.Contains(".SPR", record.TextureName.ToUpperInvariant());
                    }
                    libraries++;
                    records += file.Count;
                }
                Assert.Equal(23, libraries);
                Assert.Equal(1233, records);
            }
        }

        [Fact]
        public void NorwayHasFiftyMaterialsAndTheDocumentedRecord()
        {
            string archive = Archive();
            if (TestContent.Skipped(archive)) return;

            var file = Materials("NORWAY");
            Assert.Equal(50, file.Count);
            Assert.Equal("Dummy", file.Materials[0].Name);
            Assert.Equal("DUMMY", file.Materials[0].RuntimeName);
            Assert.Equal(250, file.Materials[0].Red);
            Assert.Equal(250, file.Materials[0].Green);
            Assert.Equal(0, file.Materials[0].Blue);

            // Grass T: (186, 196, 3) with shift 3 -> the runtime shade 189
            var grass = file.Materials[2];
            Assert.Equal("Grass T", grass.Name);
            Assert.Equal(186, grass.Red);
            Assert.Equal(196, grass.Green);
            Assert.Equal(3, grass.Blue);
            Assert.Equal(3, grass.Shift);
            Assert.Equal(189, grass.ShadeGreen);
            Assert.Equal("nrtri*.spr", grass.TextureName);

            // Tunnel2: (166, 171, 164) with shift 2 -> 168
            Assert.Equal(168, file.Materials[6].ShadeGreen);
        }

        [Fact]
        public void RuntimeTableMatchesTheGuestDump()
        {
            string archive = Archive();
            if (TestContent.Skipped(archive)) return;

            string path = Environment.GetEnvironmentVariable("SLIP_MAT_DUMP");
            if (string.IsNullOrEmpty(path))
                path = Path.Combine(TestContent.RepoRoot(), "build32", "mat_table_dump.bin");
            if (!File.Exists(path))
            {
                Console.WriteLine("build32/mat_table_dump.bin (or SLIP_MAT_DUMP) is absent; the state half of " +
                                  "the .MAT proof is skipped");
                return;
            }

            byte[] dump = File.ReadAllBytes(path);
            var file = Materials("NORWAY");
            Assert.True(dump.Length >= 4 + file.Count * 0x54, path + " is " + dump.Length + " bytes");

            for (int i = 0; i < file.Count; i++)
            {
                var record = file.Materials[i];
                int at = 4 + i * 0x54;

                string name = System.Text.Encoding.ASCII.GetString(dump, at, 16).TrimEnd(' ', '\0');
                Assert.Equal(record.RuntimeName, name);
                Assert.Equal(record.Red, BitConverter.ToInt32(dump, at + 0x10));
                Assert.Equal(record.ShadeGreen, BitConverter.ToInt32(dump, at + 0x14));
                Assert.Equal(record.Flag14, BitConverter.ToInt16(dump, at + 0x18));
                Assert.Equal(record.Flag15, BitConverter.ToInt16(dump, at + 0x1A));
                Assert.Equal(record.Factor16, BitConverter.ToInt32(dump, at + 0x1C));
                Assert.Equal(record.Factor18, BitConverter.ToInt32(dump, at + 0x20));
                Assert.Equal(record.Factor1A, BitConverter.ToInt32(dump, at + 0x24));
                Assert.Equal(record.Factor1C, BitConverter.ToInt32(dump, at + 0x28));
                Assert.Equal(record.Shift, BitConverter.ToInt32(dump, at + 0x2C));
                Assert.Equal(record.Flag13, BitConverter.ToInt32(dump, at + 0x30));
                Assert.Equal(record.Blue, BitConverter.ToInt32(dump, at + 0x50));

                string texture = Trimmed(System.Text.Encoding.ASCII.GetString(dump, at + 0x34, 12));
                Assert.Equal(Trimmed(record.TextureName).ToUpperInvariant(), texture.ToUpperInvariant());
            }
        }

        [Fact]
        public void SourceIsLoadedVerbatim()
        {
            string archive = Archive();
            if (TestContent.Skipped(archive)) return;

            string path = Path.Combine(TestContent.RepoRoot(), "build32", "norway_mat_dump.bin");
            if (!File.Exists(path))
            {
                Console.WriteLine("build32/norway_mat_dump.bin is absent; the verbatim-load check is skipped");
                return;
            }

            byte[] dump = File.ReadAllBytes(path);
            byte[] bytes = TestContent.ReadEntry(archive, "NORWAY", ".MAT");
            Assert.Equal(bytes.Length, dump.Length);
            for (int i = 0; i < bytes.Length; i++) Assert.Equal(bytes[i], dump[i]);
        }

        /// <summary>Text up to the first NUL or 0xFF (the file pads an unused texture with 0xFF).</summary>
        static string Trimmed(string text)
        {
            int end = 0;
            while (end < text.Length && text[end] != '\0' && text[end] != '\u00ff') end++;
            return text.Substring(0, end).TrimEnd();
        }

        [Fact]
        public void RejectionsAreNamed()
        {
            Assert.Equal(ContentError.TooShort, MaterialFile.Parse(new byte[10], "tiny").Problem.Code);

            var noRecords = new byte[4 + MaterialFile.RecordBytes];
            Assert.Equal(ContentError.BadHeader, MaterialFile.Parse(noRecords, "count0").Problem.Code);

            var wrongVersion = new byte[4 + MaterialFile.RecordBytes];
            wrongVersion[0] = 1;                          // one record
            wrongVersion[3] = 7;                          // version 0x0700
            Assert.Equal(ContentError.BadFormat, MaterialFile.Parse(wrongVersion, "version").Problem.Code);

            var shortBody = new byte[4 + MaterialFile.RecordBytes];
            shortBody[0] = 2;                             // two records promised, one present
            shortBody[2] = 1;
            Assert.Equal(ContentError.SizeMismatch, MaterialFile.Parse(shortBody, "size").Problem.Code);
        }
    }
}
