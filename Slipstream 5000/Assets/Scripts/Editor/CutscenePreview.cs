// The cutscene viewer (docs/video.md section 4): puts a `GdvVideoPlayer` in front of the camera of the
// open scene so Play Mode shows and plays the decoded `.GDV`, and can decode a frame straight to a PNG for
// a headless check.  The decoding and the sound are the content layer's and the player component's; this
// only wires them to a scene, and it never writes a byte of the clip into the project.
using System.IO;
using Slipstream.Game;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Editor
{
    public static class CutscenePreview
    {
        public const string ObjectName = "GDV Cutscene";

        [MenuItem("Slipstream/Play cutscene")]
        public static void Play()
        {
            if (!EditorApplication.isPlaying) EditorApplication.isPlaying = true;
            var player = Create(GdvClip.Intro);
            Debug.Log(player.Load()
                ? "Cutscene: playing " + player.FileName + ", " + player.File.Width + "x" + player.File.Height +
                  ", " + player.File.PictureFrames + " pictures of " + player.File.FrameCount + " frames, " +
                  player.File.AudioSampleCount + " samples at " + player.File.AudioSampleRate + " Hz"
                : "Cutscene: " + player.LastError);
        }

        /// <summary>
        /// A Camera created from code does not come with an AudioListener, and without one a clip's
        /// AudioSource reports <c>isPlaying</c> while emitting nothing at all (measured: 0 listeners,
        /// output 0.0000).  Every scene that plays sound needs exactly one.
        /// </summary>
        public static void EnsureListener(Camera camera)
        {
            if (Object.FindAnyObjectByType<AudioListener>() != null) return;
            camera.gameObject.AddComponent<AudioListener>();
        }

        /// <summary>
        /// The player in the open scene, on a Canvas in front of the camera, created if it is not there yet.
        /// The scene stores the clip choice (an <see cref="GdvClip"/>), never the file.
        /// </summary>
        public static GdvVideoPlayer Create(GdvClip clip = GdvClip.Intro, string customName = null)
        {
            var existing = GameObject.Find(ObjectName);
            if (existing != null)
            {
                var found = existing.GetComponent<GdvVideoPlayer>();
                if (found != null)
                {
                    found.SetClip(clip, customName);
                    return found;
                }
                Object.DestroyImmediate(existing);
            }

            var camera = Camera.main;
            if (camera == null)
            {
                var cameraObject = new GameObject("Cutscene Camera");
                camera = cameraObject.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.tag = "MainCamera";
            }
            EnsureListener(camera);

            var canvasObject = new GameObject("Cutscene Canvas", typeof(Canvas), typeof(CanvasScaler),
                                              typeof(GraphicRaycaster));
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(320f, 180f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            var go = new GameObject(ObjectName, typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage),
                                    typeof(AspectRatioFitter), typeof(AudioSource));
            go.transform.SetParent(canvasObject.transform, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var fitter = go.GetComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = 16f / 9f;

            var player = go.AddComponent<GdvVideoPlayer>();
            player.SetClip(clip, customName);
            return player;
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
            /* a `.GDV` row 0 is the top row and a texture's row 0 is the bottom: flip so the PNG is the
             * picture, not its mirror */
            var colors = new Color32[file.FrameSize];
            for (int row = 0; row < file.Height; row++)
            {
                int from = row * file.Width * 3;
                int to = (file.Height - 1 - row) * file.Width;
                for (int column = 0; column < file.Width; column++)
                {
                    int p = from + column * 3;
                    colors[to + column] = new Color32(rgb[p], rgb[p + 1], rgb[p + 2], 255);
                }
            }
            texture.SetPixels32(colors);
            texture.Apply(false);
            File.WriteAllBytes(pngPath, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);

            return "CutscenePreview: frame " + target + " of " + file.FrameCount + " (" + file.Width + "x" +
                   file.Height + ") -> " + pngPath;
        }
    }
}
