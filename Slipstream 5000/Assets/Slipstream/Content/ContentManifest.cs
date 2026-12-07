// The cache manifest (docs/content-pipeline.md, section 4).  A small line-based file, written
// atomically: a cache directory that holds a manifest is complete, and a second run that finds a
// current one does no work at all.
//
// Grammar (UTF-8 ASCII, LF, '#' starts a comment):
//   slipstream-content 1
//   reader 1
//   source-kind folder | archive | iso | loose
//   source-path <the rest of the line>
//   archive-name SLIPCD.RES
//   archive-bytes 58778788
//   archive-sha256 <lowercase hex>
//   entry <index> <NAME> <EXT> <offset hex> <size hex>
//   extracted <FILE NAME> <size> <sha256>
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Slipstream.Content
{
    public readonly struct ManifestEntry
    {
        public int Index { get; }
        public ContentId Id { get; }
        public string Name { get; }
        public string Extension { get; }
        public long Offset { get; }
        public long Size { get; }

        public ManifestEntry(int index, ContentId id, string name, string extension, long offset, long size)
        {
            Index = index;
            Id = id;
            Name = name;
            Extension = extension;
            Offset = offset;
            Size = size;
        }

        public ContentEntryInfo ToEntryInfo() => new ContentEntryInfo(
            Id, Name, Extension, ContentFormats.EntryTypeFile, (uint)Offset, (uint)Size, Index);
    }

    public readonly struct ManifestFile
    {
        public string FileName { get; }
        public long Size { get; }
        public string Sha256 { get; }

        public ManifestFile(string fileName, long size, string sha256)
        {
            FileName = fileName;
            Size = size;
            Sha256 = sha256;
        }
    }

    public sealed class ContentManifest
    {
        public const string HeaderKey = "slipstream-content";
        public const int FormatVersion = 1;

        public ContentManifest()
        {
            ReaderVersion = ContentFormats.ReadersVersion;
            Entries = new List<ManifestEntry>();
            Extracted = new List<ManifestFile>();
        }

        public int ReaderVersion { get; set; }
        public string SourceKind { get; set; }
        public string SourcePath { get; set; }
        public string ArchiveName { get; set; }
        public long ArchiveBytes { get; set; }
        public string ArchiveSha256 { get; set; }
        public List<ManifestEntry> Entries { get; }
        public List<ManifestFile> Extracted { get; }

        public bool TryGetEntry(ContentId id, out ManifestEntry entry)
        {
            foreach (var e in Entries)
            {
                if (e.Id == id)
                {
                    entry = e;
                    return true;
                }
            }
            entry = default(ManifestEntry);
            return false;
        }

        public bool TryGetFile(ContentId id, out ManifestFile file)
        {
            string name = id.FileName;
            foreach (var f in Extracted)
            {
                if (string.Equals(f.FileName, name, StringComparison.OrdinalIgnoreCase))
                {
                    file = f;
                    return true;
                }
            }
            file = default(ManifestFile);
            return false;
        }

        public string Serialize()
        {
            var sb = new StringBuilder(64 + Entries.Count * 40 + Extracted.Count * 80);
            sb.Append(HeaderKey).Append(' ').Append(FormatVersion).Append('\n');
            sb.Append("reader ").Append(ReaderVersion).Append('\n');
            sb.Append("source-kind ").Append(SourceKind ?? "unknown").Append('\n');
            sb.Append("source-path ").Append(SourcePath ?? "").Append('\n');
            sb.Append("archive-name ").Append(ArchiveName ?? "").Append('\n');
            sb.Append("archive-bytes ").Append(ArchiveBytes).Append('\n');
            sb.Append("archive-sha256 ").Append(ArchiveSha256 ?? "").Append('\n');
            foreach (var e in Entries)
            {
                sb.Append("entry ").Append(e.Index).Append(' ').Append(e.Name.TrimEnd(' ')).Append(' ')
                  .Append(e.Extension).Append(" 0x").Append(e.Offset.ToString("x")).Append(" 0x")
                  .Append(e.Size.ToString("x")).Append('\n');
            }
            foreach (var f in Extracted)
            {
                sb.Append("extracted ").Append(f.FileName).Append(' ').Append(f.Size).Append(' ')
                  .Append(f.Sha256).Append('\n');
            }
            return sb.ToString();
        }

        public static ContentResult<ContentManifest> Parse(string text, string label = "manifest")
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            var manifest = new ContentManifest();
            bool header = false;

            string[] lines = text.Split('\n');
            for (int lineNumber = 0; lineNumber < lines.Length; lineNumber++)
            {
                string line = lines[lineNumber].TrimEnd('\r');
                if (line.Length == 0 || line[0] == '#') continue;

                if (!header)
                {
                    string[] head = line.Split(' ');
                    int version;
                    if (head.Length != 2 || head[0] != HeaderKey ||
                        !int.TryParse(head[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out version))
                        return Fail(label, lineNumber, "the first line is not '" + HeaderKey + " <version>'");
                    if (version != FormatVersion)
                        return Fail(label, lineNumber,
                            "the manifest is format " + version + "; this reader writes and reads " + FormatVersion);
                    header = true;
                    continue;
                }

                string key;
                string rest;
                int space = line.IndexOf(' ');
                if (space < 0) { key = line; rest = ""; }
                else { key = line.Substring(0, space); rest = line.Substring(space + 1); }

                switch (key)
                {
                    case "reader":
                        int reader;
                        if (!int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out reader))
                            return Fail(label, lineNumber, "the reader version is not a number");
                        manifest.ReaderVersion = reader;
                        break;
                    case "source-kind":
                        manifest.SourceKind = rest;
                        break;
                    case "source-path":
                        manifest.SourcePath = rest;
                        break;
                    case "archive-name":
                        manifest.ArchiveName = rest;
                        break;
                    case "archive-bytes":
                        long bytes;
                        if (!long.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out bytes))
                            return Fail(label, lineNumber, "the archive's size is not a number");
                        manifest.ArchiveBytes = bytes;
                        break;
                    case "archive-sha256":
                        manifest.ArchiveSha256 = rest.Trim();
                        break;
                    case "entry":
                    {
                        string[] parts = rest.Split(' ');
                        if (parts.Length != 5)
                            return Fail(label, lineNumber, "an entry line needs index, name, extension, offset and size");
                        int index;
                        long offset, size;
                        if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out index) ||
                            !TryHex(parts[3], out offset) || !TryHex(parts[4], out size))
                            return Fail(label, lineNumber, "an entry line's index, offset or size is not a number");
                        if (parts[1].Length == 0 || parts[2].Length == 0 || parts[2][0] != '.')
                            return Fail(label, lineNumber, "an entry line's name or extension is malformed");
                        manifest.Entries.Add(new ManifestEntry(index, ContentId.FromEntry(parts[1], parts[2]),
                            parts[1], parts[2], offset, size));
                        break;
                    }
                    case "extracted":
                    {
                        string[] parts = rest.Split(' ');
                        if (parts.Length != 3)
                            return Fail(label, lineNumber, "an extracted line needs a file name, a size and a hash");
                        long size;
                        if (!long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out size))
                            return Fail(label, lineNumber, "an extracted line's size is not a number");
                        if (parts[2].Length != 64)
                            return Fail(label, lineNumber, "an extracted line's hash is not 64 hex characters");
                        manifest.Extracted.Add(new ManifestFile(parts[0], size, parts[2]));
                        break;
                    }
                    default:
                        break;   // a key a later reader added: ignore it, the version guards the rest
                }
            }

            if (!header) return Fail(label, 0, "the file is empty");
            if (manifest.ArchiveSha256 == null)
                return Fail(label, 0, "the manifest does not record the archive's hash");
            return ContentResult<ContentManifest>.Success(manifest);
        }

        static bool TryHex(string text, out long value)
        {
            value = 0;
            if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text.Substring(2);
            return long.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }

        static ContentResult<ContentManifest> Fail(string label, int lineNumber, string message) =>
            ContentResult<ContentManifest>.Fail(ContentError.ManifestCorrupt,
                message + " (line " + (lineNumber + 1) + ")", label);
    }
}
