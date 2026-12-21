// Plays one of the original cutscenes (`.GDV`): the picture on a texture, the sound through the object's
// own AudioSource.
//
// This is the `.GDV` arm of the resolver in docs/video.md, reduced to what playback needs: the file is read
// from the user's own copy (`SLIP_CONTENT_SOURCE`, or the path in the ContentSettings asset) and never from
// the repository - `.GDV` is in the build audit's original extensions, so nothing here ships.  A replacement
// clip (`videos/<id>.mp4`, then StreamingAssets) takes precedence in the full hydrator, which is front-end
// work; this component is the player that proves the decode end to end.
//
// The picture is 8-bit palettised and the palette travels with the clip, so each frame becomes an RGBA32
// texture sized from the clip itself - not a fixed 320x200.  The sound is one 8-bit unsigned block per frame,
// interleaved with the video into the same file, so the clip's audio is one AudioClip whose rate is the rate
// the blocks fill: the two cannot drift apart.  The frame loop is driven by Time.unscaledDeltaTime against
// the clip's own fps, so a hitch drops frames instead of stretching the cutscene.
using System.IO;
using Slipstream.Content;
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Game
{
    /// <summary>
    /// The cutscenes the original ships, as a list to pick from in the inspector.  A clip is a file name in
    /// the user's copy of the game, not an asset: nothing original is ever imported into the project.
    /// </summary>
    public enum GdvClip
    {
        [InspectorName("Intro (INTRO.GDV)")]
        Intro = 0,
        [InspectorName("Logo (LOGO_S.GDV)")]
        Logo = 1,
        [InspectorName("Other (file name below)")]
        Custom = 2,
    }

    [AddComponentMenu("Slipstream/GDV Cutscene Player")]
    public sealed class GdvVideoPlayer : MonoBehaviour
    {
        /// <summary>One name per <see cref="GdvClip"/> that has one; the custom entry has none.</summary>
        static readonly string[] ClipFiles = { "INTRO.GDV", "LOGO_S.GDV" };

        [Tooltip("Which cutscene to play.  It is read from the user's own copy, never from the project.")]
        [SerializeField] GdvClip clip = GdvClip.Intro;

        [Tooltip("File name inside the content source, used when the clip is Other.")]
        [SerializeField] string customFileName = "";

        [Tooltip("Loop the clip instead of stopping on its last frame.")]
        [SerializeField] bool loop;

        [Tooltip("Start playing as soon as the component is enabled.")]
        [SerializeField] bool playOnEnable = true;

        [Tooltip("Play the clip's sound through the AudioSource on this object.")]
        [SerializeField] bool playAudio = true;

        [Range(0f, 1f)]
        [SerializeField] float volume = 1f;

        [Tooltip("RawImage to show the picture on (a Canvas object gets the sizing right for any aspect).")]
        [SerializeField] RawImage image;

        [Tooltip("Renderer to show the picture on when there is no RawImage.  Empty: this object's own.")]
        [SerializeField] Renderer target;

        [Tooltip("Where the file is, when it is not in the content source (a folder with INTRO.GDV in it).")]
        [SerializeField] string directoryOverride;

        Texture2D _texture;
        GdvFile _file;
        GdvVideoBuffer _video;
        AudioClip _audioClip;
        AudioSource _audio;
        byte[] _bytes;
        byte[] _rgb;
        byte[] _palette;
        string _loadedName;
        double _time;
        int _frame;

        /// <summary>The cutscene this component is pointed at.</summary>
        public GdvClip Clip => clip;
        /// <summary>The file the selected clip is read from (INTRO.GDV, LOGO_S.GDV, or the custom name).</summary>
        public string FileName => FileNameOf(clip, customFileName);

        /// <summary>The decoded clip, or null before <see cref="Load"/> succeeded.</summary>
        public GdvFile File => _file;
        /// <summary>The texture the current frame is in, or null before <see cref="Load"/>.</summary>
        public Texture2D Texture => _texture;
        /// <summary>The frame on screen, or -1.</summary>
        public int Frame => _video?.CurrentFrame ?? -1;
        /// <summary>The clip's sound, or null when it is switched off.</summary>
        public AudioClip AudioClip => _audioClip;
        /// <summary>The AudioSource the clip plays through, or null before it was needed.</summary>
        public AudioSource Audio => _audio;
        /// <summary>True while the clip's sound is playing.</summary>
        public bool IsPlayingAudio => _audio != null && _audio.isPlaying;
        /// <summary>True once the last frame has been shown and the clip is not looped.</summary>
        public bool Finished { get; private set; }
        /// <summary>The last failure, or null.</summary>
        public string LastError { get; private set; }

        /// <summary>Why the last <see cref="Load"/> failed (null when it succeeded).</summary>
        public ContentProblem LastProblem { get; private set; }

        /// <summary>Points the component at a clip, for code that wires the scene up.</summary>
        public void SetClip(GdvClip selected, string customName = null)
        {
            clip = selected;
            if (!string.IsNullOrEmpty(customName)) customFileName = customName;
        }

        /// <summary>Shows the picture on this RawImage instead of a Renderer, for code that wires the scene up.</summary>
        public void SetImage(RawImage targetImage)
        {
            image = targetImage;
        }

        void OnEnable()
        {
            if (playOnEnable) Play();
        }

        void OnDisable()
        {
            if (_audio != null) _audio.Stop();
            ReleaseTexture();
        }

        void OnDestroy()
        {
            Dispose(ref _audioClip);
        }

        /// <summary>Loads the clip and prepares the texture and the sound; false sets <see cref="LastProblem"/>.</summary>
        public bool Load()
        {
            LastProblem = null;
            LastError = null;
            string path = ResolvePath();
            if (path == null)
            {
                LastError = "no cutscene found for " + FileName;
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
            _palette = _file.PaletteEightBit();
            _rgb = new byte[_file.FrameSize * 3];
            ReleaseTexture();
            _texture = new Texture2D(_file.Width, _file.Height, TextureFormat.RGBA32, false)
            {
                name = Path.GetFileNameWithoutExtension(path),
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            BuildAudio(Path.GetFileNameWithoutExtension(path));
            _loadedName = FileName;
            _frame = 0;
            _time = 0;
            Finished = false;
            Show();
            if (playAudio && FindAnyObjectByType<AudioListener>() == null)
            {
                Debug.LogWarning("Slipstream cutscene: no AudioListener in the scene, so " + FileName +
                                 " will be silent (a Camera added from code does not come with one).");
            }
            return true;
        }

        /// <summary>Starts from the first frame, sound and picture together.</summary>
        public void Play()
        {
            if (!IsLoaded()) return;
            _video.Reset();
            _frame = 0;
            _time = 0;
            Finished = false;
            Show();
            PlaySound();
        }

        /// <summary>
        /// True when the selected clip is the one in memory; a different selection is loaded first, so
        /// changing the clip and calling <see cref="Play"/> again plays the new one.
        /// </summary>
        bool IsLoaded()
        {
            if (_file != null && _loadedName == FileName) return true;
            return Load();
        }

        /// <summary>Stops the sound; the picture stays where it is.</summary>
        public void Stop()
        {
            if (_audio != null) _audio.Stop();
        }

        /// <summary>Overrides the folder the clip is read from (the inspector field, for code that wires it up).</summary>
        public string DirectoryOverride
        {
            get => directoryOverride;
            set => directoryOverride = value;
        }

        /// <summary>The file name a clip is read from (INTRO.GDV, LOGO_S.GDV, or the custom name).</summary>
        public static string FileNameOf(GdvClip selected, string customName = null) =>
            selected == GdvClip.Custom ? customName : ClipFiles[(int)selected];

        /// <summary>The folder a clip is read from: the override, the content source, or null.</summary>
        public static string ResolveDirectory(string directoryOverride)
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

            // In a player the settings are a runtime copy over the dropped `game` folder (ContentBoot).
            string dropped = ContentPreview.ResolveSourcePath();
            if (!string.IsNullOrEmpty(dropped) && Directory.Exists(dropped)) return dropped;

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

        /// <summary>
        /// True when the clip's file exists in the resolved folder.  A cutscene is optional: the player
        /// supplies `SLIPCD.RES`, `SLIPSTRM.EXE` and its two sound drivers, and `INTRO.GDV` is not
        /// one of them, so the startup flow asks this before it builds the intro stage and goes on
        /// to the static Gremlin logo when it is false (docs/video.md).
        /// </summary>
        public static bool ClipExists(GdvClip selected, string customName = null, string directoryOverride = null) =>
            ResolvePathOf(selected, customName, directoryOverride) != null;

        /// <summary>The clip's full path, or null when the folder has no such file.</summary>
        public static string ResolvePathOf(GdvClip selected, string customName = null, string directoryOverride = null)
        {
            string directory = ResolveDirectory(directoryOverride);
            string fileName = FileNameOf(selected, customName);
            if (directory == null || string.IsNullOrEmpty(fileName)) return null;
            string path = Path.Combine(directory, fileName);
            if (System.IO.File.Exists(path)) return path;
            path = Path.Combine(directory, fileName.ToUpperInvariant());
            return System.IO.File.Exists(path) ? path : null;
        }

        /// <summary>The folder the clip is read from: the override, the content source, or null.</summary>
        public string ResolveDirectory() => ResolveDirectory(directoryOverride);

        string ResolvePath() => ResolvePathOf(clip, customFileName, directoryOverride);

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
                    if (!loop)
                    {
                        _time = 0;
                        Finished = true;
                        break;
                    }
                    _video.Reset();
                    next = 0;
                    PlaySound();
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
            _video.ToRgb(_rgb, _palette);

            /* A `.GDV` frame is stored row 0 first and row 0 is the top; a Unity texture's row 0 is the
             * bottom, so the rows go in upside down and everything that reads the texture sees the picture
             * the right way up. */
            int width = _file.Width;
            int height = _file.Height;
            var colors = _texture.GetRawTextureData<Color32>();
            for (int row = 0; row < height; row++)
            {
                int from = row * width * 3;
                int to = (height - 1 - row) * width;
                for (int column = 0; column < width; column++)
                {
                    int p = from + column * 3;
                    colors[to + column] = new Color32(_rgb[p], _rgb[p + 1], _rgb[p + 2], 255);
                }
            }
            _texture.Apply(false);

            if (image != null)
            {
                image.texture = _texture;
                var fitter = image.GetComponent<AspectRatioFitter>();
                if (fitter != null) fitter.aspectRatio = (float)width / height;
                return;
            }

            if (target == null) target = GetComponent<Renderer>();
            if (target != null && target.sharedMaterial != null) target.sharedMaterial.mainTexture = _texture;
        }

        /// <summary>
        /// Turns the clip's interleaved audio blocks into one clip and hands it to the object's AudioSource.
        /// The blocks are 8-bit unsigned PCM centred on 0x80, which is exactly Unity's float range once they
        /// are centred and scaled; the sample rate is the one the blocks fill (see GdvFile.AudioSampleRate).
        /// </summary>
        void BuildAudio(string clipName)
        {
            if (!playAudio || _file.AudioSampleCount <= 0)
            {
                Stop();
                return;
            }

            int samples = _file.AudioSampleCount;
            int rate = _file.AudioSampleRate;
            if (_audioClip == null || _audioClip.samples != samples || _audioClip.frequency != rate)
            {
                Dispose(ref _audioClip);
                var pcm = new byte[samples];
                _file.CopyAudio(_bytes, pcm);
                var floats = new float[samples];
                for (int i = 0; i < samples; i++) floats[i] = (pcm[i] - 128) / 128f;

                _audioClip = AudioClip.Create(clipName, samples, 1, rate, false);
                _audioClip.SetData(floats, 0);
            }

            var source = Source();
            source.clip = _audioClip;
            source.loop = false;                 /* the frame loop restarts both, so they stay together */
            source.volume = volume;
            source.playOnAwake = false;
        }

        void PlaySound()
        {
            if (!playAudio || _audioClip == null) return;
            var source = Source();
            source.clip = _audioClip;
            source.Stop();
            source.time = 0f;
            source.Play();
        }

        AudioSource Source()
        {
            if (_audio == null) _audio = GetComponent<AudioSource>();
            if (_audio == null) _audio = gameObject.AddComponent<AudioSource>();
            return _audio;
        }

        void ReleaseTexture()
        {
            if (image != null && _texture != null && image.texture == _texture) image.texture = null;
            Dispose(ref _texture);
        }

        static void Dispose<T>(ref T asset) where T : Object
        {
            if (asset == null) return;
            if (Application.isPlaying) Destroy(asset);
            else DestroyImmediate(asset);
            asset = null;
        }
    }
}
