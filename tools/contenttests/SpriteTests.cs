using System;
using System.Collections.Generic;
using System.IO;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The `.SPR` decode (docs/formats/spr.md).  The structural proof is the file's own arithmetic: in
    /// 828 of the 886 entries the length is exactly 16 + width*height, and the other 58 carry a palette
    /// block whose `u16 count` accounts for every remaining byte (748 or 559).  The state proof is the
    /// framebuffer: at poll 1 000 000 of the reference harness the mode 13h screen is byte-for-byte
    /// GREMLOGO.SPR's pixel block.
    /// </summary>
    public class SpriteTests
    {
        static string Archive() => TestContent.Archive();

        static byte[] Sprite(string name)
        {
            string archive = Archive();
            return archive == null ? null : TestContent.ReadEntry(archive, name, ".SPR");
        }

        /// <summary>The mode 13h page dumped after the logo is on screen; see tools/README.md.</summary>
        static string FrameDumpPath()
        {
            string path = Environment.GetEnvironmentVariable("SLIP_SPR_FRAME");
            if (string.IsNullOrEmpty(path))
                path = Path.Combine(TestContent.RepoRoot(), "build32", "gremlogo_frame.bin");
            return File.Exists(path) ? path : null;
        }

        [Fact]
        public void GremlogoHasTheMeasuredShape()
        {
            byte[] bytes = Sprite("GREMLOGO");
            if (bytes == null) { TestContent.Skipped(Archive()); return; }

            var sprite = SpriteFile.Parse(bytes, "GREMLOGO.SPR");
            Assert.True(sprite.Ok, sprite.Problem?.ToString());
            Assert.Equal(320, sprite.Value.Width);
            Assert.Equal(200, sprite.Value.Height);
            Assert.Equal(64000, sprite.Value.PixelBytes);
            Assert.Equal(SpriteFile.HeaderBytes + 64000 + 748, bytes.Length);
            Assert.NotNull(sprite.Value.Palette);
            Assert.Equal(248, sprite.Value.Palette.Count);
            Assert.Equal(0, sprite.Value.Palette.FirstIndex);
        }

        /// <summary>
        /// Every entry in the archive obeys the same arithmetic.  This is what rules out RLE: a
        /// compressed stream could not fill `16 + w*h` exactly 828 times and `+ 4 + count*3` 58 times.
        /// </summary>
        [Fact]
        public void EverySpriteIsAnUncompressedIndexedBitmap()
        {
            string archivePath = Archive();
            if (TestContent.Skipped(archivePath)) return;

            int noPalette = 0, withPalette = 0;
            var counts = new HashSet<int>();
            using (var archive = ResArchive.Open(archivePath).Value)
            {
                int sprites = 0;
                foreach (var entry in archive.Entries)
                {
                    if (!string.Equals(entry.Extension, ".SPR", StringComparison.OrdinalIgnoreCase)) continue;
                    sprites++;

                    var read = archive.Read(entry.Id);
                    Assert.True(read.Ok, entry.FileName + ": " + read.Problem);

                    var parsed = SpriteFile.Parse(read.Value, entry.FileName);
                    Assert.True(parsed.Ok, entry.FileName + ": " + parsed.Problem);

                    var sprite = parsed.Value;
                    Assert.True(sprite.Width > 0 && sprite.Height > 0, entry.FileName);
                    Assert.Equal(SpriteFile.HeaderBytes + sprite.Width * sprite.Height +
                                 (sprite.Palette == null ? 0 : 4 + sprite.Palette.Count * 3),
                                 read.Value.Length);

                    if (sprite.Palette == null) noPalette++;
                    else
                    {
                        withPalette++;
                        counts.Add(sprite.Palette.Count);
                    }
                }

                Assert.Equal(886, sprites);
            }

            Assert.Equal(828, noPalette);
            Assert.Equal(58, withPalette);
            var sizes = new List<int>(counts);
            sizes.Sort();
            Assert.Equal(new[] { 185, 248 }, sizes.ToArray());
        }

        /// <summary>
        /// The blit proof.  `--polls 1000000` ends the run with the Gremlin logo on screen; mode 13h
        /// lives at 0xA0000 in guest RAM, so the dumped page is compared index for index.
        /// </summary>
        [Fact]
        public void TheLogoOnScreenIsTheDecodedPixelBlock()
        {
            string framePath = FrameDumpPath();
            if (framePath == null)
            {
                Console.WriteLine("build32/gremlogo_frame.bin is not present; skipping the framebuffer proof");
                return;
            }

            byte[] bytes = Sprite("GREMLOGO");
            if (bytes == null) { TestContent.Skipped(Archive()); return; }

            var sprite = SpriteFile.Parse(bytes, "GREMLOGO.SPR").Value;
            byte[] frame = File.ReadAllBytes(framePath);
            Assert.Equal(320 * 200, frame.Length);

            int differing = 0;
            for (int i = 0; i < frame.Length; i++)
                if (frame[i] != sprite.Indices[i]) differing++;

            Assert.Equal(0, differing);
        }

        [Fact]
        public void ABrokenSpriteIsRejectedByName()
        {
            byte[] good = Sprite("AMACLD1A");
            if (good == null) { TestContent.Skipped(Archive()); return; }
            Assert.True(SpriteFile.Parse(good, "AMACLD1A.SPR").Ok);

            var shortEntry = SpriteFile.Parse(new byte[8], "short.spr");
            Assert.False(shortEntry.Ok);
            Assert.Equal(ContentError.TooShort, shortEntry.Problem.Code);

            var zeroWidth = (byte[])good.Clone();
            zeroWidth[0] = 0; zeroWidth[1] = 0;
            var zero = SpriteFile.Parse(zeroWidth, "zero.spr");
            Assert.False(zero.Ok);
            Assert.Equal(ContentError.BadHeader, zero.Problem.Code);

            var truncated = new byte[good.Length - 1];
            Array.Copy(good, truncated, truncated.Length);
            var cut = SpriteFile.Parse(truncated, "truncated.spr");
            Assert.False(cut.Ok);
            Assert.Equal(ContentError.SizeMismatch, cut.Problem.Code);

            // the trailing palette's own count must account for the remaining bytes
            var palette = Sprite("BESTBACK");
            var wrongCount = (byte[])palette.Clone();
            int at = SpriteFile.HeaderBytes + 320 * 200;
            wrongCount[at + 2] = 0; wrongCount[at + 3] = 0;
            var bad = SpriteFile.Parse(wrongCount, "badpalette.spr");
            Assert.False(bad.Ok);
            Assert.Equal(ContentError.SizeMismatch, bad.Problem.Code);
        }

        [Theory]
        [InlineData("AMACLD1A", 0x00, 2126, 5187)]
        [InlineData("CONS_TH1", 0x90, 715, 2496)]
        [InlineData("SMKBLK1", 0xFF, 795, 2304)]
        public void TheTransparentIndexIsTheHeaderWord(string name, int index, int transparentPixels, int pixels)
        {
            byte[] bytes = Sprite(name);
            if (bytes == null) { TestContent.Skipped(Archive()); return; }

            var sprite = SpriteFile.Parse(bytes, name + ".SPR").Value;
            Assert.Equal(index, sprite.TransparentIndex);
            Assert.Equal(pixels, sprite.PixelBytes);

            int counted = 0;
            foreach (byte b in sprite.Indices) if (b == index) counted++;
            Assert.Equal(transparentPixels, counted);
        }

        [Fact]
        public void AnOpaqueSpriteHasNoTransparentIndex()
        {
            byte[] bytes = Sprite("GREMLOGO");
            if (bytes == null) { TestContent.Skipped(Archive()); return; }

            var sprite = SpriteFile.Parse(bytes, "GREMLOGO.SPR").Value;
            Assert.Equal(SpriteFile.OpaqueTransparentWord, sprite.TransparentWord);
            Assert.Equal(-1, sprite.TransparentIndex);
        }

        [Fact]
        public void ThePlacementFieldsMatchTheBlitter()
        {
            byte[] gremlogo = Sprite("GREMLOGO");
            byte[] cloud = Sprite("AMACLD1A");
            if (gremlogo == null || cloud == null) { TestContent.Skipped(Archive()); return; }

            var screen = SpriteFile.Parse(gremlogo, "GREMLOGO.SPR").Value;
            Assert.Equal(0, screen.DefaultX);
            Assert.Equal(0, screen.DefaultY);
            Assert.Equal(0xFA10, screen.PaletteOffset);   // 16 + 320*200

            var scenery = SpriteFile.Parse(cloud, "AMACLD1A.SPR").Value;
            Assert.Equal(0, scenery.DefaultX);
            Assert.Equal(178, scenery.DefaultY);
            Assert.Equal(0, scenery.PaletteOffset);       // no embedded palette
        }

        [Fact]
        public void OnlyTheFullScreenSpritesCarryAPalette()
        {
            byte[] withPalette = Sprite("BESTBACK");
            byte[] withoutPalette = Sprite("AMACLD1A");
            if (withPalette == null || withoutPalette == null) { TestContent.Skipped(Archive()); return; }

            var back = SpriteFile.Parse(withPalette, "BESTBACK.SPR").Value;
            Assert.NotNull(back.Palette);
            Assert.Equal(248, back.Palette.Count);

            var cloud = SpriteFile.Parse(withoutPalette, "AMACLD1A.SPR").Value;
            Assert.Null(cloud.Palette);
            Assert.Equal(133, cloud.Width);
            Assert.Equal(39, cloud.Height);

            // an embedded palette needs no fallback, a cloud does
            Assert.NotNull(back.ToRgb(null));
            Assert.Equal(cloud.PixelBytes * 3, cloud.ToRgb(null).Length);
            Assert.Equal(0, cloud.ToRgb(null)[0] + cloud.ToRgb(null)[1] + cloud.ToRgb(null)[2]);
        }
    }
}
