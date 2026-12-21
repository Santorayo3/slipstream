// The Editor's build entry (docs/asset-pipeline.md section 5): the same BuildPipeline.BuildPlayer call
// `unity command build run` makes, writing the player where the documented builds live
// (`<repo>/build/Slipstream.exe`, which BuildAudit scans) and running the audit right after.
//
// Nothing here is special-cased for the strip: ContentBuildStripper is an IProcessSceneWithReport, so
// File > Build Profiles builds the same player, and in both cases `Assets/Generated/` stays on disk
// while the packed scenes carry the content ids only.
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Slipstream.Editor
{
    public static class PlayerBuild
    {
        /// <summary>Folder under the repository root the player is written to, beside the Unity project.</summary>
        public const string OutputFolder = "build";

        public const string ExecutableName = "Slipstream.exe";

        [MenuItem("Slipstream/Build Windows player")]
        public static void BuildWindowsPlayer()
        {
            Build(BuildTarget.StandaloneWindows64);
        }

        /// <summary>Builds the enabled scenes in <see cref="EditorBuildSettings"/> and audits the result.</summary>
        public static BuildReport Build(BuildTarget target)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("Slipstream build: exit Play Mode first");
                return null;
            }

            string[] scenes = EnabledScenes();
            if (scenes.Length == 0)
            {
                Debug.LogError("Slipstream build: no enabled scenes in the build settings");
                return null;
            }

            // a build reads the scenes from disk, so an unsaved edit would silently be left out
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                Debug.Log("Slipstream build: cancelled at the scene save prompt");
                return null;
            }
            AssetDatabase.SaveAssets();

            string root = BuildAudit.RepositoryRoot();
            string location = Path.Combine(root, OutputFolder, ExecutableName);
            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = location,
                target = target,
                options = BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;
            string counts = summary.totalErrors + " error(s), " + summary.totalWarnings + " warning(s)";
            if (summary.result != BuildResult.Succeeded)
            {
                Debug.LogError("Slipstream build: " + summary.result + " - " + counts + " -> " + location);
                return report;
            }

            Debug.Log("Slipstream build: " + summary.result + ", " + counts + ", " +
                      (summary.totalSize / (1024 * 1024)) + " MB in " +
                      summary.totalTime.TotalSeconds.ToString("0.0") + " s -> " + location);

            BuildAuditReport audit = BuildAudit.Run(root);
            if (audit.Ok) Debug.Log(audit.Summary);
            else Debug.LogError(audit.Summary);
            return report;
        }

        /// <summary>The scenes a build packs: exactly the enabled entries of the build settings.</summary>
        public static string[] EnabledScenes()
        {
            var scenes = new List<string>();
            foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
                if (scene.enabled) scenes.Add(scene.path);
            return scenes.ToArray();
        }
    }
}
