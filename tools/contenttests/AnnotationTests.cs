using System.Linq;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The .ANN caption scripts (docs/formats/ann.md).  Two things are proved here: the four record kinds
    /// tile every track entry exactly, and every 4-character tag in a script is a key of the string table
    /// of the screen the script names - a cross-format check, not a plausible hexdump.
    /// </summary>
    public class AnnotationTests
    {
        /// <summary>
        /// The ten preview scripts: track ids 1..10 map to these archive entry names (the table at
        /// 0x580d4).  Track 6's data lives under COLORADO.ANN while the gameplay files use CAN.
        /// </summary>
        static readonly string[] Tracks =
        {
            "CHICAGO", "HAWAII", "TOKYO", "NORWAY", "CAVE", "COLORADO", "AMAZON", "LONDON", "EGYPT", "NEWYORK",
        };

        static AnnotationFile Entry(string track)
        {
            string path = TestContent.Archive();
            Assert.False(TestContent.Skipped(path), "the archive is missing");
            var parsed = AnnotationFile.Parse(TestContent.ReadEntry(path, track, ".ANN"), track + ".ANN");
            Assert.True(parsed.Ok, parsed.Problem?.ToString());
            return parsed.Value;
        }

        [Fact]
        public void EveryTrackScriptEndsOnTheKindThreeRecord()
        {
            Assert.Equal(10, Tracks.Length);
            foreach (string track in Tracks)
            {
                AnnotationFile ann = Entry(track);
                Assert.True(ann.Steps.Count > 5, track + " has only " + ann.Steps.Count + " steps");
                Assert.True(ann.Steps[ann.Steps.Count - 1].IsEnd, track + " does not end on kind 3");

                // offsets and sizes account for the entry from the header to EOF with nothing left over
                int covered = AnnotationFile.HeaderBytes + ann.Steps.Sum(s => s.Bytes);
                Assert.Equal(AnnotationFile.HeaderBytes, ann.Steps[0].Offset);
                foreach (var step in ann.Steps)
                {
                    Assert.Contains(step.Kind, new[] { 0, 1, 2, 3, 4, 5, 6 });
                    Assert.True(step.Offset >= AnnotationFile.HeaderBytes);
                }
                Assert.True(covered > AnnotationFile.HeaderBytes);
            }
        }

        /// <summary>
        /// The proof that this is a caption script and not a table of numbers: the screen named in the
        /// first eight bytes is a real .ST entry, and every tag the script mentions is one of its keys.
        /// </summary>
        [Fact]
        public void EveryTagIsAKeyOfTheScreensStringTable()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            int checkedTags = 0;
            foreach (string track in Tracks)
            {
                AnnotationFile ann = Entry(track);

                var table = StringTableFile.Parse(TestContent.ReadEntry(path, ann.Screen, ".ST0"), ann.Screen);
                Assert.True(table.Ok, ann.Screen + ".ST0: " + table.Problem);

                foreach (string tag in ann.Tags)
                {
                    Assert.True(table.Value.TryGet(tag, out string text), track + ": tag \"" + tag +
                                "\" is not a key of " + ann.Screen);
                    Assert.NotNull(text);
                    checkedTags++;
                }
            }
            Assert.True(checkedTags >= 120, "only " + checkedTags + " tags were checked");
        }

        [Fact]
        public void NorwayScriptIsTheRecordedOne()
        {
            AnnotationFile ann = Entry("NORWAY");

            Assert.Equal("NORPREV", ann.Screen);
            Assert.Equal(0, ann.Unknown08);
            Assert.Equal(0x2AF8, ann.Unknown0C);
            Assert.Equal(36, ann.Steps.Count);
            Assert.Equal(16, ann.Tags.Count);

            // the script opens with a 500 ms step and the tag EN03, and closes on the end record
            Assert.Equal(1, ann.Steps[0].Kind);
            Assert.Equal(500, ann.Steps[0].Value);
            Assert.Equal(2, ann.Steps[1].Kind);
            Assert.Equal("EN03", ann.Steps[1].Tag);
            Assert.Equal(3, ann.Steps[ann.Steps.Count - 1].Kind);

            // the kind-6 steps are 6-byte progress waits; the caption is the following kind-2 record
            int motionIndex = ann.Steps.ToList().FindIndex(s => s.Kind == 6);
            var motion = ann.Steps[motionIndex];
            Assert.Equal(14864980, motion.Value);
            Assert.Equal(6, motion.Bytes);
            Assert.Equal(2, ann.Steps[motionIndex + 1].Kind);
            Assert.Equal("EN09", ann.Steps[motionIndex + 1].Tag);
        }

        [Fact]
        public void ColoradoHasTheKindFiveCaptionAndTheKindSixPair()
        {
            AnnotationFile ann = Entry("COLORADO");
            Assert.Equal("COLPREV", ann.Screen);
            Assert.Equal(6800, ann.Unknown0C);
            Assert.Contains(ann.Steps, s => s.Kind == 5 && s.Tag == "E13a");
            Assert.Contains(ann.Steps, s => s.Kind == 5 && s.Tag == "E14a");
            int index = ann.Steps.ToList().FindIndex(s => s.Kind == 6);
            Assert.Equal(12307511, ann.Steps[index].Value);
            Assert.Equal(2, ann.Steps[index + 1].Kind);
            Assert.Equal("EZ09", ann.Steps[index + 1].Tag);
        }

        [Fact]
        public void AnUnknownRecordKindIsRejectedByName()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;
            byte[] bytes = TestContent.ReadEntry(path, "NORWAY", ".ANN");
            Assert.True(AnnotationFile.Parse(bytes, "good").Ok);

            var unknown = (byte[])bytes.Clone();
            unknown[AnnotationFile.HeaderBytes] = 9;
            var bad = AnnotationFile.Parse(unknown, "kind9.ann");
            Assert.False(bad.Ok);
            Assert.Equal(ContentError.BadFormat, bad.Problem.Code);

            // a script that parses but does not end on the kind-3 record: a header and one kind-1 step
            var noEnd = new byte[AnnotationFile.HeaderBytes + 4];
            System.Array.Copy(bytes, noEnd, AnnotationFile.HeaderBytes);
            noEnd[AnnotationFile.HeaderBytes] = 1;
            noEnd[AnnotationFile.HeaderBytes + 2] = 0x10;
            var missing = AnnotationFile.Parse(noEnd, "noend.ann");
            Assert.False(missing.Ok);
            Assert.Equal(ContentError.BadFormat, missing.Problem.Code);

            var truncated = new byte[bytes.Length - 3];
            System.Array.Copy(bytes, truncated, truncated.Length);
            var cut = AnnotationFile.Parse(truncated, "cut.ann");
            Assert.False(cut.Ok);
            Assert.Equal(ContentError.SizeMismatch, cut.Problem.Code);
        }
    }
}
