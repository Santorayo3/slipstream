// Where the original data comes from (docs/content-pipeline.md, section 3): a folder (a GOG
// install, a mounted CD, an extracted CD), a single archive, an ISO 9660 image, or a loose
// MATHS.BIN.  The game is CD-only, so SLIPCD.RES comes first: it is the only archive with the
// MATHS.BIN the simulation needs.
using System;
using System.Collections.Generic;
using System.IO;

namespace Slipstream.Content
{
    public enum ContentSourceKind
    {
        Folder,
        ArchiveFile,
        IsoImage,
        LooseMaths,
    }

    public sealed class ContentSource
    {
        /// <summary>The original's own preference order; SLIPCD.RES first because it carries MATHS.BIN.</summary>
        public static readonly string[] ArchivePreference =
        {
            "SLIPCD.RES", "SLIPSTRM.RES", "SLIPMAX.RES", "SLIPMED.RES", "SLIPMIN.RES",
        };

        ContentSource(ContentSourceKind kind, string root, string archivePath, string archiveName, string isoPath,
                      string mathsPath)
        {
            Kind = kind;
            Root = root;
            ArchivePath = archivePath;
            ArchiveName = archiveName;
            ImagePath = isoPath;
            MathsBinPath = mathsPath;
        }

        public ContentSourceKind Kind { get; }
        /// <summary>The directory, archive or image the user pointed at.</summary>
        public string Root { get; }
        /// <summary>The resolved .RES file on disk, when there is one.</summary>
        public string ArchivePath { get; }
        /// <summary>The archive's name: "SLIPCD.RES", or "MATHS.BIN" for a loose source.</summary>
        public string ArchiveName { get; }
        /// <summary>The ISO image, when <see cref="Kind"/> is <see cref="ContentSourceKind.IsoImage"/>.</summary>
        public string ImagePath { get; }
        /// <summary>A loose MATHS.BIN, when <see cref="Kind"/> is <see cref="ContentSourceKind.LooseMaths"/>.</summary>
        public string MathsBinPath { get; }

        public override string ToString() => Kind + ": " + Root + (ArchiveName != null ? " (" + ArchiveName + ")" : "");

        /// <summary>
        /// Accepts a directory, a .RES file, a MATHS.BIN, or an ISO 9660 image.  Nothing is opened for
        /// writing and nothing is extracted here.
        /// </summary>
        public static ContentResult<ContentSource> Locate(string path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (path.Length == 0)
                return ContentResult<ContentSource>.Fail(ContentError.NotFound, "the path is empty");

            string full;
            try { full = Path.GetFullPath(path); }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
            {
                return ContentResult<ContentSource>.Fail(ContentError.NotFound, e.Message, path);
            }

            if (Directory.Exists(full)) return LocateFolder(full);
            if (!File.Exists(full)) return ContentResult<ContentSource>.Fail(ContentError.NotFound, "no such file or directory", full);
            return LocateFile(full);
        }

        static ContentResult<ContentSource> LocateFolder(string directory)
        {
            string archive = FindFile(directory, ArchivePreference);
            if (archive != null)
            {
                return ContentResult<ContentSource>.Success(
                    new ContentSource(ContentSourceKind.Folder, directory, archive, Path.GetFileName(archive), null, null));
            }
            string maths = FindFile(directory, new[] { "MATHS.BIN" });
            if (maths != null)
                return ContentResult<ContentSource>.Success(
                    new ContentSource(ContentSourceKind.LooseMaths, directory, null, "MATHS.BIN", null, maths));

            return ContentResult<ContentSource>.Fail(ContentError.SourceUnsupported,
                "the folder holds none of " + string.Join(", ", ArchivePreference) + " and no MATHS.BIN", directory);
        }

