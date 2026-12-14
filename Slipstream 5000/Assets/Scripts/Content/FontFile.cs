// .FNT - the bitmap fonts (18 entries, 0xE46..0x7444).  See docs/formats/fnt.md.
//
// The layout, proved against the running game (the blitter FUN_00032a14 reads exactly these fields
// and the string "One Player" is drawn from the offsets this reader predicts):
//
//   +0x00 4      "FONT"
//   +0x04 u16    glyph width in bytes per row (= pixels, the bitmap is 8-bit indexed)
//   +0x06 u16    glyph height in rows
//   +0x08 u8     first character code
//   +0x09 u8     last character code
//   +0x0A u16    offset of the character table, relative to the font (0x0E in all 18 files)
//   +0x0C u16    reserved, zero in all 18 files
//   +0x0E        character table: (last-first+1) * { u16 glyph offset, u16 advance }
//   0x0E+4N      the glyph bitmaps, height*width bytes each, row-major
//
// One byte is one pixel: zero is transparent, any other value is the palette index of the ink.  A few
// fonts (SHADE, SHADE1, VIEWDESC, GARWEAP, SMALLEST) store several shades per glyph; SMALL stores the
// single index 0xFE.  The blitter copies only the non-zero bytes, so the value is the colour and the
// mask is "non-zero" - and the same routine, with a different entry point (FUN_00032b94), patches the
// colour into the code and writes that instead, which is how one font is drawn in many colours.
//
// Engine-free like the other readers: the Unity side turns a glyph into a texture (a TMP bitmap font
// asset, docs/unity-plan.md step 2), this class only decodes.
using System;

namespace Slipstream.Content
{
    public sealed class FontFile
    {
        /// <summary>"FONT", a width, a height and the two character codes.</summary>
        public const int HeaderBytes = 0x0E;

        public const int TableEntryBytes = 4;

        /// <summary>Nothing in the archive is wider or taller than 30 pixels; a larger word is a bad header.</summary>
        public const int MaximumDimension = 256;

        readonly byte[] _bytes;
        readonly int _table;
        readonly int _firstGlyph;

        FontFile(byte[] bytes, int width, int height, int firstChar, int lastChar, int table, int firstGlyph)
        {
            _bytes = bytes;
            Width = width;
            Height = height;
            FirstChar = firstChar;
            LastChar = lastChar;
            _table = table;
            _firstGlyph = firstGlyph;
        }

        /// <summary>Bytes per glyph row, which is also the pixel width of every cell.</summary>
        public int Width { get; }

        /// <summary>Glyph rows.</summary>
        public int Height { get; }

        public int FirstChar { get; }

        public int LastChar { get; }

        /// <summary>Characters the table covers, <see cref="LastChar"/> - <see cref="FirstChar"/> + 1.</summary>
        public int Count => LastChar - FirstChar + 1;

        /// <summary>Bytes one glyph record occupies: <see cref="Width"/> * <see cref="Height"/>.</summary>
        public int GlyphBytes => Width * Height;

        public bool Contains(int character) => character >= FirstChar && character <= LastChar;

        /// <summary>How far the pen moves after drawing <paramref name="character"/>.</summary>
        public int Advance(int character)
        {
            int at = Entry(character);
            return _bytes[at + 2] | (_bytes[at + 3] << 8);
        }

        /// <summary>The glyph record's offset into the entry, as the file's table holds it.</summary>
        public int GlyphOffset(int character)
        {
            int at = Entry(character);
            return _bytes[at] | (_bytes[at + 1] << 8);
        }

        int Entry(int character)
        {
            if (!Contains(character))
                throw new ArgumentOutOfRangeException(nameof(character), character,
                    "the font covers " + FirstChar + ".." + LastChar);
            return _table + TableEntryBytes * (character - FirstChar);
        }

