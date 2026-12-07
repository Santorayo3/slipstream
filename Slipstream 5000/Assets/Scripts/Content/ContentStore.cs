// The runtime face of the cache (docs/content-pipeline.md, section 4).
//
// ReadAsync is the member hydration components call.  Today it completes synchronously over the
// extracted file (or the archive when the entry was not extracted); a later background or bundle
// layer can replace the implementation without touching a scene - that is why the async shape is on
// the interface from the start.
using System;
using System.IO;
using System.Threading.Tasks;

namespace Slipstream.Content
{
    public interface IContentStore
    {
        ContentRegistry Registry { get; }
        Task<ContentResult<byte[]>> ReadAsync(ContentId id);
        bool TryRead(ContentId id, out byte[] bytes, out ContentProblem problem);
        /// <summary>The extracted file, or null when the entry was not extracted.</summary>
        string ExtractedPath(ContentId id);
    }

    public sealed class ContentStore : IContentStore, IDisposable
    {
        readonly ContentCache _cache;
        readonly ResArchive _archive;
        readonly object _gate = new object();
        bool _disposed;

        ContentStore(ContentCache cache, ResArchive archive)
        {
            _cache = cache;
            _archive = archive;
        }

        /// <summary>Extracts (or re-uses) the cache and opens the archive for on-demand reads.</summary>
        public static ContentResult<ContentStore> Open(ContentCache cache, IProgress<ContentProgress> progress = null,
                                                       System.Collections.Generic.IReadOnlyList<ContentId> required = null)
        {
            if (cache == null) throw new ArgumentNullException(nameof(cache));
            var extracted = cache.Extract(progress, required);
            if (!extracted.Ok) return ContentResult<ContentStore>.Fail(extracted.Problem);

            ResArchive archive = null;
            var opened = cache.OpenArchive();
            if (opened.Ok) archive = opened.Value;
            else if (cache.Source.Kind != ContentSourceKind.LooseMaths)
            {
                // a broken archive is a real problem; a loose MATHS.BIN simply has none
                return ContentResult<ContentStore>.Fail(opened.Problem);
            }
            return ContentResult<ContentStore>.Success(new ContentStore(cache, archive));
        }

        public ContentRegistry Registry => _cache.Registry;

        /// <summary>The extraction manifest: source kind, archive hash and the entry list (the baker records it).</summary>
        public ContentManifest Manifest => _cache.Manifest;

        public string ExtractedPath(ContentId id) => _cache.EntryPath(id);

        public ContentResult<byte[]> Read(ContentId id)
        {
            if (_disposed)
                return ContentResult<byte[]>.Fail(ContentError.NotFound, "the store is closed");

            string path = ExtractedPath(id);
            if (path != null)
            {
                try { return ContentResult<byte[]>.Success(File.ReadAllBytes(path)); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    return ContentResult<byte[]>.Fail(ContentError.CacheIncomplete, e.Message, path, id.FileName);
                }
            }

            if (_archive == null)
                return ContentResult<byte[]>.Fail(ContentError.MissingEntry,
                    "'" + id.FileName + "' was not extracted and there is no archive to read it from");

            lock (_gate) return _archive.Read(id);
        }

        public Task<ContentResult<byte[]>> ReadAsync(ContentId id) => Task.FromResult(Read(id));

        public bool TryRead(ContentId id, out byte[] bytes, out ContentProblem problem)
        {
            var result = Read(id);
            bytes = result.Ok ? result.Value : null;
            problem = result.Problem;
            return result.Ok;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_archive != null) _archive.Dispose();
        }
    }
}