        static ContentResult<ContentSource> LocateFile(string file)
        {
            string name = Path.GetFileName(file);
            if (string.Equals(Path.GetExtension(file), ".RES", StringComparison.OrdinalIgnoreCase))
                return ContentResult<ContentSource>.Success(
                    new ContentSource(ContentSourceKind.ArchiveFile, file, file, name, null, null));

            if (LooksLikeLooseMaths(file))
                return ContentResult<ContentSource>.Success(
                    new ContentSource(ContentSourceKind.LooseMaths, file, null, "MATHS.BIN", null, file));

            var volume = Iso9660Volume.Open(file);
            if (volume.Ok)
            {
                using (volume.Value)
                {
                    var entry = volume.Value.FindInRoot("SLIPCD.RES");
                    if (entry.Ok)
                        return ContentResult<ContentSource>.Success(
                            new ContentSource(ContentSourceKind.IsoImage, file, null, "SLIPCD.RES", file, null));
                    foreach (string candidate in ArchivePreference)
                    {
                        if (candidate == "SLIPCD.RES") continue;
                        if (volume.Value.FindInRoot(candidate).Ok)
                            return ContentResult<ContentSource>.Success(
                                new ContentSource(ContentSourceKind.IsoImage, file, null, candidate, file, null));
                    }
                    return ContentResult<ContentSource>.Fail(ContentError.IsoEntryMissing,
                        "the image has an ISO 9660 root directory but none of " + string.Join(", ", ArchivePreference),
                        file);
                }
            }

            return ContentResult<ContentSource>.Fail(ContentError.SourceUnsupported,
                "not a .RES archive, not MATHS.BIN and not an ISO 9660 image (" + volume.Problem.Message + ")", file);
        }

        static bool LooksLikeLooseMaths(string file)
        {
            if (string.Equals(Path.GetFileName(file), "MATHS.BIN", StringComparison.OrdinalIgnoreCase))
                return LooksLikeLooseMathsHeader(file);
            if (!string.Equals(Path.GetExtension(file), ".BIN", StringComparison.OrdinalIgnoreCase)) return false;
            return LooksLikeLooseMathsHeader(file);
        }

        static bool LooksLikeLooseMathsHeader(string file)
        {
            try
            {
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (stream.Length < 8) return false;
                    var header = new byte[6];
                    if (stream.Read(header, 0, header.Length) != header.Length) return false;
                    return ContentFormats.LooksLikeLooseMathsBin(header, stream.Length);
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        static string FindFile(string directory, IEnumerable<string> names)
        {
            foreach (string wanted in names)
            {
                string direct = Path.Combine(directory, wanted);
                if (File.Exists(direct)) return direct;
            }
            string[] files;
            try { files = Directory.GetFiles(directory); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            foreach (string wanted in names)
            {
                foreach (string file in files)
                    if (string.Equals(Path.GetFileName(file), wanted, StringComparison.OrdinalIgnoreCase))
                        return file;
            }
            return null;
        }

        /// <summary>Opens the archive this source resolved, ready for reading entries.</summary>
        public ContentResult<ResArchive> OpenArchive()
        {
            if (Kind == ContentSourceKind.LooseMaths)
                return ContentResult<ResArchive>.Fail(ContentError.MissingEntry,
                    "a loose MATHS.BIN is not an archive; point at the CD's SLIPCD.RES for the rest of the data",
                    MathsBinPath, "MATHS.BIN");

            if (Kind == ContentSourceKind.IsoImage)
            {
                var volume = Iso9660Volume.Open(ImagePath);
                if (!volume.Ok) return ContentResult<ResArchive>.Fail(volume.Problem);
                var entry = volume.Value.FindInRoot(ArchiveName);
                if (!entry.Ok)
                {
                    volume.Value.Dispose();
                    return ContentResult<ResArchive>.Fail(entry.Problem);
                }
                var archive = ResArchive.Open(volume.Value.Stream, entry.Value.Offset, entry.Value.Length,
                                              ArchiveName, volume.Value);
                if (!archive.Ok) volume.Value.Dispose();
                return archive;
            }

            return ResArchive.Open(ArchivePath);
        }
    }
}
