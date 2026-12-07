using System;
using System.Collections.Generic;
using System.Text;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The `.FNT` decode (docs/formats/fnt.md).  The proof is the blitter, not a picture: the routine at
    /// 0x32a14 reads the cell width at +4, the rows at +6, the character range at +8/+9, the table
    /// offset at +0x0A and a { u16 record offset; u16 advance } pair per character, then copies the
    /// non-zero bytes of height*width consecutive bytes.  A `GUEST_WATCH_READ` over the menu font while
    /// the main menu is up logs exactly the record offsets this reader predicts, in the order of the
    /// string "One Player" - that sequence is pinned below.
    /// </summary>
    public class FontTests
    {
        static string Archive() => TestContent.Archive();

        static byte[] Font(string name)
        {
            string archive = Archive();
            return archive == null ? null : TestContent.ReadEntry(archive, name, ".FNT");
        }

        static FontFile Parse(string name)
        {
            var parsed = FontFile.Parse(Font(name), name + ".FNT");
            Assert.True(parsed.Ok, parsed.Problem?.ToString());
            return parsed.Value;
        }

        [Fact]
        public void EveryFontObeysTheHeaderArithmetic()
        {
            string archivePath = Archive();
            if (TestContent.Skipped(archivePath)) return;

            var sizes = new Dictionary<string, string>(StringComparer.Ordinal);
            using (var archive = ResArchive.Open(archivePath).Value)
            {
                foreach (var entry in archive.Entries)
                {
                    if (!string.Equals(entry.Extension, ".FNT", StringComparison.OrdinalIgnoreCase)) continue;

                    var read = archive.Read(entry.Id);
                    Assert.True(read.Ok, entry.FileName + ": " + read.Problem);

                    var parsed = FontFile.Parse(read.Value, entry.FileName);
                    Assert.True(parsed.Ok, entry.FileName + ": " + parsed.Problem);

                    var font = parsed.Value;
                    // the table plus one cell per character, and nothing left over
                    Assert.Equal(0x0E, read.Value[0x0A] | (read.Value[0x0B] << 8));
                    Assert.Equal(0, read.Value[0x0C] | (read.Value[0x0D] << 8));
                    Assert.Equal(font.Count, font.LastChar - font.FirstChar + 1);
                    foreach (char c in new[] { (char)font.FirstChar, (char)font.LastChar })
                        Assert.Equal(font.GlyphBytes, font.Glyph(c).Length);

                    sizes[entry.FileName] = font.Width + "x" + font.Height + " " + font.FirstChar + ".." + font.LastChar;
                }
            }

            Assert.Equal(18, sizes.Count);
            Assert.Equal("18x13 32..154", sizes["MENUFONT.FNT"]);
            Assert.Equal("7x8 24..154", sizes["SMALL.FNT"]);
            Assert.Equal("23x7 32..122", sizes["TIME.FNT"]);
            Assert.Equal("30x15 48..59", sizes["SPD.FNT"]);
            Assert.Equal("6x6 32..122", sizes["SMALLEST.FNT"]);
        }

        /// <summary>
        /// The blit proof.  With the main menu up the harness logs one run of consecutive glyph reads per
        /// character, each exactly <c>width*height</c> = 234 bytes long (MENUFONT is 13x18) and starting at
        /// the offset this reader reports.  The sequence is the main menu's first entry, "One Player".
        /// </summary>
        [Fact]
        public void TheMenuFontBlitsOnePlayerFromTheMeasuredOffsets()
        {
            byte[] bytes = Font("MENUFONT");
            if (bytes == null) { TestContent.Skipped(Archive()); return; }

            var font = FontFile.Parse(bytes, "MENUFONT.FNT").Value;
            const string text = "One Player";

            var offsets = new List<int>();
            var advances = new List<int>();
            foreach (char c in text)
            {
                Assert.True(font.Contains(c), "the font does not cover '" + c + "'");
                offsets.Add(font.GlyphOffset(c));
                advances.Add(font.Advance(c));
            }

            Assert.Equal(new[]
            {
                0x2CF0, 0x4946, 0x410C, 0x01FA, 0x2DDA, 0x4772, 0x3D64, 0x5354, 0x410C, 0x4CEE,
            }, offsets.ToArray());
            Assert.Equal(new[] { 11, 10, 9, 7, 12, 5, 9, 10, 9, 8 }, advances.ToArray());
            Assert.Equal(90, font.Measure(text));
            Assert.Equal(234, font.Glyph('O').Length);
        }

        /// <summary>
        /// The packing itself: rows of <c>width</c> palette indices, top row first.  Read any other way -
        /// column-major, bit-per-pixel, mirrored - these letters stop being letters.
        /// </summary>
        [Fact]
        public void TheGlyphsAreRowMajorIndexedCells()
        {
            byte[] bytes = Font("SMALL");
            if (bytes == null) { TestContent.Skipped(Archive()); return; }

            var font = FontFile.Parse(bytes, "SMALL.FNT").Value;
            Assert.Equal(7, font.Width);
            Assert.Equal(8, font.Height);

            var expected = new[]
            {
                ".......",
                ".###...",
                "#...#..",
                "#####..",
                "#...#..",
                "#...#..",
                "#...#..",
                ".......",
            };
            Assert.Equal(expected, Art(font, 'A'));
            Assert.Equal(6, font.Advance('A'));

            // a glyph's ink is its non-zero bytes; SMALL uses one index, the shaded fonts several
            Assert.Equal(new byte[] { 0xFE }, InkValues(font, 'A'));
            var shade = FontFile.Parse(Font("SHADE"), "SHADE.FNT").Value;
            Assert.True(InkValues(shade, 'A').Length > 1);
        }

        [Fact]
        public void ABrokenFontIsRejectedByName()
        {
            byte[] good = Font("SMALL");
            if (good == null) { TestContent.Skipped(Archive()); return; }
            Assert.True(FontFile.Parse(good, "SMALL.FNT").Ok);

            var shortEntry = FontFile.Parse(new byte[8], "short.fnt");
            Assert.False(shortEntry.Ok);
            Assert.Equal(ContentError.TooShort, shortEntry.Problem.Code);

            var badMagic = (byte[])good.Clone();
            badMagic[0] = (byte)'X';
            Assert.Equal(ContentError.BadHeader, FontFile.Parse(badMagic, "magic.fnt").Problem.Code);

            var emptyRange = (byte[])good.Clone();
            emptyRange[8] = 100; emptyRange[9] = 99;
            Assert.Equal(ContentError.BadHeader, FontFile.Parse(emptyRange, "range.fnt").Problem.Code);

            // one byte short of the last glyph record - the size rule catches it before any decode
            var truncated = new byte[good.Length - 1];
            Array.Copy(good, truncated, truncated.Length);
            var cut = FontFile.Parse(truncated, "truncated.fnt");
            Assert.False(cut.Ok);
            Assert.Equal(ContentError.SizeMismatch, cut.Problem.Code);

            // a table entry that does not point at the consecutive record names the glyph
            var stray = (byte[])good.Clone();
            int table = stray[0x0A] | (stray[0x0B] << 8);
            stray[table + 4 * 3] = (byte)(stray[table + 4 * 3] + 1);
            var moved = FontFile.Parse(stray, "stray.fnt");
            Assert.False(moved.Ok);
            Assert.Equal(ContentError.BadFormat, moved.Problem.Code);
            Assert.Equal(3, moved.Problem.EntryIndex);
        }

        static string[] Art(FontFile font, char c)
        {
            var rows = new string[font.Height];
            for (int y = 0; y < font.Height; y++)
            {
                var row = new StringBuilder(font.Width);
                for (int x = 0; x < font.Width; x++) row.Append(font.PixelAt(c, x, y) == 0 ? '.' : '#');
                rows[y] = row.ToString();
            }
            return rows;
        }

        static byte[] InkValues(FontFile font, char c)
        {
            var values = new SortedSet<byte>();
            foreach (byte b in font.Glyph(c)) if (b != 0) values.Add(b);
            var array = new byte[values.Count];
            values.CopyTo(array);
            return array;
        }
    }
}
