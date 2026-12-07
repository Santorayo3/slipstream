using System;
using System.IO;
using Slipstream.Content;
using Slipstream.Sim;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The source picker and the minimal ISO 9660 reader (docs/content-pipeline.md, section 3).  The
    /// images are synthesised, so the test does not depend on a CD image being on the machine; the
    /// real archive is used when it is there.
    /// </summary>
    public class Iso9660Tests
    {
        static byte[] SyntheticArchive() => SyntheticContent.Archive(
            new SyntheticContent.Entry("TEST", ".TRD", new byte[] { 1, 2, 3, 4, 5 }),
            new SyntheticContent.Entry("MATHS", ".BIN", new byte[] { 9, 8, 7 }));

        [Fact]
        public void ReadsAFileOutOfASynthesisedImage()
        {
            string directory = TestContent.TempDirectory("iso");
            try
            {
                string imagePath = Path.Combine(directory, "SLIPSTREAM.ISO");
                File.WriteAllBytes(imagePath, SyntheticContent.Iso("SLIPCD.RES", SyntheticArchive()));

                var volume = Iso9660Volume.Open(imagePath);
                Assert.True(volume.Ok, volume.Problem?.ToString());
                using (volume.Value)
                {
                    var entries = volume.Value.RootEntries();
                    Assert.True(entries.Ok, entries.Problem?.ToString());
                    Assert.Single(entries.Value);   // "." and ".." are skipped

                    var found = volume.Value.FindInRoot("SLIPCD.RES");
                    Assert.True(found.Ok, found.Problem?.ToString());
                    Assert.Equal(0, found.Value.Offset % Iso9660Volume.SectorSize);
                    Assert.Equal(SyntheticArchive().Length, found.Value.Length);
                    Assert.Equal(SyntheticArchive(), volume.Value.Read(found.Value).Value);

                    Assert.Equal(ContentError.IsoEntryMissing, volume.Value.FindInRoot("MISSING.RES").Problem.Code);
                }
            }
            finally { Directory.Delete(directory, true); }
        }

        [Fact]
        public void LocateFindsTheArchiveInsideAnImage()
        {
            string directory = TestContent.TempDirectory("iso-source");
            try
            {
                string imagePath = Path.Combine(directory, "SLIPSTREAM.ISO");
                File.WriteAllBytes(imagePath, SyntheticContent.Iso("SLIPCD.RES", SyntheticArchive()));

                var source = ContentSource.Locate(imagePath);
                Assert.True(source.Ok, source.Problem?.ToString());
                Assert.Equal(ContentSourceKind.IsoImage, source.Value.Kind);
                Assert.Equal("SLIPCD.RES", source.Value.ArchiveName);

                var archive = source.Value.OpenArchive();
                Assert.True(archive.Ok, archive.Problem?.ToString());
                using (archive.Value)
                {
                    Assert.Equal(2, archive.Value.Count);
                    Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, archive.Value.Read(ContentId.FromEntry("TEST", ".TRD")).Value);
                }
            }
            finally { Directory.Delete(directory, true); }
        }

        [Fact]
        public void LocatePrefersTheCdArchiveInAFolder()
        {
            string directory = TestContent.TempDirectory("folder-source");
            try
            {
                File.WriteAllBytes(Path.Combine(directory, "SLIPMIN.RES"),
                    SyntheticContent.Archive(new SyntheticContent.Entry("SMALL", ".FNT", new byte[3])));
                File.WriteAllBytes(Path.Combine(directory, "SLIPCD.RES"), SyntheticArchive());

                var source = ContentSource.Locate(directory);
                Assert.True(source.Ok, source.Problem?.ToString());
                Assert.Equal(ContentSourceKind.Folder, source.Value.Kind);
                Assert.Equal("SLIPCD.RES", source.Value.ArchiveName);
                var opened = source.Value.OpenArchive();
                Assert.True(opened.Ok, opened.Problem?.ToString());
                using (opened.Value) Assert.Equal(2, opened.Value.Count);
            }
            finally { Directory.Delete(directory, true); }
        }
        [Fact]
        public void LocateRejectsAFolderWithoutAnArchiveOrMaths()
        {
            string directory = TestContent.TempDirectory("empty-source");
            try
            {
                var source = ContentSource.Locate(directory);
                Assert.False(source.Ok);
                Assert.Equal(ContentError.SourceUnsupported, source.Problem.Code);
                Assert.Contains(directory, source.Problem.Path);
            }
            finally { Directory.Delete(directory, true); }
        }

        [Fact]
        public void LocateRejectsAFileThatIsNoneOfTheThree()
        {
            string directory = TestContent.TempDirectory("garbage-source");
            try
            {
                string path = Path.Combine(directory, "notes.txt");
                File.WriteAllText(path, "just text\n");
                var source = ContentSource.Locate(path);
                Assert.False(source.Ok);
                Assert.Equal(ContentError.SourceUnsupported, source.Problem.Code);
            }
            finally { Directory.Delete(directory, true); }
        }

        [Fact]
        public void LocateAcceptsALooseMathsBin()
        {
            string directory = TestContent.TempDirectory("loose-maths");
            try
            {
                string path = Path.Combine(directory, "MATHS.BIN");
                File.WriteAllBytes(path, GameplayTables.Generate().ToMathsBin());

                var source = ContentSource.Locate(path);
                Assert.True(source.Ok, source.Problem?.ToString());
                Assert.Equal(ContentSourceKind.LooseMaths, source.Value.Kind);
                Assert.Equal(path, source.Value.MathsBinPath);

                var archive = source.Value.OpenArchive();
                Assert.False(archive.Ok);
                Assert.Equal(ContentError.MissingEntry, archive.Problem.Code);
            }
            finally { Directory.Delete(directory, true); }
        }

        [Fact]
        public void LocateFindsTheRealInstallFolder()
        {
            string directory = TestContent.SourceDirectory();
            if (!Directory.Exists(directory)) return;
            var source = ContentSource.Locate(directory);
            Assert.True(source.Ok, source.Problem?.ToString());
            Assert.Equal(ContentSourceKind.Folder, source.Value.Kind);
            Assert.Equal("SLIPCD.RES", source.Value.ArchiveName);
        }
    }
}