        /// <summary>The ink at (x, y) of a glyph, row-major from the top: 0 is transparent.</summary>
        public byte PixelAt(int character, int x, int y)
        {
            if (x < 0 || x >= Width) throw new ArgumentOutOfRangeException(nameof(x));
            if (y < 0 || y >= Height) throw new ArgumentOutOfRangeException(nameof(y));
            return _bytes[GlyphOffset(character) + y * Width + x];
        }

        /// <summary>A copy of one glyph's <see cref="GlyphBytes"/> palette indices.</summary>
        public byte[] Glyph(int character)
        {
            var glyph = new byte[GlyphBytes];
            Array.Copy(_bytes, GlyphOffset(character), glyph, 0, GlyphBytes);
            return glyph;
        }

        /// <summary>
        /// The pen advance of a whole string, which is what the blitter accumulates per character.  A
        /// character the font does not cover advances nothing, exactly as the game's range test skips it.
        /// </summary>
        public int Measure(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            int width = 0;
            foreach (char c in text)
                if (Contains(c)) width += Advance(c);
            return width;
        }

        /// <summary>
        /// Parse one `.FNT` entry.  Every rule below holds on all 18 shipped fonts, so a violation is a
        /// truncated or foreign entry and is named instead of decoded into a plausible-looking font.
        /// </summary>
        public static ContentResult<FontFile> Parse(byte[] bytes, string label = "font")
        {
            if (bytes == null)
                return ContentResult<FontFile>.Fail(ContentError.TooShort, "no bytes", label);
            if (bytes.Length < HeaderBytes)
                return ContentResult<FontFile>.Fail(ContentError.TooShort,
                    "a .FNT header is " + HeaderBytes + " bytes; this entry is " + bytes.Length, label);

            if (bytes[0] != 'F' || bytes[1] != 'O' || bytes[2] != 'N' || bytes[3] != 'T')
                return ContentResult<FontFile>.Fail(ContentError.BadHeader,
                    "the first four bytes are not \"FONT\"", label);

            int width = bytes[4] | (bytes[5] << 8);
            int height = bytes[6] | (bytes[7] << 8);
            int firstChar = bytes[8];
            int lastChar = bytes[9];
            int table = bytes[0x0A] | (bytes[0x0B] << 8);

            if (width <= 0 || height <= 0 || width > MaximumDimension || height > MaximumDimension)
                return ContentResult<FontFile>.Fail(ContentError.BadHeader,
                    "the header says a " + width + "x" + height + " cell", label);
            if (firstChar > lastChar)
                return ContentResult<FontFile>.Fail(ContentError.BadHeader,
                    "the character range is " + firstChar + ".." + lastChar, label);
            if (table < HeaderBytes)
                return ContentResult<FontFile>.Fail(ContentError.BadHeader,
                    "the character table offset 0x" + table.ToString("x") + " points into the header", label);

            int count = lastChar - firstChar + 1;
            long firstGlyph = (long)table + TableEntryBytes * (long)count;
            long expected = firstGlyph + (long)count * width * height;
            if (expected != bytes.Length)
                return ContentResult<FontFile>.Fail(ContentError.SizeMismatch,
                    "the header describes " + count + " glyphs of " + width + "x" + height +
                    " after a table at 0x" + table.ToString("x") + ", which is " + expected +
                    " bytes, but the entry is " + bytes.Length, label);

            for (int i = 0; i < count; i++)
            {
                int at = table + TableEntryBytes * i;
                int offset = bytes[at] | (bytes[at + 1] << 8);
                int wanted = (int)firstGlyph + i * width * height;
                if (offset != wanted)
                    return ContentResult<FontFile>.Fail(ContentError.BadFormat,
                        "glyph " + i + " (character " + (firstChar + i) + ") says its record is at 0x" +
                        offset.ToString("x") + " but the records are consecutive from 0x" +
                        wanted.ToString("x"), label, null, i);
            }

            return ContentResult<FontFile>.Success(
                new FontFile(bytes, width, height, firstChar, lastChar, table, (int)firstGlyph));
        }
    }
}
