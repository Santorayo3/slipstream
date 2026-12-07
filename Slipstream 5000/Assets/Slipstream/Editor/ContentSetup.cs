// The Editor side of the source picker (docs/content-pipeline.md, section 3): choose the user's copy
// once, extract it into the cache and report exactly what happened.  Driven from the menu or, in a
// script, through Slipstream.Editor.ContentSetup.Extract:
//
//   unity command script eval --code 'Slipstream.Editor.ContentSetup.Extract("D:\\Games\\Slipstream 5000", null);'
using System;
using Slipstream.Content;
using Slipstream.Game;
using UnityEditor;
using Debug = UnityEngine.Debug;

namespace Slipstream.Editor
{
    public static class ContentSetup
    {
        public const string SettingsFolder = "Assets/Slipstream/Content";
        public const string SettingsPath = SettingsFolder + "/ContentSettings.asset";

        [MenuItem("Slipstream/Extract original content...")]
        public static void PickSourceAndExtract()
        {
            string picked = EditorUtility.OpenFolderPanel(
                "Where is Slipstream 5000 installed (the CD folder, the GOG folder or a mounted CD)?", "", "");
            if (string.IsNullOrEmpty(picked)) return;

            var settings = GetOrCreateSettings();
            var result = Extract(picked, settings.ResolveCacheRoot());
            if (result == null) return;

            settings.SetPaths(picked, settings.CacheRootOverride);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            Debug.Log("Slipstream: content cached in " + result.Directory + " (" + result.Status + ")");
        }

        /// <summary>Extracts <paramref name="sourcePath"/> into the cache and returns the result, or null on failure.</summary>
        public static ContentCacheResult Extract(string sourcePath, string cacheRoot)
        {
            var source = ContentSource.Locate(sourcePath);
            if (!source.Ok)
            {
                Debug.LogError("Slipstream content: " + source.Problem);
                return null;
            }

            var cache = new ContentCache(source.Value, cacheRoot);
            var progress = new LoggingProgress();
            var result = cache.Extract(progress);
            if (!result.Ok)
            {
                Debug.LogError("Slipstream content: " + result.Problem);
                return null;
            }

            var manifest = result.Value.Manifest;
            Debug.Log("Slipstream content: " + source.Value.Kind + " " + source.Value.ArchiveName +
                      ", " + manifest.Entries.Count + " entries, " + manifest.Extracted.Count +
                      " extracted, archive sha256 " + manifest.ArchiveSha256.Substring(0, 16) + "...");
            return result.Value;
        }

        public static ContentSettings GetOrCreateSettings()
        {
            var settings = AssetDatabase.LoadAssetAtPath<ContentSettings>(SettingsPath);
            if (settings != null) return settings;

            if (!AssetDatabase.IsValidFolder(SettingsFolder))
                AssetDatabase.CreateFolder("Assets/Slipstream", "Content");
            settings = UnityEngine.ScriptableObject.CreateInstance<ContentSettings>();
            AssetDatabase.CreateAsset(settings, SettingsPath);
            AssetDatabase.SaveAssets();
            return settings;
        }

        sealed class LoggingProgress : IProgress<ContentProgress>
        {
            int _lastReported = -1;

            public void Report(ContentProgress value)
            {
                if (value.Stage != "extract" || value.Total == 0) return;
                int percent = value.Done * 100 / value.Total;
                if (percent == _lastReported) return;
                _lastReported = percent;
                if (percent == 100 || percent % 25 == 0)
                    Debug.Log("Slipstream content: extracting " + value.Done + "/" + value.Total +
                              " (" + percent + "%)");
            }
        }
    }
}
