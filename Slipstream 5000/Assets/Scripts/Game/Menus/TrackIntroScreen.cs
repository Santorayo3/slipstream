// The Championship's track introduction (FUN_000573b7) - the globe screen with a news reporter.
//
// This is the 0x573B7 screen, the Championship branch's first call (EBX = 0, docs/formats/
// track-intro.md): STARS.SPR with the Choose Track globe, CH_TRACK.SPR carrying the track's name,
// the talking head FACE.SPR at (182,25) with MOUTH/EYES/LIDS/BROWS layers, and the wrapped caption
// in the box below it (x 184..308, band y 127..196, SMALL.FNT in inks 0x84 and 0x8d).
//
// The script runs in real milliseconds: wait 500 ms, caption EC01 with the EC01.SMP voice, spawn
// the lip-sync stream (every language in the port), then swap the caption on the timed kind-5 records until the
// voice has finished and the kind-3 record ends the screen.  Enter or the mouse button exits at
// any time (0x5787b).  The scene authors every image and TMP line; the screen only binds the
// archive's pixels and text, as the other front-end screens do.
using System;
using Slipstream.Content;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Track intro screen")]
    public sealed class TrackIntroScreen : MonoBehaviour
    {
        public enum Result
        {
            None,
            Completed,
            Skipped,
        }

        [Tooltip("The 320x200 rect the screen lives in.")]
        [SerializeField] RectTransform screen;

        [Tooltip("The starfield Image (STARS.SPR at 0,0).")]
        [SerializeField] Image _backdrop;

        [Tooltip("The CH_TRACK.SPR title bar at (72,3).")]
        [SerializeField] Image _title;

        [Tooltip("The RawImage the 3D globe renders into.")]
        [SerializeField] RawImage _globeImage;

        [Tooltip("The globe's 3D pass (GLOBE.SHP, GLOBE.MAT, FLAG.SHP).")]
        [SerializeField] TrackGlobeView _globe;

        [Tooltip("The track name on the title bar (STARFONT over STARS.SPR's palette).")]
        [SerializeField] TMP_Text titleText;

        [Tooltip("FACE.SPR / FFACE.SPR at (182,25), 132x100.")]
        [SerializeField] Image _face;

        [Tooltip("The four expression layers, children of the screen.")]
        [SerializeField] Image _mouth;
        [SerializeField] Image _eyes;
        [SerializeField] Image _lids;
        [SerializeField] Image _brows;

        [Tooltip("The caption's first pass: ink 0x84, box x 184..308.")]
        [SerializeField] TMP_Text[] _captionLines = new TMP_Text[TrackIntro.CaptionMaxLines];

        [Tooltip("The caption's second pass: ink 0x8d, one pixel right (box x 185..309).")]
        [SerializeField] TMP_Text[] _captionHighlights = new TMP_Text[TrackIntro.CaptionMaxLines];

        [Tooltip("The voice-over source (the script's kind-2 sample, e.g. EC01.SMP).")]
        [SerializeField] AudioSource _voice;

        Canvas _canvas;
        TrackIntroArt _art;
        TrackIntroScript _script;
        byte[] _scriptBytes;
        StringTableFile _table;
        readonly FaceAnimator _faceAnim = new FaceAnimator();
        readonly int[] _shownFrames = { -1, -1, -1, -1 };

        int _stepIndex;
        int _waitMs;
        int _trackId;
        bool _report;
        bool _voiceWaiting;
        string _captionTag;
        string _captionText;
        Color _inkColour = Color.white;
        Color _highlightColour = Color.white;

        /// <summary>True once the scene's layers and the talk art are bound.</summary>
        public bool Ready { get; private set; }
        public bool Visible { get; private set; }
        public string Problem { get; private set; }

        /// <summary>The track whose introduction is on screen (1..10, track id).</summary>
        public int TrackId => _trackId;

        /// <summary>True for the IN1 script variant (the after-race report), false for the INT introduction.</summary>
        public bool Report => _report;

        /// <summary>True when the script's header chose the F face set (FFACE.SPR + F-prefixed layers).</summary>
        public bool FSet => _art != null && _art.FSet;

        public Result Outcome { get; private set; }
        public bool Finished => Outcome != Result.None;

        /// <summary>The caption tag currently shown (e.g. "EC1a"), or null before the first one.</summary>
        public string CaptionTag => _captionTag;
        public string CaptionText => _captionText;

        /// <summary>The remaining wait of the last kind-1 record, in milliseconds.</summary>
        public int WaitMs => _waitMs;

        public string TitleText => titleText != null ? titleText.text : null;

        /// <summary>The sprite the starfield Image currently draws (the rebuilt art's STARS.SPR).</summary>
        public Sprite BackdropSprite => _backdrop != null ? _backdrop.sprite : null;

        /// <summary>The sprite the title bar Image currently draws (CH_TRACK.SPR).</summary>
        public Sprite TitleSprite => _title != null ? _title.sprite : null;

        public TrackIntroScript Script => _script;
        public TrackIntroArt Art => _art;
        public FaceAnimator Face => _faceAnim;

        /// <summary>The number of wrapped caption lines currently shown.</summary>
        public int CaptionLineCount { get; private set; }

        /// <summary>The text of wrapped caption line <paramref name="index"/>, or null.</summary>
        public string CaptionLine(int index) =>
            index >= 0 && index < TrackIntro.CaptionMaxLines && _captionLines != null &&
            index < _captionLines.Length && _captionLines[index] != null
                ? _captionLines[index].text : null;

        /// <summary>The frame index shown for one expression layer.</summary>
        public int FaceFrame(FaceLayer layer) => _faceAnim.Frame((int)layer);

        /// <summary>For the scene builder and the tests.</summary>
        public void Configure(RectTransform screenRect) => screen = screenRect;

        void Awake()
        {
            _canvas = GetComponent<Canvas>();
            if (screen == null) screen = transform as RectTransform;
        }

        void OnEnable()
        {
            ConfigurationSettings.Changed += OnConfigurationChanged;
        }

        void OnDisable()
        {
            ConfigurationSettings.Changed -= OnConfigurationChanged;
        }

        void OnDestroy()
        {
            ConfigurationSettings.Changed -= OnConfigurationChanged;
            if (_voice != null && _voice.clip != null) Destroy(_voice.clip);
            _art?.Release();
        }

        void OnConfigurationChanged()
        {
            if (!Ready) return;
            if (!ConfigurationSettings.EnsureLoaded().speech)
            {
                _voiceWaiting = false;
                if (_voice != null && _voice.isPlaying) _voice.Stop();
            }
            RefreshLanguage();
        }

        /// <summary>
        /// The original's 0x5766e hides the caption for non-English languages while Speech is on; the
        /// port always draws the localised caption so the German/French reporter is readable too.
        /// </summary>
        public static bool CaptionAllowed(int language, bool speechEnabled) => true;

        /// <summary>Re-reads the current caption in the selected language.</summary>
        public bool RefreshLanguage()
        {
            if (_script == null) return false;
            int language = Localisation.Language;
            if (!Localisation.TryReadTable(_script.Screen, language, out var table, out var problem))
            {
                Debug.LogWarning("TrackIntroScreen: " + problem, this);
                return false;
            }
            _table = table;
            if (_captionTag != null) SetCaption(_captionTag);
            return true;
        }

        /// <summary>Builds the screen's layers from the user's archive: the talk art and the globe.</summary>
        public bool SetUp(out ContentProblem problem)
        {
            Ready = false;
            if (screen == null) screen = transform as RectTransform;
            if (screen == null)
            {
                problem = new ContentProblem(ContentError.NotFound, "the track intro has no 320x200 rect");
                return false;
            }

            if (_backdrop == null || _title == null || _globeImage == null || _globe == null ||
                titleText == null || _face == null || _mouth == null || _eyes == null || _lids == null ||
                _brows == null || _voice == null)
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the track intro's layers are not all assigned in the scene");
                return false;
            }

            if (_captionLines == null || _captionHighlights == null ||
                _captionLines.Length < TrackIntro.CaptionMaxLines ||
                _captionHighlights.Length < TrackIntro.CaptionMaxLines)
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the track intro needs " + TrackIntro.CaptionMaxLines + " caption lines and highlights");
                return false;
            }
            for (int i = 0; i < TrackIntro.CaptionMaxLines; i++)
            {
                if (_captionLines[i] != null && _captionHighlights[i] != null) continue;
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the track intro's caption line " + (i + 1) + " is not assigned in the scene");
                return false;
            }

            _art = new TrackIntroArt();
            if (!_art.TryBuild(false, out problem)) return false;

            _backdrop.raycastTarget = false;
            _backdrop.preserveAspect = false;
            _backdrop.sprite = _art.Backdrop;
            Place(_backdrop, 0, 0, TrackIntro.ScreenWidth, TrackIntro.ScreenHeight);

            _title.raycastTarget = false;
            _title.preserveAspect = false;
            _title.sprite = _art.Title;
            Place(_title, TrackIntro.TitleX, TrackIntro.TitleY, TrackIntro.TitleWidth, TrackIntro.TitleHeight);

            _globeImage.raycastTarget = false;
            _globeImage.texture = null;
            if (!_globe.SetUp(_art.Palette))
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the globe did not assemble: " + (_globe.Problem ?? "unknown"));
                return false;
            }
            _globeImage.texture = _globe.Texture;

            var titleFont = ScreenText.FontOf(TrackIntro.TitleFontId);
            int titleGlyph = titleFont != null && titleFont.Height > 0 ? titleFont.Height : TrackIntro.TitleHeight;
            ScreenText.Place(titleText, 0f, TrackIntro.LabelTop, TrackIntro.TitleWidth - 1, titleGlyph,
                             ScreenText.AlignCentre);

            _inkColour = _art.InkColor(TrackIntro.CaptionInk);
            _highlightColour = _art.InkColor(TrackIntro.CaptionHighlightInk);
            foreach (var label in _captionLines)
                if (label != null) label.color = _inkColour;
            foreach (var label in _captionHighlights)
                if (label != null) label.color = _highlightColour;

            _face.raycastTarget = false;
            _mouth.raycastTarget = false;
            _eyes.raycastTarget = false;
            _lids.raycastTarget = false;
            _brows.raycastTarget = false;
            foreach (var image in new[] { _face, _mouth, _eyes, _lids, _brows })
                image.preserveAspect = false;

            PlaceFaceArt();
            BindFaceSprites();
            ClearCaption();

            Ready = true;
            Reset();
            problem = null;
            Problem = null;
            return true;
        }

        /// <summary>
        /// 0x573b7's opening: loads the track's INT (or IN1, the after-race report) script and its
        /// string table, sets the title bar, the idle face pose and the globe's site.
        /// </summary>
        public bool Open(int trackId, bool report, out ContentProblem problem)
        {
            Outcome = Result.None;
            if (trackId < 1 || trackId > 10)
            {
                problem = new ContentProblem(ContentError.NotFound, "there is no track id " + trackId);
                return false;
            }

            string id = TrackIntro.ScriptId(trackId, report);
            if (!MenuArt.TryRead(id, out byte[] bytes, out problem))
            {
                Debug.LogWarning("TrackIntroScreen: no script " + id + ": " + problem, this);
                return false;
            }
            var parsed = TrackIntroScript.Parse(bytes, id);
            if (!parsed.Ok)
            {
                problem = parsed.Problem;
                Debug.LogWarning("TrackIntroScreen: " + problem, this);
                return false;
            }

            // 0x5752a: the script header's +0x08 chooses the face set (FACE or the F-prefixed set).
            bool fSet = parsed.Value.FaceSet != 0;
            if (_art == null || _art.FSet != fSet)
            {
                _art?.Release();
                _art = new TrackIntroArt();
                if (!_art.TryBuild(fSet, out problem)) return false;
                _backdrop.sprite = _art.Backdrop;
                _title.sprite = _art.Title;
                _inkColour = _art.InkColor(TrackIntro.CaptionInk);
                _highlightColour = _art.InkColor(TrackIntro.CaptionHighlightInk);
                foreach (var label in _captionLines)
                    if (label != null) label.color = _inkColour;
                foreach (var label in _captionHighlights)
                    if (label != null) label.color = _highlightColour;
                PlaceFaceArt();
                BindFaceSprites();
            }

            _script = parsed.Value;
            _scriptBytes = bytes;
            _trackId = trackId;
            _report = report;
            _stepIndex = 0;
            _waitMs = 0;
            _captionTag = null;
            _captionText = null;
            _voiceWaiting = false;
            if (_voice != null) _voice.Stop();
            _table = null;
            if (!Localisation.TryReadTable(_script.Screen, Localisation.Language, out _table, out problem))
            {
                Debug.LogWarning("TrackIntroScreen: " + problem, this);
                return false;
            }

            if (titleText != null) titleText.text = TrackIntro.TitleOfTrack(trackId) ?? string.Empty;

            _faceAnim.Reset();
            _faceAnim.SpawnIdle();
            BindFaceSprites();
            ClearCaption();

            if (_globe != null)
            {
                _globe.SnapTo(trackId);
                _globe.Show(trackId, TrackSelect.LevelTarget, 0f);
            }

            problem = null;
            return true;
        }

        /// <summary>Back to the opening state (no caption, idle face running, script at step 0).</summary>
        public void Reset()
        {
            Outcome = Result.None;
            _stepIndex = 0;
            _waitMs = 0;
            _captionTag = null;
            _captionText = null;
            _voiceWaiting = false;
            if (_voice != null) _voice.Stop();
            _faceAnim.Reset();
            _faceAnim.SpawnIdle();
            BindFaceSprites();
            ClearCaption();
        }

        public void SetVisible(bool visible)
        {
            if (_canvas == null) _canvas = GetComponent<Canvas>();
            if (_canvas != null) _canvas.enabled = visible;
            if (_globe != null) _globe.SetVisible(visible);
            Visible = visible;
        }

        /// <summary>
        /// One frame, in the original's order (0x575e2): the draw phase uses the frames the previous
        /// frame's update left (the caller renders after this call), then the script advances, then
        /// 0x41da2 advances the face slots, and only then is Enter / the mouse button checked
        /// (0x5787b) - a script that ends leaves before the face update and the input check.
        /// <paramref name="skip"/> is Enter or the mouse button (0x5787b), which leaves the screen.
        /// </summary>
        public void Tick(float deltaTime, bool skip)
        {
            if (!Ready || Outcome != Result.None) return;

            float dt = Mathf.Clamp(deltaTime, 0f, 1f);
            int deltaMs = Mathf.Min(1000, Mathf.RoundToInt(dt * 1000f));

            _globe?.Show(_trackId, TrackSelect.LevelTarget, dt);
            BindFaceSprites();

            if (_voiceWaiting && !IsVoicePlaying()) _voiceWaiting = false;

            if (_waitMs > 0) _waitMs = Mathf.Max(0, _waitMs - deltaMs);
            else AdvanceScript();

            if (Outcome != Result.None) return;

            _faceAnim.Update(deltaMs);
            if (skip) Finish(Result.Skipped);
        }

        void AdvanceScript()
        {
            if (_script == null)
            {
                Finish(Result.Completed);
                return;
            }

            while (true)
            {
                if (_stepIndex >= _script.Steps.Count)
                {
                    Finish(Result.Completed);
                    return;
                }

                var step = _script.Steps[_stepIndex++];
                switch (step.Kind)
                {
                    case 1: // wait
                        _waitMs = step.WaitMs;
                        return;

                    case 2: // caption and its voice sample
                        SetCaption(step.Tag);
                        StartVoice(step.Tag);
                        break;

                    case 4: // the lip-sync animation stream (every language in the port)
                        if (TrackIntro.SpawnsLipSync(Localisation.Language) && step.FaceLength > 0 &&
                            _scriptBytes != null && step.FaceOffset + step.FaceLength <= _scriptBytes.Length)
                        {
                            var stream = new byte[step.FaceLength];
                            Array.Copy(_scriptBytes, step.FaceOffset, stream, 0, step.FaceLength);
                            _faceAnim.Spawn(stream, 0);
                        }
                        break;

                    case 5: // caption only
                        SetCaption(step.Tag);
                        break;

                    case 3: // wait for the voice, then leave
                        if (_voiceWaiting)
                        {
                            _stepIndex--;   // the script pointer stays on this record (0x5779a)
                            return;
                        }
                        Finish(Result.Completed);
                        return;

                    default:
                        Finish(Result.Completed);
                        return;
                }
            }
        }

        void Finish(Result result)
        {
            Outcome = result;
            _voiceWaiting = false;
            if (_voice != null) _voice.Stop();
            Debug.Log("TrackIntroScreen: track " + _trackId + (result == Result.Skipped ? " skipped" : " finished"));
        }

        void SetCaption(string tag)
        {
            _captionTag = tag;
            string text = null;
            if (_table != null && tag != null) _table.TryGet(tag, out text);
            _captionText = text;
            ApplyCaption();
        }

        void ClearCaption()
        {
            CaptionLineCount = 0;
            if (_captionLines != null)
                foreach (var label in _captionLines)
                    if (label != null) label.gameObject.SetActive(false);
            if (_captionHighlights != null)
                foreach (var label in _captionHighlights)
                    if (label != null) label.gameObject.SetActive(false);
        }

        /// <summary>
        /// Lays the caption out in the original's box: FUN_0002a297's word wrap at x 184..308,
        /// FUN_0002a66a's line pitch (cell height + 1), FUN_0002a439's centring and FUN_00029ea8's
        /// band centring at 127..196.  Both passes carry the same lines; the second is one pixel right.
        /// </summary>
        void ApplyCaption()
        {
            if (_captionLines == null || _captionHighlights == null) return;

            if (!CaptionAllowed(Localisation.Language, ConfigurationSettings.EnsureLoaded().speech))
            {
                ClearCaption();
                return;
            }

            if (string.IsNullOrEmpty(_captionText))
            {
                ClearCaption();
                return;
            }

            var font = ScreenText.FontOf(TrackIntro.CaptionFontId);
            if (font == null)
            {
                ClearCaption();
                return;
            }

            string[] lines = TrackIntro.WrapCaption(font, _captionText);
            int pitch = font.Height + 1;
            int top = TrackIntro.CaptionTop(font, lines.Length);
            int glyph = font.Height;

            CaptionLineCount = Mathf.Min(lines.Length, TrackIntro.CaptionMaxLines);
            for (int i = 0; i < TrackIntro.CaptionMaxLines; i++)
            {
                bool used = i < lines.Length;
                var label = _captionLines[i];
                var glow = _captionHighlights[i];
                if (label != null)
                {
                    label.gameObject.SetActive(used);
                    label.text = used ? lines[i] : string.Empty;
                    if (used)
                    {
                        label.color = _inkColour;
                        ScreenText.Place(label, TrackIntro.CaptionLeft, top + i * pitch,
                                         TrackIntro.CaptionRight, glyph, ScreenText.AlignCentre);
                    }
                }
                if (glow != null)
                {
                    glow.gameObject.SetActive(used);
                    glow.text = used ? lines[i] : string.Empty;
                    if (used)
                    {
                        glow.color = _highlightColour;
                        ScreenText.Place(glow, TrackIntro.CaptionShadowLeft, top + i * pitch,
                                         TrackIntro.CaptionShadowRight, glyph, ScreenText.AlignCentre);
                    }
                }
            }
        }

        void PlaceFaceArt()
        {
            if (_art == null || _art.Face == null) return;
            var faceRect = _art.Face.rect;
            Place(_face, TrackIntro.FaceX, TrackIntro.FaceY, (int)faceRect.width, (int)faceRect.height);
            _face.sprite = _art.Face;

            var images = new[] { _mouth, _eyes, _lids, _brows };
            for (int i = 0; i < TrackIntro.LayerCount && i < images.Length; i++)
            {
                var layer = _art.Layers != null && i < _art.Layers.Length ? _art.Layers[i] : null;
                if (layer == null || layer.Frames == null || layer.Frames.Length == 0) continue;
                var rect = layer.Frames[0].rect;
                Place(images[i], layer.X, layer.Y, (int)rect.width, (int)rect.height);
            }
        }

        readonly Image[] _layerImagesBuffer = new Image[TrackIntro.LayerCount];

        void BindFaceSprites()
        {
            if (_art == null || _art.Layers == null) return;
            _layerImagesBuffer[0] = _mouth;
            _layerImagesBuffer[1] = _eyes;
            _layerImagesBuffer[2] = _lids;
            _layerImagesBuffer[3] = _brows;
            for (int i = 0; i < TrackIntro.LayerCount; i++)
            {
                var layer = i < _art.Layers.Length ? _art.Layers[i] : null;
                var image = _layerImagesBuffer[i];
                if (layer == null || image == null || layer.Frames == null || layer.Frames.Length == 0) continue;
                int frame = _faceAnim.Frame(i);
                if (frame < 0 || frame >= layer.Frames.Length) frame = 0;
                if (_shownFrames[i] == frame && image.sprite == layer.Frames[frame]) continue;
                _shownFrames[i] = frame;
                image.sprite = layer.Frames[frame];
            }
        }

        void StartVoice(string tag)
        {
            if (!ConfigurationSettings.EnsureLoaded().speech)
            {
                _voiceWaiting = false;
                return;
            }
            string id = TrackIntro.VoiceSampleId(tag, Localisation.Language);
            if (id == null)
            {
                _voiceWaiting = false;
                return;
            }

            if (!MenuArt.TryRead(id, out byte[] bytes, out var problem))
            {
                Debug.LogWarning("TrackIntroScreen: no voice sample " + id + ": " + problem, this);
                _voiceWaiting = false;
                return;
            }

            var sample = SoundSample.Parse(bytes, id);
            if (!sample.Ok)
            {
                Debug.LogWarning("TrackIntroScreen: " + sample.Problem, this);
                _voiceWaiting = false;
                return;
            }

            var clip = SoundClip.Build(sample.Value, id);
            if (clip == null)
            {
                _voiceWaiting = false;
                return;
            }

            if (_voice.clip != null) Destroy(_voice.clip);
            _voice.clip = clip;
            _voice.Play();
            _voiceWaiting = true;
        }

        bool IsVoicePlaying()
        {
            return _voice != null && _voice.clip != null && _voice.isPlaying;
        }

        static void Place(Image image, int x, int y, int width, int height)
        {
            if (image == null) return;
            var rect = (RectTransform)image.transform;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }
    }
}
