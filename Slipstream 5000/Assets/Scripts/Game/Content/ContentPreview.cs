// Opening the content source for a preview scene (docs/content-pipeline.md section 6).
//
// A hydrator would otherwise have to care whether something else started ContentRuntime; this keeps
// the answer in one place.  The settings asset holds paths only, so a scene may reference it without
// putting a byte of original content into a build.
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    public static class ContentPreview
    {
        public const string SettingsAssetPath = "Assets/Scripts/Content/ContentSettings.asset";

        /// <summary>Starts ContentRuntime from the given settings (or the project's settings asset).</summary>
        public static bool EnsureStarted(ContentSettings settings)
        {
            if (ContentRuntime.Ready) return true;

            var resolved = ResolveSettings(settings);
            if (resolved == null)
            {
                Debug.LogError("Slipstream content: no content settings are available (" + SettingsAssetPath + ")");
                return false;
            }

            var opened = ContentRuntime.Initialize(resolved);
            if (!opened.Ok)
            {
                Debug.LogError("Slipstream content: " + opened.Problem);
                return false;
            }
            return true;
        }

        /// <summary>The user's content path as the settings resolve it (a folder, a .RES or an ISO).</summary>
        public static string ResolveSourcePath(ContentSettings settings = null) =>
            ResolveSettings(settings)?.ResolveSourcePath() ?? "";

        static ContentSettings ResolveSettings(ContentSettings settings)
        {
            var resolved = settings;
#if UNITY_EDITOR
            if (resolved == null)
                resolved = UnityEditor.AssetDatabase.LoadAssetAtPath<ContentSettings>(SettingsAssetPath);
#else
            if (resolved == null)
                resolved = Resources.Load<ContentSettings>("ContentSettings");
#endif
            // SLIP_CONTENT_SOURCE points a headless run (or a test) at the user's copy without a settings
            // asset in the build; ContentSettings falls back to that variable itself, so an empty
            // instance is enough.
            if (resolved == null && !string.IsNullOrEmpty(ContentPaths.SourceOverride()))
                resolved = ScriptableObject.CreateInstance<ContentSettings>();

#if UNITY_EDITOR
            // A checkout keeps the user's copy next to the project (res/game, git-ignored).  When the
            // settings asset names no source, that folder is the obvious one to try; a runtime copy of
            // the settings is used so the committed asset is never rewritten.
            if (resolved != null && string.IsNullOrEmpty(resolved.ResolveSourcePath()))
            {
                string guess = System.IO.Path.GetFullPath(
                    System.IO.Path.Combine(Application.dataPath, "..", "..", "res", "game"));
                if (System.IO.Directory.Exists(guess) || System.IO.File.Exists(guess))
                {
                    var copy = ScriptableObject.CreateInstance<ContentSettings>();
                    copy.SetPaths(guess, resolved.CacheRootOverride);
                    resolved = copy;
                }
            }
#endif
            return resolved;
        }
    }
}
