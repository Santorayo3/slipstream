// The .RES container (docs/formats/res-container.md): a flat payload, a directory at the offset
// named by the last dword, and 0x1C-byte entries whose 16 name/extension bytes are XORed with
// "SOFTWAREREFINERY" when bit 31 of the count word is set.
//
// The reader is structural, not hash-based: it accepts any release whose trailer, directory,
// names, extension catalogue and flat payload all hold together, and names the first thing that
// does not.  It works over a stream plus a base offset so an archive inside an ISO image is read
// the same way as one on disk.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Slipstream.Content
{
    /// <summary>One directory entry.  Offsets are relative to the archive's own start.</summary>
    public readonly struct ContentEntryInfo
    {
        public ContentId Id { get; }
        /// <summary>The eight raw name bytes, space padded.</summary>
        public string Name { get; }
        public string Extension { get; }
        public uint Type { get; }
        public uint Offset { get; }
        public uint Size { get; }
        public int Index { get; }

        public ContentEntryInfo(ContentId id, string name, string extension, uint type, uint offset,
                                uint size, int index)
        {
            Id = id;
            Name = name;
            Extension = extension;
            Type = type;
            Offset = offset;
            Size = size;
            Index = index;
        }

        /// <summary>"CAN.TRD": the trimmed name and the extension, as the extracted file is called.</summary>
        public string FileName => Name.TrimEnd(' ') + Extension;

        public override string ToString() => FileName + " @" + Offset.ToString("x") + "+" + Size.ToString("x");
    }

    public sealed class ResArchive : IDisposable
    {
        readonly Stream _stream;
        readonly bool _ownsStream;
        readonly IDisposable _owner;
        readonly long _base;
        readonly List<ContentEntryInfo> _entries;
        readonly Dictionary<ContentId, ContentEntryInfo> _byId;
        bool _disposed;

        ResArchive(Stream stream, bool ownsStream, IDisposable owner, long baseOffset, string label, long length,
                   long directoryOffset, bool namesEncrypted, List<ContentEntryInfo> entries)
        {
            _stream = stream;
            _ownsStream = ownsStream;
            _owner = owner;
            _base = baseOffset;
            Label = label;
            Length = length;
            DirectoryOffset = directoryOffset;
            NamesEncrypted = namesEncrypted;
            _entries = entries;
            _byId = new Dictionary<ContentId, ContentEntryInfo>(entries.Count);
            foreach (var e in entries) _byId.Add(e.Id, e);
        }

        /// <summary>The archive's name ("SLIPCD.RES"), or the ISO entry's 8.3 name.</summary>
        public string Label { get; }
        /// <summary>The length of the archive region in bytes.</summary>
        public long Length { get; }
        /// <summary>The directory's offset, relative to the archive's own start.</summary>
        public long DirectoryOffset { get; }
        public bool NamesEncrypted { get; }
        public int Count => _entries.Count;
        public IReadOnlyList<ContentEntryInfo> Entries => _entries;

        public static ContentResult<ResArchive> Open(string path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            FileStream stream;
            try
            {
                stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            catch (FileNotFoundException e) { return ContentResult<ResArchive>.Fail(ContentError.NotFound, e.Message, path); }
            catch (DirectoryNotFoundException e) { return ContentResult<ResArchive>.Fail(ContentError.NotFound, e.Message, path); }
            catch (IOException e) { return ContentResult<ResArchive>.Fail(ContentError.NotFound, e.Message, path); }
            catch (UnauthorizedAccessException e) { return ContentResult<ResArchive>.Fail(ContentError.NotFound, e.Message, path); }

            var result = OpenCore(stream, true, 0, -1, Path.GetFileName(path), null);
            if (!result.Ok) stream.Dispose();
            return result;
        }

        /// <summary>Opens an archive stored inside another file (an ISO extent).  The caller owns the stream.</summary>
        public static ContentResult<ResArchive> Open(Stream stream, long baseOffset, long length, string label,
                                                     IDisposable owner = null)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            return OpenCore(stream, false, baseOffset, length, label, owner);
        }

        /// <summary>Opens an archive that runs to the end of the stream.</summary>
        public static ContentResult<ResArchive> Open(Stream stream, long baseOffset, string label)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            return OpenCore(stream, false, baseOffset, -1, label, null);
        }

        /// <summary>True and the entry count when the file parses as an archive, without keeping it open.</summary>
        public static ContentResult<int> Detect(string path)
        {
            var opened = Open(path);
            if (!opened.Ok) return ContentResult<int>.Fail(opened.Problem);
            using (var archive = opened.Value) return ContentResult<int>.Success(archive.Count);
        }

        static ContentResult<ResArchive> OpenCore(Stream stream, bool ownsStream, long baseOffset, long regionLength,
                                                  string label, IDisposable owner)
        {
            if (!stream.CanSeek)
                return Fail(ContentError.SourceUnsupported, "the stream must be seekable", label);

            long length;
            try
            {
                length = regionLength >= 0 ? regionLength : stream.Length - baseOffset;
            }
            catch (NotSupportedException)
            {
                return Fail(ContentError.SourceUnsupported, "the stream must have a length", label);
            }

            if (length < 8)
                return Fail(ContentError.TooShort, "the archive is " + length + " bytes; the smallest legal one is 8", label);

            var trailer = new byte[4];
            if (!ReadExactly(stream, baseOffset + length - 4, trailer, 4))
                return Fail(ContentError.TooShort, "the trailer cannot be read", label);
            uint directoryOffset = BitConverter.ToUInt32(trailer, 0);

            if (directoryOffset > length - 4)
                return Fail(ContentError.BadTrailer,
                    "the trailer names directory offset 0x" + directoryOffset.ToString("x") +
                    ", which is not a directory inside a " + length + "-byte archive", label);

            var countWord = new byte[4];
            if (!ReadExactly(stream, baseOffset + directoryOffset, countWord, 4))
                return Fail(ContentError.BadDirectory, "the directory word cannot be read", label);
            uint word = BitConverter.ToUInt32(countWord, 0);
            bool encrypted = (word & 0x80000000u) != 0;
            int count = (int)(word & 0x7FFFFFFFu);

            if (count <= 0)
                return Fail(ContentError.EntryCountImplausible, "the directory says it holds " + count + " entries", label);
            if (count > ContentFormats.MaxEntries)
                return Fail(ContentError.EntryCountImplausible,
                    "the directory says it holds " + count + " entries; the reader accepts at most " +
                    ContentFormats.MaxEntries, label);

            long directoryBytes = (long)count * ContentFormats.DirectoryEntryBytes;
            long expectedLength = directoryOffset + 4 + directoryBytes + ContentFormats.TrailerBytes;
            if (expectedLength != length)
                return Fail(ContentError.BadDirectory,
                    count + " entries need " + (4 + directoryBytes) + " bytes from 0x" +
                    directoryOffset.ToString("x") + " plus a 4-byte trailer, i.e. " + expectedLength +
                    " bytes in total, but the archive is " + length + " bytes", label);

            var directory = new byte[directoryBytes];
            if (!ReadExactly(stream, baseOffset + directoryOffset + 4, directory, directory.Length))
                return Fail(ContentError.BadDirectory, "the directory is truncated", label);

            var entries = new List<ContentEntryInfo>(count);
            var seen = new HashSet<ContentId>();
            var key = Encoding.ASCII.GetBytes(ContentFormats.DirectoryKey);
            long expectedPayloadEnd = 0;

            for (int i = 0; i < count; i++)
            {
                int at = i * ContentFormats.DirectoryEntryBytes;
                var record = new byte[ContentFormats.DirectoryEntryBytes];
                Array.Copy(directory, at, record, 0, record.Length);
                if (encrypted)
                    for (int k = 0; k < 16; k++) record[4 + k] ^= key[k];

                uint type = BitConverter.ToUInt32(record, 0x00);
                if (type != ContentFormats.EntryTypeFile)
                    return Fail(ContentError.UnsupportedEntryType,
                        "entry " + i + " has type " + type + "; the shipped archives only use 2", label, null, i);

                string nameProblem;
                if (!ContentFormats.IsValidName(record, 0x04, out nameProblem))
                    return Fail(ContentError.NameNotPrintable, "entry " + i + ": " + nameProblem, label,
                        RawName(record), i);

                string extension, extensionProblem;
                if (!ContentFormats.IsValidExtension(record, 0x0C, out extension, out extensionProblem))
                    return Fail(ContentError.NameNotPrintable, "entry " + i + ": " + extensionProblem, label,
                        RawName(record), i);
                if (!ContentFormats.IsKnownExtension(extension))
                    return Fail(ContentError.UnknownExtension,
                        "entry " + i + " has extension '" + extension + "', which is outside the catalogue", label,
                        RawName(record), i);

                if (record[0x10] != 0 || record[0x11] != 0 || record[0x12] != 0 || record[0x13] != 0)
                    return Fail(ContentError.NameNotPrintable,
                        "entry " + i + ": the four padding bytes after the extension are not zero", label,
                        RawName(record), i);

                uint offset = BitConverter.ToUInt32(record, 0x14);
                uint size = BitConverter.ToUInt32(record, 0x18);
                if (offset != expectedPayloadEnd)
                    return Fail(ContentError.EntriesNotContiguous,
                        "entry " + i + " (" + RawName(record) + extension + ") starts at 0x" + offset.ToString("x") +
                        ", but the previous entry ends at 0x" + expectedPayloadEnd.ToString("x"), label,
                        RawName(record), i);
                if ((long)offset + size > directoryOffset)
                    return Fail(ContentError.EntryOutsideData,
                        "entry " + i + " (" + RawName(record) + extension + ") runs to 0x" +
                        ((long)offset + size).ToString("x") + ", past the directory at 0x" +
                        directoryOffset.ToString("x"), label, RawName(record), i);
                expectedPayloadEnd = (long)offset + size;

                string rawName = RawName(record);
                var id = ContentId.FromEntry(rawName, extension);
                if (!seen.Add(id))
                    return Fail(ContentError.DuplicateName,
                        "entry " + i + " repeats '" + id + "'", label, rawName, i);

                entries.Add(new ContentEntryInfo(id, rawName, extension, type, offset, size, i));
            }

            if (expectedPayloadEnd != directoryOffset)
                return Fail(ContentError.LastEntryNotAtDirectory,
                    "the last entry ends at 0x" + expectedPayloadEnd.ToString("x") +
                    ", but the directory starts at 0x" + directoryOffset.ToString("x"), label);

            return ContentResult<ResArchive>.Success(
                new ResArchive(stream, ownsStream, owner, baseOffset, label, length, directoryOffset, encrypted, entries));
        }

        static string RawName(byte[] record) => Encoding.ASCII.GetString(record, 0x04, 8);

        static ContentResult<ResArchive> Fail(ContentError code, string message, string label, string entry = null, int index = -1)
            => ContentResult<ResArchive>.Fail(code, message, label, entry, index);

        public ContentEntryInfo? Find(ContentId id)
        {
            ContentEntryInfo entry;
            return _byId.TryGetValue(id, out entry) ? entry : (ContentEntryInfo?)null;
        }

        public ContentEntryInfo? Find(string name, string extension)
        {
            return Find(ContentId.FromEntry(name, extension));
        }

        public ContentResult<byte[]> Read(ContentId id)
        {
            var entry = Find(id);
            if (entry == null)
                return ContentResult<byte[]>.Fail(ContentError.MissingEntry,
                    "the archive has no entry named '" + id.FileName + "'", Label);
            return Read(entry.Value);
        }

        public ContentResult<byte[]> Read(ContentEntryInfo entry)
        {
            if (_disposed)
                return ContentResult<byte[]>.Fail(ContentError.NotFound, "the archive is closed", Label);
            if ((long)entry.Offset + entry.Size > DirectoryOffset)
                return ContentResult<byte[]>.Fail(ContentError.EntryOutsideData,
                    entry.FileName + " runs past the directory", Label, entry.Name, entry.Index);

            var bytes = new byte[entry.Size];
            if (!ReadExactly(_stream, _base + entry.Offset, bytes, bytes.Length))
                return ContentResult<byte[]>.Fail(ContentError.TooShort,
                    entry.FileName + " cannot be read in full", Label, entry.Name, entry.Index);
            return ContentResult<byte[]>.Success(bytes);
        }

        /// <summary>SHA-256 of the archive region, lowercase hex.  This is the cache key's source.</summary>
        public ContentResult<string> ComputeSha256()
        {
            if (_disposed)
                return ContentResult<string>.Fail(ContentError.NotFound, "the archive is closed", Label);
            try
            {
                using (var sha = SHA256.Create())
                {
                    var buffer = new byte[64 * 1024];
                    long remaining = Length;
                    long at = _base;
                    while (remaining > 0)
                    {
                        int want = (int)Math.Min(buffer.Length, remaining);
                        int got = ReadAt(_stream, at, buffer, want);
                        if (got <= 0)
                            return ContentResult<string>.Fail(ContentError.TooShort,
                                "the archive ended after " + (Length - remaining) + " of " + Length + " bytes", Label);
                        sha.TransformBlock(buffer, 0, got, null, 0);
                        at += got;
                        remaining -= got;
                    }
                    sha.TransformFinalBlock(buffer, 0, 0);
                    var sb = new StringBuilder(64);
                    foreach (byte b in sha.Hash) sb.Append(b.ToString("x2"));
                    return ContentResult<string>.Success(sb.ToString());
                }
            }
            catch (IOException e)
            {
                return ContentResult<string>.Fail(ContentError.NotFound, e.Message, Label);
            }
        }

        static int ReadAt(Stream stream, long offset, byte[] buffer, int count)
        {
            stream.Seek(offset, SeekOrigin.Begin);
            return stream.Read(buffer, 0, count);
        }

        static bool ReadExactly(Stream stream, long offset, byte[] buffer, int count)
        {
            stream.Seek(offset, SeekOrigin.Begin);
            int got = 0;
            while (got < count)
            {
                int n = stream.Read(buffer, got, count - got);
                if (n <= 0) return false;
                got += n;
            }
            return true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_ownsStream) _stream.Dispose();
            else if (_owner != null) _owner.Dispose();
        }
    }
}
