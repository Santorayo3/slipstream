// The Unity side's whole record of the user's content: two paths, no bytes
// (docs/content-pipeline.md, section 6).  The extracted data lives outside the project
// (%LOCALAPPDATA%\Slipstream 5000\content or SLIP_CONTENT), so a copied repository stays clean and the
// build audit can prove the exclusion.
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    [CreateAssetMenu(menuName = "Slipstream/Content settings", fileName = "ContentSettings")]
    public sealed class ContentSettings : ScriptableObject
    {
        [Tooltip("Where the original CD data is: a folder (GOG install, mounted CD), SLIP*.RES, an ISO " +
                 "image, or a loose MATHS.BIN.  Left empty, SLIP_CONTENT_SOURCE or the content setup " +
                 "scene asks for it.")]
        [SerializeField] string sourcePath = "";

        [Tooltip("Overrides the cache root.  Empty means %LOCALAPPDATA%\\Slipstream 5000\\content " +
                 "(or SLIP_CONTENT).")]
        [SerializeField] string cacheRootOverride = "";

        public string SourcePath => sourcePath;
        public string CacheRootOverride => cacheRootOverride;

        /// <summary>Used by the content setup scene and the Editor tooling; never called at build time.</summary>
        public void SetPaths(string source, string cacheRoot)
        {
            sourcePath = source ?? "";
            cacheRootOverride = cacheRoot ?? "";
        }

        public string ResolveSourcePath()
        {
            if (!string.IsNullOrEmpty(sourcePath)) return sourcePath;
            return ContentPaths.SourceOverride();
        }

        public string ResolveCacheRoot()
        {
            if (!string.IsNullOrEmpty(cacheRootOverride)) return cacheRootOverride;
            return ContentPaths.DefaultRoot();
        }
    }
}
