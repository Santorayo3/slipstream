// The extraction cache (docs/content-pipeline.md, section 4).
//
// The cache lives outside the repository: %LOCALAPPDATA%\Slipstream 5000\content by default, or
// whatever SLIP_CONTENT names (tests and CI use their own directory).  It is keyed by the archive's
// SHA-256, described by manifest.txt, and a second run that finds a current manifest does no work.
// Nothing here ever writes into Assets/.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Slipstream.Content
{
    public enum ContentCacheStatus
    {
        Created,
        AlreadyCurrent,
        Repaired,
    }

    public readonly struct ContentProgress
    {
        public string Stage { get; }
        public string Entry { get; }
        public int Done { get; }
        public int Total { get; }

        public ContentProgress(string stage, string entry, int done, int total)
        {
            Stage = stage;
            Entry = entry;
            Done = done;
            Total = total;
        }

        public override string ToString() =>
            Stage + ": " + (Entry ?? "") + " " + Done + "/" + Total;
    }

    public sealed class ContentCacheResult
    {
        public ContentCacheResult(ContentCacheStatus status, string directory, string manifestPath, ContentManifest manifest)
        {
            Status = status;
            Directory = directory;
            ManifestPath = manifestPath;
            Manifest = manifest;
        }

        public ContentCacheStatus Status { get; }
        public string Directory { get; }
        public string ManifestPath { get; }
        public ContentManifest Manifest { get; }
    }

    public static class ContentPaths
    {
        /// <summary>Overrides the cache root (not a subdirectory of it).</summary>
        public const string CacheRootVariable = "SLIP_CONTENT";
        /// <summary>Points a test or a tool at the user's copy without changing the cache root.</summary>
        public const string SourceVariable = "SLIP_CONTENT_SOURCE";
        /// <summary>RecompLauncher's {data} folder (docs: "Where your game writes").</summary>
        public const string RecompLauncherDataVariable = "RECOMPLAUNCHER_DATA";

        public const string FolderName = "Slipstream 5000";
        public const string ContentFolder = "content";
        public const string CacheFolder = "cache";
        public const string EntriesFolder = "entries";
        public const string ManifestFileName = "manifest.txt";

        /// <summary>
        /// The root the game's own layer picked for the cache - in a player the <c>content</c> folder
        /// beside the executable, so a built game stays portable (<c>ContentPreview.PortableCacheRoot</c>).
        /// <c>SLIP_CONTENT</c> still wins over it; when this is null the cache lives under
        /// %LOCALAPPDATA% as the Editor's does.
        /// </summary>
        public static string GameRoot { get; set; }

        public static string DefaultRoot()
        {
            string overridden = Environment.GetEnvironmentVariable(CacheRootVariable);
            if (!string.IsNullOrEmpty(overridden))
            {
                try { return Path.GetFullPath(overridden); }
                catch (Exception) { /* fall through to the default */ }
            }
            string data = Environment.GetEnvironmentVariable(RecompLauncherDataVariable);
            if (!string.IsNullOrEmpty(data))
            {
                try { return Path.Combine(Path.GetFullPath(data), CacheFolder, ContentFolder); }
                catch (Exception) { /* fall through to the default */ }
            }
            if (!string.IsNullOrEmpty(GameRoot)) return GameRoot;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, FolderName, ContentFolder);
        }

        public static string SourceOverride() => Environment.GetEnvironmentVariable(SourceVariable);

        // ---- the baked-asset layer (docs/asset-pipeline.md) -------------------------------------

        /// <summary>
        /// The one project-relative folder baked assets may live in.  The baker writes there, the build
        /// strip treats every reference under it as generated, and the audit refuses to ship or track it -
        /// three independent users of one constant.
        /// </summary>
        public const string BakedRoot = "Assets/Generated";

        /// <summary>True for a project-relative asset path inside <see cref="BakedRoot"/> (either slash).</summary>
        public static bool IsBakedAssetPath(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return false;
            string path = assetPath.Replace('\\', '/');
            return path.StartsWith(BakedRoot + "/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>A path under the baked root, e.g. <c>BakedPath("Meshes", "racer0.shp.asset")</c>.</summary>
        public static string BakedPath(params string[] parts)
        {
            if (parts == null || parts.Length == 0) return BakedRoot;
            var text = new StringBuilder(BakedRoot);
            foreach (string part in parts)
            {
                if (string.IsNullOrEmpty(part)) continue;
                text.Append('/').Append(part.Replace('\\', '/').Trim('/'));
            }
            return text.ToString();
        }
    }

    public sealed class ContentCache
    {
        readonly ContentSource _source;
        readonly string _root;
        string _directory;

        public ContentCache(ContentSource source, string root = null)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            _root = string.IsNullOrEmpty(root) ? ContentPaths.DefaultRoot() : Path.GetFullPath(root);
        }

        public ContentSource Source => _source;
        public string Root => _root;
        /// <summary>The cache directory for this source; known after <see cref="Extract"/>.</summary>
        public string Directory => _directory;
        public ContentManifest Manifest { get; private set; }
        public ContentRegistry Registry { get; private set; }

        public ContentResult<ResArchive> OpenArchive() => _source.OpenArchive();

        /// <summary>
        /// Validates the source, extracts the required entries into the cache and writes the manifest.
        /// Idempotent: a current cache returns <see cref="ContentCacheStatus.AlreadyCurrent"/> without
        /// touching a file.
        /// </summary>
        public ContentResult<ContentCacheResult> Extract(IProgress<ContentProgress> progress = null,
                                                         IReadOnlyList<ContentId> required = null,
                                                         bool includeOptional = true)
        {
            if (required == null) required = ContentRequirements.V1TierA;
            if (_source.Kind == ContentSourceKind.LooseMaths) return ExtractLoose(progress, required);

            var opened = _source.OpenArchive();
            if (!opened.Ok) return ContentResult<ContentCacheResult>.Fail(opened.Problem);

            using (var archive = opened.Value)
            {
                progress?.Report(new ContentProgress("hash", _source.ArchiveName, 0, 1));
                var sha = archive.ComputeSha256();
                if (!sha.Ok) return ContentResult<ContentCacheResult>.Fail(sha.Problem);

                var registry = ContentRegistry.FromArchive(archive);
                Registry = registry;
                var missing = registry.Missing(required);
                if (missing.Count > 0)
                    return ContentResult<ContentCacheResult>.Fail(ContentError.MissingEntry,
                        "the archive does not contain the entry '" + missing[0].FileName + "'" +
                        (missing.Count > 1 ? " (and " + (missing.Count - 1) + " more)" : "") +
                        "; point the content setup at the CD's SLIPCD.RES", _source.ArchivePath,
                        missing[0].FileName);

                var extraction = new List<ContentId>(required);
                if (includeOptional)
                    foreach (var id in ContentRequirements.V1Optional)
                        if (registry.Contains(id)) extraction.Add(id);

                _directory = Path.Combine(_root, sha.Value.Substring(0, 16));
                string manifestPath = Path.Combine(_directory, ContentPaths.ManifestFileName);

                progress?.Report(new ContentProgress("check", manifestPath, 0, 1));
                var current = LoadCurrent(manifestPath, required);
                if (current != null)
                {
                    Manifest = current;
                    return ContentResult<ContentCacheResult>.Success(
                        new ContentCacheResult(ContentCacheStatus.AlreadyCurrent, _directory, manifestPath, current));
                }

                bool hadManifest = File.Exists(manifestPath);
                var manifest = new ContentManifest
                {
                    ReaderVersion = ContentFormats.ReadersVersion,
                    SourceKind = KindName(_source.Kind),
                    SourcePath = _source.ArchivePath,
                    ArchiveName = _source.ArchiveName,
                    ArchiveBytes = archive.Length,
                    ArchiveSha256 = sha.Value,
                };
                foreach (var entry in archive.Entries)
                    manifest.Entries.Add(new ManifestEntry(entry.Index, entry.Id, entry.Name.TrimEnd(' '),
                                                           entry.Extension, entry.Offset, entry.Size));

                string entriesDirectory = Path.Combine(_directory, ContentPaths.EntriesFolder);
                try
                {
                    System.IO.Directory.CreateDirectory(entriesDirectory);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    return ContentResult<ContentCacheResult>.Fail(ContentError.CacheWriteFailed, e.Message, entriesDirectory);
                }

                var written = new List<ManifestFile>(extraction.Count);
                int done = 0;
                foreach (var id in extraction)
                {
                    progress?.Report(new ContentProgress("extract", id.FileName, done, extraction.Count));
                    var bytes = archive.Read(id);
                    if (!bytes.Ok) return ContentResult<ContentCacheResult>.Fail(bytes.Problem);

                    string target = Path.Combine(entriesDirectory, id.FileName);
                    var writeError = WriteAtomic(target, bytes.Value);
                    if (writeError != null)
                        return ContentResult<ContentCacheResult>.Fail(ContentError.CacheWriteFailed, writeError, target);

                    written.Add(new ManifestFile(id.FileName, bytes.Value.LongLength, Sha256Hex(bytes.Value)));
                    done++;
                    progress?.Report(new ContentProgress("extract", id.FileName, done, extraction.Count));
                }
                manifest.Extracted.AddRange(written);

                progress?.Report(new ContentProgress("manifest", manifestPath, 0, 1));
                var manifestError = WriteAtomic(manifestPath, Encoding.UTF8.GetBytes(manifest.Serialize()));
                if (manifestError != null)
                    return ContentResult<ContentCacheResult>.Fail(ContentError.CacheWriteFailed, manifestError, manifestPath);

                Manifest = manifest;
                var status = hadManifest ? ContentCacheStatus.Repaired : ContentCacheStatus.Created;
                progress?.Report(new ContentProgress("done", manifestPath, extraction.Count, extraction.Count));
                return ContentResult<ContentCacheResult>.Success(
                    new ContentCacheResult(status, _directory, manifestPath, manifest));
            }
        }

        ContentResult<ContentCacheResult> ExtractLoose(IProgress<ContentProgress> progress, IReadOnlyList<ContentId> required)
        {
            foreach (var id in required)
                if (id != ContentRequirements.MathsBin)
                    return ContentResult<ContentCacheResult>.Fail(ContentError.MissingEntry,
                        "a loose MATHS.BIN contains only '" + ContentRequirements.MathsBin.FileName +
                        "'; '" + id.FileName + "' needs the CD's SLIPCD.RES", _source.MathsBinPath, id.FileName);

            byte[] bytes;
            try { bytes = File.ReadAllBytes(_source.MathsBinPath); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return ContentResult<ContentCacheResult>.Fail(ContentError.NotFound, e.Message, _source.MathsBinPath);
            }

            string sha = Sha256Hex(bytes);
            _directory = Path.Combine(_root, sha.Substring(0, 16));
            string manifestPath = Path.Combine(_directory, ContentPaths.ManifestFileName);
            string entriesDirectory = Path.Combine(_directory, ContentPaths.EntriesFolder);

            var registry = ContentRegistry.FromEntries(new[]
            {
                new ContentEntryInfo(ContentRequirements.MathsBin, "MATHS", ".BIN", ContentFormats.EntryTypeFile,
                                     0, (uint)bytes.Length, 0),
            });
            Registry = registry;

            var current = LoadCurrent(manifestPath, required);
            if (current != null)
            {
                Manifest = current;
                return ContentResult<ContentCacheResult>.Success(
                    new ContentCacheResult(ContentCacheStatus.AlreadyCurrent, _directory, manifestPath, current));
            }

            bool hadManifest = File.Exists(manifestPath);
            progress?.Report(new ContentProgress("extract", "MATHS.BIN", 0, 1));
            try { System.IO.Directory.CreateDirectory(entriesDirectory); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return ContentResult<ContentCacheResult>.Fail(ContentError.CacheWriteFailed, e.Message, entriesDirectory);
            }
            string target = Path.Combine(entriesDirectory, ContentRequirements.MathsBin.FileName);
            var writeError = WriteAtomic(target, bytes);
            if (writeError != null)
                return ContentResult<ContentCacheResult>.Fail(ContentError.CacheWriteFailed, writeError, target);

            var manifest = new ContentManifest
            {
                ReaderVersion = ContentFormats.ReadersVersion,
                SourceKind = KindName(ContentSourceKind.LooseMaths),
                SourcePath = _source.MathsBinPath,
                ArchiveName = "MATHS.BIN",
                ArchiveBytes = bytes.LongLength,
                ArchiveSha256 = sha,
            };
            manifest.Entries.Add(new ManifestEntry(0, ContentRequirements.MathsBin, "MATHS", ".BIN", 0, bytes.LongLength));
            manifest.Extracted.Add(new ManifestFile(ContentRequirements.MathsBin.FileName, bytes.LongLength, sha));

            var manifestError = WriteAtomic(manifestPath, Encoding.UTF8.GetBytes(manifest.Serialize()));
            if (manifestError != null)
                return ContentResult<ContentCacheResult>.Fail(ContentError.CacheWriteFailed, manifestError, manifestPath);

            Manifest = manifest;
            progress?.Report(new ContentProgress("done", manifestPath, 1, 1));
            return ContentResult<ContentCacheResult>.Success(new ContentCacheResult(
                hadManifest ? ContentCacheStatus.Repaired : ContentCacheStatus.Created, _directory, manifestPath, manifest));
        }

        /// <summary>The manifest when it is current for this source and every required file is present.</summary>
        ContentManifest LoadCurrent(string manifestPath, IReadOnlyList<ContentId> required)
        {
            if (!File.Exists(manifestPath)) return null;
            string text;
            try { text = File.ReadAllText(manifestPath, Encoding.UTF8); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }

            var parsed = ContentManifest.Parse(text, manifestPath);
            if (!parsed.Ok) return null;
            var manifest = parsed.Value;
            if (manifest.ReaderVersion != ContentFormats.ReadersVersion) return null;

            string entriesDirectory = Path.Combine(_directory, ContentPaths.EntriesFolder);
            foreach (var file in manifest.Extracted)
            {
                var info = new FileInfo(Path.Combine(entriesDirectory, file.FileName));
                if (!info.Exists || info.Length != file.Size) return null;
            }
            foreach (var id in required)
            {
                ManifestFile file;
                if (!manifest.TryGetFile(id, out file)) return null;
                if (!File.Exists(Path.Combine(entriesDirectory, file.FileName))) return null;
            }
            return manifest;
        }

        /// <summary>The extracted file's path, or null when the entry is not in the cache.</summary>
        public string EntryPath(ContentId id)
        {
            if (_directory == null || Manifest == null) return null;
            ManifestFile file;
            if (!Manifest.TryGetFile(id, out file)) return null;
            return Path.Combine(_directory, ContentPaths.EntriesFolder, file.FileName);
        }

        static string KindName(ContentSourceKind kind)
        {
            switch (kind)
            {
                case ContentSourceKind.Folder: return "folder";
                case ContentSourceKind.ArchiveFile: return "archive";
                case ContentSourceKind.IsoImage: return "iso";
                default: return "loose";
            }
        }

        /// <summary>Writes through a temporary file so a half-written entry never looks extracted.</summary>
        static string WriteAtomic(string path, byte[] bytes)
        {
            string temp = path + ".tmp";
            try
            {
                File.WriteAllBytes(temp, bytes);
                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);
                return null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (Exception) { /* the original failure is what matters */ }
                return e.Message;
            }
        }

        public static string Sha256Hex(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                var sb = new StringBuilder(64);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
