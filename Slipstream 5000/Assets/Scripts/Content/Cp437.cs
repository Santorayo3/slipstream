// CP437 (the DOS code page) to a string, without depending on System.Text.Encoding.CodePages: the
// .SPR/.ST readers must produce the same text in the host tests, in the Editor and in a player build,
// and only the host could register the code-page provider.  128 characters, the high half; the low
// half is ASCII.
namespace Slipstream.Content
{
    public static class Cp437
    {
        const string High =
            "\u00C7\u00FC\u00E9\u00E2\u00E4\u00E0\u00E5\u00E7\u00EA\u00EB\u00E8\u00EF\u00EE\u00EC\u00C4\u00C5" +
            "\u00C9\u00E6\u00C6\u00F4\u00F6\u00F2\u00FB\u00F9\u00FF\u00D6\u00DC\u00A2\u00A3\u00A5\u20A7\u0192" +
            "\u00E1\u00ED\u00F3\u00FA\u00F1\u00D1\u00AA\u00BA\u00BF\u2310\u00AC\u00BD\u00BC\u00A1\u00AB\u00BB" +
            "\u2591\u2592\u2593\u2502\u2524\u2561\u2562\u2556\u2555\u2563\u2551\u2557\u255D\u255C\u255B\u2510" +
            "\u2514\u2534\u252C\u251C\u2500\u253C\u255E\u255F\u255A\u2554\u2569\u2566\u2560\u2550\u256C\u2567" +
            "\u2568\u2564\u2565\u2559\u2558\u2552\u2553\u256B\u256A\u2518\u250C\u2588\u2584\u258C\u2590\u2580" +
            "\u03B1\u00DF\u0393\u03C0\u03A3\u03C3\u00B5\u03C4\u03A6\u0398\u03A9\u03B4\u221E\u03C6\u03B5\u2229" +
            "\u2261\u00B1\u2265\u2264\u2320\u2321\u00F7\u2248\u00B0\u2219\u00B7\u221A\u207F\u00B2\u25A0\u00A0";

        /// <summary>Decodes one CP437 byte to the Unicode character the game's text means.</summary>
        public static char Decode(byte value) => value < 0x80 ? (char)value : High[value - 0x80];

        /// <summary>Decodes <paramref name="count"/> bytes from <paramref name="offset"/>.</summary>
        public static string Decode(byte[] bytes, int offset, int count)
        {
            if (bytes == null) return "";
            if (offset < 0) offset = 0;
            if (count < 0 || offset + count > bytes.Length) count = bytes.Length - offset;
            if (count <= 0) return "";

            var text = new char[count];
            for (int i = 0; i < count; i++)
            {
                byte b = bytes[offset + i];
                text[i] = b < 0x80 ? (char)b : High[b - 0x80];
            }
            return new string(text);
        }

        public static string Decode(byte[] bytes) => Decode(bytes, 0, bytes == null ? 0 : bytes.Length);

        /// <summary>The CP437 byte for one character (the inverse of <see cref="Decode(byte)"/>).</summary>
        public static bool TryEncode(char value, out byte code)
        {
            if (value < 0x80)
            {
                code = (byte)value;
                return true;
            }

            int at = High.IndexOf(value);
            if (at >= 0)
            {
                code = (byte)(0x80 + at);
                return true;
            }

            code = 0;
            return false;
        }

        /// <summary>Encodes a string to CP437; a character the code page lacks becomes '?'.</summary>
        public static byte[] Encode(string text)
        {
            if (string.IsNullOrEmpty(text)) return new byte[0];
            var bytes = new byte[text.Length];
            for (int i = 0; i < text.Length; i++)
                bytes[i] = TryEncode(text[i], out byte code) ? code : (byte)'?';
            return bytes;
        }
    }
}
