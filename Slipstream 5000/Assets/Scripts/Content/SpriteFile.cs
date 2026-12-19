// .SPR - the sprite banks (886 entries, 0xD6..0x34A4F).  See docs/formats/spr.md.
//
// A .SPR is an uncompressed 8-bit indexed bitmap:
//
//   +0x00 u16 width            +0x02 u16 height
//   +0x04 six more words       (read by the drawer; meaning not proved - kept verbatim)
//   +0x10 width*height bytes   palette indices, row by row from the top
//   then, in 58 of the 886 files, a palette: u16 firstIndex, u16 count, count*3 VGA bytes
//
// The pixel data was proved against the game itself: at poll 1 000 000 of the reference harness
// mode 13h's framebuffer (0xA0000, 320x200) is byte-for-byte GREMLOGO.SPR's pixel block - 64000 of
// 64000 bytes - and the loader copies the entry into RAM verbatim (0 differing bytes at 0x835B30).
//
// Engine-free like the other readers: the Unity side turns Indices into a Texture2D/Sprite
// (docs/asset-pipeline.md), this class only decodes.
using System;

namespace Slipstream.Content
{
    public sealed class SpriteFile
    {
        /// <summary>Width, height and six more words before the pixel data.</summary>
        public const int HeaderBytes = 16;

        /// <summary>Nothing in the archive is wider or taller than this; a larger word is a bad header.</summary>
        public const int MaximumDimension = 1024;

        SpriteFile(int width, int height, byte[] indices, PaletteFile palette, int[] headerWords)
        {
            Width = width;
            Height = height;
            Indices = indices;
            Palette = palette;
            HeaderWords = headerWords;
        }

        public int Width { get; }
        public int Height { get; }

        /// <summary><see cref="Width"/> * <see cref="Height"/> palette indices, row-major from the top.</summary>
        public byte[] Indices { get; }

        /// <summary>The palette the sprite carries (58 of 886 files), or null.</summary>
        public PaletteFile Palette { get; }

        /// <summary>The six words at +0x04..+0x0F, kept verbatim.</summary>
        public int[] HeaderWords { get; }

        /// <summary>The default screen X the blitter uses when its caller passes 0x7FFF; +0x04.</summary>
        public int DefaultX => HeaderWords[0];

        /// <summary>The default screen Y for the same path; +0x06.</summary>
        public int DefaultY => HeaderWords[1];

        /// <summary>The raw transparent-index word at +0x08; <see cref="OpaqueTransparentWord"/> means opaque.</summary>
        public int TransparentWord => HeaderWords[2];

        /// <summary>The palette index the blitter skips, or -1 when the sprite is opaque (the word is 0xFFFF).</summary>
        public int TransparentIndex => TransparentWord == OpaqueTransparentWord ? -1 : (TransparentWord & 0xFF);

        /// <summary>The palette block's offset in the entry (+0x0E), or 0 when no palette follows the pixels.</summary>
        public int PaletteOffset => HeaderWords[5];

        public int PixelBytes => Indices.Length;

        /// <summary>The word +0x08 uses to mean "every pixel is opaque".</summary>
        public const int OpaqueTransparentWord = 0xFFFF;

        /// <summary>The index at (x, y), origin top-left.</summary>
        public byte IndexAt(int x, int y)
        {
            if (x < 0 || x >= Width) throw new ArgumentOutOfRangeException(nameof(x));
            if (y < 0 || y >= Height) throw new ArgumentOutOfRangeException(nameof(y));
            return Indices[y * Width + x];
        }

        /// <summary>The same header and palette over a new index block (same width and height).</summary>
        public SpriteFile WithIndices(byte[] indices)
        {
            if (indices == null) throw new ArgumentNullException(nameof(indices));
            if (indices.Length != Indices.Length)
                throw new ArgumentException("the index block is not " + Indices.Length + " bytes", nameof(indices));
            return new SpriteFile(Width, Height, indices, Palette, HeaderWords);
        }

