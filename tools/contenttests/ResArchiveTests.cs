using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Slipstream.Content;
using Slipstream.Sim;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The .RES reader against the shipped archives and against deliberately broken files
    /// (docs/content-pipeline.md, section 2; docs/formats/res-container.md).  Every expected number
    /// is a measurement of the real file, so a regression is a byte and not an opinion.
    /// </summary>
    public class ResArchiveTests
    {
        [Fact]
        public void CdArchiveHasTheMeasuredDirectory()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            var opened = ResArchive.Open(path);
            Assert.True(opened.Ok, opened.Problem?.ToString());
            using (var archive = opened.Value)
            {
                Assert.Equal(58778788L, archive.Length);
                Assert.Equal(0x37FD8DCL, archive.DirectoryOffset);
                Assert.Equal(2448, archive.Count);
                Assert.True(archive.NamesEncrypted);
                Assert.Equal("SLIPCD.RES", archive.Label);

                var first = archive.Entries[0];
                Assert.Equal("REFINERY", first.Name.TrimEnd());
                Assert.Equal(".SMP", first.Extension);
                Assert.Equal(0u, first.Offset);
                Assert.Equal(0x1A6E8u, first.Size);
                Assert.Equal("refinery.smp", first.Id.Value);

                var maths = archive.Find(ContentRequirements.MathsBin).Value;
                Assert.Equal(0xDD1806u, maths.Offset);
                Assert.Equal(0xA00Cu, maths.Size);
                Assert.Equal("MATHS.BIN", maths.FileName);

                var can = archive.Find(ContentId.FromEntry("CAN", ".TRC")).Value;
                Assert.Equal(0x1C82CFu, can.Offset);
                Assert.Equal(0xB9B6u, can.Size);
            }
        }

        [Fact]
        public void ExtensionCatalogueMatchesTheMeasurement()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            using (var archive = ResArchive.Open(path).Value)
            {
                var histogram = archive.Entries
                    .GroupBy(e => e.Extension)
                    .ToDictionary(g => g.Key, g => g.Count());

                var expected = new Dictionary<string, int>
                {
                    [".SMP"] = 980, [".SPR"] = 886, [".SHP"] = 280,
                    [".ST0"] = 52, [".ST1"] = 52, [".ST2"] = 52, [".ANN"] = 32,
                    [".MAT"] = 23, [".FNT"] = 18, [".ART"] = 11,
                    [".TRC"] = 10, [".TRD"] = 10, [".TRK"] = 10, [".CAM"] = 10, [".PAL"] = 10,
                    [".HMP"] = 7, [".BNK"] = 2, [".ZON"] = 2, [".BIN"] = 1,
                };

                Assert.Equal(expected.Count, histogram.Count);
                foreach (var pair in expected)
                    Assert.True(histogram.TryGetValue(pair.Key, out int actual) && actual == pair.Value,
                        pair.Key + ": expected " + pair.Value + ", found " + (histogram.TryGetValue(pair.Key, out int n) ? n : 0));
            }
        }

        [Fact]
        public void PayloadIsFlatAndEndsExactlyAtTheDirectory()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            using (var archive = ResArchive.Open(path).Value)
            {
                long expected = 0;
                foreach (var entry in archive.Entries)
                {
                    Assert.Equal(expected, (long)entry.Offset);
                    expected += entry.Size;
                }
                Assert.Equal(archive.DirectoryOffset, expected);
                Assert.Equal(archive.Length, archive.DirectoryOffset + 4 + 2448L * 0x1C + 4);
            }
        }

        [Fact]
        public void EntryReadsAreByteIdenticalToTheFile()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            using (var archive = ResArchive.Open(path).Value)
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var samples = new List<int> { 0, 1, archive.Count - 1 };
                for (int i = 0; i < archive.Count; i += 97) samples.Add(i);

                foreach (int index in samples.Distinct())
                {
                    var entry = archive.Entries[index];
                    var read = archive.Read(entry);
                    Assert.True(read.Ok, read.Problem?.ToString());

                    var independent = new byte[entry.Size];
                    file.Seek(entry.Offset, SeekOrigin.Begin);
                    int got = 0;
                    while (got < independent.Length)
                    {
                        int n = file.Read(independent, got, independent.Length - got);
                        Assert.True(n > 0, entry.FileName + " is truncated");
                        got += n;
                    }
                    Assert.Equal(independent, read.Value);
                }
            }
        }

        [Fact]
        public void MathsBinIsTheGeneratedFile()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            byte[] maths = TestContent.ReadEntry(path, "MATHS", ".BIN");
            Assert.Equal(GameplayTables.FileBytes, maths.Length);

            // The generator is proven entry by entry in docs/formats/constants.md; the archive entry
            // must equal it exactly, which makes this a proof of the extraction and not of the tables.
            byte[] generated = GameplayTables.Generate().ToMathsBin();
            Assert.Equal(generated, maths);

            GameplayTables tables;
            string error;
            Assert.True(GameplayTables.TryFromMathsBin(maths, out tables, out error), error);
            Assert.Equal(-1, GameplayTables.FirstDifference(GameplayTables.Generate(), tables));
        }

        [Fact]
        public void AllFourArchivesParse()
        {
            var expected = new (string Name, long Bytes, long Directory, int Count)[]
            {
                ("SLIPCD.RES", 58778788, 0x37FD8DC, 2448),
                ("SLIPSTRM.RES", 58737788, 0x37F38D0, 2447),
                ("SLIPMED.RES", 14531362, 0xDD1806, 1491),
                ("SLIPMIN.RES", 11592, 0x2D08, 2),
            };

            foreach (var file in expected)
            {
                string path = TestContent.Archive(file.Name);
                if (path == null) continue;
                var opened = ResArchive.Open(path);
                Assert.True(opened.Ok, file.Name + ": " + opened.Problem);
                using (var archive = opened.Value)
                {
                    Assert.Equal(file.Bytes, archive.Length);
                    Assert.Equal(file.Directory, archive.DirectoryOffset);
                    Assert.Equal(file.Count, archive.Count);
                }
            }
        }

        [Fact]
        public void OnlyTheCdArchiveCarriesMathsBin()
        {
            string strm = TestContent.Archive("SLIPSTRM.RES");
            if (strm == null) return;
            using (var archive = ResArchive.Open(strm).Value)
            {
                Assert.Null(archive.Find(ContentRequirements.MathsBin));
                Assert.Equal(2447, archive.Count);
            }
        }

        [Fact]
        public void TooShortIsNamed()
        {
            var result = ResArchive.Open(new MemoryStream(new byte[4]), 0, "tiny");
            Assert.False(result.Ok);
            Assert.Equal(ContentError.TooShort, result.Problem.Code);
        }

        [Fact]
        public void TrailerOutsideTheFileIsNamed()
        {
            var bytes = SyntheticContent.Archive(new SyntheticContent.Entry("A", ".TRD", new byte[8]));
            SyntheticContent.SetU32(bytes, bytes.Length - 4, (uint)bytes.Length + 100);
            AssertProblem(bytes, ContentError.BadTrailer, "trailer");
        }

        [Fact]
        public void ImpossibleEntryCountIsNamed()
        {
            var bytes = SyntheticContent.Archive(new SyntheticContent.Entry("A", ".TRD", new byte[8]));
            SyntheticContent.SetU32(bytes, SyntheticContent.DirectoryOffset(bytes), 0);
            AssertProblem(bytes, ContentError.EntryCountImplausible, "entries");

            bytes = SyntheticContent.Archive(new SyntheticContent.Entry("A", ".TRD", new byte[8]));
            SyntheticContent.SetU32(bytes, SyntheticContent.DirectoryOffset(bytes), 70000);
            AssertProblem(bytes, ContentError.EntryCountImplausible, "entries");
        }

        [Fact]
        public void DirectoryThatDoesNotFitIsNamed()
        {
            var bytes = SyntheticContent.Archive(new SyntheticContent.Entry("A", ".TRD", new byte[8]));
            SyntheticContent.SetU32(bytes, SyntheticContent.DirectoryOffset(bytes), 0x80000005);
            AssertProblem(bytes, ContentError.BadDirectory, "bytes");
        }

        [Fact]
        public void GapInThePayloadIsNamed()
        {
            var bytes = SyntheticContent.Archive(
                new SyntheticContent.Entry("A", ".TRD", new byte[8]),
                new SyntheticContent.Entry("B", ".TRD", new byte[8]));
            int second = SyntheticContent.EntryOffset(bytes, 1);
            uint offset = BitConverter.ToUInt32(bytes, second + 0x14);
            SyntheticContent.SetU32(bytes, second + 0x14, offset + 4);
            AssertProblem(bytes, ContentError.EntriesNotContiguous, "starts at");
        }

        [Fact]
        public void LastEntryNotAtTheDirectoryIsNamed()
        {
            var bytes = SyntheticContent.Archive(
                new SyntheticContent.Entry("A", ".TRD", new byte[8]),
                new SyntheticContent.Entry("B", ".TRD", new byte[8]));
            int second = SyntheticContent.EntryOffset(bytes, 1);
            SyntheticContent.SetU32(bytes, second + 0x18, 7);
            AssertProblem(bytes, ContentError.LastEntryNotAtDirectory, "ends at");
        }

        [Fact]
        public void EntryPastTheDirectoryIsNamed()
        {
            var bytes = SyntheticContent.Archive(new SyntheticContent.Entry("A", ".TRD", new byte[8]));
            int first = SyntheticContent.EntryOffset(bytes, 0);
            SyntheticContent.SetU32(bytes, first + 0x14, 0);
            SyntheticContent.SetU32(bytes, first + 0x18, 0x1000);
            AssertProblem(bytes, ContentError.EntryOutsideData, "past the directory");
        }

        [Fact]
        public void UnprintableNameIsNamed()
        {
            var bytes = SyntheticContent.Archive(new SyntheticContent.Entry("A", ".TRD", new byte[8]));
            SyntheticContent.CorruptNameByte(bytes, 0, 1, 0x01);
            AssertProblem(bytes, ContentError.NameNotPrintable, "printable");
        }

        [Fact]
        public void WrongKeyIsNamed()
        {
            // Encrypt the name with a different key: the bytes decrypt to noise, which the reader
            // must reject as a name and not accept as a file.
            var bytes = SyntheticContent.Archive(new SyntheticContent.Entry("CAN", ".TRD", new byte[8]));
            int at = SyntheticContent.EntryOffset(bytes, 0) + 0x04;
            for (int i = 0; i < 16; i++) bytes[at + i] ^= 0xFF;
            AssertProblem(bytes, ContentError.NameNotPrintable, "printable");
        }

        [Fact]
        public void UnknownExtensionIsNamed()
        {
            var bytes = SyntheticContent.Archive(new SyntheticContent.Entry("A", ".TRD", new byte[8]));
            SyntheticContent.CorruptNameByte(bytes, 0, 9, (byte)'Z');
            SyntheticContent.CorruptNameByte(bytes, 0, 10, (byte)'Z');
            SyntheticContent.CorruptNameByte(bytes, 0, 11, (byte)'Z');
            AssertProblem(bytes, ContentError.UnknownExtension, "catalogue");
        }

        [Fact]
        public void DuplicateNameIsNamed()
        {
            var bytes = SyntheticContent.Archive(
                new SyntheticContent.Entry("DUP", ".TRD", new byte[8]),
                new SyntheticContent.Entry("DUP", ".TRD", new byte[8]));
            AssertProblem(bytes, ContentError.DuplicateName, "repeats");
        }

        [Fact]
        public void UnsupportedTypeIsNamed()
        {
            var bytes = SyntheticContent.Archive(new SyntheticContent.Entry("A", ".TRD", new byte[8], 3));
            AssertProblem(bytes, ContentError.UnsupportedEntryType, "type");
        }

        [Fact]
        public void DetectRejectsAFileThatIsNotAnArchive()
        {
            string directory = TestContent.TempDirectory("not-an-archive");
            try
            {
                string path = Path.Combine(directory, "notes.txt");
                File.WriteAllText(path, "this is not an archive, it is a note.\n");
                var detected = ResArchive.Detect(path);
                Assert.False(detected.Ok);
                Assert.NotEqual(ContentError.None, detected.Problem.Code);
                Assert.Contains("notes.txt", detected.Problem.Path);
            }
            finally { Directory.Delete(directory, true); }
        }

        static void AssertProblem(byte[] archiveBytes, ContentError expected, string messageFragment)
        {
            var result = ResArchive.Open(new MemoryStream(archiveBytes), 0, "synthetic");
            Assert.False(result.Ok);
            Assert.Equal(expected, result.Problem.Code);
            Assert.Contains(messageFragment, result.Problem.Message);
            Assert.Contains("synthetic", result.Problem.Path);
        }
    }
}
