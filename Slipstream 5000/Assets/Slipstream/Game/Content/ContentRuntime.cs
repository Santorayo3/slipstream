// The one place the game gets content bytes from (docs/content-pipeline.md, section 4).  It owns the
// cache and the open archive; hydrators ask it for an id and get the bytes, synchronously today and
// through a background layer later without a scene change.
using System;
using Slipstream.Content;

namespace Slipstream.Game
{
    public static class ContentRuntime
    {
        static ContentStore _store;

        /// <summary>The open store, or null before <see cref="Initialize"/> succeeded.</summary>
        public static ContentStore Store => _store;

        public static bool Ready => _store != null;

        /// <summary>Why the last <see cref="Initialize"/> failed, or null.</summary>
        public static ContentProblem LastProblem { get; private set; }

        public static ContentResult<ContentStore> Initialize(ContentSettings settings, IProgress<ContentProgress> progress = null)
        {
            Shutdown();
            LastProblem = null;

            if (settings == null)
                return Fail(ContentError.SourceUnsupported, "no content settings were supplied");

            string sourcePath = settings.ResolveSourcePath();
            if (string.IsNullOrEmpty(sourcePath))
                return Fail(ContentError.NotFound, "no content source is configured");

            var source = ContentSource.Locate(sourcePath);
            if (!source.Ok) return Fail(source.Problem);

            var cache = new ContentCache(source.Value, settings.ResolveCacheRoot());
            var opened = ContentStore.Open(cache, progress);
            if (!opened.Ok) return Fail(opened.Problem);

            _store = opened.Value;
            return opened;
        }

        public static void Shutdown()
        {
            if (_store != null)
            {
                _store.Dispose();
                _store = null;
            }
        }

        static ContentResult<ContentStore> Fail(ContentProblem problem)
        {
            LastProblem = problem;
            return ContentResult<ContentStore>.Fail(problem);
        }

        static ContentResult<ContentStore> Fail(ContentError code, string message) =>
            Fail(new ContentProblem(code, message));
    }
}
