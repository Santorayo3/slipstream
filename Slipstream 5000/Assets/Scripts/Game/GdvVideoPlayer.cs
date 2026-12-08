// Plays one of the original cutscenes (`.GDV`) on a texture, decoded frame by frame.
//
// This is the `.GDV` arm of the resolver in docs/video.md, reduced to what the decode needs: the file is
// read from the user's own copy (`SLIP_CONTENT_SOURCE`, or the path in the ContentSettings asset) and
// never from the repository - `.GDV` is in the build audit's original extensions, so nothing here ships.
// A replacement clip (`videos/<id>.mp4`, then StreamingAssets) takes precedence in the full hydrator,
// which is front-end work; this component is the player that proves the decode end to end.
//
// The picture is 8-bit palettised and the palette travels with the clip, so each frame becomes an
// RGBA32 texture sized from the clip itself - not a fixed 320x200.  The frame loop is driven by
// Time.unscaledDeltaTime against the clip's own fps, so a hitch drops a frame instead of stretching the
// cutscene.
using System;
using System.IO;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/GDV Cutscene Player")]
    public sealed class GdvVideoPlayer : MonoBehaviour
    {
        [Tooltip("File name inside the content source, e.g. INTRO.GDV.")]
        [SerializeField] string fileName = "INTRO.GDV";

        [Tooltip("Loop the clip instead of stopping on its last frame.")]
        [SerializeField] bool loop;

        [Tooltip("Renderer to show the picture on.  When empty, the component's own GameObject is used.")]
        [SerializeField] Renderer target;

        [Tooltip("Start playing as soon as the component is enabled.")]
        [SerializeField] bool playOnEnable = true;

        [Tooltip("Where the file is, when it is not in the content source (a folder with INTRO.GDV in it).")]
        [SerializeField] string directoryOverride;

        Texture2D _texture;
        GdvFile _file;
        GdvVideoBuffer _video;
        byte[] _bytes;
        byte[] _rgb;
        double _time;
        int _frame;

        /// <summary>The decoded clip, or null before <see cref="Load"/> succeeded.</summary>
        public GdvFile File => _file;
        /// <summary>The texture the current frame is in, or null before <see cref="Load"/>.</summary>
        public Texture2D Texture => _texture;
        /// <summary>The frame on screen, or -1.</summary>
        public int Frame => _video?.CurrentFrame ?? -1;
        /// <summary>The last failure, or null.</summary>
        public string LastError { get; private set; }

        /// <summary>Why the last <see cref="Load"/> failed (null when it succeeded).</summary>
        public ContentProblem LastProblem { get; private set; }

        void OnEnable()
        {
            if (playOnEnable) Play();
        }

        void OnDisable()
        {
            if (_texture == null) return;
            if (Application.isPlaying) Destroy(_texture);
            else DestroyImmediate(_texture);
            _texture = null;
        }

        /// <summary>Loads the clip and prepares the texture; returns false and sets <see cref="LastProblem"/>.</summary>
        public bool Load()
        {
            LastProblem = null;
            LastError = null;
            string path = ResolvePath();
            if (path == null)
            {
                LastError = "no cutscene found for " + fileName;
                return false;
            }

            _bytes = System.IO.File.ReadAllBytes(path);
            var parsed = GdvFile.Parse(_bytes, path);
            if (!parsed.Ok)
            {
                LastProblem = parsed.Problem;
                LastError = parsed.Problem.ToString();
                Debug.LogError("Slipstream cutscene: " + LastError);
                return false;
            }

            _file = parsed.Value;
            _video = new GdvVideoBuffer(_file);
            _rgb = new byte[_file.FrameSize * 3];
            _texture = new Texture2D(_file.Width, _file.Height, TextureFormat.RGBA32, false)
            {
                name = Path.GetFileNameWithoutExtension(path),
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            _frame = 0;
            _time = 0;
            Show();
            return true;
        }

        /// <summary>Starts from the first frame.</summary>
        public void Play()
        {
            if (_file == null && !Load()) return;
            _video.Reset();
            _frame = 0;
            _time = 0;
            Show();
        }

        /// <summary>The folder the clip is read from: the override, the content source, or null.</summary>
        public string ResolveDirectory()
        {
            if (!string.IsNullOrEmpty(directoryOverride)) return directoryOverride;

            string source = ContentPaths.SourceOverride();
            if (!string.IsNullOrEmpty(source) && Directory.Exists(source)) return source;

            var settings = Resources.Load<ContentSettings>("ContentSettings");
            if (settings != null)
            {
                string resolved = settings.ResolveSourcePath();
                if (!string.IsNullOrEmpty(resolved) && Directory.Exists(resolved)) return resolved;
            }

            /* In the Editor (and a Play Mode run from it) the user's copy is the repository's own
             * res/game, which is git-ignored - the same folder the content tests read.  A build has no
             * such folder next to its data directory, so this simply does not apply there. */
            string project = Path.GetDirectoryName(Application.dataPath);
            string repository = project == null ? null : Path.GetDirectoryName(project);
            if (!string.IsNullOrEmpty(repository))
            {
                string local = Path.Combine(repository, "res", "game");
                if (Directory.Exists(local)) return local;
            }
            return null;
        }

        string ResolvePath()
        {
            string directory = ResolveDirectory();
            if (directory == null) return null;
            string path = Path.Combine(directory, fileName);
            if (System.IO.File.Exists(path)) return path;
            path = Path.Combine(directory, fileName.ToUpperInvariant());
            return System.IO.File.Exists(path) ? path : null;
        }

        void Update()
        {
            if (_file == null || _video == null || _texture == null) return;
            double step = 1.0 / _file.Fps;
            _time += Time.unscaledDeltaTime;
            bool advanced = false;
            while (_time >= step)
            {
                _time -= step;
                int next = _frame + 1;
                if (next >= _file.FrameCount)
                {
                    if (!loop) { _time = 0; break; }
                    _video.Reset();
                    next = 0;
                }
                _frame = next;
                _video.DecodeFrame(_bytes, _frame, out _);
                advanced = true;
            }
            if (advanced) Show();
        }

        void Show()
        {
            if (_video == null || _texture == null) return;
            if (_video.CurrentFrame < 0) _video.DecodeFrame(_bytes, 0, out _);
            _video.ToRgb(_rgb, _file.PaletteEightBit());

            var colors = _texture.GetRawTextureData<Color32>();
            for (int i = 0; i < _file.FrameSize; i++)
            {
                colors[i] = new Color32(_rgb[i * 3 + 0], _rgb[i * 3 + 1], _rgb[i * 3 + 2], 255);
            }
            _texture.Apply(false);

            if (target == null) target = GetComponent<Renderer>();
            if (target != null) target.sharedMaterial.mainTexture = _texture;
        }
    }
}