        /// <summary>
        /// The pixels as 8-bit RGB, through the sprite's own palette when it has one and
        /// <paramref name="fallback"/> otherwise.  An index the palette does not cover takes the base
        /// grey ramp when it is one of the DAC's 64 low entries - a driver picture's block starts at
        /// 64, and measured in guest RAM the entries below it are the ramp (docs/formats/spr.md,
        /// "a picture's block need not start at 0") - and stays black above it.
        /// </summary>
        public byte[] ToRgb(PaletteFile fallback)
        {
            var palette = Palette ?? fallback;
            var rgb = new byte[Indices.Length * 3];
            if (palette == null) return rgb;

            for (int i = 0; i < Indices.Length; i++)
            {
                int index = Indices[i];
                byte r, g, b;
                // the .PAL stores 6-bit VGA components and stops at entry 247; the system colour tail
                // (248..255) is where a HUD sprite's red and white live, so both resolve here
                if (!palette.TryComponent(index, out r, out g, out b) &&
                    !PaletteFile.TryBaseRamp(index, out r, out g, out b)) continue;
                // 0..63 -> 0..255 as the DAC does
                rgb[i * 3 + 0] = (byte)(r * 255 / 63);
                rgb[i * 3 + 1] = (byte)(g * 255 / 63);
                rgb[i * 3 + 2] = (byte)(b * 255 / 63);
            }
            return rgb;
        }

        public static ContentResult<SpriteFile> Parse(byte[] bytes, string label = "sprite")
        {
            if (bytes == null)
                return ContentResult<SpriteFile>.Fail(ContentError.TooShort, "no bytes", label);
            if (bytes.Length < HeaderBytes)
                return ContentResult<SpriteFile>.Fail(ContentError.TooShort,
                    "a .SPR header is " + HeaderBytes + " bytes; this entry is " + bytes.Length, label);

            int width = bytes[0] | (bytes[1] << 8);
            int height = bytes[2] | (bytes[3] << 8);
            if (width <= 0 || height <= 0 || width > MaximumDimension || height > MaximumDimension)
                return ContentResult<SpriteFile>.Fail(ContentError.BadHeader,
                    "the header says " + width + "x" + height, label);

            int pixels = width * height;
            if (bytes.Length < HeaderBytes + pixels)
                return ContentResult<SpriteFile>.Fail(ContentError.SizeMismatch,
                    width + "x" + height + " needs " + (HeaderBytes + pixels) + " bytes; this entry is " +
                    bytes.Length, label);

            var indices = new byte[pixels];
            Array.Copy(bytes, HeaderBytes, indices, 0, pixels);

            PaletteFile palette = null;
            int rest = bytes.Length - HeaderBytes - pixels;
            if (rest > 0)
            {
                if (rest < 4)
                    return ContentResult<SpriteFile>.Fail(ContentError.SizeMismatch,
                        rest + " trailing byte(s) after " + width + "x" + height + " pixels", label);

                int at = HeaderBytes + pixels;
                int count = bytes[at + 2] | (bytes[at + 3] << 8);
                if (4 + count * 3 != rest)
                    return ContentResult<SpriteFile>.Fail(ContentError.SizeMismatch,
                        "the trailing block says " + count + " palette entries, which needs " +
                        (4 + count * 3) + " bytes, but " + rest + " follow the pixels", label);

                var block = new byte[rest];
                Array.Copy(bytes, at, block, 0, rest);
                var parsed = PaletteFile.Parse(block, label + " palette");
                if (!parsed.Ok) return ContentResult<SpriteFile>.Fail(parsed.Problem);
                palette = parsed.Value;
            }

            var words = new int[6];
            for (int i = 0; i < words.Length; i++)
                words[i] = bytes[4 + i * 2] | (bytes[5 + i * 2] << 8);

            return ContentResult<SpriteFile>.Success(new SpriteFile(width, height, indices, palette, words));
        }
    }
}
