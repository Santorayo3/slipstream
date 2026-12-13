// The ship viewer (docs/unity-plan.md, Step 2 "a track/ship viewer Editor window"): opens the committed
// preview scene, starts the content source and renders the ship to a PNG so the decoders
// can be looked at.  The *evidence* is the mesh the hydrator builds (vertex and submesh counts, the
// per-material palette entries) - the picture only says "this is the ship".
//
//   unity command script eval --file tools/editor/preview-ship.cs --project-path <proj>
using System.IO;
using Slipstream.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Slipstream.Editor
{
    public static class ShipPreview
    {
        /// <summary>The preview scene, committed under Assets/Scenes.</summary>
        const string ScenePath = "Assets/Scenes/30_ShipPreview.unity";

        [MenuItem("Slipstream/Open ship preview")]
        public static void Open()
        {
            if (!File.Exists(ScenePath))
            {
                Debug.LogError("ShipPreview: " + ScenePath +
                               " is not in the project - it is committed, so re-import it");
                return;
            }

            EditorSceneManager.OpenScene(ScenePath);
        }

        /// <summary>
        /// Opens the preview scene, points the content layer at <paramref name="sourcePath"/>, loads
        /// racer0.shp and renders a PNG.
        /// </summary>
        public static string Render(string sourcePath, string screenshotPath = null)
        {
            if (string.IsNullOrEmpty(sourcePath) || !Directory.Exists(sourcePath))
                return "ShipPreview: '" + sourcePath + "' is not a folder";

            if (!File.Exists(ScenePath))
                return "ShipPreview: " + ScenePath + " is not in the project";

            var scene = EditorSceneManager.OpenScene(ScenePath);

            var settings = AssetDatabase.LoadAssetAtPath<ContentSettings>(ContentSetup.SettingsPath);
            if (settings == null) settings = ContentSetup.GetOrCreateSettings();
            settings.SetPaths(sourcePath, null);
            if (!ContentPreview.EnsureStarted(settings)) return "ShipPreview: " + ContentRuntime.LastProblem;

            ShipMeshHydrator hydrator = null;
            foreach (var candidate in Object.FindObjectsByType<ShipMeshHydrator>(FindObjectsSortMode.None))
                hydrator = candidate;
            if (hydrator == null) return "ShipPreview: the scene has no ShipMeshHydrator";

            hydrator.LoadContentAsync().GetAwaiter().GetResult();
            var mesh = hydrator.BuiltMesh;
            if (mesh == null) return "ShipPreview: no mesh was built (" + hydrator.LastProblem + ")";

            var text = "ShipPreview: '" + hydrator.AssetId + "' -> " + mesh.vertexCount + " vertices, " +
                       mesh.subMeshCount + " submeshes, bounds " + mesh.bounds.size;
            foreach (var group in hydrator.Groups)
                text += "\n  " + group.Name + ": " + group.FaceCount + " faces, palette " + group.PaletteIndex;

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
