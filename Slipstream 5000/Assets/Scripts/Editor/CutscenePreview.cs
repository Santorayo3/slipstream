// The cutscene viewer (docs/video.md section 4): puts a `GdvVideoPlayer` in front of the camera of the
// open scene so Play Mode shows the decoded `.GDV`, and can decode a frame straight to a PNG for a
// headless check.  The decoding itself is the content layer's (`Slipstream.Content.GdvFile`); this only
// wires it to a scene, and it never writes a byte of the clip into the project.
using System.IO;
using Slipstream.Game;
using UnityEditor;
using UnityEngine;

namespace Slipstream.Editor
{
    public static class CutscenePreview
    {
        public const string ObjectName = "GDV Cutscene";

        [MenuItem("Slipstream/Play cutscene")]
        public static void Play()
        {
            if (!EditorApplication.isPlaying) EditorApplication.isPlaying = true;
            var player = Create();
            Debug.Log(player.Load()
                ? "Cutscene: playing " + player.File.Width + "x" + player.File.Height + ", " +
                  player.File.PictureFrames + " pictures of " + player.File.FrameCount + " frames"
                : "Cutscene: " + player.LastError);
        }

        /// <summary>The player in the open scene, created in front of the main camera if it is not there yet.</summary>
        public static GdvVideoPlayer Create(string fileName = null)
        {
            var existing = GameObject.Find(ObjectName);
            if (existing != null)
            {
                var found = existing.GetComponent<GdvVideoPlayer>();
                if (found != null) return found;
                Object.DestroyImmediate(existing);
            }

            var camera = Camera.main;
            if (camera == null)
            {
                var cameraObject = new GameObject("Cutscene Camera");
                camera = cameraObject.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.transform.position = new Vector3(0f, 0f, -10f);
            }
            camera.orthographic = true;
            camera.orthographicSize = 3f;

            var go = new GameObject(ObjectName);
            go.AddComponent<MeshFilter>().sharedMesh = Quad();
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = new Material(Shader.Find("Unlit/Texture"));
            go.transform.position = camera.transform.position + camera.transform.forward * 5f;
            go.transform.rotation = camera.transform.rotation;

            var player = go.AddComponent<GdvVideoPlayer>();
            if (!string.IsNullOrEmpty(fileName)) SetFileName(player, fileName);
            return player;
        }

        static void SetFileName(GdvVideoPlayer player, string fileName)
        {
            var field = typeof(GdvVideoPlayer).GetField("fileName",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            field?.SetValue(player, fileName);
        }

        /// <summary>A 16:9 quad whose texture is not flipped vertically (a `.GDV` row 0 is the top).</summary>
        static Mesh Quad()
        {
            var mesh = new Mesh { name = "Cutscene Quad" };
            mesh.vertices = new[]
            {
                new Vector3(-5.333f, -3f, 0f), new Vector3(5.333f, -3f, 0f),
                new Vector3(-5.333f, 3f, 0f), new Vector3(5.333f, 3f, 0f),
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 0f), new Vector2(1f, 0f),
            };
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            mesh.RecalculateNormals();
            return mesh;
        }

        /// <summary>
        /// Decodes one frame of a clip straight to a PNG, without Play Mode - the headless check.  The CLI
        /// strips double quotes from `--code`, so put the call in a file and pass it with `--file`:
        ///
        ///   <c>return Slipstream.Editor.CutscenePreview.Frame(clip, 200, png);</c>
        ///   <c>unity command script eval --file that.cs --project-path &lt;proj&gt;</c>
        /// </summary>
        public static string Frame(string clipPath, int frame, string pngPath)
        {
            if (!File.Exists(clipPath)) return "CutscenePreview: '" + clipPath + "' does not exist";
            var bytes = File.ReadAllBytes(clipPath);
            var parsed = Slipstream.Content.GdvFile.Parse(bytes, clipPath);
            if (!parsed.Ok) return "CutscenePreview: " + parsed.Problem;

            var file = parsed.Value;
            var video = new Slipstream.Content.GdvVideoBuffer(file);
            int target = Mathf.Clamp(frame, 0, file.FrameCount - 1);
            for (int i = 0; i <= target; i++) video.DecodeFrame(bytes, i, out _);

            var rgb = new byte[file.FrameSize * 3];
            video.ToRgb(rgb, file.PaletteEightBit());
            var texture = new Texture2D(file.Width, file.Height, TextureFormat.RGBA32, false);
            var colors = new Color32[file.FrameSize];
            for (int i = 0; i < file.FrameSize; i++)
                colors[i] = new Color32(rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2], 255);
            texture.SetPixels32(colors);
            texture.Apply(false);
            File.WriteAllBytes(pngPath, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);

            return "CutscenePreview: frame " + target + " of " + file.FrameCount + " (" + file.Width + "x" +
                   file.Height + ") -> " + pngPath;
        }
    }
}
