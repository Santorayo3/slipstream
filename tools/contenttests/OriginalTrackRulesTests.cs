using System;
using System.Collections.Generic;
using System.Linq;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The original's panel material/texture rules as OriginalTrackRules implements them
    /// (docs/track-verifier.md), held against the shipped archive: the LOD slot loader FUN_0001E2F3
    /// and the London walk the verifier's report starts from.
    /// </summary>
    public class OriginalTrackRulesTests
    {
        static ContentRegistry OpenRegistry(string archivePath, out ResArchive archive)
        {
            archive = ResArchive.Open(archivePath).Value;
            return ContentRegistry.FromArchive(archive);
        }

        static void AssertSlots(ContentRegistry registry, string textureName, params string[] expected)
        {
            var slots = OriginalTrackRules.TextureSlots(textureName, registry);
            Assert.Equal(expected, slots.Select(s => s ?? "(none)").ToArray());
        }

        [Fact]
        public void TextureSlotsFollowTheOriginalsLodLoader()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;
            ResArchive archive;
            var registry = OpenRegistry(path, out archive);
            using (archive)
            {
                // FUN_0001E2F3: digit members fill their slot and every higher one; the exact name
                // (prefix without the star) fills whatever is left.
                AssertSlots(registry, "canfl1*.spr", "(none)", "(none)", "CANFL12.SPR", "CANFL13.SPR");
                AssertSlots(registry, "canbkd*.spr", "(none)", "(none)", "CANBKD2.SPR", "CANBKD3.SPR");
                AssertSlots(registry, "nrriv*.spr", "(none)", "(none)", "(none)", "NRRIV3.SPR");
                AssertSlots(registry, "lontry*.spr", "(none)", "(none)", "LONTRY2.SPR", "LONTRY2.SPR");
                AssertSlots(registry, "lontre3*.spr", "LONTRE3.SPR", "LONTRE3.SPR", "LONTRE3.SPR", "LONTRE3.SPR");
                AssertSlots(registry, "rings.SPR", "RINGS.SPR", "RINGS.SPR", "RINGS.SPR", "RINGS.SPR");
                AssertSlots(registry, "lontw4.spr", "(none)", "(none)", "(none)", "(none)");

                var suggestions = OriginalTrackRules.Suggest("lontw4.spr", registry);
                Assert.Contains("LONTW43.SPR", suggestions);
            }
        }

        [Fact]
        public void LondonWalkNamesTheKnownSourceGapsAndFillModes()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;
            ResArchive archive;
            var registry = OpenRegistry(path, out archive);
            using (archive)
            {
                var binding = OriginalTrackRules.Evaluate(
                    TestContent.ReadEntry(path, "LONDON", ".TRD"),
                    TestContent.ReadEntry(path, "LONDON", ".TRC"),
                    TestContent.ReadEntry(path, "LONDON", ".MAT"),
                    registry, "LONDON");

                Assert.Empty(binding.Problems);
                Assert.Equal(1161, binding.Panels.Count);
                var drawn = binding.Panels.Where(p => p.Path != OriginalPanelPath.Skipped).ToList();
                Assert.Equal(948, drawn.Count);

                var m28 = binding.Materials[28];
                Assert.Equal("lontw4.spr", m28.TextureName);
                Assert.True(m28.MissingFromArchive);
                Assert.Contains("LONTW43.SPR", m28.Suggestions);
                var m29 = binding.Materials[29];
                Assert.Equal("lontw3.spr", m29.TextureName);
                Assert.True(m29.MissingFromArchive);
                Assert.Contains("LONTW32.SPR", m29.Suggestions);

                var modes = drawn.Where(p => p.Path == OriginalPanelPath.Mode)
                                 .GroupBy(p => p.Mode).ToDictionary(g => g.Key, g => g.Count());
                Assert.Equal(25, modes[0x90]);
                Assert.Equal(17, modes[0x91]);
                Assert.Equal(1, modes[0x92]);
                Assert.Equal(4, modes[0x93]);
                Assert.All(drawn.Where(p => p.Mode == 0x90 && p.Path == OriginalPanelPath.Mode),
                           p => Assert.Equal(39, p.MaterialIndex));
                Assert.All(drawn.Where(p => p.Mode >= 0x91 && p.Mode <= 0x93 && p.Path == OriginalPanelPath.Mode),
                           p => Assert.Equal(33, p.MaterialIndex));

                var dummy = drawn.Where(p => p.MaterialIndex == 0).ToList();
                Assert.Single(dummy);
                Assert.Equal(OriginalPanelPath.FlatFill, dummy[0].Path);

                // material 45 "ground" has shift 2: every flat panel of it is the procedural noise fill
                // FUN_000312D4 (fill mode 4) with mask (1 << 2) - 1 = 3; TrackFloor1 (shift 0) is not
                Assert.Equal(2, binding.Materials[45].Shift);
                var ground = drawn.Where(p => p.MaterialIndex == 45).ToList();
                Assert.Equal(12, ground.Count);
                Assert.All(ground, p => Assert.Equal(3, p.NoiseMask));
                Assert.Equal(0, binding.Materials[39].Shift);
                Assert.All(drawn.Where(p => p.MaterialIndex == 39 && p.Path == OriginalPanelPath.FlatFill),
                           p => Assert.Equal(0, p.NoiseMask));

                var textured = drawn.Where(p => p.Path == OriginalPanelPath.Texture).ToList();
                Assert.NotEmpty(textured);
                Assert.All(textured, p => Assert.False(string.IsNullOrEmpty(p.TextureId)));
                // a flat panel of a textured record is not on the texture path (bit 15 clear)
                Assert.Contains(drawn, p => p.Path == OriginalPanelPath.FlatFill && p.TextureName.Length != 0);
            }
        }
    }
}
