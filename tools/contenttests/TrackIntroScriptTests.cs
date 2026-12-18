using System.Linq;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The Championship track-introduction scripts (docs/formats/ann.md, track-intro.md): the twenty
    /// nnnINT / nnnIN1 entries, their five record kinds, the embedded face-animation streams and the
    /// cross-check that every tag is a key of the screen's own .ST table.
    /// </summary>
    public class TrackIntroScriptTests
    {
        // The archive names of the ten tracks in game-id order, and the prefix of their intro scripts.
        static readonly (string Archive, string Stem)[] Tracks =
        {
            ("CHICAGO", "CHI"), ("HAWAII", "HAW"), ("TOKYO", "TOK"), ("NORWAY", "NOR"),
            ("CAVE", "CAV"), ("CAN", "COL"), ("AMAZON", "AMA"), ("LONDON", "LON"),
            ("EGYPT", "EGY"), ("NEWYORK", "NYC"),
        };

        static TrackIntroScript Entry(string stem, string suffix)
        {
            string path = TestContent.Archive();
            Assert.False(TestContent.Skipped(path), "the archive is missing");
            byte[] bytes = TestContent.ReadEntry(path, stem + suffix, ".ANN");
            var parsed = TrackIntroScript.Parse(bytes, stem + suffix + ".ANN");
            Assert.True(parsed.Ok, parsed.Problem?.ToString());
            return parsed.Value;
        }

        [Fact]
        public void EveryIntroScriptTilesAndEndsOnTheVoiceWait()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            int checkedFiles = 0;
            foreach (var (archive, stem) in Tracks)
            {
                foreach (string suffix in new[] { "INT", "IN1" })
                {
                    byte[] bytes = TestContent.ReadEntry(path, stem + suffix, ".ANN");
                    var parsed = TrackIntroScript.Parse(bytes, archive + suffix);
                    Assert.True(parsed.Ok, archive + suffix + ": " + parsed.Problem);
                    var script = parsed.Value;

                    Assert.Equal(stem + suffix, script.Screen);
                    Assert.InRange(script.FaceSet, 0, 1);
                    Assert.Equal(0, script.Unknown0C);
                    Assert.Equal(3, script.Steps.Last().Kind);

                    int covered = TrackIntroScript.HeaderBytes + script.Steps.Sum(s => StepSize(s));
                    Assert.Equal(bytes.Length, covered);
                    Assert.Contains(script.Steps, s => s.Kind == 4);

                    foreach (var step in script.Steps.Where(s => s.Kind == 4))
                    {
                        var face = FaceAnimScript.Parse(bytes, step.FaceOffset, step.FaceLength,
                                                        archive + suffix + " face");
                        Assert.True(face.Ok, face.Problem?.ToString());
                        Assert.True(face.Value.Count > 10, archive + suffix + " has " + face.Value.Count +
                                    " face commands");
                        Assert.Equal(5, face.Value.Last().Op);
                    }

                    // the screen's own string table carries every tag the script names
                    var table = StringTableFile.Parse(TestContent.ReadEntry(path, script.Screen, ".ST0"),
                                                      script.Screen + ".ST0");
                    Assert.True(table.Ok, script.Screen + ".ST0: " + table.Problem);
                    foreach (string tag in script.Tags)
                        Assert.True(table.Value.TryGet(tag, out _), archive + suffix + ": tag " + tag +
                                    " is not a key of " + script.Screen + ".ST0");
                    checkedFiles++;
                }
            }
            Assert.Equal(20, checkedFiles);
        }

        static int StepSize(TrackIntroStep step) =>
            step.Kind == 1 ? 4 : step.Kind == 2 ? 8 : step.Kind == 3 ? 2 :
            step.Kind == 4 ? 4 + step.FaceLength : 6;

        [Fact]
        public void ChicagoEnglishIsTheRecordedScript()
        {
            var script = Entry("CHI", "INT");

            Assert.Equal("CHIINT", script.Screen);
            Assert.Equal(0, script.FaceSet);
            Assert.Equal(new[] { 1, 2, 4, 1, 5, 1, 5, 1, 5, 1, 3 },
                         script.Steps.Select(s => s.Kind).ToArray());
            Assert.Equal(500, script.Steps[0].WaitMs);
            Assert.Equal("EC01", script.Steps[1].Tag);
            Assert.Equal(3674, script.Steps[2].FaceLength);
            Assert.Equal(7500, script.Steps[3].WaitMs);
            Assert.Equal("EC1a", script.Steps[4].Tag);
            Assert.Equal("EC1b", script.Steps[6].Tag);
            Assert.Equal("EC1c", script.Steps[8].Tag);
            Assert.Equal(9000, script.Steps[9].WaitMs);
            Assert.Equal(new[] { "EC01", "EC1a", "EC1b", "EC1c" }, script.Tags.ToArray());
        }

        [Fact]
        public void ChicagoFaceAnimationOpensOnTheIdlePoseAndEndsOnStop()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;
            byte[] bytes = TestContent.ReadEntry(path, "CHIINT", ".ANN");
            var script = TrackIntroScript.Parse(bytes, "chicago").Value;
            var faceStep = script.Steps.First(s => s.Kind == 4);
            var face = FaceAnimScript.Parse(bytes, faceStep.FaceOffset, faceStep.FaceLength, "chicago face");
            Assert.True(face.Ok, face.Problem?.ToString());

            var c = face.Value;
            Assert.Equal(0, c[0].Offset);
            Assert.Equal(8, c[0].Op);                 // wait until elapsed >= 0
            Assert.Equal(0, c[0].A);
            Assert.Equal(6, c[1].Op);                 // mouth frame 11
            Assert.Equal(0, c[1].A);
            Assert.Equal(11, c[1].B);
            Assert.Equal(6, c[2].Op);                 // eyes frame 7
            Assert.Equal(1, c[2].A);
            Assert.Equal(7, c[2].B);
            Assert.Equal(6, c[3].Op);                 // lids 0
            Assert.Equal(2, c[3].A);
            Assert.Equal(0, c[3].B);
            Assert.Equal(6, c[4].Op);                 // brows 0
            Assert.Equal(3, c[4].A);
            Assert.Equal(0, c[4].B);
            Assert.Equal(8, c[5].Op);                 // then wait 120 ms
            Assert.Equal(120, c[5].A);
        }

        [Fact]
        public void AMalformedOrTruncatedIntroScriptIsRejectedByName()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;
            byte[] bytes = TestContent.ReadEntry(path, "CHIINT", ".ANN");

            var unknown = (byte[])bytes.Clone();
            unknown[TrackIntroScript.HeaderBytes] = 9;
            var bad = TrackIntroScript.Parse(unknown, "kind9");
            Assert.False(bad.Ok);
            Assert.Equal(ContentError.BadFormat, bad.Problem.Code);

            // a face record whose length runs past the end of the entry
            var cut = (byte[])bytes.Clone();
            var faceStep = TrackIntroScript.Parse(bytes, "good").Value.Steps.First(s => s.Kind == 4);
            cut[faceStep.Offset + 2] = 0xff;
            cut[faceStep.Offset + 3] = 0x0f;
            var truncated = TrackIntroScript.Parse(cut, "cutface");
            Assert.False(truncated.Ok);
            Assert.Equal(ContentError.SizeMismatch, truncated.Problem.Code);

            // the face stream must tile exactly too
            var face = FaceAnimScript.Parse(new byte[] { 5, 0, 6, 0, 0, 0, 0 }, 0, 7, "cutface");
            Assert.False(face.Ok);
            Assert.Equal(ContentError.SizeMismatch, face.Problem.Code);
        }
    }
}
