using System;
using System.IO;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The .PAL decoder (docs/formats/pal.md).  The structural facts are measured on all ten tracks;
    /// the decisive proof is the comparison with the game's own palette buffer, dumped from a running
    /// race with
    ///
    ///   SLIP_PRESS=400000:1c:100000,600000:39:100000,800000:1c:100000
    ///   build32\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000 --dump-mem 2b2b4:900:palette.bin
    ///
    /// (three 0x300-byte palette buffers at 0x2B2B4, 0x2B5B4 and 0x2B8B4).  The test uses
    /// SLIP_PALETTE_DUMP or build32\palette_50m.bin when either exists.
    /// </summary>
    public class PaletteTests
    {
        static byte[] TrackPalette(string track)
        {
            string archive = TestContent.Archive();
            if (archive == null) return null;
            return TestContent.ReadEntry(archive, track, ".PAL");
        }

        [Fact]
        public void EveryTrackPaletteHasTheMeasuredShape()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            foreach (string track in ContentRequirements.TrackNames)
            {
                byte[] bytes = TestContent.ReadEntry(archive, track, ".PAL");
                Assert.Equal(PaletteFile.TrackPaletteBytes, bytes.Length);

                var palette = PaletteFile.ParseTrackPalette(bytes, track + ".PAL");
                Assert.True(palette.Ok, palette.Problem?.ToString());
                Assert.Equal(0, palette.Value.FirstIndex);
                Assert.Equal(248, palette.Value.Count);
                Assert.Equal(744, palette.Value.Bytes);

                foreach (byte value in palette.Value.Rgb)
                    Assert.True(value <= 0x3F, track + ": value 0x" + value.ToString("x2") + " is not 6-bit");
            }
        }

        [Fact]
        public void PaletteMatchesTheReferenceDump()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            string dumpPath = Environment.GetEnvironmentVariable("SLIP_PALETTE_DUMP");
            if (string.IsNullOrEmpty(dumpPath))
                dumpPath = Path.Combine(TestContent.RepoRoot(), "build32", "palette_50m.bin");
            if (!File.Exists(dumpPath))
            {
                Console.WriteLine(dumpPath + " is absent; the dump half of the palette proof is skipped");
                return;
            }

            byte[] dump = File.ReadAllBytes(dumpPath);
            Assert.True(dump.Length >= 3 * 768, dumpPath + " is " + dump.Length + " bytes, expected three 768-byte buffers");

            var palettes = new string[ContentRequirements.TrackNames.Length];
            for (int i = 0; i < palettes.Length; i++) palettes[i] = ContentRequirements.TrackNames[i];

            bool matched = false;
            for (int buffer = 0; buffer < 3; buffer++)
            {
                int baseOffset = buffer * 768;
                foreach (string track in palettes)
                {
                    byte[] bytes = TestContent.ReadEntry(archive, track, ".PAL");
                    int mismatches = 0;
                    for (int i = 0; i < 744; i++)
                        if (dump[baseOffset + i] != bytes[4 + i]) mismatches++;
                    if (mismatches != 0) continue;

                    matched = true;
                    Console.WriteLine("buffer " + buffer + " at 0x" +
                                      (0x2B2B4 + baseOffset).ToString("x") + " is " + track + ".PAL[4..748]");

                    // the game appends its eight system colours after the file's 248 entries
                    for (int i = 0; i < PaletteFile.SystemTail.Length; i++)
                        Assert.Equal(PaletteFile.SystemTail[i], dump[baseOffset + 744 + i]);
                }
            }
            Assert.True(matched, "no track palette matched any buffer of " + dumpPath);
        }

        [Fact]
        public void DacImageIsTheFileEntriesPlusTheSystemTail()
        {
            var bytes = new byte[PaletteFile.TrackPaletteBytes];
            bytes[2] = 248;                      // count = 248, first = 0
            for (int i = 0; i < 744; i++) bytes[4 + i] = (byte)(i % 64);

            var parsed = PaletteFile.ParseTrackPalette(bytes);
            Assert.True(parsed.Ok, parsed.Problem?.ToString());

            byte[] dac = parsed.Value.ToDacImage();
            Assert.Equal(768, dac.Length);
            for (int i = 0; i < 744; i++) Assert.Equal(bytes[4 + i], dac[i]);
            for (int i = 0; i < 24; i++) Assert.Equal(PaletteFile.SystemTail[i], dac[744 + i]);

            byte[] eightBit = parsed.Value.ToEightBitImage();
            Assert.Equal(768, eightBit.Length);
            Assert.Equal(0, eightBit[0]);
            Assert.Equal(0xFF, eightBit[744 + 23]);       // 0x3f -> 255
        }

        [Fact]
        public void RejectionsAreNamed()
        {
            Assert.Equal(ContentError.TooShort, PaletteFile.Parse(new byte[3], "tiny").Problem.Code);

            var badCount = new byte[748];
            badCount[2] = 0;
            Assert.Equal(ContentError.BadHeader, PaletteFile.Parse(badCount, "count0").Problem.Code);

            var tooMany = new byte[748];
            tooMany[2] = 200;
            tooMany[3] = 1;                     // 456 entries
            Assert.Equal(ContentError.BadHeader, PaletteFile.Parse(tooMany, "toomany").Problem.Code);

            var outOfDac = new byte[8];
            outOfDac[0] = 0xF0;
            outOfDac[2] = 0x20;                 // first 240 + count 32 > 256
            Assert.Equal(ContentError.BadHeader, PaletteFile.Parse(outOfDac, "range").Problem.Code);

            var sizeMismatch = new byte[748];
            sizeMismatch[2] = 100;              // 100 entries need 304 bytes
            Assert.Equal(ContentError.SizeMismatch, PaletteFile.Parse(sizeMismatch, "size").Problem.Code);

            var value = new byte[7];
            value[2] = 1;
            value[6] = 0x40;                    // 7-bit value
            Assert.Equal(ContentError.ValueOutOfRange, PaletteFile.Parse(value, "value").Problem.Code);

            var notATrack = new byte[7];
            notATrack[0] = 8;
            notATrack[2] = 1;
            Assert.Equal(ContentError.BadHeader, PaletteFile.ParseTrackPalette(notATrack, "track").Problem.Code);
        }
    }
}
