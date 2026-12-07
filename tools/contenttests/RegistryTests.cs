using System;
using System.Collections.Generic;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The id registry and the deterministic GUID (docs/content-pipeline.md, section 5).  A scene
    /// stores the id string; this is the proof that the string is unique, stable and resolvable for
    /// every entry in the real archive.
    /// </summary>
    public class RegistryTests
    {
        [Fact]
        public void RegistryResolvesEveryRealEntry()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            using (var archive = ResArchive.Open(path).Value)
            {
                var registry = ContentRegistry.FromArchive(archive);
                Assert.Equal(archive.Count, registry.Count);
                Assert.Equal(2448, registry.Count);

                var guids = new HashSet<Guid>();
                foreach (var id in registry.Ids)
                {
                    ContentEntryInfo entry;
                    Assert.True(registry.TryGet(id, out entry), "unresolved id " + id);
                    Assert.Equal(id, entry.Id);
                    Assert.True(guids.Add(id.Guid), "duplicate GUID for " + id);
                }
                Assert.Equal(2448, guids.Count);

                Assert.Empty(registry.Missing(ContentRequirements.V1TierA));
            }
        }

        [Fact]
        public void IdsAreCanonicalAndGuidsAreDeterministic()
        {
            var id = ContentId.FromEntry("CAN     ", ".TRD");
            Assert.Equal("can.trd", id.Value);
            Assert.Equal("CAN", id.Name);
            Assert.Equal(".TRD", id.Extension);
            Assert.Equal("CAN.TRD", id.FileName);
            Assert.Equal(id.Guid, ContentId.Parse("CAN.TRD").Guid);
            Assert.Equal(id.Guid, ContentId.Parse("can.trd").Guid);
            Assert.NotEqual(Guid.Empty, id.Guid);

            Assert.NotEqual(id.Guid, ContentId.FromEntry("CAN", ".TRC").Guid);
            Assert.True(ContentId.TryParse("maths.bin", out var maths));
            Assert.Equal("MATHS.BIN", maths.FileName);
            Assert.False(ContentId.TryParse("", out _));
        }

        [Fact]
        public void MissingIdsAreReportedByName()
        {
            var registry = ContentRegistry.FromEntries(new[]
            {
                new ContentEntryInfo(ContentId.FromEntry("TEST", ".TRD"), "TEST", ".TRD",
                                     ContentFormats.EntryTypeFile, 0, 4, 0),
            });
            var missing = registry.Missing(ContentRequirements.V1TierA);
            Assert.Equal(ContentRequirements.V1TierA.Count, missing.Count);
            Assert.Contains(ContentRequirements.MathsBin, missing);
            Assert.Empty(registry.Missing(new[] { ContentId.FromEntry("TEST", ".TRD") }));
        }

        [Fact]
        public void DuplicateIdsCannotEnterTheRegistry()
        {
            var entry = new ContentEntryInfo(ContentId.FromEntry("TEST", ".TRD"), "TEST", ".TRD",
                                             ContentFormats.EntryTypeFile, 0, 4, 0);
            Assert.Throws<ArgumentException>(() => ContentRegistry.FromEntries(new[] { entry, entry }));
        }
    }
}
