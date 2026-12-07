// A minimal ISO 9660 reader: enough to find and read SLIPCD.RES inside a CD image.
//
// It reads the primary volume descriptor at sector 16, takes the root directory record from it and
// walks the root's directory records, stripping the ";1" version suffix and ignoring Rock Ridge and
// Joliet.  The only names it needs are the CD's own 8.3 upper-case ones, so that is all it handles.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Slipstream.Content
{
    public readonly struct IsoFileEntry
    {
        public string Name { get; }
        /// <summary>Byte offset of the file's data in the image.</summary>
        public long Offset { get; }
        public long Length { get; }
        public bool IsDirectory { get; }

        public IsoFileEntry(string name, long offset, long length, bool isDirectory)
        {
            Name = name;
            Offset = offset;
            Length = length;
            IsDirectory = isDirectory;
        }
    }

    public sealed class Iso9660Volume : IDisposable
    {
        public const int SectorSize = 2048;
        public const int PrimaryVolumeDescriptorSector = 16;

        readonly Stream _stream;
        readonly bool _ownsStream;
        readonly long _rootOffset;
        readonly long _rootLength;
        bool _disposed;

        Iso9660Volume(Stream stream, bool ownsStream, string label, long rootOffset, long rootLength)
        {
            _stream = stream;
            _ownsStream = ownsStream;
            Label = label;
            _rootOffset = rootOffset;
            _rootLength = rootLength;
        }

        public string Label { get; }

        /// <summary>The underlying image stream; an archive inside it is opened with a base offset.</summary>
        public Stream Stream => _stream;

        public static ContentResult<Iso9660Volume> Open(string path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            FileStream stream;
            try
            {
                stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            catch (FileNotFoundException e) { return ContentResult<Iso9660Volume>.Fail(ContentError.NotFound, e.Message, path); }
            catch (DirectoryNotFoundException e) { return ContentResult<Iso9660Volume>.Fail(ContentError.NotFound, e.Message, path); }
            catch (IOException e) { return ContentResult<Iso9660Volume>.Fail(ContentError.NotFound, e.Message, path); }
            catch (UnauthorizedAccessException e) { return ContentResult<Iso9660Volume>.Fail(ContentError.NotFound, e.Message, path); }

            var result = OpenCore(stream, true, Path.GetFileName(path));
            if (!result.Ok) stream.Dispose();
            return result;
        }

        public static ContentResult<Iso9660Volume> Open(Stream stream, string label)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            return OpenCore(stream, false, label);
        }

        static ContentResult<Iso9660Volume> OpenCore(Stream stream, bool ownsStream, string label)
        {
            if (!stream.CanSeek)
                return ContentResult<Iso9660Volume>.Fail(ContentError.SourceUnsupported, "the image stream must be seekable", label);

            long length = stream.Length;
            long descriptorOffset = (long)PrimaryVolumeDescriptorSector * SectorSize;
            if (length < descriptorOffset + SectorSize)
                return ContentResult<Iso9660Volume>.Fail(ContentError.IsoNotIso9660,
                    "the image is " + length + " bytes, too short to hold the volume descriptor at sector " +
                    PrimaryVolumeDescriptorSector, label);

            var sector = new byte[SectorSize];
            if (!ReadExactly(stream, descriptorOffset, sector))
                return ContentResult<Iso9660Volume>.Fail(ContentError.IsoNotIso9660,
                    "the volume descriptor at sector " + PrimaryVolumeDescriptorSector + " cannot be read", label);

            if (sector[0] != 1 || sector[1] != (byte)'C' || sector[2] != (byte)'D' || sector[3] != (byte)'0' ||
                sector[4] != (byte)'0' || sector[5] != (byte)'1' || sector[6] != 1)
                return ContentResult<Iso9660Volume>.Fail(ContentError.IsoNotIso9660,
                    "sector " + PrimaryVolumeDescriptorSector + " is not a primary volume descriptor", label);

            int recordLength = sector[156];
            if (recordLength < 34)
                return ContentResult<Iso9660Volume>.Fail(ContentError.IsoNotIso9660,
                    "the primary volume descriptor's root directory record is " + recordLength + " bytes", label);

            long rootExtent = BitConverter.ToUInt32(sector, 156 + 2);
            long rootLength = BitConverter.ToUInt32(sector, 156 + 10);
            long rootOffset = rootExtent * SectorSize;
            if (rootOffset < 0 || rootLength <= 0 || rootOffset + rootLength > length)
                return ContentResult<Iso9660Volume>.Fail(ContentError.IsoNotIso9660,
                    "the root directory (sector " + rootExtent + ", " + rootLength + " bytes) is outside the image", label);

            return ContentResult<Iso9660Volume>.Success(
                new Iso9660Volume(stream, ownsStream, label, rootOffset, rootLength));
        }

        /// <summary>Every file and directory listed in the root directory, in the image's order.</summary>
        public ContentResult<List<IsoFileEntry>> RootEntries()
        {
            if (_disposed)
                return ContentResult<List<IsoFileEntry>>.Fail(ContentError.NotFound, "the image is closed", Label);

            var list = new List<IsoFileEntry>();
            long pos = _rootOffset;
            long end = _rootOffset + _rootLength;
            var scratch = new byte[256];
            while (pos < end)
            {
                int inSector = (int)(pos % SectorSize);
                if (!ReadExactly(_stream, pos, scratch, 1))
                    return ContentResult<List<IsoFileEntry>>.Fail(ContentError.IsoNotIso9660,
                        "the root directory is truncated at 0x" + pos.ToString("x"), Label);
                int recordLength = scratch[0];
                if (recordLength == 0)
                {
                    pos += SectorSize - inSector;
                    continue;
                }
                if (recordLength > scratch.Length || recordLength > SectorSize - inSector)
                    return ContentResult<List<IsoFileEntry>>.Fail(ContentError.IsoNotIso9660,
                        "a root directory record at 0x" + pos.ToString("x") + " is " + recordLength + " bytes", Label);
                if (!ReadExactly(_stream, pos, scratch, recordLength))
                    return ContentResult<List<IsoFileEntry>>.Fail(ContentError.IsoNotIso9660,
                        "the root directory is truncated at 0x" + pos.ToString("x"), Label);

                long extent = BitConverter.ToUInt32(scratch, 2);
                long dataLength = BitConverter.ToUInt32(scratch, 10);
                bool isDirectory = (scratch[25] & 0x02) != 0;
                int nameLength = scratch[32];
                if (33 + nameLength > recordLength || extent * SectorSize + dataLength > _stream.Length)
                    return ContentResult<List<IsoFileEntry>>.Fail(ContentError.IsoNotIso9660,
                        "a root directory record at 0x" + pos.ToString("x") + " does not describe a file in this image", Label);

                if (!(nameLength == 1 && (scratch[33] == 0 || scratch[33] == 1)))
                {
                    string name = Encoding.ASCII.GetString(scratch, 33, nameLength);
                    int version = name.IndexOf(';');
                    if (version >= 0) name = name.Substring(0, version);
                    list.Add(new IsoFileEntry(name, extent * SectorSize, dataLength, isDirectory));
                }

                pos += recordLength;
            }
            return ContentResult<List<IsoFileEntry>>.Success(list);
        }

        public ContentResult<IsoFileEntry> FindInRoot(string name)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            var entries = RootEntries();
            if (!entries.Ok) return ContentResult<IsoFileEntry>.Fail(entries.Problem);
            foreach (var entry in entries.Value)
                if (!entry.IsDirectory && string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase))
                    return ContentResult<IsoFileEntry>.Success(entry);
            return ContentResult<IsoFileEntry>.Fail(ContentError.IsoEntryMissing,
                "the image's root directory has no '" + name + "'", Label);
        }

        /// <summary>Copies one file out of the image (used by tests and the wizard's preview).</summary>
        public ContentResult<byte[]> Read(IsoFileEntry entry)
        {
            if (_disposed)
                return ContentResult<byte[]>.Fail(ContentError.NotFound, "the image is closed", Label);
            if (entry.Offset < 0 || entry.Length < 0 || entry.Offset + entry.Length > _stream.Length)
                return ContentResult<byte[]>.Fail(ContentError.EntryOutsideData,
                    "'" + entry.Name + "' runs past the end of the image", Label, entry.Name);
            var bytes = new byte[entry.Length];
            if (!ReadExactly(_stream, entry.Offset, bytes))
                return ContentResult<byte[]>.Fail(ContentError.TooShort, "'" + entry.Name + "' is truncated", Label, entry.Name);
            return ContentResult<byte[]>.Success(bytes);
        }

        static bool ReadExactly(Stream stream, long offset, byte[] buffer) => ReadExactly(stream, offset, buffer, buffer.Length);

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
        }
    }
}
