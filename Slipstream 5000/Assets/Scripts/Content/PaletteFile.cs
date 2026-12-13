// A track palette (.PAL): a four-byte header and 248 RGB triples of 6-bit DAC values.
//
// Measured on all ten tracks and proved against the running game (docs/formats/pal.md): the file is
// 748 bytes = u16 firstIndex (0) + u16 count (248) + count * 3 bytes, every byte <= 63.  At 50 000 000
// polls of the attract race the game's own palette buffers (0x2B2B4 and 0x2B5B4) hold exactly
// `file[4..748]` in entries 0..247 with zero differing bytes.
//
// The file stops at 248 entries; the top eight DAC entries are a constant the game appends in code
// (see SystemTail), not content.  Nothing here is committed or embedded: the caller hands in the
// extracted entry bytes.
using System;

namespace Slipstream.Content
{
    public sealed class PaletteFile
    {
        public const int HeaderBytes = 4;
        public const int MaximumEntries = 256;
        public const int TrackPaletteEntries = 248;
        public const int TrackPaletteBytes = 0x2EC;   // 748 = 4 + 248 * 3

        /// <summary>
        /// Entries 248..255 as the game sets them after loading a track palette - measured in guest RAM
        /// at 0x2B2B4+744 and as the 24-byte constant at image address 0x54308.  Six-bit values.
        /// The .PAL file itself contains none of this.
        /// </summary>
        public static readonly byte[] SystemTail =
        {
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,   // three blacks
            0x20, 0x20, 0x20,                                        // dark grey
            0x00, 0x3F, 0x00,                                        // green
            0x3F, 0x00, 0x00,                                        // red
            0x3F, 0x3F, 0x00,                                        // yellow
            0x3F, 0x3F, 0x3F,                                        // white
        };

        readonly byte[] _rgb;

        PaletteFile(int firstIndex, int count, byte[] rgb)
        {
            FirstIndex = firstIndex;
            Count = count;
            _rgb = rgb;
        }

        /// <summary>The first DAC entry the file writes (0 in every shipped track palette).</summary>
        public int FirstIndex { get; }
        /// <summary>The number of entries the file carries (248 in every shipped track palette).</summary>
        public int Count { get; }
        /// <summary>Raw 6-bit components, three per entry, in file order.</summary>
        public byte[] Rgb => _rgb;
        public int Bytes => _rgb.Length;

        /// <summary>One raw 6-bit component of the file's entry <paramref name="index"/> (0-based in the file).</summary>
        public byte Component6(int index, int component)
        {
            if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
            if (component < 0 || component > 2) throw new ArgumentOutOfRangeException(nameof(component));
            return _rgb[index * 3 + component];
        }

        /// <summary>
        /// The 256-entry DAC image the game ends up with: the file's entries at their index, and the
        /// eight system colours after them.  Untouched entries stay 0.  Six-bit values.
        /// </summary>
        public byte[] ToDacImage()
        {
            var dac = new byte[MaximumEntries * 3];
            Array.Copy(_rgb, 0, dac, FirstIndex * 3, Count * 3);
            Array.Copy(SystemTail, 0, dac, TrackPaletteEntries * 3, SystemTail.Length);
            return dac;
        }

        /// <summary>
        /// One six-bit DAC component as an eight-bit channel: the top six bits repeated in the low two
        /// (v &lt;&lt; 2 | v &gt;&gt; 4).  Every palette value the port turns into a colour - a texture, a
        /// TMP tint, a UI fill - goes through this, so the HUD's ink and the sprites beside it agree.
        /// </summary>
        public static byte ToEightBit(byte sixBit) => (byte)((sixBit << 2) | (sixBit >> 4));

        /// <summary>
        /// Entries 0..63 as the game's colour model has them: a 64-step grey ramp.  A picture's palette
        /// block need not start at 0 - a driver picture's starts at 64 - and the DAC below the block is
        /// this ramp, measured in guest RAM at 0x2B2B4 while the vehicle screen's panel is up
        /// (0,0,0 .. 63,63,63) and the same shape every `.PAL` file begins with.
        /// </summary>
        public const int BaseRampEntries = 64;

        /// <summary>One entry of the base grey ramp (six-bit), or false above it.</summary>
        public static bool TryBaseRamp(int index, out byte r, out byte g, out byte b)
        {
            r = g = b = 0;
            if (index < 0 || index >= BaseRampEntries) return false;
            r = g = b = (byte)index;
            return true;
        }

        /// <summary>
        /// The DAC image a screen ends up with when this palette is a picture's own block: the block at
        /// its own entries, the <see cref="BaseRampEntries"/> grey ramp below it, and the eight
        /// <see cref="SystemTail"/> colours above it.  Six-bit values, the shape
        /// <see cref="ToDacImage"/> has.
        /// </summary>
        public byte[] ToDacImageOverRamp()
        {
            var dac = new byte[MaximumEntries * 3];
            for (int i = 0; i < BaseRampEntries; i++) dac[i * 3] = dac[i * 3 + 1] = dac[i * 3 + 2] = (byte)i;

            Array.Copy(_rgb, 0, dac, FirstIndex * 3, Count * 3);
            Array.Copy(SystemTail, 0, dac, TrackPaletteEntries * 3, SystemTail.Length);
            return dac;
        }

