using System;
using System.Collections.Generic;
using System.IO;
using Slipstream.Content;
using Slipstream.Sim;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The extraction cache, its manifest and the store (docs/content-pipeline.md, section 4).  The
    /// cache root is a temporary directory supplied to the constructor, so these tests never touch
    /// the machine's real cache.
    /// </summary>
    public class CacheTests
    {
        sealed class Recorder : IProgress<ContentProgress>
        {
            public readonly List<ContentProgress> Reports = new List<ContentProgress>();
            public void Report(ContentProgress value) => Reports.Add(value);
        }

        [Fact]
        public void ExtractsThenDoesNothingOnTheSecondRun()
        {
            string archivePath = TestContent.Archive();
            if (TestContent.Skipped(archivePath)) return;

            string cacheRoot = TestContent.TempDirectory("cache");
            try
            {
                var source = ContentSource.Locate(archivePath);
                Assert.True(source.Ok, source.Problem?.ToString());
                Assert.Equal(ContentSourceKind.ArchiveFile, source.Value.Kind);

                var progress = new Recorder();
                var cache = new ContentCache(source.Value, cacheRoot);
                var first = cache.Extract(progress);
                Assert.True(first.Ok, first.Problem?.ToString());
                Assert.Equal(ContentCacheStatus.Created, first.Value.Status);
                Assert.True(progress.Reports.Count > ContentRequirements.V1TierA.Count);
                Assert.Contains(progress.Reports, p => p.Stage == "extract" && p.Entry == "MATHS.BIN");

                var manifest = first.Value.Manifest;
                Assert.Equal(ContentFormats.ReadersVersion, manifest.ReaderVersion);
                Assert.Equal(2448, manifest.Entries.Count);
                Assert.Equal(archivePath, manifest.SourcePath);
                Assert.Equal(58778788L, manifest.ArchiveBytes);
                Assert.Equal(61 + 30, manifest.Extracted.Count);   // Tier A plus ten PREV and twenty INT/IN1 .ANN files
                Assert.Equal(64, manifest.ArchiveSha256.Length);

                string entriesDirectory = Path.Combine(Path.GetDirectoryName(first.Value.ManifestPath),
                                                       ContentPaths.EntriesFolder);
                foreach (var file in manifest.Extracted)
                {
                    string path = Path.Combine(entriesDirectory, file.FileName);
                    Assert.True(File.Exists(path), "missing extracted file " + path);
                    byte[] bytes = File.ReadAllBytes(path);
                    Assert.Equal(file.Size, bytes.LongLength);
                    Assert.Equal(file.Sha256, ContentCache.Sha256Hex(bytes));
                }

                string maths = Path.Combine(entriesDirectory, "MATHS.BIN");
                Assert.Equal(GameplayTables.Generate().ToMathsBin(), File.ReadAllBytes(maths));

                string manifestText = File.ReadAllText(first.Value.ManifestPath);
                DateTime stamp = File.GetLastWriteTimeUtc(first.Value.ManifestPath);

                var second = new ContentCache(source.Value, cacheRoot).Extract();
                Assert.True(second.Ok, second.Problem?.ToString());
                Assert.Equal(ContentCacheStatus.AlreadyCurrent, second.Value.Status);
                Assert.Equal(first.Value.ManifestPath, second.Value.ManifestPath);
                Assert.Equal(manifestText, File.ReadAllText(first.Value.ManifestPath));
                Assert.Equal(stamp, File.GetLastWriteTimeUtc(first.Value.ManifestPath));
            }
            finally { Directory.Delete(cacheRoot, true); }
        }

        [Fact]
        public async System.Threading.Tasks.Task CachedEntriesAreReadThroughTheStore()
        {
            string archivePath = TestContent.Archive();
            if (TestContent.Skipped(archivePath)) return;

            string cacheRoot = TestContent.TempDirectory("store");
            try
            {
                var source = ContentSource.Locate(archivePath).Value;
                var cache = new ContentCache(source, cacheRoot);
                using (var store = ContentStore.Open(cache).Value)
                {
                    Assert.Equal(2448, store.Registry.Count);

                    var maths = store.Read(ContentRequirements.MathsBin);
                    Assert.True(maths.Ok, maths.Problem?.ToString());
                    Assert.Equal(GameplayTables.FileBytes, maths.Value.Length);
                    Assert.NotNull(store.ExtractedPath(ContentRequirements.MathsBin));

                    // an entry the cache did not extract is served from the archive
                    var refinery = ContentId.FromEntry("REFINERY", ".SMP");
                    Assert.Null(store.ExtractedPath(refinery));
                    var bytes = store.Read(refinery);
                    Assert.True(bytes.Ok, bytes.Problem?.ToString());
                    Assert.Equal(0x1A6E8, bytes.Value.Length);

                    var asynchronous = await store.ReadAsync(refinery);
                    Assert.True(asynchronous.Ok);
                    Assert.Equal(bytes.Value, asynchronous.Value);

                    Assert.False(store.Read(ContentId.FromEntry("NOPE", ".TRD")).Ok);
                }
            }
            finally { Directory.Delete(cacheRoot, true); }
        }

        [Fact]
        public void MissingRequiredEntryIsNamed()
        {
            string directory = TestContent.TempDirectory("missing-entry");
            string cacheRoot = TestContent.TempDirectory("missing-entry-cache");
            try
            {
                string archivePath = Path.Combine(directory, "SLIPCD.RES");
                File.WriteAllBytes(archivePath,
                    SyntheticContent.Archive(new SyntheticContent.Entry("TEST", ".TRD", new byte[4])));

                var cache = new ContentCache(ContentSource.Locate(archivePath).Value, cacheRoot);
                var result = cache.Extract();
                Assert.False(result.Ok);
                Assert.Equal(ContentError.MissingEntry, result.Problem.Code);
                Assert.Contains("MATHS.BIN", result.Problem.Message);
                Assert.Empty(Directory.GetDirectories(cacheRoot));
            }
            finally
            {
                Directory.Delete(directory, true);
                Directory.Delete(cacheRoot, true);
            }
        }

        [Fact]
        public void ATruncatedEntryIsRepaired()
        {
            string archivePath = TestContent.Archive();
            if (TestContent.Skipped(archivePath)) return;

            string cacheRoot = TestContent.TempDirectory("repair");
            try
            {
                var source = ContentSource.Locate(archivePath).Value;
                var first = new ContentCache(source, cacheRoot).Extract();
                Assert.True(first.Ok, first.Problem?.ToString());

                string victim = Path.Combine(Path.GetDirectoryName(first.Value.ManifestPath),
                                             ContentPaths.EntriesFolder, "NORWAY.TRD");
                var bytes = File.ReadAllBytes(victim);
                File.WriteAllBytes(victim, new ArraySegment<byte>(bytes, 0, bytes.Length / 2).ToArray());

                var second = new ContentCache(source, cacheRoot).Extract();
                Assert.True(second.Ok, second.Problem?.ToString());
                Assert.Equal(ContentCacheStatus.Repaired, second.Value.Status);
                Assert.Equal(bytes, File.ReadAllBytes(victim));
            }
            finally { Directory.Delete(cacheRoot, true); }
        }

        [Fact]
        public void ALooseMathsBinIsCachedAsItsOwnSource()
        {
            string directory = TestContent.TempDirectory("loose");
            string cacheRoot = TestContent.TempDirectory("loose-cache");
            try
            {
                byte[] maths = GameplayTables.Generate().ToMathsBin();
                string path = Path.Combine(directory, "MATHS.BIN");
                File.WriteAllBytes(path, maths);

                var cache = new ContentCache(ContentSource.Locate(path).Value, cacheRoot);
                var result = cache.Extract(required: new[] { ContentRequirements.MathsBin });
                Assert.True(result.Ok, result.Problem?.ToString());
                Assert.Equal(ContentCacheStatus.Created, result.Value.Status);
                Assert.Single(result.Value.Manifest.Entries);
                Assert.Single(cache.Registry.Ids);

                using (var store = ContentStore.Open(cache, null, new[] { ContentRequirements.MathsBin }).Value)
                    Assert.Equal(maths, store.Read(ContentRequirements.MathsBin).Value);

                var again = new ContentCache(ContentSource.Locate(path).Value, cacheRoot)
                    .Extract(required: new[] { ContentRequirements.MathsBin });
                Assert.Equal(ContentCacheStatus.AlreadyCurrent, again.Value.Status);
            }
            finally
            {
                Directory.Delete(directory, true);
                Directory.Delete(cacheRoot, true);
            }
        }

        [Fact]
        public void ALooseMathsBinCannotSatisfyAnotherEntry()
        {
            string directory = TestContent.TempDirectory("loose-partial");
            string cacheRoot = TestContent.TempDirectory("loose-partial-cache");
            try
            {
                string path = Path.Combine(directory, "MATHS.BIN");
                File.WriteAllBytes(path, GameplayTables.Generate().ToMathsBin());
                var cache = new ContentCache(ContentSource.Locate(path).Value, cacheRoot);
                var result = cache.Extract();   // the full Tier A list
                Assert.False(result.Ok);
                Assert.Equal(ContentError.MissingEntry, result.Problem.Code);
                Assert.Contains("SLIPCD.RES", result.Problem.Message);
            }
            finally
            {
                Directory.Delete(directory, true);
                Directory.Delete(cacheRoot, true);
            }
        }

        [Fact]
        public void ManifestRoundTrips()
        {
            var manifest = new ContentManifest
            {
                ReaderVersion = 1,
                SourceKind = "folder",
                SourcePath = @"C:\Games\Slipstream 5000\SLIPCD.RES",
                ArchiveName = "SLIPCD.RES",
                ArchiveBytes = 58778788,
                ArchiveSha256 = new string('a', 64),
            };
            manifest.Entries.Add(new ManifestEntry(0, ContentId.FromEntry("REFINERY", ".SMP"), "REFINERY", ".SMP",
                                                   0, 0x1A6E8));
            manifest.Entries.Add(new ManifestEntry(1, ContentId.FromEntry("CAN", ".TRD"), "CAN", ".TRD",
                                                   0x1C5469, 0x2E66));
            manifest.Extracted.Add(new ManifestFile("CAN.TRD", 0x2E66, new string('b', 64)));

            var parsed = ContentManifest.Parse(manifest.Serialize(), "roundtrip");
            Assert.True(parsed.Ok, parsed.Problem?.ToString());
            Assert.Equal(manifest.SourcePath, parsed.Value.SourcePath);
            Assert.Equal(2, parsed.Value.Entries.Count);
            Assert.Equal(ContentId.FromEntry("CAN", ".TRD"), parsed.Value.Entries[1].Id);
            Assert.Equal(0x1C5469, parsed.Value.Entries[1].Offset);
            Assert.Equal(0x2E66, parsed.Value.Entries[1].Size);
            Assert.Single(parsed.Value.Extracted);

            Assert.Equal(ContentError.ManifestCorrupt, ContentManifest.Parse("nonsense 1\n", "bad").Problem.Code);
            Assert.Equal(ContentError.ManifestCorrupt,
                ContentManifest.Parse("slipstream-content 99\n", "bad").Problem.Code);
        }

        [Fact]
        public void CacheRootDefaultsOutsideTheRepository()
        {
            string root = ContentPaths.DefaultRoot();
            Assert.False(string.IsNullOrEmpty(root));
            Assert.DoesNotContain(Path.Combine("Slipstream 5000", "Assets"), root);
            Assert.False(root.StartsWith(TestContent.RepoRoot() + Path.DirectorySeparatorChar,
                                         StringComparison.OrdinalIgnoreCase));
        }
    }
}
