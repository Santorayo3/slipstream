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
        public const string SettingsAssetPath = "Assets/Slipstream/Content/ContentSettings.asset";

        /// <summary>Starts ContentRuntime from the given settings (or the project's settings asset).</summary>
        public static bool EnsureStarted(ContentSettings settings)
        {
            if (ContentRuntime.Ready) return true;

            var resolved = settings;
#if UNITY_EDITOR
            if (resolved == null)
                resolved = UnityEditor.AssetDatabase.LoadAssetAtPath<ContentSettings>(SettingsAssetPath);
#else
            if (resolved == null)
                resolved = Resources.Load<ContentSettings>("ContentSettings");
#endif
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
    }
}
