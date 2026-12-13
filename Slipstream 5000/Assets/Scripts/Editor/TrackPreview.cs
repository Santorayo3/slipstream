// The track viewer (docs/unity-plan.md, Step 2 "a track/ship viewer Editor window"): opens the committed
// preview scene, starts the content source and renders the track to a PNG so the geometry can be looked
// at.  The *evidence* is the mesh the hydrator builds (slot, panel, corner and material counts, the
// bounds) - the picture only says "this is the track".
//
//   unity command script eval --project-path <proj> --code
//     'Slipstream.Editor.TrackPreview.Render(@"E:\...\res\game", @"E:\...\track.png")'
using System.IO;
using Slipstream.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Slipstream.Editor
{
    public static class TrackPreview
    {
        /// <summary>The preview scene, committed under Assets/Scenes.</summary>
        const string ScenePath = "Assets/Scenes/35_TrackPreview.unity";

        [MenuItem("Slipstream/Open track preview")]
        public static void Open()
        {
            if (!File.Exists(ScenePath))
            {
                Debug.LogError("TrackPreview: " + ScenePath +
                               " is not in the project - it is committed, so re-import it");
                return;
            }

            EditorSceneManager.OpenScene(ScenePath);
        }

        /// <summary>
        /// Opens the preview scene, points the content layer at <paramref name="sourcePath"/>, loads the
        /// track and renders a PNG.
        /// </summary>
        public static string Render(string sourcePath, string screenshotPath = null, string track = null)
        {
            if (string.IsNullOrEmpty(sourcePath) || !Directory.Exists(sourcePath))
                return "TrackPreview: '" + sourcePath + "' is not a folder";

            if (!File.Exists(ScenePath))
                return "TrackPreview: " + ScenePath + " is not in the project";

            var scene = EditorSceneManager.OpenScene(ScenePath);

            var settings = AssetDatabase.LoadAssetAtPath<ContentSettings>(ContentSetup.SettingsPath);
            if (settings == null) settings = ContentSetup.GetOrCreateSettings();
            settings.SetPaths(sourcePath, null);
            if (!ContentPreview.EnsureStarted(settings)) return "TrackPreview: " + ContentRuntime.LastProblem;

            TrackMeshHydrator hydrator = null;
            foreach (var candidate in Object.FindObjectsByType<TrackMeshHydrator>(FindObjectsSortMode.None))
                hydrator = candidate;
            if (hydrator == null) return "TrackPreview: the scene has no TrackMeshHydrator";

            if (!string.IsNullOrEmpty(track)) hydrator.Configure(track + ".trd", track + ".mat", track + ".pal");

            hydrator.LoadContentAsync().GetAwaiter().GetResult();
            var built = hydrator.Built;
            if (built == null) return "TrackPreview: no mesh was built (" + hydrator.LastProblem + ")";

            var text = "TrackPreview: '" + hydrator.AssetId + "' -> " + built.Slots + " slots, " + built.Panels +
                       " panels, " + built.Corners + " corners, bounds " + built.Mesh.bounds.size;
            foreach (var group in hydrator.Groups)
                text += "\n  " + group.MaterialName + ": " + group.TriangleCount + " triangles, palette " +
                        group.PaletteIndex;

            if (!string.IsNullOrEmpty(screenshotPath))
            {
                Render(Camera.main, screenshotPath, 960, 600);
                text += "\n  wrote " + screenshotPath;
            }

            return text;
        }

        static void Render(Camera camera, string path, int width, int height)
        {
            if (camera == null) return;
            var target = new RenderTexture(width, height, 24);
            var previous = camera.targetTexture;
            var previousActive = RenderTexture.active;
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                var image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
                Object.DestroyImmediate(image);
            }
            finally
            {
                camera.targetTexture = previous;
                RenderTexture.active = previousActive;
                Object.DestroyImmediate(target);
            }
        }
    }
}