        /// <summary>
        /// One entry's raw six-bit DAC components, as the game's DAC holds it at race time: the
        /// file's entries at their own index and the eight <see cref="SystemTail"/> colours from
        /// entry 248 up.  This is why the HUD's ink indices (0xFC speed, 0xFE clock) and the rank
        /// sprites' indices (0xFD red, 0xFF white) resolve even though a track palette ends at 247
        /// (docs/race-screen.md section 6).  False for an entry neither the file nor the tail
        /// defines; the caller keeps its fallback.
        /// </summary>
        public bool TryComponent(int index, out byte r, out byte g, out byte b)
        {
            r = g = b = 0;
            if (index >= FirstIndex && index < FirstIndex + Count)
            {
                int at = (index - FirstIndex) * 3;
                r = _rgb[at];
                g = _rgb[at + 1];
                b = _rgb[at + 2];
                return true;
            }

            // a block need not start at entry 0: a driver or viewpanel picture carries 185 entries from
            // 64 and its low indices are the grey ramp the DAC holds there (measured at 0x2b2b4, see
            // docs/formats/spr.md and docs/formats/vehicle-select.md §5b)
            if (TryBaseRamp(index, out r, out g, out b)) return true;

            int tail = index - TrackPaletteEntries;
            if (tail < 0 || (tail * 3) + 2 >= SystemTail.Length) return false;
            r = SystemTail[tail * 3];
            g = SystemTail[tail * 3 + 1];
            b = SystemTail[tail * 3 + 2];
            return true;
        }

        /// <summary>The 256-entry image scaled to 8-bit channels (v &lt;&lt; 2 | v &gt;&gt; 4), for a texture.</summary>
        public byte[] ToEightBitImage()
        {
            var rgb = new byte[MaximumEntries * 3];
            for (int i = 0; i < MaximumEntries; i++)
            {
                byte r, g, b;
                if (!TryComponent(i, out r, out g, out b)) continue;
                rgb[i * 3] = ToEightBit(r);
                rgb[i * 3 + 1] = ToEightBit(g);
                rgb[i * 3 + 2] = ToEightBit(b);
            }
            return rgb;
        }

        public static ContentResult<PaletteFile> Parse(byte[] bytes, string label = "palette")
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length < HeaderBytes)
                return ContentResult<PaletteFile>.Fail(ContentError.TooShort,
                    "a palette starts with a four-byte header; the entry is " + bytes.Length + " bytes", label);

            int first = bytes[0] | (bytes[1] << 8);
            int count = bytes[2] | (bytes[3] << 8);

            if (count == 0)
                return ContentResult<PaletteFile>.Fail(ContentError.BadHeader, "the palette says it holds 0 entries", label);
            if (count > MaximumEntries)
                return ContentResult<PaletteFile>.Fail(ContentError.BadHeader,
                    "the palette says it holds " + count + " entries; a DAC has " + MaximumEntries, label);
            if (first + count > MaximumEntries)
                return ContentResult<PaletteFile>.Fail(ContentError.BadHeader,
                    "entries " + first + ".." + (first + count - 1) + " leave the " + MaximumEntries + "-entry DAC", label);

            long expected = HeaderBytes + (long)count * 3;
            if (expected != bytes.Length)
                return ContentResult<PaletteFile>.Fail(ContentError.SizeMismatch,
                    "the header says " + count + " entries, which needs " + expected + " bytes, but the entry is " +
                    bytes.Length + " bytes", label);

            var rgb = new byte[count * 3];
            for (int i = 0; i < rgb.Length; i++)
            {
                byte v = bytes[HeaderBytes + i];
                if (v > 0x3F)
                    return ContentResult<PaletteFile>.Fail(ContentError.ValueOutOfRange,
                        "component " + i + " is 0x" + v.ToString("x2") + "; DAC values are 6-bit (<= 0x3f)", label);
                rgb[i] = v;
            }

            return ContentResult<PaletteFile>.Success(new PaletteFile(first, count, rgb));
        }

        /// <summary>Parses the extracted `NAME.PAL` entry (track palettes are 248 entries from 0).</summary>
        public static ContentResult<PaletteFile> ParseTrackPalette(byte[] bytes, string label = "palette")
        {
            var parsed = Parse(bytes, label);
            if (!parsed.Ok) return parsed;
            if (parsed.Value.FirstIndex != 0 || parsed.Value.Count != TrackPaletteEntries)
                return ContentResult<PaletteFile>.Fail(ContentError.BadHeader,
                    "a track palette carries entries 0.." + (TrackPaletteEntries - 1) + "; this one says " +
                    parsed.Value.FirstIndex + ".." + (parsed.Value.FirstIndex + parsed.Value.Count - 1), label);
            return parsed;
        }
    }
}
