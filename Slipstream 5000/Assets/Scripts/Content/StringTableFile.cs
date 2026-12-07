// .ST0/.ST1/.ST2 - the localised UI string tables (52 screens x 3 languages).  See docs/formats/st.md.
//
// The Tier B plan expected screens here; they are text.  An entry is a chain of
//
//   char tag[4]   u16 length   length bytes of CP437 text, NUL-terminated
//
// closed by the four-byte terminator FF FF FF FF.  ST0 is English, ST1 French, ST2 German, and the
// three files of one screen carry the same tags - which is what the test asserts.
//
// Engine-free like the other readers.
using System;
using System.Collections.Generic;

namespace Slipstream.Content
{
    public readonly struct StringTableEntry
    {
        public StringTableEntry(string tag, string text, int offset, int bytes)
        {
            Tag = tag;
            Text = text;
            Offset = offset;
            Bytes = bytes;
        }

        /// <summary>The four-character key the code looks the string up by, e.g. "MOD1", "TITL".</summary>
        public string Tag { get; }

        /// <summary>The text without its terminating NUL, decoded as CP437.</summary>
        public string Text { get; }

        /// <summary>Offset of the chunk in the entry (the tag's first byte).</summary>
        public int Offset { get; }

        /// <summary>The chunk's declared payload length, NUL included.</summary>
        public int Bytes { get; }
    }

    public sealed class StringTableFile
    {
        /// <summary>Every entry ends with these four bytes (0xFFFFFFFF, not a byte count).</summary>
        public static readonly byte[] Terminator = { 0xFF, 0xFF, 0xFF, 0xFF };

        const int ChunkHeaderBytes = 6;

        StringTableFile(List<StringTableEntry> entries, Dictionary<string, string> byTag)
        {
            Entries = entries;
            _byTag = byTag;
        }

        readonly Dictionary<string, string> _byTag;

        public IReadOnlyList<StringTableEntry> Entries { get; }

        public int Count => Entries.Count;

        public bool TryGet(string tag, out string text)
        {
            text = null;
            return !string.IsNullOrEmpty(tag) && _byTag.TryGetValue(tag, out text);
        }

        public string Get(string tag)
        {
            string text;
            return TryGet(tag, out text) ? text : null;
        }

        public static ContentResult<StringTableFile> Parse(byte[] bytes, string label = "string table")
        {
            if (bytes == null)
                return ContentResult<StringTableFile>.Fail(ContentError.TooShort, "no bytes", label);
            if (bytes.Length < Terminator.Length)
                return ContentResult<StringTableFile>.Fail(ContentError.TooShort,
                    "a string table is at least " + Terminator.Length + " bytes; this entry is " + bytes.Length,
                    label);

            int end = bytes.Length - Terminator.Length;
            for (int i = 0; i < Terminator.Length; i++)
                if (bytes[end + i] != Terminator[i])
                    return ContentResult<StringTableFile>.Fail(ContentError.BadTrailer,
                        "the entry does not end with the FF FF FF FF terminator", label);

            var entries = new List<StringTableEntry>();
            var byTag = new Dictionary<string, string>(StringComparer.Ordinal);
            int at = 0;
            while (at < end)
            {
                if (at + ChunkHeaderBytes > end)
                    return ContentResult<StringTableFile>.Fail(ContentError.SizeMismatch,
                        "a chunk header at " + at + " runs into the terminator", label);

                for (int i = 0; i < 4; i++)
                {
                    byte c = bytes[at + i];
                    if (c < 0x20 || c > 0x7E)
                        return ContentResult<StringTableFile>.Fail(ContentError.BadHeader,
                            "the tag at " + at + " is not four printable characters", label);
                }

                string tag = Cp437.Decode(bytes, at, 4);
                int length = bytes[at + 4] | (bytes[at + 5] << 8);
                if (length == 0 || at + ChunkHeaderBytes + length > end)
                    return ContentResult<StringTableFile>.Fail(ContentError.SizeMismatch,
                        tag + " says it holds " + length + " bytes, which does not fit before " + end, label);

                int textAt = at + ChunkHeaderBytes;
                if (bytes[textAt + length - 1] != 0)
                    return ContentResult<StringTableFile>.Fail(ContentError.BadFormat,
                        tag + " is not NUL-terminated", label);

                string text = Cp437.Decode(bytes, textAt, length - 1);
                if (byTag.ContainsKey(tag))
                    return ContentResult<StringTableFile>.Fail(ContentError.DuplicateName,
                        "the tag " + tag + " appears twice", label);

                entries.Add(new StringTableEntry(tag, text, at, length));
                byTag.Add(tag, text);
                at += ChunkHeaderBytes + length;
            }

            if (at != end)
                return ContentResult<StringTableFile>.Fail(ContentError.SizeMismatch,
                    "the chunks end at " + at + " but the terminator starts at " + end, label);

            return ContentResult<StringTableFile>.Success(new StringTableFile(entries, byTag));
        }
    }
}
