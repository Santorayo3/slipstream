using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Tests
{
    /// <summary>
    /// The content layer through the Editor (docs/content-pipeline.md).  The host suite
    /// (tools/contenttests) carries the exhaustive reader and rejection tests; this one proves the same
    /// code works inside Unity against the user's real files, into a temporary cache root, and that the
    /// registry resolves every entry.
    /// </summary>
    public class ContentPipelineTests
    {
        sealed class Recorder : IProgress<ContentProgress>
        {
            public readonly List<ContentProgress> Reports = new List<ContentProgress>();
            public void Report(ContentProgress value) => Reports.Add(value);
        }

        static string RepositoryRoot => BuildAudit.RepositoryRoot();

        static string Archive()
        {
            string path = Path.Combine(RepositoryRoot, "res", "game", "SLIPCD.RES");
            return File.Exists(path) ? path : null;
        }

        static string TempDirectory(string prefix)
        {
            string path = Path.Combine(Path.GetTempPath(), "slipstream-unity-tests",
                                       prefix + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(path);
            return path;
        }

        [Test]
        public void RegistryResolvesEveryEntryOfTheRealArchive()
        {
            string archive = Archive();
            if (archive == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var opened = ResArchive.Open(archive);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
            using (var res = opened.Value)
            {
                var registry = ContentRegistry.FromArchive(res);
                Assert.AreEqual(2448, registry.Count);
                var guids = new HashSet<Guid>();
                foreach (var id in registry.Ids)
                {
                    ContentEntryInfo entry;
                    Assert.IsTrue(registry.TryGet(id, out entry), "unresolved id " + id);
                    Assert.IsTrue(guids.Add(id.Guid), "duplicate GUID for " + id);
                }
                Assert.IsEmpty(registry.Missing(ContentRequirements.V1TierA));
            }
        }

        [Test]
        public void CacheExtractsTheRealArchiveWithAManifest()
        {
            string archive = Archive();
            if (archive == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            string cacheRoot = TempDirectory("cache");
            try
            {
                var source = ContentSource.Locate(archive);
                Assert.IsTrue(source.Ok, source.Problem?.ToString());

                var progress = new Recorder();
                var cache = new ContentCache(source.Value, cacheRoot);
                var first = cache.Extract(progress);
                Assert.IsTrue(first.Ok, first.Problem?.ToString());
                Assert.AreEqual(ContentCacheStatus.Created, first.Value.Status);
                Assert.IsTrue(File.Exists(first.Value.ManifestPath));
                Assert.AreEqual(2448, first.Value.Manifest.Entries.Count);
                Assert.AreEqual(61 + 9, first.Value.Manifest.Extracted.Count);
                Assert.IsTrue(progress.Reports.Exists(p => p.Stage == "extract" && p.Entry == "MATHS.BIN"));

                string mathsPath = Path.Combine(first.Value.Directory, ContentPaths.EntriesFolder, "MATHS.BIN");
                byte[] maths = File.ReadAllBytes(mathsPath);
                Assert.AreEqual(GameplayTables.Generate().ToMathsBin(), maths);
                GameplayTables tables;
                string error;
                Assert.IsTrue(GameplayTables.TryFromMathsBin(maths, out tables, out error), error);

                var second = new ContentCache(source.Value, cacheRoot).Extract();
                Assert.IsTrue(second.Ok, second.Problem?.ToString());
                Assert.AreEqual(ContentCacheStatus.AlreadyCurrent, second.Value.Status);
            }
            finally { Directory.Delete(cacheRoot, true); }
        }

        [Test]
        public void MissingEntryFailsWithItsName()
        {
            string directory = TempDirectory("missing");
            string cacheRoot = TempDirectory("missing-cache");
            try
            {
                // the smallest real archive has only two .FNT entries and no MATHS.BIN
                string small = Path.Combine(RepositoryRoot, "res", "game", "SLIPMIN.RES");
                if (!File.Exists(small)) Assert.Ignore("res/game/SLIPMIN.RES is not present");
                File.Copy(small, Path.Combine(directory, "SLIPCD.RES"));

                var cache = new ContentCache(
                    ContentSource.Locate(Path.Combine(directory, "SLIPCD.RES")).Value, cacheRoot);
                var result = cache.Extract();
                Assert.IsFalse(result.Ok);
                Assert.AreEqual(ContentError.MissingEntry, result.Problem.Code);
                StringAssert.Contains("MATHS.BIN", result.Problem.Message);
            }
            finally
            {
                Directory.Delete(directory, true);
                Directory.Delete(cacheRoot, true);
            }
        }

        [Test]
        public void TrackReadersReproduceTheRecordedWalk()
        {
            string archive = Archive();
            if (archive == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var opened = ResArchive.Open(archive);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
            using (var res = opened.Value)
            {
                var trd = res.Read(ContentId.FromEntry("NORWAY", ".TRD"));
                Assert.IsTrue(trd.Ok, trd.Problem?.ToString());
                var graph = TrackSlotGraph.Parse(trd.Value);
                Assert.IsTrue(graph.Ok, graph.Problem?.ToString());
                var route = graph.Value.WalkRoute();
                Assert.AreEqual(59, route.Slots.Count);
                Assert.IsTrue(route.Closed);
                StringAssert.StartsWith("067a,1f1e,1efc,1e3c,1e5e", route.ToHexList());

                var trc = res.Read(ContentId.FromEntry("NORWAY", ".TRC"));
                var boxes = TrackBoxTable.Parse(trc.Value);
                Assert.IsTrue(boxes.Ok, boxes.Problem?.ToString());
                Assert.AreEqual(0x8E25, boxes.Value.BoxPoolEnd);
                Assert.IsTrue(graph.Value.Validate(trc.Value.Length).Ok);
            }
        }

        [Test]
        public void CacheRootIsOutsideTheRepository()
        {
            string root = ContentPaths.DefaultRoot();
            Assert.IsFalse(root.StartsWith(RepositoryRoot + Path.DirectorySeparatorChar,
                                           StringComparison.OrdinalIgnoreCase));
        }
    }
}
